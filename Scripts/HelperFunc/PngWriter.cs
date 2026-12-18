using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace EmpireCraft.Scripts.HelperFunc;

// 校验和：PNG 分块、ZIP 条目用 CRC-32，zlib 尾巴用 Adler-32
public static class Checksum
{
    private static uint[] _table;

    public static uint Crc32(byte[] data, int offset, int count, uint crc = 0u)
    {
        if (_table == null)
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            _table = table;
        }
        crc ^= 0xFFFFFFFFu;
        for (int i = offset; i < offset + count; i++) crc = _table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    public static uint Crc32(byte[] data) => Crc32(data, 0, data.Length);

    public static uint Adler32(byte[] data)
    {
        uint a = 1, b = 0;
        foreach (byte value in data)
        {
            a = (a + value) % 65521u;
            b = (b + a) % 65521u;
        }
        return (b << 16) | a;
    }
}

// 不靠 Unity 写 PNG(服务器、测试里也能用)：每行不滤波，整块压缩一回
public static class PngWriter
{
    // pixels：从上到下逐行，每像素 channels 个字节(3 = RGB，4 = RGBA)
    public static byte[] Encode(byte[] pixels, int width, int height, int channels)
    {
        if (channels is not (3 or 4) || pixels.Length < width * height * channels) throw new ArgumentException("像素不够");
        int stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        for (int y = 0; y < height; y++) Buffer.BlockCopy(pixels, y * stride, raw, y * (stride + 1) + 1, stride);
        using var output = new MemoryStream();
        output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
        var header = new byte[13];
        BigEndian(header, 0, (uint)width);
        BigEndian(header, 4, (uint)height);
        header[8] = 8;
        header[9] = (byte)(channels == 4 ? 6 : 2);
        Chunk(output, "IHDR", header);
        Chunk(output, "IDAT", Zlib(raw));
        Chunk(output, "IEND", Array.Empty<byte>());
        return output.ToArray();
    }

    // zlib 包一层原始 deflate：两字节头、压缩数据、Adler-32
    public static byte[] Zlib(byte[] data)
    {
        using var output = new MemoryStream();
        output.WriteByte(0x78);
        output.WriteByte(0x9C);
        using (var deflate = new DeflateStream(output, CompressionMode.Compress, true)) deflate.Write(data, 0, data.Length);
        var tail = new byte[4];
        BigEndian(tail, 0, Checksum.Adler32(data));
        output.Write(tail, 0, 4);
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, (uint)data.Length);
        output.Write(length, 0, 4);
        byte[] body = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type, 0, 4, body, 0);
        Buffer.BlockCopy(data, 0, body, 4, data.Length);
        output.Write(body, 0, body.Length);
        var crc = new byte[4];
        BigEndian(crc, 0, Checksum.Crc32(body));
        output.Write(crc, 0, 4);
    }

    private static void BigEndian(byte[] target, int at, uint value)
    {
        target[at] = (byte)(value >> 24);
        target[at + 1] = (byte)(value >> 16);
        target[at + 2] = (byte)(value >> 8);
        target[at + 3] = (byte)value;
    }
}
