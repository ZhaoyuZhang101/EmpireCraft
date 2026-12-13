using System;
using System.Collections.Generic;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 图外场景的排布与合成(只算像素，不碰场景对象)：桌面铺底、四周压暗、灯火照亮，再摆裱边与陈设，正中给地图留空。
// 一律用"场景像素"量：地图的长边或高边定为 RefWidth×RefHeight，裱边、陈设的大小就跟着地图走。图块由 Tools/IconForge/map_scene_forge.py 生成
public static class MapDeskComposer
{
    public const int RefWidth = 654, RefHeight = 352;
    // 拉到最远时至少看得见的半高、半宽(地图加两边陈设)；竖屏只求看全裱边
    private const float HalfHeight = 233f, HalfWidth = 153f, HalfWidthTall = 57f;
    // 裱边九宫格的角与边(同脚本里的 CX、CY、T)
    private const int CornerX = 64, CornerY = 40, Edge = 24;
    // 陈设那一列的中线离地图边多远
    private const int Column = 106;

    public sealed class Picture
    {
        public int Width, Height;
        // 行自下而上(同 Texture2D.GetPixels32)
        public Color32[] Pixels;
    }

    // side -1 左、1 右；x 偏离那一列的中线，y 离地图正中多高(向上为正)；light 为灯火的颜色(不写的不发光)
    public readonly struct Prop
    {
        public readonly string Name;
        public readonly int Side, X, Y;
        public readonly Color32? Light;

        public Prop(string name, int side, int x, int y, Color32? light = null)
        {
            Name = name;
            Side = side;
            X = x;
            Y = y;
            Light = light;
        }
    }

    // 时代 → 陈设。左上角留给屏幕左侧的消息，左边从中间往下摆
    public static readonly Dictionary<string, Prop[]> Layouts = new()
    {
        ["tribal"] = new[]
        {
            new Prop("spears", -1, -4, 66), new Prop("hand_drum", -1, 6, -34), new Prop("campfire", -1, -2, -140, new Color32(255, 150, 70, 255)),
            new Prop("antlers", 1, 0, 146), new Prop("shells", 1, -14, 50), new Prop("stone_axe", 1, 8, -42), new Prop("clay_pot", 1, -4, -142)
        },
        ["classic"] = new[]
        {
            new Prop("bamboo", -1, -2, 66), new Prop("brush", -1, 4, -32), new Prop("candle", -1, -4, -138, new Color32(255, 170, 80, 255)),
            new Prop("imperial_seal", 1, 4, 148), new Prop("cash_coins", 1, -16, 54), new Prop("edict", 1, 4, -40), new Prop("token", 1, -2, -142)
        },
        ["industrial"] = new[]
        {
            new Prop("globe", -1, 0, 62), new Prop("telegraph", -1, 2, -38), new Prop("oil_lamp", -1, -2, -140, new Color32(255, 190, 100, 255)),
            new Prop("sextant", 1, 0, 146), new Prop("pocket_watch", 1, -14, 48), new Prop("letter", 1, 4, -46), new Prop("inkwell", 1, -2, -144)
        },
        ["modern"] = new[]
        {
            new Prop("field_radio", -1, 0, 66), new Prop("telephone", -1, 2, -36), new Prop("desk_lamp", -1, -2, -140, new Color32(255, 226, 160, 255)),
            new Prop("folder", 1, 2, 146), new Prop("magnifier", 1, -8, 44), new Prop("mug", 1, 12, -50), new Prop("pencils", 1, -4, -142)
        }
    };

    // 一张图在给定画面宽高比下怎么摆
    public struct Plan
    {
        // 一个场景像素合多少地图格
        public float Unit;
        // 地图占多少场景像素(往小里取，四边略压在地图底下)
        public int MapWidth, MapHeight;
        // 地图外每边铺多宽的桌面：镜头中心最远到图边，再看半个屏幕
        public int MarginX, MarginY;
        // 镜头最远时的半高(地图格)
        public float Zoom;

        public int Width => MapWidth + MarginX * 2;
        public int Height => MapHeight + MarginY * 2;
    }

    // least 镜头上限至少这么远(地图格)：小地图也要能拉进原版的小地图模式
    public static Plan Arrange(int mapWidth, int mapHeight, float aspect, float least = 0f)
    {
        aspect = Mathf.Clamp(aspect, 0.4f, 4f);
        var plan = new Plan { Unit = Mathf.Max(mapWidth / (float)RefWidth, mapHeight / (float)RefHeight) };
        plan.MapWidth = Mathf.Max(1, Mathf.FloorToInt(mapWidth / plan.Unit + 0.001f));
        plan.MapHeight = Mathf.Max(1, Mathf.FloorToInt(mapHeight / plan.Unit + 0.001f));
        float wide = plan.MapWidth * 0.5f + (aspect < 1f ? HalfWidthTall : HalfWidth);
        float half = Mathf.Max(HalfHeight, Mathf.Max(wide / aspect, least / plan.Unit));
        plan.Zoom = half * plan.Unit;
        plan.MarginX = Mathf.CeilToInt(half * aspect) + 8;
        plan.MarginY = Mathf.CeilToInt(half) + 8;
        return plan;
    }

    // load 按名取图块(desk、frame、prop_<名>)，缺了答 null；桌面或裱边缺了整个不画
    public static Color32[] Compose(Plan plan, string era, Func<string, Picture> load)
    {
        Picture desk = load("desk"), frame = load("frame");
        if (desk == null || frame == null || !Layouts.TryGetValue(era, out Prop[] props)) return null;
        int width = plan.Width, height = plan.Height;
        var pixels = new Color32[width * height];
        float midX = width * 0.5f, midY = height * 0.5f;
        var lights = new List<(float x, float y, Color32 color)>();
        foreach (Prop prop in props)
            if (prop.Light.HasValue)
                lights.Add((PropX(plan, prop), midY + prop.Y, prop.Light.Value));

        int left = plan.MarginX, bottom = plan.MarginY, right = left + plan.MapWidth, top = bottom + plan.MapHeight;
        for (int y = 0; y < height; y++)
        {
            int deskRow = Mod(y - bottom, desk.Height) * desk.Width;
            float v = (y - midY) / 466f * 0.62f;
            for (int x = 0; x < width; x++)
            {
                // 地图底下不画
                if (x >= left && x < right && y >= bottom && y < top) continue;
                Color32 c = desk.Pixels[deskRow + Mod(x - left, desk.Width)];
                // 离正中越远越暗，分 14 档，像素感不散
                float u = (x - midX) / 1000f;
                float shade = Mathf.Clamp(1f - (u * u + v * v) * 4f, 0.45f, 1f);
                shade = Mathf.Round(shade * 14f) / 14f;
                // 裱边投在桌上的影子，往右下偏
                float sx = Mathf.Max(left - 40f - x, x - (right + 46f)), sy = Mathf.Max(bottom - 32f - y, y - (top + 20f));
                float away = Mathf.Max(sx, sy);
                if (away < 12f) shade *= 1f - 0.6f * Mathf.Round(Mathf.Clamp01((12f - away) / 12f) * 6f) / 6f;
                float r = c.r * shade, g = c.g * shade, b = c.b * shade;
                foreach ((float lx, float ly, Color32 color) in lights)
                {
                    float dx = x - lx, dy = y - ly, square = dx * dx + dy * dy;
                    if (square >= 170f * 170f) continue;
                    float near = Mathf.Round(Mathf.Pow(1f - Mathf.Sqrt(square) / 170f, 1.6f) * 12f) / 12f;
                    r = r * (1f + near * 0.77f) + color.r * near * 0.12f;
                    g = g * (1f + near * 0.77f) + color.g * near * 0.12f;
                    b = b * (1f + near * 0.77f) + color.b * near * 0.12f;
                }
                pixels[y * width + x] = new Color32(Byte(r), Byte(g), Byte(b), 255);
            }
        }

        // 裱边：角照搬，边上一格接一格
        for (int y = bottom - CornerY; y < top + CornerY; y++)
        {
            if (y < 0 || y >= height) continue;
            int fy = Slice(y - bottom, plan.MapHeight, CornerY);
            for (int x = left - CornerX; x < right + CornerX; x++)
            {
                if (x < 0 || x >= width || x >= left && x < right && y >= bottom && y < top) continue;
                Color32 c = frame.Pixels[fy * frame.Width + Slice(x - left, plan.MapWidth, CornerX)];
                if (c.a > 127) pixels[y * width + x] = c;
            }
        }

        foreach (Prop prop in props)
        {
            Picture picture = load("prop_" + prop.Name);
            if (picture == null) continue;
            int px = Mathf.RoundToInt(PropX(plan, prop) - picture.Width * 0.5f), py = Mathf.RoundToInt(midY + prop.Y - picture.Height * 0.5f);
            Stamp(pixels, width, height, picture, px + 4, py - 4, true);
            Stamp(pixels, width, height, picture, px, py, false);
        }
        return pixels;
    }

    private static float PropX(Plan plan, Prop prop) =>
        (prop.Side < 0 ? plan.MarginX - Column : plan.MarginX + plan.MapWidth + Column) + prop.X;

    // 九宫格：离地图左(下)边 at 的这一格取图块的第几列(行)
    private static int Slice(int at, int length, int corner) =>
        at < 0 ? corner + at : at >= length ? corner + Edge + at - length : corner + at % Edge;

    private static void Stamp(Color32[] pixels, int width, int height, Picture picture, int left, int bottom, bool shadow)
    {
        for (int y = 0; y < picture.Height; y++)
        {
            int ty = bottom + y;
            if (ty < 0 || ty >= height) continue;
            for (int x = 0; x < picture.Width; x++)
            {
                int tx = left + x;
                Color32 c = picture.Pixels[y * picture.Width + x];
                if (tx < 0 || tx >= width || c.a == 0) continue;
                int at = ty * width + tx;
                Color32 under = pixels[at];
                if (shadow) pixels[at] = new Color32((byte)(under.r * 5 / 8), (byte)(under.g * 5 / 8), (byte)(under.b * 5 / 8), under.a);
                else if (c.a == 255) pixels[at] = c;
                else
                {
                    int keep = 255 - c.a;
                    pixels[at] = new Color32((byte)((c.r * c.a + under.r * keep) / 255), (byte)((c.g * c.a + under.g * keep) / 255),
                        (byte)((c.b * c.a + under.b * keep) / 255), 255);
                }
            }
        }
    }

    private static byte Byte(float value) => (byte)Mathf.Clamp(value, 0f, 255f);

    private static int Mod(int value, int size) => (value % size + size) % size;
}
