using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 统一点数价目(用户 2026-12-08"战后根据胜利点数走结算""尽量将地块价值和距离什么的都标好统一的点数价格"
// "还有战略资源的价格呢"；问答定：按城买、城价由地块加总；与议和台合成一套点数。示意图 Tasks/ui-mockups/war-settlement.png)。
// 土地、远近、矿藏、条款都在这一张表上，战后结算(WarSettlement)与议和台(PeaceTable)共用：
//   · 城的底价 = 每块地 ZonePoints + 每户 HouseholdPoints + 各行生计每级 IndustryPerLevel + 港口 + 关城 + 官道经过的地
//               + 每处矿藏按贵贱档(WarObjective.Value，铀 10 … 铜 3)× MineralPerGrade，按剩余储量折；
//     都城不另加价(户数本来就多)，割都城另算死战(见 PeaceTermRules)；
//   · 谁来买另乘：远近(隔几座城，隔海在水师辐射内另乘，隔第三国或够不着不可求)；
//     归属(买方法理之内、买方自己占着、盟友占着——法理与自占两项折扣只取低的一项，不连乘)；
//     矿藏按买方再折(买方境内没有这种矿加价，买方还开采不了打折)；
//   · 称臣、扶立、改宗、通商这些条款仍按出的一方全境点数的几成(成数在 PeaceTermRules)，钱按十年户均年入折一点。
// 战功(WarMerit)也按这张表记：占着敌方的地按地块点数，攻下一座城另加城价的几成，歼敌、会战得胜各有定数。
// 数字全在下面的常量里，进游戏看着不对直接改；上半截是不碰游戏对象的算术，回归测试直接跑。
public static class WarPointRules
{
    #region 价目

    // 地块
    public const int ZonePoints = 5, HouseholdPoints = 1, IndustryPerLevel = 10, PortPoints = 60, FortPoints = 80, RoadPoints = 5;
    // 战略资源：每处矿藏按档；大片牧场(游牧)按四档
    public const int MineralPerGrade = 30, PastureGrade = 4;
    // 剩余储量折：采空(冷却中)按 MineralDepleted，别的按剩余比例、不低于它
    public const double MineralDepleted = 0.3d;
    // 买方境内没有这种矿、买方还开采不了
    public const double MineralLacking = 1.5d, MineralUnminable = 0.5d;
    // 远近：与买方接壤、隔一座城、隔两座、更远；隔海(在水师辐射内)
    public static readonly double[] HopFactors = { 1d, 1.3d, 1.6d, 2d };
    public const double OverseasFactor = 1.5d;
    // 走城找买方领土最多隔几座城，再远就算够不着(除非水师够得着)
    public const int MaxHops = 5;
    // 归属：买方法理之内、买方自己占着过半、盟友占着过半
    public const double DeJureFactor = 0.5d, HeldFactor = 0.8d, AllyHeldFactor = 1.2d;
    public const float HeldShare = 0.5f;
    // 不割城只要矿：岁供十年，按矿价的几成；至少这么多点
    public const double TributeShare = 0.2d;
    public const int TributeFloor = 10;
    // 战功：攻下一座城另加城价的几成，歼敌每千人、会战得胜各记多少
    public const double TakenCityBonus = 0.2d;
    public const int KillPointsPerThousand = 10, BattlePoints = 20;
    // 判负：一方失掉的点数(丢的城 + 被占的地)到全境的几成
    public const double DefeatShare = 0.5d;

    #endregion

    #region 算术(不碰游戏对象)

    // 城里不随买方变的那部分：地、户、生计、港口、关城、官道
    public static int LandPoints(int zones, int households, int industryLevels, bool port, int forts, int roadZones) =>
        Math.Max(0, zones) * ZonePoints + Math.Max(0, households) * HouseholdPoints + Math.Max(0, industryLevels) * IndustryPerLevel +
        (port ? PortPoints : 0) + Math.Max(0, forts) * FortPoints + Math.Max(0, roadZones) * RoadPoints;

    // 一处矿藏的底价：档 × MineralPerGrade，按剩余储量折(remaining 0~1；cooling = 采空了在冷却)
    public static int MineralPoints(int grade, float remaining, bool cooling)
    {
        double share = cooling ? MineralDepleted : Math.Max(MineralDepleted, Math.Min(1d, remaining));
        return (int)Math.Round(Math.Max(0, grade) * MineralPerGrade * share);
    }

    // 矿藏按买方再折：没有的加价，采不了的打折(两样都占时相乘)
    public static double MineralBuyerFactor(bool buyerHas, bool buyerCanMine) =>
        (buyerHas ? 1d : MineralLacking) * (buyerCanMine ? 1d : MineralUnminable);

    // 远近：hops = 与买方领土之间隔着几座城(0 = 接壤，负数 = 陆上走不到)；overseas = 水师辐射内。返回 0 = 够不着，不可求
    public static double DistanceFactor(int hops, bool overseas)
    {
        if (hops >= 0 && hops <= MaxHops) return HopFactors[Math.Min(hops, HopFactors.Length - 1)];
        return overseas ? OverseasFactor : 0d;
    }

    // 归属：法理、自占两项折扣只取低的一项；都不是而盟友占着过半的加价
    public static double OwnershipFactor(bool deJure, float ownHeld, float allyHeld)
    {
        if (deJure) return DeJureFactor;
        if (ownHeld >= HeldShare) return HeldFactor;
        return allyHeld >= HeldShare ? AllyHeldFactor : 1d;
    }

    // 买方眼里的城价；distance 为 0(够不着)时返回 0
    public static int CityPrice(int land, double minerals, double distance, double ownership) =>
        distance <= 0d ? 0 : Math.Max(1, (int)Math.Round((Math.Max(0, land) + Math.Max(0d, minerals)) * distance * ownership));

    public static int TributePrice(double mineralPrice) => Math.Max(TributeFloor, (int)Math.Round(Math.Max(0d, mineralPrice) * TributeShare));

    // 失点：丢的城 + 被占的地，占(眼下全境 + 丢的城)的几成
    public static double LostShare(int lostCities, int occupied, int realmNow)
    {
        int whole = Math.Max(0, realmNow) + Math.Max(0, lostCities);
        return whole <= 0 ? 0d : Math.Min(1d, (Math.Max(0, lostCities) + Math.Max(0, occupied)) / (double)whole);
    }

    public static int KillPoints(float soldiers) => (int)Math.Round(Math.Max(0f, soldiers) / 1000f * KillPointsPerThousand);

    #endregion

    #region 城的底价(缓存)

    public sealed class CityPoints
    {
        public int zones, households, industry, forts, roads, land;
        public bool port;
        // 各处矿藏：(矿, 档, 底价, 采空冷却中)
        public readonly List<(string id, int grade, int points, bool cooling)> minerals = new();
        public int mineralTotal;
        public int Total => land + mineralTotal;
        internal double at;
    }

    // 底价多久重算一次(世界时间，秒)：户数、矿藏变得慢，议和台、结算、战功一个月里要问很多遍
    private const double CacheSeconds = 30d;
    private static readonly Dictionary<long, CityPoints> Cache = new();
    private static readonly HashSet<int> TradeSeen = new();

    public static void ResetWorldState() => Cache.Clear();

    public static CityPoints Of(City city)
    {
        if (city?.data == null || city.isRekt() || World.world == null) return null;
        double now = World.world.getCurWorldTime();
        if (Cache.TryGetValue(city.id, out CityPoints cached) && now >= cached.at && now - cached.at < CacheSeconds) return cached;
        var result = new CityPoints { at = now };
        try
        {
            result.zones = city.zones?.Count ?? 0;
            result.households = Math.Max(0, CityPopulationSystem.Households(city));
            result.port = NavySystem.IsPort(city);
            if (city.zones != null)
                foreach (TileZone zone in city.zones)
                    if (RoadNetwork.IsRoad(zone)) result.roads++;
            TradeSeen.Clear();
            foreach (RuralSettlement settlement in RuralSettlementSystem.InCity(city))
            {
                if (settlement == null || settlement.cleared) continue;
                if (settlement.fort) result.forts++;
                if (settlement.trade >= 0 && TradeSeen.Add(settlement.trade))
                    result.industry += Math.Max(1, LivelihoodSystem.Level(city, settlement.trade));
            }
            foreach ((string id, _, float remaining, int cooldown) in MineralResourceSystem.Deposits(city))
            {
                int grade = WarObjective.Value(id);
                int points = MineralPoints(grade, remaining, cooldown > 0);
                result.minerals.Add((id, grade, points, cooldown > 0));
                result.mineralTotal += points;
            }
        }
        catch (Exception)
        {
            // 某一项取不到(读档半途、城正在拆)：按已经取到的算
        }
        result.land = LandPoints(result.zones, result.households, result.industry, result.port, result.forts, result.roads);
        Cache[city.id] = result;
        return result;
    }

    // 城的底价(不看谁来买)：议和台的城价、全境点数、战功里占地折点都按它
    public static int Base(City city) => Of(city) is CityPoints points ? Math.Max(1, points.Total) : 0;

    #endregion

    #region 买方眼里的城价

    public struct Quote
    {
        public int land, hops, price;
        public double minerals, distance, ownership;
        public bool overseas, deJure;
        public float ownHeld, allyHeld;
        public bool Reachable => distance > 0d;
    }

    // buyer 买 city 的价。ownHeld / allyHeld = 买方自己、买方盟友各占着这座城几成地块(战时按占领，结算时按停火那一刻记下的)
    public static Quote QuoteFor(City city, Kingdom buyer, float ownHeld, float allyHeld)
    {
        var quote = new Quote { hops = -1, ownHeld = ownHeld, allyHeld = allyHeld };
        CityPoints points = Of(city);
        if (points == null || buyer?.data == null || buyer.isRekt()) return quote;
        quote.land = points.land;
        if (points.minerals.Count > 0)
        {
            HashSet<string> has = MineralsOf(buyer);
            int level = buyer.capital?.data != null ? MineralResourceSystem.MiningLevel(buyer.capital) : 1;
            foreach ((string id, _, int value, _) in points.minerals)
                quote.minerals += value * MineralBuyerFactor(has.Contains(id), MineralResourceSystem.RequiredTier(id) <= level);
        }
        quote.hops = Hops(city, buyer);
        quote.overseas = (quote.hops < 0 || quote.hops > MaxHops) && StraitReach.Reaches(buyer, city);
        quote.distance = DistanceFactor(quote.hops, quote.overseas);
        quote.deJure = WarGoalSystem.Claimed(buyer, new[] { city }).Count > 0;
        // 还在守的城堡是守方的筹码(见 CastleSystem)
        quote.ownership = OwnershipFactor(quote.deJure, ownHeld, allyHeld) * CastleSystem.PriceFactor(city, buyer);
        quote.price = CityPrice(quote.land, quote.minerals, quote.distance, quote.ownership);
        return quote;
    }

    // 买方(连同所在帝国)境内已有的矿，缓存同底价
    private static readonly Dictionary<long, (double at, HashSet<string> set)> MineralCache = new();

    public static HashSet<string> MineralsOf(Kingdom buyer)
    {
        Kingdom realm = FrontSystem.Realm(buyer) ?? buyer;
        double now = World.world.getCurWorldTime();
        if (MineralCache.TryGetValue(realm.id, out (double at, HashSet<string> set) cached) && now >= cached.at &&
            now - cached.at < CacheSeconds) return cached.set;
        var set = new HashSet<string>();
        foreach (Kingdom kingdom in Members(realm))
            foreach (City city in kingdom.cities)
            {
                CityPoints points = Of(city);
                if (points == null) continue;
                foreach ((string id, _, _, _) in points.minerals) set.Add(id);
            }
        MineralCache[realm.id] = (now, set);
        return set;
    }

    private static IEnumerable<Kingdom> Members(Kingdom realm)
    {
        Layer.Empire empire = realm.GetEmpire();
        if (empire?.CoreKingdom == realm && empire.kingdoms_list != null)
        {
            foreach (Kingdom kingdom in empire.kingdoms_list)
                if (kingdom?.cities != null && !kingdom.isRekt()) yield return kingdom;
            yield break;
        }
        if (realm.cities != null && !realm.isRekt()) yield return realm;
    }

    // 这座城与买方(连同所在帝国)领土之间隔着几座城：只从这座城原主一边的城里走(隔着第三国不算)；走不到返回 -1
    private static readonly Queue<(City city, int depth)> HopQueue = new();
    private static readonly HashSet<long> HopSeen = new();

    public static int Hops(City city, Kingdom buyer)
    {
        if (city?.data == null || city.kingdom == null || buyer?.data == null) return -1;
        Kingdom realm = FrontSystem.Realm(buyer) ?? buyer, owner = FrontSystem.Realm(city.kingdom) ?? city.kingdom;
        HopQueue.Clear();
        HopSeen.Clear();
        HopQueue.Enqueue((city, 0));
        HopSeen.Add(city.id);
        while (HopQueue.Count > 0)
        {
            (City at, int depth) = HopQueue.Dequeue();
            if (at.neighbours_cities == null) continue;
            foreach (City next in at.neighbours_cities)
            {
                if (next?.data == null || next.isRekt() || next.kingdom == null) continue;
                Kingdom side = FrontSystem.Realm(next.kingdom) ?? next.kingdom;
                if (side == realm) return depth;
                if (side != owner || depth >= MaxHops || !HopSeen.Add(next.id)) continue;
                HopQueue.Enqueue((next, depth + 1));
            }
        }
        return -1;
    }

    #endregion
}
