using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.UI.Shell;

// 界面用的像素字(缝合像素 12px，SIL OFL，见 Assets/Fonts/FusionPixel)：字形包 + 自己排版。
// 从文件读的字体在游戏里常画不出字，字形包做的字体又不认字号，所以不用 Unity 的 Text，直接按字形拼网格
public static class PixelFont
{
    private static BakedGlyphFont _font;
    private static bool _tried;

    public static BakedGlyphFont Font
    {
        get
        {
            if (_tried) return _font;
            _tried = true;
            string path = Path.Combine(ModClass._declare.FolderPath, "Assets", "Fonts", "FusionPixel", "FusionPixel12.glyphs");
            _font = BakedGlyphFont.TryLoad(path, "fusion_pixel", 2048);
            if (_font == null) LogService.LogError($"[EmpireCraft][界面] 像素字体没有读到，新界面不会有文字: {path}");
            return _font;
        }
    }

    // 一个字的宽(字号为 1)：字库没有的按一格空位算
    public static float Advance(char character)
    {
        float advance = Font?.Advance(character) ?? 0f;
        if (advance > 0f) return advance;
        return char.IsWhiteSpace(character) ? 0.42f : character >= 0x2E80 ? 1f : 0.5f;
    }

    public static float Measure(string text, float size)
    {
        text = KoreanReading.Display(text);
        float width = 0f, widest = 0f;
        foreach (RichChar item in RichChar.Parse(text))
        {
            if (item.Char == '\n')
            {
                widest = Mathf.Max(widest, width);
                width = 0f;
            }
            else width += Advance(item.Char);
        }
        return Mathf.Max(widest, width) * size;
    }
}

// 带颜色的一个字：认 <color=…>，别的富文本标签略过
public readonly struct RichChar
{
    public readonly char Char;
    public readonly Color32? Color;

    private RichChar(char character, Color32? color)
    {
        Char = character;
        Color = color;
    }

    public static List<RichChar> Parse(string text)
    {
        var result = new List<RichChar>(text?.Length ?? 0);
        if (string.IsNullOrEmpty(text)) return result;
        text = EmpireCraft.Scripts.HelperFunc.NameGap.Hide(text);
        var colors = new Stack<Color32?>();
        Color32? current = null;
        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            if (character == '<')
            {
                int end = text.IndexOf('>', i + 1);
                if (end > 0 && end - i < 40 && IsTag(text, i + 1, end))
                {
                    string tag = text.Substring(i + 1, end - i - 1);
                    if (tag.StartsWith("color=", StringComparison.OrdinalIgnoreCase))
                    {
                        colors.Push(current);
                        if (ColorUtility.TryParseHtmlString(tag.Substring(6).Trim('"', '\''), out Color parsed)) current = parsed;
                    }
                    else if (tag.Equals("/color", StringComparison.OrdinalIgnoreCase) && colors.Count > 0) current = colors.Pop();
                    i = end;
                    continue;
                }
            }
            if (character != '\r') result.Add(new RichChar(Known(character), current));
        }
        return result;
    }

    // 字库里没有的简体字写成有的那个字形
    private static char Known(char character) => character switch { '镳' => '鑣', '銮' => '鑾', '谘' => '諮', _ => character };

    private static bool IsTag(string text, int from, int end)
    {
        string body = text.Substring(from, end - from).TrimStart('/');
        return body.StartsWith("color", StringComparison.OrdinalIgnoreCase) || body.StartsWith("size", StringComparison.OrdinalIgnoreCase) ||
               body is "b" or "i" or "B" or "I";
    }

    public static string Plain(string text)
    {
        var builder = new StringBuilder();
        foreach (RichChar item in Parse(text)) builder.Append(item.Char);
        return builder.ToString();
    }
}

// 一段像素字：字号、对齐、是否换行；不换行时放不下的截断加"…"
public sealed class PixelLabel : MaskableGraphic
{
    private const float LineHeight = 1.3f;
    private string _text = "";
    private float _size = 8f;
    private TextAnchor _anchor = TextAnchor.MiddleLeft;
    private bool _wrap;

    public override Texture mainTexture => PixelFont.Font?.Atlas != null ? PixelFont.Font.Atlas : s_WhiteTexture;

    // 上一次排版放不下、被截断了
    public bool Clipped { get; private set; }

    public string Text
    {
        get => _text;
        set
        {
            value ??= "";
            if (_text == value) return;
            _text = value;
            SetVerticesDirty();
        }
    }

    public void Setup(string text, float size, Color tint, TextAnchor anchor, bool wrap)
    {
        _text = text ?? "";
        _size = size;
        _anchor = anchor;
        _wrap = wrap;
        color = tint;
        raycastTarget = false;
        Clipped = !wrap && PixelFont.Measure(_text, size) > rectTransform.rect.width + 0.5f;
        SetAllDirty();
    }

    // 给定宽度里占多高(换行的长文用)
    public static float HeightOf(string text, float size, float width) => Break(RichChar.Parse(KoreanReading.Display(text)), size, width, true).Count * size * LineHeight;

    private static List<List<RichChar>> Break(List<RichChar> chars, float size, float width, bool wrap)
    {
        var lines = new List<List<RichChar>>();
        var line = new List<RichChar>();
        float used = 0f;
        foreach (RichChar item in chars)
        {
            if (item.Char == '\n')
            {
                lines.Add(line);
                line = new List<RichChar>();
                used = 0f;
                continue;
            }
            float advance = PixelFont.Advance(item.Char) * size;
            if (wrap && used + advance > width + 0.01f && line.Count > 0)
            {
                // 西文在上一个空格处断开，整词挪下去
                int space = item.Char < 0x2E80 && item.Char != ' ' ? line.FindLastIndex(previous => previous.Char == ' ' || previous.Char >= 0x2E80) : -1;
                var next = new List<RichChar>();
                if (space >= 0 && space < line.Count - 1)
                {
                    next = line.GetRange(space + 1, line.Count - space - 1);
                    line.RemoveRange(space + 1, line.Count - space - 1);
                }
                lines.Add(line);
                line = next;
                used = 0f;
                foreach (RichChar moved in line) used += PixelFont.Advance(moved.Char) * size;
                if (item.Char == ' ') continue;
            }
            line.Add(item);
            used += advance;
        }
        lines.Add(line);
        return lines;
    }

    private static float WidthOf(List<RichChar> line, float size)
    {
        float width = 0f;
        foreach (RichChar item in line) width += PixelFont.Advance(item.Char);
        return width * size;
    }

    private static void Ellipsize(List<RichChar> line, float size, float width)
    {
        if (WidthOf(line, size) <= width + 0.5f) return;
        RichChar dots = RichChar.Parse("…")[0];
        float room = width - PixelFont.Advance('…') * size;
        while (line.Count > 0 && WidthOf(line, size) > room) line.RemoveAt(line.Count - 1);
        line.Add(dots);
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        helper.Clear();
        Draw(helper, _text, _size, rectTransform.rect, _anchor, _wrap, !_wrap, color);
    }

    // 把一段字排进矩形里；cut = 放不下的截断加"…"
    public static void Draw(VertexHelper helper, string text, float size, Rect rect, TextAnchor anchor, bool wrap, bool cut, Color color)
    {
        BakedGlyphFont font = PixelFont.Font;
        if (font == null || string.IsNullOrEmpty(text)) return;
        // 韩语界面：汉字转韩文读音(Unity 文字在设字时已转过，这里管直接画的像素字)
        text = KoreanReading.Display(text);
        List<List<RichChar>> lines = Break(RichChar.Parse(text), size, rect.width, wrap);
        if (cut)
            foreach (List<RichChar> line in lines) Ellipsize(line, size, rect.width);
        float lineHeight = size * LineHeight, block = lines.Count * lineHeight;
        int column = (int)anchor % 3, row = (int)anchor / 3;
        float top = row == 0 ? rect.yMax : row == 1 ? rect.center.y + block / 2f : rect.yMin + block;
        for (int i = 0; i < lines.Count; i++)
        {
            float width = WidthOf(lines[i], size);
            float pen = column == 0 ? rect.xMin : column == 1 ? rect.center.x - width / 2f : rect.xMax - width;
            float baseline = top - i * lineHeight - (lineHeight + (font.Ascent - font.Descent) * size) / 2f;
            foreach (RichChar item in lines[i])
            {
                if (font.TryGlyph(item.Char, out BakedGlyphFont.Glyph glyph))
                {
                    Color32 tint = item.Color.HasValue ? (Color32)((Color)item.Color.Value * new Color(1f, 1f, 1f, color.a)) : (Color32)color;
                    float x0 = pen + glyph.Left * size, y1 = baseline + glyph.Top * size;
                    float x1 = x0 + glyph.Width * size, y0 = y1 - glyph.Height * size;
                    int at = helper.currentVertCount;
                    helper.AddVert(new Vector3(x0, y0), tint, new Vector2(glyph.Uv.xMin, glyph.Uv.yMin));
                    helper.AddVert(new Vector3(x0, y1), tint, new Vector2(glyph.Uv.xMin, glyph.Uv.yMax));
                    helper.AddVert(new Vector3(x1, y1), tint, new Vector2(glyph.Uv.xMax, glyph.Uv.yMax));
                    helper.AddVert(new Vector3(x1, y0), tint, new Vector2(glyph.Uv.xMax, glyph.Uv.yMin));
                    helper.AddTriangle(at, at + 1, at + 2);
                    helper.AddTriangle(at, at + 2, at + 3);
                }
                pen += PixelFont.Advance(item.Char) * size;
            }
        }
        font.Flush();
    }
}
