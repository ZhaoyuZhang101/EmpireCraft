using System;
using System.Collections.Generic;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 近景精细路网的几何(见 RoadFineOverlay)：只用拷出来的路格算，不碰世界对象，在后台线程跑。
//   · 修通的路格细化成一格宽的骨架(Guo-Hall)：两三格宽挤在一起的几条路收成一条；
//   · 按岔口、断头、换墨色的地方断成一段段，每段拉直(Douglas-Peucker)、削角两遍，岔口那格两段共用，接得上；
//   · 落到细格(一格 Scale×Scale)：一像素的线按走向往旁边加宽，下方(竖走的在右边)一格投影，过水的格两边描栏杆；
//     土路、在修的路、无人区小径、航线断续地画；按 ChunkTiles 格见方的块收好，投影、栏杆在前，路面按墨色由下往上排在后。
internal static class RoadFineGeometry
{
    // 一格几个细格：同城市精细层(PureMapPatch.DetailScale)，路与城的像素一样大
    internal const int Scale = 4, ChunkTiles = 32, Size = ChunkTiles * Scale;

    // 墨色(上色表的下标)，画的先后：小径航线在最底，往上土路、在修、驿道、官道、公路、柏油、丝路
    internal const byte None = 0, Dirt = 1, Post = 2, Official = 3, Highway = 4, Asphalt = 5, Building = 6, Silk = 7, Trail = 8, Lane = 9,
        Shadow = 10, Rail = 11;
    internal static readonly Color32[] Inks =
    {
        new(0, 0, 0, 0), new(176, 158, 118, 235), new(226, 208, 160, 255), new(248, 228, 176, 255), new(250, 212, 132, 255),
        new(232, 166, 92, 255), new(150, 142, 124, 215), new(206, 98, 78, 255), new(168, 150, 110, 175), new(178, 172, 150, 165),
        new(20, 18, 14, 120), new(64, 52, 40, 225)
    };
    internal static readonly int[] Priority = { 0, 3, 4, 5, 6, 7, 2, 8, 1, 1, 0, 0 };
    private static readonly int[] Width = { 0, 1, 1, 2, 2, 3, 1, 2, 1, 1, 0, 0 };
    // 断续的：画几格、空几格(0 为实线)
    private static readonly int[] DashOn = { 0, 2, 0, 0, 0, 0, 3, 0, 1, 3, 0, 0 }, DashOff = { 0, 1, 0, 0, 0, 0, 2, 0, 2, 3, 0, 0 };
    private static readonly bool[] Shaded = { false, false, true, true, true, true, false, true, false, false, false, false };

    // 拷出来的路格(格号、墨色、是否过水)、小径与航线的折线(格坐标)
    internal sealed class Input
    {
        public int Width, Height;
        public readonly List<int> Tiles = new();
        public readonly List<byte> Kinds = new();
        public readonly HashSet<int> Wet = new();
        public readonly List<Vector2[]> Trails = new(), Lanes = new();
    }

    // 后台算好的：每块按画的先后排好的细格(块内 x 7 位、y 7 位、墨色 4 位)
    internal sealed class Result
    {
        public int Cols;
        public readonly Dictionary<int, int[]> Chunks = new();
    }

    private static byte[] _grid = new byte[0];

    internal static Result Build(Input s)
    {
        int w = s.Width, h = s.Height;
        var result = new Result { Cols = (w + ChunkTiles - 1) / ChunkTiles };
        var emit = new Emitter(w * Scale, h * Scale, result.Cols, s.Wet, w);
        if (_grid.Length < w * h) _grid = new byte[w * h];
        byte[] grid = _grid;
        Array.Clear(grid, 0, w * h);
        var live = new List<int>(s.Tiles.Count);
        for (int i = 0; i < s.Tiles.Count; i++)
        {
            int id = s.Tiles[i];
            if (id < 0 || id >= w * h) continue;
            if (grid[id] == None) live.Add(id);
            // 一格有两种墨色(在修的段压在修通的路上)：留画得靠上的
            if (grid[id] == None || Priority[s.Kinds[i]] > Priority[grid[id]]) grid[id] = s.Kinds[i];
        }
        Thin(grid, live, w, h);
        var chains = new List<(List<int> tiles, byte kind)>();
        Trace(grid, live, w, h, chains);
        // 小径、航线最先画(压在最底)，再按墨色由下往上
        foreach (Vector2[] line in s.Trails) emit.Line(Fine(line), Trail);
        foreach (Vector2[] line in s.Lanes) emit.Line(Fine(line), Lane);
        chains.Sort((a, b) => Priority[a.kind].CompareTo(Priority[b.kind]));
        foreach ((List<int> tiles, byte kind) in chains)
        {
            var points = new List<Vector2>(tiles.Count);
            foreach (int id in tiles) points.Add(new Vector2(id % w, id / w));
            emit.Line(Fine(Chaikin(Chaikin(Simplify(points, 0.8f)))), kind);
        }
        emit.Finish(result.Chunks);
        return result;
    }

    // 格坐标 → 细格坐标(格心落在本格四个细格正中)
    private static List<Vector2> Fine(IList<Vector2> points)
    {
        var fine = new List<Vector2>(points.Count);
        foreach (Vector2 p in points) fine.Add(new Vector2(p.x * Scale + Scale * 0.5f, p.y * Scale + Scale * 0.5f));
        return fine;
    }

    // 细化成一格宽的骨架(Guo-Hall 两步交替)：两三格宽的并行路收成一条线，端点不缩
    private static void Thin(byte[] grid, List<int> live, int w, int h)
    {
        var doomed = new List<int>();
        for (int round = 0; round < 64; round++)
        {
            bool changed = false;
            for (int step = 0; step < 2; step++)
            {
                doomed.Clear();
                foreach (int id in live)
                    if (grid[id] != None && Deletable(grid, id % w, id / w, w, h, step)) doomed.Add(id);
                foreach (int id in doomed) grid[id] = None;
                changed |= doomed.Count > 0;
            }
            if (!changed) break;
            live.RemoveAll(id => grid[id] == None);
        }
    }

    private static bool Deletable(byte[] grid, int x, int y, int w, int h, int step)
    {
        int p2 = On(grid, x, y + 1, w, h), p3 = On(grid, x + 1, y + 1, w, h), p4 = On(grid, x + 1, y, w, h), p5 = On(grid, x + 1, y - 1, w, h);
        int p6 = On(grid, x, y - 1, w, h), p7 = On(grid, x - 1, y - 1, w, h), p8 = On(grid, x - 1, y, w, h), p9 = On(grid, x - 1, y + 1, w, h);
        int c = (1 - p2 & (p3 | p4)) + (1 - p4 & (p5 | p6)) + (1 - p6 & (p7 | p8)) + (1 - p8 & (p9 | p2));
        int n1 = (p9 | p2) + (p3 | p4) + (p5 | p6) + (p7 | p8), n2 = (p2 | p3) + (p4 | p5) + (p6 | p7) + (p8 | p9);
        int n = Math.Min(n1, n2);
        int m = step == 0 ? (p6 | p7 | (1 - p9)) & p8 : (p2 | p3 | (1 - p5)) & p4;
        return c == 1 && n >= 2 && n <= 3 && m == 0;
    }

    private static int On(byte[] grid, int x, int y, int w, int h) => x >= 0 && y >= 0 && x < w && y < h && grid[y * w + x] != None ? 1 : 0;

    private static readonly int[] Dx = { 0, 1, 0, -1, 1, 1, -1, -1 }, Dy = { 1, 0, -1, 0, 1, -1, -1, 1 };

    // 骨架上相连的格：正邻；斜邻只在两旁的正邻都不在骨架上时才算(不然拐角处连成小三角，岔口认不准)
    private static int Links(byte[] grid, int id, int w, int h, int[] buffer)
    {
        int x = id % w, y = id / w, count = 0;
        for (int k = 0; k < 8; k++)
        {
            int nx = x + Dx[k], ny = y + Dy[k];
            if (On(grid, nx, ny, w, h) == 0) continue;
            if (k >= 4 && (On(grid, x + Dx[k], y, w, h) == 1 || On(grid, x, y + Dy[k], w, h) == 1)) continue;
            buffer[count++] = ny * w + nx;
        }
        return count;
    }

    // 按岔口、断头、换墨色的地方断成一段段(两头的格都算进去，相邻两段共用岔口那格，接得上)
    private static void Trace(byte[] grid, List<int> live, int w, int h, List<(List<int>, byte)> chains)
    {
        var buffer = new int[8];
        var walk = new int[8];
        var node = new HashSet<int>();
        foreach (int id in live)
        {
            int count = Links(grid, id, w, h, buffer);
            bool isNode = count != 2;
            for (int k = 0; k < count && !isNode; k++) isNode = grid[buffer[k]] != grid[id];
            if (isNode) node.Add(id);
        }
        var seen = new HashSet<int>();
        var used = new HashSet<long>();
        foreach (int start in node)
        {
            int count = Links(grid, start, w, h, buffer);
            for (int k = 0; k < count; k++)
            {
                int first = buffer[k];
                if (!used.Add((long)start << 32 | (uint)first)) continue;
                var tiles = new List<int> { start };
                int previous = start, current = first;
                while (!node.Contains(current) && seen.Add(current))
                {
                    tiles.Add(current);
                    int links = Links(grid, current, w, h, walk), next = -1;
                    for (int j = 0; j < links; j++)
                        if (walk[j] != previous) next = walk[j];
                    if (next < 0) break;
                    previous = current;
                    current = next;
                }
                if (node.Contains(current))
                {
                    tiles.Add(current);
                    used.Add((long)current << 32 | (uint)previous);
                }
                chains.Add((tiles, KindOf(grid, tiles)));
            }
        }
        // 没有岔口的一圈(环路)
        foreach (int id in live)
        {
            if (node.Contains(id) || !seen.Add(id)) continue;
            var tiles = new List<int> { id };
            int previous = -1, current = id;
            while (true)
            {
                int links = Links(grid, current, w, h, walk), next = -1;
                for (int j = 0; j < links; j++)
                    if (walk[j] != previous && (walk[j] == id || !seen.Contains(walk[j]))) next = walk[j];
                if (next < 0) break;
                tiles.Add(next);
                if (next == id || !seen.Add(next)) break;
                previous = current;
                current = next;
            }
            chains.Add((tiles, KindOf(grid, tiles)));
        }
    }

    // 一段的墨色：中间格的；只有两头两格(岔口直接相连)的取靠下的那种
    private static byte KindOf(byte[] grid, List<int> tiles)
    {
        if (tiles.Count > 2) return grid[tiles[1]];
        byte a = grid[tiles[0]], b = grid[tiles[tiles.Count - 1]];
        return Priority[a] <= Priority[b] ? a : b;
    }

    // 拉直(Douglas-Peucker，两头不动)
    private static List<Vector2> Simplify(List<Vector2> points, float tolerance)
    {
        if (points.Count < 3) return points;
        var keep = new bool[points.Count];
        keep[0] = keep[points.Count - 1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, points.Count - 1));
        while (stack.Count > 0)
        {
            (int a, int b) = stack.Pop();
            Vector2 pa = points[a], pb = points[b], d = pb - pa;
            float length = d.magnitude, worst = -1f;
            int index = -1;
            for (int i = a + 1; i < b; i++)
            {
                Vector2 p = points[i];
                float off = length < 1e-4f ? (p - pa).magnitude : Mathf.Abs(d.x * (pa.y - p.y) - d.y * (pa.x - p.x)) / length;
                if (off > worst)
                {
                    worst = off;
                    index = i;
                }
            }
            if (index < 0 || worst <= tolerance) continue;
            keep[index] = true;
            stack.Push((a, index));
            stack.Push((index, b));
        }
        var result = new List<Vector2>();
        for (int i = 0; i < points.Count; i++)
            if (keep[i]) result.Add(points[i]);
        return result;
    }

    // 削角一遍(两头不动)
    private static List<Vector2> Chaikin(List<Vector2> points)
    {
        if (points.Count < 3) return points;
        var result = new List<Vector2>(points.Count * 2) { points[0] };
        for (int i = 0; i + 1 < points.Count; i++)
        {
            Vector2 a = points[i], b = points[i + 1];
            if (i > 0) result.Add(Vector2.Lerp(a, b, 0.25f));
            if (i + 2 < points.Count) result.Add(Vector2.Lerp(a, b, 0.75f));
        }
        result.Add(points[points.Count - 1]);
        return result;
    }

    // 落细格：折线逐段走成一像素的线，按段的走向往旁边加宽，带投影、过水的栏杆；按块收好(投影、栏杆先画，路面压在上面)
    private sealed class Emitter
    {
        private readonly int _w, _h, _cols, _tileWidth;
        private readonly HashSet<int> _wet;
        private readonly Dictionary<int, List<int>> _under = new(), _rails = new(), _over = new();

        public Emitter(int w, int h, int cols, HashSet<int> wet, int tileWidth)
        {
            _w = w;
            _h = h;
            _cols = cols;
            _wet = wet;
            _tileWidth = tileWidth;
        }

        public void Line(List<Vector2> points, byte kind)
        {
            if (points.Count < 2) return;
            int width = Width[kind], low = -(width / 2), high = low + width - 1, walked = 0;
            int lastX = int.MinValue, lastY = int.MinValue;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                int x0 = Mathf.FloorToInt(points[i].x), y0 = Mathf.FloorToInt(points[i].y);
                int x1 = Mathf.FloorToInt(points[i + 1].x), y1 = Mathf.FloorToInt(points[i + 1].y);
                int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
                bool across = dx >= -dy;
                for (int guard = 0; guard < 1 << 16; guard++)
                {
                    if (x0 != lastX || y0 != lastY)
                    {
                        lastX = x0;
                        lastY = y0;
                        bool on = DashOn[kind] == 0 || walked % (DashOn[kind] + DashOff[kind]) < DashOn[kind];
                        walked++;
                        if (on) Dot(x0, y0, kind, across, low, high);
                    }
                    if (x0 == x1 && y0 == y1) break;
                    int e2 = 2 * err;
                    if (e2 >= dy) { err += dy; x0 += sx; }
                    if (e2 <= dx) { err += dx; y0 += sy; }
                }
            }
        }

        // 一个落点：横走的往上下加宽、投影在下；竖走的往左右加宽、投影在右
        private void Dot(int x, int y, byte kind, bool across, int low, int high)
        {
            for (int o = low; o <= high; o++)
                if (across) Put(_over, x, y + o, kind);
                else Put(_over, x + o, y, kind);
            bool wet = kind <= Silk && _wet.Contains(y / Scale * _tileWidth + x / Scale);
            if (wet)
            {
                if (across)
                {
                    Put(_rails, x, y + low - 1, Rail);
                    Put(_rails, x, y + high + 1, Rail);
                }
                else
                {
                    Put(_rails, x + low - 1, y, Rail);
                    Put(_rails, x + high + 1, y, Rail);
                }
            }
            else if (Shaded[kind])
            {
                if (across) Put(_under, x, y + low - 1, Shadow);
                else Put(_under, x + high + 1, y, Shadow);
            }
        }

        private void Put(Dictionary<int, List<int>> lists, int x, int y, byte kind)
        {
            if (x < 0 || y < 0 || x >= _w || y >= _h) return;
            int key = y / Size * _cols + x / Size;
            if (!lists.TryGetValue(key, out List<int> list)) lists[key] = list = new List<int>();
            list.Add(x % Size | y % Size << 7 | kind << 14);
        }

        public void Finish(Dictionary<int, int[]> chunks)
        {
            var keys = new HashSet<int>(_under.Keys);
            keys.UnionWith(_rails.Keys);
            keys.UnionWith(_over.Keys);
            foreach (int key in keys)
            {
                int count = 0;
                if (_under.TryGetValue(key, out List<int> under)) count += under.Count;
                if (_rails.TryGetValue(key, out List<int> rails)) count += rails.Count;
                if (_over.TryGetValue(key, out List<int> over)) count += over.Count;
                var all = new int[count];
                int at = 0;
                if (under != null) { under.CopyTo(all, at); at += under.Count; }
                if (rails != null) { rails.CopyTo(all, at); at += rails.Count; }
                if (over != null) over.CopyTo(all, at);
                chunks[key] = all;
            }
        }
    }
}
