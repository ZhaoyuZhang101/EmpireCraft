using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 游牧转场(用户 2026-12-30 选定"人动、地不动"，参考图同日认可；数值见 NomadCampRules.json)：
//   · 真游牧的国(或汗国核心)立一座牙帐，开春往北面水草好的地方走，入秋回南面背风处；四周散着几群牛羊。
//     城心、国界一概不动，走的是牙帐这一层；
//   · 草场细到地块：牙帐、牧群、各城四周啃得多了就薄，人畜走后慢慢长回来，苦寒纪元长得慢；薄了养的牲畜少(见 AnimalHusbandrySystem)；
//   · 牙帐当治所：周围一圈听命、走得快，圈外越远越离心；
//   · 敌军逼近牙帐可以突袭：丢牲畜、丢国库、各部离心几年，牙帐逃到另一处营地，国家还在；
//   · 草场不济又被强邻压着，熬不过去就举国迁走(见 NomadCampSystem.Migration)。
// 每月一轮，各国排队分帧做；只在主线程
public static partial class NomadCampSystem
{
    public const string LogTag = "[EmpireCraft][游牧转场]";
    private const double SliceMs = 1.5d;

    public static NomadCampWorld Book { get; private set; } = new();
    public static NomadCampRules Rules => NomadCampRules.Config;
    private static double Now => World.world.getCurWorldTime();
    // 牙帐、草场变一次加一：标记与草色按它重画
    public static int Revision { get; private set; }

    // 各地块啃掉几成(按地块编号)；工作线程量草场时也读(见 AnimalHusbandrySystem.MeasureTerrain)，只有主线程写
    private static float[] _wear = Array.Empty<float>();
    private static readonly HashSet<int> Worn = new();
    private static readonly Queue<long> Pending = new();
    private static double _lastMonth = -1d;
    private static object _world;

    public static void Load(NomadCampWorld saved)
    {
        Book = saved ?? new NomadCampWorld();
        Book.camps ??= new Dictionary<long, NomadCamp>();
        Book.wear ??= new Dictionary<int, int>();
        Book.ruins ??= new List<NomadRuin>();
        Book.remnants ??= new Dictionary<long, NomadRemnant>();
        _wear = Array.Empty<float>();
        Worn.Clear();
        foreach (KeyValuePair<int, int> pair in Book.wear) SetWear(pair.Key, pair.Value);
        foreach (KeyValuePair<long, NomadCamp> pair in Book.camps.ToList())
            if (pair.Value == null) Book.camps.Remove(pair.Key);
            else
            {
                pair.Value.path ??= new List<int>();
                pair.Value.flocks ??= new List<int>();
            }
        Pending.Clear();
        _lastMonth = -1d;
        Revision++;
    }

    public static NomadCampWorld Save()
    {
        Book.wear = Worn.Where(id => _wear[id] >= 1f).ToDictionary(id => id, id => Mathf.RoundToInt(_wear[id]));
        return Book;
    }

    public static void ResetWorldState() => Load(null);

    #region 别处来问

    // 立不立牙帐：真游牧(政体与文化都是)，自己当家的国或汗国核心
    public static bool Camps(Kingdom kingdom) => Rules.enabled && kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild &&
        kingdom.capital?.data != null && FrontSystem.Realm(kingdom) == kingdom && KingdomExtension.IsTrueNomad(kingdom) &&
        !Compatibility.AncientWarfareCompatibility.Owns(kingdom);

    // 这一国(汗国各部随汗国核心)的牙帐；没有答 null
    public static NomadCamp Of(Kingdom kingdom)
    {
        if (!Rules.enabled || Book.camps.Count == 0 || kingdom?.data == null) return null;
        if (Book.camps.TryGetValue(kingdom.id, out NomadCamp own)) return own.zone >= 0 ? own : null;
        Kingdom realm = FrontSystem.Realm(kingdom);
        return realm != null && realm != kingdom && Book.camps.TryGetValue(realm.id, out NomadCamp camp) && camp.zone >= 0 ? camp : null;
    }

    // 牙帐所在的地块，作行政控制力的治所；举国在路上时不算
    public static TileZone Seat(Kingdom realm) => Of(realm) is { trek: null } camp ? CorpsSystem.ZoneById(camp.zone) : null;

    public static bool InCircle(NomadCamp camp, TileZone zone) =>
        camp != null && CorpsSystem.ZoneById(camp.zone) is { } seat && Far(seat, zone) <= camp.circle;

    // 本国的军在牙帐圈里走得快几成
    public static float MarchFactor(long kingdom, TileZone zone) =>
        Book.camps.Count > 0 && InCircle(Of(World.world.kingdoms.get(kingdom)), zone) ? 1f + Rules.march_bonus : 1f;

    // 离牙帐太远(见 LateDynasty.StabilityLoss)
    public static float FarLoss(City city)
    {
        if (Of(city?.kingdom) is not { trek: null } camp || CorpsSystem.ZoneById(camp.zone) is not { } seat || city.getTile()?.zone is not { } zone) return 0f;
        return Rules.FarLoss(Far(seat, zone), camp.circle);
    }

    // 牙帐被袭过，各部离心
    public static float StruckLoss(City city) => Of(city?.kingdom) is { struck_at: >= 0d } camp && Now >= camp.struck_at
        ? Rules.StruckLoss(Date.getMonthsSince(camp.struck_at) / 12f) : 0f;

    public static bool Burning(NomadCamp camp) => camp.struck_at >= 0d && Now >= camp.struck_at && Date.getMonthsSince(camp.struck_at) < Rules.strike_burn_months;

    // 工作线程也调
    public static float Wear(TileZone zone)
    {
        float[] wear = _wear;
        return zone != null && zone.id >= 0 && zone.id < wear.Length ? wear[zone.id] : 0f;
    }

    public static float Keep(TileZone zone) => Rules.enabled ? Rules.Keep(Wear(zone)) : 1f;

    // 牙帐圈里的草还剩几成(0~1)
    public static float Grass(NomadCamp camp)
    {
        if (CorpsSystem.ZoneById(camp?.zone ?? -1) is not { } seat) return 1f;
        float sum = 0f;
        int count = 0;
        foreach (TileZone zone in Around(seat, Mathf.RoundToInt(camp.circle)))
        {
            if (!Ground(zone)) continue;
            sum += 1f - Wear(zone) / 100f;
            count++;
        }
        return count == 0 ? 1f : sum / count;
    }

    public static Vector2 Point(int id) => CorpsSystem.ZoneById(id)?.centerTile is { } tile ? new Vector2(tile.x + 0.5f, tile.y + 0.5f) : Vector2.zero;

    public static bool Moving(NomadCamp camp) => camp.path.Count > 1 && camp.at < camp.path.Count - 1;

    // 走在路上的位置；back：落后几块(跟在后面的车)
    public static Vector2 Position(NomadCamp camp, out bool left, float back = 0f)
    {
        left = false;
        int last = camp.path.Count - 1;
        if (last < 1) return Point(camp.zone);
        float at = camp.at;
        if (Now > camp.at_time) at += (camp.trek != null ? Pace(camp.trek) : Rules.court_speed) * Mathf.Min(1f, (float)(Now - camp.at_time) / WorldPace.MonthSeconds);
        at = Mathf.Clamp(Mathf.Min(at, last) - back, 0f, last);
        int i = Mathf.Min((int)at, last - 1);
        Vector2 a = Point(camp.path[i]), b = Point(camp.path[i + 1]);
        left = Point(camp.path[Mathf.Min(last, i + 3)]).x < a.x;
        return Vector2.Lerp(a, b, at - i);
    }

    public static float Far(TileZone a, TileZone b)
    {
        if (a == null || b == null) return float.MaxValue;
        float dx = a.x - b.x, dy = a.y - b.y;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    #endregion

    #region 每月

    public static void Tick()
    {
        if (!Rules.enabled || World.world?.kingdoms == null || World.world.zone_calculator == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _lastMonth = -1d;
        }
        double now = Now;
        if (_lastMonth < 0d || now < _lastMonth || Date.getMonthsSince(_lastMonth) >= 1)
        {
            int months = _lastMonth < 0d || now < _lastMonth ? 0 : Mathf.Min(12, Date.getMonthsSince(_lastMonth));
            _lastMonth = now;
            StartMonth(months);
        }
        long started = Stopwatch.GetTimestamp();
        while (Pending.Count > 0)
        {
            long id = Pending.Dequeue();
            try
            {
                Step(id);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{LogTag} {id} 每月结算失败: {exception}");
            }
            if (Pending.Count == 0) Revision++;
            if (!SimulationFrameBudget.ServerMilliseconds.HasValue && (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency >= SliceMs) break;
        }
    }

    private static void StartMonth(int months)
    {
        if (months > 0) Regrow(months);
        Book.ruins.RemoveAll(ruin => ruin == null || Now < ruin.at || Date.getYearsSince(ruin.at) >= Rules.ruin_years);
        AgeRemnants();
        // 上个月还没轮到的先留在队里，不重排
        var waiting = new HashSet<long>(Pending);
        foreach (Kingdom kingdom in World.world.kingdoms.list)
            if (kingdom?.data != null && !waiting.Contains(kingdom.id) && (Camps(kingdom) || Book.camps.ContainsKey(kingdom.id)) && waiting.Add(kingdom.id))
                Pending.Enqueue(kingdom.id);
        foreach (long id in Book.camps.Keys)
            if (waiting.Add(id)) Pending.Enqueue(id);
    }

    private static void Step(long id)
    {
        Kingdom realm = World.world.kingdoms.get(id);
        Book.camps.TryGetValue(id, out NomadCamp camp);
        if (!Camps(realm))
        {
            if (camp != null) Book.camps.Remove(id);
            return;
        }
        if (camp == null) Book.camps[id] = camp = new NomadCamp { kingdom_id = id };
        camp.circle = Rules.Circle(realm.cities.Sum(city => city?.zones?.Count ?? 0));
        if (camp.trek != null)
        {
            Trek(realm, camp);
            return;
        }
        int season = Rules.Season(Date.getCurrentMonth());
        TileZone seat = CorpsSystem.ZoneById(camp.zone);
        if (camp.season != season || seat == null || !Ours(realm, seat) && !Moving(camp))
        {
            bool fresh = seat == null || !Ours(realm, seat);
            camp.season = season;
            int site = Choose(realm, season);
            if (site < 0) site = realm.capital.getTile()?.zone?.id ?? -1;
            if (season == NomadCampRules.Winter) camp.winter = site;
            else camp.summer = site;
            // 新立的、营地丢了的直接落在新处；平时一块一块走过去
            if (fresh || site == camp.zone) Pitch(realm, camp, site);
            else Depart(realm, camp, site);
        }
        else if (Moving(camp)) Walk(realm, camp);
        Graze(realm, camp);
        if (Struck(realm, camp)) return;
        if ((id + Date.getCurrentMonth()) % 12 == 0) Consider(realm, camp);
    }

    private static void Depart(Kingdom realm, NomadCamp camp, int site)
    {
        camp.path = Path(CorpsSystem.ZoneById(camp.zone), CorpsSystem.ZoneById(site), zone => Ours(realm, zone) || zone.city == null);
        camp.at = 0f;
        camp.at_time = Now;
        camp.flocks.Clear();
        if (camp.path.Count < 2) Pitch(realm, camp, site);
    }

    private static void Walk(Kingdom realm, NomadCamp camp)
    {
        int last = camp.path.Count - 1;
        camp.at = Mathf.Min(last, camp.at + Rules.court_speed);
        camp.at_time = Now;
        camp.zone = camp.path[Mathf.Min(last, (int)camp.at)];
        if (camp.at >= last) Pitch(realm, camp, camp.path[last]);
    }

    // 扎下营来：牧群散开，治所跟着挪
    private static void Pitch(Kingdom realm, NomadCamp camp, int site)
    {
        camp.zone = site;
        camp.path.Clear();
        camp.at = 0f;
        camp.at_time = Now;
        camp.flocks = Flocks(realm, CorpsSystem.ZoneById(site));
        AdministrativeControlSystem.Refresh(realm);
    }

    #endregion

    #region 营地与草场

    private static bool Ground(TileZone zone) => zone?.centerTile != null && !zone.world_edge && zone.tiles_with_liquid < 32 && !TerrainSystem.Impassable(zone);

    private static bool Ours(Kingdom realm, TileZone zone) => zone?.city?.kingdom is { } owner && FrontSystem.Realm(owner) == realm;

    private static IEnumerable<TileZone> Around(TileZone center, int radius)
    {
        for (int y = center.y - radius; y <= center.y + radius; y++)
            for (int x = center.x - radius; x <= center.x + radius; x++)
                if ((x - center.x) * (x - center.x) + (y - center.y) * (y - center.y) <= radius * radius && World.world.zone_calculator.getZone(x, y) is { } zone) yield return zone;
    }

    // 这块地的草(0~1)：隔几格抽一格量，再乘还剩几成
    public static float Grazing(TileZone zone) => Fodder(zone);

    private static float Fodder(TileZone zone)
    {
        if (zone?.tiles == null) return 0f;
        float sum = 0f;
        int count = 0;
        for (int i = 1; i < zone.tiles.Length; i += 5, count++) sum += AnimalHusbandrySystem.Fodder(zone.tiles[i]);
        return count == 0 ? 0f : sum / count * Keep(zone);
    }

    // 冬营、夏营挑哪里：离都城不太远、本国直属的地，不挤在城心
    private static int Choose(Kingdom realm, int season)
    {
        if (realm.capital?.getTile()?.zone is not { } home) return -1;
        int roam = Rules.Roam(realm.cities.Sum(city => city?.zones?.Count ?? 0));
        TileZone best = null;
        float bestSite = 0f;
        foreach (TileZone zone in Around(home, roam))
        {
            if (zone.city?.kingdom != realm || !Ground(zone) || TerrainSystem.Mountainous(zone)) continue;
            if (zone.city.getTile()?.zone is { } heart && Far(heart, zone) < 3f) continue;
            float grass = Fodder(zone);
            if (grass <= 0.05f) continue;
            float shelter = 0f;
            if (season == NomadCampRules.Winter)
                for (int step = 1; step <= 4 && shelter == 0f; step++)
                    if (World.world.zone_calculator.getZone(zone.x, zone.y + step) is { } north && (TerrainSystem.Mountainous(north) || TerrainSystem.Impassable(north))) shelter = 1f - (step - 1) * 0.2f;
            float site = Rules.Site(season, grass, (zone.y - home.y) / (float)roam, shelter, Far(home, zone) / roam);
            if (site <= bestSite) continue;
            bestSite = site;
            best = zone;
        }
        return best?.id ?? -1;
    }

    // 牧群散在牙帐四周草最好的几块，彼此隔开
    private static List<int> Flocks(Kingdom realm, TileZone seat)
    {
        var picked = new List<TileZone>();
        if (seat == null) return new List<int>();
        foreach (TileZone zone in Around(seat, Rules.flock_reach).Where(zone => Far(seat, zone) >= 3f && Ours(realm, zone) && Ground(zone) && !TerrainSystem.Mountainous(zone) &&
                     (zone.city.getTile()?.zone is not { } heart || Far(heart, zone) >= 2f)).OrderByDescending(Fodder))
        {
            if (picked.Count >= Rules.flocks) break;
            if (Fodder(zone) > 0.1f && picked.All(other => Far(other, zone) >= 4f)) picked.Add(zone);
        }
        return picked.Select(zone => zone.id).ToList();
    }

    private static void SetWear(int id, float value)
    {
        if (id < 0) return;
        if (id >= _wear.Length)
        {
            // 换一份再赋值，工作线程手上那份还是好的
            var grown = new float[Mathf.Max(id + 1, World.world?.zone_calculator?.zones?.Count ?? 0)];
            Array.Copy(_wear, grown, _wear.Length);
            _wear = grown;
        }
        _wear[id] = value;
        if (value > 0f) Worn.Add(id);
        else Worn.Remove(id);
    }

    private static void Eat(TileZone center, int radius, float amount)
    {
        if (center == null || amount <= 0f) return;
        foreach (TileZone zone in Around(center, radius))
            if (Ground(zone)) SetWear(zone.id, Rules.Wear(Wear(zone), amount * (1f - Far(center, zone) / (radius + 1f))));
    }

    private static void Graze(Kingdom realm, NomadCamp camp)
    {
        // 留部人畜少，草慢慢长回来
        float share = IsRemnant(realm) ? Rules.remnant_graze : 1f;
        if (!Moving(camp))
        {
            Eat(CorpsSystem.ZoneById(camp.zone), 3, Rules.graze_court * share);
            foreach (int id in camp.flocks) Eat(CorpsSystem.ZoneById(id), 2, Rules.graze_flock * share);
        }
        // 各城的牲畜一季换一面放
        int quarter = (Date.getCurrentMonth() - 1) / 3;
        int dx = quarter % 2 == 0 ? 3 : -3, dy = quarter < 2 ? 3 : -3;
        foreach (City city in realm.cities)
        {
            if (city?.data == null || city.isRekt() || city.getTile()?.zone is not { } heart) continue;
            float capacity = AnimalHusbandrySystem.HerdCapacity(city);
            float full = capacity <= 0f ? 0f : Mathf.Clamp01((CityPopulationSystem.Get(city)?.herd ?? 0f) / capacity);
            Eat(World.world.zone_calculator.getZone(heart.x + dx, heart.y + dy), 2, Rules.graze_city * full * share);
        }
    }

    private static void Regrow(int months)
    {
        WorldAgeAsset age = World.world_era;
        bool hard = age != null && SteppeRules.HardEra(age.flag_winter, age.flag_crops_grow);
        float back = months * Rules.Regrow(Rules.Season(Date.getCurrentMonth()), hard);
        foreach (int id in Worn.ToList()) SetWear(id, Rules.Wear(_wear[id], -back));
    }

    // 从 from 走到 to 的一串地块(四邻一圈圈找)；走不通就直着去
    private static List<int> Path(TileZone from, TileZone to, Func<TileZone, bool> open)
    {
        var path = new List<int>();
        if (from == null || to == null) return path;
        var came = new Dictionary<TileZone, TileZone> { [from] = null };
        var queue = new Queue<TileZone>();
        queue.Enqueue(from);
        while (queue.Count > 0 && !came.ContainsKey(to))
        {
            TileZone zone = queue.Dequeue();
            foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
            {
                if (next == null || came.ContainsKey(next) || next != to && (!Ground(next) || !open(next))) continue;
                came[next] = zone;
                queue.Enqueue(next);
            }
        }
        if (!came.ContainsKey(to)) return new List<int> { from.id, to.id };
        for (TileZone zone = to; zone != null; zone = came[zone]) path.Insert(0, zone.id);
        return path;
    }

    #endregion

    #region 牙帐遭袭

    private static float Near(Kingdom kingdom, TileZone seat)
    {
        float men = 0f;
        foreach (CorpsData corps in CorpsSystem.Of(kingdom))
            if (corps != null && !corps.embarked && Far(CorpsSystem.Zone(corps), seat) <= Rules.strike_reach) men += corps.strength;
        return men;
    }

    // 敌军逼到跟前的突袭；打散了返回 true
    private static bool Struck(Kingdom realm, NomadCamp camp)
    {
        if (camp.struck_at >= 0d && Now >= camp.struck_at && Date.getYearsSince(camp.struck_at) < Rules.strike_pause_years) return false;
        if (CorpsSystem.ZoneById(camp.zone) is not { } seat || !CorpsSystem.IsAtWar(realm)) return false;
        Kingdom raider = null;
        float men = 0f;
        foreach (Kingdom other in World.world.kingdoms.list)
        {
            if (other == realm || other?.data == null || other.isRekt() || !other.isInWarWith(realm)) continue;
            float near = Near(other, seat);
            if (near <= men) continue;
            men = near;
            raider = other;
        }
        if (raider == null || UnityEngine.Random.value >= Rules.strike_chance) return false;
        float guard = Near(realm, seat) + CorpsSystem.Strength(realm, militia: false) * Rules.guard_share;
        if (UnityEngine.Random.value >= Rules.Odds(men, guard))
        {
            LogService.LogInfo($"{LogTag} {raider.GetKingdomName()} {men:0} 人袭 {realm.GetKingdomName()} 牙帐，被 {guard:0} 人挡住");
            return false;
        }
        camp.struck_at = Now;
        camp.struck_by = raider.id;
        foreach (City city in realm.cities)
            if (city?.data != null && !city.isRekt() && CityPopulationSystem.Get(city) is { } people && InCircle(camp, city.getTile()?.zone)) people.herd *= 1f - Rules.strike_herd;
        int money = Mathf.FloorToInt(Mathf.Max(0, realm.GetMoney()) * Rules.strike_treasury);
        if (money > 0)
        {
            realm.SubMoney(money, TreasuryCategory.Other);
            raider.AddMoney(money, TreasuryCategory.Other);
        }
        SteppeState steppe = NomadRaidSystem.State(realm);
        steppe.prestige = SteppeRules.PrestigeAfterDefeat(steppe.prestige);
        Tell(realm, "nomad_struck_history", raider.GetKingdomName(), realm.GetKingdomName());
        LogService.LogInfo($"{LogTag} {raider.GetKingdomName()} {men:0} 人袭破 {realm.GetKingdomName()} 牙帐(护帐 {guard:0} 人)，掠钱 {money}");
        // 逃到另一处营地
        int refuge = camp.season == NomadCampRules.Winter ? camp.summer : camp.winter;
        TileZone away = CorpsSystem.ZoneById(refuge);
        if (away == null || away == seat || !Ours(realm, away)) refuge = realm.capital?.getTile()?.zone?.id ?? -1;
        if (refuge >= 0 && refuge != camp.zone) Depart(realm, camp, refuge);
        return true;
    }

    #endregion

    private static void Tell(Kingdom realm, string key, params object[] args) => EventRecorder.Record(realm, string.Format(LM.Get(key), args));
}
