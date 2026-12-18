using System;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册封面与撰者印(用户 2026-12-18 "搞成古书的样式，还要带封面")：线装书的样子——磁青书衣、右边四眼订线加包角、
// 左上一条题签，书名用行书(钟齐志莽行字形包)竖写，下面小字记卷数；印章用小篆(全字库说文解字)朱文。
// 纯计算，不碰 Unity；同一部书每回画得一样(花纹按 seed)
public static class BookCover
{
    public const int Width = 1200, Height = 1800;

    // 字形包所在(Assets/Fonts)；空 = 模组目录下的。测试里改指别处
    public static string FontRoot;

    private static GlyphPack _running, _seal;
    private static GlyphPack Running => _running ??= GlyphPack.Load(Path.Combine(Fonts, "ZhiMangXing", "ZhiMangXing.glyphs"));
    private static GlyphPack SealPack => _seal ??= GlyphPack.Load(Path.Combine(Fonts, "QuanZiKuShuoWen", "ShuoWen.glyphs"));
    private static string Fonts => FontRoot ?? Path.Combine(ModClass._declare.FolderPath, "Assets", "Fonts");

    private static readonly byte[] Cloth = { 31, 43, 60 }, Label = { 234, 225, 198 }, Thread = { 226, 216, 190 }, Brocade = { 88, 40, 32 };
    private static readonly byte[] Ink = { 22, 18, 15 }, Faded = { 64, 50, 36 }, Frame = { 78, 60, 40 }, Vermilion = { 168, 36, 30 };

    // 题签与订线的位置
    private const int Fold = Width - 150, Stitch = Width - 78, LabelX = 116, LabelY = 130, LabelW = 250, LabelH = 940, Corner = 100;

    // ───────── 封面 ─────────
    // 返回 PNG
    public static byte[] Cover(string title, string sub, int seed)
    {
        var rgb = new byte[Width * Height * 3];
        var random = new Lcg(seed);
        Cloths(rgb, random);
        Binding(rgb);
        Slip(rgb, random);
        GlyphPack pack = Running;
        if (pack != null)
        {
            title = (title ?? "").Trim();
            sub = (sub ?? "").Trim();
            const float subScale = 0.5f;
            float room = LabelH - 70f - (sub.Length > 0 ? sub.Length * pack.Cell * subScale + 30f : 0f);
            float scale = Math.Min(1.65f, room / Math.Max(1, title.Length * pack.Cell));
            float top = LabelY + 40f + (room - title.Length * pack.Cell * scale) / 2f * 0.35f;
            for (int i = 0; i < title.Length; i++)
                Glyph(rgb, Width, 3, pack, title[i], LabelX + LabelW / 2f, top + i * pack.Cell * scale, scale, Ink, 0.96f);
            float start = LabelY + LabelH - 40f - sub.Length * pack.Cell * subScale;
            for (int i = 0; i < sub.Length; i++)
                Glyph(rgb, Width, 3, pack, sub[i], LabelX + LabelW / 2f, start + i * pack.Cell * subScale, subScale, Faded, 0.9f);
        }
        return PngWriter.Encode(rgb, Width, Height, 3);
    }

    // 书衣：斑驳、细颗粒、纸筋、四周压暗
    private static void Cloths(byte[] rgb, Lcg random)
    {
        const int grid = 40, grain = 4;
        int gw = Width / grid + 2, gh = Height / grid + 2;
        var mottle = new float[gw * gh];
        for (int i = 0; i < mottle.Length; i++) mottle[i] = random.Next();
        int sw = Width / grain, sh = Height / grain;
        var speck = new float[sw * sh];
        for (int i = 0; i < speck.Length; i++) speck[i] = random.Next();
        for (int y = 0; y < Height; y++)
        {
            float gy = (float)y / grid, fy = gy - (int)gy, ey = Math.Min(y, Height - y) / (float)Height;
            int iy = (int)gy;
            for (int x = 0; x < Width; x++)
            {
                float gx = (float)x / grid, fx = gx - (int)gx;
                int ix = (int)gx;
                float m = mottle[iy * gw + ix] * (1 - fx) * (1 - fy) + mottle[iy * gw + ix + 1] * fx * (1 - fy) + mottle[(iy + 1) * gw + ix] * (1 - fx) * fy +
                          mottle[(iy + 1) * gw + ix + 1] * fx * fy;
                float add = (m - 0.5f) * 8f + (speck[Math.Min(sh - 1, y / grain) * sw + Math.Min(sw - 1, x / grain)] - 0.5f) * 7f;
                float ex = Math.Min(x, Width - x) / (float)Width;
                float dim = 1f - 0.22f * Clamp01(1f - Math.Min(ex / 0.12f, ey / 0.08f));
                // 订线以外(书脊一侧)略暗，折痕一道
                if (x >= Fold) dim *= 0.9f;
                else if (x >= Fold - 2) dim *= 0.7f;
                int at = (y * Width + x) * 3;
                for (int c = 0; c < 3; c++) rgb[at + c] = Byte((Cloth[c] + add + (x == Fold ? 14 : 0)) * dim);
            }
        }
        for (int i = 0; i < 900; i++)
        {
            float x = random.Next() * Width, y = random.Next() * Height, angle = random.Next() * (float)Math.PI, length = 15f + random.Next() * 55f;
            for (int k = 0; k < (int)length; k++)
            {
                int px = (int)(x + Math.Cos(angle) * k), py = (int)(y + Math.Sin(angle) * k);
                if (px < 0 || px >= Width || py < 0 || py >= Height) continue;
                int at = (py * Width + px) * 3;
                for (int c = 0; c < 3; c++) rgb[at + c] = Byte(rgb[at + c] + 9);
            }
        }
    }

    // 包角、四眼订线
    private static void Binding(byte[] rgb)
    {
        foreach (int y0 in new[] { 0, Height - Corner })
            for (int y = y0; y < y0 + Corner; y++)
                for (int x = Fold; x < Width; x++)
                {
                    int dx = x - Fold, dy = y - y0;
                    bool edge = x == Fold || (y0 == 0 ? y == Corner - 1 : y == y0);
                    bool line = (dx + dy) % 22 < 2 || ((dx - dy) % 22 + 22) % 22 < 2;
                    int at = (y * Width + x) * 3;
                    for (int c = 0; c < 3; c++) rgb[at + c] = edge ? (byte)(Brocade[c] * 0.45f) : Byte(Brocade[c] + (line ? 22 : 0));
                }
        Bar(rgb, Stitch - 3, 0, Stitch + 3, Height);
        foreach (int y in new[] { 0.1f, 0.36f, 0.64f, 0.9f }.Select(f => (int)(Height * f)))
        {
            Bar(rgb, Stitch, y - 3, Width, y + 3);
            for (int dy = -8; dy <= 8; dy++)
                for (int dx = -8; dx <= 8; dx++)
                    if (dx * dx + dy * dy <= 49) Put(rgb, Stitch + dx, y + dy, new byte[] { 14, 16, 20 });
            for (int yy = y - 3; yy < y + 3; yy++)
                for (int xx = Stitch; xx < Stitch + 8; xx++) Put(rgb, xx, yy, Thread);
        }
    }

    // 一段订线：先画投影再画线，左缘暗一些
    private static void Bar(byte[] rgb, int x0, int y0, int x1, int y1)
    {
        for (int y = y0 + 3; y < y1 + 3; y++)
            for (int x = x0 + 3; x < x1 + 3; x++)
                if (x >= 0 && x < Width && y >= 0 && y < Height)
                {
                    int at = (y * Width + x) * 3;
                    for (int c = 0; c < 3; c++) rgb[at + c] = (byte)(rgb[at + c] * 0.62f);
                }
        for (int y = Math.Max(0, y0); y < Math.Min(Height, y1); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(Width, x1); x++)
            {
                int at = (y * Width + x) * 3;
                for (int c = 0; c < 3; c++) rgb[at + c] = x == x0 ? (byte)(Thread[c] * 0.75f) : Thread[c];
            }
    }

    // 题签：投影、纸色、颗粒、双框
    private static void Slip(byte[] rgb, Lcg random)
    {
        for (int y = LabelY + 6; y < LabelY + LabelH + 6; y++)
            for (int x = LabelX + 6; x < LabelX + LabelW + 6; x++)
            {
                int at = (y * Width + x) * 3;
                for (int c = 0; c < 3; c++) rgb[at + c] = (byte)(rgb[at + c] * 0.55f);
            }
        var grain = new float[(LabelW / 4 + 1) * (LabelH / 4 + 1)];
        for (int i = 0; i < grain.Length; i++) grain[i] = random.Next();
        for (int y = 0; y < LabelH; y++)
            for (int x = 0; x < LabelW; x++)
            {
                bool outer = x < 3 || x >= LabelW - 3 || y < 3 || y >= LabelH - 3;
                bool inner = x >= 11 && x < LabelW - 11 && y >= 11 && y < LabelH - 11 && (x == 11 || x == LabelW - 12 || y == 11 || y == LabelH - 12);
                float add = (grain[(y / 4) * (LabelW / 4 + 1) + x / 4] - 0.5f) * 10f;
                int at = ((LabelY + y) * Width + LabelX + x) * 3;
                for (int c = 0; c < 3; c++) rgb[at + c] = outer || inner ? Frame[c] : Byte(Label[c] + add);
            }
    }

    // ───────── 撰者印 ─────────
    // 印文按撰者名凑足四字(二字名加"之印"，三字名加"印"，一字加"氏之印")；不是汉字名或字形包缺字返回空。返回 PNG(带透明)
    public static byte[] Seal(string author, int size = 240)
    {
        string text = SealText(author);
        if (text == null) return null;
        GlyphPack seal = SealPack, running = Running;
        if (seal == null && running == null) return null;
        var alpha = new float[size * size];
        const int margin = 10, rim = 9;
        for (int t = 0; t < rim; t++)
            for (int i = margin; i < size - margin; i++)
            {
                alpha[(margin + t) * size + i] = alpha[(size - margin - 1 - t) * size + i] = 1f;
                alpha[i * size + margin + t] = alpha[i * size + size - margin - 1 - t] = 1f;
            }
        // 右列上下，再左列上下
        float cell = (size - 2 * margin - 18) / 2f;
        var mask = new byte[size * size * 3];
        for (int k = 0; k < 4; k++)
        {
            int column = k < 2 ? 1 : 0, row = k % 2;
            char character = text[k];
            GlyphPack pack = seal != null && Resolve(seal, character, out _) ? seal : running;
            if (pack == null || !Resolve(pack, character, out _)) return null;
            Glyph(mask, size, 3, pack, character, margin + 9 + cell * column + cell / 2f, margin + 9 + cell * row - 6f, cell / pack.Cell * 1.05f, new byte[] { 255, 255, 255 }, 1f);
        }
        var random = new Lcg(text.GetHashCode());
        var rgba = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            float value = Math.Max(alpha[i], mask[i * 3] / 255f) * Clamp01(0.78f + random.Next() * 0.4f);
            rgba[i * 4] = Vermilion[0];
            rgba[i * 4 + 1] = Vermilion[1];
            rgba[i * 4 + 2] = Vermilion[2];
            rgba[i * 4 + 3] = (byte)(Clamp01(value) * 235f);
        }
        return PngWriter.Encode(rgba, size, size, 4);
    }

    public static string SealText(string author)
    {
        string name = new string((author ?? "").Where(character => !char.IsWhiteSpace(character) && character is not (' ' or ' ')).ToArray());
        if (name.Length == 0 || name.Any(character => character < 0x3400)) return null;
        return name.Length switch
        {
            1 => name + "氏之印",
            2 => name + "之印",
            3 => name + "印",
            _ => name.Substring(0, 4)
        };
    }

    // ───────── 写字 ─────────
    // 字形包里有这个字，或有它的简体、繁体
    private static bool Resolve(GlyphPack pack, char character, out char use)
    {
        use = character;
        if (pack.Has(character)) return true;
        char simple = ChineseVariants.Simplified(character);
        if (simple != '\0' && pack.Has(simple))
        {
            use = simple;
            return true;
        }
        foreach (char traditional in ChineseVariants.Traditionals(character))
            if (pack.Has(traditional))
            {
                use = traditional;
                return true;
            }
        return false;
    }

    // 一个字竖排在字格里：cx 为这一列的中线，top 为字格上沿；双线性取样，按透明度叠色
    private static void Glyph(byte[] pixels, int width, int channels, GlyphPack pack, char character, float cx, float top, float scale, byte[] color, float strength)
    {
        if (!Resolve(pack, character, out char use) || !pack.TryGet(use, out GlyphPack.Entry entry)) return;
        byte[] bitmap = pack.Pixels(entry);
        int w = entry.width, h = entry.height;
        if (bitmap == null || w <= 0 || h <= 0) return;
        int height = pixels.Length / channels / width;
        float baseline = top + pack.Ascent * scale;
        int x0 = (int)Math.Round(cx - w * scale / 2f), y0 = (int)Math.Round(baseline - entry.top * scale);
        int outW = (int)Math.Ceiling(w * scale), outH = (int)Math.Ceiling(h * scale);
        for (int oy = 0; oy < outH; oy++)
        {
            int py = y0 + oy;
            if (py < 0 || py >= height) continue;
            float v = Math.Max(0f, Math.Min(h - 1, (oy + 0.5f) / scale - 0.5f));
            int v0 = (int)v, v1 = Math.Min(v0 + 1, h - 1);
            float fv = v - v0;
            for (int ox = 0; ox < outW; ox++)
            {
                int px = x0 + ox;
                if (px < 0 || px >= width) continue;
                float u = Math.Max(0f, Math.Min(w - 1, (ox + 0.5f) / scale - 0.5f));
                int u0 = (int)u, u1 = Math.Min(u0 + 1, w - 1);
                float fu = u - u0;
                float a = (bitmap[v0 * w + u0] * (1 - fu) * (1 - fv) + bitmap[v0 * w + u1] * fu * (1 - fv) + bitmap[v1 * w + u0] * (1 - fu) * fv +
                           bitmap[v1 * w + u1] * fu * fv) / 255f * strength;
                if (a <= 0f) continue;
                int at = (py * width + px) * channels;
                for (int c = 0; c < 3; c++) pixels[at + c] = Byte(pixels[at + c] * (1 - a) + color[c] * a);
            }
        }
    }

    private static void Put(byte[] rgb, int x, int y, byte[] color)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height) return;
        int at = (y * Width + x) * 3;
        rgb[at] = color[0];
        rgb[at + 1] = color[1];
        rgb[at + 2] = color[2];
    }

    private static byte Byte(float value) => (byte)(value < 0f ? 0 : value > 255f ? 255 : value + 0.5f);
    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    // 线性同余：每回同样的花纹
    private sealed class Lcg
    {
        private uint _state;
        public Lcg(int seed) => _state = (uint)seed;

        public float Next()
        {
            _state = _state * 1664525u + 1013904223u;
            return _state / 4294967296f;
        }
    }
}
