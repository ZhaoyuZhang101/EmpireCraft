using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 自制国旗：从照规则生成的旗起手、成图、窗口格子里的小样
public static partial class FlagMaker
{
    // 成图：旗面 117×78，四周描边、右下投影，摆在 120×120 画布里(裁图框 120×86 放得下)
    public const int FaceW = 117, FaceH = 78, FaceX = 1, FaceY = 20;
    private const int Outline = 0x0E0C0C;

    // ───────── 起手：照规则生成的那面旗拆成旗面与主纹 ─────────
    private sealed class Layers
    {
        public int[] Bare;
        public bool[] BareRelief;
        public Piece Mark;
        public double X, Y;
        public int? Border;
        public FlagFinish.Shape Shape;
    }

    private static readonly Dictionary<string, Layers> Origins = new();

    public static FlagSpec SpecOf(FlagEntry e) => new()
    {
        Civ = e.civ, Stage = (FlagStage)e.stage, Realm = e.realm, Dynasty = e.dynasty, Name = e.name ?? "", Ideology = e.ideology ?? "中间派",
        Virtue = e.virtue, Shift = e.shift, Charge = e.charge, A = e.colorA, B = e.colorB, C = e.colorC, D = e.colorD,
    };

    private static Layers LayersOf(FlagEntry origin)
    {
        FlagSpec spec = SpecOf(origin);
        string key = (FlagArt.BadgeMode ? "b|" : "f|") + spec.Key;
        lock (Gate)
        {
            if (Origins.TryGetValue(key, out Layers cached)) return cached;
            if (Origins.Count > 24) Origins.Clear();
            Layers made = null;
            if (FlagForge.Split(spec, out FlagCanvas full, out FlagCanvas bare, out FlagFinish.Shape shape, out int[] remap))
            {
                // 规则旗成图时换的配色、套的旧铜调先落到颜色上，自制旗照颜色原样画
                Dictionary<int, int> tones = new();
                bool graded = full.Graded;
                int Tone(int c)
                {
                    if (tones.TryGetValue(c, out int known)) return known;
                    int to = remap is { Length: > 0 } ? FlagFinish.Nearest(c, remap) : c;
                    if (graded)
                    {
                        double r = (to >> 16) & 0xFF, g = (to >> 8) & 0xFF, b = to & 0xFF;
                        FlagFinish.Grade(ref r, ref g, ref b);
                        to = ((int)r << 16) | ((int)g << 8) | (int)b;
                    }
                    return tones[c] = to;
                }
                made = new Layers { Bare = new int[W * H], BareRelief = (bool[])bare.Emblem.Clone(), Shape = shape };
                if (full.BorderColor.HasValue) made.Border = Tone(full.BorderColor.Value);
                int[] mark = new int[W * H];
                int x0 = W, y0 = H, x1 = -1, y1 = -1;
                for (int i = 0; i < mark.Length; i++)
                {
                    made.Bare[i] = Tone(bare.Rgb[i]);
                    if (full.Rgb[i] == bare.Rgb[i] && full.Emblem[i] == bare.Emblem[i])
                    {
                        mark[i] = None;
                        continue;
                    }
                    mark[i] = Tone(full.Rgb[i]);
                    x0 = Math.Min(x0, i % W);
                    x1 = Math.Max(x1, i % W);
                    y0 = Math.Min(y0, i / W);
                    y1 = Math.Max(y1, i / W);
                }
                made.Mark = Crop(mark, full.Emblem, W, H, R, true);
                made.X = (x0 + x1 + 1) / 2.0 / R;
                made.Y = (y0 + y1 + 1) / 2.0 / R;
            }
            return Origins[key] = made;
        }
    }

    // 拿一面旗起手：自制的照抄；照规则生成的，旗面照旧，主纹成了可以拖动、换色、删掉的一件
    public static FlagDesign From(FlagSpec spec)
    {
        if (spec?.Custom != null) return spec.Custom.Copy();
        FlagDesign design = new() { a = 0x8A1E1A, b = 0x1E1F24, c = 0xD6CFBC, trimColor = 0xC8A04A };
        if (spec == null || !FlagForge.Supports(spec.Civ)) return design;
        FlagEntry origin = new()
        {
            civ = spec.Civ, stage = (int)spec.Stage, realm = spec.Realm, dynasty = spec.Dynasty, name = spec.Name, ideology = spec.Ideology,
            virtue = spec.Virtue, shift = spec.Shift, charge = spec.Charge, colorA = spec.A, colorB = spec.B, colorC = spec.C, colorD = spec.D,
        };
        Layers own = LayersOf(origin);
        if (own == null) return design;
        design.origin = origin;
        design.layout = "origin";
        design.shape = own.Shape.ToString();
        // 换成别的分割时用的颜色：本旗用得最多的三色
        Dictionary<int, int> tally = new();
        foreach (int c in own.Bare)
        {
            tally.TryGetValue(c, out int n);
            tally[c] = n + 1;
        }
        List<KeyValuePair<int, int>> order = new(tally);
        order.Sort((left, right) => right.Value != left.Value ? right.Value.CompareTo(left.Value) : left.Key.CompareTo(right.Key));
        design.a = order[0].Key;
        if (order.Count > 1) design.b = order[1].Key;
        else if (own.Mark != null) design.b = own.Mark.Own;
        if (order.Count > 2) design.c = order[2].Key;
        if (own.Border.HasValue) design.trimColor = own.Border.Value;
        if (own.Mark != null)
            design.items.Add(new FlagItem { kind = FlagItem.Origin, x = (float)own.X, y = (float)own.Y, size = (float)(own.Mark.Unit / R), color = -1, back = design.b });
        return design;
    }

    // ───────── 成图 ─────────
    private static bool[] MaskOf(FlagFinish.Shape shape)
    {
        if (shape == FlagFinish.Shape.Plain) return null;
        FlagArt m = new(0);
        switch (shape)
        {
            case FlagFinish.Shape.Swallowtail: m.Poly(FlagArt.Pts(0, 0, AW, 0, AW - 12, AH / 2.0, AW, AH, 0, AH), 1); break;
            case FlagFinish.Shape.Pennant: m.Poly(FlagArt.Pts(0, 0, AW, AH / 2.0, 0, AH), 1); break;
            case FlagFinish.Shape.Gonfanon:
                m.Rect(0, 0, AW, AH * 0.62, 1);
                for (int i = 0; i < 4; i++) m.Poly(FlagArt.Pts(i * 15 + 0.6, AH * 0.6, i * 15 + 14.4, AH * 0.6, i * 15 + 7.5, AH), 1);
                break;
            case FlagFinish.Shape.Vexillum: 
                m.Rect(AW * 0.12, 0, AW * 0.88, BarHigh, 1);
                m.Rect(AW * 0.18, BarHigh, AW * 0.82, FringeTop, 1);
                for (double x = AW * 0.18 + 0.3; x < AW * 0.82 - 1; x += 2) m.Rect(x, FringeTop, x + 1, AH - 0.6, 1);
                break;
            case FlagFinish.Shape.Arched:
                m.Rect(0, 0, AW - 4, AH, 1);
                for (int i = 0; i < 5; i++) m.Ellipse(AW - 4, i * 8 + 4, 4, 4, 1);
                break;
        }
        bool[] mask = new bool[FaceW * FaceH];
        for (int y = 0; y < FaceH; y++)
            for (int x = 0; x < FaceW; x++)
                mask[y * FaceW + x] = m.Canvas.Rgb[(int)((y + 0.5) * H / FaceH) * W + (int)((x + 0.5) * W / FaceW)] == 1;
        return mask;
    }

    private static FlagImage Finish(FlagCanvas canvas, FlagFinish.Shape shape)
    {
        bool[] mask = MaskOf(shape), raised = new bool[FaceW * FaceH];
        double[] rgb = new double[raised.Length * 3];
        for (int y = 0; y < FaceH; y++)
        {
            int sy0 = y * H / FaceH, sy1 = (y + 1) * H / FaceH;
            for (int x = 0; x < FaceW; x++)
            {
                int sx0 = x * W / FaceW, sx1 = (x + 1) * W / FaceW, at = y * FaceW + x, marks = 0, count = 0;
                long r = 0, g = 0, b = 0;
                for (int sy = sy0; sy < sy1; sy++)
                    for (int sx = sx0; sx < sx1; sx++)
                    {
                        int c = canvas.Rgb[sy * W + sx];
                        r += (c >> 16) & 0xFF;
                        g += (c >> 8) & 0xFF;
                        b += c & 0xFF;
                        if (canvas.Emblem[sy * W + sx]) marks++;
                        count++;
                    }
                rgb[at * 3] = r / (double)count;
                rgb[at * 3 + 1] = g / (double)count;
                rgb[at * 3 + 2] = b / (double)count;
                raised[at] = marks * 255 > 110 * count && (mask == null || mask[at]);
            }
        }
        const int size = FlagFinish.Canvas;
        FlagImage img = new(size, size) { Fine = true };
        bool Raised(int x, int y) => x >= 0 && y >= 0 && x < FaceW && y < FaceH && raised[y * FaceW + x];
        bool Cloth(int x, int y) => x >= 0 && y >= 0 && x < FaceW && y < FaceH && (mask == null || mask[y * FaceW + x]);
        bool Framed(int x, int y) => Cloth(x - 1, y) || Cloth(x + 1, y) || Cloth(x, y - 1) || Cloth(x, y + 1) ||
                                     mask == null && x >= -1 && y >= -1 && x <= FaceW && y <= FaceH;
        for (int y = -1; y <= FaceH + 1; y++)
            for (int x = -1; x <= FaceW + 1; x++)
            {
                int to = ((y + FaceY) * size + x + FaceX) * 4;
                if (!Cloth(x, y))
                {
                    if (Framed(x, y))
                    {
                        img.Rgba[to] = Outline >> 16 & 0xFF;
                        img.Rgba[to + 1] = Outline >> 8 & 0xFF;
                        img.Rgba[to + 2] = Outline & 0xFF;
                        img.Rgba[to + 3] = 255;
                    }
                    else if (Cloth(x - 1, y - 1) || Framed(x - 1, y - 1)) img.Rgba[to + 3] = 90;
                    continue;
                }
                double mul = 1, add = 0;
                if (Raised(x, y))
                {
                    if (!Raised(x, y - 1) || !Raised(x - 1, y)) (mul, add) = (1.12, 8);
                    else if (!Raised(x, y + 1) || !Raised(x + 1, y)) mul = 0.8;
                }
                else if (Raised(x - 1, y - 1)) mul = 0.78;
                int at = (y * FaceW + x) * 3;
                for (int part = 0; part < 3; part++) img.Rgba[to + part] = (byte)Math.Max(0, Math.Min(255, rgb[at + part] * mul + add));
                img.Rgba[to + 3] = 255;
            }
        return img;
    }

    // ───────── 小样(窗口里的格子) ─────────
    public static FlagImage Thumb(FlagDesign design, FlagItem item, string name, int size)
    {
        Piece piece = PieceOf(design, item, name);
        if (piece == null) return null;
        FlagImage img = new(size, size);
        int ink = item.color < 0 ? piece.Own : item.color, dark = Shade(ink, 0.36);
        double k = Math.Max(piece.Wide, piece.High) / (double)size, ox = (piece.Wide - size * k) / 2, oy = (piece.High - size * k) / 2;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int r = 0, g = 0, b = 0, hits = 0;
                for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 4; i++)
                    {
                        int px = (int)Math.Floor(ox + (x + (i + 0.5) / 4) * k), py = (int)Math.Floor(oy + (y + (j + 0.5) / 4) * k);
                        if ((uint)px >= piece.Wide || (uint)py >= piece.High) continue;
                        byte code = piece.Code[py * piece.Wide + px];
                        if (code == 0) continue;
                        int c = code == 1 ? ink : code == 2 ? dark : piece.Fixed[code - 3];
                        r += (c >> 16) & 0xFF;
                        g += (c >> 8) & 0xFF;
                        b += c & 0xFF;
                        hits++;
                    }
                if (hits == 0) continue;
                int to = (y * size + x) * 4;
                img.Rgba[to] = (byte)(r / hits);
                img.Rgba[to + 1] = (byte)(g / hits);
                img.Rgba[to + 2] = (byte)(b / hits);
                img.Rgba[to + 3] = (byte)(hits * 255 / 16);
            }
        return img;
    }

    // 旗面分割、花边的小样：48×32
    public static FlagImage FieldThumb(FlagDesign design, string layout, string trim)
    {
        FlagArt f = new(design.a);
        if (layout == "origin" && design.origin != null && LayersOf(design.origin) is { } own) Array.Copy(own.Bare, f.Canvas.Rgb, own.Bare.Length);
        else PaintField(f, layout, design.a, design.b, design.c);
        Trim(f, trim, design.trimColor);
        const int wide = 48, high = 32;
        FlagImage img = new(wide, high);
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide; x++)
            {
                int r = 0, g = 0, b = 0, n = 0;
                for (int sy = y * H / high; sy < (y + 1) * H / high; sy += 2)
                    for (int sx = x * W / wide; sx < (x + 1) * W / wide; sx += 2)
                    {
                        int c = f.Canvas.Rgb[sy * W + sx];
                        r += (c >> 16) & 0xFF;
                        g += (c >> 8) & 0xFF;
                        b += c & 0xFF;
                        n++;
                    }
                int to = (y * wide + x) * 4;
                img.Rgba[to] = (byte)(r / n);
                img.Rgba[to + 1] = (byte)(g / n);
                img.Rgba[to + 2] = (byte)(b / n);
                img.Rgba[to + 3] = 255;
            }
        return img;
    }
}
