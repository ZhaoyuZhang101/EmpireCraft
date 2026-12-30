using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 城堡(行封建制的西方国家，数值见 CastleRules.json)：
//   · 当地城主出钱筑，边境的城先有，占山头、挨着边界的地方，一城至多两座；王权低时私筑，王权高时国王勒令拆；军事革命后不再新筑；
//   · 城被敌国打下，城堡不跟着降：守军、存粮照旧，罩着的几块地占领方只收得到一半税和兵，运粮经过折损加重；
//   · 占领方的军路过时自动分出一些人留在堡外：够多就围死(只出不进)，少些是看住(粮道少受害)，一个也没留就任它截粮；
//   · 粮尽开门、见援军无望献堡、被强攻打下；援军到了就解围；仗打完了，堡随城走；
//   · 议和时还在守的城堡抬高这座城的要价。
// 城易主的路很多(攻下、割让、起事)，这里不去逐条挂，每月看一眼城换没换主人
public static class CastleSystem
{
    private static readonly Dictionary<int, CastleData> All = new();
    private static int _nextId = 1, _months;
    // 头一回铺开过了没有
    private static bool _seeded;
    // 还在守的城堡罩着哪些地块；占着这座城的一方少收几成
    private static readonly Dictionary<int, CastleData> Held = new();
    private static readonly Dictionary<long, float> Yields = new();
    private static Dictionary<long, List<CastleData>> _byCity;

    // 变一次加一：城堡图标、斜纹按它重排
    public static int Revision { get; private set; }
    public static bool Seeded => _seeded;

    private static CastleRules Rules => CastleRules.Config;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt() && Alive(city.kingdom);

    public static City CityOf(CastleData castle) => castle == null ? null : World.world?.cities?.get(castle.city_id);
    private static Kingdom Realm(long id) => id < 0 ? null : World.world?.kingdoms?.get(id);
    // 堡里插谁的旗
    public static Kingdom OwnerOf(CastleData castle) => Realm(castle.holder_id) is { } holder && Alive(holder) ? holder : CityOf(castle)?.kingdom;
    public static Kingdom WatcherOf(CastleData castle) => castle.watch > 0f ? Realm(castle.watcher_id) : null;
    // 城丢了、堡还在守
    public static bool HoldsOut(CastleData castle) => castle != null && castle.holder_id >= 0L && castle.ruined_at < 0d;
    public static int State(CastleData castle) => HoldsOut(castle) ? Rules.State(castle.garrison, castle.watch) : CastleRules.Loose;

    public static IEnumerable<CastleData> Castles() => All.Values;

    public static List<CastleData> InCity(City city)
    {
        if (city?.data == null || All.Count == 0) return Empty;
        if (_byCity == null)
        {
            _byCity = new Dictionary<long, List<CastleData>>();
            foreach (CastleData castle in All.Values)
            {
                if (!_byCity.TryGetValue(castle.city_id, out List<CastleData> list)) _byCity[castle.city_id] = list = new List<CastleData>();
                list.Add(castle);
            }
        }
        return _byCity.TryGetValue(city.data.id, out List<CastleData> found) ? found : Empty;
    }

    private static readonly List<CastleData> Empty = new();

    // 占地的半边长(格)：木堡 5×5、石堡 7×7、大堡 9×9
    public static int Reach(int level) => 1 + Mathf.Clamp(level, 1, 3);

    // 这一格四近有没有城堡(镇村、关城选址避让)
    public static bool Near(int x, int y, int room)
    {
        foreach (CastleData castle in All.Values)
            if (Math.Abs(castle.x - x) + Math.Abs(castle.y - y) < room + Reach(castle.level)) return true;
        return false;
    }

    public static string Name(CastleData castle)
    {
        string city = CityOf(castle)?.GetCityName() ?? "";
        return string.Format(LM.Get(castle.order > 0 ? "castle_name_second" : city.EndsWith("堡") ? "castle_name_keep" : castle.hill ? "castle_name_hill" : "castle_name"), city);
    }

    public static string LevelName(CastleData castle) => LM.Get(castle.ruined_at >= 0d ? "castle_ruin" : "castle_level_" + Mathf.Clamp(castle.level, 1, 3));

    #region 存取

    public static void ResetWorldState()
    {
        All.Clear();
        _nextId = 1;
        _months = 0;
        _seeded = false;
        Changed();
    }

    public static List<CastleData> Save() => All.Values.ToList();

    public static void Load(List<CastleData> saved, bool seeded)
    {
        ResetWorldState();
        _seeded = seeded;
        foreach (CastleData castle in saved ?? new List<CastleData>())
        {
            if (castle == null || All.ContainsKey(castle.id)) continue;
            All[castle.id] = castle;
            _nextId = Math.Max(_nextId, castle.id + 1);
        }
        Changed();
    }

    private static void Changed()
    {
        _byCity = null;
        Revision++;
        Cover();
    }

    // 哪些地还罩在没降的城堡底下
    private static void Cover()
    {
        Held.Clear();
        Yields.Clear();
        if (World.world == null) return;
        foreach (CastleData castle in All.Values)
        {
            if (!HoldsOut(castle)) continue;
            foreach (TileZone zone in Covered(castle)) Held[zone.id] = castle;
        }
        foreach (IGrouping<long, CastleData> group in Held.Values.GroupBy(castle => castle.city_id))
            if (World.world.cities?.get(group.Key) is { zones: { Count: > 0 } } city) Yields[group.Key] = Rules.Yield(group.Count() / (float)city.zones.Count);
    }

    public static IEnumerable<TileZone> Covered(CastleData castle)
    {
        City city = CityOf(castle);
        TileZone at = World.world.GetTile(castle.x, castle.y)?.zone, seat = city?.getTile()?.zone;
        if (at == null || city?.zones == null) yield break;
        foreach (TileZone zone in city.zones)
            // 城池那一块在占领方手里
            if (zone != null && zone != seat && (zone.x - at.x) * (zone.x - at.x) + (zone.y - at.y) * (zone.y - at.y) <= Rules.reach * Rules.reach) yield return zone;
    }

    #endregion

    #region 别处来问

    // 这座城的税和兵收得到几成(TreasurySystem.CollectResidentTax、CityPopulationSystem.LevyBackground)
    public static float YieldFactor(City city) => Yields.Count > 0 && city?.data != null && Yields.TryGetValue(city.data.id, out float factor) ? factor : 1f;

    // 运粮经过这块地另折几成(LogisticsSystem.Loss)
    public static float SupplyLoss(Kingdom kingdom, TileZone zone) =>
        Held.Count > 0 && zone != null && Held.TryGetValue(zone.id, out CastleData castle) && Realm(castle.holder_id) is { } holder && FrontSystem.Hostile(kingdom, holder)
            ? Rules.Supply(State(castle)) : 0f;

    // 议和时这座城的要价抬高几成(WarPointRules.QuoteFor)
    public static double PriceFactor(City city, Kingdom buyer)
    {
        if (Held.Count == 0 || city?.data == null) return 1d;
        int holding = 0;
        foreach (CastleData castle in InCity(city))
            if (HoldsOut(castle) && Realm(castle.holder_id) != buyer) holding++;
        return 1d + Rules.price * holding;
    }

    #endregion

    #region 每月

    public static void Monthly()
    {
        if (!Rules.enabled || World.world == null || !CorpsSystem.Enabled || !CityPopulationSystem.AbstractPopulationEnabled) return;
        try
        {
            if (!_seeded) Seed();
            else if (++_months % 12 == 0) Yearly();
            Watch();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][城堡] 每月结算失败: {exception}");
        }
    }

    // 看各城换没换主人，换了的城堡守不守；还在守的过一个月
    private static void Watch()
    {
        List<(Kingdom kingdom, CorpsData corps, City at)> afield = null;
        bool changed = false;
        foreach (CastleData castle in All.Values.ToList())
        {
            City city = CityOf(castle);
            if (!Alive(city) || World.world.GetTile(castle.x, castle.y)?.zone?.city is { } ground && ground != city && !HoldsOut(castle))
            {
                changed |= Follow(castle, World.world.GetTile(castle.x, castle.y)?.zone?.city);
                continue;
            }
            Kingdom lord = city.kingdom;
            if (castle.owner_id != lord.id)
            {
                Kingdom before = Realm(castle.owner_id);
                if (!HoldsOut(castle) && castle.ruined_at < 0d && Conquered(before, lord))
                {
                    castle.holder_id = before.id;
                    castle.garrison = Rules.Garrison(castle.level);
                    castle.stores = Rules.Stores(castle.level);
                    castle.siege_months = 0;
                    Tell("castle_holds_out", before, city.GetCityName(), Name(castle), before.GetKingdomName());
                }
                castle.owner_id = lord.id;
                PureMapPatch.Redraw(city);
                changed = true;
            }
            if (!HoldsOut(castle))
            {
                if (city.LeaderPerson() is { Alive: true } person) castle.keeper = person.Name ?? "";
                continue;
            }
            Kingdom holder = Realm(castle.holder_id);
            // 收复了、讲和了、守的一国亡了：堡随城走
            if (!Alive(holder) || holder == lord || !FrontSystem.Hostile(lord, holder))
            {
                Release(castle);
                changed = true;
                continue;
            }
            afield ??= CorpsSystem.All().Where(entry => entry.corps != null && !entry.corps.embarked && entry.corps.strength > 0f && FrontSystem.AtWar(entry.kingdom))
                .Select(entry => (entry.kingdom, entry.corps, CorpsSystem.Zone(entry.corps)?.city)).ToList();
            changed |= Month(castle, city, lord, holder, afield);
        }
        if (changed) Changed();
        else if (Held.Count > 0) Cover();
    }

    // 敌国打下来的才拒守：起事自立的新国，本地城堡跟着城主走
    private static bool Conquered(Kingdom before, Kingdom now) => Alive(before) && Alive(now) && FrontSystem.Hostile(now, before) &&
        World.world.getCurWorldTime() - now.data.created_time > 60d;

    // 城没了、地划给别的城：城堡归那座城；没有城的地上不留
    private static bool Follow(CastleData castle, City city)
    {
        if (!Alive(city))
        {
            Dismiss(castle);
            All.Remove(castle.id);
            return true;
        }
        if (HoldsOut(castle)) Release(castle);
        PureMapPatch.Redraw(CityOf(castle));
        castle.city_id = city.data.id;
        castle.owner_id = city.kingdom.id;
        castle.order = Order(city, castle);
        PureMapPatch.Redraw(city);
        return true;
    }

    private static int Order(City city, CastleData except) => All.Values.Any(other => other != except && other.city_id == city.data.id && other.order == 0) ? 1 : 0;

    private static bool Month(CastleData castle, City city, Kingdom lord, Kingdom holder, List<(Kingdom kingdom, CorpsData corps, City at)> afield)
    {
        int before = State(castle);
        List<(Kingdom kingdom, CorpsData corps, City at)> here = afield.Where(entry => entry.at == city && entry.corps.task != "retreat" && entry.corps.task != CorpsSystem.Homeward).ToList(),
            foes = here.Where(entry => FrontSystem.Friendly(entry.kingdom, lord) && !FrontSystem.Friendly(entry.kingdom, holder)).ToList();
        float relief = here.Where(entry => FrontSystem.Friendly(entry.kingdom, holder)).Sum(entry => entry.corps.strength), present = foes.Sum(entry => entry.corps.strength);
        // 原来留兵的一国跟这边不是一路了：散回去
        if (castle.watch > 0f && (Realm(castle.watcher_id) is not { } watcher || !Alive(watcher) || !FrontSystem.Hostile(watcher, holder))) Dismiss(castle);
        if (castle.watch > 0f && Rules.Relieved(castle.watch, present, relief))
        {
            Dismiss(castle);
            castle.stores = Rules.Stores(castle.level);
            LogService.LogInfo($"[EmpireCraft][城堡] {Name(castle)} 解围");
        }
        else if (relief <= 0f) Detach(castle, foes, present);
        int state = State(castle);
        castle.siege_months = state == CastleRules.Invested ? castle.siege_months + 1 : 0;
        castle.stores = Rules.Supplies(castle.stores, state, castle.level);
        if (state == CastleRules.Invested)
        {
            bool guns = foes.Any(entry => CorpsArmSystem.Breaches(entry.corps));
            bool hope = afield.Any(entry => entry.at != null && FrontSystem.Friendly(entry.kingdom, holder) &&
                                            (entry.at == city || city.neighbours_cities != null && city.neighbours_cities.Contains(entry.at)));
            int end = Rules.Month(state, castle.stores, castle.siege_months, castle.garrison, present, guns, hope, UnityEngine.Random.value, UnityEngine.Random.value);
            if (end != CastleRules.Holds)
            {
                Fall(castle, city, lord, holder, end, foes, present, guns);
                return true;
            }
        }
        if (state == before) return false;
        PureMapPatch.Redraw(city);
        return true;
    }

    // 过路的军按人头分出一些人留在堡外。人还算那支军的，兵员来源不动，撤围时归队
    private static void Detach(CastleData castle, List<(Kingdom kingdom, CorpsData corps, City at)> foes, float present)
    {
        if (foes.Count == 0) return;
        CorpsData lead = foes.OrderByDescending(entry => entry.corps.strength).First().corps;
        // 只由一国出人，记账、归队才清楚
        long side = castle.watch > 0f ? castle.watcher_id : lead.kingdom_id;
        List<CorpsData> givers = foes.Where(entry => entry.kingdom.id == side).Select(entry => entry.corps).ToList();
        float men = givers.Sum(corps => corps.strength), give = Rules.Detach(castle.garrison, castle.watch, men);
        if (give <= 0f || men <= 0f) return;
        foreach (CorpsData corps in givers) corps.strength -= give * corps.strength / men;
        if (castle.watch <= 0f) castle.watch_corps = givers.OrderByDescending(corps => corps.strength).First().id;
        castle.watcher_id = side;
        castle.watch += give;
    }

    // 堡外的兵归队：原来那支军，没了就近找本国一支
    private static void Dismiss(CastleData castle)
    {
        if (castle.watch > 0f && Realm(castle.watcher_id) is { } side && Alive(side))
        {
            CorpsData corps = CorpsSystem.Find(side, castle.watch_corps) ?? CorpsSystem.Of(side).Where(other => !other.militia && other.order_id < 0).OrderBy(other => other.strength - other.full).FirstOrDefault();
            if (corps != null) corps.strength = Mathf.Max(corps.strength, Mathf.Min(corps.full, corps.strength + castle.watch));
        }
        castle.watch = 0f;
        castle.watcher_id = castle.watch_corps = -1L;
        castle.siege_months = 0;
    }

    private static void Release(CastleData castle)
    {
        Dismiss(castle);
        castle.holder_id = -1L;
        castle.garrison = castle.stores = 0f;
        PureMapPatch.Redraw(CityOf(castle));
    }

    private static void Fall(CastleData castle, City city, Kingdom lord, Kingdom holder, int end, List<(Kingdom kingdom, CorpsData corps, City at)> foes, float present, bool guns)
    {
        if (end == CastleRules.Stormed)
        {
            float loss = Rules.StormLoss(castle.garrison, guns);
            foreach (var entry in foes) CorpsSystem.Casualties(entry.corps, loss * entry.corps.strength / Mathf.Max(1f, present));
            if (UnityEngine.Random.value < Rules.storm_ruin) castle.ruined_at = World.world.getCurWorldTime();
        }
        Tell(end switch { CastleRules.Starved => "castle_fell_starved", CastleRules.Yielded => "castle_fell_yielded", _ => "castle_fell_stormed" }, lord,
            Name(castle), castle.siege_months, lord.GetKingdomName());
        Release(castle);
    }

    #endregion

    #region 筑与拆

    private const string NodeStanding = "western_military_revolution";

    // 行封建制的西方国家，一城小国也算
    public static bool Applies(Kingdom kingdom) => Alive(kingdom) && kingdom.GetRegime()?.type == Regimes.RegimeType.Feudalism && WesternRealm.Applies(kingdom) &&
                                                   WesternTerms.Western(kingdom);

    private static bool Obsolete(Kingdom kingdom) => InstitutionSystem.IsEnacted(CultureService.GetRealmCulture(kingdom), NodeStanding);

    private static int Best(Kingdom kingdom)
    {
        string culture = TechnologySystem.GetCultureOf(kingdom);
        // 没有科技树的文化按会砌石算
        return string.IsNullOrEmpty(culture) || !TechnologySystem.IsActiveFor(culture) ? CastleRules.Stone
            : CastleRules.Best(TechnologySystem.HasTech(culture, "masonry"), TechnologySystem.HasTech(culture, "mathematics"));
    }

    // 头一回有这样的国家(新开局、旧存档)：各城按机会先有几座，不花钱
    private static void Seed()
    {
        bool any = false;
        int made = 0, cities = 0;
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Applies(kingdom)) continue;
            any = true;
            if (Obsolete(kingdom)) continue;
            int best = Best(kingdom);
            foreach (City city in kingdom.cities.ToList())
            {
                if (!Alive(city)) continue;
                bool border = city.IsBorderCity();
                if (UnityEngine.Random.value >= (border ? Rules.seed_border : Rules.seed_inner)) continue;
                int level = Mathf.Min(best, city == kingdom.capital ? CastleRules.Great : border && UnityEngine.Random.value < 0.5f ? CastleRules.Stone : CastleRules.Wood);
                cities++;
                if (Found(city, level, false)) made++;
            }
        }
        if (!any) return;
        _seeded = true;
        Changed();
        LogService.LogInfo($"[EmpireCraft][城堡] 头一回铺开 {made} 座，想筑的城 {cities}");
    }

    private static void Yearly()
    {
        double now = World.world.getCurWorldTime();
        bool changed = false;
        foreach (CastleData gone in All.Values.Where(castle => castle.ruined_at >= 0d && now >= castle.ruined_at && Date.getYearsSince(castle.ruined_at) >= Rules.ruin_years).ToList())
        {
            All.Remove(gone.id);
            PureMapPatch.Redraw(CityOf(gone));
            changed = true;
        }
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Applies(kingdom)) continue;
            bool obsolete = Obsolete(kingdom), war = kingdom.hasEnemies();
            float power = RoyalPower.Of(kingdom);
            if (!war && power >= Rules.raze_power && UnityEngine.Random.value < Rules.raze_chance) changed |= Raze(kingdom);
            // 打着仗不动土木
            if (obsolete || war) continue;
            int best = Best(kingdom);
            foreach (City city in kingdom.cities.ToList())
            {
                if (!Alive(city) || !city.LeaderPerson().Alive && city != kingdom.capital) continue;
                List<CastleData> have = InCity(city).Where(castle => castle.ruined_at < 0d).ToList();
                if (UnityEngine.Random.value < Rules.BuildChance(city.IsBorderCity(), have.Count, false)) changed |= Build(city, false);
                else if (city != kingdom.capital && UnityEngine.Random.value < Rules.PrivateChance(power, have.Count, false)) changed |= Build(city, true);
                else if (have.Count > 0 && UnityEngine.Random.value < Rules.raise_chance) changed |= Raise(city, have, best);
            }
        }
        if (changed) Changed();
    }

    private static bool Pay(City city, int cost)
    {
        // 城主自己掏钱，国库不出
        if (city.GetMoney() < cost) return false;
        city.SubMoney(cost, TreasuryCategory.Construction);
        return true;
    }

    private static bool Build(City city, bool secretly)
    {
        CastleData ruin = InCity(city).FirstOrDefault(castle => castle.ruined_at >= 0d);
        int cost = Rules.Cost(CastleRules.Wood, ruin != null);
        if (city.GetMoney() < cost) return false;
        if (ruin != null)
        {
            ruin.ruined_at = -1d;
            ruin.level = CastleRules.Wood;
            ruin.built_at = World.world.getCurWorldTime();
            ruin.owner_id = city.kingdom.id;
            ruin.unlicensed = secretly;
            PureMapPatch.Redraw(city);
        }
        else if (!Found(city, CastleRules.Wood, secretly)) return false;
        Pay(city, cost);
        LogService.LogInfo($"[EmpireCraft][城堡] {city.GetCityName()} {(secretly ? "私筑" : "筑")}堡");
        return true;
    }

    private static bool Raise(City city, List<CastleData> have, int best)
    {
        CastleData castle = have.Where(item => item.level < best && !HoldsOut(item) && Open(World.world.GetTile(item.x, item.y), item.level + 1) && Date.getYearsSince(item.built_at) >= Rules.raise_years).OrderByDescending(item => item.level).FirstOrDefault();
        if (castle == null || !Pay(city, Rules.Cost(castle.level + 1, false))) return false;
        castle.level++;
        castle.built_at = World.world.getCurWorldTime();
        PureMapPatch.Redraw(city);
        return true;
    }

    // 国王勒令拆一座私筑的
    private static bool Raze(Kingdom kingdom)
    {
        CastleData castle = kingdom.cities.SelectMany(InCity).FirstOrDefault(item => item.unlicensed && item.ruined_at < 0d && !HoldsOut(item));
        if (castle == null) return false;
        Tell("castle_razed", kingdom, kingdom.GetKingdomName(), Name(castle));
        castle.ruined_at = World.world.getCurWorldTime();
        castle.unlicensed = false;
        PureMapPatch.Redraw(CityOf(castle));
        return true;
    }

    private static bool Found(City city, int level, bool secretly)
    {
        if (Site(city) is not { } tile) return false;
        while (level > CastleRules.Wood && !Open(tile, level)) level--;
        var castle = new CastleData
        {
            id = _nextId++, x = tile.x, y = tile.y, level = level, city_id = city.data.id, owner_id = city.kingdom.id, hill = Hilly(tile), unlicensed = secretly,
            built_at = World.world.getCurWorldTime()
        };
        castle.order = Order(city, castle);
        All[castle.id] = castle;
        _byCity = null;
        PureMapPatch.Redraw(city);
        return true;
    }

    private static bool Hilly(WorldTile tile)
    {
        int hills = 0;
        for (int dx = -3; dx <= 3; dx++)
        for (int dy = -3; dy <= 3; dy++)
            if (World.world.GetTile(tile.x + dx, tile.y + dy)?.main_type is { } type && (type == TileLibrary.hills || type.mountains)) hills++;
        return hills >= 6;
    }

    // 离城心 8~26 格、避开城区镇村工厂，放得下一座木堡的地方：先挑山头边、再挑靠敌国一侧的、挨着水的(渡口)、路口
    private static WorldTile Site(City city)
    {
        WorldTile center = city.getTile();
        if (center == null || city.zones == null) return null;
        HashSet<int> built = PureMapPatch.BuiltZones(city);
        // 城区多大还没算过的，离远一点
        float least = built == null ? 10f : 8f;
        WorldTile best = null;
        float bestScore = float.MinValue;
        foreach (TileZone zone in city.zones)
        {
            WorldTile middle = zone?.centerTile;
            if (middle == null || zone.city != city || built != null && built.Contains(zone.id)) continue;
            bool border = zone.neighbours_all != null && zone.neighbours_all.Any(next => next?.city?.kingdom is { } other && other != city.kingdom && !other.wild);
            float ground = (border ? 2f : 0f) + (RoadNetwork.IsRoad(zone) ? 1f : 0f);
            for (int dx = -3; dx <= 3; dx += 2)
            for (int dy = -3; dy <= 3; dy += 2)
            {
                WorldTile tile = World.world.GetTile(middle.x + dx, middle.y + dy);
                if (tile == null) continue;
                float far = Mathf.Sqrt((tile.x - center.x) * (tile.x - center.x) + (tile.y - center.y) * (tile.y - center.y));
                if (far < least || far > 26f || !Open(tile, CastleRules.Wood) || Near(tile.x, tile.y, 12) || AbbeySystem.Near(tile.x, tile.y, 6)) continue;
                float score = ground + (Hilly(tile) ? 4f : 0f) + (Open(tile, CastleRules.Great) ? 0.5f : 0f) + UnityEngine.Random.value * 2f - far * 0.03f;
                if (score <= bestScore || FactorySystem.Near(tile.x, tile.y, 5) || Crowded(tile)) continue;
                bestScore = score;
                best = tile;
            }
        }
        return best;
    }

    // 放得下这一级的城堡：占地里没有水、城墙、高山
    private static bool Open(WorldTile tile, int level) => Clear(tile, Reach(level));

    // 这一格四近没有水、城墙、高山(修道院、大学选址也用)
    internal static bool Clear(WorldTile tile, int reach)
    {
        if (tile == null) return false;
        for (int dx = -reach; dx <= reach; dx++)
        for (int dy = -reach; dy <= reach; dy++)
        {
            WorldTile at = World.world.GetTile(tile.x + dx, tile.y + dy);
            if (at?.Type == null || at.Type.liquid || at.Type.mountains || at.Type.block || MapWallSystem.Blocks(at)) return false;
        }
        return true;
    }

    internal static bool Crowded(WorldTile tile)
    {
        foreach (TileZone zone in new[] { tile.zone }.Concat(tile.zone.neighbours_all ?? Array.Empty<TileZone>()))
            foreach (RuralSettlement settlement in RuralSettlementSystem.InZone(zone))
                if (Math.Abs(settlement.x - tile.x) + Math.Abs(settlement.y - tile.y) < 6 + settlement.size) return true;
        return false;
    }

    #endregion

    private static void Tell(string key, Kingdom realm, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventOnly(text, realm);
        LogService.LogInfo($"[EmpireCraft][城堡] {text}");
    }
}
