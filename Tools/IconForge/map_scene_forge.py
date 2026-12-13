"""图外场景(把地图摆在案上，见 Scripts/UI/Components/Map/MapDeskScene.cs)：四个时代各一套。

每套出(GameResources/ui/mapscene/<时代>/)：
  · desk.png   桌面(或地面)贴图，512×232，四面接得上；
  · frame.png  裱边九宫格：四角 64×40，中间一格 24×24，正中(放地图处)透明；
  · prop_<名>.png  陈设，1 像素 = 场景的 1 像素。

时代：tribal 部落(绷在木架上的兽皮) / classic 古典(木案卷轴) / industrial 近代(绿呢台面的海图) / modern 现代(作战室的玻璃板)。
陈设的摆法在 MapDeskScene.cs 里，这里加减、改名要跟着改那边。

用法: python Tools/IconForge/map_scene_forge.py
"""
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import imperial_forge as f    # noqa: E402

OUT = os.path.join(os.path.dirname(os.path.dirname(HERE)), "GameResources", "ui", "mapscene")
shade, over, poly, ellipse, rrect, sub, rotate, lines, union = (
    f.shade, f.over, f.poly, f.ellipse, f.rrect, f.sub, f.rotate, f.lines, f.union)
BRASS, GOLD, STEEL, IRON, WOOD, RED, LACQ, BONE = (
    f.BRASS, f.GOLD, f.STEEL, f.IRON, f.WOOD, f.RED, f.LACQ, f.BONE)
CLAY = ((196, 128, 86), (136, 76, 46), (48, 22, 12))
STONE = ((170, 168, 160), (108, 106, 100), (38, 36, 34))
LEAF = ((96, 150, 104), (36, 88, 56), (8, 30, 18))
SEA = ((120, 158, 176), (58, 94, 116), (14, 28, 40))
FLAME = ((255, 226, 130), (240, 140, 44), (150, 40, 16))
CORE = ((255, 250, 214), (255, 226, 130), (246, 170, 60))
CREAM = ((246, 240, 220), (214, 204, 176), (96, 86, 64))
MANILA = ((222, 190, 130), (176, 140, 84), (70, 50, 26))

DW, DH = 512, 232          # 桌面贴图
CX, CY, T = 64, 40, 24     # 九宫格的角与边


# ═════════════ 桌面 ═════════════
def smooth_noise(w, h, cells_x, cells_y, rng):
    """四面接得上的平滑噪声(0~1)。"""
    g = rng.random((cells_y, cells_x))
    y, x = np.mgrid[0:h, 0:w]
    fx, fy = x / w * cells_x, y / h * cells_y
    ix, iy = fx.astype(int), fy.astype(int)
    tx, ty = fx - ix, fy - iy
    tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)
    a, b = g[iy % cells_y, ix % cells_x], g[iy % cells_y, (ix + 1) % cells_x]
    c, d = g[(iy + 1) % cells_y, ix % cells_x], g[(iy + 1) % cells_y, (ix + 1) % cells_x]
    return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty


def steps(v, n):
    return np.round(np.clip(v, 0, 1) * n) / n


def mix(lo, hi, t):
    return np.array(lo, float) + (np.array(hi, float) - np.array(lo, float)) * t[..., None]


def desk_wood(lo=(56, 35, 23), hi=(86, 55, 36), plank=58):
    rng = np.random.default_rng(7)
    y, x = np.mgrid[0:DH, 0:DW]
    row = y // plank
    grain = np.sin(y * 1.1 + 2.6 * np.sin(x / DW * 2 * math.pi * 2 + row * 2.1))
    n = smooth_noise(DW, DH, 24, 116, rng)
    tone = np.array([0.02, 0.1, -0.08, 0.04])[row % 4]
    a = mix(lo, hi, steps(0.42 + 0.2 * grain + 0.7 * (n - 0.5) + tone, 6))
    edge = y % plank
    a[edge == 0] *= 0.45
    a[edge == 1] *= 1.16
    joint = (x + np.array([40, 300, 170, 430])[row % 4]) % DW
    a[joint == 0] *= 0.5
    for dx in (6, DW - 6):
        a[(joint == dx) & (np.abs(edge - plank // 2) == 18)] *= 0.4
    return a


def desk_earth():
    rng = np.random.default_rng(11)
    n = 0.6 * smooth_noise(DW, DH, 22, 10, rng) + 0.4 * smooth_noise(DW, DH, 90, 42, rng)
    a = mix((52, 42, 31), (84, 68, 48), steps(n * 1.2 - 0.1, 7))
    img = Image.fromarray(a.astype(np.uint8))
    d = ImageDraw.Draw(img)
    for _ in range(70):                                        # 碎石
        x, y, r = (int(v) for v in (rng.integers(6, DW - 8), rng.integers(6, DH - 8), rng.integers(1, 4)))
        c = int(rng.integers(86, 118))
        d.ellipse([x - r, y - r + 1, x + r + 1, y + r + 1], fill=(28, 23, 18))
        d.ellipse([x - r, y - r, x + r, y + r - 1], fill=(c, c - 6, c - 16))
        d.point((x - r // 2, y - r // 2), fill=(c + 30, c + 24, c + 12))
    for _ in range(90):                                        # 草茎
        x, y = int(rng.integers(8, DW - 10)), int(rng.integers(6, DH - 8))
        dx, dy = int(rng.integers(-5, 6)), int(rng.integers(-2, 3))
        d.line([x, y, x + dx, y + dy], fill=[(118, 100, 62), (96, 82, 50), (72, 74, 44)][int(rng.integers(3))])
    return np.asarray(img, float)


def desk_baize():
    rng = np.random.default_rng(13)
    n = 0.75 * smooth_noise(DW, DH, 12, 6, rng) + 0.25 * rng.random((DH, DW))
    a = mix((20, 42, 33), (34, 62, 47), steps(n, 6))
    y, x = np.mgrid[0:DH, 0:DW]
    a[(x + y) % 4 == 0] *= 0.93
    return a


def desk_steel():
    rng = np.random.default_rng(17)
    n = 0.5 * smooth_noise(DW, DH, 8, 116, rng) + 0.5 * smooth_noise(DW, DH, 7, 4, rng)
    a = mix((38, 42, 44), (54, 59, 60), steps(n, 6))
    y, x = np.mgrid[0:DH, 0:DW]
    shifted = (x + (y // 116) * 128) % 256
    for k, m in ((0, 0.5), (1, 1.25)):                          # 拼板缝
        a[y % 116 == k] *= m
        a[shifted == k] *= m
    for cx, cy in ((7, 7), (249, 7), (7, 109), (249, 109)):     # 铆钉
        r = np.hypot(shifted - cx, y % 116 - cy)
        a[r < 2.6] = (24, 26, 28)
        a[r < 1.8] = (96, 102, 104)
    return a


# ═════════════ 裱边 ═════════════
class Frame:
    """坐标从地图边往外数：fill(o, 色) 填到离地图 o 像素，ring(o, 色) 只画那一圈。"""

    def __init__(self):
        self.img = Image.new("RGBA", (CX * 2 + T, CY * 2 + T), (0, 0, 0, 0))
        self.d = ImageDraw.Draw(self.img)

    def box(self, ox, oy=None):
        oy = ox if oy is None else oy
        return [CX - ox, CY - oy, CX + T - 1 + ox, CY + T - 1 + oy]

    def fill(self, ox, color, oy=None):
        self.d.rectangle(self.box(ox, oy), fill=color + (255,))

    def ring(self, ox, color, oy=None):
        self.d.rectangle(self.box(ox, oy), outline=color + (255,))

    def done(self):
        self.d.rectangle(self.box(0), fill=(0, 0, 0, 0))
        return self.img


def cylinder(d, box, ramp, vertical=True):
    """一根圆杆：顺着截面由亮到暗。"""
    x0, y0, x1, y1 = box
    d.rectangle([x0 - 1, y0 - 1, x1 + 1, y1 + 1], fill=(0, 0, 0, 255))
    n = (x1 - x0 if vertical else y1 - y0) + 1
    for k in range(n):
        c = ramp[min(len(ramp) - 1, k * len(ramp) // n)] + (255,)
        d.line([x0 + k, y0, x0 + k, y1] if vertical else [x0, y0 + k, x1, y0 + k], fill=c)


ROD = [(62, 36, 24), (96, 58, 36), (128, 82, 50), (148, 98, 60), (128, 82, 50), (104, 64, 40), (84, 50, 32),
       (66, 38, 26), (50, 28, 20), (42, 24, 18), (32, 18, 14), (24, 14, 10)]
KNOB = [(170, 134, 70), (222, 190, 118), (222, 190, 118), (186, 148, 80), (150, 116, 60), (104, 78, 38)]
POLE = [(90, 66, 42), (128, 98, 64), (146, 114, 76), (122, 92, 58), (96, 70, 44), (72, 50, 32), (52, 36, 24), (36, 25, 17)]


def frame_classic():
    """卷轴：朱丝栏、绢边、回纹锦，两头木轴铜轴头。"""
    fr = Frame()
    d = fr.d
    fr.fill(34, (0, 0, 0), 20)
    fr.fill(33, (62, 66, 48), 19)
    x0, y0, x1, y1 = fr.box(31, 17)
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            u, v = (x - CX) % 12, (y - CY) % 12
            if (u + v) % 12 == 0 or (u - v) % 12 == 0:
                fr.img.putpixel((x, y), (80, 82, 58, 255))
            elif (u == 6 and v in (5, 6, 7)) or (v == 6 and u in (5, 7)):
                fr.img.putpixel((x, y), (128, 106, 58, 255))
    b = fr.box(33, 19)
    d.rectangle([b[0], b[1], b[2], b[1] + 1], fill=(150, 122, 66, 255))
    d.rectangle([b[0], b[3] - 1, b[2], b[3]], fill=(104, 82, 44, 255))
    fr.fill(9, (24, 20, 14))
    fr.fill(8, (196, 178, 138))
    fr.ring(8, (218, 202, 164))
    fr.fill(3, (146, 30, 26))
    fr.fill(1, (16, 14, 16))
    b = fr.box(34, 20)
    for cx in (b[0] - 5, b[2] + 5):
        cylinder(d, [cx - 7, b[1] - 2, cx + 7, b[3] + 2], ROD)
        for y, s in ((b[1] - 4, -1), (b[3] + 4, 1)):
            t = sorted((y, y + s * 10))
            cylinder(d, [cx - 5, t[0], cx + 5, t[1]], KNOB)
            d.line([cx - 5, (t[0] + t[1]) // 2, cx + 5, (t[0] + t[1]) // 2], fill=(84, 60, 28, 255))
    return fr.done()


def frame_tribal():
    """兽皮用皮绳绷在四根木杆上，四角缠绳。"""
    fr = Frame()
    d = fr.d
    hide = [(134, 100, 66), (146, 110, 74), (122, 90, 58)]
    x0, y0, x1, y1 = fr.box(13)
    wob = [0, 1, 1, 2, 2, 1, 1, 0, 0, -1, -1, 0]               # 皮边不齐，12 一循环(边格 24 接得上)

    def inside(x, y):
        return (x0 - wob[(y - CY) % 12] <= x <= x1 + wob[(y - CY) % 12]
                and y0 - wob[(x - CX) % 12] <= y <= y1 + wob[(x - CX) % 12])

    for y in range(y0 - 4, y1 + 5):
        for x in range(x0 - 4, x1 + 5):
            if not inside(x, y):
                continue
            near = not (inside(x - 1, y) and inside(x + 1, y) and inside(x, y - 1) and inside(x, y + 1))
            u, v = (x - CX) % 24, (y - CY) % 24
            tone = hide[(u * 5 + v * 3) % 3] if (u * 7 + v * 13) % 5 == 0 else hide[0]
            fr.img.putpixel((x, y), ((34, 22, 14) if near else tone) + (255,))
    fr.fill(3, (92, 64, 40))
    fr.fill(1, (20, 15, 12))
    px, py = 27, 25
    rope, dark = (196, 166, 118, 255), (30, 20, 14, 255)
    for k in range(-4, 6):                                     # 皮绳：皮边的孔系到木杆
        x, y = CX + k * 12 + 6, CY + k * 12 + 6
        if x0 + 4 < x < x1 - 4:
            for a, b in ((y0 + 4, CY - py), (y1 - 4, CY + T - 1 + py)):
                d.line([x - 1, a, x + 3, b], fill=dark, width=3)
                d.line([x - 1, a, x + 3, b], fill=rope)
                d.rectangle([x - 2, a - 1, x, a + 1], fill=dark)
        if y0 + 4 < y < y1 - 4:
            for a, b in ((x0 + 4, CX - px), (x1 - 4, CX + T - 1 + px)):
                d.line([a, y - 1, b, y + 3], fill=dark, width=3)
                d.line([a, y - 1, b, y + 3], fill=rope)
                d.rectangle([a - 1, y - 2, a + 1, y], fill=dark)
    X0, Y0, X1, Y1 = CX - px, CY - py, CX + T - 1 + px, CY + T - 1 + py
    for y in (Y0, Y1):
        cylinder(d, [X0 - 18, y - 4, X1 + 18, y + 4], POLE, vertical=False)
    for x in (X0, X1):
        cylinder(d, [x - 4, Y0 - 13, x + 4, Y1 + 13], POLE)
    for x in (X0, X1):
        for y in (Y0, Y1):
            d.rectangle([x - 7, y - 7, x + 7, y + 7], fill=(24, 16, 11, 255))
            for k in range(-6, 7):
                c = (206, 178, 128) if k % 3 else (112, 84, 52)
                for j in range(-6, 7):
                    if (k + j) % 4 != 0:
                        fr.img.putpixel((x + j, y + k), c + (255,))
    return fr.done()


def frame_industrial():
    """近代海图：经纬度黑白分划、米色图边，四角包铜。"""
    fr = Frame()
    d = fr.d
    ink, paper = (58, 48, 34), (214, 202, 168)
    fr.fill(25, (0, 0, 0))
    fr.fill(24, (196, 182, 144))
    fr.ring(24, (222, 210, 174))
    fr.fill(13, ink)
    fr.fill(12, paper)
    x0, y0, x1, y1 = fr.box(10)
    for k in range(-12, 24):                                   # 分划尺
        tone = (40, 34, 28, 255) if k % 2 == 0 else (226, 216, 186, 255)
        a, b = CX + k * 6, CY + k * 6
        if a <= x1 and a + 5 >= x0:
            for y in (y0, y1 - 3):
                d.rectangle([max(a, x0), y, min(a + 5, x1), y + 3], fill=tone)
        if b <= y1 and b + 5 >= y0:
            for x in (x0, x1 - 3):
                d.rectangle([x, max(b, y0), x + 3, min(b + 5, y1)], fill=tone)
    for x in (x0, x1 - 3):
        for y in (y0, y1 - 3):
            d.rectangle([x, y, x + 3, y + 3], fill=(122, 34, 28, 255))
    fr.ring(10, ink)
    fr.ring(6, ink)
    fr.fill(5, paper)
    fr.fill(2, ink)
    fr.fill(1, (16, 14, 14))
    for k in range(-1, 2):                                     # 图边的短刻度
        for y in (CY - 19, CY + T + 17):
            d.line([CX + k * 24 + 12, y, CX + k * 24 + 12, y + 2], fill=(120, 106, 78, 255))
        for x in (CX - 19, CX + T + 17):
            d.line([x, CY + k * 24 + 12, x + 2, CY + k * 24 + 12], fill=(120, 106, 78, 255))
    b = fr.box(28)
    for sx, cx in ((1, b[0]), (-1, b[2])):                      # 包铜角
        for sy, cy in ((1, b[1]), (-1, b[3])):
            d.polygon([(cx, cy), (cx + sx * 30, cy), (cx, cy + sy * 30)], fill=(0, 0, 0, 255))
            d.polygon([(cx + sx, cy + sy), (cx + sx * 27, cy + sy), (cx + sx, cy + sy * 27)], fill=(156, 122, 64, 255))
            d.line([cx + sx, cy + sy, cx + sx * 27, cy + sy], fill=(214, 182, 112, 255))
            d.line([cx + sx, cy + sy, cx + sx, cy + sy * 27], fill=(196, 162, 94, 255))
            d.line([cx + sx * 24, cy + sy * 3, cx + sx * 3, cy + sy * 24], fill=(104, 78, 38, 255))
            d.ellipse([cx + sx * 8 - 2, cy + sy * 8 - 2, cx + sx * 8 + 2, cy + sy * 8 + 2], fill=(70, 50, 24, 255))
            d.point((cx + sx * 8 - 1, cy + sy * 8 - 1), fill=(236, 212, 150, 255))
    return fr.done()


def frame_modern():
    """作战室：玻璃板压着图，铝框、四角螺钉，图边一圈坐标格。"""
    fr = Frame()
    d = fr.d
    fr.fill(26, (0, 0, 0))
    fr.fill(25, (122, 130, 132))
    fr.ring(25, (176, 184, 184))
    fr.ring(24, (146, 154, 156))
    fr.fill(20, (72, 78, 80))
    fr.fill(18, (18, 20, 22))
    fr.fill(17, (196, 200, 190))
    fr.ring(17, (150, 156, 148))
    x0, y0, x1, y1 = fr.box(14)
    grid, mark = (120, 128, 122, 255), (96, 40, 34, 255)
    for k in range(-2, 5):                                     # 坐标格与格里的小记号
        x, y = CX + k * 24, CY + k * 24
        if x0 <= x <= x1:
            d.line([x, y0, x, y1], fill=grid)
        if y0 <= y <= y1:
            d.line([x0, y, x1, y], fill=grid)
        spots = [(x + 11, c) for c in (y0 + 4, y1 - 7) if x0 + 2 <= x + 11 <= x1 - 4]
        spots += [(a, y + 10) for a in (x0 + 4, x1 - 6) if y0 + 2 <= y + 10 <= y1 - 5]
        for a, c in spots:
            d.line([a, c, a, c + 3], fill=mark)
            d.point((a + 2, c), fill=mark)
            d.line([a + 2, c + 2, a + 2, c + 3], fill=mark)
    fr.ring(14, (88, 96, 92))
    fr.fill(2, (88, 96, 92))
    fr.fill(1, (14, 16, 18))
    b = fr.box(25)
    for cx in (b[0] + 4, b[2] - 4):
        for cy in (b[1] + 4, b[3] - 4):
            d.rectangle([cx - 6, cy - 6, cx + 6, cy + 6], fill=(0, 0, 0, 255))
            d.rectangle([cx - 5, cy - 5, cx + 5, cy + 5], fill=(150, 158, 160, 255))
            d.ellipse([cx - 3, cy - 3, cx + 3, cy + 3], fill=(56, 62, 64, 255))
            d.line([cx - 2, cy + 2, cx + 2, cy - 2], fill=(206, 212, 212, 255))
    return fr.done()


# ═════════════ 陈设(画在 256 画布上，再缩成像素) ═════════════
def obj_candle(img):
    over(img, shade(ellipse([64, 196, 192, 240]), BRASS, bevel=10, gloss=1.0))
    over(img, shade(ellipse([82, 202, 174, 228]), WOOD, bevel=5))
    over(img, shade(rrect([104, 96, 152, 218], 8), RED, bevel=16, gloss=0.8))
    over(img, shade(union(rrect([102, 90, 154, 108], 8), rrect([140, 96, 152, 140], 6)),
                    ((236, 130, 92), (190, 64, 46), (96, 20, 18)), bevel=5))
    over(img, shade(lines([[(128, 92), (128, 78)]], 6), LACQ, flat=True))
    over(img, shade(poly([(128, 14), (148, 52), (144, 76), (128, 86), (112, 76), (108, 52)]), FLAME, bevel=12, gloss=1.0))
    over(img, shade(poly([(128, 40), (138, 60), (134, 78), (122, 78), (118, 60)]), CORE, bevel=6, gloss=1.0))


def obj_campfire(img):
    for a in (-22, 22):
        over(img, shade(rotate(rrect([42, 194, 214, 218], 10), a, 128, 206), WOOD, bevel=9, grain=0.5))
    for x, y, r in ((46, 214, 20), (84, 228, 20), (128, 232, 22), (172, 228, 20), (210, 214, 20)):
        over(img, shade(ellipse([x - r, y - r * 0.7, x + r, y + r * 0.7]), STONE, bevel=9, grain=0.4))
    over(img, shade(poly([(128, 24), (154, 78), (176, 62), (190, 128), (176, 184), (128, 206), (80, 184), (66, 132),
                          (88, 92), (100, 110)]), FLAME, bevel=26, gloss=1.0))
    over(img, shade(poly([(130, 92), (150, 130), (158, 164), (128, 196), (98, 166), (108, 130)]), CORE, bevel=14, gloss=1.0))


def obj_stone_axe(img):
    turn = lambda m: rotate(m, 32, 128, 128)
    over(img, shade(turn(rrect([116, 34, 142, 240], 11)), WOOD, bevel=10, grain=0.5))
    over(img, shade(turn(poly([(62, 46), (98, 34), (160, 40), (188, 62), (160, 88), (98, 92), (60, 84), (46, 64)])),
                    STONE, bevel=20, gloss=0.8, grain=0.4))
    over(img, shade(turn(lines([[(112, 40), (148, 92)], [(148, 40), (112, 92)], [(112, 64), (148, 64)], [(112, 98), (148, 98)]], 9)),
                    MANILA, bevel=3))


def obj_clay_pot(img):
    over(img, shade(ellipse([48, 70, 208, 234]), CLAY, bevel=44, gloss=0.7, grain=0.3))
    over(img, shade(rrect([82, 46, 174, 88], 10), CLAY, bevel=12, grain=0.2))
    over(img, shade(rrect([74, 34, 182, 56], 10), CLAY, bevel=7, gloss=0.9))
    zig = [(56 + i * 16, 128 + (14 if i % 2 else 0)) for i in range(10)]
    over(img, shade(lines([zig], 8), RED, bevel=2, flat=True))
    over(img, shade(lines([[(60, 164), (196, 164)]], 6), LACQ, bevel=2, flat=True))


def obj_antlers(img):
    for s in (-1, 1):
        p = lambda x, y: (128 + s * x, y)
        over(img, shade(union(lines([[p(14, 150), p(46, 112), p(70, 62), p(66, 22)]], 15),
                              lines([[p(46, 112), p(92, 92)], [p(64, 74), p(104, 48)], [p(30, 132), p(64, 136)]], 11)),
                        BONE, bevel=6, grain=0.2))
    over(img, shade(poly([(88, 146), (128, 132), (168, 146), (160, 186), (144, 232), (112, 232), (96, 186)]),
                    BONE, bevel=18, gloss=0.8, grain=0.25))
    for x in (108, 148):
        over(img, shade(ellipse([x - 12, 160, x + 12, 186]), LACQ, bevel=4))


def obj_hand_drum(img):
    over(img, shade(poly([(50, 92), (206, 92), (182, 216), (74, 216)]), CLAY, bevel=26, grain=0.3))
    over(img, shade(lines([[(54, 96), (92, 212), (116, 100), (140, 212), (166, 100), (180, 208), (204, 96)]], 6), MANILA, bevel=2))
    over(img, shade(ellipse([42, 54, 214, 130]), ((232, 206, 160), (196, 164, 116), (92, 64, 38)), bevel=10, gloss=0.6))
    over(img, shade(ellipse([104, 76, 152, 106]), RED, bevel=3, flat=True))


def obj_spears(img):
    for a in (-24, 18):
        turn = lambda m: rotate(m, a, 128, 150)
        over(img, shade(turn(rrect([120, 56, 136, 248], 6)), WOOD, bevel=7, grain=0.5))
        over(img, shade(turn(poly([(128, 4), (150, 46), (138, 74), (118, 74), (106, 46)])), STONE, bevel=12, gloss=0.9, grain=0.2))
        over(img, shade(turn(rrect([116, 70, 140, 88], 3)), MANILA, bevel=3))


def obj_shells(img):
    over(img, shade(lines([[(36, 60), (62, 30), (128, 18), (194, 30), (220, 60)]], 6), WOOD, bevel=2))
    n = 11
    for i in range(n):
        t = math.pi * (0.06 + 0.88 * i / (n - 1))
        x, y = 128 - 92 * math.cos(t), 54 + 138 * math.sin(t)
        big = 17 if i % 2 == 0 else 11
        over(img, shade(ellipse([x - big, y - big, x + big, y + big]), BONE if i % 2 == 0 else RED, bevel=8, gloss=0.9))
    over(img, shade(poly([(116, 200), (140, 200), (134, 246), (128, 252), (122, 246)]), BONE, bevel=8, gloss=0.9))


def obj_oil_lamp(img):
    over(img, shade(ellipse([62, 206, 194, 244]), BRASS, bevel=10, gloss=1.0))
    over(img, shade(rrect([114, 176, 142, 224], 6), BRASS, bevel=8, gloss=1.0))
    over(img, shade(ellipse([76, 140, 180, 196]), BRASS, bevel=20, gloss=1.0))
    glass = poly([(102, 138), (154, 138), (166, 108), (154, 74), (146, 22), (110, 22), (102, 74), (90, 108)])
    over(img, shade(glass, ((250, 232, 180), (206, 160, 92), (116, 74, 36)), bevel=14, gloss=1.0))
    over(img, shade(poly([(128, 62), (142, 98), (138, 124), (118, 124), (114, 98)]), CORE, bevel=8, gloss=1.0))
    over(img, shade(rrect([92, 130, 164, 146], 4), BRASS, bevel=5, gloss=1.0))


def obj_pocket_watch(img):
    over(img, shade(sub(ellipse([104, 8, 152, 56]), ellipse([116, 20, 140, 44])), GOLD, bevel=5, gloss=1.0))
    over(img, shade(rrect([116, 48, 140, 72], 4), GOLD, bevel=5, gloss=1.0))
    over(img, shade(ellipse([40, 62, 216, 238]), GOLD, bevel=12, gloss=1.0))
    over(img, shade(ellipse([60, 82, 196, 218]), CREAM, bevel=5, gloss=0.4))
    ticks = [[(128 + 54 * math.sin(a), 150 - 54 * math.cos(a)), (128 + 64 * math.sin(a), 150 - 64 * math.cos(a))]
             for a in (i * math.pi / 6 for i in range(12))]
    over(img, shade(lines(ticks, 7), LACQ, flat=True))
    over(img, shade(lines([[(128, 150), (128, 104)], [(128, 150), (160, 166)]], 9), LACQ, flat=True))
    over(img, shade(ellipse([120, 142, 136, 158]), RED, bevel=3))


def obj_telegraph(img):
    over(img, shade(rrect([22, 178, 234, 226], 8), WOOD, bevel=12, gloss=0.8, grain=0.4))
    over(img, shade(rrect([44, 158, 212, 182], 5), BRASS, bevel=6, gloss=1.0))
    for x in (92, 148):
        over(img, shade(rrect([x, 108, x + 16, 166], 4), BRASS, bevel=5, gloss=1.0))
    over(img, shade(rotate(rrect([40, 116, 226, 132], 6), 4, 128, 124), STEEL, bevel=6, gloss=1.0))
    over(img, shade(rrect([186, 90, 238, 112], 9), LACQ, bevel=8, gloss=1.0))
    over(img, shade(rrect([204, 108, 220, 130], 3), BRASS, bevel=4, gloss=1.0))
    for y in (124, 138, 152):
        over(img, shade(rrect([44, y, 78, y + 10], 4), RED, bevel=4))


def obj_globe(img):
    over(img, shade(ellipse([62, 216, 194, 248]), WOOD, bevel=10, gloss=0.8))
    over(img, shade(rrect([118, 190, 138, 230], 4), BRASS, bevel=6, gloss=1.0))
    ring = sub(ellipse([26, 12, 218, 204]), ellipse([40, 26, 204, 190]))
    over(img, shade(sub(ring, poly([(0, 0), (112, 0), (70, 108), (112, 256), (0, 256)])), BRASS, bevel=5, gloss=1.0))
    ball = ellipse([44, 30, 200, 186])
    over(img, shade(ball, SEA, bevel=52, gloss=1.0))
    land = union(poly([(78, 56), (112, 42), (138, 54), (128, 82), (104, 92), (94, 124), (76, 112), (66, 84)]),
                 poly([(142, 82), (176, 74), (190, 104), (174, 142), (150, 152), (138, 118)]),
                 poly([(94, 146), (122, 140), (126, 166), (106, 174)]))
    both = Image.fromarray(np.minimum(np.asarray(land), np.asarray(ball)))
    over(img, shade(both, MANILA, bevel=6, gloss=0.6))


def obj_letter(img):
    turn = lambda m: rotate(m, -6, 128, 134)
    over(img, shade(turn(rrect([26, 66, 230, 204], 4)), CREAM, bevel=5, gloss=0.4, grain=0.1))
    over(img, shade(turn(lines([[(30, 70), (128, 146), (226, 70)]], 5)), MANILA, flat=True))
    over(img, shade(ellipse([102, 112, 158, 168]), RED, bevel=12, gloss=0.9))
    over(img, shade(ellipse([116, 126, 144, 154]), ((214, 72, 60), (150, 24, 20), (70, 6, 6)), bevel=4))


def obj_inkwell(img):
    over(img, shade(rrect([40, 148, 160, 232], 16), ((110, 130, 150), (40, 52, 70), (8, 12, 20)), bevel=16, gloss=1.0))
    over(img, shade(rrect([72, 124, 128, 154], 5), BRASS, bevel=7, gloss=1.0))
    turn = lambda m: rotate(m, -34, 128, 150)
    over(img, shade(turn(poly([(128, 10), (152, 50), (150, 120), (134, 168), (122, 168), (110, 120), (108, 50)])), CREAM, bevel=10, gloss=0.8))
    over(img, shade(turn(lines([[(128, 20), (128, 190)]], 5)), MANILA, flat=True))


def obj_sextant(img):
    arc = sub(ellipse([10, -60, 246, 226]), ellipse([32, -38, 224, 202]))
    arc = sub(arc, poly([(0, 0), (256, 0), (256, 90), (222, 120), (128, 10), (34, 120), (0, 90)]))
    over(img, shade(arc, BRASS, bevel=6, gloss=1.0))
    over(img, shade(lines([[(128, 26), (46, 170)], [(128, 26), (210, 170)], [(84, 106), (172, 106)]], 13), BRASS, bevel=5, gloss=1.0))
    over(img, shade(lines([[(128, 26), (146, 222)]], 12), STEEL, bevel=4, gloss=1.0))
    over(img, shade(rrect([60, 74, 122, 96], 6), LACQ, bevel=7, gloss=1.0))
    over(img, shade(ellipse([112, 10, 144, 42]), GOLD, bevel=7, gloss=1.0))
    over(img, shade(rrect([130, 208, 164, 238], 6), WOOD, bevel=8))


def obj_desk_lamp(img):
    over(img, shade(ellipse([64, 204, 192, 246]), BRASS, bevel=12, gloss=1.0))
    over(img, shade(rrect([119, 96, 137, 224], 6), BRASS, bevel=7, gloss=1.0))
    over(img, shade(ellipse([88, 92, 168, 124]), CORE, bevel=8, gloss=1.0))
    over(img, shade(poly([(74, 34), (182, 34), (222, 106), (34, 106)]), LEAF, bevel=20, gloss=1.0))
    over(img, shade(rrect([32, 98, 224, 112], 5), BRASS, bevel=4, gloss=1.0))
    over(img, shade(rrect([114, 18, 142, 38], 5), BRASS, bevel=6, gloss=1.0))


def obj_telephone(img):
    over(img, shade(poly([(70, 110), (186, 110), (226, 222), (30, 222)]), LACQ, bevel=22, gloss=1.0))
    over(img, shade(rrect([24, 212, 232, 232], 7), LACQ, bevel=6, gloss=1.0))
    for x in (88, 148):
        over(img, shade(rrect([x, 84, x + 20, 116], 4), LACQ, bevel=5, gloss=1.0))
    cup = union(rrect([44, 56, 212, 84], 14), rrect([24, 58, 78, 108], 16), rrect([178, 58, 232, 108], 16))
    over(img, shade(cup, LACQ, bevel=13, gloss=1.0))
    over(img, shade(ellipse([86, 128, 170, 208]), STEEL, bevel=8, gloss=1.0))
    over(img, shade(ellipse([112, 152, 144, 184]), CREAM, bevel=4))
    for i in range(9):
        a = math.pi * (0.75 + 1.6 * i / 9)
        x, y = 128 + 31 * math.cos(a), 168 + 30 * math.sin(a)
        over(img, shade(ellipse([x - 7, y - 7, x + 7, y + 7]), LACQ, flat=True))


def obj_folder(img):
    over(img, shade(rotate(rrect([52, 34, 214, 226], 6), 7, 128, 128), CREAM, bevel=4, grain=0.1))
    over(img, shade(union(rrect([36, 46, 204, 236], 7), rrect([36, 30, 110, 60], 7)), MANILA, bevel=8, gloss=0.5, grain=0.25))
    turn = lambda m: rotate(m, -10, 120, 130)
    over(img, shade(turn(sub(rrect([62, 108, 178, 152], 4), rrect([71, 117, 169, 143], 2))), RED, flat=True))
    over(img, shade(turn(lines([[(82, 130), (158, 130)]], 8)), RED, flat=True))
    over(img, shade(lines([[(60, 186), (172, 186)], [(60, 204), (140, 204)]], 5), WOOD, flat=True))


def obj_mug(img):
    over(img, shade(sub(ellipse([142, 92, 230, 190]), ellipse([162, 112, 210, 170])), CREAM, bevel=9, gloss=1.0))
    over(img, shade(union(rrect([42, 72, 176, 226], 18), ellipse([42, 50, 176, 98])), CREAM, bevel=28, gloss=0.8))
    over(img, shade(ellipse([42, 48, 176, 100]), CREAM, bevel=6, gloss=1.0))
    over(img, shade(ellipse([56, 58, 162, 92]), ((110, 70, 44), (62, 34, 20), (26, 12, 6)), bevel=8))
    over(img, shade(lines([[(44, 150), (174, 150)], [(44, 166), (174, 166)]], 7), SEA, flat=True))


def obj_field_radio(img):
    over(img, shade(lines([[(206, 84), (232, 6)]], 7), STEEL, bevel=2, gloss=1.0))
    over(img, shade(sub(rrect([88, 48, 168, 88], 14), rrect([102, 62, 154, 100], 8)), LACQ, bevel=6))
    over(img, shade(rrect([24, 76, 232, 224], 12), ((132, 138, 104), (78, 84, 58), (24, 28, 18)), bevel=14, gloss=0.6, grain=0.2))
    over(img, shade(ellipse([42, 104, 130, 192]), LACQ, bevel=6))
    over(img, shade(lines([[(54, y), (118, y)] for y in (124, 136, 148, 160, 172)], 4), STEEL, flat=True))
    over(img, shade(rrect([146, 102, 216, 136], 4), ((255, 226, 150), (214, 160, 72), (120, 74, 24)), bevel=4))
    over(img, shade(lines([[(188, 104), (188, 134)]], 4), RED, flat=True))
    for x in (164, 200):
        over(img, shade(ellipse([x - 15, 156, x + 15, 186]), LACQ, bevel=7, gloss=1.0))
    over(img, shade(lines([[(146, 206), (216, 206)]], 5), BONE, flat=True))


def obj_magnifier(img):
    over(img, shade(rotate(rrect([114, 160, 142, 252], 10), -42, 128, 128), WOOD, bevel=10, gloss=0.8, grain=0.3))
    over(img, shade(ellipse([16, 14, 176, 174]), BRASS, bevel=9, gloss=1.0))
    over(img, shade(ellipse([34, 32, 158, 156]), ((214, 230, 232), (132, 160, 168), (70, 94, 104)), bevel=24, gloss=1.0))
    over(img, shade(lines([[(60, 84), (88, 58)], [(62, 106), (112, 60)]], 6), CREAM, flat=True))


def obj_pencils(img):
    for x, a, c in ((98, 12, RED), (128, -2, MANILA), (158, -14, LEAF)):
        turn = lambda m: rotate(m, a, x, 190)
        over(img, shade(turn(rrect([x - 11, 34, x + 11, 190], 3)), c, bevel=7, gloss=0.8))
        over(img, shade(turn(poly([(x - 11, 38), (x + 11, 38), (x, 8)])), CREAM, bevel=4))
        over(img, shade(turn(poly([(x - 4, 19), (x + 4, 19), (x, 8)])), LACQ, flat=True))
    over(img, shade(rrect([66, 116, 190, 236], 8), STEEL, bevel=18, gloss=0.9))
    over(img, shade(lines([[(68, 134), (188, 134)], [(68, 220), (188, 220)]], 5), IRON, flat=True))


def render(fn, px, colors=26):
    img = f.canvas()
    fn(img)
    keep, f.PIXEL = f.PIXEL, px
    try:
        out = f.pixelize(img, colors)
    finally:
        f.PIXEL = keep
    return out.crop(out.getbbox())


SETS = {
    "tribal": (desk_earth, frame_tribal, {
        "spears": (obj_spears, 92), "hand_drum": (obj_hand_drum, 74), "campfire": (obj_campfire, 88),
        "antlers": (obj_antlers, 86), "stone_axe": (obj_stone_axe, 78), "clay_pot": (obj_clay_pot, 72), "shells": (obj_shells, 66)}),
    "classic": (desk_wood, frame_classic, {
        "bamboo": (f.obj_bamboo, 80), "brush": (f.obj_brush, 80), "candle": (obj_candle, 82),
        "imperial_seal": (f.obj_imperial_seal, 76), "cash_coins": (f.obj_cash_coins, 54), "edict": (f.obj_edict, 80),
        "token": (f.obj_token, 64)}),
    "industrial": (desk_baize, frame_industrial, {
        "globe": (obj_globe, 88), "telegraph": (obj_telegraph, 80), "oil_lamp": (obj_oil_lamp, 88),
        "sextant": (obj_sextant, 80), "pocket_watch": (obj_pocket_watch, 60), "letter": (obj_letter, 72), "inkwell": (obj_inkwell, 72)}),
    "modern": (desk_steel, frame_modern, {
        "folder": (obj_folder, 82), "telephone": (obj_telephone, 84), "desk_lamp": (obj_desk_lamp, 90),
        "field_radio": (obj_field_radio, 84), "mug": (obj_mug, 56), "magnifier": (obj_magnifier, 74), "pencils": (obj_pencils, 68)}),
}


def main():
    for era, (desk, frame, props) in SETS.items():
        folder = os.path.join(OUT, era)
        os.makedirs(folder, exist_ok=True)
        tile = Image.fromarray(np.clip(desk(), 0, 255).astype(np.uint8))
        tile = tile.quantize(48, method=Image.Quantize.MEDIANCUT).convert("RGB")
        tile.save(os.path.join(folder, "desk.png"), optimize=True)
        frame().save(os.path.join(folder, "frame.png"), optimize=True)
        for name, (fn, px) in props.items():
            render(fn, px).save(os.path.join(folder, f"prop_{name}.png"), optimize=True)
        print(era, len(props))


if __name__ == "__main__":
    main()
