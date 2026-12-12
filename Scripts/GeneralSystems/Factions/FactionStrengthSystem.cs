using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 派系占比按实力定(用户 2026-12-10 "朝堂的派系还是太固定了"，选先做"占比按实力定")：
// 以前每派每年都按"0.25 + 首领名望 + 阶层势力"往上加、满了按比例挤别派，各派加得差不多，几十年后被拉成平均数
// (四派的朝堂永远各 25%)。现在每年先算各派的"实力应得"，实际占比向它靠拢：
//   · 官职：在任成员按官阶算分量(一品 9 … 九品 1，不入品的 2)，议事会(内阁、老中、选帝侯团……)每席再 +6；
//   · 名望：首领名望 + 成员名望的两成；
//   · 阶层：阶层势力(FactionClassSystem.ClassPower)；
//   三项各按本朝合计折成份额，按 45% / 20% / 35% 加权(哪一项本朝全为零就不计、权重摊给其余两项)；
//   · 圣眷(朝堂博弈的帝国)：0~100 折成 ×0.7~×1.3；没有首领的派系 ×0.5；
//   · 强者愈强：加权后取 1.3 次方再归一，实力领先的一派会真正坐大(一派独大由 FactionBalanceSystem 的制衡与积弊压回去)。
// 实际占比每年向应得靠拢四分之一(至少 1、至多 8)；奏议成败、清洗、扶植这些事件仍直接改占比，之后几年慢慢回到实力上。
// 只管不开议会、没有政党的朝堂(议会制的占比按议席，见 PartySystem)；帝国在 EmpireCraftEmpireBehCheckCabinet 年结，
// 独立王国的简化朝堂在 InstitutionSystem.TickKingdomCourt 年结。
public static class FactionStrengthSystem
{
    private const float OfficeWeight = 0.45f, RenownWeight = 0.2f, ClassWeight = 0.35f;
    private const float SeatWeight = 6f, UnrankedWeight = 2f, MemberRenownShare = 0.2f;
    private const float LeaderlessFactor = 0.5f, Dominance = 1.3f;
    private const float PullRate = 0.25f;
    private const int MaxStep = 8;

    public readonly struct Breakdown
    {
        public readonly float Office, Renown, Class, Favor;
        public readonly int Target;

        public Breakdown(float office, float renown, float @class, float favor, int target)
        {
            Office = office;
            Renown = renown;
            Class = @class;
            Favor = favor;
            Target = target;
        }
    }

    // 最近一次结算的应得与构成(派系 id → 构成)，只给界面看，不存档
    private static readonly Dictionary<string, Breakdown> Last = new();

    public static bool TryGet(FixedFaction faction, out Breakdown breakdown)
    {
        breakdown = default;
        return faction != null && Last.TryGetValue(faction.GetID(), out breakdown);
    }

    // 帝国：不开议会、没有政党
    public static bool Applies(Empire empire)
    {
        if (empire == null || !CourtSystem.Applies(empire) || PartySystem.IsActive(empire)) return false;
        List<FixedFaction> factions = empire.CoreKingdom?.GetRegime()?.GetPlayerFactions();
        return factions != null && !factions.Any(faction => faction != null && faction.IsParty);
    }

    // 独立王国：派系里没有政党
    public static bool AppliesToKingdom(IEnumerable<FixedFaction> factions) =>
        factions != null && !factions.Any(faction => faction != null && faction.IsParty);

    // 向应得靠拢；years 为距上回结算的年数(王国分帧扫描，一回可能不止一年)
    public static bool Pull(Kingdom kingdom, Empire empire, IEnumerable<FixedFaction> configured, float years = 1f)
    {
        if (kingdom == null || kingdom.isRekt() || configured == null) return false;
        List<FixedFaction> active = configured.Where(faction => faction != null && !faction.Ban).ToList();
        if (active.Count == 0) return false;
        Dictionary<FixedFaction, int> ratios = kingdom.GetOrCreate().FactionRatio;
        if (ratios == null) return false;
        Dictionary<FixedFaction, int> targets = Targets(empire, active);
        if (targets.Count == 0) return false;

        float rate = 1f - Mathf.Pow(1f - PullRate, Mathf.Clamp(years, 0.5f, 5f));
        int maxStep = Mathf.CeilToInt(MaxStep * Mathf.Clamp(years, 1f, 5f));
        bool changed = false;
        foreach (FixedFaction faction in active)
        {
            int current = ratios.TryGetValue(faction, out int value) ? Mathf.Max(0, value) : 0;
            int target = targets.TryGetValue(faction, out int t) ? t : 0;
            int diff = target - current;
            if (diff == 0) continue;
            int step = Mathf.RoundToInt(diff * rate);
            if (step == 0) step = Math.Sign(diff);
            step = Mathf.Clamp(step, -maxStep, maxStep);
            ratios[faction] = Mathf.Max(0, current + step);
            changed = true;
        }
        // 被禁的派系不占份额
        foreach (FixedFaction banned in ratios.Keys.Where(faction => faction != null && faction.Ban && ratios[faction] > 0).ToList())
        {
            ratios[banned] = 0;
            changed = true;
        }
        if (changed) kingdom.ClampFactionRatio();
        return changed;
    }

    // 各派应得(合计 100)
    private static Dictionary<FixedFaction, int> Targets(Empire empire, List<FixedFaction> active)
    {
        List<PersonView> council = empire != null ? CourtSystem.CouncilPeople(empire) : new List<PersonView>();
        var office = new Dictionary<FixedFaction, float>();
        var renown = new Dictionary<FixedFaction, float>();
        var classes = new Dictionary<FixedFaction, float>();
        foreach (FixedFaction faction in active)
        {
            List<PersonView> members = faction.MemberViews;
            float weight = 0f;
            foreach (PersonView member in members)
            {
                if (!member.IsOnOffice()) continue;
                OfficialRank rank = OfficialRankSystem.Of(member);
                weight += rank.Shown ? OfficialRankRules.Bottom + 1 - OfficialRankRules.Clamp(rank.Tier) : UnrankedWeight;
            }
            if (empire != null)
                weight += SeatWeight * council.Count(person => CourtSystem.FactionOf(empire, person) == faction);
            office[faction] = weight;
            PersonView leader = faction.GetLeaderPerson();
            float fame = leader.Exists ? Mathf.Max(0, leader.Renown) : 0f;
            fame += MemberRenownShare * members.Where(member => !leader.Exists || member.Id != leader.Id)
                .Sum(member => Mathf.Max(0, member.Renown));
            renown[faction] = fame;
            classes[faction] = Mathf.Max(0f, faction.ClassPower);
        }

        float officeTotal = office.Values.Sum(), renownTotal = renown.Values.Sum(), classTotal = classes.Values.Sum();
        float weightTotal = (officeTotal > 0f ? OfficeWeight : 0f) + (renownTotal > 0f ? RenownWeight : 0f) +
                            (classTotal > 0f ? ClassWeight : 0f);
        var raw = new Dictionary<FixedFaction, float>();
        var parts = new Dictionary<FixedFaction, (float office, float renown, float @class, float favor)>();
        foreach (FixedFaction faction in active)
        {
            float o = officeTotal > 0f ? office[faction] / officeTotal : 0f;
            float r = renownTotal > 0f ? renown[faction] / renownTotal : 0f;
            float c = classTotal > 0f ? classes[faction] / classTotal : 0f;
            float score = weightTotal > 0f
                ? ((officeTotal > 0f ? OfficeWeight * o : 0f) + (renownTotal > 0f ? RenownWeight * r : 0f) +
                   (classTotal > 0f ? ClassWeight * c : 0f)) / weightTotal
                : 1f / active.Count;
            float favor = empire != null ? 0.7f + Mathf.Clamp(CourtSystem.FactionState(empire, faction).favor, 0f, 100f) / 100f * 0.6f : 1f;
            score *= favor;
            if (!faction.HasLeader) score *= LeaderlessFactor;
            raw[faction] = Mathf.Pow(Mathf.Max(0f, score), Dominance);
            parts[faction] = (o, r, c, favor);
        }

        Dictionary<FixedFaction, int> targets = Apportion(raw, 100);
        foreach (FixedFaction faction in active)
        {
            (float o, float r, float c, float favor) = parts[faction];
            Last[faction.GetID()] = new Breakdown(o * 100f, r * 100f, c * 100f, favor, targets.TryGetValue(faction, out int t) ? t : 0);
        }
        return targets;
    }

    // 最大余数法分整数份额
    private static Dictionary<FixedFaction, int> Apportion(Dictionary<FixedFaction, float> weights, int total)
    {
        var result = new Dictionary<FixedFaction, int>();
        float sum = weights.Values.Sum();
        if (sum <= 0f)
        {
            if (weights.Count == 0) return result;
            weights = weights.Keys.ToDictionary(faction => faction, _ => 1f);
            sum = weights.Count;
        }
        int assigned = 0;
        var remainders = new List<(FixedFaction faction, float remainder)>();
        foreach (KeyValuePair<FixedFaction, float> pair in weights)
        {
            float exact = pair.Value / sum * total;
            int floor = Mathf.FloorToInt(exact);
            result[pair.Key] = floor;
            assigned += floor;
            remainders.Add((pair.Key, exact - floor));
        }
        foreach ((FixedFaction faction, float _) in remainders.OrderByDescending(item => item.remainder)
                     .ThenBy(item => item.faction.GetID(), StringComparer.Ordinal).Take(Mathf.Max(0, total - assigned)))
            result[faction]++;
        return result;
    }
}
