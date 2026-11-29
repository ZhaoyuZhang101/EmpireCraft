using System;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 旗帜框里挂的圆徽(照 Tools/IconForge/badge_forge.py)：不是把成品旗切圆，是把同一面旗重画一遍(不画方边框)，
// 从旗面上对着主纹取一块排进圆面(主纹在角块、旗杆一侧的也排得进来)，同国旗一样限色、纹样一格浮雕；
// 圆面外一道深线、一圈环(旗有金边的用旧铜环，没有的用旗面底色压暗的环)，环上联珠，最外黑描边、右下投影。
// 像素格 46×46，放大两倍居中放进 120×120。
public static class FlagBadge
{
    private const int G = 46;
    private const double Cc = (G - 1) / 2.0, RFace = 16.6, RLine = 17.6, RRing = 21.2, ROut = 22.2;
    private const int AW = FlagCanvas.AW, AH = FlagCanvas.AH, R = FlagCanvas.R;
    private static readonly int[] Brass = { 0xEAD9A2, 0xC8A04A, 0x94723A, 0x5E4520 };
    private const int Line = 0x1E1610, Outline = 0x0E0C0C;

    public static FlagImage Compose(FlagCanvas f)
    {
        int d = (int)Math.Round(RFace * 2) + 1;
        // 取哪一块：对着主纹，一边至少 20 格、至多 40 格(旗高)，不出旗面
        double side = 36, cx = AW / 2.0, cy = AH / 2.0;
        if (!double.IsNaN(f.FocusX))
        {
            side = Math.Max(20, Math.Min(40, f.FocusSpan * 1.15));
            cx = f.FocusX;
            cy = f.FocusY;
        }
        double x0 = Math.Max(0, Math.Min(AW - side, cx - side / 2)), y0 = Math.Max(0, Math.Min(AH - side, cy - side / 2));
        int n = d * d;
        double[] r = new double[n], g = new double[n], b = new double[n];
        bool[] em = new bool[n];
        double step = side * R / d;
        for (int j = 0; j < d; j++)
            for (int i = 0; i < d; i++)
            {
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
                int k = j * d + i;
                count = Math.Max(1, count);
                r[k] = sr / count;
                g[k] = sg / count;
                b[k] = sb / count;
                em[k] = marks * 255 > 110 * count;
            }
        if (f.Graded)
            for (int k = 0; k < n; k++) FlagFinish.Grade(ref r[k], ref g[k], ref b[k]);
        int[] q = FlagFinish.Quantize(r, g, b, f.Graded ? 16 : 24);
        double[] rr = new double[n], gg = new double[n], bb = new double[n];
        for (int k = 0; k < n; k++)
        {
            rr[k] = (q[k] >> 16) & 0xFF;
            gg[k] = (q[k] >> 8) & 0xFF;
            bb[k] = q[k] & 0xFF;
        }
        for (int y = 0; y < d; y++)
            for (int x = 0; x < d; x++)
            {
                int k = y * d + x;
                bool up = y > 0 && em[k - d], left = x > 0 && em[k - 1], down = y < d - 1 && em[k + d], right = x < d - 1 && em[k + 1];
                if (em[k])
                {
                    bool light = !up || !left;
                    if (light) Mul(rr, gg, bb, k, 1.22, 18);
                    else if (!down || !right) Mul(rr, gg, bb, k, 0.62, 0);
                }
                else if (x > 0 && y > 0 && em[k - d - 1]) Mul(rr, gg, bb, k, 0.72, 0);
            }
        int[] ring = f.BorderColor.HasValue ? Brass : FieldRing(f);
        int[] art = new int[G * G];
        double off = Cc - (d - 1) / 2.0;
        for (int y = 0; y < G; y++)
            for (int x = 0; x < G; x++)
            {
                double dx = x - Cc, dy = y - Cc, rad = Math.Sqrt(dx * dx + dy * dy);
                int i = y * G + x;
                if (rad <= RFace)
                {
                    int fx = Math.Min(Math.Max((int)Math.Round(x - off), 0), d - 1), fy = Math.Min(Math.Max((int)Math.Round(y - off), 0), d - 1);
                    int k = fy * d + fx;
                    double m = rad > RFace - 1.2 ? 0.8 : 1;   // 圆面靠边一圈略暗：像嵌在环里
                    art[i] = Opaque(Clamp(rr[k] * m), Clamp(gg[k] * m), Clamp(bb[k] * m));
                }
                else if (rad <= RLine) art[i] = unchecked((int)0xFF000000) | Line;
                else if (rad <= RRing)
                {
                    double k = (-dx - dy) / Math.Max(1.0, rad);   // 左上受光
                    int tone = k > 0.55 ? 0 : k > -0.1 ? 1 : 2;
                    int c = ring[tone];
                    double mid = (RLine + RRing) / 2;
                    double ang = Math.Atan2(dy, dx) * 180 / Math.PI;
                    if (ang < 0) ang += 360;
                    if (Math.Abs(rad - mid) < 0.75 && ang % 10 < 4.2) c = k > -0.6 ? ring[0] : ring[1];   // 联珠
                    else if (Math.Abs(rad - mid) < 0.75) c = tone >= 1 ? ring[3] : ring[2];
                    art[i] = unchecked((int)0xFF000000) | c;
                }
                else if (rad <= ROut) art[i] = unchecked((int)0xFF000000) | Outline;
                else if (Math.Sqrt((dx - 1) * (dx - 1) + (dy - 1) * (dy - 1)) <= ROut) art[i] = 90 << 24;
            }
        return FlagFinish.Place(art, G, G);
    }

    // 没有金边的旗：用旗面底色做环，压暗、提一点亮面
    private static int[] FieldRing(FlagCanvas f)
    {
        double sr = 0, sg = 0, sb = 0;
        for (int i = 0; i < f.Rgb.Length; i += 7)
        {
            sr += (f.Rgb[i] >> 16) & 0xFF;
            sg += (f.Rgb[i] >> 8) & 0xFF;
            sb += f.Rgb[i] & 0xFF;
        }
        int cnt = (f.Rgb.Length + 6) / 7;
        double r = sr / cnt, g = sg / cnt, b = sb / cnt;
        if (f.Graded) FlagFinish.Grade(ref r, ref g, ref b);
        int[] ring = new int[4];
        (double k, double add)[] tones = { (1.25, 30), (0.95, 8), (0.7, 0), (0.48, 0) };
        for (int t = 0; t < 4; t++)
            ring[t] = (Clamp(r * tones[t].k + tones[t].add) << 16) | (Clamp(g * tones[t].k + tones[t].add) << 8) | Clamp(b * tones[t].k + tones[t].add);
        return ring;
    }

    private static void Mul(double[] r, double[] g, double[] b, int k, double mul, double add)
    {
        r[k] = Math.Min(255, r[k] * mul + add);
        g[k] = Math.Min(255, g[k] * mul + add);
        b[k] = Math.Min(255, b[k] * mul + add);
    }

    private static int Opaque(int r, int g, int b) => unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
    private static int Clamp(double v) => v < 0 ? 0 : v > 255 ? 255 : (int)v;
}
