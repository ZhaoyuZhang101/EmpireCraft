using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 外交危机(近代外交之三)：抗议 → 通牒 → 动员 → 对峙 → 开战，一阶一阶往上走，两边轮流表态：顶住(升一阶)还是退让。
//   · 领土危机争一座边境的城(城里是发难一方的同胞)，退让就把城交出来；别的危机退让的赔款、丢脸；
//   · 到了对峙还顶住就开战；两边都有核的打不起来，各让一步收场，此后两国之间有了热线，往后的危机容易自行缓和；
//   · 中立的大国可以居中调停，一场危机一回；冷战双方的危机每升一阶紧张跟着涨，有人退让就降一截；
//   · 危机没了结以前，两国不因别的缘由开战(见 WarGate)。
// 冷战里的危机由 WorldOrderSystem 起，别的近代国家交恶了也会起。数值在 ModernRules.json 的 crises 一节
public static class CrisisSystem
{
    public const int Territory = 0, Proxy = 1, Nuclear = 2, Border = 3, Arms = 4;
    public const int Protest = 0, Ultimatum = 1, Mobilise = 2, Standoff = 3;
    public const int Open = 0, Won = 1, Lost = 2, Compromise = 3, War = 4;
    private const int HistoryKept = 24;

    // 正由危机点火：别处的闸放行(见 ModernDiplomacySystem.InCrisis)
    internal static bool Igniting { get; private set; }

    private static CrisisRules R => ModernRules.Config.crises;
    private static ModernDiplomacyData Data => ModernDiplomacySystem.Data;

    public static string KindName(int kind) => LM.Get("crisis_kind_" + kind);
    public static string StageName(int stage) => LM.Get("crisis_stage_" + Mathf.Clamp(stage, 0, 4));

    // 收场：当事的一方看是自己退还是对方退，局外人看是哪一方退
    public static string OutcomeName(CrisisData crisis, Empire self)
    {
        int outcome = crisis.outcome;
        if (outcome is Won or Lost && self != null && (self.id == crisis.a || self.id == crisis.b)) outcome = outcome == Won == (self.id == crisis.b) ? 5 : 6;
        return LM.Get("crisis_outcome_" + outcome);
    }

    public static IEnumerable<CrisisData> Active => Data.crises.Where(crisis => crisis.outcome == Open);
    public static IEnumerable<CrisisData> Past => Data.crises.Where(crisis => crisis.outcome != Open).OrderByDescending(crisis => crisis.ended);
    public static CrisisData Of(Empire a, Empire b) => ModernDiplomacySystem.Crisis(a, b);
    public static CrisisData Involving(Empire empire) => empire == null ? null : Active.FirstOrDefault(crisis => crisis.a == empire.id || crisis.b == empire.id);

    public static bool Hotline(Empire a, Empire b) => a != null && b != null && Data.hotlines.Any(item => item.a == a.id && item.b == b.id || item.a == b.id && item.b == a.id);

    public static int HotlineCost(Empire empire) => ModernRules.Cost(empire, R.hotline_cost);

    // 自己出钱拉一条热线(有核两国各让一步时会自动设，见 Settle)：对方总得还肯通使
    public static string CanHotline(Empire a, Empire b)
    {
        if (a == null || b == null || a == b) return "diplomacy_reason_invalid";
        if (Hotline(a, b)) return "diplomacy_reason_already";
        if (a.CoreKingdom.isInWarWith(b.CoreKingdom)) return "diplomacy_reason_at_war";
        if (EnvoySystem.Level(a, b) <= EnvoySystem.Severed) return "treaty_reason_envoy";
        return a.CoreKingdom.GetMoney() < HotlineCost(a) ? "statecraft_reason_no_money" : null;
    }

    public static string SetHotline(Empire a, Empire b)
    {
        string reason = CanHotline(a, b);
        if (reason != null) return reason;
        a.CoreKingdom.SubMoney(HotlineCost(a), TreasuryCategory.Diplomacy);
        Data.hotlines.Add(new HotlineData { a = a.id, b = b.id });
        ModernDiplomacySystem.Record("crisis_hotline_history", a, b, ModernDiplomacySystem.Name(a), ModernDiplomacySystem.Name(b));
        return null;
    }

    public static int MonthsLeft(CrisisData crisis) => crisis == null ? 0 : Mathf.Max(0, Mathf.CeilToInt((float)((crisis.due - ModernDiplomacySystem.Now) / WorldPace.MonthSeconds)));

    private static Empire A(CrisisData crisis) => ModernDiplomacySystem.Living(crisis.a);
    private static Empire B(CrisisData crisis) => ModernDiplomacySystem.Living(crisis.b);

    #region 起危机

    public static string CanBegin(Empire a, Empire b)
    {
        if (a == null || b == null || a == b) return "diplomacy_reason_invalid";
        if (!WorldOrderSystem.Sovereign(a) || !WorldOrderSystem.Sovereign(b)) return "statecraft_reason_not_modern";
        if (a.CoreKingdom.isInWarWith(b.CoreKingdom)) return "diplomacy_reason_at_war";
        if (ModernDiplomacySystem.Crisis(a, b) != null) return "diplomacy_reason_already";
        if (WorldOrderSystem.SameBloc(a.CoreKingdom, b.CoreKingdom)) return "statecraft_reason_same_bloc";
        return TreatySystem.ForbidsWar(a, b) ? "crisis_reason_treaty" : null;
    }

    // 所争的城：对方手里挨着本国、住着本国同胞的，不要都城
    public static City Claim(Empire a, Empire b)
    {
        string culture = CultureService.GetRealmCulture(a.CoreKingdom);
        return b.kingdoms_list.Where(kingdom => kingdom?.cities != null && !kingdom.isRekt()).SelectMany(kingdom => kingdom.cities)
            .Where(city => city?.data != null && !city.isRekt() && city != city.kingdom.capital && city.neighbours_kingdoms != null &&
                           city.neighbours_kingdoms.Any(kingdom => kingdom?.GetEmpire() == a))
            .Where(city => TechnologySystem.GetCultureOf(city) == culture && CultureService.GetRealmCulture(b.CoreKingdom) != culture)
            .OrderByDescending(CityPopulationSystem.GetBackgroundTotal).FirstOrDefault();
    }

    public static string Begin(Empire a, Empire b, int kind = -1)
    {
        string reason = CanBegin(a, b);
        if (reason != null) return reason;
        City stake = kind is Territory or < 0 ? Claim(a, b) : null;
        if (kind < 0) kind = stake != null ? Territory : a.IsNeighbourWith(b.CoreKingdom) ? Border : Arms;
        if (kind == Territory && stake == null) kind = Border;
        double now = ModernDiplomacySystem.Now;
        var crisis = new CrisisData
        {
            id = Data.next_crisis_id++, kind = kind, a = a.id, b = b.id, since = now, due = now + ModernDiplomacySystem.Months(R.step_months),
            city = stake?.id ?? -1L, stake = stake?.GetCityName() ?? "", name_a = ModernDiplomacySystem.Name(a), name_b = ModernDiplomacySystem.Name(b)
        };
        Data.crises.Add(crisis);
        ModernDiplomacySystem.Touch();
        ModernDiplomacySystem.Record(kind == Territory ? "crisis_begun_city_history" : "crisis_begun_history", a, b, crisis.name_a, crisis.name_b, KindName(kind), crisis.stake);
        return null;
    }

    // 交恶的两国(见 ModernDiplomacySystem.Yearly)：weight 把几年看一回补成每年的机会
    internal static void Brew(Empire a, Empire b, int ours, int theirs, float weight)
    {
        Empire angry = ours <= theirs ? a : b, other = angry == a ? b : a;
        if (Mathf.Min(ours, theirs) > R.ai_opinion || Random.value >= R.ai_chance * weight || Active.Count() >= R.max_active) return;
        // 冷战两边的盟主另有一套(见 WorldOrderSystem.UpdateColdWars)；法则禁止宣战、自己正忙着打仗的不挑事
        if (DiplomacyLaws.WarBlocked || angry.CoreKingdom.hasEnemies() || CanBegin(angry, other) != null) return;
        if (Data.crises.Any(item => item.outcome != Open && (item.a == a.id && item.b == b.id || item.a == b.id && item.b == a.id) &&
                                    Date.getYearsSince(item.ended) < R.gap_years)) return;
        if (!WarReach.Reachable(angry.CoreKingdom, other.CoreKingdom) || angry.GetNationalPower() < other.GetNationalPower() * 0.6d) return;
        Begin(angry, other);
    }

    #endregion

    #region 表态

    // 这一方退让的机会
    public static float YieldChance(CrisisData crisis, bool first)
    {
        Empire self = first ? A(crisis) : B(crisis), other = first ? B(crisis) : A(crisis);
        if (self == null || other == null) return 0f;
        float ratio = (float)(Side(self) / (Side(self) + Side(other) + 1d));
        float chance = R.yield_base + crisis.stage * R.yield_stage + Mathf.Max(0f, 0.5f - ratio) * 2f * R.yield_power;
        if (NuclearDoctrineSystem.IsNuclearPower(other.CoreKingdom) && !NuclearDoctrineSystem.IsNuclearPower(self.CoreKingdom)) chance += R.yield_nuclear;
        if (self.CoreKingdom.hasEnemies()) chance += R.yield_busy;
        if (WorldOrderSystem.IsSanctioned(self)) chance += R.yield_sanctioned;
        return Mathf.Clamp(chance, 0.02f, 0.92f);
    }

    // 站在这一方的国力：本国加一半的盟友
    public static double Side(Empire empire) => empire.GetNationalPower() + Allies(empire).Sum(ally => ally.GetNationalPower()) * 0.5d;

    public static List<Empire> Allies(Empire empire) => WorldOrderSystem.Sovereigns().Where(other => other != empire &&
        (WorldOrderSystem.SameBloc(empire.CoreKingdom, other.CoreKingdom) || TreatySystem.Find(empire, other, TreatySystem.Defence) != null)).ToList();

    // 轮没轮到这一国表态
    public static string CanAct(CrisisData crisis, Empire empire) => crisis == null || crisis.outcome != Open || empire == null || empire.id != crisis.a && empire.id != crisis.b
        ? "crisis_reason_none" : (crisis.turn == 0 ? crisis.a : crisis.b) != empire.id ? "crisis_reason_turn" : null;

    // 顶住：升一阶；已在对峙的就开战
    public static string Hold(CrisisData crisis, Empire empire)
    {
        string reason = CanAct(crisis, empire);
        if (reason != null) return reason;
        Escalate(crisis);
        return null;
    }

    // 退让：随时都能退
    public static string Yield(CrisisData crisis, Empire empire)
    {
        if (crisis == null || crisis.outcome != Open || empire == null || empire.id != crisis.a && empire.id != crisis.b) return "crisis_reason_none";
        Settle(crisis, empire.id == crisis.a ? Lost : Won);
        return null;
    }

    // 请来调停的：不偏不倚、两边都还说得上话的大国
    public static Empire Mediator(CrisisData crisis)
    {
        Empire a = A(crisis), b = B(crisis);
        if (a == null || b == null) return null;
        return WorldOrderSystem.Sovereigns().Where(other => other != a && other != b && WorldOrderSystem.IsGreatPower(other) &&
                !WorldOrderSystem.SameBloc(other.CoreKingdom, a.CoreKingdom) && !WorldOrderSystem.SameBloc(other.CoreKingdom, b.CoreKingdom) &&
                EnvoySystem.Level(other, a) >= EnvoySystem.Charge && EnvoySystem.Level(other, b) >= EnvoySystem.Charge)
            .Select(other => (other, opinion: Mathf.Min(DiplomacyLedger.Opinion(a.CoreKingdom, other.CoreKingdom), DiplomacyLedger.Opinion(b.CoreKingdom, other.CoreKingdom))))
            .Where(item => item.opinion > -40).OrderByDescending(item => item.opinion).Select(item => item.other).FirstOrDefault();
    }

    public static string CanMediate(CrisisData crisis) => crisis == null || crisis.outcome != Open ? "crisis_reason_none"
        : crisis.mediated ? "crisis_reason_mediated" : Mediator(crisis) == null ? "crisis_reason_no_mediator" : null;

    public static string Mediate(CrisisData crisis)
    {
        string reason = CanMediate(crisis);
        if (reason != null) return reason;
        Empire helper = Mediator(crisis);
        crisis.mediated = true;
        crisis.mediator = helper.id;
        if (Random.value < R.mediate_chance)
        {
            WorldOrderSystem.Record(string.Format(LM.Get("crisis_mediated_history"), ModernDiplomacySystem.Name(helper), crisis.name_a, crisis.name_b), helper,
                new[] { A(crisis), B(crisis) });
            helper.AddMandate(2);
            Settle(crisis, Compromise, false);
        }
        else
            WorldOrderSystem.Record(string.Format(LM.Get("crisis_mediation_failed_history"), ModernDiplomacySystem.Name(helper), crisis.name_a, crisis.name_b), helper,
                new[] { A(crisis), B(crisis) });
        return null;
    }

    private static void Tension(CrisisData crisis, float change)
    {
        Empire a = A(crisis), b = B(crisis);
        if (a == null || b == null || WorldOrderSystem.ColdWarBetween(a.CoreKingdom, b.CoreKingdom) is not { } war) return;
        // 留一分余地：危机本身走到头才打，不让紧张先满了两头都开战
        war.tension = Mathf.Clamp(war.tension + change, 10f, 99f);
    }

    private static void Escalate(CrisisData crisis)
    {
        if (crisis.stage >= Standoff)
        {
            Ignite(crisis);
            return;
        }
        crisis.stage++;
        crisis.turn = 1 - crisis.turn;
        crisis.due = ModernDiplomacySystem.Now + ModernDiplomacySystem.Months(R.step_months);
        Tension(crisis, R.stage_tension);
        Empire a = A(crisis), b = B(crisis);
        string text = string.Format(LM.Get("crisis_stage_" + crisis.stage + "_history"), crisis.name_a, crisis.name_b);
        if (crisis.stage == Standoff) WorldOrderSystem.Record(text, a, new[] { b });
        else if (a != null) EventRecorder.RecordRoutine(a, text);
    }

    // 对峙到头：都有核的、打不成的各让一步；不然开战
    private static void Ignite(CrisisData crisis)
    {
        Empire a = A(crisis), b = B(crisis);
        if (a == null || b == null) return;
        Kingdom attacker = a.CoreKingdom, defender = b.CoreKingdom;
        Igniting = true;
        try
        {
            bool fight = !DiplomacyLaws.WarBlocked && WarGate.CanDeclare(attacker, defender) && WarReach.MayDeclare(attacker, defender, WarTypeLibrary.normal) &&
                         !WarSituation.TooBusyForWar(attacker) && !CorpsSystem.CannotFundWar(attacker) &&
                         WarMuster.Declare(attacker, defender, EmpireWarType.None, WarGoal.夺城);
            Settle(crisis, fight ? War : Compromise);
        }
        finally
        {
            Igniting = false;
        }
        if (crisis.outcome != Compromise || Hotline(a, b) || !NuclearDoctrineSystem.IsNuclearPower(attacker) || !NuclearDoctrineSystem.IsNuclearPower(defender)) return;
        Data.hotlines.Add(new HotlineData { a = a.id, b = b.id });
        ModernDiplomacySystem.Record("crisis_hotline_history", a, b, crisis.name_a, crisis.name_b);
    }

    private static void Settle(CrisisData crisis, int outcome, bool record = true)
    {
        if (crisis.outcome != Open) return;
        crisis.outcome = outcome;
        crisis.ended = ModernDiplomacySystem.Now;
        ModernDiplomacySystem.Touch();
        foreach (CrisisData old in Past.Skip(HistoryKept).ToList()) Data.crises.Remove(old);
        Empire a = A(crisis), b = B(crisis);
        if (a == null || b == null) return;
        if (outcome is Won or Lost)
        {
            Empire winner = outcome == Won ? a : b, loser = outcome == Won ? b : a;
            winner.AddMandate(R.win_mandate);
            loser.AddMandate(R.lose_mandate);
            RevolutionSystem.Shock(loser, R.lose_unrest);
            ModernDiplomacySystem.Grudge(loser, winner, R.grudge, R.grudge_years, "crisis");
            Tension(crisis, R.settle_tension);
            City city = outcome == Won && crisis.kind == Territory ? World.world.cities.get(crisis.city) : null;
            if (city?.data != null && !city.isRekt() && city.kingdom?.GetEmpire() == b && city != city.kingdom.capital)
            {
                city.joinAnotherKingdom(a.CoreKingdom);
                ModernDiplomacySystem.Record("crisis_city_ceded_history", a, b, crisis.name_a, crisis.name_b, crisis.stake);
                return;
            }
            // 没有城可交的赔一笔钱
            if (outcome == Won)
            {
                int paid = Mathf.Min(Mathf.Max(0, loser.CoreKingdom.GetMoney()), ModernRules.Cost(loser, R.indemnity));
                if (paid > 0)
                {
                    loser.CoreKingdom.SubMoney(paid, TreasuryCategory.Reparations);
                    winner.CoreKingdom.AddMoney(paid, TreasuryCategory.Reparations);
                }
            }
        }
        else if (outcome == Compromise) Tension(crisis, R.settle_tension * 0.5f);
        if (record) ModernDiplomacySystem.Record("crisis_outcome_" + outcome + "_history", a, b, crisis.name_a, crisis.name_b);
    }

    #endregion

    // 每月：到了限期的，轮到的一方自己拿主意；一方亡了、另起了战事的了结
    internal static void Monthly(double now)
    {
        foreach (CrisisData crisis in Active.ToList())
        {
            Empire a = A(crisis), b = B(crisis);
            if (a == null || b == null || !WorldOrderSystem.Sovereign(a) || !WorldOrderSystem.Sovereign(b) || now < crisis.since)
            {
                Settle(crisis, Compromise, false);
                continue;
            }
            if (a.CoreKingdom.isInWarWith(b.CoreKingdom))
            {
                Settle(crisis, War, false);
                continue;
            }
            if (now < crisis.due) continue;
            // 有热线的容易自行和缓
            if (Hotline(a, b) && Random.value < R.hotline_chance)
            {
                Settle(crisis, Compromise);
                continue;
            }
            bool first = crisis.turn == 0;
            if (Random.value < YieldChance(crisis, first))
            {
                Settle(crisis, first ? Lost : Won);
                continue;
            }
            // 对峙了：有人请调停；都有核的多半各让一步
            if (crisis.stage >= Mobilise && CanMediate(crisis) == null && Random.value < 0.35f)
            {
                Mediate(crisis);
                if (crisis.outcome != Open) continue;
            }
            if (crisis.stage >= Standoff && NuclearDoctrineSystem.IsNuclearPower(a.CoreKingdom) && NuclearDoctrineSystem.IsNuclearPower(b.CoreKingdom) &&
                Random.value < R.mutual_compromise)
            {
                Settle(crisis, Compromise);
                continue;
            }
            Escalate(crisis);
        }
    }
}
