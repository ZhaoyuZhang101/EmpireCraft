using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 整个文明一年一回：数城、看规矩松严、外族当政几年了，够了年头编成新种姓。记在文明的册子上，与哪一国无关
public static partial class CasteSystem
{
    private sealed class Reign
    {
        public int cities, faithful;
        public Kingdom top;
        public float favor;
    }

    public static void YearlyCivs()
    {
        if (!Rules.enabled || World.world?.cities?.list == null) return;
        var held = new Dictionary<string, (string culture, List<City> cities)>();
        foreach (City city in World.world.cities.list)
        {
            if (!Alive(city)) continue;
            string culture = CultureService.GetMainCulture(city, initialize: false);
            if (Civ(culture) is not { } civ) continue;
            if (!held.TryGetValue(civ, out var entry)) held[civ] = entry = (culture, new List<City>());
            entry.cities.Add(city);
        }
        foreach (string gone in Book.orders.Keys.Where(civ => !held.ContainsKey(civ)).ToList()) Book.orders[gone].cities = 0;
        foreach (var pair in held)
        {
            try
            {
                if (!Book.orders.TryGetValue(pair.Key, out CasteOrder order)) Book.orders[pair.Key] = order = new CasteOrder();
                order.cities = pair.Value.cities.Count;
                Tighten(order, pair.Value.culture);
                if (order.strict > 0f) Arrive(order, pair.Value.culture, pair.Value.cities);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][种姓] {pair.Key} 结算失败: {exception}");
            }
        }
    }

    private static void Tighten(CasteOrder order, string culture)
    {
        bool abolished = InstitutionSystem.HasFeature(culture, AbolishedFeature);
        if (abolished && order.abolished_at < 0d)
        {
            order.abolished_at = World.world.getCurWorldTime();
            // 册子刚立就已废除的(近代剧本开局)：按立过制度算
            order.abolished_from = order.strict > 0f ? order.strict : 1f;
        }
        else if (!abolished) order.abolished_at = -1d;
        order.strict = Rules.Strict(InstitutionSystem.HasFeature(culture, Feature), abolished ? Date.getYearsSince(order.abolished_at) : -1f, order.abolished_from);
    }

    // 这一国的王族是不是外族，是就返回它的文化
    private static string Foreign(CasteOrder order, string home, Kingdom kingdom)
    {
        string origin = kingdom.HasRulerPerson() ? RulerCulture(kingdom) : null;
        return !CultureService.IsValidCulture(origin) || OrderOf(origin) == order || CultureService.SameKin(origin, home) ? null : origin;
    }

    private static void Arrive(CasteOrder order, string home, List<City> cities)
    {
        var reigns = new Dictionary<string, Reign>();
        var origins = new Dictionary<Kingdom, string>();
        foreach (City city in cities)
        {
            Kingdom kingdom = city.kingdom;
            if (!origins.TryGetValue(kingdom, out string origin))
            {
                // 归在新种姓名下的家族也算那一族当政
                origin = Foreign(order, home, kingdom);
                // 外族帝国用当地王族管着的，也是外族当政
                if (origin == null && kingdom.GetEmpire()?.CoreKingdom is { } core && core != kingdom && Alive(core)) origin = Foreign(order, home, core);
                if (origin != null) origin = GroupOf(order, origin)?.culture ?? order.arrivals.Keys.FirstOrDefault(known => CultureService.SameKin(known, origin)) ?? origin;
                origins[kingdom] = origin;
            }
            if (origin == null) continue;
            if (!reigns.TryGetValue(origin, out Reign reign)) reigns[origin] = reign = new Reign();
            reign.cities++;
            if (ReligionFaith.IsExclusive(kingdom.religion)) reign.faithful++;
            if (reign.top == null || kingdom.cities.Count > reign.top.cities.Count) reign.top = kingdom;
            if (Foreign(order, home, kingdom) != null) reign.favor = Math.Max(reign.favor, Favor(kingdom));
        }
        foreach (var pair in reigns)
        {
            // 编过的不再另编
            if (!Rules.Ruling(pair.Value.cities, cities.Count) || GroupOf(order, pair.Key) != null) continue;
            if (!order.arrivals.TryGetValue(pair.Key, out CasteArrival arrival)) order.arrivals[pair.Key] = arrival = new CasteArrival();
            arrival.ruled++;
            arrival.gone = 0;
            arrival.favor = pair.Value.favor;
            if (pair.Value.faithful * 2 > pair.Value.cities) arrival.foreign_faith++;
        }
        foreach (string culture in order.arrivals.Keys.ToList())
        {
            CasteArrival arrival = order.arrivals[culture];
            bool ruling = reigns.TryGetValue(culture, out Reign reign) && Rules.Ruling(reign.cities, cities.Count);
            if (!ruling) arrival.gone++;
            if (Rules.Forgotten(arrival.ruled, arrival.gone))
            {
                order.arrivals.Remove(culture);
                continue;
            }
            int rank = Rules.Settle(arrival.ruled, arrival.gone, arrival.foreign_faith, arrival.favor);
            if (rank < 0) continue;
            order.arrivals.Remove(culture);
            var group = new CasteGroup { id = order.next_id++, culture = culture, rank = rank, since = World.world.getCurWorldTime() };
            order.groups.Add(group);
            Kingdom told = reign?.top ?? cities.Select(city => city.kingdom).OrderByDescending(kingdom => kingdom.cities.Count).First();
            Tell(told, ruling ? "caste_formed_log" : "caste_fallen_log", culture.GetCultureTranslate(), home.GetCultureTranslate(), GroupName(group));
        }
    }
}
