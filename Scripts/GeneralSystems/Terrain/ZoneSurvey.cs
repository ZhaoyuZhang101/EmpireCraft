using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 从一块地走到各处多远(折成官道的块数)：迁驾、出奔(见 HegemonCourt.Journey)、京师粮路(见 GrainRoute)共用。
// 不下海、不翻高山，side 过不去的无人区不进；toll 是这块地按几倍算，0 不让走；rough 是路外一块折成官道几块；
// 走到 goal 就停；给了 targets(地块编号)的，这些都走到了就停(都不给就一直走到 limit)
internal sealed class ZoneSurvey
{
    private readonly Dictionary<int, float> _cost = new();
    private readonly Dictionary<int, int> _back = new();
    private readonly HashSet<int> _done = new();

    public static ZoneSurvey Of(TileZone from, Kingdom side, Func<TileZone, float> toll, float limit, float rough, TileZone goal = null,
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
        var heap = new MinHeap<TileZone>();
        survey._cost[from.id] = 0f;
        heap.Push(0f, from);
        while (heap.Count > 0)
        {
            TileZone zone = heap.Pop().item;
            if (!survey._done.Add(zone.id)) continue;
            if (zone == goal || left != null && left.Remove(zone.id) && left.Count == 0) break;
            // 迈出这一块要多久看脚下有没有路(同 EmperorTourSystem.Journey)
            float step = RoadNetwork.IsRoad(zone) ? 1f : rough, here = survey._cost[zone.id];
            foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
            {
                if (next == null || next.world_edge || survey._done.Contains(next.id) || TerrainSystem.Impassable(next) || SeaRegionSystem.IsSea(next) ||
                    !TerrainSystem.Crossable(zone, next) || !WildernessPassage.Passable(next, side)) continue;
                float share = toll(next);
                if (share <= 0f) continue;
                // 斜着走也是一块；一样远的先走直的，免得路线来回折
                float total = here + step * share * (next.x != zone.x && next.y != zone.y ? 1.01f : 1f);
                if (total > limit || survey._cost.TryGetValue(next.id, out float known) && known <= total) continue;
                survey._cost[next.id] = total;
                survey._back[next.id] = zone.id;
                heap.Push(total, next);
            }
        }
        return survey;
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
