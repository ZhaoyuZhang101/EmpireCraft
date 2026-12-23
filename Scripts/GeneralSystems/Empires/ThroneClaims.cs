using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 乱世里的帝号(用户 2026-12-24 "乱世归乱世可是称帝也太多了""尽量做到从五胡十六国慢慢过渡到后三国""也有可能是南北朝""要自然而不是写死")：
// 华夏天下没有共主时，帝号立不立得住只看国势——占天下几成城与几成国力的平均——离最强的一家有多远：
//   · 群雄都弱，够得上的有好几家；有人做大，门槛跟着涨，够得上的自己变少。不设名额、年限，最后剩两家还是三家由打出来的局面定；
//   · 不够的先称王(见 EmpireFormationService、ImperialLegitimacyChallengeService、VassalCourt.Monthly)；
//   · 已称帝的国势远远落在后面，每年有机会去帝号称王，落得越远机会越大；朝廷照旧(同藩国的朝堂，见 VassalCourt)，做大了可以再称帝。
//     称了王的被吞并时举国并入(见 WarGoalSystem.CedeCities)，小国因此越并越少。
// 传国玉玺在手的、刚失天命的前朝是正朔所在，不去帝号。算式在 EmpireFormationRules，数值在 HegemonRules.json 的 throne_*
public static class ThroneClaims
{
    private static MapBox _world;
    // 天下主核心 → 各家国势(按中央)、算的时间
    private static readonly Dictionary<long, (double at, Dictionary<Kingdom, float> weight)> Weights = new();

    private static bool Applies(Kingdom core, EmpireCore lead) =>
        lead != null && lead.mandate_kingdom_id < 0 && TianxiaSystem.Phase(lead) != TianxiaSystem.Minor && RealmNamingSystem.IsHuaxia(core) &&
        !SubTianxia.Is(core) && !StateModernization.IsModernPower(core) && ZhouEraSystem.SphereOf(core) == null;

    private static Dictionary<Kingdom, float> WeightsOf(EmpireCore lead, Dictionary<Kingdom, int> held = null, int total = 0)
    {
        if (!ReferenceEquals(_world, World.world))
        {
            Weights.Clear();
            _world = World.world;
        }
        double now = World.world.getCurWorldTime();
        if (held == null)
        {
            if (Weights.TryGetValue(lead.id, out var kept) && now >= kept.at && Date.getYearsSince(kept.at) < 1) return kept.weight;
            (held, total) = TianxiaSystem.Holdings(lead);
        }
        // 都城在外的(草原的汗国占着几座城)只算城，不拿它在外面的国力来比
        var power = held.Keys.Where(holder => holder?.data != null && !holder.isRekt() && !holder.wild)
            .ToDictionary(holder => holder, holder => TianxiaSystem.LeadOf(holder.capital) == lead ? Math.Max(0d, WarSituation.Power(holder)) : -1d);
        double all = power.Values.Where(value => value > 0d).Sum();
        var weight = power.ToDictionary(pair => pair.Key, pair => EmpireFormationRules.ThroneWeight(held[pair.Key], total, pair.Value, all));
        Weights[lead.id] = (now, weight);
        return weight;
    }

    // 国势还撑不起帝号：own 自己的，need 眼下要多少；撑得起、不归这条管的返回 false
    public static bool Short(Kingdom kingdom, out float own, out float need)
    {
        own = need = 0f;
        Kingdom core = SubTianxia.Core(kingdom);
        if (core?.capital == null) return false;
        EmpireCore lead = TianxiaSystem.LeadOf(core.capital);
        if (!Applies(core, lead)) return false;
        Dictionary<Kingdom, float> weights = WeightsOf(lead);
        weights.TryGetValue(EmpireCoreControl.Sovereign(core) ?? core, out own);
        HegemonRules rules = HegemonRules.Config;
        need = EmpireFormationRules.ThroneBar(weights.Values.DefaultIfEmpty(0f).Max(), rules.throne_ratio, rules.throne_floor);
        return own < need;
    }

    public static bool Short(Kingdom kingdom) => Short(kingdom, out _, out _);

    // 每年(见 TianxiaSystem.Settle，天下无主时)：国势远远落在后面的去帝号称王
    public static void Yearly(EmpireCore lead, Dictionary<Kingdom, int> held, int total, string name)
    {
        try
        {
            if (lead == null || total <= 0) return;
            Dictionary<Kingdom, float> weights = WeightsOf(lead, held, total);
            HegemonRules rules = HegemonRules.Config;
            float need = EmpireFormationRules.ThroneBar(weights.Values.DefaultIfEmpty(0f).Max(), rules.throne_ratio, rules.throne_floor);
            foreach (KeyValuePair<Kingdom, float> pair in weights)
            {
                Kingdom core = pair.Key;
                if (!core.IsEmpire() || TianxiaSystem.LeadOf(core.capital) != lead || !Applies(core, lead) || VassalCourt.StyledAsKing(core) ||
                    core.GetRegime()?.type != RegimeType.LvLing) continue;
                float chance = EmpireFormationRules.LapseChance(pair.Value, need, rules.throne_keep, rules.throne_lapse);
                if (chance <= 0f || UnityEngine.Random.value >= chance || Orthodox(core, lead) || TerminalHost.HoldsAffair(core.GetEmpire()) ||
                    WarSituation.Overstretched(core)) continue;
                if (VassalCourt.Humble(core))
                    LogService.LogInfo($"[EmpireCraft][乱世帝号] {name}：{core.GetKingdomName()} 国势 {pair.Value:P0}，称帝要 {need:P0}，去帝号称王");
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][乱世帝号] {name} 结算失败: {exception.Message}");
        }
    }

    // 正朔所在：玉玺在手，或刚失天命的前朝
    private static bool Orthodox(Kingdom core, EmpireCore lead) => lead.mandate_former_kingdom_id == core.id || ImperialSealSystem.Holds(core);
}
