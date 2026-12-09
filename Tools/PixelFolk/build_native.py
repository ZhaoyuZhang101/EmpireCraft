"""Build registered native-resolution paper-doll art from generated sources.

The user explicitly authorized extraction/cleanup scripts and native pixel
touch-up. Source images are preserved; bodies are never resized or warped.
"""
from pathlib import Path
import json, math, argparse
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage as ndi

ROOT=Path(__file__).resolve().parent
SRC=ROOT/'sources'/'production'
W=H=1254
INK=(44,39,65,255)
ASSETS={}
HAND_MASK=None
SOURCE_REGISTRATION={}

def load(name):
    im=Image.open(SRC/f'{name}.png').convert('RGBA')
    a=np.array(im);a[:,:,3]=np.where(a[:,:,3]>=180,255,0);a[a[:,:,3]==0]=0
    im=Image.fromarray(a);original=im.size;dx=dy=0
    if im.size!=(W,H):
        if max(abs(im.width-W),abs(im.height-H))>16:raise ValueError(f'{name}: unexpected {im.size}')
        head=im.getchannel('A').crop((0,0,im.width,280)).getbbox()
        reference=Image.open(ROOT/'bodies'/'male.png').getchannel('A').crop((0,0,W,280)).getbbox()
        dx=round((reference[0]+reference[2]-head[0]-head[2])/2);dy=reference[1]-head[1]
        bbox=im.getbbox()
        assert bbox[0]+dx>=0 and bbox[1]+dy>=0 and bbox[2]+dx<=W and bbox[3]+dy<=H,'Registration would crop visible pixels'
        canvas=Image.new('RGBA',(W,H));canvas.paste(im,(dx,dy));im=canvas
    SOURCE_REGISTRATION[name]={'original_canvas':list(original),'translation':[dx,dy],'resampled':False}
    return im

def arr(im):return np.asarray(im)

def select(im,mask):
    a=np.array(im);a[~mask]=0;return Image.fromarray(a)

def region(box):
    m=np.zeros((H,W),bool);x0,y0,x1,y1=box;m[y0:y1,x0:x1]=True;return m

def polygon(points):
    im=Image.new('1',(W,H));ImageDraw.Draw(im).polygon(points,fill=1);return np.array(im,dtype=bool)

def dilate(m,r=2):
    return np.array(Image.fromarray(m.astype('uint8')*255).filter(ImageFilter.MaxFilter(2*r+1)))>0

def opaque(im):return arr(im)[:,:,3]>0

def skin(im):
    r,g,b=arr(im)[:,:,:3].astype(float).transpose(2,0,1)
    return (r>95)&(r>g*1.07)&(g>b*1.035)&(g/r.clip(1)>.52)&(b/r.clip(1)>.38)

def cool(im):
    r,g,b=arr(im)[:,:,:3].astype(float).transpose(2,0,1)
    return (b>=r*.96)&(b>=g*.98)&opaque(im)

def hand_mask(base):
    result=np.zeros((H,W),bool)
    for left,box in [(True,(430,645,550,752)),(False,(705,645,825,752))]:
        mask=opaque(base)&region(box);labels,n=ndi.label(mask,structure=np.ones((3,3)))
        candidates=[]
        for k,s in enumerate(ndi.find_objects(labels),1):
            if s and np.count_nonzero(labels[s]==k)>100:
                candidates.append((s[1].start if left else -s[1].stop,k))
        if candidates:result|=labels==min(candidates)[1]
    return result

def source_limb_skin(im,legs=False,seed_y=None):
    result=np.zeros((H,W),bool)
    boxes=[(500,950,620,1245),(640,950,760,1245)] if legs else [(430,338,550,754),(705,338,825,754)]
    for box in boxes:
        seeds=skin(im)&region(box);labels,n=ndi.label(seeds,structure=np.ones((3,3)))
        counts=np.bincount(labels.ravel());counts[0]=0;candidates=[]
        def finish(component):
            if legs:
                near=ndi.maximum_filter(component,size=19)
                neighbors=np.unique(labels[near]);neighbors=neighbors[(neighbors>0)&(counts[neighbors]<=250)]
                component|=np.isin(labels,neighbors)
            return dilate(fill_mask(component),3)&opaque(im)
        if legs:
            y=1150 if seed_y is None else seed_y;x=550 if box[0]<600 else 705
            local=np.bincount(labels[y-10:y+11,x-13:x+14].ravel(),minlength=len(counts));local[0]=0
            if local.max()>0:
                component=labels==local.argmax();result|=finish(component);continue
        for k,s in enumerate(ndi.find_objects(labels),1):
            if s and counts[k]>50 and s[0].stop>=(1180 if legs else 675):
                priority=-int(counts[k]) if legs else s[1].start if box[0]<600 else -s[1].stop
                candidates.append((priority,k))
        if candidates:
            component=labels==min(candidates)[1];result|=finish(component)
    return result

def source_neck_skin(im):
    mask=skin(im)&region((520,40,735,398));labels,n=ndi.label(mask,structure=np.ones((3,3)))
    local=np.concatenate([labels[185:225,615:641].ravel(),labels[268:288,620:637].ravel()])
    counts=np.bincount(local,minlength=n+1);counts[0]=0
    ids=np.where(counts>8)[0];result=np.isin(labels,ids)
    return dilate(fill_mask(result),2)&opaque(im)

def save_asset(key,im,slot,**meta):
    im=im.convert('RGBA')
    a=np.array(im);a[:,:,3]=np.where(a[:,:,3]>=128,255,0)
    if slot in ['robe','outer','legs'] and 'cuffs' not in key and (ROOT/'bodies'/'male.png').exists():
        a[HAND_MASK]=0
    if key in ['hat-tang-futou','robe-tang-ru-ivory-f','robe-ming-ao-teal-f',
               'legs-tang-qun-pink-f','legs-ming-qun-burgundy-f']:
        # These are continuous garments. Detached crumbs around former skin
        # boundaries are extraction residue, not embroidery or loose pieces.
        labels,n=ndi.label(a[:,:,3]>0,structure=np.ones((3,3)))
        counts=np.bincount(labels.ravel());counts[0]=0
        a[labels!=counts.argmax()]=0
    a[a[:,:,3]==0]=0;im=Image.fromarray(a)
    box=im.getbbox()
    if not box:raise ValueError(f'Empty asset: {key}')
    path=ROOT/'items'/f'{key}.png';path.parent.mkdir(exist_ok=True);im.save(path)
    ASSETS[key]={'slot':slot,'path':str(path.relative_to(ROOT)).replace('\\','/'),'bbox':list(box),**meta}
    return im

def gray_mask(im,mask=None):
    a=np.array(im);v=(a[:,:,0]*.24+a[:,:,1]*.52+a[:,:,2]*.24).astype('uint8')
    out=np.zeros_like(a);out[:,:,:3]=v[:,:,None];out[:,:,3]=a[:,:,3]
    if mask is not None:out[~mask]=0
    return Image.fromarray(out)

def build_bodies():
    global HAND_MASK
    male=load('base-male');female=load('base-female')
    # Facial features are unisex and registered to precisely one common head.
    # Preserve generated female torso/hips; head, hands and foot anchors match.
    female.paste(male.crop((0,0,W,305)),(0,0))
    (ROOT/'bodies').mkdir(exist_ok=True)
    male.save(ROOT/'bodies'/'male.png');female.save(ROOT/'bodies'/'female.png')
    HAND_MASK=hand_mask(male)|hand_mask(female)
    return male,female

def build_faces():
    keys={'clear':'almond','gentle':'soft','spirited':'focused','reserved':'relaxed_narrow'}
    brow_keys={'clear':'fine_straight','gentle':'soft_arc','spirited':'sword','reserved':'low_straight'}
    for preset,eye_key in keys.items():
        top={'clear':160,'gentle':160,'spirited':175,'reserved':170}[preset]
        points=[(556,top),(614,top),(615,184),(605,203),(568,203),(556,186)]
        eye_windows=polygon(points)|polygon([(1255-x,y) for x,y in points])
        im=load('face-'+preset);a=arr(im);r,g,b=a[:,:,:3].astype(float).transpose(2,0,1)
        lum=.24*r+.52*g+.24*b
        dark=(lum<170)&(b>r*.45)
        white=(g>r*.925)&(b>r*.86)&(r>180)
        blue=(b>r*1.05)&(b>g*.98)
        mask=eye_windows&(dark|white|blue)&opaque(im)
        eye=select(im,mask)
        # Recolor only the blue iris; sclera, black pupil, lashes and glints stay.
        iris_roi=region((575,173,607,202))|region((647,173,681,202))
        iris=(b>r*1.08)&(b>g*.96)&(lum>65)&(lum<225)&(b-r>18)&iris_roi&mask
        save_asset('eyes-common-'+eye_key,eye,'eyes')
        mask_im=gray_mask(im,iris)
        mask_path=ROOT/'native'/'masks'/f'iris-{eye_key}.png';mask_path.parent.mkdir(exist_ok=True);mask_im.save(mask_path)
        ASSETS['eyes-common-'+eye_key]['iris_mask']=str(mask_path.relative_to(ROOT)).replace('\\','/')
        mouth_roi=region((609,225,649,247))
        mouth_mask=mouth_roi&(lum<185)&(r>g*1.18)&(b>g*.99)&opaque(im)
        mouth_key={'clear':'neutral','gentle':'subtle_smile','spirited':'neutral-firm','reserved':'reserved'}[preset]
        save_asset('mouth-common-'+mouth_key,select(im,mouth_mask),'mouth')
        if preset=='clear':
            nm=region((619,202,638,226))&(r-g>50)&(g-b<20)&(lum<205)&opaque(im)
            save_asset('nose-common-small',select(im,nm),'nose')
    # Native-pixel retouch: six clean brows at one registration line. Source
    # expressions put brows at different heights and sometimes merge with lashes.
    for key,points in {
      'fine_straight':[(561,148),(609,148),(613,152),(609,154),(562,152)],
      'soft_arc':[(561,153),(574,146),(591,143),(607,147),(611,151),(594,148),(577,150),(563,156)],
      'sword':[(557,142),(572,142),(610,155),(613,161),(603,159),(569,149),(557,147)],
      'low_straight':[(567,150),(607,150),(610,154),(570,154)],
      'thick_straight':[(560,143),(607,143),(612,149),(608,153),(561,151)],
      'willow':[(560,150),(574,141),(592,138),(609,142),(611,145),(592,143),(576,146),(562,153)]
    }.items():
        im=Image.new('RGBA',(W,H));d=ImageDraw.Draw(im)
        d.polygon(points,fill=(104,104,104,255));d.line(points[:3],fill=(150,150,150,255),width=2)
        mirrored=[(1255-x,y) for x,y in points]
        d.polygon(mirrored,fill=(104,104,104,255));d.line(mirrored[:3],fill=(150,150,150,255),width=2)
        save_asset('brows-common-'+key,im,'brows',palette_role='brows')

def build_hair(male,female):
    for key in ['short','tied','bun','long']:
        im=load('hair-'+key)
        # Blue-violet hair is deliberately distinct from the warm skin plate.
        same=np.abs(arr(im)[:,:,:3].astype(float)-arr(male)[:,:,:3]).sum(axis=2)<55
        mask=cool(im)&region((430,0,830,310))&~(same&opaque(male))
        if key!='long':mask&=region((430,0,830,278))
        front=select(im,mask)
        if key=='long':
            # Back hair outside the body, filled deliberately beneath the body.
            bgmask=cool(im)&region((400,180,860,780))
            body=opaque(male)|opaque(female)
            exposed=bgmask&~dilate(body,2)
            back=select(im,exposed)
            for y in range(200,700):
                xs=np.where(exposed[y])[0]
                if len(xs)>10:
                    x0,x1=int(xs.min()),int(xs.max())
                    if x1-x0>150:
                        # Hidden central area is hair, not sampled underclothes.
                        ImageDraw.Draw(back).line((x0,y,x1,y),fill=(51,49,88,255))
            # Recover the generated visible strand textures over the filled rear.
            back.alpha_composite(select(im,exposed))
            save_asset('back-common-long-hair',gray_mask(back),'back',palette_role='hair')
        save_asset('hair-common-'+key,gray_mask(front),'hair',palette_role='hair')

def remove_skin_parts(im,mask):
    # Never retain source palms/skin in a clothing layer. Use the base hands.
    hand_roi=region((400,627,550,770))|region((705,627,855,770))
    throat=polygon([(607,270),(650,270),(648,302),(628,320),(608,302)])
    excluded=dilate(skin(im)&(hand_roi|throat),2)
    # Base palms stay authoritative; source fingers never enter a garment.
    base=Image.open(ROOT/'bodies'/'male.png').convert('RGBA')
    excluded|=HAND_MASK
    excluded|=source_neck_skin(im)
    return select(im,mask&~excluded)

def fill_mask(mask):return ndi.binary_fill_holes(mask)

def clean_islands(mask,min_size=10):
    labels,n=ndi.label(mask,structure=np.ones((3,3)))
    counts=np.bincount(labels.ravel());keep=counts>=min_size;keep[0]=False
    return keep[labels]

def inpaint(im,mask):
    if not np.any(mask):return im.copy()
    a=np.array(im);indices=ndi.distance_transform_edt(mask,return_distances=False,return_indices=True)
    a[mask]=a[indices[0][mask],indices[1][mask]]
    return Image.fromarray(a)

def colors(im):
    r,g,b=arr(im)[:,:,:3].astype(float).transpose(2,0,1)
    return r,g,b,.24*r+.52*g+.24*b

def body_matching(im,base,frame):
    a=arr(im).astype(float);b=arr(base).astype(float)
    close=np.abs(a[:,:,:3]-b[:,:,:3]).sum(axis=2)<85
    exposed=dilate(skin(base),2)&close&frame
    return select(im,opaque(im)&frame&~exposed)

def garment_from(im,hem=1125,base=None):
    if base is None:base=Image.open(ROOT/'bodies'/'male.png').convert('RGBA')
    frame=region((395,275,860,hem))
    garment=body_matching(im,base,frame)
    # Protect all original palms even if generation changed their shading.
    garment=select(garment,~HAND_MASK)
    garment=select(garment,~source_limb_skin(im,True))
    garment=select(garment,~source_neck_skin(im))
    return garment

def waist_bounds(im,y):
    row=opaque(im)[y];left=627;right=627
    while left>500 and row[left-1]:left-=1
    while right<755 and row[right+1]:right+=1
    return left,right

def belt(im,key,name,center,kind='gold',strap=False):
    r,g,b,lum=colors(im)
    gold=(r>95)&(g>65)&(r>g*1.04)&(g>b*1.18)&(r-b>35)
    ivory=(g>r*.76)&(b>r*.55)&(lum>70)
    neutral=(np.abs(r-b)<30)&(np.abs(g-b)<35)&(lum<130)
    measurement=ivory if kind=='jade' else gold&(r>110)&(g>70)&(b<145)
    cols=measurement[center-8:center+9,515:741].sum(axis=0)
    xs=np.where(cols>=3)[0]+515
    left,right=(max(515,int(xs.min())-3),min(740,int(xs.max())+3)) if len(xs)>10 else waist_bounds(im,center)
    band=polygon([(left,center-12),(right,center-12),(right+2,center+12),(627,center+17),(left-2,center+12)])
    # Native belt shape + source ornamental pixels; no garment-colored fill.
    band&=opaque(im)
    out=Image.new('RGBA',(W,H));d=ImageDraw.Draw(out)
    d.polygon([(left,center-10),(right,center-10),(right+2,center+12),(627,center+17),(left-2,center+12)],fill=(146,105,54,255) if kind=='sash' else (48,39,57,255))
    d.line([(left,center-10),(right,center-10)],fill=(227,199,129,255) if kind=='sash' else (104,79,92,255),width=2)
    decor=(ivory if kind=='jade' else gold)&band
    source_mask=decor|(neutral&band if kind!='sash' else False)
    if strap:
        # Hanging plaques follow their own narrow paths, not robe folds.
        straps=(region((528,center+5,550,center+135))|region((700,center+5,724,center+115)))
        source_mask|=straps&(gold|neutral)&opaque(im)
    out.alpha_composite(select(im,source_mask))
    # All waist accessories use a canonical y550 attachment.
    moved=Image.new('RGBA',(W,H));moved.paste(out,(0,550-center))
    save_asset(key,moved,'belt',name=name,anchor_y=550,width_span=right-left+1)
    return dilate(source_mask|band,3)

def hat(im,key,name,mode='covered'):
    base=Image.open(ROOT/'bodies'/'male.png').convert('RGBA')
    r,g,b,lum=colors(im)
    difference=np.abs(arr(im)[:,:,:3].astype(float)-arr(base)[:,:,:3]).sum(axis=2)
    frame=region((360,0,890,213))
    # Retain headwear changes; subtract the preserved scalp/face skin plate.
    m=opaque(im)&frame&~(skin(im)&(difference<130))
    m&=~((difference<24)&opaque(base))
    # The old scalp highlight is skin, not a white hat decoration.
    m&=~(region((568,65,626,128))&(lum>220)&(r>g)&(difference<75))
    # Segment the actual visible face and ears, including white scalp glints.
    # Warm skin is connected to the face seeds; cap fabric is cool and separate.
    candidate=opaque(im)&region((520,40,735,245))&(((r>g*1.07)&(r>b*1.01))|(lum>205))
    labels,n=ndi.label(candidate,structure=np.ones((3,3)))
    seeds=np.concatenate([labels[185:213,610:643].ravel(),labels[180:213,533:565].ravel(),labels[180:213,690:725].ravel()])
    counts=np.bincount(seeds,minlength=n+1);counts[0]=0;ids=np.where(counts>5)[0]
    body=dilate(fill_mask(np.isin(labels,ids)),2)&opaque(im)
    ornament=region((615,78,644,166))&(((g>b*1.3)&(r>b*1.5)&(lum>70))|((r>g*1.6)&(r>b*1.2)))&opaque(im)
    m=(m&~body)|ornament
    m=clean_islands(m,8)
    save_asset(key,select(im,m),'hat',name=name,hair_mode=mode)

def boots(im,key,name):
    start={'shoes-tang-boots':1118,'shoes-ming-zao':1100,'shoes-qing-boots':1082}[key]
    out=Image.new('RGBA',(W,H));source=arr(im);solid=opaque(im)
    for x0,x1 in [(510,595),(660,748)]:
        row=start+15;xs=np.where(solid[row,x0:x1])[0]+x0
        lo,hi=int(xs.min()),int(xs.max());cx=(lo+hi)//2
        sample=np.array(source[row,cx,:3],float)
        shaft=polygon([(lo+4,1060),(hi-4,1060),(hi,start+18),(lo,start+18)])
        texture=np.zeros((H,W,4),dtype='uint8')
        for x in range(lo,hi+1):
            factor=1.35 if x<lo+(hi-lo)*.28 else 1.0 if x<lo+(hi-lo)*.65 else .62
            texture[1060:start+19,x,:3]=np.clip(sample*factor,0,255).astype('uint8')
            texture[1060:start+19,x,3]=255
        texture[~shaft]=0;out.alpha_composite(Image.fromarray(texture))
        ImageDraw.Draw(out).line([(lo+4,1060),(hi-4,1060),(hi,start+18)],fill=INK,width=2)
        ImageDraw.Draw(out).line([(lo+4,1060),(lo,start+18)],fill=INK,width=2)
        m=region((x0,start,x1,1245))&solid
        # Only the shaft is reconstructed where it was hidden by the hem;
        # retain every native leather/toe highlight in the visible boot.
        m[start:start+12,:lo]=False;m[start:start+12,hi+1:]=False
        out.alpha_composite(select(im,clean_islands(m,8)))
    save_asset(key,out,'shoes',name=name,hide_feet_y=1060)

def flats(im,key,name,base):
    frame=region((500,1152,755,1245));m=opaque(im)&frame
    sk=skin(im)&frame;lab,n=ndi.label(sk,structure=np.ones((3,3)))
    for k,box in enumerate(ndi.find_objects(lab),1):
        if box and (box[0].stop-box[0].start>24 or np.count_nonzero(lab==k)>180):m&=~dilate(lab==k,1)
    m=clean_islands(m,8)
    save_asset(key,select(im,m),'shoes',name=name)

def sandals(im,key,name,base):
    frame=region((500,1070,755,1245));r,g,b,lum=colors(im)
    diff=np.abs(arr(im)[:,:,:3].astype(float)-arr(base)[:,:,:3]).sum(axis=2)
    leather=(lum<145)|((g-b>34)&(r-g>30)&(g<r*.85))
    m=frame&opaque(im)&leather&((diff>55)|~opaque(base))
    m=clean_islands(m,8)
    save_asset(key,select(im,m),'shoes',name=name)

def build_outfits(male,female):
    # Tang male: independent robe / belt / boots / cap / ties / hu tablet.
    im=load('outfit-tang-m');bm=belt(im,'belt-tang-diexie','唐 · 蹀躞带',540,strap=True)
    r,g,b,lum=colors(im)
    tablet=region((708,690,781,995))&(g>r*.84)&(b>r*.61)&(g>b*1.04)&(lum>110)&opaque(im)
    tablet=fill_mask(clean_islands(tablet,30))
    tablet&=~dilate(HAND_MASK,1)
    save_asset('hand-tang-hu',select(im,tablet),'hand',name='唐 · 笏')
    robe=inpaint(im,bm|dilate(tablet,3));robe=garment_from(robe,1118,male)
    save_asset('robe-tang-yuanling-purple-m',robe,'robe',name='唐 · 紫圆领袍',belt_anchor_y=550)
    hat(im,'hat-tang-futou','唐 · 幞头')
    ties=region((495,212,580,350))|region((675,212,766,350))
    tm=ties&opaque(im)&(lum<95)&cool(im)&~dilate(opaque(male),2)
    save_asset('back-tang-futou-ties',select(im,clean_islands(tm,12)),'back',name='唐 · 幞头后带',requires_hat='hat-tang-futou')
    boots(im,'shoes-tang-boots','唐 · 乌皮靴')

    # Ming male: the robe source intentionally has no belt or other objects.
    im=load('outfit-ming-m');belt(im,'belt-ming-jade','明 · 玉带',554,'jade')
    hat(im,'hat-ming-wusha','明 · 乌纱帽');boots(im,'shoes-ming-zao','明 · 皂靴')
    ASSETS['robe-ming-bufu-red-m'].update(name='明 · 仙鹤补服',belt_anchor_y=550)

    # Qing inner robe is generated complete before adding the sleeveless coat.
    blue=load('robe-qing-blue');r,g,b,lum=colors(blue)
    cuffs=region((450,600,543,660))|region((712,600,806,660))
    cm=cuffs&opaque(blue)&(np.max(arr(blue)[:,:,:3],axis=2)<145)&(lum<125)
    cm=fill_mask(dilate(cm,1)&cuffs&opaque(blue))&~source_limb_skin(blue)
    save_asset('outer-qing-horsehoof-cuffs',select(blue,cm),'outer',name='清 · 马蹄袖')
    cloth=(b>r*1.35)&(b>g*1.2)&(lum>85)&opaque(blue)&(region((450,540,550,607))|region((705,540,810,607)))
    indices=ndi.distance_transform_edt(~cloth,return_distances=False,return_indices=True)
    repaired=np.array(blue);fill=cm&(lum>35);repaired[fill]=repaired[indices[0][fill],indices[1][fill]]
    inner=garment_from(Image.fromarray(repaired),1120,male)
    save_asset('robe-qing-blue-m',inner,'robe',name='清 · 蓝袍',belt_anchor_y=550)
    im=load('outfit-qing-m');r,g,b,lum=colors(im)
    gold=(r>100)&(g>70)&(r>g*1.05)&(g>b*1.2)&(r-b>40)
    path=Image.new('L',(W,H));d=ImageDraw.Draw(path)
    d.line([(569,315),(569,450),(573,487),(581,530),(600,564),(628,584),(656,564),(676,530),(685,487),(686,450),(684,315)],fill=255,width=30)
    d.line([(628,584),(628,704)],fill=255,width=30)
    labels,n=ndi.label(gold&region((530,300,726,710)),structure=np.ones((3,3)))
    necklace=np.zeros((H,W),bool)
    for k,box in enumerate(ndi.find_objects(labels),1):
        if box:
            hh=box[0].stop-box[0].start;ww=box[1].stop-box[1].start
            if min(ww,hh)>=5 and max(ww,hh)<70:necklace|=(labels==k)
    necklace&=np.array(path)>0
    tassel=region((611,584,646,710))&(((r>g*1.5)&(r>b*1.3))|((b>g*1.5)&(r<b*.65)))&opaque(im)
    necklace|=tassel
    neighboring=(lum<110)|gold|((r>200)&(g>170)&(b>140))|tassel
    necklace=fill_mask(dilate(necklace,2)&(np.array(path)>0)&neighboring&opaque(im))
    save_asset('neck-qing-chaozhu',select(im,necklace),'neck',name='清 · 朝珠')
    coat=inpaint(im,dilate(necklace,4))
    coatmask=polygon([(574,298),(680,298),(717,329),(723,508),(739,845),(516,845),(535,508),(536,329)])&opaque(coat)
    # Surcoat ends and side edges are defined by the source gray-blue material.
    rr,gg,bb,ll=colors(coat)
    stone=(rr>bb*.49)&(rr<bb*1.2)&(gg>bb*.58)
    lower=region((500,790,755,855));coatmask&=~(lower&~stone)
    save_asset('outer-qing-bugua-m',remove_skin_parts(coat,coatmask),'outer',name='清 · 石青仙鹤补褂')
    hat(im,'hat-qing-nuanmao','清 · 暖帽顶珠花翎');boots(im,'shoes-qing-boots','清 · 黑靴')

    # Roman male: garment only, open arm and calf areas belong to the base.
    im=load('outfit-rome-m');frame=region((510,290,752,1030))
    toga_mask=opaque(im)&frame
    rr,gg,bb,ll=colors(im)
    dist=np.abs(arr(im)[:,:,:3].astype(float)-arr(male)[:,:,:3]).sum(axis=2)
    arms=(region((450,350,545,753))|region((710,350,810,753)))&dilate(skin(male),3)&((gg<rr*.84)|(dist<80))
    throat=polygon([(590,287),(668,287),(676,332),(656,350),(600,350),(581,332)])&skin(im)
    rr,gg,bb,ll=colors(im)
    lower_skin=region((500,1010,760,1030))&skin(im)&(gg<rr*.82)
    toga=select(im,toga_mask&~(arms|throat|lower_skin|source_limb_skin(im,True,1050)|source_neck_skin(im)))
    save_asset('robe-rome-toga-purple-m',toga,'robe',name='罗马 · 紫边托加',belt_anchor_y=550)
    r,g,b,lum=colors(im);green=(g>r*1.05)&(g>b*1.03)&region((500,40,760,210))&opaque(im)
    crown=dilate(green,2)&opaque(im)&~skin(im)
    save_asset('hat-rome-laurel',select(im,crown),'hat',name='罗马 · 月桂冠',hair_mode='crown')
    sandals(im,'shoes-rome-sandals','罗马 · 凉鞋',male)

    # Tang female: skirt, blouse, sash, front/back pibo and shoes.
    im=load('outfit-tang-f');bm=belt(im,'belt-tang-sash','唐 · 金色裙带',509,'sash')
    src=inpaint(im,bm);r,g,b,lum=colors(src)
    green=(g>r*1.045)&(g>b*1.02)&region((390,295,860,1010))&opaque(src)
    pibo=fill_mask(dilate(green,2)&opaque(src))&opaque(src)
    save_asset('back-tang-pibo',select(src,pibo),'back',name='唐 · 披帛后层')
    front=pibo&region((390,305,860,535))
    save_asset('outer-tang-pibo-front',select(src,front),'outer',name='唐 · 披帛前层')
    ivory=(r>=g*.98)&(g>r*.63)&(b>r*.55)&~((b>g*1.06)&(r>g*1.35))
    upper=region((450,275,808,518))
    sleeve=region((450,518,547,675))|region((709,518,808,675))
    blouse=fill_mask(dilate((upper|ivory&sleeve)&opaque(src)&~pibo,1)&opaque(src))
    save_asset('robe-tang-ru-ivory-f',remove_skin_parts(src,blouse),'robe',name='唐 · 交领襦',belt_anchor_y=510)
    pink=(r>g*1.18)&(b>g*.98)&(r>b*1.04)
    skirt=fill_mask(dilate(pink&region((440,495,820,1135))&opaque(src),1)&opaque(src))
    skirt&=~(region((400,627,550,770))|region((705,627,855,770)))|~skin(src)
    save_asset('legs-tang-qun-pink-f',select(src,skirt),'legs',name='唐 · 粉色襦裙')
    flats(im,'shoes-tang-embroidered','唐 · 绣鞋',female)

    # Ming female: complete skirt hidden behind the overlapping Ao jacket.
    im=load('outfit-ming-f');bm=belt(im,'belt-ming-sash','明 · 金色束带',506,'sash')
    src=inpaint(im,bm);r,g,b,lum=colors(src)
    teal=(g>r*1.03)&(b>g*.68)
    ivory=(r>160)&(g>r*.87)&(b>r*.65)
    jacket=fill_mask(dilate((teal|ivory|cool(src))&region((450,275,810,741))&opaque(src),2)&opaque(src))
    save_asset('robe-ming-ao-teal-f',remove_skin_parts(src,jacket),'robe',name='明 · 青袄',belt_anchor_y=510)
    burgundy=(r>g*1.23)&(r>b*.99)&region((430,655,830,1135))&opaque(src)
    skirt=select(src,fill_mask(dilate(burgundy,1)&opaque(src)))
    # Fill the upper skirt behind the jacket using its native generated pleats.
    a=np.array(skirt);source=np.array(src)
    for y in range(510,700):
        half=78+int((y-510)*.19);x0=627-half;x1=628+half
        for x in range(x0,x1):
            if not a[y,x,3]:
                sy=740+(y-510)%110
                a[y,x]=source[sy,x]
    save_asset('legs-ming-qun-burgundy-f',Image.fromarray(a),'legs',name='明 · 绛色马面裙')
    flats(im,'shoes-ming-embroidered','明 · 绣鞋',female)

    im=load('outfit-qing-f')
    save_asset('robe-qing-qizhuang-lavender-f',garment_from(im,1133,female),'robe',name='清 · 紫色旗装',belt_anchor_y=550)
    hat(im,'hat-qing-liangbatou','清 · 两把头','liangbatou')
    flats(im,'shoes-qing-embroidered','清 · 平底绣鞋',female)

    im=load('outfit-rome-f');bm=belt(im,'belt-rome-gold','罗马 · 金色束带',495,'sash')
    src=inpaint(im,bm);r,g,b,lum=colors(src)
    green=(g>r*1.035)&(g>b*1.03)&region((400,290,860,1000))&opaque(src)
    mantle=fill_mask(dilate(green,2)&opaque(src))
    save_asset('back-rome-palla',select(src,mantle),'back',name='罗马 · 帕拉披帛')
    save_asset('outer-rome-palla-front',select(src,mantle&region((450,295,805,445))),'outer',name='罗马 · 披帛肩层')
    dressmask=opaque(src)&region((465,290,797,1125))&~dilate(mantle,1)
    rr,gg,bb,ll=colors(src)
    dist=np.abs(arr(src)[:,:,:3].astype(float)-arr(female)[:,:,:3]).sum(axis=2)
    arms=(region((450,350,545,753))|region((710,350,810,753)))&dilate(skin(female),3)&((gg<rr*.84)|(dist<80))
    throat=polygon([(587,286),(671,286),(682,333),(662,351),(597,351),(579,333)])&skin(src)
    rr,gg,bb,ll=colors(src)
    low_skin=region((460,1100,800,1125))&skin(src)&(gg<rr*.82)
    dress=select(src,dressmask&~(arms|throat|low_skin))
    save_asset('robe-rome-stola-ivory-f',dress,'robe',name='罗马 · 斯托拉',belt_anchor_y=500)
    # A necklace follows a different attachment than the waist belt.
    nm=region((586,292,669,338))&(r>100)&(g>70)&(r>g*1.05)&(g>b*1.2)&opaque(im)
    save_asset('neck-rome-bronze',select(im,dilate(nm,1)&opaque(im)),'neck',name='罗马 · 铜项链')
    obsolete=ROOT/'items'/'shoes-rome-sandals-f.png'
    if obsolete.exists():obsolete.replace(ROOT/'sources'/'history'/'shoes-rome-sandals-f-rejected.png')

    # Roman low necklines expose an area normally covered by the base undershirt.
    # Keep the skin correction in BODY assets, never in clothing PNGs.
    for sex,base in [('male',male),('female',female)]:
        source=load('outfit-rome-'+('m' if sex=='male' else 'f'))
        r,g,b,lum=colors(source)
        skinpatch=region((530,290,725,393))&skin(source)&opaque(source)
        skinpatch=fill_mask(dilate(skinpatch,3)&opaque(source))&region((530,290,725,393))
        patch=select(source,skinpatch);path=ROOT/'bodies'/f'{sex}-roman-skin.png';patch.save(path)

    refs={'robe-tang-yuanling-purple-m':('outfit-tang-m',550),
          'robe-ming-bufu-red-m':('robe-ming',550),'robe-qing-blue-m':('robe-qing-blue',550),
          'robe-rome-toga-purple-m':('outfit-rome-m',550),'robe-tang-ru-ivory-f':('outfit-tang-f',510),
          'robe-ming-ao-teal-f':('outfit-ming-f',510),'robe-qing-qizhuang-lavender-f':('outfit-qing-f',550),
          'robe-rome-stola-ivory-f':('outfit-rome-f',500)}
    for key,(source,y) in refs.items():
        left,right=waist_bounds(load(source),y)
        if right-left+1>225:left,right=waist_bounds(female if key.endswith('-f') else male,y)
        ASSETS[key]['belt_span']=right-left+1
    for robe,beltkey in [('robe-tang-ru-ivory-f','belt-tang-sash'),('robe-ming-ao-teal-f','belt-ming-sash'),('robe-rome-stola-ivory-f','belt-rome-gold')]:
        ASSETS[robe]['belt_span']=ASSETS[beltkey]['width_span']

def outfit_config():
    entries=[
      ('tang-m','唐 · 幞头紫袍','male','clear','tied',['back-tang-futou-ties','robe-tang-yuanling-purple-m','belt-tang-diexie','shoes-tang-boots','hat-tang-futou','hand-tang-hu']),
      ('ming-m','明 · 乌纱仙鹤补服','male','clear','tied',['robe-ming-bufu-red-m','belt-ming-jade','shoes-ming-zao','hat-ming-wusha']),
      ('qing-m','清 · 暖帽补褂朝珠','male','reserved','tied',['robe-qing-blue-m','outer-qing-bugua-m','outer-qing-horsehoof-cuffs','neck-qing-chaozhu','shoes-qing-boots','hat-qing-nuanmao']),
      ('rome-m','罗马 · 月桂紫边托加','male','spirited','short',['robe-rome-toga-purple-m','shoes-rome-sandals','hat-rome-laurel']),
      ('tang-f','唐 · 襦裙披帛','female','gentle','bun',['legs-tang-qun-pink-f','robe-tang-ru-ivory-f','back-tang-pibo','outer-tang-pibo-front','belt-tang-sash','shoes-tang-embroidered']),
      ('ming-f','明 · 青袄绛裙','female','clear','bun',['legs-ming-qun-burgundy-f','robe-ming-ao-teal-f','belt-ming-sash','shoes-ming-embroidered']),
      ('qing-f','清 · 旗装两把头','female','reserved','bun',['robe-qing-qizhuang-lavender-f','shoes-qing-embroidered','hat-qing-liangbatou']),
      ('rome-f','罗马 · 斯托拉披帛','female','gentle','long',['robe-rome-stola-ivory-f','back-rome-palla','outer-rome-palla-front','belt-rome-gold','neck-rome-bronze','shoes-rome-sandals'])]
    out=[{'id':key,'name':name,'body':body,'face_preset':face,'hair':hair,'iris_palette':'blue' if body=='female' else 'amber',
          'hair_palette':'chestnut' if key.startswith('rome') else 'ink','items':items}
         for key,name,body,face,hair,items in entries]
    (ROOT/'outfits.json').write_text(json.dumps(out,ensure_ascii=False,indent=2),encoding='utf-8')

def replace_asset(key,im,**changes):
    old=ASSETS[key]
    meta={k:v for k,v in old.items() if k not in ['slot','path','bbox']};meta.update(changes)
    return save_asset(key,im,old['slot'],**meta)

def build_clean_components(male,female):
    # Complete garments are drawn individually. In particular, a sleeve hidden
    # by a pibo and a skirt hidden by an Ao must never be guessed by cutout.
    im=load('clean-tang-robe')
    replace_asset('robe-tang-yuanling-purple-m',garment_from(im,1128,male))

    im=load('clean-tang-blouse');r,g,b,lum=colors(im)
    upper=region((450,275,810,610))
    sleeves=region((450,550,550,674))|region((705,550,810,674))
    # The complete white blouse, excluding the gray underpants and bare thighs.
    ivory=(r>=g*.96)&(r>=b*.9)&(g>r*.61)&(b>r*.53)&~((b>g*1.12)&(r>g*1.4))
    m=opaque(im)&(upper|sleeves)&ivory
    basegrey=cool(female)&region((500,550,755,750))
    close=np.abs(arr(im)[:,:,:3].astype(float)-arr(female)[:,:,:3]).sum(axis=2)<45
    m=fill_mask(dilate(m&~(basegrey&close),1)&opaque(im))
    replace_asset('robe-tang-ru-ivory-f',remove_skin_parts(im,m),tuck_under_skirt=True)

    im=load('clean-ming-jacket');r,g,b,lum=colors(im)
    main=((g>r*1.02)&(b>g*.65))|cool(im)|((r>160)&(g>r*.87)&(b>r*.65))
    m=opaque(im)&region((450,275,810,745))&main
    grey=cool(female)&region((500,550,755,750))
    close=np.abs(arr(im)[:,:,:3].astype(float)-arr(female)[:,:,:3]).sum(axis=2)<45
    m=fill_mask(dilate(m&~(grey&close),1)&opaque(im))
    trim=(r>160)&(g>r*.85)&(b>r*.6)
    trim&=dilate((g>r*1.025)&(b>g*.65),6)&region((515,450,741,720))
    lasts={}
    for x in range(520,736):
        ys=np.where(trim[450:720,max(0,x-2):x+3].any(axis=1))[0]+450
        if len(ys):lasts[x]=int(ys.max())+2
    protected=dilate(skin(female)&(region((430,390,548,680))|region((706,390,825,680))),7)
    for x in range(520,736):
        hem=int(np.interp(x,list(lasts),list(lasts.values())))
        m[hem+1:745,x]&=protected[hem+1:745,x]
    replace_asset('robe-ming-ao-teal-f',remove_skin_parts(im,m))

    for source,key in [('clean-tang-skirt','legs-tang-qun-pink-f'),('clean-ming-skirt','legs-ming-qun-burgundy-f')]:
        im=load(source);r,g,b,lum=colors(im)
        colored=(r>g*1.14)&(b>g*.98)&(r>b*.94)
        m=colored&region((430,480,830,1155))&opaque(im)
        m=fill_mask(dilate(clean_islands(m,20),2)&opaque(im))
        close=np.abs(arr(im)[:,:,:3].astype(float)-arr(female)[:,:,:3]).sum(axis=2)<70
        low_body=region((450,1080,810,1155))&dilate(skin(female),3)&close
        m=fill_mask(m&~low_body)&~dilate(HAND_MASK,1)&~source_limb_skin(im)
        skirt=select(im,m);box=skirt.getbbox();waist=box[1]+9
        left,right=waist_bounds(skirt,waist)
        replace_asset(key,skirt,over_shoes=True,waist_y=waist,waist_span=right-left+1)

    im=load('clean-qing-coat');r,g,b,lum=colors(im)
    frame=polygon([(573,292),(683,292),(720,327),(723,505),(741,852),(514,852),(533,505),(534,327)])
    stone=(r>b*.49)&(r<b*1.24)&(g>b*.58)
    coatmask=fill_mask(dilate(stone&frame&opaque(im),2)&frame&opaque(im))
    coatmask&=~(region((582,275,675,343))&(b>r*1.65)&(b>g*1.3))
    replace_asset('outer-qing-bugua-m',remove_skin_parts(im,coatmask))

    im=load('clean-rome-stola');r,g,b,lum=colors(im)
    ivory=(r>=g*.99)&(r>=b*.88)&(g>r*.69)&(lum>85)
    frame=region((460,290,800,1135))
    m=fill_mask(dilate(ivory&frame&opaque(im),2)&opaque(im))&frame
    dist=np.abs(arr(im)[:,:,:3].astype(float)-arr(female)[:,:,:3]).sum(axis=2)
    arms=source_limb_skin(im)
    throat=polygon([(587,286),(671,286),(682,333),(662,351),(597,351),(579,333)])&skin(im)
    low=source_limb_skin(im,True)
    m=fill_mask(m&~low)&~(arms|throat|source_neck_skin(im))
    replace_asset('robe-rome-stola-ivory-f',select(im,m))
    patch=source_neck_skin(im)&region((530,290,725,393))
    select(im,patch).save(ROOT/'bodies'/'female-roman-skin.png')
    ASSETS['robe-rome-toga-purple-m']['body_overlay']='bodies/male-roman-skin.png'
    ASSETS['robe-rome-stola-ivory-f']['body_overlay']='bodies/female-roman-skin.png'

def build_ming():
    im=load('robe-ming')
    robe=remove_skin_parts(im,region((390,283,865,1124))&opaque(im))
    robe=select(robe,~source_limb_skin(im,True))
    save_asset('robe-ming-bufu-red-m',robe,'robe')

def apply_ease_updates(male):
    """User-reviewed correction: loose robe structure; preserve native body anchors."""
    names=['clean-tang-robe-ease-v3','robe-ming-ease-v3',
           'robe-qing-blue-ease-v2','clean-qing-coat-ease-v2']
    if not all((SRC/(name+'.png')).exists() for name in names):return

    def cloth(im,hem):
        m=opaque(im)&region((300,275,955,hem))
        # Only the original palm plate is authoritative. Limit additional skin
        # detection to actual palms so scarlet silk highlights remain intact.
        r,g,b,lum=colors(im)
        palms=region((450,650,534,757))|region((721,650,805,757))
        warm=(r>120)&(r>g*1.08)&(r>b*1.05)&(g>b*.95)&(g>r*.57)&(b>r*.52)&palms&opaque(im)
        m&=~(HAND_MASK|dilate(fill_mask(warm),2)|source_neck_skin(im)|source_limb_skin(im,True))
        labels,n=ndi.label(m,structure=np.ones((3,3)));counts=np.bincount(labels.ravel());counts[0]=0
        return select(im,labels==counts.argmax())

    for source,key,hem,span in [
        (names[0],'robe-tang-yuanling-purple-m',1128,240),
        (names[1],'robe-ming-bufu-red-m',1120,242)]:
        replace_asset(key,cloth(load(source),hem),belt_span=span,cut_revision='loose-v2')

    blue=load(names[2]);r,g,b,lum=colors(blue)
    cuffs=region((438,598,542,666))|region((713,598,817,666))
    cm=cuffs&opaque(blue)&(np.max(arr(blue)[:,:,:3],axis=2)<145)&(lum<125)
    cm=fill_mask(dilate(cm,1)&cuffs&opaque(blue))&~HAND_MASK
    replace_asset('outer-qing-horsehoof-cuffs',select(blue,cm))
    cloth_pixels=(b>r*1.35)&(b>g*1.2)&(lum>85)&opaque(blue)&(region((430,540,550,607))|region((705,540,825,607)))
    indices=ndi.distance_transform_edt(~cloth_pixels,return_distances=False,return_indices=True)
    repaired=np.array(blue);fill=cm&(lum>35);repaired[fill]=repaired[indices[0][fill],indices[1][fill]]
    replace_asset('robe-qing-blue-m',cloth(Image.fromarray(repaired),1150),belt_span=235,cut_revision='loose-v2')

    im=load(names[3])
    outline=[(578,299),(677,299),(752,326),(725,410),(738,550),
             (762,700),(815,907),(627,922),(440,907),(493,700),
             (517,550),(530,410),(503,326)]
    m=polygon(outline)&opaque(im)&~(HAND_MASK|source_neck_skin(im))
    # Exclude the stand collar belonging to the independent blue inner robe.
    r,g,b,lum=colors(im)
    m&=~(region((573,275,682,323))&(b>r*1.45)&(b>g*1.2))
    replace_asset('outer-qing-bugua-m',select(im,m),cut_revision='loose-v2')

def write_catalog():
    data={'version':2,'canvas':[W,H],
      'order':['back','body','eyes','nose','mouth','brows','legs','shoes','robe','outer','belt','neck','hair','hat','hand'],
      'assets':ASSETS,'bodies':{'male':'bodies/male.png','female':'bodies/female.png'},
      'anchors':{'axis_x':627.5,'skull_top':64,'chin_y':267,'eyes_y':181,'brows_y':150,
                 'neck_y':300,'waist_y':550,'wrists_y':650,'crotch_y':663,'soles_y':1214},
      'body_overlays':{'roman':{'male':'bodies/male-roman-skin.png','female':'bodies/female-roman-skin.png'}}}
    (ROOT/'catalog.json').write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')
    (SRC/'registration.json').write_text(json.dumps(SOURCE_REGISTRATION,indent=2),encoding='utf-8')
    print(f'Built {len(ASSETS)} real image layers on {W}x{H} common canvas.')

def main():
    male,female=build_bodies();build_faces();build_hair(male,female);build_ming();build_outfits(male,female);build_clean_components(male,female);apply_ease_updates(male);write_catalog();outfit_config()

if __name__=='__main__':main()
