using System.Collections;
using System.Diagnostics;
using UnityEngine;

namespace EmpireCraft.Scripts.Diagnostics;

// 主循环外拆账(用户 2026-11-29 "原版的画面一定消耗了cpu的""现在的cpu大头到底在哪里")：
// 性能日志里一帧有四十来毫秒落在原版主循环、模组后台之外，看不出是什么。照 Unity 一帧的先后在主线程量三段：
//   · 帧·脚本阶段：上一帧画完(WaitForEndOfFrame)到这一帧开始重建界面(Canvas.willRenderCanvases)——各脚本的 Update/LateUpdate
//     (原版主循环、模组后台、模组与原版的界面脚本、别的模组)、输入、等显卡把上一帧呈现出去都在里头；
//     减去"总·原版主循环"与模组后台各项，剩下的就是没计时的脚本与等待；
//   · 画面·界面重建：开始重建界面(各画布的网格、排版、文字)到第一台相机开始剔除；
//   · 画面·渲染：第一台相机开始剔除到这一帧画完(剔除、合批、提交绘制，主线程这一侧)。
// 进游戏就挂上(长停顿记录要用，见 StallWatch)，开性能诊断时才写进分项；只在主线程记，独立核心不编
public sealed class FramePhaseProbe : MonoBehaviour
{
    private static FramePhaseProbe _instance;
    private long _endAt, _canvasAt, _cullAt;
    private int _canvasFrame = -1, _cullFrame = -1;

    // 上一帧三段各多久(长停顿记录用，见 StallWatch)
    private static double _scriptMs, _canvasMs, _renderMs;
    private static double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;
    internal static string Describe() =>
        $"上一帧脚本 {_scriptMs:0} ms、界面重建 {_canvasMs:0} ms、渲染 {_renderMs:0} ms，画完到现在 " +
        $"{(_instance != null && _instance._endAt > 0L ? Ms(Stopwatch.GetTimestamp() - _instance._endAt) : 0d):0} ms";

    internal static void Ensure()
    {
        if (_instance != null) return;
        var host = new GameObject("EmpireCraftFramePhaseProbe");
        DontDestroyOnLoad(host);
        _instance = host.AddComponent<FramePhaseProbe>();
    }

    private void OnEnable()
    {
        Canvas.willRenderCanvases += OnCanvases;
        Camera.onPreCull += OnPreCull;
        StartCoroutine(EndOfFrames());
    }

    private void OnDisable()
    {
        Canvas.willRenderCanvases -= OnCanvases;
        Camera.onPreCull -= OnPreCull;
    }

    private void OnCanvases()
    {
        int frame = Time.frameCount;
        if (frame == _canvasFrame) return;
        _canvasFrame = frame;
        _canvasAt = Stopwatch.GetTimestamp();
        if (_endAt > 0L) _scriptMs = Ms(_canvasAt - _endAt);
        if (FrameProfiler.Enabled && _endAt > 0L && _canvasAt > _endAt) FrameProfiler.Record("帧·脚本阶段", _canvasAt - _endAt);
    }

    private void OnPreCull(Camera camera)
    {
        int frame = Time.frameCount;
        if (frame == _cullFrame) return;
        _cullFrame = frame;
        _cullAt = Stopwatch.GetTimestamp();
        if (_canvasFrame == frame) _canvasMs = Ms(_cullAt - _canvasAt);
        if (FrameProfiler.Enabled && _canvasFrame == frame && _cullAt > _canvasAt)
            FrameProfiler.Record("画面·界面重建", _cullAt - _canvasAt);
    }

    private IEnumerator EndOfFrames()
    {
        var wait = new WaitForEndOfFrame();
        while (true)
        {
            yield return wait;
            long now = Stopwatch.GetTimestamp();
            if (_cullFrame == Time.frameCount) _renderMs = Ms(now - _cullAt);
            if (FrameProfiler.Enabled && _cullFrame == Time.frameCount && now > _cullAt)
                FrameProfiler.Record("画面·渲染", now - _cullAt);
            _endAt = now;
        }
    }
}
