using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.UI.Shell;

// 竖排的字怎么分列：段首空两格，标点不落在列首(悬在上一列末尾)，前引号前书名号不留在列尾。纯计算。
// 横排照同一套分行，一列换成一行(见 BookPage.Across)
public static class VerticalLayout
{
    private const string NoStart = "，。、；：！？」』》〉）】”’…—·,.;:!?)";
    private const string NoEnd = "「『《〈（【“‘(";

    public static List<string> Columns(string text, int rows)
    {
        var columns = new List<string>();
        rows = Math.Max(4, rows);
        foreach (string raw in (text ?? "").Split('\n'))
        {
            string line = raw.Trim().Replace(" ", "");
            if (line.Length == 0) continue;
            line = "　　" + line;
            for (int at = 0; at < line.Length;)
            {
                int end = Math.Min(line.Length, at + rows);
                // 悬一个标点在列末；列末是前括号就挪到下一列
                if (end < line.Length && NoStart.IndexOf(line[end]) >= 0) end++;
                else if (end < line.Length && NoEnd.IndexOf(line[end - 1]) >= 0 && end - at > 1) end--;
                columns.Add(line.Substring(at, end - at));
                at = end;
            }
        }
        return columns;
    }

    // 汉字占多数的才竖排
    public static bool Suits(string text)
    {
        int wide = 0, all = 0;
        foreach (char character in text ?? "")
        {
            if (char.IsWhiteSpace(character) || char.IsPunctuation(character)) continue;
            all++;
            if (character >= 0x2E80) wide++;
        }
        return all > 0 && wide * 10 >= all * 7;
    }
}

// 竖排的一块字：从右往左一列一列。句读挪到字格右上，括号引号转个向
public sealed class VerticalText : MaskableGraphic
{
    private const string Corner = "，。、；", Turned = "「」『』《》〈〉（）【】“”‘’…—()";

    private IReadOnlyList<string> _columns = Array.Empty<string>();
    private float _size, _pitch, _step;
    // 从第几列起头多少个字用朱笔(史臣曰)
    private Dictionary<int, int> _red = new();
    private Color32 _redInk;

    public override Texture mainTexture => PixelFont.Font?.Atlas != null ? PixelFont.Font.Atlas : s_WhiteTexture;

    public void Setup(IReadOnlyList<string> columns, float size, float pitch, float step, Color32 ink, Dictionary<int, int> red, Color32 redInk)
    {
        _columns = columns;
        _size = size;
        _pitch = pitch;
        _step = step;
        _red = red ?? new Dictionary<int, int>();
        _redInk = redInk;
        color = ink;
        raycastTarget = false;
        SetAllDirty();
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        helper.Clear();
        BakedGlyphFont font = PixelFont.Font;
        if (font == null) return;
        Rect rect = rectTransform.rect;
        for (int c = 0; c < _columns.Count; c++)
        {
            float middle = rect.xMax - (c + 0.5f) * _pitch;
            int red = _red.TryGetValue(c, out int found) ? found : 0;
            for (int r = 0; r < _columns[c].Length; r++)
            {
                char character = _columns[c][r];
                if (char.IsWhiteSpace(character) || !font.TryGlyph(character, out BakedGlyphFont.Glyph glyph)) continue;
                Color32 tint = r < red ? _redInk : (Color32)color;
                float center = rect.yMax - (r + 0.5f) * _step;
                // 以字格中心为原点的四角
                float x0 = (glyph.Left - glyph.Advance / 2f) * _size, x1 = x0 + glyph.Width * _size;
                float y1 = (glyph.Top - (font.Ascent - font.Descent) / 2f) * _size, y0 = y1 - glyph.Height * _size;
                if (Corner.IndexOf(character) >= 0)
                {
                    x0 += _size * 0.5f;
                    x1 += _size * 0.5f;
                    y0 += _size * 0.5f;
                    y1 += _size * 0.5f;
                }
                bool turned = Turned.IndexOf(character) >= 0;
                int at = helper.currentVertCount;
                // 顺时针转九十度：(x, y) → (y, -x)
                void Corner4(float x, float y, float u, float v) =>
                    helper.AddVert(new Vector3(middle + (turned ? y : x), center + (turned ? -x : y)), tint, new Vector2(u, v));
                Corner4(x0, y0, glyph.Uv.xMin, glyph.Uv.yMin);
                Corner4(x0, y1, glyph.Uv.xMin, glyph.Uv.yMax);
                Corner4(x1, y1, glyph.Uv.xMax, glyph.Uv.yMax);
                Corner4(x1, y0, glyph.Uv.xMax, glyph.Uv.yMin);
                helper.AddTriangle(at, at + 1, at + 2);
                helper.AddTriangle(at, at + 2, at + 3);
            }
        }
        font.Flush();
    }
}

// 翻书：一叶从这边收到书口，落到另一边再显出字来
public sealed class PageTurn : MonoBehaviour
{
    private const float Half = 0.13f, Fade = 0.16f;
    private RectTransform _leaf;
    private Image _cover;
    private float _at;

    public static void Play(Pane from, Pane to, bool leftward)
    {
        var turn = from.Object.AddComponent<PageTurn>();
        Pane leaf = from.Sub(0f, 0f, from.W, from.H, "Leaf");
        // 从左页收起的叶子收向右边，反之收向左边
        leaf.Rect.pivot = new Vector2(leftward ? 1f : 0f, 1f);
        leaf.Rect.anchoredPosition = new Vector2(leftward ? from.W * Pane.K : 0f, 0f);
        leaf.Object.AddComponent<Image>().color = BookPage.Paper;
        turn._leaf = leaf.Rect;
        if (to != null)
        {
            turn._cover = to.Sub(0f, 0f, to.W, to.H, "Leaf").Object.AddComponent<Image>();
            turn._cover.color = BookPage.Paper;
            turn._cover.raycastTarget = false;
        }
        leaf.Object.GetComponent<Image>().raycastTarget = false;
    }

    private void Update()
    {
        _at += Mathf.Min(0.05f, Time.unscaledDeltaTime);
        _leaf.localScale = new Vector3(Mathf.Clamp01(1f - _at / Half), 1f, 1f);
        if (_cover != null)
        {
            Color color = BookPage.Paper;
            color.a = Mathf.Clamp01(1f - (_at - Half) / Fade);
            _cover.color = color;
        }
        if (_at < Half + Fade) return;
        Destroy(_leaf.gameObject);
        if (_cover != null) Destroy(_cover.gameObject);
        Destroy(this);
    }
}

// 会动的图标(用户 2026-12-16 "可以添加点动态图标")：写字时毛笔走动，新书一明一暗
public sealed class IconMotion : MonoBehaviour
{
    public enum Kind { Write, Glow, Sway }

    private RectTransform _rect;
    private Graphic _graphic;
    private Vector2 _home;
    private Kind _kind;

    public static void Attach(Component target, Kind kind)
    {
        if (target == null) return;
        var motion = target.gameObject.AddComponent<IconMotion>();
        motion._rect = (RectTransform)target.transform;
        motion._graphic = target.GetComponent<Graphic>();
        motion._home = motion._rect.anchoredPosition;
        motion._kind = kind;
    }

    private void Update()
    {
        float time = Time.unscaledTime;
        switch (_kind)
        {
            case Kind.Write:
                // 一笔一笔往前走，到头提笔回来；按像素格走，不发虚
                float run = Mathf.Repeat(time / 1.4f, 1f), x = run < 0.82f ? run / 0.82f : (1f - run) / 0.18f;
                float lift = run < 0.82f ? Mathf.Abs(Mathf.Sin(time * 15f)) * 2f : 4f;
                _rect.anchoredPosition = _home + new Vector2(Mathf.Round(x * 12f), Mathf.Round(lift));
                break;
            case Kind.Glow:
                if (_graphic == null) return;
                Color color = _graphic.color;
                color.a = 0.35f + 0.65f * (0.5f + 0.5f * Mathf.Sin(time * 3.2f));
                _graphic.color = color;
                break;
            default:
                _rect.anchoredPosition = _home + new Vector2(0f, Mathf.Round(Mathf.Sin(time * 2.4f) * 2f));
                break;
        }
    }
}

// 摊开的书：木壳、黄纸、朱栏。汉字多的竖排(宽的两页、窄的一页)，也可换成横排分页(见 Across)；西文横排可滚
public static class BookPage
{
    public static readonly Color32 Paper = ShellColors.Hex(0xCFBD90), Ink = ShellColors.Hex(0x2B2016), Red = ShellColors.Hex(0x8A2A1C), Faint = ShellColors.Hex(0x6B5536);
    private static readonly Color32 Shell = ShellColors.Hex(0x3A2417), Rim = ShellColors.Hex(0x8A3A28), Edge = ShellColors.Hex(0xA8935F), Line = ShellColors.Hex(0xA8805A);
    private const float Pitch = 30f, Size = 17f, Step = 18.6f, PadX = 20f, PadY = 18f, Spine = 30f;

    // 翻了一页、等着演：-1 往前、1 往后
    private static int _turned;

    // 汉字多的书换成横排(用户 2026-12-18 "竖式排版有人不喜欢")：从左往右一行一行，左页在前
    public static bool Across => ScribeSettings.Current.layout == "horizontal";

    // 竖排、横排两枚图标签，返回占的宽
    public static float LayoutChips(Pane pane, float x, float y, Action redraw)
    {
        float at = x;
        foreach ((string id, string icon) in new[] { ("vertical", "list"), ("horizontal", "list_rows") })
        {
            string layout = id;
            bool on = ScribeSettings.Current.layout == layout || layout == "vertical" && !Across;
            at += pane.IconChip(icon, at, y, on, () =>
            {
                if (on) return;
                ScribeSettings.Current.layout = layout;
                ScribeSettings.Save();
                _turned = 0;
                redraw();
            }, LM.Get("book_layout_" + layout)) + 5f;
        }
        return at - x - 5f;
    }

    // 空白的一页(放提示、写到一半的稿子)，返回纸面上能写的那块
    public static Pane Blank(this Pane pane, float x, float y, float width, float height)
    {
        Board(pane, x, y, width, height);
        return Sheet(pane, x + 11f, y + 9f, width - 22f, height - 18f);
    }

    private static void Board(Pane pane, float x, float y, float width, float height)
    {
        pane.Fill(x, y, width, height, ShellColors.Hex(0x12130F));
        pane.Fill(x + 2f, y + 2f, width - 4f, height - 4f, Shell);
        pane.Fill(x + 2f, y + 2f, width - 4f, 2f, ShellColors.Hex(0x6B4630));
        pane.Fill(x + 2f, y + height - 4f, width - 4f, 2f, ShellColors.Hex(0x20130B));
    }

    private static Pane Sheet(Pane pane, float x, float y, float width, float height)
    {
        Pane sheet = pane.Sub(x, y, width, height, "Sheet");
        sheet.Fill(0f, 0f, width, height, Paper);
        sheet.Outline(0f, 0f, width, height, Edge);
        sheet.Outline(5f, 5f, width - 10f, height - 10f, Rim);
        return sheet.Sub(PadX, PadY, width - 2f * PadX, height - 2f * PadY, "Text");
    }

    // 画一卷，返回共几页。spine：书口上竖写的字(书名卷次)；turn 为空不给翻
    public static int Draw(this Pane pane, float x, float y, float width, float height, string title, string text, int page, Action<int> turn, string spine = null, string keep = null)
    {
        // 韩语界面先转成韩文(转完不是汉字，自然横排)
        title = KoreanReading.Display(title);
        text = KoreanReading.Display(text);
        spine = KoreanReading.Display(spine);
        Board(pane, x, y, width, height);
        bool tall = VerticalLayout.Suits(text), two = tall && width >= 560f;
        float inner = height - 18f, left = x + 11f, whole = width - 22f, leaf = two ? (whole - Spine) / 2f : whole;
        if (!tall)
        {
            Pane sheet = Sheet(pane, left, y + 9f, whole, inner);
            float head = string.IsNullOrEmpty(title) ? 0f : 36f, room = sheet.W - 14f;
            string spaced = (text ?? "").Replace("\n", "\n\n");
            Pane body = sheet.Scroll(0f, 0f, sheet.W, sheet.H, head + ShellText.HeightOf(spaced, room, 16f), keep);
            if (head > 0f) body.Text(title, 0f, 0f, room, 30f, Red, 21f);
            body.Paragraph(0f, head, room, spaced, Ink, 16f);
            _turned = 0;
            return 1;
        }

        // 竖排一列 rows 字、一页 per 列，右页在前；横排一行 rows 字、一页 per 行，左页在前
        bool across = Across;
        float textW = leaf - 2f * PadX, textH = inner - 2f * PadY;
        int rows = across ? Mathf.FloorToInt(textW / Cell) : Mathf.FloorToInt(textH / Step);
        int per = Mathf.Max(3, Mathf.FloorToInt((across ? textH : textW) / Pitch)), leaves = two ? 2 : 1;
        List<string> columns = VerticalLayout.Columns(text, rows);
        // 题目占头两列(横排占头两行)
        int lead = string.IsNullOrEmpty(title) ? 0 : 2, spread = per * leaves, pages = Mathf.Max(1, Mathf.CeilToInt((columns.Count + lead) / (float)spread));
        page = Mathf.Clamp(page, 0, pages - 1);
        var sheets = new List<Pane>();
        for (int i = 0; i < leaves; i++)
        {
            float at = two && i == 0 != across ? left + leaf + Spine : left;
            Pane sheet = Sheet(pane, at, y + 9f, leaf, inner);
            sheets.Add(sheet);
            int from = page * spread + i * per - lead, skip = Mathf.Max(0, -from);
            List<string> here = columns.Skip(Mathf.Max(0, from)).Take(per - skip).ToList();
            var red = new Dictionary<int, int>();
            for (int c = 0; c < here.Count; c++)
            {
                string start = here[c].TrimStart('　');
                string remark = ScribeRules.Remarks.FirstOrDefault(word => start.StartsWith(word, StringComparison.Ordinal));
                if (remark != null && start.Length < here[c].Length) red[c] = here[c].Length - start.Length + remark.Length;
            }
            if (across) DrawRows(sheet, here, skip, title, red, per);
            else DrawColumns(sheet, here, skip, title, red, per);
        }
        if (two)
        {
            float at = left + leaf, middle = at + Spine / 2f;
            pane.Fade(at, y + 9f, Spine / 2f, inner, Edge, ShellColors.Hex(0xC3B083));
            pane.Fade(middle, y + 9f, Spine / 2f, inner, ShellColors.Hex(0xC3B083), Edge);
            // 鱼尾
            foreach (bool top in new[] { true, false })
                for (int i = 0; i < 5; i++)
                {
                    float row = top ? y + 36f + i * 2f : y + height - 38f - i * 2f;
                    pane.Fill(middle - 9f, row, 9f - i * 0f - Mathf.Max(0, i - 1) * 2f, 2f, ShellColors.Hex(0x5A2A1C));
                    pane.Fill(middle + Mathf.Max(0, i - 1) * 2f, row, 9f - Mathf.Max(0, i - 1) * 2f, 2f, ShellColors.Hex(0x5A2A1C));
                }
            string word = spine ?? "";
            if (word.Length is > 0 and <= 14)
                for (int r = 0; r < word.Length; r++)
                    pane.Text(word[r].ToString(), at, y + height / 2f - word.Length * 8.5f + r * 17f, Spine, 18f, ShellColors.Hex(0x5A2A1C), 15f, TextAnchor.MiddleCenter);
        }
        if (_turned != 0)
        {
            // 往后翻：竖排左页翻到右边，横排右页翻到左边
            if (two) PageTurn.Play(_turned > 0 ? sheets[1] : sheets[0], _turned > 0 ? sheets[0] : sheets[1], across ? _turned < 0 : _turned > 0);
            else PageTurn.Play(sheets[0], null, _turned < 0);
            _turned = 0;
        }
        if (turn == null || pages < 2) return pages;
        // 竖排点左半往后翻、点右半往前翻；横排反过来
        void Go(int by)
        {
            _turned = by;
            turn(page + by);
        }
        if (page < pages - 1) pane.Hit(across ? left + whole / 2f : left, y + 9f, whole / 2f, inner, () => Go(1));
        if (page > 0) pane.Hit(across ? left : left + whole / 2f, y + 9f, whole / 2f, inner, () => Go(-1));
        return pages;
    }

    // 竖排的一页：从右往左一列一列，题目竖写在头两列
    private static void DrawColumns(Pane sheet, List<string> here, int skip, string title, Dictionary<int, int> red, int per)
    {
        float right = sheet.W;
        for (int c = 1; c <= per; c++) sheet.Fill(right - c * Pitch, 0f, 2f, sheet.H, Line);
        if (skip > 0 && title.Length <= 12)
            for (int r = 0; r < title.Length; r++)
                sheet.Text(title[r].ToString(), right - 2f * Pitch + 4f, 2f + r * 25f, 2f * Pitch - 6f, 26f, Red, 22f, TextAnchor.MiddleCenter);
        Pane block = sheet.Sub(0f, 0f, sheet.W - skip * Pitch, sheet.H, "Columns");
        block.Object.AddComponent<VerticalText>().Setup(here, Size * Pane.K, Pitch * Pane.K, Step * Pane.K, Ink, red, Red);
    }

    // 横排一个字格的宽
    private static float Cell => Mathf.Max(Size, Pane.TextWidth("国", Size));

    // 横排的一页：从上往下一行一行，朱栏画在每行下沿；题目居中占头两行
    private static void DrawRows(Pane sheet, List<string> here, int skip, string title, Dictionary<int, int> red, int per)
    {
        for (int r = 1; r <= per; r++) sheet.Fill(0f, r * Pitch - 2f, sheet.W, 2f, Line);
        if (skip > 0) sheet.Text(title, 0f, 0f, sheet.W, skip * Pitch - 2f, Red, 22f, TextAnchor.MiddleCenter);
        string redInk = "#" + ColorUtility.ToHtmlStringRGB(Red);
        for (int r = 0; r < here.Count; r++)
        {
            // 段首空两格按字格挪，不靠字库里全角空格的宽
            string body = here[r].TrimStart('　');
            int indent = here[r].Length - body.Length;
            if (red.TryGetValue(r, out int count) && count > indent)
                body = $"<color={redInk}>{body.Substring(0, count - indent)}</color>{body.Substring(count - indent)}";
            // 宽出一个字：行末悬着的标点不截
            sheet.Text(body, indent * Cell, (r + skip) * Pitch, sheet.W - indent * Cell + Size, Pitch - 2f, Ink, Size);
        }
    }
}
