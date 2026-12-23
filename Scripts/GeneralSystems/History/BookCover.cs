using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册封面与撰者印：封面按文化分样式(见 BookStyle，用户 2026-12-24 看过样图后定)——华夏、日本线装贴竖题签，
// 西方书脊、阿拉伯八角星、草原皮带、印度穿绳等横题金字；深色素面、一道细线、一枚国徽、一个书名，不加花边不打光。
// 竖题签用行书(钟齐志莽行字形包)，横题用宋体(思源宋体字形包，汉字、西文都有，没有韩文)；印章用小篆(全字库说文解字)朱文。
// 纯计算，不碰 Unity；同一部书每回画得一样(纹理按 seed)
public static class BookCover
{
    public const int Width = 1200, Height = 1800;

    // 字形包所在(Assets/Fonts)；空 = 模组目录下的。测试里改指别处
    public static string FontRoot;

    private static GlyphPack _running, _seal, _song;
    private static GlyphPack Running => _running ??= GlyphPack.Load(Path.Combine(Fonts, "ZhiMangXing", "ZhiMangXing.glyphs"));
    private static GlyphPack SealPack => _seal ??= GlyphPack.Load(Path.Combine(Fonts, "QuanZiKuShuoWen", "ShuoWen.glyphs"));
    internal static GlyphPack Song => _song ??= GlyphPack.Load(Path.Combine(Fonts, "NotoSerifSC", "BookSong.glyphs"));
    private static string Fonts => FontRoot ?? Path.Combine(ModClass._declare.FolderPath, "Assets", "Fonts");

    private static readonly byte[] Ink = { 22, 18, 15 }, Vermilion = { 168, 36, 30 }, Black = { 14, 9, 6 };

    // ───────── 封面 ─────────
    // 版面单位 600×900，一单位两点
    private const float Dots = 2f;
    private const float SlipX = 274f, SlipTop = 90f, SlipW = 140f, SlipH = 450f;

    // 横写书名的地方：中心、宽、高。韩文等字形包写不出的书名由封面页(BookPlates.CoverLeaf)照这里补
    public static (float x, float y, float w, float h) TitleRoom(BookStyle style) => style.Binding switch
    {
        BookBinding.Stitched => (SlipX, 270f, 380f, 150f),
        BookBinding.Spine => (336f, 660f, 400f, 160f),
        BookBinding.Modern => (330f, 640f, 420f, 160f),
        BookBinding.Strap => (300f, 690f, 450f, 170f),
        BookBinding.Cords => (300f, 655f, 450f, 150f),
        BookBinding.Sewn => (300f, 660f, 410f, 170f),
        _ => (300f, 665f, 430f, 160f)
    };

    // 字形包写得出这个书名(写不出的封面上留空)
    public static bool Letters(string title) => !string.IsNullOrWhiteSpace(title) && Song is { } song && title.All(character => char.IsWhiteSpace(character) || Resolve(song, character, out _));

    // badge：国徽像素(RGBA，边长 badgeSize)。返回 PNG
    public static byte[] Cover(string title, BookStyle style, uint seed, byte[] badge = null, int badgeSize = 0)
    {
        title = (title ?? "").Trim();
        var rgb = new byte[Width * Height * 3];
        BookTexture.Fill(rgb, Width, Height, style.Grain, style.Base, seed);
        bool slip = style.Binding == BookBinding.Stitched, down = slip && Written(title);
        float x = slip ? SlipX : TitleRoom(style).x, y = slip ? down ? 696f : 560f : style.Binding switch { BookBinding.Strap => 290f, BookBinding.Cords => 380f, _ => 350f };
        Bind(rgb, style, seed, x, y);
        if (badge != null && badgeSize > 0) Badge(rgb, badge, badgeSize, x, y, slip ? 60f : 90f, style.Metal);
        if (down)
        {
            Paper(rgb, SlipX - SlipW / 2f, SlipTop, SlipW, SlipH, style);
            GlyphPack pack = Running != null && title.All(character => Resolve(Running, character, out _)) ? Running : Song;
            if (pack != null)
            {
                const float lead = 1.18f;
                float room = (SlipH - 60f) * Dots, size = Math.Min(118f * Dots, room / (title.Length * lead - lead + 1f)), top = SlipTop * Dots + (SlipH * Dots - size * (title.Length * lead - lead + 1f)) / 2f;
                for (int i = 0; i < title.Length; i++) Glyph(rgb, Width, 3, pack, title[i], SlipX * Dots, top + i * size * lead, size / pack.Cell, Ink, 0.97f);
            }
        }
        else
        {
            (float cx, float cy, float w, float h) = TitleRoom(style);
            if (slip) Paper(rgb, cx - w / 2f - 24f, cy - h / 2f - 22f, w + 48f, h + 44f, style);
            if (Letters(title)) Across(rgb, title, cx, cy, w, h, slip ? Ink : style.Metal);
        }
        return PngWriter.Encode(rgb, Width, Height, 3);
    }

    // 装订：各样只有一处辨识点
    private static void Bind(byte[] rgb, BookStyle style, uint seed, float x, float y)
    {
        byte[] metal = style.Metal;
        const float w = Width / Dots, h = Height / Dots;
        switch (style.Binding)
        {
            case BookBinding.Stitched:
                Bar(rgb, 554.5f, 0f, 557.5f, h, metal);
                foreach (float at in new[] { 90f, 330f, 570f, 810f }) Bar(rgb, 556f, at - 1.5f, w, at + 1.5f, metal);
                break;
            case BookBinding.Spine:
                BookTexture.Fill(rgb, Width, Height, style.Grain, Shade(style.Base, 0.74f), seed + 1u, 0, 0, 144);
                Bar(rgb, 71f, 0f, 73f, h, Shade(style.Base, 0.45f));
                for (int i = 1; i < 5; i++) Bar(rgb, 0f, h / 5f * i - 1f, 71f, h / 5f * i + 1f, metal);
                Frame(rgb, 112f, 44f, 448f, 812f, 4f, metal);
                break;
            case BookBinding.Modern:
                BookTexture.Fill(rgb, Width, Height, style.Grain, Shade(style.Base, 0.62f), seed + 1u, 0, 0, 120);
                Bar(rgb, 210f, 536f, 450f, 538f, metal);
                break;
            case BookBinding.Star:
                Frame(rgb, 40f, 44f, 520f, 812f, 4f, metal);
                for (int turn = 0; turn < 2; turn++)
                    for (int i = 0; i < 4; i++)
                    {
                        double from = Math.PI / 4d * turn + Math.PI / 2d * i, to = from + Math.PI / 2d;
                        const float r = 158f;
                        Stroke(rgb, x + r * (float)Math.Cos(from), y + r * (float)Math.Sin(from), x + r * (float)Math.Cos(to), y + r * (float)Math.Sin(to), 2f, metal);
                    }
                break;
            case BookBinding.Strap:
                BookTexture.Fill(rgb, Width, Height, BookGrain.Leather, Shade(style.Base, 0.5f), seed + 1u, 0, 1008, Width, 1078);
                Bar(rgb, 0f, 503f, w, 504.5f, Black);
                Bar(rgb, 0f, 539f, w, 540.5f, Black);
                Frame(rgb, 266f, 493f, 68f, 57f, 7f, metal);
                break;
            case BookBinding.Cords:
                foreach (float at in new[] { 126f, 774f })
                {
                    Bar(rgb, 0f, at - 1.5f, w, at + 1.5f, metal);
                    foreach (float hole in new[] { 150f, 450f })
                    {
                        Ring(rgb, hole, at, 0f, 9f, Black);
                        Ring(rgb, hole, at, 7.5f, 10.5f, metal);
                    }
                }
                break;
            case BookBinding.Stepped:
                // 一圈边线，四角各折两阶
                float[] px = { 40f, 40f, 62f, 62f, 84f, 84f }, py = { 128f, 88f, 88f, 66f, 66f, 44f };
                foreach (bool right in new[] { false, true })
                    foreach (bool bottom in new[] { false, true })
                        for (int i = 0; i + 1 < px.Length; i++) Edge(right ? w - px[i] : px[i], bottom ? h - py[i] : py[i], right ? w - px[i + 1] : px[i + 1], bottom ? h - py[i + 1] : py[i + 1]);
                Edge(84f, 44f, w - 84f, 44f);
                Edge(84f, h - 44f, w - 84f, h - 44f);
                Edge(40f, 128f, 40f, h - 128f);
                Edge(w - 40f, 128f, w - 40f, h - 128f);
                break;
            case BookBinding.Sewn:
                foreach (float at in new[] { 42f, w - 42f })
                    for (float top = 30f; top < h - 40f; top += 40f) Bar(rgb, at - 2f, top, at + 2f, top + 26f, metal);
                break;
        }

        void Edge(float ax, float ay, float bx, float by) => Bar(rgb, Math.Min(ax, bx) - 2f, Math.Min(ay, by) - 2f, Math.Max(ax, bx) + 2f, Math.Max(ay, by) + 2f, metal);
    }

    // 题签：素纸一张、里头一道线
    private static void Paper(byte[] rgb, float x, float y, float w, float h, BookStyle style)
    {
        Bar(rgb, x, y, x + w, y + h, style.Slip);
        Frame(rgb, x + 8f, y + 8f, w - 16f, h - 16f, 2f, style.SlipEdge);
    }

    // 国徽：整倍放大，一格一格的不磨；外套一道细圈。r：最大半径
    private static void Badge(byte[] rgb, byte[] badge, int size, float cx, float cy, float r, byte[] metal)
    {
        // 按实有的像素量半径，图四周的空边不算
        int x0 = size, y0 = size, x1 = -1, y1 = -1;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (badge[(y * size + x) * 4 + 3] > 40)
                {
                    x0 = Math.Min(x0, x);
                    x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y);
                    y1 = Math.Max(y1, y);
                }
        if (x1 < 0) return;
        // 离中心最远的一点定大小，方徽的角也在圈里
        float reach = 0f, mx = (x0 + x1 + 1) / 2f, my = (y0 + y1 + 1) / 2f;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                if (badge[(y * size + x) * 4 + 3] > 40) reach = Math.Max(reach, (float)Math.Sqrt((x + 0.5f - mx) * (x + 0.5f - mx) + (y + 0.5f - my) * (y + 0.5f - my)) + 0.5f);
        int scale = Math.Max(1, (int)(r * Dots / reach));
        int left = (int)(cx * Dots - (x0 + x1 + 1) * scale / 2f), top = (int)(cy * Dots - (y0 + y1 + 1) * scale / 2f);
        for (int y = y0 * scale; y < (y1 + 1) * scale; y++)
            for (int x = x0 * scale; x < (x1 + 1) * scale; x++)
            {
                int from = (y / scale * size + x / scale) * 4;
                Blend(rgb, left + x, top + y, new[] { badge[from], badge[from + 1], badge[from + 2] }, badge[from + 3] / 255f);
            }
        float outer = reach * scale / Dots + 11f;
        Ring(rgb, cx, cy, outer, outer + 2f, metal);
    }

    // 横写书名：汉字拉开些，长了折成两三行；西文按词折行。写满给定的地方为止
    private static void Across(byte[] rgb, string title, float cx, float cy, float w, float h, byte[] color)
    {
        GlyphPack pack = Song;
        bool spaced = Written(title);
        float Wide(string line) => line.Sum(character => char.IsWhiteSpace(character) ? 0.28f : Resolve(pack, character, out char use) && pack.TryGet(use, out GlyphPack.Entry entry) ? entry.advance / (float)pack.Cell + (spaced ? 0.16f : 0f) : 0.5f) - (spaced ? 0.16f : 0f);
        List<string> best = null;
        float size = 0f;
        for (int rows = 1; rows <= 4; rows++)
        {
            List<string> lines = Fold(title, rows, Wide);
            float fit = Math.Min(spaced ? 60f : 54f, Math.Min(w / Math.Max(0.5f, lines.Max(Wide)), h / (lines.Count * 1.24f)));
            // 多折一行要大出一截才值得
            if (best != null && fit < size * 1.15f) continue;
            best = lines;
            size = fit;
        }
        float scale = size * Dots / pack.Cell, step = size * 1.24f, y = cy - step * best.Count / 2f + step / 2f;
        foreach (string line in best)
        {
            float pen = (cx - Wide(line) * size / 2f) * Dots, top = y * Dots - (pack.Ascent + pack.Descent) * scale / 2f;
            foreach (char character in line)
            {
                if (char.IsWhiteSpace(character))
                {
                    pen += 0.28f * size * Dots;
                    continue;
                }
                if (!Resolve(pack, character, out char use) || !pack.TryGet(use, out GlyphPack.Entry entry)) continue;
                Glyph(rgb, Width, 3, pack, use, pen + (entry.left + entry.width / 2f) * scale, top, scale, color, 1f);
                pen += entry.advance * scale + (spaced ? 0.16f * size * Dots : 0f);
            }
            y += step;
        }
    }

    // 折成至多 rows 行，各行尽量一样宽
    private static List<string> Fold(string title, int rows, Func<string, float> wide)
    {
        bool words = title.Any(char.IsWhiteSpace);
        List<string> parts = words ? title.Split(new[] { ' ', '\u3000' }, StringSplitOptions.RemoveEmptyEntries).ToList() : Written(title) ? title.Select(character => character.ToString()).ToList() : new List<string> { title };
        string glue = words ? " " : "";
        float goal = wide(title) / rows;
        var lines = new List<string>();
        string line = "";
        foreach (string part in parts)
        {
            string longer = line.Length == 0 ? part : line + glue + part;
            if (line.Length > 0 && lines.Count + 1 < rows && Math.Abs(wide(longer) - goal) > Math.Abs(wide(line) - goal))
            {
                lines.Add(line);
                line = part;
            }
            else line = longer;
        }
        lines.Add(line);
        return lines;
    }

    // 只有汉字用行书逐字写：包里也有西文字母、数字，照字格排会散开
    public static bool Written(string text) => !string.IsNullOrEmpty(text) && text.All(character => character >= 0x3400 && character <= 0x9FFF);

    // 一行(或一列)行书大字，透明底：各图页的题目、卷首的庙号。有字写不出(不是汉字、字形包没有)返回空，由版面改用字体
    public static byte[] Brush(string text, bool vertical, int cell, byte[] color, out int width, out int height)
    {
        width = height = 0;
        GlyphPack pack = Running;
        if (string.IsNullOrEmpty(text) || pack == null || !Written(text) || text.Any(character => !Resolve(pack, character, out _))) return null;
        int edge = cell / 8;
        width = (vertical ? cell : cell * text.Length) + edge * 2;
        height = (vertical ? cell * text.Length : cell) + edge * 2;
        var mask = new byte[width * height * 3];
        for (int i = 0; i < text.Length; i++)
            Glyph(mask, width, 3, pack, text[i], edge + cell * (vertical ? 0.5f : i + 0.5f), edge + (vertical ? cell * i : 0f), (float)cell / pack.Cell, new byte[] { 255, 255, 255 }, 1f);
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            rgba[i * 4] = color[0];
            rgba[i * 4 + 1] = color[1];
            rgba[i * 4 + 2] = color[2];
            rgba[i * 4 + 3] = mask[i * 3];
        }
        return PngWriter.Encode(rgba, width, height, 4);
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
    internal static bool Resolve(GlyphPack pack, char character, out char use)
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
        // 字形包没有的附加符号(ş、ğ)写成本来的字母
        char bare = character < 0x2000 ? character.ToString().Normalize(global::System.Text.NormalizationForm.FormD)[0] : character;
        if (bare == character || !pack.Has(bare)) return false;
        use = bare;
        return true;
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

    // ───────── 画线 ─────────
    private static byte[] Shade(byte[] color, float by) => color.Select(part => Byte(part * by)).ToArray();

    private static void Blend(byte[] rgb, int x, int y, byte[] color, float a)
    {
        if (a <= 0f || x < 0 || x >= Width || y < 0 || y >= Height) return;
        a = Math.Min(1f, a);
        int at = (y * Width + x) * 3;
        for (int c = 0; c < 3; c++) rgb[at + c] = Byte(rgb[at + c] * (1f - a) + color[c] * a);
    }

    // 实心矩形(版面单位)
    private static void Bar(byte[] rgb, float x0, float y0, float x1, float y1, byte[] color)
    {
        for (int y = (int)Math.Round(y0 * Dots); y < (int)Math.Round(y1 * Dots); y++)
            for (int x = (int)Math.Round(x0 * Dots); x < (int)Math.Round(x1 * Dots); x++) Blend(rgb, x, y, color, 1f);
    }

    private static void Frame(byte[] rgb, float x, float y, float w, float h, float line, byte[] color)
    {
        Bar(rgb, x, y, x + w, y + line, color);
        Bar(rgb, x, y + h - line, x + w, y + h, color);
        Bar(rgb, x, y + line, x + line, y + h - line, color);
        Bar(rgb, x + w - line, y + line, x + w, y + h - line, color);
    }

    // 圆环，inner 为 0 时是实心圆
    private static void Ring(byte[] rgb, float cx, float cy, float inner, float outer, byte[] color)
    {
        cx *= Dots;
        cy *= Dots;
        inner *= Dots;
        outer *= Dots;
        for (int y = (int)(cy - outer) - 1; y <= cy + outer + 1; y++)
            for (int x = (int)(cx - outer) - 1; x <= cx + outer + 1; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy, far = (float)Math.Sqrt(dx * dx + dy * dy);
                Blend(rgb, x, y, color, Math.Min(Clamp01(outer - far + 0.5f), inner > 0f ? Clamp01(far - inner + 0.5f) : 1f));
            }
    }

    private static void Stroke(byte[] rgb, float x0, float y0, float x1, float y1, float line, byte[] color)
    {
        x0 *= Dots;
        y0 *= Dots;
        x1 *= Dots;
        y1 *= Dots;
        float half = line * Dots / 2f, dx = x1 - x0, dy = y1 - y0, length = (float)Math.Sqrt(dx * dx + dy * dy);
        for (int y = (int)(Math.Min(y0, y1) - half) - 1; y <= Math.Max(y0, y1) + half + 1; y++)
            for (int x = (int)(Math.Min(x0, x1) - half) - 1; x <= Math.Max(x0, x1) + half + 1; x++)
            {
                float ax = x + 0.5f - x0, ay = y + 0.5f - y0, along = (ax * dx + ay * dy) / length;
                if (along < -half || along > length + half) continue;
                Blend(rgb, x, y, color, Clamp01(half - Math.Abs(ax * dy - ay * dx) / length + 0.5f));
            }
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
