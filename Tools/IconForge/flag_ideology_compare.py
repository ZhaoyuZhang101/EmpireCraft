"""近代理念纹样对比(样品)：十二种理念的全部党徽，按三种调色各出一行(现行冷峻旧铜、轻调、原色)。
用法：python Tools/IconForge/flag_ideology_compare.py → flag_ideology_compare.png
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flag_formal as fx  # noqa: E402
import flag_modern as fm  # noqa: E402
import flag_variety as fv  # noqa: E402
import flag_grading_compare as gc  # noqa: E402

AW, AH = fx.AW, fx.AH


def tiles():
    out = []
    for ideo, (party, pool) in fm.IDEOLOGY.items():
        for kind in pool:
            f = fx.Flag(party)
            ink = fm.INK if fm.light(party) else fm.GOLD
            fm.emblem(f, kind, AW / 2, AH / 2, 30, ink, party)
            out.append((ideo + "·" + kind, fx.finish(f)))
    return out


def main():
    rows = [("现行", gc.ORIGINAL), ("轻调", gc.light_grade), ("原色", gc.no_grade)]
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 13)
    first = tiles()
    per = len(first)
    cols = 9
    cw, ch, head = 240, 196, 70
    lines = (per + cols - 1) // cols
    img = Image.new("RGBA", (head + cols * cw, len(rows) * (lines * ch + 16)), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for r, (label, fn) in enumerate(rows):
        fx.grade_colors = fn
        y0 = r * (lines * ch + 16)
        d.text((8, y0 + lines * ch // 2), label, font=ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 17), fill=(226, 210, 170, 255))
        for i, (name, im) in enumerate(tiles()):
            x, y = head + (i % cols) * cw, y0 + (i // cols) * ch
            img.alpha_composite(fv.crop2x(im), (x, y))
            tw = d.textlength(name, font=font)
            d.text((x + 120 - tw / 2, y + 176), name, font=font, fill=(200, 196, 186, 255))
    fx.grade_colors = gc.ORIGINAL
    out = os.path.join(HERE, "flag_ideology_compare.png")
    img.convert("RGB").save(out)
    print(out, per)


if __name__ == "__main__":
    main()
