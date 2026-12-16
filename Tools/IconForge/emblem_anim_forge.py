"""会动的神力按钮、谋划、特质与理念徽章：物件按类给一种动作，角标再自己动一下，圆徽的底盘不动。
每一类图标出一张大图(一行一枚，一帧 28×28 横排)：GameResources/ui/shell/anim/sheets/<类>.png，行号、帧数、速度写进 Scripts/UI/Shell/IconReelSheets.cs。
只换真动了的格子，颜色归到原图已有的颜色上；静止时游戏里仍用原图。
用法：python Tools/IconForge/emblem_anim_forge.py [输出目录]   带目录则只导出到那里，另附 emblem.json(做参考稿、对拍用)
新图标先由 imperial_forge / doctrine_forge 出图，再跑这里；动作查 MOVES(按物件)，没列的走一道斜光。"""
import json, math, pathlib, sys
from concurrent.futures import ProcessPoolExecutor
import numpy as np
from PIL import Image
from scipy.ndimage import map_coordinates
HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import imperial_forge as jf, object_forge as of, doctrine_forge as df
import anim_forge as af

ROOT = HERE.parent.parent
P, S, TAU = 28, jf.S, 2 * math.pi
CELL = S / 25.0                       # 一格像素合画布多少(成品四周各留 1 格)
YY, XX = np.indices((S, S), np.float32)
FOLDERS = {'powers': 'godpowers', 'plots': 'plots', 'traits': 'actor_traits', 'tools': ''}
N, FPS = 10, 9


# ───────── 物件拆层 ─────────
def layers(obj):
    """物件往自己画布上每叠一层记一层；拼在小画布上再贴过来的照常画完，算一层"""
    main, got, real = jf.canvas(), [], of.over
    def over(dst, src):
        if dst is main: got.append(np.array(src, np.float32)); return dst
        return real(dst, src)
    held = [(m, m.over) for m in (jf, of, df)]
    for m, _ in held: m.over = over
    try: obj(main)
    finally:
        for m, old in held: m.over = old
    return got


def merge(parts):
    img = jf.canvas()
    for part in parts: of.over(img, part)
    return img


def warp(img, dx, dy=0.):
    """按每点的位移挪(dx、dy 是数或与画布同大的数组)"""
    at = [YY - dy, XX - dx]
    a = img[..., 3]
    out = np.stack([map_coordinates(img[..., k] * a, at, order=1) for k in range(3)] + [map_coordinates(a, at, order=1)], -1)
    out[..., :3] /= np.maximum(out[..., 3:], 1e-3)
    return out


def turned(img, deg, cx, cy, scale=1.):
    a = math.radians(deg); c, s = math.cos(a) / scale, math.sin(a) / scale
    x, y = XX - cx, YY - cy
    return warp(img, XX - (cx + c * x - s * y), YY - (cy + s * x + c * y))


def lit(img, gain, tint=(255, 250, 228)):
    out = img.copy(); g = np.clip(gain, 0, 1)[..., None]
    out[..., :3] += (np.asarray(tint, np.float32) - out[..., :3]) * g
    return out


# ───────── 动作：(各层, t) → 整件，或 (整件, 像素粒子) ─────────
wavy = lambda t: math.sin(TAU * t)


def glint(parts, t):
    """斜光从左上扫到右下，扫完歇一会"""
    img = merge(parts); at = -60 + t / .8 * 640; d = np.abs(XX + YY - at)
    return lit(img, np.where(d < 14, .55, np.where(d < 32, .26, 0)) * (img[..., :3].sum(-1) > 130))


def wave(root, reach, low, sign=1, size=15.):
    def go(parts, t):
        far = np.maximum(0, (XX - root) * sign) * (YY < low)
        return warp(merge(parts), 0, size * np.minimum(1, far / (reach * .45)) * np.sin(TAU * (t - far / (reach * 1.15))))
    return go


def swing(y=24, deg=9, x=128):
    """吊着的、拄着的：绕一点来回摆"""
    return lambda parts, t: turned(merge(parts), deg * wavy(t), x, y)


def lean(foot=236, size=20):
    """草木羽毛：根不动，梢头弯得多"""
    return lambda parts, t: warp(merge(parts), size * wavy(t) * (np.maximum(0, foot - YY) / foot) ** 1.5)


def spin(cx, cy, step, which=None, n=1):
    """转过一个齿距就接得上头"""
    def go(parts, t):
        pick = range(len(parts)) if which is None else [k % len(parts) for k in which]
        return merge([turned(p, step * t * n, cx, cy) if k in pick else p for k, p in enumerate(parts)])
    return go


def bob(size=12): return lambda parts, t: warp(merge(parts), 0, -size * abs(wavy(t / 2 * 2)))
def rise(size=12): return lambda parts, t: warp(merge(parts), 0, size * (math.cos(TAU * t) - 1) / 2)
def beat(cx=128, cy=128, size=.1): return lambda parts, t: turned(merge(parts), 0, cx, cy, 1 + size * max(0, wavy(t * 2)))


def scale_tip(size=16):
    def go(parts, t):
        far = XX - 128
        bend = size * wavy(t) * np.sign(far) * np.clip((np.abs(far) - 16) / 60, 0, 1) * (YY < 178) * (YY > 36)
        return warp(merge(parts), 0, bend)
    return go


def slide(which, dx=0., dy=0., deg=0., cx=128, cy=128):
    """只动几层(负数从后数)"""
    def go(parts, t):
        pick = {k % len(parts) for k in which}; s = wavy(t)
        return merge([turned(warp(p, dx * s, dy * s), deg * s, cx, cy) if k in pick else p for k, p in enumerate(parts)])
    return go


def brush(count=3, size=1.):
    """毛笔往返落笔：笔是最后叠上去的几层"""
    def go(parts, t):
        s = wavy(t); k = len(parts) - count
        return merge(parts[:k] + [turned(warp(p, 16 * s * size, -11 * abs(math.cos(TAU * t)) * size), 5 * s, 130, 200) for p in parts[k:]])
    return go


def flame(top, low, cx=128, size=15):
    def go(parts, t):
        img = merge(parts); up = np.clip((low - YY) / (low - top), 0, 1) * (YY < low)
        moved = warp(img, size * up * np.sin(TAU * (t + YY / 110)))
        return lit(moved, .28 * (.5 + .5 * math.sin(TAU * 2 * t)) * up * (np.abs(XX - cx) < 60), (255, 220, 120))
    return go


def smoke(x, y, drift, up, count=3, color=(206, 202, 190)):
    return lambda parts, t: (merge(parts), af.smoke(t, x, y, drift, up, count, color))


def sparks(x, y):
    def go(parts, t):
        p = t / .6
        return merge(parts), [(x + dx * p, y + dy * p, (255, int(220 - 120 * p), 90)) for dx, dy in ((6, -5), (-4, 6), (7, 1), (-1, -7), (-6, 2))] if p < 1 else []
    return go


def page(parts, t):
    """翻一页，翻完歇着"""
    img = merge(parts); p = t / .75
    if p >= 1: return img
    reach, up = 98 * math.cos(math.pi * p), 26 * math.sin(math.pi * p)
    if abs(reach) < 8: reach = math.copysign(8, reach or 1)
    leaf = [(128, 78), (128 + reach, 58 - up), (128 + reach, 176 - up), (128, 200)]
    return of.over(of.over(img, jf.shade(jf.poly(leaf), (70, 56, 40), bevel=1, flat=True)),
                   jf.shade(jf.poly([(128, 86), (128 + reach * .92, 68 - up), (128 + reach * .92, 166 - up), (128, 190)]), jf.PARCH, bevel=3))


def ripple(cx, cy, r0, r1, low=256, tint=(255, 222, 150)):
    """一圈圈往外亮"""
    def go(parts, t):
        img = merge(parts); r = np.hypot(XX - cx, YY - cy)
        return lit(img, .6 * np.maximum(0, np.sin(TAU * (t - (r - r0) / (r1 - r0) * .8))) * (r > r0) * (r < r1) * (YY < low), tint)
    return go


def tassel(x0, x1, y0, y1, size=13):
    """一片流苏左右晃，上沿不动"""
    return lambda parts, t: warp(merge(parts), size * wavy(t) * np.clip((YY - y0) / (y1 - y0), 0, 1) * (YY > y0) * (YY < y1 + 10) * (XX > x0) * (XX < x1))


def wings(parts, t):
    return warp(merge(parts), 0, 15 * wavy(t) * np.clip((np.abs(XX - 128) - 60) / 50, 0, 1) * (YY > 70) * (YY < 140))


def hammer(parts, t):
    """举锤、落锤，落下时迸两点火星"""
    up = (0, .5, 1, 1, .6, 0, 0, .15, 0, 0)[int(t * N) % N]
    img = merge([parts[0]] + [turned(p, 24 * up, 110, 112) for p in parts[1:]]) if len(parts) == 3 else merge(parts)
    return img, [(21, 8, (255, 224, 120)), (20, 6, (250, 180, 80)), (8, 9, (255, 224, 120))] if int(t * N) in (5, 6) else []


def arcs(parts, t):
    """声波由近及远亮起来"""
    k = len(parts) - 2; glow = (max(0, wavy(t)), max(0, wavy(t - .25)))
    return merge(parts[:k] + [lit(parts[k + i], np.full((S, S), .7 * glow[i]), (255, 236, 190)) for i in (0, 1)])


def clash(parts, t):
    """交叉的兵刃整件一顿，再走一道光"""
    return glint([turned(merge(parts), 5 * max(0, wavy(t * 2)), 128, 200)], t)


MOVES = {
    # 旗
    'flag': wave(74, 130, 165), 'whiteflag': wave(74, 130, 165), 'heat_flag': wave(64, 160, 178), 'banners': wave(150, 120, 160, -1),
    'tower': wave(122, 44, 70, size=11), 'tug': tassel(30, 226, 84, 220, 16), 'sailboat': swing(220, 6), 'canoe': swing(210, 6),
    # 秤、书、笔
    'scales': scale_tip(), 'market': glint, 'open_book': page, 'brush': brush(), 'calligraphy': brush(3, .8), 'road_paint': brush(3, .8),
    # 冠带、人
    'crown': tassel(40, 214, 88, 145, 12), 'founder': tassel(40, 214, 88, 145, 12), 'minister': wings, 'people': rise(10), 'envoy': swing(246, 5), 'hu': rise(10),
    'feather_crown': lean(150, 18), 'fur_hat': glint, 'west_crown': glint,
    # 火、烟、声
    'fire_altar': flame(16, 142), 'oil_lamp': flame(20, 120, 210), 'ding': smoke(12, 7, 2, 7, 4), 'houses': smoke(19, 6, 4, 6), 'yurt': smoke(14, 4, 3, 5),
    'pipe': smoke(21, 4, 3, 5), 'alms_bowl': swing(210, 5), 'battle_sound': arcs, 'drum': beat(128, 118, .09), 'civ_music': slide((-1, -2, -3), dy=15),
    'bell': swing(30, 9), 'anvil_hammer': hammer,
    # 远播
    'edification': ripple(128, 160, 36, 150, 140), 'governance': ripple(128, 128, 66, 132), 'sun': ripple(128, 160, 70, 150, 150, (255, 214, 130)),
    # 转
    'dharma_wheel': spin(128, 128, 45), 'taiji': spin(128, 128, 360), 'sun_stone': ripple(128, 128, 40, 112), 'astrolabe': spin(128, 132, 45, (2,)),
    'compass': glint, 'mirror': ripple(128, 128, 20, 110),
    # 草木羽毛
    'wheat': lean(), 'sheaf': lean(), 'rice': lean(), 'palm': lean(), 'maize': lean(size=14), 'flower': beat(size=.09), 'lotus': lean(220, 16), 'feather': swing(230, 8),
    'feather_fan': lean(size=18), 'peacock': lean(size=18), 'folding_fan': swing(220, 9), 'eagle_staff': lean(size=14), 'branch': swing(220, 6, 50), 'totem': glint,
    'whisk': swing(220, 8), 'parasol': swing(240, 5),
    # 挂件
    'gourd': swing(24, 9), 'rosary': swing(24, 8), 'jade_pendant': swing(24, 8), 'hammer_amulet': swing(24, 8), 'paiza': swing(24, 8), 'magatama': swing(40, 9),
    'ankh': swing(24, 7), 'lock': glint, 'bridle': slide((-1,), dx=12), 'wine': swing(230, 6),
    # 走兽
    'camel': rise(11), 'horse_head': swing(236, 5), 'wolf_head': swing(236, 5), 'elephant': rise(10), 'eagle_head': swing(236, 5), 'turtle': rise(9),
    'serpent': lambda parts, t: warp(merge(parts), 11 * np.sin(TAU * (t + YY / 200))), 'bear_paw': beat(128, 150, .08),
    # 兵
    'swords': clash, 'katanas': clash, 'scimitars': clash, 'mace': swing(226, 7, 60), 'war_club': swing(226, 7, 60), 'macuahuitl': swing(226, 6),
    'broken_chain': sparks(14, 13), 'broken_scepter': sparks(14, 13),
}
# 拼出来的物件按图标名给
COMPOSED = {
    **{k: brush() for k in ('kingdom_culture_reform', 'wild_title', 'wild_title_clear', 'realm_culture_kingdom', 'realm_culture_empire')},
    'market_layer': scale_tip(), 'iconEmpireArmy': glint, 'iconEmpireEliteArmy': glint, 'iconJuren': MOVES['branch'], 'iconGongshi': MOVES['branch'], 'iconDissoluteRuler': MOVES['branch'],
}


# ───────── 角标 ─────────
def b_move(dx=0., dy=0.): return lambda img, t: warp(img, dx * (.5 - .5 * math.cos(TAU * 2 * t)), dy * (.5 - .5 * math.cos(TAU * 2 * t)))
def b_pop(size=.2): return lambda img, t: turned(img, 0, 194, 194, 1 - size * max(0, wavy(t * 2)))
def b_rock(deg): return lambda img, t: turned(img, deg * wavy(t), 194, 194)


BADGE_MOVES = {'arrow': b_move(-15), 'back': b_move(-13), 'up': b_move(0, -14), 'down': b_move(0, -14), 'alert': b_move(0, -15), 'minus': b_move(-12), 'swap': b_rock(16),
               'lens': b_move(-13, -11), 'brush': b_move(-13, 9), 'cross': b_rock(15), 'star': b_rock(18), 'war': b_rock(12)}


# ───────── 出帧 ─────────
def still_glint(name):
    """只有成品、拆不开的(近代理念、穿越众等)：沿成品走光；两枚火炬另加火苗"""
    base = np.asarray(Image.open(ROOT / f'GameResources/ui/icons/{name}.png').convert('RGBA')).copy()
    y, x = np.indices((P, P)); fire = name.endswith(('Libertarianism', 'ReligiousDemocracy')); bright = base[..., :3].astype(int).sum(-1) > 150
    rows = (8, 15) if fire else None; out = []
    for k in range(N):
        t = k / N; img = base.copy()
        if fire:
            # 火苗按行左右偏一格，露出来的补底色
            for r in range(*rows):
                off = int(round(1.2 * (rows[1] - r) / 5 * math.sin(TAU * (t + r / 7))))
                seg = base[r, 9:19].copy(); img[r, 9:19] = np.roll(seg, off, 0)
        else:
            d = np.abs(x + y - (-4 + t / .8 * 60)); m = bright & (base[..., 3] == 255)
            for near, gain in ((2.5, .3), (1, .5)):
                w = m & (d <= near); rgb = img[..., :3].astype(float); rgb[w] += (np.array((255, 252, 232)) - rgb[w]) * gain; img[..., :3] = rgb.astype(np.uint8)
        out.append(img)
    return out


def entry():
    """图标 → 怎么拼：(物件, 缩放, 中心, 角标, 圆徽底色)"""
    out = {}
    for pid, (obj, badge) in jf.PLOTS.items(): out['plots', f'plot_{pid}'] = (obj, badge, None, pid)
    for name, (obj, badge) in jf.GODPOWERS.items(): out['powers', name] = (obj, badge, None, name)
    for name, (obj, badge) in jf.TOOLS.items(): out['tools', name] = (obj, badge, None, name)
    for name, obj in jf.TRAITS.items(): out['traits', name] = (obj, None, (jf.ef.RED, .8), name)
    for name, (obj, field) in jf.ANCIENT_IDEOLOGIES.items(): out['traits', f'ideology_{name}'] = (obj, None, (field, .72), name)
    for suffix, table in df.DOCTRINES.items():
        for name, obj in table.items(): out['traits', f'ideology_{name}_{suffix}'] = (obj, None, (df.FIELD[name], .72), name)
    return out


def frames(key):
    group, name = key
    folder = FOLDERS[group]; path = f'{folder}/{name}' if folder else name
    made = entry().get(key)
    if made is None: return still_glint(path)
    obj, badge, disc, short = made
    parts = layers(obj); kind = obj.__name__.replace('obj_', '')
    move = COMPOSED.get(short) or MOVES.get({'<lambda>': ''}.get(kind, kind)) or glint
    field = jf.canvas()
    if disc:
        of.over(field, jf.ef.shade(jf.ef.ring(124, 106), jf.ef.GOLD, bevel=9)); of.over(field, jf.ef.shade(jf.ef.disc(105), disc[0], bevel=30, gloss=.25))
    corner = None
    if badge: corner = jf.canvas(); jf.BADGES[badge](corner)
    scale, middle = (disc[1], 128) if disc else (.86, 114) if badge else (1, 128)

    def build(body, mark):
        img = field.copy(); of.over(img, jf.inset(body, scale, middle, middle) if scale != 1 else body)
        if mark is not None: of.over(img, mark)
        return np.asarray(jf.pixelize(img, colors=160).convert('RGBA')).astype(int)

    base = np.asarray(Image.open(ROOT / f'GameResources/ui/icons/{path}.png').convert('RGBA')).copy()
    rest = build(merge(parts), corner); out = []
    tones = np.unique(base[base[..., 3] == 255][:, :3], axis=0).astype(int)
    for k in range(N):
        t = k / N; got = move(parts, t); body, fx = got if isinstance(got, tuple) else (got, [])
        now = build(body, BADGE_MOVES.get(badge, b_pop())(corner, t) if badge else None)
        img = base.copy(); bright = move in (glint, clash) or kind in ('edification', 'governance', 'sun', 'sun_stone', 'mirror', 'battle_sound')
        for y, x in zip(*np.nonzero(np.abs(rest - now).sum(-1) > 40)):
            pixel = now[y, x]
            # 走光的地方要比原有的颜色亮，不归色
            if pixel[3] == 255 and not (bright and pixel[:3].sum() > rest[y, x, :3].sum()): pixel = (*tones[np.abs(tones - pixel[:3]).sum(1).argmin()], 255)
            img[y, x] = pixel
        place = lambda v: 1 + ((v - 1) * CELL * scale + middle - 128 * scale) / CELL
        # 圆徽底盘上没有空处，粒子直接画在盘面上
        out.append(af.put(img, [(place(x), place(y), c, *(under if not disc else ())) for x, y, c, *under in fx]))
    return out


def names():
    made = entry(); out = {}
    for group, folder in FOLDERS.items():
        files = sorted(f.stem for f in (ROOT / 'GameResources/ui/icons' / folder).glob('*.png')
                       if Image.open(f).size == (P, P) and (folder or (group, f.stem) in made))
        out[group] = files
    return out


def export(folder):
    folder = pathlib.Path(folder); folder.mkdir(parents=True, exist_ok=True); table = names()
    keys = [(g, n) for g, files in table.items() for n in files]
    with ProcessPoolExecutor() as pool: done = dict(zip(keys, pool.map(frames, keys, chunksize=4)))
    for group, files in table.items():
        sheet = np.zeros((P * len(files), P * N, 4), np.uint8)
        for r, name in enumerate(files):
            strip = np.concatenate(done[group, name], 1); sheet[r * P:(r + 1) * P] = strip
            if len({f.tobytes() for f in done[group, name]}) < 3: print('几乎没动', group, name)
        Image.fromarray(sheet, 'RGBA').save(folder / f'{group}.png', optimize=True)
    print(len(keys), '枚，', sum(f.stat().st_size for f in folder.glob('*.png')) // 1024, 'KB')
    return table


def main():
    if len(sys.argv) > 1:
        table = export(sys.argv[1]); (pathlib.Path(sys.argv[1]) / 'emblem.json').write_text(json.dumps(table), encoding='utf-8'); return
    table = export(ROOT / 'GameResources/ui/shell/anim/sheets')
    rows = []
    for group, files in table.items():
        rows.append(f'        new("{group}", "ui/icons/{FOLDERS[group] + "/" if FOLDERS[group] else ""}", new[]\n        {{')
        line = '           '
        for name in files:
            word = f' "{name}",'
            if len(line) + len(word) > 150: rows.append(line); line = '           '
            line += word
        rows += [line.rstrip(','), '        }),']
    text = ('namespace EmpireCraft.Scripts.UI.Shell;\n\n// 由 Tools/IconForge/emblem_anim_forge.py 生成，不要手改：ui/shell/anim/sheets/<组>.png 里一行一枚图标，行序就是这里的次序\n'
            f'internal static class IconReelSheets\n{{\n    internal const int Frames = {N}, Rate = {FPS};\n\n'
            '    internal sealed class Sheet\n    {\n        internal readonly string Name, Folder;\n        internal readonly string[] Icons;\n\n'
            '        internal Sheet(string name, string folder, string[] icons)\n        {\n            Name = name;\n            Folder = folder;\n            Icons = icons;\n        }\n    }\n\n'
            '    internal static readonly Sheet[] All =\n    {\n' + '\n'.join(rows).rstrip(',') + '\n    };\n}\n')
    (ROOT / 'Scripts/UI/Shell/IconReelSheets.cs').write_text(text, encoding='utf-8', newline='\n')


if __name__ == '__main__': main()
