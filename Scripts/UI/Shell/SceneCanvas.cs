using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Shell;

// 场景里的房子按哪一系画：瓦檐(华夏、日本)、坡顶石墙(西方等)、圆顶(阿拉伯、印度)
public enum SceneRoof { Eave, Gable, Dome }

// 场景画布：一张半尺寸的像素图(界面上放大一倍)，y 向下，坐标含头含尾。页面按数据现画一张、摆上去(Place)，重画时随页面一起销毁。
// 画法同参考稿 Tasks/ui-mockups/build_scenes.py：木板、砖墙、瓦檐、灯笼、光晕……
public sealed class SceneCanvas
{
    public static readonly Color32 Brass = new(176, 138, 66, 255), Picked = new(240, 200, 100, 255), Ink = new(22, 20, 16, 255), Stone = new(104, 100, 86, 255);

    public readonly int W, H;
    private readonly Color32[] _cells;

    // 宽高是参考稿像素，画布取一半
    public SceneCanvas(float width, float height, Color32 ground)
    {
        W = Mathf.Max(1, Mathf.RoundToInt(width / 2f));
        H = Mathf.Max(1, Mathf.RoundToInt(height / 2f));
        _cells = new Color32[W * H];
        for (int i = 0; i < _cells.Length; i++) _cells[i] = ground;
    }

    public static Color32 Rgb(int red, int green, int blue) => new((byte)Mathf.Clamp(red, 0, 255), (byte)Mathf.Clamp(green, 0, 255), (byte)Mathf.Clamp(blue, 0, 255), 255);
    public static Color32 Shade(Color32 color, float scale) => ShellColors.Shade(color, scale);

    public static SceneRoof RoofOf(Kingdom realm) => RoofOf(realm?.data == null || realm.isRekt() ? null : CultureService.GetRealmCulture(realm));

    public static SceneRoof RoofOf(string culture) => CultureDoctrines.SetOf(culture) switch
    {
        "huaxia" or "japan" or "aosong" => SceneRoof.Eave,
        "arabic" or "india" => SceneRoof.Dome,
        _ => SceneRoof.Gable
    };

    // ───────── 基本图形 ─────────
    public void Dot(int x, int y, Color32 color)
    {
        if (x < 0 || y < 0 || x >= W || y >= H || color.a == 0) return;
        int at = y * W + x;
        if (color.a == 255) _cells[at] = color;
        else
        {
            Color32 under = _cells[at];
            int a = color.a, b = 255 - a;
            _cells[at] = new Color32((byte)((color.r * a + under.r * b) / 255), (byte)((color.g * a + under.g * b) / 255), (byte)((color.b * a + under.b * b) / 255), 255);
        }
    }

    public void Box(int x0, int y0, int x1, int y1, Color32 color)
    {
        for (int y = Mathf.Max(0, y0); y <= Mathf.Min(H - 1, y1); y++)
            for (int x = Mathf.Max(0, x0); x <= Mathf.Min(W - 1, x1); x++) Dot(x, y, color);
    }

    public void Frame(int x0, int y0, int x1, int y1, Color32 color, int thick = 1)
    {
        Box(x0, y0, x1, y0 + thick - 1, color);
        Box(x0, y1 - thick + 1, x1, y1, color);
        Box(x0, y0, x0 + thick - 1, y1, color);
        Box(x1 - thick + 1, y0, x1, y1, color);
    }

    public void Across(int x0, int x1, int y, Color32 color) => Box(x0, y, x1, y, color);
    public void Down(int x, int y0, int y1, Color32 color) => Box(x, y0, x, y1, color);

    public void Line(float x0, float y0, float x1, float y1, Color32 color, int thick = 1)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0))));
        int back = (thick - 1) / 2;
        for (int i = 0; i <= steps; i++)
        {
            int x = Mathf.RoundToInt(Mathf.Lerp(x0, x1, i / (float)steps)) - back, y = Mathf.RoundToInt(Mathf.Lerp(y0, y1, i / (float)steps)) - back;
            Box(x, y, x + thick - 1, y + thick - 1, color);
        }
    }

    public void Dashes(float x0, float y0, float x1, float y1, Color32 color)
    {
        float far = Mathf.Max(1f, Vector2.Distance(new Vector2(x0, y0), new Vector2(x1, y1)));
        for (float at = 0f; at < far; at += 6f)
            Line(Mathf.Lerp(x0, x1, at / far), Mathf.Lerp(y0, y1, at / far), Mathf.Lerp(x0, x1, Mathf.Min(1f, (at + 2f) / far)), Mathf.Lerp(y0, y1, Mathf.Min(1f, (at + 2f) / far)), color);
    }

    public void Shape(Color32 color, params Vector2[] points)
    {
        float top = float.MaxValue, bottom = float.MinValue;
        foreach (Vector2 point in points)
        {
            top = Mathf.Min(top, point.y);
            bottom = Mathf.Max(bottom, point.y);
        }
        var cuts = new List<float>();
        for (int y = Mathf.Max(0, Mathf.FloorToInt(top)); y <= Mathf.Min(H - 1, Mathf.CeilToInt(bottom)); y++)
        {
            cuts.Clear();
            float line = y + 0.01f;
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 a = points[i], b = points[(i + 1) % points.Length];
                if (a.y <= line == b.y <= line) continue;
                cuts.Add(a.x + (line - a.y) / (b.y - a.y) * (b.x - a.x));
            }
            cuts.Sort();
            for (int i = 0; i + 1 < cuts.Count; i += 2) Across(Mathf.RoundToInt(cuts[i]), Mathf.RoundToInt(cuts[i + 1]), y, color);
        }
    }

    public void Oval(float x, float y, float radiusX, float radiusY, Color32 color, bool ring = false)
    {
        for (int py = Mathf.FloorToInt(y - radiusY); py <= y + radiusY; py++)
            for (int px = Mathf.FloorToInt(x - radiusX); px <= x + radiusX; px++)
            {
                float far = (px - x) * (px - x) / (radiusX * radiusX) + (py - y) * (py - y) / (radiusY * radiusY);
                if (far > 1f || ring && far < 1f - 2.4f / Mathf.Min(radiusX, radiusY)) continue;
                Dot(px, py, color);
            }
    }

    // 从上往下的底色
    public void Fade(int x0, int y0, int x1, int y1, Color32 from, Color32 to)
    {
        for (int y = y0; y <= y1; y++) Across(x0, x1, y, Color32.Lerp(from, to, (y - y0) / (float)Mathf.Max(1, y1 - y0)));
    }

    // 一团光：由外到里六圈
    public void Glow(float x, float y, float radius, Color32? color = null, int strength = 70)
    {
        Color32 tone = color ?? Rgb(255, 190, 90);
        for (int i = 0; i < 6; i++)
        {
            tone.a = (byte)Mathf.Clamp(strength * (i + 1) / 6f / 2.4f, 0f, 255f);
            float part = radius * (6 - i) / 6f;
            Oval(x, y, part, part, tone);
        }
    }

    // ───────── 料 ─────────
    private static int Mod(int value, int by) => (value % by + by) % by;

    public void Planks(int x0, int y0, int x1, int y1, Color32 color, int step = 10, int run = 44)
    {
        Color32 seam = Shade(color, 0.68f);
        for (int y = y0; y <= y1; y += step)
        {
            int end = Mathf.Min(y1, y + step - 1);
            Box(x0, y, x1, end, Shade(color, y / step % 2 == 1 ? 1f : 0.9f));
            Across(x0, x1, y, seam);
            for (int x = x0 + Mod(y * 7, run); x <= x1; x += run) Down(x, y, end, seam);
        }
    }

    public void Bricks(int x0, int y0, int x1, int y1, Color32 color, int width = 20, int height = 8)
    {
        Box(x0, y0, x1, y1, color);
        Color32 seam = Shade(color, 0.75f);
        int row = 0;
        for (int y = y0; y <= y1; y += height, row++)
        {
            Across(x0, x1, y, seam);
            for (int x = x0 + row % 2 * width / 2; x <= x1; x += width) Down(x, y, Mathf.Min(y1, y + height), seam);
        }
    }

    // 顶上一道彩画的梁
    public void Beam(int y, int height)
    {
        Box(0, y, W, y + height - 1, Rgb(30, 52, 46));
        for (int x = 4; x < W; x += 14) Box(x, y + 1, x + 6, y + height - 3, Rgb(58, 92, 78));
        Box(0, y + height, W, y + height + 1, Brass);
    }

    public void Pillar(int x, int y0, int y1, int width, Color32? color = null)
    {
        Color32 tone = color ?? Rgb(118, 38, 28);
        Box(x, y0, x + width - 1, y1, tone);
        Box(x, y0, x + Mathf.Max(0, width / 6), y1, Shade(tone, 1.34f));
        Box(x + width - 1 - Mathf.Max(0, width / 6), y0, x + width - 1, y1, Shade(tone, 0.64f));
    }

    public static readonly Color32 EaveGreen = new(44, 74, 66, 255), RedTile = new(128, 62, 42, 255), Slate = new(70, 72, 70, 255), Thatch = new(110, 92, 56, 255);

    // 屋顶：占 y ~ y+height，压着 x0 ~ x1 两边各出 over。瓦檐角上翘；坡顶是梯形、两头收；圆顶是中间一个穹窿压着平檐
    public void Roof(SceneRoof roof, int x0, int x1, int y, Color32 color, int height = 9, int over = 8)
    {
        if (roof == SceneRoof.Gable)
        {
            for (int i = 0; i < height; i++)
            {
                int wide = Mathf.RoundToInt(Mathf.Lerp(-height * 0.6f, over * 0.6f, i / (float)Mathf.Max(1, height - 1)));
                Across(x0 - wide, x1 + wide, y + i, Shade(color, i % 3 == 2 ? 0.74f : 1.16f - 0.05f * i));
            }
            Across(x0 + height / 2, x1 - height / 2, y, Shade(color, 1.4f));
            Across(x0 - over / 2, x1 + over / 2, y + height, Ink);
            return;
        }
        if (roof == SceneRoof.Dome)
        {
            float middle = (x0 + x1) / 2f, radius = Mathf.Min(height * 1.25f, (x1 - x0) / 3f);
            for (int i = 0; i < height; i++)
            {
                float reach = radius * Mathf.Sqrt(Mathf.Clamp01(1f - (height - i) * (height - i) / (float)(height * height * 1.02f)));
                Across(Mathf.RoundToInt(middle - reach), Mathf.RoundToInt(middle + reach), y + i, Shade(color, 1.25f - 0.05f * i));
            }
            Down(Mathf.RoundToInt(middle), y - 3, y, Brass);
            Box(x0 - 2, y + height - 3, x1 + 2, y + height - 1, Rgb(176, 160, 124));
            for (int x = x0 - 2; x < x1 + 2; x += 6) Box(x, y + height - 5, x + 3, y + height - 4, Rgb(176, 160, 124));
            Across(x0 - 2, x1 + 2, y + height, Ink);
            return;
        }
        for (int i = 0; i < height; i++) Across(x0 - over * i / height, x1 + over * i / height, y + i, Shade(color, 1.15f - 0.05f * i));
        for (int x = x0 - over + 2; x < x1 + over; x += 5) Down(x, y + 2, y + height - 1, Shade(color, 0.62f));
        Across(x0 - 2, x1 + 2, y, Brass);
        Across(x0 - over, x1 + over, y + height, Ink);
        Line(x0 - over, y + height - 1, x0 - over - 3, y + height - 4, Shade(color, 1.2f), 2);
        Line(x1 + over, y + height - 1, x1 + over + 3, y + height - 4, Shade(color, 1.2f), 2);
    }

    public static Color32 RoofColor(SceneRoof roof) => roof switch { SceneRoof.Eave => EaveGreen, SceneRoof.Dome => new Color32(74, 112, 118, 255), _ => RedTile };
    public static Color32 WallColor(SceneRoof roof) => roof switch { SceneRoof.Eave => new Color32(52, 34, 26, 255), SceneRoof.Dome => new Color32(116, 98, 70, 255), _ => new Color32(84, 78, 68, 255) };
    public static Color32 PostColor(SceneRoof roof) => roof switch { SceneRoof.Eave => new Color32(120, 40, 28, 255), SceneRoof.Dome => new Color32(150, 130, 94, 255), _ => new Color32(112, 106, 92, 255) };

    public void Lantern(int x, int y, int from = 0)
    {
        Down(x, from, y, Rgb(60, 48, 30));
        Box(x - 4, y, x + 4, y + 1, Brass);
        Box(x - 5, y + 2, x + 5, y + 10, Rgb(190, 60, 36));
        Box(x - 2, y + 2, x + 1, y + 10, Rgb(240, 150, 70));
        Box(x - 4, y + 11, x + 4, y + 12, Brass);
        Down(x, y + 13, y + 17, Rgb(190, 60, 36));
    }

    // 街上的行人：十来个像素高的小影子，只作点缀
    public void Walker(int x, int feet, int seed)
    {
        Color32[] coats = { Rgb(150, 62, 44), Rgb(70, 92, 120), Rgb(96, 110, 66), Rgb(140, 112, 60), Rgb(104, 78, 112) };
        Color32 coat = coats[Mod(seed * 7, coats.Length)], skin = Rgb(212, 164, 122), hair = Rgb(50, 38, 30);
        Box(x - 2, feet, x + 3, feet, new Color32(0, 0, 0, 80));
        Box(x - 1, feet - 10, x + 1, feet - 10, hair);
        Box(x - 1, feet - 9, x + 1, feet - 8, skin);
        Box(x - 2, feet - 7, x + 2, feet - 3, coat);
        Box(x - 2, feet - 7, x - 2, feet - 3, Shade(coat, 0.7f));
        Box(x - 1, feet - 2, x - 1, feet - 1, Shade(coat, 0.5f));
        Box(x + 1, feet - 2, x + 1, feet - 1, Shade(coat, 0.5f));
    }

    // ───────── 摆上去 ─────────
    private sealed class Holder : MonoBehaviour
    {
        public Sprite Art;

        private void OnDestroy()
        {
            if (Art == null) return;
            Object.Destroy(Art.texture);
            Object.Destroy(Art);
        }
    }

    // 剪下一块放大(取最近的格子)：右栏大像用
    public SceneCanvas Crop(int x, int y, int wide, int tall, float width, float height)
    {
        var part = new SceneCanvas(width, height, Ink);
        for (int py = 0; py < part.H; py++)
            for (int px = 0; px < part.W; px++)
            {
                int fromX = x + px * wide / part.W, fromY = y + py * tall / part.H;
                if (fromX >= 0 && fromY >= 0 && fromX < W && fromY < H) part._cells[py * part.W + px] = _cells[fromY * W + fromX];
            }
        return part;
    }

    // 画好了贴到页面上；返回同样大小的一块，人和牌子往上摆(坐标仍是参考稿像素)
    // framed：外面描不描黑边(叠在别的画布上的那层不描)
    public Pane Place(Pane page, float x, float y, float width, float height, bool framed = true)
    {
        var flipped = new Color32[_cells.Length];
        for (int row = 0; row < H; row++) Array.Copy(_cells, row * W, flipped, (H - 1 - row) * W, W);
        var texture = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(flipped);
        texture.Apply(false, true);
        Sprite art = Sprite.Create(texture, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f));
        Pane stage = page.Sub(x, y, width, height, "Scene");
        stage.Object.AddComponent<Holder>().Art = art;
        stage.Picture(art, 0f, 0f, width, height, keepAspect: false);
        // 子件总压在本块自己的填色上面，所以另开一层给页面摆东西，填色才不会被底图盖住
        Pane over = stage.Sub(0f, 0f, width, height, "Over");
        if (framed) over.Outline(0f, 0f, width, height, ShellColors.CardEdge);
        return over;
    }
}
