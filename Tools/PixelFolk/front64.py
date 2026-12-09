# 第四稿：日式二次元、正面站(头发服饰脚都朝前)、约 3.5 头身(颅顶 y4 → 下巴 y20 → 脚底 y60)
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from officials64 import Fig, Mat, mix, SKIN, BLACK, WHITE, GOLD, IVORY, W, HERE
from slim64 import outline
from PIL import Image, ImageDraw, ImageFont


def sym(right):
    return right + [(63 - x, y) for x, y in reversed(right)]


def mirror(pts):
    return [(63 - x, y) for x, y in pts]


FACE = sym([(32, 6), (35, 6), (37, 8), (38, 11), (38, 14), (37, 16), (35, 18), (33, 20)])


def eyes(f, iris):
    """二次元大眼：粗上睫毛带眼尾、深瞳、左上高光、下半透亮"""
    dark, mid, light = mix(iris, (20, 10, 30), 0.35), iris, mix(iris, (255, 236, 200), 0.55)
    lash = (30, 18, 26)
    for x0, lx, wing in ((34, range(33, 38), 37), (27, range(26, 31), 26)):
        f.dots([(x, 10) for x in lx[1:-1]] + [(x, 11) for x in lx] + [(wing, 12)], lash)
        f.dots([(x0, 12), (x0 + 1, 12), (x0 + 2, 12)], dark)
        f.set(x0, 12, (255, 255, 255))
        f.dots([(x0, 13), (x0 + 1, 13), (x0 + 2, 13)], mid)
        f.set(x0 + 2, 13, dark)
        f.dots([(x0, 14), (x0 + 1, 14), (x0 + 2, 14)], light)
        f.set(x0 + 1, 14, (255, 250, 240))


def face(f, iris=(150, 70, 60), hair=BLACK):
    f.ell((23, 10, 26, 15), SKIN)    # 耳
    f.ell((37, 10, 40, 15), SKIN)
    F = f.poly(FACE, SKIN, shade=False)
    for x, y in F:                                   # 只在右缘、下巴留一道阴影
        if f.px[x, y][:3] == SKIN.base and ((x + 1, y) not in F or (x + 2, y) not in F and y > 12 or (x, y + 2) not in F):
            f.set(x, y, SKIN.dark)
    eyes(f, iris)
    f.dots([(31, 17), (32, 17)], (214, 120, 116))
    f.dots([(27, 15), (28, 15), (35, 15), (36, 15)], (252, 188, 178))


def brows(f, c):
    f.dots([(27, 9), (28, 9), (29, 9), (34, 9), (35, 9), (36, 9)], c)


def back_hair(f, hair, long=False, tied=False):
    """tied：束发戴冠，后头只露一圈，不成披发"""
    f.ell((24, 3, 39, 15) if tied else (22, 2, 41, 21), hair)
    if long:
        f.poly(sym([(32, 12), (40, 12), (42, 22), (42, 34), (38, 33), (32, 30)]), hair)


def bangs(f, hair, cover=True):
    """齐眉碎刘海(有冠帽的只露两鬓)"""
    if cover:
        f.poly(sym([(32, 3), (36, 3), (39, 6), (40, 10), (39, 16), (38, 12), (37, 9), (36, 11), (34, 8), (33, 10), (32, 8)]), hair)
        f.dots([(x, 5) for x in range(27, 37)], hair.light)       # 发顶高光环
    low = 17 if cover else 13
    for X in ((lambda x: x), (lambda x: 63 - x)):                  # 两鬓
        f.poly([(X(38), 8), (X(39), 8), (X(39), low), (X(38), low - 2)], hair)


def neck(f):
    f.rect((29, 18, 34, 23), SKIN, outline=False, shade=False)
    f.dots([(x, 19) for x in range(29, 35)] + [(29, 20), (34, 20)], SKIN.dark)


def shoes(f, mat=BLACK):
    f.poly([(26, 56), (30, 56), (31, 60), (25, 60)], mat)
    f.poly([(33, 56), (37, 56), (38, 60), (32, 60)], mat)


def robe(f, mat, hem=57, flare=40):
    return f.poly(sym([(32, 21), (35, 21), (37, 23), (37, 35), (38, 45), (flare, hem), (32, hem)]), mat)


def arms(f, mat, wide=False, cuff=None):
    """两臂垂在身侧；宽袖从肘往下垂成袖袋"""
    # 手腕齐裆(约 y37)；宽袖的袖袋垂得比手低
    if wide:
        r = [(37, 22), (39, 23), (41, 27), (43, 33), (44, 41), (43, 44), (39, 44), (38, 36), (38, 29)]
    else:
        r = [(37, 22), (39, 23), (41, 27), (41, 37), (39, 37), (39, 31), (38, 27)]
    for pts in (r, mirror(r)):
        f.poly(pts, mat)
    hy = 38 if wide else 36
    if cuff:
        for X in ((lambda x: x), (lambda x: 63 - x)):
            f.line([(X(39), hy), (X(42), hy)], cuff.base)
    for X in ((lambda x: x), (lambda x: 63 - x)):
        a, b = sorted((X(38), X(41)))
        f.ell((a, hy, b, hy + 3), SKIN)


def round_collar(f, mat):
    f.ell((25, 18, 38, 27), mat)
    f.ell((27, 17, 36, 25), SKIN, outline=False, shade=False)
    f.dots([(x, 19) for x in range(29, 35)], SKIN.dark)


def patch(f, ground):
    f.rect((26, 26, 37, 35), GOLD, shade=False)
    f.rect((27, 27, 36, 34), ground, outline=False, shade=False)
    f.dots([(29, 31), (30, 31), (31, 31), (32, 31), (30, 32), (31, 32), (28, 30)], (244, 240, 230))
    f.dots([(32, 30), (33, 29), (33, 28)], (40, 36, 44))
    f.set(34, 28, (210, 50, 44))
    f.dots([(27, 34), (28, 34), (35, 34), (36, 34)], (110, 170, 200))


# ── 唐：幞头、紫色圆领袍、蹀躞带、乌皮靴 ──
def tang():
    f = Fig()
    m = Mat((126, 84, 156))
    back_hair(f, BLACK, tied=True)
    neck(f)
    shoes(f)
    f.rect((26, 50, 37, 57), BLACK)                     # 靴筒
    M = robe(f, m, hem=53, flare=39)
    f.line([(31, 37), (31, 53)], m.dark, only=M)
    round_collar(f, m)
    f.rect((25, 35, 38, 36), BLACK, shade=False)
    f.dots([(27, 35), (30, 35), (33, 35), (36, 35)], GOLD.base)
    arms(f, m)
    face(f)
    bangs(f, BLACK, cover=False)
    brows(f, (40, 30, 34))
    f.ell((27, 0, 36, 7), BLACK)                        # 巾子
    f.poly(sym([(32, 3), (38, 3), (40, 6), (40, 9), (32, 9)]), BLACK)
    f.dots([(x, 8) for x in range(24, 40)], BLACK.dark)
    return f


# ── 明：乌纱帽、绯色补服、宽袖、玉带 ──
def ming():
    f = Fig()
    m = Mat((188, 58, 58))
    back_hair(f, BLACK, tied=True)
    neck(f)
    shoes(f)
    M = robe(f, m, flare=41)
    f.line([(29, 38), (28, 56)], m.dark, only=M)
    f.line([(34, 38), (35, 56)], m.dark, only=M)
    round_collar(f, m)
    f.dots([(x, 24) for x in range(28, 36)], WHITE.base)
    patch(f, m)
    f.line([(25, 37), (31, 39), (32, 39), (38, 37)], (226, 220, 170), 2)
    arms(f, m, wide=True)
    face(f)
    bangs(f, BLACK, cover=False)
    brows(f, (40, 30, 34))
    f.poly(sym([(32, 0), (35, 0), (36, 2), (36, 5), (32, 5)]), BLACK)          # 后山
    f.poly(sym([(32, 3), (38, 3), (40, 6), (40, 9), (32, 9)]), BLACK)          # 前屋
    f.ell((13, 3, 22, 6), BLACK)
    f.ell((41, 3, 50, 6), BLACK)
    return f


# ── 清：暖帽红缨顶珠、石青补褂、马蹄袖、朝珠 ──
def qing():
    f = Fig()
    coat, inner = Mat((50, 58, 92)), Mat((74, 114, 172))
    f.poly([(42, 2), (46, 4), (46, 13), (43, 8)], Mat((60, 116, 104)))        # 花翎
    f.set(44, 6, (40, 80, 160))
    f.set(44, 7, (230, 190, 70))
    back_hair(f, BLACK, tied=True)
    neck(f)
    shoes(f)
    M = robe(f, inner, flare=40)
    for y, c in ((54, (226, 226, 236)), (55, (92, 150, 196)), (56, (226, 226, 236))):
        f.dots([(x, y) for x in range(22, 42) if (x, y) in M and f.px[x, y][:3] != inner.line], c)
    f.poly(sym([(32, 21), (35, 21), (37, 23), (37, 35), (38, 47), (32, 47)]), coat)
    round_collar(f, coat)
    f.line([(31, 26), (31, 47)], coat.line)
    patch(f, coat)
    f.line([(31, 27), (31, 34)], GOLD.line)
    arms(f, coat, cuff=None)
    for X in ((lambda x: x), (lambda x: 63 - x)):        # 马蹄袖
        a, b = sorted((X(38), X(42)))
        f.ell((a, 34, b, 39), Mat((208, 212, 228)))
    beads = [(27, 24), (26, 27), (26, 30), (27, 33), (28, 36), (30, 38), (33, 38), (35, 36), (36, 33), (37, 30), (37, 27), (36, 24)]
    f.dots(beads, (156, 74, 44))
    f.dots([(31, 39), (32, 39)], (96, 160, 96))
    face(f)
    f.dots([(x, 7) for x in range(27, 37)], SKIN.light)
    brows(f, (40, 30, 34))
    f.poly(sym([(32, 1), (35, 1), (38, 4), (39, 7), (32, 7)]), Mat((200, 52, 50)))
    for x in (28, 31, 35):
        f.line([(x, 2), (x, 6)], (144, 30, 34))
    f.ell((20, 5, 43, 10), Mat((80, 60, 46)))
    f.dots([(31, 0), (32, 0)], (214, 56, 50))
    return f


# ── 罗马：月桂、白托加紫边、凉鞋 ──
def rome():
    f = Fig()
    hair = Mat((132, 86, 54))
    back_hair(f, hair)
    neck(f)
    for x0 in (26, 33):
        f.rect((x0, 50, x0 + 4, 59), SKIN)
        f.line([(x0, 53), (x0 + 4, 53)], (112, 72, 40))
        f.line([(x0, 56), (x0 + 4, 56)], (112, 72, 40))
    robe(f, Mat((224, 216, 196)), hem=52, flare=39)
    arms(f, SKIN)
    T = f.poly([(33, 21), (37, 22), (40, 27), (41, 46), (39, 52), (36, 52), (35, 44), (25, 39), (26, 33), (31, 29)], WHITE)  # 托加
    f.line([(26, 33), (31, 30), (34, 22)], (126, 50, 110), 2)
    f.line([(28, 37), (35, 41)], WHITE.dark, only=T)
    f.line([(38, 30), (39, 48)], WHITE.dark, only=T)
    face(f, iris=(70, 120, 90))
    bangs(f, hair)
    brows(f, (96, 60, 38))
    f.line([(23, 7), (27, 4), (36, 4), (40, 7)], (96, 140, 70))
    f.dots([(24, 6), (27, 4), (31, 3), (35, 4), (39, 6)], (146, 186, 96))
    return f


SHEET = [('tang', '唐·幞头紫袍', tang), ('ming', '明·乌纱补服', ming), ('qing', '清·暖帽补褂', qing), ('rome', '罗马·托加', rome)]


def main():
    out = os.path.join(HERE, 'out_front')
    os.makedirs(out, exist_ok=True)
    S, pad, label = 6, 16, 30
    cell = W * S
    sheet = Image.new('RGBA', (len(SHEET) * (cell + pad) + pad, cell + pad * 2 + label), (40, 36, 44, 255))
    font = ImageFont.truetype('C:/Windows/Fonts/msyh.ttc', 20)
    d = ImageDraw.Draw(sheet)
    for i, (key, name, fn) in enumerate(SHEET):
        img = outline(fn().img)
        img.save(os.path.join(out, key + '.png'))
        x = pad + i * (cell + pad)
        d.rectangle((x, pad, x + cell - 1, pad + cell - 1), fill=(118, 108, 92, 255))
        sheet.alpha_composite(img.resize((cell, cell), Image.NEAREST), (x, pad))
        d.text((x + cell // 2, pad + cell + 4), name, fill=(240, 226, 190), font=font, anchor='mt')
    sheet.save(os.path.join(HERE, 'preview_front.png'))
    print('ok')


if __name__ == '__main__':
    main()
