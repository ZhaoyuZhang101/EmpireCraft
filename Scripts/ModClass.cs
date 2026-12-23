using NeoModLoader.api;
using UnityEngine;
using EmpireCraft.Scripts.Compatibility;
using NeoModLoader.services;
using System;
using System.Reflection;
using EmpireCraft.Scripts.GamePatches;
using NeoModLoader.General;
using System.IO;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Diagnostics;
using System.Collections.Generic;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.GameLibrary;
using System.Linq;
using EmpireCraft.Scripts.AI;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.GodPowers;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NCMS.Extensions;
using NeoModLoader.General.Game.extensions;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts;
public class ModClass : MonoBehaviour, IMod, IReloadable, ILocalizable, IConfigurable
{
    public static string NARROW_SPACE = "\u200A";
    public static bool SAVE_FREEZE = false;
    public static int WAR_END_YEAR = 30;
    // 现代政体统一过的帝国核心再分裂后，军阀时期持续多少年才承认分治；0 = 永远不分家
    public static int WARLORD_ERA_YEARS = 200;
    public static Transform prefab_library;
    public static bool IS_CLEAR = true;
    public static EmpireManager EMPIRE_MANAGER;
    public static KingdomTitleManager KINGDOM_TITLE_MANAGER;
    public static bool REAL_NUM_SWITCH = false;
    public static bool SIMPLE_NAMEPLATE_SWITCH = false;
    // 帝国图层叠加显示同盟：2026-12-15 开关撤了(同盟改在邦交图层看，见 Layer.RelationMap)，恒为假
    public static readonly bool EMPIRE_SHOW_ALLIANCE_SWITCH = false;
    public static bool KINGDOM_TITLE_FREEZE = false;
    public static int TITLE_BEEN_DESTROY_TIME = 50;
    // 法理扩张(未冻结法理)时单个法理最多容纳的城市数，0 表示不限
    public static int TITLE_MAX_CITIES = 5;
    // 和平扩张时单座城市的区域数上限；0 = 不限，不限制战争占领或玩家改地。
    public static int CITY_MAX_ZONES = 50;
    public static int SETTLEMENT_BASE_GOLD = 200;
    public static int SETTLEMENT_PER_CITY_GOLD = 25;
    public static int SETTLEMENT_RESERVE_GOLD = 200;
    public static int SETTLEMENT_WOOD = 20;
    public static int SETTLEMENT_STONE = 10;
    public static int SETTLEMENT_MIN_HOUSEHOLDS = 10;
    public static int SETTLEMENT_TARGET_HOUSEHOLDS = 20;
    public static int SETTLEMENT_RETAIN_HOUSEHOLDS = 30;
    public static int SETTLEMENT_MAX_MIGRATION_PERCENT = 25;
    public static int SETTLEMENT_FOOD_YEARS = 2;
    public static int SETTLEMENT_PREPARATION_MONTHS = 6;
    public static int SETTLEMENT_COOLDOWN_MONTHS = 36;
    public static int FEUDAL_UNION_REALM_LIMIT = 3;
    // 同一文化最多几个帝国并立(僭越称帝争正统，见 ImperialLegitimacyChallengeService)；玩家要求做成设置，默认 2
    public static int SAME_CULTURE_EMPIRE_LIMIT = 2;
    public static bool PERFORMANCE_HIGH_POPULATION_MODE = true;
    public static bool PERFORMANCE_ADAPTIVE_THROUGHPUT_MODE = true;
    public static bool PERFORMANCE_SKIP_HIDDEN_VISUALS = true;
    // 纯净地图模式(模组设置，下次启动生效，见 PureMapMode)
    public static bool PURE_MAP_MODE;
    public static bool PERFORMANCE_SKIP_NAMEPLATE_OVERLAP = true;
    // 独立王国、部落以简化朝堂推制度改革(见 InstitutionSystem.Realm.cs)；关掉就只有帝国推——原始政体的部落除外，
    // 部落不再是帝国，原始改革只能由各部推，关了照样推(见 InstitutionSystem.KingdomReformsEnabledFor)。
    // 设置里没有这一项(旧的 default_config.json)时按默认开
    public static bool KINGDOM_INSTITUTION_REFORMS = true;
    public static ModDeclare _declare;
    private GameObject _modObject;
    public static ModConfig modConfig;
    public static int MOD_DATA_VERSION = 3;
    public static Dictionary<long, List<EmpireCraftHistory>> ALL_HISTORY_DATA = new Dictionary<long, List<EmpireCraftHistory>>();
    // 文化 → 该文化从何时起没有帝国(用于"兜底称帝"的五十年时限)
    public static Dictionary<string, double> CULTURE_NO_EMPIRE_SINCE = new Dictionary<string, double>();
    // 帝国名 → 用这个名字建立过的西方封建帝国 id(用于"第二帝国""第三帝国")
    public static Dictionary<string, List<long>> FEUDAL_EMPIRE_LINEAGE = new Dictionary<string, List<long>>();
    public static HashSet<long> MOD_ALLIANCE_IDS = new HashSet<long>();
    public ModDeclare GetDeclaration()
    {
        return _declare;
    }
    void Start ()
    {
        IS_CLEAR = false;
        // 所有模组都加载完了，补上兼容模组的译文(盖掉它们初始化时写的英文)
        Compatibility.CompatLocalization.Apply();
        Compatibility.WarBoxCompatibility.FillMissingTraitIcons();
        // 所有模组都加载完了，重新接上矿场伐木场的升级链(盖掉其他模组对原版矿场升级的设置)
        EmpireCraft.Scripts.GeneralSystems.IndustryBuildingSystem.Link();
    }

    private int _backgroundCursor;
    private void Update()
    {
        EmpireCraft.Scripts.HelperFunc.FrameStamp.Current++;
        EmpireCraft.Scripts.HelperFunc.FrameStamp.MainThread = global::System.Environment.CurrentManagedThreadId;
        FrameProfiler.FrameTick();
#if !EC_SERVER
        EmpireCraft.Scripts.Diagnostics.FramePhaseProbe.MarkUpdate();
        // 一帧超过一秒时记一行停在哪(常开，见 StallWatch)
        EmpireCraft.Scripts.Diagnostics.StallWatch.FrameTick();
        // 史官写完的稿子收进来(见 HistoryScribe)
        EmpireCraft.Scripts.GeneralSystems.HistoryScribe.Tick();
        // AI 执政：到时候发问，回话收进来照办(见 AiRuler)
        EmpireCraft.Scripts.GeneralSystems.AiRuler.Tick();
        // 开盘模式的直播牌子(见 OpenBoard)
        EmpireCraft.Scripts.UI.Components.OpenBoard.Tick();
        // 召见问对：回话收进来(见 Audience)
        EmpireCraft.Scripts.GeneralSystems.Audience.Tick();
        // 自动存档还在后台写：世界暂停着，模组后台都不走，只让国界跟上镜头
        if (EmpireCraft.Scripts.Data.BackgroundSave.Tick())
        {
            if (!EmpireCraft.Scripts.Terminal.LightweightHostMode.SkipDrawing) EmpireCraft.Scripts.GeneralSystems.SmoothBorders.FrameTick();
            return;
        }
#endif
        // 增量 GC 跟不上分配时加大每帧时间片，免得整段停顿一两秒(见 GcPacing)
        EmpireCraft.Scripts.GeneralSystems.GcPacing.Tick();
        // 终端模式：给手机备状态、办手机发来的事(暂停时也走；没开时什么都不做)
        using (FrameProfiler.Measure("后台·终端")) EmpireCraft.Scripts.Terminal.TerminalHost.Tick();
        EmpireCraft.Scripts.Terminal.CoreHost.Tick();
        EmpireCraft.Scripts.Terminal.LightweightHostMode.Tick();
        if (!EmpireCraft.Scripts.Terminal.LightweightHostMode.SkipDrawing)
            using (FrameProfiler.Measure("后台·平滑国界")) EmpireCraft.Scripts.GeneralSystems.SmoothBorders.FrameTick();
        // 轻量主机模式停了画图：城乡的更新(村镇、厂区的自建)原先挂在画图钩子上，这时从这里走(见 PureMapPatch.HeadlessTick)。
        // 服务器核心接手着这一局、或世界暂停着时不走：世界没在往前走，不该有东西变
        else if (!EmpireCraft.Scripts.Terminal.CoreHost.Holding && World.world != null && !World.world.isPaused())
            EmpireCraft.Scripts.GamePatches.PureMapPatch.HeadlessTick();
        using (FrameProfiler.Measure("后台·原生植被")) EmpireCraft.Scripts.GeneralSystems.NativeVegetationScheduler.Tick();
        using (FrameProfiler.Measure("后台·纯净地图")) EmpireCraft.Scripts.GeneralSystems.PureMapMode.Tick();
        // 人物表：朝堂人物按实体同步、族谱里没有实体的人建条目(见 People)
        using (FrameProfiler.Measure("后台·人物表")) EmpireCraft.Scripts.GeneralSystems.People.Tick();
        // 纯净地图：读档后头一帧把原版城主实体转成纯数据城主(只一次，见 CityLeaders)
        EmpireCraft.Scripts.GeneralSystems.CityLeaders.TickConversion();
        // 君主改纯数据的国：同上，把原版君主实体转成纯数据君主(排在城主之后；不是纯净地图时什么都不做，见 KingdomRulers)
        EmpireCraft.Scripts.GeneralSystems.KingdomRulers.TickConversion();
        // 纯净地图：其余朝堂实体按收紧后的留存口径一次并回(排在城主、君主之后，见 CourtBodies)
        EmpireCraft.Scripts.GeneralSystems.CourtBodies.TickConversion();
        using (FrameProfiler.Measure("后台·长城")) EmpireCraft.Scripts.GeneralSystems.MapWallSystem.Tick();
        // 无人区：加载完头一帧划区、改过地形停手后重划(暂停时也做，见 WildernessSystem.Tick)
        using (FrameProfiler.Measure("后台·无人区")) EmpireCraft.Scripts.GeneralSystems.WildernessSystem.Tick();
        // 高原画笔：松手后给新画的高原铺外缘(暂停时也做)
        EmpireCraft.Scripts.GodPowers.PlateauPowers.Tick();
        // 首次引导：地图右上角的「初识帝国」(见 GuideCard)
#if !EC_SERVER
        // 刚进游戏自动打开帝国图层(只一次，见 OpeningLayer)
        EmpireCraft.Scripts.GeneralSystems.OpeningLayer.Tick();
        EmpireCraft.Scripts.UI.Guide.GuideCard.Tick();
#endif
        // 上一帧网格超限的文字在这里删减(重建当中不能改字，见 TextOverflowGuardPatch)
        EmpireCraft.Scripts.GamePatches.TextOverflowGuardPatch.Tick();
        using (FrameProfiler.Measure("后台·图层诊断")) EmpireCraft.Scripts.GeneralSystems.LayerDiagnostics.Tick();
        // 世界提示里换国名用的名表：每帧重拼几国(见 WorldLogNamePatch)
        EmpireCraft.Scripts.GamePatches.WorldLogNamePatch.NamesTick();
        // 各朝派系评议上奏：排队逐条评(见 CourtSystem)
        EmpireCraft.Scripts.GeneralSystems.CourtSystem.ProposeTick();
        using (FrameProfiler.Measure("后台·飞地补洞")) EmpireCraft.Scripts.GeneralSystems.EnclaveFill.Tick();
        // 科技回退神力：超出科技的建筑逐城分帧降级、补盖(见 TechRollbackSystem)
        EmpireCraft.Scripts.GeneralSystems.TechRollbackSystem.Tick();
        using (FrameProfiler.Measure("后台·官职清理")) EmpireCraft.Scripts.Regimes.OfficeManager.Tick();
        using (FrameProfiler.Measure("后台·和约割城")) EmpireCraft.Scripts.GeneralSystems.WarGoalSystem.Tick();
        using (FrameProfiler.Measure("后台·民族统一")) EmpireCraft.Scripts.GeneralSystems.NationalUnificationSystem.Tick();
        using (FrameProfiler.Measure("后台·人口诊断")) EmpireCraft.Scripts.GeneralSystems.PopulationRuntimeDiagnostics.Tick();
#if !EC_SERVER
        // 托管堆账：开性能诊断时每十分钟记一次各静态表大小(见 MemoryLedger)
        EmpireCraft.Scripts.Diagnostics.MemoryLedger.Tick();
#endif
        // 各后台系统按档从 FrameJobs 过，共用一份每帧预算(见 FrameJobs、SimulationFrameBudget；用户 2026-11-11 第一档③)。
        // 以前平常模式不限时、无小人模式五个系统轮流排第一
        if (!EmpireCraft.Scripts.GeneralSystems.CityPopulationSystem.AbstractPopulationEnabled)
        {
            EmpireCraft.Scripts.HelperFunc.SimulationFrameBudget.BeginFrame();
            using var normalWork = EmpireCraft.Scripts.HelperFunc.SimulationFrameBudget.Measure();
            // 全世界的年度扫描(以前挂在第一座城的更新里，见 WorldYearlyScans)：排在别的后台活前头，跑重了的那一帧后面的低档先让
            using (FrameProfiler.Measure("后台·年度扫描")) EmpireCraft.Scripts.GeneralSystems.WorldYearlyScans.Tick();
            DecisionSystem.Tick();
            // 战略调度暂停时也要走(剧本进世界后的安排，见 WorldMapScenario.TickAfterLoad)：不进队列
            EmpireCraftStrategicScheduler.Tick();
            EmpireCraft.Scripts.HelperFunc.FrameJobs.Run("后台·人口", EmpireCraft.Scripts.HelperFunc.FrameJobs.Priority.Normal,
                EmpireCraft.Scripts.GeneralSystems.CityPopulationSystem.Tick);
            EmpireCraft.Scripts.HelperFunc.FrameJobs.Run("后台·牧业", EmpireCraft.Scripts.HelperFunc.FrameJobs.Priority.Low,
                EmpireCraft.Scripts.GeneralSystems.AnimalHusbandrySystem.Tick);
            EmpireCraft.Scripts.HelperFunc.FrameJobs.Run("后台·野生清理", EmpireCraft.Scripts.HelperFunc.FrameJobs.Priority.Low,
                EmpireCraft.Scripts.GamePatches.NoCommonersPatch.CullExcessWild);
            return;
        }
        if (World.world == null || !Config.game_loaded || Config.paused || SmoothLoader.isLoading()) return;
        EmpireCraft.Scripts.HelperFunc.SimulationFrameBudget.BeginFrame();
        using var frameWork = EmpireCraft.Scripts.HelperFunc.SimulationFrameBudget.Measure();
        // 军团战线排最前：行军每帧都要走，月度结算自带每帧 3 毫秒的切片；不进队列，但时间记进共享预算，后面的低档会让
        using (FrameProfiler.Measure("后台·军团战线")) EmpireCraft.Scripts.GeneralSystems.CorpsSystem.Update();
        using (FrameProfiler.Measure("后台·年度扫描")) EmpireCraft.Scripts.GeneralSystems.WorldYearlyScans.Tick();
        DecisionSystem.Tick();
        EmpireCraft.Scripts.HelperFunc.FrameJobs.Run("后台·战略调度", EmpireCraft.Scripts.HelperFunc.FrameJobs.Priority.High,
            EmpireCraftStrategicScheduler.Tick);
        bool populationRan = EmpireCraft.Scripts.HelperFunc.FrameJobs.Run("后台·人口", EmpireCraft.Scripts.HelperFunc.FrameJobs.Priority.Normal,
            EmpireCraft.Scripts.GeneralSystems.CityPopulationSystem.Tick);
        EmpireCraft.Scripts.HelperFunc.FrameJobs.Run("后台·理念接触", EmpireCraft.Scripts.HelperFunc.FrameJobs.Priority.Low,
            EmpireCraft.Scripts.GeneralSystems.IdeologyPopulationSystem.TickContact);
        EmpireCraft.Scripts.HelperFunc.FrameJobs.Run("后台·牧业", EmpireCraft.Scripts.HelperFunc.FrameJobs.Priority.Low,
            EmpireCraft.Scripts.GeneralSystems.AnimalHusbandrySystem.Tick);
        EmpireCraft.Scripts.HelperFunc.FrameJobs.Run("后台·野生清理", EmpireCraft.Scripts.HelperFunc.FrameJobs.Priority.Low,
            EmpireCraft.Scripts.GamePatches.NoCommonersPatch.CullExcessWild);
        if (EmpireCraft.Scripts.GeneralSystems.TitleAffinitySystem.Rebuilding)
            // 自带每帧 1 毫秒的切片，不进低档队列：打仗时低档几秒才轮到一回，几十片要拖上一两分钟，一直照旧表答
            using (FrameProfiler.Measure("后台·法理交界")) EmpireCraft.Scripts.GeneralSystems.TitleAffinitySystem.Tick();
        // 人口这一帧没轮上：月结照走(时间片在 TickFolds 里；以前战略调度一次就用光慢帧预算，人口五帧才轮一次，全图月结一遍要十三四年)
        if (!populationRan)
            using (FrameProfiler.Measure("后台·人口")) EmpireCraft.Scripts.GeneralSystems.CityPopulationSystem.TickFoldsOnly();
    }

    // 排在各模组的 Update、协程之后(见 StableFrameRate.Tick)
    private void LateUpdate()
    {
#if !EC_SERVER
        EmpireCraft.Scripts.Diagnostics.FramePhaseProbe.MarkLateUpdate();
#endif
        EmpireCraft.Scripts.GeneralSystems.StableFrameRate.Tick();
    }

    private void OnDisable()
    {
        EmpireCraft.Scripts.Data.BackgroundSave.Finish();
#if !EC_SERVER
        EmpireCraft.Scripts.Diagnostics.StallWatch.Stop();
#endif
        EmpireCraft.Scripts.Terminal.CoreHost.Shutdown();
        EmpireCraft.Scripts.Terminal.LightweightHostMode.Restore();
    }

    public GameObject GetGameObject()
    {
        return _modObject;
    }
    public string GetUrl()
    {
        return "https://github.com/ZhaoyuZhang101/EmpireCraft";
    }

    // 加载器在 OnLoad 之前已经把 Locales 下的文字表全读过一遍(见 ModCompileLoadService.LoadLocales)，再读一遍内容一模一样，
    // 白花时间，还往日志里写一千多行。只有加载器没读到的(老版本不读子目录)才自己补；重载时表可能改过，照旧全读
    private static bool AlreadyLoaded(string csv)
    {
        string key = File.ReadLines(csv).Skip(1).Select(line => line.Split(',')[0]).FirstOrDefault(cell => cell.Length > 0);
        return key != null && LM.Has(key);
    }

    private static void LoadTable(string csv, bool reload)
    {
        if (reload || !File.Exists(csv) || !AlreadyLoaded(csv)) LM.LoadLocales(csv);
    }

    // 一个目录里的表是一起读的，看头一张就知道
    private static void LoadTables(IEnumerable<string> tables, bool reload)
    {
        bool first = true;
        foreach (string csv in tables)
        {
            string header = File.ReadLines(csv).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(header) || !header.Contains(',')) continue;
            if (first && !reload && AlreadyLoaded(csv)) return;
            first = false;
            LM.LoadLocales(csv);
        }
    }

    public void LoadCultureNameTemplate(bool reload = false)
    {
        // 所有 Culture_* 文件夹都加载(不只是物种映射里用到的)，新加的文化文件夹放进来就生效
        string culturesRoot = Path.Combine(_declare.FolderPath, "Locales", "Cultures");
        IEnumerable<string> cultureNames = Directory.Exists(culturesRoot)
            ? Directory.EnumerateDirectories(culturesRoot, "Culture_*").Select(dir => Path.GetFileName(dir).Substring("Culture_".Length))
            : ConfigData.speciesCulturePair.Values.Distinct();
        foreach (string cultureName in cultureNames)
        {
            string culturesPath = Path.Combine(_declare.FolderPath, "Locales", "Cultures", $"Culture_{cultureName}");
            if (!Directory.Exists(culturesPath))
            {
                continue; // 这个文化没有文件夹，别影响后面的文化
            }
            LoadTables(Directory.EnumerateFiles(culturesPath, "*.csv", SearchOption.AllDirectories), reload);
            LogService.LogInfo("Add culture template: " + cultureName);
        }
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "Cultures", "YearName1.csv"), reload);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "Cultures", "YearName2.csv"), reload);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "Cultures", "MiaoHaoPrefixes.csv"), reload);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "Cultures", "MiaoHaoSuffixes.csv"), reload);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "Cultures", "ShiHao.csv"), reload);
        // 通用政党命名词库(文化没有单独配置某个理念的党名时使用)
        string partyNamesPath = Path.Combine(_declare.FolderPath, "Locales", "Cultures", "PartyNames");
        if (Directory.Exists(partyNamesPath))
            LoadTables(Directory.EnumerateFiles(partyNamesPath, "*.csv"), reload);
        // 通用书名词库(时代名著、普通书的固定书名/模板/词语；文化没单独配置时使用)
        string bookNamesPath = Path.Combine(_declare.FolderPath, "Locales", "Cultures", "Books");
        if (Directory.Exists(bookNamesPath))
            LoadTables(Directory.EnumerateFiles(bookNamesPath, "*.csv"), reload);
        LogService.LogInfo("add year name template");
        LogService.LogInfo("加载谥号模板");
        LogService.LogInfo("加载庙号模板");
    }

    public void OnLoad(ModDeclare modDeclare, GameObject gameObject)
    {
        StartupClock.Begin();
        AncientWarfareIsolation.CaptureOriginalCallbacks();
        _declare = modDeclare;
        // 运行时写的文件一律不放模组目录：加载器拿目录里最新的文件时间判断源码改没改，
        // 以前性能日志写在这里，每玩一次下回启动就要把全部源码重新编译一遍
        PerformanceTraceFile.Configure(Application.persistentDataPath);
        _modObject = gameObject;
        EmpireCraftDebugProbe.Initialize();
        OnomasticsHelper.PreloadCultureFilesAsync();
        Config.isEditor = true; // Set this to true if you want to enable editor mode for your mod
        LogService.LogInfo("EmpireCraft Load Finished！！");
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "PeeragesLevelNames.csv"), false);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "HonoraryOfficial.csv"), false);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "MeritLevel.csv"), false);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "OfficialRanks.csv"), false);
        //加载文化名称模板
        LoadCultureNameTemplate();
        // 韩语界面：名字词库按繁体抄给韩语(见 KoreanDisplayPatch)，要赶在应用语言表之前
        KoreanDisplayPatch.PrepareIfKorean();
        LM.ApplyLocale(); // Apply the loaded locales to the game
        StartupClock.Lap("文字表");
        Type[] types = Assembly.GetExecutingAssembly().GetTypes();
        foreach (Type type in types)
        {
            if (type.GetInterface(nameof(GamePatch)) != null)
            {
                try
                {
                    GamePatch patch = (GamePatch)type.GetConstructor(new Type[] { })?.Invoke(new object[] { });
                    if (patch != null)
                    {
                        patch.declare = _declare;
                        patch.Initialize();
                    }
                }
                catch (Exception e)
                {
                    LogService.LogWarning("Failed to initialize patch: " + type.Name);
                    LogService.LogWarning(e.ToString());
                }
            }
        }
        StartupClock.Lap("补丁");
        // 易俗按钮逐项读取文化配置；必须先读文化，不能只生成范围开关、漏掉全部文化笔刷。
        OnomasticsRule.ReadSetting();
        // 高原三种地面格：读档、生成地图前就要在原版地块库里；也要赶在 LoadUI 前，
        // 高原画笔的神力在建按钮时才注册，地面格还没有就注册不上，按钮点了报空引用
        EmpireCraft.Scripts.GeneralSystems.PlateauTerrain.Register();
        StartupClock.Lap("文化规则");
        LoadUI();
        StartupClock.Lap("界面收尾");
        prefab_library = new GameObject("PrefabLibrary").transform;
        prefab_library.SetParent(transform);
        modConfig = LoadSettings();
        // 新版加载器读配置只还原值、不调用回调；IConfigurable 自行管理的配置必须主动应用。
        // 否则界面显示开启，PURE_MAP_MODE 等运行标记仍是默认值，建筑和人物继续显示。
        // 旧版与手机版加载器没有 ApplyCallbacks(读配置时已自己调回调)，按反射找，找不到就跳过，免得编不过
        typeof(ModConfig).GetMethod("ApplyCallbacks", Type.EmptyTypes)?.Invoke(modConfig, null);
        LogService.LogInfo($"[EmpireCraft][配置] 启动设置已应用：纯净地图={PURE_MAP_MODE}，高人口优化={PERFORMANCE_HIGH_POPULATION_MODE}");
        StartupClock.Lap("设置");
        LogService.LogInfo("加载帝国模组更多世界提示");
        EmpireCraftWorldLogLibrary.init();
        EmpireCraftWorldLawGroupLibrary.init();
        EmpireCraftWorldLawLibrary.init();
        EmpireCraftNamePlateLibrary.init();
        EmpireCraftActorTraitLibrary.init();
        EmpireCraft.Scripts.UI.Components.HiResIconFilter.Apply();
        EmpireCraftMetaTypeLibrary.init();
        EmpireCraftHistoryDataLibrary.init();
        EmpireCraftActorTraitGroupLibrary.init();
        EmpireCraftTooltipLibrary.init();
        EmpireCraftOpinionAddition.init();
        EmpireCraftPlotsAddition.init();
        // 上下文版谋划(谋划按人记，见 DecisionSystem.Schemes.cs)：勤王三项、君主外交三项(宣战、攻方议和、退盟)
        EmpireCraft.Scripts.GeneralSystems.MemberWarAid.Register();
        DiplomacySchemes.Register();
        EmpireCraftQuantumSpriteLibrary.init();
        EmpireCraftBehaviourTaskLibrary.init();
        EmpireCraftHotKeyLibrary.init();
        EmpireCraftLoyaltyLibrary.init();
        EmpireCraftBuildingLibrary.init();
#if !EC_SERVER
        EmpireCraft.Scripts.GeneralSystems.BookTypeRules.Register();
#endif
        EmpireCraftWarshipLibrary.init();
        StartupClock.Lap("内容登记");
        RegimeManager.init();
        // 政体的国家类别、官名文本(各政体目录下的 OfficialType.csv，如"侯国""公国""国")在 RegimeManager.init 里才读，
        // 上面那次 ApplyLocale 之后读的文本要再应用一次，否则国名后缀显示成 ZhouFeudalism_hou 这样的键名
        LM.ApplyLocale();
        StartupClock.Lap("政体与制度");
        FactionManager.init();
        StartupClock.Lap("派系与诉求");
        EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.init();
        EMPIRE_MANAGER = new EmpireManager();
        KINGDOM_TITLE_MANAGER = new KingdomTitleManager();
        string parentFolder = Directory.GetParent(_declare.FolderPath)?.FullName;
        if (parentFolder != null)
        {
            string path = Path.Combine(parentFolder, "CultureSpeciesPairPlayerConfig.json");
            if (File.Exists(path))
            {
                // 玩家配置只覆盖它写到的物种；没写到的(比如新版本加的物种)沿用默认映射，
                // 否则会一律落到 GetCultureFromSpecies 的兜底文化，凭空冒出玩家没放过的文化。
                string content = File.ReadAllText(path);
                var playerPairs = JsonConvert.DeserializeObject<Dictionary<string, string>>(content);
                if (playerPairs != null)
                {
                    // 旧版本把酸液绅士的物种 id 拼错成了 civ_acid_sentleman，迁移到真实 id
                    if (playerPairs.TryGetValue("civ_acid_sentleman", out string acidCulture))
                    {
                        playerPairs.Remove("civ_acid_sentleman");
                        if (!playerPairs.ContainsKey("civ_acid_gentleman"))
                            playerPairs["civ_acid_gentleman"] = acidCulture;
                    }
                    foreach (KeyValuePair<string, string> pair in playerPairs)
                        ConfigData.speciesCulturePair[pair.Key] = pair.Value;
                }
            }
            else
            {
                LogService.LogInfo("用户文化配置不存在，启用默认配置");
            }
        }
        AncientWarfareIsolation.EnableWhenAvailable();
        // 在线更新只是附带功能：初始化出错(手机版网络库不全之类)不能拖垮整个模组加载
        try
        {
            EmpireCraftUpdateService.Initialize();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 在线更新初始化失败，跳过: {exception.Message}");
        }
        StartupClock.Finish(_declare.UID);
    }

    public void LoadUI()
    {
        MainTab.Init();
        LogService.LogInfo("EmpireCraftUI Load Finish！！");
    }


    public void Reload()
    {
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "PeeragesLevelNames.csv"), true);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "HonoraryOfficial.csv"), true);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "MeritLevel.csv"), true);
        LoadTable(Path.Combine(_declare.FolderPath, "Locales", "OfficialRanks.csv"), true);
        LoadCultureNameTemplate(true);
        LM.ApplyLocale();
        FactionManager.ConvertToObjectFromFactionType();
        LogService.LogInfo("EmpireCraft Reload Finish！！");
        // You can reload your mod here, such as reloading configs, reloading UI, etc.
    }

    public string GetLocaleFilesDirectory(ModDeclare pModDeclare)
    {
        return pModDeclare.FolderPath + "/Locales/"; // Return the directory where your mod's locale files are located
    }

    // 玩家的设置(用户 2026-10-27 转玩家反馈"每次模组更新都会导致设置重置")：以前直接读写模组目录里的 default_config.json，
    // 玩家改的设置存进了模组自带的默认文件，一更新(在线更新、创意工坊、手动覆盖)就被新版的默认值盖掉。现在照加载器的规矩：
    // 玩家的设置存在游戏存档目录的 mods_config/<模组 UID>.config，不随模组更新；default_config.json 只当设置项与默认值，
    // 读的时候合并(新加的设置项用默认值，删掉的去掉)。
    // 头一回(还没有 mods_config 文件)从旧设置迁过来：在线更新刚换下的旧版备份里的 default_config.json(更新时整个换掉了，
    // 备份要等这次启动稍后才清掉，见 EmpireCraftUpdateService.ReplacedConfigPath)；没有就用模组目录里的(没换过的、从 git 拉的，
    // 里面就是玩家的设置)。加载器没有合并接口(旧版、手机版)的照旧读写 default_config.json
    private static ModConfig LoadSettings()
    {
        string defaults = Path.Combine(_declare.FolderPath, "default_config.json");
        MethodInfo merge = typeof(ModConfig).GetMethod("MergeWith", new[] { typeof(ModConfig) });
        string folder = ModsConfigFolder();
        if (merge == null || string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(_declare.UID))
            return new ModConfig(defaults, true);
        try
        {
            string user = Path.Combine(folder, _declare.UID + ".config");
            if (!File.Exists(user))
            {
                string legacy = EmpireCraftUpdateService.ReplacedConfigPath() ?? defaults;
                Directory.CreateDirectory(folder);
                if (File.Exists(legacy)) File.Copy(legacy, user);
                LogService.LogInfo($"[EmpireCraft][配置] 设置改存到 {user}，从 {legacy} 迁入");
            }
            var config = new ModConfig(user, true);
            if (File.Exists(defaults)) merge.Invoke(config, new object[] { new ModConfig(defaults, true) });
            config.Save();
            return config;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][配置] 读取玩家设置失败，改用模组目录里的: {exception.Message}");
            return new ModConfig(defaults, true);
        }
    }

    // 加载器存各模组设置的目录(NeoModLoader.constants.Paths.ModsConfigPath；按名字找，手机版没有就用存档目录下的 mods_config)
    internal static string ModsConfigFolder()
    {
        try
        {
            object path = Type.GetType("NeoModLoader.constants.Paths, NeoModLoader")?.GetField("ModsConfigPath")?.GetValue(null);
            if (path is string found && !string.IsNullOrEmpty(found)) return found;
        }
        catch
        {
            // 按名字找不到就用下面的
        }
        return Path.Combine(Application.persistentDataPath, "mods_config");
    }

    public ModConfig GetConfig()
    {
        return modConfig;
    }
}
