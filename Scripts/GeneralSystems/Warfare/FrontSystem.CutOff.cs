using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 孤城归降(用户 2026-12-21 截图越境内嵌着辽的城："这种被包围的城市补给都进不来, 不如直接让他们投了算了")：
//   以前城要等敌军来攻才会丢，嵌在敌境里、没人来打的城能守到仗打完；围城耗粮(见 FrontSystem.Siege)也只管有敌军攻打的。
//   · 打仗的各国(连同所在帝国)每月查一遍：与都城隔开的一片城，从城里往外走，过己方的地、过得去的无主之地，走不到别的自己人、
//     盟友、不相干的别国，四周只有敌国的地、山和水，就是断了补给。港口没被封锁的不算，一片超过 SiegeRules.pocket_cities 座的不算；
//   · 断满 pocket_months 个月开城，归围着它最多的那一国；城里还有能打的军，守满 pocket_garrison_months 个月，城降时一并放下兵器；
//   · 都城所在的那一片、正与本朝中央交战的成员不在此列。隔着己方被占的地、城与城还挨着的照常由战线打。
// 先按城与城相邻挑出隔开的，再逐片按地块细查，每帧至多查一国。断了几个月不存档，读档后重新数
public static partial class FrontSystem
{
    private static readonly Queue<long> CutOffQueue = new();
    // 城 → 哪一国(帝国算中央)手里断的、哪时断的；停战、易手就不作数
    private static readonly Dictionary<long, (long realm, double at)> CutOffSince = new();
    private static double _cutOffMonth = -1d;
    // 细查时走过这么多块无主之地还没碰壁，就当走得出去
    private const int OpenCountry = 160;

    private static void ResetCutOff()
    {
        CutOffQueue.Clear();
        CutOffSince.Clear();
        _cutOffMonth = -1d;
    }

    public static void CutOffTick()
    {
        MapBox world = World.world;
        if (world?.kingdoms == null || ModClass.IS_CLEAR || !CorpsSystem.Enabled) return;
        if (CutOffQueue.Count == 0)
        {
            double now = world.getCurWorldTime();
            if (_cutOffMonth >= 0d && now >= _cutOffMonth && Date.getMonthsSince(_cutOffMonth) < 1) return;
            _cutOffMonth = now;
            var queued = new HashSet<Kingdom>();
            foreach (Kingdom kingdom in world.kingdoms.list)
                if (kingdom?.data != null && !kingdom.isRekt() && kingdom.hasEnemies() && Realm(kingdom) is Kingdom realm && queued.Add(realm))
                    CutOffQueue.Enqueue(realm.id);
            // 不打仗了的不再查，账也一并清掉：留着的话，多年后再开战，城一被围就照旧账当场降了
            foreach (long id in CutOffSince.Keys.ToList())
                if (world.cities.get(id) is not { } city || city.data == null || city.isRekt() || !queued.Contains(Realm(city.kingdom)))
                    CutOffSince.Remove(id);
            return;
        }
        Kingdom next = world.kingdoms.get(CutOffQueue.Dequeue());
        if (next?.data == null || next.isRekt() || Realm(next) != next) return;
        try { CheckCutOff(next); }
        catch (Exception exception) { LogService.LogWarning($"[EmpireCraft][孤城] {next.data.name}: {exception.Message}"); }
    }

    private sealed class CutOffPocket
    {
        public List<City> cities;
        public readonly HashSet<TileZone> zones = new();
        public Kingdom captor;
    }

    private static void CheckCutOff(Kingdom realm)
    {
        var cities = new HashSet<City>(StateSettlementSystem.ExpansionCities(realm).Where(city =>
            city?.data != null && !city.isRekt() && city.kingdom != null && !Hostile(city.kingdom, realm)));
        if (realm.capital == null || !cities.Contains(realm.capital)) return;
        double now = World.world.getCurWorldTime();
        SiegeRules rules = SiegeRules.Config;
        foreach (List<City> part in CityGroups(cities))
        {
            CutOffPocket pocket = part.Contains(realm.capital) || part.Count > rules.pocket_cities ? null : FindPocket(realm, part);
            if (pocket == null)
            {
                foreach (City city in part) CutOffSince.Remove(city.id);
                continue;
            }
            // 一片里新并进来的城跟着最早断补给的算
            double since = now;
            foreach (City city in part)
                if (CutOffSince.TryGetValue(city.id, out (long realm, double at) entry) && entry.realm == realm.id && entry.at <= now)
                    since = Math.Min(since, entry.at);
            foreach (City city in part) CutOffSince[city.id] = (realm.id, since);
            var garrison = CorpsSystem.All().Where(entry => !entry.corps.embarked && Friendly(realm, entry.kingdom) &&
                CorpsSystem.Zone(entry.corps) is TileZone zone && pocket.zones.Contains(zone)).ToList();
            bool defended = garrison.Any(entry => !entry.corps.militia && entry.corps.strength >= 1f);
            if (Date.getMonthsSince(since) < (defended ? rules.pocket_garrison_months : rules.pocket_months)) continue;
            YieldPocket(realm, pocket, garrison);
        }
    }

    // 按城与城相邻分片
    private static List<List<City>> CityGroups(HashSet<City> cities)
    {
        var left = new HashSet<City>(cities);
        var groups = new List<List<City>>();
        foreach (City root in cities)
        {
            if (!left.Remove(root)) continue;
            var group = new List<City> { root };
            for (int i = 0; i < group.Count; i++)
                foreach (City next in (IEnumerable<City>)group[i].neighbours_cities ?? Array.Empty<City>())
                    if (next != null && left.Remove(next)) group.Add(next);
            groups.Add(group);
        }
        return groups;
    }

    // 这一片断没断补给：走得出去的返回空
    private static CutOffPocket FindPocket(Kingdom realm, List<City> part)
    {
        if (part.Any(city => NavySystem.IsPort(city) && !NavySystem.IsBlockaded(city))) return null;
        var pocket = new CutOffPocket { cities = part };
        var frontier = new Queue<TileZone>();
        foreach (City city in part)
            if (city.getTile()?.zone is TileZone seat && pocket.zones.Add(seat)) frontier.Enqueue(seat);
        var stances = new Dictionary<Kingdom, int>();
        int Stance(Kingdom kingdom)
        {
            if (!stances.TryGetValue(kingdom, out int stance))
                stances[kingdom] = stance = Hostile(realm, kingdom) ? -1 : Friendly(realm, kingdom) ? 1 : 0;
            return stance;
        }
        var contact = new Dictionary<Kingdom, int>();
        int open = 0;
        while (frontier.Count > 0)
        {
            TileZone zone = frontier.Dequeue();
            foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
            {
                if (next == null || pocket.zones.Contains(next)) continue;
                // 有主的无人区算那一国的地
                Kingdom holder = Controller(next) ?? WildernessSystem.OwnerOf(next);
                int stance = holder?.data == null || holder.isRekt() ? 1 : Stance(holder);
                if (stance < 0)
                {
                    contact[holder] = contact.TryGetValue(holder, out int count) ? count + 1 : 1;
                    continue;
                }
                if (SeaRegionSystem.IsSea(next) || TerrainSystem.Impassable(next) || !TerrainSystem.Crossable(zone, next)) continue;
                // 走到不相干的别国、别的自己人、盟友的城
                if (stance == 0 || next.city != null && !part.Contains(next.city)) return null;
                if (next.city == null && ++open > OpenCountry) return null;
                pocket.zones.Add(next);
                frontier.Enqueue(next);
            }
        }
        if (contact.Count == 0) return null;
        pocket.captor = contact.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.id).First().Key;
        return pocket;
    }

    private static void YieldPocket(Kingdom realm, CutOffPocket pocket, List<(Kingdom kingdom, CorpsData corps)> garrison)
    {
        var fallen = new List<string>();
        foreach (City city in pocket.cities)
        {
            Kingdom owner = city.kingdom;
            string name = city.GetCityName();
            Surrender(city, pocket.captor, owner);
            if (city.kingdom == owner) continue;
            CutOffSince.Remove(city.id);
            fallen.Add(name);
        }
        if (fallen.Count == 0) return;
        string receiver = pocket.captor.GetKingdomName(), names = string.Join(LM.Get("list_separator"), fallen);
        string text = string.Format(LM.Get("cut_off_city_surrender"), names, receiver);
        Log(realm, text);
        Log(pocket.captor, text);
        TranslateHelper.LogEventOnly(text, pocket.captor);
        LogService.LogInfo($"[EmpireCraft][孤城] {realm.GetKingdomName()} 的 {names} 四面都是敌境、断了补给，开城归 {receiver}；城中军团 {garrison.Count} 支");
        // 城里的军随城放下兵器
        foreach ((Kingdom kingdom, CorpsData corps) in garrison)
            if (CorpsSystem.Zone(corps) is TileZone zone && Controller(zone) is Kingdom holder && Hostile(kingdom, holder))
                EncirclementSystem.LayDown(kingdom, corps, zone);
    }
}
