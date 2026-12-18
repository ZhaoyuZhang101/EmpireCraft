using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.HelperFunc;

// 预先画好的字形包(.glyphs，Tools/FontBake/bake_seal_glyphs.py 生成)：只读文件、解出一个字的灰度点阵，不碰 Unity。
// 铭牌字体(BakedGlyphFont)拼贴图、书册封面(BookCover)写题签都用它。
// 格式：'ECSG'、版本、字号、上伸、下伸、字数；每字 22 字节(码位、步进、左、上、宽、高、偏移、长度)；随后各字点阵(逐行从上到下、一字节一像素)各自压缩
public sealed class GlyphPack
{
    public struct Entry
    {
        public short advance, left, top, width, height;
        public int offset, length;
    }

    private readonly Dictionary<int, Entry> _index = new();
    private readonly byte[] _data;
    private readonly int _dataStart;

    public int Cell { get; }
    public int Ascent { get; }
    public int Descent { get; }
    public int Count => _index.Count;

    private GlyphPack(byte[] data)
    {
        if (data == null || data.Length < 24 || data[0] != 'E' || data[1] != 'C' || data[2] != 'S' || data[3] != 'G')
            throw new InvalidDataException("不是字形包");
        _data = data;
        Cell = BitConverter.ToInt32(data, 8);
        Ascent = BitConverter.ToInt32(data, 12);
        Descent = BitConverter.ToInt32(data, 16);
        int count = BitConverter.ToInt32(data, 20);
        int at = 24;
        for (int i = 0; i < count; i++, at += 22)
        {
            _index[BitConverter.ToInt32(data, at)] = new Entry
            {
                advance = BitConverter.ToInt16(data, at + 4),
                left = BitConverter.ToInt16(data, at + 6),
                top = BitConverter.ToInt16(data, at + 8),
                width = BitConverter.ToInt16(data, at + 10),
                height = BitConverter.ToInt16(data, at + 12),
                offset = BitConverter.ToInt32(data, at + 14),
                length = BitConverter.ToInt32(data, at + 18)
            };
        }
        _dataStart = at;
    }

    // 不是字形包抛 InvalidDataException
    public static GlyphPack Read(byte[] data) => new(data);

    // 没有文件、读不出返回空
    public static GlyphPack Load(string path)
    {
        try
        {
            return File.Exists(path) ? new GlyphPack(File.ReadAllBytes(path)) : null;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 字形包读取失败 {path}: {exception.Message}");
            return null;
        }
    }

    public bool Has(int codepoint) => _index.ContainsKey(codepoint);

    public bool TryGet(int codepoint, out Entry entry) => _index.TryGetValue(codepoint, out entry);

    // 一个字的点阵：宽×高字节，从上到下逐行；解不开返回空
    public byte[] Pixels(Entry entry)
    {
        try
        {
            using var input = new MemoryStream(_data, _dataStart + entry.offset, entry.length, false);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            var output = new byte[entry.width * entry.height];
            int read = 0;
            while (read < output.Length)
            {
                int n = deflate.Read(output, read, output.Length - read);
                if (n <= 0) break;
                read += n;
            }
            return output;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 字形解压失败: {exception.Message}");
            return null;
        }
    }
}
