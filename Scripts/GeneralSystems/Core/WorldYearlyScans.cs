using System;
using System.Collections.Generic;
using System.Diagnostics;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 全世界的年度扫描(各系统按年、按月的结算)：每帧轮到其中一项，各项自己按"一年一次""一月一次"判断到没到期，到期的最多晚几帧。
// 以前挂在第一座城的更新里(CityPatch.city_update)，在原版逐城更新的途中跑：日志算在城市更新名下，用掉的时间也不进模组的每帧预算。
// 现在由模组每帧的入口来调(ModClass.Update，排在军团战线之后、战略调度之前)，时间记进共用预算(见 SimulationFrameBudget)：
// 轮到的一项跑重了，同一帧后面的低档活跟着让开，不再叠在一帧里。
// 规矩照旧：
//   · 原版模拟走了几帧就轮几项(按虚拟帧号，见 SimTicks)，一项一个世界年里查的次数不变；暂停、开着窗口、还没有城时不轮，那几帧作废、不攒着；
//   · 独立核心隔过去的帧都补上(核心里城隔几十帧才更新一遍，只做当帧那一项的话，间隔与项数有公约数时一半的项永远轮不到)。
// 新加：游戏里一帧有一项跑了 HeavyMilliseconds 以上，这一帧不再往下轮，名册名望、分帧推进也让到下一帧。轮欠的项攒着下一帧接着轮，一项不丢
public static class WorldYearlyScans
{
    // 名字与扫描写在一起(以前分两张表，加扫描漏加名字就错位越界)
    private static readonly (string label, Action scan)[] Scans =
    {
        ("年度扫描·宗族分支", ClanBranchSystem.TryYearlyScan),
        ("年度扫描·兼属", DeJureShareSystem.TryYearlyScan),
        ("年度扫描·荒漠冻土", BarrenLandSystem.TryMonthlyScan),
        ("年度扫描·理念传播", IdeologySpreadSystem.TryYearlyScan),
        ("年度扫描·科技", TechnologySystem.TryYearlyScan),
        ("年度扫描·制度漂移", InstitutionSystem.TryYearlyCultureDrift),
        ("年度扫描·苛政", HarshRuleSystem.TryYearlyKingdomScan),
        ("年度扫描·核威慑", EmpireCraft.Scripts.Compatibility.NuclearDoctrineSystem.TryYearlyScan),
        ("年度扫描·文化近代化", CultureModernizationSystem.TryYearlyRealmTransitionScan),
        ("年度扫描·失都改称", CapitalLossNamingSystem.TryYearlyScan),
        ("年度扫描·战后分配", WartimeCustodySystem.TryMonthlyScan),
        ("年度扫描·羁縻边防", JimiSystem.TryMonthlyScan),
        ("年度扫描·行政区划界", InternalBoundarySystem.TryYearlyScan),
        ("年度扫描·法理亲疏", TitleAffinitySystem.TryYearlyScan),
        ("年度扫描·国债", StateDebtSystem.TryMonthlyScan),
        ("年度扫描·还于旧都", CoreCapitalRestorationSystem.TryMonthlyScan),
        ("年度扫描·战争赔款", WarReparationsSystem.TryMonthlyScan),
        ("年度扫描·海上商路", TradeRouteSystem.TryMonthlyScan),
        ("年度扫描·附庸描边", VassalColorService.TickReassert),
        ("年度扫描·封建贡赋", FeudalVassalService.TryYearlyTribute),
        ("年度扫描·名将名臣", FamousTalentSystem.TryYearlyScan),
        ("年度扫描·和亲互市", FrontierRelations.TryYearlyScan),
        ("年度扫描·兼领称号", CoTitleSystem.TryYearlyScan),
        ("年度扫描·都督", CommandAreaSystem.TryYearlyScan),
        ("年度扫描·边镇", BorderPostSystem.TryYearlyScan),
        ("年度扫描·宗教", ReligiousTension.TryYearlyScan),
        // 原版写书、新文化、文化分裂、宗教分裂、新语言、新宗教、宗教仪式这几项谋划改按国家年结触发(见 KingdomIdentityEvents)
        ("年度扫描·国家文教", KingdomIdentityEvents.TryYearlyScan),
        ("年度扫描·大国通好", GreatPowerDiplomacy.TryYearlyScan),
        ("年度扫描·世界格局", WorldOrderSystem.TryYearlyScan),
        ("年度扫描·近代外交", ModernDiplomacySystem.TryMonthlyScan),
        ("年度扫描·制度接触", InstitutionSystem.TryYearlyWorldPass),
        ("年度扫描·制度·王国", InstitutionSystem.TryYearlyKingdomScan),
        ("年度扫描·教廷诊断", PapacySystem.TryYearlyDiagnose),
        ("年度扫描·旧制", LegacyInstitutionSystem.TryYearlyScan),
        ("年度扫描·游牧劫掠", NomadRaidSystem.TryMonthlyScan),
        // 中原衰弱时游牧南下：内迁起兵(每年)、内战借兵(每月)，见 NomadSouth
        ("年度扫描·内迁起兵", NomadRising.TryScan),
        ("年度扫描·游牧借兵", NomadHire.TryScan),
        ("年度扫描·雄主南下", NomadCampaign.TryScan),
        ("年度扫描·胡汉", SteppeContest.TryScan),
        ("年度扫描·远战清理", WarReach.TryMonthlyScan),
        ("年度扫描·国号文化", NameCultureRepair.TryYearlyScan),
        ("年度扫描·历年城数", NationAnnals.YearlyMarks),
        ("年度扫描·人生事件", LifeEvents.TryYearlyScan)
    };

    private const double HeavyMilliseconds = 4d;
    // 上回见到的虚拟帧号；轮到哪一项、还欠几项；这一遍的名册名望和分帧推进还没做
    private static int _frame = -1;
    private static int _cursor, _owed;
    private static bool _pumpOwed;
    // 扫描出错：每项记前几回(以前在原版逐城更新里抛出去，这一帧余下的城和整套模拟都跟着停)
    private const int LoggedFailures = 3;
    private static readonly Dictionary<string, int> Failures = new();

    public static void Tick()
    {
        MapBox world = World.world;
        if (world == null || !Config.game_loaded || SmoothLoader.isLoading()) return;
        bool halted = Halted(world);
        int frame = SimTicks.Frame;
        if (frame != _frame)
        {
            int passed = _frame < 0 || frame < _frame ? 1 : frame - _frame;
            _frame = frame;
            if (halted) return;
#if EC_SERVER
            passed = Math.Min(passed, Scans.Length);
#else
            // 原版模拟一遍并了几帧就补几项(见 SimStepMergePatch)；这几帧之前没见到的(暂停、读档)作废
            passed = Math.Min(passed, Math.Max(1, SimTicks.Span));
#endif
            _owed = Math.Min(Scans.Length, _owed + passed);
            _pumpOwed = true;
        }
        if (halted || _owed == 0 && !_pumpOwed) return;
        while (_owed > 0)
        {
            (string label, Action scan) = Scans[_cursor];
            _cursor = (_cursor + 1) % Scans.Length;
            _owed--;
            long started = Stopwatch.GetTimestamp();
            using (FrameProfiler.Measure(label)) Run(label, scan);
#if !EC_SERVER
            if ((Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency >= HeavyMilliseconds) return;
#endif
        }
        if (!_pumpOwed) return;
        _pumpOwed = false;
        // 名册上没有实体的人的名望年入：开轮后每遍推进(同族谱年度身故队列)，不跟上面轮流——轮一圈三十多帧，一轮常跨年少记(见 RenownSystem)
        using (FrameProfiler.Measure("年度扫描·名册名望")) RenownSystem.TryYearlyScan();
        // 到期后分帧推进的年度扫描(宗教、科技、制度漂移……)：每遍在共用预算内接着做(见 YearlySlices)
        YearlySlices.PumpAll();
    }

    // 世界停着(暂停、开着窗口、服务器核心接手时也是暂停)，或者还没有城
    private static bool Halted(MapBox world)
    {
        if (Config.paused || world.cities == null || world.cities.Count == 0) return true;
#if EC_SERVER
        return false;
#else
        return world.isPaused();
#endif
    }

    private static void Run(string label, Action scan)
    {
        try
        {
            scan();
        }
        catch (Exception exception)
        {
            Failures.TryGetValue(label, out int failed);
            Failures[label] = failed + 1;
            if (failed < LoggedFailures) LogService.LogWarning($"[EmpireCraft] {label} 出错: {exception}");
        }
    }
}
