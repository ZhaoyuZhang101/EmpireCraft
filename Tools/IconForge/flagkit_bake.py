"""国旗素材烘焙(国旗在游戏里实时拼，规则见 Scripts/GeneralSystems/Flags，照本目录 flag_*.py 逐行搬)：代码里画不出来的东西事先烘成遮罩，存一个二进制文件。
  · 纹章底稿(公有领域，source/heraldry)：团龙、鹰、双头鹰、百合、狼首、渡鸦——剪影 + 内部线条两张遮罩；
  · 旧图标(flag_forge 的画法)：玫瑰、橡叶、鸽、火炬、钱币、王冠、光芒、环、齿轮麦穗、拉巴鲁姆——只取剪影；
  · 小篆(source/fonts，取字规矩见 seal_fonts)：霞鹜篆书(OFL 1.1)收的全部普通汉字；它没有的由全字库《说文解字》字型补——
    只烘模组文字里出现过的字(Locales 简繁两份、WorldMaps 的国名城名法理名)，简体查不到的取繁体的字形记在简体名下。各一张遮罩(笔画已加粗一圈)。
  · 罗马字头(Times New Roman Bold)：罗马旗上的几组字头(SPQ、SPR……)，整串一张。
游戏里画的时候都按 >110~120 二值化，所以遮罩只存一位、按行程编码(变长整数，从 0 开始 0/1 交替)。
文字(seal:、latin:)按 180 像素字号成图、只裁边不缩放，游戏里按字号 ÷180 缩放。
格式(小端)：b"FKIT" u16 版本(2) u16 条数，每条：u8 名长 名(utf-8) u8 类(0 只剪影 1 剪影加线条) u16 宽 u16 高 剪影行程 [线条行程]
用法：python Tools/IconForge/flagkit_bake.py → GameResources/flagkit/FlagKit.bin
"""
import io
import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flag_formal as fx  # noqa: E402
import flag_forge as ff  # noqa: E402
import seal_fonts as sf  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(ROOT, "GameResources", "flagkit", "FlagKit.bin")
FONT_SEAL = os.path.join(HERE, "source", "fonts", "LXGWSeal-Regular.ttf")
MAX = 256   # 图形遮罩最长边(像素)：旗面按每格 10 像素画，主纹最大约 33 格 = 330 像素，再缩到 60×40 格，256 已够细
GLYPH_PX = 180
LATIN = ["SPQ", "SPR", "SRP", "PQR", "SPA", "SPM", "SPV"]


def fit(img):
    """裁到内容、最长边缩到 MAX"""
    box = img.getbbox()
    if box:
        img = img.crop(box)
    w, h = img.size
    k = MAX / max(w, h)
    if k < 1:
        img = img.resize((max(1, int(w * k)), max(1, int(h * k))), Image.LANCZOS)
    return img


SOURCES = {
    "dragon": ("dragon_banner.svg", "solid"), "eagle": ("eagle_rising.svg", "lineart"), "eagle2": ("eagle_double.svg", "lineart"),
    "fleur": ("fleur.svg", "solid"), "wolf": ("wolf_porsanger.svg", "recolor"), "raven": ("raven_ramnes.svg", "dark"),
}
OLD = ["em_rose", "em_oak", "em_dove", "em_torch", "em_coins", "em_crown_blue", "em_radiance", "em_ring", "em_cog_wheat", "em_labarum"]


def entries():
    for name, (svg, mode) in SOURCES.items():
        src = fx.source_emblem(svg, mode)
        if not src:
            print("missing", svg)
            continue
        sil, lines = src
        box = sil.getbbox()
        sil, lines = sil.crop(box), lines.crop(box)
        w, h = sil.size
        k = MAX / max(w, h)
        size = (max(1, int(w * k)), max(1, int(h * k))) if k < 1 else (w, h)
        yield name, sil.resize(size, Image.LANCZOS), lines.resize(size, Image.LANCZOS)
    for fn in OLD:
        layer = fx.old_emblem(getattr(ff, fn))
        yield fn[3:], fit(layer.split()[3]), None
    fonts = {}
    for ch in seal_chars():
        path, glyph, ebas = sf.resolve(ch)
        # 全字库的字瘦小：放大一成、描边多一档(游戏里按字号 ÷180 缩放，放大的那一成就留在遮罩里)
        px = int(GLYPH_PX * (sf.EBAS_SCALE if ebas else 1))
        font = fonts.get((path, px)) or fonts.setdefault((path, px), ImageFont.truetype(path, px))
        stroke = 3 if ebas else 2   # 篆字笔画细：加一圈撑粗(照 flag_variety.seal_glyph)
        img = Image.new("L", (360, 360), 0)
        d = ImageDraw.Draw(img)
        box = d.textbbox((0, 0), glyph, font=font)
        x, y = 180 - (box[0] + box[2]) / 2, 180 - (box[1] + box[3]) / 2
        d.text((x, y), glyph, font=font, fill=255, stroke_width=stroke, stroke_fill=255)
        if img.getbbox() is None:
            continue   # 字库里占了码位却是空字形
        yield "seal:" + ch, img.crop(img.getbbox()), None
    latin = ImageFont.truetype("C:/Windows/Fonts/timesbd.ttf", GLYPH_PX)
    for text in LATIN:
        img = Image.new("L", (900, 300), 0)
        d = ImageDraw.Draw(img)
        box = d.textbbox((0, 0), text, font=latin)
        d.text((450 - (box[0] + box[2]) / 2, 150 - (box[1] + box[3]) / 2), text, font=latin, fill=255)
        yield "latin:" + text, img.crop(img.getbbox()), None


def seal_chars():
    """要烘的小篆字：霞鹜篆书收的全部普通汉字，加上模组文字里出现过、写得出来(直接有或换繁体有)的字"""
    import glob
    import re
    chars = {chr(c) for c in sf.cmap(sf.FONT_LXGW) if 0x4E00 <= c <= 0x9FFF}
    han = re.compile("[㐀-鿿]")
    texts = [os.path.join(ROOT, "Locales", "cz.json"), os.path.join(ROOT, "Locales", "ch.json")]
    texts += glob.glob(os.path.join(ROOT, "WorldMaps", "**", "*.json"), recursive=True)
    for path in texts:
        chars.update(ch for ch in han.findall(io.open(path, encoding="utf-8", errors="ignore").read()) if sf.has(ch))
    return sorted(chars)


def rle(img, cut):
    """一位行程：从 0 开始 0/1 交替的游程长度，变长整数"""
    bits = (np.asarray(img.convert("L"), dtype=np.uint8) > cut).ravel()
    runs, cur, n = [], False, 0
    for b in bits:
        if b == cur:
            n += 1
        else:
            runs.append(n); cur, n = b, 1
    runs.append(n)
    out = bytearray(varint(len(runs)))
    for r in runs:
        out += varint(r)
    return bytes(out)


def varint(v):
    out = bytearray()
    while True:
        b = v & 0x7F
        v >>= 7
        if v:
            out.append(b | 0x80)
        else:
            out.append(b)
            return out


def main():
    items = list(entries())
    buf = io.BytesIO()
    buf.write(b"FKIT")
    buf.write(struct.pack("<HH", 2, len(items)))
    for name, sil, lines in items:
        raw = name.encode("utf-8")
        w, h = sil.size
        buf.write(struct.pack("<B", len(raw))); buf.write(raw)
        buf.write(struct.pack("<BHH", 1 if lines is not None else 0, w, h))
        buf.write(rle(sil, 110))
        if lines is not None:
            buf.write(rle(lines, 120))
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    io.open(OUT, "wb").write(buf.getvalue())
    print(OUT, len(items), "masks", len(buf.getvalue()) // 1024, "KB")


if __name__ == "__main__":
    main()
