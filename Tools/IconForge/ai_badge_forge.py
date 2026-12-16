# AI 执政的徽记(见 Scripts/UI/Components/Map/AiRulerBadge.cs)：各家 AI 一个图形，外圈颜色是状态。
# 青圈 on 执政中，金圈 think 正在筹划，灰圈 off 没有回话。图形按 8 倍画好再缩，落到 34 像素，边缘收成硬像素。
# 输出 GameResources/ui/shell/ai/<接口>_<状态>.png；加 --sheet 路径 另出一张放大的对照图。
import math, os, re, sys
from PIL import Image, ImageDraw

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
OUT = os.path.join(ROOT, 'GameResources', 'ui', 'shell', 'ai')
N, K = 34, 8
S = N * K
C = S / 2
RINGS = {'on': (79, 176, 164), 'think': (222, 168, 66), 'off': (116, 120, 108)}
FACE = {'deepseek': (240, 243, 255), 'qwen': (244, 240, 255), 'kimi': (18, 20, 26), 'openai': (246, 246, 244), 'gemini': (248, 249, 255),
        'ollama': (246, 246, 244), 'custom': (27, 38, 36), 'relay': (92, 30, 22)}


def polar(r, a):
    return C + r * K * math.cos(math.radians(a)), C + r * K * math.sin(math.radians(a))


def at(x, y):
    return C + x * K, C + y * K


def curve(points, steps=14):
    """闭合的平滑曲线(Catmull-Rom)，points 是以圆心为原点的像素坐标"""
    out, n = [], len(points)
    for i in range(n):
        p0, p1, p2, p3 = (points[(i + j - 1) % n] for j in range(4))
        for s in range(steps):
            t = s / steps
            out.append(at(*(0.5 * (2 * p1[a] + (p2[a] - p0[a]) * t + (2 * p0[a] - 5 * p1[a] + 4 * p2[a] - p3[a]) * t * t +
                                   (3 * p1[a] - p0[a] - 3 * p2[a] + p3[a]) * t ** 3) for a in (0, 1))))
    return out


def deepseek(d, im):
    blue = (77, 107, 254)
    # 圆滚滚的身子朝左，尾巴在右上分叉
    d.polygon(curve([(-9.6, 0.4), (-8.4, -4.2), (-4.6, -6.6), (-0.2, -5.6), (2.8, -2.4), (5.4, -1.6), (7.0, -3.6), (6.6, -6.6),
                     (8.6, -5.6), (10.4, -7.0), (10.2, -3.4), (8.2, -0.6), (6.4, 3.0), (2.8, 6.8), (-2.6, 7.6), (-7.4, 5.2)]), fill=blue)
    # 白肚皮
    d.polygon(curve([(-8.2, 1.6), (-5.4, 0.6), (-2.6, 2.4), (0.0, 5.0), (1.2, 6.6), (-2.6, 6.8), (-6.4, 4.8)]), fill=FACE['deepseek'])
    d.ellipse([*at(-5.6, -3.4), *at(-3.2, -1.0)], fill=FACE['deepseek'])


def qwen(d, im):
    # 六瓣回旋的六角星
    deep, light = (97, 92, 237), (151, 143, 255)
    for i in range(6):
        a = i * 60 - 90
        d.polygon([polar(10.2, a - 17), polar(10.2, a + 17), polar(5.2, a + 60), polar(4.0, a + 14)], fill=deep if i % 2 == 0 else light)
    d.polygon([polar(3.4, i * 120 + 30) for i in range(3)], fill=deep)


def kimi(d, im):
    white = (250, 250, 250)
    d.rectangle([*at(-7.2, -7.4), *at(-3.6, 8)], fill=white)
    d.polygon([at(-3.6, 1.6), at(2.2, -7.4), at(6.4, -7.4), at(-0.4, 2.4)], fill=white)
    d.polygon([at(-2.8, 1.2), at(0.6, -1.8), at(6.8, 8), at(2.4, 8)], fill=white)
    d.ellipse([*at(6.2, -9.6), *at(9.8, -6.0)], fill=(30, 120, 255))


KNOT = ('M22.2819 9.8211a5.9847 5.9847 0 0 0-.5157-4.9108 6.0462 6.0462 0 0 0-6.5098-2.9A6.0651 6.0651 0 0 0 4.9807 4.1818a5.9847 5.9847 0 0 0-3.9977 2.9 '
        '6.0462 6.0462 0 0 0 .7427 7.0966 5.98 5.98 0 0 0 .511 4.9107 6.051 6.051 0 0 0 6.5146 2.9001A5.9847 5.9847 0 0 0 13.2599 24a6.0557 6.0557 0 0 0 '
        '5.7718-4.2058 5.9894 5.9894 0 0 0 3.9977-2.9001 6.0557 6.0557 0 0 0-.7475-7.0729zm-9.022 12.6081a4.4755 4.4755 0 0 1-2.8764-1.0408l.1419-.0804 '
        '4.7783-2.7582a.7948.7948 0 0 0 .3927-.6813v-6.7369l2.02 1.1686a.071.071 0 0 1 .038.052v5.5826a4.504 4.504 0 0 1-4.4945 4.4944zm-9.6607-4.1254a4.4708 '
        '4.4708 0 0 1-.5346-3.0137l.142.0852 4.783 2.7582a.7712.7712 0 0 0 .7806 0l5.8428-3.3685v2.3324a.0804.0804 0 0 1-.0332.0615L9.74 19.9502a4.4992 4.4992 0 '
        '0 1-6.1408-1.6464zM2.3408 7.8956a4.485 4.485 0 0 1 2.3655-1.9728V11.6a.7664.7664 0 0 0 .3879.6765l5.8144 3.3543-2.0201 1.1685a.0757.0757 0 0 1-.071 '
        '0l-4.8303-2.7865A4.504 4.504 0 0 1 2.3408 7.872zm16.5963 3.8558L13.1038 8.364 15.1192 7.2a.0757.0757 0 0 1 .071 0l4.8303 2.7913a4.4944 4.4944 0 0 '
        '1-.6765 8.1042v-5.6772a.79.79 0 0 0-.407-.667zm2.0107-3.0231l-.142-.0852-4.7735-2.7818a.7759.7759 0 0 0-.7854 0L9.409 9.2297V6.8974a.0662.0662 0 0 1 '
        '.0284-.0615l4.8303-2.7866a4.4992 4.4992 0 0 1 6.6802 4.66zM8.3065 12.863l-2.02-1.1638a.0804.0804 0 0 1-.038-.0567V6.0742a4.4992 4.4992 0 0 1 '
        '7.3757-3.4537l-.142.0805L8.704 5.459a.7948.7948 0 0 0-.3927.6813zm1.0976-2.3654l2.602-1.4998 2.6069 1.4998v2.9994l-2.5974 1.4997-2.6067-1.4997Z')


def outline(path):
    """把只用到 M L H V A Z 的 SVG 轮廓拆成一圈圈的点"""
    tokens = re.findall(r'[a-zA-Z]|[-+]?(?:\d*\.\d+|\d+)', path)
    rings, ring, cmd, i, x, y = [], [], '', 0, 0., 0.
    while i < len(tokens):
        if tokens[i].isalpha():
            cmd = tokens[i]
            i += 1
        rel, kind = cmd.islower(), cmd.upper()
        if kind == 'Z':
            x, y = ring[0]
            rings.append(ring)
            ring = []
            continue
        count = {'M': 2, 'L': 2, 'H': 1, 'V': 1, 'A': 7}[kind]
        v = [float(t) for t in tokens[i:i + count]]
        i += count
        ox, oy = (x, y) if rel else (0., 0.)
        if kind == 'H':
            nx, ny = ox + v[0], y
        elif kind == 'V':
            nx, ny = x, oy + v[0]
        else:
            nx, ny = ox + v[-2], oy + v[-1]
        if not ring and kind != 'M':
            ring.append((x, y))
        if kind == 'A' and (nx, ny) != (x, y):
            r, half = v[0], math.hypot(nx - x, ny - y) / 2
            r = max(r, half)
            side = -1 if v[3] == v[4] else 1
            h = side * math.sqrt(max(0, r * r - half * half)) / (2 * half)
            cx, cy = (x + nx) / 2 - (ny - y) * h, (y + ny) / 2 + (nx - x) * h
            a0, a1 = math.atan2(y - cy, x - cx), math.atan2(ny - cy, nx - cx)
            if v[4] and a1 < a0:
                a1 += 2 * math.pi
            if not v[4] and a1 > a0:
                a1 -= 2 * math.pi
            ring += [(cx + r * math.cos(a0 + (a1 - a0) * s / 12), cy + r * math.sin(a0 + (a1 - a0) * s / 12)) for s in range(1, 12)]
        ring.append((nx, ny))
        x, y = nx, ny
    return rings


def openai(d, im):
    # 花结：外圈涂黑，里头各块再挖空
    for i, ring in enumerate(outline(KNOT)):
        d.polygon([at((x - 12) * .92, (y - 12) * .92) for x, y in ring], fill=(18, 18, 18) if i == 0 else FACE['openai'])


def gemini(d, im):
    # 四角凹边的星，左红上黄过渡到蓝
    star = []
    for i in range(4):
        for s in range(24):
            t = s / 24 * math.pi / 2
            x, y = 10.6 * (1 - math.sin(t)), 10.6 * (1 - math.cos(t))
            for _ in range(i):
                x, y = -y, x
            star.append(at(x, y))
    mask = Image.new('L', im.size)
    ImageDraw.Draw(mask).polygon(star, fill=255)
    hue = Image.new('RGBA', im.size)
    px = hue.load()
    for y in range(0, S):
        for x in range(0, S):
            u, v = (x - C) / K / 10.6, (y - C) / K / 10.6
            red, gold, green = max(0, -v * 1.5 - .15), max(0, -u * 1.5 - .15), max(0, v * 1.5 - .25)
            red, gold, green = min(1, red), min(1, gold), min(1, green)
            rest = max(0, 1 - red - gold - green)
            px[x, y] = tuple(min(255, int(red * r + gold * g + green * n + rest * b)) for r, g, n, b in
                             zip((240, 72, 60), (251, 188, 5), (40, 180, 90), (49, 110, 245))) + (255,)
    im.paste(hue, (0, 0), mask)


def ollama(d, im):
    ink, face = (20, 20, 20), FACE['ollama']
    for s in (-1, 1):
        d.ellipse([*at(min(s * 2.4, s * 6.4), -10.2), *at(max(s * 2.4, s * 6.4), -1.4)], fill=ink)
        d.ellipse([*at(min(s * 3.8, s * 5.2), -8.4), *at(max(s * 3.8, s * 5.2), -3.6)], fill=face)
    d.rounded_rectangle([*at(-7.4, -5.0), *at(7.4, 10.0)], radius=6 * K, fill=ink)
    d.rounded_rectangle([*at(-5.6, -3.2), *at(5.6, 10.0)], radius=5 * K, fill=face)
    for s in (-1, 1):
        d.ellipse([*at(s * 3.6 - 1.0, -0.6), *at(s * 3.6 + 1.0, 1.4)], fill=ink)
    d.ellipse([*at(-3.2, 1.4), *at(3.2, 6.4)], fill=ink)
    d.ellipse([*at(-1.9, 2.6), *at(1.9, 5.2)], fill=face)
    d.rectangle([*at(-.5, 3.2), *at(.5, 4.4)], fill=ink)


def custom(d, im):
    # 自填接口：一枚芯片
    ink = (201, 245, 234)
    for p in (-4.2, 0, 4.2):
        for x0, y0, x1, y1 in ((p - .8, -9.6, p + .8, 9.6), (-9.6, p - .8, 9.6, p + .8)):
            d.rectangle([*at(x0, y0), *at(x1, y1)], fill=ink)
    d.rounded_rectangle([*at(-7.2, -7.2), *at(7.2, 7.2)], radius=1.6 * K, fill=ink)
    d.rectangle([*at(-5.2, -5.2), *at(5.2, 5.2)], fill=FACE['custom'])
    d.rectangle([*at(-2.4, -2.4), *at(2.4, 2.4)], fill=ink)


def relay(d, im):
    # 充值：一枚方孔铜钱
    rim, body, dark = (244, 208, 112), (206, 158, 66), (112, 74, 26)
    d.ellipse([*at(-9.8, -9.8), *at(9.8, 9.8)], fill=dark)
    d.ellipse([*at(-9.2, -9.2), *at(9.2, 9.2)], fill=rim)
    d.ellipse([*at(-7.2, -7.2), *at(7.2, 7.2)], fill=body)
    d.rectangle([*at(-3.6, -3.6), *at(3.6, 3.6)], fill=rim)
    d.rectangle([*at(-2.2, -2.2), *at(2.2, 2.2)], fill=FACE['relay'])
    for x, y in ((0, -5.4), (0, 5.4), (-5.4, 0), (5.4, 0)):
        d.rectangle([*at(x - .8, y - .8), *at(x + .8, y + .8)], fill=dark)


DRAW = {'deepseek': deepseek, 'qwen': qwen, 'kimi': kimi, 'openai': openai, 'gemini': gemini, 'ollama': ollama, 'custom': custom, 'relay': relay}


def badge(kind, state):
    im = Image.new('RGBA', (S, S))
    d = ImageDraw.Draw(im)
    face = FACE[kind]
    if state == 'off':
        face = tuple(int(v * .62) for v in face)
    d.ellipse([*at(-13.6, -13.6), *at(13.6, 13.6)], fill=face)
    DRAW[kind](d, im)
    if state == 'off':
        # 没有回话：图形一并灰下来
        grey = im.convert('L').convert('RGBA')
        grey.putalpha(im.getchannel('A'))
        im = Image.blend(im, grey, .85)
    small = im.resize((N, N), Image.LANCZOS)
    out, q, p = Image.new('RGBA', (N, N)), None, small.load()
    q, ring, mid = out.load(), RINGS[state], (N - 1) / 2
    for y in range(N):
        for x in range(N):
            r = math.hypot(x - mid, y - mid)
            if r > 17:
                continue
            if r > 15.8 or 12.1 < r <= 13.1:
                q[x, y] = (14, 15, 12, 255)
            elif r > 13.1:
                light = 1.22 if x + y < N - 4 else .78 if x + y > N + 4 else 1
                q[x, y] = tuple(min(255, int(v * light)) for v in ring) + (255,)
            else:
                # 收成每档 20 级的硬色，少些糊边
                q[x, y] = tuple(min(255, round(v / 12) * 12) for v in p[x, y][:3]) + (255,)
    return out


if __name__ == '__main__':
    os.makedirs(OUT, exist_ok=True)
    made = {(k, s): badge(k, s) for k in DRAW for s in RINGS}
    for (k, s), im in made.items():
        im.save(os.path.join(OUT, f'{k}_{s}.png'))
    # 左栏目录用的小图标，28 见方
    made['custom', 'on'].resize((28, 28), Image.NEAREST).save(os.path.join(OUT, '..', 'ai_mark.png'))
    if '--sheet' in sys.argv:
        sheet = Image.new('RGBA', (len(DRAW) * 150 + 20, 3 * 150 + 20), (62, 90, 58, 255))
        for i, k in enumerate(DRAW):
            for j, s in enumerate(RINGS):
                big = made[k, s].resize((N * 4, N * 4), Image.NEAREST)
                sheet.paste(big, (20 + i * 150, 20 + j * 150), big)
        sheet.save(sys.argv[sys.argv.index('--sheet') + 1])
