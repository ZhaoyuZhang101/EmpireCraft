using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 谍报(近代外交之五)：在别国设情报站，根底一年年长，派了大使的长得快；根底够了才办得了事：
//   · 窃密：偷来一门对方会、自己还不会的技术的进度；  · 扶植：接济对方的革命党；  · 策反：煽动对方离心最重的地方；
//   · 舆论：民情不稳；  · 破坏：航天进度倒退、国库受损；  · 接应：对方的科学家投奔过来，航天进度增加。
// 办事要几个月、花一笔钱；可能败露——对方记恨、情报站根底大损，邦交降一级，冷战双方紧张加剧。数值在 ModernRules.json 的 intel 一节
public static class IntelSystem
{
    public const int Steal = 0, Fund = 1, Subvert = 2, Propaganda = 3, Sabotage = 4, Exfiltrate = 5, Kinds = 6;

    private static IntelRules R => ModernRules.Config.intel;
    private static ModernDiplomacyData Data => ModernDiplomacySystem.Data;

    public static string OpName(int kind) => LM.Get("intel_op_" + kind);

    public static StationData Station(Empire owner, Empire target) => owner == null || target == null ? null
        : Data.stations.FirstOrDefault(item => item.owner == owner.id && item.target == target.id);

    public static IEnumerable<StationData> Of(Empire owner) => owner == null ? Enumerable.Empty<StationData>() : Data.stations.Where(item => item.owner == owner.id);

    // 设在本国的外国情报站：本国也在那里有站、根底比它深的才查得到
    public static IEnumerable<StationData> Known(Empire host) => Data.stations.Where(item => item.target == host.id &&
        (item.blown > 0 || ModernDiplomacySystem.Living(item.owner) is { } owner && (Station(host, owner)?.depth ?? 0f) > item.depth));

    public static int StationCost(Empire owner) => ModernRules.Cost(owner, R.station_cost);
    public static int OpCost(Empire owner, int kind) => ModernRules.Cost(owner, ModernRules.At(R.cost, kind));
    public static float Need(int kind) => ModernRules.At(R.need, kind);

    // 成算与败露：根底越深越好办
    public static float Chance(StationData station, int kind) => Mathf.Clamp(ModernRules.At(R.chance, kind) + (station.depth - Need(kind)) * 0.006f, 0.05f, 0.95f);
    public static float Exposure(StationData station, int kind) => Mathf.Clamp(ModernRules.At(R.expose, kind) - (station.depth - Need(kind)) * 0.003f, 0.05f, 0.9f);

    public static int MonthsLeft(StationData station) => station == null || station.op < 0 ? 0
        : Mathf.Max(0, Mathf.CeilToInt((float)((station.due - ModernDiplomacySystem.Now) / WorldPace.MonthSeconds)));

    #region 动作

    public static string CanOpen(Empire owner, Empire target)
    {
        if (owner == null || target == null || owner == target) return "diplomacy_reason_invalid";
        if (!WorldOrderSystem.Sovereign(owner) || !WorldOrderSystem.Sovereign(target)) return "statecraft_reason_not_modern";
        if (Station(owner, target) != null) return "diplomacy_reason_already";
        return owner.CoreKingdom.GetMoney() < StationCost(owner) ? "statecraft_reason_no_money" : null;
    }

    public static string Open(Empire owner, Empire target, bool byPlayer = true)
    {
        string reason = CanOpen(owner, target);
        if (reason != null) return reason;
        owner.CoreKingdom.SubMoney(StationCost(owner), TreasuryCategory.Diplomacy);
        Data.stations.Add(new StationData { owner = owner.id, target = target.id, since = ModernDiplomacySystem.Now, depth = 5f, by_player = byPlayer });
        return null;
    }

    public static string Close(Empire owner, Empire target) =>
        Station(owner, target) is { } station && Data.stations.Remove(station) ? null : "intel_reason_no_station";

    public static string CanRun(Empire owner, Empire target, int kind)
    {
        if (Station(owner, target) is not { } station) return "intel_reason_no_station";
        if (station.op >= 0) return "intel_reason_busy";
        if (station.depth < Need(kind)) return "intel_reason_shallow";
        if (owner.CoreKingdom.GetMoney() < OpCost(owner, kind)) return "statecraft_reason_no_money";
        return kind switch
        {
            Steal => Secret(owner, target) == null ? "intel_reason_no_secret" : null,
            Fund => RevolutionSystem.Applies(target) ? null : "intel_reason_no_party",
            Subvert => Wavering(target) == null ? "intel_reason_no_province" : null,
            Exfiltrate => SpaceRaceSystem.Level(target) > SpaceRaceSystem.Level(owner) ||
                          SpaceRaceSystem.Level(target) == SpaceRaceSystem.Level(owner) && SpaceRaceSystem.Progress(target) > SpaceRaceSystem.Progress(owner)
                ? null : "intel_reason_no_expert",
            _ => null
        };
    }

    public static string Run(Empire owner, Empire target, int kind)
    {
        string reason = CanRun(owner, target, kind);
        if (reason != null) return reason;
        StationData station = Station(owner, target);
        owner.CoreKingdom.SubMoney(OpCost(owner, kind), TreasuryCategory.Diplomacy);
        station.op = kind;
        station.due = ModernDiplomacySystem.Now + ModernDiplomacySystem.Months(R.op_months);
        return null;
    }

    #endregion

    #region 成效

    // 对方会、自己还不会、前置已经齐了的技术：挑最便宜的
    private static TechNodeConfig Secret(Empire owner, Empire target)
    {
        string mine = InstitutionSystem.GetPrimaryCulture(owner), theirs = InstitutionSystem.GetPrimaryCulture(target);
        if (string.IsNullOrEmpty(mine) || mine == theirs) return null;
        return TechnologySystem.Techs.Where(tech => tech != null && TechnologySystem.HasTech(theirs, tech.id) && !TechnologySystem.HasTech(mine, tech.id) &&
                                                    TechnologySystem.ArePrerequisitesMet(mine, tech) && !TechnologySystem.TooEarly(tech))
            .OrderBy(tech => TechnologySystem.GetCost(mine, tech)).FirstOrDefault();
    }

    // 对方离心最重的地方
    private static Kingdom Wavering(Empire target) => target.kingdoms_list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != target.CoreKingdom)
        .OrderByDescending(kingdom => kingdom.GetOrCreate().autonomy_score).FirstOrDefault();

    // 办成：返回所得(写进史书与界面)
    private static string Effect(Empire owner, Empire target, int kind)
    {
        ConstitutionalEconomyState state = target.data.constitutional_economy;
        switch (kind)
        {
            case Steal:
                if (Secret(owner, target) is not { } tech) return "";
                string culture = InstitutionSystem.GetPrimaryCulture(owner);
                TechnologySystem.AddTechProgressFraction(culture, tech.id, R.steal_progress);
                return TechnologySystem.GetTechName(tech.id, culture);
            case Fund:
                RevolutionSystem.ForeignSupport(target, R.fund_organisation, IdeologyFamilies.PolicyIdeology(owner));
                return RevolutionSystem.MovementName(target);
            case Subvert:
                if (Wavering(target) is not { } province) return "";
                province.GetOrCreate().autonomy_score = Mathf.Clamp(province.GetOrCreate().autonomy_score + R.turn_autonomy, 0f, 100f);
                return province.GetKingdomName();
            case Propaganda:
                RevolutionSystem.Shock(target, R.propaganda);
                if (state != null) state.opinion_dissent = Mathf.Clamp01(state.opinion_dissent + 0.06f);
                return "";
            case Sabotage:
                int lost = Mathf.Min(Mathf.Max(0, target.CoreKingdom.GetMoney()), ModernRules.Cost(target, R.sabotage_money));
                if (lost > 0) target.CoreKingdom.SubMoney(lost, TreasuryCategory.Corruption);
                Shift(target, -R.sabotage_space);
                return MoneyDisplay.Format(lost);
            default:
                Shift(owner, R.defect_progress);
                return "";
        }
    }

    // 航天进度加减，不越过这一步
    private static void Shift(Empire empire, float change)
    {
        Dictionary<long, float> progress = WorldOrderSystem.Data.space_progress;
        if (progress == null || change < 0f && !progress.ContainsKey(empire.id)) return;
        progress[empire.id] = Mathf.Clamp(SpaceRaceSystem.Progress(empire) + change, 0f, 99f);
    }

    #endregion

    internal static void Monthly(double now)
    {
        foreach (StationData station in Data.stations.ToList())
        {
            if (station.op < 0 || now < station.due) continue;
            Empire owner = ModernDiplomacySystem.Living(station.owner), target = ModernDiplomacySystem.Living(station.target);
            int kind = station.op;
            station.op = -1;
            if (owner == null || target == null) continue;
            float chance = Chance(station, kind), exposure = Exposure(station, kind);
            if (Random.value < chance)
            {
                station.done++;
                string gain = Effect(owner, target, kind);
                EventRecorder.RecordRoutine(owner, string.Format(LM.Get("intel_done_" + kind + "_history"), ModernDiplomacySystem.Name(owner), ModernDiplomacySystem.Name(target), gain));
            }
            if (Random.value >= exposure) continue;
            station.blown++;
            station.depth *= R.blown_keep;
            ModernDiplomacySystem.Grudge(target, owner, R.grudge, R.grudge_years, "spy");
            if (EnvoySystem.Level(owner, target) >= EnvoySystem.Ambassador) EnvoySystem.Set(target, owner, EnvoySystem.Charge, false, false);
            if (WorldOrderSystem.ColdWarBetween(owner.CoreKingdom, target.CoreKingdom) is { } war) war.tension = Mathf.Min(99f, war.tension + R.tension);
            ModernDiplomacySystem.Record("intel_blown_history", target, owner, ModernDiplomacySystem.Name(target), ModernDiplomacySystem.Name(owner), OpName(kind));
        }
    }

    // 每年：经费、根底；当局在交恶的大国设站、派差事
    internal static void Yearly(List<Empire> states, List<Empire> greats)
    {
        foreach (StationData station in Data.stations.ToList())
        {
            Empire owner = ModernDiplomacySystem.Living(station.owner), target = ModernDiplomacySystem.Living(station.target);
            if (owner == null || target == null) continue;
            int cost = StationCost(owner);
            if (owner.CoreKingdom.GetMoney() < cost)
            {
                // 断了经费：根底流失，流光了就撤
                station.depth -= R.growth;
                if (station.depth <= 0f) Data.stations.Remove(station);
                continue;
            }
            owner.CoreKingdom.SubMoney(cost, TreasuryCategory.Diplomacy);
            station.depth = Mathf.Min(100f, station.depth + R.growth + (EnvoySystem.Level(owner, target) >= EnvoySystem.Ambassador ? R.embassy_growth : 0f));
        }
        if (DiplomacyLaws.Blocked(DiplomacyLaws.Kind.Pact)) return;
        foreach (Empire great in greats)
        {
            List<StationData> mine = Of(great).ToList();
            foreach (StationData station in mine)
            {
                Empire target = ModernDiplomacySystem.Living(station.target);
                if (target == null || station.by_player) continue;
                if (WorldOrderSystem.SameBloc(great.CoreKingdom, target.CoreKingdom) || DiplomacyLedger.Opinion(great.CoreKingdom, target.CoreKingdom) > 20)
                {
                    Data.stations.Remove(station);
                    continue;
                }
                if (Random.value >= R.ai_chance || great.CoreKingdom.GetMoney() < OpCost(great, Sabotage) * 5) continue;
                List<int> options = Enumerable.Range(0, Kinds).Where(kind => CanRun(great, target, kind) == null).ToList();
                if (options.Count > 0) Run(great, target, options[Random.Range(0, options.Count)]);
            }
            if (mine.Count >= R.ai_stations || great.CoreKingdom.GetMoney() < StationCost(great) * 10) continue;
            Empire foe = states.Where(other => other != great && Station(great, other) == null && (greats.Contains(other) || great.IsNeighbourWith(other.CoreKingdom)) &&
                                               DiplomacyLedger.Opinion(great.CoreKingdom, other.CoreKingdom) <= R.ai_opinion)
                .OrderBy(other => DiplomacyLedger.Opinion(great.CoreKingdom, other.CoreKingdom)).FirstOrDefault();
            if (foe != null) Open(great, foe, false);
        }
    }
}
