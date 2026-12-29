using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.System;

/// <summary>
/// Keeps EmpireCraft strategy work responsive without taking over WorldBox's
/// simulation loop. Work is round-robin, time-budgeted, and never fully starved.
/// </summary>
public static class EmpireCraftStrategicScheduler
{
    private sealed class KingdomScheduleState
    {
        public double LastStrategicWorldTime = -1d;
        public float NextMembershipCheck;
        public float NextFactionTick;
        public double LastFactionTick = -1d;
        public int MonthlyPhase = -1;
    }

    private sealed class EmpireScheduleState
    {
        public double LastStrategicWorldTime = -1d;
        public long EmperorId = -1L;
    }

    private static readonly Dictionary<long, KingdomScheduleState> KingdomStates = new();
    private static readonly Dictionary<long, EmpireScheduleState> EmpireStates = new();
    private static readonly Dictionary<long, float> FaultRetryTimes = new();
    private static readonly EmpireCraftKingdomBehCheckTemporaryFaction TemporaryFactionCheck = new();
    private static readonly EmpireCraftKingdomBehCheckPlots PlotCheck = new();
    private static readonly EmpireCraftKingdomBehCheckKingdomType KingdomTypeCheck = new();
    private static readonly EmpireCraftKingdomBehCheckReligionKingdom ReligionKingdomCheck = new();
    private static MapBox _boundWorld;
    private static int _kingdomCursor;
    private static int _empireCursor;
    private static float _nextCompatibilityRefresh;
    private static float _nextStatePrune;

    public static void Tick()
    {
        MapBox currentWorld = World.world;
        if (currentWorld == null || !Config.game_loaded || SmoothLoader.isLoading()) return;
        if (!ReferenceEquals(_boundWorld, currentWorld)) Reset(currentWorld);
        // 世界地图剧本进世界后的安排(行政区、多京、殖民地、兵力、名人……)，等各国的城表就绪再做(见 WorldMapScenario.TickAfterLoad)；
        // 加载界面等它做完才揭开，暂停着也照做
        using (FrameProfiler.Measure("剧本·进世界安排")) EmpireCraft.Scripts.GeneralSystems.WorldMap.WorldMapScenario.TickAfterLoad();
        // 进世界安排做完以前(盖房补粮要走几百帧，见 WorldMapScenario.AfterLoadPending，有上限不会一直等)各国不动：以前这几百帧里
        // 帝国按王国法理自己先划了省(用户 2026-12-20 盛唐开局图上是"巴蜀道""广西道")，剧本写的分道一个没设成，孤城并省也没跑
        if (EmpireCraft.Scripts.GeneralSystems.WorldMap.WorldMapScenario.AfterLoadPending) return;
        if (Config.paused) return;
        // 自定剧本的剧情事件(每年查一次，见 ScenarioEventSystem)
        using (FrameProfiler.Measure("剧情事件")) EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.Tick();
        // 读档后第 1、6、12、36 个月对一次帝国的账(见 EmpireLossDiagnostics)，平时第一行就返回
        EmpireCraft.Scripts.Diagnostics.EmpireLossDiagnostics.Tick();
        // 计时标签都是字面量(不每帧拼字符串)；路网、行政控制力、文化辐射、地方稳定与财政在各自里面计时
        // 下面各子系统按档从 FrameJobs 过(月结中档，年结与杂活低档)：到期那一帧照旧整批结，几个撞在同一帧时一帧一个往后排，
        // 至多顺延半秒(中档)、三秒(低档)。计时标签照旧(字面量，不每帧拼字)；自己里面分段计时的不再套一层
        FrameJobs.Run("国家移民与空城安置", FrameJobs.Priority.Low, StateSettlementSystem.Tick);
        // 路网规划、修路养路(自己按真实时间与游戏月份限频，见 RoadNetwork、RoadBuildingSystem)
        FrameJobs.Run("路网", FrameJobs.Priority.Low, RoadNetwork.Tick, measure: false);
        FrameJobs.Run("皇帝出行", FrameJobs.Priority.Normal, EmperorTourSystem.Tick);
        FrameJobs.Run("宗室·生老病死", FrameJobs.Priority.Normal, RoyalHouseSystem.Tick);
        FrameJobs.Run("饥荒动荡", FrameJobs.Priority.Normal, FamineUnrestSystem.Tick);
        // 末世民变流窜：弃城、突围、据城称王(每月，见 RovingBands)
        FrameJobs.Run("流寇", FrameJobs.Priority.Normal, RovingBands.Tick);
        // 大疫：起疫、沿官道和行军传开(每月，见 EpidemicSystem)
        FrameJobs.Run("大疫", FrameJobs.Priority.Normal, EpidemicSystem.Tick);
        // 矿监税使收税、罢市；海寇造船、分据点、出海劫掠、被剿(每月，见 MiningCommissioners、PirateSystem)
        FrameJobs.Run("矿监与海寇", FrameJobs.Priority.Normal, () =>
        {
            MiningCommissioners.Tick();
            PirateSystem.Tick();
        });
        FrameJobs.Run("天下大势", FrameJobs.Priority.Normal, UnificationSystem.Tick);
        // 本土帝国抵御异族入侵：号召同族来援(每月，见 NativeDefenseSystem)
        FrameJobs.Run("御侮", FrameJobs.Priority.Normal, NativeDefenseSystem.Tick);
        // 异族王朝解体后共立前朝宗室、义帝的收场(每月，见 RighteousEmperor)
        FrameJobs.Run("义帝", FrameJobs.Priority.Normal, RighteousEmperor.Tick);
        // 傀儡随主国参战、流亡政府换东道国与还都(每月，见 PuppetStateSystem、ExileGovernmentSystem)；
        // 近代占领他国：军管满一年的交给这一片的傀儡、议和割给傀儡的城(见 OccupationPuppetSystem)
        FrameJobs.Run("傀儡与流亡政府", FrameJobs.Priority.Normal, () =>
        {
            PuppetStateSystem.Tick();
            ExileGovernmentSystem.Tick();
            OccupationPuppetSystem.Tick();
        });
        // 异族之地：年度扫描、正统跌破五十时镇压或自立(见 ForeignLandSystem)
        FrameJobs.Run("异族之地", FrameJobs.Priority.Low, ForeignLandSystem.Tick);
        // 独立的游牧国换君后诸子分帐(见 NomadAppanageSystem)
        FrameJobs.Run("游牧分帐", FrameJobs.Priority.Low, NomadAppanageSystem.Tick, measure: false);
        // 牙帐四季转场、草场消长、牙帐遭袭、举国西迁(每月，各国排队，见 NomadCampSystem)
        FrameJobs.Run("游牧转场", FrameJobs.Priority.Low, NomadCampSystem.Tick);
        // 一两城的小国被大国包着、国力悬殊时称臣(每年，见 SmallStateSubmissionSystem)
        FrameJobs.Run("小国归附", FrameJobs.Priority.Low, SmallStateSubmissionSystem.Tick);
        // 整片被宗主一家围住的朝贡国、附庸纳土并入(每年，见 EnclosedSubjects)
        FrameJobs.Run("被围从属国", FrameJobs.Priority.Low, EnclosedSubjects.Tick);
        // 高寒高原之国看正统与门户来朝(每年，见 PlateauTributary)
        FrameJobs.Run("高原来朝", FrameJobs.Priority.Low, PlateauTributary.Tick);
        // 城易主后与本土隔断的城当场定归属(每帧至多一国，见 RealmContinuity)
        FrameJobs.Run("版图连片", FrameJobs.Priority.Normal, RealmContinuity.Tick);
        FrameJobs.Run("飞地年度维护", FrameJobs.Priority.Low, ExclaveMaintenanceSystem.Tick);
        // 断了补给的孤城开城归降(每月，每帧至多一国，见 FrontSystem.CutOff)
        FrameJobs.Run("孤城归降", FrameJobs.Priority.Low, FrontSystem.CutOffTick);
        FrameJobs.Run("行政控制力", FrameJobs.Priority.Low, AdministrativeControlSystem.Tick, measure: false);
        // 水土：游牧离草、定居入草(每帧至多一个政权，一年一次，见 ShuiTuSystem)
        FrameJobs.Run("水土", FrameJobs.Priority.Low, ShuiTuSystem.Tick, measure: false);
        // 通达层：城与城之间走多远(快照分帧、计算在后台线程，见 ConnectivitySystem)；教化接着用它的城际图
        FrameJobs.Run("通达层", FrameJobs.Priority.Low, ConnectivitySystem.Tick, measure: false);
        FrameJobs.Run("文化辐射", FrameJobs.Priority.Low, CultureRadiation.Tick, measure: false);
        FrameJobs.Run("地方稳定与财政", FrameJobs.Priority.Normal, CityStabilitySystem.Tick, measure: false);
        // 按粮食定人口：每年分帧算一轮各城的上限倍数(见 LandGrainSystem)
        FrameJobs.Run("粮食人口", FrameJobs.Priority.Low, LandGrainSystem.Tick);
        // 府库积压：每年一次国库、城库余钱折损(见 TreasuryHoardSystem)
        FrameJobs.Run("府库积压", FrameJobs.Priority.Low, TreasuryHoardSystem.Tick);
        // 穿越政体：元老院席位继承、执委会主席改选、阶段、出版指导小组(每年一次，见 TransmigrantSystem)
        FrameJobs.Run("穿越政体", FrameJobs.Priority.Low, TransmigrantSystem.Tick);
        // 殖民：海外城编入殖民地、总督任期、解送分红、离心独立、殖民船(每年一次分帧，见 ColonySystem)
        FrameJobs.Run("殖民", FrameJobs.Priority.Low, ColonySystem.Tick);
        // 商号、公司：不在帝国里的王国每年对一遍账(帝国的在 ConstitutionalEconomySystem 里，见 CompanySystem.TickKingdoms)
        FrameJobs.Run("商号", FrameJobs.Priority.Low, CompanySystem.TickKingdoms);
        // 商品市场：各城记账、市场结算、市场间贸易、关税同盟(每年一次分帧，见 CommodityMarketSystem)
        FrameJobs.Run("商品市场", FrameJobs.Priority.Low, CommodityMarketSystem.Tick);
        FrameJobs.Run("帝国改划", FrameJobs.Priority.Low, AdministrationReorganizationSystem.Tick);
        // 内帑：年例、皇庄收租(每月一回，只算有人亲自掌着的，见 PrivyPurse)
        FrameJobs.Run("列国账", FrameJobs.Priority.Low, RealmLedger.Tick);
        FrameJobs.Run("内帑", FrameJobs.Priority.Low, PrivyPurse.Tick);

        float realtime = Time.realtimeSinceStartup;
        if (realtime >= _nextCompatibilityRefresh)
        {
            AncientWarfareCompatibility.Refresh();
            _nextCompatibilityRefresh = realtime + 0.5f;
        }

        int population = currentWorld.units?.Count ?? 0;
        double frameMilliseconds = Math.Max(0d, Time.unscaledDeltaTime * 1000d);
        double elapsedSeconds = Math.Max(0d, Time.unscaledDeltaTime);
        double budgetMilliseconds = EmpireCraftFrameSchedulingRules.ResolveBudgetMilliseconds(
            ModClass.PERFORMANCE_HIGH_POPULATION_MODE, ModClass.PERFORMANCE_ADAPTIVE_THROUGHPUT_MODE,
            population, frameMilliseconds);
        int maximumKingdoms = EmpireCraftFrameSchedulingRules.ResolveMaximumKingdoms(
            ModClass.PERFORMANCE_HIGH_POPULATION_MODE, ModClass.PERFORMANCE_ADAPTIVE_THROUGHPUT_MODE,
            population);
        int maximumEmpires = EmpireCraftFrameSchedulingRules.ResolveMaximumEmpires(
            ModClass.PERFORMANCE_ADAPTIVE_THROUGHPUT_MODE, population);

        var kingdomManager = currentWorld.kingdoms;
        kingdomManager?.checkLists();
        IList<Kingdom> kingdoms = kingdomManager?.list;
        var empireManager = ModClass.EMPIRE_MANAGER;
        // 每月整理一次帝国存续：没有领土的帝国就此解散(见 EmpireManager.CheckLiveness)；放在取帝国列表之前
        using (FrameProfiler.Measure("帝国存续")) empireManager?.CheckLiveness();
        // 分裂进程每月推进一次：化解、预警期满割据、割据期满破局、争位之战满五年(自带月度计时，见 SchismSystem)
        using (FrameProfiler.Measure("分裂进程")) SchismSystem.Tick();
        empireManager?.checkLists();
        IList<Empire> empires = empireManager?.list;

        int kingdomCount = kingdoms?.Count ?? 0;
        int empireCount = empires?.Count ?? 0;
        if (realtime >= _nextStatePrune)
        {
            PruneStaleStates(kingdoms, empires);
            _nextStatePrune = realtime + 10f;
        }

        maximumKingdoms = Math.Min(kingdomCount, maximumKingdoms);
        maximumEmpires = Math.Min(empireCount, maximumEmpires);
        int minimumKingdoms = ModClass.PERFORMANCE_ADAPTIVE_THROUGHPUT_MODE
            ? EmpireCraftFrameSchedulingRules.ResolveMinimumItemsForSweep(kingdomCount, elapsedSeconds,
                EmpireCraftFrameSchedulingRules.KingdomSweepTargetSeconds, 64)
            : Math.Min(1, kingdomCount);
        int minimumEmpires = ModClass.PERFORMANCE_ADAPTIVE_THROUGHPUT_MODE
            ? EmpireCraftFrameSchedulingRules.ResolveMinimumItemsForSweep(empireCount, elapsedSeconds,
                EmpireCraftFrameSchedulingRules.EmpireSweepTargetSeconds, 32)
            : Math.Min(1, empireCount);
        maximumKingdoms = Math.Max(maximumKingdoms, minimumKingdoms);
        maximumEmpires = Math.Max(maximumEmpires, minimumEmpires);
        long started = Stopwatch.GetTimestamp();

        // Titles are internally sliced. Calling once per render frame avoids a full
        // title scan on every physics tick.
        using (FrameProfiler.Measure("头衔管理")) ModClass.KINGDOM_TITLE_MANAGER?.update(0f);

        // 预算用光了也至少过这么几个(ForcedEmpiresPerFrame、ForcedKingdomsPerFrame)：前面的子系统、军团用光了预算时，
        // 帝国与王国也不至于一帧一个都轮不上(平常模式以前不受预算管，现在受管，见 FrameJobs)。
        // 2026-11-24 群友"11/5 那版更流畅，之后越来越卡"：以前这个不看预算的量是 minimum——按"两秒轮完一遍"照帧时长折出来的，
        // 三百国、一帧 100 毫秒就是 15 国，帧越慢硬干得越多(上限 64 国、32 个帝国)。现在不看预算的只留一两个，其余照旧看预算
        // 落后了才追：上一遍轮完已经是 SweepDeadlineMonths 个游戏月以前，这一帧就照 minimum 硬干(见 Behind)。
        // 没落后时帧再慢也不加码；只有真的积压了才加，赶上了又放回去——以前是帧一慢就加，不管欠没欠
        // 落后时至少要过多少，另按世界走多快算(见 WorldPace.DuePerFrame)：minimum 是"两个真实秒过一遍"，
        // 世界走得快时两个真实秒是好几个月、好几年(2026-12-17 x50 时寻常国家近二十年才轮完一遍)
        _kingdomsBehind = Behind(ref _kingdomSweepAt);
        bool empiresBehind = Behind(ref _empireSweepAt);
        _majorsBehind = Behind(ref _majorSweepAt);
        if (_kingdomsBehind) minimumKingdoms = Math.Max(minimumKingdoms, Math.Min(64, WorldPace.DuePerFrame(kingdomCount, CatchUpMonths)));
        if (empiresBehind) minimumEmpires = Math.Max(minimumEmpires, Math.Min(32, WorldPace.DuePerFrame(empireCount, CatchUpMonths)));
        // 独立核心没有画面要顾，硬干的不限时(照旧)
        double behindMilliseconds = SimulationFrameBudget.ServerMilliseconds.HasValue ? double.PositiveInfinity : BehindMilliseconds * WorldPace.Rush;
        int forcedEmpires = empiresBehind ? minimumEmpires : Math.Min(minimumEmpires, ForcedEmpiresPerFrame);
        int forcedKingdoms = _kingdomsBehind ? minimumKingdoms : Math.Min(minimumKingdoms, ForcedKingdomsPerFrame);
        // 排着的帝国年结每帧做几项(见 ConstitutionalEconomySystem.TickYears)
        ConstitutionalEconomySystem.TickYears();
        CliqueSystem.TickYears();
        int processedEmpires = 0;
        long sweepStarted = Stopwatch.GetTimestamp();
        // 落后了硬干的也有个限：至少过 floor 个，过了这个数就不超过 behindMilliseconds
        bool Forced(int done, int forced, int floor) =>
            done < forced && (done < floor || ElapsedMilliseconds(sweepStarted) < behindMilliseconds);
        do
        {
            if (!Forced(processedEmpires, forcedEmpires, ForcedEmpiresPerFrame) && !SimulationFrameBudget.HasTime ||
                !ProcessNextEmpire(realtime, empires)) break;
            processedEmpires++;
        }
        while ((Forced(processedEmpires, forcedEmpires, ForcedEmpiresPerFrame) || SimulationFrameBudget.HasTime) && EmpireCraftFrameSchedulingRules.CanContinue(
            processedEmpires, minimumEmpires, maximumEmpires, ElapsedMilliseconds(started), Math.Max(MinimumEmpireBudgetMilliseconds,
                budgetMilliseconds * EmpireBudgetShare)));

        // 重要的国家先过一遍(见 RealmPriority)：每帧至少 MinMajorsPerFrame 国，有预算就接着，一帧至多把名单过一轮；下面轮转时跳过它们
        IReadOnlyList<Kingdom> majors = RealmPriority.Majors;
        int forcedMajors = _majorsBehind ? Math.Max(MinMajorsPerFrame, WorldPace.DuePerFrame(majors.Count, CatchUpMonths)) : MinMajorsPerFrame;
        sweepStarted = Stopwatch.GetTimestamp();
        for (int done = 0; done < majors.Count && (Forced(done, forcedMajors, MinMajorsPerFrame) || SimulationFrameBudget.HasTime); done++)
        {
            if (_majorCursor >= majors.Count)
            {
                _majorCursor = 0;
                _majorSweepAt = World.world.getCurWorldTime();
            }
            ProcessKingdom(realtime, majors[_majorCursor++], true);
        }

        int processed = 0;
        sweepStarted = Stopwatch.GetTimestamp();
        do
        {
            if (!Forced(processed, forcedKingdoms, ForcedKingdomsPerFrame) && !SimulationFrameBudget.HasTime ||
                !ProcessNextKingdom(realtime, kingdoms)) break;
            processed++;
        }
        while ((Forced(processed, forcedKingdoms, ForcedKingdomsPerFrame) || SimulationFrameBudget.HasTime) && EmpireCraftFrameSchedulingRules.CanContinue(
            processed, minimumKingdoms, maximumKingdoms, ElapsedMilliseconds(started), budgetMilliseconds));
    }

    public static void Reset()
    {
        Reset(World.world);
    }

    private static void Reset(MapBox world)
    {
        StateSettlementSystem.ResetWorldState();
        ConstitutionalEconomySystem.ResetWorldState();
        GovernmentForm.ResetWorldState();
        CliqueSystem.ResetWorldState();
        CityStabilitySystem.ResetWorldState();
        AdministrationReorganizationSystem.ResetWorldState();
        _boundWorld = world;
        _kingdomCursor = 0;
        _empireCursor = 0;
        _kingdomSweepAt = _empireSweepAt = _majorSweepAt = -1d;
        _kingdomsBehind = _majorsBehind = false;
        _nextCompatibilityRefresh = 0f;
        _nextStatePrune = 0f;
        KingdomStates.Clear();
        EmpireStates.Clear();
        FaultRetryTimes.Clear();
    }

    private static void PruneStaleStates(IList<Kingdom> kingdoms, IList<Empire> empires)
    {
        HashSet<long> liveKingdomIds = new HashSet<long>();
        if (kingdoms != null)
        {
            for (int i = 0; i < kingdoms.Count; i++)
            {
                Kingdom kingdom = kingdoms[i];
                if (kingdom != null && !kingdom.isRekt())
                {
                    liveKingdomIds.Add(kingdom.id);
                }
            }
        }

        HashSet<long> liveEmpireIds = new HashSet<long>();
        if (empires != null)
        {
            for (int i = 0; i < empires.Count; i++)
            {
                Empire empire = empires[i];
                if (empire != null && !empire.IsArchived() && !empire.isRekt())
                {
                    liveEmpireIds.Add(empire.id);
                }
            }
        }

        foreach (long key in KingdomStates.Keys.ToList())
        {
            if (!liveKingdomIds.Contains(key))
            {
                KingdomStates.Remove(key);
            }
        }

        foreach (long key in EmpireStates.Keys.ToList())
        {
            if (!liveEmpireIds.Contains(key))
            {
                EmpireStates.Remove(key);
            }
        }

        foreach (long key in FaultRetryTimes.Keys.ToList())
        {
            if (liveKingdomIds.Contains(key))
            {
                continue;
            }

            long empireId = unchecked(key - long.MinValue);
            if (liveEmpireIds.Contains(empireId))
            {
                continue;
            }

            FaultRetryTimes.Remove(key);
        }
    }

    private const int MinMajorsPerFrame = 1, ForcedEmpiresPerFrame = 1, ForcedKingdomsPerFrame = 2;
    private static int _majorCursor;
    // 王国、帝国上一遍轮完的世界时间(游标绕回开头时记)；超过 SweepDeadlineMonths 个游戏月没轮完一遍算落后
    private const int SweepDeadlineMonths = 2;
    // 落后了的这一遍赶着在这么多个月里过完
    private const double CatchUpMonths = 1d;
    private static double _kingdomSweepAt = -1d, _empireSweepAt = -1d, _majorSweepAt = -1d;
    private static bool _kingdomsBehind, _majorsBehind;
    // 落后时王国、重要国家、帝国各自一帧至多硬干多久(按 WorldPace.Rush 放宽)
    private const double BehindMilliseconds = 3d;
    // 月度检查一共几步
    private const int MonthlySteps = 8;

    private static bool Behind(ref double sweepAt)
    {
        double now = World.world.getCurWorldTime();
        // 头一回、读了更早的存档：从现在起算
        if (sweepAt < 0d || now < sweepAt)
        {
            sweepAt = now;
            return false;
        }
        return Date.getMonthsSince(sweepAt) >= SweepDeadlineMonths;
    }

    // 轮转到下一国(重要的国家另在前面过，这里跳过)
    private static bool ProcessNextKingdom(float realtime, IList<Kingdom> kingdoms)
    {
        if (kingdoms == null || kingdoms.Count == 0) return false;
        if (_kingdomCursor >= kingdoms.Count)
        {
            _kingdomCursor = 0;
            _kingdomSweepAt = World.world.getCurWorldTime();
        }
        Kingdom kingdom = kingdoms[_kingdomCursor++];
        if (RealmPriority.IsMajor(kingdom)) return true;
        ProcessKingdom(realtime, kingdom, false);
        return true;
    }

    // major：重要的国家(见 RealmPriority)，月度各步预算用完也至少推进一步
    private static void ProcessKingdom(float realtime, Kingdom kingdom, bool major)
    {
        if (kingdom == null || kingdom.isRekt() || AncientWarfareCompatibility.Owns(kingdom)) return;
        if (FaultRetryTimes.TryGetValue(kingdom.id, out float retryAt) && realtime < retryAt) return;

        try
        {
            if (!KingdomStates.TryGetValue(kingdom.id, out KingdomScheduleState state))
            {
                state = new KingdomScheduleState();
                KingdomStates[kingdom.id] = state;
            }
            if (realtime >= state.NextMembershipCheck)
            {
                kingdom.CheckEmpire();
                state.NextMembershipCheck = realtime + (0.5f + (Math.Abs(kingdom.id) % 8) * 0.025f) * Math.Max(1, SimulationStretch.Months);
            }

            // 重要的国家几乎每帧都过一遍(见上 majors)，诉求的倒计时却是过一遍减一(以前照轮转大约两秒一遍)：
            // 帝国核心的诉求冷却因此快了几十倍。重要的国家按轮转原来的节奏、KingdomSweepTargetSeconds 秒才推一次；
            // 世界走得快时两个真实秒不止一个月(x100 时两三年)，施行中的诉求按月推进(CheckNeedToUpdate)，满一个月也推
            if (!major || realtime >= state.NextFactionTick || state.LastFactionTick < 0d || Date.getMonthsSince(state.LastFactionTick) >= 1)
            {
                if (major) state.NextFactionTick = realtime + (float)EmpireCraftFrameSchedulingRules.KingdomSweepTargetSeconds;
                state.LastFactionTick = World.world.getCurWorldTime();
                ProcessTemporaryFactions(kingdom);
            }
            if (!CityPopulationSystem.AbstractPopulationEnabled) state.MonthlyPhase = -1;
            if (!CityPopulationSystem.AbstractPopulationEnabled &&
                (state.LastStrategicWorldTime < 0d || Date.getMonthsSince(state.LastStrategicWorldTime) >= 1))
            {
                double now = World.world.getCurWorldTime();
                state.LastStrategicWorldTime = now;
                KingdomTypeCheck.execute(kingdom);
                CultureService.UpdateCityCultureShiftCandidates(kingdom);
                CultureService.UpdateCulturalAssimilationDuty(kingdom);
                PlotCheck.execute(kingdom);
                TemporaryFactionCheck.execute(kingdom);
                ReligionKingdomCheck.execute(kingdom);
                ExclaveMaintenanceSystem.Check(kingdom);
            }
            else if (CityPopulationSystem.AbstractPopulationEnabled)
            {
                // 降频时(见 SimulationStretch)几个月过一遍
                if (state.MonthlyPhase < 0 &&
                    (state.LastStrategicWorldTime < 0d || Date.getMonthsSince(state.LastStrategicWorldTime) >= Math.Max(1, SimulationStretch.Months)))
                {
                    state.LastStrategicWorldTime = World.world.getCurWorldTime();
                    state.MonthlyPhase = 0;
                }
                // 各个检查分别续跑，不把正在执行的旧月度工作重置为下一月。重要的国家预算用完也至少推进一步；
                // 全图落后了(见 Behind)轮到的这一国就把这个月的几步一口气走完——以前只走一步，八步要轮八遍，
                // 预算一直被用光时 x5 近三年才走完一轮，x20 七八年，x50 近二十年
                int steps = 0, forced = (major ? _majorsBehind : _kingdomsBehind) ? MonthlySteps : major ? 1 : 0;
                while (state.MonthlyPhase >= 0 && (SimulationFrameBudget.HasTime || steps < forced))
                {
                    steps++;
                    switch (state.MonthlyPhase++)
                    {
                        case 0: KingdomTypeCheck.execute(kingdom); break;
                        case 1: CultureService.UpdateCityCultureShiftCandidates(kingdom); break;
                        case 2: CultureService.UpdateCulturalAssimilationDuty(kingdom); break;
                        case 3: PlotCheck.execute(kingdom); break;
                        case 4: TemporaryFactionCheck.execute(kingdom); break;
                        case 5: ReligionKingdomCheck.execute(kingdom); break;
                        case 6: StateSettlementSystem.Check(kingdom); break;
                        case 7: ExclaveMaintenanceSystem.Check(kingdom); break;
                    }
                    if (state.MonthlyPhase >= MonthlySteps) state.MonthlyPhase = -1;
                }
            }
            FaultRetryTimes.Remove(kingdom.id);
        }
        catch (Exception error)
        {
            FaultRetryTimes[kingdom.id] = realtime + 5f;
            LogService.LogWarning($"[EmpireCraft] Strategic kingdom slice failed for {kingdom.id}: {error}");
        }
    }

    private static void ProcessTemporaryFactions(Kingdom kingdom)
    {
        if (!kingdom.IsEmpire()) return;
        Empire empire = kingdom.GetEmpire();
        var factions = kingdom.GetRegime()?.GetPlayerFactions();
        if (empire == null || factions == null) return;
        for (int factionIndex = 0; factionIndex < factions.Count; factionIndex++)
        {
            var temporaryFactions = factions[factionIndex]?.TemporaryFactions;
            if (temporaryFactions == null) continue;
            for (int claimIndex = 0; claimIndex < temporaryFactions.Count; claimIndex++)
            {
                var claim = temporaryFactions[claimIndex];
                if (claim == null) continue;
                claim.SetEmpire(empire);
                if (claim.IsNeedToCountDown() && claim.CountDown > 0) claim.CountDown--;
                if (claim.IsStarted() && !claim.ShowAsPlot) claim.CheckNeedToUpdate();
            }
        }
    }

    private const double EmpireBudgetShare = 0.35d;
    private const double MinimumEmpireBudgetMilliseconds = 0.25d;

    private static bool ProcessNextEmpire(float realtime, IList<Empire> empires)
    {
        if (empires == null || empires.Count == 0) return false;
        if (_empireCursor >= empires.Count)
        {
            _empireCursor = 0;
            _empireSweepAt = World.world.getCurWorldTime();
        }
        Empire empire = empires[_empireCursor++];
        if (empire == null || empire.IsArchived() || empire.isRekt() ||
            AncientWarfareCompatibility.OwnsObject(empire)) return true;
        long faultKey = unchecked(long.MinValue + empire.id);
        if (FaultRetryTimes.TryGetValue(faultKey, out float retryAt) && realtime < retryAt) return true;
        try
        {
            if (!EmpireStates.TryGetValue(empire.id, out EmpireScheduleState state))
            {
                state = new EmpireScheduleState();
                EmpireStates[empire.id] = state;
            }
            long emperorId = RulerKeys.Of(empire);
            bool successionChanged = emperorId != state.EmperorId;
            if (successionChanged || state.LastStrategicWorldTime < 0d ||
                Date.getMonthsSince(state.LastStrategicWorldTime) >= 1)
            {
                state.EmperorId = emperorId;
                state.LastStrategicWorldTime = World.world.getCurWorldTime();
                using (FrameProfiler.Measure("帝国·月度")) empire.update();
            }
            FaultRetryTimes.Remove(faultKey);
        }
        catch (Exception error)
        {
            FaultRetryTimes[faultKey] = realtime + 5f;
            LogService.LogWarning($"[EmpireCraft] Strategic empire slice failed for {empire.id}: {error}");
        }
        return true;
    }

    private static double ElapsedMilliseconds(long started)
    {
        return (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
    }
}
