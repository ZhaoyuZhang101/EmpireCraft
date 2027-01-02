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
//   · 合部推汗：中原有共主(或乱得厉害)时，与它接壤的草原各部连成一片的，合势逐年涨。
// 中原的应对见 .Policy，胡汉交融见 .Blend，入主中原见 .Conquest。诊断日志 [EmpireCraft][胡汉]。
public static partial class SteppeContest
{
    public const string LogTag = "[EmpireCraft][胡汉]";
    private const string HuaxiaRealm = "Huaxia";
    private static SteppeContestRules Rules => SteppeContestRules.Config;

    // 换世界、读档(MapBox 是同一个实例，认不出来)：月、年从头记，缓存作废(排到一半的年度扫描由 YearlySlices.CancelAll 撤)
    public static void ResetWorldState()
    {
        _lastMonth = _lastYear = -1d;
        Rally.Clear();
        Pay.Clear();
        _payMonth = -1;
    }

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

    // 全民皆兵的：守着草原的，和雄主麾下的(占了农地也照旧，不然一南下就召不起兵)
    public static bool Mounted(Kingdom kingdom) => Steppe(kingdom) || HeroRealm(kingdom);

    // 军饷打几折。每支军团都要问，按月缓存
    public static float PayFactor(Kingdom kingdom)
    {
        if (kingdom?.data == null || World.world == null) return 1f;
        int month = Date.getCurrentYear() * 12 + Date.getCurrentMonth();
        if (!ReferenceEquals(_payWorld, World.world) || _payMonth != month)
        {
            _payWorld = World.world;
            _payMonth = month;
            Pay.Clear();
        }
        if (!Pay.TryGetValue(kingdom.id, out float factor))
            Pay[kingdom.id] = factor = SouthBound(kingdom) ? Rules.plunder_pay : Mounted(kingdom) ? Rules.pay_factor : 1f;
        return factor;
    }

    private static readonly Dictionary<long, float> Pay = new();
    private static object _payWorld;
    private static int _payMonth = -1;

    #region 边境兵力

    // 军团模式下原版的计兵数已把军团折成军团数算进去(见 CorpsPatch)、又一年才更新一回：只取实体兵，军团按人数另加，不算两遍
    private static float Troops(Kingdom kingdom) => !CorpsSystem.Enabled ? kingdom.countTotalWarriors()
        : kingdom.cities.Sum(city => city?.data == null ? 0 : Mathf.Max(0, city.countWarriors() - CorpsSystem.EquivalentAt(city))) + CorpsSystem.Strength(kingdom);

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
        Southward();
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
        if (empire?.data == null || empire.CoreKingdom != kingdom) return;
        Govern(empire);
        Purge(empire);
        if (!NomadSouth.Settled(empire)) return;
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
        // 乱世里的定居各家(只有最大的乱世才算，偏安的小天下不算)
        var divided = new List<Kingdom>();
        foreach (EmpireCore lead in TianxiaSystem.Leads().ToList())
        {
            if (TianxiaSystem.TianxiaId(lead) != HuaxiaRealm) continue;
            (Dictionary<Kingdom, int> held, int total) = TianxiaSystem.Holdings(lead);
            int phase = TianxiaSystem.Phase(lead);
            if (phase == TianxiaSystem.Chaos)
            {
                // 乱世：与定居各家接壤的草原也合势，趁的是接壤各家里最乱的那家、诸国并立
                if (total > 0 && held.Count > 0) share = Mathf.Max(share, held.Values.Max() / (float)total);
                divided.AddRange(held.Keys.Where(kingdom => Alive(kingdom) && !NomadRaidSystem.IsNomad(Core(kingdom))));
                continue;
            }
            if (phase is not (TianxiaSystem.Peace or TianxiaSystem.Unrest)) continue;
            Kingdom candidate = TianxiaSystem.Holder(lead);
            if (!Alive(candidate) || NomadRaidSystem.IsNomad(Core(candidate))) continue;
            holder = Core(candidate);
            share = total > 0 && held.TryGetValue(candidate, out int count) ? count / (float)total : 0f;
            break;
        }
        bool chaos = holder == null;
        // 定居一边：共主连同成员；乱世里 Holdings 只给各家的头，挨着草原的往往是它麾下的
        var settled = new HashSet<Kingdom>();
        foreach (Kingdom head in chaos ? divided : new List<Kingdom> { holder })
        {
            settled.Add(head);
            if (head.GetEmpire()?.kingdoms_list is { } members) settled.UnionWith(members.Where(Alive));
        }
        var realms = new HashSet<Empire>(settled.Select(kingdom => kingdom.GetEmpire()).Where(realm => realm?.data != null));
        // 草原各部 → 离定居一边几国、挨着定居的哪几家；从挨着的各部起，往里连 unite_reach 国
        var touching = new Dictionary<Kingdom, HashSet<Kingdom>>();
        var steps = new Dictionary<Kingdom, int>();
        var order = new List<Kingdom>();
        foreach (Kingdom from in settled.ToList())
            foreach (Kingdom next in SteppeBeside(from, realms))
            {
                if (!touching.TryGetValue(next, out HashSet<Kingdom> lords)) touching[next] = lords = new HashSet<Kingdom>();
                lords.Add(Core(from));
                if (steps.ContainsKey(next)) continue;
                steps[next] = 1;
                order.Add(next);
            }
        for (int i = 0; i < order.Count; i++)
        {
            if (steps[order[i]] >= Rules.unite_reach) continue;
            foreach (Kingdom next in SteppeBeside(order[i], realms))
                if (!steps.ContainsKey(next))
                {
                    steps[next] = steps[order[i]] + 1;
                    order.Add(next);
                }
        }
        foreach (Kingdom member in order) Rally.Add(member.id);
        // 互不相连的草原各算各的
        var leaders = new HashSet<Kingdom>();
        var left = new HashSet<Kingdom>(order);
        foreach (Kingdom seed in order)
        {
            if (!left.Remove(seed)) continue;
            var group = new List<Kingdom> { seed };
            for (int i = 0; i < group.Count; i++)
                foreach (Kingdom next in SteppeBeside(group[i], realms))
                    if (left.Remove(next)) group.Add(next);
            // 只看这一片真挨着的各家，远处内陆的衰不算
            Kingdom foe = !chaos ? holder : group.Where(touching.ContainsKey).SelectMany(member => touching[member]).Distinct()
                .OrderByDescending(NomadSouth.GapOf).FirstOrDefault();
            if (foe != null && Gather(group, foe, chaos, share, divided.Count) is { } leader) leaders.Add(leader);
        }
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
            if (!leaders.Contains(kingdom) && Alive(kingdom) && kingdom.GetOrCreate().steppe is { unite: > 0f } other)
                other.unite = Rules.Unite(other.unite, false, 0f, 0f);
    }

    // from 挨着的草原各部(定居各家自己麾下的不算)
    private static IEnumerable<Kingdom> SteppeBeside(Kingdom from, HashSet<Empire> realms) =>
        from.cities.Where(city => city?.neighbours_kingdoms != null).SelectMany(city => city.neighbours_kingdoms).Distinct()
            .Where(next => next != from && Alive(next) && Steppe(next) && !(next.GetEmpire() is Empire own && realms.Contains(own))).ToList();

    // 相连的一片草原合一年的势；返回领头的那部(没有为空)
    private static Kingdom Gather(List<Kingdom> group, Kingdom foe, bool chaos, float share, int parts)
    {
        // 已经有成了气候的汗国：势归它的大汗，他已是雄主就不用再推
        Kingdom great = group.Select(member => member.GetEmpire()).Where(khanate => khanate?.data != null && khanate.countCities() >= Rules.unite_cities)
            .OrderByDescending(khanate => khanate.countCities()).FirstOrDefault()?.CoreKingdom;
        if (great != null && !Steppe(great)) great = null;
        // 已经领着头的占先：别家骑兵要多出 unite_lead 倍才换；换了人，攒下的势归新的
        Kingdom leader = great != null ? (NomadRaidSystem.HeroEligible(great) ? great : null) : group.Where(NomadRaidSystem.HeroEligible)
            .OrderByDescending(member => Riders(member) * (NomadRaidSystem.State(member).unite > 0f ? Rules.unite_lead : 1f)).FirstOrDefault();
        if (leader == null)
        {
            LogService.LogInfo($"{LogTag} 草原{group.Count}部相连，没有够格当大汗的(部落阶段或已有雄主)");
            return null;
        }
        // 已经推了、下个月称汗的；不久前这一片才推过大汗的：不再推
        if (group.Any(member => NomadRaidSystem.State(member).hero_pending ||
                                YearsSince(NomadRaidSystem.State(member).united_at) < Rules.unite_rest_years)) return leader;
        SteppeState state = NomadRaidSystem.State(leader);
        float heat = HeatOf(leader, foe), open = Mathf.Max(NomadSouth.GapOf(foe), NomadSouth.Division(foe));
        float before = group.Max(member => NomadRaidSystem.State(member).unite);
        // 一片草原只有一份势：归了领头的，别家手里的勾掉，免得换来换去反复领
        foreach (Kingdom member in group)
            if (member != leader) NomadRaidSystem.State(member).unite = 0f;
        state.unite = !chaos ? Rules.Unite(before, true, share, heat) : Rules.UniteOpen(before, open, share, heat);
        LogService.LogInfo($"{LogTag} 合势：{leader.GetKingdomName()} {state.unite:0}/100({(!chaos ? $"共主{foe.GetKingdomName()}占{share:P0}" : $"乱世，接壤最乱的{foe.GetKingdomName()}{open:0.00}，并立{parts}家")}，草原{group.Count}部)");
        if (state.unite < 100f) return leader;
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
        // 已是大汗国的，没有别部来奉也成
        if (followers.Count == 0 && leader != great) return leader;
        // 势与四十年冷却等真称了汗再算(见 MarkUnited)：推举后死了、失了格的不白耗
        NomadRaidSystem.QueueHero(leader, followers, NomadRaidSystem.HeroCauseUnity, group);
        LogService.LogInfo($"{LogTag} 诸部共推 {leader.GetKingdomName()} 为大汗，奉它的{followers.Count}部");
        return leader;
    }

    // 共推的大汗称汗了：那一片草原各部都记下，大汗死了、灭了，冷却照旧
    public static void MarkUnited(Kingdom leader, List<long> region)
    {
        double now = World.world.getCurWorldTime();
        foreach (Kingdom member in (region ?? new List<long>()).Select(id => World.world.kingdoms.get(id)).Append(leader).Where(Alive).Distinct().ToList())
        {
            SteppeState state = NomadRaidSystem.State(member);
            state.unite = 0f;
            state.united_at = now;
        }
    }

    #endregion

    private static string Name(Kingdom kingdom) => kingdom.GetEmpire()?.GetEmpireName() ?? kingdom.GetKingdomName();

    private static void Chronicle(string text, params Kingdom[] involved) => SteppeOrderSystem.Chronicle(text, involved);
}
