using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 一面旗铺到地图上用的两样东西(国旗图层，见 SmoothBorders.Flags；用户 2026-12-01 看了整面旗放大铺满的样子："这样子太乱了"
// "能不能把核心元素居中缩小，然后底色扩展")：
//   · 底色：旗面上用得最多的颜色，领土整片涂它；
//   · 主纹：对着主纹取的那一方块(同圆徽取块的规矩，见 FlagBadge)裁成圆，缩成 size×size。块里是纹样的、或颜色同底色差得多的
//     (圆盘、印框的底)留着，同底色差不多的(暗花菱格)当透明——摆到领土中间时四周就是底色，看不出方块的边。
// 颜色照成图套旧铜调(底稿 Graded)。纯 C#。
public static class FlagMapMark
{
    public sealed class Result
    {
        public int Ground;      // 0xRRGGBB
        public int Size;
        public int[] Argb;      // 自上而下；0 = 透明(露出底色)
    }

    private const int AW = FlagCanvas.AW, AH = FlagCanvas.AH, R = FlagCanvas.R;

    public static Result Make(FlagCanvas f, int size = 160)
    {
        // 底色：整面用得最多的颜色
        Dictionary<int, int> tally = new();
        int ground = f.Rgb[0], most = 0;
        for (int i = 0; i < f.Rgb.Length; i++)
        {
            int c = f.Rgb[i];
            tally.TryGetValue(c, out int n);
            tally[c] = ++n;
            if (n <= most) continue;
            most = n;
            ground = c;
        }
        int gr = (ground >> 16) & 0xFF, gg = (ground >> 8) & 0xFF, gb = ground & 0xFF;
        // 取哪一块：对着主纹，一边至少 20 格、至多 40 格(旗高)，不出旗面
        double side = 36, cx = AW / 2.0, cy = AH / 2.0;
        if (!double.IsNaN(f.FocusX))
        {
            side = Math.Max(20, Math.Min(40, f.FocusSpan * 1.15));
            cx = f.FocusX;
            cy = f.FocusY;
        }
        double x0 = Math.Max(0, Math.Min(AW - side, cx - side / 2)), y0 = Math.Max(0, Math.Min(AH - side, cy - side / 2));
        double step = side * R / size, half = size / 2.0;
        int[] argb = new int[size * size];
        for (int j = 0; j < size; j++)
            for (int i = 0; i < size; i++)
            {
                double dx = i + 0.5 - half, dy = j + 0.5 - half;
                if (dx * dx + dy * dy > half * half) continue;
                int sx0 = (int)(x0 * R + i * step), sx1 = Math.Max(sx0 + 1, (int)(x0 * R + (i + 1) * step));
                int sy0 = (int)(y0 * R + j * step), sy1 = Math.Max(sy0 + 1, (int)(y0 * R + (j + 1) * step));
                double sr = 0, sg = 0, sb = 0;
                int count = 0, marks = 0;
                for (int y = sy0; y < sy1 && y < FlagCanvas.H; y++)
                    for (int x = sx0; x < sx1 && x < FlagCanvas.W; x++)
                    {
                        int c = f.Rgb[y * FlagCanvas.W + x];
                        sr += (c >> 16) & 0xFF;
                        sg += (c >> 8) & 0xFF;
                        sb += c & 0xFF;
                        if (f.Emblem[y * FlagCanvas.W + x]) marks++;
                        count++;
                    }
                if (count == 0) continue;
                sr /= count;
                sg /= count;
                sb /= count;
                bool emblem = marks * 2 > count;
                if (!emblem && Near(sr, gr) && Near(sg, gg) && Near(sb, gb)) continue;
                if (f.Graded) FlagFinish.Grade(ref sr, ref sg, ref sb);
                argb[j * size + i] = unchecked((int)0xFF000000) | Channel(sr) << 16 | Channel(sg) << 8 | Channel(sb);
            }
        double r8 = gr, g8 = gg, b8 = gb;
        if (f.Graded) FlagFinish.Grade(ref r8, ref g8, ref b8);
        return new Result { Ground = Channel(r8) << 16 | Channel(g8) << 8 | Channel(b8), Size = size, Argb = argb };
    }

    // 同底色差不多(暗花压暗的那一档也算)
    private static bool Near(double value, int ground) => Math.Abs(value - ground) <= ground * 0.24 + 6;

    private static int Channel(double v) => v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5);
}
