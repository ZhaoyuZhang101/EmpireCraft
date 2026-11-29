"""调色对比(样品)：同一批旗按三种调色出图——现行冷峻(旧铜、冷色大降饱和)、轻调、原色。
用法：python Tools/IconForge/flag_grading_compare.py → flag_grading_compare.png
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flag_formal as fx  # noqa: E402
import flag_forge as ff  # noqa: E402
import flag_variety as fv  # noqa: E402
import flag_modern as fm  # noqa: E402

ORIGINAL = fx.grade_colors


def light_grade(arr):
    """轻调：只降一点饱和、略提对比，金色不转旧铜"""
    rgb = arr / 255.0
    lum = (rgb * np.array([0.3, 0.59, 0.11])).sum(-1, keepdims=True)
    rgb = rgb + (lum - rgb) * 0.15
    rgb = np.clip((rgb - 0.5) * 1.1 + 0.5, 0, 1)
    return rgb * 255


def no_grade(arr):
    return arr


def white_for_bone(fn):
    """原色时骨白换回纯白，旧金换回亮金"""
    def run(arr):
        return fn(arr)
    return run


PICKS = [("华夏(古代)", 3), ("华夏(古代)", 11), ("女真·游牧", 4), ("罗马", 2), ("埃及", 7), ("日本", 5), ("西方封建", 9),
         ("伊斯兰", 1), ("伊斯兰", 6)]


def flags():
    out = []
    for culture, k in PICKS:
        d = fv.design(culture, k * 7919 + 13)
        out.append(fv.render(d))
    out.append(fm.flag(fm.nation(23), "社会民主")[0])
    out.append(fm.flag(fm.nation(41), "保守主义")[0])
    out.append(fm.flag(fm.nation(59), "共产主义")[0])
    return out


def main():
    rows = [("现行：冷峻旧铜", ORIGINAL), ("轻调", light_grade), ("原色", no_grade)]
    per = 12
    cw, ch, head = 240, 176, 150
    img = Image.new("RGBA", (head + 6 * cw, len(rows) * (2 * ch + 14)), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 17)
    for r, (label, fn) in enumerate(rows):
        fx.grade_colors = fn
        y0 = r * (2 * ch + 14)
        d.text((10, y0 + ch - 10), label, font=font, fill=(226, 210, 170, 255))
        for i, im in enumerate(flags()[:per]):
            img.alpha_composite(fv.crop2x(im), (head + (i % 6) * cw, y0 + (i // 6) * ch))
    fx.grade_colors = ORIGINAL
    out = os.path.join(HERE, "flag_grading_compare.png")
    img.convert("RGB").save(out)
    print(out)


if __name__ == "__main__":
    main()
