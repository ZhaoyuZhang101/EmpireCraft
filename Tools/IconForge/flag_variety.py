"""同一文化多国怎么区分(样品)：旗形(古代旗式)× 构图(取自现实国旗的布局)× 本文化纹样池(程序生成，可近乎无限)× 色，
再加"同文化区分"检查——同一文化里两国的旗至少有两处不同(构图、主纹、底色、辅色)，撞了就换种子重抽。

古代旗式：燕尾、三角旗(渡鸦旗)、牙旗带斿、垂尾旗(中世纪)、罗马方旗带穗、纛(马尾)、拱边旗(伊斯兰)。
构图(现实国旗常见布局，只借结构不借配色)：居中纹、横三色、竖三色、角块、旗头三角、旗头竖带、外框、偏左十字、斜带、
人字、圆盘、四分、横二分加纹、星群。
华夏旗上的字一律小篆(霞鹜篆书)；国号里没有一个字是字库收了的，这面旗就不写字、改用别的纹样。

用法：python Tools/IconForge/flag_variety.py   → flag_variety.png(六个文化各 12 国)
"""
import math
import os
import random
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flag_formal as fx  # noqa: E402
import flag_creator as fc  # noqa: E402
import flag_elements as el  # noqa: E402
import flag_gallery as fg  # noqa: E402
import seal_fonts as sf  # noqa: E402

AW, AH, R = fx.AW, fx.AH, fx.R
W, H = fx.W, fx.H
GOLD, GOLD_DARK, BONE = fc.GOLD, fc.GOLD_DARK, fc.BONE
FONT_LI = "C:/Windows/Fonts/SIMLI.TTF"
SEED_SHIFT = int(os.environ.get("FLAG_SEED", "0"))   # 换一批：FLAG_SEED=1、2……
FONT_SEAL = os.path.join(HERE, "source", "fonts", "LXGWSeal-Regular.ttf")


# ───────── 旗形(古代旗式)：60×40 格上的形状遮罩 ─────────

def shape_mask(kind):
    m = Image.new("L", (AW, AH), 0)
    d = ImageDraw.Draw(m)
    if kind == "swallowtail":
        d.polygon([(0, 0), (AW, 0), (AW - 12, AH / 2), (AW, AH), (0, AH)], fill=255)
    elif kind == "pennant":
        d.polygon([(0, 0), (AW, AH * 0.5), (0, AH)], fill=255)
    elif kind == "gonfanon":
        d.rectangle([0, 0, AW, AH * 0.62], fill=255)
        for i in range(4):
            x0 = i * AW / 4
            d.polygon([(x0 + 1, AH * 0.62), (x0 + AW / 4 - 1, AH * 0.62), (x0 + AW / 8, AH - 1)], fill=255)
    elif kind == "vexillum":
        d.rectangle([AW * 0.18, 2, AW * 0.82, AH - 5], fill=255)
    elif kind == "arched":
        d.rectangle([0, 0, AW - 4, AH], fill=255)
        for i in range(5):
            y0 = i * AH / 5
            d.ellipse([AW - 9, y0, AW, y0 + AH / 5], fill=255)
    else:
        d.rectangle([0, 0, AW, AH], fill=255)
    return np.asarray(m) > 127


def finish_shaped(flag, kind, extras=None, colors=16):
    """照 flag_formal.finish，但外形按旗式裁(框与投影跟着外形走)；extras 画在旗外(穗、斿、横杆)"""
    shape = shape_mask(kind)
    small = flag.img.resize((AW, AH), Image.BOX)
    arr = fx.grade_colors(np.asarray(small).astype(np.float32))
    pal = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8)).quantize(colors=colors, method=Image.Quantize.MEDIANCUT)
    rgb = np.asarray(pal.convert("RGB")).astype(np.int16)
    em = (np.asarray(flag.emblem.resize((AW, AH), Image.BOX)) > 110) & shape
    up = np.zeros_like(em); up[1:, :] = em[:-1, :]
    left = np.zeros_like(em); left[:, 1:] = em[:, :-1]
    down = np.zeros_like(em); down[:-1, :] = em[1:, :]
    right = np.zeros_like(em); right[:, :-1] = em[:, 1:]
    light = em & (~up | ~left)
    dark = em & (~down | ~right) & ~light
    rgb = np.where(light[..., None], np.clip(rgb * 1.22 + 18, 0, 255), rgb)
    rgb = np.where(dark[..., None], rgb * 0.62, rgb)
    sh = np.zeros_like(em); sh[1:, 1:] = em[:-1, :-1]
    rgb = np.where((sh & ~em)[..., None], rgb * 0.72, rgb)
    art = np.zeros((AH + 3, AW + 3, 4), np.uint8)
    art[1:AH + 1, 1:AW + 1, :3] = np.clip(rgb, 0, 255)
    art[1:AH + 1, 1:AW + 1, 3] = np.where(shape, 255, 0)
    full = np.zeros((AH + 3, AW + 3), bool); full[1:AH + 1, 1:AW + 1] = shape
    if extras is not None:
        ex = extras(AW, AH)          # (遮罩, 颜色) 列表，坐标同 60×40 格
        for mask, color in ex:
            big = np.zeros((AH + 3, AW + 3), bool); big[1:AH + 1, 1:AW + 1] = mask
            art[big & ~full, :3] = color
            art[big & ~full, 3] = 255
            full |= big
    ring = ndimage.binary_dilation(full) & ~full
    art[ring, :3] = fx.OUTLINE
    art[ring, 3] = 255
    shadow = np.zeros_like(full); shadow[1:, 1:] = (full | ring)[:-1, :-1]
    art[shadow & ~full & ~ring] = (0, 0, 0, 90)
    im = Image.fromarray(art, "RGBA").resize(((AW + 3) * 2, (AH + 3) * 2), Image.NEAREST)
    out = Image.new("RGBA", (fx.CANVAS, fx.CANVAS), (0, 0, 0, 0))
    out.alpha_composite(im, ((fx.CANVAS - im.width) // 2, (fx.CANVAS - im.height) // 2))
    return out


def streamers(color):
    """牙旗斿：旗尾三四条飘带(画在旗外)"""
    def make(aw, ah):
        m = Image.new("L", (aw, ah), 0)
        d = ImageDraw.Draw(m)
        for i in range(4):
            y = 4 + i * 10
            d.polygon([(aw - 7, y), (aw, y + 2), (aw - 2, y + 4), (aw - 7, y + 3)], fill=255)
        return [(np.asarray(m) > 127, color)]
    return make


def fringe(color):
    """罗马方旗：下缘穗、顶上横杆"""
    def make(aw, ah):
        m = Image.new("L", (aw, ah), 0)
        d = ImageDraw.Draw(m)
        d.rectangle([aw * 0.12, 0, aw * 0.88, 1], fill=255)
        for x in range(int(aw * 0.2), int(aw * 0.81), 2):
            d.line([(x, ah - 5), (x, ah - 2)], fill=255)
        return [(np.asarray(m) > 127, color)]
    return make


# ───────── 程序生成的纹样(一个文化里几乎不会重样) ─────────

def constellation(f, cx, cy, s, color, rnd):
    """星宿：4~7 星连成一官(按种子随机，二十八宿之类)"""
    n = rnd.randint(4, 7)
    pts = []
    x, y = cx - s * 0.4, cy + rnd.uniform(-0.2, 0.2) * s
    for _ in range(n):
        pts.append((x, y))
        x += rnd.uniform(0.1, 0.22) * s
        y += rnd.uniform(-0.25, 0.25) * s
        y = min(max(y, cy - s * 0.38), cy + s * 0.38)
    el.line(f, pts, s * 0.022, color)
    for px, py in pts:
        el.star(f, px, py, s * rnd.choice((0.06, 0.075, 0.09)), color, n=4, inner=0.45)


def tamga_gen(f, cx, cy, s, color, rnd):
    """塔木加：上部 × 主干 × 下部 拼出部落印记"""
    w = s * 0.2
    top = rnd.choice(["circle", "fork", "bar", "hook", "none", "chev"])
    bottom = rnd.choice(["fork", "bar", "hook", "none", "foot", "circle"])
    stem = rnd.choice(["straight", "straight", "bent", "double"])
    t, b = cy - s * 0.55, cy + s * 0.65
    if stem == "double":
        el.line(f, [(cx - s * 0.25, t), (cx - s * 0.25, b)], w, color); el.line(f, [(cx + s * 0.25, t), (cx + s * 0.25, b)], w, color)
    elif stem == "bent":
        el.line(f, [(cx, t), (cx, cy + s * 0.1), (cx + s * 0.35, b)], w, color)
    else:
        el.line(f, [(cx, t), (cx, b)], w, color)
    if top == "circle":
        el.ring(f, cx, t - s * 0.25, s * 0.25, w, color)
    elif top == "fork":
        el.line(f, [(cx - s * 0.5, t - s * 0.35), (cx, t), (cx + s * 0.5, t - s * 0.35)], w, color)
    elif top == "bar":
        el.line(f, [(cx - s * 0.45, t), (cx + s * 0.45, t)], w, color)
    elif top == "hook":
        el.line(f, [(cx, t), (cx + s * 0.35, t - s * 0.2), (cx + s * 0.45, t + s * 0.1)], w, color)
    elif top == "chev":
        el.line(f, [(cx - s * 0.45, t + s * 0.25), (cx, t - s * 0.2), (cx + s * 0.45, t + s * 0.25)], w, color)
    if bottom == "fork":
        el.line(f, [(cx - s * 0.45, b + s * 0.2), (cx, b - s * 0.2), (cx + s * 0.45, b + s * 0.2)], w, color)
    elif bottom == "bar":
        el.line(f, [(cx - s * 0.4, b), (cx + s * 0.4, b)], w, color)
    elif bottom == "hook":
        el.line(f, [(cx, b), (cx - s * 0.4, b), (cx - s * 0.5, b - s * 0.3)], w, color)
    elif bottom == "foot":
        el.line(f, [(cx - s * 0.3, b), (cx + s * 0.3, b)], w * 1.4, color)
    elif bottom == "circle":
        el.ellipse(f, cx, b, s * 0.16, s * 0.16, color)
    if rnd.random() < 0.35:
        el.line(f, [(cx - s * 0.35, cy), (cx + s * 0.35, cy)], w, color)
    return (top, bottom, stem)


def mon_gen(f, cx, cy, r, color, field, rnd):
    kind = rnd.choice(["tomoe", "hishi", "kuyo", "hikiryo", "kikyo", "wachigai", "kagome"])
    if kind == "tomoe":
        el.mon_tomoe(f, cx, cy, r, color, rnd.choice([1, 2, 3]))
    elif kind == "hikiryo":
        el.mon_hikiryo(f, cx, cy, r, color, rnd.choice([1, 2, 3]))
    elif kind == "kikyo":
        el.mon_kikyo(f, cx, cy, r, color, field)
    else:
        el.MONS[kind](f, cx, cy, r, color)
    if kind not in ("tomoe", "hikiryo") and rnd.random() < 0.5:
        el.ring(f, cx, cy, r * 1.15, r * 0.1, color)
    return kind


def ding(f, cx, cy, s, color):
    """鼎：三足两耳"""
    el.poly(f, [(cx - s * 0.42, cy - s * 0.15), (cx + s * 0.42, cy - s * 0.15), (cx + s * 0.32, cy + s * 0.25), (cx - s * 0.32, cy + s * 0.25)], color)
    el.rect(f, cx - s * 0.48, cy - s * 0.25, cx + s * 0.48, cy - s * 0.15, color, True)
    for dx in (-0.32, 0.32):
        el.rect(f, cx + (dx - 0.06) * s, cy - s * 0.45, cx + (dx + 0.06) * s, cy - s * 0.25, color, True)
    for dx in (-0.25, 0, 0.25):
        el.rect(f, cx + (dx - 0.04) * s, cy + s * 0.25, cx + (dx + 0.04) * s, cy + s * 0.48, color, True)


def bi_disc(f, cx, cy, r, color, field):
    """玉璧"""
    el.ellipse(f, cx, cy, r, r, color)
    el.ellipse(f, cx, cy, r * 0.35, r * 0.35, field, relief=False)
    for i in range(12):
        a = math.radians(i * 30)
        el.ellipse(f, cx + r * 0.68 * math.cos(a), cy + r * 0.68 * math.sin(a), r * 0.08, r * 0.08, field, relief=False)


def yue_axe(f, cx, cy, s, color):
    """钺"""
    el.rect(f, cx - s * 0.04, cy - s * 0.5, cx + s * 0.04, cy + s * 0.5, color, True)
    box = [(cx - s * 0.05) * R, (cy - s * 0.38) * R, (cx + s * 0.55) * R, (cy + s * 0.22) * R]
    fx_d = f.d
    fx_d.pieslice(box, -90, 90, fill=fx.hexc(color) if isinstance(color, str) else color)
    el._mark(f, lambda d, c: d.pieslice(box, -90, 90, fill=c))


def ankh(f, cx, cy, s, color):
    el.ring(f, cx, cy - s * 0.28, s * 0.17, s * 0.08, color)
    el.rect(f, cx - s * 0.05, cy - s * 0.12, cx + s * 0.05, cy + s * 0.5, color, True)
    el.rect(f, cx - s * 0.3, cy - s * 0.08, cx + s * 0.3, cy + s * 0.02, color, True)


def scarab(f, cx, cy, s, color):
    el.ellipse(f, cx, cy + s * 0.05, s * 0.2, s * 0.28, color)
    el.ellipse(f, cx, cy - s * 0.27, s * 0.12, s * 0.09, color)
    for sign in (-1, 1):
        el.poly(f, [(cx + sign * s * 0.15, cy - s * 0.05), (cx + sign * s * 0.62, cy - s * 0.25), (cx + sign * s * 0.55, cy + s * 0.05),
                    (cx + sign * s * 0.15, cy + s * 0.12)], color)


def pyramid(f, cx, cy, s, color):
    el.poly(f, [(cx - s * 0.5, cy + s * 0.35), (cx, cy - s * 0.4), (cx + s * 0.5, cy + s * 0.35)], color)


def lotus(f, cx, cy, s, color):
    for a in (-50, -25, 0, 25, 50):
        rad = math.radians(a - 90)
        tip = (cx + s * 0.5 * math.cos(rad), cy + s * 0.1 + s * 0.5 * math.sin(rad))
        el.poly(f, [(cx - s * 0.07, cy + s * 0.25), tip, (cx + s * 0.07, cy + s * 0.25)], color)
    el.rect(f, cx - s * 0.04, cy + s * 0.25, cx + s * 0.04, cy + s * 0.5, color, True)


def winged_sun(f, cx, cy, s, color):
    el.ellipse(f, cx, cy, s * 0.13, s * 0.13, color)
    for sign in (-1, 1):
        for k in range(3):
            y = cy - s * 0.06 + k * s * 0.07
            el.poly(f, [(cx + sign * s * 0.15, y), (cx + sign * s * (0.62 - k * 0.1), y - s * 0.06), (cx + sign * s * (0.6 - k * 0.1), y + s * 0.04),
                        (cx + sign * s * 0.15, y + s * 0.06)], color)


def letters(f, text, cx, cy, size, color):
    font = ImageFont.truetype("C:/Windows/Fonts/timesbd.ttf", int(size * R))
    box = f.d.textbbox((0, 0), text, font=font)
    x, y = cx * R - (box[0] + box[2]) / 2, cy * R - (box[1] + box[3]) / 2
    f.d.text((x, y), text, font=font, fill=fx.hexc(color))
    el._mark(f, lambda d, c: d.text((x, y), text, font=font, fill=c))


_SEAL_CMAP = None


def seal_cmap():
    global _SEAL_CMAP
    if _SEAL_CMAP is None:
        from fontTools.ttLib import TTFont  # noqa: WPS433
        _SEAL_CMAP = set(TTFont(FONT_SEAL).getBestCmap()) if os.path.exists(FONT_SEAL) else set()
    return _SEAL_CMAP


GENERIC = set("大国國朝王")


def seal_char(name):
    """国号里挑一个小篆字库收了的字(不挑"大、国、朝、王"这类泛字)；一个都没有返回 None——这面旗就不写字"""
    special = [ch for ch in name if sf.has(ch) and ch not in GENERIC]
    return special[0] if special else None


def seal_glyph(f, ch, cx, cy, size, color):
    """华夏旗上的字一律小篆：霞鹜篆书先用，没有的用全字库说文补，简体查不到换繁体(见 seal_fonts)"""
    path, ch, ebas = sf.resolve(ch)
    font = ImageFont.truetype(path, int(size * R * (sf.EBAS_SCALE if ebas else 1)))
    stroke = int(0.25 * R * (sf.EBAS_STROKE if ebas else 1))
    box = f.d.textbbox((0, 0), ch, font=font)
    x, y = cx * R - (box[0] + box[2]) / 2, cy * R - (box[1] + box[3]) / 2
    f.d.text((x, y), ch, font=font, fill=fx.hexc(color), stroke_width=stroke, stroke_fill=fx.hexc(color))
    el._mark(f, lambda d, c: d.text((x, y), ch, font=font, fill=c, stroke_width=stroke, stroke_fill=c))


# ───────── 构图(取自现实国旗与古代旗的布局) ─────────
# 每个构图给出：铺底、纹样落点(cx, cy, 尺寸)，纹样落点下面是什么色(定纹样用深还是浅)

SPLIT_CENTRE = {"per_pale", "per_fess", "per_fess_wavy", "per_fess_embattled", "per_bend", "per_saltire", "quarterly", "gyronny",
                "chequy", "lozengy", "paly", "barry", "bendy", "chevron", "cross", "saltire", "pile", "bend", "bend_sinister",
                "nordic_cross", "triband", "triband_v", "hoist_triangle", "canton"}


def lay(f, layout, a, b, c=None):
    c = c or a
    spots = []
    if layout.startswith("div:"):
        name = layout[4:]
        el.DIVISIONS[name](f, a, b)
        if name in SPLIT_CENTRE:
            # 纹章：分得碎的旗面，纹放在一面小盾上(金边，盾底用第三色)
            el.poly(f, [(AW / 2 - 12, AH / 2 - 14), (AW / 2 + 12, AH / 2 - 14), (AW / 2 + 12, AH / 2 + 3), (AW / 2, AH / 2 + 15),
                        (AW / 2 - 12, AH / 2 + 3)], GOLD)
            el.poly(f, [(AW / 2 - 10.8, AH / 2 - 12.8), (AW / 2 + 10.8, AH / 2 - 12.8), (AW / 2 + 10.8, AH / 2 + 2.6), (AW / 2, AH / 2 + 13.6),
                        (AW / 2 - 10.8, AH / 2 + 2.6)], c, relief=False)
            return [(AW / 2, AH / 2 - 1.5, 0.7, c)]
        ground = b if name in ("fess", "fess_wavy", "fess_indented", "pale") else a
        return [(AW / 2, AH / 2 + (3 if name.startswith("chief") else 0), 0.9 if name not in ("fess", "fess_wavy", "fess_indented") else 0.6, ground)]
    if layout == "center":
        el.rect(f, 0, 0, AW, AH, a); spots = [(AW / 2, AH / 2, 1.0, a)]
    elif layout == "triband_h":
        el.triband(f, a, b, c); spots = [(AW / 2, AH / 2, 0.55, b)]
    elif layout == "triband_v":
        el.triband(f, a, b, c, vertical=True); spots = [(AW / 2, AH / 2, 0.7, b)]
    elif layout == "canton":
        el.barry(f, a, b, 5) if b else el.rect(f, 0, 0, AW, AH, a)
        el.rect(f, 0, 0, AW * 0.45, AH * 0.6, c if c != a else b)
        spots = [(AW * 0.225, AH * 0.3, 0.5, c if c != a else b)]
    elif layout == "hoist_triangle":
        el.rect(f, 0, 0, AW, AH / 2, a); el.rect(f, 0, AH / 2, AW, AH, b)
        el.poly(f, [(0, 0), (AW * 0.45, AH / 2), (0, AH)], c, relief=False); spots = [(AW * 0.15, AH / 2, 0.45, c)]
    elif layout == "hoist_band":
        el.rect(f, 0, 0, AW, AH, a); el.rect(f, 0, 0, AW * 0.3, AH, b); spots = [(AW * 0.62, AH / 2, 0.85, a)]
    elif layout == "frame":
        el.bordure(f, a, b, 4); spots = [(AW / 2, AH / 2, 0.85, a)]
    elif layout == "nordic":
        el.cross(f, a, b, nordic=True, w=5); spots = [(AW * 0.68, AH * 0.25, 0.32, a)]
    elif layout == "diagonal":
        el.bend(f, a, b); spots = [(AW * 0.22, AH * 0.72, 0.4, a), (AW * 0.78, AH * 0.28, 0.4, a)]
    elif layout == "chevron":
        el.rect(f, 0, 0, AW, AH, a); el.poly(f, [(0, 0), (AW * 0.3, AH / 2), (0, AH)], b, relief=False)
        el.rect(f, AW * 0.4, AH * 0.42, AW, AH * 0.58, b); spots = [(AW * 0.66, AH * 0.25, 0.4, a)]
    elif layout == "disc":
        el.rect(f, 0, 0, AW, AH, a); el.ellipse(f, AW / 2, AH / 2, 14, 14, b, relief=False); spots = [(AW / 2, AH / 2, 0.75, b)]
    elif layout == "quartered":
        el.quarterly(f, a, b); spots = [(AW * 0.25, AH * 0.25, 0.4, a), (AW * 0.75, AH * 0.75, 0.4, a)]
    elif layout == "bicolor":
        el.per_fess(f, a, b); spots = [(AW / 2, AH / 2, 0.85, None)]
    elif layout == "ermine":
        # 白貂：银底黑尾斑(纹章毛皮)
        el.rect(f, 0, 0, AW, AH, BONE)
        for j in range(5):
            for i in range(8):
                x, y = 4 + i * 7.5 + (3.75 if j % 2 else 0), 4 + j * 8
                el.poly(f, [(x, y - 1.6), (x + 1.0, y + 1.4), (x, y + 0.8), (x - 1.0, y + 1.4)], "#18181A", relief=False)
                el.ellipse(f, x, y - 2.2, 0.5, 0.5, "#18181A", relief=False)
        spots = [(AW / 2, AH / 2, 0.9, BONE)]
        el.ellipse(f, AW / 2, AH / 2, 13, 13, a); spots = [(AW / 2, AH / 2, 0.75, a)]
    elif layout == "vair":
        # 松鼠皮：蓝银相间的钟形
        el.rect(f, 0, 0, AW, AH, BONE)
        for j in range(5):
            for i in range(-1, 9):
                x, y = i * 7.5 + (3.75 if j % 2 else 0), j * 8
                el.poly(f, [(x, y + 8), (x + 1.5, y + 3), (x + 3, y + 1), (x + 4.5, y + 1), (x + 6, y + 3), (x + 7.5, y + 8)],
                        "#1F3A66", relief=False)
        el.poly(f, [(AW / 2 - 12, AH / 2 - 14), (AW / 2 + 12, AH / 2 - 14), (AW / 2 + 12, AH / 2 + 3), (AW / 2, AH / 2 + 15),
                    (AW / 2 - 12, AH / 2 + 3)], a)
        spots = [(AW / 2, AH / 2 - 1.5, 0.7, a)]
    elif layout == "stars":
        el.rect(f, 0, 0, AW, AH, a); spots = [("stars", 0, 0, a)]
    return spots


# ───────── 各文化 ─────────
# 每个文化：旗形池、构图池、色池(深/浅)、纹样画法(按落点和种子画，返回纹样签名)

def huaxia_charge(f, cx, cy, size, ink, ground, rnd, name):
    ch = seal_char(name)
    # 国号里有篆书字库收的字：写字的占十份(别的纹样十三份)，连五德牙旗算上约一半的旗有字(原来三份；同 FlagAncient.HuaxiaCharge)
    kind = rnd.choice((["glyph"] * 10 if ch else []) + ["constellation", "trigram", "ding", "bi", "yue", "sunmoon", "dragon",
                                                                     "bagua", "dipper", "sanchen", "sanchen", "longqi", "longqi"])
    s = size
    if kind == "glyph":
        holder = rnd.choice(["ring", "seal", "none"])
        if holder == "ring" and s > 0.6:
            fc.disc(f, cx, cy, 14 * s, ink, ground)
        elif holder == "seal" and s > 0.6:
            fc.seal(f, cx, cy, 13 * s, ink, ground)
        seal_glyph(f, ch, cx, cy + 0.4, 23 * s if holder != "none" else 28 * s, ink)
    elif kind == "constellation":
        constellation(f, cx, cy, 34 * s, ink, rnd)
    elif kind == "trigram":
        tri = rnd.choice(el.TRIGRAMS)
        for k, bit in enumerate(tri):
            y = cy + (k - 1) * 6 * s
            if bit == "1":
                el.rect(f, cx - 10 * s, y - 1.6 * s, cx + 10 * s, y + 1.6 * s, ink, True)
            else:
                el.rect(f, cx - 10 * s, y - 1.6 * s, cx - 2 * s, y + 1.6 * s, ink, True)
                el.rect(f, cx + 2 * s, y - 1.6 * s, cx + 10 * s, y + 1.6 * s, ink, True)
        kind = "trigram" + tri
    elif kind == "sanchen":
        el.sanchen(f, cx, cy, 34 * s, "#B8402A", BONE, ink, ground)
    elif kind == "longqi":
        # 龙旗：横龙戏珠，珠在旗杆一侧上方
        fc.charge(f, "dragon_banner.svg", ink, "#2A0C0A", cx + 3 * s, cy + 2 * s, 30 * s)
        el.ellipse(f, cx - 15 * s, cy - 10 * s, 3.2 * s, 3.2 * s, "#B8402A")
    elif kind == "bagua":
        el.bagua(f, cx, cy, 14 * s, ink); el.taiji(f, cx, cy, 6.5 * s, BONE, "#18181A")
    elif kind == "dipper":
        el.dipper(f, cx, cy, 34 * s, ink)
    elif kind == "ding":
        ding(f, cx, cy, 26 * s, ink)
    elif kind == "bi":
        bi_disc(f, cx, cy, 12 * s, ink, ground)
    elif kind == "yue":
        yue_axe(f, cx - 4 * s, cy, 28 * s, ink)
    elif kind == "sunmoon":
        el.sun_disc(f, cx - 8 * s, cy, 6 * s, "#B8402A", ink); el.moon_disc(f, cx + 8 * s, cy, 6 * s, BONE, ground)
    else:
        fc.disc(f, cx, cy, 14.5 * s, ink, ground)
        fc.charge(f, "dragon_banner.svg", ink, "#2A0C0A", cx, cy + 0.3, 23 * s)
    return kind


def nomad_charge(f, cx, cy, size, ink, ground, rnd, name):
    kind = rnd.choice(["tamga", "tamga", "tamga_sun", "falcon", "twin_tamga", "classic"])
    if kind == "classic":
        k = rnd.choice(list(el.TAMGA))
        el.tamga(f, cx, cy - 1 * size, 12 * size, ink, k)
        return "classic" + k
    if kind == "tamga":
        return "tamga" + str(tamga_gen(f, cx, cy, 13 * size, ink, rnd))
    if kind == "tamga_sun":
        el.sun_disc(f, cx, cy - 8 * size, 4.5 * size, ink, ink)
        return "tsun" + str(tamga_gen(f, cx, cy + 4 * size, 9 * size, ink, rnd))
    if kind == "twin_tamga":
        a = tamga_gen(f, cx - 9 * size, cy, 9 * size, ink, rnd)
        b = tamga_gen(f, cx + 9 * size, cy, 9 * size, ink, rnd)
        return "twin" + str(a) + str(b)
    fc.charge(f, "eagle_rising.svg", ink, "#2A2620", cx, cy, 28 * size)
    return "falcon"


def roma_charge(f, cx, cy, size, ink, ground, rnd, name):
    kind = rnd.choice(["eagle_letters", "eagle", "wreath_letters", "wolf", "letters"])
    initials = rnd.choice(["SPQ", "SPR", "SRP", "PQR", "SPA", "SPM", "SPV"])
    if kind == "eagle_letters":
        fc.charge(f, "eagle_rising.svg", ink, "#2A1A10", cx, cy - 4 * size, 19 * size)
        letters(f, initials, cx, cy + 12 * size, 7 * size, ink)
    elif kind == "eagle":
        fc.charge(f, "eagle_rising.svg", ink, "#2A1A10", cx, cy, 28 * size)
    elif kind == "wreath_letters":
        el.wreath(f, cx, cy, 13 * size, ink); letters(f, initials, cx, cy, 7 * size, ink)
    elif kind == "wolf":
        fc.charge(f, "wolf_porsanger.svg", ink, "#2A1A10", cx, cy, 24 * size)
    else:
        letters(f, initials, cx, cy, 11 * size, ink)
    return kind + initials


def egypt_charge(f, cx, cy, size, ink, ground, rnd, name):
    kind = rnd.choice(["winged_sun", "ankh", "scarab", "pyramid", "lotus", "ankh_pair", "sun_pyramid"])
    s = size
    if kind == "winged_sun":
        winged_sun(f, cx, cy, 36 * s, ink)
    elif kind == "ankh":
        ankh(f, cx, cy, 28 * s, ink)
    elif kind == "ankh_pair":
        ankh(f, cx - 7 * s, cy, 22 * s, ink); ankh(f, cx + 7 * s, cy, 22 * s, ink)
    elif kind == "scarab":
        scarab(f, cx, cy, 30 * s, ink)
    elif kind == "pyramid":
        pyramid(f, cx, cy, 30 * s, ink)
    elif kind == "sun_pyramid":
        el.ellipse(f, cx, cy - 7 * s, 4 * s, 4 * s, ink); pyramid(f, cx, cy + 4 * s, 26 * s, ink)
    else:
        lotus(f, cx, cy, 28 * s, ink)
    return kind


def japan_charge(f, cx, cy, size, ink, ground, rnd, name):
    return mon_gen(f, cx, cy, 13 * size, ink, ground, rnd)


def west_charge(f, cx, cy, size, ink, ground, rnd, name):
    pick = rnd.choice(["fleur", "eagle", "eagle2", "wolf", "roundels", "mullets", "pattee", "couped", "tower", "keys", "sword", "lozenges"])
    s = 24 * size
    if pick == "fleur":
        fc.charge(f, "fleur.svg", ink, GOLD_DARK, cx, cy, s)
    elif pick in ("eagle", "eagle2"):
        fc.charge(f, "eagle_double.svg" if pick == "eagle2" else "eagle_rising.svg", ink, "#46403A", cx, cy, s * 1.15)
    elif pick == "wolf":
        fc.charge(f, "wolf_porsanger.svg", ink, "#2A1A10", cx, cy, s)
    elif pick == "roundels":
        el.roundels(f, cx, cy, s, ink, 3)
    elif pick == "mullets":
        el.mullets(f, cx, cy, s, ink, 3)
    elif pick == "pattee":
        el.cross_pattee(f, cx, cy, s * 0.9, ink)
    elif pick == "couped":
        el.cross_couped(f, cx, cy, s * 0.85, ink)
    elif pick == "tower":
        el.tower(f, cx, cy, s, ink)
    elif pick == "keys":
        el.crossed_keys(f, cx, cy, s, ink)
    elif pick == "sword":
        el.sword_up(f, cx, cy, s * 1.1, ink)
    else:
        el.lozenges(f, cx, cy, s * 1.1, ink)
    return pick




def islam_charge(f, cx, cy, size, ink, ground, rnd, name):
    kind = rnd.choice(["crescent_star", "crescent", "crescent_tilt", "zulfiqar", "khatam", "crescent_stars", "khatam_ring"])
    s = size
    if kind.startswith("crescent"):
        el.crescent(f, cx - 3 * s, cy, 12 * s, ink, ground, tilt=(-0.6 if kind == "crescent_tilt" else 0.0))
        if kind == "crescent_star":
            el.khatam(f, cx + 9 * s, cy, 3.6 * s, ink)
        elif kind == "crescent_stars":
            for dy in (-6, 0, 6):
                el.star(f, cx + 9 * s, cy + dy * s, 3.2 * s, ink)
    elif kind == "zulfiqar":
        el.zulfiqar(f, cx, cy, 32 * s, ink)
    elif kind == "khatam_ring":
        el.ring(f, cx, cy, 13 * s, 1.0, ink); el.khatam(f, cx, cy, 8 * s, ink)
    else:
        el.khatam(f, cx, cy, 10 * s, ink); el.ellipse(f, cx, cy, 4 * s, 4 * s, ground, relief=False)
    return kind


# 各文化的色(依史)：底色池、纹样用的金属池；深浅不再分表，按明度算
SILVER, BRONZE, JADE = "#C8CCC4", "#A0683A", "#8FB09A"
CULTURES = {
    "华夏(古代)": {
        "shapes": ["plain", "plain", "swallowtail", "pennant", "yaqi"],
        "layouts": ["center", "center", "frame", "hoist_band", "disc", "bicolor"],
        # 五德正色(青赤黄白黑)与间色：朱、绛、绯、赭、缃、碧、苍、靛、紫、黛
        "colours": ["#7E1C18", "#1E1F24", "#2E5546", "#9C7A2C", "#CFC8B4", "#A0301E", "#6A1E2A", "#B04A30", "#7A3E22",
                    "#C8B070", "#2E6A5E", "#3A4E5A", "#22284E", "#4A2458", "#2A3A3E"],
        "metals": [GOLD, GOLD, SILVER, BRONZE, JADE], "darks": ["#2A0C0A", "#1E1F24", "#5A1410"],
        "charge": huaxia_charge, "names": ["大乾", "靖", "昭", "大华", "安", "康", "平", "大夏", "新", "嘉", "正", "吉", "祥", "大宁", "泰", "和"],
        "deco": ["clouds", "ruyi", "meander", "teeth", "sea", "none"],
    },
    "女真·游牧": {
        "shapes": ["plain", "plain", "pennant", "swallowtail", "tug"],
        "layouts": ["center", "center", "hoist_band", "bicolor", "frame", "disc"],
        # 长生天的青、白、黑、赭、草原绿、雪青、狼灰
        "colours": ["#2F4A6A", "#4A6A8A", "#18181A", "#6A3A22", "#2A5450", "#7A1A1A", "#D6CFBC", "#4A5A30", "#5A5A6E", "#8A6A3A"],
        "metals": [GOLD, SILVER, BRONZE], "darks": ["#18181A", "#2A1A10"],
        "charge": nomad_charge, "names": [], "deco": ["none", "none", "border"],
    },
    "罗马": {
        "shapes": ["vexillum", "vexillum", "plain", "swallowtail"],
        "layouts": ["center", "center", "frame", "hoist_band", "quartered", "triband_h"],
        # 帝紫、军团赤、金、白、暗绿、深蓝、青铜褐
        "colours": ["#7A1616", "#4A2458", "#5A1A1A", "#22284E", "#C8A04A", "#D6CFBC", "#24502E", "#6A3A2A", "#8A2A4A"],
        "metals": [GOLD, GOLD, SILVER, BRONZE], "darks": ["#2A0C0A", "#18181A"],
        "charge": roma_charge, "names": [], "deco": ["border", "none"],
    },
    "埃及": {
        "shapes": ["plain", "plain", "pennant", "swallowtail"],
        "layouts": ["center", "triband_h", "hoist_band", "frame", "disc", "chevron", "bicolor"],
        # 青金石、绿松石、红玉髓、孔雀石、赭、金、黑、亚麻白
        "colours": ["#1C3570", "#2E7A78", "#8A3020", "#2E6A40", "#A8782A", "#C8A04A", "#18181A", "#D6CFBC", "#1E4E4A"],
        "metals": [GOLD, GOLD, SILVER, BRONZE], "darks": ["#18181A", "#2A0C0A", "#1C3570"],
        "charge": egypt_charge, "names": [], "deco": ["border", "none", "zigzag"],
    },
    "日本": {
        "shapes": ["plain", "plain", "swallowtail", "nobori"],
        "layouts": ["center", "center", "disc", "hoist_band", "bicolor", "frame"],
        # 朱、绀、墨、白、紫、萌黄、茶、浅葱、海老茶
        "colours": ["#7E2A1E", "#22284E", "#18181A", "#D6CFBC", "#4A2458", "#6A7A30", "#6A4A2A", "#4A8A8A", "#5A2A22", "#C8A04A"],
        "metals": [GOLD, SILVER, "#D6CFBC"], "darks": ["#18181A", "#22284E"],
        "charge": japan_charge, "names": [], "deco": ["none", "none", "top_bar"],
    },
    "西方封建": {
        "shapes": ["plain", "plain", "swallowtail", "gonfanon", "pennant"],
        "layouts": ["center", "frame", "ermine", "vair"] + ["div:" + n for n in ("plain", "per_pale", "per_fess", "per_fess_wavy", "per_fess_embattled", "per_bend", "per_saltire", "quarterly", "gyronny", "chequy", "lozengy", "paly", "barry", "bendy", "fess", "fess_wavy", "fess_indented", "pale", "bend", "bend_sinister", "chevron", "cross", "saltire", "chief", "chief_embattled", "pile", "bordure")],
        # 纹章色：红蓝绿黑紫，加橙(tenné)、桑葚(sanguine)；金属：金银
        "colours": list(fg.COLOUR.values()) + ["#A85A22", "#6A1E3A", GOLD, BONE],
        "metals": [GOLD, BONE], "darks": list(fg.COLOUR.values()),
        "charge": west_charge, "names": [], "deco": ["none", "border"],
    },
    "伊斯兰": {
        "shapes": ["plain", "plain", "arched", "swallowtail", "pennant"],
        "layouts": ["center", "center", "hoist_band", "frame", "disc", "bicolor", "triband_h"],
        # 王朝色：白、黑、绿、红，加靛、赭、沙金、青绿
        "colours": ["#D6CFBC", "#141416", "#1F4A30", "#6E1E1E", "#22284E", "#7A4A22", "#B8945A", "#2E6A5E", "#3A2A4A"],
        "metals": [GOLD, GOLD, SILVER, BONE], "darks": ["#141416", "#1F4A30", "#6E1E1E"],
        "charge": islam_charge, "names": [], "deco": ["none", "border", "zigzag", "band"],
    },
}


def lum(c):
    r, g, b = fx.hexc(c)[:3]
    return (0.3 * r + 0.59 * g + 0.11 * b) / 255


def is_dark(c):
    return lum(c) < 0.42


def ink_for(spec, ground, rnd):
    """纹样色：深底用本文化的金属(金银铜玉轮着)，浅底用深色；明度差够大才用"""
    pool = spec["metals"] if is_dark(ground) else spec["darks"]
    choices = [c for c in pool if abs(lum(c) - lum(ground)) > 0.3] or (["#18181A"] if not is_dark(ground) else [GOLD])
    return rnd.choice(choices)


def design(culture, seed):
    """按种子抽一面旗的设计(只抽不画)"""
    spec = CULTURES[culture]
    rnd = random.Random(seed)
    shape = rnd.choice(spec["shapes"])
    layout = rnd.choice(spec["layouts"])
    if shape in ("pennant", "vexillum", "nobori", "tug") and layout not in ("center", "frame", "disc"):
        layout = "center"
    colours = spec["colours"]
    a = rnd.choice(colours)
    others = [x for x in colours if abs(lum(x) - lum(a)) > 0.18] or [x for x in colours if x != a]
    b = rnd.choice(others)
    if fg.looks_real("triband" if layout == "triband_h" else "triband_v" if layout == "triband_v" else layout, a, b):
        b = rnd.choice(others)
    c = rnd.choice([x for x in colours if x not in (a, b)] or [a])
    name = rnd.choice(spec["names"]) if spec["names"] else ""
    deco = rnd.choice(spec["deco"])
    damask = rnd.random() < 0.55
    frame2 = rnd.random() < 0.6
    corners = rnd.random() < 0.45
    return {"culture": culture, "seed": seed, "shape": shape, "layout": layout, "a": a, "b": b, "c": c, "name": name, "deco": deco,
            "damask": damask, "frame2": frame2, "corners": corners, "charge_seed": rnd.randrange(1 << 30)}


def render(d):
    spec = CULTURES[d["culture"]]
    f = fx.Flag("#000000")
    rnd = random.Random(d["charge_seed"])
    spots = lay(f, d["layout"], d["a"], d["b"], d["c"])
    if d.get("damask") and d["layout"] in ("center", "frame", "disc"):
        # 暗花：底色压暗一档的菱格(锦缎感)
        r_, g_, b_ = fx.hexc(d["a"])[:3]
        k = 0.86 if lum(d["a"]) > 0.5 else 0.8
        tone = (int(r_ * k), int(g_ * k), int(b_ * k))
        step = 8.0
        for i in range(-6, 14):
            x = i * step
            f.d.line([(x * R, 0), ((x + AH) * R, H)], fill=tone, width=R)
            f.d.line([((x + AH) * R, 0), (x * R, H)], fill=tone, width=R)
    if d["shape"] == "nobori":
        # 幟：竖长旗，左右两侧留空
        el.rect(f, 0, 0, AW * 0.3, AH, d["a"]); el.rect(f, AW * 0.7, 0, AW, AH, d["a"])
    sig = []
    for spot in spots:
        if spot[0] == "stars":
            ink = ink_for(spec, d["a"], random.Random(d["charge_seed"] + 1))
            el.star_circle(f, AW / 2, AH / 2, 11, ink, n=rnd.choice([5, 7, 9, 12]))
            sig.append("stars")
            continue
        cx, cy, size, ground = spot
        if ground is None:
            ground = d["a"]
            el.ellipse(f, cx, cy, 14 * size, 14 * size, d["c"])
            ground = d["c"]
        ink = ink_for(spec, ground, random.Random(d["charge_seed"] + 1))
        crnd = random.Random(d["charge_seed"])
        sig.append(spec["charge"](f, cx, cy, size, ink, ground, crnd, d["name"]))
    deco_color = ink_for(spec, d["a"], random.Random(d["charge_seed"] + 2))
    if d["deco"] == "clouds":
        fc.clouds(f, deco_color)
    elif d["deco"] == "ruyi":
        el.ruyi_corners(f, deco_color)
    elif d["deco"] == "meander":
        el.meander_border(f, deco_color)
    elif d["deco"] == "teeth":
        fc.teeth(f, deco_color, deco_color)
    elif d["deco"] == "sea":
        el.sea_cliff(f, deco_color, d["a"])
    elif d["deco"] == "border":
        f.border(deco_color, 0.8, 1.4)
    elif d["deco"] == "zigzag":
        el.zigzag_border(f, deco_color)
    elif d["deco"] == "band":
        fc.script_band(f, AH - 6.5, deco_color, d["a"])
    plain_edge = d["shape"] in ("plain", "swallowtail", "arched") and d["deco"] not in ("meander", "border", "zigzag")
    if d.get("frame2") and plain_edge:
        # 双线金边：外粗内细(前几版的精致处)
        f.border(deco_color, 1.0, 0.0)
        f.border(deco_color, 0.6, 2.2)
    if d.get("corners") and plain_edge and d["deco"] not in ("clouds", "ruyi"):
        culture = d["culture"]
        if culture.startswith("华夏"):
            fc.clouds(f, deco_color)
        elif culture == "伊斯兰":
            for (x, y) in ((5, 5), (AW - 5, 5), (5, AH - 5), (AW - 5, AH - 5)):
                el.khatam(f, x, y, 1.8, deco_color)
        elif culture == "埃及":
            for (x, y) in ((5, 5), (AW - 5, 5), (5, AH - 5), (AW - 5, AH - 5)):
                el.ellipse(f, x, y, 1.4, 1.4, deco_color)
        elif culture == "西方封建":
            for (x, y) in ((5, 5), (AW - 5, 5), (5, AH - 5), (AW - 5, AH - 5)):
                el.cross_couped(f, x, y, 3.4, deco_color)
    elif d["deco"] == "top_bar":
        el.rect(f, 0, 0, AW, 3, deco_color)
    shape = d["shape"]
    extras = None
    if shape == "yaqi":
        shape, extras = "plain", streamers(fx.hexc(deco_color))
    elif shape == "vexillum":
        extras = fringe(fx.hexc(GOLD))
    elif shape == "tug":
        shape, extras = "plain", streamers(fx.hexc("#18181A"))
    elif shape == "nobori":
        shape = "nobori_cut"
    d["signature"] = (d["layout"], sig[0] if sig else "", fg.hue(d["a"]), fg.hue(d["b"]))
    if shape == "nobori_cut":
        img = finish_shaped(f, "plain")
        return img
    return finish_shaped(f, shape, extras)


def distinct(signature, taken):
    """同文化两国至少两处不同(构图、主纹、底色、辅色)"""
    for other in taken:
        same = sum(1 for x, y in zip(signature, other) if x == y)
        if same >= 3:
            return False
    return True


def nations(culture, count, base=1):
    """给一个文化排 count 国的旗：撞了就换种子"""
    out, taken, seed, rerolls = [], [], base + SEED_SHIFT * 1000, 0
    while len(out) < count:
        d = design(culture, seed * 7919 + 13)
        img = render(d)
        if distinct(d["signature"], taken):
            out.append(img)
            taken.append(d["signature"])
        else:
            rerolls += 1
        seed += 1
    return out, rerolls


def font(size):
    return ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", size)


def modern_row(count):
    import flag_modern as fm  # noqa: WPS433
    rnd = random.Random(2026 + SEED_SHIFT)
    out = []
    for i in range(count):
        n = fm.nation(101 + i * 17 + SEED_SHIFT * 1000)
        out.append(fm.flag(n, rnd.choice(list(fm.IDEOLOGY)))[0])
    return out


def crop2x(im):
    """整数倍放大(2 倍，一格 = 4 像素)，只留旗面那一条"""
    big = im.resize((im.width * 2, im.height * 2), Image.NEAREST)
    return big.crop((0, 32, big.width, big.height - 32))


def sheet(per=12, cols=6):
    groups = [list(CULTURES)[:4], list(CULTURES)[4:] + ["近代"]]
    outs, report = [], []
    cw, ch, head, gap = 240, 176, 120, 14
    for gi, names in enumerate(groups):
        rows = (per + cols - 1) // cols
        img = Image.new("RGBA", (head + cols * cw, len(names) * (rows * ch + gap)), (46, 44, 40, 255))
        dr = ImageDraw.Draw(img)
        for r, culture in enumerate(names):
            if culture == "近代":
                flags, rerolls = modern_row(per), 0
            else:
                flags, rerolls = nations(culture, per)
            report.append(f"{culture}: {per} 国，重抽 {rerolls} 次")
            y0 = r * (rows * ch + gap)
            dr.text((10, y0 + rows * ch // 2 - 10), culture, font=font(17), fill=(226, 210, 170, 255))
            for i, im in enumerate(flags):
                img.alpha_composite(crop2x(im), (head + (i % cols) * cw, y0 + (i // cols) * ch))
        out = os.path.join(HERE, "flag_variety_%s.png" % "ab"[gi])
        img.convert("RGB").save(out)
        outs.append(out)
    return outs, report


if __name__ == "__main__":
    path, report = sheet()
    print(path)
    print("\n".join(report))
