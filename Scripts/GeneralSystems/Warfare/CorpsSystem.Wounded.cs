using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 伤兵与溃卒(用户 2026-12-30)：交战折损以前全算阵亡，一场大战就把一国的青壮打空。现在分成三份——
//   · 伤兵：随军养着(CorpsData.wounded)，每月好一批归队，落了残疾的、军里已经满员的回乡；断粮、被围时好不了还死得多；
//     溃退时丢下几成，被围着散了的一个也带不走；
//   · 溃卒：逃散回乡，还回来源城的人口(在别国地界上的只回得来几成)。打散在城外的一路抢掠，记作扰民(见 TroopConduct)；
//   · 余下的才是阵亡。
// 这个月军中少多少人不变，会战的胜负不受影响。只管交战与追杀；饥疫、海难、投降照旧。佣兵的账在团里，不分。数值在 TroopRules.json
public static partial class CorpsSystem
{
    // 交战折损 amount 人；won 这一边的战况(0～1)，chased 溃退时被追杀的。返回逃散了多少人
    internal static float BattleLosses(Kingdom kingdom, CorpsData corps, float amount, float won, bool chased = false)
    {
        TroopRules rules = TroopRules.Config;
        if (corps == null || amount <= 0f) return 0f;
        amount = Mathf.Min(amount, corps.strength);
        if (!rules.use_wounded || kingdom?.data == null || corps.company_id >= 0L)
        {
            Casualties(corps, amount);
            return 0f;
        }
        bool abroad = Zone(corps)?.city?.kingdom is not { } ground || FrontSystem.Realm(ground) != FrontSystem.Realm(kingdom);
        (float hurt, float gone) = rules.Split(won, chased, abroad);
        // 兵员来源少了多少，照来源各分一份；凭空增派的没有来源，只记人数
        var before = new List<(LegionPopulationContribution origin, float size)>(corps.population.Count);
        foreach (LegionPopulationContribution origin in corps.population)
            if (origin != null && origin.size > 0f) before.Add((origin, origin.size));
        Casualties(corps, amount);
        corps.wounded_men += amount * hurt;
        // 来源账比兵力多出来的(兵力另有改动、来源没跟上)，这回一并抹平，不算这一仗折的
        float cut = 0f;
        foreach ((LegionPopulationContribution origin, float size) in before) cut += Mathf.Max(0f, size - origin.size);
        float real = cut > amount ? amount / cut : 1f;
        bool returned = false;
        foreach ((LegionPopulationContribution origin, float size) in before)
        {
            float lost = (size - origin.size) * real;
            if (lost <= 0f) continue;
            if (hurt > 0f) Pool(corps.wounded ??= new List<LegionPopulationContribution>(), origin, lost * hurt);
            if (gone > 0f) returned |= ReturnHome(kingdom, corps, origin, lost * gone);
        }
        if (returned) CityPopulationSystem.InvalidateHouseholdCaches();
        return amount * gone;
    }

    private static void Pool(List<LegionPopulationContribution> into, LegionPopulationContribution origin, float size)
    {
        if (size <= 0f) return;
        foreach (LegionPopulationContribution other in into)
        {
            if (other == null || other.city_id != origin.city_id || other.social_class != origin.social_class || other.culture != origin.culture ||
                other.species != origin.species || other.ideology != origin.ideology) continue;
            other.trained = LegionPopulationRules.Merge(other.trained, other.size, origin.trained, size);
            other.size += size;
            return;
        }
        into.Add(new LegionPopulationContribution
        {
            city_id = origin.city_id, social_class = origin.social_class, culture = origin.culture, species = origin.species, ideology = origin.ideology,
            size = size, trained = origin.trained
        });
    }

    // 还回来源城；城丢了的还回驻地
    private static bool ReturnHome(Kingdom kingdom, CorpsData corps, LegionPopulationContribution origin, float size)
    {
        City city = World.world.cities.get(origin.city_id) is City source && source.data != null && !source.isRekt() && source.kingdom == kingdom
            ? source : Home(corps);
        if (city == null || size <= 0f) return false;
        CityPopulationSystem.AddBackground(city, origin.social_class == SocialClass.Army ? SocialClass.Peasant : origin.social_class,
            origin.culture, origin.species, origin.ideology, size);
        NaturalizationSystem.Returned(city, size, origin.trained);
        return true;
    }

    private static void ScaleWounded(CorpsData corps, float keep)
    {
        keep = Mathf.Clamp01(keep);
        corps.wounded_men *= keep;
        if (corps.wounded_men < 0.5f || keep <= 0f)
        {
            corps.wounded_men = 0f;
            corps.wounded = null;
            return;
        }
        if (corps.wounded != null)
            foreach (LegionPopulationContribution origin in corps.wounded) origin.size *= keep;
    }

    // 溃退：丢下几成伤兵
    internal static void AbandonWounded(CorpsData corps)
    {
        if (corps != null && corps.wounded_men > 0f) ScaleWounded(corps, 1f - TroopRules.Config.abandon);
    }

    // 军没了、改投别国：伤兵回乡；被围着散的一个也带不走
    private static void DischargeWounded(Kingdom kingdom, CorpsData corps)
    {
        if (corps == null || corps.wounded_men <= 0f) return;
        bool returned = false;
        if (corps.pocket_months <= 0 && corps.wounded != null && kingdom?.data != null && !kingdom.isRekt())
            foreach (LegionPopulationContribution origin in corps.wounded) returned |= ReturnHome(kingdom, corps, origin, origin.size);
        ScaleWounded(corps, 0f);
        if (returned) CityPopulationSystem.InvalidateHouseholdCaches();
    }

    private static void MergeWounded(CorpsData into, CorpsData small)
    {
        if (small.wounded_men <= 0f) return;
        into.wounded_men += small.wounded_men;
        if (small.wounded != null)
            foreach (LegionPopulationContribution origin in small.wounded) Pool(into.wounded ??= new List<LegionPopulationContribution>(), origin, origin.size);
        ScaleWounded(small, 0f);
    }

    // 每月：死一批、好一批。归队的是老兵，不冲淡经验
    private static void TendWounded(Kingdom kingdom)
    {
        TroopRules rules = TroopRules.Config;
        bool returned = false;
        foreach (CorpsData corps in Of(kingdom))
        {
            if (corps.wounded_men <= 0f || corps.embarked) continue;
            float men = corps.wounded_men;
            (float dead, float healed) = rules.Tend(men, corps.pocket_months > 0 || corps.supply < 0.5f);
            if (healed > 0f)
            {
                float back = Mathf.Min(men * healed * rules.heal_back, Deficit(kingdom, corps)), share = back / men;
                if (corps.strength < 1f) back = share = 0f;
                corps.strength += back;
                if (corps.wounded != null)
                    foreach (LegionPopulationContribution origin in corps.wounded)
                    {
                        Pool(corps.population, origin, origin.size * share);
                        returned |= ReturnHome(kingdom, corps, origin, origin.size * (healed - share));
                    }
            }
            ScaleWounded(corps, 1f - dead - healed);
        }
        if (returned) CityPopulationSystem.InvalidateHouseholdCaches();
    }
}
