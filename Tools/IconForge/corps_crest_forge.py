"""军队标识：印后面垫的一圈纹环(参考稿 2026-12-23 用户认可"丁 文明纹环")，按军队的来头分十三种，编进兵牌大图(见 corps_seal_forge.py)。
纹样都收在印外一指宽的环带里，颜色压暗，不动；只有小卷云、缨、羽、十字这类小件略略探出去。
  中央军，照皇帝冠图的分法各文明一种(见 CorpsIdentity)：
  huaxia 出廓玉璧      west  桂冠            arabic 八角星          youmu  皮绳编环、马鬃缨
  india  莲座          japan 九曜            aztec  绿松石历石      ojibwe 珠绣环、鹰羽
  other  素重环(没有自己纹样的，如澳宋)
  宗教的军：
  crusade 十字军：木环白边、红十字端头    order 骑士团：铁环铆钉、黑十字白边
  papal   教廷军：绛环白珠、小十字        islam 伊斯兰圣战军：绿八角星、新月
每种一帧，66 像素见方，一像素同印的一像素；印心在 (33, 30)，下面留给兵种小印"""
import math

import numpy as np
from PIL import Image, ImageDraw

from corps_seal_forge import INK

SIDE, CX, CY, FINE = 66, 33.0, 30.0, 8
_y, _x = np.mgrid[0:SIDE, 0:SIDE]
X, Y = _x + .5 - CX, _y + .5 - CY
R, A = np.hypot(X, Y), np.arctan2(X, -Y)          # 离印心多远；角度 0 在顶上，顺时针


def ramp(*codes):
    """暗、中、亮三档"""
    return tuple(tuple(int(c[i:i + 2], 16) for i in (0, 2, 4)) for c in codes)


BRONZE, JADE, DARK = ramp('5c4020', '94703a', 'c8a262'), ramp('20403a', '2e584a', '44745e'), ramp('1c1a1e', '2a272b', '3c383c')
WINE, LAUREL, TEAL = ramp('3c1412', '5e1e1a', '84342a'), ramp('3e4424', '646a38', '949654'), ramp('16363c', '24545a', '427c80')
IVORY, LEATHER, SAFFRON = ramp('7c725e', 'a89c82', 'cec4a8'), ramp('3a2418', '5e3c26', '8a6040'), ramp('6e3c1a', 'a0602a', 'cc9048')
TURQUOISE, RED, GREEN = ramp('1e4c4c', '347472', '64a29a'), ramp('5a1814', '86261e', 'aa4434'), ramp('14382a', '20543e', '3c7c5c')
STEEL, IRON = ramp('3a3e48', '6a707c', 'a2a8b2'), ramp('2c3038', '444a56', '6a707c')
BLACK, GRAIN, GRAIN_SHADE = (INK,) * 3, ((150, 184, 160),) * 3, ((20, 40, 34),) * 3


class Art:
    def __init__(self):
        self.px = np.zeros((SIDE, SIDE, 4), np.uint8)

    def put(self, mask, colors, ink=True):
        """盖一层：左上受光，按朝向取三档色；ink 时外缘描一圈墨"""
        if ink:
            p = np.pad(mask, 1)
            rim = (p[:-2, 1:-1] | p[2:, 1:-1] | p[1:-1, :-2] | p[1:-1, 2:]) & ~mask
            self.px[rim] = INK + (255,)
        light = (-X * .6 - Y * .8) / np.maximum(R, 1)
        for color, lit in zip(colors, (light < -.35, (light >= -.35) & (light < .5), light >= .5)):
            self.px[mask & lit] = tuple(color) + (255,)

    def image(self):
        return Image.fromarray(self.px)


def polar(a, r):
    return math.sin(a) * r, -math.cos(a) * r


def disc(r):
    return R <= r


def band(inner, outer):
    return (R > inner) & (R <= outer)


def dot(deg, r, size):
    x, y = polar(math.radians(deg), r)
    return np.hypot(X - x, Y - y) <= size


def spot(x, y, size):
    return np.hypot(X - x, Y - y) <= size


def both(mask):
    """左右对称"""
    return mask | mask[:, ::-1]


def polygon(points):
    big = Image.new('L', (SIDE * FINE, SIDE * FINE))
    ImageDraw.Draw(big).polygon([((CX + x) * FINE, (CY + y) * FINE) for x, y in points], fill=255)
    return np.asarray(big).reshape(SIDE, FINE, SIDE, FINE).mean((1, 3)) > 120


def petal(a, r0, r1, width, belly=.5, lean=0.):
    """一片叶、一瓣：从 r0 长到 r1，belly 处最宽，lean 是尖往旁边偏多少"""
    power = math.log(.5) / math.log(belly)
    left, right = [], []
    for i in range(13):
        t = i / 12
        half = width * math.sin(math.pi * t ** power)
        x, y = polar(a + lean * t, r0 + (r1 - r0) * t)
        left.append((x - math.cos(a) * half, y - math.sin(a) * half))
        right.append((x + math.cos(a) * half, y + math.sin(a) * half))
    return polygon(left + right[::-1])


def arms(r0, r1, w0, w1):
    """四臂外展的十字"""
    mask = np.zeros((SIDE, SIDE), bool)
    for i in range(4):
        a = math.radians(i * 90)
        c, s, (x0, y0), (x1, y1) = math.cos(a), math.sin(a), polar(a, r0), polar(a, r1)
        mask |= polygon([(x0 - c * w0, y0 - s * w0), (x1 - c * w1, y1 - s * w1), (x1 + c * w1, y1 + s * w1), (x0 + c * w0, y0 + s * w0)])
    return mask


def huaxia():
    art = Art()
    for y in (-4.5, 4.5):
        art.put(both(spot(-20, y, 3.1)), BRONZE)
    art.put(both(spot(-22, 0, 2.1)), BRONZE)
    for y in (-4.5, 4.5):
        art.put(both(spot(-20.4, y, 1.2)), BLACK, False)
    art.put(disc(18.7), BRONZE)
    art.put(disc(17.6), JADE, False)
    art.put(disc(14.6), BRONZE, False)
    for i in range(12):                              # 谷纹
        grain = dot(i * 30 + 15, 16.1, 1.05)
        art.put(np.roll(grain, (1, 1), (0, 1)) & band(14.6, 17.6), GRAIN_SHADE, False)
        art.put(grain, GRAIN, False)
    return art


def west():
    art = Art()
    art.put(disc(15.6), DARK)
    for i in range(7):                               # 两枝从底下合抱，顶上留口
        a = math.radians(170 - i * 23.5)
        art.put(both(petal(a, 14.2, 20.4, 1.9, .45, -.34)), LAUREL)
        art.put(both(petal(a - .09, 13.2, 17.2, 1.5, .5, -.36)), LAUREL)
    art.put(both(dot(158, 18, 1) | dot(110, 19.2, 1) | dot(63, 19.2, 1)), RED, False)
    return art


def star(body):
    art = Art()
    square, slant = np.maximum(abs(X), abs(Y)), abs(X) + abs(Y)
    art.put((square <= 14.6) | (slant <= 20.6), BRONZE)
    art.put((square <= 13.6) | (slant <= 19.2), body, False)
    for i in range(8):
        art.put(dot(i * 45, 17.2 if i % 2 == 0 else 17., 1), BRONZE, False)
    return art


def arabic():
    return star(TEAL)


def islam():
    art = star(GREEN)
    art.put(spot(0, -21, 4) & ~spot(0, -23.2, 3.1), BRONZE)
    return art


def youmu():
    art = Art()
    out = abs(abs(X) - 19.5)
    art.put((out <= 1.6 + (Y > 6) * .6) & (Y > 1) & (Y < 13 - out * .8), WINE)
    art.put((out <= 2) & (abs(Y - 1) <= 1.2), BRONZE)
    art.put(disc(18.2), LEATHER)
    twist = (A / (2 * math.pi) * 20 + (R - 14) * .17) % 1
    art.put(band(14, 17.6) & (twist < .3), BLACK, False)
    art.put(band(14, 17.6) & (twist >= .5) & (twist < .75), (LEATHER[2],) * 3, False)
    return art


def india():
    art = Art()
    for i in range(16):
        art.put(petal(math.radians(i * 22.5 + 11.25), 13, 20.6, 2.7), WINE)
    for i in range(16):
        art.put(petal(math.radians(i * 22.5), 12, 19, 2.6), SAFFRON)
    art.put(disc(14.8), BRONZE)
    return art


def japan():
    art = Art()
    art.put(disc(17), BRONZE)
    art.put(disc(16), DARK, False)
    for i in range(8):
        art.put(dot(i * 45 + 22.5, 17.2, 3.1), BRONZE)
        art.put(dot(i * 45 + 22.5, 17.2, 1.6), DARK, False)
    return art


def aztec():
    art = Art()
    steps = np.zeros((SIDE, SIDE), bool)
    for width, reach in ((7.5, 17.6), (5, 19.6), (2.5, 21.6)):
        steps |= (abs(X) <= width) & (abs(Y) <= reach) | (abs(Y) <= width) & (abs(X) <= reach)
    art.put(steps, BRONZE)
    art.put(disc(18), BRONZE)
    art.put(disc(17), TURQUOISE, False)
    art.put(band(14, 17) & (A / (2 * math.pi) * 24 % 1 < .22), BLACK, False)
    for i in range(4):
        art.put(dot(i * 90, 18.6, 1.1), RED, False)
    return art


def ojibwe():
    art = Art()
    for deg, reach in ((86, 25.5), (66, 24.5)):
        feather = both(petal(math.radians(deg), 15, reach, 2, .55))
        art.put(feather, IVORY)
        art.put(feather & (R > reach - 3.4), DARK, False)
    art.put(disc(18), LEATHER)
    bead = np.floor(A / (2 * math.pi) * 32).astype(int) % 4
    for colors, at in ((RED, bead == 0), (IVORY, bead == 2), (TEAL, bead % 2 == 1)):
        art.put(band(14.6, 17) & at, colors, False)
    return art


def other():
    art = Art()
    art.put(disc(17.6), BRONZE)
    art.put(disc(16.4), DARK, False)
    return art


def crusade():
    art = Art()
    art.put(arms(12, 21, 3.4, 5.6), IVORY)
    art.put(disc(17.8), IVORY)
    art.put(disc(16.8), LEATHER, False)
    art.put(arms(12, 20.2, 3.2, 4.4), IVORY, False)
    art.put(arms(12, 19.9, 1.9, 3.4), RED, False)
    return art


def order():
    art = Art()
    art.put(arms(12, 21.4, 3.6, 6.2), IVORY)
    art.put(disc(17.6), STEEL)
    art.put(disc(16.6), IRON, False)
    art.put(arms(12, 21.4, 3.6, 6.2), IVORY, False)
    art.put(arms(12, 20.3, 2.3, 4.6), DARK, False)
    for i in range(4):
        art.put(dot(i * 90 + 45, 15.8, 1), IVORY, False)
    return art


def papal():
    art = Art()
    art.put((abs(X) <= 1) & (Y > -26) & (Y < -16) | (abs(X) <= 3) & (abs(Y + 23) <= 1), BRONZE)
    art.put(disc(18.6), BRONZE)
    art.put(disc(17.6), WINE, False)
    for i in range(16):
        art.put(dot(i * 22.5 + 11.25, 15.9, 1), IVORY, False)
    return art


KINDS = (huaxia, west, arabic, youmu, india, japan, aztec, ojibwe, other, crusade, order, papal, islam)


def strips():
    return {"crest_" + kind.__name__: [kind().image()] for kind in KINDS}
