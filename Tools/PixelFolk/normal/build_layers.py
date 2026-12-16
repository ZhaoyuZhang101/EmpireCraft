"""Extract and reassemble the adult paper doll at its original pixel scale."""

import argparse
from pathlib import Path
import json
import sys

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage as ndi
from scipy.interpolate import PchipInterpolator

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT.parent))
import native_layers as render
from appearance_policy import RULES, natural_hair

WIDTH, HEIGHT = 1024, 1536
SIZE = (WIDTH, HEIGHT)
AVATAR_CROP = [293, 7, 731, 407]
Y, X = np.indices((HEIGHT, WIDTH))
ASSETS = {}
SOURCES = ROOT / 'sources'
STRUCTURE = np.ones((3, 3))
ORDER = ['back', 'body', 'age', 'mark', 'eyes', 'nose', 'mouth', 'brows', 'makeup', 'beard', 'legs', 'shoes',
         'robe', 'outer', 'belt', 'neck', 'hair', 'hat', 'hand']

# Standard female fitting. Distances are measured from the center line. The
# shoulder study informed the narrower cap and the more gradual waist curve.
FEMALE_FIT = 'female-shoulders-v2'
FIT_TOP, FIT_BOTTOM = 300, 820
FIT_DISTANCES = np.array([0, 36, 90, 115, 160, 210, 360, 512])
FIT_LANDMARKS = np.array([
    [300,  0,   0,   0,   0,  0],
    [330, -9, -17, -19, -18, -8],
    [370, -8, -15, -19, -19, -8],
    [410, -5, -10, -16, -17, -7],
    [475, -2,  -3, -13, -15, -6],
    [530,  1,   0, -11, -13, -5],
    [580,  6,   4,  -9, -12, -4],
    [620,  8,   6,  -6, -10, -3],
    [680,  4,   4,  -3,  -7, -2],
    [740,  1,   1,  -1,  -5, -1],
    [790,  0,   0,   0,  -2,  0],
    [820,  0,   0,   0,   0,  0],
])
fit_rows = np.arange(FIT_TOP, FIT_BOTTOM)
fit_offsets = PchipInterpolator(FIT_LANDMARKS[:, 0], FIT_LANDMARKS[:, 1:])(fit_rows)
FIT_TARGETS = FIT_DISTANCES + np.pad(fit_offsets, ((0, 0), (2, 1)))
FIT_AXIS = (WIDTH - 1) / 2
fit_x = np.arange(WIDTH) - FIT_AXIS
FIT_COLUMNS = np.array([
    np.rint(FIT_AXIS + np.sign(fit_x) * np.interp(abs(fit_x), target, FIT_DISTANCES))
    for target in FIT_TARGETS
], dtype=np.intp)


def fit_female_pixels(source):
    """Register layers together using whole source pixels and fixed wrist anchors."""
    result = source.copy()
    result[FIT_TOP:FIT_BOTTOM] = source[fit_rows[:, None], FIT_COLUMNS]
    return result


def fit_female_items(outfits):
    female_items = {item for look in outfits if look['body'] == 'female' for item in look['items']}
    other_items = {item for look in outfits if look['body'] != 'female' for item in look['items']}
    female_items.update(ASSETS[key]['attached_layer'] for key in tuple(female_items) if ASSETS[key].get('attached_layer'))
    for key in sorted(female_items - other_items):
        record = ASSETS[key]
        if record['slot'] not in {'back', 'legs', 'robe', 'outer', 'neck'} or record.get('fit_profile') == FEMALE_FIT:
            continue
        if record['bbox'][3] <= FIT_TOP or record['bbox'][1] >= FIT_BOTTOM:
            continue
        for name in ('path', 'fabric_mask'):
            if name in record:
                path = ROOT / record[name]
                with Image.open(path) as source:
                    fitted = Image.fromarray(fit_female_pixels(np.asarray(source.convert('RGBA'))))
                fitted.save(path)
                if name == 'path':
                    record['bbox'] = list(fitted.getbbox())
        for height_key, width_key in (('belt_anchor_y', 'belt_span'), ('waist_y', 'waist_span')):
            height, width = record.get(height_key), record.get(width_key)
            if width and height is not None and FIT_TOP <= height < FIT_BOTTOM:
                record[width_key] = round(2 * np.interp(width / 2, FIT_DISTANCES, FIT_TARGETS[height - FIT_TOP]))
        record['fit_profile'] = FEMALE_FIT


def region(x0, y0, x1, y1):
    return (X >= x0) & (X < x1) & (Y >= y0) & (Y < y1)


def polygon(points):
    mask = Image.new('1', SIZE)
    ImageDraw.Draw(mask).polygon(points, fill=1)
    return np.array(mask)


def load(name):
    path = ROOT / 'ming-master.png' if name == 'ming-m' else SOURCES / (name + '.png')
    pixels = np.array(Image.open(path).convert('RGBA'))
    if pixels.shape[:2] != (HEIGHT, WIDTH):
        raise ValueError(f'{name}: unexpected canvas {pixels.shape}; registration must preserve scale')
    keep = components(pixels[:, :, 3] >= 180, 12)
    pixels[~keep] = 0
    pixels[keep, 3] = 255
    return pixels


def components(mask, minimum=12):
    labels, _ = ndi.label(mask, structure=STRUCTURE)
    counts = np.bincount(labels.ravel())
    accepted = counts >= minimum
    accepted[0] = False
    return accepted[labels]


def grow(mask, radius=1):
    return ndi.maximum_filter(mask, size=radius * 2 + 1)


def rgb(source):
    return source[:, :, :3].astype(np.int16).transpose(2, 0, 1)


def select(source, mask):
    result = np.zeros_like(source)
    result[mask] = source[mask]
    return result


def skin(source):
    r, g, b = rgb(source)
    return (source[:, :, 3] > 0) & (r > 118) & (r - g > 10) & (g - b > 7) & (g > r * .59)


def skin_borders(source, area, radius=2):
    return grow(ndi.binary_fill_holes(components(skin(source) & area, 40)), radius) & area


def save(key, source, slot, name, **metadata):
    source=source.copy()
    source[source[:,:,3]==0]=0
    image = Image.fromarray(source)
    bounding = image.getbbox()
    if not bounding:
        raise ValueError(f'Empty layer {key}')
    path = Path('items') / (key + '.png')
    (ROOT / path).parent.mkdir(exist_ok=True)
    image.save(ROOT / path)
    ASSETS[key] = dict(slot=slot, path=path.as_posix(), bbox=list(bounding), name=name, **metadata)
    return key


def erase(source, mask, allowed=None):
    """Fill occluded textile with its closest remaining source pixels."""
    if not np.any(mask):
        return source.copy()
    fill = (source[:, :, 3] > 0) & ~mask
    if allowed is not None:
        fill &= allowed
    if not fill.any():
        raise ValueError('Refill requires a surrounding textile sample')
    indices = ndi.distance_transform_edt(~fill, return_distances=False, return_indices=True)
    result = source.copy()
    result[mask] = source[indices[0][mask], indices[1][mask]]
    return result


def gray(source):
    result = source.copy()
    r, g, b = rgb(source)
    result[:, :, :3] = np.round(.24*r + .52*g + .24*b).astype(np.uint8)[:, :, None]
    return result


def write_json(name, data):
    (ROOT / name).write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding='utf-8')


def palette_mask(source, rank):
    red, green, blue = rgb(source)
    thresholds = {'ink': (red < 102) & (green < 102) & (blue < 122),
                  'gold': (red > 103) & (green > 68) & (green - blue > 29) & (red - blue > 40),
                  'olive': (green > red * .89) & (green > blue * 1.2) & (green > 42),
                  'red': (red > green * 1.45) & (red > blue * 1.35)}
    return thresholds[rank] & (source[:, :, 3] > 0)


def source_accessory(source, box, palette, minimum=15, edge=2):
    seeds = components(region(*box) & palette_mask(source, palette), minimum)
    return grow(ndi.binary_fill_holes(seeds), edge) & region(*box) & (source[:, :, 3] > 0)


def wear(source, feet_y, *, bare_arms=False, start=276):
    """Keep the garment silhouette, with exposed skin owned by the body."""
    frame = region(110, start, 920, feet_y) & (source[:, :, 3] > 0)
    hand_y = 530 if bare_arms else 825
    arm_area = region(260, hand_y, 389, 949) | region(630, hand_y, 788, 949)
    neck_area = region(454, start, 571, 333)
    r,g,b=rgb(source)
    warm=(r-g>29)&(g-b>13)&(r>168)&(g>r*.59)&(r>b*1.20)
    frame &= ~grow(ndi.binary_fill_holes(components(warm & arm_area, 60)),1)
    frame &= ~grow(ndi.binary_fill_holes(components(warm & neck_area, 70)),1)
    return select(source, components(frame, 28))


def garment_before_belt(robe, belt, replacement=None):
    cut = belt[:, :, 3] > 0
    result = erase(robe, cut)
    if replacement is not None:
        exact = cut & (replacement[:, :, 3] > 0)
        result[exact] = replacement[exact]
    return result


def shoe_pair(source, y, sandals=False):
    mask = region(335, y, 684, HEIGHT) & (source[:, :, 3] > 0)
    if sandals:
        # Sandals contain only leather and enclosing edge pixels.
        r, g, b = rgb(source)
        mask &= (r < 157) | (g < r * .65) | (b < r * .38)
        return select(source, components(mask, 14))
    return select(source, components(mask, 22))


def body_profile(source, identifier, *, neckline=310, feet=1420, dark=False):
    """Skin exposed by low-neck and short-sleeve garments stays on a body layer."""
    path=Path('bodies')/(identifier+'-exposed.png')
    rr,gg,bb=rgb(source)
    shade=(rr>gg*1.14)&(gg>bb*1.07)&(rr>65) if dark else (rr-gg>23)&(gg-bb>13)&(rr>145)
    arms_end=820 if identifier in ('rome-f','modern-floral','modern-evening') else 959
    arms=region(223,neckline,414,arms_end)|region(601,neckline,804,arms_end)
    torso=region(384,neckline,645,456)
    feet_area=region(358,feet,656,HEIGHT)
    mask=ndi.binary_fill_holes(components(shade&(arms|torso|feet_area)&(source[:,:,3]>0),80))
    result=select(source,mask)
    if identifier in ('rome-f', 'modern-floral', 'modern-evening'):
        result=fit_female_pixels(result)
    Image.fromarray(result).save(ROOT/path)
    return path.as_posix()


def make_bases(master):
    bodies = {}
    marks = {
        'eye-left': region(459, 188, 502, 207),
        'eye-right': region(523, 188, 566, 206),
        'brow-left': region(461, 177, 503, 191),
        'brow-right': region(522, 177, 565, 191),
        'mouth': region(493, 246, 532, 255),
    }
    features = {}
    for sex, sid in [('male','base-m-bald'),('female','female-face-v3'),('female_cute','female-cute-v3')]:
        source = load(sid)
        if sex.startswith('female'):
            source[Y>=290]=load('base-f-bald')[Y>=290]
            if (SOURCES/'female-hands-v4.png').exists():
                hands=region(268,812,365,989)|region(660,812,753,989)
                source[hands]=load('female-hands-v4')[hands]
            source=fit_female_pixels(source)
        body = source.copy()

        style_source = master if sex == 'male' else source
        er, eg, eb = rgb(style_source)
        eye_area = marks['eye-left'] | marks['eye-right']
        brow_area = marks['brow-left'] | marks['brow-right']
        mouth_area=marks['mouth']
        if sex.startswith('female'):
            eye_area=region(449,184,507,211)|region(519,184,578,211)
            brow_area=region(449,167,507,183)|region(518,167,578,183)
            mouth_area=region(487,239,538,258)
        dark = (er < 143) & (eg < 129) & (eb > er * .51)
        eye_mask = eye_area & (dark | (eb > er * .95) | ((eg > er*.89) & (eb > er*.81))) & (style_source[:, :, 3]>0)
        brow_mask = brow_area & dark & ~eye_mask & (style_source[:, :, 3]>0)
        mouth_mask = mouth_area & ((er < 176) | (eg < er * (.74 if sex.startswith('female') else .63))) & (style_source[:, :, 3]>0)
        if sex.startswith('female'):
            mark_pixels=(er-eg>50)&(eg-eb<42)&(er>150)
            mouth_mask |= mouth_area&components(mark_pixels,10)
        features[sex] = (select(style_source, eye_mask), select(style_source, brow_mask),
                         select(style_source, mouth_mask))
        # Erase the full registered feature band on the body, even when the
        # reference and base eyebrows have slightly different coverage.
        removed = (eye_area | brow_area | mouth_area) & (body[:, :, 3] > 0)
        if sex=='male':
            removed &= region(456,173,567,256)
        else:
            removed &= grow(eye_mask|brow_mask|mouth_mask,2)
        allowed = skin(body) & region(448, 146, 576, 275)
        body = erase(body, removed, allowed=allowed)
        body_path = ROOT / 'bodies' / (sex + '.png')
        body_path.parent.mkdir(exist_ok=True)
        Image.fromarray(body).save(body_path)
        bodies[sex] = body_path.relative_to(ROOT).as_posix()
    return bodies, features


def face_layers(features):
    masks = ROOT / 'masks'
    masks.mkdir(exist_ok=True)
    for key, name, sex, upper in [
        ('almond', '清秀', 'male', 0), ('soft', '温和', 'female', 0),
        ('focused', '专注', 'male', 2), ('relaxed_narrow', '半垂', 'male', 4),
        ('cute','圆杏眼','female_cute',0),
    ]:
        eyes = features[sex][0].copy()
        if upper:
            # Lower only the upper edge; pupils and the eye corners stay put.
            yy = np.indices((HEIGHT, WIDTH))[0]
            lids = (yy >= 188) & (yy < 188 + upper)
            eyes[lids] = 0
        r, g, b = rgb(eyes)
        iris_pixels = (((b > r + 12) | ((g > r+12)&(b>r+7))) & (b > 57) &
                       (eyes[:, :, 3] > 0) &
                       (region(474, 193, 495, 205) | region(529, 192, 551, 205)))
        mask = masks / (key + '.png')
        Image.fromarray(select(gray(eyes), iris_pixels)).save(mask)
        save('eyes-common-'+key, eyes, 'eyes', name, iris_mask=mask.relative_to(ROOT).as_posix())

    for key, name, sex in [('neutral','平静','male'), ('subtle_smile','柔和','female'),
                           ('neutral-firm','坚定','male'), ('reserved','淡然','female'),
                           ('cute','甜笑','female_cute')]:
        raw = features[sex][2].copy()
        if key in ('neutral-firm', 'reserved'):
            raw[:, :500] = 0
            raw[:, 526:] = 0
        save('mouth-common-'+key, raw, 'mouth', name)

    for key, name, dy, height, arched in [
        ('fine_straight','细平眉',0,3,False), ('soft_arc','柔弧眉',0,3,True),
        ('sword','剑眉',-3,5,False), ('low_straight','低平眉',2,3,False),
        ('thick_straight','粗平眉',-1,6,False), ('willow','柳叶眉',-2,2,True),
    ]:
        if key == 'fine_straight':
            shaped = gray(features['male'][1])
        else:
            canvas = Image.new('RGBA', SIZE)
            draw = ImageDraw.Draw(canvas)
            points = [(462,183+dy),(475,179+dy-(2 if arched else 0)),
                      (487,180+dy),(501,186+dy),
                      (495,186+dy+height),(479,182+dy+height),(465,185+dy)]
            draw.polygon(points, fill=(84,84,84,255))
            draw.polygon([(1024-x,y) for x,y in points], fill=(84,84,84,255))
            shaped = np.array(canvas)
        save('brows-common-'+key, shaped, 'brows', name, palette_role='brows')
    save('brows-common-elegant',gray(features['female'][1]),'brows','端雅眉',palette_role='brows')
    save('brows-common-cute',gray(features['female_cute'][1]),'brows','柔弯眉',palette_role='brows')

    # The nose shading is already on the body. A small standalone nose accent
    # provides the common slot used by the wardrobe and CLI compositor.
    master = load('ming-m')
    save('nose-common-small', select(master, region(504,225,510,234) & skin(master)), 'nose', '自然鼻影')


def face_details():
    """Extract tonal ageing marks and separately tintable whiskers."""
    zones=(
        polygon([(461,156),(479,140),(544,140),(565,157),(559,171),(464,171)])|
        region(448,193,462,223)|region(562,193,576,223)|
        region(458,207,499,227)|region(524,207,567,227)|
        polygon([(479,221),(496,232),(495,251),(478,258),(472,241)])|
        polygon([(539,221),(527,232),(530,254),(546,257),(553,239)])|
        region(486,254,538,271)
    )
    ages=[('adult','青年'),('middle','中年'),('elder','老年')]
    for sex,short in [('male','m'),('female','f')]:
        base=load('base-'+short+'-bald')
        base_luma=gray(base)[:,:,0].astype(np.float32)
        for age,label in ages[1:]:
            source=load(f'age-{age}-{short}')
            luma=gray(source)[:,:,0].astype(np.float32)
            diff=luma-base_luma
            # Local lighting drift is not an ageing mark. Retain small
            # signed changes that follow actual wrinkles and skin detail.
            residual=diff-ndi.gaussian_filter(diff,6)
            valid=zones&skin(source)&skin(base)
            shadow=np.maximum(0,-residual-4)
            glow=np.maximum(0,residual-7)
            strength=1.7 if age=='elder' else 1.20
            shadow=components(valid&(shadow>3),4)*np.clip(shadow*strength*2.4,0,108)
            glow=components(valid&(glow>4),5)*np.clip(glow*strength*1.38,0,46)
            art=np.zeros_like(source)
            art[shadow>0,:3]=(79,43,49)
            art[glow>0,:3]=(250,226,193)
            art[:,:,3]=np.maximum(shadow,glow).astype(np.uint8)
            save('age-'+sex+'-'+age,art,'age',label)

    for key,label,area,edge in [
        ('moustache','短髭',polygon([(470,236),(492,227),(531,227),(552,236),(556,250),(469,250)]),110),
        ('goatee','山羊胡',polygon([(482,254),(543,254),(548,287),(527,327),(498,327),(477,287)]),125),
        ('full','短络腮胡',polygon([(445,200),(465,198),(483,220),(541,220),
                                    (558,197),(579,198),(580,271),(542,329),(480,329),(445,271)]),139),
        ('stubble','胡茬',polygon([(448,213),(473,221),(550,221),(573,213),(567,255),
                                    (549,274),(511,285),(473,269),(457,250)]),157),
    ]:
        source=load('beard-'+key)
        r,g,b=rgb(source)
        dark=(r<edge)&(g<edge)&(b>r*.59)
        m=components(area & dark & (source[:,:,3]>0),5 if key=='stubble' else 15)
        if key=='stubble':
            base=load('base-m-bald')
            graphite=gray(source)
            delta=gray(base)[:,:,0].astype(np.int16)-graphite[:,:,0].astype(np.int16)
            m=components(area&(delta>13)&(source[:,:,3]>0)&skin(base),3)
            graphite[:,:,3]=np.where(m,np.clip(delta*2,25,105),0)
            art=graphite
        else:
            art=gray(select(source,ndi.binary_fill_holes(m)&(source[:,:,3]>0)))
            # A connected moustache leaves the mouth readable.
            if key=='full':
                art[region(491,244,533,254)&skin(source)]=0
        save('beard-common-'+key,art,'beard',label,palette_role='beard')

    art=Image.new('RGBA',SIZE)
    d=ImageDraw.Draw(art)
    d.ellipse((549,213,553,217),fill=(116,65,57,215))
    save('mark-common-mole',np.array(art),'mark','小痣')
    art=Image.new('RGBA',SIZE)
    d=ImageDraw.Draw(art)
    for x,y in [(467,213),(475,216),(478,210),(485,215),(490,211),
                (533,210),(539,214),(546,211),(553,216),(559,212),(505,215),(514,214)]:
        d.rectangle((x,y,x+1,y+1),fill=(143,79,59,140))
        d.point((x+2,y),fill=(158,89,60,90))
    save('mark-common-freckles',np.array(art),'mark','雀斑')
    return {
        'ages':[{'id':key,'name':label} for key,label in ages],
        'beards':[{'id':key,'name':name} for key,name in
                  [('none','无'),('stubble','胡茬'),('moustache','短髭'),('goatee','山羊胡'),('full','短络腮胡')]],
        'marks':[{'id':key,'name':name} for key,name in [('none','无'),('mole','小痣'),('freckles','雀斑')]],
        'age_thresholds':{'middle':40,'elder':60},
    }


def makeup_layers():
    base=load('female-face-v3')
    r0,g0,b0=rgb(base)
    cheeks=polygon([(455,207),(484,208),(489,220),(469,233),(455,223)])|polygon(
        [(569,207),(540,208),(535,220),(555,233),(569,223)])
    lid=polygon([(448,184),(472,181),(497,185),(502,194),(464,195),(448,202)])|polygon(
        [(576,184),(552,181),(527,185),(522,194),(560,195),(576,202)])
    lips=polygon([(489,246),(501,241),(524,241),(536,246),(523,256),(505,256)])
    styles=[('none','自然'),('soft','淡桃妆'),('red','朱唇妆'),('eye','暮色眼妆')]
    for key, name in styles[1:]:
        source=load('makeup-'+key)
        r,g,b=rgb(source)
        art=np.zeros_like(source)
        blush=(r-g)-(r0-g0)
        m=cheeks&(blush>6)&skin(base)&skin(source)
        art[m,:3]=(214,93,99)
        art[m,3]=np.clip(blush[m]*3,17,111)
        mouth=lips&(source[:,:,3]>0)&((r-g)>18)&(((r-g)>(r0-g0)+6)|(g<132))
        art[mouth,:3]=source[mouth,:3]
        art[mouth,3]=215 if key=='red' else 140
        if key=='eye':
            ink=lid & (r<181)&(g<r*.87)&(b>g*.88)&(source[:,:,3]>0)
            ink&=~region(467,193,499,207)&~region(525,193,557,207)
            art[ink,:3]=source[ink,:3]
            art[ink,3]=200
        save('makeup-common-'+key,art,'makeup',name)
    return [{'id':key,'name':name} for key,name in styles]


def add_face_options(options):
    options.update(face_details())
    options['makeup']=makeup_layers()
    for preset in options['face_presets']:
        if preset['id']=='gentle':
            preset.update(name='端雅',brows='elegant',mouth='subtle_smile')
    options['face_presets']=[p for p in options['face_presets'] if p['id']!='cute']
    options['face_presets'].append(dict(id='cute',name='甜美',eyes='cute',brows='cute',mouth='cute',body_variant='female_cute'))
    options['eyebrows']=[p for p in options['eyebrows'] if p['id'] not in ('elegant','cute')]
    options['eyebrows'] += [dict(id='elegant',name='端雅眉'),dict(id='cute',name='柔弯眉')]


def hair_layers():
    for key, sid, title in [('short','base-m','短发'), ('tied','hair-tied','束发'),
                            ('bun','tang-f','发髻'), ('long','rome-f','长发')]:
        source = load(sid)
        r, g, b = rgb(source)
        dark = (r < 161) & (g < 149) & (b < 167)
        if key in ['short','tied']:
            dark &= b >= r * .86
        frame = region(389, 0, 636, 290)
        face = polygon([(458,177),(565,177),(567,238),(545,280),(481,280),(454,240)])
        mask = dark & frame & ~face & (source[:, :, 3] > 0)
        if key == 'bun':
            mask &= ~region(408,67,611,99) | region(451,67,562,99)
        mask=ndi.binary_fill_holes(components(mask,42)) & (source[:,:,3]>0)
        save('hair-common-'+key, gray(select(source, mask)), 'hair', title,
             palette_role='hair')
        if key == 'long':
            rear = region(307, 277, 713, 823) & dark
            rear &= (r > g * 1.13) | ((b >= g) & (r > g*.91))
            rear = select(source, components(rear & (source[:, :, 3] > 0), 90))
            save('back-common-long-hair', gray(rear), 'back', '长发后层', palette_role='hair')



def ming_mamian_skirt(garment):
    r,g,b=rgb(garment)
    seed=(r>g*1.38)&(r>b*1.12)&region(130,730,900,1452)&(garment[:,:,3]>0)
    visible=grow(ndi.binary_fill_holes(components(seed,80)),2)&(garment[:,:,3]>0)
    skirt=select(garment,components(visible,2000))
    waist_y=560
    join_y=790
    # Continue the original front panel and pleats up to a separate skirt band.
    # Sample from intact skirt rows below the long jacket's hem.
    edge=np.flatnonzero(skirt[join_y,:,3])
    widths=[(waist_y,431,591),(580,421,601),(628,405,617),
            (690,382,638),(740,368,651),(join_y,edge[0],edge[-1])]
    rows,lefts,rights=np.asarray(widths).T
    for y in range(waist_y,join_y):
        left=round(np.interp(y,rows,lefts))
        right=round(np.interp(y,rows,rights))
        source_y=join_y+round((join_y-y)*.16)
        x_span=np.flatnonzero(skirt[source_y,:,3])
        offsets=np.rint(np.linspace(x_span[0],x_span[-1],right-left+1)).astype(int)
        cloth=skirt[source_y,offsets].copy()
        seam={0:.55,1:.69,2:1.13,15:1.08,16:.58}.get(y-waist_y,.89 if y<waist_y+16 else 1)
        cloth[:,:3]=(cloth[:,:3]*seam).clip(0,255).astype(np.uint8)
        # The former top edge also includes the jacket's pale hem. Replace
        # that whole row so only the new waistband has a horizontal seam.
        skirt[y]=0
        skirt[y,left:right+1]=cloth
    for y in range(850,940):
        left=round(np.interp(y,[850,940],[352,314]))
        right=round(np.interp(y,[850,940],[668,701]))
        donor=skirt[940+(940-y)//14]
        span=np.flatnonzero(donor[:,3])
        offsets=np.rint(np.linspace(span[0],span[-1],right-left+1)).astype(int)
        skirt[y,:left]=0
        skirt[y,right+1:]=0
        edge=skirt[y,left:right+1]
        missing=edge[:,3]==0
        edge[missing]=donor[offsets[missing]]
    key=save('legs-ming-mamian-f',skirt,'legs','明 · 绛色马面裙',over_shoes=True,
             waist_y=waist_y,waist_span=160)
    return key,visible


def historical_layers():
    master = load('ming-m')
    outfits = []

    def part(source, mask, key, slot, name, **metadata):
        return save(key, select(source, mask & (source[:,:,3] > 0)), slot, name, **metadata)

    def look(key, sex, title, hair, items):
        record=dict(id=key, body=sex, name=title, hair=hair, items=items,
                    face_preset='clear' if sex=='male' else 'gentle',
                    iris_palette='blue', hair_palette='ink')
        outfits.append(record)
        return record

    def belt(source, points, key, title, y, raw=None):
        mask = polygon(points)
        if raw is not None:
            mask &= raw
        result = select(source, mask & (source[:,:,3] > 0))
        if y != 651:
            moved = Image.new('RGBA', SIZE)
            moved.paste(Image.fromarray(result), (0, 651-y))
            saved = np.array(moved)
        else:
            saved = result
        key = save(key, saved, 'belt', title, width_span=max(x for x,_ in points)-min(x for x,_ in points))
        return key, result

    def shoe(source, y, key, title, sandals=False):
        result = shoe_pair(source, y, sandals)
        return save(key, result, 'shoes', title, **({} if sandals else {'hide_feet_y': y}))

    hat_m = region(340,0,682,156) | region(350,140,438,213) | region(591,140,674,213)
    hat_m |= polygon([(429,144),(594,144),(595,174),(561,161),(512,156),(465,162),(429,175)])
    mi_hat = part(master, hat_m, 'hat-ming-wusha','hat','明 · 乌纱帽',hair_mode='covered')
    mi_belt, original_belt = belt(master,[(383,619),(416,633),(613,632),(632,620),(641,662),
                                          (618,674),(512,679),(401,670),(379,660)],
                                  'belt-ming-jade','明 · 玉带',651)
    mi_shoes = shoe(master,1448,'shoes-ming-zao','明 · 皂靴')
    red = wear(master,1451)
    cleaner = wear(load('ming-clean'),1451)
    red = garment_before_belt(red, original_belt, cleaner)
    mi_robe = save('robe-ming-bufu-red-m',red,'robe','明 · 绯色仙鹤补服',belt_span=253,belt_anchor_y=651)
    look('ming-m','male','明 · 常服仙鹤补服','short',[mi_shoes,mi_robe,mi_belt,mi_hat])

    tang = load('tang-m')
    tang_hat = part(tang,region(398,0,621,158) | polygon([(424,151),(593,151),(598,177),(549,158),(475,158),(425,180)]),
                    'hat-tang-futou','hat','唐 · 软脚幞头',hair_mode='covered')
    ties = source_accessory(tang,(417,235,613,326),'ink')
    ties &= (X<470) | (X>549)
    ta_back = part(tang,ties,'back-tang-futou-ties','back','唐 · 幞头后带',requires_hat=tang_hat)
    tang_shoes = shoe(tang,1427,'shoes-tang-boots','唐 · 乌皮靴')
    tablets = source_accessory(tang,(636,880,702,1081),'gold',50)
    r,g,b = rgb(tang)
    tablets |= ((g > r * .83) & (b > r *.53) & (r>118) & region(636,880,698,1080) & (tang[:,:,3]>0))
    tablets = ndi.binary_fill_holes(components(tablets,60))
    tablet = part(tang,tablets,'hand-tang-hu','hand','唐 · 笏')
    belt_points = [(367,623),(382,617),(631,617),(644,625),(657,749),(619,766),(627,867),
                   (561,867),(559,750),(368,748)]
    belt_shape = polygon(belt_points)
    dark_brown = (r > b * 1.03) & (g > b * .97) & (r>31)
    tang_belt, tb = belt(tang,belt_points,'belt-tang-diexie','唐 · 蹀躞带',649,
                         raw=grow(components((dark_brown|palette_mask(tang,'gold'))&belt_shape,40),2))
    ta_raw = wear(tang,1437)
    belt_residue = grow(belt_shape & (r>b*.93)&(g>b*.88)&(tang[:,:,3]>0),3)
    ta_raw = erase(ta_raw,belt_residue & (ta_raw[:,:,3]>0),allowed=(b>g*1.18)&(r>g*1.13))
    tablet_outline=polygon([(661,875),(694,881),(678,1062),(661,1080),(638,1070)])
    ta_raw = erase(ta_raw,tablet_outline & (ta_raw[:,:,3]>0),allowed=((b > g*1.16) & (r > g*1.1)))
    tang_key='robe-tang-yuanling-purple-m'
    tang_robe = save(tang_key,ta_raw,'robe','唐 · 紫圆领袍',belt_span=260,belt_anchor_y=649,
                     **fabric(tang_key,ta_raw,(Y>340)&(b>g*1.13)))
    look('tang-m','male','唐 · 幞头紫袍','tied',[ta_back,tang_shoes,tang_robe,tang_belt,tang_hat,tablet])

    qing = load('qing-m')
    inner = load('qing-inner')
    qing_cap = part(qing,region(377,0,697,152)|polygon([(390,148),(627,148),(612,181),(585,182),(553,157),
                  (463,157),(434,182),(413,182)])|region(623,123,696,207),
                    'hat-qing-nuanmao','hat','清 · 暖帽',hair_mode='covered')
    cuffs = region(264,778,361,862)|region(655,778,757,862)
    r,g,b=rgb(inner)
    cuffs &= (r > b*.77) & (inner[:,:,3]>0) & ~skin_borders(inner,region(265,825,760,950))
    cuffs = grow(components(cuffs,30),1)
    q_cuff = part(inner,cuffs,'outer-qing-cuffs','outer','清 · 马蹄袖')
    q_robe = wear(inner,1451)
    q_robe = erase(q_robe,cuffs & (q_robe[:,:,3]>0),allowed=(b>r*1.7)&(b>g*1.45))
    q_blue = save('robe-qing-blue-m',q_robe,'robe','清 · 蓝袍',belt_anchor_y=650,belt_span=248)
    q_boot = shoe(qing,1441,'shoes-qing-boots','清 · 黑靴')
    beads_roi = polygon([(445,291),(469,296),(444,429),(450,522),(482,621),(511,637),
                         (539,617),(575,518),(582,400),(557,290),(576,288),(604,399),
                         (597,532),(565,633),(530,668),(531,820),(491,820),(492,665),
                         (460,637),(430,542),(421,419)])
    r,g,b = rgb(qing)
    bead = (r > 110) & (r > g*1.38) & (g > b*1.28)
    pendant = region(489,657,537,820) & (r > 99) & (g > b*1.15)
    bead_mask = grow(ndi.binary_fill_holes(components((bead|pendant)&beads_roi,28)),2)&beads_roi
    q_beads = part(qing,bead_mask,'neck-qing-chaozhu','neck','清 · 朝珠')
    outer = wear(qing,939,start=297)
    outer_roi = polygon([(453,302),(573,302),(650,331),(707,367),(827,704),(758,748),
                         (656,741),(677,930),(532,936),(513,923),(491,936),(346,928),
                         (367,740),(264,749),(195,706),(316,384),(366,345)])
    r,g,b=rgb(outer)
    outer_roi &= ~((b > r*2.05)&(b>g*1.72)&(g<79)&(Y>718))
    outer_roi &= ~((b > r*1.68)&(b>g*1.33)&region(461,294,563,348))
    outer = select(outer,outer_roi)
    outer = erase(outer,bead_mask & (outer[:,:,3]>0))
    q_outer = save('outer-qing-bugua-m',outer,'outer','清 · 石青补褂')
    look('qing-m','male','清 · 暖帽补褂朝珠','short',[q_boot,q_blue,q_outer,q_cuff,q_beads,qing_cap])

    rome=load('rome-m')
    laurel = source_accessory(rome,(397,37,633,156),'olive',30)
    rm_hat = part(rome,laurel,'hat-rome-laurel','hat','罗马 · 月桂冠',hair_mode='crown')
    rm_robe = save('robe-rome-toga-purple-m',wear(rome,1433,bare_arms=True,start=284),'robe','罗马 · 白托加紫边',
                   belt_anchor_y=655,belt_span=292,body_overlay=body_profile(rome,'rome-m'))
    rm_shoes = shoe(rome,1436,'shoes-rome-sandals','罗马 · 皮凉鞋',sandals=True)
    look('rome-m','male','罗马 · 月桂紫边托加','short',[rm_shoes,rm_robe,rm_hat])

    tf=load('tang-f')
    tf_clean=load('tang-f-clean')
    front_pibo=source_accessory(tf,(138,290,872,925),'olive')
    back_pibo=source_accessory(tf,(122,738,894,1280),'olive')
    front_pibo |= back_pibo & (Y<935)
    back_pibo &= Y>=935
    tf_front=part(tf,front_pibo,'outer-tang-pibo-front','outer','唐 · 披帛前层')
    tf_back=part(tf,back_pibo,'back-tang-pibo','back','唐 · 披帛后层')
    tf_belt,_=belt(tf,[(419,559),(607,556),(612,614),(568,622),(568,1038),
                       (518,1050),(459,1040),(462,621),(415,613)],
                   'belt-tang-sash','唐 · 裙腰绦带',582,raw=grow(palette_mask(tf,'gold'),2))
    tf_gar=wear(tf_clean,1466,start=283)
    tf_pink=(tf_clean[:,:,0].astype(float)>tf_clean[:,:,1]*1.19)&(tf_clean[:,:,0].astype(float)>tf_clean[:,:,2]*1.05)
    tf_skirt=part(tf_gar,region(172,540,855,1466)&grow(ndi.binary_fill_holes(components(tf_pink&(Y>540),60)),1),
                  'legs-tang-qun-pink-f','legs','唐 · 绯色襦裙',over_shoes=True,waist_y=556,waist_span=192)
    rr,gg,bb=rgb(tf_gar)
    tf_blouse=part(tf_gar,region(148,281,874,928)&((bb>rr*.58)|(gg>rr*.68))&~(tf_pink&(Y>=540)),
                   'robe-tang-ru-ivory-f','robe','唐 · 象牙白交领襦',belt_anchor_y=582,belt_span=191)
    tf_shoe=shoe(tf,1455,'shoes-tang-embroidered','唐 · 绣履')
    look('tang-f','female','唐 · 襦裙披帛','bun',[tf_back,tf_shoe,tf_skirt,tf_blouse,tf_front,tf_belt])

    mf=load('ming-f')
    mf_gar=wear(mf,1452,start=279)
    mf_skirt,skirt_mask=ming_mamian_skirt(mf_gar)
    mf_jacket=part(mf_gar,region(125,279,900,888)&~skirt_mask,
                   'robe-ming-ao-teal-f','robe','明 · 青袄',belt_anchor_y=648,belt_span=218)
    mf_shoes=shoe(mf,1444,'shoes-ming-embroidered','明 · 绣履')
    look('ming-f','female','明 · 青袄马面裙','bun',[mf_shoes,mf_skirt,mf_jacket])

    qf=load('qing-f')
    qf_hat=part(qf,polygon([(305,0),(718,0),(725,145),(588,145),(563,84),
                            (463,84),(431,145),(305,145)]),
                'hat-qing-liangbatou','hat','清 · 两把头',hair_mode='liangbatou')
    qf_robe=save('robe-qing-qizhuang-lavender-f',wear(qf,1449),'robe','清 · 紫色旗装',
                 belt_anchor_y=650,belt_span=257)
    qf_shoes=shoe(qf,1445,'shoes-qing-embroidered','清 · 绣鞋')
    look('qing-f','female','清 · 旗装两把头','tied',[qf_shoes,qf_robe,qf_hat])

    rf=load('rome-f')
    rf_clean=load('rome-f-clean')
    palla=source_accessory(rf,(163,308,862,1332),'olive',45,edge=2)
    rf_back=part(rf,palla&((Y>=923)|(X<337)|(X>688)),'back-rome-palla','back','罗马 · 披巾后层')
    rf_front=part(rf,palla&~((Y>=923)|(X<337)|(X>688)),'outer-rome-palla-front','outer','罗马 · 披巾前层')
    rf_belt,_=belt(rf,[(413,567),(610,566),(618,597),(408,599)],'belt-rome-gold','罗马 · 金色束带',584,
                   raw=grow(palette_mask(rf,'gold'),3))
    rf_neck=source_accessory(rf,(468,304,557,375),'gold',20,edge=2)
    rf_neck_key=part(rf,rf_neck,'neck-rome-bronze','neck','罗马 · 铜项坠')
    rf_robe=save('robe-rome-stola-ivory-f',wear(rf_clean,1450,start=305,bare_arms=True),'robe',
                 '罗马 · 斯托拉',belt_anchor_y=584,belt_span=207,
                 body_overlay=body_profile(rf_clean,'rome-f',neckline=304))
    look('rome-f','female','罗马 · 斯托拉披巾','long',[rf_back,rm_shoes,rf_robe,rf_front,rf_belt,rf_neck_key])

    if (SOURCES/'ming-emperor.png').exists():
        emperor_layers(outfits, look, part, shoe, belt)
    extended_layers(look, part, shoe, belt)
    civilian_layers(look, part, shoe, belt)
    return outfits


def emperor_layers(outfits, look, part, shoe, belt):
    source=load('ming-emperor')
    r,g,b=rgb(source)
    cap=(Y<157) & region(295,0,728,260)
    hat=part(source,cap,'hat-ming-mian','hat','明 · 十二旒冕',hair_mode='covered')
    textile=wear(source,1471)
    knees=polygon([(454,710),(558,710),(608,1091),(402,1091)])
    outer_panel=knees & (Y>=710) & (Y<=1091)
    belt_polygon=[(376,640),(637,640),(638,713),(376,713)]
    sash=polygon(belt_polygon)&(r>105)&(g>r*.76)&(b>r*.60)
    warm=(r>g*1.25)&(r>b*1.18)
    skirt_mask=grow(ndi.binary_fill_holes(components(warm & ~knees & region(148,992,880,1447),80)),2)
    top=region(100,274,924,1200)&~(skirt_mask|outer_panel)
    top &= ~(warm & (Y>1030))
    jacket=select(textile,top)
    jacket=erase(jacket,sash&(jacket[:,:,3]>0))
    robe=save('robe-ming-gun-ink-m',jacket,'robe','明 · 玄衣',belt_anchor_y=676,belt_span=261)
    skirt=part(textile,skirt_mask,'legs-ming-xunshang-m','legs','明 · 纁裳',over_shoes=True)
    panel=part(textile,outer_panel,'outer-ming-bixi','outer','明 · 蔽膝')
    strap,_=belt(source,belt_polygon,'belt-ming-dadai','明 · 大带',676,raw=sash)
    shoes=shoe(source,1441,'shoes-ming-ritual','明 · 礼舄')
    look('ming-emperor','male','明 · 皇帝衮冕','tied',[skirt,shoes,robe,panel,strap,hat])


def correct_collars():
    for key,source,area in [
        ('robe-ming-gun-ink-m','ming-emperor-closure',region(314,275,709,646)),
        ('robe-ming-ao-teal-f','ming-f-closure',region(348,275,688,754)),
    ]:
        record=ASSETS[key]
        garment=np.array(Image.open(ROOT/record['path']).convert('RGBA'))
        donor=select(wear(load(source),754,start=275),area)
        if record.get('fit_profile') == FEMALE_FIT:
            donor=fit_female_pixels(donor)
        visible=(donor[:,:,3]>0)&((garment[:,:,3]>0)|(Y<342))
        garment[visible]=donor[visible]
        save(key,garment,record['slot'],record['name'],
             **{name:value for name,value in record.items() if name not in ('slot','name','path','bbox')})


def asante_head(base, source):
    # The generated skull has the same scale but sits 31 pixels higher.
    # Register the entire head before extracting its feature windows.
    head=np.zeros_like(source)
    head[31:310]=source[:279]
    r,g,b=rgb(head)
    foreground=(head[:,:,3]>0)&region(415,63,613,310)
    foreground&=(Y<277)|region(464,277,559,310)
    hair=foreground & (r<91)&(g<74)&(Y<202)
    clean_coils=components(hair,48)&~region(462,169,560,202)
    save('hair-common-coils',gray(select(head,clean_coils)),'hair','短卷发',palette_role='hair')
    base[:278]=0
    skin_area=foreground&~clean_coils
    base[skin_area&(Y<278)]=head[skin_area&(Y<278)]
    transition=skin_area&(Y>=278)&(base[:,:,3]>0)
    weight=np.clip((310-Y[transition])/32,0,1)[:,None]
    base[transition,:3]=np.round(head[transition,:3]*weight+base[transition,:3]*(1-weight))
    eyes=region(455,186,500,207)|region(522,186,567,207)
    eye=((r<88)|((g>132)&(b>110)))&eyes&foreground
    brow=region(453,171,500,188)|region(522,171,569,188)
    brow_mask=brow&(r<83)&foreground
    mouth=region(483,241,542,259)&(r<102)&foreground
    fill=eye|brow_mask|mouth
    clean_skin=skin_area&(r>103)&(g>r*.47)&(~fill)
    base=erase(base,fill&(base[:,:,3]>0),allowed=clean_skin)
    original_eyes=select(head,eye)
    iris=eye&(r>53)&(r<125)&(g<98)&(b<85)&(region(474,192,493,205)|region(532,192,550,205))
    mask=Path('masks/iris-asante.png')
    Image.fromarray(select(gray(head),iris)).save(ROOT/mask)
    save('eyes-common-asante',original_eyes,'eyes','柔和深棕眼',iris_mask=mask.as_posix())
    save('brows-common-asante',gray(select(head,brow_mask)),'brows','自然眉',palette_role='brows')
    save('mouth-common-asante',select(head,mouth),'mouth','平静唇形')
    return base


def accessories():
    sheet=Image.open(SOURCES/'accessories.png').convert('RGBA')
    sheet.putalpha(sheet.getchannel('A').point(lambda value: 255 if value>=180 else 0))
    mid_x,mid_y=sheet.width//2,sheet.height//2
    parts=[
        ('charm-ming-yapai','明 · 牙牌','charm',(0,0,mid_x,mid_y),(596,649),126,{'authority':2}),
        ('charm-common-sachet','绣花香囊','charm',(mid_x,0,sheet.width,mid_y),(407,647),91,{'charm':1,'composure':1}),
        ('brooch-rome-fibula','罗马 · 铜披扣','brooch',(0,mid_y,mid_x,sheet.height),(456,325),30,{'prestige':1}),
        ('pin-common-jade','玉簪','pin',(mid_x,mid_y,sheet.width,sheet.height),(463,82),24,{'charm':1}),
    ]
    for key,name,slot,box,xy,height,stats in parts:
        sprite=sheet.crop(box)
        sprite=sprite.crop(sprite.getbbox())
        sprite=sprite.resize((round(sprite.width*height/sprite.height),height),Image.Resampling.NEAREST)
        placed=Image.new('RGBA',SIZE)
        placed.paste(sprite,xy)
        save(key,np.array(placed),slot,name,bonuses=stats,**({'hat_incompatible':True} if slot=='pin' else {}))
    write_json('accessory_stats.json',{
        'units':'additive prototype points',
        'labels':{'authority':'威望','charm':'魅力','composure':'沉着','prestige':'仪表'},
        'items':{key:stats for key,_,_,_,_,_,stats in parts},
    })


def extended_layers(look, part, shoe, belt):
    sources=[
        ('pope-m','教皇 · 三重冠与礼披','pope','alb','礼仪长衣',1448,'short'),
        ('mongol-m','蒙古 · 草原袍服','mongol','deel','草原袍',1384,'braid'),
        ('abbasid-m','阿拔斯 · 缠头与长衣','abbasid','qamis','长衣',1455,'short'),
        ('viking-m','维京 · 羊毛短袍','norse','tunic','羊毛短袍',1390,'tied'),
        ('asante-m','阿散蒂 · 肯特披裹','asante','kente','肯特披裹',1445,'tied'),
    ]
    for sid,title,culture,identifier,garment_title,hem,hair in sources:
        if not (SOURCES/(sid+'.png')).exists():
            continue
        image=load(sid)
        r,g,b=rgb(image)
        body='asante' if culture=='asante' else 'male'
        coat=wear(image,hem,bare_arms=(culture=='asante'),start=277)
        extras=[]
        if culture in ('pope','abbasid','mongol'):
            hat_mask=region(295,0,735,163)
            if culture=='abbasid':
                hat_mask|=source_accessory(image,(555,193,614,326),'ink',30)
            extras.append(part(image,hat_mask,'hat-'+culture+'-formal','hat',
                               {'pope':'教皇三重冠','abbasid':'阿拔斯 · 缠头','mongol':'蒙古 · 皮沿帽'}[culture],
                               hair_mode='covered'))
        if culture in ('pope','abbasid','norse'):
            if culture=='pope':
                overlay=palette_mask(coat,'red')
                outer_label='教皇 · 礼披'
            elif culture=='abbasid':
                overlay=(b>r*1.10)&(b>g*1.12)&(b<157)&(coat[:,:,3]>0)
                outer_label='阿拔斯 · 靛色外袍'
            else:
                overlay=(g>r*.91)&(g>b*1.10)&(g>30)&(coat[:,:,3]>0)&(Y<1230)
                outer_label='维京 · 羊毛披风'
            overlay=grow(components(overlay,350),2)&(coat[:,:,3]>0)
            if overlay.sum()>2000:
                extras.append(part(coat,overlay,'outer-'+culture+'-cloak','outer',outer_label))
                inside=grow(ndi.binary_fill_holes(overlay),1)
                coat=erase(coat,overlay,allowed=(coat[:,:,3]>0)&~inside)
        if culture in ('norse','mongol'):
            shoe_line=1420 if culture=='norse' else 1340
            pants_y=1104 if culture=='norse' else 1245
            rr,gg,bb=rgb(coat)
            pant_mask=region(270,pants_y,747,shoe_line)&(coat[:,:,3]>0)
            if culture=='mongol':
                pant_mask&=~((bb>rr*1.1)&(gg>rr*1.08))
            else:
                pant_mask&=((bb>=rr*.74)|(Y>=1245))&(rr<150)&(region(350,1104,660,1445))
            if pant_mask.sum()>1500:
                extras.append(part(coat,pant_mask,'legs-'+culture+'-trousers','legs','长裤与腿部裹布'))
                coat=select(coat,~pant_mask)
        else:
            shoe_line=1451 if culture!='asante' else 1450
        if culture=='asante':
            necklace=source_accessory(image,(445,293,581,384),'gold',34)
            if necklace.sum()>200:
                extras.append(part(image,necklace,'neck-asante-gold','neck','阿散蒂 · 金项饰'))
                coat=select(coat,~necklace)
            base=np.array(Image.open(ROOT/'bodies/male.png').convert('RGBA'))
            # Sample the source's skin tone and apply it to the reusable base.
            face=skin_borders(base,region(415,102,615,329),2)
            skin_area=face|skin_borders(base,region(242,320,782,HEIGHT),2)
            br,bg,bb=rgb(base)
            base[skin_area,:3]=np.clip(np.stack([br*.55,bg*.49,bb*.48],axis=2)[skin_area],0,255).astype(np.uint8)
            if (SOURCES/'asante-base.png').exists():
                registered=load('asante-base')
                base[Y>=282]=registered[Y>=282]
            base=asante_head(base,image)
            Image.fromarray(base).save(ROOT/'bodies/asante.png')
            hair='coils'
        clean_path=SOURCES/(culture+'-clean.png')
        if culture=='norse':
            clean_path=SOURCES/'viking-clean.png'
        if clean_path.exists() and culture in ('pope','abbasid','norse'):
            under=load(clean_path.stem)
            coat=wear(under,1135 if culture=='norse' else 1453,
                      start=282)
        profile={}
        if culture=='asante':
            skin_tone=(r>g*1.21)&(g>b*1.16)&(r>62)&(r<206)&(r-g<67)
            cloth_mask=region(175,277,885,1416)&(image[:,:,3]>0)
            left_arm=polygon([(282,315),(568,277),(595,312),(466,411),(369,471),
                               (355,586),(350,744),(352,916),(280,934),(270,536)])
            right_arm=polygon([(684,469),(737,525),(736,740),(729,918),(639,933),
                                (640,732),(650,566)])
            exposed=(left_arm|right_arm)&skin_tone
            cloth_mask&=~grow(ndi.binary_fill_holes(components(exposed,95)),1)
            coat=select(image,components(cloth_mask,70))
            profile={'body_overlay':body_profile(image,'asante',neckline=282,feet=1400,dark=True)}
        if culture=='mongol':
            points=[(369,571),(648,568),(649,702),(665,1108),(535,1108),(532,706),(365,700)]
            warm=(r>g*1.14)&(g>b*1.14)&(r>72)&(g>45)
            sash,raw=belt(image,points,'belt-mongol-woven','蒙古 · 编织腰带',626,raw=grow(warm,2))
            extras.append(sash)
            coat=erase(coat,grow(raw[:,:,3]>0,2)&(coat[:,:,3]>0),allowed=(g>r*1.1)&(b>r*1.05))
            profile.update(belt_anchor_y=626,belt_span=277)
        if culture=='norse':
            points=[(383,611),(629,609),(634,670),(384,670)]
            leather=(r>g*1.10)&(g>b*1.03)&(r<175)&(b<100)
            sash,_=belt(image,points,'belt-norse-leather','维京 · 皮革带',642,raw=leather)
            extras.append(sash)
            profile.update(belt_anchor_y=642,belt_span=249)
        key='robe-'+culture+'-'+identifier+'-m'
        if culture in ('norse','mongol','abbasid'):
            profile.update(fabric(key,coat,round_robe_fabric(coat)))
        profile.setdefault('belt_anchor_y',650)
        profile.setdefault('belt_span',243)
        green_or_blue=save(key,coat,'robe',garment_title,**profile)
        footwear=shoe(image,shoe_line,'shoes-'+culture+'-pair','凉鞋' if culture=='asante' else '皮鞋',
                      sandals=(culture=='asante'))
        record=look(sid,body,title,hair,[footwear,green_or_blue]+extras)
        if body=='asante':
            record.update(eyes='asante',brows='asante',mouth='asante',iris_palette='brown')


def fabric(key, source, fabric_area):
    mask=Path('masks')/(key+'.png')
    Image.fromarray(select(gray(source),fabric_area&(source[:,:,3]>0))).save(ROOT/mask)
    return {'fabric_mask':mask.as_posix()}


def round_robe_fabric(source):
    """Use the sewn collar's outline, not a straight cutoff across shoulders."""
    r,g,b=rgb(source)
    collar=polygon([(460,274),(556,274),(567,313),(549,333),(475,334),(453,311)])
    ivory=(r>186)&(g>r*.85)&(b>r*.72)
    lining=grow(components(collar&ivory&(source[:,:,3]>0),20),1)
    exposed=skin(source)&(r>176)&(r-g>30)&((Y<306)|((Y>828)&(Y<948)))
    return ~lining & ~exposed


def civilian_layers(look, part, shoe, belt):
    dao=load('ming-dao')
    dao_hat=part(dao,region(375,0,653,168),'hat-ming-dongpo','hat','明 · 东坡帽',hair_mode='covered')
    dao_coat=wear(dao,1453)
    dao_key='robe-ming-daopao-m'
    dao_robe=save(dao_key,dao_coat,'robe','明 · 道袍',belt_anchor_y=635,belt_span=255,
                  **fabric(dao_key,dao_coat,round_robe_fabric(dao_coat)))
    dao_shoes=shoe(dao,1450,'shoes-ming-cloth','明 · 布鞋')
    look('ming-dao','male','明 · 东坡帽与道袍','tied',[dao_shoes,dao_robe,dao_hat])
    casual=load('ming-casual')
    hat_source=load('ming-pingding-v2')
    r,g,b=rgb(hat_source)
    cap=region(384,0,644,177)&(r<130)&(g<124)&(b<135)
    cap=components(cap&(hat_source[:,:,3]>0),250)
    rectangular=part(hat_source,cap,'hat-ming-pingding','hat','明 · 四方平定巾',hair_mode='covered')
    r,g,b=rgb(casual)
    sash_rect=[(386,628),(635,628),(637,679),(554,679),(564,913),(475,919),(464,692),(385,677)]
    sash,raw=belt(casual,sash_rect,'belt-ming-cloth','明 · 布带',652,raw=grow(b>r*1.1,2))
    cloth=wear(casual,1442)
    cloth=erase(cloth,grow(raw[:,:,3]>0,1)&(cloth[:,:,3]>0),allowed=(r>g*.99)&(g>b))
    casual_key='robe-ming-casual-m'
    robe=save(casual_key,cloth,'robe','明 · 圆领便袍',belt_anchor_y=652,belt_span=249,
              **fabric(casual_key,cloth,round_robe_fabric(cloth)))
    casual_shoes=shoe(casual,1437,'shoes-ming-gray-cloth','明 · 灰布鞋')
    look('ming-casual','male','明 · 四方平定巾与便服','short',[casual_shoes,robe,sash,rectangular])
    dachang=load('ming-dachang')
    tang_jin=part(dachang,region(405,0,620,161)|source_accessory(dachang,(408,201,610,259),'ink',24),
                  'hat-ming-tangjin','hat','明 · 唐巾',hair_mode='covered')
    r,g,b=rgb(dachang)
    garment=wear(dachang,1456)
    outside=(b>r*.98)&(r<123)&(garment[:,:,3]>0)
    outside=ndi.binary_fill_holes(components(outside,100))&~(skin(dachang)&(Y>805)&(Y<950))
    outer=select(garment,outside)
    key='outer-ming-dachang'
    outer_key=save(key,outer,'outer','明 · 大氅',**fabric(key,outer,round_robe_fabric(outer)))
    inner_source='ming-inner' if (SOURCES/'ming-inner.png').exists() else 'ming-dachang'
    inner=wear(load(inner_source),1454)
    if inner_source=='ming-dachang':
        inner=select(inner,~outside)
    else:
        red,green,blue=rgb(inner)
        ivory=(red>90)&(green>red*.73)&(green>blue*1.03)
        textile=grow(ndi.binary_fill_holes(components(ivory&(inner[:,:,3]>0),120)),1)
        inner=select(inner,textile)
    inner_key=save('robe-ming-inner-ivory-m',inner,'robe','明 · 素色交领衫',belt_anchor_y=634,belt_span=231)
    look('ming-dachang','male','明 · 唐巾与大氅','tied',[dao_shoes,inner_key,outer_key,tang_jin])


def new_uniforms():
    """Separate coats, inner tops, trousers, shoes and headwear at native scale."""
    specifications=[
        ('ming-army','明 · 布面甲','male','tied','明 · 布面甲衣','明 · 红色内袍',
         'style-ming-under',702,1103,1300,'明 · 尖顶盔'),
        ('modern-uniform','现代 · 礼服军装','male','short','现代 · 橄榄色礼服上衣','现代 · 军装衬衫',
         'style-uniform-under',802,851,1453,'现代 · 礼帽'),
        ('modern-suit','现代 · 男式西装','male','short','现代 · 男式西装外套','现代 · 白衬衫',
         'style-suit-under',776,833,1424,''),
        ('modern-casual','现代 · 夹克便装','male','short','现代 · 橄榄夹克','现代 · 素色 T 恤',
         'style-casual-under',780,832,1445,'现代 · 棒球帽'),
        ('modern-female','现代 · 女式西装','female','bun','现代 · 女式西装外套','现代 · 象牙色内搭',
         'style-female-under',629,779,1450,''),
    ]
    presets=[]
    for key,label,sex,hair,outer_name,top_name,under_id,waist,coat_end,shoe_y,hat_name in specifications:
        source=load('style-'+key)
        under=load(under_id)
        r,g,b=rgb(source)
        coat_area=region(228,276,796,coat_end)
        if key=='ming-army':
            color=(b>r*.98)&(b>g*1.02)&(r<133)
            waist=750
        elif key in ('modern-casual','modern-uniform'):
            color=(g>r*.82)&(g>b*1.08)
        else:
            color=(b>g*.95)&(r<144)&(g<140)
        coat_mask=components(coat_area&color&(source[:,:,3]>0),85)
        coat_mask=grow(ndi.binary_fill_holes(coat_mask),2)&coat_area&(source[:,:,3]>0)
        candidate=wear(source,coat_end,start=277)
        coat=select(candidate,coat_mask)
        outer_key='outer-'+key
        extra={}
        if key=='modern-casual':
            extra.update(fabric(outer_key,coat,round_robe_fabric(coat)))
        if key in ('modern-suit','modern-uniform'):
            extra['body_arms_clip']=[323,811,392,632]
        outer=save(outer_key,coat,'outer',outer_name,**extra)

        # The uncovered source supplies the torso through the actual waist seam.
        rr,gg,bb=rgb(under)
        first_y=waist
        if key=='ming-army':
            top_area=region(232,275,795,1030)&(rr>gg*1.23)&(rr>bb*1.08)
        else:
            # Light shirt cloth, its dark outline, and seam within the top.
            shirt_seed=region(238,278,787,900 if key!='modern-female' else 790)
            shirt_seed&=((rr>117)&(gg>rr*.70)&(bb>rr*.53))&(under[:,:,3]>0)
            shirt_seed&=~(skin(under)&((Y<333)|(X<376)|(X>648)))
            shirt_hint=grow(ndi.binary_fill_holes(components(shirt_seed,68)),2)
            top_area=shirt_hint&(Y<first_y+58)
            if key in ('modern-suit','modern-uniform'):
                tie=polygon([(493,325),(530,325),(529,358),(539,587),(513,622),(484,590),(495,363)])
                tie&= ((rr>gg*1.24)&(rr>bb*1.05)) if key=='modern-suit' else ((rr<126)&(gg<127)&(bb<108))
                tie=components(tie&(under[:,:,3]>0),38)
                top_area|=tie
        shirt=select(wear(under,min(1030,coat_end+38),start=277),top_area)
        shirt_details={'body_arms_clip':[329,810,389,635]} if key in ('modern-suit','modern-uniform') else {}
        robe=save('robe-'+key,shirt,'robe',top_name,belt_anchor_y=675,belt_span=247,**shirt_details)
        legs_area=region(340,first_y,687,shoe_y+3)
        if key=='ming-army':
            legs_area&=((bb>=rr*.78)&(rr<143)&(gg<140))
        else:
            legs_area&=(rr<152)&(gg<151)&(bb>=rr*.80)
        trousers=parts_trousers(under,legs_area)
        pants=save('legs-'+key,trousers,'legs','军裤' if key in ('ming-army','modern-uniform') else '长裤',
                   hide_legs_from=845,hide_legs_to=1422 if key=='modern-female' else shoe_y)
        shoe_pixels=shoe_pair(source,shoe_y)
        shoe_details={'hide_feet_y':shoe_y}
        if key=='modern-female':
            shoe_pixels=select(shoe_pixels,~skin_borders(source,region(340,1450,689,1495),1))
            shoe_details={}
        shoes=save('shoes-'+key,shoe_pixels,'shoes','靴' if key=='ming-army' else '鞋',**shoe_details)
        items=[pants,shoes,robe,outer]
        if hat_name:
            frame=region(360,0,664,167)&(source[:,:,3]>0)
            cap=select(source,frame)
            hat=save('hat-'+key,cap,'hat',hat_name,hair_mode='covered')
            items.append(hat)
        if key=='ming-army':
            back=region(402,215,620,293)&(b>r*.98)&(r<95)&(source[:,:,3]>0)
            items.insert(0,save('back-ming-army-guard',select(source,back),'back','明 · 盔护颈',requires_hat='hat-ming-army'))
        presets.append({
            'id':key,'name':label,'body':sex,'hair':hair,'face_preset':'gentle' if sex=='female' else 'clear',
            'iris_palette':'blue','hair_palette':'ink','items':items,
        })
    return presets


def apply_hair_policies(options, outfits):
    palettes=[p for p in options['hair_palettes'] if p['id'] not in ('blond','copper')]
    palettes.extend([
        {'id':'blond','name':'金发','ramp':['#393148','#857048','#d5ac61','#f8e5b2']},
        {'id':'copper','name':'铜红','ramp':['#372539','#783f37','#b86643','#eca670']},
    ])
    options['hair_palettes']=palettes
    options['hair_rules']=RULES
    for look in outfits:
        name=look['id']
        look['era']='modern' if name.startswith('modern-') else 'historical'
        prefix=name.split('-')[0]
        culture={'ming':'huaxia','tang':'huaxia','qing':'manzhou','rome':'western',
                 'viking':'western','pope':'western','mongol':'mongol',
                 'abbasid':'arabic','asante':'asante'}.get(prefix,'generic')
        look['culture']=culture
        look['hair_palette']=natural_hair(culture,name)


def parts_trousers(source,mask):
    return select(source,grow(components(mask&(source[:,:,3]>0),140),1)&(source[:,:,3]>0))


def modern_dresses():
    looks=[]

    def outfit(id,name,hair,items):
        looks.append(dict(id=id,name=name,body='female',hair=hair,
                          face_preset='gentle',iris_palette='blue',items=items))

    def pumps(source,key,title,start,condition):
        mask=condition&region(347,start,673,HEIGHT)&(source[:,:,3]>0)
        shape=grow(components(mask,50),1)&(source[:,:,3]>0)
        return save('shoes-'+key,select(source,shape),'shoes',title)

    floral=load('style-modern-floral')
    core=load('style-floral-under')
    r,g,b=rgb(floral)
    ivory=(r>96)&(g>r*.75)&(b>r*.62)&(g>b*1.02)
    cardigan_shape=polygon([(282,322),(440,311),(438,594),(461,653),(410,731),
                            (362,829),(245,829)])|polygon([(584,311),(744,324),(774,830),
                            (665,830),(606,720),(563,638),(588,594)])
    cardigan=grow(ndi.binary_fill_holes(components(ivory&cardigan_shape&(floral[:,:,3]>0),48)),2)
    wrist_skin=(r-g>29)&(g-b>13)&(r>168)&(Y>=790)
    cardigan &= ~grow(components(wrist_skin,30),1)
    cardigan_source=wear(floral,814,start=304)
    cardigan=select(cardigan_source,components(cardigan&(cardigan_source[:,:,3]>0),2500))
    cardigan_id=save('outer-modern-cardigan',cardigan,'outer','奶油色开衫',
                     covers_attachments=['robe-modern-evening-sleeves'])
    rr,gg,bb=rgb(core)
    cloth=(bb>rr*1.12)&(gg>rr*1.04)&(core[:,:,3]>0)&region(238,320,787,1264)
    dress=select(core,grow(ndi.binary_fill_holes(components(cloth,66)),3)&(core[:,:,3]>0)&region(238,321,787,1264))
    dress_id=save('robe-modern-floral-f',dress,'robe','深蓝碎花连衣裙',
                  body_overlay=body_profile(core,'modern-floral',neckline=285,feet=1400),
                  belt_anchor_y=574,belt_span=198)
    shoes=pumps(floral,'modern-floral','蓝灰低跟鞋',1455,(b>=r*.86)&(r<149)&(g<159))
    outfit('modern-floral','现代 · 碎花裙与开衫','long',[shoes,dress_id,cardigan_id])

    pleated=load('style-modern-pleated')
    r,g,b=rgb(pleated)
    skirt_hint=region(278,566,747,1284)&(b>r*1.08)&(b>g*1.025)&(pleated[:,:,3]>0)
    skirt=select(pleated,grow(ndi.binary_fill_holes(components(skirt_hint,120)),1)&(pleated[:,:,3]>0))
    skirt_id=save('legs-modern-pleated-f',skirt,'legs','雾蓝百褶裙',over_shoes=True,waist_y=566,waist_span=163)
    blouse_shape=region(294,283,735,814)&~grow(skirt[:,:,3]>0,1)
    blouse=select(wear(pleated,813,start=282),blouse_shape)
    blouse_id=save('robe-modern-bow-blouse-f',blouse,'robe','蝴蝶结衬衣',
                  belt_anchor_y=570,belt_span=164,tuck_under_skirt=True)
    shoes=pumps(pleated,'modern-maryjane','雾蓝玛丽珍鞋',1431,(b>=r*.86)&(g<155)&(r<152))
    outfit('modern-pleated','现代 · 衬衣与百褶裙','bun',[shoes,skirt_id,blouse_id])

    evening=load('style-modern-evening')
    r,g,b=rgb(evening)
    wine=(r>g*1.43)&(b>g*.96)&(r>30)
    gown=grow(ndi.binary_fill_holes(components(wine&region(250,309,791,1453)&(evening[:,:,3]>0),100)),2)
    pendant=source_accessory(evening,(484,365,542,470),'gold',12)
    robe=select(evening,gown&(evening[:,:,3]>0))
    robe=erase(robe,pendant&(robe[:,:,3]>0),allowed=wine)
    sleeve_shape=polygon([(320,320),(415,320),(415,401),(412,427),(400,441),(320,441)])
    sleeve_shape|=polygon([(610,320),(704,320),(704,441),(625,441),(613,427),(610,401)])
    skin_edge=(r-g>23)&(g-b>13)&(r>145)
    sleeves=save('robe-modern-evening-sleeves',select(robe,sleeve_shape&~skin_edge),'robe','晚礼裙短袖',internal=True)
    robe_id=save('robe-modern-evening-f',select(robe,~sleeve_shape),'robe','酒红缎面礼裙',
                 body_overlay=body_profile(evening,'modern-evening',neckline=287,feet=1415),
                 belt_anchor_y=583,belt_span=187,attached_layer=sleeves)
    necklace=save('neck-modern-pendant',select(evening,pendant),'neck','小金吊坠')
    shoes=pumps(evening,'modern-evening','酒红低跟鞋',1468,wine)
    outfit('modern-evening','现代 · 酒红缎面晚礼裙','bun',[shoes,robe_id,necklace])
    return looks


def clothing_mixes(outfits):
    by_id={look['id']:look for look in outfits}
    blouse=by_id['modern-pleated']
    evening=by_id['modern-evening']
    return [
        dict(blouse,id='mix-mamian-blouse',name='衬衣配马面裙',items=[
            'legs-ming-mamian-f' if key=='legs-modern-pleated-f' else key for key in blouse['items']]),
        dict(evening,id='mix-evening-cardigan',name='晚礼裙配开衫',items=evening['items']+['outer-modern-cardigan']),
    ]


def assemble():
    master=load('ming-m')
    bodies,features=make_bases(master)
    face_layers(features)
    hair_layers()
    if (SOURCES/'mongol-hair.png').exists():
        source=load('mongol-hair')
        r,g,b=rgb(source)
        scalp=region(391,0,633,291)&~region(457,174,568,271)
        mask=components(scalp&(r<97)&(g<90)&(b>=r*.86)&(source[:,:,3]>0),28)
        save('hair-common-braid',gray(select(source,mask)),'hair','游牧环辫',palette_role='hair')
    else:
        ASSETS['hair-common-braid']={**ASSETS['hair-common-tied'],'name':'束发'}
    outfits=historical_layers()
    if (ROOT/'bodies/asante.png').exists():
        bodies['asante']='bodies/asante.png'
    accessories()
    options=json.loads((ROOT.parent/'appearance_presets.json').read_text(encoding='utf-8'))
    for key in ['art_status','replacement_master']:
        options.pop(key,None)
    options['status']='adult_layers'
    add_face_options(options)
    options['eyebrows'].append({'id':'asante','name':'自然眉'})
    options['fabric_palettes']=[
        {'id':'original','name':'本色','factor':[1,1,1]},
        {'id':'indigo','name':'靛蓝','factor':[.68,.88,1.22]},
        {'id':'pine','name':'松绿','factor':[.68,1.03,.87]},
        {'id':'chestnut','name':'栗红','factor':[1.22,.74,.75]},
        {'id':'smoke','name':'烟灰','factor':[.94,.96,1.03]},
    ]
    outfits.extend(new_uniforms()+modern_dresses())
    apply_hair_policies(options,outfits)
    correct_collars()
    fit_female_items(outfits)
    options.pop('anime_hairstyles',None)
    write_json('appearance_presets.json',options)
    write_json('outfits.json',outfits)
    write_json('catalog.json',{
        'version':3,'canvas':list(SIZE),'order':ORDER+['charm','brooch','pin'],
        'assets':ASSETS,'bodies':bodies,'anchors':{
            'axis_x':512,'belt_y':651,'foot_bounds':[338,684],'hair_bottom':282,'liangbatou_start':93},
        'face_preview_crop':[335,0,692,339],'full_preview_crop':[103,0,925,1536],
        'avatar_crop':AVATAR_CROP,
    })
    sample=outfits[0]
    casual=next(look for look in outfits if look['id']=='ming-casual')
    mixes=[
        {**sample,'id':'mix-jade','name':'明补服 · 月桂冠与小饰品','hair':'tied',
         'items':[item for item in sample['items'] if not item.startswith('hat-')]+
                 ['hat-rome-laurel','charm-ming-yapai','brooch-rome-fibula']},
        {**casual,'id':'mix-indigo','name':'靛蓝便袍 · 玉带香囊与发簪','hair':'tied','fabric_palette':'indigo',
         'items':['robe-ming-casual-m','belt-ming-jade','shoes-ming-gray-cloth','charm-common-sachet',
                  'pin-common-jade']},
    ]
    for sid,title,palette,remove,hair in [
        ('mongol-m','蒙古 · 松绿袍与环辫','pine',['hat'],'braid'),
        ('abbasid-m','阿拔斯 · 栗色长衣与缠头','chestnut',['outer'],'short'),
        ('viking-m','维京 · 靛蓝短袍与腿部裹布','indigo',['outer'],'tied'),
        ('pope-m','西方 · 白色礼衣与铜扣','original',['hat','outer'],'short'),
    ]:
        preset=next(o for o in outfits if o['id']==sid)
        items=[item for item in preset['items'] if ASSETS[item]['slot'] not in remove]
        if sid=='pope-m':
            items.append('brooch-rome-fibula')
        mixes.append(dict(preset,id='mix-'+sid,name=title,fabric_palette=palette,hair=hair,items=items))
    write_json('mixes.json',mixes)
    return outfits


def extend_wardrobe(template):
    extra_fields=[
        ('age','年龄外观'),('beard','胡须'),('beardColor','胡须颜色'),('faceMark','面部细节'),('makeup','妆容'),
    ]
    fields=''.join(f'<div class="field"><label for="{key}">{label}</label><select id="{key}"></select></div>' for key,label in extra_fields)
    return (template
        .replace('<select id="browColor"></select></div>', '<select id="browColor"></select></div>'+fields)
        .replace('const color=rec.palette_role', "const color=rec.palette_role==='beard'&&state.beard_palette!=='follow_hair'?state.beard_palette:rec.palette_role")
        .replace("state.body=o.body;state.hair", "state.body=o.body;state.age=o.age||state.age||'adult';state.beard=o.beard||state.beard||'none';state.mark=o.mark||state.mark||'none';state.makeup=o.makeup||state.makeup||'none';state.beard_palette=o.beard_palette||state.beard_palette||'follow_hair';state.hair")
        .replace('return keys.filter(k=>!DATA.assets[k].requires_hat',
                 "if(state.age&&state.age!=='adult')keys.push('age-'+(state.body==='female'?'female':'male')+'-'+state.age);if(state.beard&&state.beard!=='none')keys.push('beard-common-'+state.beard);if(state.mark&&state.mark!=='none')keys.push('mark-common-'+state.mark);if(state.makeup&&state.makeup!=='none')keys.push('makeup-common-'+state.makeup);return keys.filter(k=>!DATA.assets[k].requires_hat")
        .replace("['browColor','brow_palette']]", "['browColor','brow_palette'],['age','age'],['beard','beard'],['beardColor','beard_palette'],['faceMark','mark'],['makeup','makeup']]")
        .replace("setupSlots();addOptions($('fabricColor')",
                 "setupSlots();addOptions($('age'),DATA.options.ages);addOptions($('beard'),DATA.options.beards);addOptions($('faceMark'),DATA.options.marks);addOptions($('makeup'),DATA.options.makeup);addOptions($('beardColor'),[{id:'follow_hair',name:'跟随发色'},...DATA.options.hair_palettes]);addOptions($('fabricColor')")
        .replace("sex=state.body,robes=", "sex=state.body==='female'&&state.face_preset==='cute'?'female_cute':state.body,robes=")
        .replace("{id:'asante',name:'柔和深棕眼'}","{id:'asante',name:'柔和深棕眼'},{id:'cute',name:'圆杏眼'}")
        .replace("{id:'asante',name:'平静唇形'}","{id:'asante',name:'平静唇形'},{id:'cute',name:'甜笑'}")
        .replace("state.body==='asante'?[]:['nose-common-small']","state.body==='male'?['nose-common-small']:[]")
        .replace("state.slots.charm='charm-ming-yapai'",
                 "for(let age of DATA.options.ages){state.age=age.id;await render();variants++}for(let beard of DATA.options.beards){state.beard=beard.id;await render();variants++}state.beard_palette='silver';state.mark='mole';await render();variants++;applyOutfit('modern-floral',true);const cute=DATA.options.face_presets.find(p=>p.id==='cute');Object.assign(state,{face_preset:cute.id,eyes:cute.eyes,brows:cute.brows,mouth:cute.mouth});for(let makeup of DATA.options.makeup){state.makeup=makeup.id;await render();variants++}state.slots.charm='charm-ming-yapai'"))


def add_hair_policy_controls(template):
    script = """
const hairRules = DATA.options.hair_rules;
const dyeRules = hairRules.dye;
let demoPurse = dyeRules.demo_balance;

function naturalChoices() {
    const set = hairRules.natural[state.culture] || hairRules.natural.generic;
    const ageColor = hairRules.age_colors[state.age];
    return ageColor ? [...new Set([...set, ageColor])] : set;
}

function refreshNaturalHair() {
    const allowed = naturalChoices();
    if (!allowed.includes(state.natural_hair)) state.natural_hair = allowed[0];
    if (state.era !== dyeRules.era) state.hair_dye = '';
    state.hair_palette = state.hair_dye || state.natural_hair;
    const colors = $('hairColors');
    colors.replaceChildren();
    for (const id of allowed) {
        const palette = DATA.options.hair_palettes.find(p => p.id === id);
        const button = document.createElement('button');
        button.className = 'swatch';
        button.dataset.color = id;
        button.style.background = palette.ramp[1];
        button.setAttribute('aria-pressed', state.hair_palette === id);
        const name = document.createElement('span');
        name.textContent = palette.name;
        button.append(name);
        button.onclick = () => {
            state.natural_hair = id;
            state.hair_dye = '';
            refreshNaturalHair();
            render();
        };
        colors.append(button);
    }
    $('dyePanel').hidden = state.era !== dyeRules.era;
    updateDyeQuote();
}

function applyCulturalHair(outfit) {
    const previousCulture = state.culture;
    state.culture = outfit.culture || 'generic';
    state.era = outfit.era || 'historical';
    if (previousCulture !== state.culture || !state.natural_hair) {
        state.natural_hair = outfit.hair_palette || naturalChoices()[0];
    }
    refreshNaturalHair();
}

function dyePrice() {
    return $('dyeColor').value === 'custom' ? dyeRules.custom_price : dyeRules.price;
}

function updateDyeQuote() {
    const price = dyePrice();
    $('dyeCustom').hidden = $('dyeColor').value !== 'custom';
    $('dyeSpend').textContent = '染发 · ' + price + ' 金';
    $('dyeSpend').disabled = demoPurse < price;
    $('dyeBalance').textContent = '试用余额 ' + demoPurse + ' 金';
}

function buyDye() {
    const id = $('dyeColor').value;
    const color = id === 'custom' ? $('dyeCustom').value : id;
    if (state.era !== dyeRules.era || demoPurse < dyePrice()) return false;
    if (!dyeRules.palettes.includes(color) && !/^#[0-9a-f]{6}$/i.test(color)) return false;
    if (state.hair_dye === color) return false;
    demoPurse -= dyePrice();
    state.hair_dye = color;
    refreshNaturalHair();
    render();
    return true;
}

function setupDye() {
    const swatches = DATA.options.hair_palettes.filter(p => dyeRules.palettes.includes(p.id));
    addOptions($('dyeColor'),[...swatches,{id:'custom',name:'自选色'}]);
    $('dyeColor').onchange = updateDyeQuote;
    $('dyeSpend').onclick = buyDye;
}
"""
    panel = """
<div class="field wide" id="dyePanel" hidden>
  <label for="dyeColor">现代染发</label>
  <div class="outfit-row">
    <select id="dyeColor"></select>
    <input id="dyeCustom" type="color" value="#7551a8" aria-label="自选染发颜色" hidden>
    <button id="dyeSpend" type="button">染发</button>
  </div>
  <p id="dyeBalance" class="subtle" aria-live="polite"></p>
</div>
"""
    return (template
        .replace('<div id="hairColors" class="swatches"></div></div>',
                 '<div id="hairColors" class="swatches"></div></div>'+panel)
        .replace('function currentItems(){',script+'\nfunction currentItems(){')
        .replace("setupPalette('hair',$('hairColors'));","setupDye();")
        .replace('state.slots[slot]=k}sync();render()}',
                 'state.slots[slot]=k}applyCulturalHair(o);sync();render()}')
        .replace("state[key]=$(id).value;render()", """state[key]=$(id).value;if(key==='age'){const aged=hairRules.age_colors[state.age];if(aged&&!state.hair_dye)state.natural_hair=aged;refreshNaturalHair()}render()""")
        .replace("state.slots.charm='charm-ming-yapai'",
                 """applyOutfit('modern-casual');$('dyeColor').value='violet';const balanceBefore=demoPurse;if(!buyDye()||demoPurse!==balanceBefore-dyeRules.price||state.hair_palette!=='violet')throw Error('Modern dye payment failed');await render();variants++;applyOutfit('ming-m');if(state.hair_palette!=='ink'||!$('dyePanel').hidden||buyDye())throw Error('Historical natural color failed');await render();variants++;state.slots.charm='charm-ming-yapai'""")
        .replace('state=first;sync();await render();if(native.toDataURL()',
                 'state=first;refreshNaturalHair();sync();await render();if(native.toDataURL()'))


def wardrobe():
    """Use the established wardrobe with adult canvas and added equipment slots."""
    template=(ROOT.parent/'editor_template.html').read_text(encoding='utf-8')
    edits=[
        ('PixelFolk · 角色衣橱（旧版素材）','PixelFolk · 角色衣橱'),
        ('旧比例素材待替换；<a href="normal/preview_ming-master.png" style="color:#d3bafa">查看正常比例立绘母版</a>',
         '成年立绘 · 服饰、发型和饰品可分别更换'),
        ("y<=277&&fit[i+3]>0","y<=(DATA.anchors.hair_bottom||277)&&fit[i+3]>0"),
        ("hatmode==='liangbatou'&&y<88","hatmode==='liangbatou'&&y<(DATA.anchors.liangbatou_start||88)"),
        ("waist=robe?.belt_anchor_y||550","waist=robe?.belt_anchor_y||DATA.anchors.belt_y"),
        ("clearRect(500-b.offset[0],feetcut-b.offset[1],260,bc.height)",
         "clearRect(DATA.anchors.foot_bounds[0]-b.offset[0],feetcut-b.offset[1],DATA.anchors.foot_bounds[1]-DATA.anchors.foot_bounds[0]+1,bc.height)"),
        ("if(feetcut){let bk=sex+'|'+feetcut;",
         "const metadata=keys.map(k=>DATA.assets[k]),lc=metadata.find(r=>r.hide_legs_from),ac=metadata.map(r=>r.body_arms_clip).filter(Boolean).sort((a,b)=>b[1]-a[1])[0];if(feetcut||lc||ac){let bk=[sex,feetcut,lc?.hide_legs_from,lc?.hide_legs_to,ac].join('|');"),
        ("bg.drawImage(bi,0,0);bg.clearRect(",
         "bg.drawImage(bi,0,0);if(ac){let [top,bottom,left,right]=ac;bg.clearRect(-b.offset[0],top-b.offset[1],left+1,bottom-top+1);bg.clearRect(right-b.offset[0],top-b.offset[1],bc.width,bottom-top+1)}if(lc)bg.clearRect(DATA.anchors.foot_bounds[0]-b.offset[0],lc.hide_legs_from-b.offset[1],DATA.anchors.foot_bounds[1]-DATA.anchors.foot_bounds[0]+1,lc.hide_legs_to-lc.hide_legs_from);if(feetcut)bg.clearRect("),
        ('Math.round(627+(r.offset[0]-627)*scale)','Math.round(DATA.anchors.axis_x+(r.offset[0]-DATA.anchors.axis_x)*scale)'),
        ("waist-550","waist-DATA.anchors.belt_y"),
        ("if(hatmode==='covered')keys=", "if(hatmode&&hatmode!=='crown')keys=keys.filter(k=>!DATA.assets[k].hat_incompatible);if(hatmode==='covered')keys="),
        ("if(mode==='head')vctx.drawImage(native,465,0,330,330,0,70,625,625);else vctx.drawImage(native,300,0,655,1254,77,0,470,900)",
         "let [x,y,x1,y1]=mode==='head'?DATA.face_crop:DATA.full_crop,sw=x1-x,sh=y1-y,z=Math.min(view.width/sw,view.height/sh);vctx.drawImage(native,x,y,sw,sh,(view.width-sw*z)/2,(view.height-sh*z)/2,sw*z,sh*z)"),
        ("hand:'手持物'","hand:'手持物',charm:'腰间小饰品',brooch:'胸针',pin:'发簪'"),
        ("<div class=\"grid\" id=\"slots\"></div>","<div class=\"grid\" id=\"slots\"></div><p id=\"stats\" class=\"subtle\" aria-live=\"polite\"></p>"),
        ("window.currentLook=()=>", 
         """const totals={};for(let k of keys)for(let [stat,value] of Object.entries(DATA.assets[k].bonuses||{}))totals[stat]=(totals[stat]||0)+value;let labels={authority:'威望',charm:'魅力',composure:'沉着',prestige:'仪表'};$('stats').textContent=Object.keys(totals).length?'饰品加成　'+Object.entries(totals).map(([k,v])=>labels[k]+' +'+v).join('　'):'饰品加成　无';window.currentLook=()=>"""),
        ("state.slots={};for(let k of o.items)","state.hair=o.hair||'short';state.fabric_palette=o.fabric_palette||'original';if(o.eyes)state.eyes=o.eyes;if(o.brows)state.brows=o.brows;if(o.mouth)state.mouth=o.mouth;if(o.iris_palette)state.iris_palette=o.iris_palette;state.slots={};for(let k of o.items)"),
        ("if(reset||!state.body)","if(reset||!state.body||o.body!==state.body)"),
        ("const color=rec.palette_role", "const fabricColor=state.fabric_palette||'original';const color=rec.palette_role"),
        ("!rec.palette_role&&!rec.mask&&!tuck","!rec.palette_role&&!rec.mask&&!tuck&&(!rec.fabric||fabricColor==='original')"),
        ("hatmode||''):'',tuck].join('|')","hatmode||''):'',tuck,rec.fabric?fabricColor:''].join('|')"),
        ("let fit=null;if(rec.palette_role",
         """if(rec.fabric&&fabricColor!=='original'){let fm=await image(rec.fabric),fc=document.createElement('canvas');fc.width=c.width;fc.height=c.height;let fg=fc.getContext('2d');fg.drawImage(fm,0,0);let fmdata=fg.getImageData(0,0,c.width,c.height).data,factors=DATA.options.fabric_palettes.find(o=>o.id===fabricColor).factor;for(let i=0;i<p.length;i+=4)if(fmdata[i+3]){let v=Math.round(p[i]*.24+p[i+1]*.52+p[i+2]*.24);for(let k=0;k<3;k++)p[i+k]=Math.min(255,Math.floor(v*factors[k]));}}
let fit=null;if(rec.palette_role"""),
        ("<p id=\"stats\" class=\"subtle\" aria-live=\"polite\"></p>",
         "<div class=\"field spacer\" id=\"fabricField\"><label for=\"fabricColor\">便服配色</label><select id=\"fabricColor\"></select></div><p id=\"stats\" class=\"subtle\" aria-live=\"polite\"></p>"),
        ("const totals={};", "$('fabricField').hidden=!keys.some(k=>DATA.assets[k].fabric);$('fabricColor').value=state.fabric_palette||'original';const totals={};"),
        ("setupSlots();setupPalette('iris'","setupSlots();addOptions($('fabricColor'),DATA.options.fabric_palettes);$('fabricColor').onchange=()=>{state.fabric_palette=$('fabricColor').value;render()};setupPalette('iris'"),
        ("{id:'long',name:'女长发'},{id:'',name:'无发型'}",
         "{id:'long',name:'长发'},{id:'braid',name:'游牧环辫'},...(DATA.assets['hair-common-coils']?[{id:'coils',name:'短卷发'}]:[]),{id:'',name:'无发型'}"),
        ("{id:'relaxed_narrow',name:'冷淡半垂眼'}","{id:'relaxed_narrow',name:'冷淡半垂眼'},{id:'asante',name:'柔和深棕眼'}"),
        ("{id:'reserved',name:'淡然'}","{id:'reserved',name:'淡然'},{id:'asante',name:'平静唇形'}"),
        ("'nose-common-small','mouth-common-'","...(state.body==='asante'?[]:['nose-common-small']),'mouth-common-'"),
        ("function init(){addOptions($('outfit')",
         "function init(){if(DATA.bodies.asante)$('body').add(new Option('男 · 深肤色','asante'));addOptions($('outfit')"),
        ("for(let h of ['short','tied','bun','long'])","for(let h of ['short','tied','bun','long','braid'])"),
        ("state=first;sync();await render();if(native.toDataURL()",
         "state.slots.charm='charm-ming-yapai';state.slots.brooch='brooch-rome-fibula';await render();if(!$('stats').textContent.includes('威望 +2')||!$('stats').textContent.includes('仪表 +1'))throw Error('Equipment stats not applied');variants++;state=first;sync();await render();if(native.toDataURL()"),
    ]
    for old,new in edits:
        if old not in template:
            raise RuntimeError('Wardrobe template has changed: '+old[:52])
        template=template.replace(old,new)
    template=add_hair_policy_controls(extend_wardrobe(template))
    skirt_test="""async function testClothingMixes(){
    applyOutfit('modern-pleated');
    state.slots.legs='legs-ming-xunshang-m';
    state.slots.belt='belt-rome-gold';
    await render();
    const withBelt=ctx.getImageData(410,550,204,65).data;
    state.slots.belt='';
    await render();
    const withoutBelt=ctx.getImageData(410,550,204,65).data;
    if(!withBelt.some((channel,i)=>channel!==withoutBelt[i]))throw Error('Belt lost its robe anchor with an unanchored skirt');
    applyOutfit('mix-mamian-blouse',true);
    await render();
    for(const y of [577,599,650,695,758]){
        const [r,g,b,a]=ctx.getImageData(512,y,1,1).data;
        if(a!==255||r<=g*1.38||r<=b*1.12)throw Error('Mamian skirt leaves the underlayer exposed');
    }
    applyOutfit('modern-evening',true);
    await render();
    if(!currentItems().includes('robe-modern-evening-sleeves'))throw Error('Evening gown is missing its sleeves');
    applyOutfit('mix-evening-cardigan',true);
    await render();
    if(currentItems().includes('robe-modern-evening-sleeves'))throw Error('Evening sleeves show under the cardigan');
    if(DATA.face_crop[3]>430)throw Error('Avatar crop extends below the shoulders');
    applyOutfit('ming-m');
}
"""
    template=template.replace('async function selftest(){',skirt_test+'async function selftest(){')
    template=template.replace("state.slots.charm='charm-ming-yapai';state.slots.brooch",
                              "await testClothingMixes();variants+=3;state.slots.charm='charm-ming-yapai';state.slots.brooch")
    (ROOT/'editor_template.html').write_text(template,encoding='utf-8')
    render.editor()


def finish(outfits):
    render.previews()
    render.pack()
    wardrobe()
    engine=render.PaperDoll()
    bodies=[dict(id='body-m',name='成年男底身',body='male',hair='short',iris_palette='blue'),
            dict(id='body-f',name='成年女底身',body='female',face_preset='gentle',hair='bun',iris_palette='blue')]
    render.make_preview(engine,bodies,ROOT/'preview_bodies.png',cols=2)
    casual=next(look for look in outfits if look['id']=='ming-casual')
    colors=[dict(casual,name=p['name'],fabric_palette=p['id']) for p in engine.options['fabric_palettes']]
    render.make_preview(engine,colors,ROOT/'preview_casual_colors.png',cols=5)
    engine.catalog['face_preview_crop']=[355,0,669,416]
    render.make_preview(engine,colors[:3],ROOT/'preview_collar_detail.png',cols=3,face=True)
    if engine.options.get('ages'):
        face_examples=[]
        for sex,gender in [('male','男'),('female','女')]:
            for age in engine.options['ages']:
                face_examples.append(dict(name=gender+' · '+age['name'],body=sex,age=age['id'],
                    hair='tied' if sex=='male' else 'bun',face_preset='gentle' if sex=='female' else 'clear',
                    hair_palette='silver' if age['id']=='elder' else 'ink',iris_palette='blue'))
        for beard in engine.options['beards'][1:]:
            face_examples.append(dict(name=beard['name'],body='male',beard=beard['id'],hair='short',
                                      age='middle',iris_palette='blue'))
        face_examples.append(dict(name='小痣 · 银色短络腮胡',body='male',age='elder',beard='full',
                                  beard_palette='silver',hair='tied',hair_palette='silver',mark='mole'))
        face_examples.append(dict(name='雀斑',body='female',hair='long',mark='freckles',face_preset='gentle'))
        engine.catalog['face_preview_crop']=[388,20,631,342]
        render.make_preview(engine,face_examples,ROOT/'preview_face_details.png',cols=3,face=True)
    dress_ids={'modern-floral','modern-pleated','modern-evening'}
    newer=[look for look in outfits if look['id'] not in dress_ids and
           (look['id']=='ming-army' or look['id'].startswith('modern-'))]
    if newer:
        render.make_preview(engine,newer,ROOT/'preview_uniforms.png',cols=len(newer))
    dresses=[look for look in outfits if look['id'] in dress_ids]
    if dresses:
        render.make_preview(engine,dresses,ROOT/'preview_modern_dresses.png',cols=3)
    engine.catalog['face_preview_crop']=[405,28,618,319]
    portraits=[dict(name=label+' · '+entry['name'],body='female',face_preset=preset,makeup=entry['id'],
                    hair='long' if preset=='cute' else 'bun',iris_palette='blue')
               for preset,label in [('gentle','端雅'),('cute','甜美')] for entry in engine.options['makeup']]
    render.make_preview(engine,portraits,ROOT/'preview_makeup.png',cols=4,face=True)
    engine.catalog['face_preview_crop']=[310,218,714,690]
    collars=[look for look in outfits if look['id'] in ('ming-emperor','ming-f')]
    render.make_preview(engine,collars,ROOT/'preview_ming_collars.png',cols=2,face=True)
    by_id={look['id']:look for look in outfits}
    blouse,evening=clothing_mixes(outfits)
    render.make_preview(engine,[by_id['modern-pleated'],blouse,by_id['modern-evening'],evening],
                        ROOT/'preview_mixed_clothing.png',cols=4)
    ming=by_id['ming-f']
    tang=by_id['tang-f']
    mixed=[evening,blouse,
           dict(ming,name='明袄配百褶裙',items=[
               'legs-modern-pleated-f' if key=='legs-ming-mamian-f' else key for key in ming['items']]),
           dict(tang,name='唐襦裙配玛丽珍鞋',items=[
               'shoes-modern-maryjane' if key=='shoes-tang-embroidered' else key for key in tang['items']])]
    render.make_preview(engine,[look for look in outfits if look['body']=='female']+mixed,
                        ROOT/'preview_female_fit_check.png',cols=4)


def main():
    global ASSETS
    parser=argparse.ArgumentParser()
    parser.add_argument('--assets-only',action='store_true')
    parser.add_argument('--refresh-fabric',action='store_true',help='Regenerate fabric masks and previews from the assembled assets')
    parser.add_argument('--refresh-extensions',action='store_true',help='Rebuild face details and army/modern assets over the assembled catalog')
    args=parser.parse_args()
    render.ROOT=ROOT
    if args.refresh_extensions:
        catalog=render.read('catalog.json')
        ASSETS=catalog['assets']
        catalog['order']=ORDER+['charm','brooch','pin']
        catalog['avatar_crop']=AVATAR_CROP
        options=render.read('appearance_presets.json')
        bodies,features=make_bases(load('ming-m'))
        catalog['bodies'].update(bodies)
        body_profile(load('rome-f-clean'),'rome-f',neckline=304)
        face_layers(features)
        add_face_options(options)
        ming_mamian_skirt(wear(load('ming-f'),1452,start=279))
        correct_collars()
        new_presets=new_uniforms()+modern_dresses()
        ids={look['id'] for look in new_presets}
        outfits=[look for look in render.read('outfits.json') if look['id'] not in ids]+new_presets
        apply_hair_policies(options,outfits)
        fit_female_items(outfits)
        options.pop('anime_hairstyles',None)
        write_json('appearance_presets.json',options)
        write_json('outfits.json',outfits)
        write_json('catalog.json',catalog)
    elif args.refresh_fabric:
        catalog=render.read('catalog.json')
        for key,rec in catalog['assets'].items():
            if rec.get('fabric_mask') and key!='robe-tang-yuanling-purple-m':
                source=np.array(Image.open(ROOT/rec['path']).convert('RGBA'))
                fabric(key,source,round_robe_fabric(source))
        outfits=render.read('outfits.json')
    else:
        outfits=assemble()
    new_mixes=clothing_mixes(outfits)
    mix_ids={look['id'] for look in new_mixes}
    old_mixes=[look for look in render.read('mixes.json') if look['id'] not in mix_ids]
    write_json('mixes.json',old_mixes+new_mixes)
    if args.assets_only:
        return
    finish(outfits)
    print(f"Built {len(outfits)} outfits and {len(render.read('catalog.json')['assets'])} separately addressable layers.")


if __name__=='__main__':
    main()
