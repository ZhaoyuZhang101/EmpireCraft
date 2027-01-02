# -*- coding: utf-8 -*-
"""牙帐、帐车、牛羊、营地的地图图标(见 NomadCampMarkers)：GameResources/ui/citymap/nomad_camp.png，和城标、城堡、长船同一套沙盘画法(city_marker_forge.py)。
一行十三格，每格 80×70，图形居中：0 牙帐、1 牙帐的旗、2 拔营大车、3 大车的旗、4 跟着走的小车、5 牧群、6 废营、7 空着的冬营、8 着火(取长船那张的)、9 流军、10 流军的旗、11 渡海的船、12 船上的旗。
1、3、10、12 是带明暗的灰白层，运行时染国色。车头朝右，往左走时运行时翻过来。改格子大小要同步 NomadCampMarkers.CellW/CellH。
用法：python Tools/IconForge/nomad_camp_forge.py [--preview 图]"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import city_marker_forge as f, numpy as np
from PIL import Image
from concurrent.futures import ProcessPoolExecutor
W, H = 80, 70
N, NZ, C = f.N, f.NZ, f.N / 2
MAPS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'GameResources', 'ui', 'citymap')
OUT = os.path.join(MAPS, 'nomad_camp.png')
# 着火和长船那张用同一枚；没有那张图就留着自己原来的
FIRE = (os.path.join(MAPS, 'longships.png'), 5) if os.path.exists(os.path.join(MAPS, 'longships.png')) else (OUT, 8)
for n, c, g in (('dye', (198, 186, 158), 'none'), ('feltS', (168, 156, 132), 'none'), ('trod', (104, 90, 62), 'soil'), ('trodL', (122, 104, 74), 'soil'), ('mark', (152, 134, 100), 'none'), ('rimL', (156, 112, 66), 'none'), ('ash', (66, 60, 56), 'soil'), ('stone', (124, 120, 110), 'rock'),
                ('ox', (146, 98, 60), 'none'), ('oxD', (76, 50, 34), 'none'), ('horn', (206, 194, 164), 'none'), ('wool', (208, 200, 180), 'none'), ('face', (54, 44, 38), 'none')): f.mat(n, c, g)
X, Y, Z = np.meshgrid(np.arange(N) + .5, np.arange(N) + .5, np.arange(NZ) + .5, indexing='ij')


def put(sc, mask, m): sc.v[mask] = f.INDEX[m]


# 局部坐标：u 朝 way 方向(度，-45 正对画面右边)，w 横向(正的朝看的人)
def turn(cx, cy, way):
    a = np.deg2rad(way); return (X - cx) * np.cos(a) + (Y - cy) * np.sin(a), -(X - cx) * np.sin(a) + (Y - cy) * np.cos(a)


# 毡帐：毡墙、围腰、坡顶上的压绳、天窗；royal 是牙帐，多一圈金边和金顶。门朝着看的人
def ger(sc, cx, cy, r, z=2, royal=False, way=45):
    u, w = turn(cx, cy, way); d, a = np.hypot(u, w), np.arctan2(w, u); h, t = r * .72, r * .72
    wall = (d < r) & (Z >= z) & (Z < z + h); put(sc, wall, 'felt')
    put(sc, wall & (Z > z + h * .62) & (Z < z + h * .9), 'cloth' if royal else 'oxD')
    if royal: put(sc, wall & (Z > z + h * .5) & (Z < z + h * .62), 'brass')
    top = np.clip(1 - np.clip(d / (r + 1.2), 0, 1) ** 1.35, 0, 1) * t + z + h
    roof = (d < r + 1.2) & (Z >= z + h) & (Z < top + 1.2); put(sc, roof, 'felt')
    n = 8 if royal else 6; near = abs((a + np.pi / n) % (2 * np.pi / n) - np.pi / n) * d
    put(sc, roof & (near < (1.0 if royal else .8)) & (d > r * .3), 'brass' if royal else 'feltS')
    put(sc, roof & (d > r - .3), 'cloth' if royal else 'feltS')
    put(sc, (d < r * .3) & (Z >= z + h + t * .75) & (Z < z + h + t + 2.4), 'gilt' if royal else 'woodD')
    if royal: put(sc, (d < 1.2) & (Z >= z + h + t) & (Z < z + h + t + 8), 'brass')
    put(sc, (u > r * .7) & (u < r + 1.2) & (abs(w) < r * .27) & (Z >= z) & (Z < z + h * .66), 'cloth' if royal else 'dark')
    if royal: put(sc, (u > r * .7) & (u < r + 1.6) & (abs(abs(w) - r * .3) < 1) & (Z >= z) & (Z < z + h * .7), 'brass')


# 旗杆与燕尾旗(旗面横对着看的人)
def banner(sc, cx, cy, z0, high, wide=17, tall=13):
    s, n = turn(cx, cy, -45)
    put(sc, (np.hypot(s, n) < 1.35) & (Z >= z0) & (Z < high), 'woodD'); put(sc, s ** 2 + n ** 2 + (Z - high - 1) ** 2 < 7, 'brass')
    t = np.clip(s / wide, 0, 1); mid = high - 2 - tall / 2 - 1.5 * np.sin(t * 5)
    put(sc, (s > 1) & (s < wide - 5 * (1 - abs(Z - mid) / (tall / 2))) & (abs(Z - mid) < tall / 2) & (abs(n - 1.6 * np.sin(t * 5)) < 1.3), 'dye')


# 四脚牲口：k 大小；horn 牛角，否则是马(长颈)
def beast(sc, cx, cy, way, k, m, horn=True, z=0):
    u, w = turn(cx, cy, way); u, w, q = u / k, w / k, (Z - z) / k
    for p in (-5.2, 4.6):
        for s in (-1, 1): put(sc, (abs(u - p) < 1.25) & (abs(w - s * 2.1) < 1.15) & (q >= 0) & (q < 7), 'oxD')
    put(sc, (u / 8) ** 2 + (w / 3.9) ** 2 + ((q - 9.4) / 3.9) ** 2 < 1, m)
    if horn:
        put(sc, ((u - 6) / 3.4) ** 2 + (w / 3) ** 2 + ((q - 11.6) / 3) ** 2 < 1, m)
        put(sc, ((u - 10.6) / 3.6) ** 2 + (w / 2.2) ** 2 + ((q - 9.8) / 2.3) ** 2 < 1, 'oxD')
        put(sc, (abs(u - 9.6) < 1) & (abs(w) > 1.6) & (abs(w) < 4.6) & (abs(q - 10.6 - abs(w) * .7) < 1.1), 'horn')
    else:
        t = np.clip((q - 10) / 8, 0, 1)
        put(sc, (abs(u - 6.4 - 3.4 * t) < 2.1 - .5 * t) & (abs(w) < 1.6) & (q > 9) & (q < 18), m); put(sc, ((u - 12) / 3.4) ** 2 + (w / 1.6) ** 2 + ((q - 16.4 + (u - 12) * .3) / 1.8) ** 2 < 1, m)
        put(sc, (abs(u - 4.4 - 3.4 * t) < 1) & (abs(w) < 1) & (q > 11) & (q < 19), 'dark')
    put(sc, (abs(u + 8.4) < .9) & (abs(w) < .9) & (q > 4) & (q < 11), 'oxD')


def sheep(sc, cx, cy, way, k=1.0, m='wool'):
    u, w = turn(cx, cy, way); u, w, q = u / k, w / k, Z / k
    for p in (-2.4, 2.4):
        for s in (-1, 1): put(sc, (abs(u - p) < .9) & (abs(w - s * 1.6) < .9) & (q < 3.4), 'face')
    put(sc, (u / 6) ** 2 + (w / 3.3) ** 2 + ((q - 6) / 3.2) ** 2 < 1, m); put(sc, ((u - 7) / 2.9) ** 2 + (w / 2) ** 2 + ((q - 6.6) / 2.2) ** 2 < 1, 'face')


# 帐车：(cx, cy) 车身正中；half 车半长，r 帐半宽，wheels 每边几个轮，team 几排牛
def wagon(sc, cx, cy, way, half, wide, r, wheels, royal, team, wr=6.5):
    u, w = turn(cx, cy, way)
    for p in np.linspace(-half + wr, half - wr, wheels):
        for s in (-1, 1):
            d = np.hypot(u - p, Z - wr); rim = abs(w - s * (wide + 1.6)) < 1.3; a = np.arctan2(Z - wr, u - p)
            put(sc, rim & (d < wr), 'dark'); put(sc, rim & (d < wr) & ((d > wr - 2.2) | (d < 2) | (abs(np.sin(a * 2)) < .22)), 'rimL')
        put(sc, (abs(u - p) < 1) & (abs(w) < wide + 2) & (abs(Z - wr) < 1), 'woodD')
    put(sc, (abs(u) < half) & (abs(w) < wide) & (Z >= wr + 1.5) & (Z < wr + 5), 'wood'); put(sc, (abs(u) < half) & (abs(abs(w) - wide) < 1) & (Z >= wr + 3) & (Z < wr + 6.5), 'woodD')
    ger(sc, cx, cy, r, wr + 5, royal, way + 90)
    a = np.deg2rad(way); at = lambda p, q: (cx + p * np.cos(a) - q * np.sin(a), cy + p * np.sin(a) + q * np.cos(a))
    k = 1.08 if royal else 1.0; side = 6.4 if royal else 0; far = half + 15 * k + (team - 1) * 21 * k
    put(sc, (u > half - 2) & (u < far + 5) & (abs(w) < .95) & (abs(Z - 7.5 * k - 1) < .95), 'wood')
    for i in range(team):
        p = half + 13 * k + i * 21 * k
        put(sc, (abs(u - p - 6 * k) < 1.1) & (abs(w) < side + 3) & (abs(Z - 14.5 * k) < 1.1), 'woodD')
        for s in ((-1, 1) if side else (0,)): beast(sc, *at(p, s * side), way, k, ('ox', 'oxD')[(i + (s > 0)) % 2] if royal else 'ox')
    return at


def patch(sc, r, squash=1.0, m='trod', inner='trodL', seed=0):
    rng = np.random.default_rng(seed); a = np.arctan2(sc.y - C, sc.x - C); d = np.hypot(sc.x - C, sc.y - C)
    edge = r * (1 + sum(rng.uniform(.015, .045) * np.sin(k * a + rng.uniform(0, 6)) for k in (2, 3, 5, 7)))
    sc.pile(np.where(d < edge, 1.6, 0), 0, m); sc.pile(np.where(d < edge * .74, 2, 0), 0, inner)


def hearth(sc, cx, cy, r=4.6, z=2):
    sc.tube(cx, cy, r - 1, z, z + 1, 'ash')
    for a in np.arange(7) * 2 * np.pi / 7: sc.dome(cx + r * np.cos(a), cy + r * np.sin(a), 1.9, z - .4, 'stone', tip=False)


# 站着的兵：竹笠、号衣、长枪
def soldier(sc, cx, cy, coat, k=1.0, lean=0.0):
    d = np.hypot(X - cx, Y - cy) / k; q = Z / k
    for s in (-1, 1): put(sc, (np.hypot(X - cx - s * 1.7 * k, Y - cy + s * 1.7 * k) < 1.5 * k) & (q < 9), 'oxD')
    put(sc, (d < 4.3 - .04 * q) & (q >= 8) & (q < 21), coat); put(sc, (d < 4.5) & (q >= 12.5) & (q < 14.5), 'oxD')
    put(sc, (X - cx) ** 2 + (Y - cy) ** 2 + (Z - 23.5 * k) ** 2 < (3.1 * k) ** 2, 'horn')
    put(sc, (d < np.clip(6.4 - (q - 25) * 1.25, 0, 6.4)) & (q >= 25) & (q < 30), 'rimL')
    u, n = turn(cx, cy, -45); u = u - 5.6 * k - lean * (Z - 20 * k)
    put(sc, (np.hypot(u, n) < .95) & (q < 41), 'woodD'); put(sc, (np.hypot(u, n) < np.clip((47 - q) * .42, 0, 2)) & (q >= 41) & (q < 47), 'stone')


# 平底帆船，帆是横条的篾帆
def junk(sc, cx, cy, way, half):
    u, w = turn(cx, cy, way); t = np.clip(u / half, -1, 1); beam = 11.5 * np.clip(1 - np.clip(t, 0, 1) ** 2.6 * .75 - np.clip(-t, 0, 1) ** 4 * .25, 0, 1)
    keel, sheer = 4 * abs(t) ** 3, 10 + 7 * abs(t) ** 2.4
    body = (abs(u) < half) & (abs(w) < beam * (.72 + .28 * np.clip(Z / 9, 0, 1))) & (Z >= keel) & (Z < sheer); hollow = body & (abs(w) < beam - 2) & (Z > 7)
    put(sc, body & ~hollow, 'wood'); put(sc, body & ~hollow & ((Z % 4 < 1.2) | (Z > sheer - 1.6)), 'woodD')
    put(sc, (u > -half * .86) & (u < -half * .42) & (abs(w) < beam * .8) & (Z >= 8) & (Z < 19), 'rimL'); put(sc, (u > -half * .9) & (u < -half * .38) & (abs(w) < beam * .9) & (Z >= 19) & (Z < 21), 'oxD')
    for p, high, wide in ((.06, 62, 17), (.62, 44, 11)):
        a, b = np.deg2rad(way), np.deg2rad(-40); mx, my = cx + p * half * np.cos(a), cy + p * half * np.sin(a)
        put(sc, (np.hypot(X - mx, Y - my) < 1.4) & (Z > 6) & (Z < high + 3), 'woodD')
        s, n = (X - mx) * np.cos(b) + (Y - my) * np.sin(b), -(X - mx) * np.sin(b) + (Y - my) * np.cos(b); q = (Z - 20) / (high - 20)
        sail = (q > 0) & (q < 1) & (s > -wide * .5) & (s < wide * (1.05 - .35 * q)) & (abs(n - 2.4 - 1.6 * np.sin(np.clip((s + wide * .5) / wide / 1.5, 0, 1) * np.pi)) < 1.3)
        put(sc, sail, 'dye' if p < .3 else 'feltS'); put(sc, sail & ((Z - 20) % 7 < 1.5), 'rimL')


def scene(kind):
    sc = f.Scene('nomad', 5); scale = 1.7
    if kind == 'court':
        patch(sc, 45, seed=3)
        for x, y, r in ((22, 41, 8), (41, 20, 8), (68, 18, 7.4), (18, 67, 7.4), (80, 57, 7.6), (39, 82, 7.6)): ger(sc, x, y, r)
        ger(sc, 47, 47, 18, royal=True); banner(sc, 75, 33, 2, 62, 18, 15)
        hearth(sc, 64, 73, 4)
    if kind == 'wagon':
        scale = 1.72; at = wagon(sc, 34, 62, -36, 22, 11.5, 15.5, 3, True, 2, 7.2); banner(sc, *at(20.5, -9), 10, 60, 17, 13)
    if kind == 'cart': scale = 1.72; wagon(sc, 42, 57, -36, 12.5, 7, 9.4, 2, False, 1, 6)
    if kind == 'herd':
        scale = 1.72
        for x, y, w in ((22, 50, -40), (48, 30, -55), (68, 26, -35), (43, 52, -45), (66, 48, -30), (32, 72, 130), (54, 72, -50), (76, 68, 140)): sheep(sc, x, y, w, 1.2, 'feltS' if (x + y) % 5 == 0 else 'wool')
        beast(sc, 22, 22, -45, 1.25, 'ox', False)
    if kind == 'winter':
        # 背风的石圈、几处扎过帐的圆印、冷了的火塘
        patch(sc, 34, seed=8); d, a = np.hypot(sc.x - C, sc.y - C), np.arctan2(sc.y - C, sc.x - C); rng = np.random.default_rng(4)
        for t in np.linspace(np.deg2rad(150), np.deg2rad(300), 15): sc.dome(C + 28 * np.cos(t), C + 28 * np.sin(t), rng.uniform(3, 4.2), 1, 'stone', rng.uniform(1.1, 1.7), False)
        for x, y, r in ((44, 38, 9), (66, 46, 7.5), (42, 63, 7.5)):
            q = np.hypot(sc.x - x, sc.y - y); sc.pile(np.where(abs(q - r) < 1.4, 1.6, 0), 2, 'mark'); sc.tube(x, y, r - 1.2, 1, 2, 'trod')
        hearth(sc, 60, 63, 4.4)
    if kind == 'ruin':
        # 塌了的帐：半圈栅墙、斜倒的椽子、拖在地上的毡，旁边一只散了的车轮
        patch(sc, 37, seed=11); u, w = turn(41, 43, 45); d, a = np.hypot(u, w), np.arctan2(w, u); r = 17
        put(sc, (d < r) & (Z >= 2) & (Z < 3), 'ash')
        wall = (abs(d - r) < 1.2) & (abs(a) > 1.5) & (Z >= 2) & (Z < 13 + 2 * np.sin(a * 5)); put(sc, wall & (((a * r + Z) % 7 < 2.4) | ((a * r - Z) % 7 < 2.4)), 'rimL')
        for t, high, far in ((1.7, 34, 1.0), (2.5, 38, .9), (3.5, 36, .95), (4.4, 30, 1.0)):
            for q in np.linspace(0, 1, 70): e = r * (1 - far * q); put(sc, (u - e * np.cos(t)) ** 2 + (w - e * np.sin(t)) ** 2 + (Z - 3 - (high - 3) * q) ** 2 < 2.4, 'rimL')
        q = np.clip((Z - 3) / 24, 0, 1); put(sc, (a > 1.75) & (a < 2.9) & (abs(d - r * (1 - .62 * q) - 1.2) < 1.2) & (Z < 24 + 5 * np.sin(a * 7)) & (Z > 2), 'feltS')
        sc.tube(72, 56, 8, 2, 4, 'rimL'); sc.tube(72, 56, 5.6, 2, 4, 'dark'); sc.box(65, 79, 55, 57, 2, 4.6, 'rimL'); sc.box(71, 73, 49, 63, 2, 4.6, 'rimL')
        hearth(sc, 54, 74, 4)
    if kind == 'band':
        scale = 1.72; patch(sc, 33, seed=21); banner(sc, 42, 40, 1, 72, 21, 16)
        for x, y, c in ((26, 50, 'oxD'), (62, 30, 'feltS'), (48, 66, 'feltS'), (74, 54, 'ox')): soldier(sc, x, y, c, 1.55)
    if kind == 'junk': scale = 1.8; junk(sc, 48, 52, -30, 36)
    return sc.v, scale


def shot(job):
    kind, blue = job; v, scale = scene(kind)
    if blue: f.MATS[f.INDEX['dye']] = (np.array((20, 20, 230), float), 'none')
    return f.shoot(v, scale)


def main():
    kinds = ('court', 'wagon', 'cart', 'herd', 'ruin', 'winter', 'band', 'junk'); jobs = [(k, False) for k in kinds] + [('court', True), ('wagon', True), ('band', True), ('junk', True)]
    with ProcessPoolExecutor(6) as pool: shots = dict(zip(jobs, pool.map(shot, jobs)))
    done = {k: f.finish(*shots[k, False]) for k in kinds}
    def cell(img, like):
        ys, xs = np.nonzero(like[..., 3] > 200); dy, dx = int(round((H - (ys.min() + ys.max() + 1)) / 2)), int(round((W - (xs.min() + xs.max() + 1)) / 2))
        big = np.zeros((img.shape[0] + 2 * H, img.shape[1] + 2 * W, 4), np.uint8); big[H:-H, W:-W] = img
        return big[H - dy:2 * H - dy, W - dx:2 * W - dx]
    def cloth(kind):
        a, b = shots[kind, False][0], shots[kind, True][0]; full = done[kind]
        hit = (b[..., 2] - b[..., 0] > (a[..., 2] - a[..., 0]) + 40) & (full[..., 3] == 255)
        light = np.clip(full[..., :3].mean(-1) / max(1, np.percentile(full[hit][:, :3].mean(-1), 85)), .3, 1) * 255
        out = np.zeros_like(full); out[hit, :3] = light[hit][:, None]; out[hit, 3] = 255; return cell(out, full)
    fire = np.array(Image.open(FIRE[0]).convert('RGBA'))[:, FIRE[1] * W:FIRE[1] * W + W]
    cells = [cell(done['court'], done['court']), cloth('court'), cell(done['wagon'], done['wagon']), cloth('wagon')] + [cell(done[k], done[k]) for k in ('cart', 'herd', 'ruin', 'winter')] + [fire, cell(done['band'], done['band']), cloth('band'), cell(done['junk'], done['junk']), cloth('junk')]
    sheet = Image.fromarray(np.concatenate(cells, 1), 'RGBA')
    if '--preview' in sys.argv:
        z = 4; show = Image.new('RGBA', (W * 4, H * 3), (98, 112, 84, 255))
        for i, (a, b, tint) in enumerate(((0, 1, (92, 84, 160)), (2, 3, (150, 50, 44)), (4, None, 0), (5, None, 0), (6, None, 0), (7, None, 0), (8, None, 0), (9, 10, (140, 132, 120)), (11, 12, (140, 132, 120)))):
            at = (i % 4 * W, i // 4 * H); show.alpha_composite(sheet.crop((a * W, 0, a * W + W, H)), at)
            if b is not None:
                q = np.array(sheet.crop((b * W, 0, b * W + W, H))).astype(float); q[..., :3] *= np.array(tint) / 255; show.alpha_composite(Image.fromarray(q.astype(np.uint8), 'RGBA'), at)
        show.resize((W * 4 * z, H * 3 * z), 0).save(sys.argv[sys.argv.index('--preview') + 1])
    else: sheet.save(OUT)
    for i in range(13): print(i, sheet.crop((i * W, 0, i * W + W, H)).getchannel('A').point(lambda a: a if a > 200 else 0).getbbox())


if __name__ == '__main__': main()
