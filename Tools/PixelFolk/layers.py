"""纸娃娃换装：把 ChatGPT 出的像素图整理成 64×64 图层，再按配装合成。

    python Tools/PixelFolk/layers.py base 出图.png male
        出图里一个底身(只穿贴身衣)→ bodies/male.png(颅顶 y4、脚底 y60、居中)
    python Tools/PixelFolk/layers.py extract 出图.png --base male --names hat-ming-wusha,robe-ming-bufu [--grid 2x1]
        出图是同一底身各穿一件(--grid 列x行，一格一件，按名字顺序从左到右、从上到下)
        → 与底身逐格比对，不同的像素就是这件 → items/<名>.png(只剩这件，透明底)
    python Tools/PixelFolk/layers.py compose outfits.json
        按 outfits.json 配装、按图层次序叠出每套 → preview_outfits.png

物件名 = 槽位-文化-名字(-m/-f)，槽位决定叠放次序(见 ORDER)。
"""
import argparse, json, os
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
CELL, TOP, SOLE = 64, 4, 60
OUTLINE = (30, 20, 28, 255)
# 由后往前
ORDER = ['back', 'body', 'legs', 'shoes', 'robe', 'outer', 'belt', 'neck', 'hair', 'hat', 'hand']


def background(img):
    w, h = img.size
    px = img.load()
    cs = [px[0, 0], px[w - 1, 0], px[0, h - 1], px[w - 1, h - 1]]
    return tuple(sorted(c[i] for c in cs)[1] for i in range(3))


def cut_out(img, tol=60):
    """底色(取四角)变透明"""
    img = img.convert('RGBA')
    bg = background(img)
    px = img.load()
    for y in range(img.size[1]):
        for x in range(img.size[0]):
            r, g, b, a = px[x, y]
            if a < 128 or abs(r - bg[0]) + abs(g - bg[1]) + abs(b - bg[2]) <= tol:
                px[x, y] = (0, 0, 0, 0)
    return img


def harden(img):
    """平均缩放后的半透明边：过半算实、其余全透明"""
    px = img.load()
    for y in range(img.size[1]):
        for x in range(img.size[0]):
            r, g, b, a = px[x, y]
            px[x, y] = (r, g, b, 255) if a >= 128 else (0, 0, 0, 0)
    return img


def fit_body(img):
    """按人的包围盒缩放到颅顶 TOP、脚底 SOLE，水平居中"""
    box = img.getbbox()
    crop = img.crop(box)
    k = (SOLE - TOP + 1) / crop.size[1]
    small = harden(crop.resize((max(1, round(crop.size[0] * k)), SOLE - TOP + 1), Image.BOX))
    cell = Image.new('RGBA', (CELL, CELL), (0, 0, 0, 0))
    cell.alpha_composite(small, ((CELL - small.size[0]) // 2, TOP))
    return cell, (box, k)


def outline(img):
    src = img.load()
    out = img.copy()
    o = out.load()
    solid = lambda x, y: 0 <= x < CELL and 0 <= y < CELL and src[x, y][3] == 255
    for x in range(CELL):
        for y in range(CELL):
            if not solid(x, y) and any(solid(x + dx, y + dy) for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1))):
                o[x, y] = OUTLINE
    return out


def diff(a, b):
    return sum(abs(a[i] - b[i]) for i in range(3))


def align(dressed, base):
    """出图里穿了衣服的人对回底身：同一画幅缩成 64 格后，在 ±3 格内找脸和手最吻合的位移"""
    best = None
    bp = base.load()
    skin = [(x, y) for x in range(CELL) for y in range(CELL) if bp[x, y][3] == 255 and y < 24]
    for dx in range(-3, 4):
        for dy in range(-3, 4):
            moved = Image.new('RGBA', (CELL, CELL), (0, 0, 0, 0))
            moved.alpha_composite(dressed, (dx, dy)) if dx >= 0 and dy >= 0 else moved.paste(dressed, (dx, dy), dressed)
            mp = moved.load()
            score = sum(1 for x, y in skin if mp[x, y][3] == 255 and diff(mp[x, y], bp[x, y]) < 40)
            if best is None or score > best[0]:
                best = (score, moved)
    return best[1]


def cmd_base(a):
    img = cut_out(Image.open(a.image), a.tol)
    cell, _ = fit_body(img)
    os.makedirs(os.path.join(HERE, 'bodies'), exist_ok=True)
    cell.save(os.path.join(HERE, 'bodies', a.name + '.png'))
    print('底身 →', os.path.join(HERE, 'bodies', a.name + '.png'))


def cmd_extract(a):
    base = Image.open(os.path.join(HERE, 'bodies', a.base + '.png')).convert('RGBA')
    sheet = Image.open(a.image).convert('RGBA')
    cols, rows = (int(v) for v in a.grid.split('x'))
    names = a.names.split(',')
    cw, ch = sheet.size[0] // cols, sheet.size[1] // rows
    os.makedirs(os.path.join(HERE, 'items'), exist_ok=True)
    bp = base.load()
    for i, name in enumerate(names):
        cx, cy = i % cols, i // cols
        cell = cut_out(sheet.crop((cx * cw, cy * ch, (cx + 1) * cw, (cy + 1) * ch)), a.tol)
        # 出图按底身画幅画：脚底对脚底、同一缩放(底身包围盒在出图里的比例同 fit_body)
        fitted, _ = fit_body(cell) if a.refit else (harden(cell.resize((CELL, CELL), Image.BOX)), None)
        fitted = align(fitted, base)
        fp = fitted.load()
        layer = Image.new('RGBA', (CELL, CELL), (0, 0, 0, 0))
        lp = layer.load()
        for x in range(CELL):
            for y in range(CELL):
                if fp[x, y][3] == 255 and (bp[x, y][3] < 255 or diff(fp[x, y], bp[x, y]) > a.dtol):
                    lp[x, y] = fp[x, y]
        layer.save(os.path.join(HERE, 'items', name + '.png'))
        print(name, '→', sum(1 for x in range(CELL) for y in range(CELL) if lp[x, y][3]), '格')


def slot(name):
    return name.split('-')[0]


def cmd_compose(a):
    outfits = json.load(open(a.config, encoding='utf-8'))
    S, pad, label = 6, 12, 28
    cell = CELL * S
    cols = min(4, len(outfits))
    rows = (len(outfits) + cols - 1) // cols
    sheet = Image.new('RGBA', (cols * (cell + pad) + pad, rows * (cell + pad + label) + pad), (40, 36, 44, 255))
    d = ImageDraw.Draw(sheet)
    font = ImageFont.truetype('C:/Windows/Fonts/msyh.ttc', 18)
    for i, o in enumerate(outfits):
        img = Image.new('RGBA', (CELL, CELL), (0, 0, 0, 0))
        parts = [('body', os.path.join(HERE, 'bodies', o['body'] + '.png'))]
        parts += [(slot(n), os.path.join(HERE, 'items', n + '.png')) for n in o.get('items', [])]
        for _, path in sorted(parts, key=lambda p: ORDER.index(p[0])):
            img.alpha_composite(Image.open(path).convert('RGBA'))
        img = outline(img)
        x = pad + (i % cols) * (cell + pad)
        y = pad + (i // cols) * (cell + pad + label)
        d.rectangle((x, y, x + cell - 1, y + cell - 1), fill=(118, 108, 92, 255))
        sheet.alpha_composite(img.resize((cell, cell), Image.NEAREST), (x, y))
        d.text((x + cell // 2, y + cell + 4), o.get('name', ''), fill=(240, 226, 190), font=font, anchor='mt')
    out = os.path.join(HERE, 'preview_outfits.png')
    sheet.save(out)
    print('→', out)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--legacy64',action='store_true',help='显式使用旧版 64 格处理；当前制作默认为原生分辨率')
    sp = ap.add_subparsers(dest='cmd', required=True)
    b = sp.add_parser('base'); b.add_argument('image'); b.add_argument('name'); b.add_argument('--tol', type=int, default=60)
    e = sp.add_parser('extract'); e.add_argument('image'); e.add_argument('--base', required=True); e.add_argument('--names', required=True)
    e.add_argument('--grid', default='1x1'); e.add_argument('--tol', type=int, default=60); e.add_argument('--dtol', type=int, default=48)
    e.add_argument('--refit', action='store_true', help='出图没守住画幅时按包围盒重新缩放(戴帽、长袍会改包围盒，慎用)')
    c = sp.add_parser('compose'); c.add_argument('config')
    a = ap.parse_args()
    native_catalog=os.path.join(HERE,'catalog.json')
    if not a.legacy64 and os.path.exists(native_catalog):
        if a.cmd=='compose':
            from native_layers import previews
            previews(a.config)
            return
        if a.cmd=='base':
            from prepare_native import prepare
            source=Image.open(a.image)
            expected=tuple(json.load(open(native_catalog,encoding='utf-8'))['canvas'])
            if source.size!=expected:raise SystemExit(f'需要已对齐的原始画布 {expected}，不自动缩放底身。')
            prepare(a.image,os.path.join(HERE,'bodies',a.name+'.png'))
            return
        raise SystemExit('原生分辨率部件使用 build_native.py 的注册遮罩提取；旧的逐像素差分请显式加 --legacy64。')
    {'base': cmd_base, 'extract': cmd_extract, 'compose': cmd_compose}[a.cmd](a)


if __name__ == '__main__':
    main()
