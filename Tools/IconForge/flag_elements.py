"""国旗国徽元素库(几何部分)：纹章分割与寻常纹、华夏纹饰、日本家纹、游牧塔木加、伊斯兰纹样、近代徽记。

坐标都按 60×40 的旗面像素格(flag_formal 的 AW、AH)，画在 Flag 的高分辨率画布上；
"纹"(charge)同时记进 Flag.emblem 起浮雕，"分割"(field)只上色。兽纹、人物类不在这里(要公有领域底稿，见 source/heraldry)。
不画任何现实国家或政党的标志(锤镰、卍、日之丸、六芒星等不收)。
"""
import math

from PIL import Image, ImageDraw

import flag_formal as fx

AW, AH, R = fx.AW, fx.AH, fx.R
W, H = fx.W, fx.H
hexc = fx.hexc


def _c(color):
    return hexc(color) if isinstance(color, str) else color


def _P(pts):
    return [(x * R, y * R) for x, y in pts]


def _mark(f, draw):
    """把一笔同时记进浮雕遮罩"""
    m = Image.new("L", (W, H), 0)
    draw(ImageDraw.Draw(m), 255)
    f.emblem.paste(255, (0, 0), m)


def poly(f, pts, color, relief=True):
    pp = _P(pts)
    f.d.polygon(pp, fill=_c(color))
    if relief:
        _mark(f, lambda d, c: d.polygon(pp, fill=c))


def ellipse(f, cx, cy, rx, ry, color, relief=True):
    box = [(cx - rx) * R, (cy - ry) * R, (cx + rx) * R, (cy + ry) * R]
    f.d.ellipse(box, fill=_c(color))
    if relief:
        _mark(f, lambda d, c: d.ellipse(box, fill=c))


MIN_STROKE = 1.0   # 格：细过一格的笔画缩到 60×40 上会糊


def ring(f, cx, cy, r, width, color, relief=True):
    width = max(width, MIN_STROKE)
    box = [(cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R]
    f.d.ellipse(box, outline=_c(color), width=max(1, int(width * R)))
    if relief:
        _mark(f, lambda d, c: d.ellipse(box, outline=c, width=max(1, int(width * R))))


def line(f, pts, width, color, relief=True):
    width = max(width, MIN_STROKE)
    pp = _P(pts)
    f.d.line(pp, fill=_c(color), width=max(1, int(width * R)), joint="curve")
    if relief:
        _mark(f, lambda d, c: d.line(pp, fill=c, width=max(1, int(width * R)), joint="curve"))


def rect(f, x0, y0, x1, y1, color, relief=False):
    poly(f, [(x0, y0), (x1, y0), (x1, y1), (x0, y1)], color, relief)


def star_pts(cx, cy, r, inner=0.42, n=5, rot=-90):
    pts = []
    for i in range(n * 2):
        a = math.radians(rot + i * 180 / n)
        rr = r if i % 2 == 0 else r * inner
        pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    return pts


def star(f, cx, cy, r, color, n=5, inner=0.42):
    poly(f, star_pts(cx, cy, r, inner, n), color)


# ───────── 一、旗面分割(纹章的分割与寻常纹；只上色) ─────────

def _edge_points(x0, x1, y, kind, amp=1.2, step=4.0):
    """分割线的花边：直、波浪、城垛、锯齿"""
    pts = []
    n = int((x1 - x0) / step * 4) + 1
    for i in range(n + 1):
        x = x0 + (x1 - x0) * i / n
        t = (x - x0) / step
        if kind == "wavy":
            dy = amp * math.sin(t * 2 * math.pi)
        elif kind == "indented":
            dy = amp * (1 - 2 * abs((t % 1) - 0.5) * 2)
        elif kind == "embattled":
            dy = amp if (t % 1) < 0.5 else -amp
        else:
            dy = 0
        pts.append((x, y + dy))
    return pts


def per_fess(f, a, b, edge="plain"):
    rect(f, 0, 0, AW, AH, a)
    poly(f, [(0, AH)] + _edge_points(0, AW, AH / 2, edge) + [(AW, AH)], b, relief=False)


def per_pale(f, a, b):
    rect(f, 0, 0, AW / 2, AH, a); rect(f, AW / 2, 0, AW, AH, b)


def per_bend(f, a, b):
    rect(f, 0, 0, AW, AH, a); poly(f, [(0, 0), (AW, AH), (0, AH)], b, relief=False)


def per_saltire(f, a, b):
    rect(f, 0, 0, AW, AH, a)
    poly(f, [(0, 0), (AW / 2, AH / 2), (0, AH)], b, relief=False)
    poly(f, [(AW, 0), (AW / 2, AH / 2), (AW, AH)], b, relief=False)


def quarterly(f, a, b):
    rect(f, 0, 0, AW, AH, a); rect(f, AW / 2, 0, AW, AH / 2, b); rect(f, 0, AH / 2, AW / 2, AH, b)


def gyronny(f, a, b):
    rect(f, 0, 0, AW, AH, a)
    cx, cy = AW / 2, AH / 2
    corners = [(0, 0), (cx, 0), (AW, 0), (AW, cy), (AW, AH), (cx, AH), (0, AH), (0, cy)]
    for i in range(0, 8, 2):
        poly(f, [(cx, cy), corners[i], corners[(i + 1) % 8]], b, relief=False)


def chequy(f, a, b, n=6):
    s = AH / n
    for i in range(int(AW / s) + 1):
        for j in range(n):
            rect(f, i * s, j * s, (i + 1) * s, (j + 1) * s, a if (i + j) % 2 == 0 else b)


def lozengy(f, a, b, s=6.0):
    rect(f, 0, 0, AW, AH, a)
    for i in range(-1, int(AW / s) + 2):
        for j in range(-1, int(AH / s) + 2):
            if (i + j) % 2 == 0:
                cx, cy = i * s, j * s
                poly(f, [(cx, cy - s / 2), (cx + s / 2, cy), (cx, cy + s / 2), (cx - s / 2, cy)], b, relief=False)


def paly(f, a, b, n=6):
    for i in range(n):
        rect(f, AW * i / n, 0, AW * (i + 1) / n, AH, a if i % 2 == 0 else b)


def barry(f, a, b, n=6):
    for i in range(n):
        rect(f, 0, AH * i / n, AW, AH * (i + 1) / n, a if i % 2 == 0 else b)


def bendy(f, a, b, n=6):
    rect(f, 0, 0, AW, AH, a)
    w = (AW + AH) / n
    for i in range(0, n, 2):
        x = -AH + i * w
        poly(f, [(x, 0), (x + w, 0), (x + w + AH, AH), (x + AH, AH)], b, relief=False)


def fess(f, field, color, edge="plain"):
    rect(f, 0, 0, AW, AH, field)
    top = _edge_points(0, AW, AH * 0.36, edge)
    bottom = list(reversed(_edge_points(0, AW, AH * 0.64, edge)))
    poly(f, top + bottom, color, relief=False)


def pale(f, field, color):
    rect(f, 0, 0, AW, AH, field); rect(f, AW * 0.36, 0, AW * 0.64, AH, color)


def bend(f, field, color, sinister=False):
    rect(f, 0, 0, AW, AH, field)
    w = 6.0
    pts = [(0, -w * 0.5), (w, -w * 0.5), (AW, AH - w * 0.5), (AW, AH + w * 0.5), (AW - w, AH + w * 0.5), (0, w * 0.5)]
    pts = [(-4, -2), (4, -2), (AW + 4, AH - 6), (AW + 4, AH + 2), (AW - 4, AH + 2), (-4, 6)]
    if sinister:
        pts = [(AW - x, y) for x, y in pts]
    poly(f, pts, color, relief=False)


def chevron(f, field, color):
    rect(f, 0, 0, AW, AH, field)
    poly(f, [(0, AH * 0.95), (AW / 2, AH * 0.22), (AW, AH * 0.95), (AW, AH * 0.95 + 0.1), (AW, AH), (AW - 7, AH),
             (AW / 2, AH * 0.52), (7, AH), (0, AH)], color, relief=False)


def cross(f, field, color, nordic=False, w=6.0):
    rect(f, 0, 0, AW, AH, field)
    cx = AH / 2 if nordic else AW / 2
    rect(f, cx - w / 2, 0, cx + w / 2, AH, color)
    rect(f, 0, AH / 2 - w / 2, AW, AH / 2 + w / 2, color)


def saltire(f, field, color, w=5.0):
    rect(f, 0, 0, AW, AH, field)
    line(f, [(0, 0), (AW, AH)], w, color, relief=False)
    line(f, [(AW, 0), (0, AH)], w, color, relief=False)


def chief(f, field, color, depth=0.3, edge="plain"):
    rect(f, 0, 0, AW, AH, field)
    poly(f, [(0, 0), (AW, 0)] + list(reversed(_edge_points(0, AW, AH * depth, edge))), color, relief=False)


def pile(f, field, color):
    rect(f, 0, 0, AW, AH, field); poly(f, [(AW * 0.22, 0), (AW * 0.78, 0), (AW / 2, AH * 0.9)], color, relief=False)


def hoist_triangle(f, field, color):
    rect(f, 0, 0, AW, AH, field); poly(f, [(0, 0), (AW * 0.42, AH / 2), (0, AH)], color, relief=False)


def canton(f, field, color):
    rect(f, 0, 0, AW, AH, field); rect(f, 0, 0, AW * 0.42, AH / 2, color)


def bordure(f, field, color, w=3.0):
    rect(f, 0, 0, AW, AH, color); rect(f, w, w, AW - w, AH - w, field)


def triband(f, a, b, c=None, vertical=False):
    c = c or a
    if vertical:
        rect(f, 0, 0, AW / 3, AH, a); rect(f, AW / 3, 0, AW * 2 / 3, AH, b); rect(f, AW * 2 / 3, 0, AW, AH, c)
    else:
        rect(f, 0, 0, AW, AH / 3, a); rect(f, 0, AH / 3, AW, AH * 2 / 3, b); rect(f, 0, AH * 2 / 3, AW, AH, c)


DIVISIONS = {
    "plain": lambda f, a, b: rect(f, 0, 0, AW, AH, a),
    "per_fess": per_fess, "per_fess_wavy": lambda f, a, b: per_fess(f, a, b, "wavy"),
    "per_fess_embattled": lambda f, a, b: per_fess(f, a, b, "embattled"),
    "per_pale": per_pale, "per_bend": per_bend, "per_saltire": per_saltire, "quarterly": quarterly,
    "gyronny": gyronny, "chequy": chequy, "lozengy": lozengy, "paly": paly, "barry": barry, "bendy": bendy,
    "fess": fess, "fess_wavy": lambda f, a, b: fess(f, a, b, "wavy"), "fess_indented": lambda f, a, b: fess(f, a, b, "indented"),
    "pale": pale, "bend": bend, "bend_sinister": lambda f, a, b: bend(f, a, b, True), "chevron": chevron,
    "cross": cross, "nordic_cross": lambda f, a, b: cross(f, a, b, True), "saltire": saltire,
    "chief": chief, "chief_embattled": lambda f, a, b: chief(f, a, b, edge="embattled"), "pile": pile,
    "hoist_triangle": hoist_triangle, "canton": canton, "bordure": bordure,
    "triband": triband, "triband_v": lambda f, a, b: triband(f, a, b, vertical=True),
}


# ───────── 二、西方纹章的几何纹 ─────────

def roundels(f, cx, cy, s, color, n=3):
    spots = {1: [(0, 0)], 2: [(-0.5, 0), (0.5, 0)], 3: [(-0.55, -0.35), (0.55, -0.35), (0, 0.5)],
             5: [(-0.6, -0.5), (0.6, -0.5), (0, 0), (-0.6, 0.5), (0.6, 0.5)]}[n]
    for dx, dy in spots:
        ellipse(f, cx + dx * s, cy + dy * s, s * 0.3, s * 0.3, color)


def mullets(f, cx, cy, s, color, n=3):
    spots = {1: [(0, 0)], 3: [(-0.55, -0.35), (0.55, -0.35), (0, 0.5)], 6: [(-0.6, -0.4), (0, -0.4), (0.6, -0.4), (-0.6, 0.4), (0, 0.4), (0.6, 0.4)]}[n]
    for dx, dy in spots:
        star(f, cx + dx * s, cy + dy * s, s * (0.45 if n == 1 else 0.28), color)


def cross_pattee(f, cx, cy, s, color):
    a, b = s * 0.18, s * 0.5
    for rot in range(4):
        pts = [(-a, 0), (a, 0), (b * 0.7, -b), (-b * 0.7, -b)]
        ang = math.radians(rot * 90)
        poly(f, [(cx + x * math.cos(ang) - y * math.sin(ang), cy + x * math.sin(ang) + y * math.cos(ang)) for x, y in pts], color)
    ellipse(f, cx, cy, a * 1.1, a * 1.1, color)


def cross_couped(f, cx, cy, s, color):
    w = s * 0.24
    rect(f, cx - w / 2, cy - s / 2, cx + w / 2, cy + s / 2, color, True)
    rect(f, cx - s / 2, cy - w / 2, cx + s / 2, cy + w / 2, color, True)


def tower(f, cx, cy, s, color):
    """城堡：三座带垛的塔"""
    for dx, hh in ((-0.32, 0.62), (0, 0.85), (0.32, 0.62)):
        x0, x1 = cx + (dx - 0.13) * s, cx + (dx + 0.13) * s
        y0 = cy + s * 0.45 - hh * s
        rect(f, x0, y0, x1, cy + s * 0.45, color, True)
        for k in range(3):
            if k != 1:
                xx = x0 + (x1 - x0) * k / 2.4
                rect(f, xx, y0 - s * 0.08, xx + (x1 - x0) * 0.3, y0, color, True)
    rect(f, cx - s * 0.45, cy + s * 0.1, cx + s * 0.45, cy + s * 0.45, color, True)


def key(f, cx, cy, s, color):
    ring(f, cx, cy - s * 0.3, s * 0.16, s * 0.07, color)
    rect(f, cx - s * 0.04, cy - s * 0.15, cx + s * 0.04, cy + s * 0.45, color, True)
    rect(f, cx, cy + s * 0.28, cx + s * 0.14, cy + s * 0.34, color, True)
    rect(f, cx, cy + s * 0.38, cx + s * 0.14, cy + s * 0.45, color, True)


def crossed_keys(f, cx, cy, s, color):
    """两把钥匙交叉(教权)"""
    for sign in (-1, 1):
        ang = math.radians(35 * sign)
        bow = (cx - math.sin(ang) * s * 0.35, cy - math.cos(ang) * s * 0.35)
        tip = (cx + math.sin(ang) * s * 0.42, cy + math.cos(ang) * s * 0.42)
        ring(f, bow[0], bow[1], s * 0.12, s * 0.06, color)
        line(f, [bow, tip], s * 0.07, color)


def sword_up(f, cx, cy, s, color, hilt=None):
    hilt = hilt or color
    poly(f, [(cx - s * 0.05, cy + s * 0.25), (cx + s * 0.05, cy + s * 0.25), (cx + s * 0.05, cy - s * 0.4), (cx, cy - s * 0.5),
             (cx - s * 0.05, cy - s * 0.4)], color)
    rect(f, cx - s * 0.2, cy + s * 0.22, cx + s * 0.2, cy + s * 0.29, hilt, True)
    rect(f, cx - s * 0.035, cy + s * 0.29, cx + s * 0.035, cy + s * 0.46, hilt, True)


def annulets(f, cx, cy, s, color, n=3):
    for i in range(n):
        ring(f, cx + (i - (n - 1) / 2) * s * 0.36, cy, s * 0.2, s * 0.07, color)


def lozenges(f, cx, cy, s, color, n=3):
    for i in range(n):
        x = cx + (i - (n - 1) / 2) * s * 0.4
        poly(f, [(x, cy - s * 0.3), (x + s * 0.17, cy), (x, cy + s * 0.3), (x - s * 0.17, cy)], color)


# ───────── 三、华夏纹饰 ─────────

def sun_disc(f, cx, cy, r, color, ring_color):
    ellipse(f, cx, cy, r, r, color); ring(f, cx, cy, r, 0.8, ring_color)


def moon_disc(f, cx, cy, r, color, field):
    ellipse(f, cx, cy, r, r, color)
    ellipse(f, cx + r * 0.42, cy - r * 0.2, r * 0.85, r * 0.85, field, relief=False)


def dipper(f, cx, cy, s, color):
    """北斗七星：七星连线(斗身四星、斗柄三星)"""
    pts = [(-0.5, 0.1), (-0.25, 0.25), (-0.05, 0.05), (-0.25, -0.15), (0.12, -0.2), (0.32, -0.32), (0.55, -0.25)]
    pts = [(cx + x * s, cy + y * s) for x, y in pts]
    line(f, [pts[0], pts[1], pts[2], pts[3], pts[0]], s * 0.025, color)
    line(f, [pts[2], pts[4], pts[5], pts[6]], s * 0.025, color)
    for x, y in pts:
        star(f, x, y, s * 0.075, color, n=4, inner=0.45)


TRIGRAMS = ["111", "000", "001", "100", "010", "101", "011", "110"]


def bagua(f, cx, cy, r, color):
    """八卦环"""
    for i, tri in enumerate(TRIGRAMS):
        a = math.radians(-90 + i * 45)
        tx, ty = cx + r * math.cos(a), cy + r * math.sin(a)
        for k, bit in enumerate(tri):
            off = (k - 1) * r * 0.16
            px, py = tx + off * math.cos(a), ty + off * math.sin(a)
            nx, ny = -math.sin(a), math.cos(a)
            L, gap = r * 0.22, r * 0.05
            if bit == "1":
                line(f, [(px - nx * L, py - ny * L), (px + nx * L, py + ny * L)], r * 0.08, color)
            else:
                line(f, [(px - nx * L, py - ny * L), (px - nx * gap, py - ny * gap)], r * 0.08, color)
                line(f, [(px + nx * gap, py + ny * gap), (px + nx * L, py + ny * L)], r * 0.08, color)


def taiji(f, cx, cy, r, light, dark):
    ellipse(f, cx, cy, r, r, light)
    box = [(cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R]
    f.d.pieslice(box, 90, 270, fill=_c(dark))
    ellipse(f, cx, cy - r / 2, r / 2, r / 2, light, relief=False)
    ellipse(f, cx, cy + r / 2, r / 2, r / 2, dark, relief=False)
    ellipse(f, cx, cy - r / 2, r / 7, r / 7, dark, relief=False)
    ellipse(f, cx, cy + r / 2, r / 7, r / 7, light, relief=False)
    ring(f, cx, cy, r, 0.6, dark)


def meander_border(f, color, inset=1.4, w=2.6):
    """回纹边：沿四边一圈回字形"""
    step = w * 1.5
    for edge in range(4):
        n = int(((AW if edge % 2 == 0 else AH) - 2 * inset) / step)
        for i in range(n):
            t = inset + i * step
            if edge == 0:
                x, y, dx, dy = t, inset, 1, 1
            elif edge == 2:
                x, y, dx, dy = t, AH - inset - w, 1, 1
            elif edge == 1:
                x, y, dx, dy = AW - inset - w, t, 1, 1
            else:
                x, y, dx, dy = inset, t, 1, 1
            u = w / 4
            line(f, [(x, y + w), (x, y), (x + w, y), (x + w, y + w - u), (x + u, y + w - u), (x + u, y + u), (x + w - u * 1.8, y + u)],
                 u * 0.9, color)


def sea_cliff(f, color, field, y=None):
    """海水江崖：旗底一道浪纹，中间三座山崖"""
    y = y if y is not None else AH - 7
    for k in range(3):
        yy = y + k * 2.1
        pts = [(0, AH)]
        for i in range(31):
            x = AW * i / 30
            pts.append((x, yy + 0.8 * math.sin(i * math.pi / 2.5)))
        pts.append((AW, AH))
        poly(f, pts, color if k % 2 == 0 else field, relief=(k == 0))
    for dx, h in ((-6, 5), (0, 8), (6, 5)):
        poly(f, [(AW / 2 + dx - 2.6, y + 2), (AW / 2 + dx, y + 2 - h), (AW / 2 + dx + 2.6, y + 2)], color)


def ruyi_corners(f, color, inset=4.5, s=2.6):
    """如意云头四角"""
    for (x, y, sx, sy) in ((inset, inset, 1, 1), (AW - inset, inset, -1, 1), (inset, AH - inset, 1, -1), (AW - inset, AH - inset, -1, -1)):
        ellipse(f, x, y, s * 0.6, s * 0.6, color)
        ellipse(f, x + sx * s * 0.75, y, s * 0.42, s * 0.42, color)
        ellipse(f, x, y + sy * s * 0.75, s * 0.42, s * 0.42, color)
        line(f, [(x + sx * s * 0.5, y + sy * s * 0.5), (x + sx * s * 1.6, y + sy * s * 1.6)], s * 0.22, color)


# ───────── 四、日本家纹(几何) ─────────

def mon_tomoe(f, cx, cy, r, color, n=3):
    """巴纹：三个逗点旋转"""
    for i in range(n):
        a = math.radians(-90 + i * 360 / n)
        hx, hy = cx + r * 0.42 * math.cos(a), cy + r * 0.42 * math.sin(a)
        ellipse(f, hx, hy, r * 0.32, r * 0.32, color)
        tail = []
        for k in range(10):
            t = k / 9
            aa = a + math.radians(35 + t * 95)
            rr = r * (0.42 + 0.48 * t)
            tail.append((cx + rr * math.cos(aa), cy + rr * math.sin(aa)))
        line(f, [(hx, hy)] + tail, r * 0.2 * 1.0, color)
    ring(f, cx, cy, r * 1.05, r * 0.08, color)


def mon_hishi(f, cx, cy, r, color):
    """割菱：四个菱形"""
    s = r * 0.5
    for dx, dy in ((0, -1), (1, 0), (0, 1), (-1, 0)):
        x, y = cx + dx * s * 0.62, cy + dy * s * 0.62
        poly(f, [(x, y - s * 0.56), (x + s * 0.56, y), (x, y + s * 0.56), (x - s * 0.56, y)], color)


def mon_kuyo(f, cx, cy, r, color):
    """九曜：中央大圆、周围八小圆"""
    ellipse(f, cx, cy, r * 0.32, r * 0.32, color)
    for i in range(8):
        a = math.radians(i * 45)
        ellipse(f, cx + r * 0.72 * math.cos(a), cy + r * 0.72 * math.sin(a), r * 0.2, r * 0.2, color)


def mon_hikiryo(f, cx, cy, r, color, n=2):
    """引两：圆内横带"""
    ring(f, cx, cy, r, r * 0.12, color)
    for i in range(n):
        y = cy + (i - (n - 1) / 2) * r * 0.5
        rect(f, cx - r * 0.86, y - r * 0.14, cx + r * 0.86, y + r * 0.14, color, True)


def mon_kikyo(f, cx, cy, r, color, field):
    """桔梗：五瓣花"""
    for i in range(5):
        a = math.radians(-90 + i * 72)
        ellipse(f, cx + r * 0.5 * math.cos(a), cy + r * 0.5 * math.sin(a), r * 0.42, r * 0.42, color)
    ellipse(f, cx, cy, r * 0.18, r * 0.18, field, relief=False)


def mon_wachigai(f, cx, cy, r, color):
    """轮违：两环相交"""
    ring(f, cx - r * 0.32, cy, r * 0.55, r * 0.13, color)
    ring(f, cx + r * 0.32, cy, r * 0.55, r * 0.13, color)


def mon_kagome(f, cx, cy, r, color):
    """笼目(用作六角编纹，不画成六芒星)：六边形环"""
    pts = [(cx + r * math.cos(math.radians(30 + i * 60)), cy + r * math.sin(math.radians(30 + i * 60))) for i in range(7)]
    line(f, pts, r * 0.16, color)
    ellipse(f, cx, cy, r * 0.28, r * 0.28, color)


MONS = {"tomoe": mon_tomoe, "hishi": mon_hishi, "kuyo": mon_kuyo, "hikiryo": mon_hikiryo,
        "wachigai": mon_wachigai, "kagome": mon_kagome}


# ───────── 五、游牧塔木加(部落烙印) ─────────

TAMGA = {
    # 每个印记是几笔(折线)，坐标在 [-1, 1] 方格里
    "fork": [[(0, 1), (0, -0.2)], [(-0.6, -1), (0, -0.2), (0.6, -1)]],
    "trident": [[(0, 1), (0, -1)], [(-0.7, -0.9), (-0.7, -0.2), (0.7, -0.2), (0.7, -0.9)]],
    "comb": [[(-0.8, -0.4), (0.8, -0.4)], [(-0.8, -0.4), (-0.8, 0.8)], [(0, -0.4), (0, 0.8)], [(0.8, -0.4), (0.8, 0.8)], [(0, -0.4), (0, -1)]],
    "arrow": [[(0, 1), (0, -1)], [(-0.55, -0.45), (0, -1), (0.55, -0.45)], [(-0.5, 0.6), (0.5, 0.6)]],
    "hook": [[(0, -1), (0, 0.5), (-0.5, 1), (-0.9, 0.6)], [(0, -0.2), (0.7, -0.6)]],
    "ladder": [[(-0.5, -1), (-0.5, 1)], [(0.5, -1), (0.5, 1)], [(-0.5, -0.3), (0.5, -0.3)], [(-0.5, 0.4), (0.5, 0.4)]],
    "sun_tail": [[(0, 0.1), (0, 1)], [(-0.6, 0.8), (0.6, 0.8)]],
    "chevrons": [[(-0.8, -0.2), (0, -0.9), (0.8, -0.2)], [(-0.8, 0.6), (0, -0.1), (0.8, 0.6)]],
}


def tamga(f, cx, cy, s, color, kind):
    for stroke in TAMGA[kind]:
        line(f, [(cx + x * s, cy + y * s) for x, y in stroke], s * 0.2, color)
    if kind == "sun_tail":
        ring(f, cx, cy - s * 0.45, s * 0.45, s * 0.2, color)


# ───────── 六、伊斯兰纹样 ─────────

def crescent(f, cx, cy, r, color, field, tilt=0.0):
    ellipse(f, cx, cy, r, r, color)
    ox, oy = r * 0.38 * math.cos(tilt), r * 0.38 * math.sin(tilt)
    ellipse(f, cx + ox, cy + oy, r * 0.82, r * 0.82, field, relief=False)


def khatam(f, cx, cy, r, color):
    poly(f, star_pts(cx, cy, r * 1.25, 0.62, n=8), color)


def zulfiqar(f, cx, cy, s, color):
    """双尖剑"""
    poly(f, [(cx - s * 0.07, cy + s * 0.3), (cx + s * 0.07, cy + s * 0.3), (cx + s * 0.07, cy - s * 0.3), (cx + s * 0.12, cy - s * 0.55),
             (cx + s * 0.02, cy - s * 0.4), (cx, cy - s * 0.48), (cx - s * 0.02, cy - s * 0.4), (cx - s * 0.12, cy - s * 0.55),
             (cx - s * 0.07, cy - s * 0.3)], color)
    rect(f, cx - s * 0.24, cy + s * 0.27, cx + s * 0.24, cy + s * 0.34, color, True)
    rect(f, cx - s * 0.04, cy + s * 0.34, cx + s * 0.04, cy + s * 0.52, color, True)


def zigzag_border(f, color, w=2.2):
    """几何锯齿边(上下各一道)"""
    for y0, sgn in ((0, 1), (AH, -1)):
        pts = [(0, y0)]
        n = 20
        for i in range(n + 1):
            pts.append((AW * i / n, y0 + sgn * (w if i % 2 else w * 0.3)))
        pts.append((AW, y0))
        poly(f, pts, color)


# ───────── 七、近代徽记 ─────────

def star_arc(f, cx, cy, r, color, n=5, size=2.2):
    for i in range(n):
        a = math.radians(200 + i * 140 / (n - 1))
        star(f, cx + r * math.cos(a), cy + r * math.sin(a), size, color)


def star_circle(f, cx, cy, r, color, n=8, size=1.8):
    for i in range(n):
        a = math.radians(-90 + i * 360 / n)
        star(f, cx + r * math.cos(a), cy + r * math.sin(a), size, color)


def rising_sun(f, cx, cy, r, color, rays=12):
    """半轮旭日(不排日之丸式整圆红日)"""
    box = [(cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R]
    f.d.pieslice(box, 180, 360, fill=_c(color))
    _mark(f, lambda d, c: d.pieslice(box, 180, 360, fill=c))
    for i in range(rays):
        a = math.radians(180 + (i + 0.5) * 180 / rays)
        line(f, [(cx + r * 1.15 * math.cos(a), cy + r * 1.15 * math.sin(a)), (cx + r * 1.7 * math.cos(a), cy + r * 1.7 * math.sin(a))], 0.7, color)


def cog(f, cx, cy, r, color, field, teeth=10):
    for i in range(teeth):
        a = math.radians(i * 360 / teeth)
        w = math.radians(360 / teeth / 4)
        poly(f, [(cx + r * 0.8 * math.cos(a - w), cy + r * 0.8 * math.sin(a - w)), (cx + r * math.cos(a - w * 0.7), cy + r * math.sin(a - w * 0.7)),
                 (cx + r * math.cos(a + w * 0.7), cy + r * math.sin(a + w * 0.7)), (cx + r * 0.8 * math.cos(a + w), cy + r * 0.8 * math.sin(a + w))], color)
    ellipse(f, cx, cy, r * 0.82, r * 0.82, color)
    ellipse(f, cx, cy, r * 0.38, r * 0.38, field, relief=False)


def book(f, cx, cy, s, color, edge):
    poly(f, [(cx - s * 0.5, cy - s * 0.3), (cx, cy - s * 0.2), (cx + s * 0.5, cy - s * 0.3), (cx + s * 0.5, cy + s * 0.3), (cx, cy + s * 0.4), (cx - s * 0.5, cy + s * 0.3)], color)
    line(f, [(cx, cy - s * 0.2), (cx, cy + s * 0.4)], s * 0.04, edge)


def anchor(f, cx, cy, s, color):
    ring(f, cx, cy - s * 0.42, s * 0.1, s * 0.05, color)
    line(f, [(cx, cy - s * 0.32), (cx, cy + s * 0.42)], s * 0.08, color)
    line(f, [(cx - s * 0.22, cy - s * 0.18), (cx + s * 0.22, cy - s * 0.18)], s * 0.07, color)
    arc = [(cx + s * 0.38 * math.cos(math.radians(a)), cy + s * 0.12 + s * 0.3 * math.sin(math.radians(a))) for a in range(10, 171, 16)]
    line(f, arc, s * 0.08, color)


def wreath(f, cx, cy, r, color):
    """月桂环"""
    for side in (-1, 1):
        stem = [(cx + side * r * math.cos(math.radians(a)), cy + r * math.sin(math.radians(a))) for a in range(-55, 101, 13)]
        line(f, stem, 0.7, color)
        for a in range(-48, 101, 25):
            x, y = cx + side * r * math.cos(math.radians(a)), cy + r * math.sin(math.radians(a))
            tang = math.atan2(math.cos(math.radians(a)), -side * math.sin(math.radians(a)))
            for off in (-1, 1):
                rot = tang + off * 0.55
                pts = []
                for t in range(12):
                    tt = t / 12 * 2 * math.pi
                    px, py = 2.3 * math.cos(tt) + 2.0, 1.05 * math.sin(tt)
                    pts.append((x + px * math.cos(rot) - py * math.sin(rot), y + px * math.sin(rot) + py * math.cos(rot)))
                poly(f, pts, color)


def sanchen(f, cx, cy, s, sun, moon, star, ground):
    """三辰：日(左)、月(右)、北斗七星(上方横跨)——周礼"日月为常"，天子之旗"""
    # 日在左上、月在右上，北斗七星横在下方
    sun_disc(f, cx - s * 0.3, cy - s * 0.17, s * 0.14, sun, star)
    crescent(f, cx + s * 0.3, cy - s * 0.17, s * 0.14, moon, ground, tilt=0.4)
    dipper(f, cx, cy + s * 0.2, s * 0.5, star)
