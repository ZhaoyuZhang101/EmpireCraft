"""国旗随机拼接(样品)：按文化的元素池抽分割、色、纹、饰，出两张图——
  flag_catalog.png  元素一览(每个元素一面小旗)
  flag_gallery.png  六个文化各 8 面随机旗(种子 1..8)
用法：python Tools/IconForge/flag_gallery.py
"""
import os
import random
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flag_formal as fx  # noqa: E402
import flag_creator as fc  # noqa: E402
import flag_elements as el  # noqa: E402

AW, AH = fx.AW, fx.AH
GOLD, GOLD_DARK, BONE = fc.GOLD, fc.GOLD_DARK, fc.BONE

# ───────── 色 ─────────
METAL = {"金": GOLD, "银": BONE}
COLOUR = {"红": "#7A1A1A", "蓝": "#1F3A66", "绿": "#24502E", "黑": "#18181A", "紫": "#4A2458", "赭": "#7A4A22", "靛": "#22284E"}
WUDE = fc.WUDE
ISLAM = {"白": "#D6CFBC", "黑": "#141416", "绿": "#1F4A30", "红": "#6E1E1E"}
NOMAD = {"苍": "#2F4A6A", "白": "#D6CFBC", "黑": "#18181A", "赭": "#6A3A22", "青": "#2A5450"}
JAPAN = {"白": "#D6CFBC", "朱": "#7E2A1E", "黑": "#18181A", "藍": "#22284E", "紫": "#4A2458"}
MODERN = {"墨绿": "#1E3A2A", "旧铜": "#9C7A3A", "暗紫": "#3E2650", "靛": "#22284E", "骨白": "#D6CFBC", "暗红": "#6E1E1E",
          "石青": "#2A5450", "赭": "#7A4A22", "玄": "#18181A"}
# 粗分色相(查撞真实国旗用)
HUE = {"#D6CFBC": "white", "#CFC8B4": "white", "#C8A04A": "yellow", "#9C7A3A": "yellow", "#9C7A2C": "yellow",
       "#7A1A1A": "red", "#6E1E1E": "red", "#7E1C18": "red", "#7E2A1E": "red", "#1F3A66": "blue", "#22284E": "blue",
       "#2F4A6A": "blue", "#24502E": "green", "#1E3A2A": "green", "#1F4A30": "green", "#2E5546": "green", "#2A5450": "green",
       "#18181A": "black", "#141416": "black", "#1E1F24": "black", "#4A2458": "purple", "#3E2650": "purple",
       "#7A4A22": "orange", "#6A3A22": "orange"}
# 现存国旗的三色带(竖、横)与常见组合：撞上就重抽
REAL_TRIBANDS = {
    ("v", "green", "white", "red"), ("v", "blue", "white", "red"), ("v", "green", "white", "orange"), ("v", "black", "yellow", "red"),
    ("v", "blue", "yellow", "red"), ("v", "green", "yellow", "red"), ("v", "red", "yellow", "green"), ("v", "orange", "white", "green"),
    ("v", "red", "white", "red"), ("v", "green", "white", "green"), ("v", "blue", "white", "blue"),
    ("h", "black", "red", "yellow"), ("h", "white", "blue", "red"), ("h", "red", "white", "green"), ("h", "white", "green", "red"),
    ("h", "red", "white", "blue"), ("h", "yellow", "green", "red"), ("h", "red", "white", "red"), ("h", "blue", "white", "blue"),
    ("h", "red", "white", "black"), ("h", "green", "white", "green"), ("h", "white", "red", "white"), ("h", "blue", "yellow", "blue"),
    ("h", "red", "yellow", "red"), ("h", "black", "white", "green"), ("h", "red", "blue", "red"), ("h", "green", "yellow", "red"),
    # 2026-11-29 加：西班牙共和国、塞拉利昂、加蓬、哥伦比亚、亚美尼亚、立陶宛、玻利维亚、加纳(去星)、埃塞俄比亚(去徽)、伊朗、印度、尼日尔
    ("h", "red", "yellow", "purple"), ("h", "green", "white", "blue"), ("h", "green", "yellow", "blue"), ("h", "yellow", "blue", "red"),
    ("h", "red", "blue", "orange"), ("h", "red", "yellow", "green"), ("h", "green", "white", "red"), ("h", "orange", "white", "green"),
    ("v", "red", "white", "blue"), ("v", "blue", "yellow", "red"), ("v", "green", "yellow", "red"), ("v", "black", "red", "green"),
    ("v", "green", "white", "red"), ("v", "red", "white", "green"), ("v", "blue", "white", "red"), ("v", "orange", "white", "green"),
}
NAMES = list("乾靖昭晟衡宣嘉宁隆熙肃睿景绍崇泰")


def hue(c):
    return HUE.get(c, c)


def looks_real(division, a, b):
    if division in ("triband", "triband_v"):
        key = ("v" if division == "triband_v" else "h", hue(a), hue(b), hue(a))
        return key in REAL_TRIBANDS
    if division == "nordic_cross":
        return (hue(a), hue(b)) in {("red", "white"), ("blue", "yellow"), ("blue", "white"), ("white", "red"), ("white", "blue")}
    if division in ("plain", "per_fess", "per_pale") and {hue(a), hue(b)} in ({"white", "red"}, {"red", "yellow"}):
        return True
    return False


# ───────── 各文化的抽法 ─────────

def tincture_pair(rnd):
    """纹章：金属配颜色"""
    if rnd.random() < 0.5:
        return rnd.choice(list(METAL.values())), rnd.choice(list(COLOUR.values()))
    return rnd.choice(list(COLOUR.values())), rnd.choice(list(METAL.values()))


def western(f, rnd):
    field, other = tincture_pair(rnd)
    div = rnd.choice(["plain", "plain", "per_pale", "per_fess", "per_bend", "quarterly", "gyronny", "chequy", "lozengy", "paly",
                      "barry", "bendy", "fess", "fess_wavy", "fess_indented", "pale", "bend", "chevron", "cross", "saltire",
                      "chief", "chief_embattled", "pile", "bordure", "per_saltire", "per_fess_embattled"])
    el.DIVISIONS[div](f, field, other)
    if div in ("pale", "fess", "fess_wavy", "fess_indented"):
        field = other
    on = (rnd.choice(list(COLOUR.values())) if field in METAL.values() else rnd.choice(list(METAL.values())))
    if div not in ("plain", "bordure", "chief", "chief_embattled", "fess", "fess_wavy", "fess_indented", "pale"):
        # 分得碎的旗面：纹放在一块金属或颜色的盾形托底上
        base = rnd.choice([c for c in COLOUR.values() if c not in (field, other)])
        el.poly(f, [(AW / 2 - 12, AH / 2 - 14), (AW / 2 + 12, AH / 2 - 14), (AW / 2 + 12, AH / 2 + 3), (AW / 2, AH / 2 + 15),
                    (AW / 2 - 12, AH / 2 + 3)], GOLD)
        el.poly(f, [(AW / 2 - 10.8, AH / 2 - 12.8), (AW / 2 + 10.8, AH / 2 - 12.8), (AW / 2 + 10.8, AH / 2 + 2.6), (AW / 2, AH / 2 + 13.6),
                    (AW / 2 - 10.8, AH / 2 + 2.6)], base, relief=False)
        on = rnd.choice(list(METAL.values()))
        field = base
        s = 17
    else:
        s = 24
    cx, cy = AW / 2, AH / 2 + (3 if div.startswith("chief") else 0) - (1.5 if s == 17 else 0)
    pick = rnd.choice(["fleur", "eagle", "eagle2", "wolf", "raven", "roundels", "mullets", "pattee", "couped", "tower", "keys",
                       "sword", "annulets", "lozenges", "mullet1"])
    dark = "#161414" if on == GOLD or on == BONE else on
    if pick == "fleur":
        fc.charge(f, "fleur.svg", fx.hexc(on), fx.hexc(GOLD_DARK), cx, cy, s)
    elif pick in ("eagle", "eagle2"):
        col = dark if field in METAL.values() else on
        fc.charge(f, "eagle_double.svg" if pick == "eagle2" else "eagle_rising.svg", col, "#46403A", cx, cy, s * 1.15)
    elif pick == "wolf":
        fc.charge(f, "wolf_porsanger.svg", on, "#2A1A10", cx, cy, s)
    elif pick == "raven":
        fc.charge(f, "raven_ramnes.svg", dark if field in METAL.values() else on, None, cx, cy, s)
    elif pick == "roundels":
        el.roundels(f, cx, cy, s, on, rnd.choice([3, 5]))
    elif pick == "mullets":
        el.mullets(f, cx, cy, s, on, rnd.choice([3, 6]))
    elif pick == "mullet1":
        el.mullets(f, cx, cy, s * 1.1, on, 1)
    elif pick == "pattee":
        el.cross_pattee(f, cx, cy, s * 0.9, on)
    elif pick == "couped":
        el.cross_couped(f, cx, cy, s * 0.85, on)
    elif pick == "tower":
        el.tower(f, cx, cy, s, on)
    elif pick == "keys":
        el.crossed_keys(f, cx, cy, s, on)
    elif pick == "sword":
        el.sword_up(f, cx, cy, s * 1.1, on)
    elif pick == "annulets":
        el.annulets(f, cx, cy, s * 1.2, on)
    else:
        el.lozenges(f, cx, cy, s * 1.1, on)
    if rnd.random() < 0.35:
        f.border(GOLD, 0.8, 1.4)
    return div, field, other


def huaxia(f, rnd):
    virtue = rnd.randrange(5)
    color = WUDE[virtue][1]
    light = virtue in (2, 3)
    ink = "#2A0C0A" if light else GOLD
    trim = "#5A1410" if light else GOLD
    el.rect(f, 0, 0, AW, AH, color)
    layout = rnd.choice(["glyph", "glyph", "sunmoon", "dipper", "bagua", "dragon"])
    if rnd.random() < 0.6:
        fc.teeth(f, trim, trim)
    if rnd.random() < 0.4:
        el.sea_cliff(f, trim, color)
    cx = AW / 2 - 2
    if layout == "glyph":
        holder = rnd.choice(["ring", "seal", "none"])
        if holder == "ring":
            fc.disc(f, cx, AH / 2, 14.5, trim, color)
        elif holder == "seal":
            fc.seal(f, cx, AH / 2, 13.5, trim, color)
        fc.big_glyph(f, rnd.choice(NAMES), cx, AH / 2 + 0.6, 22 if holder != "none" else 26, ink)
    elif layout == "sunmoon":
        el.sun_disc(f, cx - 9, AH / 2 - 2, 6, "#B8402A" if not light else "#7E1C18", trim)
        el.moon_disc(f, cx + 9, AH / 2 - 2, 6, BONE if not light else "#2A0C0A", color)
        fc.big_glyph(f, rnd.choice(NAMES), cx, AH / 2 + 2, 14, ink)
    elif layout == "dipper":
        el.dipper(f, cx, AH / 2 - 1, 34, ink)
    elif layout == "bagua":
        el.bagua(f, cx, AH / 2, 14, ink)
        el.taiji(f, cx, AH / 2, 6.5, BONE, "#18181A")
    else:
        fc.disc(f, cx, AH / 2, 15, trim, color)
        fc.charge(f, "dragon_banner.svg", fx.hexc(ink), fx.hexc("#5A1410" if not light else "#7A5E2A"), cx, AH / 2 + 0.3, 24)
    deco = rnd.choice(["clouds", "ruyi", "meander", "double"])
    if deco == "clouds":
        fc.clouds(f, trim)
    elif deco == "ruyi":
        el.ruyi_corners(f, trim)
    elif deco == "meander":
        el.meander_border(f, trim)
    else:
        fc.double_border(f, trim, trim)
    return "huaxia", color, None


def japan(f, rnd):
    field = rnd.choice(list(JAPAN.values()))
    ink = "#18181A" if field == JAPAN["白"] else (BONE if rnd.random() < 0.6 else GOLD)
    el.rect(f, 0, 0, AW, AH, field)
    kind = rnd.choice(list(el.MONS) + ["kikyo"])
    style = rnd.choice(["center", "center", "nobori", "pair"])
    spots = {"center": [(AW / 2, AH / 2, 14)], "nobori": [(AW * 0.3, AH / 2, 11)], "pair": [(AW * 0.3, AH / 2, 9), (AW * 0.7, AH / 2, 9)]}[style]
    if style == "nobori":
        el.rect(f, AW * 0.55, 0, AW * 0.62, AH, ink)
        el.rect(f, AW * 0.68, 0, AW * 0.75, AH, ink)
    for x, y, r in spots:
        if kind == "kikyo":
            el.mon_kikyo(f, x, y, r, ink, field)
        else:
            el.MONS[kind](f, x, y, r, ink)
    if rnd.random() < 0.4:
        el.rect(f, 0, 0, AW, 3, ink)
    return "japan", field, None


def nomad(f, rnd):
    field = rnd.choice(list(NOMAD.values()))
    ink = "#18181A" if field == NOMAD["白"] else rnd.choice([GOLD, BONE])
    el.rect(f, 0, 0, AW, AH, field)
    if rnd.random() < 0.5:
        el.rect(f, 0, AH - 6, AW, AH, rnd.choice([c for c in NOMAD.values() if c != field]))
    kind = rnd.choice(list(el.TAMGA))
    layout = rnd.choice(["tamga", "tamga_sun", "tamga_pair"])
    if layout == "tamga":
        el.tamga(f, AW / 2, AH / 2 - 1, 12, ink, kind)
    elif layout == "tamga_sun":
        el.sun_disc(f, AW / 2, AH / 2 - 7, 5, ink, ink)
        el.tamga(f, AW / 2, AH / 2 + 6, 8, ink, kind)
    else:
        el.tamga(f, AW * 0.33, AH / 2 - 1, 9, ink, kind)
        el.tamga(f, AW * 0.67, AH / 2 - 1, 9, ink, rnd.choice(list(el.TAMGA)))
    # 马尾斿：旗尾几条
    if rnd.random() < 0.5:
        for i in range(5):
            y = 6 + i * 7
            el.rect(f, AW - 4, y, AW, y + 3, ink)
    return "nomad", field, None


def islam(f, rnd):
    field = rnd.choice(list(ISLAM.values()))
    ink = "#141416" if field == ISLAM["白"] else rnd.choice([GOLD, BONE])
    el.rect(f, 0, 0, AW, AH, field)
    band = rnd.random() < 0.4
    if band:
        el.rect(f, 0, 0, AW * 0.25, AH, rnd.choice([c for c in ISLAM.values() if c != field]))
    cx = AW / 2 + (6 if band else 0)
    pick = rnd.choice(["crescent_star", "crescent", "zulfiqar", "khatam", "crescent_tilt"])
    if pick.startswith("crescent"):
        el.crescent(f, cx - 3, AH / 2, 12, ink, field, tilt=(-0.6 if pick == "crescent_tilt" else 0.0))
        if pick == "crescent_star":
            el.khatam(f, cx + 9, AH / 2, 3.6, ink)
    elif pick == "zulfiqar":
        el.zulfiqar(f, cx, AH / 2, 32, ink)
    else:
        el.khatam(f, cx, AH / 2, 10, ink)
        el.ellipse(f, cx, AH / 2, 4, 4, field, relief=False)
    if rnd.random() < 0.4:
        el.zigzag_border(f, ink)
    elif rnd.random() < 0.5:
        fc.script_band(f, AH - 6.5, ink, field)
    if rnd.random() < 0.4:
        f.border(ink, 0.8, 1.4)
    return "islam", field, None


def modern(f, rnd):
    darks = [MODERN[k] for k in ("墨绿", "暗紫", "靛", "暗红", "石青", "玄", "赭")]
    lights = [MODERN[k] for k in ("骨白", "旧铜")]
    for _ in range(40):
        a, b = rnd.choice(darks), rnd.choice(lights)
        if rnd.random() < 0.35:
            a, b = b, rnd.choice(darks)
        div = rnd.choice(["triband", "triband_v", "canton", "hoist_triangle", "nordic_cross", "per_fess", "per_pale", "pale",
                          "fess", "per_bend", "plain", "saltire", "bordure"])
        if not looks_real(div, a, b):
            break
    el.DIVISIONS[div](f, a, b)
    under = b if div in ("triband", "triband_v", "pale", "fess", "canton", "hoist_triangle") else a
    if div in ("per_fess", "per_pale", "per_bend", "saltire", "nordic_cross"):
        el.ellipse(f, AW / 2, AH / 2, 13.5, 13.5, GOLD if under in darks else "#18181A")
        el.ellipse(f, AW / 2, AH / 2, 12.3, 12.3, a, relief=False)
        under = a
    ink = GOLD if under in darks else "#18181A"
    cx, cy = (AW * 0.21, AH * 0.25) if div == "canton" else ((AW * 0.16, AH / 2) if div == "hoist_triangle" else (AW / 2, AH / 2))
    small = div in ("canton", "hoist_triangle")
    s = 0.5 if small else 1.0
    pick = rnd.choice(["wreath_star", "star_arc", "star_circle", "rising_sun", "cog", "book", "anchor", "torch", "oak", "rose", "dove", "star"])
    if pick == "wreath_star":
        el.wreath(f, cx, cy, 13 * s, ink); el.star(f, cx, cy - 1 * s, 8 * s, ink)
    elif pick == "star_arc":
        el.star_arc(f, cx, cy + 6 * s, 12 * s, ink, size=2.4 * s)
    elif pick == "star_circle":
        el.star_circle(f, cx, cy, 11 * s, ink, size=2.2 * s)
    elif pick == "rising_sun":
        el.rising_sun(f, cx, cy + 6 * s, 7 * s, ink)
    elif pick == "cog":
        el.cog(f, cx, cy, 10 * s, ink, a if not small else b)
    elif pick == "book":
        el.book(f, cx, cy, 20 * s, ink, a)
    elif pick == "anchor":
        el.anchor(f, cx, cy, 24 * s, ink)
    elif pick == "star":
        el.star(f, cx, cy, 10 * s, ink)
    else:
        fn = {"torch": "em_torch", "oak": "em_oak", "rose": "em_rose", "dove": "em_dove"}[pick]
        if under in darks:
            fc.charge(f, fn, None, None, cx, cy, 22 * s)
        else:
            el.ellipse(f, cx, cy, 11 * s, 11 * s, a)
            fc.charge(f, fn, None, None, cx, cy, 18 * s)
    return div, a, b


CULTURES = [("华夏", huaxia), ("西方纹章", western), ("日本家纹", japan), ("游牧塔木加", nomad), ("伊斯兰", islam), ("近代", modern)]


def make(fn, seed):
    f = fx.Flag("#000000")
    fn(f, random.Random(seed * 7919 + hash(fn.__name__) % 1000))
    return fx.finish(f)


def font(size):
    return ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", size)


def gallery(per=8):
    cw, ch, head = 200, 140, 130
    img = Image.new("RGBA", (head + per * cw, len(CULTURES) * ch + 10), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for r, (name, fn) in enumerate(CULTURES):
        y = 6 + r * ch
        d.text((10, y + 55), name, font=font(17), fill=(226, 210, 170, 255))
        for i in range(per):
            pic = make(fn, i + 1).resize((200, 200), Image.NEAREST).crop((0, 33, 200, 167))
            img.alpha_composite(pic, (head + i * cw, y))
    out = os.path.join(HERE, "flag_gallery.png")
    img.convert("RGB").save(out)
    return out


def catalog():
    """元素一览：每个元素画在一面素旗上"""
    items = []
    for name in el.DIVISIONS:
        items.append(("分割·" + name, lambda f, n=name: el.DIVISIONS[n](f, "#4A2458", GOLD)))
    g = GOLD
    for label, draw in [
        ("圆饼", lambda f: el.roundels(f, AW / 2, AH / 2, 24, g, 5)), ("星", lambda f: el.mullets(f, AW / 2, AH / 2, 24, g, 6)),
        ("宽臂十字", lambda f: el.cross_pattee(f, AW / 2, AH / 2, 24, g)), ("截十字", lambda f: el.cross_couped(f, AW / 2, AH / 2, 24, g)),
        ("城堡", lambda f: el.tower(f, AW / 2, AH / 2, 24, g)), ("交钥", lambda f: el.crossed_keys(f, AW / 2, AH / 2, 26, g)),
        ("剑", lambda f: el.sword_up(f, AW / 2, AH / 2, 30, g)), ("环", lambda f: el.annulets(f, AW / 2, AH / 2, 26, g)),
        ("菱", lambda f: el.lozenges(f, AW / 2, AH / 2, 26, g)),
        ("日月", lambda f: (el.sun_disc(f, 21, 18, 6, "#B8402A", g), el.moon_disc(f, 39, 18, 6, BONE, "#4A2458"))),
        ("北斗", lambda f: el.dipper(f, AW / 2, AH / 2, 34, g)), ("八卦太极", lambda f: (el.bagua(f, AW / 2, AH / 2, 14, g), el.taiji(f, AW / 2, AH / 2, 6.5, BONE, "#18181A"))),
        ("回纹边", lambda f: el.meander_border(f, g)), ("海水江崖", lambda f: el.sea_cliff(f, g, "#4A2458")), ("如意角", lambda f: el.ruyi_corners(f, g)),
        ("国号大字", lambda f: fc.big_glyph(f, "昭", AW / 2, AH / 2, 26, g)),
    ] + [("家纹·" + k, (lambda f, k=k: el.MONS[k](f, AW / 2, AH / 2, 14, g))) for k in el.MONS] + [
        ("家纹·桔梗", lambda f: el.mon_kikyo(f, AW / 2, AH / 2, 14, g, "#4A2458")),
    ] + [("塔木加·" + k, (lambda f, k=k: el.tamga(f, AW / 2, AH / 2, 12, g, k))) for k in el.TAMGA] + [
        ("新月", lambda f: el.crescent(f, AW / 2, AH / 2, 12, g, "#4A2458")), ("八角星", lambda f: el.khatam(f, AW / 2, AH / 2, 10, g)),
        ("双尖剑", lambda f: el.zulfiqar(f, AW / 2, AH / 2, 32, g)), ("锯齿边", lambda f: el.zigzag_border(f, g)),
        ("星弧", lambda f: el.star_arc(f, AW / 2, AH / 2 + 6, 12, g)), ("星环", lambda f: el.star_circle(f, AW / 2, AH / 2, 11, g)),
        ("旭日", lambda f: el.rising_sun(f, AW / 2, AH / 2 + 6, 7, g)), ("齿轮", lambda f: el.cog(f, AW / 2, AH / 2, 10, g, "#4A2458")),
        ("书", lambda f: el.book(f, AW / 2, AH / 2, 22, g, "#4A2458")), ("锚", lambda f: el.anchor(f, AW / 2, AH / 2, 26, g)),
        ("月桂环", lambda f: el.wreath(f, AW / 2, AH / 2, 13, g)),
        ("百合(底稿)", lambda f: fc.charge(f, "fleur.svg", fx.hexc(g), fx.hexc(GOLD_DARK), AW / 2, AH / 2, 26)),
        ("双头鹰(底稿)", lambda f: fc.charge(f, "eagle_double.svg", fx.hexc(g), fx.hexc(GOLD_DARK), AW / 2, AH / 2, 30)),
        ("鹰(底稿)", lambda f: fc.charge(f, "eagle_rising.svg", fx.hexc(g), fx.hexc(GOLD_DARK), AW / 2, AH / 2, 28)),
        ("狼首(底稿)", lambda f: fc.charge(f, "wolf_porsanger.svg", fx.hexc(g), fx.hexc("#2A1A10"), AW / 2, AH / 2, 26)),
        ("渡鸦(底稿)", lambda f: fc.charge(f, "raven_ramnes.svg", fx.hexc(g), None, AW / 2, AH / 2, 26)),
        ("团龙(底稿)", lambda f: fc.charge(f, "dragon_banner.svg", fx.hexc(g), fx.hexc(GOLD_DARK), AW / 2, AH / 2, 26)),
    ]:
        items.append((label, draw))
    cols = 10
    cw, ch = 150, 120
    rows = (len(items) + cols - 1) // cols
    img = Image.new("RGBA", (cols * cw, rows * ch), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for i, (label, draw) in enumerate(items):
        f = fx.Flag("#4A2458")
        draw(f)
        pic = fx.finish(f).resize((150, 150), Image.NEAREST).crop((0, 25, 150, 125))
        x, y = (i % cols) * cw, (i // cols) * ch
        img.alpha_composite(pic, (x, y))
        tw = d.textlength(label, font=font(12))
        d.text((x + 75 - tw / 2, y + 100), label, font=font(12), fill=(200, 196, 186, 255))
    out = os.path.join(HERE, "flag_catalog.png")
    img.convert("RGB").save(out)
    return out, len(items)


if __name__ == "__main__":
    print(catalog())
    print(gallery())
