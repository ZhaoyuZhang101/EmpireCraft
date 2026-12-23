"""地图上的军团、舰队兵牌与交战铭牌(参考稿 2026-12-21 用户认可)：印面、铜环照皇帝标记，正中是兵种器物，印后、印前是任务动画。

所有图都拼进一张大图 GameResources/ui/icons/corps/seal_sheet.png(一张贴图，几十块兵牌合成一两批画)，
同时改写 Scripts/UI/Components/Map/CorpsSealSheet.cs 的切图表。改了任何一格都要重跑 --write。

  · field            骨白印面，游戏里染国色(取皇帝标记那张 marker_field.png)；
  · ring_<色>        环：旧铜=平时，朱漆=进攻，石青=守城、增援，铁灰=溃退，海青=在海上，金=鼠标指着；
  · plate_<色>       铭带的九宫格小框，同一套颜色；
  · arm_<兵种>       器物(CorpsArmSystem.Arm 的小写名)；ship_0..3 是舰种(楼船、帆舰、铁甲、现代)；
  · 动画帧 56×56，印在正中 28×28(左上角 14,14)，每秒 12 帧，都按"面朝右"画，朝左走时游戏里左右翻：
    clash 双剑相击、camp 驻守的军旗、march 行军旗、retreat 败旗、lance_red/azure 进攻与增援的三角旗、recruits 新兵进印、
    dust 落尘、fire 营火、wall 城垛、siege 城垛挨箭、hull 船身与浪、waves 舰队的浪；
  · 交战铭牌：side_sword/side_shield 攻守小印的器物，duel 牌顶的双剑，gun_0..3 海战里一边的船开火(对面的翻过来用)、swell 浪，
    chevron、flare 占领条上往前推的人字与交界的火星；
  · 带 _cloth 的是染国色的那一层(旗面、军服)，同名不带的是不染的(旗杆、描边、影子)。

python Tools/IconForge/corps_seal_forge.py --preview   # 输出 corps_seal_preview.png
python Tools/IconForge/corps_seal_forge.py --write     # 写入 GameResources 与 Scripts
"""
import math
import os
import sys

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
EMPEROR = os.path.join(ROOT, "GameResources", "ui", "icons", "emperor")
SHEET = os.path.join(ROOT, "GameResources", "ui", "icons", "corps", "seal_sheet.png")
TABLE = os.path.join(ROOT, "Scripts", "UI", "Components", "Map", "CorpsSealSheet.cs")
WIDE, AT, LOOP, COLS = 56, 14, 24, 24
INK = (16, 12, 10)

PAINT = {'H': (240, 228, 196), 'B': (206, 190, 152), 'b': (140, 120, 88), 'G': (246, 214, 120), 'g': (200, 152, 62), 'd': (128, 86, 34),
         'S': (222, 228, 234), 's': (158, 168, 180), 't': (90, 98, 110), 'R': (184, 46, 36), 'r': (108, 22, 18), 'W': (158, 104, 58),
         'w': (96, 58, 32), 'K': INK, 'O': (128, 136, 82), 'o': (84, 92, 48)}

# 兵种器物，每个 16×15 格：H/B/b 骨白，G/g/d 金，S/s/t 钢，R/r 红，W/w 木，O/o 军绿，K 墨
ARMS = {
    # 步兵：红漆盾与长矛
    "infantry": ["............S...", "...........SSt..", "...........SSt..", ".gggggggg..Sst..", "gGRRRRRRdg.RRr..", "gRRRGgRRrd..W...",
                 "gRRGGggRrd..W...", "gRGGdgggrd..W...", "gRGGggdgrd..W...", "gRRGGggRrd..W...", ".gRRGgRrd...W...", ".gRRRRRrd...W...",
                 "..gRRRrd....W...", "...gRrd.....W...", "....dd......w..."],
    # 骑兵：马首，金络头、红鬃
    "cavalry": ["......R.........", ".....RRH.H......", "....RrHHHH......", "...RrHHHHHH.....", "...rHHHHKHHH....", "..RrHHHHHHHHH...",
                "..rBHHHHgHHHHH..", "..RBHHHHgBHHHHB.", "..rBHHHgBBBHKBb.", "..RBHHHg..bBBb..", "..rBHHHBg..bb...", "...BHHHHBg......",
                "...BHHHHHB......", "..gGGGGGGGd.....", "..dggggggdd....."],
    # 弓兵：弓与箭
    "archer": ["....GW..........", "....H.WW........", "....H..WW.......", "....H...WW......", "....H....W......", "....H....WW.....",
               ".RR.H....gW..S..", "rRWWHWWWWgWWSSS.", ".RR.H....gW..S..", "....H....WW.....", "....H....W......", "....H...WW......",
               "....H..WW.......", "....H.WW........", "....GW.........."],
    # 车兵：车轮
    "chariot": [".....gGGGg......", "...gGgdWdgGg....", "..gGd..W..dGg...", ".gGdW..W..WdGg..", ".gd..W.W.W..dg..", "gG....WGW....Gg.",
                "gd...GGGGG...dg.", "GWWWWGGdGGWWWWG.", "gd...GGGGG...dg.", "gG....WGW....Gg.", ".gd..W.W.W..dg..", ".gGdW..W..WdGg..",
                "..gGd..W..dGg...", "...gGgdWdgGg....", ".....gGGGg......"],
    # 炮兵：斜指的铜炮
    "artillery": ["................", "............GG..", "..........gGGGd.", "........gGGGggd.", "......gGGGggdd..", "....gGGGggdd....",
                  "..gGGGggdd......", ".gGGGgWwWW......", ".gGggWGwGWW.....", "..ddWGwWwGWw....", "....WwWdWwWwWw..", "....WGwWwGWwwWWw",
                  ".....WGwGW...wwW", "......WWW.......", "................"],
    # 重炮营：平放的大铜炮，架在大炮轮上
    "heavyartillery": ["................", "................", "..gg........gGg.", ".gGGGGGGGGGGGGGg", "dgGGGGGGGGGGGGGK", "dggggggggggggggK",
                       ".ddddddddddddddd", "..ddWWWWWWd..dd.", "....WwWWwW......", "...WwGwwGwW.....", "...WWwGGwWW.....", "...WwGwwGwW.....",
                       "....WwWWwW......", ".....WWWW.......", "................"],
    # 步枪兵：钢盔与步枪
    "rifle": ["................", ".....sSSSs......", "...sSSSSSsst....", "..sSSSSSssstt...", "..sSSSSSsssst...", ".sSSSSSSsssstt..",
              ".sssSSSsssssttt.", "ttttttttttttttt.", "..WW.......WW...", "................", "Ww.............s", "WWWwwttssssssss.",
              "WWWWWWWwwwt.....", "Ww...tt.ww......", "................"],
    # 坦克：炮塔、长炮管、履带
    "tank": ["................", "................", ".....OOOo.......", "....OOOOOo......", "...OOOOOOoSSssst", "...oOOOOoo......",
             ".OOOOOOOOOOOOOo.", "OOOOOOOOOoooooo.", ".ooooooooooooo..", "tsssssssssssssst", "ttKttKttKttKttKt", "tKSKKSKKSKKSKKSt",
             "ttKttKttKttKttKt", ".tttttttttttttt.", "................"],
    # 装甲车：低矮车身、小炮塔、四个大轮
    "mechanized": ["................", "................", ".....oOOo.......", ".....oOOOssss...", "...oOOOOOOOo....", "..OOOOOOOOOOoo..",
                   ".OOKKOOOOOKKOoo.", ".OOOOOOOOOOOOoo.", ".oooooooooooooo.", "..tsst....tsst..", ".tsKKst..tsKKst.", ".tsKKst..tsKKst.",
                   "..tsst....tsst..", "................", "................"],
    # 直升机
    "helicopter": ["................", "SssssssSssssssss", ".......s........", ".....oOOOo......", "R..oOOOOOOOo....", "OoooOOOOOOOOSS..",
                   "OOoooOOOOOOSSSS.", "o...ooOOOOOSSSs.", ".....ooOOOOOss..", ".......oooooo...", ".......t...t....", ".....ttttttttt..",
                   "................", "................", "................"],
    # 战斗机：俯视，后掠翼
    "fighter": [".......S........", "......SSs.......", "......SSs.......", "......KKt.......", ".....SSSss......", ".....SSSss......",
                "...SSSSSssss....", ".SSSSSSSssssss..", "SSRSSSSSsssRsss.", ".....SSSss......", "......SSs.......", "....SSSSssss....",
                "....SS.s.sss....", "......GRg.......", "................"],
    # 轰炸机：俯视，平直长翼与发动机
    "bomber": [".......O........", "......OOo.......", "......KKo.......", "......OOo.......", "..tt..OOo..tt...", "OOOOOOOOOoooooo.",
               "OOROOOOOOoooRoo.", "..OO..OOo..oo...", "......OOo.......", "......OOo.......", ".....OOOoo......", "...OOOOOoooo....",
               "...OO.OOo.oo....", ".......o........", "................"],
    # 民兵：草叉与锄头，红布一缠
    "militia": [".S.S.S......sss.", ".S.S.S.....sSSSs", ".S.S.S......WSss", ".sSSSs.....WW.ss", "...W......WW....", "...WW....WW.....",
                "....WW..WW......", ".....RRRR.......", ".....RrrR.......", "....WWrrWW......", "...WW.R..WW.....", "..WW......WW....",
                ".WW........WW...", ".w..........w...", "................"],
}
SHIPS = [
    # 楼船：三层船楼
    ["......dGGGd.....", ".....RRRRRRR....", ".....rBBBBBr....", "....dGGGGGGGd...", "....RRRRRRRRR...", "....rBKBKBKBr..R", "...dGGGGGGGGGd.R",
     "...RRRRRRRRRRR.W", "...rBBKBBKBBKr.W", "gW.WWWWWWWWWWWWg", "WWWWWWWWWWWWWWWW", ".WWgWWgWWgWWgWw.", "..wwwwwwwwwwww..", "...wwwwwwwwww...",
     "................"],
    # 帆舰
    [".......R........", ".......WRRR.....", "...HHHHWHHHB....", "..HHHHBWHHHHB...", "..HHHHBWHHHHB...", "..HHHBBWHHHBB...", "..BBBbbWBBBbb...",
     ".......W........", ".HHHHB.W.HHHB..g", ".BBBbb.W.BBbb.WW", "WWWWWWWWWWWWWWWw", ".WGWWGWWGWWGWWw.", "..wWWWWWWWWWww..", "...wwwwwwwwww...",
     "................"],
    # 铁甲舰：烟囱、桅杆、一排炮门
    ["..bbb...........", ".bbbb....W......", "....bbb..W...W..", ".....KK..W...W..", ".....KK.WWW..W..", ".....RR..W..WWW.", ".....KK..W...W..",
     "....sssssssssss.", "....sKSSKSSKSSs.", "t..ssssssssssssS", "tttttttttttttttt", "tsGssGssGssGssst", ".tttttttttttttt.", "..rrrrrrrrrrrr..",
     "................"],
    # 现代战舰：雷达桅、舰炮
    ["........S.......", ".......SsS......", "........s.......", ".......SSs......", "......SSsss.....", "......SKKKs.....", ".....SSSSsss....",
     ".....SSSSSsssSS.", "ss.SSSSSSSsssss.", "SSSSSSSSSSSSSSSS", ".SSSSSSSSSSSSss.", ".sssssssssssst..", "..ttttttttttt...", "................",
     "................"],
]

# 环与框的三档色(暗、本色、亮)
TONES = {"bronze": ((60, 38, 16), (178, 136, 66), (250, 226, 160)), "lacquer": ((60, 8, 6), (176, 44, 32), (246, 148, 112)),
         "azure": ((10, 24, 52), (66, 120, 182), (186, 222, 250)), "ash": ((24, 26, 28), (112, 118, 122), (206, 210, 210)),
         "sea": ((4, 36, 40), (44, 134, 134), (166, 232, 216)), "gold": ((110, 66, 8), (246, 196, 72), (255, 250, 214))}


def put(img, x, y, rgb, a=255):
    """叠一点(超出画布就不画)"""
    x, y = round(x), round(y)
    if not (0 <= x < img.width and 0 <= y < img.height):
        return
    base = img.getpixel((x, y))
    if base[3] == 0:
        img.putpixel((x, y), tuple(rgb[:3]) + (a,))
        return
    k = a / 255
    img.putpixel((x, y), tuple(round(rgb[i] * k + base[i] * (1 - k)) for i in range(3)) + (max(base[3], a),))


def canvas(size=WIDE):
    return Image.new("RGBA", (size, size))


def edged(cells, size=WIDE, cut=()):
    """一组格子加一圈墨线；cut 里的格子只留位置(画在染色层上)，这里不上色"""
    img = canvas(size)
    for x, y in cells:
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            if (x + dx, y + dy) not in cells:
                put(img, x + dx, y + dy, INK)
    for at, rgb in cells.items():
        if at not in cut:
            put(img, *at, rgb)
    return img


def flat(cells, size=WIDE):
    img = canvas(size)
    for at, rgb in cells.items():
        put(img, *at, rgb)
    return img


# ───── 印 ─────
def ring(tone):
    """皇帝标记那枚铜环(marker_modern.png)换色：按明暗在三档色里取"""
    img = Image.open(os.path.join(EMPEROR, "marker_modern.png")).convert("RGBA")
    if tone == "bronze":
        return img
    lo, mid, hi = TONES[tone]
    px = img.load()
    for y in range(img.height):
        for x in range(img.width):
            r, g, b, a = px[x, y]
            if a < 200 or r + g + b < 60:
                continue
            light = min(1, (r * .4 + g * .45 + b * .15) / 215)
            p, q, t = (lo, mid, light * 2) if light < .5 else (mid, hi, light * 2 - 1)
            px[x, y] = tuple(int(p[i] + (q[i] - p[i]) * t) for i in range(3)) + (a,)
    return img


def emblem(rows):
    cells = {}
    assert len(rows) == 15, len(rows)
    for y, row in enumerate(rows):
        assert len(row) == 16, (y, row, len(row))
        for x, ch in enumerate(row):
            if ch != '.':
                cells[(x + 6, y + 6)] = PAINT[ch]
    return edged(cells, 28)


def musket():
    """两杆交叉的火枪，枪口上刺刀"""
    cells = {}
    for flip in (False, True):
        one = {}
        for i in range(15):
            x, y = 1 + round(i * 13 / 14), 14 - i
            if i < 5:
                one[(x, y)] = PAINT['W']; one[(x, y - 1)] = PAINT['w'] if i else PAINT['W']; one[(x + 1, y)] = PAINT['w']
            elif i < 12:
                one[(x, y)] = PAINT['s']; one[(x + 1, y)] = PAINT['w'] if i < 9 else PAINT['t']
            else:
                one[(x, y)] = PAINT['S']
        one[(6, 8)] = PAINT['G']
        for (x, y), rgb in one.items():
            cells[((15 - x if flip else x) + 6, y + 6)] = rgb
    return edged(cells, 28)


def plate(tone):
    """铭带小框 12×12，边距 3：墨线、一道色边、内沿一线暗、深底"""
    lo, mid, hi = TONES[tone]
    img = canvas(12)
    for y in range(12):
        for x in range(12):
            d = min(x, y, 11 - x, 11 - y)
            rgb = INK if d == 0 else (hi if y == 1 or x == 1 else mid) if d == 1 else tuple((v + 20) // 2 for v in lo) if d == 2 else (32, 26, 21)
            img.putpixel((x, y), tuple(rgb) + (255,))
    for x, y in ((0, 0), (11, 0), (0, 11), (11, 11)):
        img.putpixel((x, y), (0, 0, 0, 0))
    return img


# ───── 动画部件 ─────
def shade(img, wide=8):
    """地上的影子：垫在最底下，印在上面一起一伏时它不动"""
    under = canvas()
    for dx in range(-wide, wide + 1):
        put(under, 28 + dx, 45, (20, 12, 10), 110 if abs(dx) < wide - 1 else 60)
        if abs(dx) < wide - 1:
            put(under, 28 + dx, 46, (20, 12, 10), 60)
    under.alpha_composite(img)
    return under


def flag(f, pole_x, top, lean, loops, pennant=None, length=15, limp=False):
    """一面旗：返回(染国色的旗面, 旗杆、描边、金边)。pennant 给了颜色就是不染色的三角旗"""
    t, cells, cloth = f / LOOP, {}, {}
    for y in range(top, 32):
        cells[(pole_x + round((32 - y) * lean), y)] = PAINT['W'] if y % 4 else PAINT['w']
    tip = pole_x + round((32 - top) * lean)
    for at in ((tip, top - 1), (tip, top - 2)):
        cells[at] = PAINT['G']
    if pennant:
        tones = (tuple(min(255, int(v * 1.22 + 14)) for v in pennant), pennant, tuple(int(v * .62) for v in pennant))
    else:
        tones = ((255,) * 3, (214,) * 3, (140,) * 3)
    for i in range(1, length):
        phase = 2 * math.pi * (i / 10 - t * loops)
        lift, light = math.sin(phase) * min(1.6, i * .22), math.cos(phase)
        high = max(1, round(9 * (1 - i / length))) if pennant else 9
        drop = i * .75 if limp else (9 - high) / 2
        if limp and i > length - 4 and (i + f // 6) % 2:
            high -= 3
        for k in range(high):
            at = (tip - round(i * .72) if limp else tip + i, round(top + 1 + drop + k + lift))
            rgb = tones[0] if light > .45 else tones[2] if light < -.45 else tones[1]
            if pennant or limp or 0 < k < high - 1:
                cells[at] = rgb
                if not pennant:
                    cloth[at] = rgb
            else:
                cells[at] = PAINT['g']                              # 金边
                cloth.pop(at, None)
    return flat(cloth), shade(edged(cells, cut=cloth))


def mirrored(pair):
    return tuple(img.transpose(Image.Transpose.FLIP_LEFT_RIGHT) for img in pair)


def blade(hx, hy, deg, length, shine, wide=1.0):
    ux, uy = math.cos(math.radians(deg)), -math.sin(math.radians(deg))
    nx, ny, seen = -uy, ux, {}

    def dot(s, w, rgb, z):
        at = (round(hx + ux * s + nx * w), round(hy + uy * s + ny * w))
        if at not in seen or seen[at][1] <= z:
            seen[at] = (rgb, z)
    for q in range(length * 4):
        s = q / 4
        if s < 1.5:
            dot(s, 0, PAINT['G'], 3)
        elif s < 5:
            dot(s, 0, PAINT['w'], 3); dot(s, .8, PAINT['r'], 2)
        elif s < 6.4:
            for w in range(-6, 7):
                dot(s, w / 2, PAINT['G'] if w < 3 else PAINT['d'], 4)
        else:
            half = wide if s < length - 3 else .3
            w = -half
            while w <= half + .01:
                dot(s, w, (255, 255, 255) if abs(s - shine) < 1.8 else PAINT['S'] if w < .2 else PAINT['t'], 3)
                w += .5
    return edged({at: rgb for at, (rgb, _) in seen.items()})


def clash(f):
    """两把剑架在印上面一开一合，碰上迸火星；一圈 12 帧"""
    p = f / 12
    apart = (math.cos(p * 2 * math.pi) * .5 + .5) ** 1.5
    img = canvas()
    for hx, deg in ((7, 45 + 15 * apart), (49, 135 - 15 * apart)):
        img.alpha_composite(blade(hx, 31, deg, 31, 9 + p * 26))
    if f in (6, 7, 8):
        reach = {6: 2, 7: 4, 8: 5}[f]
        for a in range(8):
            for q in range(1 if f == 6 else 2, reach + (a % 2 == 0)):
                put(img, 28 + math.cos(a * math.pi / 4) * q, 10 + math.sin(a * math.pi / 4) * q,
                    (255, 250, 214) if q < 3 else (255, 188, 72), 255 if f < 8 else 170)
        if f < 8:
            put(img, 28, 10, (255, 255, 255))
    return shade(img)


def recruits(f):
    """新兵一个接一个走进印里：返回(染国色的军服, 其余)"""
    cloth, rest = canvas(), canvas()
    skin, t = (232, 190, 148), f / LOOP
    for i in range(2):
        q = (t + i / 2) % 1
        x, step = round(1 + q * 16), int(q * 12) % 2
        rows = ["..r..", ".sSs.", ".fff.", "cccc.", "fccd.", ".ccd.", ".w.w." if step else "..ww.", ".w.w." if step else "..w.."]
        cells, worn = {}, {}
        for dy, row in enumerate(rows):
            for dx, ch in enumerate(row):
                if ch == '.':
                    continue
                at = (x + dx, 33 - step + dy)
                cells[at] = {'f': skin, 'c': (255,) * 3, 'd': (150,) * 3, 'r': PAINT['R'], 's': PAINT['s'], 'S': PAINT['S'], 'w': PAINT['w']}[ch]
                if ch in 'cd':
                    worn[at] = cells[at]
        cloth.alpha_composite(flat(worn))
        rest.alpha_composite(edged(cells, cut=worn))
    return cloth, shade(rest)


def walker(x, y, step, face):
    """一个小兵(军服染国色)：返回(军服格子, 全部格子)；face=1 朝右，-1 朝左"""
    rows = ["..r..", ".sSs.", ".fff.", "cccc.", "fccd.", ".ccd.", ".w.w." if step else "..ww.", ".w.w." if step else "..w.."]
    ink = {'f': (232, 190, 148), 'c': (255,) * 3, 'd': (150,) * 3, 'r': PAINT['R'], 's': PAINT['s'], 'S': PAINT['S'], 'w': PAINT['w']}
    cells, worn = {}, {}
    for dy, row in enumerate(rows):
        for dx, ch in enumerate(row):
            if ch != '.':
                at = (x + (dx if face > 0 else 4 - dx), y - step + dy)
                cells[at] = ink[ch]
                if ch in 'cd':
                    worn[at] = ink[ch]
    return worn, cells


def gather(f):
    """集结：印后立一面大纛，旗杆顶一圈号令往外荡；两边的兵往印里走，底下人字一格格往中间收。返回(染国色的, 其余)"""
    cloth, rest = flag(f, 24, 1, 0, 1, None, 19)
    t = f / LOOP
    for side in (0, 1):
        for i in range(2):
            q = (t + i / 2 + side / 4) % 1
            reach = round(q * 14)
            x = reach if side == 0 else 51 - reach
            worn, cells = walker(x, 34, int(q * 12) % 2, 1 if side == 0 else -1)
            cloth.alpha_composite(flat(worn)); rest.alpha_composite(edged(cells, cut=worn))
    return cloth, rest


def summon(f):
    """集结的印前一层：左右各两枚金色人字往中间收，越近越亮"""
    img = canvas()
    for side in (-1, 1):
        for i in range(2):
            q = (f / 12 + i / 2) % 1
            at, a = 25 - q * 14, int(90 + 165 * math.sin(q * math.pi))
            cells = {}
            for k in range(7):
                for w in range(2):
                    cells[(round(28 + side * (at + abs(k - 3) + w)), 45 + k)] = PAINT['G'] if w == 0 else PAINT['g']
            for (x, y), rgb in cells.items():
                for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    if (x + dx, y + dy) not in cells:
                        put(img, x + dx, y + dy, INK, a)
            for at_, rgb in cells.items():
                put(img, *at_, rgb, a)
    return img


def host(f):
    """合成大军：主印后头左右各露一枚副印，三面军旗一起迎风；整队一起一伏往前走。返回(染国色的, 其余)"""
    cloth, rest = canvas(), shade(canvas(), 17)
    for pole, top, phase in ((10, 8, 3), (35, 8, 6), (22, 1, 0)):
        c, r = flag((f * 3 + phase) % LOOP, pole, top, .12, 1, None, 13 if top > 1 else 17)
        # 旗面先垫底再画旗杆与金边；后画的旗盖住先画的
        rest.alpha_composite(r); hole = c.getchannel("A")
        cloth.alpha_composite(c); rest.paste((0, 0, 0, 0), mask=hole)
        solid = r.getchannel("A").point(lambda v: 255 if v == 255 else 0)
        cloth.paste((0, 0, 0, 0), mask=solid)
    small = 20
    field = Image.open(os.path.join(EMPEROR, "marker_field.png")).convert("RGBA").resize((small, small), Image.NEAREST)
    rim = ring("bronze").resize((small, small), Image.NEAREST)
    for i, x in enumerate((4, 32)):
        y = 20 + (1 if (f // 2 + i) % 4 == 0 else 0)
        for img in (cloth, rest):
            img.paste((0, 0, 0, 0), (x, y), field.getchannel("A").point(lambda v: 255 if v else 0))
        cloth.alpha_composite(field, (x, y)); rest.alpha_composite(rim, (x, y))
    return cloth, rest


def dust(f):
    """身后一阵阵尘土；一圈 12 帧"""
    img = canvas()
    for i in range(4):
        q = (f / 12 + i / 4) % 1
        r = 1 + (q > .35) + (q > .7)
        for dx in range(r + 1):
            for dy in range(r + 1):
                if r == 3 and dx in (0, 3) and dy in (0, 3):
                    continue
                put(img, 19 - q * 15 + dx, 42 - q * 5 + dy - r / 2, (236, 218, 184), int(235 * (1 - q) ** .8))
    return img


def fire(f):
    """营火：火苗跳、一缕烟往上"""
    img, t, cells = canvas(), f / LOOP, {}
    for i in range(4):
        q = (t + i / 4) % 1
        for dx in range(1 if q < .4 else 2):
            for dy in range(1 if q < .4 else 2):
                put(img, 9 + math.sin(q * 7) * 2 + dx, 30 - q * 24 + dy, (214, 210, 202), int(190 * (1 - q)))
    for x in range(4, 16):
        cells[(x, 43 if x in (4, 5, 14, 15) else 44)] = PAINT['w'] if x % 3 else PAINT['W']
    for i, top in enumerate([(3, 6, 9, 7, 4), (4, 7, 8, 8, 3), (3, 8, 10, 6, 5), (5, 6, 9, 9, 4)][(f // 3) % 4]):
        for j in range(top):
            z = j / top
            for dx in (0, 1):
                cells[(5 + i * 2 + dx, 43 - j)] = (255, 236, 150) if z < .4 and i in (1, 2, 3) else (250, 168, 52) if z < .75 else (214, 74, 34)
    img.alpha_composite(edged(cells))
    return img


def wall(f=None):
    """印前一道城垛；给了帧号就有箭射来、钉在墙上"""
    base, high, low, cells = (150, 146, 134), (200, 196, 182), (98, 94, 86), {}
    for x in range(11, 46):
        top = 34 if (x - 11) % 7 < 4 else 37
        for y in range(top, 46):
            row = (y - 37) // 3
            joint = y >= 37 and ((y - 37) % 3 == 2 or (x + row * 3) % 6 == 0)
            cells[(x, y)] = high if y == top else low if joint else base
    img = edged(cells)
    if f is None:
        return img
    for side, tx, ty, at in ((-1, 17, 40, 0), (1, 31, 42, 8), (1, 40, 39, 16)):
        k = (f - at) % LOOP
        if k < 5:
            for q in range(5):
                put(img, tx + ((5 - k) * 3 + q) * side, ty - (5 - k) * 1.5 - q * .5, PAINT['H'] if q else PAINT['S'])
        elif k < 14:
            for q in range(4):
                put(img, tx + q * side, ty - q * .5, PAINT['W'] if q < 3 else PAINT['R'])
    return img


def waves(f, at, left, right):
    """一道浪；一圈 12 帧"""
    img = canvas()
    for x in range(left, right):
        y = at + math.sin((x / 9 + f / 12) * 2 * math.pi) * 1.1
        put(img, x, y, (232, 244, 248)); put(img, x, y + 1, (120, 178, 198), 235); put(img, x, y + 2, (70, 128, 160), 190)
    return img


def hull(f):
    """渡海：印坐在船上，船身左右晃，底下翻浪"""
    roll, cells = round(math.sin(f / LOOP * 2 * math.pi)), {}
    for y in range(37, 46):
        k = (y - 37) / 9
        for x in range(round(7 + k * 6), round(49 - k * 8) + 1):
            rgb = PAINT['g'] if y == 37 else PAINT['W'] if y < 40 else PAINT['w']
            if y == 41 and (x - 12) % 6 == 0:
                rgb = INK
            tilt = 0 if abs(x - 28) <= 10 else roll if x > 28 else -roll
            cells[(x, y + tilt)] = rgb
    for d in range(4):
        cells[(49 - d // 2, 36 - d + roll)] = PAINT['g']
        cells[(7 + d // 3, 36 - d - roll)] = PAINT['w']
    img = edged(cells)
    img.alpha_composite(waves(f, 45, 1, 55))
    return img


# ───── 交战铭牌 ─────
# 攻守两枚小印里的器物：攻方举剑，守方立盾
SIDES = {
    "sword": ["............SS..", "...........SSSt.", "..........SSSt..", ".........SSSt...", "........SSSt....", ".......SSSt.....", "......SSSt......", ".G...SSSt.......",
              ".GG.SSSt........", "..GGSSt.........", "...GGt..........", "..WwGG..........", ".WW..GG.........", "Gg....G.........", "gd.............."],
    "shield": ["..ggggggggggg...", ".gGGGGGGGGGGGd..", ".gGsSSSGsssstd..", ".gGsSSSGsssstd..", ".gGsSSSGsssstd..", ".gGGGGGGGGGGGd..", ".gGsSSSGsssstd..",
               ".gGsSSSGsssstd..", ".gGsSSSGsssstd..", "..gGsSSGssstd...", "..gGsSSGssstd...", "...gGsSGsstd....", "....gGsGstd.....", ".....gGGGd......", "......ddd......."],
}


def duel(f):
    """铭牌顶上的双剑相击：剑柄在左右，尖在正中碰；一圈 12 帧，碰上那几帧迸火星"""
    p = f / 12
    apart = (math.cos(p * 2 * math.pi) * .5 + .5) ** 1.5
    img = canvas()
    for hx, deg in ((5, 31 + 19 * apart), (51, 149 - 19 * apart)):
        img.alpha_composite(blade(hx, 29, deg, 30, 7 + p * 26, 1.5))
    if f in (6, 7, 8, 9):
        reach = {6: 4, 7: 8, 8: 11, 9: 13}[f]
        for a in range(14):
            for q in range(1 if f == 6 else reach - 4, reach + a % 3):
                put(img, 28 + math.cos(a * math.pi / 7) * q, 16 + math.sin(a * math.pi / 7) * q * .85,
                    (255, 250, 214) if q < 5 else (255, 196, 80) if q < 9 else (240, 120, 48), 255 if f < 8 else 210 if f == 8 else 130)
        if f < 8:
            for dx in range(-2, 3):
                for dy in range(-2, 3):
                    if abs(dx) + abs(dy) < 3:
                        put(img, 28 + dx, 16 + dy, (255, 255, 255))
    return img


def gun(f, kind):
    """铭牌顶上两船对轰的一边(船在左、朝右；对面那条由游戏左右翻过来，错开半圈)：炮口一闪、船往后一坐，炮弹划过去，
    对面船边溅起水柱。楼船射的是火箭，中了船上起火"""
    k, dip = f, round(math.sin(f / LOOP * 2 * math.pi) * .7)
    back, cells, img = (2 if k < 2 else 1 if k < 4 else 0), {}, canvas()
    for y, row in enumerate(SHIPS[kind]):
        for x, ch in enumerate(row):
            if ch != '.':
                cells[(2 + x - back, 17 + y + dip)] = PAINT[ch]
    img.alpha_composite(edged(cells))
    if 2 <= k < 9 and kind:                                          # 炮烟
        for cx, cy, r in ((19, 22, 2), (22, 24, 1.6), (20, 19, 1.6)):
            for dx in range(-2, 3):
                for dy in range(-2, 3):
                    if dx * dx + dy * dy <= r * r + .5:
                        put(img, cx + dx + k * .5, cy + dy - k * .7, (214, 210, 202), 220 - k * 24)
    if k < 4 and kind:                                               # 炮口焰
        reach = [6, 10, 8, 4][k]
        for q in range(reach):
            wide = min(q * .9, (reach - q) * .9, 3.4)
            for a in range(-4, 5):
                if abs(a) <= wide:
                    put(img, 18 + q, 25 + a, (255, 255, 236) if q < reach * .45 and abs(a) <= 1 else (255, 210, 92) if abs(a) < 2 else (240, 120, 44))
    if 1 <= k < 9:                                                   # 炮弹、火箭
        q = (k - 1) / 7
        x, y = 19 + q * 18, 22 - math.sin(q * math.pi) * 12
        if kind:
            for dx in range(3):
                for dy in range(3):
                    if (dx - 1) ** 2 + (dy - 1) ** 2 <= 2:
                        put(img, x + dx, y + dy, (92, 86, 84) if dx + dy == 1 else INK)
        else:
            for d in range(7):
                for w in (0, 1):
                    put(img, x - d, y + w + d * (q - .5) * -1.3, (255, 244, 190) if d < 2 else (250, 168, 52) if d < 4 else PAINT['W'])
    if 8 <= k < 17:                                                  # 水柱；火箭是船上起火
        h = [5, 10, 14, 15, 13, 10, 7, 4, 2][k - 8]
        for j in range(h):
            wide = 1 if j > h * .65 else 2
            for dx in range(-wide, wide + 1):
                if kind:
                    put(img, 36 + dx, 31 - j, (240, 248, 252) if (dx + j) % 3 else (150, 200, 220), 240)
                elif j < h * .8:
                    put(img, 44 + dx + (k + j) % 2, 23 - j, (255, 236, 150) if j < 2 else (250, 160, 50) if j < 6 else (214, 74, 34))
        if kind and h > 8:
            for dx, dy in ((-4, 8), (4, 7), (-5, 4), (5, 3)):
                put(img, 36 + dx, 31 - dy, (236, 246, 250))
    return img


def chevron():
    """占领条上往前推的人字，白的，游戏里调浓淡；朝右"""
    img = canvas(12)
    for y in range(6):
        for x in range(2):
            put(img, 3 + x + (y if y < 3 else 5 - y), 3 + y, (255, 255, 255))
    return img


def flare(f):
    """占领条交界处的火星，4 帧"""
    img = canvas(12)
    for a in range(8):
        for q in range(0, [2, 4, 5, 3][f]):
            if (a + q + f) % 2 == 0 or q < 2:
                put(img, 5.5 + math.cos(a * math.pi / 4) * q, 5.5 + math.sin(a * math.pi / 4) * q, (255, 255, 240) if q < 2 else (255, 206, 92) if q < 4 else (240, 128, 48))
    return img


# ───── 拼图 ─────
def build():
    """名字 → 帧列表"""
    out = {}
    strip = Image.open(os.path.join(EMPEROR, "marker_glint.png")).convert("RGBA")
    out["clash"] = [clash(f) for f in range(12)]
    out["dust"] = [dust(f) for f in range(12)]

    def pair(name, frames):
        out[name + "_cloth"], out[name] = [a for a, _ in frames], [b for _, b in frames]
    pair("camp", [flag(f, 17, 2, 0, 1) for f in range(LOOP)])
    pair("march", [flag(f, 18, 2, .12, 3) for f in range(8)])
    out["lance_red"] = [flag(f, 19, 2, .22, 3, PAINT['R'], 17)[1] for f in range(8)]
    pair("retreat", [mirrored(flag(f, 20, 5, -.12, 2, None, 12, True)) for f in range(12)])
    out["lance_azure"] = [flag(f, 19, 2, .22, 3, (70, 124, 190), 17)[1] for f in range(8)]
    out["waves"] = [waves(f, 39, 10, 46) for f in range(12)]
    out["rest"] = [shade(canvas())]
    out["wall"] = [wall()]
    pair("recruits", [recruits(f) for f in range(LOOP)])
    out["fire"] = [fire(f) for f in range(LOOP)]
    pair("gather", [gather(f) for f in range(LOOP)])
    out["summon"] = [summon(f) for f in range(12)]
    pair("host", [host(f) for f in range(8)])
    out["siege"] = [wall(f) for f in range(LOOP)]
    out["hull"] = [hull(f) for f in range(LOOP)]
    out["duel"] = [duel(f) for f in range(12)]
    for kind in range(len(SHIPS)):
        out[f"gun_{kind}"] = [gun(f, kind) for f in range(LOOP)]
    out["swell"] = [waves(f, 30, 1, 55) for f in range(12)]
    out["glint"] = [strip.crop((f * 28, 0, f * 28 + 28, 28)) for f in range(LOOP)]
    out["field"] = [Image.open(os.path.join(EMPEROR, "marker_field.png")).convert("RGBA")]
    for tone in TONES:
        out["ring_" + tone] = [ring(tone)]
    for name, rows in ARMS.items():
        out["arm_" + name] = [emblem(rows)]
    out["arm_musket"] = [musket()]
    for i, rows in enumerate(SHIPS):
        out[f"ship_{i}"] = [emblem(rows)]
    for tone in TONES:
        out["plate_" + tone] = [plate(tone)]
    for name, rows in SIDES.items():
        out["side_" + name] = [emblem(rows)]
    out["chevron"] = [chevron()]
    out["flare"] = [flare(f) for f in range(4)]
    # 印外的身份标识(各文明、宗教军的纹环)，画法见 corps_crest_forge.py
    import corps_crest_forge
    out.update(corps_crest_forge.strips())
    out["white"] = [Image.new("RGBA", (12, 12), (255, 255, 255, 255))]
    return out


def pack(strips):
    """大的先放，一条动画不换行；返回(大图, 名字 → 左、上、边长、帧数)。同边长的挨着放，帧与帧之间不留缝(最近邻取样，不串色)"""
    width, places, x, y, row = COLS * WIDE, {}, 0, 0, 0
    order = sorted(strips, key=lambda n: (-strips[n][0].width, -len(strips[n])))
    left = [n for n in order]
    while left:
        size = strips[left[0]][0].width
        free, x = width, 0
        for name in [n for n in left if strips[n][0].width == size]:
            need = size * len(strips[name])
            if need > free:
                continue
            places[name] = (x, y, size, len(strips[name]))
            x += need; free -= need
            left.remove(name)
        y += size
    sheet = Image.new("RGBA", (width, y))
    for name, (px, py, size, _) in places.items():
        for i, img in enumerate(strips[name]):
            assert img.size == (size, size), name
            sheet.paste(img, (px + i * size, py))
    return sheet, places


def table(sheet, places):
    lines = [f'        ["{n}"] = ({x}, {y}, {s}, {c}),' for n, (x, y, s, c) in places.items()]
    return ("using System;\nusing System.Collections.Generic;\n\nnamespace EmpireCraft.Scripts.UI.Components;\n\n"
            "// 兵牌大图 ui/icons/corps/seal_sheet.png 的切图表。由 Tools/IconForge/corps_seal_forge.py --write 生成，不要手改\n"
            "internal static class CorpsSealSheet\n{\n"
            '    public const string Picture = "ui/icons/corps/seal_sheet";\n'
            f"    public const int Width = {sheet.width}, Height = {sheet.height};\n\n"
            "    // 名字 → 左、上(从图的上沿往下数)、边长、帧数\n"
            "    public static readonly Dictionary<string, (int x, int y, int side, int frames)> Places = new(StringComparer.Ordinal)\n    {\n"
            + "\n".join(lines).rstrip(",") + "\n    };\n}\n")


def tinted(img, rgb):
    out = img.copy()
    px = out.load()
    for y in range(out.height):
        for x in range(out.width):
            r, g, b, a = px[x, y]
            px[x, y] = (r * rgb[0] // 255, g * rgb[1] // 255, b * rgb[2] // 255, a)
    return out


# 预览用：动作 → 环、染色层、印后、印前(与 CorpsMapRenderer.Seal.cs 的 Looks 一致)
LOOKS = {"fight": ("lacquer", None, "clash", None), "advance": ("lacquer", None, "lance_red", "dust"), "march": ("bronze", "march_cloth", "march", "dust"),
         "aid": ("azure", None, "lance_azure", "dust"), "hold": ("azure", None, None, "wall"), "siege": ("azure", None, None, "siege"),
         "camp": ("bronze", "camp_cloth", "camp", None), "rest": ("bronze", None, "rest", "fire"), "refill": ("bronze", "recruits_cloth", "recruits", None),
         "gather": ("bronze", "gather_cloth", "gather", "summon"), "host": ("lacquer", "host_cloth", "host", "dust"),
         "retreat": ("ash", "retreat_cloth", "retreat", "dust"), "sea": ("sea", None, None, "hull"), "fleet": ("sea", None, None, "waves")}


def preview(strips):
    arms = [n for n in strips if n.startswith(("arm_", "ship_"))]
    k, gap, colors = 5, 4, ((150, 60, 190), (62, 99, 190), (200, 60, 50), (70, 150, 90))
    top = Image.new("RGB", ((28 + gap) * k * 9, (28 + gap) * k * 2), (70, 74, 64))
    for i, name in enumerate(arms):
        seal = tinted(strips["field"][0], colors[i % 4])
        seal.alpha_composite(strips["ring_" + list(TONES)[i % 3 if i % 6 < 3 else 0]][0])
        seal.alpha_composite(strips[name][0])
        big = seal.resize((28 * k, 28 * k), Image.NEAREST)
        top.paste(big, (i % 9 * (28 + gap) * k + 8, i // 9 * (28 + gap) * k + 8), big)
    k = 3
    low = Image.new("RGB", (8 * 58 * k, len(LOOKS) * 58 * k), (84, 92, 76))
    for j, (tone, cloth, back, front) in enumerate(LOOKS.values()):
        for i in range(8):
            pic = lambda name: strips[name][i * 3 % len(strips[name])]
            img = canvas()
            if cloth: img.alpha_composite(tinted(pic(cloth), colors[1]))
            if back: img.alpha_composite(pic(back))
            img.alpha_composite(tinted(strips["field"][0], colors[1]), (AT, AT))
            img.alpha_composite(strips["ring_" + tone][0], (AT, AT))
            img.alpha_composite(strips[arms[j % len(arms)]][0], (AT, AT))
            if front: img.alpha_composite(pic(front))
            big = img.resize((WIDE * k, WIDE * k), Image.NEAREST)
            low.paste(big, (i * 58 * k, j * 58 * k), big)
    sheet = Image.new("RGB", (max(top.width, low.width), top.height + low.height), (70, 74, 64))
    sheet.paste(top, (0, 0)); sheet.paste(low, (0, top.height))
    sheet.save(os.path.join(HERE, "corps_seal_preview.png"))


if __name__ == "__main__":
    made = build()
    if "--preview" in sys.argv:
        preview(made)
    if "--write" in sys.argv:
        picture, where = pack(made)
        picture.save(SHEET)
        with open(TABLE, "w", encoding="utf-8", newline="\n") as out_file:
            out_file.write(table(picture, where))
        print(picture.size, len(where))
