"""地图拉远时的城标：十二系文化各八枚——首都、首府、五档规模、关隘，拼成一张大图 GameResources/ui/citymap/markers.png，
游戏里由 Scripts/UI/Components/Map/CityMarkers.cs 切用(格子大小、次序、图形宽高写在那边，改了要同步)。

画法是"沙盘"：每枚先用小方块搭成一座真的城(城墙有厚度、墙里有街坊、屋顶有坡)，从东南上方斜着看下去，
按西北来的光算明暗、墙根的暗处与落在地上的影子，再缩到 80×70 的格子里、限色、描深边，垫一圈夯土地基。
颜色压得比界面图标沉，与地图上的城区、道路同一路。每行一系(次序见 FAMILIES)，每列一档，贴着格底居中。
文化分类照 CityStyleSystem.Family。

python Tools/IconForge/city_marker_forge.py [--preview 图.png] [--only 系,系]
"""
import os
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np
from PIL import Image
from scipy import ndimage as nd

HERE = os.path.dirname(os.path.abspath(__file__))
SHEET = os.path.join(HERE, "..", "..", "GameResources", "ui", "citymap", "markers.png")
FAMILIES = ("huaxia", "japan", "western", "roma", "viking", "arab", "persia", "egypt", "india", "aztec", "nomad", "woodland")
CAPITAL, SEAT, METROPOLIS, BIG, COUNTY, TOWN, VILLAGE, PASS = range(8)
CELL_W, CELL_H = 80, 70
N, NZ, SS = 100, 84, 4                 # 沙盘边长、高(方块)；每个成品像素取几点

# 材质：颜色、花纹(brick 砖缝、tile 瓦垄、plank 木板、wall 粉墙开窗、none)
MATS = [None]
INDEX = {}


def mat(name, color, grain="none"):
    INDEX[name] = len(MATS)
    MATS.append((np.array(color, float), grain))


for _n, _c, _g in (
        ("earth", (118, 98, 70), "soil"), ("road", (168, 142, 100), "none"), ("green", (76, 92, 50), "soil"), ("field", (146, 126, 62), "furrow"),
        ("water", (44, 70, 86), "none"), ("rock", (112, 108, 100), "rock"), ("snow", (206, 204, 196), "none"), ("dark", (26, 20, 16), "none"),
        ("loam", (160, 134, 98), "brick"), ("loamD", (112, 92, 68), "brick"), ("glaze", (62, 100, 80), "tile"), ("grey", (134, 128, 116), "brick"), ("greyD", (92, 88, 82), "brick"), ("sand", (188, 158, 108), "brick"), ("sandD", (148, 118, 76), "brick"),
        ("white", (204, 196, 176), "wall"), ("lime", (196, 188, 168), "brick"), ("rose", (158, 92, 66), "brick"), ("roseD", (124, 68, 50), "brick"),
        ("wood", (108, 74, 44), "plank"), ("woodD", (74, 50, 32), "plank"), ("red", (142, 42, 30), "wall"), ("cloth", (146, 44, 32), "none"),
        ("tileG", (82, 86, 90), "tile"), ("tileD", (56, 60, 68), "tile"), ("tileJ", (92, 102, 118), "tile"), ("gilt", (196, 146, 52), "tile"), ("terra", (164, 84, 52), "tile"),
        ("blue", (62, 82, 118), "tile"), ("teal", (52, 112, 108), "none"), ("cobalt", (54, 84, 134), "none"), ("moss", (84, 88, 46), "straw"),
        ("straw", (160, 130, 74), "straw"), ("felt", (206, 198, 178), "none"), ("brass", (204, 158, 66), "none"), ("mud", (172, 142, 98), "wall")):
    mat(_n, _c, _g)

# 城墙、墙脚、民居墙、民居顶、大屋墙、大屋顶、屋型
STYLE = {
    "huaxia": ("loam", "loamD", "white", "tileG", "red", "glaze", "hip"),
    "japan": ("white", "greyD", "white", "tileJ", "white", "tileJ", "hip"),
    "western": ("grey", "greyD", "white", "terra", "grey", "blue", "gable"),
    "roma": ("lime", "grey", "white", "terra", "lime", "terra", "gable"),
    "viking": ("wood", "woodD", "wood", "moss", "wood", "moss", "gable"),
    "arab": ("sand", "sandD", "mud", "sand", "sand", "teal", "flat"),
    "persia": ("sand", "sandD", "mud", "sandD", "sand", "cobalt", "flat"),
    "egypt": ("sand", "sandD", "mud", "sand", "sand", "sandD", "flat"),
    "india": ("rose", "roseD", "mud", "terra", "rose", "roseD", "flat"),
    "aztec": ("lime", "grey", "white", "straw", "lime", "cloth", "hip"),
    "nomad": ("wood", "woodD", "felt", "felt", "felt", "felt", "yurt"),
    "woodland": ("wood", "woodD", "wood", "straw", "wood", "straw", "round"),
}


class Scene:
    def __init__(self, family, seed):
        self.v = np.zeros((N, N, NZ), np.uint8)
        self.rng = np.random.default_rng(seed)
        self.family = family
        self.wall, self.foot, self.home, self.roof, self.hallw, self.hallr, self.kind = STYLE[family]
        self.y, self.x = np.meshgrid(np.arange(N) + .5, np.arange(N) + .5)
        self.x, self.y = np.meshgrid(np.arange(N) + .5, np.arange(N) + .5, indexing="ij")

    # ── 基本形 ──
    def box(self, x0, x1, y0, y1, z0, z1, m):
        x0, x1, y0, y1 = (int(round(max(0, min(N, q)))) for q in (x0, x1, y0, y1))
        self.v[x0:x1, y0:y1, int(round(z0)):int(round(min(NZ, z1)))] = INDEX[m] if m else 0

    # height：平面上每一处从 z0 起堆多高
    def pile(self, height, z0, m):
        z = np.arange(NZ)[None, None, :]
        self.v[(z >= z0) & (z < z0 + height[:, :, None])] = INDEX[m]

    # 坡屋顶：hip 四坡(檐口外挑、檐角起翘)，gable 两坡(沿长边起脊)
    def slope(self, x0, x1, y0, y1, z, rise, m, hip=True, over=2.0, ridge=None):
        x0, x1, y0, y1 = x0 - over, x1 + over, y0 - over, y1 + over
        dx, dy = np.minimum(self.x - x0, x1 - self.x), np.minimum(self.y - y0, y1 - self.y)
        inside = (dx > 0) & (dy > 0)
        along_x = x1 - x0 >= y1 - y0
        half = min(x1 - x0, y1 - y0) / 2
        d = np.minimum(dx, dy) if hip else (dy if along_x else dx)
        h = np.clip(d / half, 0, 1)
        h = (h ** 1.25 if hip else h) * rise + 1.4
        if hip and self.kind == "hip":
            h = h + np.clip(1 - np.maximum(dx, dy) / 4, 0, 1) * 1.6
        self.pile(np.where(inside, h, 0), z, m)
        if ridge:
            c = (y0 + y1) / 2 if along_x else (x0 + x1) / 2
            inset = half * .8 if hip else 1
            if along_x:
                self.box(x0 + inset, x1 - inset, c - .9, c + .9, z + rise, z + rise + 2.4, ridge)
            else:
                self.box(c - .9, c + .9, y0 + inset, y1 - inset, z + rise, z + rise + 2.4, ridge)

    def dome(self, cx, cy, r, z, m, tall=1.0, tip=True):
        d = np.hypot(self.x - cx, self.y - cy)
        self.pile(np.where(d < r, np.sqrt(np.clip(r * r - d * d, 0, None)) * tall + 1, 0), z, m)
        if tip:
            self.box(cx - .8, cx + .8, cy - .8, cy + .8, z + r * tall, z + r * tall + 4, "brass")

    def cone(self, cx, cy, r, z, high, m):
        d = np.hypot(self.x - cx, self.y - cy)
        self.pile(np.where(d < r, (1 - d / r) * high + 1, 0), z, m)

    def tube(self, cx, cy, r, z0, z1, m):
        self.pile(np.where(np.hypot(self.x - cx, self.y - cy) < r, z1 - z0, 0), z0, m)

    def pyramid(self, cx, cy, half, z, high, m, step=0):
        d = np.maximum(abs(self.x - cx), abs(self.y - cy))
        h = np.clip(1 - d / half, 0, 1) * high
        if step:
            h = np.ceil(h / step) * step
        self.pile(np.where(d < half, h, 0), z, m)

    # ── 屋 ──
    def yurt(self, cx, cy, r, z=2, trim=True):
        self.tube(cx, cy, r, z, z + r * .8, "felt")
        if trim:
            self.tube(cx, cy, r + .4, z + r * .55, z + r * .8, "cloth")
        self.cone(cx, cy, r + .8, z + r * .8, r * .75, "felt")
        self.tube(cx, cy, r * .28, z + r * .8, z + r * 1.6, "woodD")
        self.box(cx - 1.4, cx + 1.4, cy + r - 2, cy + r + 1, z, z + r * .6, "dark")

    def house(self, x0, x1, y0, y1, high=5, z=2, big=False):
        w, r = (self.hallw, self.hallr) if big else (self.home, self.roof)
        cx, cy, span = (x0 + x1) / 2, (y0 + y1) / 2, min(x1 - x0, y1 - y0)
        if self.kind == "yurt":
            self.yurt(cx, cy, span / 2 + .6, z, big)
            return
        if self.kind == "round":
            self.box(x0, x1, y0, y1, z, z + high * .6, w)
            along = x1 - x0 >= y1 - y0
            d = abs(self.y - cy) if along else abs(self.x - cx)
            keep = (self.x > x0 - 1) & (self.x < x1 + 1) & (self.y > y0 - 1) & (self.y < y1 + 1)
            half = span / 2 + 1
            self.pile(np.where(keep & (d < half), np.sqrt(np.clip(half * half - d * d, 0, None)) + 1, 0), z + high * .6, r)
            return
        self.box(x0, x1, y0, y1, z, z + high, w)
        if self.kind == "flat":
            self.box(x0, x1, y0, y1, z + high, z + high + 1.4, r if not big else w)
            self.box(x0 + 1.4, x1 - 1.4, y0 + 1.4, y1 - 1.4, z + high, z + high + 2, "road")
            self.v[int(x0 + 1.4):int(x1 - 1.4), int(y0 + 1.4):int(y1 - 1.4), int(z + high + 1)] = 0
            if self.rng.random() < .3 and span > 6 and self.family in ("arab", "persia"):
                self.dome(cx, cy, span * .3, z + high, "felt", 1, False)
        else:
            self.slope(x0, x1, y0, y1, z + high, span * (.42 if self.kind == "hip" else .62), r, self.kind == "hip", 1.4 if not big else 2.4,
                       "tileD" if self.kind == "hip" and self.family != "aztec" and big else None)

    # 街坊：在 x0~x1、y0~y1 里排房子，十字街让开；keep 里的不占
    def quarter(self, x0, x1, y0, y1, keep=(), step=10.5, fill=.9, road=True):
        cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
        if road:
            self.box(cx - 2, cx + 2, y0, y1, 1, 2, "road")
            self.box(x0, x1, cy - 2, cy + 2, 1, 2, "road")
        halves = [(x0, cx - 2.6), (cx + 2.6, x1)], [(y0, cy - 2.6), (cy + 2.6, y1)]
        for a0, a1 in halves[0]:
            for b0, b1 in halves[1]:
                nx, ny = max(1, int((a1 - a0) / step + .3)), max(1, int((b1 - b0) / (step * .92) + .3))
                for i in range(nx):
                    for j in range(ny):
                        px, py = a0 + (a1 - a0) * i / nx, b0 + (b1 - b0) * j / ny
                        w, d = (a1 - a0) / nx - 1.9, (b1 - b0) / ny - 1.9
                        if any(px < k[1] and px + w > k[0] and py < k[3] and py + d > k[2] for k in keep):
                            continue
                        if self.rng.random() > fill:
                            self.pile(np.where((abs(self.x - px - w / 2) < w * .4) & (abs(self.y - py - d / 2) < d * .4), 1.5 + self.rng.random((N, N)) * 2.4, 0), 2, "green")
                            continue
                        s = self.rng.random(4)
                        self.house(px + s[0], px + w - s[1] * .8, py + s[2], py + d - s[3] * .8, 4 + self.rng.integers(0, 3))

    # ── 城墙 ──
    def tower(self, cx, cy, half, high, z=0, top=True):
        if self.family in ("western", "arab"):
            self.tube(cx, cy, half + .8, z, high, self.wall)
            self.tube(cx, cy, half + 1.6, high - 3, high, self.wall)
            if top and self.family == "western":
                self.cone(cx, cy, half + 1.8, high, half * 2.6, "blue")
            elif top:
                self.dome(cx, cy, half, high, "teal", 1, False)
            return
        self.box(cx - half, cx + half, cy - half, cy + half, z, high, self.wall)
        self.box(cx - half - .8, cx + half + .8, cy - half - .8, cy + half + .8, z, z + 5, self.foot)
        if not top:
            return
        if self.family == "aztec":
            self.box(cx - half - .8, cx + half + .8, cy - half - .8, cy + half + .8, high - 1, high + 1.4, "cloth")
            self.box(cx - half + 1, cx + half - 1, cy - half + 1, cy + half - 1, high + 1.4, high + 3.4, self.wall)
        elif self.kind in ("hip", "gable", "round"):
            self.box(cx - half + .8, cx + half - .8, cy - half + .8, cy + half - .8, high, high + 4, self.hallw)
            self.slope(cx - half, cx + half, cy - half, cy + half, high + 4, half * 1.0, self.hallr, True, 1.4)
        elif self.kind == "yurt":
            self.slope(cx - half, cx + half, cy - half, cy + half, high, half, "cloth", True, 1)
        elif self.family == "india":
            self.dome(cx, cy, half, high, "sand", 1.1, False)
        else:
            self.box(cx - half - .8, cx + half + .8, cy - half - .8, cy + half + .8, high - 2, high + 1.4, self.wall)

    def ring(self, m0, m1, high=11, thick=4.5, towers=4.5, mid=False, gate=True, gatehouse=True):
        fence = self.kind in ("yurt", "round") or self.family == "viking"
        t = 2.6 if fence else thick
        for a in ((m0, m1, m0, m0 + t), (m0, m1, m1 - t, m1), (m0, m0 + t, m0, m1), (m1 - t, m1, m0, m1)):
            self.box(*a, 0, high, self.wall)
            if not fence:
                self.box(a[0] - .9, a[1] + .9, a[2] - .9, a[3] + .9, 0, 3.6, self.foot)
        # 垛口、尖木
        k = np.arange(N) % 5 < (3 if not fence else 2)
        edge = np.zeros((N, N), bool)
        a, b, w = int(m0), int(m1), 2 if not fence else int(t)
        for s in (slice(a, a + w), slice(b - w, b)):
            edge[s, a:b] |= k[a:b][None, :]
            edge[a:b, s] |= k[a:b][:, None]
        self.pile(np.where(edge, 2.6, 0), int(high), self.wall)
        if self.family == "japan":
            for q in ((m0, m1, m0 + t / 2), (m0, m1, m1 - t / 2)):
                self.box(q[0], q[1], q[2] - 2, q[2] + 2, high, high + 2.6, "tileD")
                self.box(q[2] - 2, q[2] + 2, q[0], q[1], high, high + 2.6, "tileD")
        c = (m0 + m1) / 2
        if towers:
            spots = [(m0 + 1, m0 + 1), (m0 + 1, m1 - 1), (m1 - 1, m0 + 1), (m1 - 1, m1 - 1)]
            if mid:
                q = (m1 - m0) / 4
                spots += [(m1 - 1, m0 + q), (m1 - 1, m1 - q), (m0 + q, m1 - 1), (m1 - q, m1 - 1)]
            for i, (tx, ty) in enumerate(spots):
                self.tower(tx, ty, towers if i < 4 else towers * .72, high + (5 if i < 4 else 2.5), top=i < 4)
        if gate:
            self.gate(c, m1 - t / 2, high, gatehouse)
            self.gate(m1 - t / 2, c, high, gatehouse, True)

    # 城门：门洞朝南(y 大)或朝东(x 大)，上头有门楼
    def gate(self, cx, cy, high, house=True, east=False, half=6.0, depth=4.0, tall=None):
        tall = tall or high + 3
        a, b = (depth, half) if east else (half, depth)
        self.box(cx - a, cx + a, cy - b, cy + b, 0, tall, self.wall)
        if east:
            self.box(cx + a - 2.4, cx + a, cy - 2.2, cy + 2.2, 0, tall * .55, "dark")
            self.box(cx + a, cx + a + 8, cy - 2.2, cy + 2.2, 0, 1.6, "road")
        else:
            self.box(cx - 2.2, cx + 2.2, cy + b - 2.4, cy + b, 0, tall * .55, "dark")
            self.box(cx - 2.2, cx + 2.2, cy + b, cy + b + 8, 0, 1.6, "road")
        if house and self.kind in ("hip", "gable", "round"):
            self.box(cx - a + 1, cx + a - 1, cy - b + 1, cy + b - 1, tall, tall + 4.4, self.hallw)
            self.slope(cx - a + 1, cx + a - 1, cy - b + 1, cy + b - 1, tall + 4.4, 3.6, self.hallr, True, 2)

    def ground(self, m0, m1, m="earth", rough=2.2):
        c, half = (m0 + m1) / 2, (m1 - m0) / 2
        noise = nd.gaussian_filter(self.rng.random((N, N)), 4)
        noise = (noise - noise.mean()) / noise.std()
        d = (np.abs(self.x - c) ** 5 + np.abs(self.y - c) ** 5) ** .2
        self.pile(np.where(d + noise * rough < half, 1.6, 0), 0, m)

    def flag(self, x, y, z, high=13, m="cloth"):
        self.box(x - .7, x + .7, y - .7, y + .7, z, z + high, "woodD")
        self.box(x, x + 1.4, y - 9, y, z + high - 6.5, z + high, m)

    def trees(self, count, m0, m1):
        for _ in range(count):
            side, u = self.rng.integers(0, 4), self.rng.uniform(m0, m1)
            off = self.rng.uniform(1.5, 5)
            x, y = ((u, m0 - off), (u, m1 + off), (m0 - off, u), (m1 + off, u))[side]
            self.dome(x, y, 2.6, 1.5, "green", 1.5, False)


# ───────── 各文化最要紧的那座：宫、庙、殿 ─────────
# s 是大小(1 首都，小的放都会里)；占的地方以 (cx, cy) 为心，返回半边长
def monument(sc, family, cx, cy, s, grand):
    z = 2
    if family in ("huaxia", "japan"):
        if family == "huaxia":
            a, roof = 17 * s, "gilt" if grand else "glaze"
            if grand:
                sc.box(cx - a - 3, cx + a + 3, cy - a - 3, cy + a + 3, 0, 8, "red")
                sc.box(cx - a, cx + a, cy - a, cy + a, 6, 9, "road")
                sc.v[int(cx - a):int(cx + a), int(cy - a):int(cy + a), 5:9] = 0
                sc.box(cx - a, cx + a, cy - a, cy + a, 0, 5, "road")
                for q in (-1, 1):
                    for w in (-1, 1):
                        sc.box(cx + q * a - 3, cx + q * a + 3, cy + w * a - 3, cy + w * a + 3, 0, 11, "red")
                        sc.slope(cx + q * a - 3, cx + q * a + 3, cy + w * a - 3, cy + w * a + 3, 11, 3.4, "gilt", True, 1.4)
                z = 5
                sc.box(cx - 13 * s, cx + 13 * s, cy - 10 * s, cy + 8 * s, z, z + 4, "lime")
                z += 4
                sc.box(cx - 3, cx + 3, cy + 8 * s, cy + a, 5, 7, "lime")
            sc.box(cx - 10 * s, cx + 10 * s, cy - 8 * s, cy + 5 * s, z, z + 8 * s, "red")
            sc.slope(cx - 10 * s, cx + 10 * s, cy - 8 * s, cy + 5 * s, z + 8 * s, 4 * s, roof, True, 3.4)
            sc.box(cx - 7 * s, cx + 7 * s, cy - 5.5 * s, cy + 2.5 * s, z + 10 * s, z + 16 * s, "red")
            sc.slope(cx - 7 * s, cx + 7 * s, cy - 5.5 * s, cy + 2.5 * s, z + 16 * s, 6 * s, roof, True, 3, "brass" if grand else "tileD")
            return a + 3
        # 天守：石台上层层收
        a = 14 * s
        for i in range(int(11 * s)):
            q = a - i * .36
            sc.box(cx - q, cx + q, cy - q, cy + q, i, i + 1, "greyD")
        z = int(11 * s)
        for i, w in enumerate((11.5, 8.6, 5.8) if grand else (9.6, 6.4)):
            w *= s
            sc.box(cx - w, cx + w, cy - w * .85, cy + w * .85, z, z + 8.4 * s, "white")
            sc.slope(cx - w, cx + w, cy - w * .85, cy + w * .85, z + 8.4 * s, (3 if i < (2 if grand else 1) else 6) * s, "tileJ", True, 1.9)
            z += 10.6 * s
        sc.box(cx - 4 * s, cx - 2.4 * s, cy - 1, cy + 1, z + 3 * s, z + 7 * s, "brass")
        sc.box(cx + 2.4 * s, cx + 4 * s, cy - 1, cy + 1, z + 3 * s, z + 7 * s, "brass")
        return a
    if family == "western":
        a = 13 * s
        sc.box(cx - a, cx + a, cy - a, cy + a, 0, 15 * s, "grey")
        sc.box(cx - a + 3, cx + a - 3, cy - a + 3, cy + a - 3, 12 * s, 15 * s, "road")
        for q in (-1, 1):
            for w in (-1, 1):
                sc.tube(cx + q * a, cy + w * a, 4.4 * s, 0, 23 * s, "grey")
                sc.cone(cx + q * a, cy + w * a, 5.4 * s, 23 * s, 12 * s, "blue")
        sc.box(cx - 6 * s, cx + 6 * s, cy - 6 * s, cy + 6 * s, 0, 32 * s, "grey")
        sc.box(cx - 7 * s, cx + 7 * s, cy - 7 * s, cy + 7 * s, 29 * s, 32 * s, "grey")
        sc.slope(cx - 6 * s, cx + 6 * s, cy - 6 * s, cy + 6 * s, 32 * s, 15 * s, "blue", True, .6)
        if grand:
            sc.flag(cx, cy, 44 * s, 11)
        return a + 4
    if family == "roma":
        a, b = 15 * s, 10 * s
        for i in range(3):
            sc.box(cx - a - 3 + i, cx + a + 3 - i, cy - b - 3 + i, cy + b + 3 - i, i * 2, i * 2 + 2, "lime")
        sc.box(cx - a + 4, cx + a - 4, cy - b + 3.4, cy + b - 3.4, 6, 6 + 12 * s, "red")
        for u in np.linspace(-a + 1.4, a - 1.4, 7):
            for w in (-b + 1.4, b - 1.4):
                sc.tube(cx + u, cy + w, 1.3, 6, 6 + 12 * s, "felt")
        for u in np.linspace(-b + 1.4, b - 1.4, 4):
            for w in (-a + 1.4, a - 1.4):
                sc.tube(cx + w, cy + u, 1.3, 6, 6 + 12 * s, "felt")
        sc.box(cx - a, cx + a, cy - b, cy + b, 6 + 12 * s, 8 + 12 * s, "felt")
        sc.slope(cx - a, cx + a, cy - b, cy + b, 8 + 12 * s, 8 * s, "terra", False, 1.2, "brass" if grand else None)
        return a + 3
    if family == "viking":
        a, b = 16 * s, 8 * s
        sc.box(cx - a - 1, cx + a + 1, cy - b - 1, cy + b + 1, 0, 3, "greyD")
        sc.box(cx - a, cx + a, cy - b, cy + b, 2, 9 * s + 2, "wood")
        bend = np.clip(((sc.x - cx) / a) ** 2, 0, 1.3) * 3.5 * s
        d = np.clip(1 - abs(sc.y - cy) / (b + 3), 0, 1)
        sc.pile(np.where((abs(sc.x - cx) < a + 2) & (d > 0), d * 15 * s + bend + 1, 0), int(8 * s + 1), "moss")
        for q in (-1, 1):
            sc.box(cx + q * (a + 1) - 1, cx + q * (a + 1) + 1, cy - 1, cy + 1, 22 * s, 32 * s, "brass")
        sc.box(cx + a - .5, cx + a + 1, cy - 2, cy + 2, 2, 8 * s, "dark")
        return a + 2
    if family == "arab":
        a = 13 * s
        sc.box(cx - a, cx + a, cy - a, cy + a, 0, 12 * s, "sand")
        sc.box(cx - a + 2, cx + a - 2, cy - a + 2, cy + a - 2, 12 * s, 14 * s, "sand")
        sc.tube(cx, cy, 8.6 * s, 13 * s, 18 * s, "sand")
        sc.dome(cx, cy, 8.8 * s, 18 * s, "teal", 1.15)
        for q in (-1, 1):
            for w in ((-1, 1) if grand else (q,)):
                x, y = cx + q * (a + 1), cy + w * (a + 1)
                sc.tube(x, y, 2.5 * s, 0, 34 * s, "sand")
                sc.tube(x, y, 3.6 * s, 25 * s, 27 * s, "sandD")
                sc.cone(x, y, 3 * s, 34 * s, 8 * s, "teal")
        sc.box(cx - 3, cx + 3, cy + a - 1, cy + a + 1, 0, 9 * s, "teal")
        sc.box(cx + a - 1, cx + a + 1, cy - 3, cy + 3, 0, 9 * s, "teal")
        return a + 3
    if family == "persia":
        a = 15 * s
        sc.box(cx - a - 2, cx + a + 2, cy - a - 2, cy + a + 2, 0, 6, "sandD")
        sc.box(cx - a + 2, cx + a - 2, cy - a + 2, cy + a - 2, 6, 6 + 13 * s, "red")
        for u in np.linspace(-a + 1.6, a - 1.6, 6):
            for px, py in ((cx + u, cy + a - 1.6), (cx + a - 1.6, cy + u)):
                sc.tube(px, py, 1.3, 6, 6 + 13 * s, "felt")
        sc.box(cx - a, cx + a, cy - a, cy + a, 6 + 13 * s, 10 + 13 * s, "sand")
        sc.box(cx - a - .8, cx + a + .8, cy - a - .8, cy + a + .8, 8 + 13 * s, 9 + 13 * s, "cobalt")
        if grand:
            for q, w in ((-1, 1), (1, -1), (1, 1), (-1, -1)):
                sc.box(cx + q * a - 3.4, cx + q * a + 3.4, cy + w * a - 3.4, cy + w * a + 3.4, 0, 14 + 16 * s, "sand")
        sc.dome(cx, cy, 7.4 * s, 10 + 13 * s, "cobalt", 1.0)
        return a + 3
    if family == "egypt":
        a = 21 * s
        sc.box(cx - a - 1, cx + a + 1, cy - a - 1, cy + a + 1, 0, 3, "sandD")
        sc.pyramid(cx, cy, a, 2, 36 * s, "sand", 1.6)
        sc.pyramid(cx, cy, a * .22, 2 + 36 * s * .78, 36 * s * .24, "brass")
        return a + 1
    if family == "india":
        a = 14 * s
        sc.box(cx - a - 2, cx + a + 2, cy - a - 2, cy + a + 2, 0, 5, "sandD")
        z = 4
        for i in range(6 if grand else 4):
            w = a * (1 - i * .135)
            sc.box(cx - w, cx + w, cy - w, cy + w, z, z + 4.6 * s, "rose")
            sc.box(cx - w - .9, cx + w + .9, cy - w - .9, cy + w + .9, z + 4.6 * s, z + 6.4 * s, "sand")
            z += 6.4 * s
        sc.dome(cx, cy, a * .34, z, "brass", 1.5)
        if grand:
            for q, w in ((-1, 1), (1, -1), (1, 1), (-1, -1)):
                sc.box(cx + q * a - 3, cx + q * a + 3, cy + w * a - 3, cy + w * a + 3, 0, 15 * s, "rose")
                sc.dome(cx + q * a, cy + w * a, 3.4, 15 * s, "sand", 1.8, False)
        return a + 3
    if family == "aztec":
        a = 19 * s
        steps = 5
        for i in range(steps):
            w = a * (1 - i * .13)
            sc.box(cx - w, cx + w, cy - w, cy + w, i * 4.6 * s, (i + 1) * 4.6 * s, "lime")
            sc.box(cx - w - .5, cx + w + .5, cy - w - .5, cy + w + .5, (i + 1) * 4.6 * s - 1.4, (i + 1) * 4.6 * s, "felt")
        top = steps * 4.6 * s
        for k in range(int(top)):                       # 正面、东面两道阶
            r = a * (1 - k / top * .52) + 1.6
            sc.box(cx - 3.4, cx + 3.4, cy, cy + r, k, k + 1, "road")
            sc.box(cx, cx + r, cy - 3.4, cy + 3.4, k, k + 1, "road")
        for q, m in (((-1, "cobalt"), (1, "cloth")) if grand else ((0, "cloth"),)):
            x = cx + q * 5 * s
            sc.box(x - 3.8 * s, x + 3.8 * s, cy - 4 * s, cy + 4 * s, top, top + 6 * s, "lime")
            sc.box(x - 4.2 * s, x + 4.2 * s, cy - 4.4 * s, cy + 4.4 * s, top + 6 * s, top + 11 * s, m)
            sc.box(x - 1.4, x + 1.4, cy + 4 * s - 1, cy + 4 * s + .6, top, top + 4.4 * s, "dark")
        return a + 1
    if family == "nomad":
        r = 15 * s
        sc.tube(cx, cy, r + 2.4, 0, 3.4, "woodD")
        sc.tube(cx, cy, r, 3, 3 + r * .62, "felt")
        for k in (.12, .5):
            sc.tube(cx, cy, r + .5, 3 + r * k, 3 + r * k + 2, "cloth")
        sc.cone(cx, cy, r + 1.4, 3 + r * .62, r * .8, "felt")
        sc.cone(cx, cy, r * .56, 3 + r * (.62 + .36), r * .5, "gilt" if grand else "cloth")
        sc.dome(cx, cy, 2.6, 3 + r * 1.36, "brass", 1.2)
        sc.box(cx - 2.6, cx + 2.6, cy + r - 2, cy + r + 1.6, 3, 3 + r * .5, "cloth")
        return r + 2
    a, b = 17 * s, 9 * s                                       # 林地：长屋与图腾柱
    sc.box(cx - a, cx + a, cy - b, cy + b, 0, 7 * s, "wood")
    d = np.clip(1 - ((sc.y - cy) / (b + 1.4)) ** 2, 0, None)
    sc.pile(np.where(abs(sc.x - cx) < a + 1.4, np.sqrt(d) * 13 * s, 0), int(6 * s), "straw")
    for u in np.linspace(-a, a, 5):
        sc.pile(np.where(abs(sc.x - cx - u) < 1, np.sqrt(d) * 13 * s + 1.4, 0), int(6 * s), "woodD")
    sc.box(cx + a - .5, cx + a + 1.6, cy - 2.4, cy + 2.4, 0, 7 * s, "dark")
    for x, y in (((cx - a * .6, cy + b + 6), (cx + a * .6, cy + b + 6)) if grand else ()):
        for k, m in enumerate(("wood", "cloth", "wood", "teal", "brass")):
            sc.box(x - 2, x + 2, y - 2, y + 2, k * 5.4, (k + 1) * 5.4, m)
        sc.box(x - 5, x + 5, y - 1.2, y + 1.2, 21, 24, "teal")
    return a + 2


def build(family, tier):
    sc = Scene(family, FAMILIES.index(family) * 31 + tier * 7 + 5)
    c = N / 2
    open_camp = family == "nomad"
    if tier == CAPITAL:
        sc.ground(5, 95)
        half = monument(sc, family, c - 5, c - 5, {"arab": 1.25, "western": 1.2, "roma": 1.25, "japan": 1.15, "viking": 1.2, "woodland": 1.15, "huaxia": 1.12}.get(family, 1.0), True) + 4
        keep = [(c - 5 - half, c - 5 + half, c - 5 - half, c - 5 + half)]
        sc.quarter(15, 85, 15, 85, keep, 11)
        sc.ring(9, 91, 12, 5, 5.2, True)
        sc.trees(6, 14, 86)
    elif tier == METROPOLIS:
        sc.ground(7, 93)
        half = monument(sc, family, c - 6, c - 6, .66, False) + 1.5
        sc.quarter(16, 84, 16, 84, [(c - 6 - half, c - 6 + half, c - 6 - half, c - 6 + half)], 10.5)
        sc.ring(11, 89, 11, 4.6, 4.6, True)
        sc.trees(6, 14, 86)
    elif tier == SEAT:
        sc.ground(14, 86)
        half = 15
        z = 15
        # 衙署高台：台上一座大屋，插旗
        sc.quarter(23, 77, 23, 77, [(c - 6 - half, c - 6 + half, c - 6 - half, c - 6 + half)], 10.5)
        for i in range(z):
            q = 14 - i * .16
            sc.box(c - 6 - q, c - 6 + q, c - 6 - q, c - 6 + q, i, i + 1, sc.foot if i < 4 else sc.wall)
        sc.box(c - 7.6, c - 4.4, c + 5, c + 8.6, 0, 9, "dark")
        sc.box(c + 5, c + 8.6, c - 7.6, c - 4.4, 0, 9, "dark")
        if open_camp:
            sc.yurt(c - 6, c - 6, 11, z)
        else:
            sc.house(c - 15, c + 3, c - 14, c + 2, 9, z, True)
            if family == "huaxia" or family == "japan":
                sc.house(c - 11.5, c - .5, c - 11, c - 1, 6, z + 13, True)
            elif sc.kind == "flat":
                sc.dome(c - 6, c - 6, 7, z + 9, {"arab": "teal", "persia": "cobalt", "india": "sand"}.get(family, "sandD"), 1, family != "egypt")
        sc.flag(c + 5, c - 17, z, 24, "cloth")
        sc.ring(17, 83, 12, 4.8, 5)
        sc.trees(4, 20, 80)
    elif tier == BIG:
        sc.ground(13, 87)
        sc.quarter(22, 78, 22, 78, [(c - 16, c + 4, c - 14, c + 4)], 10.5)
        sc.house(c - 14, c + 2, c - 12, c + 2, 9, 2, True)
        sc.ring(17, 83, 10, 4.4, 4.6)
        sc.trees(5, 20, 80)
    elif tier == COUNTY:
        sc.ground(20, 80)
        sc.quarter(29, 71, 29, 71, [(c - 12, c + 2, c - 11, c + 2)], 10.5)
        sc.house(c - 11, c + 1, c - 10, c + 1, 7, 2, True)
        sc.ring(24, 76, 9, 4.2, 4.2)
        sc.trees(4, 28, 72)
    elif tier == TOWN:
        sc.ground(24, 76, rough=3)
        sc.quarter(29, 71, 29, 71, (), 12.5, .88)
        for x, y in ((24, 38), (38, 24)):
            sc.box(x - 5, x + 5, y - 6, y + 6, 1, 2, "field")
        sc.trees(5, 32, 68)
    elif tier == VILLAGE:
        sc.ground(31, 69, rough=3)
        sc.box(33, 47, 52, 64, 1, 2.4, "field")
        sc.house(35, 46, 36, 45, 5)
        sc.house(52, 62, 38, 50, 5)
        sc.house(51, 62, 54, 63, 5)
        sc.trees(3, 38, 62)
    else:
        # 关隘：左后、右前两座山夹着一道关墙，正中关楼
        noise = nd.gaussian_filter(sc.rng.random((N, N)), 2.2)
        noise = (noise - noise.mean()) / noise.std()
        u, w = (sc.x + sc.y) / 2 - c, (sc.x - sc.y) / 2                    # w 横着看是左右
        for peak, high, far in ((-29, 50, -4), (29, 58, -6), (-20, 30, 4), (21, 32, 3)):
            d = np.hypot((w - peak) * 1.15, (u - far) * .95)
            h = np.clip(1 - d / 25, 0, 1) ** 1.05 * high + noise * 2.6
            sc.pile(np.where(d < 24, h, 0), 0, "rock")
            snow = np.where((d < 24) & (h > 41), 4, 0)
            for x, y in zip(*np.nonzero(snow)):
                t = int(min(NZ - 1, h[x, y]))
                sc.v[x, y, max(0, t - 4):t + 1] = INDEX["snow"]
        road = (abs(w) < 5) & (u > -30) & (u < 30)
        sc.pile(np.where(road, 1.8, 0), 0, "road")
        across = (abs(u) < 4.4) & (abs(w) < 25)
        sc.pile(np.where(across, 17, 0), 0, sc.wall)
        crest = (abs(u) < 4.4) & (abs(u) > 2.4) & (abs(w) < 25) & ((w * 1.0).astype(int) % 5 < 3)
        sc.pile(np.where(crest, 3, 0), 17, sc.wall)
        block = (abs(u) < 8) & (abs(w) < 11)
        sc.pile(np.where(block, 23, 0), 0, sc.wall)
        sc.pile(np.where((abs(u) < 8.8) & (abs(w) < 11.8), 5, 0), 0, sc.foot)
        z = np.arange(NZ)[None, None, :]
        sc.v[((u > 5.4) & (u < 9.5) & (abs(w) < 3.6))[:, :, None] & (z < 12)] = INDEX["dark"]
        # 关楼：随各文化的屋顶
        if open_camp:
            sc.yurt(c, c, 9, 23)
        else:
            r = sc.hallr
            for k, (p, q, lift) in enumerate(((6, 9, 0), (4.4, 6.6, 10)) if sc.kind == "hip" and family != "aztec" else ((6, 9, 0),)):
                sc.pile(np.where((abs(u) < p) & (abs(w) < q), 7, 0), 23 + lift, sc.hallw)
                if sc.kind == "flat":
                    sc.pile(np.where((abs(u) < p + 1) & (abs(w) < q + 1), 2, 0), 30 + lift, sc.wall)
                    if family != "egypt":
                        sc.dome(c, c, 5.4, 31, {"arab": "teal", "persia": "cobalt"}.get(family, "sand"), 1.1)
                else:
                    d = np.minimum(p + 2.6 - abs(u), q + 2.6 - abs(w))
                    sc.pile(np.where(d > 0, np.clip(d / (p + 2.6), 0, 1) ** 1.1 * (9 if k or r != sc.roof or sc.kind != "hip" else 5) + 1.4, 0), 30 + lift, r)
        sc.flag(c + 7, c - 7, 23, 24)
    return sc.v


# ───────── 看下去 ─────────
YAW, PITCH = np.deg2rad(45), np.deg2rad(40)
SCALE = 1.96                                                    # 一个成品像素合几个方块；首都再大一号


def shoot(v, SCALE=SCALE):
    # 视线方向(从镜头往场景里)、屏幕横轴、纵轴
    f = np.array([-np.cos(YAW) * np.cos(PITCH), -np.sin(YAW) * np.cos(PITCH), -np.sin(PITCH)])
    right = np.array([np.sin(YAW), -np.cos(YAW), 0.0]) * -1
    right = np.array([-np.sin(YAW), np.cos(YAW), 0.0]) * -1
    up = np.cross(right, f)
    if up[2] < 0:
        up = -up
    W, H = CELL_W * SS, (CELL_H + 6) * SS
    sx, sy = np.meshgrid((np.arange(W) + .5 - W / 2) / SS * SCALE, (H * .60 - np.arange(H) - .5) / SS * SCALE)
    origin = np.array([N / 2, N / 2, 0.0])
    start = origin + sx[..., None] * right + sy[..., None] * up - f * 130
    solid = np.pad(v > 0, 1)
    vol = np.pad(v, 1)
    shape = np.array(solid.shape)

    def march(p0, way, steps, stride, alive):
        hit = np.full(p0.shape[:-1], -1.0)
        todo = np.nonzero(alive.ravel())[0]
        p = p0.reshape(-1, 3)
        out = hit.ravel()
        for i in range(steps):
            q = p[todo] + way * (i * stride)
            g = np.floor(q).astype(int) + 1
            ok = np.all((g >= 0) & (g < shape), 1)
            touch = np.zeros(len(todo), bool)
            touch[ok] = solid[g[ok, 0], g[ok, 1], g[ok, 2]]
            out[todo[touch]] = i * stride
            todo = todo[~touch]
            if not len(todo):
                break
        return out.reshape(hit.shape)

    depth = march(start, f, 440, .6, np.ones(start.shape[:-1], bool))
    seen = depth >= 0
    at = start + f * depth[..., None]
    g = np.clip(np.floor(at).astype(int) + 1, 0, shape - 1)
    ids = np.where(seen, vol[g[..., 0], g[..., 1], g[..., 2]], 0)
    # 法线：占没占抹匀后的坡度
    soft = nd.gaussian_filter(solid.astype(np.float32), 1.1)
    grad = np.stack([nd.map_coordinates(d, [at[..., k] + .5 for k in range(3)], order=1, mode="nearest") for d in np.gradient(-soft)], -1)
    normal = grad / np.maximum(1e-4, np.linalg.norm(grad, axis=-1, keepdims=True))
    sun = np.array([.30, -.62, .74])                            # 光从画面左上来
    sun = sun / np.linalg.norm(sun)
    direct = np.clip(normal @ sun, 0, 1)
    shade = march(at + normal * 1.8, sun, 60, 1.0, seen) >= 0
    wide = nd.gaussian_filter(solid.astype(np.float32), 4)
    packed = nd.map_coordinates(wide, [(at + normal * 3)[..., k] + .5 for k in range(3)], order=1, mode="nearest")
    ao = np.clip(1.18 - packed * 1.05, .42, 1.05)
    light = (.40 + .22 * np.clip(normal[..., 2], 0, 1)) * ao + direct * np.where(shade, .10, .82)
    color = np.zeros(ids.shape + (3,))
    x, y, z = at[..., 0], at[..., 1], at[..., 2]
    face_x = abs(normal[..., 0]) > abs(normal[..., 1])
    along = np.where(face_x, y, x)
    steep = normal[..., 2] < .5
    rng = np.random.default_rng(3)
    speck = nd.gaussian_filter(rng.random(solid.shape), .8)
    speck = (speck[g[..., 0], g[..., 1], g[..., 2]] - .5) / speck.std()
    for i in range(1, len(MATS)):
        m = ids == i
        if not m.any():
            continue
        base, grain = MATS[i]
        k = 1 + speck * .035
        if grain == "brick":
            k = k * np.where(steep & (z % 4 < 1.1), .80, 1) * np.where(steep & ((along + (z // 4) * 3) % 7 < 1), .90, 1)
        elif grain == "tile":
            k = k * np.where(along % 3.4 < 1.3, .74, 1.08)
        elif grain == "plank":
            k = k * np.where(along % 3.2 < 1.1, .72, 1.05)
        elif grain == "straw":
            k = k * (1 + speck * .07) * np.where(z % 4 < 1.2, .86, 1)
        elif grain == "wall":
            k = k * np.where(steep & (along % 5 < 1.7) & (z % 7 > 3), .52, 1)
        elif grain == "furrow":
            k = k * np.where(x % 3.4 < 1.5, .72, 1.05)
        elif grain in ("soil", "rock"):
            k = k * (1 + speck * .06)
        color[m] = (base * k[..., None])[m]
    warm, cool = np.array([1.10, 1.0, .84]), np.array([.86, .94, 1.10])
    lit = np.clip(direct * ~shade, 0, 1)[..., None]
    color = color * light[..., None] * (warm * lit + cool * (1 - lit))
    # 缩小：每个成品像素取平均，盖住一半以上才算有
    cover = seen.reshape(H // SS, SS, W // SS, SS).mean((1, 3))
    small = (color * seen[..., None]).reshape(H // SS, SS, W // SS, SS, 3).sum((1, 3)) / np.maximum(1, seen.reshape(H // SS, SS, W // SS, SS).sum((1, 3)))[..., None]
    low = ((z * seen).reshape(H // SS, SS, W // SS, SS).sum((1, 3)) / np.maximum(1, seen.reshape(H // SS, SS, W // SS, SS).sum((1, 3))))
    return small, cover, low


def finish(small, cover, low):
    body = cover >= .5
    # 锐一点，提一提反差，压掉一层饱和，再限色
    blur = nd.gaussian_filter(small * body[..., None], (.9, .9, 0)) / np.maximum(.01, nd.gaussian_filter(body.astype(float), .9))[..., None]
    c = small + (small - blur) * .75
    grey = c.mean(-1, keepdims=True)
    c = grey + (c - grey) * .94
    c = np.clip((c - 96) * 1.12 + 100, 8, 238)
    c = np.round(c / 11) * 11
    h, w = body.shape
    out = np.zeros((h, w, 4))
    # 地上的影子：往右下拖
    fall = np.zeros((h, w))
    tall = body & (low > 2.4)
    for i in range(1, 5):
        fall[i // 2:, i:] = np.maximum(fall[i // 2:, i:], tall[:h - i // 2, :w - i] * (.55 - i * .09))
    fall = np.maximum(fall, nd.gaussian_filter(nd.binary_dilation(body, iterations=2).astype(float), .8) * .42)
    out[..., 3] = fall * 255
    out[..., :3] = (14, 12, 9)
    ground = body & (low <= 2.4)
    edge = nd.binary_dilation(body & ~ground) & ~body
    out[edge] = (20, 16, 12, 255)
    rim = nd.binary_dilation(ground) & ~body & ~edge
    out[rim] = (46, 38, 27, 225)
    out[body, :3] = c[body]
    out[body, 3] = 255
    return out.clip(0, 255).astype(np.uint8)


def marker(job):
    family, tier = job
    img = finish(*shoot(build(family, tier), SCALE * (.9 if tier == CAPITAL else 1)))
    ys, xs = np.nonzero(img[..., 3] > 200)
    y1 = ys.max() + 1
    cell = np.zeros((CELL_H, CELL_W, 4), np.uint8)
    top = max(0, y1 + 1 - CELL_H)
    part = img[top:y1 + 1]
    shift = int(round((CELL_W - (xs.min() + xs.max() + 1)) / 2))
    cell[CELL_H - part.shape[0]:] = np.roll(part, shift, 1)
    return cell


def bake(families=FAMILIES):
    jobs = [(f, t) for f in families for t in range(8)]
    with ProcessPoolExecutor(6) as pool:
        cells = list(pool.map(marker, jobs))
    sheet = np.zeros((CELL_H * len(families), CELL_W * 8, 4), np.uint8)
    for i, cell in enumerate(cells):
        sheet[i // 8 * CELL_H:i // 8 * CELL_H + CELL_H, i % 8 * CELL_W:i % 8 * CELL_W + CELL_W] = cell
    return Image.fromarray(sheet, "RGBA")


if __name__ == "__main__":
    only = sys.argv[sys.argv.index("--only") + 1].split(",") if "--only" in sys.argv else FAMILIES
    made = bake(only)
    if "--preview" in sys.argv:
        out = Image.new("RGB", made.size, (84, 104, 78))
        out.paste(made, (0, 0), made)
        out.resize((made.width * 3, made.height * 3), Image.NEAREST).save(sys.argv[sys.argv.index("--preview") + 1])
    else:
        made.save(SHEET)
        for tier in range(8):
            boxes = [made.crop((tier * CELL_W, r * CELL_H, (tier + 1) * CELL_W, (r + 1) * CELL_H)).point(lambda a: a if a > 200 else 0).getchannel("A").getbbox()
                     for r in range(len(FAMILIES))]
            print(tier, "宽", max(x[2] - x[0] for x in boxes), "高", max(CELL_H - x[1] for x in boxes))
