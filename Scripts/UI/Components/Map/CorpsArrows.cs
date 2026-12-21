using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 军团的箭头(参考稿 2026-12-21 用户认可)：从兵牌指向要去的地方，颜色同兵牌的环。
//   · 打仗的：尾细头粗，米色边、墨线外廓，哪一国的地色上都看得清。进攻朱红、赶来守城石青；实心的一截是进度，剩下的只留暗底
//     (见 FrontSystem.ArrowOf)，实心里一道道亮纹往前流；
//   · 溃退：一串灰点往后退；
//   · 平时行军(调防、回营、开赴边境)：一串米色人字往前走，末端一个落脚点。
// 全屏合成两张网格，单开子画布，垫在国名、兵牌底下：箭身(CorpsArrows)只在变了时重画，会动的(CorpsArrowStream)每秒重画 12 回。
// 挂在兵牌那一层下面，两次重排之间随整层一起挪
public abstract class CorpsArrowLayer : ScreenArrowGraphic
{
    // 都以屏幕像素计，随镜头同兵牌一起略放大缩小
    protected const float Tail = 1.7f, Neck = 4.2f, Head = 11f, Wing = 8.2f, Rim = 2f, Edge = 1f;
    // 箭头至少露出牌子外这么长(挨着打的两块地在屏幕上只隔几个像素)；伸进牌子底下一点，军往前走时不露缝
    protected const float Least = 29f, Tuck = 4f;
    protected static readonly Color32 Red = new(206, 66, 48, 255), Azure = new(74, 134, 200, 255), Ash = new(140, 146, 150, 255),
        Cream = new(255, 239, 196, 255), Dark = new(24, 15, 10, 225);

    protected float Total;

    // 把这支箭头的弯线铺好；太短的不画。moved：收齐以后整层挪过多少
    protected bool Trace(CorpsArrows.Arrow arrow, Vector2 moved, float size)
    {
        (Vector2 a, Vector2 b) = CorpsArrows.Ends(arrow.From + moved, arrow.To + moved, arrow.Half, arrow.Right, size);
        float length = (b - a).magnitude;
        if (length < 2f) return false;
        // 远路弯一点，贴着打的直着指
        Lay(a, b, 0f, 0f, Head * size, length > Least * 2f * size ? 0.12f : 0f, 46f * size);
        Total = Length();
        return true;
    }

    protected Vector2 Way(float at)
    {
        Vector2 way = At(Mathf.Min(Total, at + 2f)) - At(Mathf.Max(0f, at - 2f));
        return way.sqrMagnitude < 0.0001f ? (Path[Steps] - Path[0]).normalized : way.normalized;
    }

    // 箭身到箭头根有多长；离箭尾 at 处半边多宽
    protected float Shaft(float size) => Mathf.Max(0f, Total - Head * size);

    protected static float Breadth(float at, float neck, float size) => Mathf.Lerp(Tail, Neck, neck <= 0f ? 1f : at / neck) * size;

    // 箭头那个三角；part 不到 1 时只画靠箭身的一截
    protected void Tip(VertexHelper helper, float neck, float size, float grow, float part, Color32 ink)
    {
        Vector2 root = At(neck), tip = Path[Steps], way = (tip - root).normalized, side = new(-way.y, way.x);
        float wing = Wing * size + grow * 1.4f;
        root -= way * grow;
        tip += way * (grow * 1.7f);
        if (part >= 1f)
        {
            Triangle(helper, root + side * wing, tip, root - side * wing, ink);
            return;
        }
        Vector2 cut = Vector2.Lerp(root, tip, part);
        float half = wing * (1f - part);
        Quad(helper, root + side * wing, cut + side * half, cut - side * half, root - side * wing, ink);
    }

    protected void Quad(VertexHelper helper, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 ink)
    {
        int start = helper.currentVertCount;
        Put(helper, a, ink);
        Put(helper, b, ink);
        Put(helper, c, ink);
        Put(helper, d, ink);
        helper.AddTriangle(start, start + 1, start + 2);
        helper.AddTriangle(start, start + 2, start + 3);
    }
}

public sealed class CorpsArrows : CorpsArrowLayer
{
    public struct Arrow
    {
        public Vector2 From, To;
        // 兵牌从印心往左、往上下各伸出多少，往右伸出多少：箭头从牌子边上出来。没有牌子(海滩)的是零
        public Vector2 Half;
        public float Right;
        public FrontSystem.ArrowKind Kind;
        public float Fill, Men;
        public int Target;

        public bool Calm => Kind == FrontSystem.ArrowKind.March;
        // 有箭身的(溃退、行军全靠会动的那一层)
        public bool Solid => Kind is FrontSystem.ArrowKind.Attack or FrontSystem.ArrowKind.Reinforce;
    }

    // 同一国几块牌子指着同一处、箭尾相距这么近的只留一支
    private const float Beside = 70f;

    private readonly List<Arrow> _wanted = new(), _shown = new();
    private float _zoom = 1f, _shownZoom = 1f;
    private Vector2 _at;
    private CorpsArrowStream _stream;

    internal List<Arrow> Shown => _shown;
    internal float ShownZoom => _shownZoom;
    // 收齐以后整层挪过的，跟着挪
    internal Vector2 Moved => (Vector2)transform.position - _at;

    public static CorpsArrows Create(RectTransform root, Canvas overlay)
    {
        GameObject go = Sheet(root, "CorpsArrows", typeof(CorpsArrows));
        var own = go.GetComponent<Canvas>();
        own.overrideSorting = true;
        own.sortingOrder = overlay.sortingOrder - 1;
        var arrows = go.GetComponent<CorpsArrows>();
        arrows.raycastTarget = false;
        var stream = Sheet(go.transform, "Stream", typeof(CorpsArrowStream)).GetComponent<CorpsArrowStream>();
        stream.raycastTarget = false;
        arrows.Attach(stream);
        return arrows;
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

    internal void Attach(CorpsArrowStream stream)
    {
        _stream = stream;
        stream.Source = this;
    }

    public void Begin(float zoom)
    {
        _wanted.Clear();
        _zoom = zoom;
    }

    public void Add(Arrow arrow) => _wanted.Add(arrow);

    // 收齐了：打仗的先留，再按兵力；指着同一处又挨在一起的并成一支，至多留 most 支。没变就不重画
    public void Flush(int most)
    {
        _wanted.Sort((a, b) => a.Calm != b.Calm ? a.Calm ? 1 : -1 : b.Men.CompareTo(a.Men));
        int kept = 0;
        for (int i = 0; i < _wanted.Count && kept < most; i++)
        {
            Arrow arrow = _wanted[i];
            bool repeated = false;
            for (int j = 0; j < kept && !repeated; j++)
                repeated = _wanted[j].Kind == arrow.Kind && _wanted[j].Target == arrow.Target && (_wanted[j].From - arrow.From).sqrMagnitude < Beside * Beside;
            if (!repeated) _wanted[kept++] = arrow;
        }
        _wanted.RemoveRange(kept, _wanted.Count - kept);
        bool same = _shown.Count == kept && Mathf.Approximately(_shownZoom, _zoom);
        for (int i = 0; same && i < kept; i++) same = Alike(_shown[i], _wanted[i]);
        if (same) return;
        _shown.Clear();
        _shown.AddRange(_wanted);
        _shownZoom = _zoom;
        _at = transform.position;
        Redraw();
    }

    private static bool Alike(Arrow a, Arrow b) =>
        a.Kind == b.Kind && (a.From - b.From).sqrMagnitude < 0.2f && (a.To - b.To).sqrMagnitude < 0.2f && Mathf.Abs(a.Fill - b.Fill) < 0.005f &&
        Mathf.Abs(a.Right - b.Right) < 0.5f && (a.Half - b.Half).sqrMagnitude < 0.2f;

    public void Clear()
    {
        _wanted.Clear();
        if (_shown.Count == 0) return;
        _shown.Clear();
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
        if (_stream != null && _shown.Count > 0) _stream.Step(seconds);
    }

    // 两头落在哪：从牌子边上出来；太近的往外伸够 Least
    public static (Vector2 a, Vector2 b) Ends(Vector2 from, Vector2 to, Vector2 half, float right, float zoom)
    {
        Vector2 delta = to - from;
        float length = delta.magnitude;
        if (length < 0.5f) return (from, from);
        Vector2 way = delta / length;
        float edge = Mathf.Min(Mathf.Abs(way.x) < 0.001f ? float.MaxValue : (way.x > 0f ? right : half.x) / Mathf.Abs(way.x),
            Mathf.Abs(way.y) < 0.001f ? float.MaxValue : half.y / Mathf.Abs(way.y));
        return (from + way * Mathf.Max(0f, edge - Tuck * zoom), from + way * Mathf.Max(length, edge + Least * zoom));
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        using var timing = FrameProfiler.Measure("军团箭头·箭身");
        helper.Clear();
        Vector2 moved = Moved;
        float size = _shownZoom;
        foreach (Arrow arrow in _shown)
        {
            if (!arrow.Solid || !Trace(arrow, moved, size)) continue;
            Color32 ink = arrow.Kind == FrontSystem.ArrowKind.Attack ? Red : Azure;
            Body(helper, size, Rim * size, 1f, Dark);
            Body(helper, size, Edge * size, 1f, Cream);
            Body(helper, size, 0f, 1f, Dim(ink));
            if (arrow.Fill > 0.01f) Body(helper, size, 0f, Mathf.Clamp01(arrow.Fill), ink);
        }
    }

    private static Color32 Dim(Color32 ink) => new((byte)(ink.r * 0.36f + 20f), (byte)(ink.g * 0.36f + 20f), (byte)(ink.b * 0.36f + 20f), 255);

    // 一层箭身连箭头；fill 是从箭尾起画几成，grow 是往外描多宽
    private void Body(VertexHelper helper, float size, float grow, float fill, Color32 ink)
    {
        float neck = Shaft(size), end = Total * fill, body = Mathf.Min(neck, end);
        const int pieces = 16;
        for (int i = 0; i <= pieces; i++)
        {
            float at = body * i / pieces;
            Vector2 point = At(at), way = Way(at), side = new Vector2(-way.y, way.x) * (Breadth(at, neck, size) + grow);
            if (i == 0) point -= way * grow;
            Put(helper, point + side, ink);
            Put(helper, point - side, ink);
            if (i == 0) continue;
            int last = helper.currentVertCount - 1;
            helper.AddTriangle(last - 3, last - 1, last);
            helper.AddTriangle(last - 3, last, last - 2);
        }
        if (end <= neck) return;
        Tip(helper, neck, size, grow, Total <= neck ? 1f : (end - neck) / (Total - neck), ink);
    }
}

// 箭头上会动的那一层：实心里往前流的亮纹、溃退的点、行军的人字与落脚点
public sealed class CorpsArrowStream : CorpsArrowLayer
{
    // 一支至多画这么多个，路长的隔得开些
    private const int Most = 24;
    private const float StripeGap = 9f, ChevronGap = 9f, DotGap = 7f, Pace = 13f;

    internal CorpsArrows Source;
    private float _seconds;

    internal void Step(float seconds)
    {
        _seconds = seconds;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        using var timing = FrameProfiler.Measure("军团箭头·流动");
        helper.Clear();
        if (Source == null) return;
        Vector2 moved = Source.Moved;
        float size = Source.ShownZoom;
        foreach (CorpsArrows.Arrow arrow in Source.Shown)
        {
            if (arrow.Solid && arrow.Fill <= 0.01f || !Trace(arrow, moved, size)) continue;
            switch (arrow.Kind)
            {
                case FrontSystem.ArrowKind.March:
                    March(helper, size);
                    break;
                case FrontSystem.ArrowKind.Retreat:
                    Retreat(helper, size);
                    break;
                default:
                    Stripes(helper, size, Mathf.Clamp01(arrow.Fill), Lit(arrow.Kind == FrontSystem.ArrowKind.Attack ? Red : Azure));
                    break;
            }
        }
    }

    // 隔多远一个、眼下第一个走到哪了
    private (float gap, float first) Beat(float gap, float span, float size)
    {
        gap = Mathf.Max(gap * size, span / Most);
        return (gap, Mathf.Repeat(_seconds * Pace * size, gap));
    }

    private static Color32 Lit(Color32 ink) =>
        new((byte)Mathf.Min(255f, ink.r * 0.55f + 125f), (byte)Mathf.Min(255f, ink.g * 0.55f + 125f), (byte)Mathf.Min(255f, ink.b * 0.55f + 125f), 255);

    private void Stripes(VertexHelper helper, float size, float fill, Color32 ink)
    {
        float neck = Shaft(size), until = Mathf.Min(Total * fill, neck) - 2f * size;
        (float gap, float first) = Beat(StripeGap, until, size);
        for (float at = first; at < until; at += gap)
            Chevron(helper, at, Breadth(at, neck, size) * 0.92f, 2.4f * size, 2f * size, 0f, ink);
    }

    private void March(VertexHelper helper, float size)
    {
        Vector2 goal = Path[Steps];
        float big = 4.4f * size * (1f + 0.28f * Mathf.Sin(_seconds * Mathf.PI));
        Spot(helper, goal, big + 1.2f * size, Dark);
        Spot(helper, goal, big, Cream);
        Spot(helper, goal, big - 1.3f * size, Dark);
        Spot(helper, goal, 1.9f * size, Cream);
        float until = Total - 6f * size;
        (float gap, float first) = Beat(ChevronGap, until, size);
        for (int layer = 0; layer < 2; layer++)
        for (float at = first; at < until; at += gap)
        {
            // 起头渐显、到头渐隐
            float seen = Mathf.Clamp01(Mathf.Min(at / (10f * size), (until - at) / (7f * size)));
            Color32 ink = layer == 0 ? Dark : Cream;
            ink.a = (byte)(ink.a * seen);
            Chevron(helper, at, 3.5f * size, 3.2f * size, 2.3f * size, layer == 0 ? 1.15f * size : 0f, ink);
        }
    }

    private void Retreat(VertexHelper helper, float size)
    {
        const float small = 0.72f;
        float neck = Mathf.Max(0f, Total - Head * size * small);
        (float gap, float first) = Beat(DotGap, neck, size);
        for (int layer = 0; layer < 2; layer++)
        {
            float grow = layer == 0 ? Rim * size * 0.7f : 0f;
            Color32 ink = layer == 0 ? Dark : Ash;
            for (float at = first; at + 3f * size < neck; at += gap)
            {
                Vector2 way = Way(at), a = At(at), b = a + way * (3f * size);
                Strip(helper, a - way * grow, b + way * grow, 1.6f * size + grow, ink);
            }
            Tip(helper, neck, size * small, grow, 1f, ink);
        }
    }

    // 一个人字：尖在 at 前头，half 半边多宽，deep 尖到两脚多长，thick 笔画多粗
    private void Chevron(VertexHelper helper, float at, float half, float deep, float thick, float grow, Color32 ink)
    {
        Vector2 way = Way(at), side = new Vector2(-way.y, way.x) * (half + grow), tip = At(at) + way * (grow * 0.9f), foot = tip - way * deep, stroke = way * (thick + grow);
        // 两笔共用尖上的两个点
        int start = helper.currentVertCount;
        Put(helper, tip, ink);
        Put(helper, tip - stroke, ink);
        Put(helper, foot + side, ink);
        Put(helper, foot + side - stroke, ink);
        Put(helper, foot - side, ink);
        Put(helper, foot - side - stroke, ink);
        helper.AddTriangle(start, start + 2, start + 3);
        helper.AddTriangle(start, start + 3, start + 1);
        helper.AddTriangle(start, start + 4, start + 5);
        helper.AddTriangle(start, start + 5, start + 1);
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
