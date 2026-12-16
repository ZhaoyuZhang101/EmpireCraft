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

import numpy as np
from PIL import Image
from scipy import ndimage as ndi

from reference_style.wardrobe_expansion import generate as wardrobe_expansion
from reference_style.face_options import OPTIONS, child_patch, registry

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


def separate_shoes(image):
    """Discard the old garment hems caught between or next to the shoes."""
    pixels = np.array(image)
    visible = pixels[:, :, 3] > 0
    visible[:, 480:538] = False
    labels, _ = ndi.label(visible, structure=np.ones((3, 3)))
    for side in (slice(0, 480), slice(538, None)):
        foot = visible[:, side]
        if not foot.any():
            continue
        last_row = np.flatnonzero(np.any(foot, axis=1))[-1]
        sole_labels = np.unique(labels[max(0, last_row - 30):last_row + 1, side])
        visible[:, side] &= np.isin(labels[:, side], sole_labels)
    pixels[~visible] = 0
    return Image.fromarray(pixels)


def shrink(path, scale, mask=False, *, shoes=False, minimum_area=0):
    """Full-canvas layer -> (cropped small RGBA, [x, y]) or None when empty."""
    with Image.open(ROOT / path) as im:
        im = im.convert('RGBA')
    if shoes:
        im = separate_shoes(im)
    elif minimum_area:
        pixels = np.array(im)
        labels, _ = ndi.label(pixels[:, :, 3] > 0, structure=np.ones((3, 3)))
        counts = np.bincount(labels.ravel())
        counts[0] = 0
        pixels[counts[labels] < minimum_area] = 0
        im = Image.fromarray(pixels)
    return trim_sprite(im, scale, mask)


def trim_sprite(im, scale, mask=False):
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


def pack_cel_heads(scale, sprites, offsets, meta, styles):
    """Register the cel heads with the existing collar and eye anchors."""
    folder = ROOT / 'reference_style/wardrobe'
    data = read('reference_style/wardrobe/catalog.json')
    size = tuple(data['canvas'])
    faces = {}

    def layer(key):
        record = data['items'][key]
        canvas = Image.new('RGBA', size)
        with Image.open(folder / record['path']) as file:
            canvas.paste(file.convert('RGBA'), tuple(record['offset']))
        return canvas

    def put(key, source, slot, **options):
        sprites[key], offsets[key] = trim_sprite(source, scale)
        meta[key] = dict(slot=slot, **options)

    # Both heads retain their aspect ratio. Chin at 280, eyes around 195.
    for fit, sex, zoom, dy in [('female', 'f', 1.12, -4), ('male', 'm', 1.20, 0)]:
        def align(source):
            return source.transform(size, Image.Transform.AFFINE,
                                    (1/zoom, 0, 512-512/zoom, 0, 1/zoom, -dy/zoom),
                                    Image.Resampling.BICUBIC)

        with Image.open(folder / data['bodies'][fit]) as file:
            body = file.convert('RGBA')
        faces[fit] = []
        for index, (style, _) in enumerate(OPTIONS[fit]):
            # These patches include skin around the eyes. Bake each expression
            # before reduction so a skin tint never leaves pale rectangular edges.
            source = body.copy()
            for slot in ('eyes','brows','mouth'):
                source.alpha_composite(layer(data['faces'][fit][index]['slots'][slot]))
            head = align(source)
            head.paste((0,0,0,0), (0, 288, size[0], size[1]))
            face_key = 'cel-head-' + fit + '-' + style
            put(face_key, head, 'body')
            faces[fit].append(face_key)
        for key, rec in data['items'].items():
            if rec['fit'] != fit or rec['slot'] not in ('hair', 'back'):
                continue
            put(key, align(layer(key)), rec['slot'], palette_role='hair', cel=True)
            if rec['slot'] == 'hair':
                style = dict(name=rec['name'], sex=sex, sprite=key)
                if rec.get('back_layer'):
                    style['back'] = rec['back_layer']
                styles[key.removeprefix('hair-')] = style

        # Keep the Han outfit for hair-only changes. The original costume
        # uses its own low collar, so align the neckline with the new head.
        suit = next(o for o in data['outfits'] if o['id'] == 'han-' + sex)
        robe = data['items']['robe-han-' + sex]
        lo, hi = robe['hide_skin_band']
        body.paste((0,0,0,0), (0,lo,size[0],hi))
        body.paste((0,0,0,0), (0,data['items']['shoes-han-' + sex]['hide_feet_from'],size[0],size[1]))
        for key in suit['items']:
            if data['items'][key]['slot'] in ('robe','belt','shoes'):
                piece = layer(key)
                if key == 'robe-han-f':
                    # Remove the two stray locks from the donor at the collar.
                    piece.paste((0,0,0,0),(438,270,459,293))
                    piece.paste((0,0,0,0),(565,270,585,293))
                body.alpha_composite(piece)
        top = 288
        source_y = round((top-dy)/zoom)
        lower = body.crop((0, source_y, size[0], size[1]))
        costume = Image.new('RGBA', size)
        costume.paste(lower.resize((size[0],size[1]-top),Image.Resampling.LANCZOS), (0,top))
        costume.paste(align(body).crop((0,280,size[0],top)), (0,280))
        put('cel-han-' + sex, costume, 'robe')
        if sex == 'm':
            put('cel-han-hat', align(layer('hat-han-m')), 'hat', hair_mode='topknot')
    return faces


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
    child_bodies, new_items, child_looks, child_styles = wardrobe_expansion()
    assets = {**catalog['assets'], **new_items}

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
        remove_arm_outlines = key in ('robe-rome-stola-ivory-f', 'robe-rome-toga-purple-m')
        got = shrink(rec['path'], scale, shoes=rec['slot'] == 'shoes', minimum_area=650 if remove_arm_outlines else 0)
        if got is None:
            continue
        sprites[key], offsets[key] = got
        info = {k: v for k, v in rec.items() if k not in ('path', 'bbox', 'name', 'iris_mask', 'fabric_mask', 'body_overlay')}
        info.update(tmap.get('fit_rules', {}).get(key, {}))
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
    for sex, path in {**catalog['bodies'], **child_bodies}.items():
        if SKIP.search(sex):
            continue
        key = 'body-' + sex
        sprites[key], offsets[key] = shrink(path, scale)
        bodies[sex] = key

    styles = {**tmap['hair_styles'], **child_styles}
    for sex, model in child_looks.items():
        with Image.open(ROOT / child_bodies[model['body']]) as image:
            patch = child_patch(image.convert('RGBA'), sex)
        key = 'child-face-' + sex
        sprites[key], offsets[key] = trim_sprite(patch, scale)
        model['facePatch'] = key
    cel_faces = pack_cel_heads(scale, sprites, offsets, meta, styles)
    pages, where = pack(sprites)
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
        'civCulture': tmap['civ_culture'], 'hair': tmap['hair'], 'hairStyles': styles, 'celFaces': cel_faces,
        'slots': tmap['slots'], 'wardrobe': wardrobe, 'childLooks': child_looks, 'faceStyles': registry(),
        'childFaceCrop': [343, 369, 681, 656],
        'statLabels': stats['labels'], 'statMap': tmap['stat_map'],
    }
    server = {
        'faces': registry(),
        'items': {k: {'slot': v['slot'], 'name': v['name'], 'civ': v['civ'], 'kind': v['kind'], 'sex': v['sex'],
                      'first': v['period'][0], 'last': v['period'][1], 'bonuses': v['bonuses'],
                      **({'fit': v['fit']} if 'fit' in v else {})}
                  for k, v in wardrobe.items()},
        'pairs': tmap['pairs'], 'hair': {k:{field:v[field] for field in ('name','sex','fit') if field in v}
                                        for k,v in styles.items()}, 'price': tmap['price'],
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
    for old in TERMINAL.glob('portraits-hd-*.webp'):
        if old.name not in names:
            old.unlink()
    total = sum((TERMINAL / n).stat().st_size for n in names)
    print(f'{len(sprites)} sprites on {len(names)} pages ({total // 1024} KiB), '
          f'payload {len(block) // 1024} KiB, {len(wardrobe)} wardrobe items')


if __name__ == '__main__':
    main()
