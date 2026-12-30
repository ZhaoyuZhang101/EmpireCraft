using System;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 农奴与庄园(用户 2026-12-28 选定)：立了庄园经济、还没废农奴制的西方封建国家，乡下的城有一部分人是农奴。
//   · 领主按农奴多少收劳役代金(进本城的钱，筑城堡用得上)，国王的商税少收，城里添人也慢；
//   · 邻近有特许市镇的，农奴逃过去就是自由人；
//   · 大疫死了人，人手短缺，领主要么减租松绑，要么锁得更紧——市镇多的国家多半松，领主兵强又没有市镇的多半紧，
//     历次攒下来，一边渐渐没了农奴，一边越收越严；
//   · 收紧、苛政攒怨气，满了就起事(走农民起义的流程，见 LandEconomySystem.StartSerfRebellion)。
// 数值在 SerfdomRules.json。每月一次，只在主线程；各城错开月份，一年轮一回
public static class SerfdomSystem
{
    public const string Feature = "serfdom", AbolishedFeature = "serfdom_abolished";

    private static SerfdomRules Rules => SerfdomRules.Config;
    private static int _months;

    // 这一国眼下有没有农奴制
    public static bool Bound(Kingdom kingdom)
    {
        if (!Rules.enabled || !Merchants.Western(kingdom)) return false;
        string culture = CultureService.GetInstitutionCulture(kingdom.GetEmpire()?.CoreKingdom ?? kingdom);
        return CultureService.IsValidCulture(culture) && InstitutionSystem.HasFeature(culture, Feature) &&
               !InstitutionSystem.HasFeature(culture, AbolishedFeature);
    }

    public static float Share(City city) => !Rules.enabled || city?.data == null ? 0f : city.GetOrCreate().serf_share;
    public static float Anger(City city) => city?.data == null ? 0f : city.GetOrCreate().serf_anger;

    // 国王收的商税(TreasurySystem.CollectResidentTax)、出生率(CityPopulationSystem.GetGrowthFactors)
    public static float TaxFactor(City city, TreasuryCategory category) =>
        category == TreasuryCategory.CommercialTax ? Rules.KingFactor(Share(city)) : 1f;
    // 怨气扣安定度(见 LateDynasty.StabilityLoss)
    public static float StabilityLoss(City city) => Share(city) > 0f ? Rules.Unrest(Anger(city)) : 0f;
    // 城里压不住了没有(见 LandEconomySystem.StartSerfRebellion)
    public static bool Loose(City city) => !TreasurySystem.Enabled(city) || CityStabilitySystem.Effective(city) < Rules.rise_stability;
    public static float BirthFactor(City city) => Rules.BirthFactor(Share(city));

    // 悬停、封地窗口：占几成、怨气几档；没有农奴的返回空
    public static (string text, string hex) Text(City city)
    {
        float share = Share(city);
        if (share < 0.01f) return (null, null);
        int grade = SerfdomRules.Grade(Anger(city));
        return (string.Format(LM.Get("serf_value"), Mathf.RoundToInt(share * 100f), LM.Get("serf_mood_" + grade)),
            grade == 2 ? "#D0604C" : grade == 1 ? "#D9934A" : "#7DB86A");
    }

    public static void ResetWorldState() => _months = 0;

    public static void Monthly()
    {
        if (!Rules.enabled || !CityPopulationSystem.AbstractPopulationEnabled) return;
        _months++;
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Merchants.Alive(kingdom) || kingdom.cities == null) continue;
            try
            {
                Step(kingdom);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][农奴] {kingdom.data.name} 结算失败: {exception}");
            }
        }
    }

    private static void Step(Kingdom kingdom)
    {
        bool bound = Bound(kingdom);
        float towns = -1f;
        foreach (City city in kingdom.cities.ToList())
        {
            if (!Merchants.Alive(city) || city.kingdom != kingdom) continue;
            var data = city.GetOrCreate();
            if (bound && data.plague > 0f) data.serf_short = Rules.Shorter(data.serf_short, data.plague);
            if ((city.id + _months) % 12 != 0 || !bound && data.serf_share <= 0f) continue;
            if (towns < 0f) towns = kingdom.cities.Count(town => TownCharterSystem.Charter(town) > MerchantRules.None) / (float)Math.Max(1, kingdom.cities.Count);
            Yearly(kingdom, city, data, bound, towns);
        }
    }

    private static void Yearly(Kingdom kingdom, City city, CityExtension.CityExtraData data, bool bound, float towns)
    {
        float lords = RoyalPower.PrivateShare(city);
        float target = bound ? Rules.Target(TownCharterSystem.Charter(city), CityConstructionSystem.Wealth(city), lords, towns, data.serf_bond) : 0f;
        // 头一回算，占比、怨气直接按应有之数
        bool first = bound && !data.serf_known;
        data.serf_known = bound;
        data.serf_share = first ? target : Rules.Next(data.serf_share, target, bound);
        if (!bound)
        {
            data.serf_anger = data.serf_short = data.serf_bond = 0f;
            return;
        }
        long dues = Merchants.Take(city, (long)(Merchants.Cash(city) * Rules.Dues(data.serf_share)));
        if (dues > 0L) city.AddMoney(Merchants.Int(dues), TreasuryCategory.LandTax);
        Flee(city, data);
        Decide(kingdom, city, data, lords, towns);
        data.serf_anger = Rules.Anger(data.serf_anger, data.serf_share, data.serf_short, HarshRuleSystem.GetRealmBurden(kingdom), first);
        data.serf_short = Mathf.Max(0f, data.serf_short - Rules.short_fade);
        double last = kingdom.GetOrCreate().serf_rose_at;
        float gap = last < 0d ? 1000f : Date.getYearsSince(last);
        if (UnityEngine.Random.value < Rules.RiseChance(data.serf_anger, gap)) Rise(kingdom, city, data);
    }

    // 逃进相邻的特许市镇，不论哪一国的，交着战的不去
    private static void Flee(City city, CityExtension.CityExtraData data)
    {
        if (city.neighbours_cities == null || UnityEngine.Random.value >= Rules.FleeChance(data.serf_share)) return;
        City town = null;
        foreach (City near in city.neighbours_cities)
        {
            if (!Merchants.Alive(near) || TownCharterSystem.Charter(near) == MerchantRules.None || near.kingdom != city.kingdom && near.kingdom.isInWarWith(city.kingdom)) continue;
            if (town == null || TownCharterSystem.Charter(near) > TownCharterSystem.Charter(town)) town = near;
        }
        if (town == null) return;
        float moved = CityPopulationSystem.TransferCivilianBackground(city, town, CityPopulationSystem.CivilianBackground(city) * Rules.FleeShare(data.serf_share));
        if (moved < 1f) return;
        data.serf_anger = Mathf.Max(0f, data.serf_anger - Rules.flee_calm);
        data.serf_short = Mathf.Min(1f, data.serf_short + Rules.flee_short);
        LogService.LogInfo($"[EmpireCraft][农奴] {city.data.name} 逃 {moved:0} 人到 {town.data.name}");
        var realm = city.kingdom.GetOrCreate();
        // 一国只在头一回说一声
        if (realm.serf_fled) return;
        realm.serf_fled = true;
        Tell(city.kingdom, "serf_fled_log", city.GetCityName(), town.GetCityName());
    }

    private static void Decide(Kingdom kingdom, City city, CityExtension.CityExtraData data, float lords, float towns)
    {
        float years = data.serf_decided_at < 0d ? 1000f : Date.getYearsSince(data.serf_decided_at);
        int choice = Rules.Decide(data.serf_short, years, lords, towns, UnityEngine.Random.value);
        if (choice == SerfdomRules.Wait) return;
        data.serf_decided_at = World.world.getCurWorldTime();
        data.serf_bond = Rules.Bond(data.serf_bond, choice);
        data.serf_anger = Mathf.Clamp(data.serf_anger + (choice == SerfdomRules.Harden ? Rules.harden_anger : -Rules.loosen_calm), 0f, 100f);
        Tell(kingdom, choice == SerfdomRules.Harden ? "serf_hardened_log" : "serf_loosened_log", city.GetCityName());
    }

    private static void Rise(Kingdom kingdom, City city, CityExtension.CityExtraData data)
    {
        if (LandEconomySystem.StartSerfRebellion(city, Rules.rise_fervor) == null) return;
        data.serf_anger = Rules.rise_left;
        kingdom.GetOrCreate().serf_rose_at = World.world.getCurWorldTime();
        LogService.LogInfo($"[EmpireCraft][农奴] {city.data.name} 农奴起事");
    }

    private static void Tell(Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"[EmpireCraft][农奴] {text}");
    }
}
