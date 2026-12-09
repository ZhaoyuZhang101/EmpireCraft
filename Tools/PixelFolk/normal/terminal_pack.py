"""Pack the v2 paper doll for the EmpireCraft terminal.

Downscales every layer (and the iris / fabric masks, body overlays) by
terminal_map.json's scale, packs them into lossless WebP pages named like the
old HD portrait pages (portraits-hd-NN-<sha12>.webp, so TerminalHost serves them
unchanged), writes Terminal/wardrobe.json for the server-side shop, and
replaces the PORTRAIT block in Terminal/index.html.

    python Tools/PixelFolk/normal/terminal_pack.py
"""

import gzip
import hashlib
import io
import json
import os
import re
import statistics
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent
GAME = ROOT.parents[2]
TERMINAL = GAME / 'Terminal'
PAGE = TERMINAL / 'index.html'
BEGIN, END = '/*PORTRAIT-BEGIN*/', '/*PORTRAIT-END*/'
MAX_PAGE_BYTES = 900 * 1024  # TerminalRelay.MaxReply
PAGE_SIDE = 1024
PAD = 1
# 深肤色男底身配的那一套(底身、五官、卷发、补片)终端先不用：肤色由游戏给，按色调染
SKIP = re.compile(r'(^|-)asante(-|$)|^hair-common-coils$')


def read(name):
    return json.loads((ROOT / name).read_text(encoding='utf-8'))


def shrink(path, scale, mask=False):
    """Full-canvas layer -> (cropped small RGBA, [x, y]) or None when empty."""
    with Image.open(ROOT / path) as im:
        im = im.convert('RGBA')
    w, h = im.size
    small = im.convert('RGBa').resize((w // scale, h // scale), Image.Resampling.BOX).convert('RGBA')
    if mask:
        # 遮罩只看有没有：盖住的格子不透明
        alpha = small.getchannel('A').point(lambda v: 255 if v >= 96 else 0)
        small.putalpha(alpha)
    box = small.getbbox()
    if not box:
        return None
    return small.crop(box), [box[0], box[1]]


def pack(sprites):
    """Shelf packer. sprites: {key: image}. Returns pages, {key: [page, x, y, w, h]}."""
    order = sorted(sprites, key=lambda k: (-sprites[k].height, -sprites[k].width))
    pages, where = [], {}
    x = y = shelf = 0
    for key in order:
        im = sprites[key]
        w, h = im.width + PAD * 2, im.height + PAD * 2
        if w > PAGE_SIDE or h > PAGE_SIDE:
            raise SystemExit(f'{key} too large for a page')
        if not pages or x + w > PAGE_SIDE:
            x, y, shelf = 0, y + shelf, 0
        if not pages or y + h > PAGE_SIDE:
            pages.append(Image.new('RGBA', (PAGE_SIDE, PAGE_SIDE)))
            x = y = shelf = 0
        pages[-1].paste(im, (x + PAD, y + PAD))
        where[key] = [len(pages) - 1, x + PAD, y + PAD, im.width, im.height]
        x += w
        shelf = max(shelf, h)
    return pages, where


def skin_reference(image):
    pixels = [p for p in image.getdata() if p[3] == 255 and p[0] > 118 and p[0] - p[1] > 10 and p[1] - p[2] > 7]
    return [round(statistics.median(p[c] for p in pixels)) for c in range(3)]


def main():
    catalog = read('catalog.json')
    presets = read('appearance_presets.json')
    rules = read('hair_rules.json')
    stats = read('accessory_stats.json')
    tmap = read('terminal_map.json')
    outfits = {o['id']: o for o in read('outfits.json') + read('mixes.json')}
    scale = tmap['scale']
    assets = catalog['assets']

    # 校验：规则里写到的部件、套装都得真有
    for key, tag in tmap['items'].items():
        if key not in assets:
            raise SystemExit('terminal_map items: unknown asset ' + key)
        if assets[key]['slot'] not in tmap['slots']:
            raise SystemExit(f'terminal_map items: {key} is slot {assets[key]["slot"]}')
    for key, extra in tmap['pairs'].items():
        for k in [key] + extra:
            if k not in assets:
                raise SystemExit('terminal_map pairs: unknown asset ' + k)
    for rule in tmap['looks']:
        names = rule['outfit'] if isinstance(rule['outfit'], list) else [rule['outfit']]
        for name in names:
            if name not in outfits:
                raise SystemExit('terminal_map looks: unknown outfit ' + name)
        for k in rule.get('add', []):
            if k not in assets:
                raise SystemExit('terminal_map looks: unknown asset ' + k)

    sprites, offsets, meta = {}, {}, {}
    for key, rec in assets.items():
        if SKIP.search(key):
            continue
        got = shrink(rec['path'], scale)
        if got is None:
            continue
        sprites[key], offsets[key] = got
        info = {k: v for k, v in rec.items() if k not in ('path', 'bbox', 'name', 'iris_mask', 'fabric_mask', 'body_overlay')}
        if rec.get('iris_mask'):
            mk = '$iris-' + key
            sprites[mk], offsets[mk] = shrink(rec['iris_mask'], scale)
            info['iris'] = mk
        if rec.get('fabric_mask'):
            mk = '$fabric-' + key
            got = shrink(rec['fabric_mask'], scale, mask=True)
            if got:
                sprites[mk], offsets[mk] = got
                info['fabric'] = mk
        if rec.get('body_overlay'):
            mk = '$body-' + Path(rec['body_overlay']).stem
            if mk not in sprites:
                sprites[mk], offsets[mk] = shrink(rec['body_overlay'], scale)
            info['overlay'] = mk
        meta[key] = info
    bodies = {}
    for sex, path in catalog['bodies'].items():
        if SKIP.search(sex):
            continue
        key = 'body-' + sex
        sprites[key], offsets[key] = shrink(path, scale)
        bodies[sex] = key

    pages, where = pack(sprites)
    for old in TERMINAL.glob('portraits-hd-*.webp'):
        old.unlink()
    names = []
    for i, page in enumerate(pages):
        buffer = io.BytesIO()
        page.save(buffer, format='WEBP', lossless=True, quality=100, method=6, exact=True)
        data = buffer.getvalue()
        if len(data) > MAX_PAGE_BYTES:
            raise SystemExit(f'page {i} is {len(data)} bytes, over the relay limit')
        with Image.open(io.BytesIO(data)) as back:
            if back.convert('RGBA').tobytes() != page.tobytes():
                raise SystemExit(f'page {i} did not round-trip losslessly')
        name = f'portraits-hd-{i:02d}-{hashlib.sha256(data).hexdigest()[:12]}.webp'
        (TERMINAL / name).write_bytes(data)
        names.append(name)

    sprite_table = {key: where[key] + offsets[key] for key in sprites}
    wardrobe = {}
    for key, tag in tmap['items'].items():
        wardrobe[key] = dict(tag, slot=assets[key]['slot'], name=assets[key]['name'],
                             bonuses=assets[key].get('bonuses', {}))
    looks = {}
    for oid, o in outfits.items():
        looks[oid] = {'body': o['body'], 'hair': o.get('hair', 'short'), 'items': o['items'],
                      'fabric': o.get('fabric_palette', 'original')}
    payload = {
        'v': 2, 'scale': scale, 'canvas': [catalog['canvas'][0] // scale, catalog['canvas'][1] // scale],
        'pages': names, 'sprites': sprite_table, 'meta': meta, 'bodies': bodies,
        'order': catalog['order'], 'anchors': catalog['anchors'],
        'faceCrop': catalog['face_preview_crop'], 'fullCrop': catalog['full_preview_crop'],
        'skinRef': skin_reference(sprites[bodies['male']]),
        'hairPalettes': {p['id']: p['ramp'] for p in presets['hair_palettes']},
        'irisPalettes': {p['id']: p['ramp'] for p in presets['iris_palettes']},
        'fabricPalettes': {p['id']: p['factor'] for p in presets['fabric_palettes']},
        'faces': presets['face_presets'], 'brows': [b['id'] for b in presets['eyebrows'] if not SKIP.search(b['id'])],
        'ages': presets['age_thresholds'], 'natural': rules['natural'], 'ageColors': rules['age_colors'],
        'dye': dict(rules['dye'], fromPeriod=tmap['dye_from_period']),
        'outfits': looks, 'looks': tmap['looks'], 'pairs': tmap['pairs'], 'iris': tmap['iris'],
        'civCulture': tmap['civ_culture'], 'hair': tmap['hair'], 'hairStyles': tmap['hair_styles'],
        'slots': tmap['slots'], 'wardrobe': wardrobe,
        'statLabels': stats['labels'], 'statMap': tmap['stat_map'],
    }
    server = {
        'items': {k: {'slot': v['slot'], 'name': v['name'], 'civ': v['civ'], 'kind': v['kind'], 'sex': v['sex'],
                      'first': v['period'][0], 'last': v['period'][1], 'bonuses': v['bonuses']}
                  for k, v in wardrobe.items()},
        'pairs': tmap['pairs'], 'hair': tmap['hair_styles'], 'price': tmap['price'],
        'dye': {'palettes': rules['dye']['palettes'], 'price': rules['dye']['price'],
                'custom_price': rules['dye']['custom_price'], 'from_period': tmap['dye_from_period']},
        'fabric': [p['id'] for p in presets['fabric_palettes']], 'stat_map': tmap['stat_map'],
    }
    # 先写在旁边再换过去(旧文件被别的程序开着时，直接截断会报 Invalid argument)
    staged = TERMINAL / 'wardrobe.json.new'
    staged.write_bytes(json.dumps(server, ensure_ascii=False, separators=(',', ':')).encode('utf-8'))
    os.replace(staged, TERMINAL / 'wardrobe.json')

    with open(PAGE, encoding='utf-8', newline='') as f:
        text = f.read()
    a, b = text.find(BEGIN), text.find(END)
    if a < 0 or b < a:
        raise SystemExit('PORTRAIT markers not found in index.html')
    block = BEGIN + 'var PORTRAIT=' + json.dumps(payload, ensure_ascii=False, separators=(',', ':')) + ';'
    text = text[:a] + block + text[b:]
    if len(gzip.compress(text.encode('utf-8'), 6, mtime=0)) > MAX_PAGE_BYTES:
        raise SystemExit('index.html exceeds TerminalRelay.MaxReply after gzip')
    staged = PAGE.with_name(PAGE.name + '.new')
    staged.write_bytes(text.encode('utf-8'))
    os.replace(staged, PAGE)
    total = sum((TERMINAL / n).stat().st_size for n in names)
    print(f'{len(sprites)} sprites on {len(names)} pages ({total // 1024} KiB), '
          f'payload {len(block) // 1024} KiB, {len(wardrobe)} wardrobe items')


if __name__ == '__main__':
    main()
