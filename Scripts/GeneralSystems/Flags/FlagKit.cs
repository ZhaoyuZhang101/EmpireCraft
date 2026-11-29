using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 国旗素材：代码里画不出来的东西(纹章兽纹剪影与线条、旧图标剪影、小篆字、罗马字头)事先烘成一位遮罩，
// 存在 GameResources/flagkit/FlagKit.bin(Tools/IconForge/flagkit_bake.py 生成，格式见那里)。纯 C#，独立游戏核心也能用。
public sealed class FlagMask
{
    public int Width, Height;
    public bool[] Sil;
    public bool[] Lines;
}

public static class FlagKit
{
    public const int GlyphPx = 180;   // 文字遮罩按 180 像素字号成图
    private static Dictionary<string, FlagMask> masks;
    private static readonly HashSet<char> SealChars = new();
    public static string FilePath;         // 由加载方填(模组：模组目录/GameResources/flagkit/FlagKit.bin)

    public static bool Ready => Load() != null;

    public static FlagMask Get(string name)
    {
        Dictionary<string, FlagMask> all = Load();
        return all != null && all.TryGetValue(name, out FlagMask m) ? m : null;
    }

    public static bool HasSeal(char ch)
    {
        Load();
        return SealChars.Contains(ch);
    }

    private static Dictionary<string, FlagMask> Load()
    {
        if (masks != null) return masks;
        if (string.IsNullOrEmpty(FilePath) || !File.Exists(FilePath)) return null;
        try
        {
            masks = Parse(File.ReadAllBytes(FilePath));
        }
        catch (Exception)
        {
            masks = new Dictionary<string, FlagMask>();
        }
        foreach (string key in masks.Keys)
            if (key.StartsWith("seal:", StringComparison.Ordinal) && key.Length == 6) SealChars.Add(key[5]);
        return masks;
    }

    public static Dictionary<string, FlagMask> Parse(byte[] data)
    {
        Dictionary<string, FlagMask> result = new();
        int p = 0;
        if (data.Length < 8 || data[0] != 'F' || data[1] != 'K' || data[2] != 'I' || data[3] != 'T') return result;
        p = 4;
        int version = data[p] | (data[p + 1] << 8); p += 2;
        int count = data[p] | (data[p + 1] << 8); p += 2;
        if (version != 2) return result;
        for (int i = 0; i < count; i++)
        {
            int len = data[p++];
            string name = Encoding.UTF8.GetString(data, p, len); p += len;
            int kind = data[p++];
            int w = data[p] | (data[p + 1] << 8); p += 2;
            int h = data[p] | (data[p + 1] << 8); p += 2;
            FlagMask m = new() { Width = w, Height = h, Sil = Runs(data, ref p, w * h) };
            if (kind == 1) m.Lines = Runs(data, ref p, w * h);
            result[name] = m;
        }
        return result;
    }

    private static int VarInt(byte[] data, ref int p)
    {
        int v = 0, shift = 0;
        while (true)
        {
            byte b = data[p++];
            v |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) return v;
            shift += 7;
        }
    }

    private static bool[] Runs(byte[] data, ref int p, int size)
    {
        bool[] bits = new bool[size];
        int runs = VarInt(data, ref p), at = 0;
        bool on = false;
        for (int r = 0; r < runs; r++)
        {
            int n = VarInt(data, ref p);
            if (on)
                for (int k = 0; k < n && at + k < size; k++) bits[at + k] = true;
            at += n;
            on = !on;
        }
        return bits;
    }
}
