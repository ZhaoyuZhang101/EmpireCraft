using System;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 列表行里的小圆徽(纯 C#)：圆徽在 120 格画布正中占 92 格，十来格高显示时最近邻会掉格成锯齿，
// 先裁出圆徽、2×2 并一格成一半大(按不透明度加权，透明边不把颜色拉黑)。行序同输入，自上而下
public static class FlagIcon
{
    public static byte[] HalfBadge(byte[] rgba, int width, int height, out int size)
    {
        size = 0;
        if (rgba == null || width <= 0 || height <= 0 || rgba.Length < width * height * 4) return null;
        int x0 = (int)Math.Round(width * 14.0 / 120.0), y0 = (int)Math.Round(height * 14.0 / 120.0);
        int half = Math.Min((int)Math.Round(width * 92.0 / 120.0), (int)Math.Round(height * 92.0 / 120.0)) / 2;
        if (half <= 0 || x0 + half * 2 > width || y0 + half * 2 > height) return null;
        byte[] output = new byte[half * half * 4];
        for (int y = 0; y < half; y++)
            for (int x = 0; x < half; x++)
            {
                int r = 0, g = 0, b = 0, a = 0;
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int o = ((y0 + y * 2 + dy) * width + x0 + x * 2 + dx) * 4;
                        int alpha = rgba[o + 3];
                        r += rgba[o] * alpha;
                        g += rgba[o + 1] * alpha;
                        b += rgba[o + 2] * alpha;
                        a += alpha;
                    }
                int t = (y * half + x) * 4;
                if (a == 0) continue;
                output[t] = (byte)(r / a);
                output[t + 1] = (byte)(g / a);
                output[t + 2] = (byte)(b / a);
                output[t + 3] = (byte)(a / 4);
            }
        size = half;
        return output;
    }
}
