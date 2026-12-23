using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace EmpireCraft.Scripts.Data;

// 模组存档文件的外层：游戏里写成 gzip(文字能压到七分之一左右)，文件名不变；读的时候看开头两个字节认，旧档的明文照读。
// 独立核心和导出给核心的那份仍写明文：线上核心的版本可能旧，认不得压缩的
public static class SaveArchive
{
#if EC_SERVER
    public static bool Compress = false;
#else
    public static bool Compress = true;
#endif
    // 重复的栏省不省(见 CarryListConverter、People.Save)：同压缩一道开关，旧版核心读不懂省过的族谱
    public static bool Compact => Compress;

    // gzip 最短的一份：头 10 字节、尾 8 字节
    private const int GzipOverhead = 18;

    public static bool IsCompressed(string path)
    {
        using FileStream file = File.OpenRead(path);
        return file.ReadByte() == 0x1F && file.ReadByte() == 0x8B;
    }

    public static Stream OpenRead(string path)
    {
        bool compressed = IsCompressed(path);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        return compressed ? new GZipStream(file, CompressionMode.Decompress) : file;
    }

    public static StreamWriter OpenWriter(string path)
    {
        Stream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        if (Compress) file = new GZipStream(file, CompressionLevel.Fastest);
        return new StreamWriter(file, new UTF8Encoding(false), 1 << 16);
    }

    // 解开后有多少字节(gzip 尾上记的，超过 4G 的只剩余数)
    public static long TextBytes(string path)
    {
        using FileStream file = File.OpenRead(path);
        if (file.Length < GzipOverhead || file.ReadByte() != 0x1F || file.ReadByte() != 0x8B) return file.Length;
        file.Seek(-4L, SeekOrigin.End);
        long size = 0L;
        for (int i = 0; i < 4; i++) size |= (long)file.ReadByte() << (8 * i);
        return size;
    }

    // 粗看有没有写完整，不解开：明文看最后一个括号，压缩的看头、长度和尾上记的字数。
    // 压缩的半截文件不一定看得出来，靠写的时候报错、读的时候解析报错兜底
    public static bool Complete(string path)
    {
        using (FileStream file = File.OpenRead(path))
        {
            if (file.Length < 2L) return false;
            bool compressed = file.ReadByte() == 0x1F && file.ReadByte() == 0x8B;
            if (!compressed)
            {
                file.Seek(-Math.Min(64L, file.Length), SeekOrigin.End);
                using var tail = new StreamReader(file, Encoding.UTF8);
                return tail.ReadToEnd().TrimEnd().EndsWith("}", StringComparison.Ordinal);
            }
            if (file.Length < GzipOverhead) return false;
        }
        return TextBytes(path) >= 2L;
    }
}
