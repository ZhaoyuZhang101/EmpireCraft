using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.Terminal;

// 手机上挂国旗(用户 2026-12-08 "手机端也要显示出国旗啊，不然我国旗元素不白做了")：
// 主线程备状态时遇到哪国就给哪国一个旗号(国编号-旗参数的哈希)，按旗号画成 PNG 存着；网络线程只从存着的里取。
// 换王朝、改政体、换理念旗参数一变，旗号就变，手机按新地址重取，所以旧图可以让手机长存。
// 一秒至多花 FlagBudgetMs 毫秒画新旗，没轮上的这一回不给旗号(手机挂国家颜色的方块)，下一回再画。
public static partial class TerminalHost
{
    private const int FlagBudgetMs = 40, MaxFlagPngs = 1500;
    private static readonly ConcurrentDictionary<string, byte[]> FlagPngs = new();
    // 主线程用：国编号 → (旗参数键, 旗号)
    private static readonly Dictionary<long, (string key, string tag)> FlagTags = new();
    private static long _flagWindow;
    private const long FlagRetrySeconds = 20;
    private static readonly Dictionary<long, long> FlagRetryAt = new();
    private static long _flagSpentTicks;

    // 这国国旗的旗号；还没画好或这国不挂生成旗给 null
    private static string FlagTag(Kingdom kingdom)
    {
        if (kingdom?.data == null) return null;
        string key;
        try
        {
            key = KingdomFlagSystem.FlagKey(kingdom);
        }
        catch
        {
            return null;
        }
        if (key == null) return null;
        long id = kingdom.data.id;
        long second = DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond;
        // 画不成的(开局时旗的字库、族谱还没齐)别一直记着没有：隔一阵再画一回
        // 记着旗号也要图还在：旗图同沿革旗共用一个仓，满了整仓清掉(见 MaxFlagPngs)，那之后记着的旗号都取不到图，
        // 手机上国旗全成了色块且不再重画(世界开久了、沿革旗多了就会碰上)。图没了的照没画过重画
        if (FlagTags.TryGetValue(id, out var known) && known.key == key &&
            (known.tag != null ? FlagPngs.ContainsKey(known.tag) : !FlagRetryAt.TryGetValue(id, out long retry) || second < retry))
            return known.tag;
        if (second != _flagWindow)
        {
            _flagWindow = second;
            _flagSpentTicks = 0;
        }
        if (_flagSpentTicks > FlagBudgetMs * TimeSpan.TicksPerMillisecond) return null;
        long start = DateTime.UtcNow.Ticks;
        string tag = null;
        try
        {
            FlagImage image = KingdomFlagSystem.FlagImageOf(kingdom);
            byte[] png = image == null ? null : FlagPng(image);
            if (png != null)
            {
                tag = id + "-" + ((uint)StableHash(key)).ToString("x8");
                if (FlagPngs.Count >= MaxFlagPngs) FlagPngs.Clear();
                FlagPngs[tag] = png;
            }
        }
        catch (Exception e)
        {
            LogService.LogWarning("[EmpireCraft][终端] 国旗 " + key + ": " + e.Message);
        }
        _flagSpentTicks += DateTime.UtcNow.Ticks - start;
        if (FlagTags.Count > 4000) FlagTags.Clear();
        FlagTags[id] = (key, tag);
        if (tag == null) FlagRetryAt[id] = second + FlagRetrySeconds;
        else FlagRetryAt.Remove(id);
        return tag;
    }

    // 往一行国家数据里挂旗号与五德(有才挂)
    private static JObject WithFlag(JObject row, Kingdom kingdom)
    {
        if (FlagTag(kingdom) is string tag) row["flag"] = tag;
        return row;
    }

    // 网络线程：GET /flag/<旗号>.png
    private static TerminalServer.Reply? FlagReply(string method, string path)
    {
        if (method != "GET" || !path.StartsWith("/flag/", StringComparison.Ordinal) || !path.EndsWith(".png", StringComparison.Ordinal)) return null;
        string tag = path.Substring(6, path.Length - 10);
        return FlagPngs.TryGetValue(tag, out byte[] png)
            ? new TerminalServer.Reply { Status = 200, Type = "image/png", Body = png, MaxAge = 86400 }
            : TerminalServer.Reply.Error(404, "no_flag");
    }

    private static int StableHash(string text)
    {
        unchecked
        {
            int hash = (int)2166136261;
            foreach (char c in text) hash = (hash ^ c) * 16777619;
            return hash;
        }
    }

    // 成品旗是 120×120 画布、旗面两倍放大：裁掉透明边、隔一取一还原成一格一像素(手机按整数倍放大)
    private static byte[] FlagPng(FlagImage image)
    {
        int w = image.Width, h = image.Height, x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (image.Rgba[(y * w + x) * 4 + 3] != 0)
                {
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                }
        if (x1 < x0) return null;
        int ow = (x1 - x0) / 2 + 1, oh = (y1 - y0) / 2 + 1;
        var raw = new byte[oh * (ow * 4 + 1)];
        for (int y = 0; y < oh; y++)
        {
            int row = y * (ow * 4 + 1);
            raw[row] = 0;
            for (int x = 0; x < ow; x++)
                if (image.Fine) Blend(image, x0 + x * 2, y0 + y * 2, raw, row + 1 + x * 4);
                else Array.Copy(image.Rgba, ((y0 + y * 2) * w + x0 + x * 2) * 4, raw, row + 1 + x * 4, 4);
        }
        using var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
        var head = new byte[13];
        BigEndian(head, 0, ow);
        BigEndian(head, 4, oh);
        head[8] = 8;
        head[9] = 6;
        PngChunk(png, "IHDR", head);
        PngChunk(png, "IDAT", Zlib(raw));
        PngChunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    // 自制的旗一格一像素，隔一取一会断笔画：四点并一点
    private static void Blend(FlagImage image, int x, int y, byte[] to, int at)
    {
        int r = 0, g = 0, b = 0, a = 0, n = 0;
        for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                if (x + dx >= image.Width || y + dy >= image.Height) continue;
                int o = ((y + dy) * image.Width + x + dx) * 4, alpha = image.Rgba[o + 3];
                r += image.Rgba[o] * alpha;
                g += image.Rgba[o + 1] * alpha;
                b += image.Rgba[o + 2] * alpha;
                a += alpha;
                n++;
            }
        if (a == 0) return;
        to[at] = (byte)(r / a);
        to[at + 1] = (byte)(g / a);
        to[at + 2] = (byte)(b / a);
        to[at + 3] = (byte)(a / n);
    }

    private static byte[] Zlib(byte[] data)
    {
        using var output = new MemoryStream();
        output.WriteByte(0x78);
        output.WriteByte(0x9C);
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true)) deflate.Write(data, 0, data.Length);
        uint a = 1, b = 0;
        foreach (byte value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        var adler = new byte[4];
        BigEndian(adler, 0, (int)((b << 16) | a));
        output.Write(adler, 0, 4);
        return output.ToArray();
    }

    private static void PngChunk(Stream png, string type, byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, data.Length);
        png.Write(length, 0, 4);
        byte[] name = global::System.Text.Encoding.ASCII.GetBytes(type);
        png.Write(name, 0, 4);
        png.Write(data, 0, data.Length);
        uint crc = Crc(Crc(0xFFFFFFFFu, name), data) ^ 0xFFFFFFFFu;
        var tail = new byte[4];
        BigEndian(tail, 0, (int)crc);
        png.Write(tail, 0, 4);
    }

    private static uint[] _crcTable;

    private static uint Crc(uint crc, byte[] data)
    {
        if (_crcTable == null)
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            _crcTable = table;
        }
        foreach (byte value in data) crc = _crcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static void BigEndian(byte[] buffer, int at, int value)
    {
        buffer[at] = (byte)(value >> 24);
        buffer[at + 1] = (byte)(value >> 16);
        buffer[at + 2] = (byte)(value >> 8);
        buffer[at + 3] = (byte)value;
    }
}
