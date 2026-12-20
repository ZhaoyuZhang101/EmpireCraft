using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一国的地按相连(上下左右挨着)分片。一次扫完，不分帧：五千来块地一两毫秒，分帧扫反而扫不完——
// 大国天天有地块进出，扫到一半版图就变了只好作废(用户 2026-12-21 盛唐局的辽 57 年没审成一回飞地，许州在越境内嵌了十几年)
public static class RealmPieces
{
    private static int[] _marks = Array.Empty<int>();
    private static int _stamp;

    private static int Mark(TileZone zone) => zone.id >= 0 && zone.id < _marks.Length ? _marks[zone.id] : 0;

    private static void Set(TileZone zone, int mark)
    {
        if (zone.id < 0) return;
        if (zone.id >= _marks.Length) Array.Resize(ref _marks, Math.Max(zone.id + 1, _marks.Length * 2));
        _marks[zone.id] = mark;
    }

    // cities 有陆地的地块分成几片；link：不算进哪一片、只用来连通的地块(本国的无人区)
    public static List<List<TileZone>> Split(IEnumerable<City> cities, Func<TileZone, bool> link)
    {
        if (_stamp > int.MaxValue - 4)
        {
            _stamp = 0;
            Array.Clear(_marks, 0, _marks.Length);
        }
        int held = ++_stamp, seen = ++_stamp;
        var roots = new List<TileZone>();
        foreach (City city in cities)
        {
            if (city?.zones == null) continue;
            foreach (TileZone zone in city.zones)
            {
                if (zone == null || zone.city != city || zone.tiles_with_ground <= 0 || Mark(zone) == held) continue;
                Set(zone, held);
                roots.Add(zone);
            }
        }
        var pieces = new List<List<TileZone>>();
        var frontier = new Queue<TileZone>();
        foreach (TileZone root in roots)
        {
            if (Mark(root) != held) continue;
            var piece = new List<TileZone> { root };
            pieces.Add(piece);
            Set(root, seen);
            frontier.Enqueue(root);
            while (frontier.Count > 0)
                foreach (TileZone next in frontier.Dequeue().neighbours ?? Array.Empty<TileZone>())
                {
                    if (next == null) continue;
                    int mark = Mark(next);
                    if (mark == seen) continue;
                    if (mark == held) piece.Add(next);
                    else if (link == null || !link(next)) continue;
                    Set(next, seen);
                    frontier.Enqueue(next);
                }
        }
        return pieces;
    }
}
