using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册里的舆图(用户 2026-12-24 "还有地图""当朝的势力图, 天下形势")：旧纸设色——各国淡彩、界内贴边晕染，海画水纹，江河青灰，本朝朱界。
// 收逐格地形与逐区块归属(由 BookPlateSource 抄来)，算出像素；山形画成矢量压在上面(见 Peaks)。纯计算，不碰 Unity
public sealed class BookAtlas
{
    public const byte Land = 0, Water = 1, Mountain = 2;
    public const int Zone = 8;
    private const short Nobody = -1;

    public readonly int Width, Height, ZonesX, ZonesY;
    // 行自下而上，同世界坐标
    public readonly byte[] Ground;
    public readonly short[] Owner, Province;
    private byte[] _sea, _river, _seaCalm, _riverCalm;
    private bool[] _open;

    // 取景：左、上、宽、高(格；上为大 y)
    public struct View
    {
        public float Left, Top, Width, Height;
    }

    public BookAtlas(int width, int height, byte[] ground, short[] owner, short[] province)
    {
        Width = width;
        Height = height;
        ZonesX = width / Zone;
        ZonesY = height / Zone;
        Ground = ground;
        Owner = owner;
        Province = province;
    }

    // ───────── 取景 ─────────
    public View Whole => new() { Left = 0f, Top = Height, Width = Width, Height = Height };

    // 同一片地形、另一份归属(历朝疆域)：海与江河不用重算
    public BookAtlas With(short[] owner)
    {
        Survey();
        return new BookAtlas(Width, Height, Ground, owner, Province) { _sea = _sea, _river = _river, _seaCalm = _seaCalm, _riverCalm = _riverCalm };
    }

    // 框住一国，四周留边；太扁太窄的放宽到 minAspect～maxAspect(高比宽)，不出图
    public View Around(int owner, float minAspect, float maxAspect)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = 0; y < ZonesY; y++)
            for (int x = 0; x < ZonesX; x++)
                if (Owner[y * ZonesX + x] == owner)
                {
                    x0 = Math.Min(x0, x);
                    x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y);
                    y1 = Math.Max(y1, y);
                }
        if (x1 < 0) return Whole;
        float w = (x1 - x0 + 1) * Zone, h = (y1 - y0 + 1) * Zone, cx = (x0 + x1 + 1) * Zone / 2f, cy = (y0 + y1 + 1) * Zone / 2f;
        float pad = Zone * 2f + Math.Max(w, h) * 0.06f;
        w = Math.Max(w + pad * 2f, Zone * 14f);
        h = Math.Max(h + pad * 2f, Zone * 14f);
        if (h < w * minAspect) h = w * minAspect;
        if (h > w * maxAspect) w = h / maxAspect;
        w = Math.Min(w, Width);
        h = Math.Min(h, Height);
        float left = Math.Max(0f, Math.Min(Width - w, cx - w / 2f)), bottom = Math.Max(0f, Math.Min(Height - h, cy - h / 2f));
        return new View { Left = left, Top = bottom + h, Width = w, Height = h };
    }

    // 一国在取景里有几个区块，写国名的地方(离重心最近的本国区块)；不在取景里的 count 为 0
    public (int count, float x, float y) Seat(int owner, View view)
    {
        double sx = 0, sy = 0;
        int count = 0;
        var own = new List<(float x, float y)>();
        for (int y = 0; y < ZonesY; y++)
            for (int x = 0; x < ZonesX; x++)
            {
                if (Owner[y * ZonesX + x] != owner) continue;
                float px = (x + 0.5f) * Zone, py = (y + 0.5f) * Zone;
                if (px < view.Left || px > view.Left + view.Width || py > view.Top || py < view.Top - view.Height) continue;
                own.Add((px, py));
                sx += px;
                sy += py;
                count++;
            }
        if (count == 0) return (0, 0f, 0f);
        double mx = sx / count, my = sy / count, best = double.MaxValue;
        (float x, float y) seat = own[0];
        foreach ((float x, float y) at in own)
        {
            double far = (at.x - mx) * (at.x - mx) + (at.y - my) * (at.y - my);
            if (far >= best) continue;
            best = far;
            seat = at;
        }
        return (count, seat.x, seat.y);
    }

    // ───────── 设色 ─────────
    private static readonly float[] Paper = { 243, 233, 208 }, SeaColor = { 205, 214, 208 }, SeaDeep = { 140, 160, 160 };
    private static readonly byte[] Wave = { 166, 182, 180 }, RiverInk = { 128, 156, 164 }, Coast = { 92, 84, 70 }, Border = { 104, 84, 64 }, ProvinceInk = { 168, 112, 92 };
    private static readonly float[][] Washes =
    {
        new float[] { 196, 205, 196 }, new float[] { 214, 200, 160 }, new float[] { 186, 197, 208 }, new float[] { 206, 190, 184 },
        new float[] { 198, 204, 170 }, new float[] { 190, 186, 204 }, new float[] { 218, 190, 150 }, new float[] { 176, 200, 196 }
    };

    // 相邻的国不同色
    private int[] Tints(int owners)
    {
        var near = new HashSet<int>[owners];
        for (int i = 0; i < owners; i++) near[i] = new HashSet<int>();
        for (int y = 0; y < ZonesY; y++)
            for (int x = 0; x < ZonesX; x++)
            {
                int a = Owner[y * ZonesX + x];
                if (a < 0) continue;
                for (int step = 1; step <= 3; step++)
                {
                    int right = x + step < ZonesX ? Owner[y * ZonesX + x + step] : Nobody, up = y + step < ZonesY ? Owner[(y + step) * ZonesX + x] : Nobody;
                    foreach (int b in new[] { right, up })
                        if (b >= 0 && b != a)
                        {
                            near[a].Add(b);
                            near[b].Add(a);
                        }
                }
            }
        var tints = new int[owners];
        for (int i = 0; i < owners; i++) tints[i] = -1;
        for (int i = 0; i < owners; i++)
        {
            int pick = (i * 5 + 2) % Washes.Length;
            for (int k = 0; k < Washes.Length; k++)
            {
                int tint = (i * 5 + 2 + k) % Washes.Length;
                bool taken = false;
                foreach (int other in near[i]) taken |= tints[other] == tint;
                if (taken) continue;
                pick = tint;
                break;
            }
            tints[i] = pick;
        }
        return tints;
    }

    // colors：各主的颜色由外头指定(历朝疆域分仍有、新得、失去)，不给就自己挑不撞的淡彩
    // 画一张：outW 像素宽，unit = 一个版面单位合几像素(线粗、水纹照它)。返回 PNG
    public byte[] Paint(View view, int outW, float unit, int self, int owners, bool provinces, BookStyle style, float[][] colors = null)
    {
        Survey();
        int w = outW, h = Math.Max(1, (int)Math.Round(outW * view.Height / view.Width));
        var own = new short[w * h];
        var part = provinces ? new short[w * h] : null;
        var wet = new byte[w * h];
        Lattice across = Lattice.Of(w, x => view.Left + (x + 0.5f) * view.Width / w, 1f, Width), down = Lattice.Of(h, y => view.Top - (y + 0.5f) * view.Height / h, 1f, Height);
        Lattice wide = Lattice.Of(w, x => view.Left + (x + 0.5f) * view.Width / w, Zone, ZonesX), tall = Lattice.Of(h, y => view.Top - (y + 0.5f) * view.Height / h, Zone, ZonesY);
        var who = new short[9];
        var weight = new float[9];
        bool[] calmOwner = Calm(Owner), calmPart = provinces ? Calm(Province) : null;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int at = y * w + x;
                float sea = Share(_sea, _seaCalm, across, down, x, y);
                if (sea > 0.5f) wet[at] = 1;
                else if (Share(_river, _riverCalm, across, down, x, y) > 0.34f) wet[at] = 2;
                own[at] = Most(Owner, calmOwner, who, weight, wide, tall, x, y);
                if (provinces) part[at] = own[at] == self ? Most(Province, calmPart, who, weight, wide, tall, x, y) : Nobody;
            }

        // 界线
        const byte any = 1, mine = 2, coast = 4, inner = 8;
        var mark = new byte[w * h];
        int thick = Math.Max(1, (int)Math.Round(unit * 0.6f));
        void Edge(int a, int b, int far)
        {
            bool seaA = wet[a] == 1, seaB = wet[b] == 1;
            if (seaA != seaB)
            {
                if (far == 1)
                {
                    mark[a] |= coast;
                    mark[b] |= coast;
                }
                return;
            }
            if (seaA) return;
            if (own[a] != own[b])
            {
                byte kind = own[a] == self || own[b] == self ? mine : far == 1 ? any : (byte)0;
                mark[a] |= kind;
                mark[b] |= kind;
            }
            else if (provinces && own[a] == self && part[a] != part[b]) mark[a] |= inner;
        }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int far = 1; far <= thick; far++)
                {
                    int at = y * w + x;
                    if (x + far < w) Edge(at, at + far, far);
                    if (y + far < h) Edge(at, at + far * w, far);
                }

        // 贴边晕染：国界一圈浓、心里淡；岸边海水深
        var glow = new float[w * h];
        var shore = new float[w * h];
        for (int i = 0; i < glow.Length; i++)
        {
            if ((mark[i] & (any | mine)) != 0) glow[i] = 1f;
            if ((mark[i] & coast) != 0)
            {
                shore[i] = 1f;
                if (wet[i] != 1 && own[i] >= 0) glow[i] = 1f;
            }
        }
        int soft = Math.Max(2, (int)Math.Round(unit * 4f));
        Blur(glow, w, h, soft);
        Blur(shore, w, h, Math.Max(2, soft * 2 / 3));

        int[] tints = Tints(Math.Max(owners, 0));
        float[] mineColor = { style.Own[0], style.Own[1], style.Own[2] };
        var rgb = new byte[w * h * 3];
        float gap = 5.2f * unit, swing = 1.2f * unit, turn = 2.6f * unit, block = 16f * unit, line = Math.Max(0.5f, 0.28f * unit);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x, o = i * 3;
                byte[] ink = (mark[i] & coast) != 0 ? Coast : wet[i] == 2 ? RiverInk : (mark[i] & mine) != 0 ? style.OwnEdge : (mark[i] & any) != 0 ? Border : (mark[i] & inner) != 0 ? ProvinceInk : null;
                if (ink == null && wet[i] == 1)
                {
                    float phase = y + swing * (float)Math.Sin(x / turn) + ((int)(x / block) % 2) * gap / 2f;
                    phase = (phase % gap + gap) % gap;
                    if (Math.Abs(phase - gap / 2f) < line) ink = Wave;
                }
                if (ink != null && !(ink == Wave))
                {
                    rgb[o] = ink[0];
                    rgb[o + 1] = ink[1];
                    rgb[o + 2] = ink[2];
                    continue;
                }
                float[] color = wet[i] == 1 ? SeaColor : own[i] < 0 ? Paper : colors != null ? colors[own[i]] : own[i] == self ? mineColor : Washes[own[i] < tints.Length ? tints[own[i]] : 0];
                float near = Math.Min(1f, (wet[i] == 1 ? shore[i] : glow[i]) * 3.2f);
                for (int c = 0; c < 3; c++)
                {
                    float value;
                    if (wet[i] == 1)
                    {
                        value = ink != null ? ink[c] : color[c];
                        value += (SeaDeep[c] - value) * near * 0.5f;
                    }
                    else if (own[i] < 0) value = color[c];
                    else value = (color[c] * 0.5f + Paper[c] * 0.5f) * (1f - near) + color[c] * near * 0.97f;
                    rgb[o + c] = (byte)(value < 0f ? 0f : value > 255f ? 255f : value);
                }
            }
        return PngWriter.Encode(rgb, w, h, 3);
    }

    // 山形：山地密的地方点一座，三笔两皴。坐标换到版面(left、top 起，一格合 scale 单位)
    public string Peaks(View view, float left, float top, float scale)
    {
        Survey();
        const float gap = 12f;
        int cell = Math.Max(1, (int)Math.Round(gap / 2f / scale));
        var random = new Random(5);
        var last = new List<(float x, float y)>();
        var path = new StringBuilder();
        string N(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);
        for (int ty = (int)view.Top - cell; ty >= view.Top - view.Height; ty -= cell)
            for (int tx = (int)Math.Ceiling(view.Left); tx + cell <= view.Left + view.Width; tx += cell)
            {
                int high = 0, all = 0;
                for (int y = Math.Max(0, ty); y < Math.Min(Height, ty + cell); y++)
                    for (int x = tx; x < Math.Min(Width, tx + cell); x++)
                    {
                        all++;
                        if (Ground[y * Width + x] == Mountain) high++;
                    }
                if (all == 0 || high < all * 0.42f) continue;
                float px = left + (tx + cell / 2f - view.Left) * scale + (float)random.NextDouble() * 1.6f, py = top + (view.Top - ty - cell / 2f) * scale + (float)random.NextDouble() * 1.6f;
                // 不顶到图框
                if (px < left + 6f || px > left + view.Width * scale - 6f || py < top + 6f || py > top + view.Height * scale - 4f) continue;
                bool close = false;
                for (int i = Math.Max(0, last.Count - 160); i < last.Count && !close; i++) close = Math.Abs(last[i].x - px) < gap * 0.8f && Math.Abs(last[i].y - py) < gap * 0.5f;
                if (close) continue;
                last.Add((px, py));
                float k = 0.36f * (0.85f + (float)random.NextDouble() * 0.35f);
                path.Append($"M{N(px - 11 * k)} {N(py + 6 * k)}L{N(px - 4 * k)} {N(py - 6 * k)}L{N(px - k)} {N(py - k)}L{N(px + 4 * k)} {N(py - 11 * k)}L{N(px + 13 * k)} {N(py + 6 * k)}" +
                            $"M{N(px + 4 * k)} {N(py - 9 * k)}L{N(px + 5 * k)} {N(py + k)}M{N(px + 7 * k)} {N(py - 5 * k)}L{N(px + 8 * k)} {N(py + 3 * k)}");
            }
        return path.ToString();
    }

    // ───────── 取样 ─────────
    // 海与江河分开：能放下九格见方的水面算海，往外还原；余下的细水是江河
    private void Survey()
    {
        lock (_gate) if (_open == null) Measure();
    }

    private readonly object _gate = new();

    private void Measure()
    {
        if (_seaCalm == null) Waters();
        // 没主又多半是海的区块不参与分界(不然海边的陆地被"没主"啃掉一圈)
        var open = new bool[ZonesX * ZonesY];
        for (int zy = 0; zy < ZonesY; zy++)
            for (int zx = 0; zx < ZonesX; zx++)
            {
                int at = zy * ZonesX + zx, sea = 0;
                if (Owner[at] >= 0) continue;
                for (int y = 0; y < Zone; y++)
                    for (int x = 0; x < Zone; x++) sea += _sea[(zy * Zone + y) * Width + zx * Zone + x];
                open[at] = sea > Zone * Zone / 4;
            }
        _open = open;
    }

    private void Waters()
    {
        var water = new bool[Width * Height];
        for (int i = 0; i < water.Length; i++) water[i] = Ground[i] == Water;
        bool[] broad = Morph(Morph(water, 4, false), 7, true);
        _sea = new byte[water.Length];
        _river = new byte[water.Length];
        for (int i = 0; i < water.Length; i++)
        {
            if (!water[i]) continue;
            if (broad[i]) _sea[i] = 1;
            else _river[i] = 1;
        }
        _seaCalm = Even(_sea);
        _riverCalm = Even(_river);
    }

    // 九格一样的格子：取样时不用细算
    private byte[] Even(byte[] grid)
    {
        var even = new byte[grid.Length];
        for (int y = 1; y < Height - 1; y++)
            for (int x = 1; x < Width - 1; x++)
            {
                int at = y * Width + x, sum = grid[at - Width - 1] + grid[at - Width] + grid[at - Width + 1] + grid[at - 1] + grid[at] + grid[at + 1] + grid[at + Width - 1] + grid[at + Width] + grid[at + Width + 1];
                if (sum is 0 or 9) even[at] = 1;
            }
        return even;
    }

    // 方窗腐蚀(grow 假)或膨胀(真)，横竖各扫一遍；图外当水
    private bool[] Morph(bool[] from, int radius, bool grow)
    {
        bool[] Sweep(bool[] input, int count, int length, Func<int, int, int> index)
        {
            var output = new bool[input.Length];
            for (int line = 0; line < count; line++)
            {
                int hits = 0, span = 2 * radius + 1;
                bool Hit(int i) => i < 0 || i >= length ? !grow : input[index(line, i)];
                for (int i = -radius; i <= radius; i++) hits += Hit(i) ? 1 : 0;
                for (int i = 0; i < length; i++)
                {
                    output[index(line, i)] = grow ? hits > 0 : hits == span;
                    hits += (Hit(i + radius + 1) ? 1 : 0) - (Hit(i - radius) ? 1 : 0);
                }
            }
            return output;
        }
        return Sweep(Sweep(from, Height, Width, (line, i) => line * Width + i), Width, Height, (line, i) => i * Width + line);
    }

    // 每个像素落在哪一格、与左右邻格各占多少(二次样条：界线圆滑不起角)
    private sealed class Lattice
    {
        public int[] At;
        public float[] Low, Mid, High;
        public int Most;

        public static Lattice Of(int count, Func<int, float> place, float cell, int most)
        {
            var made = new Lattice { At = new int[count], Low = new float[count], Mid = new float[count], High = new float[count], Most = most - 1 };
            for (int i = 0; i < count; i++)
            {
                float u = place(i) / cell - 0.5f;
                int at = (int)Math.Round(u);
                float f = u - at;
                made.At[i] = Math.Max(0, Math.Min(most - 1, at));
                made.Low[i] = 0.5f * (0.5f - f) * (0.5f - f);
                made.Mid[i] = 0.75f - f * f;
                made.High[i] = 0.5f * (0.5f + f) * (0.5f + f);
            }
            return made;
        }

        public float Weight(int i, int side) => side < 0 ? Low[i] : side > 0 ? High[i] : Mid[i];
        public int Cell(int i, int side) => Math.Max(0, Math.Min(Most, At[i] + side));
    }

    private float Share(byte[] grid, byte[] calm, Lattice across, Lattice down, int x, int y)
    {
        int middle = down.At[y] * Width + across.At[x];
        if (calm[middle] != 0) return grid[middle];
        float share = 0f;
        for (int dy = -1; dy <= 1; dy++)
        {
            int row = down.Cell(y, dy) * Width;
            float wy = down.Weight(y, dy);
            for (int dx = -1; dx <= 1; dx++)
                if (grid[row + across.Cell(x, dx)] != 0) share += wy * across.Weight(x, dx);
        }
        return share;
    }

    // 四周同主的区块不用细算
    private bool[] Calm(short[] grid)
    {
        var calm = new bool[grid.Length];
        for (int y = 0; y < ZonesY; y++)
            for (int x = 0; x < ZonesX; x++)
            {
                bool same = !_open[y * ZonesX + x];
                for (int dy = -1; dy <= 1 && same; dy++)
                    for (int dx = -1; dx <= 1 && same; dx++)
                    {
                        int nx = Math.Max(0, Math.Min(ZonesX - 1, x + dx)), ny = Math.Max(0, Math.Min(ZonesY - 1, y + dy));
                        same = grid[ny * ZonesX + nx] == grid[y * ZonesX + x];
                    }
                calm[y * ZonesX + x] = same;
            }
        return calm;
    }

    // who、weight：九格的临时账，由调用的那条线程自己带
    private short Most(short[] grid, bool[] calm, short[] who, float[] weight, Lattice wide, Lattice tall, int x, int y)
    {
        int middle = tall.At[y] * ZonesX + wide.At[x];
        if (calm[middle]) return grid[middle];
        int n = 0;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int at = tall.Cell(y, dy) * ZonesX + wide.Cell(x, dx);
                if (_open[at]) continue;
                float part = tall.Weight(y, dy) * wide.Weight(x, dx);
                short here = grid[at];
                int k = 0;
                while (k < n && who[k] != here) k++;
                if (k == n)
                {
                    who[n] = here;
                    weight[n++] = 0f;
                }
                weight[k] += part;
            }
        short best = Nobody;
        float top = 0f;
        for (int k = 0; k < n; k++)
            if (weight[k] > top)
            {
                top = weight[k];
                best = who[k];
            }
        return best;
    }

    // 方窗滑动平均两遍，近似高斯
    private static void Blur(float[] field, int w, int h, int radius)
    {
        var row = new float[Math.Max(w, h)];
        void Line(int start, int step, int length)
        {
            float sum = 0f, span = 2 * radius + 1;
            for (int i = 0; i < length; i++) row[i] = field[start + i * step];
            for (int i = 0; i < Math.Min(radius, length); i++) sum += row[i];
            for (int i = 0; i < length; i++)
            {
                if (i + radius < length) sum += row[i + radius];
                field[start + i * step] = sum / span;
                if (i - radius >= 0) sum -= row[i - radius];
            }
        }
        for (int pass = 0; pass < 2; pass++)
        {
            for (int y = 0; y < h; y++) Line(y * w, 1, w);
            for (int x = 0; x < w; x++) Line(x, w, h);
        }
    }
}
