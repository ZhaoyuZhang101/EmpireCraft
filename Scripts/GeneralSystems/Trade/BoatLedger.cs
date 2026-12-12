using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 船队账(纯净地图，2026-11-30；剥离原版的一步，同建筑台账 CityLedger)：港口城的商船、渔船只记几艘(CityExtraData.boats)，
// 不再有原版船的实体；船干的活照原版的节奏按世界时间结算，地图上沿航线画船标(见 UI/Components/Map/BoatMarkerRenderer)。
//   · 原版船在纯净地图下做的事：商船去同一片海里随机一个不敌对的码头，停一会儿身上加 5 金(BehBoatMakeTrade)，回母港卸进仓里，
//     模组另记一次海贸(ConstitutionalEconomySystem)；渔船在港外一片片海域里一条一条地打，满 11 条回港卸货
//     (BehBoatCheckFishingRepeat)；运输船没人叫船(人物瞬移，军队、移民、跨海建城都是虚拟的)，只在港外闲逛；
//     舰队旗舰跟着舰队兵牌走。每座码头每类船至多 1 艘(Docks.isFull)。
//   · 这里：上限同原版(各类至多 = 城里码头数)；造船照原版挑船型、照 BoatFunding 付钱，只在账上加一艘(EmpireCraftBehCheckBoat)；
//     运输船不造(挑到时同原版没研究远洋航海时一样改造渔船)，旗舰不下水(NavySystem)；
//     每艘船一条航程：在港 → 出航(水上路程 ÷ 原版航速) → 到港停留 / 一处处打鱼 → 回航 → 卸货。航程只在运行时、不存档，读档后从港里重新出发；
//     商船另守模组已有的规矩：母港或目的港被敌方舰队封锁(NavySystem.IsBlockaded)就不去；
//   · 旧档与别处冒出来的原版船：按母港并进账(超出上限的不并)，船上的货卸进城里，实体清掉(不炸、不记死亡)；旗舰由 NavySystem 撤编。
// 账任何模式下都留着；只有纯净地图(Active)时才记账造船、结算、并入实体。
public static class BoatLedger
{
    public static bool Active => PureMapMode.Enabled;

    public static bool Uses(City city) =>
        Active && city?.data != null && !city.isRekt() && !AncientWarfareCompatibility.OwnsObject(city);

    public const string Trading = "boat_type_trading", Fishing = "boat_type_fishing", Transport = "boat_type_transport",
        Warship = "boat_type_warship";

    // 原版节奏：每秒走几格 = 速度 × 0.4 × 0.5(Actor 算移动速度时的 0.4、SimGlobals.unit_speed_multiplier)，商船 30 → 6 格，渔船 10 → 2 格；
    // 商船每趟 5 金，在目的港停 2~5 秒；渔船每条鱼：挪到下一处(当前或相邻海域里随机一格)、等 0~1 秒、撒网等 5~10 秒、收网等 1~2 秒，满 11 条回港；
    // 回港后等 0~3 秒、在码头里停 2~4 秒卸货，之后原版还要轮几样别的决定(港外闲逛、回港查数)才接下一趟，合计在港 6~16 秒
    private const float SpeedFactor = 0.2f;
    private const int TradeGold = 5, FishPerTrip = 11;
    private const float VisitMin = 2f, VisitMax = 5f, DockMin = 6f, DockMax = 16f;
    // 找不到目的港、港口被封锁、找不到路：在港里等这么久再试
    private const float RetrySeconds = 10f;
    // 渔点离泊位至多几格、一回至多挪几格(原版渔船一处处挪，也就在港外几片海域里；这里拴住，免得找路太远)
    private const int FishRange = 24, HopRange = 12;
    // 水上广度优先至多展开几格：商船(航线不成时)、渔船回港、渔船挪渔点
    private const int TradeSearch = 6000, FishSearch = 2500, HopSearch = 700;
    // 每帧至多新算几条商船航线(远航另受 BoatLanePatch 每帧两条的限制)
    private const int RoutesPerFrame = 3;
    // 商船航线缓存：多久重算(真实时间秒)、至多几条
    private const float RouteSeconds = 300f;
    private const int RouteCap = 1024;
    // 每隔几秒(真实时间)对一次账：港口城 ↔ 航程，并入原版船实体
    private const float SyncSeconds = 2f;

    #region 账

    public static PortBoats Of(City city) => city?.data == null ? null : city.GetOrCreate().boats;

    private static PortBoats Ensure(City city) => city.GetOrCreate().boats ??= new PortBoats();

    public static int Count(City city, string type)
    {
        PortBoats boats = Of(city);
        if (boats == null) return 0;
        return type == Trading ? boats.trading : type == Fishing ? boats.fishing : 0;
    }

    private static readonly List<Building> DockList = new();

    // 城里建成能用的码头(按 id 排，船的泊位稳定)；返回的是共用的表，用完就扔
    private static List<Building> DocksOf(City city)
    {
        DockList.Clear();
        if (city?.buildings == null) return DockList;
        foreach (Building building in city.buildings)
            if (building?.asset != null && building.asset.docks && building.component_docks != null &&
                !building.isUnderConstruction() && building.isUsable())
                DockList.Add(building);
        if (DockList.Count > 1) DockList.Sort((a, b) => a.id.CompareTo(b.id));
        return DockList;
    }

    // 造船一步(见 EmpireCraftBehCheckBoat)：照原版挑船型、付钱，只在账上加一艘；造了返回 true
    public static bool TryBuild(City city, Building dock)
    {
        if (!Uses(city) || dock?.asset?.boat_types == null || dock.component_docks == null) return false;
        ActorAsset asset;
        try { asset = dock.asset.getRandomBoatAssetToBuild(city); }
        catch { return false; }
        if (asset == null) return false;
        string type = asset.boat_type;
        // 运输船不造(纯净地图下没人叫船)：同原版没研究远洋航海时一样改造渔船；没有渔船类型的码头就不造
        if (type != Trading && type != Fishing)
        {
            if (Array.IndexOf(dock.asset.boat_types, Fishing) < 0) return false;
            asset = AssetManager.actor_library.get(dock.asset.getBoatAssetIDFromType(Fishing, city));
            if (asset == null) return false;
            type = Fishing;
        }
        if (Count(city, type) >= DocksOf(city).Count) return false;
        int money = BoatFunding.Plan(city, asset.cost);
        if (money < 0) return false;
        Docks docks = dock.component_docks;
        if (docks.tiles_ocean == null || docks.tiles_ocean.Count == 0)
        {
            docks.recalculateOceanTiles();
            return false;
        }
        WorldTile water = docks.tiles_ocean[UnityEngine.Random.Range(0, docks.tiles_ocean.Count)];
        if (water?.region?.island == null || !water.region.island.goodForDocks()) return false;
        BoatFunding.Pay(city, asset.cost, money);
        PortBoats boats = Ensure(city);
        if (type == Trading) boats.trading++;
        else boats.fishing++;
        return true;
    }

    #endregion

    #region 航程

    public enum Step { Docked, Out, Visit, Back, Hop, Fish }

    // 一条水上路线：格子连成的折线(削角平滑一遍)，按走过的长度取位置
    public sealed class Route
    {
        public readonly Vector2[] points;
        public readonly float[] cum;
        public readonly float length;
        public readonly float at;

        public Route(List<Vector2> source, float at)
        {
            this.at = at;
            points = source.ToArray();
            cum = new float[points.Length];
            for (int i = 1; i < points.Length; i++) cum[i] = cum[i - 1] + Vector2.Distance(points[i - 1], points[i]);
            length = points.Length > 0 ? cum[points.Length - 1] : 0f;
        }

        // 从起点走 s 格处的位置与前进方向
        public Vector2 At(float s, out Vector2 dir)
        {
            dir = Vector2.right;
            if (points.Length == 0) return Vector2.zero;
            if (points.Length == 1 || s <= 0f)
            {
                if (points.Length > 1) dir = points[1] - points[0];
                return points[0];
            }
            int low = 0, high = points.Length - 1;
            if (s >= length)
            {
                dir = points[high] - points[high - 1];
                return points[high];
            }
            while (high - low > 1)
            {
                int mid = (low + high) >> 1;
                if (cum[mid] <= s) low = mid;
                else high = mid;
            }
            dir = points[high] - points[low];
            float span = cum[high] - cum[low];
            return span <= 0f ? points[low] : Vector2.Lerp(points[low], points[high], (s - cum[low]) / span);
        }
    }

    // 一艘船的航程(运行时，不存档)
    public sealed class Voyage
    {
        public City home;
        public long home_id;
        public bool trading;
        public int slot;
        public Building dock;
        // 母港码头外停船的那一格
        public WorldTile berth;
        public Step step = Step.Docked;
        public double start, end;
        // 正在走的路线(出航、回航、挪渔点)；商船回航是倒着走出航那条
        public Route route;
        public bool reverse;
        // 停着的那一格(在港、到港、打鱼)；挪渔点、出航时是要去的那一格
        public WorldTile tile, dest;
        public City target;
        // 挑好了、等着算航线的目的港
        public Docks pending;
        public WorldTile pending_tile;
        public bool foreign;
        public int cargo;
        public string asset_id;
        public float speed;
        public Vector2 heading = Vector2.right;
    }

    public static readonly List<Voyage> All = new();
    private static readonly Dictionary<long, List<Voyage>> ByCity = new();
    private static readonly Dictionary<long, (Route route, float at)> Routes = new(PackedKeyComparer.Instance);
    private static readonly List<WorldTile> TileBuffer = new();
    private static readonly List<Vector2> PointBuffer = new();
    private static readonly HashSet<long> Seen = new();
    private static readonly List<long> Gone = new();
    private static int _routesFrame = -1, _routesBuilt;
    private static float _syncAt;
    private static object _world;

    public static void ResetWorldState()
    {
        All.Clear();
        ByCity.Clear();
        Routes.Clear();
        BlockadeCache.Clear();
        _syncAt = 0f;
        _boatAssets = null;
        _world = null;
    }

    // 每帧(纯净地图，见 PureMapMode.Tick)：隔几秒对一次账；航程按世界时间往前走(暂停时世界时间不动，船也不动)
    public static void Tick()
    {
        MapBox world = World.world;
        if (!Active || world?.cities == null) return;
        if (!ReferenceEquals(_world, world))
        {
            ResetWorldState();
            _world = world;
        }
        using var timing = FrameProfiler.Measure("船队账");
        try
        {
            float clock = Time.unscaledTime;
            if (clock >= _syncAt || _syncAt - clock > SyncSeconds)
            {
                _syncAt = clock + SyncSeconds;
                Sync(world);
            }
            double now = world.getCurWorldTime();
            for (int i = 0; i < All.Count; i++)
            {
                Voyage voyage = All[i];
                try
                {
                    // 高倍速下一帧可能连过几步；要算路线而这一帧名额用完了就停在原步，下一帧再来
                    for (int guard = 0; guard < 8 && now >= voyage.end; guard++)
                        if (!Advance(voyage, now)) break;
                }
                catch (Exception exception)
                {
                    // 一艘出错不连累别的船：这一趟作废，回港等一阵
                    Warn(exception);
                    voyage.pending = null;
                    voyage.pending_tile = null;
                    voyage.cargo = 0;
                    Wait(voyage, now, RetrySeconds);
                }
            }
        }
        catch (Exception exception)
        {
            // 对账出错不连累纯净地图后面的清理
            Warn(exception);
        }
    }

    private static float _warnAt;

    private static void Warn(Exception exception)
    {
        if (Time.unscaledTime < _warnAt) return;
        _warnAt = Time.unscaledTime + 30f;
        LogService.LogWarning($"[EmpireCraft][船队账] 结算出错: {exception}");
    }

    // 船此刻在哪、朝哪；moving：正在走(出航、回航、挪渔点)
    public static Vector2 Position(Voyage voyage, double now, out Vector2 dir, out bool moving)
    {
        moving = false;
        dir = voyage.heading;
        if (voyage.route != null && voyage.step is Step.Out or Step.Back or Step.Hop)
        {
            double span = voyage.end - voyage.start;
            float f = span <= 0d ? 1f : Mathf.Clamp01((float)((now - voyage.start) / span));
            float s = voyage.route.length * (voyage.reverse ? 1f - f : f);
            Vector2 at = voyage.route.At(s, out dir);
            if (voyage.reverse) dir = -dir;
            moving = true;
            return at;
        }
        return voyage.tile != null ? (Vector2)voyage.tile.posV3 : Vector2.zero;
    }

    // 往下走一步；要算路线而这一帧的名额用完了返回 false(原步不动，下一帧再来)
    private static bool Advance(Voyage voyage, double now)
    {
        if (voyage.home == null || voyage.home.isRekt())
        {
            voyage.end = double.MaxValue;
            return true;
        }
        switch (voyage.step)
        {
            case Step.Docked:
                return voyage.trading ? DepartTrade(voyage, now) : DepartFishing(voyage, now);
            case Step.Out:
                // 到了目的港：停 2~5 秒，身上加 5 金(同原版 BehStayInBuildingTarget + BehBoatMakeTrade)；回航倒着走这条路线
                Arrive(voyage, voyage.dest, keepRoute: true);
                voyage.step = Step.Visit;
                voyage.start = voyage.end;
                voyage.end = voyage.start + UnityEngine.Random.Range(VisitMin, VisitMax);
                return true;
            case Step.Visit:
                voyage.cargo += TradeGold;
                voyage.reverse = true;
                Move(voyage, Step.Back, voyage.route, voyage.end);
                return true;
            case Step.Hop:
                Arrive(voyage, voyage.dest);
                Fish(voyage, voyage.end);
                return true;
            case Step.Fish:
                voyage.cargo++;
                if (voyage.cargo >= FishPerTrip) ReturnFromFishing(voyage, voyage.end);
                else Hop(voyage, voyage.end);
                return true;
            case Step.Back:
                Unload(voyage);
                Dock(voyage, voyage.end);
                return true;
        }
        return true;
    }

    // 走完一段：停在 tile，船头朝最后那一小段的方向
    private static void Arrive(Voyage voyage, WorldTile tile, bool keepRoute = false)
    {
        if (voyage.route != null)
        {
            voyage.route.At(voyage.reverse ? 0f : voyage.route.length, out Vector2 dir);
            if (voyage.reverse) dir = -dir;
            if (dir.sqrMagnitude > 0f) voyage.heading = dir;
        }
        voyage.tile = tile ?? voyage.tile;
        if (!keepRoute) voyage.route = null;
    }

    private static void Move(Voyage voyage, Step step, Route route, double start)
    {
        voyage.step = step;
        voyage.route = route;
        voyage.start = start;
        voyage.end = start + (route == null || voyage.speed <= 0f ? 0d : route.length / voyage.speed);
    }

    private static void Wait(Voyage voyage, double now, float seconds)
    {
        voyage.step = Step.Docked;
        voyage.route = null;
        voyage.tile = voyage.berth;
        voyage.start = now;
        voyage.end = now + seconds;
    }

    // 回港：在港 6~16 秒再出航
    private static void Dock(Voyage voyage, double now)
    {
        if (voyage.step == Step.Back) Arrive(voyage, voyage.berth);
        voyage.cargo = 0;
        voyage.target = null;
        voyage.reverse = false;
        Wait(voyage, now, UnityEngine.Random.Range(DockMin, DockMax));
    }

    // 卸货进母港城的仓里(同原版 BehUnloadResources)；商船另记一次海贸(同原版商船回港时那笔)
    private static void Unload(Voyage voyage)
    {
        City home = voyage.home;
        if (voyage.cargo <= 0 || home == null || home.isRekt()) return;
        try
        {
            home.addResourcesToRandomStockpile(voyage.trading ? "gold" : "fish", voyage.cargo);
            if (voyage.trading) ConstitutionalEconomySystem.RecordVoyage(home, voyage.target, voyage.foreign, voyage.cargo);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][船队账] 卸货失败: {exception.Message}");
        }
    }

    // 商船出航：同原版 ActorTool.getDockTradeTarget，在船所在那片水域的码头里随机挑——有城、不是自家这座、能用、没荒废、不是敌国、
    // 码头外有海面；模组另加：母港、目的港都没被敌方舰队封锁
    private static bool DepartTrade(Voyage voyage, double now)
    {
        City home = voyage.home;
        // 上一帧挑好了目的港、只是没轮上算航线：接着用，不重挑
        Docks pick = voyage.pending;
        WorldTile to = voyage.pending_tile;
        voyage.pending = null;
        voyage.pending_tile = null;
        if (!Reachable(pick) || to == null)
        {
            RefreshBoat(voyage);
            if (voyage.berth == null || home.kingdom == null || Blockaded(home))
            {
                Wait(voyage, now, RetrySeconds);
                return true;
            }
            pick = TradeTarget(voyage);
            to = TargetBerth(pick, voyage.berth);
        }
        // 等名额的这几帧里母港码头外没了海面、目的港的城没了：重来
        if (to == null || voyage.berth == null || !Reachable(pick))
        {
            Wait(voyage, now, RetrySeconds);
            return true;
        }
        Route route = TradeRoute(voyage.berth, to, out bool deferred);
        if (deferred)
        {
            voyage.pending = pick;
            voyage.pending_tile = to;
            return false;
        }
        if (route == null)
        {
            Wait(voyage, now, RetrySeconds);
            return true;
        }
        voyage.target = pick.building.city;
        voyage.foreign = voyage.target.kingdom != home.kingdom;
        voyage.cargo = 0;
        voyage.reverse = false;
        voyage.dest = to;
        Move(voyage, Step.Out, route, now);
        return true;
    }

    private static Docks TradeTarget(Voyage voyage)
    {
        ListPool<Docks> list = voyage.berth?.region?.island?.docks;
        if (list == null || list.Count == 0) return null;
        Kingdom kingdom = voyage.home.kingdom;
        int count = list.Count, offset = UnityEngine.Random.Range(0, count);
        for (int i = 0; i < count; i++)
        {
            Docks item = list[(offset + i) % count];
            Building building = item?.building;
            if (building == null || building == voyage.dock || !building.hasCity() || !building.isUsable() ||
                building.isAbandoned()) continue;
            City city = building.city;
            if (city?.kingdom == null || city.isRekt() || city.kingdom.isEnemy(kingdom)) continue;
            if (!item.isDockGood() && !item.hasOceanTiles()) continue;
            if (Blockaded(city)) continue;
            return item;
        }
        return null;
    }

    // 目的港还在：码头能用、有城、城没灭
    private static bool Reachable(Docks pick)
    {
        Building building = pick?.building;
        return building != null && building.isUsable() && building.hasCity() && building.city?.kingdom != null &&
               !building.city.isRekt();
    }

    // 目的港码头外、与船同一片水域的那一格：取固定的头一格(原版每回随机挑，这里固定下来，同一对港口的航线才缓存得住)
    private static WorldTile TargetBerth(Docks pick, WorldTile near)
    {
        ListPool<WorldTile> water = pick?.tiles_ocean;
        if (water == null || near == null) return null;
        for (int i = 0; i < water.Count; i++)
            if (water[i] != null && water[i].isSameIsland(near)) return water[i];
        return null;
    }

    // 港口被封锁没有(NavySystem.IsBlockaded 每次都要数一遍港外海区)：按城记 5 秒
    private const float BlockadeSeconds = 5f;
    private static readonly Dictionary<long, (bool blocked, float at)> BlockadeCache = new();

    private static bool Blockaded(City city)
    {
        float clock = Time.unscaledTime;
        if (BlockadeCache.TryGetValue(city.data.id, out var cached) && clock >= cached.at && clock - cached.at < BlockadeSeconds)
            return cached.blocked;
        bool blocked = NavySystem.IsBlockaded(city);
        if (BlockadeCache.Count > 4096) BlockadeCache.Clear();
        BlockadeCache[city.data.id] = (blocked, clock);
        return blocked;
    }

    // 两处码头之间的航线(远航沿航线，见 BoatLanePatch.WaterPath)：按格对缓存，回航倒着走同一条
    private static Route TradeRoute(WorldTile from, WorldTile to, out bool deferred)
    {
        deferred = false;
        long key = ((long)from.data.tile_id << 32) | (uint)to.data.tile_id;
        float clock = Time.unscaledTime;
        if (Routes.TryGetValue(key, out var cached) && clock >= cached.at && clock - cached.at < RouteSeconds)
            return cached.route;
        if (Time.frameCount != _routesFrame)
        {
            _routesFrame = Time.frameCount;
            _routesBuilt = 0;
        }
        if (_routesBuilt >= RoutesPerFrame)
        {
            deferred = true;
            return null;
        }
        using var timing = FrameProfiler.Measure("船队账·航线");
        TileBuffer.Clear();
        TileBuffer.Add(from);
        if (!BoatLanePatch.WaterPath(from, to, TileBuffer, TradeSearch, out deferred))
        {
            if (deferred) return null;
            _routesBuilt++;
            Remember(key, null, clock);
            return null;
        }
        _routesBuilt++;
        Route route = Build(TileBuffer, clock);
        Remember(key, route, clock);
        return route;
    }

    private static readonly List<KeyValuePair<long, (Route route, float at)>> Evict = new();

    // 满了先丢过期的，还满就丢旧的一半(不整表清空，常走的航线留着)
    private static void Remember(long key, Route route, float clock)
    {
        if (Routes.Count >= RouteCap)
        {
            Evict.Clear();
            Evict.AddRange(Routes);
            Evict.Sort((a, b) => a.Value.at.CompareTo(b.Value.at));
            int drop = 0;
            foreach (var entry in Evict)
            {
                bool stale = clock < entry.Value.at || clock - entry.Value.at >= RouteSeconds;
                if (!stale && drop >= Evict.Count / 2) break;
                Routes.Remove(entry.Key);
                drop++;
            }
            Evict.Clear();
        }
        Routes[key] = (route, clock);
    }

    // 格子连成折线，削角平滑一遍(格子路线斜着走是台阶，船标会一顿一顿地转向)
    private static Route Build(List<WorldTile> tiles, float clock)
    {
        PointBuffer.Clear();
        foreach (WorldTile tile in tiles) PointBuffer.Add(tile.posV3);
        if (PointBuffer.Count >= 3)
        {
            int count = PointBuffer.Count;
            Vector2 first = PointBuffer[0], last = PointBuffer[count - 1];
            var smoothed = new List<Vector2>(count * 2) { first };
            for (int i = 0; i + 1 < count; i++)
            {
                smoothed.Add(Vector2.Lerp(PointBuffer[i], PointBuffer[i + 1], 0.25f));
                smoothed.Add(Vector2.Lerp(PointBuffer[i], PointBuffer[i + 1], 0.75f));
            }
            smoothed.Add(last);
            return new Route(smoothed, clock);
        }
        return new Route(PointBuffer, clock);
    }

    // 渔船出港：先挪到头一处渔点
    private static bool DepartFishing(Voyage voyage, double now)
    {
        RefreshBoat(voyage);
        if (voyage.berth == null)
        {
            Wait(voyage, now, RetrySeconds);
            return true;
        }
        voyage.cargo = 0;
        voyage.tile = voyage.berth;
        Hop(voyage, now);
        return true;
    }

    // 挪到下一处渔点(同原版 ActorTool.getRandomTileForBoat：当前海域，一半机会换到相邻海域，里面随机一格)；
    // 挪不了(没有合适的渔点、这一帧挪点的名额用完)就在原地接着打。泊位没了(码头外的海面算不出来)就收网回港
    private static void Hop(Voyage voyage, double now)
    {
        if (voyage.berth == null)
        {
            ReturnFromFishing(voyage, now);
            return;
        }
        WorldTile from = voyage.tile ?? voyage.berth;
        Route route = null;
        WorldTile spot = null;
        if (HopBudget())
        {
            spot = FishingSpot(from, voyage.berth);
            route = spot == null ? null : ShortRoute(from, spot, HopSearch);
        }
        if (route == null)
        {
            Fish(voyage, now);
            return;
        }
        voyage.dest = spot;
        voyage.reverse = false;
        Move(voyage, Step.Hop, route, now);
    }

    // 每帧至多挪几回渔点(高倍速下几百艘渔船一帧连走几步，每回都要在水面上找路)
    private const int HopsPerFrame = 16;
    private static int _hopsFrame = -1, _hops;

    private static bool HopBudget()
    {
        if (Time.frameCount != _hopsFrame)
        {
            _hopsFrame = Time.frameCount;
            _hops = 0;
        }
        return _hops++ < HopsPerFrame;
    }

    private static WorldTile FishingSpot(WorldTile from, WorldTile berth)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            MapRegion region = from?.region;
            if (region == null) return null;
            if (region.neighbours.Count > 0 && UnityEngine.Random.value < 0.5f)
                region = region.neighbours[UnityEngine.Random.Range(0, region.neighbours.Count)];
            if (region?.tiles == null || region.tiles.Count == 0) continue;
            WorldTile tile = region.tiles[UnityEngine.Random.Range(0, region.tiles.Count)];
            if (tile == null || tile == from || !tile.isGoodForBoat() || !tile.isSameIsland(berth)) continue;
            if (Mathf.Abs(tile.x - berth.x) + Mathf.Abs(tile.y - berth.y) > FishRange) continue;
            if (Mathf.Abs(tile.x - from.x) + Mathf.Abs(tile.y - from.y) > HopRange) continue;
            return tile;
        }
        return null;
    }

    // 打一条鱼：等 0~1 秒、撒网等 5~10 秒、收网等 1~2 秒(同原版 boat_fishing 任务)
    private static void Fish(Voyage voyage, double now)
    {
        voyage.step = Step.Fish;
        voyage.route = null;
        voyage.start = now;
        voyage.end = now + UnityEngine.Random.Range(0f, 1f) + UnityEngine.Random.Range(5f, 10f) + UnityEngine.Random.Range(1f, 2f);
        SpawnFishnet(voyage);
    }

    // 原版撒网的水花(BehBoatFishing)：只在近景、镜头里画
    private static void SpawnFishnet(Voyage voyage)
    {
        WorldTile tile = voyage.tile;
        if (tile?.zone == null || !tile.zone.visible || !MapBox.isRenderGameplay()) return;
        try
        {
            Vector2 offset = Randy.randomPointOnCircle(3f, 4f);
            WorldTile net = World.world.GetTile(tile.x + (int)offset.x, tile.y + (int)offset.y);
            ActorAsset asset = AssetManager.actor_library.get(voyage.asset_id);
            if (net != null && net.Type.ocean)
                EffectsLibrary.spawnAtTile("fx_fishnet", net, asset?.base_stats["scale"] ?? 0.25f);
        }
        catch
        {
            // 只是水花，画不出来不要紧
        }
    }

    // 打满一船回港
    private static void ReturnFromFishing(Voyage voyage, double now)
    {
        Route route = ShortRoute(voyage.tile ?? voyage.berth, voyage.berth, FishSearch) ?? Straight(voyage.tile, voyage.berth);
        voyage.reverse = false;
        voyage.dest = voyage.berth;
        Move(voyage, Step.Back, route, now);
    }

    // 近处的水面路线(渔船)：不缓存、不占名额
    private static Route ShortRoute(WorldTile from, WorldTile to, int searchLimit)
    {
        if (from == null || to == null) return null;
        TileBuffer.Clear();
        TileBuffer.Add(from);
        return BoatLanePatch.SearchWater(from, to, TileBuffer, searchLimit) ? Build(TileBuffer, Time.unscaledTime) : null;
    }

    private static Route Straight(WorldTile from, WorldTile to)
    {
        PointBuffer.Clear();
        if (from != null) PointBuffer.Add(from.posV3);
        if (to != null) PointBuffer.Add(to.posV3);
        return new Route(PointBuffer, Time.unscaledTime);
    }

    // 出航前按母港码头与文化定船型(画哪种船)、航速
    private static void RefreshBoat(Voyage voyage)
    {
        City home = voyage.home;
        string type = voyage.trading ? Trading : Fishing;
        string id = null;
        try { id = voyage.dock?.asset?.getBoatAssetIDFromType(type, home); }
        catch { /* 文化没有建筑风格时原版取不到 */ }
        ActorAsset asset = string.IsNullOrEmpty(id) ? null : AssetManager.actor_library.get(id);
        voyage.asset_id = asset?.id ?? (voyage.trading ? "boat_trading_human" : "boat_fishing");
        float speed = asset != null ? asset.base_stats["speed"] : voyage.trading ? 30f : 10f;
        voyage.speed = Mathf.Max(1f, speed) * SpeedFactor;
    }

    #endregion

    #region 对账

    // 港口城 ↔ 航程：账上几艘就几条航程(超出码头数的削掉)；没了的城、不再用账的城，航程撤掉；再并入原版船实体
    private static void Sync(MapBox world)
    {
        Seen.Clear();
        double now = world.getCurWorldTime();
        foreach (City city in world.cities)
        {
            if (!Uses(city)) continue;
            PortBoats boats = Of(city);
            bool tracked = ByCity.ContainsKey(city.data.id);
            if ((boats == null || boats.Total == 0) && !tracked) continue;
            List<Building> docks = DocksOf(city);
            if (boats != null)
            {
                boats.trading = Mathf.Min(boats.trading, docks.Count);
                boats.fishing = Mathf.Min(boats.fishing, docks.Count);
            }
            Seen.Add(city.data.id);
            if (!ByCity.TryGetValue(city.data.id, out List<Voyage> list)) ByCity[city.data.id] = list = new List<Voyage>();
            Fit(list, city, docks, true, boats?.trading ?? 0, now);
            Fit(list, city, docks, false, boats?.fishing ?? 0, now);
        }
        Gone.Clear();
        foreach (long id in ByCity.Keys)
            if (!Seen.Contains(id)) Gone.Add(id);
        foreach (long id in Gone)
        {
            foreach (Voyage voyage in ByCity[id]) All.Remove(voyage);
            ByCity.Remove(id);
        }
        FoldEntities();
    }

    // 某城某类的航程数对上账；泊位按码头分(第几艘停第几座码头外，同一座码头外的海面格错开)
    private static void Fit(List<Voyage> list, City city, List<Building> docks, bool trading, int count, double now)
    {
        int have = 0;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Voyage voyage = list[i];
            if (voyage.trading != trading) continue;
            if (voyage.slot >= count)
            {
                list.RemoveAt(i);
                All.Remove(voyage);
                continue;
            }
            have++;
            Berth(voyage, docks);
        }
        if (have >= count) return;
        for (int slot = 0; slot < count; slot++)
        {
            if (list.Exists(voyage => voyage.trading == trading && voyage.slot == slot)) continue;
            var voyage = new Voyage { home = city, home_id = city.data.id, trading = trading, slot = slot };
            Berth(voyage, docks);
            // 先定船型，在港里就画得出来
            RefreshBoat(voyage);
            // 新船(读档、刚造好)在港里错开一阵再出航
            Wait(voyage, now, UnityEngine.Random.Range(0f, DockMax));
            list.Add(voyage);
            All.Add(voyage);
        }
    }

    private static void Berth(Voyage voyage, List<Building> docks)
    {
        if (docks.Count == 0)
        {
            voyage.dock = null;
            voyage.berth = null;
            return;
        }
        Building dock = docks[voyage.slot % docks.Count];
        ListPool<WorldTile> water = dock.component_docks?.tiles_ocean;
        if (water != null && water.Count == 0) dock.component_docks.recalculateOceanTiles();
        WorldTile berth = water != null && water.Count > 0 ? water[(voyage.trading ? 0 : 1) % water.Count] : null;
        if (voyage.dock == dock && voyage.berth == berth) return;
        voyage.dock = dock;
        voyage.berth = berth;
        if (voyage.step == Step.Docked) voyage.tile = berth;
    }

    #endregion

    #region 并入原版船

    private static List<ActorAsset> _boatAssets;
    private static readonly List<Actor> FoldBuffer = new();

    // 场上的原版船：商船、渔船按母港并进账(超出上限的不并)，运输船、舰队以外的旗舰直接清掉；船上的货卸进城里。
    // 别的模组的船(船型不是原版这几种)不动
    private static void FoldEntities()
    {
        if (_boatAssets == null)
        {
            _boatAssets = new List<ActorAsset>();
            if (AssetManager.actor_library?.list != null)
                foreach (ActorAsset asset in AssetManager.actor_library.list)
                    if (asset != null && asset.is_boat) _boatAssets.Add(asset);
        }
        FoldBuffer.Clear();
        foreach (ActorAsset asset in _boatAssets)
            if (asset.units != null && asset.units.Count > 0) FoldBuffer.AddRange(asset.units);
        if (FoldBuffer.Count == 0) return;
        int kept = 0, removed = 0;
        foreach (Actor boat in FoldBuffer)
        {
            if (boat?.data == null || boat.isRekt() || !boat.isAlive()) continue;
            int result = Fold(boat);
            if (result > 0) kept++;
            if (result >= 0) removed++;
        }
        FoldBuffer.Clear();
        if (removed > 0)
            LogService.LogInfo($"[EmpireCraft][船队账] 原版船并入 {kept} 艘、清掉 {removed} 艘实体");
    }

    // 1 = 记进了账并清掉；0 = 没记账、清掉；-1 = 不动
    private static int Fold(Actor boat)
    {
        string type = boat.asset?.boat_type;
        if (type != Trading && type != Fishing && type != Transport && type != Warship) return -1;
        if (NavySystem.IsFlagship(boat) || AncientWarfareCompatibility.OwnsObject(boat)) return -1;
        Building home = boat.getHomeBuilding();
        City city = home?.asset != null && home.asset.docks ? home.city : null;
        // 船上的货卸进所在的城(同原版回港卸货)；卸不了也照清
        try
        {
            if (boat.isCarryingResources() && boat.city != null && boat.city.isAlive()) boat.giveInventoryResourcesToCity();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][船队账] 原版船卸货失败: {exception.Message}");
        }
        try { Vanish(boat); }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][船队账] 清掉原版船失败: {exception.Message}");
        }
        // 真清掉了才记账(没清掉的下回对账再来，免得同一艘记两回)
        if (boat.isAlive()) return -1;
        if ((type != Trading && type != Fishing) || !Uses(city)) return 0;
        int cap = DocksOf(city).Count;
        PortBoats boats = Ensure(city);
        if (type == Trading && boats.trading < cap)
        {
            boats.trading++;
            return 1;
        }
        if (type == Fishing && boats.fishing < cap)
        {
            boats.fishing++;
            return 1;
        }
        return 0;
    }

    // 清掉一艘原版船实体：船上的人先放下(见 ActorPatch.Die)，不记死亡。
    // 原版 die() 不走死亡回调(那只在挨打掉血到 0 时走)，所以也不炸
    private static void Vanish(Actor boat)
    {
        if (boat?.data == null || boat.isRekt()) return;
        boat.die(true, AttackType.Other, false, false);
    }

    #endregion
}
