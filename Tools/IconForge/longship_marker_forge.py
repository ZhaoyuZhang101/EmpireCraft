# -*- coding: utf-8 -*-
"""长船图标(见 LongshipMarkers)：GameResources/ui/citymap/longships.png，和城标、城堡同一套沙盘画法(city_marker_forge.py)。
一行七格，每格 80×70，图形居中：0 长船、1 帆上的条纹、2 满载的长船、3 河口冬营、4 冬营的旗、5 着火、6 买平安的钱。
1、4 是带明暗的灰白层，运行时染国色。船头朝右，朝左走的运行时翻过来。改格子大小要同步 LongshipMarkers.CellW/CellH。
用法：python Tools/IconForge/longship_marker_forge.py [--preview 图]"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import city_marker_forge as f, numpy as np
from PIL import Image
from concurrent.futures import ProcessPoolExecutor
W, H = 80, 70
N, NZ, C = f.N, f.NZ, f.N / 2
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'GameResources', 'ui', 'citymap', 'longships.png')
for n, c, g in (('oak', (112, 78, 48), 'none'), ('oakD', (70, 48, 32), 'none'), ('sail', (198, 186, 158), 'none'), ('dye', (198, 186, 158), 'none'), ('shR', (138, 44, 34), 'none'), ('shY', (176, 136, 62), 'none'),
                ('iron', (120, 120, 116), 'none'), ('foam', (96, 122, 132), 'none'), ('sack', (150, 122, 84), 'straw'), ('silver', (190, 186, 172), 'none'), ('ember', (176, 58, 24), 'none'), ('flame', (232, 128, 36), 'none'),
                ('core', (255, 214, 110), 'none'), ('smoke', (74, 68, 64), 'soil'), ('smokeL', (104, 98, 92), 'soil'), ('leather', (112, 74, 46), 'soil')): f.mat(n, c, g)
X, Y, Z = np.meshgrid(np.arange(N) + .5, np.arange(N) + .5, np.arange(NZ) + .5, indexing='ij')


def put(sc, mask, m): sc.v[mask] = f.INDEX[m]


# 一条长船：(cx, cy) 船心，way 船头的方向(度，-45 正对画面右边)，half 半长，z0 水线
def hull(sc, cx, cy, way, half, z0=0, sail=True, loot=False, oars=True):
    a = np.deg2rad(way); k = half / 40
    u, w, z = ((X - cx) * np.cos(a) + (Y - cy) * np.sin(a)) / half, (-(X - cx) * np.sin(a) + (Y - cy) * np.cos(a)) / k, (Z - z0) / k
    au = np.clip(abs(u), 0, 1)
    beam = 9.6 * np.clip(1 - au ** 2.4, 0, 1) ** .8; keel = 13 * au ** 5; sheer = 9 + 15 * au ** 3.4
    rise = np.clip((z - keel) / np.maximum(1, sheer - keel), 0, 1)
    side = beam * (.45 + .55 * rise ** .55)
    body = (abs(u) < 1) & (z >= keel) & (z < sheer) & (abs(w) < side + .5)
    hollow = body & (abs(w) < side - 1.5) & (z > 5 + 13 * au ** 3.4)
    put(sc, body & ~hollow, 'oak')
    put(sc, body & ~hollow & (z % 3.6 < 1.1), 'oakD')                      # 一道道搭接的船板
    put(sc, body & ~hollow & (z > sheer - 1.5), 'oakD')
    # 船首尾的高柱：往上弯，顶上船头是兽首、船尾是卷
    for s in (1, -1):
        t = np.clip((z - 12) / 25, 0, 1); line = s * (.95 + .10 * np.sin(t * 2.3) - .03 * t)
        put(sc, (abs(u - line) * 40 < 2.3) & (abs(w) < 1.7) & (z > 11) & (z < (36 if s > 0 else 32)), 'oakD')
    put(sc, ((u * 40 - 41) / 4.6) ** 2 + (w / 2.2) ** 2 + ((z - 36.5) / 3) ** 2 < 1, 'oak'); put(sc, ((u * 40 - 45) / 3) ** 2 + (w / 1.8) ** 2 + ((z - 35.4) / 1.8) ** 2 < 1, 'shY')
    put(sc, ((u * 40 + 38) / 3.4) ** 2 + (w / 2) ** 2 + ((z - 33) / 3.4) ** 2 < 1, 'oakD')
    if sail or loot:
        for i, p in enumerate(np.linspace(-.6, .56, 9)):                   # 船舷挂盾
            b = 9.6 * (1 - abs(p) ** 2.4) ** .8; d = np.hypot((u - p) * 40, z - 8.4 - 15 * abs(p) ** 3.4)
            for s in (1, -1):
                ring = abs(w * s - b - 1.2) < 1.3
                put(sc, ring & (d < 3.5), ('shR', 'shY')[i % 2]); put(sc, (abs(w * s - b - 2) < 1.2) & (d < 1.2), 'iron')
    if oars:
        for p in np.linspace(-.5, .5, 6):
            for s in (1, -1):
                t = np.clip((w * s - 9) / 13, 0, 1)
                put(sc, (w * s > 9) & (w * s < 22) & (abs((u - p) * 40 + t * 5) < .95) & (abs(z - 7 + t * 7) < 1.1), 'oak')
        put(sc, (z < 1) & (abs(w) < beam + 3.4 + 1.5 * np.sin(u * 23)) & (abs(w) > beam * .45) & (abs(u) < .9), 'foam')
    if loot:
        for p, q, r, m in ((-.46, 1, 5.4, 'sack'), (-.3, -2, 6, 'sack'), (-.36, 4, 4.4, 'shY'), (.26, 2, 5.6, 'sack'), (.42, -1, 5, 'sack'), (.34, 5, 4.2, 'silver'), (.14, 4, 4.4, 'shY')):
            put(sc, ((u - p) * 40 / r) ** 2 + ((w - q) / r) ** 2 + ((z - 9) / (r * 1.15)) ** 2 < 1, m)
    if sail:
        put(sc, (abs(u * 40) < 1.3) & (abs(w) < 1.3) & (z > 4) & (z < 62), 'oakD')
        b = np.deg2rad(88); dx, dy = (X - cx) / k, (Y - cy) / k            # 帆桁转过一点，帆面朝着看的人
        s, n = dx * np.cos(b) + dy * np.sin(b), dx * np.sin(b) - dy * np.cos(b)
        t = np.clip((z - 20) / 38, 0, 1); wide = 21 - 2.5 * t; belly = 8 * np.sin(np.pi * np.clip(t, 0, 1)) ** .8 * (1 - (s / 26) ** 2) + 1.5
        cloth = (abs(s) < wide) & (z > 20 + 2.5 * (1 - (s / 22) ** 2)) & (z < 58) & (abs(n - belly) < 1.5)
        put(sc, cloth, 'sail'); put(sc, cloth & ((s + 21) % 14 < 7), 'dye')
        put(sc, (abs(s) < 23) & (abs(z - 58.6) < 1.5) & (abs(n - 1.5) < 1.5), 'oakD')


def scene(kind):
    sc = f.Scene('viking', 31); scale = 1.62
    if kind in ('ship', 'laden'): hull(sc, C, C, -22, 41, loot=kind == 'laden', oars=kind == 'ship')
    if kind == 'camp':
        scale = 1.9; sc.ground(14, 86, 'earth', 3.2)
        d = np.maximum(abs(sc.x - C), abs(sc.y - C)); k = (np.arange(N) % 5 < 3)
        ring = (d < 34) & (d > 31) & ~((sc.y > 78) & (abs(sc.x - 50) < 9))
        sc.pile(np.where(ring, 9, 0), 0, 'wood'); sc.pile(np.where(ring & (np.where(abs(sc.x - C) > abs(sc.y - C), k[None, :], k[:, None])), 2.6, 0), 9, 'woodD')
        for x0, x1, y0, y1 in ((22, 34, 24, 58), (42, 76, 22, 34), (60, 76, 44, 72)): sc.house(x0, x1, y0, y1, 6, 2, True)
        sc.box(47, 51, 58, 62, 2, 4, 'dark'); sc.cone(49, 60, 2.4, 4, 5, 'flame')
        sc.box(43.6, 46, 43.6, 46, 2, 50, 'woodD')
        put(sc, (abs(Y - 44.8) < 1.3) & (X > 46) & (X < 62) & (Z > 36 + (X - 46) * .16) & (Z < 49 - (X - 46) * .16), 'dye')
        hull(sc, 38, 91, 0, 21, 1, sail=False, oars=False)                  # 拖上滩的船
    if kind == 'smoke':                                                    # 浓烟斜着散开，越高越淡(见 main)
        scale = 2.1; rng = np.random.default_rng(8)
        for i in range(26):
            t = (i / 25) ** 1.1; r = (4.5 + 5.5 * t) * rng.uniform(.75, 1.15); x, y, zc = C + 17 * t + rng.normal(0, 2 + 4 * t), C - 17 * t + rng.normal(0, 2 + 4 * t), 24 + 50 * t
            put(sc, (X - x) ** 2 + (Y - y) ** 2 + (Z - zc) ** 2 < r * r, 'smokeL' if rng.random() < .35 else 'smoke')
    if kind == 'fire':
        scale = 2.1
        # 烧塌的屋架，火舌从里头往上蹿
        for x, y in ((38, 38), (38, 62), (62, 38), (62, 62)): sc.box(x - 1.6, x + 1.6, y - 1.6, y + 1.6, 0, 15, 'oakD')
        sc.box(37, 63, 61, 64, 11, 14, 'oakD'); sc.box(61, 64, 37, 63, 9, 12, 'oakD')
        def tongue(x, y, r, high, m):
            t = np.clip(Z / high, 0, 1); bend = 4.5 * t * np.sin(t * 5 + x)
            put(sc, (np.hypot(X - x - bend, Y - y + bend) < r * np.clip(1 - t, 0, 1) ** .9 * (.8 + .5 * np.sin(np.pi * t))) & (Z < high) & (sc.v == 0), m)
        for x, y, r, h in ((57, 57, 4.4, 17), (66, 48, 3.2, 12), (48, 66, 3.2, 12)): tongue(x, y, r, h, 'core')
        for x, y, r, h in ((52, 52, 6.6, 34), (62, 43, 4.6, 24), (43, 62, 4.6, 22)): tongue(x, y, r, h, 'flame')
        for x, y, r, h in ((46, 46, 8, 50), (57, 37, 5.4, 36), (37, 57, 5.4, 34)): tongue(x, y, r, h, 'ember')
    if kind == 'coins':
        scale = 2.3
        for x, y, n in ((60, 34, 5), (72, 48, 3), (52, 66, 4), (66, 64, 2)):
            for i in range(n): sc.tube(x + (i % 2) * 1.2, y - (i % 3) * .8, 8.4, i * 4, i * 4 + 3, 'silver' if n == 3 else 'brass'); sc.tube(x, y, 7.4, i * 4 + 3, i * 4 + 4, 'dark')
            sc.tube(x, y, 8.2, n * 4 - 1, n * 4, 'silver' if n == 3 else 'brass')
        put(sc, ((X - 38) / 16) ** 2 + ((Y - 44) / 16) ** 2 + ((Z - 13) / 15) ** 2 < 1, 'leather'); sc.tube(38, 44, 5, 24, 30, 'leather'); sc.tube(38, 44, 6, 26, 28, 'shR'); sc.cone(38, 44, 9, 30, -6, 'leather'); sc.tube(38, 44, 8, 30, 33, 'leather')
    return sc.v, scale


def shot(job):
    kind, scale, blue = job; v, base = scene(kind)
    if blue: f.MATS[f.INDEX['dye']] = (np.array((20, 20, 230), float), 'none')
    small, cover, low = f.shoot(v, base)
    return small, cover, low


def main():
    kinds = ('ship', 'laden', 'camp', 'fire', 'smoke', 'coins')
    jobs = [(k, 0, False) for k in kinds] + [(k, 0, True) for k in ('ship', 'camp')]
    with ProcessPoolExecutor(6) as pool: shots = dict(zip([(j[0], j[2]) for j in jobs], pool.map(shot, jobs)))
    def cell(img, like):
        ys, xs = np.nonzero(like[..., 3] > (60 if like is done['fire'] else 200)); out = np.zeros((H, W, 4), np.uint8)
        dy, dx = int(round((H - (ys.min() + ys.max() + 1)) / 2)), int(round((W - (xs.min() + xs.max() + 1)) / 2))
        big = np.zeros((img.shape[0] + 2 * H, img.shape[1] + 2 * W, 4), np.uint8); big[H:-H, W:-W] = img
        return big[H - dy:2 * H - dy, W - dx:2 * W - dx]
    done = {k: f.finish(*shots[k, False]) for k in kinds}
    # 火自己发亮；烟不描边，往上渐渐透开
    fire, (small, cover, _) = done['fire'], shots['smoke', False]
    hot = (fire[..., 3] == 255) & (fire[..., 0].astype(int) - fire[..., 2] > 60); fire[hot, :3] = np.clip(fire[hot, :3] * 1.22 + (14, 8, 0), 0, 255)
    rows = np.nonzero((cover > .5).any(1))[0]; fade = np.clip((np.arange(cover.shape[0]) - rows[0]) / (rows[-1] - rows[0]), 0, 1)[:, None]
    back = np.dstack([np.round(np.clip(small * 1.05, 24, 150) / 9) * 9, np.round((cover > .5) * (70 + 165 * fade) / 15) * 15]).clip(0, 255).astype(np.uint8)
    done['fire'] = np.array(Image.alpha_composite(Image.fromarray(back, 'RGBA'), Image.fromarray(fire, 'RGBA')))
    def cloth(kind):
        a, b = shots[kind, False][0], shots[kind, True][0]; full = done[kind]
        hit = (b[..., 2] - b[..., 0] > (a[..., 2] - a[..., 0]) + 40) & (full[..., 3] == 255)
        light = np.clip(full[..., :3].mean(-1) / max(1, np.percentile(full[hit][:, :3].mean(-1), 85)), .3, 1) * 255
        out = np.zeros_like(full); out[hit, :3] = light[hit][:, None]; out[hit, 3] = 255; return cell(out, full)
    cells = [cell(done['ship'], done['ship']), cloth('ship'), cell(done['laden'], done['ship']), cell(done['camp'], done['camp']), cloth('camp'), cell(done['fire'], done['fire']), cell(done['coins'], done['coins'])]
    sheet = Image.fromarray(np.concatenate(cells, 1), 'RGBA')
    if '--preview' in sys.argv:
        z = 5; show = Image.new('RGBA', (W * 5, H * 2), (62, 96, 120, 255)); show.paste((98, 112, 84, 255), (W * 2, 0, W * 5, H * 2))
        for r, tint in enumerate(((92, 84, 160), (150, 50, 44))):
            for i, (a, b) in enumerate(((0, 1), (2, 1), (3, 4), (5, None), (6, None))):
                show.alpha_composite(sheet.crop((a * W, 0, a * W + W, H)), (i * W, r * H))
                if b is not None:
                    q = np.array(sheet.crop((b * W, 0, b * W + W, H))).astype(float); q[..., :3] *= np.array(tint) / 255; show.alpha_composite(Image.fromarray(q.astype(np.uint8), 'RGBA'), (i * W, r * H))
        show.resize((W * 5 * z, H * 2 * z), 0).save(sys.argv[sys.argv.index('--preview') + 1])
    else: sheet.save(OUT)
    for i in range(7): print(i, sheet.crop((i * W, 0, i * W + W, H)).getchannel('A').point(lambda a: a if a > 200 else 0).getbbox())


if __name__ == '__main__': main()
