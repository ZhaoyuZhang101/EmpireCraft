using System;
using System.Collections.Generic;
using ai;
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 船贴着航线走(纯净地图模式，航线见 RoadNetwork)：原版给船寻完路后，远航(隔几个地块以上)的改走一条沿航线网的路——
// 按 RoadNetwork.SeaPath 在地块上寻路(航线上的海面代价低，所以会并到航线上)，与画出来的航线同样削角平滑后落到格子上，
// 走在航线上的那段就与虚线重合；平滑后切到岸上的几格就地绕开(小范围广度优先)，绕不开就照旧用原版的路。
// 近处(打渔、进出港)照原版。
// 纯净地图的虚拟船(船队账，见 BoatLedger)也走这套路径(见 WaterPath)。
public class BoatLanePatch : GamePatch
{
    public ModDeclare declare { get; set; }

    // 起止相隔多少格以上才改道；绕开岸角时最多搜几格；每帧至多新算几条(其余照原版的路)；海路缓存几秒
    private const int MinTiles = 24, BridgeSearch = 800, MaxPerFrame = 2;
    private const float CacheSeconds = 30f;
    private static readonly Dictionary<(int, int), (float at, List<TileZone> zones)> Cache = new();
    private static int _frame = -1, _computed;
    // 每条路都用这几张常驻的表(只在主线程、不重入)：以前每条新建路径、平滑点、绕岸搜索的字典与队列，
    // 性能日志里「航线·船只改道」每帧分配三百来 KB，是模组里分配最多的一段
    private static readonly List<WorldTile> Path = new();
    private static readonly List<Vector2> Points = new(), Smoothed = new();
    private static readonly Dictionary<WorldTile, WorldTile> Previous = new();
    private static readonly Queue<WorldTile> Frontier = new();
    private static readonly List<WorldTile> Gap = new();

    public void Initialize()
    {
        new Harmony(nameof(BoatLanePatch)).Patch(AccessTools.Method(typeof(ActorMove), nameof(ActorMove.goTo)),
            postfix: new HarmonyMethod(typeof(BoatLanePatch), nameof(AfterGoTo)));
    }

    private static void AfterGoTo(Actor pActor, WorldTile pTileTarget, int pLimitPathfindingRegions, ExecuteEvent __result)
    {
        if (!PureMapMode.Enabled || __result != ExecuteEvent.True || pLimitPathfindingRegions > 0 ||
            pActor?.asset == null || !pActor.asset.is_boat)
            return;
        WorldTile start = pActor.current_tile;
        if (start?.zone == null || pTileTarget?.zone == null || !pTileTarget.isGoodForBoat()) return;
        if (Mathf.Abs(start.x - pTileTarget.x) + Mathf.Abs(start.y - pTileTarget.y) < MinTiles) return;
        using var timing = FrameProfiler.Measure("航线·船只改道");
        try
        {
            List<TileZone> zones = Zones(start.zone, pTileTarget.zone, out _);
            if (zones == null || zones.Count < 3) return;
            Smooth(zones, start, pTileTarget);
            if (!Follow(start, pTileTarget, Points) || Path.Count == 0) return;
            // 原版已经按目标格设好了 tile_target；只换掉路径(整条给出，不再分段寻路)
            pActor.clearOldPath();
            pActor.current_path.AddRange(Path);
            pActor.split_path = SplitPathStatus.Normal;
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][航线] 船只改道失败: {exception.Message}");
        }
    }

    // 虚拟船从 start 到 end 的水上路径，追加进 path(不含 start、含 end)：远航沿航线(同上面实体船的改道)，
    // 近处或航线不成时在水面上广度优先找(至多展开 searchLimit 格)。
    // deferred：这一帧新算航线的名额用完了，下一帧再来(不算找不到)
    public static bool WaterPath(WorldTile start, WorldTile end, List<WorldTile> path, int searchLimit, out bool deferred)
    {
        deferred = false;
        if (start?.zone == null || end?.zone == null || path == null || !end.isGoodForBoat()) return false;
        if (start == end) return true;
        if (Mathf.Abs(start.x - end.x) + Mathf.Abs(start.y - end.y) >= MinTiles)
        {
            List<TileZone> zones = Zones(start.zone, end.zone, out deferred);
            if (deferred) return false;
            if (zones != null && zones.Count >= 3)
            {
                Smooth(zones, start, end);
                if (Follow(start, end, Points) && Path.Count > 0)
                {
                    path.AddRange(Path);
                    return true;
                }
            }
        }
        return SearchWater(start, end, path, searchLimit);
    }

    // 只在水面上广度优先找(近处用：不并航线、不占每帧名额)，追加进 path(不含 start、含 end)
    public static bool SearchWater(WorldTile start, WorldTile end, List<WorldTile> path, int searchLimit)
    {
        if (start == null || end == null || path == null || !end.isGoodForBoat()) return false;
        if (start == end) return true;
        if (!Bridge(start, end, path, searchLimit)) return false;
        path.Add(end);
        return true;
    }

    // 海上路线：同一对地块半分钟内复用；每帧至多新算两条，超出的这次照原版的路(deferred 为真)
    private static List<TileZone> Zones(TileZone from, TileZone to, out bool deferred)
    {
        deferred = false;
        float now = Time.unscaledTime;
        var key = (from.id, to.id);
        if (Cache.TryGetValue(key, out var cached) && now >= cached.at && now - cached.at < CacheSeconds) return cached.zones;
        if (Time.frameCount != _frame)
        {
            _frame = Time.frameCount;
            _computed = 0;
        }
        if (_computed >= MaxPerFrame)
        {
            deferred = true;
            return null;
        }
        _computed++;
        if (Cache.Count > 2000) Cache.Clear();
        List<TileZone> zones = RoadNetwork.SeaPath(from, to);
        Cache[key] = (now, zones);
        return zones;
    }

    // 同 RoadNetwork.Smooth(地块中心加抖动、两遍 Chaikin 削角)，结果放在 Points
    private static void Smooth(List<TileZone> zones, WorldTile start, WorldTile end)
    {
        Points.Clear();
        for (int i = 0; i < zones.Count; i++)
        {
            if (i == 0) Points.Add(new Vector2(start.x, start.y));
            else if (i == zones.Count - 1) Points.Add(new Vector2(end.x, end.y));
            else Points.Add(RoadNetwork.Jittered(zones[i]));
        }
        for (int pass = 0; pass < 2; pass++)
        {
            if (Points.Count < 3) return;
            Smoothed.Clear();
            Smoothed.Add(Points[0]);
            for (int i = 0; i + 1 < Points.Count; i++)
            {
                Vector2 a = Points[i], b = Points[i + 1];
                Smoothed.Add(Vector2.Lerp(a, b, 0.25f));
                Smoothed.Add(Vector2.Lerp(a, b, 0.75f));
            }
            Smoothed.Add(Points[Points.Count - 1]);
            Points.Clear();
            Points.AddRange(Smoothed);
        }
    }

    // 沿平滑后的折线逐格走；落到岸上的格跳过，前后两段之间就地绕开；路径放在 Path，走不通返回 false
    private static bool Follow(WorldTile start, WorldTile end, List<Vector2> points)
    {
        List<WorldTile> path = Path;
        path.Clear();
        WorldTile last = start;
        bool gap = false;
        foreach (WorldTile tile in Raster(points))
        {
            if (tile == last) continue;
            if (!tile.isGoodForBoat())
            {
                gap = true;
                continue;
            }
            if ((gap || !Adjacent(last, tile)) && !Bridge(last, tile, path, BridgeSearch)) return false;
            gap = false;
            path.Add(tile);
            last = tile;
        }
        if (last != end)
        {
            if (!Adjacent(last, end) && !Bridge(last, end, path, BridgeSearch)) return false;
            path.Add(end);
        }
        return true;
    }

    private static IEnumerable<WorldTile> Raster(List<Vector2> points)
    {
        WorldTile previous = null;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            int x0 = Mathf.RoundToInt(points[i].x), y0 = Mathf.RoundToInt(points[i].y);
            int x1 = Mathf.RoundToInt(points[i + 1].x), y1 = Mathf.RoundToInt(points[i + 1].y);
            int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
            for (int guard = 0; guard < 4096; guard++)
            {
                WorldTile tile = World.world.GetTile(x0, y0);
                if (tile != null && tile != previous)
                {
                    previous = tile;
                    yield return tile;
                }
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }
    }

    private static bool Adjacent(WorldTile a, WorldTile b) => Math.Abs(a.x - b.x) <= 1 && Math.Abs(a.y - b.y) <= 1;

    // 两格之间在海面上广度优先找一段(不含两端)接进路径；至多展开 limit 格
    private static bool Bridge(WorldTile from, WorldTile to, List<WorldTile> path, int limit)
    {
        Dictionary<WorldTile, WorldTile> previous = Previous;
        Queue<WorldTile> queue = Frontier;
        previous.Clear();
        queue.Clear();
        previous[from] = null;
        queue.Enqueue(from);
        while (queue.Count > 0 && previous.Count < limit)
        {
            WorldTile tile = queue.Dequeue();
            if (tile == to) break;
            foreach (WorldTile next in tile.neighboursAll ?? Array.Empty<WorldTile>())
            {
                if (next == null || previous.ContainsKey(next) || !next.isGoodForBoat()) continue;
                previous[next] = tile;
                queue.Enqueue(next);
            }
        }
        if (!previous.ContainsKey(to)) return false;
        List<WorldTile> bridge = Gap;
        bridge.Clear();
        for (WorldTile tile = previous[to]; tile != null && tile != from; tile = previous[tile]) bridge.Add(tile);
        bridge.Reverse();
        path.AddRange(bridge);
        bridge.Clear();
        previous.Clear();
        queue.Clear();
        return true;
    }
}
