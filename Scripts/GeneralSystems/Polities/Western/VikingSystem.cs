using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 维京出海(用户 2026-12-28 选定，图与表 12-30 认可；数值见 VikingRules.json)：
//   · 沿海的维京国家开春派长船，抢海边、河边的城和修道院，抢完就走，不算开战，不进战争与军团那一套；
//   · 对方水师截得住、守军多、有城堡就抢不动；
//   · 被抢怕了的国家每年交钱买几年平安，这几年收钱的那一国不来；
//   · 一带抢熟了，船队在河口扎营过冬，开春占下一座城自成一国；多年以后改奉当地的教，再后来随当地文化；
//   · 本国奉了普世的教、或集了权就不再出海。
// 每月一次，只在主线程；各国错开月份，一年轮一回
public static class VikingSystem
{
    private const string Culture = "Viking";

    public static VikingWorld Book { get; private set; } = new();
    private static VikingRules Rules => VikingRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static int _months;
    // 变一次加一：船标、火光按它重排
    public static int Revision { get; private set; }

    public static void Load(VikingWorld saved)
    {
        Book = saved ?? new VikingWorld();
        Book.fleets ??= new List<LongshipFleet>();
        Book.victims ??= new Dictionary<long, VikingVictim>();
        Book.sacks ??= new List<VikingSack>();
        Book.settled ??= new Dictionary<long, double>();
        Revision++;
    }

    public static VikingWorld Save() => Book;

    public static void ResetWorldState()
    {
        Load(null);
        _months = 0;
    }

    #region 别处来问

    // 还出不出海：维京文化、没奉普世的教、没集权
    public static bool Sails(Kingdom kingdom) => Rules.enabled && Merchants.Alive(kingdom) && kingdom.capital != null &&
        CultureService.GetRealmCulture(kingdom) == Culture && !ReligionFaith.IsExclusive(kingdom.religion) &&
        !StateModernization.IsModernPower(kingdom) && !InstitutionSystem.IsEnacted(CultureService.GetInstitutionCulture(kingdom), "western_centralized_monarchy") &&
        !Compatibility.AncientWarfareCompatibility.Owns(kingdom);

    // 刚被抢过、还在烧的城
    public static bool Burning(City city) => Burning(city, out _);

    public static bool Burning(City city, out bool abbey)
    {
        abbey = false;
        if (city?.data == null || Book.sacks.Count == 0) return false;
        bool any = false;
        foreach (VikingSack sack in Book.sacks)
        {
            if (sack.city_id != city.data.id || Now < sack.at || Date.getMonthsSince(sack.at) >= Rules.burn_months) continue;
            any = true;
            abbey |= sack.abbey;
        }
        return any;
    }

    // 安定度另扣(见 LateDynasty.StabilityLoss)
    public static float StabilityLoss(City city) => Burning(city) ? Rules.raid_stability : 0f;

    // 这一国眼下交钱给谁、一年多少
    public static (Kingdom taker, int toll) Toll(Kingdom kingdom) =>
        kingdom?.data != null && Book.victims.TryGetValue(kingdom.id, out VikingVictim victim) && victim.paid_until > Now && Merchants.Realm(victim.paid_to) is { } taker
            ? (taker, victim.toll) : (null, 0);

    public static Vector2 Position(LongshipFleet fleet, out bool left)
    {
        int last = fleet.path.Count / 2 - 1;
        left = false;
        if (last < 0) return Vector2.zero;
        float at = fleet.at;
        if (fleet.state != LongshipFleet.Winter && Now > fleet.at_time)
            at += (fleet.state == LongshipFleet.Out ? 1f : -1f) * Rules.speed * Mathf.Min(1f, (float)(Now - fleet.at_time) / WorldPace.MonthSeconds);
        at = Mathf.Clamp(at, 0f, last);
        int i = Mathf.Min((int)at, last), next = Mathf.Min(i + 1, last);
        Vector2 a = Point(fleet, i), b = Point(fleet, next);
        int back = next == i ? Mathf.Max(0, i - 1) : i;
        float run = (Point(fleet, next).x - Point(fleet, back).x) * (fleet.state == LongshipFleet.Home ? -1f : 1f);
        left = run < 0f;
        return Vector2.Lerp(a, b, at - i);
    }

    public static Vector2 Point(LongshipFleet fleet, int index) => new(fleet.path[index * 2] + 0.5f, fleet.path[index * 2 + 1] + 0.5f);

    #endregion

    #region 每月

    public static void Monthly()
    {
        if (!Rules.enabled || World.world == null || !CityPopulationSystem.AbstractPopulationEnabled) return;
        _months++;
        try
        {
            // 火灭了的城重画一回
            foreach (VikingSack sack in Book.sacks)
                if (sack.abbey && Now >= sack.at && Date.getMonthsSince(sack.at) == Rules.burn_months) PureMapPatch.Redraw(Merchants.CityOf(sack.city_id));
            foreach (LongshipFleet fleet in Book.fleets.ToList())
                if (!Step(fleet)) Book.fleets.Remove(fleet);
            foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
                if ((kingdom.id + _months) % 12 == 0 && Sails(kingdom)) Launch(kingdom);
            if (_months % 12 == 0) Yearly();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][维京] 每月结算失败: {exception}");
        }
        Revision++;
    }

    private static void Yearly()
    {
        Book.sacks.RemoveAll(sack => Now >= sack.at && Date.getYearsSince(sack.at) >= Rules.settle_memory);
        foreach (KeyValuePair<long, VikingVictim> pair in Book.victims.ToList())
        {
            Kingdom kingdom = Merchants.Realm(pair.Key);
            VikingVictim victim = pair.Value;
            if (kingdom == null)
            {
                Book.victims.Remove(pair.Key);
                continue;
            }
            victim.fear = Rules.Fade(victim.fear);
            if (victim.paid_until > Now) Pay(kingdom, victim);
            else if (victim.fear <= 0f) Book.victims.Remove(pair.Key);
        }
        foreach (KeyValuePair<long, double> pair in Book.settled.ToList())
        {
            Kingdom kingdom = Merchants.Realm(pair.Key);
            if (kingdom?.capital == null || Blend(kingdom, Date.getYearsSince(pair.Value))) Book.settled.Remove(pair.Key);
        }
    }

    #endregion

    #region 出海

    private static bool Open(Kingdom raider, Kingdom owner)
    {
        if (!Merchants.Alive(owner) || owner == raider || owner.IsInSameEmpire(raider) || Compatibility.AncientWarfareCompatibility.Owns(owner)) return false;
        if (Alliance.isSame(raider.getAlliance(), owner.getAlliance()) || CultureService.GetRealmCulture(owner) == Culture && !Book.settled.ContainsKey(owner.id)) return false;
        // 宗主、封臣、同奉一主的不抢
        if (WesternRealm.TopOf(owner) == WesternRealm.TopOf(raider)) return false;
        return Toll(owner).taker != raider;
    }

    private static void Launch(Kingdom kingdom)
    {
        if (SecessionGate.Forbids() || UnityEngine.Random.value >= Rules.sail_chance) return;
        if (Book.fleets.Count(fleet => fleet.kingdom_id == kingdom.id) >= Rules.Fleets(kingdom.cities.Count)) return;
        List<City> ports = kingdom.cities.Where(city => Merchants.Alive(city) && NavySystem.IsPort(city)).ToList();
        if (ports.Count == 0) return;
        City from = ports[UnityEngine.Random.Range(0, ports.Count)];
        int ships = Rules.Ships(ports.Count, UnityEngine.Random.value);
        float men = Mathf.Min(ships * Rules.men_per_ship, CityPopulationSystem.CivilianBackground(from) * 0.1f);
        if (men < Rules.men_per_ship) return;
        ships = Mathf.CeilToInt(men / Rules.men_per_ship);
        Dictionary<TileZone, TileZone> sea = Flood(from, out Dictionary<TileZone, int> far);
        if (sea.Count == 0) return;
        City best = null;
        TileZone landing = null;
        float bestAppeal = 0f;
        foreach (City city in World.world.cities.list)
        {
            if (!Merchants.Alive(city) || city.zones == null || !Open(kingdom, city.kingdom) || Shore(city, far) is not { } shore) continue;
            float odds = Rules.Odds(men, PirateSystem.TroopsAt(city.kingdom, city), Castles(city));
            float appeal = Rules.Appeal(city.GetMoney() + Merchants.Cash(city) * 0.1f, AbbeySystem.In(city) != null, odds, far[shore]) * UnityEngine.Random.Range(0.6f, 1.4f);
            if (appeal <= bestAppeal) continue;
            bestAppeal = appeal;
            best = city;
            landing = shore;
        }
        if (best == null) return;
        var fleet = new LongshipFleet { id = Book.next_id++, kingdom_id = kingdom.id, from_id = from.data.id, target_id = best.data.id, ships = ships, men = men, at_time = Now };
        for (TileZone zone = landing; zone != null; zone = sea[zone])
        {
            WorldTile water = Water(zone);
            fleet.path.Insert(0, water.y);
            fleet.path.Insert(0, water.x);
        }
        Book.fleets.Add(fleet);
        LogService.LogInfo($"[EmpireCraft][维京] {kingdom.data.name} {from.data.name} 出海 {ships} 船 {men:0} 人，去抢 {best.data.name}，{far[landing]} 块");
    }

    // 长船过得去的地块：海、湖，和水面够宽的河
    private static bool Navigable(TileZone zone) => zone != null && !zone.world_edge && zone.tiles_with_liquid >= Rules.river_water && Water(zone) != null;

    // 这一块里离正中最近的一格水
    private static WorldTile Water(TileZone zone)
    {
        WorldTile best = null;
        int bestFar = int.MaxValue;
        foreach (WorldTile tile in zone.tiles)
        {
            if (tile?.Type == null || !tile.Type.liquid || tile.Type.lava) continue;
            int dx = tile.x - zone.centerTile.x, dy = tile.y - zone.centerTile.y, far = dx * dx + dy * dy;
            if (far >= bestFar) continue;
            bestFar = far;
            best = tile;
        }
        return best;
    }

    // 从港口外的水面一圈圈往外找，记下每一块从哪一块来
    private static Dictionary<TileZone, TileZone> Flood(City from, out Dictionary<TileZone, int> far)
    {
        var came = new Dictionary<TileZone, TileZone>();
        far = new Dictionary<TileZone, int>();
        var queue = new Queue<TileZone>();
        foreach (TileZone zone in from.zones)
            foreach (TileZone next in new[] { zone }.Concat(zone.neighbours_all ?? Array.Empty<TileZone>()))
                if (SeaRegionSystem.IsSea(next) && !came.ContainsKey(next) && Navigable(next))
                {
                    came[next] = null;
                    far[next] = 0;
                    queue.Enqueue(next);
                }
        while (queue.Count > 0)
        {
            TileZone zone = queue.Dequeue();
            if (far[zone] >= Rules.reach || zone.neighbours == null) continue;
            foreach (TileZone next in zone.neighbours)
            {
                if (next == null || came.ContainsKey(next) || !Navigable(next)) continue;
                came[next] = zone;
                far[next] = far[zone] + 1;
                queue.Enqueue(next);
            }
        }
        return came;
    }

    // 船到得了的、离这座城城心最近的水面(城心三十格以内)
    private static TileZone Shore(City city, Dictionary<TileZone, int> far)
    {
        WorldTile center = city.getTile();
        if (center == null) return null;
        TileZone best = null;
        int bestAway = 30 * 30;
        foreach (TileZone zone in city.zones)
            foreach (TileZone next in new[] { zone }.Concat(zone.neighbours_all ?? Array.Empty<TileZone>()))
            {
                if (next?.centerTile == null || !far.ContainsKey(next)) continue;
                int dx = next.centerTile.x - center.x, dy = next.centerTile.y - center.y, away = dx * dx + dy * dy;
                if (away >= bestAway) continue;
                bestAway = away;
                best = next;
            }
        return best;
    }

    private static float Castles(City city) =>
        CastleSystem.InCity(city).Where(castle => castle.ruined_at < 0d).Sum(castle => CastleRules.Config.Garrison(castle.level));

    #endregion

    #region 一队船

    // 走一个月；散了返回 false
    private static bool Step(LongshipFleet fleet)
    {
        Kingdom raider = Merchants.Realm(fleet.kingdom_id);
        int last = (fleet.path?.Count ?? 0) / 2 - 1;
        if (raider == null || last < 0) return false;
        City target = Merchants.CityOf(fleet.target_id);
        if (fleet.state == LongshipFleet.Winter) return Winter(fleet, raider, target);
        fleet.at = Mathf.Clamp(fleet.at + (fleet.state == LongshipFleet.Out ? Rules.speed : -Rules.speed), 0f, last);
        fleet.at_time = Now;
        if (fleet.state == LongshipFleet.Home)
        {
            if (fleet.at > 0f) return true;
            Unload(fleet, raider);
            return false;
        }
        if (target == null || !Open(raider, target.kingdom))
        {
            fleet.state = LongshipFleet.Home;
            return true;
        }
        if (fleet.at < last) return true;
        fleet.state = LongshipFleet.Home;
        return Land(fleet, raider, target);
    }

    private static bool Land(LongshipFleet fleet, Kingdom raider, City target)
    {
        Kingdom victim = target.kingdom;
        List<Kingdom> navies = PirateSystem.Navies(victim);
        HashSet<int> waters = PirateSystem.Waters(target);
        int warships = PirateSystem.Warships(navies, waters);
        bool caught = warships > 0 && UnityEngine.Random.value < LateDynastyRules.Config.pirate.InterceptOdds(warships, fleet.ships);
        if (caught || UnityEngine.Random.value >= Rules.Odds(fleet.men, PirateSystem.TroopsAt(victim, target), Castles(target)))
        {
            fleet.men *= 1f - Rules.repelled_loss;
            fleet.ships = Mathf.CeilToInt(fleet.men / Rules.men_per_ship);
            Tell(victim, caught ? "viking_caught_log" : "viking_repelled_log", raider.GetKingdomName(), target.GetCityName());
            return fleet.men >= 1f;
        }
        Sack(fleet, raider, target);
        int sacks = Book.sacks.Count(sack => sack.kingdom_id == raider.id && Merchants.CityOf(sack.city_id) is { } city && Merchants.Distance(city, target) <= Rules.settle_radius);
        if (Rules.Winters(sacks, victim.cities.Count) && target != victim.capital && !Book.fleets.Any(other => other.state == LongshipFleet.Winter && other.kingdom_id == raider.id))
        {
            fleet.state = LongshipFleet.Winter;
            fleet.months = 0;
            Tell(victim, "viking_winter_log", raider.GetKingdomName(), target.GetCityName());
        }
        return true;
    }

    private static void Sack(LongshipFleet fleet, Kingdom raider, City target)
    {
        Kingdom victim = target.kingdom;
        AbbeyData abbey = AbbeySystem.In(target);
        bool rich = abbey != null;
        int money = Mathf.FloorToInt(Mathf.Max(0, target.GetMoney()) * Rules.Loot(Rules.loot_money, rich));
        if (money > 0) target.SubMoney(money, TreasuryCategory.Other);
        fleet.money += money + Merchants.Int(Merchants.Take(target, (long)(Merchants.Cash(target) * Rules.Loot(Rules.loot_money, rich) * 0.25f)));
        int food = Mathf.FloorToInt(MarketSystem.Stock(target, MarketSystem.Good.Food) * Rules.Loot(Rules.loot_food, false));
        if (food > 0) PopulationEconomySystem.TakeFood(target, food);
        fleet.food += Mathf.Max(0, food);
        // 掳走的人算进母港，其余死于兵火
        float people = CityPopulationSystem.CivilianBackground(target) * Rules.loot_people;
        if (Merchants.CityOf(fleet.from_id) is { } port && port.kingdom == raider) CityPopulationSystem.TransferCivilianBackground(target, port, people * Rules.home_share);
        ScorchedEarthSystem.Kill(target, Rules.loot_people * (1f - Rules.home_share));
        if (rich) AbbeySystem.Plundered(abbey);
        Book.sacks.Add(new VikingSack { city_id = target.data.id, kingdom_id = raider.id, at = Now, abbey = rich });
        if (rich) PureMapPatch.Redraw(target);
        if (!Book.victims.TryGetValue(victim.id, out VikingVictim scared)) Book.victims[victim.id] = scared = new VikingVictim();
        scared.fear += Rules.fear_step;
        Tell(victim, rich ? "viking_sack_abbey_log" : "viking_sack_log", raider.GetKingdomName(), target.GetCityName(), rich ? AbbeySystem.Name(abbey) : "");
        if (scared.paid_until > Now || !Rules.Pays(scared.fear, victim.GetMoney(), UnityEngine.Random.value)) return;
        scared.paid_to = raider.id;
        scared.toll = Rules.Toll(victim.GetMoney());
        scared.paid_until = Now + Rules.pay_years * YearlyStagger.YearSeconds;
        Tell(victim, "viking_toll_log", victim.GetKingdomName(), raider.GetKingdomName(), scared.toll, Rules.pay_years);
        Pay(victim, scared);
    }

    // 一年的买路钱；交不出就不管用了
    private static void Pay(Kingdom kingdom, VikingVictim victim)
    {
        Kingdom taker = Merchants.Realm(victim.paid_to);
        if (taker == null || kingdom.GetMoney() < victim.toll)
        {
            victim.paid_until = -1d;
            return;
        }
        kingdom.SubMoney(victim.toll, TreasuryCategory.Diplomacy);
        taker.AddMoney(victim.toll, TreasuryCategory.Diplomacy);
    }

    private static void Unload(LongshipFleet fleet, Kingdom raider)
    {
        City home = Merchants.CityOf(fleet.from_id) is { } port && port.kingdom == raider ? port : raider.capital;
        if (home?.data == null || home.isRekt()) return;
        if (fleet.money > 0)
        {
            // 一半归君主，一半归船员
            raider.AddMoney(fleet.money / 2, TreasuryCategory.Diplomacy);
            Merchants.Give(home, fleet.money - fleet.money / 2);
        }
        if (fleet.food > 0) home.addResourcesToRandomStockpile("bread", fleet.food);
    }

    #endregion

    #region 越冬、落脚、归化

    private static bool Winter(LongshipFleet fleet, Kingdom raider, City target)
    {
        fleet.at_time = Now;
        if (target == null || target.kingdom == raider || !Open(raider, target.kingdom))
        {
            fleet.state = LongshipFleet.Home;
            return true;
        }
        // 过冬时本国、各处陆续来人
        fleet.men += fleet.ships * Rules.men_per_ship * 0.25f;
        if (++fleet.months < Rules.winter_months) return true;
        fleet.state = LongshipFleet.Home;
        Kingdom victim = target.kingdom;
        if (SecessionGate.Forbids() || target == victim.capital || victim.cities.Count < Rules.settle_least_cities ||
            !KingdomFounding.Available(target) || !Rules.Seizes(fleet.men, PirateSystem.TroopsAt(victim, target) + Castles(target) * Rules.castle_guard)) return true;
        return !Settle(fleet, raider, target);
    }

    private static bool Settle(LongshipFleet fleet, Kingdom raider, City seat)
    {
        Kingdom victim = seat.kingdom;
        City home = Merchants.CityOf(fleet.from_id) ?? raider.capital;
        PersonalClanIdentity chief = PersonRecruit.Record(home, PersonRecruit.Kind.Soldier);
        if (chief == null) return false;
        Kingdom fresh = SecessionGate.Sanctioned(() => KingdomFounding.Found(seat, PersonView.Of(chief)));
        if (fresh?.data == null) return false;
        CultureService.SetRealmCulture(fresh, Culture, updatePoliticalSystem: true);
        NameCultureRepair.RepairKingdom(fresh);
        if (raider.hasReligion())
        {
            fresh.setReligion(raider.religion);
            RulerPersonText.SetReligion(fresh.RulerPerson(), raider.religion);
        }
        fresh.AddMoney(fleet.money, TreasuryCategory.Diplomacy);
        CorpsSystem.RaiseStanding(fresh, seat, fleet.men);
        Book.settled[fresh.id] = Now;
        Tell(fresh, "viking_settle_log", raider.GetKingdomName(), seat.GetCityName(), fresh.GetKingdomName(), victim.GetKingdomName());
        return true;
    }

    // 落脚多年：先改奉当地的教，再随当地文化；随了就算完
    private static bool Blend(Kingdom kingdom, float years)
    {
        if (CultureService.GetRealmCulture(kingdom) != Culture) return true;
        Religion local = LocalFaith(kingdom);
        if (local != null && local != kingdom.religion && Rules.Converts(years, UnityEngine.Random.value))
        {
            ReligionConversionSystem.Convert(kingdom, local, kingdom.religion);
            return false;
        }
        if (local != null && local != kingdom.religion || !Rules.Blends(years, UnityEngine.Random.value)) return false;
        string culture = CultureService.GetMainCulture(kingdom.capital, initialize: false);
        if (!CultureService.IsValidCulture(culture) || culture == Culture || !CultureService.SetRealmCulture(kingdom, culture, updatePoliticalSystem: true)) return false;
        Tell(kingdom, "viking_blend_log", kingdom.GetKingdomName(), culture.GetCultureTranslate());
        return true;
    }

    // 四邻与本国各城里奉得最多的教
    private static Religion LocalFaith(Kingdom kingdom) => kingdom.cities.Concat(kingdom.cities.SelectMany(city => city.neighbours_cities ?? Enumerable.Empty<City>()))
        .Where(city => Merchants.Alive(city) && city != kingdom.capital && city.religion?.data != null).GroupBy(city => city.religion)
        .OrderByDescending(group => group.Count()).FirstOrDefault()?.Key;

    #endregion

    private static void Tell(Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"[EmpireCraft][维京] {text}");
    }
}
