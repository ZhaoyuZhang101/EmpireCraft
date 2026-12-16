using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 临阵打法：手令里给一支军定的(固守 hold、驰援 rush、诱敌 lure)，数值见 StateAffairs.json 的 tactics。
// 跟着手令走：手令撤了、作废了，打法就不算数(见 CorpsDirectOrders)。不存档
public static class CorpsTactics
{
    private static readonly Dictionary<long, string> Chosen = new();

    public static void ResetWorldState() => Chosen.Clear();

    public static void Set(CorpsData corps, string tactic)
    {
        if (corps == null) return;
        if (StateAffairsRules.Tactic(StateAffairsRules.Config, tactic) == null) Chosen.Remove(corps.id);
        else Chosen[corps.id] = tactic;
    }

    public static string Of(CorpsData corps) =>
        corps != null && Chosen.Count > 0 && CorpsDirectOrders.Has(corps) && Chosen.TryGetValue(corps.id, out string tactic) ? tactic : null;

    private static TacticRule Rule(CorpsData corps) =>
        Chosen.Count == 0 ? null : StateAffairsRules.Tactic(StateAffairsRules.Config, Of(corps));

    public static float Power(CorpsData corps, bool attacking) => Rule(corps) is { } rule ? attacking ? rule.attack : rule.defend : 1f;

    public static float OwnLoss(CorpsData corps) => Rule(corps)?.own_loss ?? 1f;

    // 这一边的打法让对面的伤亡乘多少
    public static float FoeLoss(IEnumerable<CorpsData> side) =>
        Chosen.Count == 0 ? 1f : StateAffairsRules.Spread(side.Select(corps => (corps.strength, Rule(corps)?.foe_loss ?? 1f)));

    // 诱敌得手：ratio 是这一边的战况，过了线对面组织度另扣多少
    public static float Rout(IEnumerable<CorpsData> side, float ratio)
    {
        if (Chosen.Count == 0) return 0f;
        float most = 0f;
        foreach (CorpsData corps in side)
            if (Rule(corps) is { rout: > 0f } rule && ratio >= rule.rout && rule.rout_org > most) most = rule.rout_org;
        return most;
    }
}

public static partial class CorpsSystem
{
    // 从驻地直奔一处大约走几个月(没有现成路线，按直线块数；同 EtaMonths 的速度)
    public static int MarchMonths(CorpsData corps, TileZone goal)
    {
        TileZone here = Zone(corps);
        if (here == null || goal == null || here == goal) return 0;
        float rate = MarchZonesPerSecond * CorpsArmSystem.Speed(CorpsArmSystem.Of(corps));
        return rate <= 0f ? 0 : Mathf.Max(0, Mathf.RoundToInt(ZoneDistance(here, goal) / rate / 5f));
    }
}
