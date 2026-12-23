"""书册封面用的宋体字形包(思源宋体 Bold)：常用汉字(行书包收的字、简繁对照表里的字、模组自己用到的字)加西文字母、标点、假名。

用法：python3 bake_book_song.py <NotoSerifSC-VF.ttf> <输出.glyphs> [字号=72] [灰阶=8]
格式同 bake_seal_glyphs.py，由 Scripts/HelperFunc/GlyphPack.cs 读
"""
import glob
import os
import struct
import sys
import zlib

from PIL import Image, ImageDraw, ImageFont

FONTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'Assets', 'Fonts')


def wanted():
    pack = open(os.path.join(FONTS, 'ZhiMangXing', 'ZhiMangXing.glyphs'), 'rb').read()
    count = struct.unpack_from('<i', pack, 20)[0]
    chars = {struct.unpack_from('<i', pack, 24 + i * 22)[0] for i in range(count)}
    chars |= {ord(c) for c in open(os.path.join(FONTS, 'OpenCC', 'STCharacters.txt'), encoding='utf-8').read()}
    # 模组自己用到的字：名字词库、语言文件、规则
    root = os.path.join(FONTS, '..', '..')
    texts = [p for pattern in ('Locales/**/*.csv', 'Locales/**/*.json', '*.json') for p in glob.glob(os.path.join(root, pattern), recursive=True)]
    for path in texts:
        chars |= {ord(c) for c in open(path, encoding='utf-8-sig', errors='ignore').read()}
    chars = {c for c in chars if 0x3400 <= c <= 0x9FFF}
    # 西文带附加符号的、希腊字母、通用标点、中文标点、假名、全角字
    for first, last in ((0x21, 0x7E), (0xA1, 0x24F), (0x370, 0x3FF), (0x1E00, 0x1FFF), (0x2010, 0x2027), (0x2030, 0x205E), (0x3001, 0x30FF), (0xFF01, 0xFF60)):
        chars |= set(range(first, last + 1))
    return sorted(chars)


def main():
    src, dst = sys.argv[1], sys.argv[2]
    size = int(sys.argv[3]) if len(sys.argv) > 3 else 72
    levels = int(sys.argv[4]) if len(sys.argv) > 4 else 8
    step = 255 / (levels - 1)
    quantize = bytes(min(255, int(round(round(v / step) * step))) for v in range(256))
    font = ImageFont.truetype(src, size)
    font.set_variation_by_axes([700])
    missing = font.getmask('\U000F0000').getbbox(), bytes(font.getmask('\U000F0000'))
    ascent, descent = font.getmetrics()
    entries, blobs, offset = [], [], 0
    for cp in wanted():
        ch = chr(cp)
        mask = font.getmask(ch)
        if (mask.getbbox(), bytes(mask)) == missing:
            continue
        x0, y0, x1, y1 = font.getbbox(ch, anchor='ls')
        w, h = x1 - x0, y1 - y0
        if w <= 0 or h <= 0:
            continue
        image = Image.new('L', (w, h), 0)
        ImageDraw.Draw(image).text((-x0, -y0), ch, font=font, fill=255, anchor='ls')
        packer = zlib.compressobj(9, zlib.DEFLATED, -15)
        blob = packer.compress(image.tobytes().translate(quantize)) + packer.flush()
        entries.append((cp, int(round(font.getlength(ch))), x0, -y0, w, h, offset, len(blob)))
        blobs.append(blob)
        offset += len(blob)
    with open(dst, 'wb') as out:
        out.write(b'ECSG' + struct.pack('<iiiii', 1, size, ascent, descent, len(entries)))
        for e in entries:
            out.write(struct.pack('<ihhhhhii', *e))
        out.writelines(blobs)
    print(f'{len(entries)} glyphs, {offset / 1e6:.1f} MB, ascent={ascent} descent={descent}')


if __name__ == '__main__':
    main()
