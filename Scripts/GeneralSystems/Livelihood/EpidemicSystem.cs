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

// 大疫(用户 2026-12-22 "继续做后面几条末年设定"，选了"大疫沿官道传")：以前灾年里的"疫"只是减产(见 DisasterSystem)，这里是真的疫病——
//   · 起疫：连荒的城、被围的城每月有机会起疫；受了疫灾的城当场起疫；
//   · 疫势：起时几成，头几个月一月重似一月，之后慢慢退，退到几成以下疫散；疫过的城往后几年不再染；
//   · 死人：疫势满时每月死几成人(近代医药好，少死)；疫城安定度跟着降；
//   · 传：顺着修通的官道传到邻城(没路的邻城也传，少得多)；驻在疫城的军会染上，军中带着疫走，进了没疫的城就传开，染疫的军每月折兵；
//   · 一国疫城到三座记一笔史书；疫城占全帝国几成，王朝积弊跟着涨(见 LateDynasty.StrainDelta)。
// 只在无小人模式下有(人口按户数结算)；数在 LateDynastyRules.json 的 epidemic 一节。每月一次，只在主线程
public static class EpidemicSystem
{
    private static LateDynastyRules.EpidemicRules Rules => LateDynastyRules.Config.epidemic;
    private const int ChronicleCities = 3;

    private static readonly HashSet<long> Infected = new();
    // 军中的疫：军 → (疫势, 散的时候)；不进存档，读档后军中的疫就散了
    private static readonly Dictionary<long, (float level, double until)> Camps = new();
    // 正在闹疫、已记过史书的政权(疫散了再闹，另记一笔)
    private static readonly HashSet<long> Recorded = new();
    private static object _world;
    private static double _at = -1d;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    #region 对外

    public static bool Applies => Rules.enabled && CityPopulationSystem.AbstractPopulationEnabled;

    public static float Level(City city) => Alive(city) ? city.GetOrCreate().plague : 0f;

    public static bool Immune(City city)
    {
        if (!Alive(city)) return false;
        double until = city.GetOrCreate().plague_immune_until;
        return until >= 0d && World.world.getCurWorldTime() < until;
    }

    // 起疫(受疫灾的城，见 DisasterSystem.Strike)
    public static void Seed(City city, float level)
    {
        if (!Applies || !Alive(city) || Immune(city)) return;
        EnsureWorld();
        Begin(city, Mathf.Max(Rules.start, level));
    }

    // 疫城的安定度扣多少(见 LateDynasty.StabilityLoss)
    public static float StabilityLoss(City city) => Applies ? Level(city) * Rules.stability : 0f;

    // 帝国疫城占几成(见 LateDynasty.StrainDelta)
    public static float Share(Empire empire)
    {
        if (!Applies || empire?.CoreKingdom == null) return 0f;
        int all = 0, sick = 0;
        foreach (Kingdom kingdom in Members(empire))
            foreach (City city in kingdom.cities)
            {
                if (!Alive(city)) continue;
                all++;
                if (city.GetOrCreate().plague > 0f) sick++;
            }
        return all == 0 ? 0f : sick / (float)all;
    }

    public static void ResetWorldState()
    {
        Infected.Clear();
        Camps.Clear();
        Recorded.Clear();
        _world = null;
        _at = -1d;
    }

    #endregion

    #region 每月

    public static void Tick()
    {
        if (!Applies || World.world?.cities?.list == null) return;
        EnsureWorld();
        double now = World.world.getCurWorldTime();
        if (_at >= 0d && now >= _at && Date.getMonthsSince(_at) < 1) return;
        _at = now;
        try
        {
            Outbreaks();
            Progress(now);
            Armies(now);
            Chronicle();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][大疫] 月结失败: {exception.Message}");
        }
    }

    private static void EnsureWorld()
    {
        if (ReferenceEquals(_world, World.world)) return;
        _world = World.world;
        Infected.Clear();
        Camps.Clear();
        Recorded.Clear();
        _at = -1d;
        // 读档后一次：把存档里还在闹疫的城找回来
        foreach (City city in World.world.cities.list)
            if (Alive(city) && city.GetOrCreate().plague > 0f) Infected.Add(city.data.id);
    }

    // 连荒、被围的城起疫
    private static void Outbreaks()
    {
        foreach (City city in World.world.cities.list)
        {
            if (!Alive(city) || city.kingdom == null || !city.kingdom.isCiv() || Infected.Contains(city.data.id) || Immune(city)) continue;
            float chance = (FamineUnrestSystem.InFamine(city) ? Rules.famine_chance : 0f) +
                           (FrontSystem.Besieged(CityPopulationSystem.Get(city)) ? Rules.siege_chance : 0f);
            if (chance > 0f && UnityEngine.Random.value < chance) Begin(city, Rules.start);
        }
    }

    private static void Begin(City city, float level)
    {
        var data = city.GetOrCreate();
        if (data.plague > 0f) return;
        data.plague = Mathf.Clamp01(level);
        data.plague_months = 0;
        Infected.Add(city.data.id);
        LogService.LogInfo($"[EmpireCraft][大疫] {city.data.name} 起疫({level:0.00})");
    }

    // 疫城：疫势涨落、死人、传给邻城
    private static void Progress(double now)
    {
        if (Infected.Count == 0) return;
        var cities = new List<City>();
        foreach (long id in Infected.ToList())
        {
            City city = World.world.cities.get(id);
            if (!Alive(city) || city.GetOrCreate().plague <= 0f)
            {
                Infected.Remove(id);
                continue;
            }
            cities.Add(city);
        }
        // 疫城连出去的官道
        var roads = new Dictionary<long, List<long>>();
        foreach (KeyValuePair<(long, long), RoadLink> pair in RoadBuildingSystem.All)
        {
            if (pair.Value == null || pair.Value.grade <= 0) continue;
            (long a, long b) = pair.Key;
            if (Infected.Contains(a)) Link(roads, a, b);
            if (Infected.Contains(b)) Link(roads, b, a);
        }
        var fresh = new List<(City city, float level)>();
        foreach (City city in cities)
        {
            var data = city.GetOrCreate();
            float level = data.plague;
            int dead = ScorchedEarthSystem.Kill(city, Rules.Deaths(level, ModernStability.IsModern(city.kingdom)));
            var roadIds = roads.TryGetValue(city.data.id, out List<long> ids) ? ids : null;
            if (roadIds != null)
                foreach (long id in roadIds)
                    if (World.world.cities.get(id) is City next && Catchable(next) && UnityEngine.Random.value < Rules.Spread(level, true))
                        fresh.Add((next, Rules.start));
            if (city.neighbours_cities != null)
                foreach (City next in city.neighbours_cities)
                    if (Catchable(next) && (roadIds == null || !roadIds.Contains(next.data.id)) &&
                        UnityEngine.Random.value < Rules.Spread(level, false))
                        fresh.Add((next, Rules.start));
            data.plague_months++;
            data.plague = Rules.Next(level, data.plague_months);
            if (Rules.Ends(data.plague, data.plague_months)) End(city, now);
            if (dead > 0) LogService.LogInfo($"[EmpireCraft][大疫] {city.data.name} 疫势 {level:0.00}，死 {dead}");
        }
        foreach ((City city, float level) in fresh) Begin(city, level);
    }

    private static void Link(Dictionary<long, List<long>> roads, long from, long to)
    {
        if (!roads.TryGetValue(from, out List<long> list)) roads[from] = list = new List<long>();
        list.Add(to);
    }

    private static bool Catchable(City city) =>
        Alive(city) && city.kingdom != null && city.GetOrCreate().plague <= 0f && !Immune(city);

    private static void End(City city, double now)
    {
        var data = city.GetOrCreate();
        data.plague = 0f;
        data.plague_months = 0;
        data.plague_immune_until = now + Rules.immune_years * YearlyStagger.YearSeconds;
        Infected.Remove(city.data.id);
    }

    // 军中的疫：驻在疫城的染上，染疫的军折兵、把疫带进没疫的城
    private static void Armies(double now)
    {
        foreach (long id in Camps.Where(pair => now >= pair.Value.until).Select(pair => pair.Key).ToList()) Camps.Remove(id);
        if (Infected.Count == 0 && Camps.Count == 0) return;
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (kingdom?.data == null || kingdom.isRekt() || !kingdom.isCiv()) continue;
            // 折兵可能把军折没、从名册里拿掉，先抄一份
            foreach (CorpsData corps in CorpsSystem.Of(kingdom).ToList())
            {
                if (corps == null || corps.strength < 1f || corps.embarked) continue;
                City at = CorpsSystem.Zone(corps)?.city;
                bool sick = Camps.TryGetValue(corps.id, out var camp);
                if (!sick && Alive(at) && at.GetOrCreate().plague > 0f)
                {
                    if (UnityEngine.Random.value < Rules.corps_catch)
                        Camps[corps.id] = (at.GetOrCreate().plague, now + Rules.corps_months * YearlyStagger.YearSeconds / 12d);
                    continue;
                }
                if (!sick) continue;
                CorpsSystem.Casualties(corps, corps.strength * Rules.corps_loss * camp.level);
                if (Catchable(at) && UnityEngine.Random.value < Rules.corps_spread) Begin(at, Rules.start);
            }
        }
    }

    // 一国疫城到三座记一笔：从哪座城起、蔓延几城；疫都散了，下回再闹另记
    private static void Chronicle()
    {
        var byRealm = new Dictionary<long, List<City>>();
        foreach (long id in Infected)
        {
            City city = World.world.cities.get(id);
            Kingdom head = Head(city?.kingdom);
            if (head == null) continue;
            if (!byRealm.TryGetValue(head.id, out List<City> list)) byRealm[head.id] = list = new List<City>();
            list.Add(city);
        }
        Recorded.RemoveWhere(id => !byRealm.ContainsKey(id));
        foreach (KeyValuePair<long, List<City>> pair in byRealm)
        {
            if (pair.Value.Count < ChronicleCities || !Recorded.Add(pair.Key)) continue;
            Kingdom head = World.world.kingdoms.get(pair.Key);
            if (head == null) continue;
            City first = pair.Value.OrderByDescending(city => city.GetOrCreate().plague_months).First();
            string text = string.Format(LM.Get("epidemic_history"), first.GetCityName(), pair.Value.Count);
            Empire empire = head.GetEmpire();
            if (empire != null && !empire.isRekt()) EventRecorder.Record(empire, text, empire.EmperorPerson, head);
            else EventRecorder.Record(head, text, head.RulerPerson());
            LogService.LogInfo($"[EmpireCraft][大疫] {head.data.name}：{text}");
        }
    }

    // 政权的头：帝国的核心王国、不在帝国里的王国
    private static Kingdom Head(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return null;
        Empire empire = kingdom.GetEmpire();
        return empire?.CoreKingdom ?? kingdom;
    }

    private static IEnumerable<Kingdom> Members(Empire empire)
    {
        var seen = new HashSet<Kingdom>();
        foreach (Kingdom kingdom in new[] { empire.CoreKingdom }.Concat(empire.kingdoms_list?.ToList() ?? new List<Kingdom>()))
            if (kingdom?.cities != null && !kingdom.isRekt() && seen.Add(kingdom)) yield return kingdom;
    }

    #endregion
}
