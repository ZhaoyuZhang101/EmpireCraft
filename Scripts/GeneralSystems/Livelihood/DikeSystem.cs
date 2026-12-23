using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 河工(用户 2026-12-22 "继续做后面几条末年设定"，选了"河工失修决口"，对策走朝堂奏议，"只决口不改道")：
//   · 一个帝国的河堤一并算(0~1，1 完好)：每年照例坏一点，吏治积弊重、打着仗、国库空了坏得快；
//   · 沿河的城(城里多水的地块够多，见 CityGeographySystem.River)河堤越坏越容易决口，一年至多决几城：
//     照水灾减产(见 DisasterSystem.Flood)，大决死人、冲走存粮、毁掉村镇；决口当年安定度降；河道不改；
//   · 治河(见 TempFac_治河)：河堤修复如新，沿河各城记一笔大兴土木的工役；末世治河民夫聚在一处，有机会就地起事。
// 数在 LateDynastyRules.json 的 dike 一节。年结(见 LateDynasty)，只在主线程
public static class DikeSystem
{
    private static LateDynastyRules.DikeRules Rules => LateDynastyRules.Config.dike;

    // 决了口的城：到什么时候、几级(只管这一年的安定度，不进存档)
    private static readonly Dictionary<long, (double until, int level)> Breached = new();
    private static object _world;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    public static bool Applies(Empire empire) => Rules.enabled && empire?.data != null && !empire.isRekt() && empire.CoreKingdom != null &&
                                                 DynasticCycleSystem.Applies(empire);

    // 河堤完好几成(没算过按完好)
    public static float Dike(Empire empire) => empire?.data == null || empire.data.dike < 0f ? 1f : Mathf.Clamp01(empire.data.dike);

    // 帝国里沿河的城
    public static List<City> RiverCities(Empire empire)
    {
        var result = new List<City>();
        if (empire?.CoreKingdom == null) return result;
        var seen = new HashSet<Kingdom>();
        foreach (Kingdom kingdom in new[] { empire.CoreKingdom }.Concat(empire.kingdoms_list?.ToList() ?? new List<Kingdom>()))
        {
            if (kingdom?.cities == null || kingdom.isRekt() || !seen.Add(kingdom)) continue;
            foreach (City city in kingdom.cities)
                if (Alive(city) && CityGeographySystem.River(city) >= Rules.min_river) result.Add(city);
        }
        return result;
    }

    // 决口的城当年安定度扣多少：照决口的等级折(寻常水灾不算)
    public static float StabilityLoss(City city)
    {
        if (Breached.Count == 0 || !Alive(city) || !ReferenceEquals(_world, World.world)) return 0f;
        if (!Breached.TryGetValue(city.data.id, out var breach)) return 0f;
        if (World.world.getCurWorldTime() < breach.until) return Rules.stability * breach.level / (float)DisasterSystem.Major;
        Breached.Remove(city.data.id);
        return 0f;
    }

    // 年结：河堤坏一截，沿河的城看决不决口
    public static void Yearly(Empire empire)
    {
        if (!Applies(empire)) return;
        var data = empire.data;
        float before = Dike(empire);
        bool atWar = empire.CoreKingdom.getWars().Any();
        data.dike = Rules.Decay(before, MaladySystem.Severity(empire, MaladySystem.Graft), atWar, empire.CurrentMoney < 0);
        float dike = data.dike;
        if (dike >= 0.999f) return;
        var flooded = new List<City>();
        foreach (City city in RiverCities(empire).OrderBy(_ => UnityEngine.Random.value))
        {
            if (flooded.Count >= Rules.max_floods) break;
            if (UnityEngine.Random.value < Rules.FloodChance(dike, CityGeographySystem.River(city))) flooded.Add(city);
        }
        if (flooded.Count == 0) return;
        int level = Rules.FloodLevel(dike);
        int dead = 0;
        foreach (City city in flooded) dead += Flood(city, level);
        string names = string.Join(LM.Get("list_separator"), flooded.Take(3).Select(city => city.GetCityName()));
        string text = string.Format(LM.Get(level >= DisasterSystem.Major ? "dike_breach_major_history" : "dike_breach_history"),
            names, flooded.Count);
        EventRecorder.Record(empire, text, empire.EmperorPerson, empire.CoreKingdom);
        LogService.LogInfo($"[EmpireCraft][河工] {empire.data.name} 河堤 {dike:P0}，决 {flooded.Count} 城(级 {level})，死 {dead}");
    }

    // 决口：照水灾减产；大决死人、冲走存粮、毁村镇。返回死了多少
    private static int Flood(City city, int level)
    {
        DisasterSystem.Flood(city, level);
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            Breached.Clear();
        }
        Breached[city.data.id] = (World.world.getCurWorldTime() + YearlyStagger.YearSeconds, level);
        if (!CityPopulationSystem.AbstractPopulationEnabled) return 0;
        float scale = level / (float)DisasterSystem.Major;
        int dead = ScorchedEarthSystem.Kill(city, Rules.flood_death * scale);
        int food = Mathf.FloorToInt(MarketSystem.Stock(city, MarketSystem.Good.Food) * Rules.flood_food * scale);
        if (food > 0) PopulationEconomySystem.TakeFood(city, food);
        if (level >= DisasterSystem.Major)
        {
            // 关城筑在高处险要，不随村镇冲毁
            List<RuralSettlement> villages = RuralSettlementSystem.InCity(city)
                .Where(village => village != null && !village.fort && village.ruined_at < 0d).ToList();
            int razed = Mathf.FloorToInt(villages.Count * Rules.raze);
            foreach (RuralSettlement village in villages.OrderBy(_ => UnityEngine.Random.value).Take(razed))
                RuralSettlementSystem.Raze(village);
        }
        return dead;
    }

    // 治河(见 TempFac_治河)：河堤修复，沿河各城记大兴土木；末世民夫聚众，可能就地起事。返回修的城数、起事的城(没有为空)
    public static (int cities, City rose) Works(Empire empire)
    {
        var data = empire.data;
        List<City> cities = RiverCities(empire);
        data.dike = 1f;
        data.dike_works_at = World.world.getCurWorldTime();
        if (cities.Count > 0) CorveeSystem.Add(empire.CoreKingdom, cities.Count * Rules.works_labor, true);
        City rose = null;
        if (cities.Count > 0 && DynasticCycleSystem.InCrisis(empire) && UnityEngine.Random.value < Rules.works_unrest)
        {
            City site = cities.Where(city => city != empire.CoreKingdom.capital && city.kingdom != null && city.kingdom.capital != city)
                .OrderByDescending(CityPopulationSystem.Households).FirstOrDefault();
            if (site != null && LateDynasty.Raise(site, default, "rebellion_reason_corvee",
                    string.Format(LM.Get("dike_works_rising_detail"), site.GetCityName()), 0.6f, "dike_works_rising_history") != null)
                rose = site;
        }
        return (cities.Count, rose);
    }
}
