"""史实剧本真旗：1937 年(WorldMaps/eras/sino_japanese.json 的 84 个政权)。
只给预设剧本用(按政权 id 取旗)，随机生成的国家不用。照 1937 年的实际国旗画，原色、像素正式旗。
例外：德意志国按用户定用黑白红三色旗(1933—1935 年与卐字旗并用的国旗)，不画法西斯标志。
军阀与地方政权名义上都用中华民国国旗；殖民地照宗主国国旗或该地的蓝船旗加地徽(地徽简化成圆章)。

用法：python Tools/IconForge/flag_historic_1937.py → GameResources/ui/flags/hist_1937_<id>.png、预览 flag_historic_1937.png
"""
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flag_formal as fx  # noqa: E402
import flag_creator as fc  # noqa: E402
import flag_elements as el  # noqa: E402
import flag_variety as fv  # noqa: E402
import flag_modern as fm  # noqa: E402

AW, AH, R = fx.AW, fx.AH, fx.R
W_, RD, BL, YL, GR, BK = "#FFFFFF", "#C8102E", "#0A3A8C", "#FFCC00", "#007A3D", "#111111"


def F(color):
    return fx.Flag(color)


def hbands(f, cols, weights=None):
    weights = weights or [1] * len(cols)
    total, y = sum(weights), 0.0
    for c, w in zip(cols, weights):
        h = AH * w / total
        el.rect(f, 0, y, AW, y + h, c)
        y += h


def vbands(f, cols, weights=None):
    weights = weights or [1] * len(cols)
    total, x = sum(weights), 0.0
    for c, w in zip(cols, weights):
        ww = AW * w / total
        el.rect(f, x, 0, x + ww, AH, c)
        x += ww


def nordic(f, field, cross, inner=None, w=6.0):
    el.cross(f, field, cross, nordic=True, w=w)
    if inner:
        el.rect(f, AH / 2 - w / 4, 0, AH / 2 + w / 4, AH, inner)
        el.rect(f, 0, AH / 2 - w / 4, AW, AH / 2 + w / 4, inner)


def union_jack(f, x0, y0, x1, y1):
    w, h = x1 - x0, y1 - y0
    el.rect(f, x0, y0, x1, y1, "#012169")
    d = f.d
    for a, b in (((x0, y0), (x1, y1)), ((x1, y0), (x0, y1))):
        d.line([(a[0] * R, a[1] * R), (b[0] * R, b[1] * R)], fill=fx.hexc(W_), width=int(h * 0.2 * R))
        d.line([(a[0] * R, a[1] * R), (b[0] * R, b[1] * R)], fill=fx.hexc(RD), width=int(h * 0.07 * R))
    el.rect(f, x0 + w / 2 - h * 0.17, y0, x0 + w / 2 + h * 0.17, y1, W_)
    el.rect(f, x0, y0 + h / 2 - h * 0.17, x1, y0 + h / 2 + h * 0.17, W_)
    el.rect(f, x0 + w / 2 - h * 0.1, y0, x0 + w / 2 + h * 0.1, y1, RD)
    el.rect(f, x0, y0 + h / 2 - h * 0.1, x1, y0 + h / 2 + h * 0.1, RD)


def ensign(field, badge=None):
    """英国船旗：左上米字，旗尾地徽(简化圆章)"""
    def make():
        f = F(field)
        union_jack(f, 0, 0, AW / 2, AH / 2)
        if badge:
            el.ellipse(f, AW * 0.75, AH / 2, 7, 7, W_)
            badge(f, AW * 0.75, AH / 2)
        return f
    return make


def roc():
    f = F("#D21F26")
    el.rect(f, 0, 0, AW / 2, AH / 2, "#00238C")
    fm.white_sun(f, AW / 4, AH / 4, 7.5, W_, "#00238C", 12)
    return f


def hammer_sickle(f, cx, cy, s, color):
    """镰刀锤子：镰刃是一段粗弧(开口朝右上)、短柄朝左下；锤柄斜穿镰刃，锤头横在右上"""
    r = s * 0.36
    arc = [(cx + r * math.cos(math.radians(a)), cy + r * math.sin(math.radians(a))) for a in range(-40, 216, 12)]
    el.line(f, arc, s * 0.13, color)
    el.line(f, [(cx - r * 0.8, cy + r * 0.75), (cx - r * 1.25, cy + r * 1.25)], s * 0.12, color)
    el.line(f, [(cx - r * 0.95, cy + r * 0.95), (cx + r * 0.55, cy - r * 0.55)], s * 0.1, color)
    hx, hy = cx + r * 0.55, cy - r * 0.55
    el.poly(f, [(hx - r * 0.55, hy - r * 0.05), (hx - r * 0.05, hy - r * 0.55), (hx + r * 0.25, hy - r * 0.25), (hx - r * 0.25, hy + r * 0.25)], color)


def ussr():
    f = F("#CC0000")
    hammer_sickle(f, 9, 10, 9, "#FFD700")
    el.star(f, 9, 3.5, 2.2, "#FFD700")
    return f


def ccp():
    f = F("#CC0000")
    hammer_sickle(f, 11, 11, 12, "#FFD700")
    return f


def japan():
    f = F(W_)
    el.ellipse(f, AW / 2, AH / 2, AH * 0.3, AH * 0.3, "#BC002D")
    return f


def taeguk():
    f = F(W_)
    el.taiji(f, AW / 2, AH / 2, 10, "#CD2E3A", "#0047A0")
    f.d.ellipse([(AW / 2 - 10) * R, (AH / 2 - 10) * R, (AW / 2 + 10) * R, (AH / 2 + 10) * R], outline=fx.hexc(W_), width=1)
    for (cx, cy, tri) in ((9, 7, "111"), (AW - 9, AH - 7, "000"), (AW - 9, 7, "010"), (9, AH - 7, "101")):
        for k, bit in enumerate(tri):
            y = cy + (k - 1) * 2.2
            if bit == "1":
                el.rect(f, cx - 3.6, y - 0.6, cx + 3.6, y + 0.6, BK, True)
            else:
                el.rect(f, cx - 3.6, y - 0.6, cx - 0.5, y + 0.6, BK, True)
                el.rect(f, cx + 0.5, y - 0.6, cx + 3.6, y + 0.6, BK, True)
    return f


def manchukuo():
    f = F("#FFD700")
    hbands_box(f, 0, 0, AW / 3, AH / 2, ["#D00000", "#0033A0", W_, BK])
    return f


def hbands_box(f, x0, y0, x1, y1, cols):
    h = (y1 - y0) / len(cols)
    for i, c in enumerate(cols):
        el.rect(f, x0, y0 + i * h, x1, y0 + (i + 1) * h, c)


def mengjiang_1936():
    f = F("#1F3A8A")
    w = AW / 2 / 3
    for i, c in enumerate(["#C8202A", "#F8C300", W_]):
        el.rect(f, i * w, 0, (i + 1) * w, AH / 2, c)
    return f


def soyombo(f, cx, cy, s, color):
    """索永布(简化)：火、日、月、三角、横、阴阳、横、三角，两侧竖条"""
    for dx in (-0.12, 0, 0.12):
        el.poly(f, [(cx + (dx - 0.06) * s, cy - 0.32 * s), (cx + dx * s, cy - 0.48 * s), (cx + (dx + 0.06) * s, cy - 0.32 * s)], color)
    el.ellipse(f, cx, cy - 0.24 * s, 0.07 * s, 0.07 * s, color)
    el.crescent(f, cx, cy - 0.12 * s, 0.09 * s, color, "#CC0000", tilt=-1.57)
    el.poly(f, [(cx - 0.12 * s, cy - 0.04 * s), (cx + 0.12 * s, cy - 0.04 * s), (cx, cy + 0.06 * s)], color)
    el.rect(f, cx - 0.14 * s, cy + 0.08 * s, cx + 0.14 * s, cy + 0.12 * s, color, True)
    el.taiji(f, cx, cy + 0.24 * s, 0.1 * s, color, "#CC0000")
    el.rect(f, cx - 0.14 * s, cy + 0.36 * s, cx + 0.14 * s, cy + 0.4 * s, color, True)
    for dx in (-0.2, 0.2):
        el.rect(f, cx + dx * s - 0.03 * s, cy - 0.04 * s, cx + dx * s + 0.03 * s, cy + 0.42 * s, color, True)


def mpr():
    f = F("#CC0000")
    soyombo(f, AW / 2, AH / 2, 34, "#FFD700")
    return f


def tibet():
    f = F("#0047AB")
    cx, cy = AW / 2, AH * 0.5
    for i in range(12):
        a = math.radians(-180 + i * 15)
        b = math.radians(-180 + (i + 1) * 15)
        el.poly(f, [(cx, cy), (cx + 80 * math.cos(a), cy + 80 * math.sin(a)), (cx + 80 * math.cos(b), cy + 80 * math.sin(b))],
                "#D7141A" if i % 2 == 0 else "#0047AB", relief=False)
    el.poly(f, [(AW * 0.2, AH), (cx, AH * 0.52), (AW * 0.8, AH)], W_)
    el.ellipse(f, cx, AH * 0.42, 5, 5, "#FFD700")
    for dx in (-8, 8):
        el.ellipse(f, cx + dx, AH * 0.72, 3.2, 2.4, W_)
    el.rect(f, 0, 0, AW, 1.4, "#FFD700"); el.rect(f, 0, AH - 1.4, AW, AH, "#FFD700"); el.rect(f, 0, 0, 1.4, AH, "#FFD700")
    return f


def plain(color):
    return lambda: F(color)


def h(*cols, weights=None):
    def make():
        f = F(cols[0]); hbands(f, list(cols), weights); return f
    return make


def v(*cols, weights=None):
    def make():
        f = F(cols[0]); vbands(f, list(cols), weights); return f
    return make


def with_(base, extra):
    def make():
        f = base(); extra(f); return f
    return make


def portugal():
    f = F("#006600")
    el.rect(f, AW * 0.4, 0, AW, AH, "#FF0000")
    el.ring(f, AW * 0.4, AH / 2, 8, 1.2, "#FFCC00")
    el.poly(f, [(AW * 0.4 - 4.5, AH / 2 - 5), (AW * 0.4 + 4.5, AH / 2 - 5), (AW * 0.4 + 4.5, AH / 2 + 1.5), (AW * 0.4, AH / 2 + 5.5),
                (AW * 0.4 - 4.5, AH / 2 + 1.5)], W_)
    el.rect(f, AW * 0.4 - 3.5, AH / 2 - 4, AW * 0.4 + 3.5, AH / 2 + 3, "#FF0000")
    return f


def italy():
    f = F(GR); vbands(f, ["#009246", W_, "#CE2B37"])
    el.poly(f, [(AW / 2 - 4.5, AH / 2 - 6), (AW / 2 + 4.5, AH / 2 - 6), (AW / 2 + 4.5, AH / 2 + 2), (AW / 2, AH / 2 + 6),
                (AW / 2 - 4.5, AH / 2 + 2)], "#0033A0")
    el.poly(f, [(AW / 2 - 3.6, AH / 2 - 5.2), (AW / 2 + 3.6, AH / 2 - 5.2), (AW / 2 + 3.6, AH / 2 + 1.6), (AW / 2, AH / 2 + 5),
                (AW / 2 - 3.6, AH / 2 + 1.6)], "#CE2B37", relief=False)
    el.rect(f, AW / 2 - 0.8, AH / 2 - 5, AW / 2 + 0.8, AH / 2 + 4.5, W_)
    el.rect(f, AW / 2 - 3.5, AH / 2 - 1.5, AW / 2 + 3.5, AH / 2, W_)
    return f


def france():
    f = F(W_); vbands(f, ["#002395", W_, "#ED2939"]); return f


def badge_star(color):
    return lambda f, x, y: el.star(f, x, y, 4.2, color)


def badge_disc(color):
    return lambda f, x, y: el.ellipse(f, x, y, 4.2, 4.2, color)


def badge_boat(color):
    return lambda f, x, y: (el.poly(f, [(x - 4, y + 1), (x + 4, y + 1), (x + 2.5, y + 3), (x - 2.5, y + 3)], color),
                            el.poly(f, [(x, y - 4), (x, y + 0.8), (x + 3, y + 0.8)], color))


def badge_lion(color):
    return lambda f, x, y: (el.ellipse(f, x, y + 1, 3.6, 2.2, color), el.ellipse(f, x - 3, y - 1.5, 1.8, 1.8, color),
                            el.rect(f, x - 3, y + 2, x - 2, y + 4, color, True), el.rect(f, x + 2, y + 2, x + 3, y + 4, color, True))


FLAGS = {
    "roc": roc, "jinsui": roc, "jicha": roc, "shandong": roc, "sichuan": roc, "yunnan": roc, "guangxi": roc, "ningxia": roc,
    "qinghai": roc, "xinjiang": roc, "ccp": ccp, "tibet": tibet,
    "japan": japan, "taiwan_gg": japan, "kwantung": japan, "manchukuo": manchukuo, "mengjiang": mengjiang_1936,
    "jidong": h("#E03C31", "#FFD100", "#0072CE", W_, BK), "korea": taeguk, "ussr": ussr, "mpr": mpr,
    "siam": h("#ED1C24", W_, "#241D4F", W_, "#ED1C24", weights=[1, 1, 2, 1, 1]),
    "philippines": lambda: with_(h("#0038A8", "#CE1126"), lambda f: (el.poly(f, [(0, 0), (AW * 0.43, AH / 2), (0, AH)], W_, relief=False),
                                                                        fm.white_sun(f, AW * 0.15, AH / 2, 4.5, "#FCD116", W_, 8),
                                                                        el.star(f, 2.5, 3.5, 1.5, "#FCD116"), el.star(f, 2.5, AH - 3.5, 1.5, "#FCD116"),
                                                                        el.star(f, AW * 0.36, AH / 2, 1.5, "#FCD116")))(),
    "afghanistan": lambda: with_(v(BK, "#D32011", "#007A36"), lambda f: (el.wreath(f, AW / 2, AH / 2, 7, W_), el.tower(f, AW / 2, AH / 2, 8, W_)))(),
    "iran": lambda: with_(h("#239F40", W_, "#DA0000"), lambda f: (el.ellipse(f, AW / 2 + 2, AH / 2 - 2, 2.2, 2.2, "#F7C600"),
                                                                    el.ellipse(f, AW / 2 - 1, AH / 2 + 1.5, 4.2, 2.2, "#C89B2A"),
                                                                    el.line(f, [(AW / 2 + 3, AH / 2 + 1), (AW / 2 + 5, AH / 2 - 4)], 0.8, "#C89B2A")))(),
    "british_india": ensign("#00247D", badge_star("#FFD700")), "burma": ensign("#00247D", badge_disc("#E3A321")),
    "ceylon": ensign("#00247D", badge_disc("#8A5A2A")), "malaya": lambda: with_(h(W_, "#CC0000", "#FFCC00", BK),
                                                                               lambda f: (el.ellipse(f, AW / 2, AH / 2, 6, 4, W_),
                                                                                          el.ellipse(f, AW / 2, AH / 2, 4, 2.6, "#E39B2A")))(),
    "hongkong": ensign("#00247D", badge_boat("#7A4A22")), "aden": ensign("#00247D", badge_boat("#2A5A8A")),
    "palestine": ensign("#00247D", badge_disc("#3A6A3A")), "cyprus": ensign("#00247D", badge_lion("#C8102E")),
    "sudan": lambda: with_(lambda: F("#00247D"), lambda f: union_jack(f, 0, 0, AW, AH))(),
    "british_east_africa": ensign("#00247D", badge_lion("#C8102E")), "nigeria": ensign("#00247D", badge_disc("#008751")),
    "rhodesia": ensign("#00247D", badge_lion("#B8860B")),
    "indochina": lambda: with_(lambda: F("#FFCC00"), lambda f: (el.rect(f, 0, 0, AW / 3, AH / 2, W_), el.rect(f, 0, 0, AW / 9, AH / 2, "#002395"),
                                                                 el.rect(f, AW * 2 / 9, 0, AW / 3, AH / 2, "#ED2939")))(),
    "syria": lambda: with_(h("#007A3D", W_, BK), lambda f: [el.star(f, AW / 2 + dx, AH / 2, 2.6, "#CE1126") for dx in (-10, 0, 10)])(),
    "algeria": france, "french_west_africa": france, "french_equatorial_africa": france,
    "tunisia": lambda: with_(plain("#E70013"), lambda f: (el.ellipse(f, AW / 2, AH / 2, 9, 9, W_),
                                                           el.crescent(f, AW / 2 + 0.5, AH / 2, 6.5, "#E70013", W_),
                                                           el.star(f, AW / 2 + 2.6, AH / 2, 3, "#E70013")))(),
    "morocco": lambda: with_(plain("#C1272D"), lambda f: el.line(f, [(AW / 2 + 9 * math.cos(math.radians(-90 + i * 144)),
                                                                       AH / 2 + 9 * math.sin(math.radians(-90 + i * 144))) for i in range(6)],
                                                                      1.2, "#006233"))(),
    "dutch_east_indies": h("#AE1C28", W_, "#21468B"), "netherlands": h("#AE1C28", W_, "#21468B"),
    "belgian_congo": lambda: with_(plain("#0A4AA6"), lambda f: el.star(f, AW / 2, AH / 2, 9, "#FFD100"))(),
    "angola": portugal, "mozambique": portugal, "macau": portugal, "goa": portugal, "portugal": portugal,
    "libya": italy, "italian_east_africa": italy, "italy": italy,
    "ethiopia": lambda: with_(h("#078930", "#FCDD09", "#DA121A"), lambda f: badge_lion("#FCDD09")(f, AW / 2, AH / 2))(),
    "turkey": lambda: with_(plain("#E30A17"), lambda f: (el.crescent(f, AW * 0.38, AH / 2, 9, W_, "#E30A17"), el.star(f, AW * 0.52, AH / 2, 3.4, W_)))(),
    "iraq": lambda: with_(h(BK, W_, "#007A3D"), lambda f: (el.poly(f, [(0, 0), (AW * 0.2, AH / 3), (AW * 0.2, AH * 2 / 3), (0, AH)], "#CE1126", relief=False),
                                                            el.star(f, AW * 0.08, AH * 0.4, 2, W_, n=7), el.star(f, AW * 0.08, AH * 0.6, 2, W_, n=7)))(),
    "saudi": lambda: with_(plain("#006C35"), lambda f: (fc.script_band(f, AH / 2 - 4, W_, "#006C35"), el.rect(f, AW * 0.2, AH / 2 + 5, AW * 0.8, AH / 2 + 6.2, W_, True),
                                                         el.rect(f, AW * 0.2, AH / 2 + 4, AW * 0.24, AH / 2 + 7.5, W_, True)))(),
    "yemen": lambda: with_(plain("#CE1126"), lambda f: (el.rect(f, AW * 0.2, AH / 2 + 2, AW * 0.8, AH / 2 + 3.4, W_, True),
                                                         [el.star(f, AW / 2 + dx, AH / 2 - 5, 2, W_) for dx in (-12, -6, 0, 6, 12)]))(),
    "oman": plain("#C8102E"),
    "egypt": lambda: with_(plain("#006C35"), lambda f: (el.crescent(f, AW / 2 - 3, AH / 2, 10, W_, "#006C35"),
                                                         [el.star(f, AW / 2 + 5, AH / 2 + dy, 2.2, W_) for dy in (-5, 0, 5)]))(),
    "south_africa": lambda: with_(h("#E87722", W_, "#002395"), lambda f: (el.rect(f, AW / 2 - 6, AH / 2 - 2, AW / 2 - 2, AH / 2 + 2, "#012169"),
                                                                            el.rect(f, AW / 2 - 1.5, AH / 2 - 2, AW / 2 + 1.5, AH / 2 + 2, "#E87722"),
                                                                            el.rect(f, AW / 2 + 2, AH / 2 - 2, AW / 2 + 6, AH / 2 + 2, "#007A4D")))(),
    "uk": lambda: with_(lambda: F("#012169"), lambda f: union_jack(f, 0, 0, AW, AH))(),
    "ireland": v("#169B62", W_, "#FF883E"), "france": france, "belgium": v(BK, "#FDDA24", "#EF3340"),
    "germany": h(BK, W_, "#DD0000"), "austria": h("#ED2939", W_, "#ED2939"),
    "czechoslovakia": lambda: with_(h(W_, "#D7141A"), lambda f: el.poly(f, [(0, 0), (AW / 2, AH / 2), (0, AH)], "#11457E", relief=False))(),
    "poland": h(W_, "#DC143C"),
    "danzig": lambda: with_(plain("#D21034"), lambda f: (el.cross_couped(f, AW * 0.25, AH * 0.45, 7, W_), el.cross_couped(f, AW * 0.25, AH * 0.75, 7, W_),
                                                          el.crown_small(f, AW * 0.25, AH * 0.17) if hasattr(el, "crown_small") else
                                                          el.poly(f, [(AW * 0.25 - 3, AH * 0.22), (AW * 0.25 - 3, AH * 0.1), (AW * 0.25 - 1, AH * 0.16),
                                                                      (AW * 0.25, AH * 0.08), (AW * 0.25 + 1, AH * 0.16), (AW * 0.25 + 3, AH * 0.1),
                                                                      (AW * 0.25 + 3, AH * 0.22)], "#FFD700")))(),
    "hungary": lambda: with_(h("#CE2939", W_, "#477050"), lambda f: (el.poly(f, [(AW / 2 - 3, AH / 2 - 4), (AW / 2 + 3, AH / 2 - 4), (AW / 2 + 3, AH / 2 + 1.5),
                                                                                    (AW / 2, AH / 2 + 4.5), (AW / 2 - 3, AH / 2 + 1.5)], "#CE2939"),
                                                                       el.cross_couped(f, AW / 2 + 1.2, AH / 2 - 0.5, 3, W_)))(),
    "romania": v("#002B7F", "#FCD116", "#CE1126"), "bulgaria": h(W_, "#00966E", "#D62612"),
    "yugoslavia": h("#0C4076", W_, "#C6363C"),
    "albania": lambda: with_(plain("#E41E20"), lambda f: fc.charge(f, "eagle_double.svg", fx.hexc(BK), fx.hexc("#3A0A0A"), AW / 2, AH / 2, 30))(),
    "greece": lambda: with_(plain("#0D5EAF"), lambda f: el.cross_couped(f, AW / 2, AH / 2, 80, W_) if False else
                            (el.rect(f, AW / 2 - 3.2, 0, AW / 2 + 3.2, AH, W_), el.rect(f, 0, AH / 2 - 3.2, AW, AH / 2 + 3.2, W_)))(),
    "spain_republic": h("#C60B1E", "#FFC400", "#6A2D7E"),
    "spain_nationalist": h("#C60B1E", "#FFC400", "#C60B1E", weights=[1, 2, 1]),
    "denmark": lambda: with_(lambda: F("#C8102E"), lambda f: nordic(f, "#C8102E", W_))(),
    "norway": lambda: with_(lambda: F("#BA0C2F"), lambda f: nordic(f, "#BA0C2F", W_, "#00205B", w=8))(),
    "sweden": lambda: with_(lambda: F("#006AA7"), lambda f: nordic(f, "#006AA7", "#FECC00"))(),
    "finland": lambda: with_(lambda: F(W_), lambda f: nordic(f, W_, "#003580"))(),
}


def finish_true(f):
    original = fx.grade_colors
    fx.grade_colors = lambda arr: arr
    try:
        return fx.finish(f, colors=24)
    finally:
        fx.grade_colors = original


def build():
    import io, json  # noqa: E401
    src = os.path.join(os.path.dirname(os.path.dirname(HERE)), "WorldMaps", "eras", "sino_japanese.json")
    polities = json.load(io.open(src, encoding="utf-8"))["polities"]
    out = []
    for p in polities:
        make = FLAGS.get(p["id"])
        if make is None:
            print("no flag for", p["id"])
            continue
        f = make()
        out.append((p["id"], p["zh"], finish_true(f)))
    return out


def sheet(flags, cols=8):
    cw, ch = 240, 196
    rows = (len(flags) + cols - 1) // cols
    img = Image.new("RGBA", (cols * cw, rows * ch), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 14)
    for i, (pid, zh, im) in enumerate(flags):
        x, y = (i % cols) * cw, (i // cols) * ch
        img.alpha_composite(fv.crop2x(im), (x, y))
        tw = d.textlength(zh, font=font)
        d.text((x + 120 - tw / 2, y + 176), zh, font=font, fill=(220, 214, 200, 255))
    out = os.path.join(HERE, "flag_historic_1937.png")
    img.convert("RGB").save(out)
    return out


if __name__ == "__main__":
    flags = build()
    print(len(flags), "flags")
    print(sheet(flags))
    if "--write" in sys.argv:
        dest = os.path.join(os.path.dirname(os.path.dirname(HERE)), "GameResources", "ui", "flags")
        for pid, zh, im in flags:
            im.save(os.path.join(dest, "hist_1937_" + pid + ".png"))
