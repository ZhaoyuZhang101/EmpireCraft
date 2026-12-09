"""Build independent portrait layers and preview them with the terminal renderer."""
import argparse
import base64
import functools
import hashlib
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import io
import json
import math
from pathlib import Path
import webbrowser

from PIL import Image, ImageDraw

from portrait_forge import ORDER, PALETTES

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
PACKS = HERE / 'portrait_layers'


def read_json(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def inside(directory, name):
    path = (directory / name).resolve()
    if not path.is_relative_to(directory.resolve()):
        raise ValueError('素材路径必须在素材包内: ' + str(name))
    return path


def warm_skin(r, g, b):
    return r > 120 and r - g > 9 and g - b > 7 and .40 < b / r < .88


def contains(rect, x, y):
    return rect[0] <= x < rect[2] and rect[1] <= y < rect[3]


def raster(entry, directory, cell, palette=None):
    with Image.open(inside(directory, entry['source'])) as source:
        source = source.convert('RGBA')
    box = entry['crop']
    if len(box) != 4 or not (0 <= box[0] < box[2] <= source.width and 0 <= box[1] < box[3] <= source.height):
        raise ValueError('裁切范围无效: ' + entry['id'])
    image = source.crop(box)
    pixels = image.load()
    # Generated artwork may use alpha 253 for ordinary colors. Normalize it
    # before reserving 254 for skin and 253 for pupils in the terminal format.
    for y in range(image.height):
        for x in range(image.width):
            r, g, b, a = pixels[x, y]
            if a < 128:
                pixels[x, y] = (0, 0, 0, 0)
                continue
            sx, sy = x + box[0], y + box[1]
            skin = entry.get('skin') == 'warm' or any(contains(rect, sx, sy) for rect in entry.get('skinRegions', []))
            a = 254 if skin and warm_skin(r, g, b) else 255
            if any(contains(rect, sx, sy) for rect in entry.get('eyes', [])) and 40 < r < 145 and g < 115 and b < 105:
                a = 253
            pixels[x, y] = r, g, b, a
    scale = entry['scale']
    if not isinstance(scale, (int, float)) or not math.isfinite(scale) or scale <= 0:
        raise ValueError('图层比例无效: ' + entry['id'])
    origin = [entry['sourceAnchor'][i] - box[i] for i in range(2)]
    target = entry['targetAnchor']
    x_scale = scale * entry.get('widthScale', 1)
    if not math.isfinite(x_scale) or x_scale <= 0:
        raise ValueError('图层横向比例无效: ' + entry['id'])
    image = image.transform(tuple(cell), Image.Transform.AFFINE,
                            (1 / x_scale, 0, origin[0] - target[0] / x_scale,
                             0, 1 / scale, origin[1] - target[1] / scale), Image.Resampling.NEAREST)
    for polygon in entry.get('faceOpening', []):
        ImageDraw.Draw(image).polygon([tuple(point) for point in polygon], fill=(0, 0, 0, 0))
    for x, y in entry.get('pupils', []):
        if not (0 <= x < cell[0] and 0 <= y < cell[1]) or image.getpixel((x, y))[3] == 0:
            raise ValueError('瞳孔标点未落在面部: ' + entry['id'])
        image.putpixel((x, y), (100, 100, 100, 253))
    if palette:
        # Apply one shared native palette, with no dithering or interpolation.
        # Keep skin/pupil alpha markers separate from ordinary palette colors.
        alpha = image.getchannel('A')
        indexed = Image.new('P', (1, 1))
        indexed.putpalette([v for rgb in palette for v in rgb] + list(palette[-1]) * (256 - len(palette)))
        image = image.convert('RGB').quantize(palette=indexed, dither=Image.Dither.NONE).convert('RGBA')
        image.putalpha(alpha)
        pixels = image.load()
        for y in range(image.height):
            for x in range(image.width):
                if pixels[x, y][3] == 253:
                    pixels[x, y] = 100, 100, 100, 253
    return image


def check_face_clearance(layers, entries):
    """Check anatomy landmarks, not just whether some opaque pixels touch."""
    for face_id, face in entries.items():
        if not face_id.startswith('head:') or not face.get('pupils'):
            continue
        for layer_id, layer in entries.items():
            if not layer_id.startswith(('hair:', 'hat:')) or layer.get('sex') not in (face['sex'], 'any'):
                continue
            for x, y in face['pupils']:
                if layers[layer_id].getpixel((x, y))[3]:
                    raise ValueError(f'{layer_id} 遮住 {face_id} 的瞳孔 ({x}, {y})')
        pupils = face['pupils']
        center = sum(x + .5 for x, _ in pupils) / len(pupils)
        if abs(center - face['targetAnchor'][0]) > .5:
            raise ValueError('面部中轴与双眼不一致: ' + face_id)


def validate_character(character, entries):
    sex = character.get('sex')
    if sex not in ('m', 'f'):
        raise ValueError('角色版型必须为 m 或 f')
    for slot in ('body', 'head', 'hair', 'hat'):
        choice = character.get(slot, 'none')
        if slot in ('hair', 'hat') and choice in ('none', 'bald'):
            continue
        key = 'body:' + choice + ':' + sex if slot == 'body' else slot + ':' + choice
        entry = entries.get(key)
        if entry is None or entry.get('sex') not in (sex, 'any'):
            raise ValueError('角色部件缺失或版型不符: ' + key)
    for key, palette in (('skin', 'skin'), ('hairColor', 'hair'), ('eye', 'eye')):
        value = character.get(key, 0)
        if type(value) is not int or not 0 <= value < len(PALETTES[palette]):
            raise ValueError('角色颜色无效: ' + key)


def build(name):
    directory = inside(PACKS, name)
    config = read_json(directory / 'pack.json')
    palette = config.get('palette')
    if palette is not None and (not isinstance(palette, list) or not 2 <= len(palette) <= 256 or
                               any(not isinstance(rgb, list) or len(rgb) != 3 or
                                   any(type(v) is not int or not 0 <= v <= 255 for v in rgb) for rgb in palette)):
        raise ValueError('色板必须包含 2～256 个 RGB 颜色')
    cell, scale = config['cell'], config['hdScale']
    if len(cell) != 2 or any(type(v) is not int or not 16 <= v <= 512 for v in cell) or type(scale) is not int or not 1 <= scale <= 4:
        raise ValueError('画布或高清倍率无效')
    entries = {entry['id']: entry for entry in config['layers']}
    if len(entries) != len(config['layers']):
        raise ValueError('图层 ID 重复')
    for key in entries:
        pieces = key.split(':')
        if pieces[0] not in ORDER or len(pieces) != (3 if pieces[0] == 'body' else 2) or not all(pieces):
            raise ValueError('图层 ID 格式无效: ' + key)
        if not all(c.isascii() and (c.isalnum() or c in '_:') for c in key):
            raise ValueError('图层 ID 只允许英文、数字、下划线和冒号')
    characters = read_json(directory / 'characters.json')
    for character in characters:
        validate_character(character, entries)
    output = directory / 'build'
    layers_dir = output / 'layers'
    prepared = {key: raster(entry, directory, cell, palette) for key, entry in entries.items()}
    check_face_clearance(prepared, entries)
    layers_dir.mkdir(parents=True, exist_ok=True)
    w, h = cell
    columns, rows = 3, 2
    atlas = Image.new('RGBA', (w * columns, h * math.ceil(len(entries) / columns)))
    tiles, skin_bases, labels, wardrobe, layers = {}, {}, {}, {slot: {} for slot in ('body', 'hair', 'hat', 'face')}, []
    clips = {}
    periods = ['p' + str(i) for i in range(7)]
    for i, (key, entry) in enumerate(entries.items()):
        image = prepared[key]
        if image.getchannel('A').getbbox() is None:
            raise ValueError('图层为空: ' + key)
        layers.append(image)
        tiles[key] = i
        labels[key] = entry['name']
        atlas.paste(image, (i % columns * w, i // columns * h))
        native = image.resize((w * scale, h * scale), Image.Resampling.NEAREST)
        native.save(layers_dir / (key.replace(':', '_') + '.png'), optimize=True)
        skin = sorted((r, g, b) for r, g, b, a in image.getdata() if a == 254)
        if skin:
            skin_bases[key] = skin[len(skin) // 2]
        kind, part, *sex = key.split(':')
        if kind == 'back':
            continue
        slot = 'face' if kind == 'head' else kind
        if slot not in wardrobe:
            continue
        wardrobe[slot][part] = dict(name=entry['name'], sex=entry['sex'], civ='hx', period=periods,
                                    kind=entry.get('kind', 'casual'), pref=4, hat=entry.get('hat', 'none'))
        if kind == 'hat':
            clips[part] = entry.get('clip', 0)
    palettes = {key: [list(rgb) for rgb in colors] for key, colors in PALETTES.items()}
    if palette and skin_bases:
        # A shared skin base keeps hands and face on the same palette. The
        # default appearance uses exactly the native source colors.
        all_skin = sorted((r, g, b) for image in layers for r, g, b, a in image.getdata() if a == 254)
        shared_base = all_skin[len(all_skin) // 2]
        skin_bases = {key: shared_base for key in skin_bases}
        palettes['skin'][0] = list(shared_base)
        palettes['eye'][0] = palette[0]
    wardrobe['hair']['bald'] = dict(name='剃发', sex='any', civ='hx', period=periods)
    atlas.save(output / 'portraits.png', optimize=True)
    encoded = io.BytesIO()
    atlas.save(encoded, format='WEBP', lossless=True, method=6)
    hd_pages = []
    capacity = columns * rows
    for first in range(0, len(layers), capacity):
        page = Image.new('RGBA', (w * scale * columns, h * scale * rows))
        for slot, image in enumerate(layers[first:first + capacity]):
            page.paste(image.resize((w * scale, h * scale), Image.Resampling.NEAREST),
                       (slot % columns * w * scale, slot // columns * h * scale))
        data = io.BytesIO()
        page.save(data, format='WEBP', lossless=True, method=6)
        binary = data.getvalue()
        if len(binary) > 900 * 1024:
            raise ValueError('高清分片超过终端中继上限')
        filename = f'portraits-hd-{first // capacity:02d}-{hashlib.sha256(binary).hexdigest()[:12]}.webp'
        (output / filename).write_bytes(binary)
        hd_pages.append(filename)
    presets = [dict(id='configured_' + str(i), beard='none', mark='none', **character) for i, character in enumerate(characters)]
    parts = dict(cell=cell, thumb=config['thumb'], columns=columns, tiles=tiles, order=ORDER, anchors=config.get('anchors', {}),
                 palettes=palettes, skinBases=skin_bases, wardrobe=wardrobe, clip=clips,
                 labels=labels, presets=presets, alignment={}, faces={}, hairStyle={},
                 atlas='data:image/webp;base64,' + base64.b64encode(encoded.getvalue()).decode(),
                 hd=dict(scale=scale, columns=columns, rows=rows, pages=hd_pages, skinBases=skin_bases))
    if palette:
        parts['pixelPalette'] = palette
    (output / 'parts.json').write_text(json.dumps(parts, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    runtime = (ROOT / 'Terminal/index.html').read_text(encoding='utf-8').split('/*PORTRAIT-RENDER-BEGIN*/', 1)[1].split('/*PORTRAIT-RENDER-END*/', 1)[0]
    template = (HERE / 'portrait_layers/preview.html').read_text(encoding='utf-8')
    html = template.replace('/*PARTS*/', 'var PORTRAIT=' + json.dumps(parts, ensure_ascii=False, separators=(',', ':')) + ';').replace('/*RUNTIME*/', runtime)
    (output / 'preview.html').write_text(html, encoding='utf-8')
    print(f'{name}: {len(layers)} independent layers, {len(presets)} configurations -> {output}', flush=True)
    return output


def main():
    parser = argparse.ArgumentParser(description='打包分层立绘，使用终端同一套渲染逻辑预览换装')
    parser.add_argument('pack', nargs='?', default='pixel')
    parser.add_argument('--serve', action='store_true')
    parser.add_argument('--port', type=int, default=0)
    parser.add_argument('--no-browser', action='store_true')
    args = parser.parse_args()
    directory = build(args.pack)
    if args.serve:
        handler = functools.partial(SimpleHTTPRequestHandler, directory=str(directory))
        with ThreadingHTTPServer(('127.0.0.1', args.port), handler) as server:
            url = f'http://127.0.0.1:{server.server_port}/preview.html'
            print(url, flush=True)
            if not args.no_browser:
                webbrowser.open(url)
            try:
                server.serve_forever()
            except KeyboardInterrupt:
                pass


if __name__ == '__main__':
    main()
