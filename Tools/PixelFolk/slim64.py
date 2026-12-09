# 第三稿：身形改瘦长(窄肩、收腰、手臂和身子之间留空、两脚分开站)，先试三人
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from officials64 import Fig, Mat, mix, SKIN, BLACK, WHITE, GOLD, IVORY, W, HERE
from PIL import Image, ImageDraw, ImageFont

FACE = [(26, 8), (37, 8), (38, 11), (38, 16), (37, 18), (34, 20), (31, 21), (28, 20), (26, 18), (25, 16), (25, 11)]


def head(f, hair, iris=(56, 38, 40), brow=(44, 30, 30)):
    f.ell((24, 3, 40, 20), hair)                 # 后脑
    f.ell((37, 11, 40, 16), SKIN)                # 耳
    F = f.poly(FACE, SKIN)
    for x, y in F:
        if x >= 35 and f.px[x, y][:3] == SKIN.base:
            f.set(x, y, SKIN.dark)
    lash = (34, 22, 26)
    for x0 in (27, 32):
        f.dots([(x0, 13), (x0 + 1, 13)], lash)
        f.set(x0, 14, iris)
        f.set(x0 + 1, 14, lash)
        f.dots([(x0, 11), (x0 + 1, 11)], brow)
    f.set(30, 16, SKIN.deep)
    f.dots([(29, 18), (30, 18)], (170, 92, 86))
    # 两鬓
    f.poly([(24, 9), (26, 9), (26, 15), (25, 16), (24, 14)], hair)
    f.poly([(37, 8), (39, 9), (39, 12), (37, 11)], hair)


def neck(f):
    f.rect((29, 19, 34, 24), SKIN, outline=False, shade=False)
    f.dots([(x, 20) for x in range(29, 35)], SKIN.dark)


def feet(f, mat=BLACK, boots=False):
    h = 54 if boots else 57
    f.poly([(25, h), (30, h), (30, 61), (23, 61), (24, 59)], mat)
    f.poly([(33, h), (38, h), (39, 60), (33, 60)], mat)


# ── 唐：幞头、紫色圆领缺胯袍、蹀躞带、乌皮靴，近手持笏 ──
def tang():
    f = Fig()
    robe = Mat((124, 84, 150))
    far = Mat(mix(robe.base, (20, 16, 40), 0.18))
    f.poly([(39, 8), (41, 8), (43, 26), (41, 26)], BLACK, shade=False)          # 幞头软脚
    feet(f, BLACK, boots=True)
    # 远臂(垂着)
    f.poly([(37, 23), (40, 24), (42, 30), (43, 40), (40, 41), (39, 31)], far)
    f.ell((39, 40, 43, 44), SKIN)
    # 袍身：窄肩收腰，下摆两侧开衩露出裤腿
    M = f.poly([(28, 22), (35, 22), (38, 24), (38, 33), (37, 37), (39, 47), (40, 56), (35, 57), (32, 52), (29, 57), (23, 56),
                (24, 47), (26, 37), (25, 33), (25, 24)], robe)
    f.line([(31, 38), (30, 56)], robe.dark, only=M)
    f.line([(35, 40), (37, 55)], robe.dark, only=M)
    f.ell((27, 18, 36, 26), robe)                                              # 圆领
    f.ell((29, 18, 34, 23), SKIN, outline=False, shade=False)
    f.rect((25, 36, 38, 37), BLACK, shade=False)                               # 蹀躞带
    f.dots([(27, 36), (30, 36), (33, 36), (36, 36)], GOLD.base)
    f.line([(28, 38), (28, 43)], BLACK.base)
    # 近臂：屈肘把笏举在胸前
    f.poly([(25, 23), (22, 25), (21, 31), (23, 35), (28, 34), (28, 31), (25, 31), (25, 27)], robe)
    f.rect((28, 22, 30, 34), IVORY)                                            # 笏
    f.ell((26, 30, 31, 35), SKIN)
    head(f, BLACK)
    f.ell((27, 0, 36, 7), BLACK)                                               # 巾子
    f.poly([(24, 4), (39, 4), (41, 7), (40, 10), (24, 10)], BLACK)
    return f


# ── 明：乌纱帽、绯色补服、玉带，双手垂身侧 ──
def ming():
    f = Fig()
    robe = Mat((182, 58, 56))
    far = Mat(mix(robe.base, (20, 16, 40), 0.18))
    feet(f)
    f.poly([(37, 23), (41, 25), (43, 33), (44, 46), (41, 48), (39, 40), (39, 30)], far)   # 远袖
    M = f.poly([(28, 22), (35, 22), (38, 24), (38, 35), (39, 46), (41, 57), (22, 57), (24, 46), (25, 35), (25, 24)], robe)
    f.line([(30, 40), (29, 56)], robe.dark, only=M)
    f.line([(35, 42), (37, 56)], robe.dark, only=M)
    f.ell((27, 18, 36, 26), robe)
    f.ell((29, 18, 34, 23), SKIN, outline=False, shade=False)
    f.dots([(x, 23) for x in range(29, 34)], WHITE.base)
    # 补子
    f.rect((26, 26, 37, 35), GOLD, shade=False)
    f.rect((27, 27, 36, 34), robe, outline=False, shade=False)
    f.dots([(29, 31), (30, 31), (31, 31), (32, 31), (30, 32), (31, 32), (28, 30)], (244, 240, 230))
    f.dots([(32, 30), (33, 29), (33, 28)], (40, 36, 44))
    f.set(34, 28, (210, 50, 44))
    # 玉带(松垂)
    f.line([(25, 37), (31, 39), (38, 37)], (226, 220, 170), 2)
    f.poly([(26, 23), (22, 25), (20, 33), (19, 46), (22, 48), (24, 40), (25, 30)], robe)   # 近袖
    f.ell((19, 46, 23, 50), SKIN)
    f.ell((40, 46, 44, 50), SKIN)
    head(f, BLACK)
    f.poly([(28, 0), (36, 0), (37, 2), (37, 6), (27, 6), (27, 2)], BLACK)      # 后山
    f.poly([(24, 4), (39, 4), (41, 7), (40, 10), (24, 10)], BLACK)
    f.ell((14, 3, 23, 7), BLACK)                                              # 两翅
    f.ell((41, 3, 50, 7), BLACK)
    return f


# ── 罗马：托加、月桂、近手执卷 ──
def rome():
    f = Fig()
    hair = Mat((116, 76, 48))
    tunic = Mat((222, 214, 194))
    for x0 in (24, 33):                                                         # 凉鞋
        f.rect((x0, 52, x0 + 4, 60), SKIN)
        f.line([(x0, 55), (x0 + 4, 55)], (112, 72, 40))
        f.line([(x0, 58), (x0 + 4, 58)], (112, 72, 40))
    f.poly([(37, 23), (40, 25), (42, 32), (42, 41), (39, 41), (39, 30)], SKIN)  # 远臂
    f.ell((38, 40, 42, 44), SKIN)
    M = f.poly([(28, 22), (35, 22), (38, 24), (38, 36), (40, 53), (23, 53), (25, 36), (25, 24)], tunic)
    # 托加：搭左肩、斜过身前，紫边
    T = f.poly([(33, 22), (38, 23), (40, 30), (41, 52), (36, 53), (33, 44), (24, 40), (25, 33), (31, 30)], WHITE)
    f.line([(25, 34), (31, 31), (34, 23)], (124, 48, 104), 2)
    f.line([(27, 38), (35, 42)], WHITE.dark, only=T)
    f.line([(37, 30), (38, 50)], WHITE.dark, only=T)
    f.poly([(25, 23), (22, 25), (21, 33), (24, 34), (25, 28)], SKIN)          # 近臂
    f.rect((19, 33, 22, 42), Mat((214, 190, 140)))                             # 卷轴
    f.ell((20, 33, 25, 38), SKIN)
    head(f, hair, iris=(66, 50, 38), brow=(90, 58, 36))
    f.poly([(24, 10), (25, 5), (30, 3), (36, 3), (40, 6), (40, 11), (36, 8), (33, 9), (30, 7), (27, 9)], hair)  # 短刘海
    f.line([(24, 7), (28, 4), (35, 4), (40, 7)], (96, 140, 70))
    f.dots([(25, 6), (28, 4), (32, 3), (36, 4), (39, 6)], (146, 186, 96))
    return f


def outline(img, c=(30, 20, 28, 255)):
    """整个人外缘一圈深色描边(脚下阴影不算)"""
    src = img.load()
    out = img.copy()
    o = out.load()
    solid = lambda x, y: 0 <= x < W and 0 <= y < W and src[x, y][3] == 255
    for x in range(W):
        for y in range(W):
            if not solid(x, y) and any(solid(x + dx, y + dy) for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1))):
                o[x, y] = c
    return out


SHEET = [('tang_slim', '唐·幞头紫袍', tang), ('ming_slim', '明·乌纱补服', ming), ('rome_slim', '罗马·托加', rome)]


def main():
    out = os.path.join(HERE, 'out')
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
    sheet.save(os.path.join(HERE, 'preview_slim.png'))
    print('ok')


if __name__ == '__main__':
    main()
