"""给像素字形包补韩文(韩语界面用)：原来烘焙用的简体版缝合像素字体没有韩文字。

字从缝合像素字体的韩语版取(fusion-pixel-12px-proportional-ko，韩文字形出自 Galmuri，OFL 许可)，
https://github.com/TakWolf/fusion-pixel-font/releases ，ttf 或 ttf.woff2 都行。
画法和 bake_seal_glyphs.py 一样，字号、灰阶照字形包原来的(12 像素字放大两倍画成 24 号、两级灰阶)。

用法：python3 add_hangul_glyphs.py <韩语版字体> <字形包.glyphs> [灰阶=2]   (已有的字不动，可重复跑)
"""
import os
import struct
import sys
import tempfile
import zlib

from PIL import Image, ImageDraw, ImageFont

# 韩文音节、兼容字母(ㄱㄴ…)
RANGES = [(0xAC00, 0xD7A3), (0x3131, 0x318E)]


def plain_ttf(path):
    if not path.lower().endswith(('.woff', '.woff2')):
        return path, None
    from fontTools.ttLib import TTFont
    font = TTFont(path)
    font.flavor = None
    handle, out = tempfile.mkstemp(suffix='.ttf')
    os.close(handle)
    font.save(out)
    return out, out


def main():
    src, path = sys.argv[1], sys.argv[2]
    levels = int(sys.argv[3]) if len(sys.argv) > 3 else 2
    data = open(path, 'rb').read()
    head, count = data[:20], struct.unpack_from('<i', data, 20)[0]
    size = struct.unpack_from('<i', data, 8)[0]
    entries = [struct.unpack_from('<ihhhhhii', data, 24 + i * 22) for i in range(count)]
    blob = bytearray(data[24 + count * 22:])
    have = {entry[0] for entry in entries}

    ttf, temp = plain_ttf(src)
    try:
        from fontTools.ttLib import TTFont
        cmap = TTFont(ttf).getBestCmap()
        font = ImageFont.truetype(ttf, size)
        step = 255 / (levels - 1)
        quantize = bytes(min(255, int(round(round(v / step) * step))) for v in range(256))
        added = missing = 0
        for first, last in RANGES:
            for cp in range(first, last + 1):
                if cp in have:
                    continue
                if cp not in cmap:
                    missing += 1
                    continue
                ch = chr(cp)
                advance = int(round(font.getlength(ch)))
                x0, y0, x1, y1 = font.getbbox(ch, anchor='ls')
                w, h = x1 - x0, y1 - y0
                if w <= 0 or h <= 0:
                    continue
                image = Image.new('L', (w, h), 0)
                ImageDraw.Draw(image).text((-x0, -y0), ch, font=font, fill=255, anchor='ls')
                pixels = image.tobytes().translate(quantize)
                if max(pixels) == 0:
                    continue
                packer = zlib.compressobj(9, zlib.DEFLATED, -15)
                packed = packer.compress(pixels) + packer.flush()
                entries.append((cp, advance, x0, -y0, w, h, len(blob), len(packed)))
                blob += packed
                added += 1
    finally:
        if temp:
            os.remove(temp)
    entries.sort()
    with open(path, 'wb') as out:
        out.write(head + struct.pack('<i', len(entries)))
        for entry in entries:
            out.write(struct.pack('<ihhhhhii', *entry))
        out.write(blob)
    print(f'{added} added, {missing} not in font, {len(entries)} glyphs')


if __name__ == '__main__':
    main()
