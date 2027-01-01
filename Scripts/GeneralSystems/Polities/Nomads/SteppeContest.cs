using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 游牧与中原(数值见 SteppeContestRules)。这一份管草原这边：
//   · 守着草原的游牧：全民皆兵、自备鞍马(见 CityPopulationSystem.ComputeDoctrine、FormationSystem.UpkeepFactor)。
//     入主中原的复合帝国、开局定下朝廷的(大金、大清)、离了草原的不算，照定居的规矩征兵发饷；
//   · 边境兵力对比(Riders、BorderGuard)，劫掠选目标、买和都按它；
//   · 秋季寇边：每年秋天各部轮着看一回，不打成战争；
//   · 合部推汗：中原有共主时，与它接壤的草原各部连成一片的，合势逐年涨。
// 中原的应对见 .Policy，胡汉交融见 .Blend。诊断日志 [EmpireCraft][胡汉]。
public static partial class SteppeContest
{
    public const string LogTag = "[EmpireCraft][胡汉]";
    private const string HuaxiaRealm = "Huaxia";
    private static SteppeContestRules Rules => SteppeContestRules.Config;

    private static object _world;
    private static double _lastMonth = -1d, _lastYear = -1d;
    private static readonly YearlySlices Autumn = new("年度扫描·秋季寇边");
    private static readonly YearlySlices Year = new("年度扫描·胡汉");
    // 中原一统时抱团的各部(一年算一回，不存档：读档后满一年再算)
    private static readonly HashSet<long> Rally = new();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.cities?.Count > 0;

    private static Kingdom Core(Kingdom kingdom) => kingdom.GetEmpire()?.CoreKingdom ?? kingdom;

    private static float YearsSince(double at) =>
        at < 0d || World.world.getCurWorldTime() < at ? float.MaxValue : Date.getYearsSince(at);

    // 守着草原的游牧
    public static bool Steppe(Kingdom kingdom) =>
        Alive(kingdom) && FrontierRelations.IsNomadRealm(kingdom) && !CompositeEmpireService.FixedCourt(kingdom) &&
        !(kingdom.GetEmpire() is Empire empire && empire.CoreKingdom == kingdom && CompositeEmpireService.IsComposite(empire)) &&
        ShuiTuSystem.OffGrassTier(kingdom) == 0;

    // 定居之国不争草原的天下(见 UnificationSystem.BlockOf)
    public static bool Outsider(EmpireCore lead, Kingdom kingdom) =>
        lead != null && TianxiaSystem.TianxiaId(lead) == "Steppe" && Alive(kingdom) && !FrontierRelations.IsNomadRealm(kingdom);

    public static float PayFactor(Kingdom kingdom) => Steppe(kingdom) ? Rules.pay_factor : 1f;

    #region 边境兵力

    private static float Troops(Kingdom kingdom) =>
        kingdom.countTotalWarriors() + (CorpsSystem.Enabled ? CorpsSystem.Strength(kingdom) : 0f);

    // 一部能上马的；汗国之主连麾下各部
    public static float Riders(Kingdom nomad)
    {
        if (!Alive(nomad)) return 0f;
        Empire own = nomad.GetEmpire();
        IEnumerable<Kingdom> members = own != null && own.CoreKingdom == nomad ? own.kingdoms_list : new[] { nomad };
        float sum = 0f;
        foreach (Kingdom member in members)
            if (Alive(member) && (member == nomad || FrontierRelations.IsNomadRealm(member)))
                sum += Rules.Riders(Troops(member), CityPopulationSystem.KingdomLevyBackground(member));
        return sum;
    }

    // target 挨着 raiders 的边城当地有多少守军，连同赶得来的
    public static float BorderGuard(Kingdom target, ICollection<Kingdom> raiders)
    {
        if (!Alive(target)) return 1f;
        var border = target.cities.Where(city => city?.data != null && !city.isRekt() &&
                                                 city.neighbours_kingdoms?.Any(raiders.Contains) == true).ToList();
        return Mathf.Max(1f, Guard(target, border));
    }

    private static float Guard(Kingdom holder, List<City> cities)
    {
        float here = 0f, all = Troops(holder);
        if (CorpsSystem.Enabled)
            foreach (CorpsData corps in CorpsSystem.Of(holder))
                if (corps.strength > 0f && cities.Contains(CorpsSystem.Zone(corps)?.city)) here += corps.strength;
        Kingdom core = Core(holder);
        float elsewhere = Mathf.Max(0f, all - here) + (core != holder && Alive(core) ? Troops(core) : 0f);
        return Rules.Border(here, cities.Sum(CityPopulationSystem.LevyBackground), elsewhere);
    }

    #endregion

    // 全世界扫描(见 WorldYearlyScans)
    public static void TryScan()
    {
        if (World.world?.kingdoms == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _lastMonth = _lastYear = -1d;
            Rally.Clear();
        }
        double now = World.world.getCurWorldTime();
        if (_lastMonth >= 0d && now >= _lastMonth && Date.getMonthsSince(_lastMonth) < 1) return;
        bool first = _lastMonth < 0d;
        _lastMonth = now;
        if (first)
        {
            _lastYear = now;
            return;
        }
        if (Date.getCurrentMonth() == Rules.foray_month && !Autumn.Running)
            Autumn.StartEach(() => World.world.kingdoms.list.Where(Steppe).ToList(), Guarded(Foray), 4);
        if (now >= _lastYear && Date.getYearsSince(_lastYear) < 1 || Year.Running) return;
        _lastYear = now;
        Confederate();
        // 背约、内附按部看；蕃将、改姓按朝看
        Year.StartEach(() => World.world.kingdoms.list.Where(Alive).ToList(), Guarded(Yearly));
    }

    private static Action<Kingdom> Guarded(Action<Kingdom> each) => kingdom =>
    {
        if (!Alive(kingdom)) return;
        try
        {
            each(kingdom);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{LogTag} {kingdom.GetKingdomName()} 结算失败: {exception.Message}");
        }
    };

    private static void Yearly(Kingdom kingdom)
    {
        if (FrontierRelations.IsNomadRealm(kingdom))
        {
            SteppeState state = NomadRaidSystem.State(kingdom);
            CoolHeat(state);
            BreakPact(kingdom, state);
            TrySettle(kingdom, state);
        }
        Empire empire = kingdom.GetEmpire();
        if (empire?.data == null || empire.CoreKingdom != kingdom || !NomadSouth.Settled(empire)) return;
        EnlistChiefs(empire);
        CultureReformSystem.SinicizeSettlers(empire);
    }

    #region 积怨

    // 这一部寇某国(记核心编号)的边积了多少怨
    public static float HeatOf(Kingdom nomad, Kingdom settled)
    {
        Dictionary<long, float> heat = nomad?.data == null ? null : nomad.GetOrCreate().steppe?.heat;
        return heat != null && settled?.data != null && heat.TryGetValue(Core(settled).id, out float value) ? value : 0f;
    }

    private static void CoolHeat(SteppeState state)
    {
        if (state.heat == null) return;
        foreach (long id in state.heat.Keys.ToList())
        {
            float left = state.heat[id] * Rules.heat_keep;
            if (left < 0.1f) state.heat.Remove(id);
            else state.heat[id] = left;
        }
        if (state.heat.Count == 0) state.heat = null;
    }

    #endregion

    #region 秋季寇边

    private static void Foray(Kingdom raider)
    {
        // 世界法则「禁止AI宣战」也管寇边
        if (DiplomacyLaws.WarBlocked || !Steppe(raider) || !raider.HasRulerPerson() || raider.hasEnemies() ||
            NomadCampSystem.IsRemnant(raider) || JimiSystem.IsJimiAdministration(raider)) return;
        SteppeState state = NomadRaidSystem.State(raider);
        City best = null;
        float bestScore = 0f, gap = 0f;
        foreach (City home in raider.cities)
        {
            if (home?.neighbours_cities == null) continue;
            foreach (City city in home.neighbours_cities)
            {
                if (city?.data == null || city.isRekt() || city == best || !MayForay(raider, city.kingdom)) continue;
                float open = NomadSouth.GapOf(city.kingdom);
                float score = (20f + CityPopulationSystem.Households(city) + city.getTotalFood() * 0.1f) * (1f + open) /
                              Mathf.Sqrt(Mathf.Max(1f, Guard(city.kingdom, new List<City> { city })));
                if (score <= bestScore) continue;
                best = city;
                bestScore = score;
                gap = open;
            }
        }
        if (best == null || UnityEngine.Random.value >= Rules.ForayChance(state.pressure, gap, state.favor > 0f || NomadRaidSystem.MarketTreaty(raider, best.kingdom))) return;
        NomadRaidSystem.Foray(raider, best, hit =>
        {
            long id = Core(best.kingdom).id;
            state.heat ??= new Dictionary<long, float>();
            state.heat.TryGetValue(id, out float before);
            state.heat[id] = Rules.Heat(before, hit);
            if (before < Rules.heat_notice && state.heat[id] >= Rules.heat_notice)
                Chronicle(string.Format(LM.Get("steppe_foray_years_history"), raider.GetKingdomName(), Name(best.kingdom)), raider, best.kingdom);
        });
    }

    // 寇得了谁的边：定居之国，没给岁币，不是姻亲、宗主、自家。开了互市的少来(得着好处打折)，不是不来
    private static bool MayForay(Kingdom raider, Kingdom target)
    {
        if (!Alive(target) || target == raider || NomadRaidSystem.IsNomad(Core(target))) return false;
        Empire theirs = target.GetEmpire();
        if (theirs != null && (raider.GetEmpire() == theirs || raider.GetGivenAllianceEmpire() == theirs || raider.GetTakenAllianceEmpire() == theirs))
            return false;
        return !WarGate.Forbidden(raider, target) && !RoyalMarriageSystem.Allied(raider, target);
    }

    #endregion

    #region 合部推汗

    // 中原一统时抱团的这一片里的部：弱部更肯投靠强汗国、灾年过了也不散(见 SteppeOrderSystem.Attach)
    public static bool Rallying(Kingdom kingdom) => kingdom?.data != null && Rally.Contains(kingdom.id);

    private static void Confederate()
    {
        Rally.Clear();
        Kingdom holder = null;
        float share = 0f;
        foreach (EmpireCore lead in TianxiaSystem.Leads().ToList())
        {
            if (TianxiaSystem.TianxiaId(lead) != HuaxiaRealm || TianxiaSystem.Phase(lead) is not (TianxiaSystem.Peace or TianxiaSystem.Unrest)) continue;
            Kingdom candidate = TianxiaSystem.Holder(lead);
            if (!Alive(candidate) || NomadRaidSystem.IsNomad(Core(candidate))) continue;
            (Dictionary<Kingdom, int> held, int total) = TianxiaSystem.Holdings(lead);
            holder = Core(candidate);
            share = total > 0 && held.TryGetValue(candidate, out int count) ? count / (float)total : 0f;
            break;
        }
        // 从挨着共主的各部起，连成一片的草原
        var group = new List<Kingdom>();
        if (holder != null)
        {
            Empire empire = holder.GetEmpire();
            IEnumerable<Kingdom> edge = empire != null ? empire.kingdoms_list : new List<Kingdom> { holder };
            var seen = new HashSet<Kingdom>();
            var queue = new Queue<(Kingdom kingdom, int steps)>();
            void Look(Kingdom from, int steps)
            {
                foreach (City city in from.cities)
                    foreach (Kingdom next in city?.neighbours_kingdoms ?? new HashSet<Kingdom>())
                        if (Alive(next) && seen.Add(next) && Steppe(next) && (empire == null || next.GetEmpire() != empire)) queue.Enqueue((next, steps));
            }
            foreach (Kingdom member in edge.Where(Alive).ToList()) Look(member, 1);
            while (queue.Count > 0)
            {
                (Kingdom next, int steps) = queue.Dequeue();
                group.Add(next);
                if (steps < Rules.unite_reach) Look(next, steps + 1);
            }
        }
        foreach (Kingdom member in group) Rally.Add(member.id);
        Kingdom leader = group.Where(NomadRaidSystem.HeroEligible).OrderByDescending(Riders).FirstOrDefault();
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
            if (kingdom != leader && Alive(kingdom) && kingdom.GetOrCreate().steppe is { unite: > 0f } other)
                other.unite = Rules.Unite(other.unite, false, 0f, 0f);
        if (leader == null)
        {
            if (group.Count > 0) LogService.LogInfo($"{LogTag} 中原一统，草原{group.Count}部相连，没有够格当大汗的(部落阶段或已有雄主)");
            return;
        }
        // 已经有成了气候的汗国，或不久前才推过大汗：不再推
        if (group.Any(member => member.GetEmpire() is Empire khanate && khanate.countCities() >= Rules.unite_cities ||
                                YearsSince(NomadRaidSystem.State(member).united_at) < Rules.unite_rest_years)) return;
        SteppeState state = NomadRaidSystem.State(leader);
        state.unite = Rules.Unite(state.unite, true, share, HeatOf(leader, holder));
        LogService.LogInfo($"{LogTag} 合势：{leader.GetKingdomName()} {state.unite:0}/100(共主{holder.GetKingdomName()}占{share:P0}，草原{group.Count}部)");
        if (state.unite < 100f) return;
        // 从近到远找肯奉它为汗的：独立的、不比它强的
        float ours = Riders(leader);
        var followers = new List<Kingdom>();
        var asked = new HashSet<Kingdom> { leader };
        var line = new Queue<Kingdom>();
        line.Enqueue(leader);
        while (line.Count > 0 && followers.Count < Rules.unite_most)
        {
            foreach (City city in line.Dequeue().cities)
                foreach (Kingdom next in city?.neighbours_kingdoms ?? new HashSet<Kingdom>())
                {
                    if (followers.Count >= Rules.unite_most || !Alive(next) || !asked.Add(next) || !group.Contains(next)) continue;
                    line.Enqueue(next);
                    if (next.IsInEmpire() || next.IsEmpire() || TribalFissionService.IsTribal(next) || Riders(next) > ours) continue;
                    followers.Add(next);
                }
        }
        if (followers.Count == 0) return;
        state.unite = 0f;
        state.united_at = World.world.getCurWorldTime();
        NomadRaidSystem.QueueHero(leader, followers, NomadRaidSystem.HeroCauseUnity);
        LogService.LogInfo($"{LogTag} 诸部共推 {leader.GetKingdomName()} 为大汗，奉它的{followers.Count}部");
    }

    #endregion

    private static string Name(Kingdom kingdom) => kingdom.GetEmpire()?.GetEmpireName() ?? kingdom.GetKingdomName();

    private static void Chronicle(string text, params Kingdom[] involved) => SteppeOrderSystem.Chronicle(text, involved);
}
