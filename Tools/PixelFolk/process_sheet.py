"""把 AI 出的像素小人整张图切成 64×64 的单人图。

用法：
    python Tools/PixelFolk/process_sheet.py 出图.png 前缀 [--height 56] [--colors 28]
例：
    python Tools/PixelFolk/process_sheet.py sheets/ming.png ming
      → Tools/PixelFolk/sprites/ming_1.png、ming_2.png……(从左到右、从上到下)
      → Tools/PixelFolk/sprites/ming_check.png(放大核对图)

做法：
1. 取四角颜色当底色，和底色差得多的像素算人(容差 --tol)。
2. 按连通块找出每个人(碎块就近并进大块，太小的丢掉)。
3. 每人按包围盒裁出，等比缩到人高 --height 格(默认 56)，用平均缩放免得掉像素。
4. 全组共用一套调色(--colors 色)，各人颜色一致。
5. 贴进 64×64：水平居中，脚底落在 y=60，再加一圈深色外描边。
"""
import argparse, os
from collections import deque
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
CELL, BASE = 64, 60
OUTLINE = (30, 20, 28, 255)


def background(img):
    w, h = img.size
    px = img.load()
    corners = [px[0, 0], px[w - 1, 0], px[0, h - 1], px[w - 1, h - 1]]
    return tuple(sorted(c[i] for c in corners)[1] for i in range(3))


def figure_mask(img, bg, tol):
    w, h = img.size
    px = img.load()
    m = bytearray(w * h)
    for y in range(h):
        for x in range(w):
            r, g, b = px[x, y][:3]
            a = px[x, y][3] if len(px[x, y]) == 4 else 255
            if a > 128 and abs(r - bg[0]) + abs(g - bg[1]) + abs(b - bg[2]) > tol:
                m[y * w + x] = 1
    return m


def components(m, w, h):
    seen = bytearray(w * h)
    boxes = []
    for start in range(w * h):
        if not m[start] or seen[start]:
            continue
        q = deque([start])
        seen[start] = 1
        x0 = y0 = 10 ** 9
        x1 = y1 = -1
        n = 0
        while q:
            i = q.popleft()
            x, y = i % w, i // w
            n += 1
            x0, y0, x1, y1 = min(x0, x), min(y0, y), max(x1, x), max(y1, y)
            for j in (i - 1, i + 1, i - w, i + w):
                if 0 <= j < w * h and m[j] and not seen[j] and abs(j % w - x) <= 1:
                    seen[j] = 1
                    q.append(j)
        boxes.append([x0, y0, x1, y1, n])
    return boxes


def merge(boxes, gap):
    """离得近的碎块(冠翅、飘带、分开的脚)并进同一人"""
    boxes = sorted(boxes, key=lambda b: -b[4])
    merged = []
    for b in boxes:
        for m in merged:
            if b[0] <= m[2] + gap and b[2] >= m[0] - gap and b[1] <= m[3] + gap and b[3] >= m[1] - gap:
                m[0], m[1], m[2], m[3] = min(m[0], b[0]), min(m[1], b[1]), max(m[2], b[2]), max(m[3], b[3])
                m[4] += b[4]
                break
        else:
            merged.append(list(b))
    return merged


def add_outline(img):
    src = img.load()
    out = img.copy()
    o = out.load()
    solid = lambda x, y: 0 <= x < CELL and 0 <= y < CELL and src[x, y][3] == 255
    for x in range(CELL):
        for y in range(CELL):
            if not solid(x, y) and any(solid(x + dx, y + dy) for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1))):
                o[x, y] = OUTLINE
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('sheet')
    ap.add_argument('prefix')
    ap.add_argument('--height', type=int, default=56)
    ap.add_argument('--colors', type=int, default=28)
    ap.add_argument('--tol', type=int, default=60)
    ap.add_argument('--out', default=os.path.join(HERE, 'sprites'))
    a = ap.parse_args()

    img = Image.open(a.sheet).convert('RGBA')
    w, h = img.size
    bg = background(img)
    m = figure_mask(img, bg, a.tol)
    boxes = components(m, w, h)
    big = max(b[4] for b in boxes)
    boxes = [b for b in boxes if b[4] >= big * 0.002]
    people = merge(boxes, gap=max(2, h // 80))
    people = [p for p in people if p[4] >= big * 0.25]
    rows = sorted(people, key=lambda p: p[1])
    # 按行再按列排序(同一行：顶边差不到人高一半)
    ordered, row = [], []
    for p in rows:
        if row and p[1] - row[0][1] > (row[0][3] - row[0][1]) / 2:
            ordered += sorted(row, key=lambda q: q[0])
            row = []
        row.append(p)
    ordered += sorted(row, key=lambda q: q[0])

    tall = max(p[3] - p[1] + 1 for p in ordered)
    scale = a.height / tall                      # 全组同一比例：高个子仍比矮个子高
    crops = []
    for p in ordered:
        x0, y0, x1, y1 = p[:4]
        crop = img.crop((x0, y0, x1 + 1, y1 + 1))
        cm = Image.new('L', crop.size, 0)
        cp, mp = crop.load(), cm.load()
        for y in range(crop.size[1]):
            for x in range(crop.size[0]):
                if m[(y0 + y) * w + x0 + x]:
                    mp[x, y] = 255
        crop.putalpha(cm)
        nw, nh = max(1, round(crop.size[0] * scale)), max(1, round(crop.size[1] * scale))
        if nw > CELL - 2 or nh > CELL - 2:
            k = min((CELL - 2) / nw, (CELL - 2) / nh)
            nw, nh = max(1, round(nw * k)), max(1, round(nh * k))
        small = crop.resize((nw, nh), Image.BOX)
        crops.append(small)

    # 全组共用调色
    strip = Image.new('RGB', (sum(c.size[0] for c in crops), CELL), bg)
    x = 0
    for c in crops:
        strip.paste(c.convert('RGB'), (x, 0), c.split()[3].point(lambda v: 255 if v >= 128 else 0))
        x += c.size[0]
    pal = strip.quantize(colors=a.colors, method=Image.Quantize.MEDIANCUT)

    os.makedirs(a.out, exist_ok=True)
    S = 6
    check = Image.new('RGBA', (len(crops) * (CELL * S + 12) + 12, CELL * S + 24), (40, 36, 44, 255))
    d = ImageDraw.Draw(check)
    for i, c in enumerate(crops):
        alpha = c.split()[3].point(lambda v: 255 if v >= 128 else 0)
        rgb = c.convert('RGB').quantize(palette=pal, dither=Image.Dither.NONE).convert('RGBA')
        rgb.putalpha(alpha)
        cell = Image.new('RGBA', (CELL, CELL), (0, 0, 0, 0))
        cell.alpha_composite(rgb, ((CELL - c.size[0]) // 2, BASE + 1 - c.size[1]))
        cell = add_outline(cell)
        name = f'{a.prefix}_{i + 1}.png'
        cell.save(os.path.join(a.out, name))
        X = 12 + i * (CELL * S + 12)
        d.rectangle((X, 12, X + CELL * S - 1, 12 + CELL * S - 1), fill=(118, 108, 92, 255))
        check.alpha_composite(cell.resize((CELL * S, CELL * S), Image.NEAREST), (X, 12))
    check.save(os.path.join(a.out, f'{a.prefix}_check.png'))
    print(f'{len(crops)} 人 → {a.out}  (底色 {bg}，比例 {scale:.3f})')


if __name__ == '__main__':
    main()
