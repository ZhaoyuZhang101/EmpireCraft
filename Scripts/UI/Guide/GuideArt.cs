using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Guide;

// 教程的图示，写在 Guide.json 的 pics、map 里：
// i:<图标>+<图标>        一到两枚图标(名字同 ShellArt.Icon)
// m:<四行，每行六格> 记号  小地图。a～f 各一色，大写是淡一档，. 是不相干的地，~ 是海，1 = a、b 斜纹。
//                        记号：@图标@列,行　>列,行-列,行 箭头　=列,行-列,行 道路
// b:<几成>/<门槛>!<色>   横条；s:<l 左重 | r 右重>@<左图标>,<右图标> 天平；p:<份>,<份> 饼图；c:<fall|rise|steps> 走势；
// t:<heir|sons|kin>      传承图，描亮的是接位的那支
// 预览同样照这份写法画(Tasks/ui-mockups/build_guide_preview.py)，改了画法两边一起改
public static class GuideArt
{
    private const int Columns = 6, Rows = 4;
    private static readonly Color32 Plain = ShellColors.Hex(0x3D423B), Sea = ShellColors.Hex(0x1B2932), Ripple = ShellColors.Hex(0x22343F),
        Ground = ShellColors.Hex(0x22261E), Floor = ShellColors.Hex(0x1A1D17), Glow = ShellColors.Hex(0x343A2D);
    private static readonly Color32[] Realms =
    {
        ShellColors.Hex(0x3F5A86), ShellColors.Hex(0x8D3F2C), ShellColors.Hex(0x4C7A55), ShellColors.Hex(0xC9A040), ShellColors.Hex(0x6B4A7A), ShellColors.Hex(0x7A6040)
    };

    public static void Draw(Pane page, string spec, float x, float y, float width, float height)
    {
        int cut = spec.IndexOf(':');
        string kind = cut < 0 ? "i" : spec.Substring(0, cut), body = spec.Substring(cut + 1);
        switch (kind)
        {
            case "m": DrawMap(page, body, x, y, width, height); break;
            case "b": DrawBar(page, body, x, y, width, height); break;
            case "s": DrawScale(page, body, x, y, width, height); break;
            case "p": DrawPie(page, body, x, y, width, height); break;
            case "c": DrawCurve(page, body, x, y, width, height); break;
            case "t": DrawTree(page, body, x, y, width, height); break;
            default: DrawIcons(page, body, x, y, width, height); break;
        }
    }

    public static Color32 ColorOf(char mark) => mark switch
    {
        'r' => ShellColors.Red,
        >= 'a' and <= 'f' => Realms[mark - 'a'],
        >= 'A' and <= 'F' => Color32.Lerp(Realms[mark - 'A'], Plain, 0.6f),
        _ => Plain
    };

    // 图例前面那个记号：一个字母是色块，数字是斜纹，其余是图标
    public static void Legend(Pane page, string mark, float x, float y)
    {
        if (mark.Length > 1)
        {
            page.Icon(mark, x - 4f, y - 4f);
            return;
        }
        var canvas = new SceneCanvas(20f, 20f, ColorOf(mark[0]));
        if (mark[0] == '1')
            for (int py = 0; py < canvas.H; py++)
                for (int px = 0; px < canvas.W; px++) canvas.Dot(px, py, (px + py) % 6 < 3 ? Realms[0] : Realms[1]);
        canvas.Place(page, x, y, 20f, 20f);
    }

    // ───────── 小地图 ─────────
    private static float Roll(int column, int row, int salt)
    {
        unchecked
        {
            uint mixed = (uint)(column * 73 + row * 151 + salt * 37 + 11) * 2654435761u;
            return (mixed >> 12 & 1023u) / 1023f;
        }
    }

    private static Vector2 Seat(int column, int row, float width, float height) => new(
        (column + 0.5f + (Roll(column, row, 1) - 0.5f) * 0.56f) * width / Columns, (row + 0.5f + (Roll(column, row, 2) - 0.5f) * 0.56f) * height / Rows);

    private static void DrawMap(Pane page, string body, float x, float y, float width, float height)
    {
        string[] parts = body.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        string[] cells = parts[0].Split('/');
        var canvas = new SceneCanvas(width, height, Plain);
        int w = canvas.W, h = canvas.H;
        var owner = new int[w * h];
        for (int py = 0; py < h; py++)
            for (int px = 0; px < w; px++)
            {
                // 边界不走直线：先把点挪一挪，再看离哪一格近
                float at = px + 2.4f * Mathf.Sin(py * 0.29f + 1.3f) + 1.3f * Mathf.Sin(py * 0.83f + px * 0.11f);
                float down = py + 2.2f * Mathf.Sin(px * 0.27f + 0.7f) + 1.2f * Mathf.Sin(px * 0.71f + py * 0.13f);
                int column = Mathf.Clamp((int)(at * Columns / w), 0, Columns - 1), row = Mathf.Clamp((int)(down * Rows / h), 0, Rows - 1), best = 0;
                float near = float.MaxValue;
                for (int r = Mathf.Max(0, row - 1); r <= Mathf.Min(Rows - 1, row + 1); r++)
                    for (int c = Mathf.Max(0, column - 1); c <= Mathf.Min(Columns - 1, column + 1); c++)
                    {
                        Vector2 seat = Seat(c, r, w, h);
                        float far = (at - seat.x) * (at - seat.x) + (down - seat.y) * (down - seat.y);
                        if (far >= near) continue;
                        near = far;
                        best = r * Columns + c;
                    }
                owner[py * w + px] = best;
            }
        char Mark(int cell) => cells[cell / Columns][cell % Columns];
        for (int py = 0; py < h; py++)
            for (int px = 0; px < w; px++)
            {
                int cell = owner[py * w + px];
                char mark = Mark(cell);
                if (mark == '~')
                {
                    canvas.Dot(px, py, py % 6 == 0 && (px + py) % 8 < 4 ? Ripple : Sea);
                    continue;
                }
                Color32 color = mark == '1' ? (px + py) % 6 < 3 ? Realms[0] : Realms[1] : ColorOf(mark);
                int right = px + 1 < w ? owner[py * w + px + 1] : cell, below = py + 1 < h ? owner[(py + 1) * w + px] : cell;
                if (char.ToLowerInvariant(Mark(right)) != char.ToLowerInvariant(mark) || char.ToLowerInvariant(Mark(below)) != char.ToLowerInvariant(mark))
                    color = SceneCanvas.Ink;
                else if (right != cell || below != cell) color = SceneCanvas.Shade(color, 0.74f);
                canvas.Dot(px, py, color);
            }
        var icons = new List<(string icon, Vector2 seat)>();
        foreach (string part in parts.Skip(1))
        {
            string rest = part.Substring(1);
            if (part[0] == '@')
            {
                int split = rest.IndexOf('@');
                icons.Add((rest.Substring(0, split), Point(rest.Substring(split + 1), w, h)));
                continue;
            }
            string[] ends = rest.Split('-');
            Vector2 from = Point(ends[0], w, h), to = Point(ends[1], w, h);
            if (part[0] == '=')
            {
                canvas.Line(from.x, from.y, to.x, to.y, SceneCanvas.Ink, 4);
                canvas.Line(from.x, from.y, to.x, to.y, ShellColors.Hex(0xC8B48A), 2);
            }
            else Arrow(canvas, from, to);
        }
        Pane stage = canvas.Place(page, x, y, width, height);
        foreach ((string icon, Vector2 seat) in icons) stage.Icon(icon, Mathf.Clamp(seat.x * 2f - 18f, 2f, width - 38f), Mathf.Clamp(seat.y * 2f - 18f, 2f, height - 38f), 36f);
    }

    private static Vector2 Point(string text, float width, float height)
    {
        string[] at = text.Split(',');
        return Seat(int.Parse(at[0], CultureInfo.InvariantCulture), int.Parse(at[1], CultureInfo.InvariantCulture), width, height);
    }

    private static void Arrow(SceneCanvas canvas, Vector2 from, Vector2 to)
    {
        Vector2 way = (to - from).normalized, side = new(-way.y, way.x), neck = to - way * 7f;
        canvas.Line(from.x, from.y, neck.x, neck.y, SceneCanvas.Ink, 5);
        canvas.Shape(SceneCanvas.Ink, to + way * 2f, neck + side * 7f - way, neck - side * 7f - way);
        canvas.Line(from.x, from.y, neck.x, neck.y, ShellColors.Gold, 3);
        canvas.Shape(ShellColors.Gold, to, neck + side * 5f, neck - side * 5f);
    }

    // ───────── 其余图示 ─────────
    // 台面：暗底、中间一团亮，下面一道地面
    private static SceneCanvas Stage(float width, float height, bool floor = true)
    {
        var canvas = new SceneCanvas(width, height, Ground);
        canvas.Oval(canvas.W / 2f, canvas.H * 0.5f, canvas.W * 0.36f, canvas.H * 0.44f, Glow);
        if (floor) canvas.Box(0, Mathf.RoundToInt(canvas.H * 0.8f), canvas.W - 1, canvas.H - 1, Floor);
        return canvas;
    }

    private static void DrawIcons(Pane page, string body, float x, float y, float width, float height)
    {
        string[] icons = body.Split('+');
        Pane stage = Stage(width, height).Place(page, x, y, width, height);
        float size = icons.Length > 1 ? 56f : 84f, total = icons.Length * size + (icons.Length - 1) * 6f;
        for (int i = 0; i < icons.Length; i++) stage.Icon(icons[i], (width - total) / 2f + i * (size + 6f), height * 0.84f - size, size);
    }

    private static void DrawBar(Pane page, string body, float x, float y, float width, float height)
    {
        string[] halves = body.Split('!'), numbers = halves[0].Split('/');
        float value = float.Parse(numbers[0], CultureInfo.InvariantCulture);
        Color32 color = ColorOf(halves.Length > 1 ? halves[1][0] : 'c');
        Pane stage = Stage(width, height, false).Place(page, x, y, width, height);
        float left = 18f, wide = width - 36f, top = height / 2f + 6f;
        stage.Text(numbers[0], 0f, height / 2f - 44f, width, 40f, ShellColors.Cream, 30f, TextAnchor.MiddleCenter);
        stage.Bar(left, top, wide, 20f, (value / 100f, color));
        if (numbers.Length < 2) return;
        float mark = float.Parse(numbers[1], CultureInfo.InvariantCulture), at = left + wide * mark / 100f;
        stage.Fill(Mathf.Min(at, left + wide - 2f) - 1f, top - 6f, 4f, 32f, ShellColors.Gold);
        stage.Text(numbers[1], Mathf.Clamp(at - 20f, 4f, width - 44f), top + 26f, 40f, 20f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
    }

    private static void DrawScale(Pane page, string body, float x, float y, float width, float height)
    {
        SceneCanvas canvas = Stage(width, height);
        string[] halves = body.Split('@'), icons = halves[1].Split(',');
        float middle = canvas.W / 2f, top = canvas.H * 0.2f, tilt = canvas.H * 0.1f * (halves[0] == "l" ? 1f : -1f), arm = Mathf.Min(canvas.W * 0.32f, 60f);
        canvas.Box((int)middle - 1, (int)top, (int)middle + 1, (int)(canvas.H * 0.86f), SceneCanvas.Brass);
        canvas.Box((int)middle - 14, (int)(canvas.H * 0.86f), (int)middle + 14, (int)(canvas.H * 0.86f) + 3, SceneCanvas.Brass);
        canvas.Line(middle - arm, top + tilt, middle + arm, top - tilt, SceneCanvas.Brass, 3);
        var pans = new[] { new Vector2(middle - arm, top + tilt), new Vector2(middle + arm, top - tilt) };
        float drop = canvas.H * 0.42f;
        foreach (Vector2 pan in pans)
        {
            canvas.Line(pan.x, pan.y, pan.x - 13f, pan.y + drop, SceneCanvas.Stone);
            canvas.Line(pan.x, pan.y, pan.x + 13f, pan.y + drop, SceneCanvas.Stone);
            canvas.Box((int)pan.x - 16, (int)(pan.y + drop), (int)pan.x + 16, (int)(pan.y + drop) + 2, SceneCanvas.Brass);
        }
        Pane stage = canvas.Place(page, x, y, width, height);
        for (int i = 0; i < 2; i++) stage.Icon(icons[i], pans[i].x * 2f - 21f, (pans[i].y + drop) * 2f - 41f, 42f);
    }

    private static void DrawPie(Pane page, string body, float x, float y, float width, float height)
    {
        Pane stage = Stage(width, height, false).Place(page, x, y, width, height);
        var parts = body.Split(',').Select((share, at) => (float.Parse(share, CultureInfo.InvariantCulture), Realms[at % Realms.Length], (Sprite)null)).ToList();
        int radius = Mathf.FloorToInt((height - 24f) / 4f) - 3;
        float side = (2 * radius + 6) * 2f;
        stage.Pie(parts, (width - side) / 2f, (height - side) / 2f, radius);
    }

    private static void DrawCurve(Pane page, string body, float x, float y, float width, float height)
    {
        SceneCanvas canvas = Stage(width, height, false);
        float left = canvas.W * 0.12f, right = canvas.W * 0.88f, top = canvas.H * 0.16f, bottom = canvas.H * 0.84f;
        Color32 color = body == "rise" ? ShellColors.Green : ShellColors.Red;
        float Height(float at) => body switch
        {
            "rise" => at * at,
            "steps" => 1f - Mathf.Min(3f, Mathf.Floor(at * 4f)) * 0.27f,
            _ => 1f - at * at
        };
        float before = 0f;
        for (int px = (int)left; px <= (int)right; px++)
        {
            float line = Mathf.Lerp(bottom - 4f, top, Height((px - left) / (right - left)));
            canvas.Box(px, (int)line, px, (int)bottom, new Color32(color.r, color.g, color.b, 60));
            canvas.Line(px, px == (int)left ? line : before, px, line, color, 2);
            before = line;
        }
        canvas.Line(left, top - 3f, left, bottom, SceneCanvas.Stone, 2);
        canvas.Line(left, bottom, right, bottom, SceneCanvas.Stone, 2);
        canvas.Place(page, x, y, width, height);
    }

    private static void DrawTree(Pane page, string body, float x, float y, float width, float height)
    {
        SceneCanvas canvas = Stage(width, height, false);
        float w = canvas.W, h = canvas.H;
        var king = new Vector2(w * 0.38f, h * 0.24f);
        var uncle = new Vector2(w * 0.8f, h * 0.24f);
        Vector2[] sons = { new(w * 0.16f, h * 0.74f), new(w * 0.38f, h * 0.74f), new(w * 0.6f, h * 0.74f) };
        canvas.Line(king.x, king.y, king.x, h * 0.5f, SceneCanvas.Stone, 2);
        canvas.Line(sons[0].x, h * 0.5f, sons[2].x, h * 0.5f, SceneCanvas.Stone, 2);
        foreach (Vector2 son in sons) canvas.Line(son.x, h * 0.5f, son.x, son.y, SceneCanvas.Stone, 2);
        canvas.Line(king.x, king.y, uncle.x, uncle.y, SceneCanvas.Stone, 2);
        bool kin = body == "kin";
        void Node(Vector2 at, bool on)
        {
            canvas.Box((int)at.x - 11, (int)at.y - 11, (int)at.x + 11, (int)at.y + 11, on ? ShellColors.Gold : SceneCanvas.Ink);
            canvas.Box((int)at.x - 10, (int)at.y - 10, (int)at.x + 10, (int)at.y + 10, on ? ShellColors.Hex(0x4A3A18) : ShellColors.Hex(0x2C3028));
        }
        Node(king, false);
        Node(uncle, kin);
        for (int i = 0; i < sons.Length; i++) Node(sons[i], !kin && (body == "heir" ? i == 0 : i > 0));
        Pane stage = canvas.Place(page, x, y, width, height);
        void Face(Vector2 at, string icon, bool dim) => stage.Icon(icon, at.x * 2f - 16f, at.y * 2f - 16f, 32f, dim);
        Face(king, "crown", false);
        Face(uncle, "people", !kin);
        for (int i = 0; i < sons.Length; i++) Face(sons[i], kin ? "broken_chain" : body == "heir" && i == 0 ? "seal" : "people", kin || body == "heir" && i > 0);
    }
}
