using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 私盐与盐枭(用户 2026-12-22 "继续做剩下几条末年设定")：
//   · 盐铁专营(见 TempFac_盐铁专营)起后若干年算专营；
//   · 私盐几成，帝国每年算一回：专营时底子高，苛捐杂税(积弊里的加派，见 MaladySystem)越重、王朝积弊越深越盛；
//   · 产盐之城(能开盐场的，见 FactorySystem.Suits)的商税、工税流失几成(见 LateDynasty.TaxFactor)；
//   · 私盐过了线，产盐之城的民变由盐枭领头：一起事就有钱有人，兵比寻常民变多(见 LateDynasty.OnRebellion)。
// 算法的数在 LateDynastyRules.json 的 salt 一节
public static class SaltSmuggling
{
    private const string Tag = "[EmpireCraft][私盐]";
    private const string SaltWorks = "salt_works";
    private static LateDynastyRules.SaltRules Rules => LateDynastyRules.Config.salt;

    // 各城产不产盐(按年缓存：选址看地形，一年算一回)
    private static readonly Dictionary<long, (int year, bool salt)> SaltCities = new();
    private static MapBox _world;

    public static void ResetWorldState()
    {
        SaltCities.Clear();
        _world = null;
    }

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    public static bool Monopoly(Empire empire) =>
        empire?.data != null && empire.data.salt_monopoly_at >= 0d && World.world != null &&
        Date.getYearsSince(empire.data.salt_monopoly_at) < Rules.monopoly_years;

    // 盐铁专营施行(见 TempFac_盐铁专营)
    public static void OnMonopoly(Empire empire)
    {
        if (empire?.data != null && World.world != null) empire.data.salt_monopoly_at = World.world.getCurWorldTime();
    }

    public static float Level(Empire empire) => Rules.enabled && empire?.data != null ? empire.data.salt_smuggling : 0f;

    public static bool SaltCity(City city)
    {
        if (!Alive(city)) return false;
        if (!ReferenceEquals(_world, World.world))
        {
            SaltCities.Clear();
            _world = World.world;
        }
        int year = Date.getCurrentYear();
        if (SaltCities.TryGetValue(city.data.id, out var cached) && cached.year == year) return cached.salt;
        bool salt = FactorySystem.InCity(city).Any(site => site?.units?.Any(unit => unit?.type == SaltWorks) == true) || FactorySystem.Suits(city, SaltWorks);
        SaltCities[city.data.id] = (year, salt);
        return salt;
    }

    // 产盐之城的商税、工税(见 LateDynasty.TaxFactor)
    public static float TaxFactor(City city, TreasuryCategory category)
    {
        if (!Rules.enabled || category is not (TreasuryCategory.CommercialTax or TreasuryCategory.IndustrialTax)) return 1f;
        float level = Level(city?.kingdom?.GetEmpire());
        return level <= 0f || !SaltCity(city) ? 1f : Rules.TaxFactor(level);
    }

    // 每年(帝国年结，见 ConstitutionalEconomySystem)
    public static void Yearly(Empire empire)
    {
        if (empire?.data == null) return;
        if (!Rules.enabled || !DynasticCycleSystem.Applies(empire))
        {
            empire.data.salt_smuggling = 0f;
            return;
        }
        float levies = MaladySystem.Applies(empire) ? MaladySystem.Severity(empire, MaladySystem.Levies) : 0f;
        float level = Rules.Level(Monopoly(empire), levies, DynasticCycleSystem.GetPressure(empire));
        empire.data.salt_smuggling = level;
        if (level < Rules.history_line) return;
        double noted = empire.data.salt_noted_at;
        if (noted >= 0d && Date.getYearsSince(noted) < Rules.history_years) return;
        empire.data.salt_noted_at = World.world.getCurWorldTime();
        Note(empire, string.Format(LM.Get("salt_smuggling_history"), UnityEngine.Mathf.RoundToInt(level * 100f)), default,
            empire.CoreKingdom);
    }

    // 民变起事(见 LateDynasty.OnRebellion)：产盐之城的，首领是盐枭
    public static void OnRebellion(Kingdom rebel, RebellionCauseData cause, Empire origin)
    {
        if (!Rules.enabled || origin == null || !LateDynasty.Commoner(cause.reason_key)) return;
        float level = Level(origin);
        if (!Rules.Smuggler(level)) return;
        City seat = rebel.capital;
        if (!Alive(seat) || !SaltCity(seat)) return;
        RebellionStartupService.RaiseUprisingMilitia(rebel, Rules.Bonus(level));
        if (Rules.smuggler_money > 0) rebel.AddMoney(Rules.smuggler_money, TreasuryCategory.Other);
        PersonView head = rebel.RulerPerson();
        string name = head.Alive ? head.Name : rebel.GetKingdomName();
        Note(origin, string.Format(LM.Get("salt_smuggler_rising_history"), name, seat.GetCityName(), rebel.GetKingdomName()), head,
            rebel);
    }

    private static void Note(Empire empire, string text, PersonView person, Kingdom kingdom)
    {
        EventRecorder.Record(empire, text, person, kingdom);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"{Tag} {text}");
    }
}
