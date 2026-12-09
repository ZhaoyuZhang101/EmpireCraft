"""PixelFolk base-body revision: native grid, center sampling, <=20 colors.

Only deals with the two bodies. No costume or hairstyle processing.
"""
from pathlib import Path
from collections import Counter, deque
import argparse
import json
import math
from PIL import Image, ImageDraw, ImageFont

HERE=Path(__file__).resolve().parent
WORK=HERE/'sources'/'body-v2'
INK='#29232d'
COLORS=[INK,'#57404a','#9a6456','#c18a69','#e0b184','#f2d3a2',
        '#3c4050','#5b6371','#87909b','#b1b8ba','#201e28','#644b35',
        '#b88c4b','#f8ebcf','#cf8b7c','#8b7286']

def rgb(c):return tuple(bytes.fromhex(c.lstrip('#')))

def guide(sex):
    im=Image.new('RGBA',(64,64));d=ImageDraw.Draw(im)
    skin=COLORS[4];light=COLORS[5];mid=COLORS[3];shade=COLORS[2]
    # The geometry is fixed before generation. Head 17px, whole figure 57px.
    d.polygon([(29,19),(34,19),(34,22),(38,23),(39,27),(37,35),(38,39),
               (36,41),(27,41),(25,39),(26,35),(24,27),(25,23),(29,22)],fill=skin)
    for flip in [False,True]:
        def poly(pts,c):d.polygon([(63-x if flip else x,y) for x,y in pts],fill=c)
        poly([(24,23),(25,26),(24,29),(23,31),(23,36),(22,38),(20,38),(20,33),(21,28),(22,24)],skin)
        poly([(20,37),(22,37),(23,38),(23,40),(20,40),(19,39),(19,38)],skin)
        poly([(21,28),(22,27),(22,33),(21,36),(20,36)],light if not flip else mid)
        poly([(22,32),(23,31),(23,37),(22,38),(21,37)],mid if not flip else shade)
        poly([(25,39),(30,39),(30,56),(29,57),(30,58),(30,60),
              (24,60),(24,58),(25,56),(25,50),(24,46)],skin)
        poly([(25,42),(27,41),(27,46),(26,49),(26,53),(27,55),(27,57),(25,57)],light if not flip else mid)
        poly([(29,42),(30,42),(30,55),(29,57),(28,56),(28,51),(27,49),
              (28,47)],mid if not flip else shade)
        poly([(25,58),(28,58),(29,59),(25,59)],light if not flip else mid)
    # Compact head, smooth jaw, ears readable as two-pixel shapes.
    d.polygon([(28,4),(35,4),(38,6),(39,9),(39,11),(40,11),(40,14),
               (38,16),(37,18),(34,20),(29,20),(26,18),(25,16),(23,14),
               (23,11),(24,11),(24,8),(25,6)],fill=skin)
    d.polygon([(28,5),(34,5),(35,6),(28,6),(26,8),(26,11),(25,11),(25,8)],fill=light)
    d.polygon([(37,7),(38,8),(38,14),(36,17),(34,19),(29,19),(27,17),
               (29,18),(34,18),(36,16),(37,13)],fill=mid)
    d.line((24,12,24,13),fill=mid);d.line((39,12,39,13),fill=shade)
    d.line((30,21,33,21),fill=shade)
    # Fitted underclothes use broad, coherent cel clusters.
    d.polygon([(25,23),(28,22),(28,24),(30,25),(33,25),(35,24),(35,22),
               (38,23),(38,29),(36 if sex=='female' else 37,34),
               (37,36),(26,36),(27 if sex=='female' else 26,34),(25,29)],fill=COLORS[7])
    d.polygon([(25,23),(27,23),(27,26),(29,27),(35,27),(36,26),(36,29),
               (29,29),(27,28),(27,32),(26,33),(25,29)],fill=COLORS[8])
    d.polygon([(36,28),(38,26),(38,30),(36,34),(36,35),(28,35),(29,34),
               (34,34),(35,31)],fill=COLORS[6])
    d.line((27,36,36,36),fill=INK)
    d.polygon([(26,37),(37,37),(38,40),(37,42),(33,42),(32,39),(31,39),
               (30,42),(26,42),(25,40)],fill=COLORS[7])
    d.line((27,38,36,38),fill=COLORS[8]);d.line((31,39,31,41),fill=COLORS[6])
    continuous_outline(im)
    face_and_hands(im,sex)
    return im

def continuous_outline(im):
    p=im.load();solid={(x,y) for y in range(64) for x in range(64) if p[x,y][3]}
    for x,y in solid:
        if any((x+dx,y+dy) not in solid for dx,dy in [(1,0),(-1,0),(0,1),(0,-1)]):
            p[x,y]=rgb(INK)+(255,)
    return im

def face_and_hands(im,sex):
    d=ImageDraw.Draw(im)
    for x in [27,34]:
        d.line((x,9,x+2,9),fill=COLORS[1])
        d.line((x,11,x+2,11),fill=COLORS[10])
        d.rectangle((x,12,x+2,13),fill=COLORS[13])
        d.rectangle((x+1,12,x+2,14),fill=COLORS[11])
        d.point((x+1,12),fill=COLORS[13])
        d.point((x+2,13),fill=COLORS[10])
        d.point((x+1,14),fill=COLORS[12])
        if sex=='female':d.point((x-1 if x==27 else x+3,11),fill=COLORS[10])
    d.point((31,16),fill=COLORS[3]);d.line((31,18,32,18),fill=COLORS[2])
    if sex=='female':
        d.point((26,16),fill=COLORS[14]);d.point((37,16),fill=COLORS[14])
    # Mitten-like hands: two skin cells and one thumb, no individual claws.
    for flip in [False,True]:
        def pt(x,y,c):d.point((63-x if flip else x,y),fill=c)
        for y in [37,38,39]:pt(21,y,COLORS[4] if not flip else COLORS[3])
        pt(20,38,COLORS[5] if not flip else COLORS[4])
        pt(22,38,COLORS[3] if not flip else COLORS[2])
    return im

def make_guides():
    WORK.mkdir(parents=True,exist_ok=True)
    for sex in ['male','female']:
        im=guide(sex)
        im.save(WORK/f'{sex}-layout-64.png')
        im.resize((1024,1024),Image.Resampling.NEAREST).save(WORK/f'{sex}-layout.png')

def edge_profile(im,axis):
    """Measure hard block transitions, never average sprite colors."""
    p=im.load();w,h=im.size;n=w if axis==0 else h
    profile=[0.0]*n
    for i in range(1,n):
        score=0
        for j in range(0,h if axis==0 else w,3):
            a=p[i,j] if axis==0 else p[j,i]
            b=p[i-1,j] if axis==0 else p[j,i-1]
            if max(a[3],b[3])<180:continue
            if (a[3]>=180)!=(b[3]>=180):score+=255
            elif min(a[3],b[3])>=180:
                change=sum(abs(a[k]-b[k]) for k in range(3))
                if change>24:score+=min(255,change)
        profile[i]=score
    return profile

def detect_grid(im):
    """Find periodic color edges around the intended 64-cell lattice.

    phase is a *boundary* location, not a center. One pitch applies across
    the whole image; there is no head/body segmented deformation.
    """
    results=[]
    bbox=im.getchannel('A').point(lambda a:255 if a>=180 else 0).getbbox()
    # The generator may crop the *canvas* into a portrait. Restore transparent
    # margins without stretching the artwork: ONE common X/Y pitch throughout.
    nominal=(bbox[3]-bbox[1])/57
    for axis,n in enumerate(im.size):
        weights=edge_profile(im,axis)
        total=sum(weights) or 1
        best=None
        for k in range(-100,101):
            pitch=nominal*(1+k/5000)
            z=sum(v*complex(math.cos(2*math.pi*i/pitch),math.sin(2*math.pi*i/pitch))
                  for i,v in enumerate(weights) if v)
            coherence=abs(z)/total
            if best is None or coherence>best[0]:
                phase=math.atan2(z.imag,z.real)*pitch/(2*math.pi)
                best=(coherence,pitch,phase)
        coherence,pitch,phase=best
        results.append({'pitch':round(pitch,5),'boundary_phase':round(phase,5),
                        'edge_coherence':round(coherence,5)})
    # Use measured edge pitch, weighted by periodic-edge evidence. One shared
    # pitch avoids anisotropic rescaling even when generator edges are imperfect.
    confidence=sum(r['edge_coherence'] for r in results)
    pitch=sum(r['pitch']*r['edge_coherence'] for r in results)/confidence
    phases=[]
    for axis in [0,1]:
        weights=edge_profile(im,axis)
        z=sum(v*complex(math.cos(2*math.pi*i/pitch),math.sin(2*math.pi*i/pitch))
              for i,v in enumerate(weights) if v)
        phases.append(math.atan2(z.imag,z.real)*pitch/(2*math.pi))
    desired_x=(bbox[0]+bbox[2])/2-32*pitch
    desired_y=bbox[1]-4*pitch
    origin_x=phases[0]+round((desired_x-phases[0])/pitch)*pitch
    origin_y=phases[1]+round((desired_y-phases[1])/pitch)*pitch
    return {'edge_estimates':results,'pitch':pitch,'boundary_phases':phases,
            'origin_x':origin_x,'origin_y':origin_y,
            'source_bbox':list(bbox),
            'method':'single uniform X/Y pitch; restore cropped transparent margins; no segmented warp'}

def nearest_palette(im):
    palette=[rgb(c) for c in COLORS]
    out=Image.new('RGBA',im.size)
    for y in range(im.height):
        for x in range(im.width):
            r,g,b,a=im.getpixel((x,y))
            if a<128:continue
            c=min(palette,key=lambda c:2*(r-c[0])**2+3*(g-c[1])**2+2*(b-c[2])**2)
            out.putpixel((x,y),c+(255,))
    return out

def center_sample(im,grid):
    out=Image.new('RGBA',(64,64))
    for y in range(64):
        sy=round(grid['origin_y']+(y+.5)*grid['pitch'])
        for x in range(64):
            sx=round(grid['origin_x']+(x+.5)*grid['pitch'])
            if 0<=sx<im.width and 0<=sy<im.height:
                r,g,b,a=im.getpixel((sx,sy))
                if a>=128:out.putpixel((x,y),(r,g,b,255))
    return out

def components(im):
    pending={(x,y) for y in range(64) for x in range(64) if im.getpixel((x,y))[3]}
    groups=[]
    while pending:
        first=pending.pop();group={first};q=[first]
        while q:
            x,y=q.pop()
            for dx,dy in [(1,0),(-1,0),(0,1),(0,-1)]:
                pos=(x+dx,y+dy)
                if pos in pending:pending.remove(pos);group.add(pos);q.append(pos)
        groups.append(group)
    return sorted(groups,key=len,reverse=True)

def cleanup(im):
    # Alpha dust only; facial color details belong to the main silhouette.
    for group in components(im)[1:]:
        if len(group)<=3:
            for p in group:im.putpixel(p,(0,0,0,0))
    for _ in range(2):
        src=im.copy()
        for y in range(21,61):
            for x in range(18,46):
                c=src.getpixel((x,y))
                if not c[3] or c[:3]==rgb(INK) or 36<=y<=41 and (x<25 or x>38):continue
                ns=[src.getpixel((x+dx,y+dy)) for dx,dy in [(1,0),(-1,0),(0,1),(0,-1)]]
                if c not in ns and all(n[3] for n in ns):
                    color,count=Counter(ns).most_common(1)[0]
                    if count>=3:im.putpixel((x,y),color)
    return im

def native_retouch(sampled,sex):
    """Redraw native-resolution contour, hands and face against fixed anchors.

    This paints pixels, never shifts, compresses or stretches image segments.
    Limit skin and cloth to their own 4-color ramps, avoiding cross-material
    quantization spots at edges. Keep the generated light/shadow clusters.
    """
    layout=guide(sex)
    out=Image.new('RGBA',(64,64))
    skin=[rgb(c) for c in COLORS[2:6]]
    cloth=[rgb(c) for c in COLORS[6:10]]
    for y in range(64):
        for x in range(64):
            g=layout.getpixel((x,y));s=sampled.getpixel((x,y))
            if not g[3]:continue
            ramp=cloth if g[:3] in cloth else skin
            if y<=21:
                # Redraw the face once; never leave a second generated eye or
                # mouth underneath the explicitly placed facial features.
                out.putpixel((x,y),g)
            elif s[3] and s[:3] in ramp:
                out.putpixel((x,y),s)
            else:
                out.putpixel((x,y),g)
    # Preserve the shared actual wrist/hand silhouette, not hallucinated fingers.
    for y in range(35,42):
        for x in list(range(18,25))+list(range(39,46)):
            out.putpixel((x,y),layout.getpixel((x,y)))
    # Deliberate cloth seams stay single-width and avoid random pale edge pixels.
    d=ImageDraw.Draw(out)
    # Repaint coherent cloth clusters rather than retaining sampled speckles.
    for y in range(22,36):
        for x in range(25,39):
            c=layout.getpixel((x,y))
            if c[:3] in cloth or c[:3]==rgb(INK):out.putpixel((x,y),c)
    if sex=='female':
        # Slightly softer camisole shaping, with the same body anchors.
        d.line((28,28,30,29),fill=COLORS[7])
        d.line((33,29,35,28),fill=COLORS[7])
        d.line((28,30,30,30),fill=COLORS[6])
        d.line((33,30,35,30),fill=COLORS[6])
    d.line((27,36,36,36),fill=COLORS[6])
    d.line((27,37,36,37),fill=COLORS[8])
    d.line((31,39,31,41),fill=COLORS[6])
    cleanup(out)
    face_and_hands(out,sex)
    continuous_outline(out)
    return out

def preview(bodies):
    # Every sprite is exactly 8x, labels live outside the sprite cells.
    margin=24;gap=24;cell=512;header=52;footer=44
    out=Image.new('RGB',(margin*2+cell*2+gap,header+cell+footer),'#27262d')
    d=ImageDraw.Draw(out)
    font=ImageFont.truetype('C:/Windows/Fonts/msyh.ttc',20)
    small=ImageFont.truetype('C:/Windows/Fonts/msyh.ttc',16)
    d.text((margin,14),'底身 · 64×64 / 8× 最近邻',font=font,fill='#e4d8bf')
    for i,sex in enumerate(['male','female']):
        x0=margin+i*(cell+gap);y0=header
        d.rectangle((x0,y0,x0+cell-1,y0+cell-1),fill='#b7ad98')
        sprite=bodies[sex].resize((512,512),Image.Resampling.NEAREST)
        out.paste(sprite,(x0,y0),sprite)
        d.text((x0+cell/2,y0+cell+10),'男底身' if sex=='male' else '女底身',
               font=font,anchor='mt',fill='#e4d8bf')
    out.save(HERE/'preview_bodies_8x.png')

def process():
    bodies={};report={}
    for sex in ['male','female']:
        src=Image.open(WORK/f'{sex}-generated.png').convert('RGBA')
        grid=detect_grid(src)
        raw=center_sample(src,grid)
        raw.save(WORK/f'{sex}-center-sampled.png')
        im=native_retouch(nearest_palette(raw),sex)
        bodies[sex]=im
        report[sex]={'source_size':list(src.size),'grid':grid,'sample_method':'one center pixel per cell, no averaging',
                     'opaque_colors':len({c[:3] for c in im.getdata() if c[3]}),
                     'bbox':list(im.getbbox()),'components':[len(g) for g in components(im)]}
    (HERE/'bodies').mkdir(exist_ok=True)
    for sex,im in bodies.items():im.save(HERE/'bodies'/f'{sex}.png')
    (WORK/'grid-report.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
    preview(bodies)
    print(json.dumps(report,indent=2))

def validate():
    report={}
    for sex in ['male','female']:
        im=Image.open(HERE/'bodies'/f'{sex}.png').convert('RGBA')
        assert im.size==(64,64)
        assert {c[3] for c in im.getdata()}=={0,255}
        colors={c[:3] for c in im.getdata() if c[3]}
        assert len(colors)<=20
        assert im.getbbox()==(19,4,45,61)
        assert len(components(im))==1,'Floating alpha island'
        for y in range(64):
            for x in range(64):
                c=im.getpixel((x,y))
                if c[3] and any(not (0<=x+dx<64 and 0<=y+dy<64) or
                    not im.getpixel((x+dx,y+dy))[3] for dx,dy in [(1,0),(-1,0),(0,1),(0,-1)]):
                    assert c[:3]==rgb(INK),'Broken external outline'
        assert not im.getpixel((24,32))[3] and not im.getpixel((39,32))[3]
        for x in [27,34]:
            assert im.getpixel((x+1,12))[:3]==rgb(COLORS[13])
            assert im.getpixel((x+2,13))[:3]==rgb(COLORS[10])
        report[sex]={'size':'64x64','colors':len(colors),'binary_alpha':True,
                     'connected_silhouette':True,'continuous_1px_outline':True,
                     'top':4,'chin':20,'soles':60,'center_x':31.5,
                     'arm_gap':True,'face_hand_native_retouch':True}
    sheet=Image.open(HERE/'preview_bodies_8x.png')
    for i,sex in enumerate(['male','female']):
        source=Image.open(HERE/'bodies'/f'{sex}.png').convert('RGBA')
        for y in range(64):
            for x in range(64):
                c=source.getpixel((x,y))
                if not c[3]:continue
                x0=24+i*536+x*8;y0=52+y*8
                block=sheet.crop((x0,y0,x0+8,y0+8))
                assert set(block.getdata())=={c[:3]},'Preview interpolated pixels'
    (WORK/'validation.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(report,ensure_ascii=False,indent=2))

def main():
    a=argparse.ArgumentParser();a.add_argument('command',choices=['guides','process','validate']);args=a.parse_args()
    if (HERE/'catalog.json').exists():raise SystemExit('历史 64 格流程已停用，避免覆盖原生生产底身。请运行 build_native.py。')
    if args.command=='guides':make_guides()
    elif args.command=='process':process();validate()
    else:validate()

if __name__=='__main__':main()
