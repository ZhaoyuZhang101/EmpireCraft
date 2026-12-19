using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.GeneralSystems.WorldMap;

// 城的零碎地块(用户 2026-12-19 "剧本大多数的省份都存在莫名其妙的飞地""比如这些小点")：开局铺地的几道工序(历史行政区范围、州府锚点、
// 法理范围归位、共用省界)各按"离哪座城最近、走得到"分地块，不管分出去的跟城连不连着。宋金东亚中号图 677 座城有 172 座辖地断开，
// 三百来处碎片多半只一块地，落在别的城、别的省、无人区里，成了版图上的小点。铺完地收拢一遍：
//   · 本体：城心那一片(没有就最大的一片)；别的片是碎片。比本体一半还大、又多于 MaxFragment 块的不算(隔着海峡、走廊的两大片)，
//     有剧本刷定地块的不算；城心那片反倒小的，别的小片照剥(城只剩城心一块也比在别处留个小点强)；
//   · 全图的碎片一起拿出来，从挨着稳定的地(各城本体、不算碎片的片、这一轮已归好的块)的那几块剥起，一块块归挨得最多的城
//     (本城、同国、同行政区、同地区的先给)，剥一层再看下一层。只认稳定的地，碎片不交给别城的碎片，免得几座城的碎片挤在一起时来回倒手；
//   · 剩下不挨任何城的：挨着无主陆地的放回无主(进世界后归无人区)，四面是水的海岛不动。
// 只认网格上的归属数组，开局(WorldMapScenario.MendFragments)与编辑器预览共用
public static class ScenarioFragments
{
    public const int MaxFragment = 8;
    public const int Unowned = -1, Water = -2;
    private const int Passes = 4;

    // owner：w×h 网格上每块地归哪座城(城的下标)，Unowned 为无主陆地，Water 为水面或不能领的地；seat：各城城心那块的下标(没有为负)；
    // locked：不动的地块(剧本刷定的)；bonus(碎片所属的城, 接手的城)：本城、同国、同行政区加分，要压过挨着的边数(至多 4)。
    // 直接改 owner，返回改了的地块(下标, 原主人)；同一块改两回记两条
    public static List<(int zone, int from)> Mend(int[] owner, int w, int h, Func<int, int> seat, Func<int, bool> locked, Func<int, int, int> bonus)
    {
        var changed = new List<(int zone, int from)>();
        if (owner == null || w <= 0 || h <= 0 || owner.Length < w * h) return changed;
        var near = new int[4];
        int Around(int z)
        {
            int x = z % w, y = z / w, n = 0;
            if (x > 0) near[n++] = z - 1;
            if (x < w - 1) near[n++] = z + 1;
            if (y > 0) near[n++] = z - w;
            if (y < h - 1) near[n++] = z + w;
            return n;
        }
        for (int pass = 0; pass < Passes; pass++)
        {
            int before = changed.Count;
            // 各城的碎片(记下本城下标)
            var origin = new Dictionary<int, int>();
            var zonesOf = new Dictionary<int, List<int>>();
            for (int z = 0; z < w * h; z++)
                if (owner[z] >= 0)
                {
                    if (!zonesOf.TryGetValue(owner[z], out List<int> list)) zonesOf[owner[z]] = list = new List<int>();
                    list.Add(z);
                }
            foreach (KeyValuePair<int, List<int>> pair in zonesOf)
            {
                List<List<int>> parts = Parts(pair.Value, w, h);
                if (parts.Count <= 1) continue;
                int home = seat?.Invoke(pair.Key) ?? -1;
                List<int> body = parts.FirstOrDefault(part => part.Contains(home)) ?? parts[0];
                foreach (List<int> part in parts)
                {
                    if (part == body || part.Count > MaxFragment && part.Count * 2 > body.Count) continue;
                    if (locked != null && part.Any(locked)) continue;
                    foreach (int z in part) origin[z] = pair.Key;
                }
            }
            if (origin.Count == 0) break;
            var left = new SortedSet<int>(origin.Keys);
            // 一层层剥：这一层按剥之前的归属定，只数挨着的稳定的地
            while (left.Count > 0)
            {
                var layer = new List<(int zone, int to)>();
                foreach (int z in left)
                {
                    int best = -1, bestScore = int.MinValue;
                    int n = Around(z);
                    for (int i = 0; i < n; i++)
                    {
                        int other = owner[near[i]];
                        if (other < 0 || left.Contains(near[i])) continue;
                        int edges = 0;
                        for (int j = 0; j < n; j++)
                            if (owner[near[j]] == other && !left.Contains(near[j])) edges++;
                        int score = edges + (bonus?.Invoke(origin[z], other) ?? 0);
                        if (score > bestScore || score == bestScore && other < best)
                        {
                            best = other;
                            bestScore = score;
                        }
                    }
                    if (best >= 0) layer.Add((z, best));
                }
                if (layer.Count == 0) break;
                foreach ((int z, int to) in layer)
                {
                    if (owner[z] != to)
                    {
                        changed.Add((z, owner[z]));
                        owner[z] = to;
                    }
                    left.Remove(z);
                }
            }
            // 剩下不挨任何城的：连着的一片里有一块挨着无主陆地，整片放回无主；四面是水的海岛不动
            foreach (List<int> rest in Parts(left.ToList(), w, h))
            {
                bool open = false;
                foreach (int z in rest)
                {
                    int n = Around(z);
                    for (int i = 0; i < n && !open; i++) open = owner[near[i]] == Unowned;
                    if (open) break;
                }
                if (!open) continue;
                foreach (int z in rest)
                {
                    changed.Add((z, owner[z]));
                    owner[z] = Unowned;
                }
            }
            if (changed.Count == before) break;
        }
        return changed;
    }

    // 一组地块连成几片(四邻相连)，大的在前
    public static List<List<int>> Parts(List<int> zones, int w, int h)
    {
        var left = new HashSet<int>(zones);
        var parts = new List<List<int>>();
        foreach (int start in zones)
        {
            if (!left.Remove(start)) continue;
            var part = new List<int> { start };
            for (int i = 0; i < part.Count; i++)
            {
                int z = part[i], x = z % w, y = z / w;
                if (x > 0 && left.Remove(z - 1)) part.Add(z - 1);
                if (x < w - 1 && left.Remove(z + 1)) part.Add(z + 1);
                if (y > 0 && left.Remove(z - w)) part.Add(z - w);
                if (y < h - 1 && left.Remove(z + w)) part.Add(z + w);
            }
            parts.Add(part);
        }
        return parts.OrderByDescending(part => part.Count).ToList();
    }
}
