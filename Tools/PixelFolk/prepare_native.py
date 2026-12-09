"""Clean generated PNG alpha at native resolution, without resampling RGB.

Usage: python prepare_native.py input.png output.png
No crop, scaling, palette reduction, geometric warp, or color averaging.
"""
from pathlib import Path
from collections import Counter
import argparse
import json
from PIL import Image

def prepare(source, target, threshold=180, preview=None):
    im=Image.open(source).convert('RGBA')
    before=im.copy()
    alpha=im.getchannel('A').point(lambda a:255 if a>=threshold else 0)
    im.putalpha(alpha)
    pixels=im.load()
    pending={(x,y) for y in range(im.height) for x in range(im.width) if pixels[x,y][3]}
    removed=0
    while pending:
        start=pending.pop();group=[start];queue=[start]
        while queue:
            x,y=queue.pop()
            for dx,dy in [(-1,-1),(0,-1),(1,-1),(-1,0),(1,0),(-1,1),(0,1),(1,1)]:
                pos=(x+dx,y+dy)
                if pos in pending:
                    pending.remove(pos);group.append(pos);queue.append(pos)
        if len(group)<8:
            for pos in group:pixels[pos]=(0,0,0,0)
            removed+=len(group)
    for y in range(im.height):
        for x in range(im.width):
            c=pixels[x,y]
            if c[3]:assert c[:3]==before.getpixel((x,y))[:3]
            else:pixels[x,y]=(0,0,0,0)
    assert im.size==before.size
    assert set(im.getchannel('A').getdata())=={0,255}
    im.save(target)
    if preview:
        # Preview removes only empty margins. Every character pixel remains 1:1.
        x0,y0,x1,y1=im.getbbox()
        crop=im.crop((max(0,x0-24),max(0,y0-24),min(im.width,x1+24),min(im.height,y1+24)))
        matte=Image.new('RGBA',crop.size,'#777681')
        matte.alpha_composite(crop)
        matte.convert('RGB').save(preview)
    report={'source':str(source),'output':str(target),'size':list(im.size),
            'resized':False,'rgb_colors_changed':False,'palette_reduced':False,
            'alpha_threshold':threshold,'alpha_values':[0,255],
            'detached_dust_pixels_removed':removed}
    Path(str(target)+'.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
    print(json.dumps(report,indent=2))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('source',type=Path);p.add_argument('target',type=Path)
    p.add_argument('--alpha-threshold',type=int,default=180)
    p.add_argument('--preview',type=Path);a=p.parse_args()
    prepare(a.source,a.target,a.alpha_threshold,a.preview)
