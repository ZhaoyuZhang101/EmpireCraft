using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems;

// 高原外缘只认山口和修通的路(用户 2026-12-18 转群友"怎么上的高原""这也没路啊"，定"收紧")：规划好还没修的路线本来整条都放军队走(见 RoadNetwork.IsTrail)，
// 山脊上一格宽的缺口也算路，外缘四处是看不见的口子。现在没修通的路线翻外缘的那一截，地形上走不通的地块与交界不再放行；
// 山口、谷地本来就走得通，不受影响；路修通了整条照旧放行。三种高原同一条规矩
public static class PlateauRim
{
    public const int Unknown = -1;

    // 路线依次经过的地块各在哪一边(Unknown：外缘那一圈、走不通的山)：从一边到另一边中间的那一截连同两头各多一块，就是翻外缘的地方
    public static bool[] Crossing(IReadOnlyList<int> sides)
    {
        var rim = new bool[sides.Count];
        int last = -1;
        for (int i = 0; i < sides.Count; i++)
        {
            if (sides[i] == Unknown) continue;
            if (last >= 0 && sides[last] != sides[i])
                for (int j = Math.Max(0, last - 1); j <= Math.Min(sides.Count - 1, i + 1); j++) rim[j] = true;
            last = i;
        }
        return rim;
    }

    // 没修通的路线：能放行的地块、交界记进两张表；有翻外缘走不通、没放行的返回真
    internal static bool AddOpen(RoadNetwork.RoadPlan plan, HashSet<int> zones, HashSet<long> edges)
    {
        var sides = new int[plan.zones.Count];
        for (int i = 0; i < sides.Length; i++)
        {
            TileZone zone = ZoneOf(plan.zones[i]);
            byte side = TerrainSystem.PlateauSide(zone);
            sides[i] = side == TerrainSystem.EdgeSide || TerrainSystem.ImpassableTerrain(zone) ? Unknown : side;
        }
        bool[] rim = Crossing(sides);
        var near = new HashSet<int>();
        bool shut = false;
        for (int i = 0; i < rim.Length; i++)
        {
            if (rim[i]) near.Add(plan.zones[i]);
            if (rim[i] && TerrainSystem.ImpassableTerrain(ZoneOf(plan.zones[i]))) shut = true;
            else zones.Add(plan.zones[i]);
        }
        foreach (long edge in plan.edges)
        {
            int a = (int)(edge >> 32), b = (int)(edge & 0xffffffffL);
            if (near.Contains(a) && near.Contains(b) && !TerrainSystem.CrossableTerrain(ZoneOf(a), ZoneOf(b))) shut = true;
            else edges.Add(edge);
        }
        return shut;
    }

    private static TileZone ZoneOf(int id)
    {
        List<TileZone> all = World.world?.zone_calculator?.zones;
        return all != null && id >= 0 && id < all.Count ? all[id] : null;
    }
}
