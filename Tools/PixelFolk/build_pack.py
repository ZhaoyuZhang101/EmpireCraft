"""Reproducible, anchor-locked cleanup of the generated PixelFolk sources.

No model/API dependency: source PNGs and masks are kept alongside this script.
"""
from pathlib import Path
import json
import math
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
SOURCES = HERE / 'sources'
SIZE = 64
INK = '#241e30'
PALETTES = {
    'skin': ['#9a5b55', '#cb8b70', '#edb38b', '#ffdbaf'],
    'slate': ['#363747', '#515365', '#73778a', '#969bac'],
    'black': ['#241e30', '#363242', '#504756', '#706475'],
    'purple': ['#422e60', '#674180', '#9160a9', '#bb8acb'],
    'red': ['#652c46', '#9c3d51', '#d55960', '#f18a7c'],
    'blue': ['#27344f', '#38577c', '#527da2', '#80acc2'],
    'navy': ['#242d43', '#34425a', '#4b6079', '#718ba2'],
    'ivory': ['#827688', '#b6aab0', '#ded5cd', '#fff0d8'],
    'gold': ['#76523e', '#a17b44', '#d4ac62', '#f4d993'],
    'green': ['#344943', '#4e7153', '#7f9d64', '#bdd08a'],
    'pink': ['#793e65', '#ac5c82', '#d68ca1', '#f3bbc2'],
    'teal': ['#244f5e', '#397c87', '#62a9aa', '#a1d2c3'],
    'brown': ['#49313a', '#73483e', '#a46e4a', '#ce9c67'],
}

def rgba(hexcolor):
    return tuple(bytes.fromhex(hexcolor.lstrip('#'))) + (255,)

def interp(v, anchors):
    for (x0,y0),(x1,y1) in zip(anchors, anchors[1:]):
        if v <= x1:
            return y0 + (v-x0)/(x1-x0)*(y1-y0)
    return anchors[-1][1]

def normalize(path, spec):
    """Inverse piecewise warp, shared logical anchors rather than bbox fitting."""
    src = Image.open(path).convert('RGBA')
    # Remove nearly-transparent diffusion noise before area sampling.
    src.putalpha(src.getchannel('A').point(lambda a:255 if a>=180 else 0))
    out = Image.new('RGBA',(64,64))
    p=out.load()
    ys=spec['ys']; cx=spec.get('cx',src.width/2)
    for y in range(64):
        sy0=interp(y-.5,ys); sy1=interp(y+.5,ys)
        scale=interp(y, spec.get('width',[(0,.078),(20,.078),(22,.064),(63,.064)]))
        for x in range(64):
            sx0=cx+(x-32)/scale; sx1=cx+(x-31)/scale
            patch=src.crop((round(sx0),round(sy0),max(round(sx0)+1,round(sx1)),max(round(sy0)+1,round(sy1))))
            sample=patch.resize((1,1),Image.Resampling.BOX).getpixel((0,0))
            if sample[3]>=128:
                p[x,y]=sample[:3]+(255,)
    return quantize(out)

def quantize(img):
    colors=[rgba(INK)]+[rgba(c) for group in PALETTES.values() for c in group]+[rgba('#ffffff')]
    out=Image.new('RGBA',img.size)
    src=img.load();dst=out.load()
    for y in range(img.height):
        for x in range(img.width):
            r,g,b,a=src[x,y]
            if a<128:continue
            # Linear RGB distance with increased green weight.
            dst[x,y]=min(colors,key=lambda c:2*(r-c[0])**2+3*(g-c[1])**2+2*(b-c[2])**2)
    return out

MALE={'cx':626,'ys':[(0,-28),(4,56),(12,186),(20,276),(22,322),(35,603),(38,718),(40,752),(49,943),(60,1194),(64,1280)]}

SPECS={
 'ming-m':dict(MALE,ys=[(0,-28),(4,56),(12,186),(20,276),(22,322),(35,567),(37,657),(40,752),(54,1075),(60,1194),(64,1280)]),
 'qing-m':dict(MALE,ys=[(0,10),(4,108),(12,217),(20,307),(22,351),(35,650),(37,714),(40,775),(55,1098),(60,1194),(64,1280)]),
 'tang-f':dict(MALE,ys=[(0,-28),(4,56),(12,186),(20,276),(22,322),(31,500),(35,600),(37,650),(40,752),(56,1140),(60,1215),(64,1300)]),
}

def retouch_face(img, female=False):
    """Keep generated face silhouette, simplify eyes to deliberate 64px clusters."""
    d=ImageDraw.Draw(img)
    for x in (26,34):
        d.rectangle((x,10,x+3,10),fill=INK)
        d.rectangle((x,11,x+3,13),fill='#fff0d8')
        d.rectangle((x+1,11,x+2,13),fill='#674180' if female else '#73483e')
        d.point((x+1,11),fill='#ffffff')
        d.point((x+2,12),fill=INK)
        d.point((x+1,13),fill='#bb8acb' if female else '#ce9c67')
    d.line((31,16,32,16),fill='#cb8b70')
    d.line((31,18,32,18),fill='#9a5b55')
    return img

def select(img, pred):
    out=Image.new('RGBA',(64,64))
    for y in range(64):
        for x in range(64):
            c=img.getpixel((x,y))
            if c[3] and pred(x,y,c):out.putpixel((x,y),c)
    return out

def save_item(name,img):
    assert img.size==(64,64) and img.mode=='RGBA'
    img.save(HERE/'items'/f'{name}.png')

def is_skin(c):
    return c in [rgba(s) for s in PALETTES['skin']]

def remove_hands(img):
    d=ImageDraw.Draw(img)
    # Body palms are authoritative. Sleeves terminate at the common wrist.
    d.rectangle((16,37,24,41),fill=(0,0,0,0))
    d.rectangle((39,37,47,41),fill=(0,0,0,0))
    return img

def garment(src, bottom=55, short=False):
    def region(x,y,c):
        if not 21<=y<=bottom:return False
        if y>=37 and not 24<=x<=39:return False
        if short and y>=27 and not 25<=x<=38:return False
        # The exposed V at the throat contains only body pixels.
        if y<=22 and 29<=x<=34 and is_skin(c):return False
        return True
    return remove_hands(select(src,region))

def fill_band(img,y0,y1,color):
    d=ImageDraw.Draw(img)
    for y in range(y0,y1+1):
        d.line((26,y,37,y),fill=color)
        d.point((25,y),fill=INK);d.point((38,y),fill=INK)
    return img

def crane(img,x=27,y=27):
    """A readable nine-by-seven white crane badge at native resolution."""
    d=ImageDraw.Draw(img)
    d.rectangle((x-1,y-1,x+9,y+7),fill='#d4ac62')
    d.rectangle((x,y,x+8,y+6),fill='#27344f')
    d.line([(x+1,y+3),(x+3,y+4),(x+5,y+4),(x+6,y+2),(x+6,y+1),(x+5,y+1)],fill='#fff0d8')
    d.line([(x+2,y+2),(x+3,y+3),(x+4,y+3),(x+3,y+1)],fill='#ded5cd')
    d.point((x+5,y),fill='#d55960');d.point((x+4,y+1),fill='#d4ac62')
    d.line((x+4,y+5,x+4,y+6),fill='#d4ac62');d.point((x+6,y+6),fill='#80acc2')
    return img

def boots(src):
    out=select(src,lambda x,y,c: y>=55)
    # Boots share the barefoot silhouette so every pair covers both toes.
    d=ImageDraw.Draw(out)
    for a,b in [(24,29),(34,39)]:
        d.polygon([(a+1,53),(b-1,53),(b-1,56),(b,58),(b,60),(a,60),(a,58),(a+1,56)],fill=INK)
        d.rectangle((a+1,54,b-1,58),fill='#363242')
        d.line((a+1,58,b-1,58),fill='#706475')
        d.line((a+1,59,b-1,59),fill='#504756')
    return out

def sandals():
    out=Image.new('RGBA',(64,64));d=ImageDraw.Draw(out)
    for a,b in [(24,29),(34,39)]:
        d.line((a,60,b,60),fill=INK)
        d.line((a+1,59,b-1,59),fill='#a46e4a')
        d.line((a+1,57,b-1,57),fill='#73483e')
        d.line((a+1,54,b-1,54),fill='#73483e')
        d.line((a+2,55,b-2,56),fill='#ce9c67')
        d.line((a+2,58,b-2,58),fill='#ce9c67')
    return out

def main():
    (HERE/'bodies').mkdir(exist_ok=True)
    (HERE/'items').mkdir(exist_ok=True)
    male=retouch_face(normalize(SOURCES/'body-male-generated.png',MALE))
    male.save(HERE/'bodies'/'male.png')
    male.resize((384,384),Image.Resampling.NEAREST).save(SOURCES/'body-male-check.png')
    if (SOURCES/'body-female-generated.png').exists():
        female=retouch_face(normalize(SOURCES/'body-female-generated.png',MALE),True)
        female.save(HERE/'bodies'/'female.png')
    for path in SOURCES.glob('*-generated.png'):
        key=path.name.removesuffix('-generated.png')
        if key.startswith('body-'):continue
        normalized=normalize(path,SPECS.get(key,MALE))
        normalized.save(SOURCES/f'{key}-64.png')
        normalized.resize((384,384),Image.Resampling.NEAREST).save(SOURCES/f'{key}-check.png')

if __name__=='__main__':
    raise SystemExit('V1 is rejected/archived. Use: python Tools/PixelFolk/bodies64.py process')
