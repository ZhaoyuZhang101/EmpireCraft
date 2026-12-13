using UnityEngine;
using Random = System.Random;

namespace EmpireCraft.Scripts.UI.Shell;

// 近代外交的几张底图(用户 2026-12-13 认可的参考稿)：外交部的旗架、谈判厅、危机的两面台阶、公会会场、情报室。坐标是半尺寸的格子
public static partial class ModernScenes
{
    private static Vector2 V(float x, float y) => new(x, y);

    // 一名代表：深色西装、白衬衫、红领带
    private static void Envoy(SceneCanvas canvas, int x, int y, Color32 coat)
    {
        Color32 hair = C(44, 34, 28), skin = C(214, 172, 132);
        canvas.Box(x, y + 8, x + 11, y + 22, coat);
        canvas.Box(x + 8, y + 8, x + 11, y + 22, SceneCanvas.Shade(coat, 0.75f));
        canvas.Box(x + 2, y, x + 9, y + 8, skin);
        canvas.Box(x + 2, y - 1, x + 9, y + 2, hair);
        canvas.Box(x + 3, y + 4, x + 4, y + 5, C(30, 26, 24));
        canvas.Box(x + 7, y + 4, x + 8, y + 5, C(30, 26, 24));
        canvas.Box(x + 5, y + 9, x + 6, y + 10, C(222, 216, 200));
        canvas.Box(x + 5, y + 11, x + 6, y + 15, C(140, 40, 34));
    }

    private static readonly Color32 CoatLeft = new(58, 66, 84, 255), CoatRight = new(88, 70, 58, 255);

    private static void Panelling(SceneCanvas canvas, int top, int bottom)
    {
        int w = canvas.W;
        canvas.Box(0, 0, w, top, C(64, 48, 36));
        canvas.Box(0, top, w, bottom, C(52, 38, 28));
        for (int x = 0; x < w; x += 26)
        {
            canvas.Down(x, 0, bottom, C(54, 40, 30));
            canvas.Frame(x + 4, top + 6, x + 21, bottom - 8, C(70, 52, 38));
        }
        canvas.Box(0, top - 2, w, top + 1, C(92, 70, 48));
        canvas.Box(0, bottom - 2, w, bottom + 2, C(80, 60, 42));
    }

    // 谈判厅：三扇挂着红帘的窗、护墙板、地毯上一张绿呢长桌，两边各坐三人
    public static SceneCanvas Parley(float width, float height)
    {
        var canvas = new SceneCanvas(width, height, C(78, 56, 40));
        int w = canvas.W, h = canvas.H, middle = w / 2;
        Panelling(canvas, 118, 168);
        for (int i = -1; i <= 1; i++)
        {
            int x = middle + i * 100 - 29;
            canvas.Box(x, 14, x + 58, 104, C(96, 72, 48));
            canvas.Fade(x + 4, 18, x + 54, 100, C(78, 108, 138), C(176, 170, 150));
            int[] houses = { 20, 32, 14, 26, 18 };
            for (int k = 0; k < houses.Length; k++)
            {
                canvas.Box(x + 5 + k * 10, 100 - houses[k], x + 13 + k * 10, 100, C(92, 104, 110));
                canvas.Dot(x + 8 + k * 10, 104 - houses[k], C(230, 200, 120));
            }
            canvas.Box(x + 28, 18, x + 30, 100, C(96, 72, 48));
            canvas.Box(x + 4, 56, x + 54, 58, C(96, 72, 48));
            canvas.Shape(C(112, 34, 30), V(x - 6, 10), V(x + 10, 10), V(x + 2, 104), V(x - 6, 106));
            canvas.Shape(C(92, 28, 26), V(x + 64, 10), V(x + 48, 10), V(x + 56, 104), V(x + 64, 106));
            canvas.Box(x - 8, 8, x + 66, 12, C(150, 116, 62));
        }
        canvas.Box(0, 170, w, h, C(78, 56, 40));
        for (int y = 170; y < h; y += 10) canvas.Across(0, w, y, C(70, 50, 36));
        canvas.Shape(C(88, 30, 28), V(middle - 133, 186), V(middle + 133, 186), V(middle + 155, 332), V(middle - 155, 332));
        Color32 braid = C(160, 124, 66);
        canvas.Line(middle - 127, 190, middle + 127, 190, braid);
        canvas.Line(middle + 127, 190, middle + 147, 328, braid);
        canvas.Line(middle + 147, 328, middle - 147, 328, braid);
        canvas.Line(middle - 147, 328, middle - 127, 190, braid);
        for (int i = 0; i < 3; i++)
        {
            Envoy(canvas, middle - 93 + i * 28, 168, CoatLeft);
            Envoy(canvas, middle + 25 + i * 28, 168, CoatRight);
        }
        canvas.Shape(C(44, 78, 60), V(middle - 115, 196), V(middle + 115, 196), V(middle + 141, 290), V(middle - 141, 290));
        canvas.Shape(C(112, 78, 48), V(middle - 115, 196), V(middle + 115, 196), V(middle + 117, 200), V(middle - 117, 200));
        canvas.Box(middle - 141, 290, middle + 141, 302, C(104, 70, 44));
        canvas.Box(middle - 141, 300, middle + 141, 303, C(66, 44, 30));
        return canvas;
    }

    // 外交部的旗架：五层搁板，越往上邦交越深。ShelfTop 是第 row 层(0 在最上)的上沿，ShelfStep 是一层的高
    public const int ShelfTop = 12, ShelfStep = 65;

    public static SceneCanvas Registry(float width, float height)
    {
        var canvas = new SceneCanvas(width, height, C(52, 38, 28));
        int w = canvas.W;
        canvas.Planks(0, 0, w, canvas.H, C(62, 46, 34), 12, 58);
        for (int row = 0; row < 5; row++)
        {
            int top = ShelfTop + row * ShelfStep, foot = top + ShelfStep - 9;
            canvas.Box(9, top, w - 10, foot, C(34, 27, 21));
            canvas.Fade(9, top, w - 10, top + 10, C(20, 16, 13), C(34, 27, 21));
            canvas.Box(6, foot, w - 7, foot + 5, C(112, 80, 50));
            canvas.Across(6, w - 7, foot, C(156, 118, 72));
            canvas.Across(6, w - 7, foot + 6, C(22, 17, 13));
        }
        foreach (int x in new[] { 4, w - 9 })
        {
            canvas.Box(x, 4, x + 4, canvas.H - 4, C(96, 68, 44));
            canvas.Down(x, 4, canvas.H - 4, C(134, 100, 62));
        }
        return canvas;
    }

    // 危机：红夜里两面台阶往中间逼，顶上是战火。第 step 阶(0 抗议 ~ 4 开战)：StairX 是左边那阶的左沿(右边对称)，StairY 是台面
    public const int StairWide = 28;
    public static int StairX(int step) => 8 + step * StairWide;
    public static int StairY(int step) => 232 - step * 30;

    public static SceneCanvas Brink(float width, float height, int stage)
    {
        var canvas = new SceneCanvas(width, height, C(56, 46, 40));
        var random = new Random(3);
        int w = canvas.W, h = canvas.H;
        float middle = w / 2f;
        // 越逼近开战，天越红、火越大
        float heat = Mathf.Clamp01((stage + 1) / 4f);
        canvas.Fade(0, 0, w, 229, C(34, 22, 26), Color32.Lerp(C(104, 64, 52), C(166, 80, 46), heat));
        canvas.Glow(middle, 56, 50f + 30f * heat, C(220, 110, 50), 60);
        float size = 0.62f + 0.38f * heat;
        foreach ((float x, float y, float radius, Color32 color) in new[]
                 {
                     (0f, 52f, 34f, C(96, 44, 32)), (-23f, 62f, 24f, C(116, 52, 34)), (25f, 60f, 26f, C(112, 50, 34)), (0f, 40f, 24f, C(142, 66, 38)),
                     (-13f, 70f, 20f, C(170, 86, 44)), (13f, 72f, 20f, C(176, 90, 46)), (0f, 60f, 20f, C(214, 128, 58)), (0f, 68f, 12f, C(242, 192, 96))
                 })
            canvas.Oval(middle + x * size, 92f - (92f - y) * size, radius * size, radius * size, color);
        for (int i = 0; i < 60; i++) canvas.Dot((int)(middle + (random.NextDouble() + random.NextDouble() - 1d) * 120d), random.Next(110), C(240, 170, 80));
        for (int x = 0; x < w; x += 8)
        {
            int tall = 8 + random.Next(16) - (int)(Mathf.Abs(x - middle) / 30f);
            canvas.Box(x, 226 - tall, x + 6, 230, C(52, 34, 32));
            if (random.Next(2) == 0) canvas.Dot(x + 2, 228 - tall, C(236, 170, 80));
        }
        canvas.Box(0, 228, w, h, C(56, 46, 40));
        for (int step = 0; step < 5; step++)
            for (int side = 0; side < 2; side++)
            {
                int x0 = StairX(step), x1 = StairX(4) + StairWide + 3, y = StairY(step);
                if (side == 1) (x0, x1) = (w - 1 - x1, w - 1 - x0);
                Color32 stone = SceneCanvas.Shade(side == 0 ? C(116, 120, 124) : C(132, 104, 92), 0.8f + step * 0.06f);
                canvas.Box(x0, y, x1, 300, stone);
                canvas.Box(x0, y, x1, y + 3, SceneCanvas.Shade(stone, 1.3f));
                for (int line = y + 12; line < y + 30; line += 9) canvas.Across(x0, x1, line, SceneCanvas.Shade(stone, 0.82f));
            }
        // 两边逼到头，当中一道深渊
        canvas.Box(StairX(4) + StairWide + 4, 98, w - 5 - StairX(4) - StairWide, 300, C(30, 24, 22));
        canvas.Box(0, 298, w, h, C(46, 42, 36));
        for (int y = 303; y < h; y += 7) canvas.Across(0, w, y, C(40, 36, 31));
        return canvas;
    }

    // 台阶上站着的人：脚在第 step 阶的台面上，right 是右边那一方
    public static void StandOn(SceneCanvas canvas, int step, bool right)
    {
        int x = StairX(step) + StairWide / 2 - 6, y = StairY(step) - 23;
        Envoy(canvas, right ? canvas.W - 1 - x - 11 : x, y, right ? CoatRight : CoatLeft);
    }

    // 公会会场：金色背屏上一个地球徽，主席台，底下四排弧形席位。HallRow 是第 row 排在横向 spread(-1 ~ 1)处的桌面高
    public static float HallRow(int row, float spread) => 197f + row * 30f + Mathf.Abs(spread) * 10f;

    public static SceneCanvas Assembly(float width, float height)
    {
        var canvas = new SceneCanvas(width, height, C(62, 58, 50));
        int w = canvas.W, middle = w / 2;
        for (int x = 0; x < w; x += 10)
        {
            canvas.Box(x, 0, x + 9, 128, C(58, 50, 40));
            canvas.Box(x, 0, x + 7, 128, Mathf.Abs(x - middle) > 54 ? C(96, 74, 48) : C(70, 60, 46));
            canvas.Box(x + 6, 0, x + 7, 128, C(70, 54, 36));
        }
        canvas.Shape(C(170, 132, 66), V(middle - 59, 0), V(middle + 59, 0), V(middle + 43, 108), V(middle - 43, 108));
        canvas.Shape(C(190, 152, 82), V(middle - 53, 0), V(middle + 53, 0), V(middle + 38, 104), V(middle - 38, 104));
        Color32 line = C(206, 190, 140);
        canvas.Oval(middle, 42, 30, 30, C(58, 96, 122));
        canvas.Oval(middle, 42, 27, 27, line, true);
        canvas.Oval(middle, 42, 12, 27, line, true);
        canvas.Across(middle - 26, middle + 26, 42, line);
        canvas.Across(middle - 22, middle + 22, 28, line);
        canvas.Across(middle - 22, middle + 22, 56, line);
        canvas.Down(middle, 16, 68, line);
        canvas.Box(0, 128, w, canvas.H, C(62, 58, 50));
        Envoy(canvas, middle - 6, 74, C(52, 56, 66));
        canvas.Box(middle - 63, 98, middle + 63, 124, C(64, 84, 72));
        canvas.Box(middle - 63, 98, middle + 63, 102, C(96, 120, 100));
        canvas.Box(middle - 17, 90, middle + 17, 104, C(80, 104, 88));
        canvas.Box(middle - 17, 90, middle + 17, 92, C(120, 144, 120));
        for (int row = 0; row < 4; row++)
        {
            float edge = HallRow(row, 1f), centre = HallRow(row, 0f), reach = w / 2f - 6f + row * 2f;
            canvas.Shape(C(112, 80, 50), V(middle - reach, edge), V(middle, centre), V(middle + reach, edge), V(middle + reach, edge + 10), V(middle, centre + 10), V(middle - reach, edge + 10));
            canvas.Line(middle - reach, edge, middle, centre, C(156, 118, 72));
            canvas.Line(middle, centre, middle + reach, edge, C(156, 118, 72));
        }
        return canvas;
    }

    // 情报室：砖墙上一块软木板，钉着一张旧地图；桌上台灯与电台
    public static SceneCanvas Den(float width, float height)
    {
        var canvas = new SceneCanvas(width, height, C(40, 42, 44));
        var random = new Random(5);
        int w = canvas.W, h = canvas.H;
        canvas.Bricks(0, 0, w, 250, C(47, 48, 49), 24, 12);
        canvas.Box(14, 14, w - 15, 214, C(76, 54, 36));
        canvas.Box(18, 18, w - 19, 210, C(128, 98, 66));
        for (int i = 0; i < 1500; i++) canvas.Dot(random.Next(18, w - 19), random.Next(18, 210), random.Next(2) == 0 ? C(118, 90, 60) : C(138, 106, 72));
        canvas.Shape(C(170, 158, 124), V(40, 30), V(150, 24), V(200, 40), V(288, 32), V(298, 120), V(284, 196), V(170, 202), V(60, 192), V(30, 120));
        foreach (Vector2[] land in new[]
                 {
                     new[] { V(60, 60), V(96, 50), V(120, 64), V(110, 100), V(76, 104) }, new[] { V(130, 60), V(190, 52), V(236, 66), V(230, 116), V(170, 124), V(134, 100) },
                     new[] { V(90, 124), V(140, 120), V(160, 160), V(120, 180), V(84, 160) }, new[] { V(190, 134), V(250, 128), V(262, 170), V(212, 184) }
                 })
        {
            canvas.Shape(C(146, 138, 104), land);
            for (int i = 0; i < land.Length; i++) canvas.Line(land[i].x, land[i].y, land[(i + 1) % land.Length].x, land[(i + 1) % land.Length].y, C(104, 94, 68));
        }
        canvas.Box(0, 248, w, h, C(84, 58, 38));
        canvas.Box(0, 248, w, 252, C(116, 82, 54));
        for (int y = 262; y < h; y += 12) canvas.Across(0, w, y, C(76, 52, 34));
        // 台灯
        canvas.Glow(51, 250, 46, C(255, 220, 140), 50);
        canvas.Shape(C(44, 92, 66), V(40, 222), V(62, 222), V(70, 244), V(32, 244));
        canvas.Box(49, 244, 53, 262, C(150, 120, 64));
        canvas.Oval(51, 264, 13, 4, C(120, 94, 50));
        // 电台
        int radio = w - 100;
        canvas.Box(radio, 222, radio + 74, 266, C(58, 62, 54));
        canvas.Box(radio, 222, radio + 74, 225, C(90, 94, 80));
        canvas.Oval(radio + 18, 242, 10, 10, C(206, 190, 130));
        canvas.Line(radio + 18, 242, radio + 24, 235, C(120, 40, 30));
        for (int i = 0; i < 3; i++)
        {
            canvas.Oval(radio + 40 + i * 12, 236, 4, 4, C(150, 140, 110));
            canvas.Box(radio + 36, 246 + i * 5, radio + 70, 248 + i * 5, C(34, 36, 32));
        }
        return canvas;
    }
}
