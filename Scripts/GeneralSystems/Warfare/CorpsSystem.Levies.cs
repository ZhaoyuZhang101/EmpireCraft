using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 征召营(见 RegularArmy)：养着正规军的军镇，战时超出正规军员额的兵另编成营，仗打完回乡。总兵额与以前一样，只是不再混进正规军。
public static partial class CorpsSystem
{
    // 按质量折过的兵力(比强弱用)：一个练满的正规军抵三个没练过的
    public static float Power(Kingdom kingdom, bool militia = true)
    {
        if (kingdom == null) return 0f;
        float total = Reserves.TryGetValue(kingdom.id, out var reserve) ? reserve.men : 0f;
        foreach (CorpsData corps in Of(kingdom))
            if (militia || !corps.militia) total += Mathf.Max(0f, corps.strength) * RegularArmy.CombatFactor(corps);
        return total;
    }

    // men 这座军镇要征多少人，legions 折几个旧制军团；cut 养不起、缩了编；overScale 见 LegionQuotaRules
    private static void RaiseLevies(Kingdom kingdom, City city, float men, int legions, bool cut, float overScale, bool unpaid, double now,
        Dictionary<long, float> awayByParent)
    {
        List<CorpsData> camps = Of(kingdom).Where(corps => corps.levied && corps.parent_id < 0 && corps.home_city_id == city.data.id)
            .OrderByDescending(corps => corps.strength).ToList();
        if (men < RegularArmy.Rules.levy_least) men = 0f;
        int wanted = men <= 0f ? 0 : Mathf.Clamp(Mathf.CeilToInt(legions / (float)LegionsPerCorps), 1, Mathf.Max(1, Mathf.FloorToInt(men / MinCorpsMen)));
        float each = wanted > 0 ? men / wanted : 0f;
        int share = wanted > 0 ? Mathf.Max(1, Mathf.CeilToInt(legions / (float)wanted)) : 1;
        for (int i = 0; i < Mathf.Max(wanted, camps.Count); i++)
        {
            float target = i < wanted ? each : 0f;
            if (i >= camps.Count)
            {
                if (unpaid) break;
                CorpsData raised = Raise(kingdom, city, share, target, now, levied: true);
                if (raised == null) break;
                FrontSystem.Log(kingdom, string.Format(LM.Get("corps_log_levied"), city.GetCityName(), Name(raised), Mathf.RoundToInt(target)));
                continue;
            }
            CorpsData corps = camps[i];
            // 同正规军：战时只增不减，养不起、人口养不出时才缩
            corps.full = cut ? target : Mathf.Max(corps.full * overScale, target);
            corps.legions = i < wanted ? Mathf.Max(corps.legions, share) : Mathf.Max(1, corps.legions);
            awayByParent.TryGetValue(corps.id, out float away);
            float missing = corps.full - away - corps.strength;
            if (missing > 0f && corps.supply >= 0.5f && !corps.embarked && !unpaid)
                Reinforce(kingdom, corps, Mathf.Min(corps.full * ReinforceShare * _span * FormationSystem.RaiseFactor(corps) * corps.supply *
                                                    CompanySystem.MunitionsReinforce(kingdom), missing));
            else if (missing < 0f && (cut || overScale < 1f))
                Demobilize(kingdom, corps, Mathf.Min(-missing,
                    corps.strength * Mathf.Min(1f, (cut ? DemobilizeShare : OverCeilingShare) * _span) + 1f));
        }
    }

    // 连年打仗还没有一支正规军的(乱世里起家、平时不养兵的国)：择最老练的一营编成正规军
    private static void PromoteLevy(Kingdom kingdom, City city, bool unpaid, double now)
    {
        if (unpaid || Insurgent(kingdom)) return;
        CorpsData best = null;
        foreach (CorpsData corps in Of(kingdom))
        {
            if (corps.home_city_id != city.data.id || corps.parent_id >= 0) continue;
            if (corps.regular) return;
            if (corps.levied && !corps.embarked && corps.raised_at >= 0d && now >= corps.raised_at &&
                Date.getMonthsSince(corps.raised_at) >= RegularArmy.Rules.promote_months && (best == null || corps.veterancy > best.veterancy)) best = corps;
        }
        if (best == null) return;
        best.levied = false;
        FormationSystem.Reorganize(kingdom, best, FormationSystem.Resolve(kingdom, best), retrain: false);
        RegularArmy.Enlist(kingdom, best, false);
    }

    // 仗打完：征召营回乡种地
    private static void SendLeviesHome(Kingdom kingdom)
    {
        float men = 0f;
        foreach (CorpsData corps in Of(kingdom).Where(corps => corps.levied && corps.parent_id < 0 && !corps.embarked && Idle(corps)).ToList())
        {
            men += corps.strength;
            Dismiss(kingdom, corps);
        }
        if (men >= 1f) FrontSystem.Log(kingdom, string.Format(LM.Get("corps_log_levies_home"), Mathf.RoundToInt(men)));
    }

    // 整支正规军改投出得起饷的一家(见 RegularArmy.Courted)：退回新主都城，操练、老兵都还在，按常设的军养，不随兵额裁撤
    internal static void Desert(Kingdom kingdom, CorpsData corps, Kingdom to)
    {
        float veterancy = corps.veterancy;
        CaptureCorps(kingdom, corps, to);
        FormationSystem.Outsiders(to, corps);
        corps.veterancy = veterancy;
        corps.org = 60f;
        corps.grudge = 0f;
        corps.held_legions = 0;
        corps.fixed_size = false;
        if (to.capital?.getTile()?.zone is not TileZone seat) return;
        corps.zone_id = seat.id;
        corps.target_zone_id = seat.id;
    }

    // 哗变：一部分人逃散回乡，剩下的军心涣散
    internal static void Scatter(Kingdom kingdom, CorpsData corps, float gone)
    {
        Demobilize(kingdom, corps, gone);
        corps.org = Mathf.Min(corps.org, 30f);
    }
}
