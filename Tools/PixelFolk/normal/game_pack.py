"""Pack the terminal's portrait heads for the in-game "real portraits" switch.

The terminal page (Terminal/index.html, written by terminal_pack.py) stays the
single source: this reads its PORTRAIT / CEL_PORTRAITS / CEL_FEATURES tables and
the WebP pages next to it, keeps only what shows in a head-and-shoulders crop,
and writes

    Assets/Portraits/faces.png    one atlas (Unity cannot decode WebP)
    Assets/Portraits/faces.json   the tables FaceComposer.cs needs

Run it again after terminal_pack.py or any change to the page's portrait tables:

    python Tools/PixelFolk/normal/game_pack.py
"""

import io
import json
import math
import os
import re
from pathlib import Path

import numpy as np
from PIL import Image

GAME = Path(__file__).resolve().parents[3]
TERMINAL = GAME / 'Terminal'
OUT = GAME / 'Assets' / 'Portraits'
SIDE = 1024
PAD = 1
# 网页的面孔已整张画好(celFaces)，散装的五官用不上
UNUSED_SLOTS = {'eyes', 'nose', 'mouth', 'brows', 'makeup'}
META = ('slot', 'palette_role', 'hair_mode', 'requires_hat', 'fabric', 'under_outer', 'fits_robes', 'overlay', 'over_shoes',
        'required_layers', 'hat_incompatible', 'body_arms_clip', 'covers_attachments', 'attached_layer', 'cel')


def table(page, pattern):
    return json.JSONDecoder().raw_decode(page, re.search(pattern, page).end())[0]


def write(path, data):
    """Replace in one step: the game may have the old file open."""
    fresh = path.with_name(path.name + '.new')
    fresh.write_bytes(data)
    os.replace(fresh, path)


def shelves(images):
    """Shelf packing, tallest first. Returns name -> (x, y) and the height used."""
    spots, x, y, row = {}, 0, 0, 0
    for name, image in sorted(images.items(), key=lambda pair: (-pair[1].height, -pair[1].width, pair[0])):
        if x + image.width + PAD > SIDE:
            x, y, row = 0, y + row, 0
        spots[name] = (x, y)
        x, row = x + image.width + PAD, max(row, image.height + PAD)
    return spots, y + row


def patch(sheet, slot, index):
    """The eyes-and-mouth patch the page draws over a 96px costume head (ptDressedFace)."""
    n = slot[0] + index - 1
    x, y = n % 10 * 64, n // 10 * 64
    tile = sheet.crop((x, y, x + 64, y + 64)).convert('RGBa')
    scale = 96 / slot[3]
    left, top, step = 48 - 64 * scale, (slot[1] - slot[2]) * scale, 64 / (128 * scale)
    # 缩小时先按面积缩，再按小数位置落格，免得漏掉细线
    full = tile.transform((96 * 4, 96 * 4), Image.AFFINE, (step / 4, 0, -left * step, 0, step / 4, -top * step), Image.BICUBIC)
    full = full.resize((96, 96), Image.BOX).convert('RGBA')
    box = full.getchannel('A').getbbox()
    return full.crop(box), box[0], box[1]


def main():
    page = (TERMINAL / 'index.html').read_text(encoding='utf-8')
    source = table(page, r'var PORTRAIT=')
    cels = table(page, r'var CEL_PORTRAITS=')
    features = table(page, r'CEL_FEATURES=')
    scale = source['scale']

    def bottom(box):
        return math.ceil(box[3] / scale)

    adult, child = bottom(source['faceCrop']), bottom(source['childFaceCrop'])
    pages = [Image.open(TERMINAL / name).convert('RGBA') for name in source['pages']]
    images, places = {}, {}
    for key, (index, x, y, w, h, gx, gy) in source['sprites'].items():
        slot = source['meta'].get(key, {}).get('slot')
        if slot in UNUSED_SLOTS or key.startswith('$iris-'):
            continue
        h = min(h, (child if 'child' in key else adult) - gy)
        if h <= 0:
            continue
        images[key] = pages[index].crop((x, y, x + w, y + h))
        places[key] = [gx, gy]

    sheet = Image.open(TERMINAL / 'portraits-cel' / features['page']).convert('RGBA')
    costumes = {}
    for name, (_, head) in cels.items():
        # 汉装的两张网页也不用(改走分层的那套)
        if name in ('han-f', 'han-m'):
            continue
        image = Image.open(TERMINAL / 'portraits-cel' / head).convert('RGBA')
        assert image.size == (96, 96), (name, image.size)
        images['@' + name] = image
        places['@' + name] = [0, 0]
        costumes[name] = name in features['offsets']
        for index in range(1, 5) if costumes[name] else ():
            key = f'@{name}/{index}'
            images[key], px, py = patch(sheet, features['offsets'][name], index)
            places[key] = [px, py]

    spots, height = shelves(images)
    assert height <= SIDE * 2, height
    atlas = Image.new('RGBA', (SIDE, height))
    for key, (x, y) in spots.items():
        atlas.paste(images[key], (x, y))
    # 全透明处颜色清零，PNG 更小
    pixels = np.array(atlas)
    pixels[pixels[:, :, 3] == 0] = 0
    buffer = io.BytesIO()
    Image.fromarray(pixels).save(buffer, 'PNG', optimize=True)

    keep = {name: source[name] for name in (
        'scale', 'canvas', 'order', 'anchors', 'faceCrop', 'childFaceCrop', 'skinRef', 'bodies', 'hairPalettes', 'fabricPalettes', 'ages',
        'natural', 'ageColors', 'looks', 'pairs', 'civCulture', 'hair', 'hairStyles', 'celFaces', 'childLooks')}
    keep['outfits'] = {name: {'items': row['items'], 'fabric': row.get('fabric')} for name, row in source['outfits'].items()}
    keep['wardrobe'] = {name: {field: row[field] for field in ('slot', 'sex', 'fit') if field in row}
                        for name, row in source['wardrobe'].items()}
    keep['faceStyles'] = {name: {field: row[field] for field in ('sex', 'fit', 'index')} for name, row in source['faceStyles'].items()}
    keep['meta'] = {name: {field: row[field] for field in META if field in row}
                    for name, row in source['meta'].items() if row['slot'] not in UNUSED_SLOTS}
    keep['costumes'] = costumes
    keep['sprites'] = {key: [*spots[key], images[key].width, images[key].height, *places[key]] for key in images}
    OUT.mkdir(parents=True, exist_ok=True)
    write(OUT / 'faces.png', buffer.getvalue())
    write(OUT / 'faces.json', json.dumps(keep, ensure_ascii=False, separators=(',', ':')).encode('utf-8'))
    print(f'{len(images)} sprites, atlas {SIDE}x{height}, png {len(buffer.getvalue()) // 1024} KB, '
          f'json {(OUT / "faces.json").stat().st_size // 1024} KB')


if __name__ == '__main__':
    main()
