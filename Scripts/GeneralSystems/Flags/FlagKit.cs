using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 国旗素材：代码里画不出来的东西(纹章兽纹剪影与线条、旧图标剪影、小篆字、罗马字头)事先烘成一位遮罩，
// 存在 GameResources/flagkit/FlagKit.bin(Tools/IconForge/flagkit_bake.py 生成，格式见那里)。纯 C#，独立游戏核心也能用。
// 小篆补了全字库说文之后有三千多个字(2026-12-01)：读文件时只记各条在哪，用到哪条才解哪条(全解开要一百来兆)。
public sealed class FlagMask
{
    public int Width, Height;
    public bool[] Sil;
    public bool[] Lines;
}

public static class FlagKit
{
    public const int GlyphPx = 180;   // 文字遮罩按 180 像素字号成图
    private sealed class Entry
    {
        public int Kind, Width, Height, Offset;
        public FlagMask Mask;
    }

    private static Dictionary<string, Entry> entries;
    private static byte[] blob;
    private static readonly object Gate = new();
    private static readonly HashSet<char> SealChars = new();
    public static string FilePath;         // 由加载方填(模组：模组目录/GameResources/flagkit/FlagKit.bin)

    public static bool Ready => Load() != null;

    public static FlagMask Get(string name)
    {
        Dictionary<string, Entry> all = Load();
        if (all == null || !all.TryGetValue(name, out Entry entry)) return null;
        lock (Gate)
        {
            if (entry.Mask != null) return entry.Mask;
            int p = entry.Offset;
            FlagMask mask = new() { Width = entry.Width, Height = entry.Height, Sil = Runs(blob, ref p, entry.Width * entry.Height) };
            if (entry.Kind == 1) mask.Lines = Runs(blob, ref p, entry.Width * entry.Height);
            return entry.Mask = mask;
        }
    }

    public static bool HasSeal(char ch)
    {
        Load();
        return SealChars.Contains(ch);
    }

    private static Dictionary<string, Entry> Load()
    {
        if (entries != null) return entries;
        if (string.IsNullOrEmpty(FilePath) || !File.Exists(FilePath)) return null;
        lock (Gate)
        {
            if (entries != null) return entries;
            Dictionary<string, Entry> found;
            try
            {
                blob = File.ReadAllBytes(FilePath);
                found = Index(blob);
            }
            catch (Exception)
            {
                found = new Dictionary<string, Entry>();
            }
            foreach (string key in found.Keys)
                if (key.StartsWith("seal:", StringComparison.Ordinal) && key.Length == 6) SealChars.Add(key[5]);
            entries = found;
        }
        return entries;
    }

    // 各条的名字、大小、行程从哪个字节起(行程只跳过不解)
    private static Dictionary<string, Entry> Index(byte[] data)
    {
        Dictionary<string, Entry> result = new();
        if (data.Length < 8 || data[0] != 'F' || data[1] != 'K' || data[2] != 'I' || data[3] != 'T') return result;
        int p = 4;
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
            result[name] = new Entry { Kind = kind, Width = w, Height = h, Offset = p };
            Skip(data, ref p);
            if (kind == 1) Skip(data, ref p);
        }
        return result;
    }

    private static void Skip(byte[] data, ref int p)
    {
        int runs = VarInt(data, ref p);
        for (int r = 0; r < runs; r++) VarInt(data, ref p);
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
