using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 与 Python random.Random(整数种子) 逐位一致的梅森旋转：国旗规则从 Tools/IconForge 的 Python 样品逐行搬来，
// 同一种子在两边抽到同一面旗，样品图就是游戏里的样子(对拍见 Tools/IconForge/flagkit_bake.py 旁的说明)。
// 只搬了规则里用到的：random、choice、randint、randrange、uniform、shuffle。
public sealed class PyRandom
{
    private readonly uint[] mt = new uint[624];
    private int index = 625;

    public PyRandom(long seed)
    {
        ulong n = (ulong)Math.Abs(seed);
        List<uint> key = new();
        do
        {
            key.Add((uint)(n & 0xFFFFFFFF));
            n >>= 32;
        } while (n != 0);
        InitByArray(key.ToArray());
    }

    private void InitGenrand(uint s)
    {
        mt[0] = s;
        for (int i = 1; i < 624; i++)
            mt[i] = 1812433253u * (mt[i - 1] ^ (mt[i - 1] >> 30)) + (uint)i;
        index = 624;
    }

    private void InitByArray(uint[] key)
    {
        InitGenrand(19650218u);
        int i = 1, j = 0;
        for (int k = Math.Max(624, key.Length); k > 0; k--)
        {
            mt[i] = (mt[i] ^ ((mt[i - 1] ^ (mt[i - 1] >> 30)) * 1664525u)) + key[j] + (uint)j;
            i++; j++;
            if (i >= 624) { mt[0] = mt[623]; i = 1; }
            if (j >= key.Length) j = 0;
        }
        for (int k = 623; k > 0; k--)
        {
            mt[i] = (mt[i] ^ ((mt[i - 1] ^ (mt[i - 1] >> 30)) * 1566083941u)) - (uint)i;
            i++;
            if (i >= 624) { mt[0] = mt[623]; i = 1; }
        }
        mt[0] = 0x80000000u;
    }

    private uint Next32()
    {
        if (index >= 624)
        {
            for (int k = 0; k < 624; k++)
            {
                uint y = (mt[k] & 0x80000000u) | (mt[(k + 1) % 624] & 0x7FFFFFFFu);
                mt[k] = mt[(k + 397) % 624] ^ (y >> 1) ^ ((y & 1u) != 0 ? 0x9908B0DFu : 0u);
            }
            index = 0;
        }
        uint v = mt[index++];
        v ^= v >> 11;
        v ^= (v << 7) & 0x9D2C5680u;
        v ^= (v << 15) & 0xEFC60000u;
        v ^= v >> 18;
        return v;
    }

    public double Random()
    {
        uint a = Next32() >> 5, b = Next32() >> 6;
        return (a * 67108864.0 + b) * (1.0 / 9007199254740992.0);
    }

    private ulong GetRandBits(int k)
    {
        if (k <= 32) return Next32() >> (32 - k);
        ulong lo = Next32(), hi = Next32() >> (64 - k);
        return (hi << 32) | lo;
    }

    private static int BitLength(long n)
    {
        int bits = 0;
        while (n > 0) { bits++; n >>= 1; }
        return bits;
    }

    // Python 的 _randbelow：按位数取随机数，超出就重取
    public long Below(long n)
    {
        if (n <= 0) return 0;
        int k = BitLength(n);
        ulong r = GetRandBits(k);
        while ((long)r >= n) r = GetRandBits(k);
        return (long)r;
    }

    public int RandRange(int n) => (int)Below(n);
    public long RandRange(long n) => Below(n);
    public int RandInt(int a, int b) => a + (int)Below(b - a + 1);
    public double Uniform(double a, double b) => a + (b - a) * Random();
    public T Choice<T>(IReadOnlyList<T> seq) => seq[(int)Below(seq.Count)];

    public void Shuffle<T>(IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = (int)Below(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // Python 的 sum(map(ord, s))：理念名逐字相加当种子偏移
    public static int OrdSum(string s)
    {
        int sum = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length)
            {
                sum += char.ConvertToUtf32(s[i], s[i + 1]);
                i++;
            }
            else sum += s[i];
        }
        return sum;
    }
}
