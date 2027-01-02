using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战线(借鉴钢铁雄心)：每月结算一次。
//   ① 战线段：一座敌城里，与己方控制的地块相邻的敌控地块(己方城市被敌军占去的地块同理，可收复)；
//      与本方没有陆上接触的敌国(隔海、隔荒野)，就算别处还有陆上战线，也各开一路登陆(每月至多两路)：按离本国首都
//      由近及远挑够得着的敌城，从其外缘地块登陆——跨海登陆是硬限制：目标那片陆地上要有一处能靠岸的海滩，航线从本国港口
//      出发、不经过敌方制海海区、在舰种航程内(见 SeaLanding、NavySystem)；装得上运输船的兵力才能派去，整军装不下就按
//      剩下的运力分出先遣军(见 CorpsSystem.Detach)；登陆头一个月攻方战力 ×0.7；
//      守城分完兵、陆上攻势之前先为登陆抽兵，登陆不占三路陆上攻势的名额(见 FrontSystem.Landing)；
//   ② 分派：各国先按上月敌军的攻势分兵守城，余下的军集中攻打一两段；组织度太低的军回乡休整；
//      (用户转玩家 2026-10-17 "十座城，五个军团全部决定守首都，太怪了")攻势按敌军离那座城的远近打折(四块地以内全算、
//      十块以内算一半、更远算四分之一，免得远在千里的敌军一把首都定为目标就把全军拉回去)；守军不够分时按各城攻势比例分，
//      不让攻势最大的一座城把军全拿走；没派到的预备军不再全挤在驻地(中央军的驻地都在首都)，分驻本国各城——
//      先驻都城与边境大城(见 Stations)；
//      守城只留够用的：守军照来敌的八成留，团练挡得住的小股来犯不分军，一支军是来敌两倍以上就以攻代守
//      (先收复那座城被占的地，再打来敌最近的一段，见 Assign ①)；
//      军令(见 CorpsCommandSystem)：固守的城排第一、至少拿六成兵力；攻打的城所在(或离它最近)的一段，出征的军都投那里；
//   ③ 交战：攻方(兵力×组织度×火力) 对 守方(兵力×组织度×火力×(1.25+堑壕)，无军驻守时由团练抵抗)，
//      双方按战况伤亡、掉组织度；攻方占优就占领一块紧挨着进攻军团的地块，离它最近的进攻军团随即进驻
//      (一格一格推进，部队没到的地方战线不动；沿用地块占领模式，满城即陷落)，守方占优就夺回守军身边的一块；
//      守军还在时城中最后一块地不会丢；组织度归零的军溃退。
//      两边的军碰上就是一场会战(见 FrontSystem.Engagements)：参战的站定、近处的赶来，打着时战线不动，分出胜负才推进、收复；
//      打到城池跟前攻方每月定强攻还是围困。
//      主城池(城心那块地)陷落即整城投降(用户 2026-10-17 "军队推进攻下主城池那么城市会直接投降")：守军还在时据城死守、
//      城池放到最后打；守军溃散后先取城池，城池一破，余下的地块一并归攻方(见 Surrender)。
//      不论怎么破的(军团推进、平滑战线、小人占领、高正统扩散、转交)，主城池那片一落入敌手整个行政区都投降
//      (用户 2026-10-17 "一旦主城被破整个行政区都会被迫投降"，统一挂在 CityExtension.AddOccupiedTileZone，见 OnZoneTaken)。
//      困守一隅(用户 2026-10-17 "攻打一个地方就只剩这么一丝地盘也能不停的反攻回来")：守方只剩不到三分之一的地时，
//      守军战力按剩下的比例打折(最低五成)；团练只从守方还占着的那部分城里抽；攻方军团在上面或紧挨着看守的地，
//      守方不打赢就收不回来(以前攻方一退下休整，守方就一块块白白收回，看着像不停反攻)。
//      辖区按村镇划(用户 2026-10-17 选"城的辖区按村镇划"，见 CityDistricts)：城区一片、其余每块地归最近的村镇，
//      推进与收复都按片——拿下一片里紧挨着军团的一块地，那一片就一并到手；城区那片就是主城池；守军还在时城中最后一片不丢。占领区的年度扩散、正统扩张在军团模式下都不生效
//      (见 CityExtension.TryYearlyOccupationSpread、TrySpreadOccupiedZonesByMandate)。
//      地形(见 TerrainSystem)看攻方要推进的那块地：攻方战力打折、双方额外掉组织度、限制每月推进的块数。
//      城墙(见 FrontSystem.Wall)：那块地与攻方一侧隔着城墙、又没有对攻方开着的关门，攻方战力 ×0.7、推进速度 ×0.5、
//      每月最多推进块数减一，红夷大炮破城时减半；挑推进的地块先挑不隔墙的。
// 远距离不交战(用户 2026-10-15："能不能阻止远距离交战，但是很近的海岛却可以")：只打本方(连同所在帝国)够得着的敌城——
//   与本方的城接壤、同一块陆地上离本方某座城不过 LandReachTiles 格，或隔海不远(离本方水师港口不过 StraitReach 的距离)；
//   远方的盟友不再千里驰援，远洋登陆打不了，够不着的仗只是名义上开着。
//   陆上不穿第三国(用户 2026-10-17 "又在跨国打架""军队还过不去")：同一块陆地上离得近，还要从本方控制的地块出发、
//   只经过无主之地与本方、盟友、交战敌国的地块走得到那座城(见 LandRoute)；中间隔着不相干的第三国就够不着，
//   军团行军也尽量绕开第三国的地(见 CorpsSystem.FindPath)。
//   无人区(见 WildernessPassage；用户 2026-10-29 选军队"只能沿路过"，游牧过沙漠冻土、阿拉伯过沙漠不受限)：对本方过不去的无人区
//   同高山——陆路不经过它(见 Passable、LandRoute：隔着它走不过去的城只能坐船去打)，战线段、防线不划在它上面，
//   军团不派去隔着它绕不过去的战线与城(见 Assign)，战线朱红不画在它边上。
//   只隔着无人区相邻的城(见 WildernessNeighbours；用户 2026-11-04)走得通就够得着，不限 LandReachTiles，走廊常比它长(见 InReach)。
// 军团须开到战线附近(两块地块以内)才参战。
// 叛乱初起时被叛方有集结期(见 MusterSystem)：不反攻、只有附近的军能守城、守方战力打折。
public static partial class FrontSystem
{
    private const int ArriveDistance = 2;
    private const float DefenderBonus = 1.25f;
    // 红夷大炮破城：攻方有重炮营时守方城池守势降到这么多，堑壕只剩一半、团练抵抗剩七成(见 CorpsArmSystem.Breaches)
    private const float BreachedDefenderBonus = 1.1f, BreachedEntrench = 0.5f, BreachedMilitia = 0.7f;
    private const float CasualtyRate = 0.16f;
    internal const float RetreatOrg = 10f;
    internal const float ReadyOrg = 25f;
    // 守城分兵(见 Assign ①)：守军照来敌的几成留；团练是来敌的几倍就不专门分军；缺口不到下一支军的几成就不再添；
    // 一支军是来敌的几倍就以攻代守；反击至多打离那座城几块地的一段
    private const float DefendShare = 0.8f, MilitiaCover = 1.5f, SmallGap = 0.25f, CounterOvermatch = 2f, CounterReach = 8f;
    // 全线推进(用户 2026-11-09 "为什么不能像钢铁雄心三一样保持战线"，选"全线推进，孤块自动归位")：陆上攻势不再限三路，
    // 挑段时先补还没人攻的段(见 Score 的 spread)，兵多了再往有人攻的段加，沿整条接壤边界一起往前推
    private const int MaxOffensives = int.MaxValue;
    private const float LandReachTiles = 80f;

    public sealed class BattleView
    {
        public long city_id;
        public int zone_id = -1;
        public float ratio;
        public float attack, defend;
        public long attacker_id = -1L, defender_id = -1L;
        public int taken;
        public double time;
        public FrontTerrain terrain;
        // 隔城墙攻坚、红夷大炮破城(见 FrontSystem.Wall)
        public bool wall, wall_breach;
        // 渡海登陆(还没在那座城站住脚，攻方 ×LandingAttack，见 FrontSystem.Landing)
        public bool landing;
        // 会战打了几个月(见 FrontSystem.Engagements)；打到城下时是强攻还是围困
        public int months;
        public bool storm, invest;
        // 上回结算时到了城下、算进兵力的军(攻方连同友邦)：提示框的军数与兵力是同一批
        public int attack_corps, defend_corps;
        // 以下只给界面看：胜算拆账(见 BattleAccount)；这场仗近几个月的折损与胜算；照上月的掉法几个月后撑不住(-1 看不出来)；
        // 打到城下时强攻的胜算、城里的粮还够几个月(没到城下为 -1)
        public BattleAccount account;
        public List<BattleMonth> history;
        public int attack_break = -1, defend_break = -1;
        public float storm_ratio = -1f, city_food = -1f;
        // 接战正面：两边各上得了几成人(见 BattleRules.Front)；城墙还剩几成(没到城下为 -1)；退守城里、这个月没打到他们的兵(见 FrontSystem.Garrison)
        public float attack_front = 1f, defend_front = 1f, wall_left = -1f, shut_men;
        // 上墙守城的城主私兵(见 FrontSystem.Household)
        public float household;
        // 正在城下和援军野战
        public bool relief;
    }

    public static readonly Dictionary<long, BattleView> Battles = new();
    private static readonly HashSet<long> Engaged = new();
    // 这一轮月末结算里打过的；结算分几帧做，全部结完才换上去，免得牌子中途一闪
    private static readonly HashSet<long> EngagedNow = new();
    private static readonly Dictionary<long, List<(double time, string text)>> Logs = new();

    public static bool EngagedLastMonth(CorpsData corps) => corps != null && Engaged.Contains(corps.id);

    // 战线动过几回：哪个月有交战(地块可能易手)就加一。手机舆图见它变了就提早重发总图，不等满平时的间隔(见 TerminalHost.SightDue)
    public static int TerritoryStamp { get; private set; }

    public static void ResetWorldState()
    {
        _battleAt = _roundBefore = -1d;
        Battles.Clear();
        Unmet.Clear();
        AidGiven.Clear();
        Engaged.Clear();
        MassSince.Clear();
        ThreatCache.Clear();
        GuestPosts.Clear();
        StationPlans.Clear();
        CityBorders.Clear();
        Logs.Clear();
        ResetSmooth();
        TerrainSystem.ResetWorldState();
        SeaLandingDiagnostics.ResetWorldState();
        EncirclementSystem.ResetWorldState();
        _contested.Clear();
        _contestedAt = -1;
        _fronts.Clear();
        _frontsNext.Clear();
        FrontIds.Clear();
        FrontVersion++;
        LandRoutes.Clear();
        MonthPressure.Clear();
        MonthLandingSectors.Clear();
        SectorCache.Clear();
        SectorSignatures.Clear();
        _assignFrame = -1;
        ResetLandings();
        ResetEngagements();
        ResetPrudence();
        ResetCutOff();
        ResetParallel();
    }

    #region 敌我

    public static Kingdom Realm(Kingdom kingdom) =>
        kingdom?.GetEmpire()?.CoreKingdom is Kingdom core && core.data != null && !core.isRekt() ? core : kingdom;

    public static bool Hostile(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null || a == b || a.isRekt() || b.isRekt()) return false;
        if (a.isInWarWith(b)) return true;
        Kingdom ra = Realm(a), rb = Realm(b);
        if (ra == rb) return false;
        return ra.isInWarWith(rb) || ra.isInWarWith(b) || a.isInWarWith(rb);
    }

    // 真打起来的两方(各取所在帝国的核心)：本月有战线段的(见 Assign)。地图上的战线朱红只画在这几对之间
    // (用户 2026-10-17 "明明没大仗还有战线"，选"真打起来的地方才画"：以前只看两国交没交战，宣了战却够不着、没接上火的也画)
    private static HashSet<(long, long)> _fronts = new(), _frontsNext = new();
    // 名单里出现过的国(连同帝国核心)编号、名单变一次加一(显卡上色据此重排交战表，见 SmoothBorders.Gpu)
    private static readonly HashSet<long> FrontIds = new();
    internal static int FrontVersion { get; private set; }
    internal static bool InFront(long id) => FrontIds.Contains(id);

    public static bool HasFront(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null) return false;
        if (_fronts.Contains((a.id, b.id))) return true;
        Kingdom ra = Realm(a), rb = Realm(b);
        return ra?.data != null && rb?.data != null && _fronts.Contains((ra.id, rb.id));
    }

    // 记两国本身(同一帝国的成员互相打时只有这一对)，再记各自帝国的核心
    private static void NoteFront(Kingdom side, Kingdom enemy)
    {
        if (side?.data == null || enemy?.data == null || side == enemy) return;
        _frontsNext.Add((side.id, enemy.id));
        _frontsNext.Add((enemy.id, side.id));
        Kingdom ra = Realm(side), rb = Realm(enemy);
        if (ra?.data == null || rb?.data == null || ra == rb) return;
        _frontsNext.Add((ra.id, rb.id));
        _frontsNext.Add((rb.id, ra.id));
    }

    // 本月的名单换上；变了的几方各城重画
    private static void SwapFronts()
    {
        var changed = new HashSet<long>();
        foreach ((long a, long b) in _fronts)
            if (!_frontsNext.Contains((a, b))) { changed.Add(a); changed.Add(b); }
        foreach ((long a, long b) in _frontsNext)
            if (!_fronts.Contains((a, b))) { changed.Add(a); changed.Add(b); }
        (_fronts, _frontsNext) = (_frontsNext, _fronts);
        _frontsNext.Clear();
        if (changed.Count > 0)
        {
            FrontIds.Clear();
            foreach ((long a, long b) in _fronts)
            {
                FrontIds.Add(a);
                FrontIds.Add(b);
            }
            FrontVersion++;
            SmoothBorders.RefreshFronts(changed);
        }
    }

    public static bool Friendly(Kingdom a, Kingdom b) =>
        a?.data != null && b?.data != null && (a == b || !Hostile(a, b) && (Realm(a) == Realm(b) || a.isInWarOnSameSide(b)));

    // 占领记在谁名下：本国与城主正式交战就是本国，否则(帝国藩属替宗主作战)记在宗主名下
    public static Kingdom Belligerent(Kingdom side, Kingdom owner)
    {
        if (side == null || owner == null || side.isInWarWith(owner)) return side;
        Kingdom realm = Realm(side);
        return realm != null && realm != side && (realm.isInWarWith(owner) || realm.isInWarWith(Realm(owner))) ? realm : side;
    }

    public static Kingdom Controller(TileZone zone)
    {
        City city = zone?.city;
        if (city?.data == null || city.isRekt()) return null;
        return city.GetTileZoneOccupier(zone) ?? city.kingdom;
    }

    #endregion

    #region 战线段

    private sealed class Sector
    {
        public City City;
        public readonly List<TileZone> Targets = new();
        public bool Landing;
        // 登陆战线的城从本方控制的地块走陆路走得到(不穿第三国，见 LandRoute)；走不到的，同一片陆地上的军也要坐船(见 FrontSystem.Landing)
        public bool Overland = true;
    }

    // 敌城里可以下手的地块：敌控、且与己方控制的地块相邻；不可通行的高山、本方过不去的无人区两边都不算
    // (见 TerrainSystem.Impassable、WildernessPassage)
    private static List<TileZone> TargetZones(Kingdom side, City city)
    {
        var result = new List<TileZone>();
        if (city?.zones == null) return result;
        foreach (TileZone zone in city.zones)
        {
            if (zone == null || !Hostile(side, Controller(zone)) || TerrainSystem.Impassable(zone) ||
                !WildernessPassage.Passable(zone, side)) continue;
            foreach (TileZone neighbour in zone.neighbours ?? Array.Empty<TileZone>())
            {
                if (neighbour == null || neighbour.world_edge || TerrainSystem.Impassable(neighbour) ||
                    !TerrainSystem.Crossable(neighbour, zone) || !WildernessPassage.Passable(neighbour, side)) continue;
                Kingdom controller = Controller(neighbour);
                if (controller == null || !Friendly(side, controller)) continue;
                result.Add(zone);
                break;
            }
        }
        return result;
    }

    // 登陆点：敌城外缘(邻接无主地块或海)的地块
    private static List<TileZone> LandingZones(City city)
    {
        var result = new List<TileZone>();
        if (city?.zones == null) return result;
        foreach (TileZone zone in city.zones)
        {
            if (zone == null || TerrainSystem.Impassable(zone)) continue;
            if ((zone.neighbours ?? Array.Empty<TileZone>()).Any(neighbour => neighbour != null && !neighbour.world_edge &&
                                                                              neighbour.city == null))
                result.Add(zone);
        }
        return result;
    }

    // 没有登陆点的敌城(四面都是别家的城)：从本方走得进的外缘下手——借了道的第三国、交战敌国的别的城那一侧。
    // 2026-12-15 查统一战争打不完：晋只剩河中、同州，四面是别国，陆路借道走得通却一块可下手的地也没有，不派军、也不判和，
    // 一挂二十年，统一者的两场名额全叫这种仗占着
    private static List<TileZone> ApproachZones(Kingdom side, City city)
    {
        List<TileZone> result = LandingZones(city);
        if (result.Count > 0 || city?.zones == null) return result;
        foreach (TileZone zone in city.zones)
        {
            if (zone == null || TerrainSystem.Impassable(zone)) continue;
            foreach (TileZone neighbour in zone.neighbours ?? Array.Empty<TileZone>())
            {
                if (neighbour == null || neighbour.world_edge || neighbour.city == city || !TerrainSystem.Crossable(neighbour, zone) ||
                    !Passable(side, neighbour)) continue;
                result.Add(zone);
                break;
            }
        }
        return result;
    }

    // 攻方在这座城能下手的地块：与己方控制的地块相邻的(TargetZones)；一块都没有——渡海来的、隔着无主地远征的，
    // 本方在城边上还没有地——就从城的外缘(LandingZones)下手；进攻军团脚下的敌控地块总算(军到了哪里才推哪里，见 Beside)。
    // 以前只有按登陆结算的仗(本月记了渡海战线，见 Assign)才许从外缘下手：攻方在那片陆地上已有立足点时，新开的渡海战线
    // 算"陆路走得通"、不按登陆结算，军坐船到了城下却一块也占不了(群友 2026-11-16 截图：胜算 95%~100%、
    // 几万人对一千，已占地块一直 0/89)；同一片陆地上隔着无主地的远征也一样
    private static List<TileZone> AttackZones(Kingdom attacker, City city, List<CorpsData> spearheads)
    {
        List<TileZone> targets = TargetZones(attacker, city);
        if (targets.Count == 0)
            foreach (TileZone zone in ApproachZones(attacker, city))
                if (Hostile(attacker, Controller(zone))) targets.Add(zone);
        if (spearheads == null) return targets;
        foreach (CorpsData corps in spearheads)
        {
            TileZone at = CorpsSystem.Zone(corps);
            if (at == null || at.city != city || targets.Contains(at) || TerrainSystem.Impassable(at) ||
                !Hostile(attacker, Controller(at))) continue;
            targets.Add(at);
        }
        return targets;
    }

    private static List<Kingdom> _atWar = new();

    // 一个月内敌对国一样的国家(同一帝国的成员通常如此)共用一份陆上战线段。以前帝国每个成员都把全部敌城的地块扫一遍，
    // 几十个成员时月度结算一次卡几百毫秒。跨海登陆点按各国的都城与航线算，不共用：
    // 陆上那份照旧共用，只有登陆另算(以前只要有一国算出了登陆，同签名的各国连陆上战线段一起每国重算一遍)；
    // 同签名第一国没算出登陆的，后面的国也不另算登陆(同以前)
    private static readonly Dictionary<string, (List<Sector> land, bool landing)> SectorCache = new();
    private static readonly Dictionary<Kingdom, string> SectorSignatures = new();

    private static string SectorSignature(Kingdom side)
    {
        if (SectorSignatures.TryGetValue(side, out string signature)) return signature;
        var key = new global::System.Text.StringBuilder();
        key.Append(Realm(side).id).Append(':');
        foreach (Kingdom other in _atWar)
            if (Hostile(side, other)) key.Append(other.id).Append(',');
        return SectorSignatures[side] = key.ToString();
    }

    private static List<Sector> CachedSectors(Kingdom side)
    {
        string signature = SectorSignature(side);
        NavySystem.DesiredLanding.Remove(side.id);
        if (SectorCache.TryGetValue(signature, out var shared))
            return shared.landing ? WithLandings(side, shared.land) : shared.land;
        // 这一帧多核算好了的(见 FrontSystem.Parallel)
        if (!PrefetchedLand.TryGetValue(signature, out List<Sector> land))
            using (FrameProfiler.Measure("战线段·陆上")) land = LandSectors(side);
        List<Sector> sectors;
        using (FrameProfiler.Measure("战线段·登陆")) sectors = WithLandings(side, land);
        SectorCache[signature] = (land, sectors.Count > land.Count);
        return sectors;
    }

    // 本方(连同所在帝国各成员国)的城
    private static HashSet<City> HomeCities(Kingdom side)
    {
        var home = new HashSet<City>();
        IEnumerable<Kingdom> members = side.GetEmpire() is Layer.Empire empire && !empire.isRekt() && !empire.IsArchived()
            ? empire.kingdoms_list.Append(side) : new[] { side };
        foreach (Kingdom member in members)
        {
            if (member?.cities == null || member.isRekt()) continue;
            foreach (City city in member.cities)
                if (city?.data != null && !city.isRekt()) home.Add(city);
        }
        return home;
    }

    // 够得着这座城：本方的城、与本方的城接壤、同一块陆地上离本方某座城不远，或隔海不远
    private static bool InReach(Kingdom side, City city, HashSet<City> home)
    {
        if (home.Contains(city)) return true;
        // 逐个看(以前 Any(home.Contains) 每次新建委托，月初每国对每座敌城各两次)
        if (city.neighbours_cities != null)
            foreach (City next in city.neighbours_cities)
                if (next != null && home.Contains(next)) return true;
        bool wildNeighbour = false;
        IReadOnlyList<City> wild = WildernessNeighbours.Of(city);
        for (int i = 0; i < wild.Count; i++)
            if (wild[i] != null && home.Contains(wild[i]))
            {
                wildNeighbour = true;
                break;
            }
        if (wildNeighbour && LandRoute(side, city)) return true;
        WorldTile tile = city.getTile();
        if (tile == null) return false;
        float limit = LandReachTiles * LandReachTiles;
        foreach (City own in home)
        {
            WorldTile at = own.getTile();
            if (at != null && at.isSameIsland(tile) && Toolbox.SquaredDistTile(at, tile) <= limit && LandRoute(side, city)) return true;
        }
        return StraitReach.Reaches(side, city);
    }

    // 陆路：从这座城往外，只经过能走的地块(见 Passable)找得到本方控制的地块；按(本方帝国, 城)缓存三个月。
    // 以前每月清空，每月月初各国对近处每座敌城重新广度搜索(找不到的要搜满 6000 块)；
    // 本方的敌国一变(宣战、议和)，能走的地就变了，记下时的敌国签名对不上就重找
    private const int LandRouteSearch = 6000, LandRouteMonths = 3;
    private static readonly Dictionary<(long, long), (bool found, double at, long signature, bool noted)> LandRoutes = new();
    // 当前在算战线段的一方的敌国签名(见 Sectors)
    private static long _routeSignature;
    // 广度搜索用的常驻表：按地块编号记这一轮搜过没有(戳记)、待搜的队列。以前每次新建集合与队列，搜满 6000 块时一次一两百 KB，
    // 月初各国对近处每座敌城各搜一回，是「战线·分派」分配的大头
    private static int[] _routeSeen = new int[0];
    private static int _routeStamp, _routeSeenCount;
    private static readonly Queue<TileZone> RouteQueue = new();

    private static bool RouteVisit(int id)
    {
        if (id < 0) return false;
        if (id >= _routeSeen.Length) global::System.Array.Resize(ref _routeSeen, Math.Max(id + 1, _routeSeen.Length * 2));
        if (_routeSeen[id] == _routeStamp) return false;
        _routeSeen[id] = _routeStamp;
        _routeSeenCount++;
        return true;
    }

    // 能走的地块：陆地、不是高山、不是本方过不去的无人区(见 WildernessPassage)，归属无主或本方、盟友、交战敌国、
    // 许本方借道的国家(见 MilitaryAccessSystem)；不相干的第三国不走
    public static bool Passable(Kingdom side, TileZone zone)
    {
        if (zone == null || TerrainSystem.Impassable(zone) || SeaRegionSystem.IsSea(zone) ||
            !WildernessPassage.Passable(zone, side)) return false;
        Kingdom owner = Controller(zone);
        return owner == null || owner.wild || Friendly(side, owner) || Hostile(side, owner) || MilitaryAccessSystem.Grants(owner, side);
    }

    private static bool LandRoute(Kingdom side, City target)
    {
        if (target?.zones == null || target.data == null) return false;
        var key = (Realm(side).id, target.data.id);
        double now = World.world.getCurWorldTime();
        if (LandRoutes.TryGetValue(key, out var known) && known.signature == _routeSignature && now >= known.at &&
            Date.getMonthsSince(known.at) < LandRouteMonths)
        {
            // 后台提前算的，走不通还没记过借道(见 FrontSystem.Parallel)
            if (!known.noted)
            {
                LandRoutes[key] = (known.found, known.at, known.signature, true);
                if (!known.found) MilitaryAccessSystem.NoteBlocked(side, target);
            }
            return known.found;
        }
        using var measure = FrameProfiler.Measure("战线段·陆路搜索");
        if (++_routeStamp == int.MaxValue)
        {
            global::System.Array.Clear(_routeSeen, 0, _routeSeen.Length);
            _routeStamp = 1;
        }
        _routeSeenCount = 0;
        Queue<TileZone> queue = RouteQueue;
        queue.Clear();
        foreach (TileZone zone in target.zones)
            if (zone != null && RouteVisit(zone.id)) queue.Enqueue(zone);
        bool found = false;
        while (queue.Count > 0 && _routeSeenCount < LandRouteSearch && !found)
        {
            TileZone zone = queue.Dequeue();
            foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
            {
                if (next == null || !RouteVisit(next.id)) continue;
                if (Controller(next) is Kingdom owner && Friendly(side, owner) && !TerrainSystem.Impassable(next) &&
                    TerrainSystem.Crossable(next, zone) && WildernessPassage.Passable(next, side))
                {
                    found = true;
                    break;
                }
                if (Passable(side, next)) queue.Enqueue(next);
            }
        }
        queue.Clear();
        if (LandRoutes.Count > 20000) LandRoutes.Clear();
        LandRoutes[key] = (found, now, _routeSignature, true);
        // 近处的敌城走不到：年底看是不是被第三国隔着，向它借道
        if (!found) MilitaryAccessSystem.NoteBlocked(side, target);
        return found;
    }

    // 陆上战线段：敌城(连同己方被占去地块要收复的城)里够得着的
    private static List<Sector> LandSectors(Kingdom side)
    {
        var sectors = new Dictionary<City, Sector>();
        HashSet<City> home = HomeCities(side);
        void Collect(City city)
        {
            if (city?.data == null || city.isRekt() || sectors.ContainsKey(city)) return;
            bool reach;
            using (FrameProfiler.Measure("战线段·够不够得着")) reach = InReach(side, city, home);
            if (!reach) return;
            List<TileZone> targets;
            using (FrameProfiler.Measure("战线段·可下手地块")) targets = TargetZones(side, city);
            if (targets.Count == 0) return;
            var sector = new Sector { City = city };
            sector.Targets.AddRange(targets);
            sectors[city] = sector;
        }
        var hostiles = _atWar.Where(other => Hostile(side, other)).ToList();
        // 敌国签名：陆路缓存(见 LandRoute)只在敌国没变时沿用
        long signature = Realm(side).id;
        foreach (Kingdom hostile in hostiles) signature = unchecked(signature * 31 + hostile.id);
        // 借道签了、废了，能走的地也变了
        signature = unchecked(signature * 31 + MilitaryAccessSystem.Version);
        _routeSignature = signature;
        foreach (Kingdom hostile in hostiles)
            foreach (City city in hostile.cities ?? new List<City>())
                Collect(city);
        // 己方(含盟友)被敌军占去地块的城：收复
        foreach (Kingdom friend in _atWar.Where(other => Friendly(side, other)))
            foreach (City city in friend.cities ?? new List<City>())
                if (city?.GetOrCreate().OccupiedStatus?.Count > 0) Collect(city);
        return sectors.Values.ToList();
    }

    // 陆上战线段之外，按本国都城另开的登陆战线；没有登陆时原样返回陆上那份
    private static List<Sector> WithLandings(Kingdom side, List<Sector> land)
    {
        WorldTile origin = side.capital?.getTile();
        var hostiles = _atWar.Where(other => Hostile(side, other)).ToList();
        if (hostiles.Count == 0 || origin == null) return land;
        long signature = Realm(side).id;
        foreach (Kingdom hostile in hostiles) signature = unchecked(signature * 31 + hostile.id);
        // 借道签了、废了，能走的地也变了
        signature = unchecked(signature * 31 + MilitaryAccessSystem.Version);
        _routeSignature = signature;
        HashSet<City> home = HomeCities(side);
        var sectors = new Dictionary<City, Sector>();
        foreach (Sector sector in land) sectors[sector.City] = sector;
        // 与本方没有陆上接触的敌国(隔海、隔着荒野)：各开一路登陆，就算别处还有陆上战线。
        // 玩家反馈"远洋打仗还是有问题，两个隔海的国家一千五百年没打下来"：以前本方只要还有一条陆上战线(连同帝国别处的仗、
        // 要收复的盟城)就不登陆，而且只试离都城最近的一座城，那座城航线不通就整个放弃
        var contact = new HashSet<long>();
        foreach (Sector sector in sectors.Values)
        {
            if (sector.City.kingdom is Kingdom owner && Hostile(side, owner)) contact.Add(owner.id);
            else if (sector.City.GetOrCreate().OccupiedStatus is { } occupied)
                foreach (var pair in occupied)
                    if (pair.Value?.Count > 0) contact.Add(pair.Key);
        }
        int fronts = 0;
        foreach (Kingdom hostile in hostiles.Where(hostile => !contact.Contains(hostile.id))
                     .OrderBy(hostile => hostile.capital?.getTile() is WorldTile at ? Toolbox.SquaredDistTile(at, origin) : float.MaxValue))
        {
            if (fronts >= MaxLandingFronts) break;
            Sector beachhead = LandingSector(side, hostile, home, origin, out City wanted, out int route);
            // 跨海：记下想登陆的城(舰队据此多造运输船、去打通航线)；航线不通也记下最近的那座
            City desired = beachhead != null && route > 0 ? beachhead.City : wanted;
            if (desired != null && !NavySystem.DesiredLanding.ContainsKey(side.id)) NavySystem.DesiredLanding[side.id] = desired.id;
            SeaLandingDiagnostics.Pair(side, hostile, beachhead?.City, wanted, route,
                beachhead != null && route > 0 && beachhead.City.getTile().isSameIsland(origin));
            if (beachhead == null || sectors.ContainsKey(beachhead.City)) continue;
            sectors[beachhead.City] = beachhead;
            fronts++;
        }
        return fronts == 0 ? land : sectors.Values.ToList();
    }

    // 每月至多另开几路登陆；每个敌国至多试几座跨海的城
    private const int MaxLandingFronts = 2, MaxLandingTries = 8;

    // 登陆战线：敌国够得着的城里，按离本国都城由近及远试，挑第一座有登陆点、跨海时有能靠岸的海滩(航线不经敌方制海、
    // 在舰种航程内，见 SeaLanding.Beachhead)的城；跨海的登陆点挑临海的地块。
    // 与都城同在一片陆地、却隔着第三国走不过去的城(只因水师辐射够得着才算够得着，见 InReach)也按跨海算：要有海滩，
    // 只从临海的地块登陆，同一片陆地上的军也坐船沿海绕过去(见 FrontSystem.Landing)；以前这种城当作陆路，军从第三国的地上穿过去。
    // wanted：第一座够得着的跨海的城(航线不通也算，舰队据此去打通航线)；route：选中那座城的航线经过几个海区(不跨海为 0)
    private static Sector LandingSector(Kingdom side, Kingdom hostile, HashSet<City> home, WorldTile origin, out City wanted,
        out int route)
    {
        wanted = null;
        route = 0;
        int tries = 0;
        foreach (City city in (hostile.cities ?? new List<City>())
                     .Where(city => city?.data != null && !city.isRekt() && city.getTile() != null)
                     .OrderBy(city => Toolbox.SquaredDistTile(city.getTile(), origin)).ToList())
        {
            if (!InReach(side, city, home)) continue;
            List<TileZone> landing = ApproachZones(side, city);
            if (landing.Count == 0) continue;
            bool sameIsland = city.getTile().isSameIsland(origin);
            bool overland = LandRoute(side, city);
            if (!sameIsland || !overland)
            {
                wanted ??= city;
                if (++tries > MaxLandingTries) break;
                var (shore, path) = SeaLanding.Beachhead(side, city.getTile().zone);
                if (shore == null) continue;
                List<TileZone> coastal = landing.Where(SeaLanding.HasWaters).ToList();
                if (coastal.Count > 0) landing = coastal;
                else if (sameIsland) continue;
                route = path.Count;
            }
            var sector = new Sector { City = city, Landing = true, Overland = overland };
            sector.Targets.AddRange(landing);
            return sector;
        }
        return null;
    }

    #endregion

    #region 月度结算

    // 上月各城的守军(按有效兵力)：选进攻段时估算难度用
    private static readonly Dictionary<long, float> DefenseByCity = new();

    // 月度结算分三段(CorpsSystem 分帧调用)：BeginMonth 一次；AssignMonth 逐国分派，可以分几帧；EndMonth 交战结算一次。
    // 上月攻势、本月登陆战线在三段之间保留
    private static readonly Dictionary<long, List<(Kingdom attacker, float strength)>> MonthPressure = new();
    private static readonly Dictionary<long, bool> MonthLandingSectors = new();
    private static double _monthNow;
    // 各城守不满的缺口(城 → 还差多少兵、哪个月算的)：本国分派守军时记下，奉诏出征的同帝国成员照着去补(见 AidCities)；
    // AidGiven：这个月各家已经答应补上的。分派逐国排着来，先后不定，缺口记两个月
    private static readonly Dictionary<long, (float men, double at)> Unmet = new();
    private static readonly Dictionary<long, float> AidGiven = new();
    private const double UnmetSeconds = 10d;
    private static int _assignFrame = -1;

    // 一帧里结完整个月
    public static void MonthTick(double now)
    {
        BeginMonth(now);
        using (FrameProfiler.Measure("战线·分派"))
        {
            var queue = new Queue<Kingdom>(World.world.kingdoms.ToList());
            while (queue.Count > 0) AssignMonth(queue.Dequeue(), queue);
        }
        EndMonth();
    }

    public static void BeginMonth(double now)
    {
        _roundBefore = _monthNow > 0d && _monthNow < now ? _monthNow : -1d;
        _monthNow = now;
        _roundsThisYear++;
        SeaLandingDiagnostics.MonthTick();
        MusterSystem.MonthTick();
        FactionPurgeSystem.MonthTick();
        _atWar = World.world.kingdoms.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() &&
                                                       (kingdom.hasEnemies() || Realm(kingdom).hasEnemies())).ToList();
        AtWarSet.Clear();
        AtWarSet.UnionWith(_atWar);
        BeginPipeline();
        DefenseByCity.Clear();
        CityDistricts.Reset();
        EncirclementSystem.BeginAssign();
        foreach ((Kingdom owner, CorpsData corps) in CorpsSystem.All())
        {
            if (corps.sector_city_id < 0 || corps.task is not ("defend" or "attack")) continue;
            City city = World.world.cities.get(corps.sector_city_id);
            if (city?.kingdom == null || !Friendly(owner, city.kingdom)) continue;
            DefenseByCity.TryGetValue(city.id, out float value);
            DefenseByCity[city.id] = value + Effective(corps);
        }
        // 上一轮收尾出过错的从头来；两轮之间先打起来的那个月(见 BattleTick)正结到一半的不动它
        if (_ending) ResetResolve();
        PruneEngagements(now);
        WarCampaigns.Sweep(now);
        IndexJoin();
        // 上月各城受到的攻势(哪国、多少兵力)：守方只按敌军的攻势分兵
        Dictionary<long, List<(Kingdom attacker, float strength)>> pressure = MonthPressure;
        pressure.Clear();
        foreach ((Kingdom attacker, CorpsData corps) in CorpsSystem.All())
            if (corps.task == "attack" && corps.sector_city_id >= 0)
            {
                if (!pressure.TryGetValue(corps.sector_city_id, out var list))
                    pressure[corps.sector_city_id] = list = new List<(Kingdom, float)>();
                // 离那座城越远，攻势越虚：四块地以内全算、十块以内算一半、更远算四分之一
                TileZone target = World.world.cities.get(corps.sector_city_id)?.getTile()?.zone;
                float distance = target == null ? 0f : CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), target);
                list.Add((attacker, corps.strength * (distance <= 4f ? 1f : distance <= 10f ? 0.5f : 0.25f)));
            }
        // 附编在分派之前定(见 CorpsAttachment)：有城受攻的国，附编出去的军回来守
        var threatened = new HashSet<Kingdom>();
        foreach (KeyValuePair<long, List<(Kingdom attacker, float strength)>> pair in pressure)
            if (World.world.cities.get(pair.Key)?.kingdom is Kingdom owner && pair.Value.Any(entry => Hostile(owner, entry.attacker)))
                threatened.Add(owner);
        // 叛乱该谁去平：先点好名，附编、分派都照它(见 SuppressionSystem)
        SuppressionSystem.MonthTick(pressure);
        // 别的仗：近处的军先上，不够才从远处点名、会合成一股(见 ExpeditionSystem)
        ExpeditionSystem.MonthTick(pressure);
        CorpsAttachment.Plan(threatened);
        MonthLandingSectors.Clear();
        _frontsNext.Clear();
        AidGiven.Clear();
        foreach (long id in Unmet.Where(pair => now < pair.Value.at || now - pair.Value.at > UnmetSeconds).Select(pair => pair.Key).ToList())
            Unmet.Remove(id);
    }

    // 这一轮分派算不算在打仗(见 BeginMonth)
    internal static bool AtWar(Kingdom kingdom) => AtWarSet.Contains(kingdom);

    // upcoming：队里排在后面、这个月还要分派的国(多核时一起算陆上战线段，见 FrontSystem.Parallel)
    public static void AssignMonth(Kingdom kingdom, IEnumerable<Kingdom> upcoming = null, int maxBatch = int.MaxValue)
    {
        List<CorpsData> list = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetOrCreate().corps;
        if (list == null || list.Count == 0) return;
        // 分几帧分派时，共用的陆上战线段只在同一帧里共用：隔了几帧，逐格推进可能已改了地块归属。
        // 后台算的整月共用，取用时剔掉易手的地块(见 SectorsReady、Refresh)
        int frame = UnityEngine.Time.frameCount;
        if (!InBackground && frame != _assignFrame)
        {
            _assignFrame = frame;
            SectorCache.Clear();
            SectorSignatures.Clear();
            PrefetchedLand.Clear();
        }
        try
        {
            if (!InBackground) PrefetchSectors(kingdom, upcoming, maxBatch);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][军团] 战线段多核算失败: {exception}");
        }
        // 一国分派出错只跳过这一国：以前异常直接抛出 MonthTick，后面的交战结算整月不跑——
        // 没有交战提示、战线不结算，军团照旧推着上月的目标，国界来回翻(玩家日志 2026-10-17 连续三百多次)
        try
        {
            // 收兵回家的伯爵军不再派活(见 CorpsSystem.Banners)
            if (list.Exists(corps => corps.task == CorpsSystem.Homeward)) list = list.Where(corps => corps.task != CorpsSystem.Homeward).ToList();
            // 近处的会战先去(见 FrontSystem.Engagements)；在会战里的、附编的不另分派
            JoinEngagements(kingdom, list);
            Assign(kingdom, list.Any(corps => CorpsAttachment.Attached(corps) || InEngagement(corps))
                    ? list.Where(corps => !CorpsAttachment.Attached(corps) && !InEngagement(corps)).ToList() : list,
                MonthPressure, MonthLandingSectors);
            using (FrameProfiler.Measure("分派·被围驻守")) EncirclementSystem.Hold(kingdom, list);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][军团] {kingdom.GetKingdomName()} 分派失败: {exception}");
        }
    }

    public static void EndMonth()
    {
        while (!EndMonthStep())
        {
        }
    }

    // 月末结算分帧：以前全图的仗挤在一帧里结，仗一多那一帧就卡(日志 12-18 单帧 83 毫秒)。先排好队，一步结一座城，全结完返回 true。
    // 这一轮拖过了月头的，仗已经在 BattleTick 里先打了；正打到一半的接着结完，刚打过的这一轮不再打(见 WarMonths.InRound)
    private static readonly Queue<(long city, List<(Kingdom kingdom, CorpsData corps)> group)> Resolving = new();
    // 正在结一个月的仗；这一轮月结正在收尾
    private static bool _resolving, _ending;
    internal static int PendingBattles => Resolving.Count;

    public static bool EndMonthStep()
    {
        if (!_ending)
        {
            CorpsAttachment.Follow();
            DropSectors();
            SwapFronts();
            _ending = true;
            if (!_resolving && WarMonths.InRound(_battleAt, _monthNow, World.world.getCurWorldTime(), out double at))
                using (FrameProfiler.Measure("战线·交战结算")) BeginBattles(at);
            return false;
        }
        if (_resolving)
        {
            if (Resolving.Count > 0)
                using (FrameProfiler.Measure("战线·交战结算")) ResolveNext();
            else CloseBattles();
            return false;
        }
        _ending = false;
        // 孤块归位：战线后方断了后路的占领区、被围住的残片各归其主，国界保持一条线(见 FrontLineCleanup)
        using (FrameProfiler.Measure("战线·孤块归位")) FrontLineCleanup.Monthly();
        MonthPressure.Clear();
        return true;
    }

    private static void ResetResolve()
    {
        _resolving = _ending = false;
        Resolving.Clear();
        EngagedNow.Clear();
    }

    // 过期的交战：一个多月没再打、时间倒退(读了更早的存档)、城已不在了、两边不打了
    private static void PruneBattles(double now)
    {
        foreach (long id in Battles.Where(pair => now < pair.Value.time || WarMonthsSince(pair.Value.time) > 1 ||
                                                  World.world.cities.get(pair.Key) is not City city || city.isRekt() ||
                                                  !StillFighting(pair.Value))
                     .Select(pair => pair.Key).ToList())
            Battles.Remove(id);
    }

    // 两边还在打这一仗：攻守两国仍交战；收复战(记的是收复的一方与城主，见 ResolveCity)看城里还有没有它的敌人占着的地
    internal static bool StillFighting(BattleView battle)
    {
        if (battle == null || World.world == null) return false;
        Kingdom attacker = World.world.kingdoms.get(battle.attacker_id), defender = World.world.kingdoms.get(battle.defender_id);
        if (Hostile(attacker, defender)) return true;
        return Friendly(attacker, defender) && World.world.cities.get(battle.city_id) is City city && city.data != null && !city.isRekt() &&
               city.kingdom == defender && HeldByEnemy(city, attacker);
    }

    private static bool HeldByEnemy(City city, Kingdom side)
    {
        if (city.zones == null || !city.HasOccupiedZones()) return false;
        foreach (TileZone zone in city.zones)
            if (zone != null && Hostile(side, city.GetTileZoneOccupier(zone))) return true;
        return false;
    }

    // 议和、亡国、并进同一个帝国的当时就撤下那几处交战(地图上的交战牌子、军事页、手机舆图都读这份)，海战一样。
    // 以前只在月末清掉一个多月没再打的，停战以后牌子还在地图上挂一两个月(群友 2026-12-20 "战争结束后战役框仍然在地图上")。
    // 每帧问一回(见 SmoothTick)，半秒(真实时间)才真查一遍：暂停时在议和台上议和的也撤得掉
    private static float _endedCheckAt = float.NegativeInfinity;

    private static void DropEndedBattles()
    {
        if (Battles.Count == 0 && NavySystem.Battles.Count == 0 || World.world == null) return;
        float time = Time.unscaledTime;
        if (time >= _endedCheckAt && time - _endedCheckAt < EndedCheckSeconds) return;
        _endedCheckAt = time;
        List<long> ended = null;
        foreach (KeyValuePair<long, BattleView> pair in Battles)
            if (!StillFighting(pair.Value)) (ended ??= new List<long>()).Add(pair.Key);
        if (ended != null) foreach (long id in ended) Battles.Remove(id);
        List<int> endedAtSea = null;
        foreach (KeyValuePair<int, NavySystem.BattleView> pair in NavySystem.Battles)
            if (!Hostile(World.world.kingdoms.get(pair.Value.attacker_id), World.world.kingdoms.get(pair.Value.defender_id)))
                (endedAtSea ??= new List<int>()).Add(pair.Key);
        if (endedAtSea != null) foreach (int id in endedAtSea) NavySystem.Battles.Remove(id);
    }

    private const float EndedCheckSeconds = 0.5f;

    private static void Assign(Kingdom kingdom, List<CorpsData> list,
        Dictionary<long, List<(Kingdom attacker, float strength)>> pressure, Dictionary<long, bool> landingSectors)
    {
        bool war = _atWar.Contains(kingdom);
        // 分段计时(诊断：战线·分派里派活本身占一半，看是哪一段)
        long mark = global::System.Diagnostics.Stopwatch.GetTimestamp();
        void Lap(string label)
        {
            long now = global::System.Diagnostics.Stopwatch.GetTimestamp();
            FrameProfiler.Record(label, now - mark);
            mark = now;
        }
        SectorDefense.Clear();
        // 起义军没有进攻门槛：组织度再低也上阵，不退下去休整(见 CorpsSystem.Insurgent)
        bool insurgent = CorpsSystem.Insurgent(kingdom);
        foreach (CorpsData corps in list)
        {
            // 被围的军退不出去(见 EncirclementSystem)
            if (corps.org <= RetreatOrg && corps.task != "retreat" && !insurgent && corps.pocket_months <= 0) Retreat(kingdom, corps);
        }
        // 平叛的大军还在集结：开往集结地，这个月不参加分派(见 SuppressionSystem)
        list = ExpeditionSystem.Rally(SuppressionSystem.Rally(list));
        // 就近动员(见 WarScopeSystem)：驻地在动员范围里的军、已经在打的军、义军才上前线；
        // 出征(决议或奉诏)与举国总动员时全军可以开往任何战线；其余留守驻地
        bool unbounded = WarScopeSystem.Unbounded(kingdom);
        // 地方军听地方的：举国总动员、出征也不抽调到动员范围以外(见 FormationSystem)
        // 奉着手令的军(见 CorpsDirectOrders)是君主点名调的，不看动员范围
        bool Eligible(CorpsData corps) => unbounded && !FormationSystem.LocalCommand(corps) || corps.militia ||
                                          corps.task is "attack" or "defend" || WarScopeSystem.InScope(CorpsSystem.Home(corps)) ||
                                          CorpsDirectOrders.Has(corps) || SuppressionSystem.Called(corps) ||
                                          ExpeditionSystem.Called(corps) || ExpeditionSystem.AtFront(kingdom, corps);
        var ready = list.Where(corps => (insurgent || corps.task != "retreat" && corps.org >= ReadyOrg) && corps.strength >= 1f &&
                                        corps.pocket_months <= 0 && Eligible(corps)).ToList();
        // 边镇：草原还吃紧的不抽去别处，统领跋扈的抽不动；镇城、邻城受攻照常上阵(见 BorderPostSystem.Stays)
        if (war)
        {
            ready.RemoveAll(corps => BorderPostSystem.Stays(kingdom, corps, city => pressure.ContainsKey(city.id)));
            BorderPostSystem.HoldBack(kingdom, ready, city => pressure.ContainsKey(city.id));
        }
        // AI 执政的方略里有要提防的国：留几成兵不投进来(见 AiRulerBook.HoldBack)
        if (war && AiRulerBook.Seats.Count > 0)
        {
            HashSet<CorpsData> watch = AiRulerBook.HoldBack(kingdom, ready, corps => corps.strength, corps => corps.task is "attack" or "defend" || CorpsDirectOrders.Has(corps));
            if (watch.Count > 0) ready.RemoveAll(watch.Contains);
        }
        if (!war)
        {
            NoteLandingWays(kingdom, null);
            // 战备：动员范围里的军开往朝向目标国的边境(离自己最近的一段，见 WarReadinessSystem)；太平：回驻地
            IReadOnlyList<TileZone> border = CityPopulationSystem.IsMobilizing(kingdom)
                ? CityPopulationSystem.FrontZones(kingdom) : Array.Empty<TileZone>();
            var borderLoad = new Dictionary<int, int>();
            Dictionary<long, int> stations = Stations(kingdom, list);
            foreach (CorpsData corps in list)
            {
                corps.sector_city_id = -1L;
                if (corps.task == "retreat") { corps.target_zone_id = HomeZone(corps); continue; }
                // 手令：太平时开到指的那座城驻着(见 CorpsDirectOrders)
                if (CorpsDirectOrders.Target(kingdom, corps) is City post && !Hostile(kingdom, post.kingdom) && post.getTile()?.zone is TileZone postZone)
                {
                    corps.task = "reserve";
                    corps.target_zone_id = postZone.id;
                    continue;
                }
                bool marching = border.Count > 0 && WarScopeSystem.InScope(CorpsSystem.Home(corps));
                corps.task = marching ? "march" : "reserve";
                TileZone at = CorpsSystem.Zone(corps);
                // 在离自己最近的几块边境地块里散开站，不挤在同一块
                corps.target_zone_id = marching
                    ? Spread(corps, border.OrderBy(zone => CorpsSystem.ZoneDistance(zone, at)).Take(SpreadNearest).ToList(), borderLoad)?.id ?? HomeZone(corps)
                    : StationZone(corps, stations);
            }
            Lap("分派·太平");
            return;
        }
        // 各城受到的攻势：这一回分派里各处要问好几遍(挑受攻的城、排先后、分守军、以攻代守)，敌友与上月攻势分派中途不变，每城算一次
        var threatOf = new Dictionary<long, float>();
        float Threat(City city)
        {
            if (threatOf.TryGetValue(city.id, out float known)) return known;
            float value = pressure.TryGetValue(city.id, out var entries)
                ? entries.Where(entry => Hostile(kingdom, entry.attacker)).Sum(entry => entry.strength) : 0f;
            threatOf[city.id] = value;
            return value;
        }
        // 战线段先算，眼下没有能上阵的军也算：跨海要先记下登陆点，舰队才会多造运输船、出海打通航线(见 NavySystem.Build/Assign)。
        // 以前没有能上阵的军就直接返回，登陆点一直没记下，隔海的仗永远开不了头。还在集结的叛乱：先不反攻叛军占的城(见 MusterSystem)
        List<Sector> sectors;
        using (FrameProfiler.Measure("战线·分派·战线段"))
            sectors = Refresh(kingdom, CachedSectors(kingdom)).Where(sector => !MusterSystem.Mustering(kingdom, sector.City.kingdom)).ToList();
        foreach (Sector sector in sectors)
            if (sector.City?.kingdom != null) NoteFront(kingdom, sector.City.kingdom);
        NoteLandingWays(kingdom, sectors);
        // 跨海登陆的军(还没上岸的)兵力合计不超过运输船运力
        float shipping = sectors.Any(sector => sector.Landing) ? NavySystem.TransportCapacity(kingdom) : 0f;
        if (sectors.Any(sector => sector.Landing)) SeaLandingDiagnostics.Deployable(kingdom, ready, shipping);
        if (ready.Count == 0)
        {
            NoteLandingIdle(kingdom, sectors, "没有可上阵的军(在动员范围外或溃退休整)");
            // 没有能上阵的军(远处留守、都在溃退休整)：有城受攻就算吃紧(下月扩大动员)
            foreach (City city in kingdom.cities ?? new List<City>())
            {
                if (city?.data == null || city.isRekt() || Threat(city) <= 0f) continue;
                WarScopeSystem.ReportShortfall(kingdom);
                Unmet[city.data.id] = (Threat(city) * DefendShare, _monthNow);
            }
            foreach (CorpsData corps in list)
            {
                if (corps.task == "retreat") continue;
                corps.task = "reserve";
                corps.sector_city_id = -1L;
                corps.target_zone_id = HomeZone(corps);
            }
            return;
        }
        // 真要渡海的才按登陆结算(攻方打折、标"登陆")：与都城同一片陆地、陆路走得通的远征也走登陆战线挑城(没接壤的敌国)，
        // 以前一并算登陆，同一块大陆上的远征也挂"登陆"、吃登陆折扣(用户 2026-10-27 截图莱昂帝国遍地"登陆 100%")
        foreach (Sector sector in sectors.Where(sector => sector.Landing && !sector.Overland)) landingSectors[sector.City.id] = true;
        var assigned = new HashSet<CorpsData>();
        // 手令在先(见 CorpsDirectOrders)：点名去守本国某城的当场定下；点名去打敌城的记下那一段，到 ② 里照登船、运力的规矩走
        var orderedAttack = new Dictionary<CorpsData, Sector>();
        var orderedLoad = new Dictionary<long, Dictionary<int, int>>();
        if (CorpsDirectOrders.Count(kingdom) > 0)
            foreach (CorpsData corps in ready)
            {
                City goal = CorpsDirectOrders.Target(kingdom, corps);
                if (goal == null) continue;
                // 不是敌城就是自家的城(本国的、同一帝国里的)：去驻守
                if (!Hostile(kingdom, goal.kingdom))
                {
                    TileZone anchor = DefenseZone(kingdom, goal);
                    if (!Walkable(kingdom, corps, anchor)) continue;
                    if (corps.task != "defend" || corps.sector_city_id != goal.id) corps.entrench = 0f;
                    corps.task = "defend";
                    corps.sector_city_id = goal.id;
                    List<TileZone> line = DefenseLine(kingdom, goal);
                    if (!orderedLoad.TryGetValue(goal.id, out Dictionary<int, int> load)) orderedLoad[goal.id] = load = new Dictionary<int, int>();
                    corps.target_zone_id = (line.Count > 0 ? Spread(corps, line, load)?.id : anchor?.id) ?? HomeZone(corps);
                    assigned.Add(corps);
                    continue;
                }
                if (sectors.Count == 0) continue;
                TileZone far = goal.getTile()?.zone;
                Sector sector = sectors.FirstOrDefault(found => found.City == goal) ?? sectors.OrderBy(found =>
                    far == null || found.City.getTile()?.zone == null ? 0f : CorpsSystem.ZoneDistance(found.City.getTile().zone, far)).First();
                orderedAttack[corps] = sector;
            }
        Lap("分派·战线段与手令");
        // ① 守城：本国受攻的城按攻势分兵(就近)
        var threatened = (kingdom.cities ?? new List<City>())
            .Where(city => city?.data != null && !city.isRekt() && Threat(city) > 0f)
            .OrderByDescending(Threat).ToList();
        // 叛乱初起、还在集结：只有附近的军赶得来(见 MusterSystem)
        bool Surprised(City city) => pressure.TryGetValue(city.id, out var entries) &&
                                     entries.Where(entry => Hostile(kingdom, entry.attacker))
                                         .All(entry => MusterSystem.Mustering(kingdom, entry.attacker));
        // 军令：集中固守的城排第一，至少拿六成能上阵的兵力(攻势更大就按攻势)
        float available = ready.Sum(corps => corps.strength);
        City hold = CorpsCommandSystem.HoldCity(kingdom);
        if (hold != null)
        {
            threatened.Remove(hold);
            threatened.Insert(0, hold);
        }
        float holdNeed = hold == null ? 0f : Mathf.Min(available, Mathf.Max(Threat(hold) * DefendShare, CorpsCommandSystem.HoldShare * available));
        // 守城只留够用的(用户 2026-11-16 "为什么士兵都忙着防守大量的士兵都没有进攻欲望"：试跑里千人的军守着一两百人的攻势，
        // 四成多的兵耗在守城上)：
        //   · 小股来犯、城还一块地没丢、百姓自己挡得住(团练是来敌的一倍半以上)：不专门分军去守；
        //   · 守军照来敌的八成留(守方另有城防加成与堑壕)，缺口比下一支军的四分之一还小就不再添一支；
        //   · 以攻代守：轮到的这支军一支就是来敌的两倍以上，不让它蹲在城里，记作这座城的反击军(顶守军的名额)，到 ② 里先收复
        //     这座城被占的地、没有被占的就打来敌最近的一段，把敌军打回去；够不着任何一段才回来守城。军令固守的城、叛乱初起仓促应战的不这么办
        Kingdom Raider(City city) => pressure.TryGetValue(city.id, out var entries)
            ? entries.Where(entry => Hostile(kingdom, entry.attacker)).OrderByDescending(entry => entry.strength)
                .Select(entry => entry.attacker).FirstOrDefault()
            : null;
        bool MilitiaHolds(City city) => city != hold && city.GetOrCreate().OccupiedStatus?.Any(pair => pair.Value?.Count > 0) != true &&
                                        Raider(city) is Kingdom raider && Militia(city, raider) >= Threat(city) * MilitiaCover;
        threatened.RemoveAll(MilitiaHolds);
        // 劫掠之师：自家一块地没丢就不掉头守城(对方几十人来犯，兵临城下的几百骑就整军撤回去，一直守到期满)
        if (NomadRaidSystem.OnlyRaiding(kingdom))
            threatened.RemoveAll(city => city != hold && city.GetOrCreate().OccupiedStatus?.Any(pair => pair.Value?.Count > 0) != true);
        var counterOf = new Dictionary<CorpsData, City>();
        void Garrison(CorpsData corps, City city, TileZone anchor, List<TileZone> line, Dictionary<int, int> load)
        {
            if (corps.task != "defend" || corps.sector_city_id != city.id) corps.entrench = 0f;
            corps.task = "defend";
            corps.sector_city_id = city.id;
            // 铺满防线：本城贴着敌占区的地块每块先放一支，放满了再叠
            corps.target_zone_id = (line.Count > 0 ? Spread(corps, line, load)?.id : anchor?.id) ?? HomeZone(corps);
            assigned.Add(corps);
            PostedAt[corps.id] = _monthNow;
        }
        // 守军不够分：按各城攻势比例分，不让攻势最大的一座城把军全拿走
        float totalThreat = threatened.Where(city => city != hold).Sum(Threat) * DefendShare, rest = Mathf.Max(0f, available - holdNeed);
        float shareOfNeed = totalThreat > rest && totalThreat > 0f ? rest / totalThreat : 1f;
        // 各城要的守军合计、分到的合计：分到的不到八成算守城吃紧，不另开登陆(见 FrontSystem.Landing)
        float needTotal = 0f, haveTotal = 0f;
        // 有仗只有野战军打得了：守城先用守备军
        bool fieldOnly = FieldOnly(ready, sectors);
        foreach (City city in threatened)
        {
            float need = city == hold ? holdNeed : Threat(city) * DefendShare * shareOfNeed, have = EngagedDefenders(kingdom, city);
            TileZone anchor = DefenseZone(kingdom, city);
            List<TileZone> line = DefenseLine(kingdom, city);
            var lineLoad = new Dictionary<int, int>();
            bool surprised = Surprised(city), closeEnough = false;
            bool mayCounter = city != hold && !surprised && sectors.Count > 0;
            // 刚派出去进攻的不拉回来(都城、奉命固守的城除外，见 Committed)
            bool vital = city == hold || city.isCapitalCity();
            foreach (CorpsData corps in ready.Where(corps => !assigned.Contains(corps) && !orderedAttack.ContainsKey(corps) &&
                                                             !counterOf.ContainsKey(corps) && Walkable(kingdom, corps, anchor) &&
                                                             (vital || !Committed(corps) && !ExpeditionSystem.Bars(kingdom, corps, city)) && !SuppressionSystem.BarsDefense(corps, city, anchor) &&
                                                             (!surprised || corps.task == "defend" && corps.sector_city_id == city.id ||
                                                              CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), anchor) <= MusterSystem.LocalZones))
                         .OrderBy(corps => FieldPenalty(corps, fieldOnly) + (corps.task == "defend" && corps.sector_city_id == city.id ? -1f
                             : CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), anchor) + CommittedPenalty(corps))).ToList())
            {
                if (have >= need) break;
                if (have > 0f && need - have < corps.strength * SmallGap)
                {
                    closeEnough = true;
                    break;
                }
                if (mayCounter && !Lingers(kingdom, corps) && !PalaceArmySystem.Refuses(corps) && corps.strength >= Threat(city) * CounterOvermatch)
                {
                    counterOf[corps] = city;
                    have += corps.strength;
                    continue;
                }
                Garrison(corps, city, anchor, line, lineLoad);
                have += corps.strength;
            }
            // 分不出足够的守军：打不过了，下个月扩大动员
            if (have < need && !closeEnough) WarScopeSystem.ReportShortfall(kingdom);
            // 按比例分下来的数不算补满：缺口照来敌的八成算，等奉诏的后方来补
            float gap = Threat(city) * DefendShare - have;
            if (gap >= 1f && !closeEnough) Unmet[city.data.id] = (gap, _monthNow);
            else Unmet.Remove(city.data.id);
            needTotal += need;
            haveTotal += Mathf.Min(have, need);
        }
        // 奉诏出征的先去补同帝国各州守不满的城(见 WarScopeSystem.CallRear)：自家受攻的城上面已经分过
        foreach (City city in AidCities(kingdom))
        {
            TileZone anchor = DefenseZone(kingdom, city);
            if (anchor == null) continue;
            List<TileZone> line = DefenseLine(kingdom, city);
            var lineLoad = new Dictionary<int, int>();
            AidGiven.TryGetValue(city.data.id, out float given);
            float gap = Unmet[city.data.id].men;
            foreach (CorpsData corps in ready.Where(corps => !assigned.Contains(corps) && !orderedAttack.ContainsKey(corps) &&
                                                             !counterOf.ContainsKey(corps) && !corps.militia && !corps.embarked &&
                                                             !FormationSystem.LocalCommand(corps) && FormationSystem.WithinReach(corps, city) &&
                                                             !PalaceArmySystem.Refuses(corps) && CorpsSystem.SameLand(CorpsSystem.Zone(corps), anchor) &&
                                                             !SuppressionSystem.BarsDefense(corps, city, anchor) && !ExpeditionSystem.Bars(kingdom, corps, city) &&
                                                             Walkable(kingdom, corps, anchor))
                         .OrderBy(corps => corps.task == "defend" && corps.sector_city_id == city.data.id ? -1f
                             : CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), anchor)).ToList())
            {
                if (given >= gap || given > 0f && gap - given < corps.strength * SmallGap) break;
                Garrison(corps, city, anchor, line, lineLoad);
                given += corps.strength;
            }
            AidGiven[city.data.id] = given;
        }
        // 京畿留守：都城临外海、交战的敌国水师够得着都城外的海面，都城留一支军驻守(能上阵的军不止一支时)。
        // 以前全线推进有多少兵派多少，1937 剧本日本中央两千多兵全在大陆，东京守军 0 人，敌军百来人登陆就破了京师
        City seat = kingdom.capital;
        if (seat?.data != null && !seat.isRekt() && ready.Count >= 2 && NavySystem.IsPort(seat) &&
            !assigned.Any(corps => corps.task == "defend" && corps.sector_city_id == seat.id) && SeaThreat(kingdom, seat))
        {
            TileZone anchor = DefenseZone(kingdom, seat);
            CorpsData guard = ready.Where(corps => !assigned.Contains(corps) && !orderedAttack.ContainsKey(corps) && !counterOf.ContainsKey(corps) &&
                                                    Walkable(kingdom, corps, anchor))
                .OrderBy(corps => FieldPenalty(corps, fieldOnly) + CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), anchor)).FirstOrDefault();
            if (guard != null) Garrison(guard, seat, anchor, DefenseLine(kingdom, seat), new Dictionary<int, int>());
        }
        // 反击军往哪打：先收复它护着的那座城被占的地；没有被占的，打来敌(攻这座城的各国)离这座城最近的一段，太远的不去
        Sector CounterSector(City guarded, Func<Sector, bool> reachable)
        {
            Sector retake = sectors.FirstOrDefault(sector => sector.City == guarded && !sector.Landing);
            if (retake != null && reachable(retake)) return retake;
            TileZone at = guarded.getTile()?.zone;
            if (at == null || !pressure.TryGetValue(guarded.id, out var entries)) return null;
            Sector best = null;
            float nearest = CounterReach;
            foreach (Sector sector in sectors)
            {
                Kingdom owner = sector.City?.kingdom;
                if (sector.Landing || owner == null || sector.Targets.Count == 0 || !Hostile(kingdom, owner) ||
                    !entries.Any(entry => entry.attacker == owner)) continue;
                float distance = sector.Targets.Min(zone => CorpsSystem.ZoneDistance(zone, at));
                if (distance > nearest || !reachable(sector)) continue;
                nearest = distance;
                best = sector;
            }
            return best;
        }
        Lap("分派·守城");
        // ② 进攻：先铺满各段再加兵(全线推进，见 MaxOffensives)；跨海登陆的军(还没上岸的)兵力合计不超过运输船运力，整军装不下就分出先遣军
        // 军令：集中攻打——出征的军都投那座城所在的一段；城在敌境深处、还不是战线的，投离它最近的一段
        City strike = CorpsCommandSystem.AttackCity(kingdom);
        Sector focus = null;
        if (strike != null && sectors.Count > 0)
        {
            TileZone goal = strike.getTile()?.zone;
            focus = sectors.FirstOrDefault(sector => sector.City == strike) ?? sectors.OrderBy(sector =>
                goal == null || sector.City.getTile()?.zone == null ? 0f : CorpsSystem.ZoneDistance(sector.City.getTile().zone, goal)).First();
        }
        FocusSectors[kingdom.id] = focus?.City?.data?.id ?? -1L;
        var attackOn = new Dictionary<Sector, float>();
        // 已在会战里打着的兵力先算上
        if (Engagements.Count > 0)
            foreach (Sector sector in sectors)
                if (EngagedStrength(kingdom, sector.City, true) is > 0f and float engaged) attackOn[sector] = engaged;
        var attackLoad = new Dictionary<int, int>();
        // 渡海登陆先抽兵(守城不吃紧、有航线与运力时，见 FrontSystem.Landing)，余下的再按胜算挑陆上攻势
        // 守备军不渡海(见 FormationSystem.MayEmbark)
        CommitLandings(kingdom, sectors,
            ready.Where(corps => FormationSystem.MayEmbark(corps) && !orderedAttack.ContainsKey(corps) && !counterOf.ContainsKey(corps)).ToList(),
            assigned, attackOn, attackLoad, focus,
            needTotal > 0f && haveTotal < needTotal * DefenseShortfall, ref shipping);
        // 附近的军全去也打不过的城不去(见 FrontSystem.Prudence)
        HashSet<Sector> hopeless = Hopeless(kingdom, sectors, ready.Where(corps => !assigned.Contains(corps) && !PalaceArmySystem.Refuses(corps)), attackOn);
        // 不奉诏的禁军只守城、不出征(见 PalaceArmySystem)
        // 野战军先走，守备军最后，且只打驻地附近的(见 FormationSystem)；受攻的城上面已经分过守军，守城不受这道限制
        foreach (CorpsData whole in ready.Where(corps => !assigned.Contains(corps) && !PalaceArmySystem.Refuses(corps) &&
                                                         (orderedAttack.ContainsKey(corps) || counterOf.ContainsKey(corps) || !Lingers(kingdom, corps)))
                     .OrderBy(FormationSystem.AttackRank).ThenByDescending(corps => corps.strength))
        {
            if (sectors.Count == 0) break;
            CorpsData corps = whole;
            Sector keep = corps.task == "attack" ? sectors.FirstOrDefault(sector => sector.City.id == corps.sector_city_id) : null;
            // 船不够、也分不出先遣军的登陆战线不去(已在船上的照旧开过去；本土没有能上船的港口的也不去)；登陆战线按装得上船的兵力估胜算
            // 走陆路去的(陆上战线、已在那片陆地上的登陆战线)隔着本方过不去、绕不过去的无人区的不去(见 Walkable)
            bool Boardable(Sector sector)
            {
                if (!FormationSystem.WithinReach(corps, sector.City) || SuppressionSystem.Bars(kingdom, corps, sector.City.kingdom)) return false;
                // 没指望的不去；奉手令、军令的，以攻代守的照去
                if (hopeless.Contains(sector) && sector != focus && !orderedAttack.ContainsKey(whole) && !counterOf.ContainsKey(whole)) return false;
                // 太远、没点到名的不去；远处的军不往已经够数的城上加(见 ExpeditionSystem)。奉手令的不管
                if (!orderedAttack.ContainsKey(whole) && (ExpeditionSystem.Bars(kingdom, corps, sector.City) ||
                    ExpeditionSystem.Surplus(kingdom, corps, sector.City, DefenseOf(kingdom, sector)))) return false;
                // 隔着海、刚试过渡不过去的：战线在海外属地那头挨着的也一样
                if (!corps.embarked && !orderedAttack.ContainsKey(whole) && CorpsSystem.NoPassage(kingdom, sector.City) &&
                    !CorpsSystem.SameLand(CorpsSystem.Zone(corps), sector.City.getTile()?.zone)) return false;
                if (!sector.Landing || Ashore(corps, sector))
                    return Walkable(kingdom, corps, sector.Targets.Count > 0 ? sector.Targets[0] : sector.City.getTile()?.zone);
                return corps.embarked || FormationSystem.MayEmbark(corps) && Shippable(corps, shipping) > 0f && EmbarkPoint(kingdom, corps) != null;
            }
            if (keep != null && (!Boardable(keep) || focus != null && keep != focus || SuppressionSystem.Crowded(corps, keep.City))) keep = null;
            // 奉手令去打某城的：那一段去得了就去那一段
            orderedAttack.TryGetValue(whole, out Sector ordered);
            if (ordered != null && !Boardable(ordered)) ordered = null;
            // 以攻代守的军(见 ①)：它护着的那座城要紧，排在上月的攻势与军令集中攻打前头；没有打得着的一段就不出征，回头守城(见循环后)
            Sector counter = null;
            if (ordered == null && counterOf.TryGetValue(whole, out City guarded))
            {
                counter = CounterSector(guarded, Boardable);
                if (counter == null) continue;
            }
            Sector choice = ordered ?? counter ?? keep ?? (focus != null && Boardable(focus) ? focus : null) ?? sectors
                // 三路攻势只算陆上的，登陆战线(每月至多两路)不占名额
                .Where(sector => (attackOn.ContainsKey(sector) || sector.Landing || LandOffensives(attackOn) < MaxOffensives) &&
                                 Boardable(sector))
                .OrderByDescending(sector => Score(kingdom, corps, sector, attackOn,
                    Ashore(corps, sector) ? corps.strength : Mathf.Max(Shippable(corps, shipping), corps.embarked ? corps.strength : 0f)))
                .FirstOrDefault();
            if (choice == null) continue;
            if (!Ashore(corps, choice))
            {
                if (corps.strength > shipping && !corps.embarked)
                {
                    // 整军装不下：按剩下的运力分出一支先遣军渡海，本军留守(见 CorpsSystem.Detach)。以前整军装不下就不派——
                    // 战时一军一两万到几万人，蒸汽时代以前一两个港口的运力只有几千，大军永远过不了海
                    if (Shippable(corps, shipping) <= 0f) continue;
                    CorpsData vanguard = CorpsSystem.Detach(kingdom, corps, shipping);
                    if (vanguard == null) continue;
                    SeaLandingDiagnostics.Vanguard(kingdom);
                    corps = vanguard;
                }
                shipping -= corps.strength;
            }
            attackOn.TryGetValue(choice, out float strength);
            attackOn[choice] = strength + corps.strength;
            ForgetBeach(corps, choice.City);
            if (corps.task != "attack" || corps.sector_city_id != choice.City.id) AttackSince[corps.id] = _monthNow;
            corps.task = "attack";
            corps.sector_city_id = choice.City.id;
            // 在这一段的目标地块之间平均分(不挤在离自己最近的同一块)
            // 这一段没有可推进的地块、军团又不在任何地块上时 Spread 返回空(玩家日志 2026-10-17 军团月度结算空引用)：回驻地
            TileZone target = Spread(corps, choice.Targets, attackLoad);
            corps.target_zone_id = target?.id ?? HomeZone(corps);
            corps.entrench = 0f;
            assigned.Add(corps);
            PostedAt[corps.id] = _monthNow;
        }
        // 以攻代守没打成的(没有够得着的一段、不奉诏、船不够)：回它护着的那座城守着
        foreach (KeyValuePair<CorpsData, City> pair in counterOf)
            if (!assigned.Contains(pair.Key))
                Garrison(pair.Key, pair.Value, DefenseZone(kingdom, pair.Value), DefenseLine(kingdom, pair.Value), new Dictionary<int, int>());
        Lap("分派·进攻");
        // ③ 其余：预备，分驻本国各城(见 Stations)
        IReadOnlyList<TileZone> musterBorder = WarMuster.Mustering(kingdom) || WarMuster.Following(kingdom) ? CityPopulationSystem.FrontZones(kingdom) : Array.Empty<TileZone>();
        var musterLoad = new Dictionary<int, int>();
        Dictionary<long, int> reserveStations = Stations(kingdom, list.Where(corps => !assigned.Contains(corps)).ToList());
        foreach (CorpsData corps in list.Where(corps => !assigned.Contains(corps) && corps.task != "retreat"))
        {
            if (Lingers(kingdom, corps)) continue;
            // 刚打完、眼下没处可攻的：就地待命几个月，不急着回驻地又赶回来
            if (Waits(kingdom, corps)) continue;
            // 远征军在路上、眼下没分到仗：接着往前线走
            if (ExpeditionSystem.Goal(corps) is TileZone onward)
            {
                corps.task = "march";
                corps.sector_city_id = -1L;
                corps.target_zone_id = onward.id;
                continue;
            }
            // 正在打仗、又冲着另一家集结(见 WarMuster)：闲着的军开往那边的边境
            if (musterBorder.Count > 0 && WarScopeSystem.InScope(CorpsSystem.Home(corps)) && !FormationSystem.LocalCommand(corps))
            {
                corps.task = "march";
                corps.sector_city_id = -1L;
                TileZone here = CorpsSystem.Zone(corps);
                corps.target_zone_id = Spread(corps, musterBorder.OrderBy(zone => CorpsSystem.ZoneDistance(zone, here)).Take(SpreadNearest).ToList(), musterLoad)?.id ?? HomeZone(corps);
                continue;
            }
            corps.task = "reserve";
            corps.sector_city_id = -1L;
            corps.target_zone_id = StationZone(corps, reserveStations);
        }
        Lap("分派·预备");
    }

    // 奉诏出征的成员该去补的城：同一帝国别的成员守不满、还没人补够的，离本国都城近的先
    private static List<City> AidCities(Kingdom kingdom)
    {
        var result = new List<City>();
        if (Unmet.Count == 0 || !WarScopeSystem.Dispatched(kingdom) && !ExpeditionSystem.Summons(kingdom)) return result;
        Kingdom realm = Realm(kingdom);
        foreach (KeyValuePair<long, (float men, double at)> pair in Unmet)
        {
            City city = World.world.cities.get(pair.Key);
            if (city?.data == null || city.isRekt() || city.kingdom?.data == null || city.kingdom == kingdom || Realm(city.kingdom) != realm ||
                !Friendly(kingdom, city.kingdom) || city.getTile()?.zone == null) continue;
            AidGiven.TryGetValue(pair.Key, out float given);
            if (given < pair.Value.men) result.Add(city);
        }
        TileZone seat = kingdom.capital?.getTile()?.zone;
        return seat == null ? result : result.OrderBy(city => CorpsSystem.ZoneDistance(city.getTile().zone, seat)).ToList();
    }

    // 交战的敌国里有谁的水师(连同宗主中央)有战舰、出得了海到这座城外的海面(见 SeaLanding.Reachable)
    private static bool SeaThreat(Kingdom kingdom, City city)
    {
        List<SeaRegionSystem.Region> waters = SeaRegionSystem.RegionsAround(city);
        if (waters.Count == 0) return false;
        foreach (War war in kingdom.getWars())
        {
            if (war?.data == null || war.hasEnded()) continue;
            foreach (Kingdom enemy in war.isAttacker(kingdom) ? war.getDefenders() : war.getAttackers())
            {
                if (enemy?.data == null || enemy.isRekt() || NavySystem.Warships(enemy) <= 0) continue;
                Dictionary<int, int> reach = SeaLanding.Reachable(enemy);
                if (waters.Any(region => reach.ContainsKey(region.Id))) return true;
            }
        }
        return false;
    }

    // 这支军从所在地块走陆路绕得过、或沿路穿得过本方过不去的无人区到得了 goal(见 WildernessPassage.Reachable；隔海的不归这里管)
    internal static bool Walkable(Kingdom kingdom, CorpsData corps, TileZone goal) =>
        corps.embarked || WildernessPassage.Reachable(CorpsSystem.Zone(corps), goal, kingdom);

    // 一国这次分派里各段的守势(上月守军 + 团练)：每支军挑段都要比一遍各段，团练要扫城里各地块的归属，算一次就够
    // (分派中途不改城的归属与人口)；每次分派开头清空
    private static readonly Dictionary<Sector, float> SectorDefense = new();

    // strength：这支军能投到这一段的兵力(跨海时按装得上船的算，见 Shippable)
    private static float Score(Kingdom kingdom, CorpsData corps, Sector sector, Dictionary<Sector, float> attackOn, float strength)
    {
        attackOn.TryGetValue(sector, out float committed);
        if (!SectorDefense.TryGetValue(sector, out float defense))
        {
            DefenseByCity.TryGetValue(sector.City.id, out float garrison);
            defense = garrison * DefenderBonus + Militia(sector.City, kingdom);
            SectorDefense[sector] = defense;
        }
        float distance = sector.Targets.Count == 0 ? 50f
            : sector.Targets.Min(zone => CorpsSystem.ZoneDistance(zone, CorpsSystem.Zone(corps)));
        float odds = (committed + strength) / (defense + 1f);
        float capital = sector.City.isCapitalCity() ? 0.3f : 0f;
        // 先铺满各段再加兵：还没人攻的段加分(以前是已有人攻的段加分，兵全堆在一两处，打出深入的突出部)
        float spread = committed > 0f ? 0f : 0.4f;
        float recapture = Friendly(kingdom, sector.City.kingdom) ? 0.6f : 0f;
        // 解救被围的友军、收拾被围的敌军(见 EncirclementSystem)；避开正当严冬、雨季的地形(见 WarWeather)
        float pocket = EncirclementSystem.ScoreBonus(kingdom, sector.City);
        float weather = sector.Targets.Count == 0 ? 0f : WarWeather.Harshness(TerrainSystem.Of(sector.Targets[0])) * SeasonAvoid;
        // AI 执政的方略里先打的那国：先攻它
        float aimed = AiRulerBook.Aims(kingdom, sector.City.kingdom) ? AiRulerBook.Rules.aim_score : 0f;
        // 平叛分路：去打这座城的已经够了，先挑别座(见 SuppressionSystem)
        float crowded = SuppressionSystem.Crowded(corps, sector.City) ? CrowdedAvoid : 0f;
        return Mathf.Min(odds, 3f) + capital + spread + recapture + pocket + aimed - weather - crowded - distance * 0.03f - ExpeditionRules.Config.Penalty(distance);
    }

    private const float SeasonAvoid = 0.4f, CrowdedAvoid = 4f;

    // 抄后路(见 EncirclementSystem)：敌军所在地块的四周先拿；ResolveCity 每处交战开头记下守军所在的地块
    private static readonly HashSet<int> FlankZones = new();

    private static int FlankOrder(TileZone candidate)
    {
        if (FlankZones.Count == 0 || FlankZones.Contains(candidate.id)) return 0;
        int count = 0;
        foreach (TileZone neighbour in candidate.neighbours_all ?? Array.Empty<TileZone>())
            if (neighbour != null && FlankZones.Contains(neighbour.id)) count++;
        return count;
    }

    // 已在登陆战线所在的那片陆地上、走陆路去(不必上船)；不是登陆战线也算。
    // 同一片陆地上隔着第三国走不过去的，还没上岸也要坐船(见 FrontSystem.Landing 的 SailsAround)
    private static bool Ashore(CorpsData corps, Sector sector)
    {
        if (!sector.Landing) return true;
        TileZone zone = CorpsSystem.Zone(corps);
        if (corps.embarked || zone == null || SeaRegionSystem.IsSea(zone) || !CorpsSystem.SameLand(zone, sector.City.getTile()?.zone))
            return false;
        return !SailsAround(corps, zone, sector.City, sector.Overland);
    }

    // 这支军能装上船渡海的兵力：整军装得下就是全军；装不下、剩下的运力够一支先遣军(见 CorpsSystem.Detach)就是剩下的运力；否则 0
    private static float Shippable(CorpsData corps, float shipping)
    {
        if (corps.strength <= shipping) return corps.strength;
        return CorpsSystem.CanDetach(corps) && shipping >= BattleRules.Config.LandingDetach(corps.strength, false) ? shipping : 0f;
    }

    private static int HomeZone(CorpsData corps) => CorpsSystem.Home(corps)?.getTile()?.zone?.id ?? corps.zone_id;

    // 军令集中攻打时这个月投的那一段(城 id，没有为 -1)
    private static readonly Dictionary<long, long> FocusSectors = new();

    public static long FocusSector(Kingdom kingdom) =>
        kingdom != null && FocusSectors.TryGetValue(kingdom.id, out long id) ? id : -1L;

    // 邻国对本国边境的威胁：自己人(同一势力、并肩作战的友邦)不算边患，0；正朝本国集结的最重，4；
    // 有约在身不该打的(同盟、姻亲、朝贡、和约……见 WarGate.Forbidden)0.5；其余按大小(对方城数比本方，0.25~2)
    // 与好感(每差 50 加减 1，-0.5~1.5)算，1 起。各国各邻每 ThreatCacheSeconds 个世界秒算一次
    private const double ThreatCacheSeconds = 30d;
    private static readonly Dictionary<(long self, long other), (double at, float value)> ThreatCache = new();

    private static float BorderThreat(Kingdom kingdom, Kingdom other)
    {
        double now = World.world.getCurWorldTime();
        var key = (kingdom.id, other.id);
        if (ThreatCache.TryGetValue(key, out var cached) && now >= cached.at && now - cached.at < ThreatCacheSeconds) return cached.value;
        float value;
        if (other.wild || Friendly(kingdom, other)) value = 0f;
        else if (CityPopulationSystem.EnemyOf(other) == kingdom) value = 4f;
        else if (WarGate.Forbidden(other, kingdom)) value = 0.5f;
        else
            value = 1f + Mathf.Clamp(WarSituation.SideCities(other) / (float)Math.Max(1, WarSituation.SideCities(kingdom)), 0.25f, 2f) +
                    Mathf.Clamp(-DiplomacyLedger.Opinion(kingdom, other) / 50f, -0.5f, 1.5f) +
                    // 草原快要南下的，早早往那一边屯兵(见 BorderPostSystem)
                    BorderPostSystem.AlarmThreat(kingdom, other);
        // AI 执政的方略里要提防的：当成边患屯兵
        if (value > 0f && AiRulerBook.Guards(kingdom, other)) value = Mathf.Max(value, AiRulerBook.Rules.guard_threat);
        if (ThreatCache.Count > 4096) ThreatCache.Clear();
        ThreatCache[key] = (now, value);
        return value;
    }

    // 预备军屯在几座大营：都城与边境的城在前(邻国威胁大的先、人多的先)；义军留在本城。返回 军号 → 驻防地块
    private static Dictionary<long, int> Stations(Kingdom kingdom, List<CorpsData> corps)
    {
        var result = new Dictionary<long, int>();
        // 城池易主时旧国的城表可能还没更新。按实际归属筛选，和 StationPieces 的分组口径一致。
        List<City> cities = kingdom.cities?.Where(city => city?.data != null && city.kingdom == kingdom && !city.isRekt() && city.getTile()?.zone != null)
            .ToList() ?? new List<City>();
        if (cities.Count == 0) return result;
        StationPlan plan = PlanStations(kingdom, cities);
        Dictionary<long, int> pieces = plan.Pieces;
        Dictionary<int, List<City>> groups = plan.Groups;
        List<City> order = plan.Order;
        int main = kingdom.capital?.data != null && pieces.TryGetValue(kingdom.capital.data.id, out int capitalPiece)
            ? capitalPiece : pieces[order[0].data.id];
        // 屯大营(用户 2026-12-16 选"集中驻防")：每 camp_corps 支军开一座营，先都城、再边患最重的几座城，腹地没有边患不立营。
        // 以前一城一支轮着放，兵再多也散在各城。已在营里的不挪窝(见 CommandRules.Place)
        CommandRules rules = CommandRules.Config;
        var byPiece = new Dictionary<int, List<CorpsData>>();
        using var placing = FrameProfiler.Measure("驻防·落点");
        foreach (CorpsData entry in corps.Where(entry => !entry.militia).OrderBy(entry => entry.id))
        {
            // 边镇常驻本镇，不进大营轮排(见 BorderPostSystem)
            if (BorderPostSystem.PostOf(entry) is City border && border.kingdom == kingdom && border.getTile()?.zone is TileZone fixedPost &&
                Walkable(kingdom, entry, fixedPost))
            {
                result[entry.id] = fixedPost.id;
                continue;
            }
            City home = CorpsSystem.Home(entry);
            int piece = home != null && pieces.TryGetValue(home.data.id, out int homePiece) ? homePiece : main;
            if (!byPiece.TryGetValue(piece, out List<CorpsData> posted)) byPiece[piece] = posted = new List<CorpsData>();
            posted.Add(entry);
        }
        foreach (KeyValuePair<int, List<CorpsData>> pair in byPiece)
        {
            List<City> group = groups[pair.Key];
            List<City> sites = group.Where(city => city == kingdom.capital || plan.Threats.TryGetValue(city, out float threat) &&
                                                   threat >= rules.camp_threat).ToList();
            if (sites.Count == 0) sites.Add(group[0]);
            int camps = rules.Camps(pair.Value.Count, sites.Count);
            List<int> zones = sites.Take(camps).Select(city => city.getTile().zone.id).ToList();
            int[] placed = CommandRules.Place(pair.Value.Select(entry => zones.IndexOf(entry.target_zone_id)).ToList(), camps);
            for (int i = 0; i < placed.Length; i++)
            {
                CorpsData entry = pair.Value[i];
                TileZone station = sites[placed[i]].getTile().zone;
                result[entry.id] = Walkable(kingdom, entry, station) ? station.id : NearestStation(kingdom, entry, order);
            }
        }
        Garrison(kingdom, corps, plan.Gravest, result);
        Reinforce(kingdom, corps, result);
        return result;
    }

    // 一国驻防的城怎么排：先后(见 BorderThreat)、连成几片(见 StationPieces)。城没得没失、都城没迁、没换宗主、借道没变就沿用两到四个月，
    // 各国错开重排；军走不走得到每次仍当场问(见 Walkable)
    private sealed class StationPlan
    {
        public double At;
        public long Key;
        public List<City> Order;
        public Dictionary<long, int> Pieces;
        public Dictionary<int, List<City>> Groups;
        public float Gravest;
        public Dictionary<City, float> Threats;
    }

    private const double StationPlanSeconds = 10d;
    private static readonly Dictionary<long, StationPlan> StationPlans = new();

    private static StationPlan PlanStations(Kingdom kingdom, List<City> cities)
    {
        double now = World.world.getCurWorldTime();
        long key;
        unchecked
        {
            key = (Realm(kingdom).id * 31 + (kingdom.capital?.data?.id ?? -1L)) * 31 + MilitaryAccessSystem.Version;
            foreach (City city in cities) key = key * 31 + city.data.id;
        }
        if (StationPlans.TryGetValue(kingdom.id, out StationPlan plan) && plan.Key == key && now >= plan.At &&
            now - plan.At < StationPlanSeconds + Math.Abs(kingdom.id % 3) * 5d) return plan;
        // 边防看邻国(群友 2026-11-22 "边防驻军的数量应该与接壤国家的好感度挂钩")：以前只分"挨着外国"与否，盟友、附庸的边上
        // 同虎视眈眈的强邻边上一样驻军。现在边境的城按邻国的威胁排先后(见 BorderThreat)，军先驻到最吃紧的边上
        var threats = new Dictionary<City, float>();
        float gravest = -1f;
        List<City> order;
        using (FrameProfiler.Measure("驻防·边患"))
        {
            foreach (City city in cities)
            {
                float worst = CityThreat(kingdom, city);
                threats[city] = worst;
                gravest = Mathf.Max(gravest, worst);
            }
            order = cities.OrderByDescending(city => city == kingdom.capital)
                .ThenByDescending(city => threats[city]).ThenByDescending(city => CityPopulationSystem.GetBackgroundTotal(city)).ToList();
        }
        // 各片各自轮：军只派到驻地那一片的城。飞地四周都是别国，总排在边境城前头，以前本土的军也会被派过去
        Dictionary<long, int> pieces;
        using (FrameProfiler.Measure("驻防·分片")) pieces = StationPieces(kingdom, order);
        var groups = new Dictionary<int, List<City>>();
        foreach (City city in order)
        {
            int piece = pieces[city.data.id];
            if (!groups.TryGetValue(piece, out List<City> group)) groups[piece] = group = new List<City>();
            group.Add(city);
        }
        if (StationPlans.Count > 2048) StationPlans.Clear();
        return StationPlans[kingdom.id] = new StationPlan
            { At = now, Key = key, Order = order, Pieces = pieces, Groups = groups, Gravest = gravest, Threats = threats };
    }

    // 一国边上最重的边患(见 BorderThreat)；不挨外国为 -1
    internal static float BorderDanger(Kingdom kingdom)
    {
        float worst = -1f;
        if (kingdom?.cities == null) return worst;
        foreach (City city in kingdom.cities)
            if (city?.data != null && !city.isRekt() && city.kingdom == kingdom) worst = Mathf.Max(worst, CityThreat(kingdom, city));
        return worst;
    }

    // 这座城挨着的外国里威胁最大的那一家(见 BorderThreat)；不挨着外国为 -1
    // 只看城外缘挨着的地块(见 BorderZones)：城内的地块归本城，本城归 kingdom(调用处都已筛过)，从来不算外国。
    // 以前每国每月把各城每块地的八邻都问一遍，城一大就是几千次
    private static float CityThreat(Kingdom kingdom, City city)
    {
        float worst = -1f;
        TileZone[] outside = city.kingdom == kingdom ? BorderZones(city) : null;
        if (outside != null)
        {
            foreach (TileZone next in outside)
            {
                Kingdom other = next.city?.kingdom;
                if (other?.data == null || other == kingdom) continue;
                worst = Mathf.Max(worst, BorderThreat(kingdom, other));
            }
            // 海寇据点、刚被海寇劫过的城也要驻军(见 PirateSystem)
            return Mathf.Max(worst, PirateSystem.Threat(kingdom, city));
        }
        foreach (TileZone zone in city.zones)
            foreach (TileZone next in zone?.neighbours_all ?? Array.Empty<TileZone>())
            {
                Kingdom other = next?.city?.kingdom;
                if (other?.data == null || other == kingdom) continue;
                worst = Mathf.Max(worst, BorderThreat(kingdom, other));
            }
        return Mathf.Max(worst, PirateSystem.Threat(kingdom, city));
    }

    // 各城外缘：城的地块表(按原顺序记一份)与挨着城、又不在城里的邻块(去重)。地块表一变(得失地块、换了次序)就重算；
    // 城里有哪块地记的城不是本城(换主的中途)，这一回照旧逐块问，不用缓存
    private static readonly Dictionary<City, (TileZone[] zones, TileZone[] outside)> CityBorders = new();
    private static object _bordersWorld;
    private static readonly HashSet<TileZone> BorderInside = new(), BorderSeen = new();
    private static readonly List<TileZone> BorderBuffer = new();

    private static TileZone[] BorderZones(City city)
    {
        List<TileZone> zones = city.zones;
        if (zones == null) return null;
        if (!ReferenceEquals(_bordersWorld, World.world))
        {
            _bordersWorld = World.world;
            CityBorders.Clear();
        }
        for (int i = 0; i < zones.Count; i++)
            if (zones[i] != null && zones[i].city != city) return null;
        if (CityBorders.TryGetValue(city, out var cached) && cached.zones.Length == zones.Count)
        {
            bool same = true;
            for (int i = 0; i < zones.Count && same; i++) same = ReferenceEquals(cached.zones[i], zones[i]);
            if (same) return cached.outside;
        }
        BorderInside.Clear();
        BorderSeen.Clear();
        BorderBuffer.Clear();
        foreach (TileZone zone in zones)
            if (zone != null) BorderInside.Add(zone);
        foreach (TileZone zone in zones)
            foreach (TileZone next in zone?.neighbours_all ?? Array.Empty<TileZone>())
                if (next != null && !BorderInside.Contains(next) && BorderSeen.Add(next)) BorderBuffer.Add(next);
        TileZone[] outside = BorderBuffer.ToArray();
        if (CityBorders.Count > 8192) CityBorders.Clear();
        CityBorders[city] = (zones.ToArray(), outside);
        BorderInside.Clear();
        BorderSeen.Clear();
        BorderBuffer.Clear();
        return outside;
    }

    // 内地协防边省(群友 2026-11-22 "相邻省份也会往边境省份输送驻扎兵力""尽量使边境省份维持在数千至上万边军的水平")：
    // 听调遣的成员国自己的边上没有像样的边患(GuestCalm 以下：不挨外国，或只挨自己人、有约在身的)，太平时把军派到
    // 相邻的本帝国省份里边患最重的那座城去驻(那座城的威胁要到 GuestThreat)：有两支以上的留一支看家，只有一支的
    // 要本省完全不挨外国才派。本省或中央打起仗来照常各归战线(见 Assign)。地方军、手令在身的不派
    private const float GuestCalm = 0.5f, GuestThreat = 1f;
    private const double GuestCacheSeconds = 60d;
    private static readonly Dictionary<long, (double at, long city)> GuestPosts = new();

    private static City GuestPost(Kingdom kingdom)
    {
        Layer.Empire empire = kingdom.GetEmpire();
        Kingdom core = empire?.CoreKingdom;
        if (core == null || core == kingdom || kingdom.cities == null || !GamePatches.EmpirePeacePatch.Obeys(empire, kingdom)) return null;
        double now = World.world.getCurWorldTime();
        if (GuestPosts.TryGetValue(kingdom.id, out var cached) && now >= cached.at && now - cached.at < GuestCacheSeconds)
            return cached.city < 0L ? null : World.world.cities.get(cached.city) is City kept && kept.data != null && !kept.isRekt() &&
                                             kept.kingdom?.GetEmpire() == empire ? kept : null;
        City best = null;
        float worst = GuestThreat;
        var seen = new HashSet<Kingdom>();
        foreach (City city in kingdom.cities)
        {
            if (city?.data == null || city.isRekt() || city.neighbours_cities == null) continue;
            foreach (City next in city.neighbours_cities)
            {
                Kingdom province = next?.kingdom;
                if (province?.data == null || province == kingdom || province.isRekt() || province.cities == null ||
                    province.GetEmpire() != empire || !seen.Add(province)) continue;
                foreach (City border in province.cities)
                {
                    if (border?.data == null || border.isRekt() || border.kingdom != province || border.getTile()?.zone == null) continue;
                    float threat = CityThreat(province, border);
                    if (threat < worst) continue;
                    worst = threat;
                    best = border;
                }
            }
        }
        if (GuestPosts.Count > 2048) GuestPosts.Clear();
        GuestPosts[kingdom.id] = (now, best?.data.id ?? -1L);
        return best;
    }

    private static void Garrison(Kingdom kingdom, List<CorpsData> corps, float gravest, Dictionary<long, int> result)
    {
        if (gravest >= GuestCalm || _atWar.Contains(kingdom) || CityPopulationSystem.IsMobilizing(kingdom)) return;
        City post = GuestPost(kingdom);
        TileZone station = post?.getTile()?.zone;
        if (station == null) return;
        List<CorpsData> movable = Movable(corps);
        // 留一支看家；只有一支的要本省完全不挨外国才派
        int send = movable.Count >= 2 ? movable.Count - 1 : movable.Count == 1 && gravest < 0f ? 1 : 0;
        foreach (CorpsData entry in movable.Skip(movable.Count - send))
            if (Walkable(kingdom, entry, station)) result[entry.id] = station.id;
    }

    // 能派去别处协防的军：地方军、边镇、手令在身的不派
    internal static List<CorpsData> Movable(List<CorpsData> corps) =>
        corps.Where(entry => !entry.militia && entry.order_id < 0 && entry.parent_id < 0 && !entry.manual && !BorderPostSystem.Posted(entry) &&
                             !FormationSystem.LocalCommand(entry) && !CorpsDirectOrders.Has(entry))
            .OrderBy(entry => entry.id).ToList();

    // 草原警报响了，中央提前往最吃紧的成员国边城增兵(见 BorderPostSystem.AlarmPost)；警报过了自然回营
    private static void Reinforce(Kingdom kingdom, List<CorpsData> corps, Dictionary<long, int> result)
    {
        // 打着仗也派：交到这里的是没派上用场的闲军(见 Assign 的预备)
        if (kingdom.GetEmpire() is not Layer.Empire empire || empire.CoreKingdom != kingdom || CityPopulationSystem.IsMobilizing(kingdom)) return;
        TileZone station = BorderPostSystem.AlarmPost(empire, out float alarm)?.getTile()?.zone;
        if (station == null) return;
        List<CorpsData> movable = Movable(corps);
        // 打着仗的，看家的已经在前线上，闲军里照全数算
        int send = _atWar.Contains(kingdom) ? Math.Min(movable.Count, BorderPostRules.Config.alarm_most) : BorderPostRules.Config.Sent(movable.Count, alarm);
        foreach (CorpsData entry in Nearest(kingdom, movable, station, send)) result[entry.id] = station.id;
    }

    // 走得到的里挑近的几支：派过去的下回仍是最近的，不来回换
    internal static List<CorpsData> Nearest(Kingdom kingdom, IEnumerable<CorpsData> corps, TileZone station, int count) =>
        corps.Where(entry => Walkable(kingdom, entry, station)).OrderBy(entry => CorpsSystem.ZoneDistance(CorpsSystem.Zone(entry), station))
            .ThenBy(entry => entry.id).Take(count).ToList();

    // 本国各城眼下的边患(沿用驻防排好的那一份)；没有城为空
    internal static IReadOnlyDictionary<City, float> StationThreats(Kingdom kingdom)
    {
        List<City> cities = kingdom?.cities?.Where(city => city?.data != null && city.kingdom == kingdom && !city.isRekt() && city.getTile()?.zone != null)
            .ToList();
        return cities is { Count: > 0 } ? PlanStations(kingdom, cities).Threats : null;
    }

    // 本国的城连成几片：经本方、同一势力和并肩作战的友邦、许本方借道的国家的城连着，或隔着走得通的无人区小径连着；
    // 隔第三国的飞地、隔着本方过不去的无人区的城各成一片。返回 城编号 → 片号
    private static Dictionary<long, int> StationPieces(Kingdom kingdom, List<City> cities)
    {
        var pieces = new Dictionary<long, int>();
        var friendly = new Dictionary<long, bool>();
        var seen = new HashSet<long>();
        var queue = new Queue<City>();
        void Visit(City from, City next)
        {
            if (next?.data == null || next.isRekt() || next.kingdom == null || seen.Contains(next.data.id)) return;
            if (!friendly.TryGetValue(next.kingdom.id, out bool ok))
                friendly[next.kingdom.id] = ok = Friendly(kingdom, next.kingdom) || MilitaryAccessSystem.Grants(next.kingdom, kingdom);
            if (!ok) return;
            TileZone a = from.getTile()?.zone, b = next.getTile()?.zone;
            if (a == null || b == null || !CorpsSystem.SameLand(a, b) || !WildernessPassage.Walks(a, b, kingdom)) return;
            seen.Add(next.data.id);
            queue.Enqueue(next);
        }
        int piece = 0;
        foreach (City root in cities)
        {
            if (!seen.Add(root.data.id)) continue;
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                City city = queue.Dequeue();
                if (city.kingdom == kingdom) pieces[city.data.id] = piece;
                foreach (City next in (IEnumerable<City>)city.neighbours_cities ?? Array.Empty<City>()) Visit(city, next);
                foreach (City next in WildernessNeighbours.Of(city)) Visit(city, next);
            }
            piece++;
        }
        return pieces;
    }

    // 隔着过不去的无人区回不了驻地那一片的军：就近驻到走得到的本国的城，一座也没有就原地驻防，不再对着无人区干等、反复寻路
    private static int NearestStation(Kingdom kingdom, CorpsData corps, List<City> cities)
    {
        TileZone at = CorpsSystem.Zone(corps), best = null;
        float nearest = float.MaxValue;
        foreach (City city in cities)
        {
            TileZone zone = city.getTile().zone;
            if (!Walkable(kingdom, corps, zone)) continue;
            float distance = CorpsSystem.ZoneDistance(at, zone);
            if (distance >= nearest) continue;
            nearest = distance;
            best = zone;
        }
        return best?.id ?? at?.id ?? HomeZone(corps);
    }

    private static int StationZone(CorpsData corps, Dictionary<long, int> stations) =>
        stations.TryGetValue(corps.id, out int zone) ? zone : HomeZone(corps);

    // 散开站：在几块候选地块里挑放的军最少的(一样少的取最近的)；原来就在其中一块、那块还没别的军的，留在原地(免得每月换位)
    private const int SpreadNearest = 6;

    // 候选都空、军团又不在任何地块上时返回 null，调用处要兜底
    private static TileZone Spread(CorpsData corps, IReadOnlyList<TileZone> candidates, Dictionary<int, int> load)
    {
        TileZone current = CorpsSystem.Zone(corps);
        TileZone best = null;
        float bestScore = float.MaxValue;
        // 原来要去的那块还在、没被先排的军占了，就还是它：以前每月按兵力先后重挑一遍，几支军的位置来回互换
        foreach (TileZone zone in candidates)
            if (zone != null && zone.id == corps.target_zone_id && !load.ContainsKey(zone.id))
            {
                load[zone.id] = 1;
                return zone;
            }
        foreach (TileZone zone in candidates)
        {
            if (zone == null) continue;
            load.TryGetValue(zone.id, out int used);
            float score = used * 1000f + CorpsSystem.ZoneDistance(zone, current) - (zone.id == corps.target_zone_id ? 0.5f : 0f);
            if (score >= bestScore) continue;
            best = zone;
            bestScore = score;
        }
        if (best == null) return current;
        load[best.id] = load.TryGetValue(best.id, out int count) ? count + 1 : 1;
        return best;
    }

    // 守城的防线：本城与敌控地块相邻的地块(按离城心远近；本方过不去的无人区不算)；没有就空
    private static List<TileZone> DefenseLine(Kingdom kingdom, City city)
    {
        var line = new List<TileZone>();
        if (city?.zones == null) return line;
        foreach (TileZone zone in city.zones)
        {
            if (zone == null || !Friendly(kingdom, Controller(zone)) || TerrainSystem.Impassable(zone) ||
                !WildernessPassage.Passable(zone, kingdom)) continue;
            if ((zone.neighbours ?? Array.Empty<TileZone>()).Any(neighbour =>
                    Hostile(kingdom, Controller(neighbour)) && TerrainSystem.Crossable(zone, neighbour)))
                line.Add(zone);
        }
        return line;
    }

    // 守城的落脚地块：本城与敌控地块相邻的地块，没有就城中心
    private static TileZone DefenseZone(Kingdom kingdom, City city)
    {
        if (city?.zones != null)
            foreach (TileZone zone in city.zones)
            {
                if (zone == null || !Friendly(kingdom, Controller(zone)) || TerrainSystem.Impassable(zone) ||
                    !WildernessPassage.Passable(zone, kingdom)) continue;
                if ((zone.neighbours ?? Array.Empty<TileZone>()).Any(neighbour =>
                        Hostile(kingdom, Controller(neighbour)) && TerrainSystem.Crossable(zone, neighbour)))
                    return zone;
            }
        return city?.getTile()?.zone;
    }

    private static void Retreat(Kingdom kingdom, CorpsData corps)
    {
        corps.task = "retreat";
        corps.sector_city_id = -1L;
        corps.target_zone_id = HomeZone(corps);
        Log(kingdom, string.Format(LM.Get("corps_log_routed"), CorpsSystem.Name(corps)));
    }

    // 军团该往哪块地走
    public static TileZone TargetZone(CorpsData corps) => CorpsSystem.ZoneById(corps.target_zone_id);

    private static bool Arrived(CorpsData corps)
    {
        TileZone zone = CorpsSystem.Zone(corps), target = TargetZone(corps);
        return zone != null && target != null && CorpsSystem.ZoneDistance(zone, target) <= ArriveDistance;
    }

    // 禁军的空饷不打仗(见 PalaceArmySystem)；武备废弛打折(见 MaladySystem)；起义军打折(见 CorpsSystem.Insurgent)；老兵更能打(见 CorpsVeterancy)
    internal static float Effective(CorpsData corps) =>
        corps.strength * PalaceArmySystem.RealShare(corps) * MaladySystem.MilitaryFactor(corps) * CorpsSystem.InsurgentFactor(corps) *
        CorpsVeterancy.CombatFactor(corps) * RegularArmy.CombatFactor(corps) * CorpsSystem.MightFactor(corps) * (0.25f + 0.75f * Mathf.Clamp01(corps.org / 100f));

    // 火力：WarBox 的坦克、装甲车、飞机等载具每辆 +4%，最多 +60%
    private static readonly Dictionary<long, float> FirepowerCache = new();

    // 纯净地图模式：人物、载具都是数据，不靠 WarBox 的实体载具，火力按这支军的兵种(装备)算(见 CorpsArmSystem.Power)；
    // 其余模式照旧按本国载具数
    internal static float Firepower(Kingdom kingdom, CorpsData corps) =>
        (PureMapMode.Enabled ? CorpsArmSystem.Power(CorpsArmSystem.Of(corps)) : Firepower(kingdom)) *
        // 制空权与末代的军事精进(见 AirPowerSystem)；军工订单供得足的军需(见 CompanySystem.MunitionsFirepower)
        // 军备国策与收到的军事援助(见 NationalProgramSystem、ForeignAidSystem)
        NationalProgramSystem.FireFactor(kingdom) * ForeignAidSystem.FireFactor(kingdom) *
        AirPowerSystem.FirepowerFactor(kingdom) * CompanySystem.MunitionsFirepower(kingdom) *
        // 武器禁运、战略资源禁运(见 SanctionEffects)
        SanctionEffects.FireFactor(kingdom);

    private static float Firepower(Kingdom kingdom)
    {
        if (kingdom == null) return 1f;
        if (FirepowerCache.TryGetValue(kingdom.id, out float value)) return value;
        int vehicles = (kingdom.units?.Count(actor => actor?.data != null && !actor.isRekt() && actor.isAlive() &&
                                                      CityPopulationSystem.IsVehicle(actor)) ?? 0) +
                       Compatibility.WarBoxCompatibility.VirtualVehicles(kingdom);
        value = 1f + Mathf.Min(0.6f, vehicles * 0.04f);
        FirepowerCache[kingdom.id] = value;
        return value;
    }

    // 团练：没有军驻守时，本城百姓的抵抗(人口的 2%，组织涣散只算六成)；民心归附时不抵抗
    private static float Militia(City city, Kingdom attacker)
    {
        if (city?.kingdom == null || attacker == null || Friendly(attacker, city.kingdom)) return 0f;
        if (LandEconomySystem.WouldSurrenderTo(city, attacker, out _)) return 0f;
        // 团练只从守方还占着的那部分城里抽；兵败如山倒时减半(见 FrontCollapse)；四等人禁汉人南人执兵器(见 EthnicRankSystem)；
        // 编旗之国的旗人另出旗丁守城(见 BannerSystem.Militia)
        return (CityPopulationSystem.GetBackgroundTotal(city) * 0.02f * 0.6f * EthnicRankSystem.MilitiaFactor(city) +
                BannerSystem.Militia(city)) * HeldShare(city) * FrontCollapse.Militia(city.kingdom, attacker);
    }

    // 城里还归守方(城主一方)控制的地块占几成(高山不算)
    private static float HeldShare(City city)
    {
        if (city?.zones == null || city.kingdom == null) return 1f;
        int total = 0, held = 0;
        foreach (TileZone zone in city.zones)
        {
            if (zone == null || TerrainSystem.Impassable(zone)) continue;
            total++;
            if (Friendly(city.kingdom, Controller(zone))) held++;
        }
        return total == 0 ? 1f : held / (float)total;
    }

    // 困守一隅：守方只剩不到三分之一的地时，守军战力按剩下的比例打折，最低五成
    private const float RemnantShare = 1f / 3f, RemnantFloor = 0.5f;

    private static float RemnantFactor(City city)
    {
        float share = HeldShare(city);
        return share >= RemnantShare ? 1f : Mathf.Lerp(RemnantFloor, 1f, share / RemnantShare);
    }

    // 攻方(与 side 交战的一方)有军团在这块地上或紧挨着看守(隔着山脊的不算，见 Reaches)：不打赢收不回来
    private static bool Guarded(Kingdom side, TileZone zone)
    {
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
            if (corps.strength >= 1f && Hostile(side, kingdom) && Reaches(CorpsSystem.Zone(corps), zone))
                return true;
        return false;
    }

    private static void BeginResolve()
    {
        Resolving.Clear();
        FirepowerCache.Clear();
        BeginMonthPushes();
        var bySector = new Dictionary<long, List<(Kingdom kingdom, CorpsData corps)>>();
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
        {
            // 还在船上的不算到了(以前离登陆点两块以内的船也算参战，人在海上就开打)
            if (corps.sector_city_id < 0 || corps.task is not ("attack" or "defend") || corps.embarked || !Arrived(corps)) continue;
            if (!bySector.TryGetValue(corps.sector_city_id, out var group))
                bySector[corps.sector_city_id] = group = new List<(Kingdom, CorpsData)>();
            group.Add((kingdom, corps));
        }
        foreach (var pair in bySector) Resolving.Enqueue((pair.Key, pair.Value));
    }

    private static void ResolveNext()
    {
        (long id, List<(Kingdom kingdom, CorpsData corps)> group) = Resolving.Dequeue();
        City city = World.world.cities.get(id);
        if (city?.data == null || city.isRekt() || city.kingdom == null) return;
        // 排队的几帧里解散的、换了东家的、改派走的不算
        group.RemoveAll(entry => entry.kingdom?.data == null || entry.kingdom.isRekt() || entry.corps.kingdom_id != entry.kingdom.id ||
                                 entry.corps.sector_city_id != id || entry.corps.embarked || CorpsSystem.Find(entry.kingdom, entry.corps.id) != entry.corps);
        if (!_ending)
        {
            WithdrawBroken(group);
            group.RemoveAll(entry => entry.corps.task == "retreat");
        }
        if (group.Count == 0) return;
        // 跨海登陆的头一个月吃亏：两轮分派之间接着打的，已经在岸上站住脚(占到了地)就不算登陆
        bool landing = MonthLandingSectors.ContainsKey(city.id) && (_ending || !city.HasOccupiedZones());
        try { ResolveCity(city, group, _battleAt, landing); }
        catch (Exception exception) { LogService.LogWarning($"[EmpireCraft][战线] {city.data.name} 结算失败: {exception.Message}"); }
    }

    #region 打仗按月单独走(见 WarMonths)

    // 最近一个打仗的月份算在什么时候；上一轮分派是什么时候
    private static double _battleAt = -1d, _roundBefore = -1d;
    // 诊断：今年打了几个月、分派了几轮(见 FlushPushCounts)
    private static int _battleMonthsThisYear, _roundsThisYear;

    // at 离最近一个打仗的月份有几个月
    internal static int WarMonthsSince(double at) => _battleAt < 0d ? Date.getMonthsSince(at) : WarMonths.Since(at, _battleAt);

    // at(某一轮分派时记下的)离这一轮几个月：一轮拖得再久，上一轮派的也只算一个月前
    private static int RoundMonthsSince(double at) => at >= _monthNow ? 0 : _roundBefore >= 0d && at >= _roundBefore ? 1 : Date.getMonthsSince(at);

    // 每帧(CorpsSystem.Update)：这一轮征召、分派拖过了月头，仗不等它。赶得上的月结自己会结，这里什么也不做
    public static void BattleTick(double now)
    {
        if (_ending) return;
        if (!_resolving)
        {
            if (!WarMonths.Overdue(_battleAt, now)) return;
            using (FrameProfiler.Measure("战线·交战结算"))
            {
                PruneEngagements(now);
                WarCampaigns.Sweep(now);
                BeginBattles(WarMonths.Next(_battleAt, now));
            }
            return;
        }
        double slice = WarMonths.BattleSliceOf(CorpsSystem.FrameMilliseconds);
        var watch = global::System.Diagnostics.Stopwatch.StartNew();
        using (FrameProfiler.Measure("战线·交战结算"))
            do
            {
                if (Resolving.Count == 0)
                {
                    CloseBattles();
                    return;
                }
                ResolveNext();
            }
            while (watch.Elapsed.TotalMilliseconds < slice);
    }

    // 开打一个月：排好队，一步结一座城
    private static void BeginBattles(double at)
    {
        _battleAt = at;
        _battleMonthsThisYear++;
        EngagedNow.Clear();
        BeginResolve();
        _resolving = true;
    }

    private static void CloseBattles()
    {
        _resolving = false;
        EndMonthPushes();
        Engaged.Clear();
        Engaged.UnionWith(EngagedNow);
        if (Engaged.Count > 0) TerritoryStamp++;
        PruneBattles(World.world.getCurWorldTime());
    }

    // 撑不住的先退下去(平时由月初的分派做，见 Assign；两轮分派之间由这里做)
    private static void WithdrawBroken(List<(Kingdom kingdom, CorpsData corps)> group)
    {
        foreach ((Kingdom kingdom, CorpsData corps) in group)
        {
            if (corps.org > RetreatOrg || corps.task == "retreat" || corps.pocket_months > 0 ||
                CorpsSystem.Insurgent(kingdom) || CorpsAttachment.Attached(corps)) continue;
            Leave(corps.id);
            Retreat(kingdom, corps);
        }
    }

    #endregion

    // 集结完再打(群友 2026-11-22 "集结完毕方可进攻""大国军队还在赶路呢")：以前各军走到战线两块地以内就各自开打，
    // 大国的军从各地陆续赶到，先到的一支撞上守方集结好的大军，一支一支送。现在攻方派到这一段的军(连在路上的)
    // 到了的不足 MassShare、守军又比到了的多，先到的原地等后面的，至多等 mass_months 个月(见 BattleRules)；
    // 起义军、跨海登陆(运力有限，本来就分批)不等
    private const float MassShare = 0.6f;
    private static readonly Dictionary<(long city, long attacker), double> MassSince = new();

    private static bool WaitsForMass(City city, Kingdom attacker, List<(Kingdom kingdom, CorpsData corps)> attackers,
        List<(Kingdom kingdom, CorpsData corps)> holders, double now)
    {
        var key = (city.id, attacker.id);
        float arrived = 0f, holding = 0f, assigned = 0f;
        foreach (var entry in attackers) arrived += entry.corps.strength;
        foreach (var entry in holders) holding += entry.corps.strength;
        if (holding > arrived && !CorpsSystem.Insurgent(attacker))
            foreach (Kingdom side in attackers.Select(entry => entry.kingdom).Distinct())
                foreach (CorpsData corps in CorpsSystem.Of(side))
                    if (corps.task == "attack" && corps.sector_city_id == city.id && corps.strength >= 1f) assigned += corps.strength;
        if (assigned <= 0f || arrived >= assigned * MassShare)
        {
            MassSince.Remove(key);
            return false;
        }
        if (!MassSince.TryGetValue(key, out double since) || _battleAt < since)
        {
            MassSince[key] = _battleAt;
            return true;
        }
        // 等够了就打，记录留着(后面的军到齐了才清)，免得下个月又从头等
        return WarMonths.Since(since, _battleAt) < BattleRules.Config.mass_months;
    }

    // 严加防范(群友"听闻邻国大军集结，严加防范，沿边境修筑防御工事")：察觉对方集结而预先动员的(见 CityPopulationSystem.Alert)，
    // 之后 ForewarnedMonths 个月里守军的工事不低于 ForewarnedEntrench(平时要守着打上三个月才攒得到)
    private const float ForewarnedEntrench = 0.15f;
    private const int ForewarnedMonths = 18;

    private static float Entrench(Kingdom kingdom, CorpsData corps)
    {
        double at = kingdom?.data == null ? -1d : kingdom.GetOrCreate().forewarned_at;
        return at >= 0d && World.world.getCurWorldTime() >= at && Date.getMonthsSince(at) < ForewarnedMonths
            ? Mathf.Max(corps.entrench, ForewarnedEntrench) : corps.entrench;
    }

    private const float VanguardWall = 1.15f, VanguardHarass = 3f, VanguardLoss = 2f;

    private static void ResolveCity(City city, List<(Kingdom kingdom, CorpsData corps)> group, double now, bool landing)
    {
        Kingdom owner = city.kingdom;
        var attackers = group.Where(entry => entry.corps.task == "attack" && Hostile(entry.kingdom, owner)).ToList();
        // 旧档可能已有足够的敌占地，却再无地块可推，不能只在新占领时检查易主。
        if (attackers.Count > 0 && city.HasOccupiedZones() && city.CheckFinishedCapture()) return;
        var holders = group.Where(entry => Friendly(entry.kingdom, owner)).ToList();
        if (attackers.Count == 0)
        {
            // 收复：本城被敌军占去的地块，没有敌军来争就逐块夺回
            var retakers = holders.Where(entry => entry.corps.task == "attack").ToList();
            if (retakers.Count == 0) return;
            Kingdom lead = retakers.OrderByDescending(entry => entry.corps.strength).First().kingdom;
            foreach (var entry in retakers) EngagedNow.Add(entry.corps.id);
            // 平滑国界：逐格收复(见 FrontSystem.Smooth)
            if (SmoothActive)
            {
                SmoothWon(city, lead, retakers, false, retake: true, free: true);
                return;
            }
            int retaken = Retake(city, lead, 1, retakers.Select(entry => entry.corps), free: true);
            if (retaken > 0) Record(city, lead, owner, 1f, retakers.Sum(entry => entry.corps.strength), 0f, retaken, World.world.getCurWorldTime());
            if (retaken > 0 && Battles.TryGetValue(city.id, out BattleView retook)) retook.attack_corps = retakers.Count;
            return;
        }
        Kingdom attacker = attackers.GroupBy(entry => entry.kingdom)
            .OrderByDescending(entries => entries.Sum(entry => entry.corps.strength)).First().Key;
        // 集结完再打(见 WaitsForMass)：先到的兵少、守军多，等后面的军到齐
        if (!landing && !Engagements.ContainsKey(city.id) && WaitsForMass(city, attacker, attackers, holders, now)) return;
        // 围城耗粮：粮尽的城可能就此开门(见 FrontSystem.Siege)
        if (SiegeMonth(city, attacker, holders, now))
        {
            foreach (var entry in attackers) EngagedNow.Add(entry.corps.id);
            if (Engagements.TryGetValue(city.id, out Engagement done)) Close(done);
            WarMerit.OnCityTaken(city, city.kingdom, owner);
            // 开门献城：围城的各将有功(见 WarHonors)
            WarHonors.OnBattle(attacker, owner, attackers, holders, 1, 1f, 1f, true);
            return;
        }
        // 攻方各军(连同友邦的)：要推进的地、关城守御、隔城墙都看它们挨着的地
        List<CorpsData> spearheads = attackers.Select(entry => entry.corps).ToList();
        FlankZones.Clear();
        foreach (var entry in holders) FlankZones.Add(entry.corps.zone_id);
        // 下一块就是城池：守方有城防；攻方强攻还是围困每月定。守军占着上风时出城来战，不讲城防
        bool contested = attackers.Any(entry => Stands(entry.corps)) && holders.Any(entry => Stands(entry.corps));
        TileZone aim = AdvanceTarget(city, attacker, spearheads, contested);
        // 城外的地都丢了，只剩城池(一块地的小城一开头就是)：守军还站着也照城下的规矩打——守方有城防，攻方强攻或围困。
        // 以前守军在就一律"留最后一块"，挑不出这一块，城下的强攻、围困都轮不上，非得等守军退走的下个月才攻得进
        if (aim == null && contested) aim = AdvanceTarget(city, attacker, spearheads, false);
        bool atSeat = aim != null && CityDistricts.SameDistrict(city, aim, city.getTile()?.zone);
        // 城里的守军与城外的援军分开打(见 FrontSystem.Garrison)：present 是在场的全部，holders 只留这个月真打到的
        List<(Kingdom kingdom, CorpsData corps)> present = holders;
        holders = Fighting(city, present, atSeat, out bool relief, out float shutMen);
        // 地形：攻方要推进的那块地(城中心那块是城池)；时令叠在地形上(见 WarWeather)
        TileZone battleZone = FrontZone(city, attacker, spearheads);
        // 和援军打在城外：看援军脚下的地
        if (relief) battleZone = CorpsSystem.Zone(holders.OrderByDescending(entry => entry.corps.strength).First().corps) ?? battleZone;
        FrontTerrain terrain = relief ? TerrainSystem.Of(battleZone) : TerrainSystem.OfBattle(city, battleZone);
        string field = terrain.ToString();
        TerrainEffect ground = WarWeather.Apply(TerrainSystem.Effect(terrain), terrain, attacker);
        // 水土：离草的游牧在非旱地、不服水土的定居政权在旱地上交战，攻守都打折(按那块地的格子构成，见 ShuiTuSystem.CombatFactor)
        bool dryGround = TerrainSystem.IsDry(battleZone);
        // 跨海登陆的头一个月攻方吃亏
        // 战时统帅按兵略给本国各军加成(见 WarCommandSystem)
        // 补给不足打折(见 LogisticsSystem)
        // 骑士团的军是精锐(见 PapacySystem.Orders)；佣兵能打，欠饷就出工不出力(见 MercenarySystem)
        // 开国雄主的军队锐不可当(见 RulerTraitSystem.FounderCombat)
        // 本土帝国在本族的城上抵御异族入侵，战斗欲望更强(见 NativeDefenseSystem)
        // 穿越政权的新式操典与组织(见 TransmigrantSystem.CombatFactor)
        // 雄主南下的骑兵军(只算攻方，步兵、民壮不算，见 SteppeContest.RiderEdge)
        // 禁旅八旗随八旗锐气加成(见 BannerSystem.CombatFactor)
        // 终端模式里君主御驾亲征的加成(见 TerminalHost.CampaignFactor；没开终端、没人亲征时是 1)
        // 手令里定的打法(见 CorpsTactics)
        // 各军统领的才能(见 GeneralFactor)
        // 兵种合不合地形(见 BattleRules.Match)；搭配得齐不齐、克不克对面(见 FrontSystem.Pairing)
        Dictionary<string, float> attackKinds = MakeUp(attackers), holdKinds = MakeUp(holders);
        float attackMix = TroopRules.Config.Mix(attackKinds), holdMix = TroopRules.Config.Mix(holdKinds);
        float attack = attackers.Sum(entry => Effective(entry.corps) * MatchFactor(entry.corps, field) * CorpsTactics.Power(entry.corps, true) * GeneralFactor(entry.corps) * Firepower(entry.kingdom, entry.corps) *
                                              WarCommandSystem.Factor(entry.kingdom) * LogisticsSystem.AttackFactor(entry.corps) *
                                              PairFactor(entry.corps, attackMix, holdKinds) * MercenarySystem.Factor(entry.corps) * RulerTraitSystem.FounderCombat(entry.kingdom) * EmpireCraft.Scripts.Terminal.TerminalHost.CampaignFactor(entry.kingdom) *
                                              TransmigrantSystem.CombatFactor(entry.kingdom) *
                                              BannerSystem.CombatFactor(entry.kingdom, entry.corps) *
                                              ShuiTuSystem.CombatFactor(entry.kingdom, dryGround) *
                                              NativeDefenseSystem.CombatFactor(entry.kingdom, owner, city) *
                                              SteppeContest.RiderEdge(entry.corps, entry.kingdom, owner)) *
                       (landing ? LandingAttack : 1f) * ground.Attack;
        // 叛乱初起还在集结的守方仓促应战(见 MusterSystem)
        // 红夷大炮破城：攻方有重炮营，城池守势减弱、堑壕只剩一半、团练抵抗剩七成
        bool breach = attackers.Any(entry => CorpsArmSystem.Breaches(entry.corps));
        // 隔城墙攻坚：攻方要推进的那块地与攻方一侧隔着城墙，攻方战力打折，红夷大炮破城时减半(见 FrontSystem.Wall)
        bool walled = WallBetween(attacker, battleZone, spearheads);
        if (walled) attack *= WallAttackFactor(breach);
        // 先锋营(见 CorpsSystem.EnsureVanguard)：先登——隔城墙攻坚时攻方战力找回一成五；骚扰——守军这个月多掉 VanguardHarass 组织度
        bool vanguard = attackers.Any(entry => entry.corps.vanguard);
        if (vanguard && walled) attack *= VanguardWall;
        // 困守一隅的守军战力打折(见 RemnantFactor)
        float remnant = RemnantFactor(city);
        float defend = holders.Sum(entry => Effective(entry.corps) * MatchFactor(entry.corps, field) * CorpsTactics.Power(entry.corps, false) * GeneralFactor(entry.corps) * Firepower(entry.kingdom, entry.corps) *
                                            WarCommandSystem.Factor(entry.kingdom) * LogisticsSystem.AttackFactor(entry.corps) *
                                            PairFactor(entry.corps, holdMix, attackKinds) * MercenarySystem.Factor(entry.corps) * RulerTraitSystem.FounderCombat(entry.kingdom) * EmpireCraft.Scripts.Terminal.TerminalHost.CampaignFactor(entry.kingdom) *
                                            TransmigrantSystem.CombatFactor(entry.kingdom) *
                                            BannerSystem.CombatFactor(entry.kingdom, entry.corps) *
                                            ShuiTuSystem.CombatFactor(entry.kingdom, dryGround) *
                                            NativeDefenseSystem.CombatFactor(entry.kingdom, attacker, city) *
                                            (breach ? BreachedDefenderBonus + Entrench(entry.kingdom, entry.corps) * BreachedEntrench
                                                : DefenderBonus + Entrench(entry.kingdom, entry.corps)) *
                                            MusterSystem.DefenseFactor(entry.kingdom, attacker)) * remnant;
        float militia = present.Count == 0
            ? Militia(city, attacker) * (breach ? BreachedMilitia : 1f) * NativeDefenseSystem.CombatFactor(owner, attacker, city)
            : 0f;
        defend += militia;
        // 城主的私兵守自己的城(见 FrontSystem.Household)；记账、战报与团练一并算
        float household = Household(city, attacker, present.Count == 0 || atSeat && !relief);
        defend += household * FeudalServiceRules.Config.guard_power;
        militia += household;
        // 关城守御：攻方军团够得着的地(同 Advance 挑的)里有关城那一片的，守方按等级加成；红夷大炮破城时只剩一半
        // (见 RuralSettlementSystem.FortFactor)
        float fort = 1f;
        foreach (TileZone target in AttackZones(attacker, city, spearheads))
            if (Beside(spearheads, target)) fort = Mathf.Max(fort, RuralSettlementSystem.FortFactor(city, target));
        if (fort > 1f) defend *= breach ? 1f + (fort - 1f) * 0.5f : fort;
        // 世家坞堡：郡望之城守势加成，破城时只剩一半(见 GentrySystem.Fortress)
        float manor = GentrySystem.FortressFactor(city);
        if (manor > 1f) defend *= breach ? 1f + (manor - 1f) * 0.5f : manor;
        // 城中粮尽，守势逐月减弱(见 FrontSystem.Siege)
        defend *= SiegeDefence(city) * ThemeSystem.DefenceFactor(city);
        // 接战正面：人多的一边铺不开，多出来的只当后备(见 BattleRules.Front)
        float attackMen = attackers.Sum(entry => entry.corps.strength), holdMen = holders.Sum(entry => entry.corps.strength);
        float attackFront = BattleRules.Config.Front(attackMen, holdMen, field), holdFront = BattleRules.Config.Front(holdMen, attackMen, field);
        attack *= BattleRules.Config.FrontPower(attackFront);
        defend *= BattleRules.Config.FrontPower(holdFront);
        // 掂量胜算：手里有计可用的把计策的指望算进去；打不过就退开(见 FrontSystem.Prudence、FrontSystem.Stratagem)
        Stratagem attackPlan = contested ? Scheme(city, attackers, holders, true, field, atSeat && !relief) : null;
        Stratagem holdPlan = contested ? Scheme(city, holders, attackers, false, field, atSeat && !relief) : null;
        if (contested && Declines(city, attacker, attackers, holders, attack, defend, attackPlan?.Hope ?? 1f, landing, field)) return;
        float ratio = attack + defend <= 0f ? 0.5f : attack / (attack + defend);
        // 两边都有站得住的军就是一场会战，打完再推进(见 FrontSystem.Engagements)
        Engagement stand = Engage(city, battleZone, attackers, present, now);
        // 守军都退在城里、还没打到城下：这个月没有仗打，攻方只管收城外的地
        Engagement battle = holders.Count > 0 ? stand : null;
        // 没有仗打、脚边又没有能推进的地：换个地方下手(见 Reposition)
        bool idle = battle == null && aim == null;
        if (idle && stand != null) Reposition(city, attacker, attackers);
        // 守方野战没指望：退进城里、退守险地，这个月不打(见 FrontSystem.Prudence)
        if (!atSeat && FallsBack(city, battle, holders, ratio, holdPlan?.Hope ?? 1f, relief)) return;
        // 用计：成了战力大涨、对面大乱，识破了自己吃亏
        Kingdom holdLead = holders.Count > 0 ? holders.OrderByDescending(entry => entry.corps.strength).First().kingdom : owner;
        Play(attackPlan, city, holders, holdLead);
        Play(holdPlan, city, attackers, attacker);
        float attackByPlan = (attackPlan?.Power ?? 1f) * (holdPlan?.FoePower ?? 1f), holdByPlan = (holdPlan?.Power ?? 1f) * (attackPlan?.FoePower ?? 1f);
        attack *= attackByPlan;
        defend *= holdByPlan;
        ratio = GeneralshipRules.Share(attack, defend);
        if (battle == null && stand != null) stand.Months = 0;
        if (holders.Count == 0) Undefended.Add(city.id);
        else Undefended.Remove(city.id);
        // 援军还在城外时先打援军，城下的强攻、围困都放着
        bool core = atSeat && !relief, storm = false, invest = false;
        float open = ratio, stormOdds = -1f, wall = 1f;
        if (core)
        {
            // 城防看城墙厚薄、毁了几成；攻方每月接着毁(见 FrontSystem.Garrison)
            wall = WallFactor(city);
            float walls = defend * wall;
            Batter(city, attackers);
            float stormRatio = attack + walls <= 0f ? 0.5f : attack / (attack + walls);
            stormOdds = stormRatio;
            invest = Invests(city, attacker, stormRatio, open, breach, spearheads, holders);
            storm = !invest && (battle == null || open > 1f - BattleRules.Config.decisive);
            if (battle != null) battle.Storming = storm ? battle.Storming + 1 : 0;
            if (storm)
            {
                defend = walls;
                ratio = stormRatio;
            }
        }
        else Investing.Remove(city.id);
        if (walled) LogWall(city, attacker, owner, breach, fort, ratio);
        // 界面看的胜算拆账与折损(只记，不影响结算)
        BattleAccount account = AccountOf(attackers, holders, militia, breach, landing, walled, vanguard, storm ? wall : 1f, ground.Attack, field,
            BattleRules.Config.FrontPower(attackFront), BattleRules.Config.FrontPower(holdFront),
            (fort > 1f ? breach ? 1f + (fort - 1f) * 0.5f : fort : 1f) * (manor > 1f ? breach ? 1f + (manor - 1f) * 0.5f : manor : 1f), SiegeDefence(city) * ThemeSystem.DefenceFactor(city), attackByPlan, holdByPlan, attack, defend);
        List<float> attackOrgs = attackers.Select(entry => entry.corps.org).ToList(), holdOrgs = holders.Select(entry => entry.corps.org).ToList();
        // 校验平衡用：一方是游牧或阿拉伯政体时记一行战况分解(交战前的兵力，限频，见 WarBalanceDiagnostics)
        WarBalanceDiagnostics.Battle(city, attacker, owner, attackers, holders, terrain, ground.Attack, landing, breach, remnant,
            militia, fort, attack, defend, ratio);
        // 伤亡与组织度
        float attackStrength = attackers.Sum(entry => entry.corps.strength);
        float holdStrength = holders.Sum(entry => entry.corps.strength);
        WarCampaigns.Before(attackers, holders);
        // 账面载具按本月伤亡比例折损
        // 打法：各军自己的伤亡增减，对面的伤亡随这一边的打法增减；诱敌得手的另折对面的组织度
        float byAttackers = CorpsTactics.FoeLoss(attackers.Select(entry => entry.corps)), byHolders = CorpsTactics.FoeLoss(holders.Select(entry => entry.corps));
        float routHolders = CorpsTactics.Rout(attackers.Select(entry => entry.corps), ratio), routAttackers = CorpsTactics.Rout(holders.Select(entry => entry.corps), 1f - ratio);
        // 计策得手的另乱对面阵脚、多杀伤；败了自己多折
        routHolders += attackPlan?.FoeOrg ?? 0f;
        routAttackers += holdPlan?.FoeOrg ?? 0f;
        byAttackers *= (attackPlan?.FoeLoss ?? 1f) * (holdPlan?.OwnLoss ?? 1f);
        byHolders *= (holdPlan?.FoeLoss ?? 1f) * (attackPlan?.OwnLoss ?? 1f);
        // 只有上了阵的受折损
        float attackLoss = CasualtyRate * (1f - ratio) * (defend > 0f ? 1f : 0.2f) * byHolders * attackFront, holdLoss = CasualtyRate * ratio * byAttackers * holdFront;
        // 围而不攻：伤亡、组织度都耗得慢
        float orgPace = 1f;
        if (invest)
        {
            attackLoss *= SiegeRules.Config.invest_loss;
            holdLoss *= SiegeRules.Config.invest_loss;
            orgPace = SiegeRules.Config.invest_org;
        }
        foreach (Kingdom side in attackers.Select(entry => entry.kingdom).Distinct())
            Compatibility.WarBoxCompatibility.LoseVehicles(side, attackLoss);
        foreach (Kingdom side in holders.Select(entry => entry.kingdom).Distinct())
            Compatibility.WarBoxCompatibility.LoseVehicles(side, holdLoss);
        foreach (var entry in attackers)
        {
            // 先锋营是敢死之士，伤亡加倍
            CorpsSystem.BattleLosses(entry.kingdom, entry.corps, entry.corps.strength * attackLoss * CorpsTactics.OwnLoss(entry.corps) *
                                                (entry.corps.vanguard ? VanguardLoss : 1f), ratio);
            if (!idle) entry.corps.org = Mathf.Max(0f, entry.corps.org - (8f + 20f * (1f - ratio) + ground.AttackerOrg + routAttackers) * orgPace * BattleRules.FrontTire(attackFront) * CorpsVeterancy.OrgLossFactor(entry.corps) * RegularArmy.OrgLossFactor(entry.corps));
            CorpsVeterancy.Gain(entry.kingdom, entry.corps, ratio);
            EngagedNow.Add(entry.corps.id);
        }
        foreach (var entry in holders)
        {
            CorpsSystem.BattleLosses(entry.kingdom, entry.corps, entry.corps.strength * holdLoss * CorpsTactics.OwnLoss(entry.corps), 1f - ratio);
            entry.corps.org = Mathf.Max(0f, entry.corps.org - (6f + 20f * ratio + ground.DefenderOrg + (vanguard ? VanguardHarass : 0f) + routHolders) * orgPace * BattleRules.FrontTire(holdFront) *
                                                CorpsVeterancy.OrgLossFactor(entry.corps) * RegularArmy.OrgLossFactor(entry.corps));
            CorpsVeterancy.Gain(entry.kingdom, entry.corps, 1f - ratio);
            EngagedNow.Add(entry.corps.id);
        }
        float guardLost = HouseholdLoses(city, attacker, household, holdLoss);
        var month = new BattleMonth(attackStrength - attackers.Sum(entry => entry.corps.strength), holdStrength - holders.Sum(entry => entry.corps.strength) + guardLost, ratio);
        int attackBreak = MonthsLeft(attackers, attackOrgs), holdBreak = MonthsLeft(holders, holdOrgs);
        if (battle != null)
        {
            battle.LostAttack += month.Attack;
            battle.LostDefend += month.Defend;
        }
        bool standing = holders.Any(entry => Stands(entry.corps));
        // 这个月的结果：1 攻方胜、-1 守方胜、0 相持。会战没分出胜负前都算相持；围困着的不判，只在一边撑不住时了结
        int verdict;
        if (battle != null)
        {
            bool attackersStand = attackers.Any(entry => Stands(entry.corps));
            // 退守城里的不因为围久了就弃城：等粮尽、墙破
            verdict = invest && attackersStand && standing && (BattleRules.Config.use_garrison || battle.Months < BattleRules.Config.max_months) ? 0
                : BattleRules.Config.Verdict(ratio, attackersStand, standing, storm ? battle.Storming : battle.Months);
        }
        else verdict = ratio >= 0.55f ? 1 : ratio <= 0.4f && standing ? -1 : 0;
        // 围着城、城外已没有地可拿：只是耗着，不算得胜
        if (battle == null && invest && verdict > 0 && AdvanceTarget(city, attacker, spearheads, true) == null) verdict = 0;
        int months = battle?.Months ?? 0;
        if (battle != null && verdict != 0)
        {
            float chased = Settle(battle, city, verdict > 0 ? attacker : owner, verdict > 0 ? owner : attacker, verdict > 0 ? holders : attackers, verdict > 0 ? attackers : holders, account, verdict > 0, storm, field);
            month = verdict > 0 ? new BattleMonth(month.Attack, month.Defend + chased, ratio) : new BattleMonth(month.Attack + chased, month.Defend, ratio);
            standing = verdict < 0;
            // 统一战争里会战得胜：积弊消、正统长(见 UnifyMerit)
            UnifyMerit.OnBattle(verdict > 0 ? attacker : owner, verdict > 0 ? owner : attacker);
        }
        // 记功、统领下场按结果算：相持的月份不算谁得胜
        float outcome = battle == null ? ratio : verdict > 0 ? Mathf.Max(ratio, 0.55f) : verdict < 0 ? Mathf.Min(ratio, 0.4f) : 0.5f;
        // 城池只有强攻打赢了才进得去；在这之前只拿城外的地
        bool outskirts = !storm;
        // 战功：两边的伤亡记成对方的歼敌，赢的一边记会战得胜(见 WarMerit)
        WarMerit.OnBattle(attacker, owner, attackers, holders, attackStrength * attackLoss, holdStrength * holdLoss, outcome, standing);
        int taken = 0;
        if (verdict > 0 && SmoothActive)
        {
            // 平滑国界：逐格推进，每月两块地(见 FrontSystem.Smooth)
            if (ground.MaxAdvance > 0)
                SmoothWon(city, attacker, attackers, outskirts, retake: false);
        }
        else if (verdict > 0)
        {
            // 开国雄主、正统高的帝国打一般国家，一月可多下几块地(见 PushFactor)；隔城墙攻坚推得慢、最多少下一块(见 FrontSystem.Wall)
            float pace = PushFactor(attacker, owner) * PursuitPace(city.id, attacker) * (walled ? WallPaceFactor(breach) : 1f);
            int maxAdvance = walled ? WallMaxAdvance(ground.MaxAdvance, breach) : ground.MaxAdvance;
            int zones = Mathf.Min(maxAdvance, Mathf.FloorToInt(pace) + (UnityEngine.Random.value < pace - Mathf.Floor(pace) ? 1 : 0));
            taken = Advance(city, attacker, zones, outskirts,
                attackers.Where(entry => entry.kingdom == attacker).Select(entry => entry.corps).ToList());
            if (city.kingdom != owner)
            {
                Log(attacker, string.Format(LM.Get("corps_log_city_taken"), city.GetCityName(), attacker.GetKingdomName()));
                Log(owner, string.Format(LM.Get("corps_log_city_lost"), city.GetCityName(), attacker.GetKingdomName()));
            }
        }
        else if (verdict < 0)
        {
            Kingdom lead = holders.OrderByDescending(entry => entry.corps.strength).First().kingdom;
            if (SmoothActive)
                SmoothWon(city, lead, holders, false, retake: true);
            else Retake(city, lead, 1, holders.Select(entry => entry.corps));
        }
        else if (SmoothActive) SmoothHold(city);
        // 城在这一仗里易手：记破城之功(见 WarMerit)
        if (city.kingdom != owner && city.kingdom != null) WarMerit.OnCityTaken(city, city.kingdom, owner);
        List<BattleMonth> history = HistoryOf(city, attacker, months, month);
        Record(city, attacker, owner, ratio, attackStrength, holdStrength + militia, taken, World.world.getCurWorldTime(), terrain, walled, breach, landing,
            battleZone);
        // 战役档案：照抄这个月的兵力、折损与胜负(见 WarCampaigns)
        WarCampaigns.Month(city, attacker, owner, attackers, holders, militia, battle != null, core, verdict, field);
        if (Battles.TryGetValue(city.id, out BattleView view))
        {
            view.attack_corps = attackers.Count;
            view.defend_corps = holders.Count;
            view.months = months;
            view.storm = storm;
            view.invest = invest;
            view.account = account;
            view.history = history;
            view.attack_break = attackBreak;
            view.defend_break = holdBreak;
            view.storm_ratio = stormOdds;
            view.city_food = core ? _cityFood : -1f;
            view.attack_front = attackFront;
            view.defend_front = holdFront;
            view.wall_left = core ? WallLeft(city) : -1f;
            view.shut_men = shutMen;
            view.household = household;
            view.relief = relief;
        }
        // 以少胜多(诊断)：兵力不到对面六成还赢
        if (battle != null && (verdict > 0 && attackStrength < holdStrength * 0.6f || verdict < 0 && holdStrength < attackStrength * 0.6f)) Upsets++;
        // 各将领的功过，战后论功行赏、问责(见 WarHonors)；要在统领阵亡、被俘之前记
        if (verdict != 0) WarHonors.OnBattle(attacker, owner, attackers, holders, verdict, attackStrength, holdStrength + militia, city.kingdom != owner);
        // 大败、溃散一方的统领：阵亡、被俘、突围(见 BattleDrama)
        BattleDrama.AfterBattle(city, attackers, holders, outcome);
        // 名将名臣：赢的一方的军团统领、战争统帅记战功(见 FamousTalentSystem)
        if (verdict > 0)
            FamousTalentSystem.OnBattle(attackers.Where(entry => entry.kingdom == attacker), city.GetCityName(),
                attackStrength, holdStrength + militia, city.kingdom != owner, false);
        else if (verdict < 0)
            FamousTalentSystem.OnBattle(holders, city.GetCityName(), holdStrength, attackStrength, false, true);
    }

    // 攻方下一块要推进的地(与 Advance 的挑法一致)：交战地形按它
    // 推进加速：开国雄主(含中兴雄主) ×2；开国、中兴之君在位的帝国(核心或成员)打不属于任何帝国的一般国家，
    // 正统越高推得越快——正统 50 起算，100 时三倍，前提是军饷发足(欠饷一成半以上不算)。两者取大，最快三倍
    private const float ImperialPushMax = 3f, ImperialPushFloor = 50f;

    // 兵败如山倒的对手再快一倍(见 FrontCollapse)
    private static float PushFactor(Kingdom side, Kingdom opponent) =>
        BasePushFactor(side, opponent) * FrontCollapse.PushFactor(side, opponent);

    private static float BasePushFactor(Kingdom side, Kingdom opponent)
    {
        // 统一者打天下里的别家：快一半，统一十年后加倍(见 UnificationSystem)
        float factor = (RulerTraitSystem.FounderReigns(side) ? 2f : 1f) * UnificationSystem.PushFactor(side, opponent);
        EmpireCraft.Scripts.Layer.Empire empire = side?.GetEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived() || opponent?.data == null || opponent.isRekt() ||
            opponent.IsInEmpire() || !RulerTraitSystem.HeroicReign(side) || !CorpsSystem.WellPaid(side)) return factor;
        float rise = Mathf.Clamp01((empire.Legitimacy - ImperialPushFloor) / (100f - ImperialPushFloor));
        return Mathf.Max(factor, 1f + (ImperialPushMax - 1f) * rise);
    }

    // 先挑攻方军团挨着的(Advance 只推这些)，城池放后，不隔城墙的在先(见 FrontSystem.Wall)
    private static TileZone FrontZone(City city, Kingdom attacker, List<CorpsData> spearheads)
    {
        List<TileZone> targets = AttackZones(attacker, city, spearheads);
        TileZone center = city.getTile()?.zone;
        return targets.OrderBy(candidate => spearheads == null || Beside(spearheads, candidate) ? 0 : 1)
            .ThenBy(candidate => candidate == center ? 1 : 0)
            .ThenBy(candidate => WallBetween(attacker, candidate, spearheads) ? 1 : 0)
            .ThenByDescending(FlankOrder)
            .ThenByDescending(candidate => (candidate.neighbours ?? Array.Empty<TileZone>())
                .Count(neighbour => Friendly(attacker, Controller(neighbour)))).FirstOrDefault() ?? center;
    }

    // 攻方占领紧挨着进攻军团的地块(部队没到的地方不推进)；占下后离它最近的进攻军团进驻。守军还在时留下城中最后一块
    private static int Advance(City city, Kingdom attacker, int count, bool defended, List<CorpsData> spearheads)
    {
        Kingdom owner = city.kingdom;
        int taken = 0;
        for (int i = 0; i < count && city.kingdom == owner; i++)
        {
            List<TileZone> targets = AttackZones(attacker, city, spearheads)
                .Where(candidate => Beside(spearheads, candidate)).ToList();
            if (targets.Count == 0) break;
            int remaining = CityDistricts.Count(city, zone => !Friendly(attacker, Controller(zone)) && !TerrainSystem.Impassable(zone));
            if (defended && remaining <= 1) break;
            TileZone center = city.getTile()?.zone;
            targets = Outskirts(city, attacker, targets, center, defended);
            if (targets.Count == 0) break;
            // 不隔城墙的先推(见 FrontSystem.Wall)
            TileZone zone = targets.OrderBy(candidate => CenterOrder(city, candidate, center, defended))
                .ThenBy(candidate => WallBetween(attacker, candidate, spearheads) ? 1 : 0)
                .ThenByDescending(FlankOrder)
                .ThenByDescending(candidate => (candidate.neighbours ?? Array.Empty<TileZone>())
                    .Count(neighbour => Friendly(attacker, Controller(neighbour)))).First();
            Kingdom occupier = Belligerent(attacker, owner);
            Kingdom current = city.GetTileZoneOccupier(zone);
            if (current != null && current != owner) city.RemoveOccupiedTileZone(current, zone);
            bool ok = city.AddOccupiedTileZone(occupier, zone, landing: true);
            if (!ok) break;
            taken++;
            // 这一片(村镇四周或城区)一并到手
            OccupyDistrict(city, attacker, owner, zone);
            CorpsData lead = spearheads.Where(corps => Reaches(CorpsSystem.Zone(corps), zone))
                .OrderBy(corps => CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), zone))
                .ThenByDescending(corps => corps.strength).FirstOrDefault();
            if (lead != null)
            {
                lead.zone_id = zone.id;
                lead.march_progress = 0f;
            }
        }
        SweepImpassable(city, attacker, owner);
        return taken;
    }

    // 地块紧挨着(或就是)其中一支军团的所在地，而且从那里翻得过去(见 Reaches)
    private static bool Beside(IEnumerable<CorpsData> corps, TileZone zone) =>
        zone != null && corps != null && corps.Any(entry => Reaches(CorpsSystem.Zone(entry), zone));

    // 军团从脚下这块地够得着 zone：就是这一块，或紧挨着(斜邻也算)而且两块的交界翻得过去。以前只量远近，
    // 隔着一道山脊的军团也算"挨着"，对面的地照样占下、军团还直接挪过去(群友 2026-12-20 "军团在山脉对面也能占领版图")。
    // 交界怎么算翻得过去同行军寻路(见 TerrainSystem.Crossable：城心那一块、路线跨过的交界总能进)
    internal static bool Reaches(TileZone at, TileZone zone) =>
        at != null && zone != null && CorpsSystem.ZoneDistance(at, zone) <= 1f && TerrainSystem.Crossable(at, zone);

    // 挑推进的地块：守军还在时城池(城区那片)放到最后，守军溃散后先取城池
    private static int CenterOrder(City city, TileZone candidate, TileZone center, bool defended) =>
        !CityDistricts.SameDistrict(city, candidate, center) ? 1 : defended ? 2 : 0;

    // 守军还在、城外还有别的片没打下：城区那片(主城池)先不打，只打城外
    private static List<TileZone> Outskirts(City city, Kingdom attacker, List<TileZone> targets, TileZone center, bool defended)
    {
        if (!defended || center == null) return targets;
        bool outsideLeft = city.zones.Any(zone => zone != null && !Friendly(attacker, Controller(zone)) &&
                                                  !TerrainSystem.Impassable(zone) && !CityDistricts.SameDistrict(city, zone, center));
        return outsideLeft ? targets.Where(zone => !CityDistricts.SameDistrict(city, zone, center)).ToList() : targets;
    }

    // 拿下一块地：它那一片里还不归攻方的地块一并占下(平滑国界下直接翻过去)
    private static void OccupyDistrict(City city, Kingdom attacker, Kingdom owner, TileZone taken)
    {
        Kingdom occupier = Belligerent(attacker, owner);
        foreach (TileZone part in CityDistricts.ZonesOf(city, taken))
        {
            if (part == taken || city.kingdom != owner || Friendly(attacker, Controller(part))) continue;
            Kingdom current = city.GetTileZoneOccupier(part);
            if (current != null && current != owner) city.RemoveOccupiedTileZone(current, part);
            if (city.AddOccupiedTileZone(occupier, part, landing: true) && SmoothActive) SmoothBorders.Settle(part);
        }
    }

    // 收复一块地：它那一片里被敌军占着的一并收回；free(没有攻方来争、不打仗收复)时攻方军团看守着的不收(见 Guarded)
    private static void RetakeDistrict(City city, Kingdom side, TileZone retaken, bool free = false)
    {
        foreach (TileZone part in CityDistricts.ZonesOf(city, retaken))
        {
            if (part == retaken || !(city.GetTileZoneOccupier(part) is Kingdom occupier) || !Hostile(side, occupier)) continue;
            if (free && Guarded(side, part)) continue;
            if (city.RemoveOccupiedTileZone(occupier, part) && SmoothActive) SmoothBorders.Settle(part);
        }
    }

    // 占下一块地(CityExtension.AddOccupiedTileZone 每次都调)：是主城池(城区那片，没有村镇的城就是城心那块)就举城投降
    [ThreadStatic] private static bool _surrendering;

    public static void OnZoneTaken(City city, Kingdom occupier, TileZone zone)
    {
        Kingdom owner = city?.kingdom;
        if (_surrendering || owner == null || zone == null || !Hostile(occupier, owner)) return;
        if (!CityDistricts.SameDistrict(city, zone, city.getTile()?.zone)) return;
        Surrender(city, occupier, owner);
    }

    // 主城池陷落：整个行政区投降，余下的地块(连同各村镇)一并归攻方(平滑国界下各块直接翻过去)
    private static void Surrender(City city, Kingdom attacker, Kingdom owner)
    {
        if (city?.zones == null || city.kingdom != owner || _surrendering) return;
        // 守城统领殉国、被俘或出走(见 BattleDrama)
        BattleDrama.CityFell(city, attacker, owner);
        Kingdom occupier = Belligerent(attacker, owner);
        // 举城投降：城外的镇村不遭兵火
        bool sparing = RuralSettlementSystem.Sparing;
        RuralSettlementSystem.Sparing = true;
        _surrendering = true;
        try
        {
            foreach (TileZone zone in city.zones.Where(zone => zone != null && !Friendly(attacker, Controller(zone))).ToList())
            {
                if (city.kingdom != owner) break;
                Kingdom current = city.GetTileZoneOccupier(zone);
                if (current != null && current != owner) city.RemoveOccupiedTileZone(current, zone);
                // 个别地块占不下(盟军占着等)就跳过，接着收余下的
                if (city.AddOccupiedTileZone(occupier, zone, landing: true) && SmoothActive) SmoothBorders.Settle(zone);
            }
        }
        finally
        {
            _surrendering = false;
            RuralSettlementSystem.Sparing = sparing;
        }
    }

    // 城里能走到的地都占了，剩下的高山随城陷落(军团进不去，否则这座城永远打不下)
    private static void SweepImpassable(City city, Kingdom attacker, Kingdom owner)
    {
        if (city.kingdom != owner || city.zones == null) return;
        var rest = city.zones.Where(zone => zone != null && !Friendly(attacker, Controller(zone))).ToList();
        if (rest.Count == 0 || rest.Any(zone => !TerrainSystem.Impassable(zone))) return;
        Kingdom occupier = Belligerent(attacker, owner);
        foreach (TileZone zone in rest)
        {
            if (city.kingdom != owner) break;
            Kingdom current = city.GetTileZoneOccupier(zone);
            if (current != null && current != owner) city.RemoveOccupiedTileZone(current, zone);
            if (!city.AddOccupiedTileZone(occupier, zone, landing: true)) break;
        }
    }

    // 守方(或收复的一方)夺回本城被敌军占去、与己方相连、紧挨着己方军团的地块
    // free：没有攻方来争、不打仗收复(攻方军团看守着的地不收，见 Guarded)
    private static int Retake(City city, Kingdom side, int count, IEnumerable<CorpsData> near, bool free = false)
    {
        int retaken = 0;
        List<CorpsData> troops = near?.ToList() ?? new List<CorpsData>();
        for (int i = 0; i < count; i++)
        {
            TileZone zone = city.zones?.FirstOrDefault(candidate => candidate != null &&
                city.GetTileZoneOccupier(candidate) is Kingdom occupier && Hostile(side, occupier) &&
                Beside(troops, candidate) && (!free || !Guarded(side, candidate)) &&
                (candidate.neighbours ?? Array.Empty<TileZone>()).Any(neighbour => Friendly(side, Controller(neighbour))));
            if (zone == null) break;
            if (!city.RemoveOccupiedTileZone(city.GetTileZoneOccupier(zone), zone)) break;
            retaken++;
            // 这一片一并收回
            RetakeDistrict(city, side, zone, free);
        }
        return retaken;
    }

    // landing：渡海登陆的一仗，标记画在攻方抢滩的那块地(at，见 FrontZone)；不然画在攻方能下手的第一块地
    private static void Record(City city, Kingdom attacker, Kingdom defender, float ratio, float attack, float defend,
        int taken, double now, FrontTerrain terrain = FrontTerrain.Plains, bool wall = false, bool breach = false,
        bool landing = false, TileZone at = null)
    {
        TileZone marker = (landing ? at : null) ?? TargetZones(attacker, city).FirstOrDefault() ?? at ?? city.getTile()?.zone;
        Battles[city.id] = new BattleView
        {
            city_id = city.id, zone_id = marker?.id ?? -1, ratio = ratio, attack = attack, defend = defend,
            attacker_id = attacker?.id ?? -1L, defender_id = defender?.id ?? -1L, taken = taken, time = now,
            terrain = terrain, wall = wall, wall_breach = wall && breach, landing = landing
        };
    }

    #endregion

    #region 纪事

    public static void Log(Kingdom kingdom, string text)
    {
        if (kingdom == null || string.IsNullOrEmpty(text) || World.world == null) return;
        if (!Logs.TryGetValue(kingdom.id, out var list)) Logs[kingdom.id] = list = new List<(double, string)>();
        list.Insert(0, (World.world.getCurWorldTime(), text));
        if (list.Count > 24) list.RemoveRange(24, list.Count - 24);
    }

    public static IReadOnlyList<(double time, string text)> LogOf(Kingdom kingdom) =>
        kingdom != null && Logs.TryGetValue(kingdom.id, out var list) ? list : Array.Empty<(double, string)>();

    #endregion

    #region 地图：交战地块边界

    private static readonly List<(TileZone a, TileZone b)> _contested = new();
    private static int _contestedAt = -1;

    // 交战双方控制区相接的地块边(画战线用)，每秒最多重算一次
    public static IReadOnlyList<(TileZone a, TileZone b)> ContestedEdges()
    {
        int second = Mathf.FloorToInt(Time.unscaledTime);
        if (_contestedAt == second) return _contested;
        _contestedAt = second;
        _contested.Clear();
        if (!CorpsSystem.Enabled || World.world?.cities == null) return _contested;
        foreach (City city in World.world.cities)
        {
            if (city?.data == null || city.isRekt() || city.zones == null || city.kingdom == null) continue;
            if (!city.kingdom.hasEnemies() && !Realm(city.kingdom).hasEnemies()) continue;
            foreach (TileZone zone in city.zones)
            {
                Kingdom controller = Controller(zone);
                if (controller == null) continue;
                // 交战的两块地都属于参战国的城，只看右、上两个方向，每条边记一次
                foreach (TileZone neighbour in new[] { zone.zone_right, zone.zone_up })
                {
                    if (neighbour == null) continue;
                    Kingdom other = Controller(neighbour);
                    // 隔着过不去的无人区接不上火，不画
                    if (other != null && Hostile(controller, other) && WildernessPassage.Passable(neighbour, controller) &&
                        WildernessPassage.Passable(zone, other)) _contested.Add((zone, neighbour));
                }
            }
        }
        return _contested;
    }

    #endregion
}
