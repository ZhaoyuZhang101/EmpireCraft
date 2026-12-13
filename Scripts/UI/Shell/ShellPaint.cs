using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 参考稿的配色(Tasks/ui-mockups/build_shell_court.py 的 css)
public static class ShellColors
{
    public static readonly Color32 Text = Hex(0xE6E0D0), Muted = Hex(0x8D9690), Gold = Hex(0xE8BC55), Green = Hex(0x7DB86A), Red = Hex(0xD0604C),
        Orange = Hex(0xD9934A), Purple = Hex(0xB79AC9), Cyan = Hex(0x8FB8BC), Cream = Hex(0xFFEFC4), Tab = Hex(0xA9AFA2), TabOn = Hex(0xF0CC70),
        Locked = Hex(0x626860);

    public static readonly Color32 Body = Hex(0x262921), Edge = Hex(0x0F0D0A), Trim = Hex(0x7A6132), Brass = Hex(0xB99A58), Card = Hex(0x2F332A),
        CardEdge = Hex(0x121310), CardRing = Hex(0x4D5243), RingOn = Hex(0xB08A3E), Rule = Hex(0x454A3B), Cell = Hex(0x1D1F19), CellEdge = Hex(0x151612),
        CellOn = Hex(0x2A2516), Trough = Hex(0x12130F), Chip = Hex(0x1B1D17), Slot = Hex(0x17140F);

    // 赞成、中立、反对、空格
    public static readonly Color32 For = Hex(0x5F8F50), Neutral = Hex(0x5C6157), Against = Hex(0xA5432F), Blank = Hex(0x3A3D33);

    public static Color32 Hex(int rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

    public static Color32 Shade(Color32 color, float scale) => new((byte)Mathf.Clamp(color.r * scale, 0f, 255f),
        (byte)Mathf.Clamp(color.g * scale, 0f, 255f), (byte)Mathf.Clamp(color.b * scale, 0f, 255f), color.a);

    public static Color32 Alpha(Color32 color, float alpha) => new(color.r, color.g, color.b, (byte)(alpha * 255f));

    public static string Tag(Color32 color) => "#" + ColorUtility.ToHtmlStringRGB(color);
}

// 随自身大小铺满的底：卡片、按钮、格子等(不用贴图，边线永远是整像素)
public enum ShellStyle
{
    None, Window, Header, Card, CardOn, Cell, CellOn, Button, ButtonQuiet, ButtonOff, Chip, ChipOn, Slot, NavOn
}

// 一块面板上的纯色图形：先画铺满的底(Style)，再按次序画登记的矩形；一块面板只用一个图形
public sealed class ShellPaint : MaskableGraphic
{
    private struct Piece
    {
        public Rect Area;       // 单位：界面单位，从左上角量起(y 向下)
        public Color32 From, To;
        public bool Across;     // 渐变从左往右，否则从上往下
    }

    // 一道边线的粗细(参考稿 2 像素)
    private const float Line = 2f * Pane.K;

    private readonly List<Piece> _pieces = new();
    private ShellStyle _style;
    private Color32 _nation = ShellArt.DefaultNation;

    public ShellStyle Style
    {
        get => _style;
        set
        {
            if (_style == value) return;
            _style = value;
            SetVerticesDirty();
        }
    }

    public Color32 Nation
    {
        set
        {
            _nation = value;
            SetVerticesDirty();
        }
    }

    public static ShellPaint Attach(GameObject target, ShellStyle style = ShellStyle.None, bool blocksRay = false)
    {
        var paint = target.AddComponent<ShellPaint>();
        paint._style = style;
        paint.raycastTarget = blocksRay;
        return paint;
    }

    // 垫在现成物体底下、铺满它、不参与布局
    public static ShellPaint Underlay(Transform parent, ShellStyle style, string name = "ShellFrame")
    {
        var holder = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(LayoutElement));
        var rect = (RectTransform)holder.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        holder.GetComponent<LayoutElement>().ignoreLayout = true;
        rect.SetAsFirstSibling();
        return Attach(holder, style);
    }

    public void Add(Rect area, Color32 color) => Add(area, color, color);

    public void Add(Rect area, Color32 from, Color32 to, bool across = false)
    {
        _pieces.Add(new Piece { Area = area, From = from, To = to, Across = across });
        SetVerticesDirty();
    }

    public void ClearPieces()
    {
        _pieces.Clear();
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        helper.Clear();
        Rect rect = rectTransform.rect;
        Frame(helper, rect);
        foreach (Piece piece in _pieces)
            Quad(helper, new Rect(rect.xMin + piece.Area.x, rect.yMax - piece.Area.y - piece.Area.height, piece.Area.width, piece.Area.height),
                piece.From, piece.To, piece.Across);
    }

    private void Frame(VertexHelper helper, Rect rect)
    {
        switch (_style)
        {
            case ShellStyle.Window:
                Nest(helper, rect, (ShellColors.Edge, 2f), (ShellColors.Trim, 1f), (ShellColors.Body, 0f));
                break;
            case ShellStyle.Header:
                Nest(helper, rect, (ShellColors.Edge, 1f), (ShellColors.Brass, 1f), (_nation, 0f));
                Lattice(helper, Inset(rect, 2f * Line));
                break;
            case ShellStyle.Card:
                Nest(helper, rect, (ShellColors.CardEdge, 1f), (ShellColors.CardRing, 1f), (ShellColors.Card, 0f));
                break;
            case ShellStyle.CardOn:
                Nest(helper, rect, (ShellColors.CardEdge, 1f), (ShellColors.RingOn, 1f), (ShellColors.Card, 0f));
                break;
            case ShellStyle.Cell:
                Nest(helper, rect, (ShellColors.CellEdge, 1f), (ShellColors.Cell, 0f));
                break;
            case ShellStyle.CellOn:
                Nest(helper, rect, (ShellColors.RingOn, 1f), (ShellColors.CellOn, 0f));
                break;
            case ShellStyle.Chip:
                Nest(helper, rect, (ShellColors.CardRing, 1f), (ShellColors.Chip, 0f));
                break;
            case ShellStyle.ChipOn:
                Nest(helper, rect, (ShellColors.RingOn, 1f), (ShellColors.Chip, 0f));
                break;
            case ShellStyle.Slot:
                Nest(helper, rect, (ShellColors.Trim, 1f), (ShellColors.Slot, 0f));
                break;
            case ShellStyle.NavOn:
                Nest(helper, rect, (ShellColors.Brass, 1f), (_nation, 0f));
                break;
            case ShellStyle.Button:
                Raised(helper, rect, ShellColors.Hex(0x7A2C20), ShellColors.Hex(0xA04A38), ShellColors.Hex(0x521A11));
                break;
            case ShellStyle.ButtonQuiet:
                Raised(helper, rect, ShellColors.Hex(0x45433A), ShellColors.Hex(0x605D50), ShellColors.Hex(0x2D2B25));
                break;
            case ShellStyle.ButtonOff:
                Raised(helper, rect, ShellColors.Hex(0x2B2C26), ShellColors.Hex(0x383A32), ShellColors.Hex(0x20211C));
                break;
        }
    }

    private static Rect Inset(Rect rect, float by) => new(rect.x + by, rect.y + by, Mathf.Max(0f, rect.width - 2f * by), Mathf.Max(0f, rect.height - 2f * by));

    // 从外往里一层套一层：每层的厚度(几道边线)，最里一层填满
    private static void Nest(VertexHelper helper, Rect rect, params (Color32 color, float lines)[] layers)
    {
        foreach ((Color32 color, float lines) in layers)
        {
            Quad(helper, rect, color, color, false);
            rect = Inset(rect, lines * Line);
        }
    }

    private static void Raised(VertexHelper helper, Rect rect, Color32 fill, Color32 light, Color32 dark)
    {
        Nest(helper, rect, (ShellColors.Hex(0x120C08), 1f), (fill, 0f));
        Rect inner = Inset(rect, Line);
        Quad(helper, new Rect(inner.x, inner.yMax - Line, inner.width, Line), light, light, false);
        Quad(helper, new Rect(inner.x, inner.y, inner.width, Line), dark, dark, false);
    }

    // 国旗色标题条上的菱格暗纹：两组斜线，裁在条内
    private static void Lattice(VertexHelper helper, Rect rect)
    {
        Color32 dark = new(0, 0, 0, 43);
        float step = 12f * Pane.K * 1.4142f, thick = 2f * Pane.K * 1.4142f;
        for (float x = rect.xMin - rect.height; x < rect.xMax; x += step)
        {
            Slant(helper, rect, x, thick, dark, false);
            Slant(helper, rect, x, thick, dark, true);
        }
    }

    private static void Slant(VertexHelper helper, Rect rect, float x, float thick, Color32 color, bool mirrored)
    {
        // 从底边 x 处斜上 45 度；左右出界的部分按边裁掉
        float from = Mathf.Max(rect.xMin, x), to = Mathf.Min(rect.xMax - thick, x + rect.height);
        if (to <= from) return;
        float y0 = rect.yMin + from - x, y1 = rect.yMin + to - x;
        if (mirrored) (y0, y1) = (rect.yMax - (from - x), rect.yMax - (to - x));
        int at = helper.currentVertCount;
        helper.AddVert(new Vector3(from, y0), color, Vector2.zero);
        helper.AddVert(new Vector3(from + thick, y0), color, Vector2.zero);
        helper.AddVert(new Vector3(to + thick, y1), color, Vector2.zero);
        helper.AddVert(new Vector3(to, y1), color, Vector2.zero);
        helper.AddTriangle(at, at + 1, at + 2);
        helper.AddTriangle(at, at + 2, at + 3);
    }

    private static void Quad(VertexHelper helper, Rect rect, Color32 from, Color32 to, bool across)
    {
        if (rect.width <= 0f || rect.height <= 0f) return;
        int at = helper.currentVertCount;
        helper.AddVert(new Vector3(rect.xMin, rect.yMin), across ? from : to, Vector2.zero);
        helper.AddVert(new Vector3(rect.xMin, rect.yMax), from, Vector2.zero);
        helper.AddVert(new Vector3(rect.xMax, rect.yMax), across ? to : from, Vector2.zero);
        helper.AddVert(new Vector3(rect.xMax, rect.yMin), to, Vector2.zero);
        helper.AddTriangle(at, at + 1, at + 2);
        helper.AddTriangle(at, at + 2, at + 3);
    }
}
