using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 路网与航线(模拟的，不实际铺在地上)。
//   · 陆路规划：同一片陆地上相邻的城之间规划干道(游牧营地不修路，见 CityStyleSystem.Roadless；林地只修最低一档，
//     见 GradeCap)，但不是两两都通——
//       - 两城之间另有一座城比它们彼此都近(A 到 C、C 到 B 都比 A 到 B 近)，就经那座城走，不另规划直路；
//       - 先按地块寻路定走廊：绕开高山(六成以上是山的地块不走)与海面，山地、沼泽、丛林代价高，过河代价更高(架桥)，
//         已有的路代价低——所以路沿平地、谷地走，彼此并成干线网；地形代价是直线距离几倍(RoadPlan.terrain / straight)
//         决定要什么等级才修得通；
//       - 再在走廊(路线经过的地块及其一圈)里按格子寻路：山、高峰、原版城墙的格子一律不走，丘陵可以走(代价加倍)，
//         过河过湖算架桥(代价高，画成桥)，已有的路便宜；城墙是一格宽的线，横在走廊里绕不过去时把走廊放宽到三圈再找，
//         还绕不过(山挡住、城被墙围死)的不修；城墙上筑了关城的，路从关门过墙(见 WallGateSystem)；斜接的城墙缝钻不过去；
//         城池全图筑了城墙的城从城门进出，城门离走廊远的把两头城的地全算进走廊再找(见 CityPlanWorks)；
//     规划好的路要各国出钱修、每年出钱养(见 RoadBuildingSystem)，修通的路才画出来、才能走；
//   · 小径(用户 2026-11-04 转群友"保证雨林未开发完时，军团能够从 A 城走到 B 城，不至于打了整整 10 年的静坐战"，
//     问答定"规划路线算小径，只放军队")：以前只规划地块相接的邻城，隔着无人区的两城没有路线，主干道其实穿不过去
//     (三国剧本 90 年存档：法理相邻却不接壤的 429 对城，只有 1 对修通)。现在只隔着无人区的两城(见 WildernessNeighbours)也规划，
//     游牧营地连着的路线也规划，只是修不了(GradeCap 为 0)；规划出来的路线不修也能走，见 IsTrail、Spans，修通了才走得快
//     (路外行军打折照旧，见 CorpsSystem.FindPath)；修不出路的高山绝路没有路线，照旧挡着。
//     村镇的土路(UrbanFabric.PlaceTrails)不算：那是平面图的画法，按镜头缓存、每城各画各的，不能当通行规则。
//     行军(见 CorpsSystem)：寻路时路上的地块代价低、路外按兵种加价，路外行军按兵种打折(见 CorpsArmSystem.OffRoad)；城心也算有路。
//   · 海路：港口城之间的航线——每座港口连最近的两座港口，另连一座别的陆地上最近的港口。按地块在海面上寻路，
//     绕开陆地，近岸与海峡代价高，已有的航线代价低，彼此并成航线网；
//     运兵船与舰队出海都按同样的代价寻路(见 SeaPath)，所以尽量沿航线走。
//   · 画出来：陆路把格子路线拉直成几段(拉直的线不能压到山、不能比原路贵)，再削角平滑两遍，平滑后压到山格就不平滑；
//     海路是航线经过的地块中心各偏开一两格(按地块散列，路线稳定)再削角平滑；
//     陆路是实线(过水处是桥)，海路隔几格断开成虚线(纯净地图见 RoadOverlay；运兵的航线见 CorpsMapRenderer)。
// 每条路线算一次就缓存，过期才重算；要算的排队，每帧只花一两毫秒(见 StepJobs)，不会卡顿。
public static class RoadNetwork
{
    // 没修的路线过 StaleSeconds 才重新找路(已有的路变了，路线可能更顺)；以前三分钟，大图上后台一直在重算，
    // 一条路两回格子寻路就几十上百毫秒(性能日志"路网·结算"每帧近 6 毫秒)
    private const float TickSeconds = 1f, ScanSeconds = 5f, StaleSeconds = 1200f, PortSeconds = 30f;
    // 每帧补算路线最多花几毫秒(至少算一条)；寻路最多展开几块
    private const double JobMs = 2d;
    private const int MaxSearch = 5000;
    private const float RoadCost = 0.6f, RoughCost = 3f, RiverCost = 4f, CoastCost = 3f, HarbourCost = 2f;
    // 格子寻路：丘陵、过水(桥)每格的代价；最多展开几格；拉直时一段最长几格；地块里山格占几成以上整块不走
    private const float HillTileCost = 2f, BridgeTileCost = 6f;
    private const int MaxTileSearch = 40000, MaxPull = 16;
    private const float MountainZoneShare = 0.6f;
    // 走廊绕不过去(城墙横在中间)时放宽到几圈地块
    private const int WideCorridor = 3;
    // 港口连几座最近的港口；航线最长几个地块；绕得比直线远太多(隔着整片大陆)的不连
    private const int LaneNeighbours = 2, LaneMaxZones = 72;
    private const float LaneDetour = 2.5f;
    // 海路虚线：每段几格画、几格空
    private const int DashOn = 3, DashOff = 2;
    // 小径变了至多几秒收一回
    private const float TrailSeconds = 5f;

    // 一条路线(陆路或海路)：经过的地块、落到的格子；陆路另记地形代价与直线距离(地块)、两头的城(id 小的在前；航线不记)
    public sealed class RoadPlan
    {
        public float at;
        public float terrain, straight;
        public (long, long) cities = (-1L, -1L);
        public readonly List<int> zones = new();
        public readonly List<int> tiles = new();
        // 按格找路时跨过的相邻两块地(见 EdgeKey、Spans)
        public readonly List<long> edges = new();
        // 落格用的那条折线(格坐标)：陆路是拉直、削角后的(压山退回拉直的、再不行是原路)，航线是平滑过的。
        // 近景的精细路网照它画小径、航线(见 RoadFineOverlay)
        public readonly List<Vector2> line = new();

        // 这个等级的路修得通吗(地形代价不超过直线距离的几倍，见 RoadBuildingSystem.DetourLimit)；
        // 超过两头城市风格允许的等级(林地只修土路，见 GradeCap)的也修不了
        public bool Buildable(int grade) => zones.Count > 0 && grade <= GradeCap(cities) &&
                                            terrain <= Mathf.Max(1f, straight) * RoadBuildingSystem.DetourLimit(grade);
    }

    // 一条路最高修到几等：两头城市风格的上限取小(用户 2026-10-21 选林地"只修最低一档的路"，见 CityStyleSystem.RoadGradeCap)。
    // 按眼下的风格现算，城改建了风格、已修的路不重新规划也认得出；没记两头的(航线)不限
    public static int GradeCap((long, long) key)
    {
        if (key.Item1 < 0 || key.Item2 < 0 || World.world?.cities == null) return RoadBuildingSystem.MaxGrade;
        City first = World.world.cities.get(key.Item1), second = World.world.cities.get(key.Item2);
        // 游牧营地不修路：连着它的路线只当小径(见类头)
        if (CityStyleSystem.Roadless(first) || CityStyleSystem.Roadless(second)) return 0;
        return Math.Min(CityStyleSystem.RoadGradeCap(first), CityStyleSystem.RoadGradeCap(second));
    }

    private static readonly Dictionary<(long, long), RoadPlan> Roads = new(), Lanes = new();
    private static readonly HashSet<int> LaneZones = new(), LaneTiles = new();
    // 收好的路格(见 CollectRoads)：两套轮换——新的在备用那套里分帧收，收完整套换上，中途别处读到的一直是完整的旧表
    private static RoadSet _set = new(), _spare = new();
    private static HashSet<int> RoadZones => _set.Zones;
    private static HashSet<int> RoadTiles => _set.Tiles;
    private static HashSet<int> BuildingTiles => _set.Building;
    private static Dictionary<int, int> TileGrades => _set.TileGrades;
    private static Dictionary<int, int> ZoneGrades => _set.ZoneGrades;
    private static readonly Dictionary<int, float> MountainShares = new();
    private static readonly List<City> PortCities = new();
    private static readonly List<City> LanePicks = new();
    // 小径：规划路线经过的地块、跨过的交界、虚线落到的格(见类头、CollectTrails)
    // 地块、交界两张表只换不改(重收时另建一份换上)：战线的后台线程正拿着旧的那份读(见 FrontSystem.Parallel)
    // 后台寻路拷一份用(见 FrontSystem.March)
    internal static HashSet<int> RoadZonesCopy() => new(RoadZones);

    internal static HashSet<int> TrailZones { get; private set; } = new();
    internal static HashSet<long> TrailEdges { get; private set; } = new(EmpireCraft.Scripts.HelperFunc.PackedKeyComparer.Instance);
    private static readonly HashSet<int> TrailTiles = new();
    private static float _nextTick, _nextPorts, _nextScan, _nextTrails, _nextCollect;
    // 分帧：这一帧做过一段了；这一秒还没看过修路月结到期没有；备用那套正在收
    private static int _stepFrame = -1;
    private static bool _checkMonth, _collecting;
    // 每帧至多做几毫秒
    internal const double StepMs = 3d;
    private static bool _dirty, _trailsDirty;
    private static object _world;

    // 路网每变一次加一(RoadOverlay 据此重画)
    public static int Version { get; private set; }

    // 修通的路(格 → 等级)、在修的路段、航线
    public static IReadOnlyDictionary<int, int> RoadTileGrades => TileGrades;
    public static IReadOnlyCollection<int> BuildingTileIds => BuildingTiles;
    public static IReadOnlyCollection<int> LaneTileIds => LaneTiles;
    public static IReadOnlyCollection<int> TrailTileIds => TrailTiles;

    // 陆路规划(两城 id，小的在前)；规划还有没算完的
    public static IReadOnlyDictionary<(long, long), RoadPlan> Plans => Roads;
    // 航线(港口两两，见 TickLanes)
    public static IReadOnlyCollection<RoadPlan> LanePlans => Lanes.Values;
    public static bool PlansComplete { get; private set; }
    // 修得了的路线都算完了(开局铺路等这个，不等小径，见 RoadBuildingSystem.SeedIfOldWorld)
    public static bool RoadPlansComplete { get; private set; }

    public static RoadPlan PlanOf((long, long) key) => Roads.TryGetValue(key, out RoadPlan plan) ? plan : null;

    public static void MarkDirty() => _dirty = true;

    // 高原外缘上关着的路线修通了：重收小径，整条放行
    private static readonly HashSet<(long, long)> ShutPlans = new();
    // 路荒了：外缘的口子跟着关
    internal static void TrailsStale() => _trailsDirty = true;

    public static void Opened((long, long) key)
    {
        if (ShutPlans.Contains(key)) _trailsDirty = true;
    }

    // 神力修了、画了路(见 RoadBuildingSystem.ConnectByPower、RoadPaintSystem)：当场重收路格、换版本号，不等下一秒的结算
    public static void RefreshNow()
    {
        if (World.world?.tiles_list == null) return;
        _dirty = _collecting = false;
        CollectRoads();
        Version++;
    }

    // 地形变了(图层城墙转换、还原)：路线全部重算(修了的路照旧保留，只是重新找路)
    public static void Replan()
    {
        Roads.Clear();
        ClearJobs();
        PlansComplete = RoadPlansComplete = false;
        _nextScan = 0f;
        _dirty = _trailsDirty = true;
    }

    // 一座城的城心挪了(迁城，见 CityRelocationSystem)：连着它的陆路、航线丢掉，照新城心重新找路——修了的路也重找，
    // 修路的等级、进度记在 RoadBuildingSystem 里不动；马上接着算(不等五秒一次的全量扫描)
    public static void ReplanCity(City city)
    {
        if (city?.data == null) return;
        long id = city.data.id;
        foreach (var key in Roads.Keys.Where(key => key.Item1 == id || key.Item2 == id).ToList()) Roads.Remove(key);
        foreach (var key in Lanes.Keys.Where(key => key.Item1 == id || key.Item2 == id).ToList()) Lanes.Remove(key);
        ClearJobs();
        PlansComplete = RoadPlansComplete = false;
        _nextTick = _nextScan = 0f;
        _dirty = _trailsDirty = true;
    }

    // 有路的地块：干道经过的，以及城心
    public static bool IsRoad(TileZone zone) =>
        zone != null && (RoadZones.Contains(zone.id) || zone.city?.data != null && zone.city.getTile()?.zone == zone);

    // 小径(见类头)：规划路线经过的地块，修没修都算。无人区里军队走得过去(见 WildernessPassage.Blocking)，地形上也进得去(见 TerrainSystem.Impassable)
    public static bool IsTrail(TileZone zone) => zone != null && TrailZones.Contains(zone.id);

    // 规划路线跨过这两块地的交界：按格走得过去，山脊上一格宽的缺口也算(见 TerrainSystem.Crossable)
    public static bool Spans(TileZone a, TileZone b) => a != null && b != null && TrailEdges.Contains(EdgeKey(a.id, b.id));

    internal static long EdgeKey(int a, int b) => a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a;

    // 地块上最好的路的等级(没有路为 0；城心按驿道算)
    public static int RoadGrade(TileZone zone)
    {
        if (zone == null) return 0;
        if (ZoneGrades.TryGetValue(zone.id, out int grade)) return grade;
        return zone.city?.data != null && zone.city.getTile()?.zone == zone ? 2 : 0;
    }

    public static void ResetWorldState()
    {
        Roads.Clear();
        Lanes.Clear();
        ClearJobs();
        _set.Clear();
        _spare.Clear();
        _collecting = _checkMonth = false;
        _nextCollect = 0f;
        ResetSearch();
        LaneZones.Clear();
        LaneTiles.Clear();
        MountainShares.Clear();
        PortCities.Clear();
        TrailZones = new HashSet<int>();
        TrailTiles.Clear();
        TrailEdges = new HashSet<long>(EmpireCraft.Scripts.HelperFunc.PackedKeyComparer.Instance);
        _trailsDirty = false;
        _nextTrails = 0f;
        PlansComplete = RoadPlansComplete = false;
        RoadBuildingSystem.ResetWorldState();
        _nextTick = _nextPorts = _nextScan = 0f;
        _world = null;
        Version++;
    }

    public static void Tick()
    {
        if (World.world?.cities == null || World.world.zone_calculator == null) return;
        if (!ReferenceEquals(_world, World.world))
        {
            ResetWorldState();
            _world = World.world;
        }
        // 一帧只做一段(以前扫描、月结、收路格挤在每秒那一帧里一口气做完，性能日志"路网·结算"每隔几秒就是一下 30~110 毫秒)
        if (_stepFrame == Time.frameCount) return;
        _stepFrame = Time.frameCount;
        float now = Time.unscaledTime;
        bool due = now >= _nextTick || _nextTick - now > TickSeconds;
        if (due)
        {
            _nextTick = now + TickSeconds;
            _checkMonth = true;
        }
        // 全量扫描(各城的路、规划、航线)每五秒一次，只列出要算的，找路排队分帧算(见 StepJobs)；排的算完了还缺的下一秒就再扫
        bool scan = due && (!PlansComplete && JobsPending == 0 || now >= _nextScan || _nextScan - now > ScanSeconds);
        // 小径变了：路线还没算完时隔几秒收一回(每回都要重算通行)
        bool trails = _trailsDirty && (PlansComplete || now >= _nextTrails || _nextTrails - now > TrailSeconds);
        // 路格至多每秒收一回
        bool collect = _collecting || _dirty && (now >= _nextCollect || _nextCollect - now > TickSeconds);
        if (!scan && !RoadBuildingSystem.Working && !_checkMonth && !trails && !collect && JobsPending == 0) return;
        using var timing = FrameProfiler.Measure("路网·结算");
        try
        {
            if (scan)
            {
                _nextScan = now + ScanSeconds;
                using (FrameProfiler.Measure("路网·修路名单")) RoadBuildingSystem.Refresh();
                using (FrameProfiler.Measure("路网·陆路扫描")) TickRoads(now);
                using (FrameProfiler.Measure("路网·航线扫描")) TickLanes(now);
                RoadBuildingSystem.SeedIfOldWorld();
                return;
            }
            if (_checkMonth || RoadBuildingSystem.Working)
            {
                _checkMonth = false;
                bool worked;
                using (FrameProfiler.Measure("路网·修路推进")) worked = RoadBuildingSystem.Tick();
                if (worked) return;
            }
            if (trails)
            {
                _trailsDirty = false;
                _nextTrails = now + TrailSeconds;
                using (FrameProfiler.Measure("路网·收小径")) CollectTrails();
                Version++;
                return;
            }
            if (!collect)
            {
                StepJobs(now);
                return;
            }
            using (FrameProfiler.Measure("路网·收路格"))
            {
                if (!_collecting)
                {
                    // 收的中途又变了的，_dirty 再记上，收完这回接着再收
                    _dirty = false;
                    _collecting = true;
                    _nextCollect = now + TickSeconds;
                    _spare.Begin();
                }
                if (!_spare.Step(StepMs)) return;
                _collecting = false;
                (_set, _spare) = (_spare, _set);
                Collect(Lanes, LaneZones, LaneTiles);
                Version++;
            }
        }
        catch (Exception exception)
        {
            _collecting = false;
            // 算到一半出错的那条丢掉，下回扫描重排
            if (_job != null)
            {
                _job = null;
                JobDone(_jobKind);
            }
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][路网] 结算失败: {exception.Message}");
        }
    }

    private static void Collect(Dictionary<(long, long), RoadPlan> routes, HashSet<int> zones, HashSet<int> tiles)
    {
        zones.Clear();
        tiles.Clear();
        foreach (RoadPlan route in routes.Values)
        {
            zones.UnionWith(route.zones);
            tiles.UnionWith(route.tiles);
        }
    }

    // 小径：所有规划得出来的路线(修没修都算；没修的不开高原外缘的山脊)
    private static void CollectTrails()
    {
        TrailZones = new HashSet<int>();
        TrailEdges = new HashSet<long>(EmpireCraft.Scripts.HelperFunc.PackedKeyComparer.Instance);
        TrailTiles.Clear();
        ShutPlans.Clear();
        foreach (RoadPlan plan in Roads.Values)
        {
            if (plan.zones.Count == 0) continue;
            if (RoadBuildingSystem.Get(plan.cities) is { grade: > 0 })
            {
                TrailZones.UnionWith(plan.zones);
                TrailEdges.UnionWith(plan.edges);
            }
            // 没修通的不在高原外缘的山脊上开口子(见 PlateauRim)
            else if (PlateauRim.AddOpen(plan, TrailZones, TrailEdges)) ShutPlans.Add(plan.cities);
            for (int i = 0; i < plan.tiles.Count; i++)
                if (i % (DashOn + DashOff) < DashOn) TrailTiles.Add(plan.tiles[i]);
        }
    }

    // 当场整套收完(神力修路，见 RefreshNow)
    private static void CollectRoads()
    {
        _spare.Begin();
        _spare.Step(double.MaxValue);
        (_set, _spare) = (_spare, _set);
    }

    // 一套收好的路格：只收修通的路(按等级)；在修的路从起点画到修到的地方。分段收(见 Step)：一条条路、神力画的路、补斜角
    private sealed class RoadSet
    {
        public readonly HashSet<int> Zones = new(), Tiles = new(), Building = new();
        public readonly Dictionary<int, int> TileGrades = new(), ZoneGrades = new();
        private readonly List<(long, long)> _keys = new();
        private readonly List<int> _painted = new(), _corners = new();
        private readonly Dictionary<int, int> _joints = new();
        private int _stage, _cursor;

        public void Clear()
        {
            Zones.Clear();
            Tiles.Clear();
            Building.Clear();
            TileGrades.Clear();
            ZoneGrades.Clear();
            _keys.Clear();
            _painted.Clear();
            _corners.Clear();
            _joints.Clear();
            _stage = _cursor = 0;
        }

        public void Begin()
        {
            Clear();
            _keys.AddRange(Roads.Keys);
            _painted.AddRange(RoadPaintSystem.Tiles.Keys);
        }

        // 做到用满 limit 毫秒；全收完返回 true
        public bool Step(double limit)
        {
            var watch = global::System.Diagnostics.Stopwatch.StartNew();
            if (_stage == 0)
            {
                while (_cursor < _keys.Count)
                {
                    AddRoad(_keys[_cursor++]);
                    if (watch.Elapsed.TotalMilliseconds >= limit) return false;
                }
                Next();
            }
            if (_stage == 1)
            {
                while (_cursor < _painted.Count)
                {
                    AddPainted(_painted[_cursor++]);
                    if ((_cursor & 63) == 0 && watch.Elapsed.TotalMilliseconds >= limit) return false;
                }
                _corners.AddRange(TileGrades.Keys);
                Next();
            }
            if (World.world?.tiles_list == null) return true;
            while (_cursor < _corners.Count)
            {
                Connect(_corners[_cursor++]);
                if ((_cursor & 63) == 0 && watch.Elapsed.TotalMilliseconds >= limit) return false;
            }
            foreach (var pair in _joints)
            {
                Tiles.Add(pair.Key);
                Building.Remove(pair.Key);
                TileGrades[pair.Key] = pair.Value;
            }
            return true;
        }

        private void Next()
        {
            _stage++;
            _cursor = 0;
        }

        private void AddRoad((long, long) key)
        {
            RoadLink link = RoadBuildingSystem.Get(key);
            if (link == null || !Roads.TryGetValue(key, out RoadPlan plan)) return;
            if (link.grade > 0)
            {
                Zones.UnionWith(plan.zones);
                Tiles.UnionWith(plan.tiles);
                foreach (int tile in plan.tiles)
                    TileGrades[tile] = TileGrades.TryGetValue(tile, out int grade) ? Math.Max(grade, link.grade) : link.grade;
                foreach (int zone in plan.zones)
                    ZoneGrades[zone] = ZoneGrades.TryGetValue(zone, out int grade) ? Math.Max(grade, link.grade) : link.grade;
            }
            if (link.building > 0 && plan.terrain > 0f)
            {
                int built = Mathf.FloorToInt(plan.tiles.Count * Mathf.Clamp01(link.progress / plan.terrain));
                for (int i = 0; i < built; i++)
                    if (!TileGrades.ContainsKey(plan.tiles[i])) Building.Add(plan.tiles[i]);
            }
        }

        // 神力画的路(见 RoadPaintSystem)：按格并进来
        private void AddPainted(int id)
        {
            WorldTile tile = RoadPaintSystem.TileOf(id);
            if (tile?.zone == null || !RoadPaintSystem.Tiles.TryGetValue(id, out PaintedRoad road) || road.grade <= 0) return;
            int grade = road.grade, zone = tile.zone.id;
            Tiles.Add(id);
            Zones.Add(zone);
            Building.Remove(id);
            TileGrades[id] = TileGrades.TryGetValue(id, out int had) ? Math.Max(had, grade) : grade;
            ZoneGrades[zone] = ZoneGrades.TryGetValue(zone, out int zoneHad) ? Math.Max(zoneHad, grade) : grade;
        }

        // 只有一个角相接的两格路(格子寻路八方向、直线落格，斜着走的地方就是这样)：画出来是断的，路两侧还描着深色的边，
        // 一格一格像虚线(用户 2026-10-22 "无论是大路还是小路总是保证他们是连接的""不要有断开")。
        // 在两格共有的两个正邻格里补一格把它们接成边挨边的：先挑陆地，河湖要能架桥的等级(官道起)才补，海面、山、城墙不补；
        // 等级取两格较低的。大路、小路、神力画的路一视同仁。接头只管画(路格)，不算进有路的地块(不改行军、教化、后勤)
        private void Connect(int id)
        {
            WorldTile tile = World.world.tiles_list[id];
            if (tile == null) return;
            int own = TileGrades[id];
            // 每对斜邻只看一次(右上、右下)
            for (int dy = -1; dy <= 1; dy += 2)
            {
                WorldTile corner = World.world.GetTile(tile.x + 1, tile.y + dy);
                if (corner?.data == null || !TileGrades.TryGetValue(corner.data.tile_id, out int other)) continue;
                WorldTile side = World.world.GetTile(tile.x + 1, tile.y), across = World.world.GetTile(tile.x, tile.y + dy);
                if (Has(side) || Has(across)) continue;
                int grade = Math.Min(own, other);
                WorldTile joint = JointTile(side, grade) ?? JointTile(across, grade) ??
                                  JointTile(side, grade, water: true) ?? JointTile(across, grade, water: true);
                if (joint != null) _joints[joint.data.tile_id] = grade;
            }
        }

        // 已经有路，或已经补过接头
        private bool Has(WorldTile tile) =>
            tile?.data != null && (TileGrades.ContainsKey(tile.data.tile_id) || _joints.ContainsKey(tile.data.tile_id));
    }

    private const int BridgeGrade = 3;

    // 这一格上有没有修通的路(各国修的干道、神力画的路)；军牌沿路走也用(见 CorpsSystem.MarchLine、TerrainSystem.StepCost)
    internal static bool IsRoadTile(WorldTile tile) => tile?.data != null && TileGrades.ContainsKey(tile.data.tile_id);

    // 能补成接头的格：走得了(不是山、城墙、岩浆)；water 为假时只要陆地，为真时水面要能架桥的等级
    private static WorldTile JointTile(WorldTile tile, int grade, bool water = false)
    {
        if (tile?.data == null || tile.zone == null || tile.Type.ocean || TileStep(tile) < 0f) return null;
        bool wet = tile.Type.liquid;
        if (!water) return wet ? null : tile;
        return wet && grade >= BridgeGrade ? tile : null;
    }

    private static bool Fresh(Dictionary<(long, long), RoadPlan> routes, (long, long) key, float now) =>
        routes.TryGetValue(key, out RoadPlan route) && now - route.at < StaleSeconds && now >= route.at;

    private static void Prune(Dictionary<(long, long), RoadPlan> routes, HashSet<(long, long)> wanted)
    {
        foreach (var key in routes.Keys.Where(key => !wanted.Contains(key)).ToList())
        {
            routes.Remove(key);
            _dirty = true;
        }
    }

    #region 陆路

    // 排队找路的：修得了的陆路、小径、航线，按这个先后算
    private enum JobKind { Road, Trail, Lane }

    private static readonly Queue<((long, long) key, JobKind kind)> Jobs = new();
    private static readonly int[] JobsLeft = new int[3];

    private static (long, long) LaneKey(long a, long b) => a < b ? (a, b) : (b, a);

    // keep：留着在算的那条(全量扫描只是重新排队)；地形变了、城心挪了的连它一起丢掉
    private static void ClearJobs(bool keep = false)
    {
        Jobs.Clear();
        Array.Clear(JobsLeft, 0, JobsLeft.Length);
        if (!keep) _job = null;
        else if (_job != null) JobsLeft[(int)_jobKind] = 1;
    }

    // 在算的一条陆路：一条路的格子寻路要算几十毫秒(性能日志里一下 20~40 毫秒)，分几帧算完，每帧至多 JobMs(见 StepJobs)。
    // 同一时刻只有这一条在算，它在排队名单里照算一条
    private static IEnumerator<bool> _job;
    private static (long, long) _jobKey;
    private static JobKind _jobKind;
    private static readonly global::System.Diagnostics.Stopwatch JobWatch = new();

    private static int JobsPending => Jobs.Count + (_job != null ? 1 : 0);

    // 这一帧给寻路的时间用完了(只在分帧算的陆路里问)
    private static bool OutOfTime() => JobWatch.Elapsed.TotalMilliseconds >= JobMs;

    private static void Enqueue((long, long) key, JobKind kind)
    {
        Jobs.Enqueue((key, kind));
        JobsLeft[(int)kind]++;
    }

    // 每帧算几条(以前每秒那一帧里连着算好几条，一下二十来毫秒；陆路没算完时航线一条都轮不到)
    private static void StepJobs(float now)
    {
        JobWatch.Restart();
        while (_job != null || Jobs.Count > 0)
        {
            if (_job == null)
            {
                var (key, kind) = Jobs.Dequeue();
                City first = World.world.cities.get(key.Item1), second = World.world.cities.get(key.Item2);
                // 排队途中没了的城，下回扫描自会去掉
                if (first != null && second != null && !first.isRekt() && !second.isRekt() &&
                    first.getTile() is { } from && second.getTile() is { } to)
                {
                    if (kind == JobKind.Lane)
                    {
                        using (FrameProfiler.Measure("路网·航线找路")) Lanes[LaneKey(key.Item1, key.Item2)] = BuildLane(first, second, now);
                        _dirty = true;
                    }
                    else
                    {
                        _job = Build(key, from, to, now);
                        _jobKey = key;
                        _jobKind = kind;
                    }
                }
                if (_job == null) JobDone(kind);
            }
            if (_job != null)
            {
                bool paused;
                using (FrameProfiler.Measure("路网·陆路找路")) paused = _job.MoveNext();
                if (!paused)
                {
                    _job = null;
                    JobDone(_jobKind);
                }
            }
            if (OutOfTime()) return;
        }
    }

    private static void JobDone(JobKind kind)
    {
        JobsLeft[(int)kind]--;
        if (JobsLeft[(int)JobKind.Road] == 0) RoadPlansComplete = true;
        if (JobsLeft[(int)JobKind.Road] + JobsLeft[(int)JobKind.Trail] == 0) PlansComplete = true;
    }

    private static void TickRoads(float now)
    {
        ClearJobs(keep: true);
        var wanted = new HashSet<(long, long)>();
        foreach (City city in World.world.cities.list)
        {
            WorldTile from = city?.getTile();
            if (from == null || city.isRekt() || CityStyleSystem.Roadless(city)) continue;
            foreach (City other in city.neighbours_cities)
            {
                WorldTile to = other?.getTile();
                if (to == null || other.isRekt() || other.data.id <= city.data.id || !from.isSameIsland(to) ||
                    CityStyleSystem.Roadless(other)) continue;
                if (Bypassed(city, other, from, to)) continue;
                Plan((city.data.id, other.data.id), now, wanted, JobKind.Road);
            }
        }
        // 已经修了(或在修)的路照旧保留，即使后来两城之间又建了新城
        foreach (var key in RoadBuildingSystem.All.Keys.ToList())
        {
            if (wanted.Contains(key)) continue;
            City first = World.world.cities.get(key.Item1), second = World.world.cities.get(key.Item2);
            if (CityStyleSystem.Roadless(first) || CityStyleSystem.Roadless(second)) continue;
            WorldTile from = first?.getTile(), to = second?.getTile();
            if (from != null && to != null) Plan(key, now, wanted, JobKind.Road);
        }
        RoadPlansComplete = JobsLeft[(int)JobKind.Road] == 0;
        // 小径：游牧营地连着的路线、只隔着无人区的两城(修路的算完了才轮到它们)
        foreach (City city in World.world.cities.list)
        {
            WorldTile from = city?.getTile();
            if (from == null || city.isRekt()) continue;
            bool roadless = CityStyleSystem.Roadless(city);
            foreach (City other in city.neighbours_cities)
            {
                WorldTile to = other?.getTile();
                if (to == null || other.isRekt() || other.data.id <= city.data.id || !from.isSameIsland(to) ||
                    !roadless && !CityStyleSystem.Roadless(other)) continue;
                if (Bypassed(city, other, from, to)) continue;
                Plan((city.data.id, other.data.id), now, wanted, JobKind.Trail);
            }
            foreach (City other in WildernessNeighbours.Of(city))
            {
                WorldTile to = other?.getTile();
                if (to == null || other.isRekt() || other.data.id <= city.data.id || !from.isSameIsland(to) ||
                    city.neighbours_cities.Contains(other)) continue;
                if (BypassedAcross(city, other, from, to)) continue;
                Plan((city.data.id, other.data.id), now, wanted, JobKind.Trail);
            }
        }
        int planned = Roads.Count;
        Prune(Roads, wanted);
        if (Roads.Count != planned) _trailsDirty = true;
        PlansComplete = JobsPending == 0;
    }

    // 这条路要不要(重新)找路：要就排上队(已修的路线不再重算，免得路自己挪地方)
    private static void Plan((long, long) key, float now, HashSet<(long, long)> wanted, JobKind kind)
    {
        // 几处都要的只排一回
        if (!wanted.Add(key)) return;
        // 正在算的那条不再排(已在名单里记着)
        if (_job != null && _jobKey == key) return;
        if (!Roads.ContainsKey(key) || !Built(key) && !Fresh(Roads, key, now)) Enqueue(key, kind);
    }

    private static bool Built((long, long) key) =>
        RoadBuildingSystem.Get(key) is { } link && (link.grade > 0 || link.building > 0);

    // 分几帧算完(见 StepJobs)：每回接着算到这一帧的时间用完
    private static IEnumerator<bool> Build((long, long) key, WorldTile from, WorldTile to, float now)
    {
        // 排队途中修了的，照旧留着原来的路线
        if (Roads.ContainsKey(key) && Built(key)) yield break;
        var result = new RoadPlan[1];
        IEnumerator<bool> search = BuildRoad(from, to, now, result);
        while (search.MoveNext()) yield return true;
        // 算的这几帧里修了、城没了的：照旧不动(城没了的下回扫描自会去掉)
        City first = World.world.cities.get(key.Item1), second = World.world.cities.get(key.Item2);
        if (first == null || second == null || first.isRekt() || second.isRekt()) yield break;
        bool built = Built(key), known = Roads.TryGetValue(key, out RoadPlan old);
        if (known && built) yield break;
        RoadPlan plan = result[0];
        plan.cities = key;
        // 过期重算多半还是原路：真换了路才重算通行
        if (!known || !old.zones.SequenceEqual(plan.zones) || !old.tiles.SequenceEqual(plan.tiles)) _trailsDirty = true;
        Roads[key] = plan;
        // 只有修了(在修)的路要重收路格；没修的路线不画，不必重收
        if (built) _dirty = true;
    }

    // 两城之间另有一座城比它们彼此都近：经那座城走，不另修直路
    private static bool Bypassed(City a, City b, WorldTile ta, WorldTile tb)
    {
        float ab = Squared(ta, tb);
        // 两城的邻城各看一遍(以前 Concat 拼起来，每对邻城每五秒分配一回)；有一座合乎就是，先后不影响结果
        foreach (City c in a.neighbours_cities)
            if (Between(c, a, b, ta, tb, ab)) return true;
        foreach (City c in b.neighbours_cities)
            if (Between(c, a, b, ta, tb, ab)) return true;
        return false;
    }

    private static bool Between(City c, City a, City b, WorldTile ta, WorldTile tb, float ab)
    {
        WorldTile tc = c?.getTile();
        if (tc == null || c == a || c == b || c.isRekt() || !tc.isSameIsland(ta)) return false;
        return Squared(ta, tc) < ab && Squared(tc, tb) < ab;
    }

    // 隔着无人区的两城：另有一座城(地块相接的或也隔着无人区的)比它们彼此都近，就经那座城走，走廊不至于铺满一片无人区
    private static bool BypassedAcross(City a, City b, WorldTile ta, WorldTile tb)
    {
        if (Bypassed(a, b, ta, tb)) return true;
        float ab = Squared(ta, tb);
        foreach (City c in WildernessNeighbours.Of(a).Concat(WildernessNeighbours.Of(b)))
        {
            WorldTile tc = c?.getTile();
            if (tc == null || c == a || c == b || c.isRekt() || !tc.isSameIsland(ta)) continue;
            if (Squared(ta, tc) < ab && Squared(tc, tb) < ab) return true;
        }
        return false;
    }

    private static float Squared(WorldTile a, WorldTile b) => (a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y);

    // 结果放进 result[0](分帧算，见 Build)
    private static IEnumerator<bool> BuildRoad(WorldTile from, WorldTile to, float now, RoadPlan[] result)
    {
        var route = result[0] = new RoadPlan { at = now };
        TileZone goal = to.zone;
        IEnumerator<bool> zoneSearch = SearchZones(RoadSearch, from.zone, goal, zone => RoadStep(zone, goal), RoadCost, true);
        while (zoneSearch.MoveNext()) yield return true;
        List<TileZone> path = RoadSearch.Result;
        if (path == null) yield break;
        // 地形代价(翻山、穿沼泽丛林、大河、大绕路都高)：最高等级的路也修不通的不规划
        float terrain = 0f;
        for (int i = 1; i < path.Count; i++)
            terrain += Terrain(path[i]) * (path[i].x != path[i - 1].x && path[i].y != path[i - 1].y ? 1.41f : 1f);
        route.terrain = Mathf.Max(1f, terrain);
        route.straight = Mathf.Max(1f, Distance(from.zone, goal));
        if (route.terrain > route.straight * RoadBuildingSystem.DetourLimit(RoadBuildingSystem.MaxGrade)) yield break;
        // 格子一级：走廊里绕不过山的不修。城池全图筑了城墙的城只从城门进出(见 CityPlanWorks)，大城的城门可能在走廊三圈以外，
        // 再把两头城的地全算进走廊找一回
        var found = new List<WorldTile>[1];
        IEnumerator<bool> tileSearch = FindTiles(from, to, Corridor(path, 1), found);
        while (tileSearch.MoveNext()) yield return true;
        if (found[0] == null)
        {
            tileSearch = FindTiles(from, to, Corridor(path, WideCorridor), found);
            while (tileSearch.MoveNext()) yield return true;
        }
        if (found[0] == null && (CityPlanWorks.Walled(from.zone?.city) || CityPlanWorks.Walled(to.zone?.city)))
        {
            tileSearch = FindTiles(from, to, WithCities(Corridor(path, WideCorridor), from, to), found);
            while (tileSearch.MoveNext()) yield return true;
        }
        List<WorldTile> tiles = found[0];
        if (tiles == null)
        {
            result[0] = new RoadPlan { at = now };
            yield break;
        }
        for (int i = 1; i < tiles.Count; i++)
        {
            TileZone a = tiles[i - 1].zone, b = tiles[i].zone;
            if (a != null && b != null && a != b) route.edges.Add(EdgeKey(a.id, b.id));
        }
        foreach (WorldTile tile in tiles)
            if (tile.zone != null && (route.zones.Count == 0 || route.zones[route.zones.Count - 1] != tile.zone.id) &&
                !route.zones.Contains(tile.zone.id))
                route.zones.Add(tile.zone.id);
        DrawRoad(tiles, route.tiles, route.line);
    }

    private static float RoadStep(TileZone zone, TileZone goal)
    {
        if (zone != goal && (TerrainSystem.ImpassableGround(zone) || SeaRegionSystem.IsSea(zone) ||
                             MountainShare(zone) >= MountainZoneShare)) return -1f;
        return (RoadZones.Contains(zone.id) ? RoadCost : 1f) * Terrain(zone);
    }

    // 地块里山、高峰格子占几成(地形少变，算一次记下)
    private static float MountainShare(TileZone zone)
    {
        if (MountainShares.TryGetValue(zone.id, out float share)) return share;
        int mountains = 0, total = 0;
        foreach (WorldTile tile in zone.tiles ?? Array.Empty<WorldTile>())
        {
            if (tile?.Type == null) continue;
            total++;
            if (Mountain(tile) && !tile.Type.wall && !MapWallSystem.Contains(tile)) mountains++;
        }
        share = total == 0 ? 0f : mountains / (float)total;
        MountainShares[zone.id] = share;
        return share;
    }

    // 山、高峰、原版城墙与图层城墙(见 MapWallSystem)：路不走；丘陵可以。城墙不算进地块的山地占比(一格宽的线，绕过去就行)。
    // 关城压着的关门(见 WallGateSystem)照走：以前城墙格一律当山，关挨着墙筑也过不去
    private static bool Mountain(WorldTile tile) => tile.Type != null &&
        (tile.Type.mountains || tile.Type.block && !tile.Type.wall || MapWallSystem.Blocks(tile));

    // 走进这一格的代价：山不走，丘陵加倍，水面是桥，已有的路便宜
    private static float TileStep(WorldTile tile)
    {
        if (tile?.Type == null || Mountain(tile) || tile.Type.lava) return -1f;
        float cost = tile.Type.liquid ? BridgeTileCost : tile.Type.rocks ? HillTileCost : 1f;
        return RoadTiles.Contains(tile.data.tile_id) ? cost * RoadCost : cost;
    }

    // 走廊：地块路线经过的地块及其周围 ring 圈
    private static HashSet<int> Corridor(List<TileZone> path, int ring)
    {
        var corridor = new HashSet<int>();
        ZoneCalculator zones = World.world.zone_calculator;
        foreach (TileZone zone in path)
            for (int dx = -ring; dx <= ring; dx++)
                for (int dy = -ring; dy <= ring; dy++)
                    if (zones.getZone(zone.x + dx, zone.y + dy) is TileZone next) corridor.Add(next.id);
        return corridor;
    }

    // 走廊加上两头城的全部地块(城门落在本城的地上)
    private static HashSet<int> WithCities(HashSet<int> corridor, WorldTile from, WorldTile to)
    {
        foreach (WorldTile end in new[] { from, to })
        {
            City city = end?.zone?.city;
            if (city?.zones == null) continue;
            foreach (TileZone zone in city.zones)
                if (zone != null) corridor.Add(zone.id);
        }
        return corridor;
    }

    private static readonly List<(float key, WorldTile tile)> TileHeap = new();
    private static float[] _tileCost = Array.Empty<float>();
    private static WorldTile[] _tilePrevious = Array.Empty<WorldTile>();
    private static int[] _tileSeen = Array.Empty<int>(), _tileClosed = Array.Empty<int>();
    private static int _tileRound;

    // 格子一级的 A*(八方向，斜走乘 1.41)，只走走廊里的格子；两端是城心
    // 分帧算(只给陆路用，同一时刻只有一条在算，见 StepJobs)：结果放进 result[0]
    private static IEnumerator<bool> FindTiles(WorldTile from, WorldTile to, HashSet<int> corridor, List<WorldTile>[] result)
    {
        result[0] = null;
        if (from == null || to == null) yield break;
        int start = from.data.tile_id, goal = to.data.tile_id;
        // 三张表按格编号开成数组反复用(以前每条路新建三张哈希表，上万格的账全落进内存回收)：标记等于这一回的才算数
        int size = World.world.tiles_list.Length;
        if (_tileSeen.Length != size || _tileRound >= int.MaxValue - 2)
        {
            _tileCost = new float[size];
            _tilePrevious = new WorldTile[size];
            _tileSeen = new int[size];
            _tileClosed = new int[size];
            _tileRound = 0;
        }
        int round = ++_tileRound, closed = 0;
        float[] cost = _tileCost;
        WorldTile[] previous = _tilePrevious;
        int[] seen = _tileSeen, done = _tileClosed;
        cost[start] = 0f;
        previous[start] = null;
        seen[start] = round;
        var open = TileHeap;
        open.Clear();
        open.Add((0f, from));
        while (open.Count > 0 && closed < MaxTileSearch)
        {
            WorldTile tile = PopTile(open);
            int id = tile.data.tile_id;
            if (id == goal) break;
            if (done[id] == round) continue;
            done[id] = round;
            closed++;
            if ((closed & 127) == 0 && OutOfTime()) yield return true;
            float here = cost[id];
            foreach (WorldTile next in tile.neighboursAll ?? Array.Empty<WorldTile>())
            {
                if (next?.zone == null || done[next.data.tile_id] == round || !corridor.Contains(next.zone.id)) continue;
                float enter = next.data.tile_id == goal ? 1f : TileStep(next);
                if (enter < 0f || MapWallSystem.CutsCorner(tile.x, tile.y, next.x, next.y)) continue;
                if (next.x != tile.x && next.y != tile.y) enter *= 1.41f;
                float total = here + enter;
                int at = next.data.tile_id;
                if (seen[at] == round && cost[at] <= total) continue;
                seen[at] = round;
                cost[at] = total;
                previous[at] = tile;
                float dx = next.x - to.x, dy = next.y - to.y;
                PushTile(open, (total + Mathf.Sqrt(dx * dx + dy * dy) * RoadCost, next));
            }
        }
        if (seen[goal] != round || previous[goal] == null) yield break;
        var path = new List<WorldTile>();
        for (WorldTile tile = to; tile != null; tile = previous[tile.data.tile_id])
        {
            path.Add(tile);
            if (tile.data.tile_id == start) break;
        }
        path.Reverse();
        result[0] = path;
    }

    private static void PushTile(List<(float key, WorldTile tile)> heap, (float key, WorldTile tile) item)
    {
        heap.Add(item);
        int i = heap.Count - 1;
        while (i > 0)
        {
            int parent = (i - 1) / 2;
            if (heap[parent].key <= heap[i].key) break;
            (heap[parent], heap[i]) = (heap[i], heap[parent]);
            i = parent;
        }
    }

    private static WorldTile PopTile(List<(float key, WorldTile tile)> heap)
    {
        WorldTile top = heap[0].tile;
        int last = heap.Count - 1;
        heap[0] = heap[last];
        heap.RemoveAt(last);
        int i = 0;
        while (true)
        {
            int left = 2 * i + 1, right = left + 1, smallest = i;
            if (left < heap.Count && heap[left].key < heap[smallest].key) smallest = left;
            if (right < heap.Count && heap[right].key < heap[smallest].key) smallest = right;
            if (smallest == i) break;
            (heap[smallest], heap[i]) = (heap[i], heap[smallest]);
            i = smallest;
        }
        return top;
    }

    // 格子路线落成路：拉直成几段(拉直的线不压山、不比原路贵)，削角平滑两遍；平滑后压到山就用拉直的线，
    // 再不行用原路。过水处照画(桥)
    private static void DrawRoad(List<WorldTile> path, List<int> tiles, List<Vector2> polyline)
    {
        var prefix = new float[path.Count];
        for (int i = 1; i < path.Count; i++)
        {
            float step = Mathf.Max(0f, TileStep(path[i]));
            if (path[i].x != path[i - 1].x && path[i].y != path[i - 1].y) step *= 1.41f;
            prefix[i] = prefix[i - 1] + step;
        }
        var pulled = new List<Vector2> { new(path[0].x, path[0].y) };
        int anchor = 0;
        while (anchor < path.Count - 1)
        {
            int best = anchor + 1;
            for (int j = anchor + 2; j < path.Count && j - anchor <= MaxPull; j++)
            {
                float line = LineCost(path[anchor], path[j]);
                if (line >= 0f && line <= (prefix[j] - prefix[anchor]) * 1.1f + 0.5f) best = j;
            }
            pulled.Add(new Vector2(path[best].x, path[best].y));
            anchor = best;
        }
        List<Vector2> smooth = Chaikin(Chaikin(pulled));
        List<WorldTile> drawn = Raster(smooth);
        if (drawn != null) polyline.AddRange(smooth);
        else if ((drawn = Raster(pulled)) != null) polyline.AddRange(pulled);
        else
        {
            drawn = path;
            foreach (WorldTile tile in path) polyline.Add(new Vector2(tile.x, tile.y));
        }
        int last = -1;
        foreach (WorldTile tile in drawn)
        {
            int id = tile.data.tile_id;
            if (id == last) continue;
            tiles.Add(id);
            last = id;
        }
    }

    // 两格之间的直线(不含起点)的代价；压到山返回 -1
    private static float LineCost(WorldTile a, WorldTile b)
    {
        float total = 0f;
        int x0 = a.x, y0 = a.y, x1 = b.x, y1 = b.y;
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        int px = x0, py = y0;
        for (int guard = 0; guard < 512 && (x0 != x1 || y0 != y1); guard++)
        {
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
            WorldTile tile = World.world.GetTile(x0, y0);
            float step = tile == b ? 1f : TileStep(tile);
            if (step < 0f || MapWallSystem.CutsCorner(px, py, x0, y0)) return -1f;
            total += x0 != px && y0 != py ? step * 1.41f : step;
            px = x0;
            py = y0;
        }
        return total;
    }

    // 折线落到格子上(不分水陆)；压到山返回 null
    private static List<WorldTile> Raster(List<Vector2> points)
    {
        var result = new List<WorldTile>();
        if (points.Count == 0) return result;
        WorldTile first = World.world.GetTile(Mathf.RoundToInt(points[0].x), Mathf.RoundToInt(points[0].y));
        WorldTile end = World.world.GetTile(Mathf.RoundToInt(points[points.Count - 1].x), Mathf.RoundToInt(points[points.Count - 1].y));
        for (int i = 0; i + 1 < points.Count; i++)
        {
            int x0 = Mathf.RoundToInt(points[i].x), y0 = Mathf.RoundToInt(points[i].y);
            int x1 = Mathf.RoundToInt(points[i + 1].x), y1 = Mathf.RoundToInt(points[i + 1].y);
            int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
            for (int guard = 0; guard < 4096; guard++)
            {
                WorldTile tile = World.world.GetTile(x0, y0);
                if (tile == null) return null;
                if (result.Count == 0 || result[result.Count - 1] != tile)
                {
                    if (Mountain(tile) && tile != first && tile != end) return null;
                    WorldTile previous = result.Count == 0 ? null : result[result.Count - 1];
                    if (previous != null && MapWallSystem.CutsCorner(previous.x, previous.y, tile.x, tile.y)) return null;
                    result.Add(tile);
                }
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }
        return result;
    }

    // 地形代价：平地 1，山地沼泽丛林乘 RoughCost，多水的地块(大河、湖)乘 RiverCost
    private static float Terrain(TileZone zone)
    {
        float cost = 1f;
        if (TerrainSystem.SlowsMarch(zone)) cost *= RoughCost;
        if (zone.tiles_with_liquid * 4 > zone.tiles_with_ground + zone.tiles_with_liquid) cost *= RiverCost;
        return cost;
    }

    #endregion

    #region 海路

    private static void TickLanes(float now)
    {
        if (now >= _nextPorts || _nextPorts - now > PortSeconds)
        {
            _nextPorts = now + PortSeconds;
            PortCities.Clear();
            PortCities.AddRange(World.world.cities.list.Where(city =>
                city?.data != null && !city.isRekt() && city.getTile() != null && NavySystem.Port(city) != null));
        }
        var wanted = new HashSet<(long, long)>();
        foreach (City port in PortCities)
        {
            if (port?.data == null || port.isRekt()) continue;
            TileZone at = port.getTile()?.zone;
            if (at == null) continue;
            WorldTile island = port.getTile();
            // 最近的 LaneNeighbours 座港口，再加最近的一座不在同一块陆地上的(按远近，一样远的按港口名单先后，同以前稳定排序取前几)：
            // 一遍扫过去挑出来，不再每座港口把全部港口排一遍序(以前 LINQ 排序，港口多时每五秒几万次比较、一堆临时表)
            City first = null, second = null, overseas = null;
            float firstDistance = 0f, secondDistance = 0f, overseasDistance = 0f;
            for (int i = 0; i < PortCities.Count; i++)
            {
                City other = PortCities[i];
                if (other == port || other?.data == null || other.isRekt()) continue;
                float distance = CorpsSystem.ZoneDistance(at, other.getTile()?.zone);
                if (distance > LaneMaxZones) continue;
                // 严格小于才换：一样远的保留名单里靠前的(同 OrderBy 的稳定次序)
                if (first == null || distance < firstDistance)
                {
                    second = first;
                    secondDistance = firstDistance;
                    first = other;
                    firstDistance = distance;
                }
                else if (second == null || distance < secondDistance)
                {
                    second = other;
                    secondDistance = distance;
                }
                if ((overseas == null || distance < overseasDistance) && !other.getTile().isSameIsland(island))
                {
                    overseas = other;
                    overseasDistance = distance;
                }
            }
            LanePicks.Clear();
            if (LaneNeighbours >= 1 && first != null) LanePicks.Add(first);
            if (LaneNeighbours >= 2 && second != null) LanePicks.Add(second);
            if (overseas != null && !LanePicks.Contains(overseas)) LanePicks.Add(overseas);
            foreach (City other in LanePicks)
            {
                // 排队照出发的先后记(存的时候小的在前，见 StepJobs)
                var key = LaneKey(port.data.id, other.data.id);
                if (wanted.Add(key) && !Fresh(Lanes, key, now)) Enqueue((port.data.id, other.data.id), JobKind.Lane);
            }
        }
        Prune(Lanes, wanted);
    }

    private static RoadPlan BuildLane(City from, City to, float now)
    {
        var route = new RoadPlan { at = now };
        TileZone a = from.getTile().zone, b = to.getTile().zone;
        List<TileZone> path = SeaPath(a, b, from, to);
        if (path == null || path.Count > CorpsSystem.ZoneDistance(a, b) * LaneDetour + 6) return route;
        route.zones.AddRange(path.Select(zone => zone.id));
        route.line.AddRange(Smooth(path, from.getTile(), to.getTile()));
        Draw(route.line, route.tiles, liquid: true, dashed: true);
        return route;
    }

    // 海上寻路(航线、运兵船、舰队共用)：海面代价 1，航线上 0.6，近岸与海峡 3，两端港口城(登陆城)的地块 2，陆地不走。
    // allowed：额外限制能走的海面(运兵只走航线上的海区)；ports：两端可以穿过的城
    public static List<TileZone> SeaPath(TileZone from, TileZone to, City fromCity = null, City toCity = null,
        Func<TileZone, bool> allowed = null)
    {
        if (from == null || to == null) return null;
        return FindZones(from, to, zone =>
        {
            if (zone == to || zone == from) return HarbourCost;
            City owner = zone.city;
            bool harbour = owner != null && (owner == fromCity || owner == toCity);
            if (SeaRegionSystem.IsSea(zone))
                return allowed != null && !allowed(zone) ? -1f : LaneZones.Contains(zone.id) ? RoadCost : 1f;
            if (zone.world_edge) return -1f;
            if (zone.tiles_with_liquid >= 16) return CoastCost;
            return harbour ? HarbourCost : -1f;
        }, RoadCost);
    }

    #endregion

    #region 平滑与落格

    // 地块中心各偏开一两格，两端是城心(或给定的格)，再削角平滑两遍；返回格坐标(世界坐标与格坐标一致)
    public static List<Vector2> Smooth(IReadOnlyList<TileZone> path, WorldTile start = null, WorldTile end = null)
    {
        var points = new List<Vector2>();
        if (path == null || path.Count == 0) return points;
        for (int i = 0; i < path.Count; i++)
        {
            if (i == 0 && start != null) { points.Add(new Vector2(start.x, start.y)); continue; }
            if (i == path.Count - 1 && end != null) { points.Add(new Vector2(end.x, end.y)); continue; }
            points.Add(Jittered(path[i]));
        }
        for (int pass = 0; pass < 2; pass++) points = Chaikin(points);
        return points;
    }

    public static Vector2 Jittered(TileZone zone)
    {
        uint hash = (uint)(zone.id * 2654435761L);
        return new Vector2(zone.x * Config.CITY_ZONE_SIZE + 4 + (int)(hash % 5) - 2,
            zone.y * Config.CITY_ZONE_SIZE + 4 + (int)((hash >> 8) % 5) - 2);
    }

    private static List<Vector2> Chaikin(List<Vector2> points)
    {
        if (points.Count < 3) return points;
        var result = new List<Vector2>(points.Count * 2) { points[0] };
        for (int i = 0; i + 1 < points.Count; i++)
        {
            Vector2 a = points[i], b = points[i + 1];
            result.Add(Vector2.Lerp(a, b, 0.25f));
            result.Add(Vector2.Lerp(a, b, 0.75f));
        }
        result.Add(points[points.Count - 1]);
        return result;
    }

    // 折线落到格子上：陆路只落在陆地格，海路只落在水格；虚线按走过的格数断开
    private static void Draw(List<Vector2> points, List<int> tiles, bool liquid, bool dashed)
    {
        int walked = 0, lastX = int.MinValue, lastY = int.MinValue;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            int x0 = Mathf.RoundToInt(points[i].x), y0 = Mathf.RoundToInt(points[i].y);
            int x1 = Mathf.RoundToInt(points[i + 1].x), y1 = Mathf.RoundToInt(points[i + 1].y);
            int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
            for (int guard = 0; guard < 4096; guard++)
            {
                if (x0 != lastX || y0 != lastY)
                {
                    lastX = x0;
                    lastY = y0;
                    WorldTile tile = World.world.GetTile(x0, y0);
                    bool water = tile?.Type?.liquid == true;
                    if (tile != null && water == liquid)
                    {
                        if (!dashed || walked % (DashOn + DashOff) < DashOn) tiles.Add(tile.data.tile_id);
                        walked++;
                    }
                }
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }
    }

    #endregion

    #region 寻路

    // 地块一级的 A*(八方向，斜走乘 1.41)；step 返回进入这块的代价，负数为不可走；minStep 是最低的单步代价(估价用)
    // 寻路用的表按地块编号记在数组里反复用，印记不等于这一趟的就算没走过：以前每趟新建两张字典一个集合，
    // 舰队一起改道时一拍分配近五十 MB。只在主线程寻(后台那份见 FrontSystem.March)，代价函数里不能再寻路
    // 一份寻路用的表(各自的印记)：随叫随算的共用一份(Shared)，分帧算的陆路另用一份(RoadSearch)——它算到一半停下时，
    // 别处随叫随算(航线、舰队、运兵)不能动它的表
    private sealed class ZoneSearch
    {
        public float[] Cost = new float[0];
        public TileZone[] Back = new TileZone[0];
        public int[] Seen = new int[0], Closed = new int[0];
        public int Stamp;
        public readonly List<(float key, TileZone zone)> Open = new();
        public List<TileZone> Result;

        public void Grow(int id)
        {
            if (id < Cost.Length) return;
            int size = Math.Max(id + 1, Math.Max(Cost.Length * 2, World.world?.zone_calculator?.zones?.Count ?? 0));
            Array.Resize(ref Cost, size);
            Array.Resize(ref Back, size);
            Array.Resize(ref Seen, size);
            Array.Resize(ref Closed, size);
        }

        public void Reset()
        {
            Cost = new float[0];
            Back = new TileZone[0];
            Seen = new int[0];
            Closed = new int[0];
            Stamp = 0;
            Open.Clear();
            Result = null;
        }
    }

    private static readonly ZoneSearch Shared = new(), RoadSearch = new();

    private static void ResetSearch()
    {
        Shared.Reset();
        RoadSearch.Reset();
    }

    private static List<TileZone> FindZones(TileZone from, TileZone to, Func<TileZone, float> step, float minStep)
    {
        IEnumerator<bool> search = SearchZones(Shared, from, to, step, minStep, false);
        while (search.MoveNext()) { }
        List<TileZone> path = Shared.Result;
        Shared.Result = null;
        return path;
    }

    // sliced：这一帧时间用完就停下(下回接着算，见 StepJobs)；结果放进 s.Result
    private static IEnumerator<bool> SearchZones(ZoneSearch s, TileZone from, TileZone to, Func<TileZone, float> step, float minStep,
        bool sliced)
    {
        s.Result = null;
        if (from == null || to == null) yield break;
        if (from == to)
        {
            s.Result = new List<TileZone> { from };
            yield break;
        }
        s.Grow(Math.Max(from.id, to.id));
        int stamp = ++s.Stamp, closed = 0;
        s.Cost[from.id] = 0f;
        s.Back[from.id] = null;
        s.Seen[from.id] = stamp;
        List<(float key, TileZone zone)> open = s.Open;
        open.Clear();
        open.Add((0f, from));
        while (open.Count > 0 && closed < MaxSearch)
        {
            TileZone zone = CorpsSystem.PopMin(open);
            if (zone == to) break;
            if (s.Closed[zone.id] == stamp) continue;
            s.Closed[zone.id] = stamp;
            closed++;
            if (sliced && (closed & 31) == 0 && OutOfTime()) yield return true;
            float here = s.Cost[zone.id];
            foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
            {
                if (next == null) continue;
                if (next.id >= s.Cost.Length) s.Grow(next.id);
                if (s.Closed[next.id] == stamp) continue;
                float enter = step(next);
                if (enter < 0f) continue;
                if (next.x != zone.x && next.y != zone.y) enter *= 1.41f;
                float total = here + enter;
                if (s.Seen[next.id] == stamp && s.Cost[next.id] <= total) continue;
                s.Cost[next.id] = total;
                s.Back[next.id] = zone;
                s.Seen[next.id] = stamp;
                CorpsSystem.PushHeap(open, (total + Distance(next, to) * minStep, next));
            }
        }
        open.Clear();
        if (s.Seen[to.id] != stamp) yield break;
        var path = new List<TileZone>();
        for (TileZone zone = to; zone != null; zone = s.Back[zone.id])
        {
            path.Add(zone);
            if (zone == from) break;
        }
        path.Reverse();
        s.Result = path;
    }

    private static float Distance(TileZone a, TileZone b) =>
        Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y));

    #endregion
}
