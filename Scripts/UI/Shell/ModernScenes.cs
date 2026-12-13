using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace EmpireCraft.Scripts.UI.Shell;

// 近代的场景底图(国情页、近代外交)：画在 SceneCanvas 上，坐标是半尺寸的格子。画法同参考稿；随数据变的几样由页面传进来
public static partial class ModernScenes
{
    private static Color32 C(int red, int green, int blue) => SceneCanvas.Rgb(red, green, blue);

    // 下半截切平的穹顶(机库、反应堆)
    private static void Dome(SceneCanvas canvas, int x0, int x1, int top, int bottom, Color32 color)
    {
        float middle = (x0 + x1) / 2f, half = (x1 - x0) / 2f, tall = Mathf.Max(1f, bottom - top);
        for (int y = top; y <= bottom; y++)
        {
            float reach = half * Mathf.Sqrt(Mathf.Clamp01(1f - (bottom - y) * (bottom - y) / (tall * tall)));
            canvas.Across(Mathf.RoundToInt(middle - reach), Mathf.RoundToInt(middle + reach), y, color);
        }
    }

    private static void Jet(SceneCanvas canvas, int x, int y, Color32 color)
    {
        canvas.Shape(color, new Vector2(x, y), new Vector2(x + 14, y - 4), new Vector2(x + 16, y - 2), new Vector2(x + 3, y + 3));
        canvas.Shape(SceneCanvas.Shade(color, 0.7f), new Vector2(x + 5, y), new Vector2(x + 13, y + 7), new Vector2(x + 9, y - 1));
        canvas.Shape(SceneCanvas.Shade(color, 0.8f), new Vector2(x + 1, y), new Vector2(x - 2, y - 5), new Vector2(x + 4, y - 1));
    }

    private static void Tower(SceneCanvas canvas, Random random, int x, int foot, int width, int height, Color32 wall, Color32 roof, double dark = 0.5)
    {
        canvas.Box(x, foot - height, x + width, foot, wall);
        canvas.Box(x + width - 4, foot - height, x + width, foot, SceneCanvas.Shade(wall, 0.72f));
        canvas.Box(x - 1, foot - height - 3, x + width + 1, foot - height, roof);
        canvas.Box(x, foot, x + width, foot + 1, C(26, 26, 22));
        for (int y = foot - height + 4; y < foot - 4; y += 6)
            for (int at = x + 3; at < x + width - 5; at += 5)
                canvas.Box(at, y, at + 2, y + 2, random.NextDouble() > dark ? C(226, 186, 92) : SceneCanvas.Shade(wall, 0.5f));
    }

    // 一座近代城市：工厂、交易所、楼房、机场、广场、反应堆与发射架。哪里热闹看数据
    public sealed class CityView
    {
        // 罢工时烟囱熄火；广场上聚了几成人；城市化几成；天上几架飞机；有没有反应堆、发射架上有没有火箭
        public bool Strike, Reactor, Rocket, Slump;
        public float Crowd, Urban;
        public int Jets;
    }

    public static SceneCanvas City(float width, float height, CityView view)
    {
        var canvas = new SceneCanvas(width, height, C(58, 62, 50));
        var random = new Random(4);
        int w = canvas.W, h = canvas.H;
        canvas.Fade(0, 0, w, 95, C(44, 58, 78), C(150, 122, 92));
        foreach ((int x, int y, int wide) in new[] { (30, 22, 46), (120, 12, 60), (236, 28, 52), (180, 40, 34) })
        {
            canvas.Box(x, y, x + wide, y + 3, C(92, 92, 96));
            canvas.Box(x + 8, y - 2, x + wide - 12, y, C(106, 102, 100));
        }
        for (int x = 0; x < w; x++)
            canvas.Down(x, Mathf.RoundToInt(70f + 10f * Mathf.Sin(x / 23f) + 3f * Mathf.Sin(x / 6f)), 100, C(66, 70, 66));
        canvas.Box(0, 84, w, h, C(58, 62, 50));
        for (int i = 0; i < 900; i++)
            canvas.Dot(random.Next(w), random.Next(86, h), new[] { C(64, 68, 54), C(52, 56, 45), C(70, 72, 56) }[random.Next(3)]);
        foreach (int y in new[] { 172, 262 })
        {
            canvas.Box(0, y, w, y + 13, C(40, 40, 38));
            for (int x = 3; x < w; x += 13) canvas.Box(x, y + 6, x + 5, y + 7, C(150, 140, 96));
        }
        foreach (int x in new[] { 104, 212 })
        {
            canvas.Box(x, 92, x + 11, h, C(40, 40, 38));
            for (int y = 96; y < h; y += 13) canvas.Box(x + 5, y, x + 6, y + 5, C(150, 140, 96));
        }
        Works(canvas, view);
        Exchange(canvas, view);
        Blocks(canvas, random, view);
        Airfield(canvas, view);
        Square(canvas, random, view);
        Launch(canvas, view);
        Railway(canvas, w, h);
        return canvas;
    }

    private static void Works(SceneCanvas canvas, CityView view)
    {
        foreach ((int x, int tall) in new[] { (12, 66), (28, 74), (44, 60) })
        {
            canvas.Box(x, 166 - tall, x + 6, 160, C(120, 74, 56));
            canvas.Box(x + 4, 166 - tall, x + 6, 160, C(86, 52, 40));
            canvas.Box(x, 168 - tall, x + 6, 170 - tall, C(176, 160, 140));
            if (x == 28 || view.Strike) continue;
            for (int i = 0; i < (view.Slump ? 3 : 6); i++)
                canvas.Oval(x + 4 + i * 6, 162 - tall - i * 5, 3 + i, 3 + i, C(96 + i * 4, 94 + i * 4, 92 + i * 3));
        }
        for (int i = 0; i < 4; i++)
        {
            int x = 8 + i * 22;
            canvas.Shape(C(82, 90, 92), new Vector2(x, 146), new Vector2(x, 132), new Vector2(x + 22, 146));
            canvas.Shape(C(126, 150, 152), new Vector2(x + 2, 145), new Vector2(x + 2, 136), new Vector2(x + 14, 145));
        }
        canvas.Box(8, 146, 96, 168, C(126, 82, 60));
        canvas.Box(8, 146, 96, 148, C(150, 102, 74));
        canvas.Box(44, 154, 60, 168, C(44, 36, 30));
        foreach (int x in new[] { 13, 23, 33, 66, 76, 86 }) canvas.Box(x, 152, x + 5, 158, view.Strike ? C(60, 50, 42) : C(210, 160, 80));
        if (!view.Strike) return;
        // 罢工：厂门口举着旗
        foreach (int x in new[] { 30, 48, 66 })
        {
            canvas.Down(x, 156, 170, C(90, 70, 50));
            canvas.Box(x + 1, 156, x + 11, 161, C(178, 44, 34));
            canvas.Walker(x, 171, x);
        }
    }

    private static void Exchange(SceneCanvas canvas, CityView view)
    {
        canvas.Shape(C(176, 166, 140), new Vector2(118, 130), new Vector2(162, 110), new Vector2(206, 130));
        canvas.Shape(C(140, 130, 106), new Vector2(126, 129), new Vector2(162, 113), new Vector2(198, 129));
        canvas.Box(118, 130, 206, 134, C(196, 186, 158));
        canvas.Box(120, 134, 204, 166, C(92, 84, 68));
        for (int x = 122; x < 204; x += 13)
        {
            canvas.Box(x, 134, x + 5, 164, C(206, 198, 172));
            canvas.Box(x + 4, 134, x + 5, 164, C(150, 142, 118));
        }
        canvas.Box(114, 164, 210, 166, C(178, 170, 146));
        canvas.Box(112, 167, 211, 169, C(150, 142, 120));
        canvas.Box(154, 140, 168, 163, C(34, 28, 22));
        canvas.Box(140, 92, 186, 109, C(16, 20, 16));
        canvas.Frame(140, 92, 186, 109, C(110, 92, 52));
        int[] curve = view.Slump ? new[] { 95, 96, 95, 99, 98, 103, 102, 106 } : new[] { 104, 101, 103, 98, 100, 96, 97, 95 };
        for (int i = 0; i < 7; i++) canvas.Line(141 + i * 6, curve[i], 147 + i * 6, curve[i + 1], view.Slump ? C(214, 92, 70) : C(120, 200, 110));
    }

    private static void Blocks(SceneCanvas canvas, Random random, CityView view)
    {
        // 城市化越高楼越高、塔吊收场
        float grow = Mathf.Lerp(0.45f, 1.1f, Mathf.Clamp01(view.Urban / 0.6f));
        int T(int tall) => Mathf.Max(14, Mathf.RoundToInt(tall * grow));
        Tower(canvas, random, 228, 166, 22, T(58), C(136, 126, 108), C(84, 78, 68));
        Tower(canvas, random, 254, 166, 26, T(70), C(118, 124, 126), C(74, 80, 82));
        Tower(canvas, random, 284, 166, 20, T(48), C(150, 108, 82), C(92, 60, 44));
        Tower(canvas, random, 307, 166, 17, T(62), C(124, 118, 104), C(78, 72, 62));
        if (view.Urban >= 0.65f) return;
        int hook = 166 - T(48);
        canvas.Line(294, hook, 294, hook - 30, C(190, 150, 60));
        canvas.Line(280, hook - 26, 312, hook - 26, C(190, 150, 60));
        canvas.Line(284, hook - 26, 284, hook - 16, C(120, 110, 90));
    }

    private static void Airfield(SceneCanvas canvas, CityView view)
    {
        canvas.Shape(C(92, 92, 86), new Vector2(4, 254), new Vector2(80, 190), new Vector2(100, 190), new Vector2(40, 254));
        for (int i = 0; i < 6; i++) canvas.Line(20 + i * 12, 252 - i * 11, 25 + i * 12, 247 - i * 11, C(220, 214, 190), 2);
        Dome(canvas, 54, 98, 222, 246, C(104, 112, 104));
        canvas.Box(54, 246, 98, 254, C(84, 92, 86));
        canvas.Box(64, 236, 88, 254, C(34, 36, 34));
        canvas.Box(10, 200, 18, 226, C(150, 142, 120));
        canvas.Box(6, 192, 22, 201, C(120, 160, 170));
        canvas.Box(6, 190, 22, 192, C(90, 70, 50));
        (int x, int y)[] spots = { (40, 222), (64, 206), (216, 46), (236, 38), (238, 54) };
        for (int i = 0; i < Mathf.Min(view.Jets, spots.Length); i++) Jet(canvas, spots[i].x, spots[i].y, i < 2 ? C(172, 180, 178) : C(190, 196, 194));
    }

    private static void Square(SceneCanvas canvas, Random random, CityView view)
    {
        canvas.Box(118, 188, 208, 258, C(104, 98, 84));
        for (int y = 188; y < 258; y += 7) canvas.Across(118, 208, y, C(92, 86, 74));
        for (int x = 118; x < 208; x += 9) canvas.Down(x, 188, 258, C(92, 86, 74));
        canvas.Box(158, 190, 168, 216, C(170, 160, 136));
        canvas.Box(154, 216, 172, 222, C(140, 130, 110));
        canvas.Shape(C(190, 180, 156), new Vector2(158, 190), new Vector2(163, 183), new Vector2(168, 190));
        Color32[] coats = { C(70, 84, 104), C(110, 90, 66), C(86, 86, 82), C(126, 60, 48), C(150, 140, 116) };
        int people = Mathf.RoundToInt(Mathf.Lerp(6f, 110f, view.Crowd));
        for (int i = 0; i < people; i++)
        {
            int x = 122 + random.Next(82), y = 224 + random.Next(30);
            if (random.NextDouble() < 0.2) (x, y) = (124 + random.Next(26), 206 + random.Next(18));
            canvas.Box(x, y, x + 2, y + 4, coats[random.Next(coats.Length)]);
            canvas.Box(x, y - 2, x + 2, y - 1, C(214, 172, 132));
        }
        (int x, int y)[] banners = { (146, 228), (180, 222), (128, 214), (194, 232) };
        for (int i = 0; i < Mathf.RoundToInt(view.Crowd * 4.4f) && i < banners.Length; i++)
        {
            (int x, int y) = banners[i];
            canvas.Line(x, y, x, y + 14, C(90, 70, 50));
            canvas.Box(x + 1, y, x + 13, y + 7, C(178, 44, 34));
            canvas.Box(x + 3, y + 3, x + 10, y + 4, C(232, 196, 110));
        }
    }

    private static void Launch(SceneCanvas canvas, CityView view)
    {
        if (view.Reactor)
        {
            canvas.Shape(C(170, 166, 154), new Vector2(228, 254), new Vector2(234, 226), new Vector2(232, 210), new Vector2(252, 210), new Vector2(250, 226), new Vector2(256, 254));
            canvas.Shape(C(126, 122, 112), new Vector2(246, 210), new Vector2(252, 210), new Vector2(250, 226), new Vector2(256, 254), new Vector2(248, 254), new Vector2(244, 226));
            for (int i = 0; i < 3; i++) canvas.Oval(243 + i * 6, 205 - i * 5, 7 + i, 5 + i / 2f, C(190, 190, 186));
            Dome(canvas, 258, 284, 226, 246, C(186, 182, 170));
            canvas.Box(258, 246, 284, 254, C(140, 136, 126));
        }
        else
        {
            // 还没有反应堆：一座火电厂
            canvas.Box(230, 232, 280, 254, C(112, 92, 76));
            canvas.Box(230, 232, 280, 234, C(140, 116, 94));
            canvas.Box(238, 206, 244, 232, C(130, 84, 62));
            canvas.Box(256, 212, 262, 232, C(130, 84, 62));
            for (int x = 234; x < 278; x += 8) canvas.Box(x, 240, x + 3, 246, C(210, 160, 80));
        }
        canvas.Box(316, 192, 319, 254, C(160, 66, 48));
        for (int y = 194; y < 252; y += 8) canvas.Line(312, y, 322, y + 5, C(120, 50, 38));
        canvas.Box(288, 250, 322, 255, C(84, 82, 76));
        if (view.Rocket) Rocket(canvas, 301, 190);
    }

    private static void Rocket(SceneCanvas canvas, int x, int y)
    {
        canvas.Shape(C(220, 216, 204), new Vector2(x, y), new Vector2(x + 5, y + 14), new Vector2(x + 5, y + 56), new Vector2(x - 5, y + 56), new Vector2(x - 5, y + 14));
        canvas.Box(x + 2, y + 14, x + 5, y + 56, C(168, 164, 154));
        canvas.Shape(C(178, 50, 38), new Vector2(x, y), new Vector2(x + 5, y + 14), new Vector2(x - 5, y + 14));
        canvas.Box(x - 5, y + 32, x + 5, y + 35, C(40, 40, 40));
        canvas.Shape(C(178, 50, 38), new Vector2(x - 5, y + 46), new Vector2(x - 11, y + 60), new Vector2(x - 5, y + 58));
        canvas.Shape(C(128, 34, 26), new Vector2(x + 5, y + 46), new Vector2(x + 11, y + 60), new Vector2(x + 5, y + 58));
    }

    private static void Railway(SceneCanvas canvas, int w, int h)
    {
        canvas.Box(0, 290, w, 304, C(84, 78, 66));
        for (int x = 0; x < w; x += 8) canvas.Box(x, 292, x + 3, 302, C(58, 44, 32));
        canvas.Across(0, w, 294, C(150, 150, 146));
        canvas.Across(0, w, 300, C(150, 150, 146));
        for (int i = 0; i < 5; i++)
        {
            int x = 120 + i * 34;
            canvas.Box(x, 280, x + 31, 297, i > 0 ? C(54, 84, 66) : C(44, 46, 48));
            canvas.Box(x, 280, x + 31, 282, C(90, 120, 96));
            for (int at = 0; at < 4; at++) canvas.Box(x + 3 + at * 7, 285, x + 7 + at * 7, 290, C(226, 186, 92));
            canvas.Oval(x + 6, 297, 3, 3, C(26, 26, 26));
            canvas.Oval(x + 25, 297, 3, 3, C(26, 26, 26));
        }
        for (int x = 4; x < w; x += 22)
        {
            canvas.Box(x + 4, 322, x + 6, 336, C(60, 44, 30));
            canvas.Oval(x + 5, 317, 6, 9, C(52, 78, 46));
            canvas.Oval(x + 4, 313, 4, 4, C(70, 98, 58));
        }
    }

    // 天下：上半是夜空与三道航天的线，下半是隔墙相对的两边(没有冷战就是一整片地)
    public const int MoonLine = 40, CrewLine = 78, SatelliteLine = 116, Ground = 172, WallTop = 166, WallBottom = 294;

    public static SceneCanvas World(float width, float height, bool divided)
    {
        var canvas = new SceneCanvas(width, height, C(54, 58, 48));
        var random = new Random(9);
        int w = canvas.W, h = canvas.H, middle = w / 2;
        canvas.Fade(0, 0, w, 175, C(10, 12, 24), C(56, 64, 84));
        for (int i = 0; i < 120; i++)
            canvas.Dot(random.Next(w), (int)(Math.Pow(random.NextDouble(), 1.5) * 140), new[] { C(200, 200, 190), C(120, 124, 140), C(160, 160, 170) }[random.Next(3)]);
        canvas.Oval(292, 26, 20, 20, C(196, 192, 176));
        canvas.Oval(289, 26, 17, 20, C(214, 210, 194));
        foreach ((int x, int y, float radius) in new[] { (285, 17, 3.5f), (300, 28, 4.5f), (286, 34, 2.5f), (302, 14, 2f) }) canvas.Oval(x, y, radius, radius, C(170, 166, 150));
        foreach (int y in new[] { MoonLine, CrewLine, SatelliteLine })
            for (int x = 40; x < 262; x += 9) canvas.Across(x, x + 4, y, C(92, 100, 124));
        for (int x = 0; x < w; x++)
            canvas.Down(x, Mathf.RoundToInt(172f - 6f * Mathf.Sin(x / 31f) - 4f * Mathf.Sin(x / 11f)), 184, C(38, 44, 44));
        Color32 left = C(40, 52, 66), right = divided ? C(74, 42, 38) : left;
        for (int x = 0; x < w; x += 9)
        {
            if (divided && Mathf.Abs(x - middle) < 14) continue;
            int tall = 6 + random.Next(18);
            canvas.Box(x, 182 - tall, x + 7, 184, x < middle || !divided ? C(30, 36, 42) : C(46, 34, 34));
            for (int i = 0; i < 3; i++) canvas.Dot(x + 2 + random.Next(4), 184 - tall + random.Next(Mathf.Max(1, tall - 3)), C(220, 180, 90));
        }
        canvas.Box(0, 184, middle, 290, left);
        canvas.Box(middle, 184, w, 290, right);
        for (int y = 188; y < 290; y += 8)
        {
            canvas.Across(0, middle - 1, y, SceneCanvas.Shade(left, 0.9f));
            canvas.Across(middle, w, y, SceneCanvas.Shade(right, 0.9f));
        }
        canvas.Box(0, 291, w, h, C(54, 58, 48));
        for (int y = 296; y < h; y += 7) canvas.Across(0, w, y, C(48, 52, 43));
        if (divided) Wall(canvas, middle);
        return canvas;
    }

    private static void Wall(SceneCanvas canvas, int middle)
    {
        canvas.Box(middle - 8, WallTop, middle + 8, WallBottom, C(128, 124, 114));
        canvas.Box(middle + 3, WallTop, middle + 8, WallBottom, C(94, 90, 82));
        for (int y = 172; y < WallBottom; y += 9) canvas.Across(middle - 8, middle + 8, y, C(84, 80, 72));
        for (int i = 0; i < 6; i++) canvas.Line(middle - 8 + i * 3, 166, middle - 5 + i * 3, 161, C(150, 150, 146));
        canvas.Across(middle - 9, middle + 9, 163, C(150, 150, 146));
    }
}
