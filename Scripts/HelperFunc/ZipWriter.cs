using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace EmpireCraft.Scripts.HelperFunc;

// 最简单的 ZIP(书册 EPUB 用)：条目按加进来的先后写，可选不压缩(EPUB 头一个 mimetype 必须原样存)。
// 不用 System.IO.Compression.ZipArchive：手机版加载器不一定带那个程序集
public sealed class ZipWriter
{
    private readonly List<(string name, byte[] data, bool deflate)> _entries = new();

    public void Add(string name, byte[] data, bool deflate = true) => _entries.Add((name, data ?? Array.Empty<byte>(), deflate));

    public void Add(string name, string text, bool deflate = true) => Add(name, new UTF8Encoding(false).GetBytes(text ?? ""), deflate);

    public byte[] ToArray()
    {
        using var output = new MemoryStream();
        var central = new MemoryStream();
        foreach ((string name, byte[] data, bool deflate) in _entries)
        {
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            byte[] stored = deflate ? Deflate(data) : data;
            bool packed = deflate && stored.Length < data.Length;
            if (!packed) stored = data;
            uint crc = Checksum.Crc32(data);
            long offset = output.Position;
            ushort flags = (ushort)(IsAscii(name) ? 0 : 0x0800);
            // 本地头
            U32(output, 0x04034B50u); U16(output, 20); U16(output, flags); U16(output, (ushort)(packed ? 8 : 0));
            U16(output, 0); U16(output, 0x21);
            U32(output, crc); U32(output, (uint)stored.Length); U32(output, (uint)data.Length);
            U16(output, (ushort)nameBytes.Length); U16(output, 0);
            output.Write(nameBytes, 0, nameBytes.Length);
            output.Write(stored, 0, stored.Length);
            // 目录
            U32(central, 0x02014B50u); U16(central, 20); U16(central, 20); U16(central, flags); U16(central, (ushort)(packed ? 8 : 0));
            U16(central, 0); U16(central, 0x21);
            U32(central, crc); U32(central, (uint)stored.Length); U32(central, (uint)data.Length);
            U16(central, (ushort)nameBytes.Length); U16(central, 0); U16(central, 0); U16(central, 0); U16(central, 0);
            U32(central, 0); U32(central, (uint)offset);
            central.Write(nameBytes, 0, nameBytes.Length);
        }
        long start = output.Position;
        central.Position = 0;
        central.CopyTo(output);
        long size = output.Position - start;
        U32(output, 0x06054B50u); U16(output, 0); U16(output, 0); U16(output, (ushort)_entries.Count); U16(output, (ushort)_entries.Count);
        U32(output, (uint)size); U32(output, (uint)start); U16(output, 0);
        return output.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionMode.Compress, true)) deflate.Write(data, 0, data.Length);
        return output.ToArray();
    }

    private static bool IsAscii(string text)
    {
        foreach (char character in text)
            if (character > 0x7E)
                return false;
        return true;
    }

    private static void U16(Stream stream, ushort value)
    {
        stream.WriteByte((byte)value);
        stream.WriteByte((byte)(value >> 8));
    }

    private static void U32(Stream stream, uint value)
    {
        U16(stream, (ushort)value);
        U16(stream, (ushort)(value >> 16));
    }
}
