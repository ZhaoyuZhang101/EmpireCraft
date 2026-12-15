using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using HarmonyLib;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.Diagnostics;

// 主循环外拆账(用户 2026-11-29 "原版的画面一定消耗了cpu的""现在的cpu大头到底在哪里")：
// 性能日志里一帧有四十来毫秒落在原版主循环、模组后台之外，看不出是什么。照 Unity 一帧的先后在主线程量四段：
//   · 帧·脚本阶段：上一帧画完(WaitForEndOfFrame)到第一台相机开始剔除，扣掉下面两段——各脚本的 Update/LateUpdate
//     (原版主循环、模组后台、模组与原版的界面脚本、别的模组)、输入、等显卡把上一帧呈现出去都在里头；
//     减去"总·原版主循环"与模组后台各项，剩下的就是没计时的脚本与等待；
//   · 画面·界面重建：CanvasUpdateRegistry.PerformUpdate，各画布的排版、文字、网格；一帧里脚本强制重建的也加进来；
//   · 画面·画布合批：最后一次界面重建完到第一台相机开始剔除；
//   · 画面·渲染：第一台相机开始剔除到这一帧画完(剔除、合批、提交绘制，主线程这一侧)。
// 2026-12-16 以前拿 Canvas.willRenderCanvases 当重建的开头，可重建自己就挂在这个事件上、排得更早，
// 于是整段重建都算进了脚本阶段，"界面重建"只剩合批那一两毫秒。现在直接量 PerformUpdate。
// 进游戏就挂上(长停顿记录要用，见 StallWatch)，开性能诊断时才写进分项；只在主线程记，独立核心不编
public sealed class FramePhaseProbe : MonoBehaviour
{
    // 上一帧慢过这么多毫秒，这一帧就记下排队重建的是哪些东西
    private const double NameAfterMs = 300d;
    private const int NamesShown = 4;

    private static FramePhaseProbe _instance;
    private static IList<ICanvasElement> _layouts, _graphics;

    // 正在走的这一帧
    private static long _endAt, _modAt, _modLateAt, _cullAt, _rebuildAt, _rebuiltAt, _rebuildTicks;
    private static int _rebuilds, _queuedLayouts, _queuedGraphics, _fontRebuilds, _cullFrame = -1;
    private static string _names;

    // 上一帧的账(长停顿记录用，见 StallWatch)
    private static double _beforeMs, _modMs, _afterMs, _scriptMs, _rebuildMs, _batchMs, _renderMs;
    private static string _rebuildNote = "";

    private static double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;

    internal static string Describe() =>
        $"上一帧脚本 {_scriptMs:0} ms(模组更新之前 {_beforeMs:0}、模组更新到模组帧末 {_modMs:0}、之后 {_afterMs:0})、" +
        $"界面重建 {_rebuildMs:0} ms{_rebuildNote}、画布合批 {_batchMs:0} ms、渲染 {_renderMs:0} ms，画完到现在 " +
        $"{(_endAt > 0L ? Ms(Stopwatch.GetTimestamp() - _endAt) : 0d):0} ms";

    // ModClass.Update 开头、LateUpdate 各记一个时刻，把脚本阶段再切成三截
    internal static void MarkUpdate() => _modAt = Stopwatch.GetTimestamp();
    internal static void MarkLateUpdate() => _modLateAt = Stopwatch.GetTimestamp();

    internal static void Ensure()
    {
        if (_instance != null) return;
        var host = new GameObject("EmpireCraftFramePhaseProbe");
        DontDestroyOnLoad(host);
        _instance = host.AddComponent<FramePhaseProbe>();
        try
        {
            new Harmony(nameof(FramePhaseProbe)).Patch(AccessTools.Method(typeof(CanvasUpdateRegistry), "PerformUpdate"),
                prefix: new HarmonyMethod(typeof(FramePhaseProbe), nameof(BeforeRebuild)),
                finalizer: new HarmonyMethod(typeof(FramePhaseProbe), nameof(AfterRebuild)));
            _layouts = AccessTools.Field(typeof(CanvasUpdateRegistry), "m_LayoutRebuildQueue")?.GetValue(CanvasUpdateRegistry.instance) as IList<ICanvasElement>;
            _graphics = AccessTools.Field(typeof(CanvasUpdateRegistry), "m_GraphicRebuildQueue")?.GetValue(CanvasUpdateRegistry.instance) as IList<ICanvasElement>;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][主循环外拆账] 界面重建没挂上，这一段会算进脚本阶段: {exception.Message}");
        }
    }

    private void OnEnable()
    {
        Camera.onPreCull += OnPreCull;
        Font.textureRebuilt += OnFontRebuilt;
        StartCoroutine(EndOfFrames());
    }

    private void OnDisable()
    {
        Camera.onPreCull -= OnPreCull;
        Font.textureRebuilt -= OnFontRebuilt;
    }

    private static void OnFontRebuilt(Font font) => _fontRebuilds++;

    private static void BeforeRebuild()
    {
        _rebuilds++;
        _queuedLayouts += _layouts?.Count ?? 0;
        _queuedGraphics += _graphics?.Count ?? 0;
        if (_names == null && _scriptMs + _rebuildMs >= NameAfterMs) _names = Names();
        _rebuildAt = Stopwatch.GetTimestamp();
    }

    private static void AfterRebuild()
    {
        _rebuiltAt = Stopwatch.GetTimestamp();
        _rebuildTicks += _rebuiltAt - _rebuildAt;
    }

    // 排队重建的头几样：物体名(上两级/自己)
    private static string Names()
    {
        var text = new StringBuilder();
        foreach (IList<ICanvasElement> queue in new[] { _layouts, _graphics })
        {
            if (queue == null) continue;
            for (int i = 0; i < queue.Count && i < NamesShown; i++)
            {
                ICanvasElement element = queue[i];
                if (element == null || element.IsDestroyed() || element.transform == null) continue;
                Transform at = element.transform;
                string name = at.name;
                for (int up = 0; up < 2 && at.parent != null; up++)
                {
                    at = at.parent;
                    name = at.name + "/" + name;
                }
                text.Append(text.Length > 0 ? "、" : "").Append(name);
            }
        }
        return text.ToString();
    }

    private static void OnPreCull(Camera camera)
    {
        int frame = Time.frameCount;
        if (frame == _cullFrame) return;
        _cullFrame = frame;
        _cullAt = Stopwatch.GetTimestamp();
        if (_endAt <= 0L) return;
        long batch = _rebuiltAt > _endAt ? _cullAt - _rebuiltAt : 0L;
        long script = Math.Max(0L, _cullAt - _endAt - _rebuildTicks - batch);
        _scriptMs = Ms(script);
        _rebuildMs = Ms(_rebuildTicks);
        _batchMs = Ms(batch);
        bool marked = _modAt > _endAt && _modLateAt > _modAt;
        _beforeMs = marked ? Ms(_modAt - _endAt) : 0d;
        _modMs = marked ? Ms(_modLateAt - _modAt) : 0d;
        _afterMs = marked ? Math.Max(0d, Ms(_cullAt - _modLateAt - batch) - _rebuildMs) : 0d;
        _rebuildNote = _scriptMs + _rebuildMs < NameAfterMs ? ""
            : $"({_rebuilds} 次，排版 {_queuedLayouts}、图形 {_queuedGraphics}、字体贴图重建 {_fontRebuilds} 次{(string.IsNullOrEmpty(_names) ? "" : "：" + _names)})";
        if (!FrameProfiler.Enabled) return;
        FrameProfiler.Record("帧·脚本阶段", script);
        if (_rebuildTicks > 0L) FrameProfiler.Record("画面·界面重建", _rebuildTicks);
        if (batch > 0L) FrameProfiler.Record("画面·画布合批", batch);
    }

    private IEnumerator EndOfFrames()
    {
        var wait = new WaitForEndOfFrame();
        while (true)
        {
            yield return wait;
            long now = Stopwatch.GetTimestamp();
            if (_cullFrame == Time.frameCount)
            {
                _renderMs = Ms(now - _cullAt);
                if (FrameProfiler.Enabled && now > _cullAt) FrameProfiler.Record("画面·渲染", now - _cullAt);
            }
            _endAt = now;
            _rebuildTicks = 0L;
            _rebuilds = _queuedLayouts = _queuedGraphics = _fontRebuilds = 0;
            _names = null;
        }
    }
}
