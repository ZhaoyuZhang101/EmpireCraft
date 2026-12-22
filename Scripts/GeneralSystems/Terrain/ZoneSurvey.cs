using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 从一块地走到各处多远(折成官道的块数)：迁驾、出奔(见 HegemonCourt.Journey)、京师粮路(见 GrainRoute)共用。
// 不下海、不翻高山，side 过不去的无人区不进；toll 是这块地按几倍算，0 不让走；rough 是路外一块折成官道几块；
// 走到 goal 就停；给了 targets(地块编号)的，这些都走到了就停(都不给就一直走到 limit)。
// 可以分段走(京师粮路分帧走，见 GrainRoute)：Begin 只起步，Step 每回走一截；Of 起步后一口气走完
internal sealed class ZoneSurvey
{
    private readonly Dictionary<int, float> _cost = new();
    private readonly Dictionary<int, int> _back = new();
    private readonly HashSet<int> _done = new();
    // 没走完时留着这一趟的堆和条件，走完清空
    private MinHeap<TileZone> _heap;
    private HashSet<int> _left;
    private Kingdom _side;
    private Func<TileZone, float> _toll;
    private float _limit, _rough;
    private TileZone _goal;

    public static ZoneSurvey Of(TileZone from, Kingdom side, Func<TileZone, float> toll, float limit, float rough, TileZone goal = null,
        ICollection<int> targets = null)
    {
        ZoneSurvey survey = Begin(from, side, toll, limit, rough, goal, targets);
        while (survey.Step(int.MaxValue))
        {
        }
        return survey;
    }

    // 只起步不走；走完之前 To、Reaches、Path 只认已经走到的
    public static ZoneSurvey Begin(TileZone from, Kingdom side, Func<TileZone, float> toll, float limit, float rough, TileZone goal = null,
        ICollection<int> targets = null)
    {
        var survey = new ZoneSurvey();
        if (from == null) return survey;
        HashSet<int> left = targets == null ? null : new HashSet<int>(targets);
        left?.Remove(from.id);
        if (left != null && left.Count == 0 && goal == null)
        {
            survey._cost[from.id] = 0f;
            survey._done.Add(from.id);
            return survey;
        }
        survey._heap = new MinHeap<TileZone>();
        survey._left = left;
        survey._side = side;
        survey._toll = toll;
        survey._limit = limit;
        survey._rough = rough;
        survey._goal = goal;
        survey._cost[from.id] = 0f;
        survey._heap.Push(0f, from);
        return survey;
    }

    // 往下走，至多出堆 pops 块；还没走完返回 true
    public bool Step(int pops)
    {
        MinHeap<TileZone> heap = _heap;
        if (heap == null) return false;
        HashSet<int> left = _left;
        Kingdom side = _side;
        Func<TileZone, float> toll = _toll;
        float limit = _limit, rough = _rough;
        TileZone goal = _goal;
        while (heap.Count > 0)
        {
            if (pops-- <= 0) return true;
            TileZone zone = heap.Pop().item;
            if (!_done.Add(zone.id)) continue;
            if (zone == goal || left != null && left.Remove(zone.id) && left.Count == 0) break;
            // 迈出这一块要多久看脚下有没有路(同 EmperorTourSystem.Journey)
            float step = RoadNetwork.IsRoad(zone) ? 1f : rough, here = _cost[zone.id];
            foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
            {
                if (next == null || next.world_edge || _done.Contains(next.id) || TerrainSystem.Impassable(next) || SeaRegionSystem.IsSea(next) ||
                    !TerrainSystem.Crossable(zone, next) || !WildernessPassage.Passable(next, side)) continue;
                float share = toll(next);
                if (share <= 0f) continue;
                // 斜着走也是一块；一样远的先走直的，免得路线来回折
                float total = here + step * share * (next.x != zone.x && next.y != zone.y ? 1.01f : 1f);
                if (total > limit || _cost.TryGetValue(next.id, out float known) && known <= total) continue;
                _cost[next.id] = total;
                _back[next.id] = zone.id;
                heap.Push(total, next);
            }
        }
        _heap = null;
        _left = null;
        _side = null;
        _toll = null;
        _goal = null;
        return false;
    }

    public float To(TileZone zone) => zone != null && _done.Contains(zone.id) ? _cost[zone.id] : float.PositiveInfinity;

    public bool Reaches(TileZone zone) => zone != null && _done.Contains(zone.id);

    public List<int> Path(TileZone zone)
    {
        if (float.IsInfinity(To(zone))) return null;
        var path = new List<int> { zone.id };
        for (int id = zone.id; _back.TryGetValue(id, out int back); id = back) path.Add(back);
        path.Reverse();
        return path;
    }
}
