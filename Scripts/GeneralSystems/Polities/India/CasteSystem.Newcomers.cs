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
        // 当政的外族王室：成员国自己的，或帝国中央的
        public readonly HashSet<Kingdom> hosts = new();
    }

    public static void YearlyCivs()
    {
        if (!Rules.enabled || World.world?.cities?.list == null) return;
        var held = new Dictionary<string, (string culture, List<City> cities)>();
        foreach (City city in World.world.cities.list)
        {
            if (!Alive(city)) continue;
            string culture = CultureService.GetMainCulture(city, initialize: false);
            if (Civ(culture) is not { } civ || Outer(city)) continue;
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

    // 剧本里早已入主的外族王朝(贵霜、德里、莫卧儿……)：国是印度文化，王族开局就在它那个种姓里。奉外教的在四等之外，别的算武士
    public static void Enter(Kingdom kingdom, string origin, int years)
    {
        long house = kingdom?.data == null || !kingdom.HasRulerPerson() ? -1L : kingdom.RulerPerson().Identity?.specific_clan_id ?? -1L;
        string home = CultureService.GetMainCulture(kingdom?.capital);
        if (house <= 0L || !CultureService.IsValidCulture(origin) || Civ(home) is not { } civ)
        {
            LogService.LogWarning($"[EmpireCraft][种姓] {kingdom?.data?.name} 没编进种姓：宗族 {house}，都城文化 {home}");
            return;
        }
        if (!Book.orders.TryGetValue(civ, out CasteOrder order)) Book.orders[civ] = order = new CasteOrder();
        int rank = kingdom.religion != null && ReligionFaith.IsExclusive(kingdom.religion) ? CasteRules.Apart : CasteRules.Warrior;
        double since = World.world.getCurWorldTime() - Math.Max(0, years) * 60d;
        CasteGroup group = GroupOf(order, origin, rank == CasteRules.Apart);
        if (group == null) order.groups.Add(group = new CasteGroup { id = order.next_id++, culture = origin, rank = rank, since = since });
        group.since = Math.Min(group.since, since);
        order.houses[house] = GroupBase + group.id;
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
        var hosts = new Dictionary<Kingdom, Kingdom>();
        foreach (City city in cities)
        {
            Kingdom kingdom = city.kingdom;
            if (!origins.TryGetValue(kingdom, out string origin))
            {
                // 归在新种姓名下的家族也算那一族当政
                origin = Foreign(order, home, kingdom);
                hosts[kingdom] = kingdom;
                // 外族帝国用当地王族管着的，也是外族当政
                if (origin == null && kingdom.GetEmpire()?.CoreKingdom is { } core && core != kingdom && Alive(core))
                {
                    origin = Foreign(order, home, core);
                    hosts[kingdom] = core;
                }
                if (origin != null) origin = GroupOf(order, origin)?.culture ?? order.arrivals.Keys.FirstOrDefault(known => CultureService.SameKin(known, origin)) ?? origin;
                origins[kingdom] = origin;
            }
            if (origin == null) continue;
            if (!reigns.TryGetValue(origin, out Reign reign)) reigns[origin] = reign = new Reign();
            reign.cities++;
            if (ReligionFaith.IsExclusive(kingdom.religion)) reign.faithful++;
            if (reign.top == null || kingdom.cities.Count > reign.top.cities.Count) reign.top = kingdom;
            reign.hosts.Add(hosts[kingdom]);
        }
        foreach (var pair in reigns)
        {
            // 编过的不再另编
            bool outside = pair.Value.faithful * 2 > pair.Value.cities;
            if (!Rules.Ruling(pair.Value.cities, cities.Count) || GroupOf(order, pair.Key, outside) != null) continue;
            if (!order.arrivals.TryGetValue(pair.Key, out CasteArrival arrival)) order.arrivals[pair.Key] = arrival = new CasteArrival();
            arrival.ruled++;
            arrival.gone = 0;
            if (outside) arrival.foreign_faith++;
            // 在本地坐朝的看它自己得的认可；都城在外、遥领这里的没有朝廷可看，按它的布施、信仰、年头另算
            List<Kingdom> seated = pair.Value.hosts.Where(realm => HeartOf(realm) == order && Favor(realm) >= 0f).ToList();
            if (seated.Count > 0) arrival.favor = seated.Max(Favor);
            else
            {
                Kingdom head = pair.Value.hosts.OrderByDescending(realm => realm.cities.Count).First();
                bool foreign = outside || head.religion != null && ReligionFaith.IsExclusive(head.religion);
                bool local = head.religion != null && ReligionFaith.Of(head.religion) == ReligionFaith.OfCulture(home);
                bool gift = !foreign && arrival.favor < Rules.gift_below && Gift(head);
                arrival.favor = Rules.Favor(arrival.favor, Math.Min(100f, Rules.FavorTarget(CasteRules.Outsider, local, foreign, gift) + (foreign ? 0f : Rules.Settled(arrival.ruled, arrival.bonds))));
            }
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
            // 半路改了教的，那一支早编过了
            if (GroupOf(order, culture, rank == CasteRules.Apart) != null) continue;
            var group = new CasteGroup { id = order.next_id++, culture = culture, rank = rank, since = World.world.getCurWorldTime() };
            order.groups.Add(group);
            Kingdom told = reign?.top ?? cities.Select(city => city.kingdom).OrderByDescending(kingdom => kingdom.cities.Count).First();
            Tell(told, ruling ? "caste_formed_log" : "caste_fallen_log", culture.GetCultureTranslate(), home.GetCultureTranslate(), GroupName(group));
        }
    }
}
