# 64×64 像素小人(HD-2D 风：大头短身约 2.8 头身、微侧身朝左、小眼、暖光左上、深色描边、脚下阴影)
# 各朝代、文明的官服样张。运行：python Tools/PixelFolk/officials64.py → out/*.png 与 preview.png
import os
from PIL import Image, ImageDraw, ImageFont

W = 64
HERE = os.path.dirname(os.path.abspath(__file__))


def mix(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


class Mat:
    """一种料子的四档：亮、底、暗、描边(暗部偏冷、亮部偏暖)"""
    def __init__(self, base, light=None, dark=None, line=None, deep=None):
        self.base = base
        self.light = light or mix(base, (255, 236, 200), 0.26)
        self.dark = dark or mix(base, (30, 24, 64), 0.30)
        self.deep = deep or mix(base, (24, 16, 48), 0.48)
        self.line = line or mix(base, (20, 12, 24), 0.74)


SKIN = Mat((238, 200, 168), (252, 222, 192), (206, 152, 126), (104, 58, 52), (178, 120, 104))
BLACK = Mat((52, 48, 60), (86, 82, 100), (36, 33, 44), (14, 12, 18), (26, 24, 32))
WHITE = Mat((232, 226, 212), (250, 246, 232), (190, 186, 196), (96, 88, 100), (160, 156, 172))
GOLD = Mat((214, 168, 72), (246, 214, 130), (166, 116, 44), (88, 52, 24), (130, 84, 34))
IVORY = Mat((226, 214, 184))


def flip(pts, cx=31.5):
    return [(round(2 * cx - x), y) for x, y in pts]


class Fig:
    def __init__(self):
        self.img = Image.new('RGBA', (W, W), (0, 0, 0, 0))
        self.px = self.img.load()
        # 脚下阴影
        sh = Image.new('RGBA', (W, W), (0, 0, 0, 0))
        ImageDraw.Draw(sh).ellipse((17, 58, 46, 63), fill=(20, 14, 30, 90))
        self.img.alpha_composite(sh)

    def set(self, x, y, c):
        if 0 <= x < W and 0 <= y < W:
            self.px[x, y] = tuple(c[:3]) + (255,)

    def mask(self, draw):
        m = Image.new('L', (W, W), 0)
        draw(ImageDraw.Draw(m))
        mp = m.load()
        return {(x, y) for x in range(W) for y in range(W) if mp[x, y]}

    def part(self, draw, mat, outline=True, shade=True):
        M = self.mask(draw) if callable(draw) else draw
        o = lambda x, y: (x, y) not in M
        for x, y in M:
            if outline and (o(x + 1, y) or o(x, y + 1)):
                c = mat.line
            elif outline and (o(x - 1, y) or o(x, y - 1)):
                # 迎光一侧的描边淡一些
                c = mix(mat.line, mat.dark, 0.55)
            elif shade and (o(x + 2, y) or o(x + 1, y + 2)):
                c = mat.deep
            elif shade and (o(x + 4, y) or o(x, y + 3)):
                c = mat.dark
            elif shade and (o(x - 2, y) or o(x, y - 2)):
                c = mat.light
            else:
                c = mat.base
            self.set(x, y, c)
        return M

    def poly(self, pts, mat, **kw):
        return self.part(lambda d: d.polygon(pts, fill=255), mat, **kw)

    def ell(self, box, mat, **kw):
        return self.part(lambda d: d.ellipse(box, fill=255), mat, **kw)

    def rect(self, box, mat, **kw):
        return self.part(lambda d: d.rectangle(box, fill=255), mat, **kw)

    def line(self, pts, c, width=1, only=None):
        for x, y in self.mask(lambda d: d.line(pts, fill=255, width=width)):
            if only is None or (x, y) in only:
                self.set(x, y, c)

    def dots(self, pts, c):
        for x, y in pts:
            self.set(x, y, c)


# ───────── 人体(微侧向左) ─────────
FACE = [(24, 9), (37, 9), (39, 12), (39, 18), (37, 21), (34, 23), (30, 24), (27, 23), (25, 21), (24, 19), (23, 18), (24, 16), (23, 13)]


def back_hair(f, hair, long=False):
    f.ell((21, 3, 42, 24), hair)
    if long:
        f.poly([(35, 14), (42, 16), (44, 30), (44, 40), (38, 40), (36, 26)], hair)


def neck(f):
    f.rect((27, 21, 34, 28), SKIN, outline=False, shade=False)
    f.dots([(x, 24) for x in range(27, 35)] + [(x, 25) for x in range(28, 35)], SKIN.dark)  # 下巴投影


def head(f, iris=(60, 40, 44), brow=(46, 32, 32), bald_front=False):
    f.ell((37, 13, 41, 19), SKIN)  # 耳
    f.dots([(39, 15), (39, 16)], SKIN.deep)
    F = f.poly(FACE, SKIN)
    # 面部转向：右半边脸颊稍暗
    for x, y in F:
        if x >= 36 and f.px[x, y][:3] == SKIN.base:
            f.set(x, y, SKIN.dark)
    lash = (36, 24, 28)
    for x0 in (25, 31):          # 近眼、远眼
        f.dots([(x0, 16), (x0 + 1, 16), (x0 + 2, 16)], lash)
        f.set(x0, 17, (250, 246, 240))
        f.set(x0 + 1, 17, iris)
        f.set(x0 + 2, 17, lash)
        f.dots([(x0, 14), (x0 + 1, 13), (x0 + 2, 13)], brow)
    f.set(24, 19, SKIN.deep)     # 鼻
    f.dots([(27, 21), (28, 21)], (176, 96, 88))
    f.dots([(26, 19), (35, 19)], (236, 162, 146))


def hair_front(f, hair, style):
    """额发；冠帽压额的只留两鬓"""
    if style == 'fringe':
        f.poly([(22, 13), (23, 7), (28, 4), (36, 4), (41, 8), (41, 14), (38, 11), (35, 12), (33, 10), (30, 12), (28, 10), (26, 12), (24, 11)], hair)
    elif style == 'side':
        f.poly([(22, 12), (23, 7), (28, 4), (36, 4), (41, 8), (41, 13), (37, 10), (31, 10), (26, 12)], hair)
    f.poly([(22, 10), (24, 10), (24, 17), (23, 19), (22, 16)], hair)       # 近鬓
    f.poly([(37, 9), (41, 10), (41, 15), (38, 13)], hair)                  # 远鬓压耳上


def shoes(f, mat=BLACK):
    f.ell((22, 57, 30, 62), mat)   # 前脚朝左
    f.ell((31, 57, 38, 61), mat)


# 袍身：前襟中线在 x=29(身子朝左)
def robe_body(f, mat, hem=59, flare=(20, 45)):
    return f.poly([(26, 25), (36, 25), (41, 27), (43, 31), (43, 41), (44, 50), (flare[1], hem - 2), (flare[1] - 2, hem),
                   (flare[0] + 2, hem), (flare[0], hem - 2), (21, 50), (21, 40), (21, 31), (23, 27)], mat)


def folds(f, M, mat, lines):
    for pts in lines:
        f.line(pts, mat.dark, only=M)


def wide_sleeves(f, mat, cuff, hy=42, big=0):
    """大袖：远袖先画在后，近袖压在身前，袖口在胸前合拢"""
    far = [(39, 27), (43, 29), (46 + big, 35), (47 + big, 43), (47 + big, 50), (45 + big, 54), (41, 54), (38, 50),
           (35, hy + 4), (33, hy + 2), (33, hy - 1), (36, hy - 5), (39, hy - 10)]
    Mf = f.poly(far, Mat(mix(mat.base, (20, 16, 40), 0.16)))
    near = [(24, 26), (20, 29), (17 - big, 35), (15 - big, 43), (15 - big, 50), (17 - big, 55), (22, 56), (25, 52),
            (27, hy + 5), (30, hy + 3), (31, hy), (28, hy - 4), (25, hy - 9)]
    Mn = f.poly(near, mat)
    folds(f, Mn, mat, [[(20, 34), (19, 48)], [(23, 38), (24, 50)]])
    folds(f, Mf, mat, [[(43, 36), (44, 48)]])
    f.line([(31, hy), (30, hy + 3), (27, hy + 5)], cuff.base)
    f.line([(33, hy - 1), (33, hy + 2), (35, hy + 4)], cuff.dark)


def narrow_sleeves(f, mat, cuff):
    far = [(39, 27), (43, 29), (44, 34), (44, 44), (39, 44), (39, 33)]
    f.poly(far, Mat(mix(mat.base, (20, 16, 40), 0.16)))
    f.poly([(39, 43), (45, 43), (45, 47), (42, 49), (39, 47)], cuff)
    near = [(24, 26), (20, 29), (19, 34), (19, 44), (24, 44), (24, 32)]
    f.poly(near, mat)
    f.poly([(18, 43), (24, 43), (24, 47), (21, 49), (18, 47)], cuff)


def hands(f, y):
    f.ell((28, y - 1, 35, y + 3), SKIN)
    f.dots([(30, y + 1), (31, y + 1)], SKIN.deep)


def hu(f, y0, y1, mat=IVORY):
    f.rect((29, y0, 32, y1), mat)


def round_collar(f, mat):
    f.ell((24, 21, 35, 31), mat)
    f.ell((26, 20, 33, 28), SKIN, outline=False, shade=False)
    f.dots([(x, 27) for x in range(27, 33)], SKIN.dark)


def cross_collar(f, trim):
    # 右衽：领缘从右颈斜到左腋
    f.poly([(31, 25), (35, 25), (27, 37), (24, 37), (24, 35)], trim)
    f.poly([(28, 25), (25, 25), (29, 30)], trim, outline=False)
    f.poly([(28, 25), (31, 25), (30, 28)], SKIN, outline=False, shade=False)


def patch(f, x0, y0, x1, y1, ground, edge=GOLD):
    f.rect((x0, y0, x1, y1), edge, shade=False)
    f.rect((x0 + 1, y0 + 1, x1 - 1, y1 - 1), ground, outline=False, shade=False)
    cx, cy = (x0 + x1) // 2, (y0 + y1) // 2
    f.dots([(cx - 2, cy), (cx - 1, cy), (cx, cy), (cx + 1, cy), (cx - 1, cy + 1), (cx, cy + 1), (cx - 3, cy - 1)], (244, 240, 230))
    f.dots([(cx + 1, cy - 1), (cx + 2, cy - 2), (cx + 2, cy - 3)], (40, 36, 44))
    f.set(cx + 3, cy - 3, (210, 50, 44))
    f.dots([(x0 + 1, y1 - 1), (x0 + 2, y1 - 1), (x1 - 1, y1 - 1), (x1 - 2, y1 - 1)], (110, 170, 200))


def belt(f, y, mat, studs=None):
    M = f.rect((21, y, 43, y + 1), mat, shade=False)
    if studs:
        f.dots([(x, y) for x in range(23, 43, 3)], studs)
    return M


# ───────── 各朝各国 ─────────
def han():
    f = Fig()
    robe, trim = Mat((60, 50, 62)), Mat((164, 64, 48))
    back_hair(f, BLACK)
    neck(f)
    M = robe_body(f, robe)
    folds(f, M, robe, [[(30, 46), (28, 57)], [(37, 46), (39, 57)]])
    cross_collar(f, trim)
    belt(f, 41, trim)
    wide_sleeves(f, robe, trim, hy=41)
    hu(f, 29, 41)
    hands(f, 40)
    head(f)
    hair_front(f, BLACK, 'bun')
    # 进贤冠：介帻 + 前高后低冠梁
    f.poly([(26, 8), (28, 0), (36, 0), (38, 8)], BLACK)
    f.line([(31, 1), (31, 7)], BLACK.light)
    f.line([(34, 1), (34, 7)], BLACK.light)
    f.poly([(22, 7), (41, 7), (42, 11), (22, 11)], BLACK)
    f.dots([(x, 10) for x in range(23, 41)], (164, 64, 48))
    shoes(f)
    return f


def tang():
    f = Fig()
    robe = Mat((122, 82, 146))   # 三品以上服紫
    f.poly([(40, 9), (43, 9), (45, 32), (42, 32)], BLACK, shade=False)   # 幞头软脚
    back_hair(f, BLACK)
    neck(f)
    M = robe_body(f, robe)
    folds(f, M, robe, [[(30, 46), (28, 57)], [(37, 46), (40, 57)]])
    round_collar(f, robe)
    belt(f, 42, BLACK, GOLD.base)
    wide_sleeves(f, robe, robe, hy=41)
    hu(f, 30, 42)
    hands(f, 41)
    head(f)
    hair_front(f, BLACK, 'bun')
    f.ell((27, 0, 37, 8), BLACK)                                 # 巾子
    f.poly([(23, 5), (40, 5), (43, 9), (42, 12), (22, 12)], BLACK)
    f.dots([(x, 11) for x in range(23, 42)], BLACK.dark)
    shoes(f)
    return f


def song():
    f = Fig()
    robe = Mat((178, 64, 58))     # 绯袍
    back_hair(f, BLACK)
    neck(f)
    M = robe_body(f, robe)
    folds(f, M, robe, [[(30, 46), (28, 57)], [(37, 46), (40, 57)]])
    round_collar(f, robe)
    f.line([(25, 26), (27, 29), (32, 29), (34, 26)], WHITE.base)   # 方心曲领
    f.rect((27, 29, 30, 32), WHITE, shade=False)
    wide_sleeves(f, robe, WHITE, hy=42, big=1)
    hu(f, 33, 43)
    hands(f, 42)
    head(f)
    hair_front(f, BLACK, 'bun')
    f.rect((0, 7, 63, 8), BLACK, outline=False, shade=False)       # 展脚
    f.dots([(0, 7), (63, 7), (0, 8), (63, 8)], BLACK.line)
    f.poly([(23, 1), (40, 1), (42, 3), (42, 12), (22, 12), (22, 3)], BLACK)
    f.line([(23, 6), (41, 6)], BLACK.dark)
    shoes(f)
    return f


def ming():
    f = Fig()
    robe = Mat((184, 56, 54))     # 一至四品绯袍
    back_hair(f, BLACK)
    neck(f)
    M = robe_body(f, robe)
    folds(f, M, robe, [[(30, 48), (28, 57)], [(37, 48), (40, 57)]])
    round_collar(f, robe)
    f.dots([(x, 27) for x in range(27, 33)], WHITE.base)           # 护领
    patch(f, 24, 31, 35, 41, Mat((184, 56, 54)))
    wide_sleeves(f, robe, robe, hy=45)
    hands(f, 46)
    head(f)
    hair_front(f, BLACK, 'bun')
    f.poly([(27, 0), (37, 0), (38, 2), (38, 8), (26, 8), (26, 2)], BLACK)   # 后山
    f.poly([(23, 6), (40, 6), (42, 9), (42, 12), (22, 12), (22, 9)], BLACK)  # 前屋
    f.ell((11, 5, 21, 9), BLACK)                                             # 两翅
    f.ell((42, 4, 51, 8), BLACK)
    shoes(f)
    return f


def qing():
    f = Fig()
    coat, inner = Mat((52, 58, 86)), Mat((70, 108, 164))
    neck(f)
    M = robe_body(f, inner)
    for y, c in ((56, (226, 226, 236)), (57, (92, 150, 196)), (58, (226, 226, 236))):
        f.dots([(x, y) for x in range(20, 46) if (x, y) in M and f.px[x, y][:3] != inner.line], c)
    f.poly([(26, 25), (36, 25), (41, 27), (43, 31), (43, 52), (21, 52), (21, 31), (23, 27)], coat)
    round_collar(f, coat)
    f.line([(29, 31), (29, 52)], coat.line)
    patch(f, 23, 32, 36, 43, coat)
    f.line([(29, 32), (29, 43)], GOLD.line)
    narrow_sleeves(f, coat, Mat((206, 210, 226)))
    beads = [(25, 29), (24, 32), (24, 35), (25, 38), (26, 41), (28, 43), (31, 43), (33, 41), (34, 38), (35, 35), (35, 32), (34, 29)]
    f.dots(beads, (156, 74, 44))
    f.dots([(29, 44), (30, 44)], (96, 160, 96))
    f.ell((21, 3, 42, 24), BLACK)                       # 后脑(辫子在后)
    head(f)
    f.dots([(x, 10) for x in range(25, 37)], SKIN.light)  # 剃发前额
    f.poly([(44, 3), (49, 5), (49, 14), (45, 9)], Mat((60, 116, 104)))   # 花翎
    f.set(47, 7, (40, 80, 160))
    f.set(47, 8, (230, 190, 70))
    f.poly([(26, 2), (37, 2), (40, 5), (41, 9), (22, 9), (23, 5)], Mat((196, 52, 48)))
    for x in (27, 31, 35):
        f.line([(x, 3), (x - 1, 8)], (140, 30, 30))
    f.ell((19, 6, 44, 12), Mat((78, 58, 44)))
    f.dots([(31, 0), (32, 0), (31, 1), (32, 1)], (214, 56, 50))
    f.dots([(30, 2), (33, 2)], GOLD.base)
    shoes(f)
    return f


def japan():
    f = Fig()
    robe = Mat((48, 44, 56))      # 四位以上黑袍
    f.line([(36, 1), (41, 1), (44, 4), (45, 10)], BLACK.line, 2)    # 垂纓
    back_hair(f, BLACK)
    neck(f)
    f.rect((22, 50, 42, 59), WHITE)                                  # 表袴
    f.line([(31, 51), (31, 59)], WHITE.dark)
    M = robe_body(f, robe, hem=52, flare=(20, 44))
    round_collar(f, robe)
    f.dots([(x, 27) for x in range(27, 33)], WHITE.base)
    f.rect((21, 47, 43, 49), Mat((84, 76, 96)), shade=False)         # 襴
    wide_sleeves(f, robe, Mat((150, 50, 56)), hy=41, big=3)
    hu(f, 30, 42, Mat((176, 138, 92)))
    hands(f, 41)
    head(f)
    hair_front(f, BLACK, 'bun')
    f.ell((28, 0, 36, 7), BLACK)                                     # 巾子
    f.poly([(24, 5), (39, 5), (41, 8), (41, 11), (23, 11)], BLACK)
    shoes(f, Mat((64, 54, 46)))
    return f


def rome():
    f = Fig()
    hair = Mat((118, 78, 50))
    back_hair(f, hair)
    neck(f)
    M = robe_body(f, Mat((228, 220, 200)), hem=56, flare=(21, 43))
    f.poly([(40, 28), (44, 31), (45, 43), (42, 45), (41, 34)], SKIN)          # 远臂
    f.poly([(32, 25), (39, 26), (43, 30), (45, 42), (45, 52), (40, 56), (35, 50), (19, 44), (21, 35), (28, 33)], WHITE)  # 托加
    f.line([(21, 36), (28, 34), (33, 26)], (124, 48, 104), 2)                  # 紫边
    f.line([(24, 40), (35, 45)], WHITE.dark)
    f.line([(38, 33), (40, 48)], WHITE.dark)
    f.poly([(23, 27), (20, 30), (19, 40), (22, 40), (23, 32)], SKIN)          # 近臂
    f.rect((16, 39, 19, 48), Mat((214, 190, 140)))                             # 卷轴
    f.ell((18, 39, 23, 44), SKIN)
    head(f, iris=(70, 52, 40), brow=(90, 58, 36))
    hair_front(f, hair, 'fringe')
    f.line([(22, 8), (27, 5), (36, 5), (41, 8)], (96, 140, 70))               # 月桂
    f.dots([(23, 7), (26, 6), (30, 5), (34, 5), (38, 6), (40, 7)], (140, 180, 90))
    for x0 in (22, 31):
        f.ell((x0, 57, x0 + 7, 62), SKIN)
        f.line([(x0 + 1, 59), (x0 + 6, 59)], (112, 72, 40))
        f.line([(x0 + 1, 61), (x0 + 6, 61)], (112, 72, 40))
    return f


def abbasid():
    f = Fig()
    coat = Mat((50, 46, 54))      # 阿拔斯尚黑
    back_hair(f, BLACK)
    neck(f)
    f.rect((26, 27, 32, 59), WHITE)                                    # 内衫
    f.poly([(31, 25), (36, 25), (41, 27), (43, 31), (43, 41), (44, 50), (45, 57), (43, 59), (33, 59), (33, 30)], coat)
    f.poly([(26, 25), (23, 27), (21, 31), (21, 50), (20, 57), (22, 59), (25, 59), (25, 30)], coat)
    f.line([(25, 30), (25, 59)], GOLD.base)
    f.line([(33, 30), (33, 59)], GOLD.base)
    belt(f, 42, Mat((48, 118, 92)))
    wide_sleeves(f, coat, GOLD, hy=45)
    f.line([(17, 37), (21, 33)], GOLD.base, 2)                          # 提拉兹金带
    f.line([(43, 33), (46, 37)], GOLD.dark, 2)
    hands(f, 46)
    head(f)
    f.poly([(24, 20), (27, 22), (32, 22), (36, 20), (36, 23), (33, 26), (28, 26), (25, 23)], BLACK, shade=False)  # 短须
    f.dots([(27, 21), (28, 21)], (176, 96, 88))
    hair_front(f, BLACK, 'bun')
    f.ell((19, 0, 43, 12), WHITE)                                       # 缠头巾
    for k in range(4):
        f.line([(21 + k * 5, 10), (27 + k * 5, 1)], WHITE.dark)
    f.poly([(40, 7), (45, 9), (46, 21), (42, 18)], WHITE)
    shoes(f, Mat((172, 132, 62)))
    return f


def europe():
    f = Fig()
    robe, hair = Mat((164, 48, 52)), Mat((142, 94, 54))
    back_hair(f, hair)
    f.poly([(36, 12), (43, 14), (43, 25), (38, 26)], hair)               # 齐耳发
    neck(f)
    M = robe_body(f, robe, flare=(19, 46))
    folds(f, M, robe, [[(30, 46), (28, 57)], [(37, 46), (40, 57)]])
    wide_sleeves(f, robe, WHITE, hy=45)
    f.poly([(29, 24), (36, 24), (43, 28), (45, 35), (29, 37), (18, 35), (20, 28), (24, 25)], WHITE)  # 白鼬皮披肩
    f.dots([(23, 30), (27, 33), (34, 30), (39, 33), (21, 34), (31, 35), (42, 32)], (30, 28, 34))
    f.dots([(22, 36), (24, 38), (26, 40), (28, 41), (31, 41), (33, 40), (35, 38), (37, 36)], GOLD.base)   # 金链
    f.ell((28, 41, 31, 44), GOLD)
    hands(f, 46)
    head(f, iris=(64, 92, 136), brow=(104, 64, 36))
    hair_front(f, hair, 'fringe')
    f.ell((19, 1, 44, 9), BLACK)                                        # 黑丝绒帽
    f.rect((22, 6, 41, 9), BLACK, shade=False)
    shoes(f)
    return f


SHEET = [
    ('han', '汉·进贤冠深衣', han), ('tang', '唐·幞头紫袍', tang), ('song', '宋·展脚幞头绯袍', song),
    ('ming', '明·乌纱补服', ming), ('qing', '清·暖帽补褂', qing), ('heian', '日本·束带', japan),
    ('rome', '罗马·元老托加', rome), ('abbasid', '阿拔斯·维齐尔', abbasid), ('europe', '神罗·宰相', europe),
]


def main():
    out = os.path.join(HERE, 'out')
    os.makedirs(out, exist_ok=True)
    S, cols, pad, label = 5, 3, 16, 30
    cell = W * S
    rows = (len(SHEET) + cols - 1) // cols
    sheet = Image.new('RGBA', (cols * (cell + pad) + pad, rows * (cell + pad + label) + pad), (40, 36, 44, 255))
    font = ImageFont.truetype('C:/Windows/Fonts/msyh.ttc', 18)
    d = ImageDraw.Draw(sheet)
    for i, (key, name, fn) in enumerate(SHEET):
        img = fn().img
        img.save(os.path.join(out, key + '.png'))
        x = pad + (i % cols) * (cell + pad)
        y = pad + (i // cols) * (cell + pad + label)
        d.rectangle((x, y, x + cell - 1, y + cell - 1), fill=(118, 108, 92, 255))
        sheet.alpha_composite(img.resize((cell, cell), Image.NEAREST), (x, y))
        d.text((x + cell // 2, y + cell + 4), name, fill=(240, 226, 190), font=font, anchor='mt')
    sheet.save(os.path.join(HERE, 'preview.png'))
    print('ok', len(SHEET))


if __name__ == '__main__':
    main()
