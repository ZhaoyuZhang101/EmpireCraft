#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 原版模拟合并(用户 2026-11-29 问"有没有原版可以删掉、不影响模组玩法却能省掉大部分 CPU 的"，看完拆账后说"都做")：
// 原版每帧固定推进一小步世界时间(MapBox.calculateCurElapsed = fixedDeltaTime × 倍速)，整套模拟(MapBox.updateSimulation：
// 城市、人物、建筑、元数据整理、国家、外交、战争……)每帧跑一遍；一遍的开销几乎只看跑了几遍，不看推进了多少
// (独立核心同一套玩法一个世界月只跑 6 步)。纯净地图下人物建筑都看不见，模拟慢的时候改成几帧跑一遍、一遍推进这几帧的时间：
//   · 世界时间照原来的走法累计，画面、镜头、平滑国界与各覆盖层(模组自己的逐帧更新)照常每帧刷新；
//   · 一遍推进的时间不超过 0.8 世界秒(独立核心一步约 0.83 秒，模组玩法照常；原版移动一步走得远会沿路径连走几格，船速不变)，
//     至多三帧并一遍：x20 两帧一并、x10 及以下三帧一并。原版模拟一遍平均不到 25 毫秒不并，50 毫秒起并三帧。
//     (起初按原版 x20 一步 0.4 秒封顶，用户 11-29 第二次进游戏开着高倍速，一帧都没并上)；
//   · 暂停、开着窗口、x40(原版一帧跑两遍)、不是纯净地图、轻量主机不画画面时不并；要停时把欠着的几帧先推完；
//   · 合并的那一遍 MapBox.elapsed 也换成这一遍推进的时间(原版不少地方读这个字段、不读参数)，跑完换回；
//   · 模组按帧号轮转的城市钩子改按虚拟帧号(见 SimTicks、CityPatch.city_update)，合并了几帧就把这几帧轮到的一并做掉。
// 帧变快以后世界在真实时间里走得更快(原版本来就是帧越慢世界越慢)。F5 开关(本局)
// 暂停时(用户 2026-11-29 "这么大地图哪怕暂停都只有20帧")：原版暂停也每帧把整套模拟跑一遍(城市、人物、元数据都过，只是不推进时间)，
// 世界停着，改成每 PausedEvery 帧跑一遍；点着地图、按着键、拿着神力时照每帧跑(操作反应不变)。暂停时不推虚拟帧号(城市钩子暂停不跑)
// 看得见的东西照样平滑(用户 2026-11-29 "但是船怎么办，能不能让他移动变得平滑")：
//   · 船：合并的那一遍前后各记一次逻辑位置，到下一遍之前几帧按比例画在两处之间(只改原版这一帧的绘制位置，船的位置与航行不动)，
//     比逻辑位置晚至多一遍；一遍里挪得太远(上岸、换船、刚造出来)的不插；
//   · 军团兵牌、舰队牌子按画面时钟滑动(见 RenderWorldTime)
public class SimStepMergePatch : GamePatch
{
    public ModDeclare declare { get; set; }

    private const float MaxStepElapsed = 0.8f, MergeFromMs = 25f, MergeThreeMs = 50f;
    private const int MaxMerge = 3, PausedEvery = 4;
    private static int _pausedFrames = PausedEvery;
    public static long PausedSkips;
    private static bool _wanted = true;
    private static int _pendingFrames;
    private static float _pendingElapsed;
    // 原版模拟一遍的耗时(滑动平均，毫秒)
    private static float _simMs;
    private static long _simStarted;
    private static Action<MapBox, float> _updateSimulation;
    public static bool Installed { get; private set; }
    // 这一帧走的是合并的路子
    private static bool _merging;
    // 船：上一遍合并前后的位置、那一遍并了几帧、在哪一帧跑的
    private sealed class BoatGlide
    {
        internal Vector2 From, To;
    }
    private static readonly Dictionary<Actor, BoatGlide> BoatGlides = new();
    private static readonly Dictionary<Actor, Vector2> BoatBefore = new();
    private static int _glideFrames, _glideTickFrame = -1;
    private const float BoatSnapDistance = 12f;
    // 画面时钟
    private static double _renderTime = -1d;
    private static int _renderFrame = -1;
    private static object _renderWorld;
    // 诊断：跑了几遍合并的、并掉了几帧
    public static long MergedRuns, SkippedFrames;
    public static float SimMilliseconds => _simMs;

    public void Initialize()
    {
        var harmony = new Harmony("EmpireCraft.SimStepMerge");
        var check = AccessTools.Method(typeof(MapBox), "checkMainSimulationUpdate");
        var update = AccessTools.Method(typeof(MapBox), "updateSimulation", new[] { typeof(float) });
        if (check == null || update == null)
        {
            LogService.LogWarning("[EmpireCraft][模拟合并] 找不到原版 checkMainSimulationUpdate/updateSimulation，不并");
            return;
        }
        _updateSimulation = AccessTools.MethodDelegate<Action<MapBox, float>>(update);
        harmony.Patch(check, prefix: new HarmonyMethod(typeof(SimStepMergePatch), nameof(BeforeSimulationFrame)) { priority = Priority.First });
        harmony.Patch(update,
            prefix: new HarmonyMethod(typeof(SimStepMergePatch), nameof(BeforeSimulation)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(SimStepMergePatch), nameof(AfterSimulation)) { priority = Priority.Last });
        var visible = AccessTools.Method(typeof(ActorManager), "calculateVisibleActors");
        if (visible != null)
            harmony.Patch(visible, postfix: new HarmonyMethod(typeof(SimStepMergePatch), nameof(AfterVisibleActors)) { priority = Priority.Last });
        else LogService.LogWarning("[EmpireCraft][模拟合并] 找不到原版 calculateVisibleActors，船不插值");
        Installed = true;
    }

    public static void BeforeSimulation() => _simStarted = Stopwatch.GetTimestamp();

    public static void AfterSimulation()
    {
        if (_simStarted == 0L) return;
        float ms = (float)((Stopwatch.GetTimestamp() - _simStarted) * 1000d / Stopwatch.Frequency);
        _simStarted = 0L;
        _simMs = _simMs <= 0f ? ms : _simMs * 0.9f + ms * 0.1f;
    }

    // 每帧(原版 checkMainSimulationUpdate 之前)：并不并、这一帧跑不跑
    public static bool BeforeSimulationFrame(MapBox __instance)
    {
        Hotkey();
        int ticks = ScrollWindow.isWindowActive() ? 1 : Config.time_scale_asset?.ticks ?? 1;
        bool merge = _wanted && PureMapMode.Enabled && ticks == 1 && !__instance.isPaused() &&
                     !EmpireCraft.Scripts.Terminal.LightweightHostMode.SkipDrawing;
        _merging = merge;
        if (_wanted && PureMapMode.Enabled && __instance.isPaused() && !EmpireCraft.Scripts.Terminal.LightweightHostMode.SkipDrawing)
        {
            if (_pendingFrames > 0) Run(__instance, _pendingFrames, _pendingElapsed);
            _glideFrames = 0;
            if (++_pausedFrames < PausedEvery && !PlayerActing())
            {
                PausedSkips++;
                return false;
            }
            _pausedFrames = 0;
            return true;
        }
        _pausedFrames = PausedEvery;
        if (!merge)
        {
            // 欠着的几帧先推完，这一帧照原版
            if (_pendingFrames > 0) Run(__instance, _pendingFrames, _pendingElapsed);
            _glideFrames = 0;
            SimTicks.Advance(1);
            return true;
        }
        float elapsed = __instance.elapsed;
        _pendingFrames++;
        _pendingElapsed += elapsed;
        if (_pendingFrames < Factor(elapsed))
        {
            SkippedFrames++;
            return false;
        }
        Run(__instance, _pendingFrames, _pendingElapsed);
        MergedRuns++;
        return false;
    }

    // 点着地图、按着键、拿着神力
    private static bool PlayerActing() =>
        Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.anyKey || World.world.isAnyPowerSelected();

    private static int Factor(float elapsed)
    {
        if (_simMs < MergeFromMs) return 1;
        int wanted = _simMs >= MergeThreeMs ? 3 : 2;
        int cap = Mathf.Max(1, Mathf.FloorToInt(MaxStepElapsed / Mathf.Max(elapsed, 0.0001f) + 0.0001f));
        return Mathf.Clamp(Mathf.Min(wanted, cap), 1, MaxMerge);
    }

    private static void Run(MapBox world, int frames, float elapsed)
    {
        _pendingFrames = 0;
        _pendingElapsed = 0f;
        SimTicks.Advance(frames);
        bool glide = frames > 1;
        if (glide) SnapshotBoats();
        float saved = world.elapsed;
        world.elapsed = elapsed;
        try
        {
            _updateSimulation(world, elapsed);
        }
        finally
        {
            world.elapsed = saved;
        }
        if (glide) RecordBoatGlides(frames);
        else _glideFrames = 0;
    }

    private static void SnapshotBoats()
    {
        BoatBefore.Clear();
        foreach (Actor actor in World.world.units.getSimpleList())
            if (actor?.asset != null && actor.asset.is_boat && actor.isAlive())
                BoatBefore[actor] = actor.current_position;
    }

    private static void RecordBoatGlides(int frames)
    {
        BoatGlides.Clear();
        foreach (KeyValuePair<Actor, Vector2> pair in BoatBefore)
        {
            Actor actor = pair.Key;
            if (actor == null || !actor.isAlive()) continue;
            Vector2 to = actor.current_position;
            float moved = (to - pair.Value).sqrMagnitude;
            if (moved <= 0f || moved > BoatSnapDistance * BoatSnapDistance) continue;
            BoatGlides[actor] = new BoatGlide { From = pair.Value, To = to };
        }
        BoatBefore.Clear();
        _glideFrames = frames;
        _glideTickFrame = Time.frameCount;
    }

    // 原版算完这一帧各人的绘制位置之后：船画在上一遍前后两处之间(跑那一遍的帧画 1/并帧数 处，并帧数帧后到位)
    public static void AfterVisibleActors(ActorManager __instance)
    {
        if (_glideFrames <= 1 || BoatGlides.Count == 0) return;
        int step = Time.frameCount - _glideTickFrame + 1;
        if (step < 1 || step >= _glideFrames) return;
        float t = step / (float)_glideFrames;
        ActorRenderData data = __instance.render_data;
        int count = __instance.visible_units.count;
        Actor[] array = __instance.visible_units.array;
        for (int i = 0; i < count; i++)
        {
            if (!BoatGlides.TryGetValue(array[i], out BoatGlide glide) || array[i].current_position != glide.To) continue;
            Vector2 offset = Vector2.Lerp(glide.From, glide.To, t) - glide.To;
            data.positions[i].x += offset.x;
            data.positions[i].y += offset.y;
            data.shadow_position[i].x += offset.x;
            data.shadow_position[i].y += offset.y;
        }
    }

    // 画面时钟(军团兵牌、舰队牌子滑动用，见 CorpsMapRenderer)：合并时世界时间几帧跳一次，画面时钟每帧至多走一帧的世界时长、
    // 追着世界时间走、不超过它(比世界时间晚至多一遍)；没在合并时就是世界时间
    public static double RenderWorldTime()
    {
        MapBox world = World.world;
        double now = world.getCurWorldTime();
        int frame = Time.frameCount;
        if (frame == _renderFrame && ReferenceEquals(_renderWorld, world)) return _renderTime;
        if (!_merging || !ReferenceEquals(_renderWorld, world) || _renderTime < 0d || now < _renderTime) _renderTime = now;
        else
        {
            double step = Math.Max(0f, world.elapsed);
            double lag = now - _renderTime;
            // 落后太多(刚从暂停、慢档切过来)就跟上
            _renderTime = lag > step * (MaxMerge + 1) ? now - step * MaxMerge : Math.Min(now, _renderTime + step);
        }
        _renderFrame = frame;
        _renderWorld = world;
        return _renderTime;
    }

    private static void Hotkey()
    {
        if (!Input.GetKeyDown(KeyCode.F5)) return;
        _wanted = !_wanted;
        string text = _wanted
            ? "原版模拟合并：开(纯净地图下模拟慢时几帧跑一遍原版模拟，世界时间照走，画面照常刷新)"
            : "原版模拟合并：关(原版模拟每帧跑一遍)";
        LogService.LogInfo("[EmpireCraft][模拟合并] " + text);
        try { WorldTip.showNow(text, false, "top", 3f); }
        catch (Exception) { }
    }

    public static string Report() =>
        $"原版模拟合并 {(_wanted ? "开" : "关")}，一遍平均 {_simMs:0.0} 毫秒，合并跑 {MergedRuns} 遍、并掉 {SkippedFrames} 帧，暂停时省掉 {PausedSkips} 遍；" +
        $"速度档 {Config.time_scale_asset?.id ?? "?"}，每帧世界步长 {(World.world != null ? World.world.elapsed : 0f):0.###} 秒";
}
#endif
