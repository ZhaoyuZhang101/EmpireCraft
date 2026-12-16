"""会动的外壳图标：在 ui/shell 的成品上动部件，一张图标出一条横排帧(每帧 28×28)。
静止时仍用原图，动起来才播这条；像素、配色与原图一致，不重画。
用法：python Tools/IconForge/anim_forge.py  → GameResources/ui/shell/anim/<名>.png，并改写 Scripts/UI/Shell/IconReel.cs 里的速度表
      加一个输出目录则只导出到那里，另附 anim.json(每张的帧数、每秒几帧)，做参考稿用
三种动法：① 挪成品像素(旗、穗、秤) ② 器物按部件重出(齿轮、水轮、毛笔) ③ 叠烟、火星、反光。"""
import json, math, pathlib, re, sys
import numpy as np
from PIL import Image
HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import imperial_forge as jf, object_forge as of
SHELL = HERE.parent.parent / 'GameResources/ui/shell'
P, TAU = 28, 2 * math.pi
EDGES = ((0, 0, 0), (18, 14, 12))
ANIMS = {}


def anim(*names, n=8, fps=8):
    def add(fn):
        for name in names: ANIMS[name] = (fn, n, fps)
        return fn
    return add


class Icon:
    """拆掉描边和投影的图标，挪完再描回去"""
    def __init__(self, name):
        self.name = name
        self.base = np.asarray(Image.open(SHELL / f'{name}.png').convert('RGBA')).copy()
        solid = self.base[..., 3] == 255
        self.shadow = bool((self.base[..., 3] == 80).any())
        dark = solid & np.any([np.all(self.base[..., :3] == e, axis=-1) for e in EDGES], axis=0)
        self.edge = EDGES[0] if self.shadow else EDGES[1]
        pad = np.pad(~solid, 1, constant_values=True)
        rim = pad[:-2, 1:-1] | pad[2:, 1:-1] | pad[1:-1, :-2] | pad[1:-1, 2:]
        self.body = self.base.copy()
        self.body[~solid | (dark & rim)] = 0

    def finish(self, body, fx=()):
        out = body.copy(); fill = out[..., 3] > 0
        pad = np.pad(fill, 1)
        near = pad[:-2, 1:-1] | pad[2:, 1:-1] | pad[1:-1, :-2] | pad[1:-1, 2:]
        out[near & ~fill] = (*self.edge, 255)
        if self.shadow:
            full = out[..., 3] > 0; fall = np.zeros_like(full); fall[1:, 1:] = full[:-1, :-1]
            out[fall & ~full] = (0, 0, 0, 80)
        return put(out, fx)


def put(img, fx):
    """叠几粒像素：(x, y, 颜色[, 只压在空处])"""
    for x, y, color, *under in fx:
        x, y = int(round(x)), int(round(y))
        if 0 <= x < P and 0 <= y < P and not (under and under[0] and img[y, x, 3] == 255): img[y, x] = (*color[:3], color[3] if len(color) > 3 else 255)
    return img


def box(x0, y0, x1, y1):
    m = np.zeros((P, P), bool); m[y0:y1 + 1, x0:x1 + 1] = True
    return m


def shift(body, mask, move):
    """把 mask 里的像素按 move(x, y) -> (dx, dy) 挪开，原处留空"""
    out = body.copy(); out[mask] = 0
    for y in range(P):
        for x in range(P):
            if not mask[y, x] or body[y, x, 3] == 0: continue
            dx, dy = move(x, y); u, v = x + int(round(dx)), y + int(round(dy))
            if 0 <= u < P and 0 <= v < P: out[v, u] = body[y, x]
    return out


def light(body, mask, gain, tint=(255, 236, 180)):
    out = body.copy(); m = mask & (body[..., 3] > 0)
    rgb = out[..., :3].astype(float); t = np.asarray(tint, float)
    out[..., :3][m] = np.clip(rgb[m] * (1 + min(gain, 0)) + (t - rgb[m]) * max(gain, 0), 0, 255).astype(np.uint8)
    return out


# ───────── 按部件重出 ─────────
LAYERS = {}


def layers(name):
    """器物画法每次 over 叠一层，拦下来就得到各部件"""
    if name not in LAYERS:
        got, old = [], (jf.over, of.over)
        jf.over = of.over = lambda dst, src: got.append(np.array(src, np.float32))
        try: getattr(jf, 'obj_' + name)(jf.canvas())
        finally: jf.over, of.over = old
        LAYERS[name] = got
    return LAYERS[name]


def build(parts):
    img = jf.canvas()
    for part in parts:
        if part is not None: of.over(img, part)
    return np.asarray(jf.pixelize(img, colors=160).convert('RGBA')).copy()


def turn(layer, deg=0., cx=128, cy=128, dx=0, dy=0):
    pil = Image.fromarray(np.clip(layer, 0, 255).astype(np.uint8), 'RGBA')
    return np.asarray(pil.rotate(deg, Image.BICUBIC, center=(cx, cy), translate=(dx, dy)), np.float32)


def redraw(icon, change):
    """change: 部件号 → 新的层。只有真变了的格子才换，颜色归到原图已有的颜色上，别处一个像素不动"""
    parts = layers(icon.name)
    rest = build(parts); now = build([change.get(i, p) for i, p in enumerate(parts)])
    out = icon.base.copy(); moved = np.abs(rest.astype(int) - now).sum(-1) > 36
    tones = np.unique(icon.base[(icon.base[..., 3] == 255)][:, :3], axis=0).astype(int)
    for y, x in zip(*np.nonzero(moved)):
        pixel = now[y, x]
        if pixel[3] == 255: pixel = (*tones[np.abs(tones - pixel[:3].astype(int)).sum(1).argmin()], 255)
        out[y, x] = pixel
    return out


# ───────── 旗 ─────────
def wave(body, t, mask, root, reach, sign=1, size=1.3):
    def move(x, y):
        far = max(0., (x - root) * sign)
        return 0, size * min(1, far / (reach * 0.45)) * math.sin(TAU * (t - far / (reach * 1.15)))
    return shift(body, mask, move)


@anim('flag', 'whiteflag')
def a_flag(i, t): return i.finish(wave(i.body, t, box(9, 2, 23, 15), 8, 13))
@anim('heat_flag')
def a_heat(i, t): return i.finish(wave(i.body, t, box(8, 2, 26, 17), 7, 17))
@anim('banners')
def a_banners(i, t): return i.finish(wave(i.body, t, box(0, 6, 15, 15) & ~box(8, 0, 9, 27), 16, 11, -1))
@anim('tower', fps=7)
def a_tower(i, t): return i.finish(wave(i.body, t, box(14, 0, 19, 6), 12, 4, 1, 1.0))
@anim('base', fps=7)
def a_base(i, t): return i.finish(wave(i.body, t, box(16, 1, 22, 5), 14, 7, 1, 1.0))


# ───────── 火、烟、光 ─────────
def smoke(t, x, y, drift, rise, count=3, color=(176, 172, 162)):
    fx = []
    for k in range(count):
        p = (t + k / count) % 1; a = int(230 * (1 - p) ** 0.8)
        cx, cy = x + drift * p + 0.6 * math.sin(TAU * (p + k / 3)), y - rise * p
        fx += [(cx, cy, (*color, a), True)]
        if p > 0.2: fx += [(cx + 1, cy, (*color, int(a * .8)), True), (cx, cy - 1, (*color, int(a * .7)), True)]
        if p > 0.55: fx += [(cx + 1, cy - 1, (*color, int(a * .6)), True)]
    return fx


@anim('fire', fps=9)
def a_fire(i, t):
    def move(x, y): return (1.7 * max(0, (19 - y) / 17) * math.sin(TAU * (t + y / 13)), 0)
    core = np.all(i.body[..., :3] == (240, 180, 70), axis=-1); red = (206, 72, 38)
    shell = i.body.copy(); shell[core, :3] = red
    out = shift(shell, np.ones((P, P), bool), move)
    inner = shift(np.where(core[..., None], i.body, 0).astype(np.uint8), core, lambda x, y: (1.5 * max(0, (21 - y) / 12) * math.sin(TAU * (t + y / 13 - .15)), 1 if math.sin(TAU * t * 2) > .3 and y < 20 else 0))
    out = np.where(((inner[..., 3] > 0) & (out[..., 3] > 0))[..., None], inner, out)
    p = (t * 2) % 1
    return i.finish(out, [(20 + p * 2, 8 - 6 * p, (240, 180, 70), True), (7 - p, 9 - 5 * ((t * 2 + .5) % 1), (226, 110, 50), True)])


@anim('rocket', fps=12)
def a_rocket(i, t):
    k = int(t * 8); body = i.body.copy(); body[22:] = 0
    body = shift(body, np.ones((P, P), bool), lambda x, y: (0, -1 if k % 4 in (1, 2) else 0)); top = 21 if k % 4 in (1, 2) else 22
    size = (5, 6, 4, 6, 5, 6, 4, 5)[k]
    for r in range(size):
        half = max(0, 3 - r * 3 // (size - 1))
        for x in range(14 - half, 15 + half):
            if top + r < 27: body[top + r, x] = ((252, 226, 140) if abs(x - 14) < half - 1 and r < 3 else (236, 160, 60) if r < size - 2 else (206, 84, 38)) + (255,)
    return i.finish(body)


@anim('plane', fps=6)
def a_plane(i, t):
    dy = (0, 0, -1, -1, -1, -1, 0, 0)[int(t * 8)]; body = shift(i.body, np.ones((P, P), bool), lambda x, y: (0, dy)); on = int(t * 8) in (0, 1, 4)
    fx = [(3, 19 + dy, (226, 70, 50)), (25, 19 + dy, (120, 220, 120))] if on else []
    for x in (11, 17): fx += [(x, 25 + dy + (int(t * 8) + s) % 3, (214, 222, 224, 170), True) for s in (0, 1)]
    return i.finish(body, fx)


@anim('tank', fps=10)
def a_tank(i, t):
    k = int(t * 8); body = i.body.copy(); hub = np.all(body[..., :3] == (130, 130, 110), axis=-1) & (body[..., 3] > 0)
    body[hub, :3] = (60, 62, 50)
    for x in range(4, 24):
        if (x - 5 + k) % 4 < 2: body[18:21, x] = (130, 130, 110, 255)
    back = {4: 2, 5: 2, 6: 1}.get(k, 0); gun = box(19, 9, 27, 12) & (body[..., 3] > 0)
    if back: body = shift(body, gun, lambda x, y: (-back if x - back >= 19 else 0, 0))
    out = i.finish(body)
    if k == 4: out = put(out, [(26, 10, (255, 240, 170)), (27, 10, (250, 190, 80)), (27, 9, (236, 130, 50)), (27, 11, (236, 130, 50)), (26, 9, (250, 190, 80)), (26, 12, (236, 130, 50))])
    return out


@anim('phone', n=12, fps=14)
def a_phone(i, t):
    k = int(t * 12); ring = k < 7; body = i.body
    if ring: body = shift(body, box(0, 4, 27, 11), lambda x, y: ((-1, 0, 1, 0)[k % 4], -1))
    fx = [(x, y, (240, 214, 150), True) for x, y in ((2, 3), (1, 2), (25, 3), (26, 2))] if ring and k % 2 else []
    out = i.finish(body, fx)
    if ring: out[11, 9:19] = (18, 14, 12, 255)
    return out


LAND = ('..........................................', '....#####.........######...####.......##..', '...########.....##############.##....###..', '...#######......#####################.....',
        '....#####........##.##################....', '.....###.........###..############.##.....', '......##........######..#####..####.......', '.......####.....######....##....##........', '........#####....#####.....##...####......',
        '........######....####......##..######....', '.........####.....###..........#######....', '.........###.......##...........##..##....', '..........#........................#..#...', '......#######....########...########......')


@anim('globe', n=14, fps=7)
def a_globe(i, t):
    body = i.body.copy(); c, r = 13.5, 10.9; deep = np.all(i.body[..., :3] < (50, 80, 105), axis=-1)
    for y in range(P):
        for x in range(P):
            if body[y, x, 3] == 0: continue
            v = max(-1, min(1, (y - c) / r)); w = math.sqrt(max(1e-3, 1 - v * v)); u = max(-1, min(1, (x - c) / (r * w)))
            lon = int((math.asin(u) / math.pi * 21 - t * 42) % 42); lat = int(min(13, (math.asin(v) / math.pi + .5) * 14))
            tone = np.array((106, 140, 76) if LAND[lat][lon] == '#' else (54, 96, 128), float)
            if deep[y, x] or u > .86: tone *= .78
            body[y, x, :3] = tone
    return i.finish(body)


@anim('eye', n=16, fps=8)
def a_eye(i, t):
    k = int(t * 16); look = (0, 0, -2, -3, -3, -3, -2, 0, 2, 3, 3, 3, 2, 0, 0, 0)[k]; lid = {14: 3, 15: 1}.get(k)
    white = (222, 214, 194); body = i.body.copy(); iris = box(8, 8, 20, 20) & (np.abs(body[..., :3].astype(int) - white).sum(-1) > 20) & (body[..., 3] > 0)
    body[iris, :3] = white
    for y, x in zip(*np.nonzero(iris)):
        if body[y, x + look, 3]: body[y, x + look] = i.body[y, x]
    if lid is not None: body[[y for y in range(P) if abs(y - 14) > lid]] = 0
    return i.finish(body)


@anim('hands', fps=8)
def a_hands(i, t): return i.finish(shift(i.body, np.ones((P, P), bool), lambda x, y: (0, (0, -1, -2, -1, 0, 1, 1, 0)[int(t * 8)] * (1 if 8 < x < 20 else .6))))


@anim('atom', fps=7)
def a_atom(i, t):
    body = i.body
    for y in range(P): body = light(body, box(0, y, 27, y), .3 * max(0, math.sin(TAU * (t + y / 16))), (255, 240, 190))
    return i.finish(body)


@anim('factory', fps=7)
def a_factory(i, t):
    gear = len(layers('factory')) - 1
    return put(redraw(i, {gear: turn(layers('factory')[gear], -45 * t, 186, 176)}), smoke(t, 16, 3, 5, 3) + smoke(t + .4, 20, 5, 6, 5))


@anim('furnace', fps=8)
def a_furnace(i, t):
    body = light(i.body, box(9, 3, 16, 5), .35 + .4 * (.5 + .5 * math.sin(TAU * 2 * t)), (255, 150, 50))
    for y in range(13, 22): body = light(body, box(16, y, 25, y), .75 * max(0, math.cos(TAU * (t - (y - 13) / 9))) ** 2, (255, 190, 80))
    return i.finish(body, [(11 + k * 2 + math.sin(TAU * (t + k / 3)), 3 - 4 * ((t + k / 3) % 1), (250, 170 - 40 * k, 60), True) for k in range(3)])


@anim('locomotive', fps=10)
def a_loco(i, t):
    k = int(t * 8); out = i.finish(shift(i.body, box(0, 0, 27, 15), lambda x, y: (0, 0)), smoke(t, 6, 3, 10, 3, 4))
    for x in (6, 12, 18):
        out[17:20, x - 1:x + 2] = np.where(out[17:20, x - 1:x + 2, 3:] == 255, (20, 18, 16, 255), out[17:20, x - 1:x + 2])
        a = TAU * t; out = put(out, [(x + .3, 18, (120, 98, 66)), (x + 1.2 * math.cos(a), 18 - 1.2 * math.sin(a), (214, 178, 108))])
    for x in range(1, 25):
        if i.body[22, x, 3] and (x - k) % 4 == 0: out[22, x, :3] = (70, 72, 74)
    return out


@anim('flask', fps=6)
def a_flask(i, t):
    body = light(i.body, box(8, 16, 18, 18), .12 * math.sin(TAU * t), (150, 220, 180))
    fx = [(x, 21 - 5 * ((t + o) % 1), (176, 222, 190)) for x, o in ((10, 0), (13, .4), (16, .7))]
    return i.finish(body, fx + smoke(t, 12, 2, 3, 3, 2, (190, 206, 190)))


@anim('bulb', fps=8)
def a_bulb(i, t):
    glow = .5 + .5 * math.sin(TAU * t); body = light(i.body, box(5, 1, 20, 15), .1 + .42 * glow, (255, 232, 140))
    far = 1 if glow > .6 else 0
    return i.finish(body, [(x, y, (250, 220, 130, int(90 + 165 * glow)), True) for x, y in ((4 - far, 3 - far), (3 - far, 9), (21 + far, 3 - far), (22 + far, 9), (4 - far, 15 + far), (21 + far, 15 + far))] if glow > .25 else ())


@anim('sun', fps=7)
def a_sun(i, t):
    body = i.body
    for y in range(0, 17):
        for x in range(P):
            r, a = math.hypot(x - 13.5, y - 15.6), math.atan2(15.6 - y, x - 13.5)
            if r > 7: body = light(body, box(x, y, x, y), .55 * max(0, math.sin(TAU * t - r * .55)), (255, 214, 130))
    return i.finish(light(body, box(6, 7, 19, 15), .12 + .12 * math.sin(TAU * t), (230, 70, 40)))


# ───────── 车轮与工具 ─────────
@anim('water_wheel', fps=8)
def a_wheel(i, t): return redraw(i, {0: turn(layers('water_wheel')[0], -45 * t, 108, 108)})
@anim('loom', fps=8)
def a_loom(i, t):
    out = redraw(i, {0: turn(layers('loom')[0], -36 * t, 128, 108)}); k = int(t * 8)
    for x in range(5, 24):
        if (x - k) % 8 < 2: out = light(out, box(x, 19, x, 20), .25, (255, 120, 90))
    return out
@anim('sailboat', fps=6)
def a_boat(i, t):
    s = math.sin(TAU * t); body = shift(i.body, box(0, 0, 27, 24), lambda x, y: (1.5 * s * (20 - y) / 17, 0)); k = int(t * 8)
    out = i.finish(body)
    return put(out, [(x, 24 + (1 if (x + k) % 8 in (0, 1, 2) else 0), (118, 158, 172) if (x + k) % 8 != 4 else (206, 222, 222)) for x in range(2, 25) if (x + k) % 8 != 7])


def tip(body, t, rows, size):
    def move(x, y):
        far = x - 13
        return 0, 0 if abs(far) < 2 else size * math.sin(TAU * t) * math.copysign(min(1, abs(far) / 7), far)
    return shift(body, rows, move)


@anim('market', 'sentencing', n=12, fps=8)
def a_scale(i, t): return i.finish(tip(i.body, t, box(0, 5, 27, 18), 1.6))
@anim('brush', n=12, fps=10)
def a_brush(i, t):
    s = math.sin(TAU * t); move = dict(dx=14 * s, dy=-10 * abs(math.cos(TAU * t)))
    return redraw(i, {k: turn(layers('brush')[k], 5 * s, 130, 200, **move) for k in (2, 3, 4)})
@anim('calligraphy', n=12, fps=10)
def a_calli(i, t):
    n = len(layers('calligraphy')); s = math.sin(TAU * t)
    return redraw(i, {k: turn(layers('calligraphy')[k], 6 * s, 194, 120, dx=-14 + 14 * math.cos(TAU * t), dy=12 * s) for k in range(n - 3, n)})
@anim('party_affairs', n=12, fps=9)
def a_ballot(i, t):
    paper = box(6, 0, 16, 7); k = (0, 0, 1, 2, 3, 4, 5, 6, 6, 4, 2, 1)[int(t * 12)]
    body = i.body.copy(); src = np.where((paper & (body[..., 3] > 0) & (body[..., :3].astype(int).sum(-1) > 300))[..., None], body, 0).astype(np.uint8)
    body[src[..., 3] > 0] = 0
    for y, x in zip(*np.nonzero(src[..., 3])):
        if y + k < 8: body[y + k, x] = src[y, x]
    return i.finish(body)


@anim('open_book', n=14, fps=10)
def a_page(i, t):
    out = i.finish(i.body); p = t * 14 / 10
    if p >= 1: return out
    a = math.pi * p; reach, up = 10 * math.cos(a), 3 * math.sin(a); steps = max(1, int(round(abs(reach))))
    for s in range(steps + 1):
        f = s / steps; x = int(round(13 + reach * f)); y0 = 9 - f * 2 - up * f; y1 = 20 - f * 2 - up * f
        for y in range(int(round(y0)), int(round(y1)) + 1):
            edge = s == steps or y in (int(round(y0)), int(round(y1)))
            if 0 <= y < P: out[y, x] = ((70, 56, 40) if edge else (226, 214, 182) if reach > 0 else (200, 186, 152)) + (255,)
    return out


# ───────── 摇摆 ─────────
def sway(body, t, pivot, size, span):
    return shift(body, np.ones((P, P), bool), lambda x, y: (size * math.sin(TAU * t) * (y - pivot) / span, 0))


@anim('token', fps=7)
def a_token(i, t): return i.finish(sway(i.body, t, 2, 2.4, 24))
@anim('anchor', fps=6)
def a_anchor(i, t): return i.finish(sway(i.body, t, 4, 1.9, 19))
@anim('wheat', fps=6)
def a_wheat(i, t): return i.finish(sway(i.body, t, 22, 2.4, 20))
@anim('envoy', fps=8)
def a_envoy(i, t):
    tassel = box(0, 5, 27, 18) & ~box(13, 0, 14, 27)
    return i.finish(shift(i.body, tassel, lambda x, y: (1.2 * math.sin(TAU * (t - y / 14)), 0)))
@anim('minister', fps=9)
def a_wings(i, t): return i.finish(shift(i.body, box(0, 8, 6, 14) | box(21, 8, 27, 14), lambda x, y: (0, 1.5 * math.sin(TAU * t) * min(1, (abs(x - 13.5) - 6) / 5))))
@anim('crown', fps=7)
def a_beads(i, t): return i.finish(shift(i.body, box(5, 10, 21, 14), lambda x, y: (1.2 * math.sin(TAU * t) * (y - 9) / 5, 0)))


# ───────── 远播、香烟、反光 ─────────
def rings(i, t, cx, cy, radii, top):
    body = i.body
    for k, (a, b) in enumerate(radii):
        m = np.array([[a <= math.hypot(x - cx, y - cy) < b and y < top for x in range(P)] for y in range(P)])
        g = math.sin(TAU * (t - k / (len(radii) + 1))); body = light(body, m, .62 * g if g > 0 else .35 * g, (255, 222, 150))
    return i.finish(body)


@anim('edification', fps=7)
def a_edify(i, t): return rings(i, t, 13.2, 15.6, ((4, 6.6), (6.6, 9.8), (9.8, 14)), 14)
@anim('governance', fps=7)
def a_govern(i, t): return rings(i, t, 13, 13, ((7.4, 9.6), (9.6, 13)), 28)
@anim('ding', fps=6)
def a_ding(i, t): return i.finish(i.body, smoke(t, 12, 7, 2, 7, 4, (206, 202, 190)))
@anim('houses', fps=6)
def a_houses(i, t): return i.finish(i.body, smoke(t, 19, 6, 4, 6, 3))
@anim('broken_chain', n=10, fps=10)
def a_break(i, t):
    p = t * 10 / 5; out = i.finish(i.body)
    return put(out, [(14 + dx * p, 13 + dy * p, (255, int(220 - 120 * p), 90)) for dx, dy in ((6, -5), (-4, 6), (7, 1), (-1, -7), (-6, 2))]) if p < 1 else out


@anim('cash_coins', 'ingots', 'sword', 'swords', 'shield', 'helmet', 'lock', 'keys', 'seal', 'imperial_seal', 'axe', 'military', 'money_bag', 'phoenix', 'rifle_shells', 'cocoons', n=14, fps=14)
def a_glint(i, t):
    """一道斜光从左上扫到右下，扫完歇着"""
    at = -4 + t * 14 / 10 * 62; yx = np.indices((P, P)).sum(0); lit = i.body[..., :3].astype(int).sum(-1) > 150
    return i.finish(light(light(i.body, (np.abs(yx - at) <= 2.5) & lit, .32, (255, 250, 228)), (np.abs(yx - at) <= 1) & lit, .6, (255, 252, 236)))


def export(folder):
    folder = pathlib.Path(folder); folder.mkdir(parents=True, exist_ok=True); info = {}
    for name, (fn, n, fps) in ANIMS.items():
        icon = Icon(name); strip = Image.new('RGBA', (P * n, P))
        frames = [fn(icon, k / n) for k in range(n)]
        if len({f.tobytes() for f in frames}) < 3: print('几乎没动', name)
        for k, f in enumerate(frames): strip.paste(Image.fromarray(f, 'RGBA'), (k * P, 0))
        strip.save(folder / f'{name}.png', optimize=True); info[name] = [n, fps]
    print(len(info), '张，', sum(f.stat().st_size for f in folder.glob('*.png')) // 1024, 'KB')
    return info


def main():
    if len(sys.argv) > 1:
        info = export(sys.argv[1]); (pathlib.Path(sys.argv[1]) / 'anim.json').write_text(json.dumps(info), encoding='utf-8'); return
    info = export(SHELL / 'anim'); code = HERE.parent.parent / 'Scripts/UI/Shell/IconReel.cs'
    text, hits = re.subn(r'(const string Rates = )"[^"]*"', r'\g<1>"' + ' '.join(f'{n}:{fps}' for n, (_, fps) in info.items()) + '"', code.read_text(encoding='utf-8'))
    assert hits == 1; code.write_text(text, encoding='utf-8', newline='\n')


if __name__ == '__main__': main()
