"""国旗国徽创建器(样品阶段，2026-11-29)：按设计库(Docs/flag-emblem-design-library.md)把元素随机拼成一国的旗与徽，
改朝换代、篡位、旁支入继、换党、称帝这些事只改其中一两层。

  · 旗沿用 flag_formal 的正式旗画法：3:2、60×40 像素格、限色、纹样一格浮雕、深框投影、最近邻放大；
  · 徽在 60×60 像素格上画(印、盾、圆章三种底形)，同样限色、最近邻放大；
  · 只出样品图(Tools/IconForge/flag_creator_preview.png)给人看，游戏里不读。

用法：python Tools/IconForge/flag_creator.py
"""
import os
import random
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flag_formal as fx  # noqa: E402
import flag_forge as ff  # noqa: E402

AW, AH, R = fx.AW, fx.AH, fx.R
W, H = fx.W, fx.H
hexc = fx.hexc

# ───────── 设计库(样品用的一小份；全表见 Docs/flag-emblem-design-library.md) ─────────
GOLD, GOLD_DARK, BONE = "#C8A04A", "#7A5E2A", "#D6CFBC"
# 华夏五德正色：改朝换代按相生推一位(木→火→土→金→水→木)
WUDE = [("木", "#2E5546"), ("火", "#7E1C18"), ("土", "#9C7A2C"), ("金", "#CFC8B4"), ("水", "#1E1F24")]
# 纹章七色：金属(金、银)与颜色(红、蓝、绿、黑、紫)，色不压色、金属不压金属
METALS = {"or": GOLD, "argent": BONE}
TINCTURES = {"gules": "#7A1A1A", "azure": "#1F3A66", "vert": "#24502E", "sable": "#18181A", "purpure": "#4A2458"}
FONT_KAI = "C:/Windows/Fonts/STKAITI.TTF"


def glyph(f, ch, cx, cy, size, color):
    """汉字纹(国号字)：楷体，计入浮雕"""
    font = ImageFont.truetype(FONT_KAI, int(size * R))
    box = f.d.textbbox((0, 0), ch, font=font)
    x = cx * R - (box[0] + box[2]) / 2
    y = cy * R - (box[1] + box[3]) / 2
    f.d.text((x, y), ch, font=font, fill=hexc(color))
    m = Image.new("L", (W, H), 0)
    ImageDraw.Draw(m).text((x, y), ch, font=font, fill=255)
    f.emblem.paste(255, (0, 0), m)


def disc(f, cx, cy, r, ring, inner):
    f.d.ellipse([(cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R], fill=hexc(ring))
    f.d.ellipse([(cx - r + 1.2) * R, (cy - r + 1.2) * R, (cx + r - 1.2) * R, (cy + r - 1.2) * R], fill=hexc(inner))
    f.emblem.paste(255, (0, 0), fx.ring_mask(cx, cy, r, 1.2))


def seal(f, cx, cy, s, ring, inner):
    """方印底章"""
    f.rect([(cx - s) * R, (cy - s) * R, (cx + s) * R, (cy + s) * R], ring)
    f.rect([(cx - s + 1.2) * R, (cy - s + 1.2) * R, (cx + s - 1.2) * R, (cy + s - 1.2) * R], inner)
    m = Image.new("L", (W, H), 0)
    ImageDraw.Draw(m).rectangle([(cx - s) * R, (cy - s) * R, (cx + s) * R, (cy + s) * R], outline=255, width=int(1.2 * R))
    f.emblem.paste(255, (0, 0), m)


def flame_edge(f, color):
    """牙旗火焰齿边(旗尾一侧)：一排三角齿"""
    c = hexc(color)
    n = 7
    for i in range(n):
        y0, y1 = H * i / n, H * (i + 1) / n
        f.d.polygon([(W, y0), (W - 3.2 * R, (y0 + y1) / 2), (W, y1)], fill=c)


def label(f, color):
    """差异标(旁支)：首部三齿横带"""
    c = hexc(color)
    y = 3.2 * R
    f.d.rectangle([12 * R, y, (AW - 12) * R, y + 1.4 * R], fill=c)
    for x in (18, AW / 2, AW - 18):
        f.d.rectangle([(x - 1.6) * R, y, (x + 1.6) * R, y + 4.2 * R], fill=c)


def crescent(f, cx, cy, r, color, field):
    f.d.ellipse([(cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R], fill=hexc(color))
    o = r * 0.32
    f.d.ellipse([(cx - r + o * 1.6) * R, (cy - r + o * 0.4) * R, (cx + r + o * 0.9) * R, (cy + r - o * 0.4) * R], fill=hexc(field))
    m = Image.new("L", (W, H), 0)
    md = ImageDraw.Draw(m)
    md.ellipse([(cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R], fill=255)
    md.ellipse([(cx - r + o * 1.6) * R, (cy - r + o * 0.4) * R, (cx + r + o * 0.9) * R, (cy + r - o * 0.4) * R], fill=0)
    f.emblem.paste(255, (0, 0), m)


def star(f, cx, cy, r, color):
    pts = [(x * R, y * R) for x, y in ff.star_points(cx, cy, r, r * 0.42)]
    f.d.polygon(pts, fill=hexc(color))
    m = Image.new("L", (W, H), 0)
    ImageDraw.Draw(m).polygon(pts, fill=255)
    f.emblem.paste(255, (0, 0), m)


def script_band(f, y, color, field):
    """文字饰带(不写真实文字)：一道带，带上一行抽象笔画"""
    f.rect([4 * R, (y - 2.2) * R, (AW - 4) * R, (y + 2.2) * R], color)
    rnd = random.Random(7)
    x = 7.0
    while x < AW - 8:
        w = rnd.choice((1.2, 2.0, 2.8))
        h = rnd.choice((1.0, 1.6, 2.6))
        f.rect([x * R, (y + 1.2 - h) * R, (x + w) * R, (y + 1.2) * R], field)
        x += w + rnd.choice((0.8, 1.4))


def charge(f, name, color, line, cx, cy, height):
    """纹章底稿(公有领域)或 flag_forge 画法"""
    if name.endswith(".svg"):
        src = fx.source_emblem(name, "recolor" if "wolf" in name else "dark" if "raven" in name else ("solid" if ("dragon" in name or "fleur" in name) else "lineart"))
        if src:
            def c(v): return v if (v is None or isinstance(v, tuple)) else hexc(v)
            f.place(src[0], src[1], c(color), c(line), cx, cy, height)
        return
    f.paste_rgba(fx.old_emblem(getattr(ff, name)), cx, cy, height)



FONT_WEI = "C:/Windows/Fonts/STXINWEI.TTF"   # 华文新魏：笔画厚重，缩到像素格上还立得住


def mask_of(draw_fn):
    m = Image.new("L", (W, H), 0)
    draw_fn(ImageDraw.Draw(m))
    return m


FONT_SEAL = os.path.join(HERE, "source", "fonts", "LXGWSeal-Regular.ttf")
_SEAL = None


def _seal_has(ch):
    global _SEAL
    if _SEAL is None:
        from fontTools.ttLib import TTFont  # noqa: WPS433
        _SEAL = set(TTFont(FONT_SEAL).getBestCmap()) if os.path.exists(FONT_SEAL) else set()
    return ord(ch) in _SEAL


def big_glyph(f, ch, cx, cy, size, color, edge=None):
    """大字国号(牙旗大书)：华夏旗上的字一律小篆(用户 11-29)；字库没有的字才退回新魏"""
    import seal_fonts as sf
    hit = sf.resolve(ch)   # 霞鹜篆书先用，没有的用全字库说文补，简体查不到换繁体
    seal = hit is not None
    ebas = seal and hit[2]
    if seal:
        ch = hit[1]
    font = ImageFont.truetype(hit[0] if seal else FONT_WEI, int(size * R * (0.95 * (sf.EBAS_SCALE if ebas else 1) if seal else 1.0)))
    box = f.d.textbbox((0, 0), ch, font=font)
    x = cx * R - (box[0] + box[2]) / 2
    y = cy * R - (box[1] + box[3]) / 2
    if edge:
        f.d.text((x, y), ch, font=font, fill=hexc(edge), stroke_width=int(0.9 * R), stroke_fill=hexc(edge))
    # 篆字笔画细，加一圈同色描边撑粗(缩到 60×40 才立得住)
    f.d.text((x, y), ch, font=font, fill=hexc(color), stroke_width=int(0.3 * R * (sf.EBAS_STROKE if ebas else 1)) if seal else 0,
             stroke_fill=hexc(color))
    f.emblem.paste(255, (0, 0), mask_of(lambda d: d.text((x, y), ch, font=font, fill=255)))


def teeth(f, color, edge, depth=6.0, n=4):
    """牙旗火焰齿：旗尾一条齿带，四个大齿朝外"""
    c = hexc(color)
    x0 = W - depth * R
    f.rect([x0 - 1.0 * R, 0, x0, H], color)
    for i in range(n):
        y0, y1 = H * i / n, H * (i + 1) / n
        f.d.polygon([(x0, y0 + 0.6 * R), (W, (y0 + y1) / 2), (x0, y1 - 0.6 * R)], fill=c)
    f.emblem.paste(255, (0, 0), mask_of(lambda d: d.rectangle([x0 - 1.0 * R, 0, x0, H], fill=255)))


def double_border(f, outer, inner):
    f.border(outer, 1.2, 0.0)
    f.border(inner, 0.5, 2.2)


def clouds(f, color, inset=4.6, r=1.9):
    """四角云头"""
    for (x, y) in ((inset, inset), (AW - inset, inset), (inset, AH - inset), (AW - inset, AH - inset)):
        for dx, dy, rr in ((0, 0, r), (-r * 0.8, r * 0.5, r * 0.7), (r * 0.8, r * 0.5, r * 0.7)):
            f.d.ellipse([(x + dx - rr) * R, (y + dy - rr) * R, (x + dx + rr) * R, (y + dy + rr) * R], fill=hexc(color))
        f.emblem.paste(255, (0, 0), mask_of(lambda d: d.ellipse([(x - r) * R, (y - r) * R, (x + r) * R, (y + r) * R], fill=255)))


def khatam(f, cx, cy, r, color, hole=None):
    """八角尖星"""
    pp = [(x * R, y * R) for x, y in ff.star_points(cx, cy, r * 1.25, r * 0.62, n=8, rot=-90)]
    f.d.polygon(pp, fill=hexc(color))
    f.emblem.paste(255, (0, 0), mask_of(lambda d: d.polygon(pp, fill=255)))


def lattice(f, color, step=4.0):
    """菱格暗纹(铺满旗面，压暗一档)"""
    c = hexc(color)
    for k in range(-12, 30):
        x = k * step
        f.d.line([(x * R, 0), ((x + AH) * R, H)], fill=c, width=int(0.35 * R))
        f.d.line([((x + AH) * R, 0), (x * R, H)], fill=c, width=int(0.35 * R))


def wreath(f, cx, cy, r, color):
    """月桂环：左右两道弧枝，枝上大叶，顶上留口"""
    import math
    c = hexc(color)
    for side in (-1, 1):
        stem = []
        for i in range(13):
            a = math.radians(-60 + i * 12.5)          # 从底下往上到侧上方
            stem.append(((cx + side * r * math.sin(math.radians(90) - a) * -1 if False else cx + side * r * math.cos(a)) * R,
                         (cy + r * math.sin(-a) * -1) * R))
        f.d.line(stem, fill=c, width=int(0.7 * R))
        f.emblem.paste(255, (0, 0), mask_of(lambda d, st=stem: d.line(st, fill=255, width=int(0.7 * R))))
        for i in range(1, 12, 2):
            a = math.radians(-60 + i * 12.5)
            x, y = cx + side * r * math.cos(a), cy - r * math.sin(a) * -1
            tang = math.atan2(math.cos(a), -side * math.sin(a))
            for off in (-1, 1):
                rot = tang + off * 0.55
                lx, ly = 2.3, 1.05
                pts = []
                for t in range(12):
                    tt = t / 12 * 2 * math.pi
                    px, py = lx * math.cos(tt) + lx * 0.85, ly * math.sin(tt)
                    pts.append(((x + px * math.cos(rot) - py * math.sin(rot)) * R, (y + px * math.sin(rot) + py * math.cos(rot)) * R))
                f.d.polygon(pts, fill=c)
                f.emblem.paste(255, (0, 0), mask_of(lambda d, pts=pts: d.polygon(pts, fill=255)))


def roundel(f, cx, cy, r, ring, inner):
    disc(f, cx, cy, r, ring, inner)


# ───────── 旗(按"基因"拼) ─────────

def render(g):
    field = g["field"]
    f = fx.Flag(field)
    div = g.get("division", "plain")
    c = g.get("colors", [])
    if div == "htri":
        f.rect([0, 0, W, H / 3], c[0]); f.rect([0, H * 2 / 3, W, H], c[0]); f.rect([0, H / 3, W, H * 2 / 3], c[1])
    elif div == "hoist_band":
        f.rect([0, 0, W * 0.3, H], c[0])
    elif div == "quarterly":
        f.rect([0, 0, W / 2, H / 2], c[0]); f.rect([W / 2, H / 2, W, H], c[0])
        f.rect([W / 2, 0, W, H / 2], c[1]); f.rect([0, H / 2, W / 2, H], c[1])
    if g.get("flame"):
        flame_edge(f, g["flame"])
    if g.get("bordure"):
        f.border(g["bordure"], 1.6, 0.0)
    if g.get("border"):
        f.border(g["border"], 0.8, 1.6)
    for item in g.get("items", []):
        kind = item[0]
        if kind == "disc":
            disc(f, *item[1:])
        elif kind == "seal":
            seal(f, *item[1:])
        elif kind == "glyph":
            glyph(f, *item[1:])
        elif kind == "charge":
            charge(f, *item[1:])
        elif kind == "label":
            label(f, item[1])
        elif kind == "crescent":
            crescent(f, *item[1:5], field if len(item) < 6 else item[5])
        elif kind == "star":
            star(f, *item[1:])
        elif kind == "band":
            script_band(f, item[1], item[2], field)
        elif kind == "bigglyph":
            big_glyph(f, *item[1:])
        elif kind == "teeth":
            teeth(f, *item[1:])
        elif kind == "double":
            double_border(f, *item[1:])
        elif kind == "clouds":
            clouds(f, *item[1:])
        elif kind == "khatam":
            khatam(f, *item[1:])
        elif kind == "lattice":
            lattice(f, *item[1:])
        elif kind == "wreath":
            wreath(f, *item[1:])
        elif kind == "roundel":
            roundel(f, *item[1:])
        elif kind == "rect":
            f.rect([item[1] * R, item[2] * R, item[3] * R, item[4] * R], item[5])
    return fx.finish(f)


# ───────── 徽(60×60) ─────────
EW = 60
ER = 10


def emblem(kind, g):
    S = EW * ER
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    def P(v): return int(round(v * ER))
    if kind == "seal":
        # 方印：朱底白文国号、外框、印钮云头
        d.rectangle([P(8), P(10), P(52), P(54)], fill=hexc(g["ink"]))
        d.rectangle([P(11), P(13), P(49), P(51)], outline=hexc(BONE), width=P(1.4))
        font = ImageFont.truetype(FONT_KAI, P(30))
        b = d.textbbox((0, 0), g["char"], font=font)
        d.text((P(30) - (b[0] + b[2]) / 2, P(32) - (b[1] + b[3]) / 2), g["char"], font=font, fill=hexc(BONE))
        d.ellipse([P(22), P(2), P(38), P(12)], fill=hexc(GOLD))
        if g.get("dragon"):
            d.rectangle([P(4), P(6), P(56), P(58)], outline=hexc(GOLD), width=P(1.6))
    elif kind == "shield":
        # 盾形纹章 + 位阶冠
        shield = [(P(14), P(18)), (P(46), P(18)), (P(46), P(38)), (P(30), P(54)), (P(14), P(38))]
        d.polygon(shield, fill=hexc(g["field"]))
        if g.get("quarter"):
            q = hexc(g["quarter"])
            d.rectangle([P(30), P(18), P(46), P(34)], fill=q)
            d.polygon([(P(14), P(34)), (P(30), P(34)), (P(30), P(54)), (P(14), P(38))], fill=q)
        d.line(shield + [shield[0]], fill=hexc(GOLD), width=P(1.4))
        fl = fx.source_emblem("fleur.svg", "solid")
        if fl:
            spots = ((P(16.5), P(20)), (P(32.5), P(36))) if g.get("quarter") else ((P(23), P(24)),)
            size = (P(11), P(13)) if g.get("quarter") else (P(14), P(17))
            sil = fl[0].resize(size).point(lambda v: 255 if v > 110 else 0)
            for spot in spots:
                img.paste(Image.new("RGBA", sil.size, hexc(GOLD) + (255,)), spot, sil)
        rank = g.get("crown", 0)
        if rank:
            pts = [(P(16), P(16)), (P(16), P(9)), (P(21), P(13)), (P(25), P(6)), (P(30), P(12)), (P(35), P(6)),
                   (P(39), P(13)), (P(44), P(9)), (P(44), P(16))]
            d.polygon(pts, fill=hexc(GOLD))
            if rank > 1:
                d.ellipse([P(27), P(1), P(33), P(7)], fill=hexc(GOLD))
                d.rectangle([P(29), P(-1), P(31), P(3)], fill=hexc(GOLD))
    elif kind == "roundel":
        # 近代圆章：麦穗环、中央理念纹
        d.ellipse([P(6), P(6), P(54), P(54)], fill=hexc(g["field"]))
        d.ellipse([P(6), P(6), P(54), P(54)], outline=hexc(GOLD), width=P(1.6))
        for side in (-1, 1):
            for i in range(7):
                a = np.radians(200 - i * 22) if side < 0 else np.radians(-20 + i * 22)
                x = 30 + side * 0 + 19 * np.cos(a) * (1 if side > 0 else 1)
                y = 32 + 19 * np.sin(a) * -1
                if (side < 0 and x < 30) or (side > 0 and x > 30):
                    d.ellipse([P(x - 2.4), P(y - 1.4), P(x + 2.4), P(y + 1.4)], fill=hexc(GOLD))
        lay = fx.old_emblem(getattr(ff, g["badge"]))
        lay = lay.resize((P(24), P(24)))
        img.alpha_composite(lay, (P(18), P(18)))
    small = img.resize((EW, EW), Image.BOX)
    arr = np.asarray(small).astype(np.float32)
    alpha = arr[..., 3] > 110
    rgb = fx.grade_colors(arr[..., :3])
    out = np.zeros((EW + 2, EW + 2, 4), np.uint8)
    out[1:-1, 1:-1, :3] = np.clip(rgb, 0, 255)
    out[1:-1, 1:-1, 3] = np.where(alpha, 255, 0)
    # 1px 深色描边
    a = out[..., 3] > 0
    edge = np.zeros_like(a)
    edge[1:, :] |= a[:-1, :]; edge[:-1, :] |= a[1:, :]; edge[:, 1:] |= a[:, :-1]; edge[:, :-1] |= a[:, 1:]
    edge &= ~a
    out[edge] = fx.OUTLINE + (255,)
    im = Image.fromarray(out, "RGBA").resize(((EW + 2) * 2, (EW + 2) * 2), Image.NEAREST)
    canvas = Image.new("RGBA", (fx.CANVAS, fx.CANVAS), (0, 0, 0, 0))
    canvas.alpha_composite(im, ((fx.CANVAS - im.width) // 2, (fx.CANVAS - im.height) // 2))
    return canvas


# ───────── 样品：四条世系，每条一串事件 ─────────

DARK = "#2A0C0A"


def huaxia(virtue, ch, frame="ring", split=None):
    """牙旗：五德正色、大书国号、旗尾火焰齿、双金边、四角云头。土、金两德是浅底，纹样转深色"""
    name, color = WUDE[virtue]
    light = virtue in (2, 3)
    ink = DARK if light else GOLD
    trim = "#5A1410" if light else GOLD
    items = [("teeth", trim, "#8A2A1E" if light else GOLD_DARK)]
    if split:
        items.append(("rect", 0, 0, 13, AH, split))
    cx = AW / 2 - 2 + (5 if split else 0)
    if frame == "ring":
        items.append(("roundel", cx, AH / 2, 15, trim, color))
    else:
        items.append(("seal", cx, AH / 2, 14, trim, color))
    items.append(("bigglyph", ch, cx, AH / 2 + 0.6, 22, ink))
    items.append(("double", trim, trim))
    items.append(("clouds", trim))
    return {"field": color, "items": items}


ROWS = [
    ("华夏·五德相生", [
        ("立国「乾」·火德尚赤", "flag", huaxia(1, "乾")),
        ("改朝换代「靖」·火生土尚黄", "flag", huaxia(2, "靖")),
        ("权臣篡位不改号·圆章换方印", "flag", huaxia(2, "靖", frame="seal")),
        ("宗室另立(分治)·旗头玄色竖带", "flag", huaxia(2, "靖", split="#1E1F24")),
        ("国徽·方印「靖」", "emblem", ("seal", {"ink": "#7E1C18", "char": "靖", "dragon": True})),
    ]),
    ("西方封建·家族纹章", [
        ("王室甲·紫底金百合", "flag", {"field": TINCTURES["purpure"], "items": [
            ("lattice", "#3A1C46"), ("charge", "fleur.svg", GOLD, GOLD_DARK, AW / 2, AH / 2, 30), ("double", GOLD, GOLD)]}),
        ("外家入继·四分合纹(金底黑双头鹰)", "flag", {"field": TINCTURES["purpure"], "division": "quarterly",
                                    "colors": [TINCTURES["purpure"], GOLD], "items": [
            ("charge", "fleur.svg", GOLD, GOLD_DARK, AW / 4, AH / 4, 15),
            ("charge", "fleur.svg", GOLD, GOLD_DARK, AW * 3 / 4, AH * 3 / 4, 15),
            ("charge", "eagle_double.svg", "#161414", "#46403A", AW * 3 / 4, AH / 4, 17),
            ("charge", "eagle_double.svg", "#161414", "#46403A", AW / 4, AH * 3 / 4, 17),
            ("double", GOLD, GOLD)]}),
        ("旁支入继·首部加银色差异标", "flag", {"field": TINCTURES["purpure"], "items": [
            ("lattice", "#3A1C46"), ("charge", "fleur.svg", GOLD, GOLD_DARK, AW / 2, AH / 2 + 3, 26), ("label", BONE), ("double", GOLD, GOLD)]}),
        ("篡夺·新家族金底黑双头鹰", "flag", {"field": GOLD, "bordure": TINCTURES["gules"], "items": [
            ("charge", "eagle_double.svg", "#161414", "#46403A", AW / 2, AH / 2, 33)]}),
        ("国徽·盾+帝冠(称帝升冠)", "emblem", ("shield", {"field": TINCTURES["purpure"], "quarter": GOLD, "crown": 2})),
    ]),
    ("伊斯兰·王朝色", [
        ("立朝·白旗黑新月八角星", "flag", {"field": "#D6CFBC", "items": [
            ("crescent", AW / 2 - 4, AH / 2, 14, "#1E1F24"), ("khatam", AW / 2 + 10, AH / 2, 4.6, "#1E1F24", "#D6CFBC"),
            ("double", "#1E1F24", "#1E1F24")]}),
        ("改朝换代·黑旗金新月", "flag", {"field": "#141416", "items": [
            ("lattice", "#22201C"), ("crescent", AW / 2 - 4, AH / 2, 14, GOLD, "#141416"), ("khatam", AW / 2 + 10, AH / 2, 4.6, GOLD, "#141416"),
            ("double", GOLD, GOLD)]}),
        ("权臣篡位·加金色文字饰带", "flag", {"field": "#141416", "items": [
            ("lattice", "#22201C"), ("crescent", AW / 2 - 4, AH / 2 - 4, 11, GOLD, "#141416"), ("khatam", AW / 2 + 8, AH / 2 - 4, 3.8, GOLD, "#141416"),
            ("band", AH - 7.5, GOLD), ("double", GOLD, GOLD)]}),
        ("称哈里发·绿旗头竖带", "flag", {"field": "#141416", "division": "hoist_band", "colors": ["#1F4A30"], "items": [
            ("crescent", AW / 2 + 4, AH / 2, 13, GOLD, "#141416"), ("khatam", AW / 2 + 16, AH / 2, 4.2, GOLD, "#141416"),
            ("khatam", AW * 0.15, AH / 2, 4.6, GOLD, "#1F4A30"), ("double", GOLD, GOLD)]}),
    ]),
    ("近代·民族色+执政党", [
        ("保守党执政·橡叶", "flag", {"field": "#1E3A2A", "division": "htri", "colors": ["#1E3A2A", "#9C7A3A"], "items": [
            ("wreath", AW / 2, AH / 2, 14, GOLD), ("charge", "em_oak", None, None, AW / 2, AH / 2 - 1, 19)]}),
        ("换党(社民)·中带换党色", "flag", {"field": "#1E3A2A", "division": "htri", "colors": ["#1E3A2A", "#6E1E1E"], "items": [
            ("wreath", AW / 2, AH / 2, 14, GOLD), ("charge", "em_rose", None, None, AW / 2, AH / 2 - 1, 19)]}),
        ("革命·新旗留民族色竖带", "flag", {"field": "#6E1E1E", "division": "hoist_band", "colors": ["#1E3A2A"], "items": [
            ("wreath", AW * 0.62, AH / 2, 14, GOLD), ("star", AW * 0.62, AH / 2 - 1, 9.5, GOLD)]}),
        ("复辟·旧旗加王冠", "flag", {"field": "#1E3A2A", "division": "htri", "colors": ["#1E3A2A", "#9C7A3A"], "items": [
            ("wreath", AW / 2, AH / 2, 14, GOLD), ("charge", "em_crown_blue", None, None, AW / 2, AH / 2 - 1, 15)]}),
        ("国徽·圆章麦穗(随执政党换纹)", "emblem", ("roundel", {"field": "#1E3A2A", "badge": "em_rose"})),
    ]),
]


def label_font(size):
    return ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", size)


def sheet():
    cell_w, cell_h = 250, 200
    cols = max(len(r[1]) for r in ROWS)
    head = 190
    img = Image.new("RGBA", (head + cols * cell_w, len(ROWS) * cell_h + 20), (46, 44, 40, 255))
    d = ImageDraw.Draw(img)
    for r, (title, cells) in enumerate(ROWS):
        y = 10 + r * cell_h
        d.text((12, y + 80), title, font=label_font(17), fill=(226, 210, 170, 255))
        for c, (caption, kind, spec) in enumerate(cells):
            x = head + c * cell_w
            if kind == "flag":
                big = render(spec).resize((240, 240), Image.NEAREST)
                img.alpha_composite(big.crop((0, 40, 240, 200)), (x, y))
            else:
                img.alpha_composite(emblem(*spec).resize((160, 160), Image.NEAREST), (x + 40, y))
            tw = d.textlength(caption, font=label_font(14))
            d.text((x + 120 - tw / 2, y + 166), caption, font=label_font(14), fill=(200, 196, 186, 255))
            if c > 0:
                d.text((x - 14, y + 70), "→", font=label_font(20), fill=(160, 150, 120, 255))
    out = os.path.join(HERE, "flag_creator_preview.png")
    img.convert("RGB").save(out)
    return out


if __name__ == "__main__":
    print(sheet())
