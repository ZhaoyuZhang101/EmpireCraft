using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 军团往哪去、压着哪打(用户 2026-12-23 "就不要这种方向箭头了，用路径来表示军团的走向，这种箭头改为进攻线"；参考稿同日认可)：
//   · 行军路径：照军团真要走的那条路画一道土路，兵多的宽些，路上一串浅色的步子往前走；末端一个落脚点，
//     进攻朱红、赶来守城石青、平时米色。溃退的步子是灰的，没有落脚点；
//   · 进攻线：我军压着敌城的那段交界画成朱红粗线，朝敌人一面一排尖齿，一下一下往前顶；收复失地的是石青。
// 全屏合成两张网格，单开子画布，垫在国名、兵牌底下：路面和线(CorpsRoutes)只在变了时重画，会动的(CorpsRouteStream)每秒重画 12 回。
// 挂在兵牌那一层下面，两次重排之间随整层一起挪
public abstract class CorpsRouteLayer : ScreenArrowGraphic
{
    protected static readonly Color32 Red = new(206, 66, 48, 255), Azure = new(74, 134, 200, 255), Ash = new(150, 156, 160, 255),
        Cream = new(255, 232, 170, 255), Pale = new(255, 239, 196, 255), Dark = new(24, 15, 10, 255), Earth = new(120, 86, 48, 255);

    protected static Color32 InkOf(FrontSystem.ArrowKind kind) => kind switch
    {
        FrontSystem.ArrowKind.Attack => Red,
        FrontSystem.ArrowKind.Reinforce => Azure,
        FrontSystem.ArrowKind.Retreat => Ash,
        _ => Pale
    };

    // 沿一串点画一条带子，弯处不断开；half 半边多宽
    protected void Ribbon(VertexHelper helper, List<Vector2> points, Vector2 moved, float half, Color32 ink)
    {
        int count = points.Count;
        for (int i = 0; i < count; i++)
        {
            Vector2 way = (points[Mathf.Min(count - 1, i + 1)] - points[Mathf.Max(0, i - 1)]).normalized, side = new Vector2(-way.y, way.x) * half;
            Put(helper, points[i] + moved + side, ink);
            Put(helper, points[i] + moved - side, ink);
            if (i == 0) continue;
            int last = helper.currentVertCount - 1;
            helper.AddTriangle(last - 3, last - 1, last);
            helper.AddTriangle(last - 3, last, last - 2);
        }
    }
}

public sealed class CorpsRoutes : CorpsRouteLayer
{
    public struct Route
    {
        // 兵牌在哪(屏幕)，走哪些地块(头一个是脚下那块)
        public Vector2 From;
        public List<int> Stops;
        public FrontSystem.ArrowKind Kind;
        public float Men;
        // 去哪块地
        public int Target;

        internal Vector2 To;
        public bool Calm => Kind == FrontSystem.ArrowKind.March;
    }

    // 画出来的一条：平滑过的点(屏幕)、全长、半边多宽
    internal sealed class Trail
    {
        public FrontSystem.ArrowKind Kind;
        public List<Vector2> Points;
        public float Length, Half;
    }

    // 同一国几块牌子去同一处、起点相距这么近的只留一条
    private const float Beside = 70f;
    // 路上相邻两点至少隔这么远；一条路至多这么多个弯
    private const float LeastGap = 9f;
    private const int MostStops = 48;

    private readonly List<Route> _wanted = new(), _shown = new();
    private readonly List<(List<Vector2> points, bool azure)> _lines = new(), _shownLines = new();
    private float _zoom = 1f, _shownZoom = 1f;
    private Vector2 _at;
    private CorpsRouteStream _stream;

    internal readonly List<Trail> Trails = new(), Fronts = new();
    internal float ShownZoom => _shownZoom;
    // 收齐以后整层挪过的，跟着挪
    internal Vector2 Moved => (Vector2)transform.position - _at;

    public static CorpsRoutes Create(RectTransform root, Canvas overlay)
    {
        GameObject go = Sheet(root, "CorpsRoutes", typeof(CorpsRoutes));
        var own = go.GetComponent<Canvas>();
        own.overrideSorting = true;
        own.sortingOrder = overlay.sortingOrder - 1;
        var routes = go.GetComponent<CorpsRoutes>();
        routes.raycastTarget = false;
        var stream = Sheet(go.transform, "Stream", typeof(CorpsRouteStream)).GetComponent<CorpsRouteStream>();
        stream.raycastTarget = false;
        routes.Attach(stream);
        return routes;
    }

    private static GameObject Sheet(Transform parent, string name, Type graphic)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), graphic);
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return go;
    }

    internal void Attach(CorpsRouteStream stream)
    {
        _stream = stream;
        stream.Source = this;
    }

    public void Begin(float zoom)
    {
        _wanted.Clear();
        _lines.Clear();
        _zoom = zoom;
    }

    public void Add(Route route) => _wanted.Add(route);

    // 一段进攻线：一串屏幕上的点，敌人在前进方向的左手边
    public void AddFront(List<Vector2> points, bool azure) => _lines.Add((points, azure));

    // 收齐了：打仗的先留，再按兵力；去同一处又挨在一起的并成一条，至多留 most 条。没变就不重画。
    // spotOf：地块编号 → 屏幕上哪里
    public void Flush(int most, Func<int, Vector2> spotOf)
    {
        _wanted.Sort((a, b) => a.Calm != b.Calm ? a.Calm ? 1 : -1 : b.Men.CompareTo(a.Men));
        int kept = 0;
        for (int i = 0; i < _wanted.Count && kept < most; i++)
        {
            Route route = _wanted[i];
            if (route.Stops == null || route.Stops.Count < 2) continue;
            bool repeated = false;
            for (int j = 0; j < kept && !repeated; j++)
                repeated = _wanted[j].Kind == route.Kind && _wanted[j].Target == route.Target && (_wanted[j].From - route.From).sqrMagnitude < Beside * Beside;
            if (repeated) continue;
            route.To = spotOf(route.Stops[route.Stops.Count - 1]);
            _wanted[kept++] = route;
        }
        _wanted.RemoveRange(kept, _wanted.Count - kept);
        bool same = _shown.Count == kept && _shownLines.Count == _lines.Count && Mathf.Approximately(_shownZoom, _zoom);
        for (int i = 0; same && i < kept; i++) same = Alike(_shown[i], _wanted[i]);
        for (int i = 0; same && i < _lines.Count; i++) same = Alike(_shownLines[i], _lines[i]);
        if (same) return;
        _shown.Clear();
        _shown.AddRange(_wanted);
        _shownLines.Clear();
        _shownLines.AddRange(_lines);
        _shownZoom = _zoom;
        _at = transform.position;
        Trails.Clear();
        Fronts.Clear();
        foreach (Route route in _shown)
            if (Pave(route, spotOf) is { } trail) Trails.Add(trail);
        foreach ((List<Vector2> points, bool azure) in _shownLines)
        {
            // 就一格宽的、远看只剩一点的不画
            if (points.Count < 3) continue;
            List<Vector2> smooth = Round(Round(points));
            float length = Length(smooth);
            if (length >= 14f * _zoom) Fronts.Add(new Trail { Kind = azure ? FrontSystem.ArrowKind.Reinforce : FrontSystem.ArrowKind.Attack, Points = smooth, Length = length });
        }
        Redraw();
    }

    private static bool Alike(Route a, Route b) =>
        a.Kind == b.Kind && a.Target == b.Target && a.Stops.Count == b.Stops.Count && (a.From - b.From).sqrMagnitude < 0.2f &&
        (a.To - b.To).sqrMagnitude < 0.2f && Mathf.Abs(a.Men - b.Men) < 500f;

    private static bool Alike((List<Vector2> points, bool azure) a, (List<Vector2> points, bool azure) b)
    {
        if (a.azure != b.azure || a.points.Count != b.points.Count) return false;
        for (int i = 0; i < a.points.Count; i++)
            if ((a.points[i] - b.points[i]).sqrMagnitude > 0.2f) return false;
        return true;
    }

    // 从兵牌起，照地块一站站连过去再削两遍角
    private Trail Pave(Route route, Func<int, Vector2> spotOf)
    {
        var points = new List<Vector2> { route.From };
        int stride = Mathf.Max(1, Mathf.CeilToInt(route.Stops.Count / (float)MostStops));
        float gap = LeastGap * _zoom;
        for (int i = stride; i < route.Stops.Count - 1; i += stride)
        {
            Vector2 at = spotOf(route.Stops[i]);
            if ((at - points[points.Count - 1]).sqrMagnitude >= gap * gap && (at - route.To).sqrMagnitude >= gap * gap) points.Add(at);
        }
        points.Add(route.To);
        points = Round(Round(points));
        float length = Length(points);
        if (length < 6f * _zoom) return null;
        return new Trail { Kind = route.Kind, Points = points, Length = length, Half = (1f + Mathf.Min(1.5f, route.Men / 5000f)) * _zoom };
    }

    private static List<Vector2> Round(List<Vector2> points)
    {
        if (points.Count < 3) return points;
        var result = new List<Vector2>(points.Count * 2) { points[0] };
        for (int i = 0; i + 1 < points.Count; i++)
        {
            result.Add(Vector2.Lerp(points[i], points[i + 1], 0.25f));
            result.Add(Vector2.Lerp(points[i], points[i + 1], 0.75f));
        }
        result.Add(points[points.Count - 1]);
        return result;
    }

    private static float Length(List<Vector2> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++) length += (points[i] - points[i - 1]).magnitude;
        return length;
    }

    public void Clear()
    {
        _wanted.Clear();
        _lines.Clear();
        if (_shown.Count == 0 && _shownLines.Count == 0) return;
        _shown.Clear();
        _shownLines.Clear();
        Trails.Clear();
        Fronts.Clear();
        Redraw();
    }

    private void Redraw()
    {
        SetVerticesDirty();
        if (_stream != null) _stream.SetVerticesDirty();
    }

    // 会动的那一层走到第几秒
    public void Flow(float seconds)
    {
        if (_stream != null && Trails.Count + Fronts.Count > 0) _stream.Step(seconds);
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        using var timing = FrameProfiler.Measure("军团路径·路面");
        helper.Clear();
        Vector2 moved = Moved;
        float size = _shownZoom;
        // 先铺全部外廓再铺路面：几条路并到一起时连成一条，不互相切断
        foreach (Trail trail in Trails) Ribbon(helper, trail.Points, moved, trail.Half + 2f * size, Dark);
        foreach (Trail trail in Trails) Ribbon(helper, trail.Points, moved, trail.Half + 0.5f * size, Earth);
        foreach (Trail front in Fronts)
        {
            Ribbon(helper, front.Points, moved, 4.5f * size, Dark);
            Ribbon(helper, front.Points, moved, 3f * size, Pale);
            Ribbon(helper, front.Points, moved, 2f * size, InkOf(front.Kind));
        }
    }
}

// 会动的那一层：路上往前走的步子、落脚点、进攻线上往前顶的尖齿
public sealed class CorpsRouteStream : CorpsRouteLayer
{
    // 一条至多画这么多个，长的隔得开些
    private const int Most = 110;
    private const float StepGap = 13f, ToothGap = 17f, Pace = 13f;
    // 尖齿一下一下往前顶多远(每秒四拍)
    private static readonly int[] Push = { 0, 1, 2, 3, 4, 3, 2, 1 };

    internal CorpsRoutes Source;
    private float _seconds;

    internal void Step(float seconds)
    {
        _seconds = seconds;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        using var timing = FrameProfiler.Measure("军团路径·流动");
        helper.Clear();
        if (Source == null) return;
        Vector2 moved = Source.Moved;
        float size = Source.ShownZoom;
        foreach (CorpsRoutes.Trail front in Source.Fronts)
        {
            float gap = Mathf.Max(ToothGap * size, front.Length / Most), reach = (2f + Push[Mathf.FloorToInt(_seconds * 4f) & 7] * 0.7f) * size;
            Color32 ink = InkOf(front.Kind);
            Walk(front.Points, gap * 0.5f, gap, (at, way) => Tooth(helper, at + moved, way, reach, size, ink));
        }
        foreach (CorpsRoutes.Trail trail in Source.Trails)
        {
            float gap = Mathf.Max(StepGap * size, trail.Length / Most);
            Color32 ink = trail.Kind == FrontSystem.ArrowKind.Retreat ? Ash : Cream;
            Walk(trail.Points, Mathf.Repeat(_seconds * Pace * size, gap), gap, (at, way) => Stride(helper, at + moved, way, size, ink));
            if (trail.Kind == FrontSystem.ArrowKind.Retreat) continue;
            Vector2 goal = trail.Points[trail.Points.Count - 1] + moved;
            float big = 5f * size * (1f + 0.15f * Mathf.Sin(_seconds * Mathf.PI));
            Spot(helper, goal, big + 2f * size, Dark);
            Spot(helper, goal, big, InkOf(trail.Kind));
        }
    }

    // 沿线从 first 起每隔 gap 落一个
    private static void Walk(List<Vector2> points, float first, float gap, Action<Vector2, Vector2> place)
    {
        float next = first, walked = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            Vector2 a = points[i - 1], piece = points[i] - a;
            float length = piece.magnitude;
            for (; length > 0f && next <= walked + length; next += gap) place(a + piece * ((next - walked) / length), piece / length);
            walked += length;
        }
    }

    // 一个步子：前头尖、后头凹
    private void Stride(VertexHelper helper, Vector2 at, Vector2 way, float size, Color32 ink)
    {
        Vector2 side = new(-way.y, way.x);
        for (int layer = 0; layer < 2; layer++)
        {
            float grow = layer == 0 ? 1.4f : 0f;
            Vector2 back = at - way * ((3f + grow) * size), wing = side * ((3.4f + grow) * size);
            int start = helper.currentVertCount;
            Color32 color = layer == 0 ? Dark : ink;
            Put(helper, at + way * ((5f + grow) * size), color);
            Put(helper, back + wing, color);
            Put(helper, at - way * (0.5f * size), color);
            Put(helper, back - wing, color);
            helper.AddTriangle(start, start + 1, start + 2);
            helper.AddTriangle(start, start + 2, start + 3);
        }
    }

    // 进攻线上一枚尖齿，朝左手边(敌人那一面)
    private void Tooth(VertexHelper helper, Vector2 at, Vector2 way, float reach, float size, Color32 ink)
    {
        Vector2 side = new(-way.y, way.x);
        for (int layer = 0; layer < 2; layer++)
        {
            float grow = layer == 0 ? 2.2f * size : 0f;
            Vector2 root = at + side * (reach - grow), foot = way * (4.5f * size + grow);
            Triangle(helper, root + foot, root - foot, at + side * (reach + 8f * size + grow * 1.6f), layer == 0 ? Dark : ink);
        }
    }

    // 地上一个扁圆
    private void Spot(VertexHelper helper, Vector2 at, float radius, Color32 ink)
    {
        const int edges = 14;
        int start = helper.currentVertCount;
        for (int i = 0; i < edges; i++)
        {
            float turn = i * 2f * Mathf.PI / edges;
            Put(helper, at + new Vector2(Mathf.Cos(turn), Mathf.Sin(turn) * 0.72f) * radius, ink);
            if (i >= 2) helper.AddTriangle(start, start + i - 1, start + i);
        }
    }
}
