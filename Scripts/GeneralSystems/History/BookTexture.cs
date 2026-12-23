using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 封皮质感：布纹、皮纹、木纹、树皮，逐像素算出明暗，均匀铺满，不带光影。远看是素面，近看分得出材质。
// 明暗归到三十来级，PNG 才压得小。纯计算，不碰 Unity；同一部书每回一样
public static class BookTexture
{
    // 皮纹算起来重：只算一块，四方接得上，再铺开
    private const int Tile = 600;

    public static void Fill(byte[] rgb, int width, int height, BookGrain grain, byte[] color, uint seed, int x0 = 0, int y0 = 0, int x1 = -1, int y1 = -1)
    {
        if (x1 < 0) x1 = width;
        if (y1 < 0) y1 = height;
        var noise = new Noise(seed);
        float[] tile = grain switch
        {
            BookGrain.Leather => Leather(noise, 11, 0.20f, 0f),
            BookGrain.Hide => Leather(noise, 15, 0.22f, 0.10f),
            _ => null
        };
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                float tone = tile != null ? tile[y % Tile * Tile + x % Tile] : grain switch
                {
                    BookGrain.Wood => Wood(noise, x, y),
                    BookGrain.Fibre => Fibre(noise, x, y),
                    BookGrain.Birch => Birch(noise, x, y),
                    _ => Cloth(noise, x, y)
                };
                tone = 1f + (float)Math.Round(tone * 40f) / 40f;
                int at = (y * width + x) * 3;
                for (int c = 0; c < 3; c++)
                {
                    float value = color[c] * tone + 0.5f;
                    rgb[at + c] = (byte)(value < 0f ? 0f : value > 255f ? 255f : value);
                }
            }
    }

    // 经纬交错：线身亮、线缝暗，每根线深浅略有不同，线上偶有粗细
    private static float Cloth(Noise noise, int x, int y)
    {
        const int p = 6;
        int cx = x / p, cy = y / p;
        bool over = (cx + cy) % 2 == 0;
        float u = ((over ? x : y) % p + 0.5f) / p * 2f - 1f;
        float thread = over ? noise.At(cx, 7, 1) : noise.At(7, cy, 2);
        float slub = over ? noise.Smooth(x / (float)p, y / 60f, 3) : noise.Smooth(x / 60f, y / (float)p, 4);
        return (0.33f - u * u) * 0.24f + (thread - 0.5f) * 0.13f + (slub - 0.5f) * 0.20f;
    }

    // 皮粒：最近两粒的远近之差小的地方是细沟
    private static float[] Leather(Noise noise, int cell, float depth, float streak)
    {
        int n = Tile / cell;
        float size = Tile / (float)n;
        var px = new float[n * n];
        var py = new float[n * n];
        var shade = new float[n * n];
        for (int i = 0; i < n * n; i++)
        {
            px[i] = noise.At(i, 0, 11);
            py[i] = noise.At(i, 0, 12);
            shade[i] = noise.At(i, 0, 13) - 0.5f;
        }
        var tone = new float[Tile * Tile];
        double sum = 0d;
        for (int y = 0; y < Tile; y++)
            for (int x = 0; x < Tile; x++)
            {
                float gx = x / size, gy = y / size;
                int ix = (int)gx, iy = (int)gy, near = 0;
                float first = 9f, second = 9f;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int k = (iy + dy + n) % n * n + (ix + dx + n) % n;
                        float ax = ix + dx + px[k] - gx, ay = iy + dy + py[k] - gy, far = ax * ax + ay * ay;
                        if (far < first)
                        {
                            second = first;
                            first = far;
                            near = k;
                        }
                        else if (far < second) second = far;
                    }
                float edge = Math.Min(1f, ((float)Math.Sqrt(second) - (float)Math.Sqrt(first)) / 0.34f);
                float value = edge * edge * (3f - 2f * edge) * depth + shade[near] * 0.10f + (noise.Smooth(x / 5f, y / 5f, 14, Tile / 5) - 0.5f) * 0.07f;
                if (streak > 0f) value += (noise.Smooth(x / 30f, y / 10f, 15, Tile / 30, Tile / 10) - 0.5f) * streak;
                tone[y * Tile + x] = value;
                sum += value;
            }
        float mean = (float)(sum / tone.Length);
        for (int i = 0; i < tone.Length; i++) tone[i] -= mean;
        return tone;
    }

    // 直木纹：竖丝、色带、短棕眼，微微偏斜
    private static float Wood(Noise noise, int x, int y)
    {
        float along = x + (noise.Smooth(x / 700f, y / 900f, 21) - 0.5f) * 70f + (noise.Smooth(x / 400f, y / 320f, 22) - 0.5f) * 10f + 100f;
        float pore = Math.Min(0f, noise.Smooth(x / 3f, y / 46f, 25) - 0.28f);
        return (noise.Smooth(along / 5f, 0.5f, 23) - 0.5f) * 0.15f + (noise.Smooth(along / 22f, 0.5f, 24) - 0.5f) * 0.13f + pore * 0.6f + 0.02f;
    }

    // 树皮纸：横竖长短的纤维
    private static float Fibre(Noise noise, int x, int y) =>
        (noise.Smooth(x / 3f, y / 36f, 31) - 0.5f) * 0.14f + (noise.Smooth(x / 44f, y / 3f, 32) - 0.5f) * 0.16f + (noise.Smooth(x / 9f, y / 9f, 33) - 0.5f) * 0.08f;

    // 桦皮：淡横纹，疏疏几道深色皮孔
    private static float Birch(Noise noise, int x, int y)
    {
        float tone = (noise.Smooth(x / 90f, y / 4f, 41) - 0.5f) * 0.09f + (noise.Smooth(x / 7f, y / 7f, 42) - 0.5f) * 0.05f;
        // 每格至多一道皮孔
        int cx = x / 150, cy = y / 34;
        if (noise.At(cx, cy, 43) > 0.55f) return tone;
        float half = 14f + noise.At(cx, cy, 44) * 44f, mx = cx * 150 + 62f + noise.At(cx, cy, 45) * 26f, my = cy * 34 + 8f + noise.At(cx, cy, 46) * 18f;
        float ax = (x - mx) / half, ay = (y - my) / 2.6f, inside = 1f - ax * ax - ay * ay;
        return inside > 0f ? tone - 0.30f * Math.Min(1f, inside * 1.6f) : tone;
    }

    // 格点噪声：按坐标直接取，不留状态
    private readonly struct Noise
    {
        private readonly uint _seed;
        public Noise(uint seed) => _seed = seed;

        public float At(int x, int y, int layer)
        {
            unchecked
            {
                uint h = _seed ^ (uint)x * 374761393u ^ (uint)y * 668265263u ^ (uint)layer * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h = (h ^ (h >> 15)) * 2654435761u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216f;
            }
        }

        // wrapX、wrapY：几格一循环(0 = 不循环)
        public float Smooth(float x, float y, int layer, int wrapX = 0, int wrapY = 0)
        {
            if (wrapX > 0 && wrapY == 0) wrapY = wrapX;
            int ix = (int)x, iy = (int)y;
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int nx = ix + 1, ny = iy + 1;
            if (wrapX > 0)
            {
                ix %= wrapX;
                nx %= wrapX;
                iy %= wrapY;
                ny %= wrapY;
            }
            return (At(ix, iy, layer) * (1f - fx) + At(nx, iy, layer) * fx) * (1f - fy) + (At(ix, ny, layer) * (1f - fx) + At(nx, ny, layer) * fx) * fy;
        }
    }
}
