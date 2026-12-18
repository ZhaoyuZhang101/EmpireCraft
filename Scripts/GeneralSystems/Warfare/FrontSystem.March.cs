using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 行军寻路挪到后台(用户 2026-12-15 "就不能挂后台吗"，选"再挪寻路和画布上色")：
//   · 主线程抄数据：地形、归属、无人区、路线用战线段那份快照(见 FrontSystem.Parallel，一月一取)，官道、城墙、时令、敌友另抄；
//   · 工作线程寻路(同 CorpsSystem.SearchBoth，一步不差)，只读抄下来的；军队等下一拍来取，进度不丢；
//   · 路线落地后照旧每走一步现查城墙与无人区(见 CorpsSystem.NextStep)，这期间关门易手、路荒了会重寻。
// 没有可用的快照(没人打仗时不取)、碰到主线程还没判过的城墙交界、后台出错：都退回主线程照原样寻。独立核心照旧当场寻
public static partial class FrontSystem
{
    internal enum MarchReply { Unavailable, Waiting, Ready }

    // 快照至多用这么久(世界时间，两个月)；同时在寻的份数；寻好没人来取的留多少帧、一份至多等多少帧
    private const double MarchSnapshotSeconds = 10d;
    private const int MarchJobs = 6, MarchKeepFrames = 600, MarchPatience = 180;
    // 诊断用
    public static int MarchSearched, MarchFellBack, MarchVerified, MarchMismatches;

    private sealed class MarchSide
    {
        public byte[] Relation;
        public HashSet<int> Gates;
    }

    // 寻路另要的几样：建好以后不再改(Sides 只由主线程碰)
    private sealed class MarchMap
    {
        public Snapshot Snap;
        public HashSet<int> Roads;
        public WallPassage.Copy Walls;
        // 各种地形走不走得快：地形本身、眼下的时令
        public bool[] Slow;
        public readonly Dictionary<Kingdom, MarchSide> Sides = new();
    }

    private sealed class MarchJob
    {
        public MarchMap Map;
        public MarchSide Side;
        public TileZone From, To;
        public int Way, Frame, WallBlocked;
        public long Owner;
        public float OffRoad, Rough;
        public bool Exhausted, NeedsMain;
        public List<int> Path, Expected;
        public Exception Error;
        public Task Task;
    }

    private static MarchMap _marchMap;
    private static readonly Dictionary<long, MarchJob> Marches = new();
    private static readonly List<long> StaleMarches = new();
    private static int _marchPruneFrame;

    private static void ResetMarch()
    {
        _marchMap = null;
        Marches.Clear();
        _marchPruneFrame = 0;
    }

    // 这支军从 from 到 to 的路：寻好了交出来(走不通为空)，没寻好就等，后台寻不了的由主线程自己寻
    internal static MarchReply AskMarch(long corps, Kingdom side, TileZone from, TileZone to, CorpsArmSystem.Arm arm,
        out List<int> path, out int wallBlocked)
    {
        path = null;
        wallBlocked = 0;
        if (!InBackground || side?.data == null) return MarchReply.Unavailable;
        int frame = Time.frameCount;
        if (Marches.TryGetValue(corps, out MarchJob job))
        {
            if (job.From == from && job.To == to)
            {
                if (!job.Task.IsCompleted)
                {
                    if (frame - job.Frame < MarchPatience) return MarchReply.Waiting;
                    Marches.Remove(corps);
                    return MarchReply.Unavailable;
                }
                Marches.Remove(corps);
                return Collect(job, out path, out wallBlocked);
            }
            // 走偏了、改派了：那份不要了
            Marches.Remove(corps);
        }
        MarchMap map = MapForMarch();
        if (map == null) return MarchReply.Unavailable;
        // 隔着过不去、绕不过去的无人区：到不了，不必寻(同 SearchPath)
        int way = WildernessPassage.Way(side);
        if (from != to && WildernessPassage.Active && WildernessPassage.Open(from, way) && !WildernessPassage.Reachable(from, to, side))
            return MarchReply.Ready;
        Prune(frame);
        // 身旁的友军正往同一处寻：等它寻好了沿用(见 CorpsSystem.SharedPath)，不各寻一份
        foreach (MarchJob other in Marches.Values)
            if (other.Owner == side.id && frame - other.Frame < MarchPatience && frame >= other.Frame &&
                CorpsSystem.PathEstimate(other.To, to) <= CorpsSystem.NearGoal && CorpsSystem.PathEstimate(other.From, from) <= CorpsSystem.NearGoal)
                return MarchReply.Waiting;
        if (Marches.Values.Count(other => !other.Task.IsCompleted) >= MarchJobs) return MarchReply.Waiting;
        job = new MarchJob
        {
            Map = map, Owner = side.id, Side = SideForMarch(map, side), From = from, To = to, Way = way, Frame = frame,
            OffRoad = 1f / Mathf.Max(0.1f, CorpsArmSystem.OffRoad(arm)), Rough = 1f / Mathf.Max(0.1f, CorpsArmSystem.Rough(arm))
        };
        if (VerifyParallelSectors) job.Expected = CorpsSystem.SearchBoth(from, to, arm, side);
        MarchJob mine = job;
        job.Task = Task.Run(() => RunMarch(mine));
        // 归属表有人在读就另起一份，不就地改(见 TakeSnapshot)
        Running.Add(job.Task);
        Marches[corps] = job;
        return MarchReply.Waiting;
    }

    private static MarchReply Collect(MarchJob job, out List<int> path, out int wallBlocked)
    {
        path = null;
        wallBlocked = job.WallBlocked;
        if (job.Error != null)
            LogService.LogWarning($"[EmpireCraft][军团] 后台寻路出错，改由主线程寻: {job.Error}");
        if (job.Error != null || job.NeedsMain)
        {
            // 缺的城墙交界由主线程这一回判好，下一份快照就有了
            if (ReferenceEquals(_marchMap, job.Map)) _marchMap = null;
            MarchFellBack++;
            return MarchReply.Unavailable;
        }
        path = job.Path;
        MarchSearched++;
        if (VerifyParallelSectors)
        {
            MarchVerified++;
            bool same = path == null ? job.Expected == null : job.Expected != null && path.SequenceEqual(job.Expected);
            if (!same && MarchMismatches++ < 20)
                LogService.LogWarning($"[EmpireCraft][寻路核对] {job.From.id}→{job.To.id} 后台 {path?.Count ?? -1} 块，主线程 {job.Expected?.Count ?? -1} 块");
        }
        return MarchReply.Ready;
    }

    // 寻好了一直没人来取的(军没了、改坐船了)
    private static void Prune(int frame)
    {
        if (frame - _marchPruneFrame < MarchKeepFrames && frame >= _marchPruneFrame) return;
        _marchPruneFrame = frame;
        StaleMarches.Clear();
        foreach (KeyValuePair<long, MarchJob> pair in Marches)
            if (pair.Value.Task.IsCompleted && frame - pair.Value.Frame >= MarchKeepFrames) StaleMarches.Add(pair.Key);
        foreach (long id in StaleMarches) Marches.Remove(id);
    }

    private static MarchMap MapForMarch()
    {
        if (VerifyParallelSectors && _terrainFlags != null)
        {
            // 核对：当场取一份，好同当场寻的比
            TakeSnapshot();
            _marchMap = null;
        }
        Snapshot snap = _snap;
        double age = World.world.getCurWorldTime() - snap.Now;
        if (snap.Owner == null || snap.Terrain == null || snap.Kind == null || age < 0d || age > MarchSnapshotSeconds) return null;
        if (_marchMap != null && ReferenceEquals(_marchMap.Snap, snap)) return _marchMap;
        using (FrameProfiler.Measure("行军·寻路取快照"))
        {
            var slow = new bool[Enum.GetValues(typeof(FrontTerrain)).Length];
            for (int i = 0; i < slow.Length; i++)
                slow[i] = TerrainSystem.Effect((FrontTerrain)i).SlowMarch || WarWeather.SlowsMarch((FrontTerrain)i);
            return _marchMap = new MarchMap { Snap = snap, Roads = RoadNetwork.RoadZonesCopy(), Walls = WallPassage.TakeCopy(), Slow = slow };
        }
    }

    // 归属表里各国的编号与快照同一回取的(见 TakeSnapshot)，敌友一份快照里每国只问一次
    private static MarchSide SideForMarch(MarchMap map, Kingdom side)
    {
        if (map.Sides.TryGetValue(side, out MarchSide known)) return known;
        Kingdom realm = Realm(side);
        bool gone = side.isRekt();
        CollectGrantHosts(side, realm);
        var relation = new byte[Slots.Count];
        for (int i = 0; i < relation.Length; i++) relation[i] = RelationOf(side, realm, gone, i, true);
        return map.Sides[side] = new MarchSide { Relation = relation, Gates = map.Walls?.OpenTo(side) };
    }

    #region 工作线程

    private sealed class MarchScratch
    {
        public int Pass, Closed;
        public int[] Seen = Array.Empty<int>(), Done = Array.Empty<int>(), Previous = Array.Empty<int>();
        public float[] Cost = Array.Empty<float>();
        public readonly List<(float key, TileZone zone)> Open = new();
        public readonly HashSet<int> Around = new();
        public readonly Queue<TileZone> Queue = new();

        public void Begin(int size)
        {
            if (Seen.Length < size)
            {
                Seen = new int[size];
                Done = new int[size];
                Previous = new int[size];
                Cost = new float[size];
                Pass = 0;
            }
            if (Pass == int.MaxValue)
            {
                Array.Clear(Seen, 0, Seen.Length);
                Array.Clear(Done, 0, Done.Length);
                Pass = 0;
            }
            Pass++;
            Closed = 0;
            Open.Clear();
        }
    }

    [ThreadStatic] private static MarchScratch _marchScratch;

    private static void RunMarch(MarchJob job)
    {
        try
        {
            job.Path = SearchMarch(job, CorpsSystem.ForeignStep, CorpsSystem.EnemyStep, 1f);
            if (job.Path == null && job.Exhausted && !job.NeedsMain) job.Path = SearchMarch(job, 1f, 1f, job.OffRoad);
        }
        catch (Exception exception)
        {
            job.Error = exception;
        }
    }

    private static int MarchOwner(MarchJob job, TileZone zone)
    {
        int[] owner = job.Map.Snap.Owner;
        return zone.id < owner.Length ? owner[zone.id] : -1;
    }

    private static bool MarchOpen(MarchJob job, TileZone zone)
    {
        byte[] wild = job.Map.Snap.Wild;
        return wild == null || zone.id >= wild.Length || (wild[zone.id] & job.Way) == 0;
    }

    private static bool MarchWalled(MarchJob job, TileZone from, TileZone to)
    {
        if (job.Map.Walls == null) return false;
        bool blocked = job.Map.Walls.Blocks(from, to, job.Side.Gates, out bool unknown);
        if (unknown) job.NeedsMain = true;
        if (blocked) job.WallBlocked++;
        return blocked;
    }

    // 同 CorpsSystem.SearchPath
    private static List<int> SearchMarch(MarchJob job, float foreignStep, float enemyStep, float estimate)
    {
        Snapshot snap = job.Map.Snap;
        TileZone from = job.From, to = job.To;
        MarchScratch work = _marchScratch ??= new MarchScratch();
        job.Exhausted = false;
        job.WallBlocked = 0;
        bool wild = snap.Wild != null, stranded = wild && !MarchOpen(job, from);
        if (job.Map.Walls != null && from != to && MarchEnclosed(job, work, stranded)) return null;
        if (job.NeedsMain) return null;
        if (CorpsSystem.PathEstimate(from, to) >= CorpsSystem.LongPathZones) estimate *= CorpsSystem.LongPathWeight;
        work.Begin(snap.Owner.Length);
        int[] seen = work.Seen, done = work.Done, previous = work.Previous;
        float[] cost = work.Cost;
        int pass = work.Pass;
        seen[from.id] = pass;
        cost[from.id] = 0f;
        previous[from.id] = -1;
        work.Open.Add((0f, from));
        bool pocketChecked = false;
        while (work.Open.Count > 0 && work.Closed < CorpsSystem.MaxPathSearch)
        {
            TileZone zone = CorpsSystem.PopMin(work.Open);
            if (zone == to) break;
            if (done[zone.id] == pass) continue;
            done[zone.id] = pass;
            work.Closed++;
            if (!pocketChecked && work.Closed >= CorpsSystem.PocketCheckAfter)
            {
                pocketChecked = true;
                if (MarchPocketed(snap, work, from, to)) return null;
            }
            float here = cost[zone.id];
            TileZone[] around = zone.neighbours_all;
            if (around == null) continue;
            for (int i = 0; i < around.Length; i++)
            {
                TileZone next = around[i];
                if (next == null || done[next.id] == pass) continue;
                if (next != to && (Blocked(snap, next) || Sea(snap, next))) continue;
                if (!CrossesInto(snap, snap.Cross8, zone, next, i)) continue;
                if (MarchWalled(job, zone, next)) continue;
                if (job.NeedsMain) return null;
                bool wilderness = wild && !MarchOpen(job, next);
                if (wilderness && next != to && MarchOpen(job, zone)) continue;
                float step = job.Map.Roads.Contains(next.id) || Seat(snap, next) ? 1f : job.OffRoad;
                if (job.Map.Slow[snap.Kind[next.id]]) step *= job.Rough;
                int owner = next == to ? -1 : MarchOwner(job, next);
                if (owner >= 0)
                {
                    byte relation = job.Side.Relation[owner];
                    if (!wilderness && (relation & (RelWild | RelFriendly | RelHostile | RelGrants)) == 0) step *= foreignStep;
                    if ((relation & RelHostile) != 0) step *= enemyStep;
                }
                if (wilderness) step *= CorpsSystem.ForeignStep;
                if (next.x != zone.x && next.y != zone.y) step *= 1.41f;
                float total = here + step;
                if (seen[next.id] == pass && cost[next.id] <= total) continue;
                seen[next.id] = pass;
                cost[next.id] = total;
                previous[next.id] = zone.id;
                CorpsSystem.PushHeap(work.Open, (total + estimate * CorpsSystem.PathEstimate(next, to), next));
            }
        }
        work.Open.Clear();
        if (seen[to.id] != pass)
        {
            job.Exhausted = work.Closed >= CorpsSystem.MaxPathSearch;
            return null;
        }
        var path = new List<int>();
        for (int id = to.id; id != -1; id = previous[id]) path.Add(id);
        path.Reverse();
        return path;
    }

    // 同 CorpsSystem.Enclosed
    private static bool MarchEnclosed(MarchJob job, MarchScratch work, bool stranded)
    {
        Snapshot snap = job.Map.Snap;
        HashSet<int> seen = work.Around;
        Queue<TileZone> queue = work.Queue;
        seen.Clear();
        queue.Clear();
        seen.Add(job.To.id);
        queue.Enqueue(job.To);
        while (queue.Count > 0)
        {
            if (seen.Count > CorpsSystem.EnclosureSearch) return false;
            TileZone zone = queue.Dequeue();
            TileZone[] around = zone.neighbours_all;
            if (around == null) continue;
            for (int i = 0; i < around.Length; i++)
            {
                TileZone next = around[i];
                if (next == null || seen.Contains(next.id)) continue;
                if (MarchWalled(job, next, zone)) continue;
                if (job.NeedsMain || next == job.From) return false;
                if (Blocked(snap, next) || Sea(snap, next) || !CrossesInto(snap, snap.Cross8, zone, next, i)) continue;
                if (!stranded && !MarchOpen(job, next)) continue;
                seen.Add(next.id);
                queue.Enqueue(next);
            }
        }
        return true;
    }

    // 同 CorpsSystem.Pocketed(不记下来：反正不占主线程)
    private static bool MarchPocketed(Snapshot snap, MarchScratch work, TileZone from, TileZone to)
    {
        HashSet<int> seen = work.Around;
        Queue<TileZone> queue = work.Queue;
        seen.Clear();
        queue.Clear();
        seen.Add(to.id);
        queue.Enqueue(to);
        while (queue.Count > 0)
        {
            TileZone zone = queue.Dequeue();
            TileZone[] around = zone.neighbours_all;
            if (around == null) continue;
            for (int i = 0; i < around.Length; i++)
            {
                TileZone next = around[i];
                if (next == null || seen.Contains(next.id)) continue;
                if (Blocked(snap, next) || Sea(snap, next) || !CrossesInto(snap, snap.Cross8, zone, next, i)) continue;
                if (seen.Count >= CorpsSystem.PocketSearch) return false;
                seen.Add(next.id);
                queue.Enqueue(next);
            }
        }
        if (seen.Contains(from.id)) return false;
        TileZone[] near = from.neighbours_all;
        for (int i = 0; near != null && i < near.Length; i++)
            if (near[i] != null && seen.Contains(near[i].id) && CrossesInto(snap, snap.Cross8, from, near[i], i)) return false;
        return true;
    }

    #endregion
}
