using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 图上的字：用宋体字形包画成一张透明底图，盖在 SVG 上。
// 有的阅读器(Aquile Reader)不显示 SVG 里的文字，只认图片(用户 2026-12-24 导出的帝系图整页没有字)。
// SVG 里的字仍留着，但不可见：照旧能选、能搜、能朗读。字形包写不出的(韩文)照旧由阅读器显示。
// 记字在主线程，画字(Paint)只算像素，放到别的线程
public sealed class BookLetters
{
    private struct Piece
    {
        public GlyphPack.Entry Glyph;
        // 笔位、基线(版面单位)、字号
        public float X, Y, Size;
        public byte[] Color, Halo;
        // 顺时针转九十度的(西文书口)：转轴在 (Pivot, 0)
        public bool Turned;
        public float Pivot;
    }

    private const float HaloWidth = 1.7f;

    private readonly float _left, _width, _height, _dots;
    private readonly List<Piece> _pieces = new();
    private static readonly byte[] HaloPaper = { 251, 243, 224 };

    // 往后的字整体右移、转向(版框分组用)
    public float Shift;
    public bool Turned;
    public float Pivot;

    public bool Empty => _pieces.Count == 0;

    // left：版面左缘；dots：一单位几点(太大的图自动降)
    public BookLetters(float left, float width, float height, float dots = 2.4f)
    {
        _left = left;
        _width = width;
        _height = height;
        _dots = Math.Min(dots, (float)Math.Sqrt(9000000d / Math.Max(1f, width * height)));
    }

    // 写得出返回 true(SVG 里那一份就设成不可见)。limit：最宽多少
    public bool Write(string text, float x, float y, float size, string color, string anchor, float limit = float.MaxValue, bool halo = false)
    {
        GlyphPack pack = BookCover.Song;
        if (pack == null || string.IsNullOrEmpty(text)) return false;
        var glyphs = new List<(bool blank, GlyphPack.Entry glyph)>();
        float wide = 0f;
        foreach (char character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                glyphs.Add((true, default));
                wide += 0.28f;
                continue;
            }
            if (!BookCover.Resolve(pack, character, out char use) || !pack.TryGet(use, out GlyphPack.Entry entry)) return false;
            glyphs.Add((false, entry));
            wide += entry.advance / (float)pack.Cell;
        }
        if (wide * size > limit) size = limit / wide;
        float pen = x - wide * size * (anchor == "middle" ? 0.5f : anchor == "end" ? 1f : 0f);
        byte[] rgb = BookStyle.Rgb(color);
        foreach ((bool blank, GlyphPack.Entry glyph) in glyphs)
        {
            if (!blank) _pieces.Add(new Piece { Glyph = glyph, X = pen + (Turned ? 0f : Shift), Y = y, Size = size, Color = rgb, Halo = halo ? HaloPaper : null, Turned = Turned, Pivot = Pivot + (Turned ? Shift : 0f) });
            pen += (blank ? 0.28f : glyph.advance / (float)pack.Cell) * size;
        }
        return true;
    }

    // 盖在最上头的那张图；pointer-events 关掉，不挡底下的链接
    public string Overlay(string file)
    {
        string F(float value) => value.ToString("0.##", global::System.Globalization.CultureInfo.InvariantCulture);
        return $"<image x=\"{F(_left)}\" y=\"0\" width=\"{F(_width)}\" height=\"{F(_height)}\" pointer-events=\"none\" xlink:href=\"{file}\"/>";
    }

    public Task<byte[]> Start() => Task.Run(Paint);

    public byte[] Paint()
    {
        int w = Math.Max(1, (int)Math.Round(_width * _dots)), h = Math.Max(1, (int)Math.Round(_height * _dots));
        var rgba = new byte[w * h * 4];
        var bitmaps = new Dictionary<int, byte[]>();
        // 描的边都在字底下，不盖住旁边的字
        foreach (Piece piece in _pieces)
        {
            if (piece.Halo == null) continue;
            for (int i = 0; i < 12; i++)
                Stamp(rgba, w, h, bitmaps, piece, piece.Halo, HaloWidth * (float)Math.Cos(i * Math.PI / 6d), HaloWidth * (float)Math.Sin(i * Math.PI / 6d));
        }
        foreach (Piece piece in _pieces) Stamp(rgba, w, h, bitmaps, piece, piece.Color, 0f, 0f);
        return PngWriter.Encode(rgba, w, h, 4);
    }

    private void Stamp(byte[] rgba, int width, int height, Dictionary<int, byte[]> bitmaps, Piece piece, byte[] color, float dx, float dy)
    {
        GlyphPack pack = BookCover.Song;
        GlyphPack.Entry glyph = piece.Glyph;
        if (glyph.width <= 0 || glyph.height <= 0) return;
        if (!bitmaps.TryGetValue(glyph.offset, out byte[] bitmap)) bitmaps[glyph.offset] = bitmap = pack.Pixels(glyph);
        if (bitmap == null) return;
        float scale = piece.Size * _dots / pack.Cell;
        // 字在版面里的左上角(点)；转了向的先按没转的算，落点时再转
        float left = (piece.X - (piece.Turned ? 0f : _left) + dx) * _dots + glyph.left * scale, top = (piece.Y + dy) * _dots - glyph.top * scale;
        int x0 = (int)Math.Floor(left), y0 = (int)Math.Floor(top), x1 = (int)Math.Ceiling(left + glyph.width * scale), y1 = (int)Math.Ceiling(top + glyph.height * scale);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                // 每点取九处平均：字形缩小一半多也不断笔
                float sum = 0f;
                for (int sy = 0; sy < 3; sy++)
                    for (int sx = 0; sx < 3; sx++)
                        sum += Sample(bitmap, glyph.width, glyph.height, (x + (sx + 0.5f) / 3f - left) / scale - 0.5f, (y + (sy + 0.5f) / 3f - top) / scale - 0.5f);
                float a = sum / (9f * 255f);
                if (a <= 0.004f) continue;
                int px = piece.Turned ? (int)Math.Round((piece.Pivot - _left) * _dots) - 1 - y : x, py = piece.Turned ? x : y;
                if (px < 0 || px >= width || py < 0 || py >= height) continue;
                int at = (py * width + px) * 4;
                float under = rgba[at + 3] / 255f * (1f - a), all = a + under;
                for (int c = 0; c < 3; c++) rgba[at + c] = (byte)((color[c] * a + rgba[at + c] * under) / all + 0.5f);
                rgba[at + 3] = (byte)(all * 255f + 0.5f);
            }
    }

    private static float Sample(byte[] bitmap, int w, int h, float u, float v)
    {
        int x = (int)Math.Floor(u), y = (int)Math.Floor(v);
        float fx = u - x, fy = v - y;
        float At(int ax, int ay) => ax < 0 || ay < 0 || ax >= w || ay >= h ? 0f : bitmap[ay * w + ax];
        return (At(x, y) * (1f - fx) + At(x + 1, y) * fx) * (1f - fy) + (At(x, y + 1) * (1f - fx) + At(x + 1, y + 1) * fx) * fy;
    }
}
