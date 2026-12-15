using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

public class NativeWorldOptimizationPatch : GamePatch
{
    private const string HarmonyId = "EmpireCraft.NativeWorldOptimization";
    public ModDeclare declare { get; set; }
    public static bool Initialized { get; private set; }
    private sealed class MiniMapRefresh
    {
        internal object Pixels;
        internal float Last = float.NegativeInfinity;
    }
    private static ConditionalWeakTable<MapBox, MiniMapRefresh> Refreshes = new();
    // 小地图每秒最多刷新 5 次(大地图上每次重画小地图都不便宜)
    private const float MiniMapInterval = 0.2f;
    public static long DeferredMiniMaps { get; private set; }
    public static long SkippedEdgeUploads { get; private set; }
    public static long ZoneChecks { get; private set; }
    public static long OriginalZoneChecks { get; private set; }
    public static long BuildingParallelFrames { get; private set; }
    private static readonly ConcurrentDictionary<int, byte> BuildingThreads = new();
    private static volatile bool _recordBuildingThreads;
    private static int _mainThread;
    public static int LastBuildingBackgroundThreads { get; private set; }
    // 原版分项计时：开着性能诊断就记(以前只在无小人模式下记，平常模式的尖峰帧分不出原版主循环与主循环外)
    // 暂停时也记(用户 2026-11-29 嫌暂停时只有 20 帧，以前暂停不记原版各项，看不出暂停时花在哪)
    private static bool Profiling => FrameProfiler.Enabled && Config.game_loaded && !SmoothLoader.isLoading();
    // 原版随地图大小涨的整图开销(小地图、地形边缘、地块重绘、各图层贴图上传，见 RenderThrottlePatch)：以前只在无小人模式下省，
    // 巨大及以上的地图(边长 384 格起)不开无小人也省(用户 2026-10-27 反馈什么都不放、地图够大也掉帧)；小图照原版
    private const int LargeMapTiles = 384 * 384;
    public static bool Throttled => CityPopulationSystem.AbstractPopulationEnabled || MapBox.width * MapBox.height >= LargeMapTiles;
    public static long PartialEdgeRedraws { get; private set; }

    public void Initialize()
    {
        var harmony = new Harmony(HarmonyId);
        Prefix(harmony, typeof(MapBox), "redrawMiniMap", nameof(BeforeMiniMap));
        Prefix(harmony, typeof(WorldLayerEdges), "redraw", nameof(BeforeEdges));
        Prefix(harmony, typeof(WorldTilemap), "redrawTiles", nameof(BeforeTiles));
        Prefix(harmony, typeof(QuantumSpriteLibrary), "drawLavaLightBlobs", nameof(BeforeLavaLights));
        Prefix(harmony, typeof(PixelFlashEffects), "UpdateDirty", nameof(BeforeFlashes));
        Prefix(harmony, typeof(UnitLayer), "UpdateDirty", nameof(BeforeUnitDots));
        Prefix(harmony, typeof(LavaLayer), "update", nameof(BeforeLavaLayer));
        Prefix(harmony, typeof(CityBehCheckFarms), "check", nameof(BeforeFarmCheck));
        Postfix(harmony, typeof(Building), "setBuilding", nameof(AfterBuilding));
        Postfix(harmony, typeof(Building), "setHaveResourcesToCollect", nameof(AfterBuilding));
        Postfix(harmony, typeof(BuildingFruitGrowth), "update", nameof(AfterFruit));
        Prefix(harmony, typeof(Building), "clearComponents", nameof(BeforeDispose));
        Prefix(harmony, typeof(Building), "Dispose", nameof(BeforeDispose));
        Prefix(harmony, typeof(BatchBuildings), "updateVisibility", nameof(RecordBuildingThread));
        harmony.Patch(AccessTools.Method(typeof(MapBox), "updateBuildings"),
            prefix: new HarmonyMethod(GetType(), nameof(BeforeBuildings)) { priority = Priority.First },
            finalizer: new HarmonyMethod(GetType(), nameof(AfterBuildings)) { priority = Priority.Last });

        // 这些入口在主线程；不在原版 Parallel 作业中使用非线程安全的 FrameProfiler。
        Profile(harmony, typeof(BuildingManager), "calculateVisibleBuildings");
        Profile(harmony, typeof(MapBox), "redrawMiniMap");
        Profile(harmony, typeof(MapBox), "updateWorldBehaviours");
        Profile(harmony, typeof(MapBox), "updateMapLayers");
        Profile(harmony, typeof(WorldBehaviourActionBiomes), "updateSingleTiles");
        Profile(harmony, typeof(MapBox), "updateActors");
        Profile(harmony, typeof(MapBox), "updateCities");
        Profile(harmony, typeof(MapBox), "calculateVisibleObjects");
        Profile(harmony, typeof(MapBox), "renderStuff");
        Profile(harmony, typeof(QuantumSpriteManager), "updateSystems");
        Profile(harmony, typeof(MapBox), "updateDirtyMetaContainersAndCleanup");
        Profile(harmony, typeof(MapBox), "checkDirtyMetaObjects");
        Profile(harmony, typeof(MapBox), "checkDirtyUnits");
        Profile(harmony, typeof(MapBox), "checkMetaObjectsDestroy");
        Profile(harmony, typeof(MapBox), "checkEventHouses");
        Profile(harmony, typeof(BatchActors), "u4_deadCheck");
        Profile(harmony, typeof(BatchActors), "u10_checkSmoothMovement");
        // 原版图层整张上传贴图(SetPixels32 + Apply)：按图层分开计时，贴图上传计数也归在各自名下(见 TextureUploadCounter)；
        // 图层藏着(渲染器关了)时不上传，露出来再补一次(见 BeforeLayerUpload、AfterMapLayers)
        harmony.Patch(AccessTools.Method(typeof(MapLayer), "updatePixels"),
            prefix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(BeforeLayerUpload)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(AfterProfile)) { priority = Priority.Last });
        Postfix(harmony, typeof(MapBox), "updateMapLayers", nameof(AfterMapLayers));
        // 原版·updateCities 偶有几百毫秒的尖峰：城市自身的几步与城市 AI 各行为(原版与模组的)分别计时，尖峰帧里直接点名
        harmony.Patch(AccessTools.Method(typeof(MapBox), "Update"),
            prefix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(BeforeMainLoop)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(AfterProfile)) { priority = Priority.Last });
        Profile(harmony, typeof(City), "updateCityStatus");
        Profile(harmony, typeof(City), "updateCitizens");
        // 占城进度每座城每遍都走，逐遍计时太贵，只计真正易手的那一下
        Profile(harmony, typeof(City), "finishCapture");
        foreach (Type type in AccessTools.AllTypes())
        {
            if (type == null || type.IsAbstract || !type.IsSubclassOf(typeof(BehaviourActionCity))) continue;
            MethodInfo execute = AccessTools.DeclaredMethod(type, "execute", new[] { typeof(City) });
            if (execute == null) continue;
            harmony.Patch(execute,
                prefix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(BeforeCityBehaviour)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(AfterProfile)) { priority = Priority.Last });
        }
        Initialized = true;
    }

    private static void Prefix(Harmony harmony, Type type, string name, string patch) =>
        harmony.Patch(AccessTools.Method(type, name), prefix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), patch));
    private static void Postfix(Harmony harmony, Type type, string name, string patch) =>
        harmony.Patch(AccessTools.Method(type, name), postfix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), patch));
    private static void Profile(Harmony harmony, Type type, string name) =>
        harmony.Patch(AccessTools.Method(type, name),
            prefix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(BeforeProfile)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(AfterProfile)) { priority = Priority.Last });

    public static bool BeforeMiniMap(MapBox __instance, bool pForce)
    {
        if (!Throttled || pForce || !MapBox.isRenderMiniMap() ||
            World.world.isAnyPowerSelected() && Input.GetMouseButton(0) ||
            !DebugConfig.isOn(DebugOption.SystemRedrawMap)) return true;
        var refresh = Refreshes.GetOrCreateValue(__instance);
        object pixels = __instance.world_layer?.pixels;
        float now = Time.unscaledTime;
        if (!ReferenceEquals(refresh.Pixels, pixels) || now < refresh.Last)
        {
            refresh.Pixels = pixels;
            refresh.Last = float.NegativeInfinity;
        }
        if (now - refresh.Last < MiniMapInterval)
        {
            // 原版还没清 tiles_dirty；下一次刷新会读取最新地块，变化不会丢失。
            DeferredMiniMaps++;
            return false;
        }
        refresh.Last = now;
        return true;
    }

    // 地形边缘(山脚、海岸的描边)：没变就不重画上传；变了，原版把每个变了的格所在的区块连同周围八块整块重算(一格变动算 2304 格)，
    // 大地图上草木蔓生、结霜化冻散在各处，一次几百块。一格的描边只看它自己和上下两格，这里只重算变了的格和它上下两格；
    // 变的格太多(读档、整图重画)照原版
    private const int EdgeTileLimit = 4096;

    public static bool BeforeEdges(WorldLayerEdges __instance, MethodBase __originalMethod)
    {
        // 如 Optime 使用自己的脏地块列表，不能用原版空集合判断它没有工作。
        if (!Throttled || HasOtherPrefixes(__originalMethod)) return true;
        if (__instance._dirty_chunks.Count == 0 && __instance._chunks_to_redraw.Count == 0)
        {
            SkippedEdgeUploads++;
            return false;
        }
        // 变了的格都在 tiles_dirty 里(原版只在 setTileDirty 里标脏区块，同时记下这一格；redrawMiniMap 先画边缘再清 tiles_dirty)
        HashSet<WorldTile> dirty = World.world.tiles_dirty;
        if (__instance._chunks_to_redraw.Count > 0 || dirty.Count == 0 || dirty.Count > EdgeTileLimit) return true;
        Color32[] pixels = __instance.pixels;
        foreach (WorldTile tile in dirty)
        {
            RedrawEdge(__instance, pixels, tile);
            RedrawEdge(__instance, pixels, tile.tile_up);
            RedrawEdge(__instance, pixels, tile.tile_down);
        }
        __instance._dirty_chunks.Clear();
        __instance.updatePixels();
        PartialEdgeRedraws++;
        return false;
    }

    private static void RedrawEdge(WorldLayerEdges layer, Color32[] pixels, WorldTile tile)
    {
        if (tile?.data == null) return;
        pixels[tile.data.tile_id] = Toolbox.clear;
        layer.redrawTile(tile);
    }

    // 岩浆的夜光斑点：原版每帧把镜头里每块地(拉远时全图五千多块)查一遍有没有岩浆(每块四次字典查找)。
    // 光斑只有开着夜景灯光才画，纯净地图另画灯光(见 PureMapPatch.BeforeDrawLights)不读它，世上没有岩浆也不必查
    public static bool BeforeLavaLights() =>
        !PureMapMode.Enabled && PlayerConfig.optionBoolEnabled("night_lights") && WorldBehaviourActionLava.hasLava();

    // 地块闪白(草木蔓生、结霜化冻、画地形时一格闪一下)：原版只要有一格在闪，每 0.01 秒就把与地图等大的贴图整张上传一次，
    // 大地图上蔓生几乎不停，等于每次图层更新都整张上传。改为至多每秒 20 次，按隔了多久一次退几档，闪的快慢不变
    private const float FlashInterval = 0.05f, FlashStep = 0.01f;
    private static float _flashAt = float.NegativeInfinity;
    private static readonly List<WorldTile> FlashDone = new();

    public static bool BeforeFlashes(PixelFlashEffects __instance)
    {
        // 纯净地图：结霜化冻、地块变动的闪白不画(该模式下不用一闪一闪的提示；12-05 日志里这一层每次图层更新都整张上传，
        // 1.6 ms/帧)，排着的直接收掉；手里拿着神力时照常闪(画地形要看得见落笔)
        if (PureMapMode.Enabled && !World.world.isAnyPowerSelected())
        {
            DropFlashes(__instance);
            return false;
        }
        if (!Throttled) return true;
        float now = Time.unscaledTime, since = now - _flashAt;
        if (since >= 0f && since < FlashInterval) return false;
        _flashAt = now;
        if (__instance.pixels_to_update.Count == 0) return false;
        int skip = Mathf.Clamp(Mathf.RoundToInt(since / FlashStep), 1, __instance.colors_amount) - 1;
        Color32[] pixels = __instance.pixels;
        FlashDone.Clear();
        foreach (WorldTile tile in __instance.pixels_to_update)
        {
            if (tile.flash_state < 0)
            {
                FlashDone.Add(tile);
                continue;
            }
            tile.flash_state = Math.Max(0, tile.flash_state - skip);
            pixels[tile.data.tile_id] = tile.color_array.colors[tile.flash_state];
            tile.flash_state--;
        }
        foreach (WorldTile tile in FlashDone) __instance.pixels_to_update.Remove(tile);
        FlashDone.Clear();
        __instance.updatePixels();
        return false;
    }

    // 排着的闪白全收掉：已经亮着的格擦回闪完的样子(各色表的第 0 档)，有擦过才上传一次
    private static void DropFlashes(PixelFlashEffects layer)
    {
        if (layer.pixels_to_update.Count == 0) return;
        Color32[] pixels = layer.pixels;
        bool wiped = false;
        foreach (WorldTile tile in layer.pixels_to_update)
        {
            tile.flash_state = -1;
            if (tile.data == null || tile.color_array == null) continue;
            int id = tile.data.tile_id;
            Color32 rest = tile.color_array.colors[0], shown = pixels[id];
            if (shown.r == rest.r && shown.g == rest.g && shown.b == rest.b && shown.a == rest.a) continue;
            pixels[id] = rest;
            wiped = true;
        }
        layer.pixels_to_update.Clear();
        if (wiped) layer.updatePixels();
    }

    // 拉远时的单位小点：原版每 0.1 秒(游戏时间)把全体单位过一遍、整张贴图上传，一个单位都没有、也没有旧点要擦时照样上传。
    // 改为没东西可画就不传，有单位时至多每秒 5 次(同小地图)
    private const float UnitDotInterval = 0.2f;
    private static float _unitDotsAt = float.NegativeInfinity;

    public static bool BeforeUnitDots(UnitLayer __instance)
    {
        if (!Throttled || MapBox.isRenderGameplay() || __instance.timer > 0f) return true;
        if (__instance.prevTiles.Count == 0 && World.world.units.Count == 0)
        {
            __instance.timer = __instance.interval;
            return false;
        }
        // 纯净地图：人物都藏成数据，只有船看得见。世上没有船时不给藏着的人画小点：旧点擦一次，之后不再上传
        // (12-05 日志：实体单位 33 个，这一层照样每秒整张上传五回)
        if (PureMapMode.Enabled && !AnyBoat())
        {
            __instance.timer = __instance.interval;
            if (__instance.prevTiles.Count == 0) return false;
            Color32[] pixels = __instance.pixels;
            foreach (WorldTile tile in __instance.prevTiles)
                if (tile?.data != null) pixels[tile.data.tile_id] = Toolbox.clear;
            __instance.prevTiles.Clear();
            __instance.updatePixels();
            return false;
        }
        float now = Time.unscaledTime;
        if (now >= _unitDotsAt && now - _unitDotsAt < UnitDotInterval) return false;
        _unitDotsAt = now;
        return true;
    }

    private static bool AnyBoat()
    {
        List<Actor> units = World.world.units.getSimpleList();
        for (int i = 0; i < units.Count; i++)
            if (units[i]?.asset != null && units[i].asset.is_boat) return true;
        return false;
    }

    // 岩浆图层：世上只要有一格岩浆，原版每次图层更新都把与地图等大的贴图整张擦了重画再上传，镜头拉近、这层根本不显示时也一样。
    // 改为不显示时不画(再显示的头一回当场擦旧画新)，显示时至多每秒 10 次
    private const float LavaInterval = 0.1f;
    private static float _lavaAt = float.NegativeInfinity;

    public static bool BeforeLavaLayer(LavaLayer __instance)
    {
        if (!Throttled) return true;
        bool shown = __instance.sprRnd.enabled;
        __instance.checkAutoDisable();
        if (!__instance.sprRnd.enabled) return false;
        float now = Time.unscaledTime;
        if (shown && now >= _lavaAt && now - _lavaAt < LavaInterval) return false;
        _lavaAt = now;
        __instance.updateLava();
        return false;
    }

    public static bool BeforeTiles(WorldTilemap __instance, bool pForceAll, MethodBase __originalMethod)
    {
        if (!Throttled || pForceAll || HasOtherPrefixes(__originalMethod)) return true;
        if (__instance._dirty_zones.Count == 0 || !MapBox.isRenderGameplay()) return false;
        using var timing = Profiling ? FrameProfiler.Measure("原版地块·重绘") : default;
        List<TileZone> visible = World.world.zone_camera.getVisibleZones();
        OriginalZoneChecks += visible.Count;
        // 检查较小集合。屏外脏区块留在原版队列中，移到镜头内后照常绘制。
        bool prepared = false;
        if (__instance._dirty_zones.Count < visible.Count)
        {
            foreach (TileZone zone in __instance._dirty_zones)
            {
                ZoneChecks++;
                if (!zone.visible) continue;
                if (!prepared) { __instance.prepareToDraw(); prepared = true; }
                __instance.checkZoneToRender(zone);
            }
        }
        else
        {
            foreach (TileZone zone in visible)
            {
                ZoneChecks++;
                if (!__instance._dirty_zones.Contains(zone)) continue;
                if (!prepared) { __instance.prepareToDraw(); prepared = true; }
                __instance.checkZoneToRender(zone);
            }
        }
        if (prepared)
        {
            __instance.redrawAllLayers();
            __instance.drawFinish();
        }
        return false;
    }

    public static void AfterBuilding(Building __instance) => NativeVegetationScheduler.Reconcile(__instance);
    public static void AfterFruit(BuildingFruitGrowth __instance) => NativeVegetationScheduler.Reconcile(__instance.building);
    public static void BeforeDispose(Building __instance) => NativeVegetationScheduler.Forget(__instance);

    public readonly struct BuildingScope
    {
        internal readonly bool Active, Parallel, Profiled;
        internal readonly FrameProfiler.Scope Timing;
        internal BuildingScope(bool parallel, bool profiled)
        {
            Active = true;
            Parallel = parallel;
            Profiled = profiled;
            Timing = profiled ? FrameProfiler.Measure("原版植物建筑·更新") : default;
        }
    }
    public static void BeforeBuildings(out BuildingScope __state)
    {
        __state = default;
        if (!CityPopulationSystem.AbstractPopulationEnabled) return;
        __state = new BuildingScope(Config.parallel_jobs_updater, Profiling);
        BuildingThreads.Clear();
        _mainThread = Thread.CurrentThread.ManagedThreadId;
        _recordBuildingThreads = true;
        // 不再强开原版的并行建筑作业(原版调试选项，默认关)：强开后挂在建筑更新上的补丁(本模组的植物休眠、
        // WarBox 等别的模组的)都跑在工作线程上，多线程同时改同一个集合会损坏内存，玩一段时间后原生崩溃
        // (worldbox.exe 在 ntdll.dll 访问冲突 0xc0000005)。按原版设置走
        if (Config.parallel_jobs_updater) BuildingParallelFrames++;
    }
    public static void AfterBuildings(BuildingScope __state)
    {
        if (!__state.Active) return;
        _recordBuildingThreads = false;
        int background = 0;
        foreach (int thread in BuildingThreads.Keys) if (thread != _mainThread) background++;
        LastBuildingBackgroundThreads = background;
        Config.parallel_jobs_updater = __state.Parallel;
        if (__state.Profiled) __state.Timing.Dispose();
    }
    public static void BeforeProfile(MethodBase __originalMethod, out FrameProfiler.Scope? __state) =>
        __state = Profiling
            ? FrameProfiler.Measure("原版·" + __originalMethod.Name) : null;
    public static void AfterProfile(FrameProfiler.Scope? __state) => __state?.Dispose();

    // 人物逐帧拆账(用户 2026-11-29 问原版有什么能删)：装了 Optime 时它把原版各步并进 u4_deadCheck，性能日志里只剩一个数。
    // 开性能诊断时(头一回)才打这批补丁：原版与模组的每种人物行为、人物做决策、找敌人、沿路走各记一笔，
    // 看纯净地图下朝堂人物的开销花在哪几种行为上(哪些是模组玩法要的、哪些可以不跑)
#if !EC_SERVER
    private static bool _actorTiming;
    private static readonly Dictionary<MethodBase, string> ActorBehaviourLabels = new();

    public static void EnsureActorTiming()
    {
        if (_actorTiming) return;
        _actorTiming = true;
        var harmony = new Harmony(HarmonyId + ".ActorTiming");
        int patched = 0;
        foreach (Type type in AccessTools.AllTypes())
        {
            if (type == null || type.IsAbstract || !type.IsSubclassOf(typeof(ai.behaviours.BehaviourActionActor))) continue;
            MethodInfo execute = AccessTools.DeclaredMethod(type, "execute", new[] { typeof(Actor) });
            if (execute == null) continue;
            try
            {
                harmony.Patch(execute,
                    prefix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(BeforeActorBehaviour)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(AfterProfile)) { priority = Priority.Last });
                patched++;
            }
            catch (Exception exception)
            {
                NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][人物拆账] {type.Name} 没打上: {exception.Message}");
            }
        }
        foreach ((Type type, string name) in new[]
                 {
                     // 原版 updateParallelChecks 在并行作业里跑，FrameProfiler 不许多线程用，不计
                     (typeof(DecisionHelper), "makeDecisionFor"), (typeof(Actor), "checkEnemyTargets"),
                     (typeof(Actor), "updatePathMovement")
                 })
        {
            MethodInfo method = AccessTools.Method(type, name);
            if (method == null) continue;
            try { Profile(harmony, type, name); }
            catch (Exception exception) { NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][人物拆账] {name} 没打上: {exception.Message}"); }
        }
        NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][人物拆账] 人物行为计时 {patched} 种");
        EnsureMainLoopTiming();
    }

    // 原版主循环拆账(12-02 明清鼎革日志：主循环 41 ms 里约 14 ms 没分项)：开性能诊断时才打。
    // updateSimulation 里各管理器(国家、外交、战争、谋划…)与 Update 里画面那几步，标签"原版·类名.方法名"；
    // 国家 AI 各行为(原版与模组的)记"国家AI·类名"
    private static bool _mainLoopTiming;
    private static readonly Dictionary<MethodBase, string> MainLoopLabels = new();

    private static void EnsureMainLoopTiming()
    {
        if (_mainLoopTiming) return;
        _mainLoopTiming = true;
        var harmony = new Harmony(HarmonyId + ".MainLoopTiming");
        int patched = 0;
        foreach ((Type type, string name) in new[]
                 {
                     (typeof(KingdomManager), "update"), (typeof(DiplomacyManager), "update"), (typeof(WarManager), "update"),
                     (typeof(PlotManager), "update"), (typeof(ClanManager), "update"), (typeof(CultureManager), "update"),
                     (typeof(ReligionManager), "update"), (typeof(LanguageManager), "update"), (typeof(AllianceManager), "update"),
                     (typeof(ArmyManager), "update"), (typeof(SubspeciesManager), "update"), (typeof(StatusManager), "update"),
                     (typeof(MapBox), "updateBuildings"), (typeof(MapBox), "updateDynamicSprites"), (typeof(MapBox), "updateFinish"),
                     (typeof(MapBox), "updateTimerNutrition"), (typeof(NameplateManager), "update"), (typeof(MapStats), "updateStatsForPanel"),
                     (typeof(WorldTilemap), "update"), (typeof(PlayerControl), "updateControls"), (typeof(ZoneCalculator), "updateAnimationsAndSelections"),
                     (typeof(CityZoneHelper), "update"), (typeof(DelayedActionsManager), "update"), (typeof(LightRenderer), "update"),
                     (typeof(MapBox), "checkMainSimulationUpdate")
                 })
        {
            MethodInfo method;
            try { method = AccessTools.Method(type, name); }
            catch { method = null; }
            // Harmony 在计时前解析 __originalMethod。Unity Mono 上，继承自泛型管理器的
            // 方法会在这一步抛异常，例如 LanguageManager 继承的 SystemManager<,>.update。
            if (method == null || method.IsAbstract || method.IsGenericMethod || method.DeclaringType.IsGenericType)
                continue;
            MainLoopLabels[method] = "原版·" + type.Name + "." + name;
            try
            {
                harmony.Patch(method,
                    prefix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(BeforeMainLoopStep)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(AfterProfile)) { priority = Priority.Last });
                patched++;
            }
            catch (Exception exception)
            {
                NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][主循环拆账] {type.Name}.{name} 没打上: {exception.Message}");
            }
        }
        foreach (Type type in AccessTools.AllTypes())
        {
            if (type == null || type.IsAbstract || !type.IsSubclassOf(typeof(BehaviourActionKingdom))) continue;
            MethodInfo execute = AccessTools.DeclaredMethod(type, "execute", new[] { typeof(Kingdom) });
            if (execute == null) continue;
            MainLoopLabels[execute] = "国家AI·" + type.Name;
            try
            {
                harmony.Patch(execute,
                    prefix: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(BeforeMainLoopStep)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(NativeWorldOptimizationPatch), nameof(AfterProfile)) { priority = Priority.Last });
                patched++;
            }
            catch (Exception exception)
            {
                NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][主循环拆账] {type.Name} 没打上: {exception.Message}");
            }
        }
        NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][主循环拆账] 计时 {patched} 处");
    }

    public static void BeforeMainLoopStep(MethodBase __originalMethod, out FrameProfiler.Scope? __state)
    {
        // 原版并行作业里不计(FrameProfiler 只许主线程)
        if (!Profiling || global::System.Environment.CurrentManagedThreadId != EmpireCraft.Scripts.HelperFunc.FrameStamp.MainThread ||
            !MainLoopLabels.TryGetValue(__originalMethod, out string label))
        {
            __state = null;
            return;
        }
        __state = FrameProfiler.Measure(label);
    }

    public static void BeforeActorBehaviour(MethodBase __originalMethod, out FrameProfiler.Scope? __state)
    {
        if (!Profiling)
        {
            __state = null;
            return;
        }
        if (!ActorBehaviourLabels.TryGetValue(__originalMethod, out string label))
            ActorBehaviourLabels[__originalMethod] = label = "人物AI·" + __originalMethod.DeclaringType?.Name;
        __state = FrameProfiler.Measure(label);
    }
#endif

    // 原版图层整张上传(用户 2026-11-29 要"镜头外的减少计算量、逻辑不改变")：大图上一张七兆多，诊断日志里每帧传两三张。
    // 渲染器关着的图层(纯净地图下的火焰层等)画了也看不见，不上传，记成欠一次；露出来时(AfterMapLayers)按图层的像素数组整张补传。
    // 像素数组照原版写，只有显卡那份晚到露出来那一帧。只管原版自己显示自己贴图的图层：区块图层(ZoneCalculator)的贴图
    // 平滑国界、各覆盖层还要用，照传
    public static long HiddenLayerUploads { get; private set; }
    private static readonly HashSet<MapLayer> StaleLayers = new();
    private static readonly Dictionary<Type, string> LayerLabels = new();
    private static readonly Assembly VanillaAssembly = typeof(MapLayer).Assembly;

    public static bool BeforeLayerUpload(MapLayer __instance, out FrameProfiler.Scope? __state)
    {
        __state = null;
        SpriteRenderer renderer = __instance.sprRnd;
        if (Throttled && renderer != null && __instance is not ZoneCalculator && __instance.GetType().Assembly == VanillaAssembly &&
            (!renderer.enabled || !renderer.gameObject.activeInHierarchy))
        {
            StaleLayers.Add(__instance);
            HiddenLayerUploads++;
            return false;
        }
        StaleLayers.Remove(__instance);
        if (!Profiling) return true;
        Type type = __instance.GetType();
        if (!LayerLabels.TryGetValue(type, out string label)) LayerLabels[type] = label = "原版·updatePixels·" + type.Name;
        __state = FrameProfiler.Measure(label);
        return true;
    }

    public static void AfterMapLayers()
    {
        if (StaleLayers.Count == 0) return;
        List<MapLayer> shown = null;
        foreach (MapLayer layer in StaleLayers)
        {
            if (layer == null || layer.sprRnd == null) (shown ??= new()).Add(layer);
            else if (layer.sprRnd.enabled && layer.sprRnd.gameObject.activeInHierarchy) (shown ??= new()).Add(layer);
        }
        if (shown == null) return;
        foreach (MapLayer layer in shown)
        {
            StaleLayers.Remove(layer);
            if (layer != null && layer.texture != null && layer.pixels != null) layer.updatePixels();
        }
    }

    // 整个原版主循环(含上面各分项)：帧耗时减去它就是主循环外(渲染提交、别的模组、GC)
    public static void BeforeMainLoop(out FrameProfiler.Scope? __state) =>
        __state = Profiling ? FrameProfiler.Measure(FrameProfiler.MainLoopLabel) : null;

    // 城市 AI 行为都叫 execute：按类名记(标签缓存，免得每次拼字符串)
    private static readonly Dictionary<MethodBase, string> BehaviourLabels = new();
    public static void BeforeCityBehaviour(MethodBase __originalMethod, out FrameProfiler.Scope? __state)
    {
        if (!Profiling)
        {
            __state = null;
            return;
        }
        if (!BehaviourLabels.TryGetValue(__originalMethod, out string label))
            BehaviourLabels[__originalMethod] = label = "城市AI·" + __originalMethod.DeclaringType?.Name;
        __state = FrameProfiler.Measure(label);
    }

    // 原版作业线程只写线程编号，不访问 Unity、世界法则或主线程计时字典。
    public static void RecordBuildingThread()
    {
        if (_recordBuildingThreads) BuildingThreads.TryAdd(Thread.CurrentThread.ManagedThreadId, 0);
    }

    private static bool HasOtherPrefixes(MethodBase original)
    {
        var prefixes = Harmony.GetPatchInfo(original)?.Prefixes;
        if (prefixes != null)
            foreach (Patch patch in prefixes) if (patch.owner != HarmonyId) return true;
        return false;
    }

    public static bool BeforeFarmCheck(City pCity, MethodBase __originalMethod)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || World.world == null || pCity?.data == null ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pCity) ||
            HasOtherPrefixes(__originalMethod)) return true;
        VirtualFarmScan.Refresh(pCity);
        return false;
    }

    public static void Reset()
    {
        Refreshes = new ConditionalWeakTable<MapBox, MiniMapRefresh>();
        DeferredMiniMaps = SkippedEdgeUploads = ZoneChecks = OriginalZoneChecks = PartialEdgeRedraws = 0;
        HiddenLayerUploads = 0;
        StaleLayers.Clear();
        _flashAt = _unitDotsAt = _lavaAt = float.NegativeInfinity;
        BuildingParallelFrames = 0;
        _recordBuildingThreads = false;
        BuildingThreads.Clear();
        LastBuildingBackgroundThreads = 0;
        NativeVegetationScheduler.Reset();
        VirtualFarmScan.Reset();
        OccupationReadIndex.Reset();
        PopulationRuntimeDiagnostics.Reset();
        FrameProfiler.Reset();
    }
}
