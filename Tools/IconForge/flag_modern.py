"""近代国家的旗(样品)：民族层 + 执政党层。
  · 民族层(立国时定，换党不动)：构图、两色民族色；
  · 执政党层(随执政党理念换)：党色占构图里的"党位"(角块、旗头三角、中带、旗头竖带、外框)，党徽(本理念纹样池里按种子抽)落在党位或中央。
同一国换党仍认得出(构图、民族色不变)；同一理念下不同国家也分得开(构图、民族色、纹样各抽)。
理念纹样只用寓意物(星、齿轮麦穗、玫瑰、鸽、火炬、钱币、橡叶、天平、王冠、交剑……)，不画现实政党或国家的标志(锤镰、束棒等)。

用法：python Tools/IconForge/flag_modern.py   → flag_modern.png(行=国家，列=执政理念)、flag_modern_same.png(同理念 12 国)
"""
import math
import os
import random
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flag_formal as fx  # noqa: E402
import flag_forge as ff  # noqa: E402
import flag_creator as fc  # noqa: E402
import flag_elements as el  # noqa: E402
import flag_variety as fv  # noqa: E402
import flag_gallery as fg  # noqa: E402

AW, AH, R = fx.AW, fx.AH, fx.R
GOLD, BONE = fc.GOLD, fc.BONE
INK = "#18181A"

# 民族色：深色一、浅色一(浅的是"底"或带)
NATION_DARK = ["#1E3A2A", "#22284E", "#3E2650", "#2A5450", "#5A2E1A", "#18181A", "#4A3A1E", "#2E5A7A", "#5A1E2A", "#3A4A2A",
               "#1E4E5A", "#4A4A52"]
NATION_LIGHT = ["#D6CFBC", "#9C7A3A", "#B8945A", "#A8B0A0", "#7A9AB0", "#C08A3A", "#8AA070", "#B0A070", "#C8C0D0"]
# 民族层构图：每种给出"党位"(党色铺哪、党徽落哪)
NATION_LAYOUTS = ["triband_h", "triband_v", "canton", "hoist_triangle", "hoist_band", "frame", "bicolor", "nordic"]

# 执政理念：党色与纹样池(每项是画法名)
IDEOLOGY = {
    "共产主义": ("#C8102E", ["star", "star_canton_ring", "wreath_star", "star_circle"]),
    "社会主义": ("#A6192E", ["cog_wheat", "cog", "wreath_cog", "book"]),
    "社会民主": ("#E03C31", ["rose", "wreath_rose", "rose_star"]),
    "社会自由": ("#2E86C1", ["dove", "rising_sun", "book"]),
    "自由意志": ("#F2A900", ["torch", "torch_stars", "star"]),
    "资本主义": ("#00843D", ["coins", "anchor", "cog"]),
    "保守自由": ("#1F4E9C", ["oak", "wreath_oak", "anchor"]),
    "中间派": ("#7A3E9D", ["ring", "star_arc", "star_circle"]),
    "保守主义": ("#002868", ["crown", "wreath_crown", "oak"]),
    "宗教民主": ("#F4F1E6", ["radiance", "wreath_radiance"]),
    "威权主义": ("#4A4A4F", ["sword", "sword_laurel", "eagle"]),
    "军国主义": ("#141414", ["crossed_swords", "eagle", "wreath_sword"]),
}
COLUMN_ORDER = ["共产主义", "社会主义", "社会民主", "社会自由", "资本主义", "保守主义", "宗教民主", "军国主义"]


def finish_true(f):
    """近代国旗用原色(用户 11-29："现代国旗还是用原色")：不套冷峻旧铜调色"""
    original = fx.grade_colors
    fx.grade_colors = lambda arr: arr
    try:
        return fx.finish(f, colors=24)
    finally:
        fx.grade_colors = original


def flat_old(f, fn, cx, cy, h, ink):
    """旧图标(玫瑰、橡叶、鸽……)只取剪影，铺单色(真旗的徽都是平涂单色)"""
    layer = fx.old_emblem(getattr(ff, fn))
    hh = int(h * fx.R)
    ww = max(1, int(layer.width * hh / layer.height))
    alpha = layer.resize((ww, hh), Image.LANCZOS).split()[3].point(lambda v: 255 if v > 120 else 0)
    x, y = int(cx * fx.R - ww / 2), int(cy * fx.R - hh / 2)
    f.img.paste(fx.hexc(ink) if isinstance(ink, str) else ink, (x, y, x + ww, y + hh), alpha)
    f.emblem.paste(255, (x, y), alpha)


def emblem(f, kind, cx, cy, s, ink, ground):
    """党徽：s = 占用尺寸(格)。近代旗照真旗：平涂单色，不加月桂环"""
    if kind.startswith("wreath_"):
        kind = kind[len("wreath_"):]
    if kind in ("sword_laurel",):
        kind = "sword"

    def old(fn, h):
        flat_old(f, fn, cx, cy, h, ink)
    if kind == "plum":
        # 梅花：五瓣，中心留底色
        fv.el.mon_kikyo(f, cx, cy, s * 0.34, ink, ground)
    elif kind == "star":
        el.star(f, cx, cy, s * 0.48, ink)
    elif kind == "star_canton_ring":
        el.ring(f, cx, cy, s * 0.5, s * 0.06, ink); el.star(f, cx, cy, s * 0.34, ink)
    elif kind == "wreath_star":
        el.wreath(f, cx, cy, s * 0.5, ink); el.star(f, cx, cy - s * 0.04, s * 0.32, ink)
    elif kind == "star_circle":
        el.star_circle(f, cx, cy, s * 0.4, ink, n=7, size=s * 0.09)
    elif kind == "cog_wheat":
        old("em_cog_wheat", s)
    elif kind == "cog":
        el.cog(f, cx, cy, s * 0.4, ink, ground)
    elif kind == "wreath_cog":
        el.wreath(f, cx, cy, s * 0.5, ink); el.cog(f, cx, cy, s * 0.25, ink, ground)
    elif kind == "book":
        el.book(f, cx, cy, s * 0.8, ink, ground)
    elif kind == "rose":
        old("em_rose", s)
    elif kind == "wreath_rose":
        el.wreath(f, cx, cy, s * 0.5, ink); old("em_rose", s * 0.62)
    elif kind == "rose_star":
        old("em_rose", s * 0.8); el.star_arc(f, cx, cy + s * 0.1, s * 0.5, ink, n=5, size=s * 0.06)
    elif kind == "dove":
        old("em_dove", s * 0.85)
    elif kind == "rising_sun":
        el.rising_sun(f, cx, cy + s * 0.2, s * 0.25, ink)
    elif kind == "torch":
        old("em_torch", s)
    elif kind == "torch_stars":
        old("em_torch", s * 0.85); el.star(f, cx - s * 0.35, cy - s * 0.2, s * 0.08, ink); el.star(f, cx + s * 0.35, cy - s * 0.2, s * 0.08, ink)
    elif kind == "coins":
        old("em_coins", s * 0.85)
    elif kind == "anchor":
        el.anchor(f, cx, cy, s * 0.9, ink)
    elif kind == "oak":
        old("em_oak", s)
    elif kind == "wreath_oak":
        el.wreath(f, cx, cy, s * 0.5, ink); old("em_oak", s * 0.6)
    elif kind == "ring":
        old("em_ring", s * 0.9)
    elif kind == "star_arc":
        el.star_arc(f, cx, cy + s * 0.15, s * 0.42, ink, n=5, size=s * 0.09)
    elif kind == "crown":
        old("em_crown_blue", s * 0.75)
    elif kind == "wreath_crown":
        el.wreath(f, cx, cy, s * 0.5, ink); old("em_crown_blue", s * 0.48)
    elif kind == "radiance":
        old("em_radiance", s)
    elif kind == "wreath_radiance":
        el.wreath(f, cx, cy, s * 0.5, ink); old("em_radiance", s * 0.6)
    elif kind == "sword":
        el.sword_up(f, cx, cy, s * 0.95, ink)
    elif kind == "sword_laurel":
        el.wreath(f, cx, cy, s * 0.5, ink); el.sword_up(f, cx, cy, s * 0.8, ink)
    elif kind == "eagle":
        fc.charge(f, "eagle_rising.svg", ink, "#2A2620", cx, cy, s * 0.95)
    elif kind == "crossed_swords":
        for sign in (-1, 1):
            el.line(f, [(cx - sign * s * 0.35, cy + s * 0.38), (cx + sign * s * 0.35, cy - s * 0.38)], s * 0.07, ink)
            el.line(f, [(cx - sign * s * 0.42, cy + s * 0.2), (cx - sign * s * 0.18, cy + s * 0.42)], s * 0.06, ink)
    elif kind == "wreath_sword":
        el.wreath(f, cx, cy, s * 0.5, ink); el.sword_up(f, cx, cy, s * 0.7, ink)


def light(c):
    return fv.lum(c) >= 0.55


# 近代国旗用的"旗色"(饱和、清楚)，各文明按自己的传统偏重(用户 11-29："为什么颜色这么单调")
FLAG_COLOURS = {
    # 与史实真旗(flag_historic_1937)同一套：取真旗里常见的那几种
    "red": "#CE1126", "crimson": "#C8102E", "scarlet": "#ED2939", "white": "#FFFFFF", "royal": "#0038A8", "navy": "#00247D",
    "sky": "#75AADB", "green": "#007A3D", "forest": "#006C35", "yellow": "#FCD116", "gold": "#FFD700", "orange": "#E87722",
    "black": "#111111", "maroon": "#8D153A", "teal": "#00877A", "purple": "#6A2D7E",
    "qing": "#0A2A8C",   # 青：青天白日那种深青
}
CIV_COLOURS = {
    # 各文明的代表色(重复=权重)：文明靠自己的色系认出来(用户 11-29："每个文明都有自己的代表的颜色和倾向的色系")
    # 华夏近代：赤、青、白、金、黑(青天白日的青、铁血十八星的黑与金)
    "华夏": ["red", "red", "red", "qing", "qing", "white", "yellow", "gold", "black"],
    "日本": ["white", "white", "white", "crimson", "crimson", "red", "navy", "black"],
    "游牧": ["sky", "sky", "sky", "yellow", "yellow", "gold", "white", "red"],
    "罗马": ["purple", "purple", "crimson", "crimson", "gold", "gold", "white", "maroon"],
    "埃及": ["red", "red", "white", "white", "black", "black", "gold", "green"],
    "西方": ["royal", "royal", "navy", "white", "white", "red", "red", "yellow"],
    "伊斯兰": ["green", "green", "green", "forest", "white", "white", "black", "red"],
}


def hue_name(c):
    """粗分色名(查撞真实国旗用)：按明度饱和度与色相自动算"""
    import colorsys  # noqa: WPS433
    r, g, b = [x / 255 for x in fx.hexc(c)[:3]]
    h, l, sat = colorsys.rgb_to_hls(r, g, b)
    if l > 0.85 or (sat < 0.2 and l > 0.6):
        return "white"
    if l < 0.15 or (sat < 0.2 and l < 0.35):
        return "black"
    deg = h * 360
    if deg < 15 or deg >= 330:
        return "red"
    if deg < 40:
        return "orange"
    if deg < 70:
        return "yellow"
    if deg < 170:
        return "green"
    if deg < 260:
        return "blue"
    return "purple"


def collides(layout, cols):
    names = tuple(hue_name(c) for c in cols)
    if layout == "triband_v":
        return ("v",) + names in fg.REAL_TRIBANDS
    if layout == "triband_h":
        return ("h",) + names in fg.REAL_TRIBANDS
    if layout == "nordic":
        return names[:2] in {("red", "white"), ("blue", "yellow"), ("blue", "white"), ("white", "blue"), ("red", "blue"),
                             ("white", "red"), ("yellow", "red"), ("green", "yellow"), ("red", "yellow")}
    if layout == "bicolor":
        return set(names[:2]) in ({"white", "red"}, {"red", "yellow"}, {"blue", "yellow"}, {"white", "blue"})
    if layout in ("center_cross", "saltire"):
        return names[:2] in {("red", "white"), ("white", "red"), ("blue", "white"), ("white", "blue"), ("blue", "yellow"),
                             ("white", "black"), ("yellow", "black")}
    return False


def ink_on(ground, rnd):
    if light(ground):
        return rnd.choice(["#111111", "#111111", "#00247D", "#CE1126"])
    return rnd.choice(["#FFFFFF", "#FFFFFF", "#FCD116", "#FFD700"])


def nation(seed):
    rnd = random.Random(seed)
    return {"layout": rnd.choice(NATION_LAYOUTS), "dark": rnd.choice(NATION_DARK), "light": rnd.choice(NATION_LIGHT),
            "seed": rnd.randrange(1 << 30)}


# ───────── 理念的设计倾向(用户 11-29："不同的理念也有不同的旗帜图案和设计倾向") ─────────
# 共产：党色铺满旗面、旗杆上角一枚金星/徽，底下一道民族色；社会主义：民族色条带正中一枚国徽(月桂、齿轮麦穗)；
# 自由派与中间派：素净的民族旗，约一半不加徽；保守(君主)：正中本文明的王徽(华夏龙、日本菊、西方戴冠盾……)；
# 宗教民主：本文明的信仰纹(十字、新月加经文带、太极、鸟居……)；威权：正中一个党色大圆章；
# 军国：深色旗面、一道粗斜带、旗杆上角金剑或金星——不用"红底白圆"那种格局(那是法西斯旗的样子)。
IDEOLOGY_STYLE = {
    "共产主义": "communist", "社会主义": "socialist", "社会民主": "liberal", "社会自由": "liberal", "自由意志": "liberal",
    "资本主义": "liberal", "保守自由": "liberal", "中间派": "liberal", "保守主义": "monarchist", "宗教民主": "religious",
    "威权主义": "authoritarian", "军国主义": "militarist",
}


def chrysanthemum(f, cx, cy, r, ink, ground):
    """菊：十六瓣圆头瓣、金色(皇家菊纹)；不画成放射芒(放射白芒在青底上就成了青天白日)"""
    gold = FLAG_COLOURS["gold"]
    for i in range(16):
        a = math.radians(i * 22.5)
        el.ellipse(f, cx + r * 0.68 * math.cos(a), cy + r * 0.68 * math.sin(a), r * 0.2, r * 0.2, gold)
    el.ellipse(f, cx, cy, r * 0.6, r * 0.6, gold)
    el.ring(f, cx, cy, r * 0.6, 0.8, ground, relief=False)
    el.ellipse(f, cx, cy, r * 0.22, r * 0.22, gold)


def torii(f, cx, cy, s, ink):
    el.rect(f, cx - s * 0.5, cy - s * 0.42, cx + s * 0.5, cy - s * 0.32, ink, True)
    el.rect(f, cx - s * 0.4, cy - s * 0.22, cx + s * 0.4, cy - s * 0.15, ink, True)
    for dx in (-0.3, 0.3):
        el.rect(f, cx + dx * s - s * 0.05, cy - s * 0.35, cx + dx * s + s * 0.05, cy + s * 0.45, ink, True)


def crown_over(f, cx, cy, s, ink):
    el.poly(f, [(cx - s * 0.3, cy), (cx - s * 0.3, cy - s * 0.18), (cx - s * 0.15, cy - s * 0.08), (cx, cy - s * 0.24),
                (cx + s * 0.15, cy - s * 0.08), (cx + s * 0.3, cy - s * 0.18), (cx + s * 0.3, cy)], ink)


def royal_symbol(f, n, cx, cy, s, ink, ground):
    """君主制/保守：本文明的王徽"""
    civ, rnd = n["civ"], random.Random(n["seed"] + 41)
    if civ == "华夏":
        fc.charge(f, "dragon_banner.svg", fx.hexc(ink), fx.hexc("#2A0C0A"), cx + s * 0.06, cy, s * 0.95)
        el.ellipse(f, cx - s * 0.38, cy - s * 0.3, s * 0.08, s * 0.08, FLAG_COLOURS["red"] if hue_name(ground) != "red" else FLAG_COLOURS["gold"])
    elif civ == "日本":
        chrysanthemum(f, cx, cy, s * 0.5, ink, ground)
    elif civ == "游牧":
        nomad_sun(f, cx, cy + s * 0.05, s * 0.2, ink); crown_over(f, cx, cy - s * 0.28, s * 0.6, ink)
    elif civ in ("罗马", "埃及"):
        fc.charge(f, "eagle_rising.svg", fx.hexc(ink), fx.hexc(ink), cx, cy + s * 0.06, s * 0.75)
        crown_over(f, cx, cy - s * 0.32, s * 0.5, ink)
    elif civ == "西方":
        shield(f, cx, cy + s * 0.06, s * 0.8, ground if hue_name(ground) != hue_name(ink) else "#FFFFFF", ink, rnd)
        crown_over(f, cx, cy - s * 0.4, s * 0.55, ink)
    else:  # 伊斯兰
        el.crescent(f, cx - s * 0.06, cy + s * 0.04, s * 0.34, ink, ground); el.khatam(f, cx + s * 0.16, cy + s * 0.04, s * 0.1, ink)
        crown_over(f, cx, cy - s * 0.34, s * 0.5, ink)


def faith_symbol(f, n, cx, cy, s, ink, ground):
    """宗教民主：本文明的信仰纹"""
    civ = n["civ"]
    if civ in ("西方", "罗马"):
        el.cross_couped(f, cx, cy, s * 0.55, ink)
    elif civ in ("伊斯兰", "埃及"):
        el.crescent(f, cx - s * 0.05, cy - s * 0.08, s * 0.3, ink, ground); el.star(f, cx + s * 0.16, cy - s * 0.08, s * 0.09, ink)
        fc.script_band(f, cy + s * 0.32, ink, ground)
    elif civ == "华夏":
        el.taiji(f, cx, cy, s * 0.3, "#FFFFFF" if hue_name(ground) != "white" else FLAG_COLOURS["qing"], "#111111")
    elif civ == "日本":
        torii(f, cx, cy, s * 0.8, ink)
    else:
        nomad_sun(f, cx, cy, s * 0.2, ink)


def communist_flag(n, party):
    """共产：民族色是红的就党色铺满、旗杆上角金星、底边一道浅色；民族色不是红的就留民族色旗面，旗杆上角一个红角块配金星
    (文明的色系不因换成共产就消失)"""
    rnd = random.Random(n["seed"] + 51)
    nat = n["dark"]
    kind = rnd.choice(["star", "star_arc", "star_cog", "stars"])
    if hue_name(nat) == "red":
        f = fx.Flag(party)
        if rnd.random() < 0.6:
            el.rect(f, 0, AH * 0.82, AW, AH, n["light"])
        ground, cx, cy = party, AW * 0.17, AH * 0.26
    else:
        f = fx.Flag(nat)
        el.rect(f, 0, 0, AW * 0.4, AH * 0.5, FLAG_COLOURS["red"])
        ground, cx, cy = FLAG_COLOURS["red"], AW * 0.2, AH * 0.25
    gold = FLAG_COLOURS["gold"] if hue_name(ground) != "yellow" else FLAG_COLOURS["red"]
    if kind == "star":
        el.star(f, cx, cy, 5.5, gold)
    elif kind == "star_arc":
        el.star(f, cx, cy - 0.5, 4.2, gold); el.star_arc(f, cx, cy + 4.5, 5.5, gold, n=3, size=1.3)
    elif kind == "star_cog":
        el.cog(f, cx, cy, 4.6, gold, ground); el.star(f, cx, cy, 2.0, gold)
    else:
        for i in range(3):
            el.star(f, cx - 4 + i * 4, cy, 1.8, gold)
    return finish_true(f)


def militarist_flag(n, party):
    """军国：深色旗面、一道粗斜带、旗杆上角金剑或金星"""
    rnd = random.Random(n["seed"] + 61)
    field = n["dark"] if fv.lum(n["dark"]) < 0.35 else FLAG_COLOURS["black"]
    band = party if hue_name(party) != hue_name(field) else n["light"]
    f = fx.Flag(field)
    f.d.line([(0, AH * R), (AW * R, 0)], fill=fx.hexc(FLAG_COLOURS["gold"]), width=int(13 * R))
    f.d.line([(0, AH * R), (AW * R, 0)], fill=fx.hexc(band), width=int(10 * R))
    gold = FLAG_COLOURS["gold"]
    if rnd.random() < 0.5:
        el.sword_up(f, AW * 0.16, AH * 0.3, 14, gold)
    else:
        el.star(f, AW * 0.16, AH * 0.28, 5, gold)
    return finish_true(f)


# ───────── 社会主义(用户 11-29："比如社会主义，现代的话")：照现实社会主义国家旗的几种格局，色仍按文明 ─────────
# 1 民族三色正中红星(南斯拉夫式)  2 民族条带正中国徽：麦穗环里齿轮或星(东德式)  3 红旗、旗杆或底边一道民族色、上角小金星(加盟共和国式)
# 4 星上交叉劳动工具：齿轮麦穗、书与锄(莫桑比克式，不画锤镰)  5 半齿轮托星配麦穗(安哥拉式，不照抄)
def wheat_wreath(f, cx, cy, r, ink):
    """麦穗环：两支长麦穗沿圆弧弯上来，底部打结，顶上留口"""
    for side in (-1, 1):
        stem = [(cx + side * r * math.sin(math.radians(a)), cy + r * math.cos(math.radians(a))) for a in range(10, 161, 15)]
        el.line(f, stem, 1.0, ink)
        for a in range(35, 156, 20):
            x, y = cx + side * r * math.sin(math.radians(a)), cy + r * math.cos(math.radians(a))
            el.ellipse(f, x + side * 0.7, y, 1.15, 0.85, ink)
            el.ellipse(f, x - side * 0.7, y + 0.6, 1.0, 0.8, ink)
    el.rect(f, cx - 2.2, cy + r - 0.6, cx + 2.2, cy + r + 1.2, ink, True)


def hoe(f, x0, y0, x1, y1, ink):
    el.line(f, [(x0, y0), (x1, y1)], 1.0, ink)
    el.poly(f, [(x1 - 1.5, y1 - 2.5), (x1 + 2.5, y1 - 0.5), (x1 + 1.2, y1 + 1.4), (x1 - 2.2, y1)], ink)


def socialist_flag(n, party):
    civ = n["civ"]
    rnd = random.Random(n["seed"] + 71)
    red = to_palette(FLAG_COLOURS["red"], civ)
    gold = FLAG_COLOURS["gold"]
    dark, lite, third = n["dark"], n["light"], n.get("third", n["dark"])
    variant = n.get("socialist_variant") or rnd.choice(["tricolour_star", "emblem", "republic", "tools", "half_cog"])
    f = fx.Flag(dark)
    if variant == "tricolour_star":
        mid = lite if hue_name(lite) != "red" else third
        el.triband(f, dark, mid, third if third != dark else lite)
        el.star(f, AW / 2, AH / 2, 11, red if hue_name(mid) != "red" else gold)
        if hue_name(mid) != "red":
            el.star(f, AW / 2, AH / 2, 11, red)
            f.d.polygon([(x * R, y * R) for x, y in el.star_pts(AW / 2, AH / 2, 11, 0.42)], outline=fx.hexc(gold), width=int(0.8 * R))
    elif variant == "emblem":
        el.triband(f, dark, lite, third if third != dark else dark)
        ground = lite
        ink = gold if fv.lum(ground) < 0.6 else ("#111111" if hue_name(ground) != "red" else gold)
        el.ellipse(f, AW / 2, AH / 2, 10.5, 10.5, red if hue_name(ground) != "red" else dark, relief=False)
        wheat_wreath(f, AW / 2, AH / 2 - 0.5, 9.5, gold)
        if rnd.random() < 0.5:
            el.cog(f, AW / 2, AH / 2 - 0.5, 4.4, gold, red if hue_name(ground) != "red" else dark)
        else:
            el.star(f, AW / 2, AH / 2 - 0.5, 4.6, gold)
    elif variant == "republic":
        f = fx.Flag(red)
        stripe = dark if hue_name(dark) != "red" else lite
        if rnd.random() < 0.5:
            el.rect(f, 0, 0, AW * 0.18, AH, stripe)
            el.star(f, AW * 0.3, AH * 0.22, 3.6, gold)
        else:
            el.rect(f, 0, AH * 0.72, AW, AH, stripe)
            el.star(f, AW * 0.14, AH * 0.22, 3.6, gold)
    elif variant == "tools":
        low = lite if hue_name(lite) != hue_name(dark) else third
        # 红白黑绿两条加红三角：太像莫桑比克、巴勒斯坦——下条换金色
        if {hue_name(dark), hue_name(low)} <= {"red", "white", "black", "green"}:
            low = gold
        el.per_fess(f, dark, low)
        el.poly(f, [(0, 0), (AW * 0.42, AH / 2), (0, AH)], red, relief=False)
        cx, cy = AW * 0.15, AH / 2
        el.star(f, cx, cy, 7.5, gold)
        if rnd.random() < 0.5:
            el.cog(f, cx, cy + 0.5, 2.6, "#111111", gold)
        else:
            el.rect(f, cx - 2.6, cy - 1.2, cx + 2.6, cy + 1.8, "#FFFFFF", True)
            hoe(f, cx - 3.5, cy + 3.5, cx + 3.2, cy - 3.2, "#111111")
    else:  # half_cog
        low = dark if hue_name(dark) != "red" else "#111111"
        if hue_name(low) == "black":
            low = lite if hue_name(lite) not in ("red", "black") else FLAG_COLOURS["navy"]   # 红上黑下配半齿轮是安哥拉国旗
        el.per_fess(f, red, low)
        cx, cy = AW / 2, AH / 2
        for i in range(8):
            a = math.radians(200 + i * 20)
            el.poly(f, [(cx + 8.2 * math.cos(a - 0.12), cy + 8.2 * math.sin(a - 0.12)), (cx + 10 * math.cos(a - 0.08), cy + 10 * math.sin(a - 0.08)),
                        (cx + 10 * math.cos(a + 0.08), cy + 10 * math.sin(a + 0.08)), (cx + 8.2 * math.cos(a + 0.12), cy + 8.2 * math.sin(a + 0.12))], gold)
        pts = [(cx + 8.4 * math.cos(math.radians(a)), cy + 8.4 * math.sin(math.radians(a))) for a in range(195, 346, 10)]
        el.line(f, pts, 1.6, gold)
        el.star(f, cx, cy - 1.5, 4.6, gold)
        for dx in (-1, 1):
            el.line(f, [(cx + dx * 2, cy + 6), (cx + dx * 8, cy + 1)], 1.0, gold)
    return finish_true(f), variant


def socialist_sheet():
    """七个文明 × 五种社会主义格局"""
    variants = ["tricolour_star", "emblem", "republic", "tools", "half_cog"]
    labels = ["三色红星", "条带国徽", "红旗民族条", "星与工具", "半齿轮托星"]
    cw, ch, head, top = 200, 146, 70, 24
    img = Image.new("RGBA", (head + len(variants) * cw, top + len(CIV) * ch), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for c, lab in enumerate(labels):
        tw = d.textlength(lab, font=font(14))
        d.text((head + c * cw + 100 - tw / 2, 3), lab, font=font(14), fill=(226, 210, 170, 255))
    for r, civ in enumerate(CIV):
        n = civ_nation(civ, 5300 + r * 19 + fv.SEED_SHIFT * 1000)
        d.text((8, top + r * ch + 55), civ, font=font(15), fill=(226, 210, 170, 255))
        for c, v in enumerate(variants):
            n["socialist_variant"] = v
            im, _ = socialist_flag(n, IDEOLOGY["社会主义"][0])
            big = im.resize((im.width * 2, im.height * 2), Image.NEAREST).crop((0, 32, 240, 208)).resize((200, 146), Image.NEAREST)
            img.alpha_composite(big, (head + c * cw, top + r * ch))
    out = os.path.join(HERE, "flag_socialist.png")
    img.convert("RGB").save(out)
    return out


# ───────── 华夏各理念(用户 11-29："华夏的其他理念呢") ─────────
# 自由派/中间派：五色共和的多色横条(色序随国、不照五色旗)、或素旗配小嘉禾；威权：正中圆章里铁血星或金芒日；
# 军国：铁血星(武昌革命军旗的传统)；宗教：太极、八卦环、法轮。
REAL_WUSE = ("red", "yellow", "blue", "white", "black")


def huaxia_bands(n, rnd):
    """五色共和式：五条横带，从华夏色里取五色、打乱次序(不排成红黄蓝白黑)"""
    cols = [FLAG_COLOURS[k] for k in ("red", "yellow", "qing", "white", "black")]
    for _ in range(10):
        rnd.shuffle(cols)
        if tuple(hue_name(c) for c in cols) != REAL_WUSE:
            break
    f = fx.Flag(cols[0])
    for i, c in enumerate(cols):
        el.rect(f, 0, AH * i / 5, AW, AH * (i + 1) / 5, c)
    return f


def dharma_wheel(f, cx, cy, r, ink, ground):
    el.ring(f, cx, cy, r, 1.4, ink)
    for i in range(8):
        a = math.radians(i * 45)
        el.line(f, [(cx, cy), (cx + r * math.cos(a), cy + r * math.sin(a))], 1.0, ink)
        el.ellipse(f, cx + r * 1.12 * math.cos(a), cy + r * 1.12 * math.sin(a), r * 0.12, r * 0.12, ink)
    el.ellipse(f, cx, cy, r * 0.25, r * 0.25, ink)


def huaxia_ideology_flag(n, ideology, style, party):
    """华夏专属的处理；返回 (True, 图) 表示已画，None 表示照通用的画(结果图在 civ_flag 里会被截下来，所以另给一个"已画"的标记)"""
    rnd = random.Random(n["seed"] + sum(map(ord, ideology)) + 3)
    gold = FLAG_COLOURS["gold"]
    if style == "liberal":
        pick = rnd.random()
        if pick < 0.4:
            f = huaxia_bands(n, rnd)
            if rnd.random() < 0.4:
                disc = FLAG_COLOURS["qing"] if rnd.random() < 0.5 else FLAG_COLOURS["red"]
                el.ellipse(f, AW / 2, AH / 2, 10, 10, disc, relief=False)
                el.ring(f, AW / 2, AH / 2, 10, 1.0, FLAG_COLOURS["gold"], relief=False)
                jiahe(f, AW / 2, AH / 2 + 0.5, 17, FLAG_COLOURS["gold"])
            return True, finish_true(f)
        if pick < 0.7:
            f = fx.Flag(n["dark"])
            ink = ink_on(n["dark"], rnd)
            jiahe(f, AW / 2, AH / 2 + 1, 30, ink)
            return True, finish_true(f)
        return None
    if style == "authoritarian":
        f = fx.Flag(n["dark"])
        if hue_name(n["light"]) != hue_name(n["dark"]):
            el.rect(f, 0, AH * 0.75, AW, AH, n["light"])
        disc = party if hue_name(party) != hue_name(n["dark"]) else FLAG_COLOURS["white"]
        el.ellipse(f, AW / 2, AH * 0.42, 11, 11, disc, relief=False)
        if rnd.random() < 0.5:
            iron_star(f, AW / 2, AH * 0.42, 8.5, "#111111" if hue_name(disc) != "black" else FLAG_COLOURS["red"], gold, rnd.choice([7, 8, 10, 11]))
        else:
            white_sun(f, AW / 2, AH * 0.42, 8, gold if hue_name(disc) != "yellow" else FLAG_COLOURS["red"], disc, rnd.choice([8, 9, 10, 14]))
        return True, finish_true(f)
    if style == "militarist":
        field = FLAG_COLOURS["red"] if rnd.random() < 0.5 else "#111111"
        f = fx.Flag(field)
        if field == "#111111":
            f.d.line([(0, AH * R), (AW * R, 0)], fill=fx.hexc(FLAG_COLOURS["red"]), width=int(9 * R))
        iron_star(f, AW * 0.3 if field != "#111111" else AW * 0.2, AH * 0.5 if field != "#111111" else AH * 0.28,
                  11 if field != "#111111" else 7, "#111111" if field != "#111111" else FLAG_COLOURS["red"], gold, rnd.choice([7, 8, 10, 11, 12]))
        return True, finish_true(f)
    if style == "religious":
        f = fx.Flag(n["dark"])
        ink = ink_on(n["dark"], rnd)
        pick = rnd.choice(["taiji", "bagua", "wheel"])
        if pick == "taiji":
            el.taiji(f, AW / 2, AH / 2, 8, "#FFFFFF" if hue_name(n["dark"]) != "white" else FLAG_COLOURS["qing"], "#111111")
        elif pick == "bagua":
            el.bagua(f, AW / 2, AH / 2, 13, ink); el.taiji(f, AW / 2, AH / 2, 5.5, "#FFFFFF", "#111111")
        else:
            dharma_wheel(f, AW / 2, AH / 2, 10, ink, n["dark"])
        return True, finish_true(f)
    return None


def huaxia_ideology_sheet(per=4):
    """行=十二种执政理念，列=四个华夏国家"""
    ideos = list(IDEOLOGY)
    cw, ch, head, top = 200, 146, 90, 6
    img = Image.new("RGBA", (head + per * cw, top + len(ideos) * ch), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    nations = []
    for k in range(per):
        n = civ_nation("华夏", 6100 + k * 23 + fv.SEED_SHIFT * 1000)
        n["minimal"] = False
        nations.append(n)
    for r, ideo in enumerate(ideos):
        d.text((8, top + r * ch + 60), ideo, font=font(14), fill=(226, 210, 170, 255))
        for c, n in enumerate(nations):
            im = civ_flag(n, ideo)
            big = im.resize((im.width * 2, im.height * 2), Image.NEAREST).crop((0, 32, 240, 208)).resize((200, 146), Image.NEAREST)
            img.alpha_composite(big, (head + c * cw, top + r * ch))
    out = os.path.join(HERE, "flag_huaxia_ideologies.png")
    img.convert("RGB").save(out)
    return out


# 执政党党徽里本文明没有的东西换成本文明的(用户 11-29："华夏那个老鹰是干嘛的")
CIV_PARTY_SWAP = {
    "华夏": {"eagle": "sword", "crown": "star_canton_ring", "wreath_crown": "star", "rose": "plum", "wreath_rose": "plum",
             "rose_star": "plum", "radiance": "star", "wreath_radiance": "star"},
    "日本": {"eagle": "sword", "rose": "plum", "wreath_rose": "plum", "rose_star": "plum", "crown": "ring", "wreath_crown": "ring"},
    "伊斯兰": {"eagle": "sword", "crown": "star", "wreath_crown": "star", "radiance": "star", "wreath_radiance": "star"},
    "游牧": {"crown": "star", "wreath_crown": "star", "rose": "star", "wreath_rose": "star"},
}


def flag(n, ideology):
    party, pool = IDEOLOGY[ideology]
    if n.get("civ"):
        party = to_palette(party, n["civ"])
    style = IDEOLOGY_STYLE.get(ideology, "liberal") if n.get("civ") else None
    if n.get("civ") == "华夏" and style in ("liberal", "authoritarian", "militarist", "religious"):
        special = huaxia_ideology_flag(n, ideology, style, party)
        if special is not None:
            return special[1], style
    if style == "communist":
        return communist_flag(n, party), "communist"
    if style == "militarist":
        return militarist_flag(n, party), "militarist"
    if style == "socialist":
        return socialist_flag(n, party)
    rnd = random.Random(n["seed"] * 31 + sum(map(ord, ideology)))
    kind = rnd.choice(pool)
    kind = CIV_PARTY_SWAP.get(n.get("civ"), {}).get(kind, kind)
    # 日本文明不配放射光芒的日轮(太像旭日旗)
    if n.get("civ") == "日本" and kind in ("radiance", "wreath_radiance", "rising_sun"):
        kind = "star"
    f = fx.Flag("#000000")
    dark, lite = n["dark"], n["light"]
    third = n.get("third", dark)
    layout = n["layout"]
    # 泛阿拉伯色(红白黑绿)的旗头三角/人字最容易撞巴勒斯坦、苏丹、约旦；绿底红圆撞孟加拉：换掉三角或圆的颜色
    pan_arab = {"red", "white", "black", "green"}
    if layout in ("hoist_triangle", "chevron") and {hue_name(dark), hue_name(lite), hue_name(third)} <= pan_arab             and hue_name(party) in ("red", "green", "black"):
        party = "#FFD700" if hue_name(dark) != "yellow" else "#FFFFFF"
    if layout == "disc" and hue_name(dark) == "green" and hue_name(party) == "red":
        party = "#FFFFFF"
    # 单色旗面上的圆撞现实极简旗(白底红圆是日本、蓝底黄圆是帕劳……)：圆换本文明里对比够、又不撞的颜色
    if layout == "disc" and (hue_name(dark), "disc", hue_name(party), "center") in REAL_MINIMAL:
        cands = [third, lite] + [FLAG_COLOURS[k] for k in CIV_COLOURS.get(n.get("civ"), [])] + ["#111111", "#FFD700"]
        for c in cands:
            if abs(fv.lum(c) - fv.lum(dark)) > 0.3 and (hue_name(dark), "disc", hue_name(c), "center") not in REAL_MINIMAL:
                party = c
                break
    # 党位：党色铺在构图的这一块，党徽落在这里
    if layout == "triband_h":
        # 实际画出的三条(中带是党色)撞了真实国旗：下带换成浅色或深色
        if collides("triband_h", [dark, party, third]):
            third = lite if not collides("triband_h", [dark, party, lite]) else dark
        el.triband(f, dark, party, third); spot = (AW / 2, AH / 2, 12, party)
    elif layout == "triband_v":
        right = dark if not collides("triband_v", [party, lite, dark]) else third
        el.triband(f, party, lite, right, vertical=True); spot = (AW / 6, AH / 2, 14, party)
    elif layout == "canton":
        # 角块配横条最容易撞：多哥(绿黄条红角)、乌拉圭/希腊(白蓝条)、美国/利比里亚/马来西亚(红白条)
        if {hue_name(dark), hue_name(lite)} in ({"green", "yellow"}, {"white", "blue"}, {"red", "white"}):
            alt = [c for c in [third] + [FLAG_COLOURS[k] for k in CIV_COLOURS.get(n.get("civ"), [])]
                   if {hue_name(dark), hue_name(c)} not in ({"green", "yellow"}, {"white", "blue"}, {"red", "white"})
                   and abs(fv.lum(c) - fv.lum(dark)) > 0.2]
            if alt:
                lite = alt[0]
        if n.get("civ") == "华夏" and hue_name(dark) == "red" and hue_name(party) == "blue":
            party = FLAG_COLOURS["black"]      # 赤底青角块是中华民国国旗的格局
        el.barry(f, dark, lite, 5); el.rect(f, 0, AH * 0.8, AW, AH, third); el.rect(f, 0, 0, AW * 0.45, AH * 0.6, party)
        spot = (AW * 0.225, AH * 0.3, 15, party)
    elif layout == "hoist_triangle":
        el.rect(f, 0, 0, AW, AH / 2, dark); el.rect(f, 0, AH / 2, AW, AH, lite)
        el.poly(f, [(0, 0), (AW * 0.45, AH / 2), (0, AH)], party, relief=False); spot = (AW * 0.14, AH / 2, 13, party)
    elif layout == "hoist_band":
        el.rect(f, 0, 0, AW, AH / 2, dark); el.rect(f, 0, AH / 2, AW, AH, third); el.rect(f, AW * 0.62, 0, AW, AH, lite)
        el.rect(f, 0, 0, AW * 0.32, AH, party)
        spot = (AW * 0.16, AH / 2, 15, party)
    elif layout == "frame":
        el.bordure(f, dark, party, 4); el.rect(f, 4, AH / 2 - 3, AW - 4, AH / 2 + 3, lite); spot = (AW / 2, AH / 2, 20, None)
    elif layout == "bicolor":
        el.per_fess(f, dark, lite); spot = (AW / 2, AH / 2, 20, None)
    elif layout == "field":
        # 单色旗面、居中一个徽(日本、土耳其那一类)：旗面是党色或民族色
        el.rect(f, 0, 0, AW, AH, dark); spot = (AW / 2, AH / 2, 22, dark)
    elif layout == "field_hoist":
        # 单色旗面、徽偏旗杆一侧；草原文明在旗杆边加一条纹饰带
        el.rect(f, 0, 0, AW, AH, dark)
        if n.get("civ") == "游牧":
            orn_band(f, 2, 8, to_palette("#FCD116", "游牧"), dark)
            spot = (AW * 0.5, AH / 2, 20, dark)
        else:
            spot = (AW * 0.33, AH / 2, 20, dark)
    elif layout == "disc":
        # 单色旗面上一个圆，徽在圆里(孟加拉、老挝那一类的结构)
        el.rect(f, 0, 0, AW, AH, dark); el.ellipse(f, AW * 0.46, AH / 2, 11, 11, party, relief=False); spot = (AW * 0.46, AH / 2, 14, party)
    elif layout == "diagonal":
        # 斜带(坦桑尼亚、刚果那一类)：两角民族色，斜带党色、两边细白边
        el.rect(f, 0, 0, AW, AH, dark); el.poly(f, [(AW, 0), (AW, AH), (0, AH)], third, relief=False)
        f.d.line([(0, AH * R), (AW * R, 0)], fill=fx.hexc(lite), width=int(11 * R))
        f.d.line([(0, AH * R), (AW * R, 0)], fill=fx.hexc(party), width=int(7 * R))
        spot = (AW * 0.17, AH * 0.25, 12, dark)
    elif layout == "saltire":
        el.saltire(f, dark, lite, w=7); spot = (AW / 2, AH / 2, 12, None)
    elif layout == "center_cross":
        # 居中十字(不偏左)，十字中央一个党色圆
        el.cross(f, dark, lite, w=7); spot = (AW / 2, AH / 2, 13, None)
    elif layout == "quartered":
        el.quarterly(f, dark, third); spot = (AW * 0.25, AH * 0.25, 12, dark)
    elif layout == "chevron":
        # 旗头人字：旗杆一侧一个尖角压在横条上(古巴、约旦那一类结构)
        el.rect(f, 0, 0, AW, AH / 2, dark); el.rect(f, 0, AH / 2, AW, AH, third)
        el.poly(f, [(0, 0), (AW * 0.36, AH / 2), (0, AH)], party, relief=False); spot = (AW * 0.12, AH / 2, 11, party)
    elif layout == "border":
        # 宽边框，框里单色加徽
        el.bordure(f, party, dark, 3.5); spot = (AW / 2, AH / 2, 20, party)
    elif layout == "stars":
        # 一片星(星数随国)
        el.rect(f, 0, 0, AW, AH, dark); el.rect(f, 0, AH * 0.75, AW, AH, party)
        el.star_circle(f, AW / 2, AH * 0.4, 9, ink_on(dark, random.Random(n["seed"] + 9)), n=random.Random(n["seed"]).choice([5, 6, 7, 9, 12]), size=1.8)
        spot = (AW / 2, AH * 0.4, 8, dark)
    else:  # nordic
        el.cross(f, dark, lite, nordic=True, w=6); el.rect(f, AH / 2 - 1.5, 0, AH / 2 + 1.5, AH, party)
        el.rect(f, 0, AH / 2 - 1.5, AW, AH / 2 + 1.5, party); spot = (AW * 0.72, AH * 0.25, 13, dark)
    cx, cy, s, ground = spot
    if ground is None:
        el.ellipse(f, cx, cy, s * 0.62, s * 0.62, party, relief=False)
        el.ring(f, cx, cy, s * 0.62, 0.8, ink_on(party, random.Random(n["seed"] + 5)))
        ground = party
    ink = ink_on(ground, random.Random(n["seed"] + 3))
    if layout in ("field", "field_hoist", "disc") and kind in ("star", "star_circle", "ring"):
        # 单色旗面加一颗星/一个环，最容易撞现实极简旗(越南、索马里……)
        shape = "star" if kind == "star" else "ring"
        place = "hoist" if layout == "field_hoist" else "center"
        if (hue_name(ground), shape, hue_name(ink), place) in REAL_MINIMAL:
            for c in ("#FFFFFF", "#FCD116", "#111111", "#CE1126", "#0038A8", "#007A3D"):
                if abs(fv.lum(c) - fv.lum(ground)) > 0.3 and (hue_name(ground), shape, hue_name(c), place) not in REAL_MINIMAL:
                    ink = c
                    break
    if style == "liberal" and random.Random(n["seed"] + sum(map(ord, ideology))).random() < 0.5:
        return finish_true(f), "plain"          # 自由派、中间派：素净的民族旗，约一半不加徽
    if style == "monarchist":
        royal_symbol(f, n, cx, cy, max(s, 14), ink, ground)
    elif style == "religious":
        faith_symbol(f, n, cx, cy, max(s, 14), ink, ground)
    elif style == "socialist":
        el.wreath(f, cx, cy, s * 0.46, ink); emblem(f, random.Random(n["seed"]).choice(["cog", "star", "book"]), cx, cy, s * 0.6, ink, ground)
    elif style == "authoritarian":
        el.ellipse(f, cx, cy, s * 0.5, s * 0.5, party if hue_name(party) != hue_name(ground) else ink, relief=False)
        emblem(f, kind, cx, cy, s * 0.75, ink if hue_name(party) != hue_name(ink) else ground, party)
    elif n.get("civ") and random.Random(n["seed"] + 21).random() < CIV_EMBLEM_SHARE:
        civ_emblem(f, n, cx, cy, s, ink, ground)
    else:
        emblem(f, kind, cx, cy, s, ink, ground)
    return finish_true(f), kind


def font(size):
    return ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", size)


def grid():
    cols = COLUMN_ORDER
    nations = [nation(s) for s in (11, 23, 37, 41, 59, 67)]
    cw, ch, head, top = 170, 118, 70, 26
    img = Image.new("RGBA", (head + len(cols) * cw, top + len(nations) * ch), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for c, ideo in enumerate(cols):
        tw = d.textlength(ideo, font=font(14))
        d.text((head + c * cw + 85 - tw / 2, 4), ideo, font=font(14), fill=(226, 210, 170, 255))
    for r, n in enumerate(nations):
        d.text((8, top + r * ch + 45), "国" + "甲乙丙丁戊己"[r], font=font(15), fill=(226, 210, 170, 255))
        for c, ideo in enumerate(cols):
            im, _ = flag(n, ideo)
            img.alpha_composite(im.resize((170, 170), Image.NEAREST).crop((0, 26, 170, 144)), (head + c * cw, top + r * ch))
    out = os.path.join(HERE, "flag_modern.png")
    img.convert("RGB").save(out)
    return out


def huaxia_seal_row():
    """华夏：国号里挑小篆字库收了的字写小篆；一个都没有就不写字(右边两面)"""
    names = ["大乾", "安", "康", "大华", "平", "和", "新", "嘉", "正", "吉", "大夏", "天", "祥", "泰", "靖", "昭"]
    cw, ch = 170, 118
    per = len(names) // 2
    img = Image.new("RGBA", (per * cw, 2 * ch), (46, 44, 40, 255))
    for i, name in enumerate(names):
        f = fx.Flag("#7E1C18")
        fc.disc(f, AW / 2 - 2, AH / 2, 14.5, GOLD, "#7E1C18")
        c = fv.seal_char(name)
        if c:
            fv.seal_glyph(f, c, AW / 2 - 2, AH / 2 + 0.4, 23, GOLD)
        else:
            fc.charge(f, "dragon_banner.svg", GOLD, "#2A0C0A", AW / 2 - 2, AH / 2 + 0.3, 23)
        fc.teeth(f, GOLD, GOLD); fc.clouds(f, GOLD)
        im = fx.finish(f).resize((170, 170), Image.NEAREST).crop((0, 26, 170, 144))
        img.alpha_composite(im, ((i % per) * cw, (i // per) * ch))
    out = os.path.join(HERE, "flag_seal.png")
    img.convert("RGB").save(out)
    return out




# ───────── 近代按文明细分(2026-11-29)：民族层带上本文明的色、构图偏好、文明记号 ─────────
# 现实里近代国旗也有地区传统(北欧十字、伊斯兰新月、东亚日轮、拉丁三色加国徽……)，只借结构、不借配色。
CIV = {
    # 构图按文明偏重，横竖条纹(三色、二色、旗头竖带)约占三分之一(用户 11-29："为什么这么热衷于三色旗")
    "华夏": {"src": "华夏(古代)", "layouts": ["field", "field", "canton", "canton", "stars", "disc", "border", "triband_h", "bicolor", "quartered"], "mark": "seal"},
    "游牧": {"src": "女真·游牧", "layouts": ["field_hoist", "field", "hoist_band", "disc", "stars", "triband_v", "bicolor", "chevron"], "mark": "tamga"},
    "罗马": {"src": "罗马", "layouts": ["field", "border", "triband_v", "triband_h", "quartered", "center_cross", "diagonal", "bicolor"], "mark": "laurel"},
    "埃及": {"src": "埃及", "layouts": ["field", "chevron", "hoist_triangle", "triband_h", "disc", "stars", "bicolor", "diagonal"], "mark": "ankh"},
    "日本": {"src": "日本", "layouts": ["field", "field", "disc", "border", "field_hoist", "bicolor", "canton"], "mark": "mon"},
    "西方": {"src": "西方封建", "layouts": ["nordic", "center_cross", "saltire", "quartered", "canton", "triband_v", "triband_h", "diagonal", "field", "border"], "mark": "cross"},
    "伊斯兰": {"src": "伊斯兰", "layouts": ["field", "field_hoist", "hoist_band", "chevron", "hoist_triangle", "disc", "triband_h", "stars"], "mark": "crescent"},
}


def civ_nation(civ, seed):
    """近代按文明：本文明偏重的旗色里抽三色(两色明度差够大)，撞了真实国旗就重抽"""
    spec = CIV[civ]
    rnd = random.Random(seed)
    layout = rnd.choice(spec["layouts"])
    pool = [FLAG_COLOURS[k] for k in CIV_COLOURS[civ]]
    for _ in range(60):
        a = rnd.choice(pool)
        b = rnd.choice([c for c in pool if abs(fv.lum(c) - fv.lum(a)) > 0.25 and c != a] or pool)
        c = rnd.choice([x for x in pool if x not in (a, b)] or [a])
        if not collides(layout, [a, b, c] if layout.startswith("triband") else [a, b]):
            break
    minimal = rnd.random() < CIV_MINIMAL.get(civ, 0.25)
    return {"layout": layout, "dark": a, "light": b, "third": c, "seed": rnd.randrange(1 << 30), "civ": civ, "minimal": minimal,
            "name": rnd.choice(["安", "康", "平", "和", "新", "嘉", "正", "吉", "祥", "华", "夏", "明"])}


def civ_mark(f, n, party_spot):
    """文明记号：放在党徽对角的那一角，小一号"""
    import math  # noqa: WPS433
    cx, cy = (AW * 0.86, AH * 0.22) if party_spot[0] < AW * 0.55 or party_spot[1] > AH * 0.4 else (AW * 0.86, AH * 0.78)
    ink = ink_on(n["dark"], random.Random(n["seed"] + 7))
    kind = CIV[n["civ"]]["mark"]
    rnd = random.Random(n["seed"])
    if kind == "seal":
        ch = fv.seal_char(n["name"])
        cx, cy = min(cx, AW - 7.5), max(min(cy, AH - 7.5), 7.5)
        el.ring(f, cx, cy, 6.6, 1.0, ink)
        if ch:
            fv.seal_glyph(f, ch, cx, cy + 0.3, 10.5, ink)
        else:
            el.star(f, cx, cy, 3.2, ink)
    elif kind == "tamga":
        el.tamga(f, cx, cy, 4.2, ink, rnd.choice(list(el.TAMGA)))
    elif kind == "laurel":
        fc.charge(f, "eagle_rising.svg", ink, "#2A2620", cx, cy, 11)
    elif kind == "ankh":
        fv.ankh(f, cx, cy, 10, ink)
    elif kind == "mon":
        fv.mon_gen(f, cx, cy, 4.6, ink, n["dark"], rnd)
    elif kind == "cross":
        el.cross_couped(f, cx, cy, 7, ink)
    elif kind == "crescent":
        el.crescent(f, cx - 1, cy, 4.4, ink, n["dark"]); el.star(f, cx + 3.2, cy, 1.5, ink)


# ───────── 文明的代表纹样与色(用户 11-29：去掉右上角记号，文明靠色系与纹样认) ─────────
CIV_EMBLEM_SHARE = 0.65     # 约三分之二的旗主纹用本文明的纹样，其余用执政党党徽
CIV_MINIMAL_SHAPES = {
    "华夏": ["star", "stars", "white_sun", "iron_star"], "日本": ["disc", "disc", "ring", "mon"], "游牧": ["sun", "sun", "tamga", "ring"],
    "罗马": ["star", "eagle", "eagle"], "埃及": ["stars", "star", "eagle"], "西方": ["cross", "cross", "star"],
    "伊斯兰": ["crescent", "crescent", "star8", "stars"],
}


def to_palette(colour, civ):
    """执政党的颜色换成本文明色系里最接近的那一个(党色不带进外来的颜色)"""
    import colorsys  # noqa: WPS433
    pool = list(dict.fromkeys(FLAG_COLOURS[k] for k in CIV_COLOURS[civ]))
    r, g, b = [x / 255 for x in fx.hexc(colour)[:3]]
    h0, l0, s0 = colorsys.rgb_to_hls(r, g, b)

    def dist(c):
        r2, g2, b2 = [x / 255 for x in fx.hexc(c)[:3]]
        h, l, s_ = colorsys.rgb_to_hls(r2, g2, b2)
        dh = min(abs(h - h0), 1 - abs(h - h0)) * (s0 + s_)
        return dh * 2 + abs(l - l0) + abs(s_ - s0) * 0.5
    return min(pool, key=dist)


def nomad_sun(f, cx, cy, r, ink):
    """草原的日：圆日带一圈短直芒(不是日本那样放射到旗边)"""
    for i in range(16):
        a = math.radians(i * 22.5)
        el.line(f, [(cx + r * 1.25 * math.cos(a), cy + r * 1.25 * math.sin(a)), (cx + r * 1.7 * math.cos(a), cy + r * 1.7 * math.sin(a))], 1.0, ink)
    el.ellipse(f, cx, cy, r, r, ink)


def orn_band(f, x0, x1, colour, ground):
    """草原纹饰带：旗杆一侧竖带，带上一列菱形回纹"""
    el.rect(f, x0, 0, x1, AH, colour)
    w = x1 - x0
    for k in range(6):
        y = 3.5 + k * 6.6
        el.poly(f, [((x0 + x1) / 2, y - 2.6), (x1 - w * 0.2, y), ((x0 + x1) / 2, y + 2.6), (x0 + w * 0.2, y)], ground, relief=False)


def shield(f, cx, cy, s, field, charge_ink, rnd):
    """西方：小盾徽(盾形，内一纹)"""
    el.poly(f, [(cx - s * 0.42, cy - s * 0.5), (cx + s * 0.42, cy - s * 0.5), (cx + s * 0.42, cy + s * 0.1), (cx, cy + s * 0.55),
                (cx - s * 0.42, cy + s * 0.1)], charge_ink)
    el.poly(f, [(cx - s * 0.35, cy - s * 0.43), (cx + s * 0.35, cy - s * 0.43), (cx + s * 0.35, cy + s * 0.08), (cx, cy + s * 0.46),
                (cx - s * 0.35, cy + s * 0.08)], field, relief=False)
    pick = rnd.choice(["cross", "lion", "fleur", "eagle"])
    if pick == "cross":
        el.cross_couped(f, cx, cy - s * 0.02, s * 0.5, charge_ink)
    elif pick == "lion":
        lion = fv.CULTURES  # placeholder keeps import used
        el.ellipse(f, cx, cy + s * 0.02, s * 0.18, s * 0.12, charge_ink); el.ellipse(f, cx - s * 0.14, cy - s * 0.12, s * 0.09, s * 0.09, charge_ink)
        el.rect(f, cx - s * 0.16, cy + s * 0.08, cx - s * 0.1, cy + s * 0.22, charge_ink, True); el.rect(f, cx + s * 0.1, cy + s * 0.08, cx + s * 0.16, cy + s * 0.22, charge_ink, True)
    elif pick == "fleur":
        fc.charge(f, "fleur.svg", fx.hexc(charge_ink), fx.hexc(charge_ink), cx, cy, s * 0.55)
    else:
        fc.charge(f, "eagle_double.svg", fx.hexc(charge_ink), fx.hexc(charge_ink), cx, cy, s * 0.6)
    if rnd.random() < 0.5:
        el.poly(f, [(cx - s * 0.3, cy - s * 0.55), (cx - s * 0.3, cy - s * 0.72), (cx - s * 0.15, cy - s * 0.62), (cx, cy - s * 0.78),
                    (cx + s * 0.15, cy - s * 0.62), (cx + s * 0.3, cy - s * 0.72), (cx + s * 0.3, cy - s * 0.55)], charge_ink)


def iron_star(f, cx, cy, r, star_colour, dot_colour, points):
    """铁血星：深色多角星，角尖各一颗金点，中心一圈金点(角数随国，金点总数不取十八)"""
    import math as _m  # noqa: WPS433
    el.poly(f, el.star_pts(cx, cy, r, 0.55, n=points), star_colour)
    for i in range(points):
        a = _m.radians(-90 + i * 360 / points)
        el.ellipse(f, cx + r * 0.78 * _m.cos(a), cy + r * 0.78 * _m.sin(a), r * 0.09, r * 0.09, dot_colour)
    el.ellipse(f, cx, cy, r * 0.12, r * 0.12, dot_colour)


def civ_emblem(f, n, cx, cy, s, ink, ground):
    """本文明的代表纹样，画在主纹的位置"""
    civ = n["civ"]
    rnd = random.Random(n["seed"] + 31)
    if civ == "华夏":
        # 星、白日(三角芒，芒数随国、不取十二)、嘉禾；不用素圆(素圆是日本的样子)
        kind = rnd.choice(["star", "stars", "white_sun", "white_sun", "star_arc", "jiahe", "iron_star", "iron_star", "sanchen", "sanchen"])
        # 不复刻青天白日：青底上的白日、红旗面上青角块里的白日都不画白的
        if kind == "white_sun" and hue_name(ground) == "blue" and hue_name(ink) == "white":
            ink = FLAG_COLOURS["gold"]
        # 白底红芒日是旭日旗的样子：白底上的日一律用青或金
        if kind == "white_sun" and hue_name(ground) == "white" and hue_name(ink) == "red":
            ink = FLAG_COLOURS["qing"]
        if kind == "star":
            el.star(f, cx, cy, s * 0.48, ink)
        elif kind == "stars":
            el.star(f, cx, cy - s * 0.1, s * 0.34, ink)
            for dx in (-0.36, 0, 0.36):
                el.star(f, cx + dx * s, cy + s * 0.36, s * 0.1, ink)
        elif kind == "white_sun":
            white_sun(f, cx, cy, s * 0.42, ink, ground, rnd.choice([8, 9, 10, 14, 16]))
        elif kind == "jiahe":
            jiahe(f, cx, cy + s * 0.04, s * 1.0, ink)
        elif kind == "sanchen":
            sun = FLAG_COLOURS["red"] if hue_name(ground) != "red" else FLAG_COLOURS["gold"]
            moon = "#FFFFFF" if hue_name(ground) != "white" else FLAG_COLOURS["qing"]
            el.sanchen(f, cx, cy, s * 1.3, sun, moon, ink, ground)
        elif kind == "iron_star":
            pts = rnd.choice([7, 8, 10, 11, 12])
            body = "#111111" if fv.lum(ground) > 0.2 and hue_name(ground) != "black" else FLAG_COLOURS["red"]
            iron_star(f, cx, cy, s * 0.5, body, FLAG_COLOURS["gold"], pts)
        else:
            el.star_arc(f, cx, cy + s * 0.2, s * 0.42, ink, n=5, size=s * 0.1)
    elif civ == "日本":
        kind = rnd.choice(["disc", "mon", "mon", "ring"])
        if kind == "disc":
            el.ellipse(f, cx, cy, s * 0.36, s * 0.36, ink, relief=False)
        elif kind == "ring":
            el.ring(f, cx, cy, s * 0.36, s * 0.08, ink, relief=False)
        else:
            fv.mon_gen(f, cx, cy, s * 0.4, ink, ground, rnd)
    elif civ == "游牧":
        kind = rnd.choice(["sun", "tamga", "sun_tamga"])
        if kind == "sun":
            nomad_sun(f, cx, cy, s * 0.22, ink)
        elif kind == "tamga":
            el.tamga(f, cx, cy, s * 0.4, ink, rnd.choice(list(el.TAMGA)))
        else:
            nomad_sun(f, cx, cy - s * 0.2, s * 0.13, ink); el.tamga(f, cx, cy + s * 0.22, s * 0.22, ink, rnd.choice(list(el.TAMGA)))
    elif civ == "罗马":
        kind = rnd.choice(["eagle", "eagle", "laurel_star"])
        if kind == "eagle":
            fc.charge(f, "eagle_rising.svg", fx.hexc(ink), fx.hexc(ink), cx, cy, s * 0.85)
        else:
            el.wreath(f, cx, cy, s * 0.42, ink); el.star(f, cx, cy - s * 0.04, s * 0.2, ink)
    elif civ == "埃及":
        kind = rnd.choice(["eagle", "stars2", "stars3", "winged"])
        if kind == "eagle":
            fc.charge(f, "eagle_rising.svg", fx.hexc(ink), fx.hexc(ink), cx, cy, s * 0.8)
        elif kind == "winged":
            fv.winged_sun(f, cx, cy, s * 1.1, ink)
        else:
            k = 2 if kind == "stars2" else 3
            for i in range(k):
                el.star(f, cx + (i - (k - 1) / 2) * s * 0.42, cy, s * 0.16, ink)
    elif civ == "西方":
        shield(f, cx, cy, s * 0.95, ground if ground != ink else "#FFFFFF", ink, rnd)
    else:  # 伊斯兰
        kind = rnd.choice(["crescent_star", "crescent_star", "star8", "sword", "crescent"])
        if kind.startswith("crescent"):
            el.crescent(f, cx - s * 0.08, cy, s * 0.36, ink, ground)
            if kind == "crescent_star":
                el.star(f, cx + s * 0.2, cy, s * 0.12, ink)
        elif kind == "star8":
            el.khatam(f, cx, cy, s * 0.28, ink)
        else:
            el.zulfiqar(f, cx, cy, s * 0.95, ink)


# ───────── 极简旗(用户 11-29："东亚的国旗和部分国家的国旗都是尽可能少元素的") ─────────
# 一两种颜色、单色旗面或简单二分、一个几何形(大星、星列、圆、环)，不加文明记号；执政党只体现在形与色上。
CIV_MINIMAL = {"华夏": 0.7, "日本": 0.8, "游牧": 0.4, "罗马": 0.25, "埃及": 0.25, "西方": 0.25, "伊斯兰": 0.3}
IDEOLOGY_SHAPE = {
    "共产主义": ["star", "star_row"], "社会主义": ["star", "star_row", "ring"], "社会民主": ["disc", "ring"],
    "社会自由": ["disc", "ring"], "自由意志": ["star", "ring"], "资本主义": ["ring", "disc"], "保守自由": ["disc", "ring"],
    "中间派": ["ring", "disc"], "保守主义": ["disc", "star"], "宗教民主": ["disc", "ring"], "威权主义": ["star", "disc"],
    "军国主义": ["star", "disc"],
}
# 现实里的极简旗(底色、形、形的颜色、位置)：撞上就换颜色或位置
REAL_MINIMAL = {
    ("red", "star", "yellow", "center"), ("white", "disc", "red", "center"), ("green", "disc", "red", "center"),
    ("green", "disc", "red", "hoist"), ("blue", "disc", "yellow", "hoist"), ("blue", "disc", "yellow", "center"),
    ("red", "star", "yellow", "canton"), ("red", "star_row", "yellow", "canton"), ("blue", "star", "white", "center"),
    ("white", "ring", "red", "center"), ("red", "disc", "white", "center"), ("blue", "disc", "white", "center"),
    ("white", "star", "red", "center"), ("red", "star", "white", "center"),
    ("red", "cross", "white", "center"), ("red", "cross", "white", "hoist"),   # 瑞士
}


def minimal_flag(n, ideology):
    party, _ = IDEOLOGY[ideology]
    party = to_palette(party, n["civ"])
    rnd = random.Random(n["seed"] * 17 + sum(map(ord, ideology)))
    shape = rnd.choice(CIV_MINIMAL_SHAPES[n["civ"]])
    pool = [FLAG_COLOURS[k] for k in CIV_COLOURS[n["civ"]]]
    field = n["dark"]
    # 党色若与民族色明度差够大，徽用党色；否则从本文明的旗色里挑一个对比够的
    ink_pool = [c for c in [party] + pool if abs(fv.lum(c) - fv.lum(field)) > 0.3 and c != field] or ["#FFFFFF"]
    ink = ink_pool[0] if rnd.random() < 0.5 else rnd.choice(ink_pool)
    pos = rnd.choice(["center", "center", "hoist", "canton"])
    split = rnd.random() < 0.3
    if (hue_name(field), shape, hue_name(ink), pos) in REAL_MINIMAL:
        # 逐个试位置与颜色，取第一个不撞真旗的
        for p_ in ("hoist", "canton", "center"):
            ok = [c for c in ink_pool if (hue_name(field), shape, hue_name(c), p_) not in REAL_MINIMAL]
            if ok:
                pos, ink = p_, ok[0]
                break
    f = fx.Flag(field)
    if split:
        other = rnd.choice([c for c in pool if c not in (field, ink)] or [field])
        el.rect(f, 0, AH * 0.62, AW, AH, other)
    cx, cy, sz = {"center": (AW / 2, AH / 2, 1.0), "hoist": (AW * 0.36, AH / 2, 0.9), "canton": (AW * 0.2, AH * 0.27, 0.55)}[pos]
    if split and pos == "center":
        cy = AH * 0.4
    if shape == "sun":
        nomad_sun(f, cx, cy, 5.5 * sz, ink)
    elif shape == "white_sun":
        if hue_name(field) == "blue" and hue_name(ink) == "white":
            ink = FLAG_COLOURS["gold"]      # 青底白日是青天白日旗
        if hue_name(field) == "white" and hue_name(ink) == "red":
            ink = FLAG_COLOURS["qing"]      # 白底红芒日像旭日旗
        white_sun(f, cx, cy, 9 * sz, ink, field, rnd.choice([8, 9, 10, 14, 16]))
    elif shape == "iron_star":
        body = "#111111" if hue_name(field) != "black" else FLAG_COLOURS["red"]
        iron_star(f, cx, cy, 11 * sz, body, FLAG_COLOURS["gold"], rnd.choice([7, 8, 10, 11, 12]))
    elif shape == "tamga":
        el.tamga(f, cx, cy, 9 * sz, ink, rnd.choice(list(el.TAMGA)))
    elif shape == "mon":
        fv.mon_gen(f, cx, cy, 9 * sz, ink, field, rnd)
    elif shape == "crescent":
        el.crescent(f, cx - 1.5 * sz, cy, 9 * sz, ink, field); el.star(f, cx + 5 * sz, cy, 3 * sz, ink)
    elif shape == "star8":
        el.khatam(f, cx, cy, 7 * sz, ink)
    elif shape == "cross":
        el.cross_couped(f, cx, cy, 18 * sz, ink)
    elif shape == "eagle":
        fc.charge(f, "eagle_rising.svg", fx.hexc(ink), fx.hexc(ink), cx, cy, 20 * sz)
    elif shape == "stars":
        k = rnd.choice([2, 3])
        for i in range(k):
            el.star(f, cx + (i - (k - 1) / 2) * 9 * sz, cy, 3.6 * sz, ink)
    elif shape == "star":
        el.star(f, cx, cy, 10 * sz, ink)
    elif shape == "star_row":
        k = rnd.choice([3, 5])
        for i in range(k):
            el.star(f, cx + (i - (k - 1) / 2) * 7 * sz, cy, 3.2 * sz, ink)
    elif shape == "disc":
        el.ellipse(f, cx, cy, 10 * sz, 10 * sz, ink, relief=False)
    else:
        el.ring(f, cx, cy, 9.5 * sz, 2.4 * sz, ink, relief=False)
    return finish_true(f)


def civ_flag(n, ideology):
    """近代国旗 = 本文明的民族层 + 执政党层 + 文明记号；极简的国家只画一两色加一个几何形"""
    if n.get("minimal"):
        return minimal_flag(n, ideology)
    import flag_formal as _fx  # noqa: WPS433
    party, pool = IDEOLOGY[ideology]
    captured = {}
    original_emblem = emblem

    def spy(f, kind, cx, cy, s, ink, ground):
        captured["spot"] = (cx, cy)
        original_emblem(f, kind, cx, cy, s, ink, ground)
    globals()["emblem"] = spy
    original_finish = _fx.finish
    holder = {}

    def keep(f, colors=16):
        holder["f"] = f
        return None
    _fx.finish = keep
    try:
        flag(n, ideology)
    finally:
        _fx.finish = original_finish
        globals()["emblem"] = original_emblem
    f = holder["f"]
    # 不再在旗角加文明记号(用户 11-29："右上角为什么要加东西")：文明靠色系与主纹
    return finish_true(f)


def civ_sheets(per=12, cols=6):
    names = list(CIV)
    groups = [names[:4], names[4:]]
    outs = []
    cw, ch, head, gap = 240, 176, 90, 14
    ideos = list(IDEOLOGY)
    for gi, group in enumerate(groups):
        rows = (per + cols - 1) // cols
        img = Image.new("RGBA", (head + cols * cw, len(group) * (rows * ch + gap)), (46, 44, 40, 255))
        d = ImageDraw.Draw(img)
        for r, civ in enumerate(group):
            y0 = r * (rows * ch + gap)
            d.text((10, y0 + rows * ch // 2 - 10), civ, font=font(17), fill=(226, 210, 170, 255))
            rnd = random.Random(hash(civ) % 997 + fv.SEED_SHIFT)
            for i in range(per):
                n = civ_nation(civ, 1000 + i * 31 + r * 7 + fv.SEED_SHIFT * 5000)
                im = civ_flag(n, rnd.choice(ideos))
                img.alpha_composite(fv.crop2x(im), (head + (i % cols) * cw, y0 + (i // cols) * ch))
        out = os.path.join(HERE, "flag_modern_civ_%s.png" % "ab"[gi])
        img.convert("RGB").save(out)
        outs.append(out)
    return outs




# ───────── 近代华夏的本土纹样(2026-11-29)：取近代中国旗徽的传统，不照搬任何一面真旗 ─────────
# 白日(芒数随国而变，不定为十二)、嘉禾(谷穗交叉)、星环(星数随国，不定为十八)、多色横带(色序随国，不照五色旗)。

def white_sun(f, cx, cy, r, color, ground, rays):
    import math  # noqa: WPS433
    for i in range(rays):
        a = math.radians(-90 + i * 360 / rays)
        w = math.radians(180 / rays) * 0.62
        el.poly(f, [(cx + r * 0.62 * math.cos(a - w), cy + r * 0.62 * math.sin(a - w)), (cx + r * math.cos(a), cy + r * math.sin(a)),
                    (cx + r * 0.62 * math.cos(a + w), cy + r * 0.62 * math.sin(a + w))], color)
    el.ellipse(f, cx, cy, r * 0.56, r * 0.56, ground, relief=False)
    el.ellipse(f, cx, cy, r * 0.47, r * 0.47, color)


def grain_ear(f, cx, cy, s, side, color):
    """一支谷穗：弯茎，上半截一串饱满的穗粒向外垂，茎中一片长叶"""
    import math  # noqa: WPS433
    pts = []
    for k in range(13):
        t = k / 12
        x = cx + side * (s * 0.12 + s * 0.38 * math.sin(t * 1.4))
        y = cy + s * 0.5 - s * 0.95 * t
        pts.append((x, y))
    el.line(f, pts[:9], 1.0, color)
    for k, (x, y) in enumerate(pts[6:]):
        size = 1.5 - k * 0.12
        el.ellipse(f, x + side * 0.9, y + 0.4, size, size * 0.8, color)
        el.ellipse(f, x - side * 0.6, y + 0.9, size * 0.9, size * 0.75, color)
    mx, my = pts[3]
    el.poly(f, [(mx, my), (mx + side * s * 0.32, my - s * 0.08), (mx + side * s * 0.42, my - s * 0.02), (mx + side * 0.5, my + 0.9)], color)


def jiahe(f, cx, cy, s, color):
    """嘉禾：两支谷穗相对弯出，底部交叉"""
    grain_ear(f, cx, cy, s, -1, color)
    grain_ear(f, cx, cy, s, 1, color)
    el.line(f, [(cx - s * 0.18, cy + s * 0.5), (cx + s * 0.18, cy + s * 0.38)], 1.0, color)


def huaxia_modern(seed):
    """近代华夏一面：本土纹样 + 执政党党徽"""
    rnd = random.Random(seed)
    palette = fv.CULTURES["华夏(古代)"]["colours"]
    darks = [c for c in palette if fv.lum(c) < 0.42]
    lights = [c for c in palette if fv.lum(c) >= 0.42] + ["#D6CFBC"]
    motif = rnd.choice(["sun_canton", "sun_center", "jiahe", "star_ring", "bands", "sun_canton"])
    dark, dark2, lite = rnd.choice(darks), rnd.choice(darks), rnd.choice(lights)
    ideology = rnd.choice(list(IDEOLOGY))
    party, pool = IDEOLOGY[ideology]
    f = fx.Flag(dark)
    if motif == "sun_canton":
        el.rect(f, 0, 0, AW, AH, dark2)
        el.rect(f, 0, 0, AW * 0.5, AH * 0.5, dark)
        white_sun(f, AW * 0.25, AH * 0.25, 8.5, lite, dark, rnd.choice([8, 9, 10, 14, 16]))
        emblem(f, rnd.choice(pool), AW * 0.72, AH * 0.68, 14, GOLD if fv.lum(dark2) < 0.42 else INK, dark2)
    elif motif == "sun_center":
        el.rect(f, 0, 0, AW, AH, dark); el.rect(f, 0, AH * 0.38, AW, AH * 0.62, party)
        white_sun(f, AW / 2, AH / 2, 12, lite, dark, rnd.choice([8, 10, 14, 16]))
    elif motif == "jiahe":
        el.rect(f, 0, 0, AW, AH, dark)
        f.border(GOLD, 1.0, 0.0)
        jiahe(f, AW / 2, AH / 2 + 1, 30, GOLD)
        emblem(f, rnd.choice(pool), AW / 2, AH / 2 - 2, 10, GOLD, dark)
    elif motif == "star_ring":
        el.rect(f, 0, 0, AW, AH, dark)
        n = rnd.choice([9, 11, 13, 15, 17, 19])
        el.star_circle(f, AW / 2, AH / 2, 12, GOLD, n=n, size=1.9)
        emblem(f, rnd.choice(pool), AW / 2, AH / 2, 13, GOLD, dark)
    else:
        cols = rnd.sample(darks + lights, 5)
        for i, c in enumerate(cols):
            el.rect(f, 0, AH * i / 5, AW, AH * (i + 1) / 5, c)
        el.ellipse(f, AW / 2, AH / 2, 9, 9, dark); el.ring(f, AW / 2, AH / 2, 9, 1.0, GOLD)
        emblem(f, rnd.choice(pool), AW / 2, AH / 2, 12, GOLD, dark)
    return finish_true(f), motif


def huaxia_modern_sheet(per=12, cols=6):
    cw, ch = 240, 176
    rows = (per + cols - 1) // cols
    img = Image.new("RGBA", (cols * cw, rows * ch), (46, 44, 40, 255))
    for i in range(per):
        im, _ = huaxia_modern(500 + i * 37)
        img.alpha_composite(fv.crop2x(im), ((i % cols) * cw, (i // cols) * ch))
    out = os.path.join(HERE, "flag_modern_huaxia.png")
    img.convert("RGB").save(out)
    return out




def compare_sheet():
    """真旗与架空近代放一起看(同一套色、同一种平涂画法)"""
    import flag_historic_1937 as fh  # noqa: WPS433
    real = [im for _, _, im in fh.build()]
    pick_real = [real[i] for i in (0, 10, 12, 15, 19, 20, 21, 22, 32, 45, 54, 65)]
    rnd = random.Random(77)
    civs = list(CIV)
    fake = []
    for i in range(12):
        civ = civs[i % len(civs)]
        fake.append(civ_flag(civ_nation(civ, 3000 + i * 17), rnd.choice(list(IDEOLOGY))))
    cw, ch, head = 240, 176, 120
    img = Image.new("RGBA", (head + 6 * cw, 4 * ch + 20), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for row, (label, flags) in enumerate((("史实真旗", pick_real), ("架空近代", fake))):
        y0 = row * (2 * ch + 20)
        d.text((10, y0 + ch - 10), label, font=font(17), fill=(226, 210, 170, 255))
        for i, im in enumerate(flags):
            img.alpha_composite(fv.crop2x(im), (head + (i % 6) * cw, y0 + (i // 6) * ch))
    out = os.path.join(HERE, "flag_real_vs_modern.png")
    img.convert("RGB").save(out)
    return out




# ───────── 华夏过渡期：三辰旗(用户 11-29："也可以作为过渡") ─────────
# 古代(五德牙旗、写国号、旧铜调) → 过渡(进入近代、尚未行政党政治：维新、君主立宪)：五德色旗面改原色平涂，居中三辰
# → 近代(有了政党)：近代旗，民族色从同一五德色出发。三步看得出是同一国。
WUDE_TRUE = [("木", "#1E6B52"), ("火", "#CE1126"), ("土", "#E0A800"), ("金", "#F2F0E6"), ("水", "#111111")]


def sanchen_flag(virtue, seed):
    name, field = WUDE_TRUE[virtue]
    rnd = random.Random(seed)
    light_field = fv.lum(field) > 0.55
    star = FLAG_COLOURS["qing"] if light_field else FLAG_COLOURS["gold"]
    sun = FLAG_COLOURS["red"] if virtue != 1 else FLAG_COLOURS["gold"]
    moon = "#FFFFFF" if not light_field else FLAG_COLOURS["qing"]
    f = fx.Flag(field)
    if rnd.random() < 0.5:
        f.border(star, 1.0, 0.0)
    el.sanchen(f, AW / 2, AH / 2, 40, sun, moon, star, field)
    return finish_true(f)


def ideology_grid():
    """行=各文明一国，列=执政理念：看得出文明(色)也看得出理念(设计)"""
    cols = ["共产主义", "社会主义", "社会民主", "社会自由", "保守主义", "宗教民主", "威权主义", "军国主义"]
    cw, ch, head, top = 200, 146, 70, 24
    img = Image.new("RGBA", (head + len(cols) * cw, top + len(CIV) * ch), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for c, ideo in enumerate(cols):
        tw = d.textlength(ideo, font=font(14))
        d.text((head + c * cw + 100 - tw / 2, 3), ideo, font=font(14), fill=(226, 210, 170, 255))
    for r, civ in enumerate(CIV):
        n = civ_nation(civ, 4200 + r * 17 + fv.SEED_SHIFT * 1000)
        n["minimal"] = False
        d.text((8, top + r * ch + 55), civ, font=font(15), fill=(226, 210, 170, 255))
        for c, ideo in enumerate(cols):
            im = civ_flag(n, ideo)
            big = im.resize((im.width * 2, im.height * 2), Image.NEAREST).crop((0, 32, 240, 208)).resize((200, 146), Image.NEAREST)
            img.alpha_composite(big, (head + c * cw, top + r * ch))
    out = os.path.join(HERE, "flag_ideology_grid.png")
    img.convert("RGB").save(out)
    return out




def huaxia_sequence_sheet(chars="安康平和新"):
    """五德各一行：古代牙旗 → 过渡三辰旗 → 近代(两个执政党)"""
    cw, ch, head = 240, 176, 90
    img = Image.new("RGBA", (head + 4 * cw, 5 * ch + 30), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for c, label in enumerate(["古代(五德牙旗)", "过渡(三辰旗)", "近代(执政党甲)", "近代(执政党乙)"]):
        tw = d.textlength(label, font=font(14))
        d.text((head + c * cw + 120 - tw / 2, 4), label, font=font(14), fill=(226, 210, 170, 255))
    ideos = list(IDEOLOGY)
    for v in range(5):
        y = 26 + v * ch
        d.text((10, y + 70), WUDE_TRUE[v][0] + "德", font=font(16), fill=(226, 210, 170, 255))
        old = fc.render(fc.huaxia(v, chars[v]))
        img.alpha_composite(fv.crop2x(old), (head, y))
        img.alpha_composite(fv.crop2x(sanchen_flag(v, 50 + v)), (head + cw, y))
        n = civ_nation("华夏", 700 + v * 13)
        n["dark"] = WUDE_TRUE[v][1]     # 民族色从本朝五德色出发
        n["minimal"] = False
        for k, ideo in enumerate((ideos[(v * 3) % len(ideos)], ideos[(v * 3 + 5) % len(ideos)])):
            img.alpha_composite(fv.crop2x(civ_flag(n, ideo)), (head + (2 + k) * cw, y))
    out = os.path.join(HERE, "flag_huaxia_sequence.png")
    img.convert("RGB").save(out)
    return out




# ───────── 龙旗(用户 11-29)：清末龙旗的格局——横龙戏珠，三角(1862)与长方(1889)两式 ─────────
# 随机国家不照抄大清国旗：旗面随本朝五德色，土德(黄底)时龙不用青色。古代(旧铜调)与过渡(原色)都可用。
def dragon_flag(virtue, seed, ancient=False):
    rnd = random.Random(seed)
    name, field = (fc.WUDE[virtue] if ancient else WUDE_TRUE[virtue])
    light_field = fv.lum(field) > 0.55
    dragon = (FLAG_COLOURS["red"] if virtue == 2 else ("#111111" if light_field else FLAG_COLOURS["gold"])) if not ancient \
        else ("#2A0C0A" if light_field else fc.GOLD)
    pearl = FLAG_COLOURS["red"] if virtue != 1 else FLAG_COLOURS["gold"]
    shape = rnd.choice(["pennant", "plain"])
    f = fx.Flag(field)
    if shape == "pennant":
        fc.charge(f, "dragon_banner.svg", fx.hexc(dragon), fx.hexc("#2A0C0A"), AW * 0.36, AH * 0.5, 24)
        el.ellipse(f, AW * 0.12, AH * 0.24, 2.6, 2.6, pearl)
    else:
        fc.charge(f, "dragon_banner.svg", fx.hexc(dragon), fx.hexc("#2A0C0A"), AW * 0.55, AH * 0.55, 30)
        el.ellipse(f, AW * 0.18, AH * 0.25, 3.2, 3.2, pearl)
    if ancient:
        fc.double_border(f, fc.GOLD, fc.GOLD) if shape == "plain" else None
        return fv.finish_shaped(f, shape)
    original = fx.grade_colors
    fx.grade_colors = lambda arr: arr
    try:
        return fv.finish_shaped(f, shape, colors=24)
    finally:
        fx.grade_colors = original


def dragon_sheet():
    """五德各一行：古代龙旗(旧铜调)两面、过渡龙旗(原色)两面"""
    cw, ch, head = 240, 176, 70
    img = Image.new("RGBA", (head + 4 * cw, 5 * ch), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for v in range(5):
        y = v * ch
        d.text((10, y + 70), WUDE_TRUE[v][0] + "德", font=font(16), fill=(226, 210, 170, 255))
        for k in range(4):
            im = dragon_flag(v, 900 + v * 7 + k + fv.SEED_SHIFT * 100, ancient=k < 2)
            img.alpha_composite(fv.crop2x(im), (head + k * cw, y))
    out = os.path.join(HERE, "flag_dragon.png")
    img.convert("RGB").save(out)
    return out


if __name__ == "__main__":
    # 一处入口：所有函数都定义完了再画
    if "--civ" in sys.argv:
        print(civ_sheets())
    if "--huaxia" in sys.argv:
        print(huaxia_modern_sheet())
    if "--compare" in sys.argv:
        print(compare_sheet())
    if "--ideology" in sys.argv:
        print(ideology_grid())
    if "--socialist" in sys.argv:
        print(socialist_sheet())
    if "--huaxia-ideology" in sys.argv:
        print(huaxia_ideology_sheet())
    if "--sequence" in sys.argv:
        print(huaxia_sequence_sheet())
    if "--dragon" in sys.argv:
        print(dragon_sheet())
    if not any(a.startswith("--") for a in sys.argv[1:]):
        print(grid())
        print(huaxia_seal_row())
