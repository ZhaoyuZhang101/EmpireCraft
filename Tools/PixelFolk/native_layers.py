"""Native paper-doll compositor, recoloring, previews, atlas and local editor.

All registration is in native source pixels. Only contact-sheet previews scale.
"""
from pathlib import Path
from functools import lru_cache
from collections import OrderedDict
import argparse, base64, io, json, math
import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT=Path(__file__).resolve().parent

def read(name):return json.loads((ROOT/name).read_text(encoding='utf-8'))

def hexrgb(c):return np.array(tuple(bytes.fromhex(c.lstrip('#'))),dtype=float)

class PaperDoll:
    def __init__(self):
        self.catalog=read('catalog.json');self.options=read('appearance_presets.json')
        self.size=tuple(self.catalog['canvas']);self.cache={}
    def image(self,key):
        if key not in self.cache:
            rec=self.catalog['assets'][key];box=tuple(rec['bbox'])
            with Image.open(ROOT/rec['path']) as im:crop=im.convert('RGBA').crop(box)
            self.cache[key]=(crop,box)
        im,box=self.cache[key];return im.copy(),box
    def palette(self,kind,key):
        if key.startswith('#'):
            c=hexrgb(key)
            colors=[c*.18+[15,12,24],c*.42+[25,23,35],c*.7+[45,42,58],c*.55+[110,105,120]] if kind=='hair' else [c*.25+[15,12,28],c*.75+[20,18,28],c*.5+[125,120,135]]
            return ['#'+''.join(f'{int(v):02x}' for v in np.clip(row,0,255)) for row in colors]
        return next(p['ramp'] for p in self.options[kind+'_palettes'] if p['id']==key)
    def tint(self,im,ramp,role,mask=None):
        a=np.array(im);rgb=a[:,:,:3].astype(float)
        v=rgb[:,:,0]
        if role=='iris':
            v=np.asarray(mask)[:,:,0].astype(float)
            t=np.clip((v-45)/170,0,1)
        elif role=='brows':t=np.clip(v/255*.55,0,1)
        else:t=np.clip((v-20)/220,0,1)
        colors=np.array([hexrgb(c) for c in ramp]);pos=t*(len(colors)-1)
        lo=np.floor(pos).astype(int);hi=np.minimum(lo+1,len(colors)-1);f=(pos-lo)[:,:,None]
        out=colors[lo]*(1-f)+colors[hi]*f
        if role=='hair':
            dark=v<34;out[dark]=colors[0]
            bright=v>235;out[bright]=out[bright]*.65+240*.35
        if mask is not None:
            m=np.asarray(mask)[:,:,3]>0;rgb[m]=out[m];a[:,:,:3]=np.clip(rgb,0,255).astype('uint8')
        else:a[:,:,:3]=np.clip(out,0,255).astype('uint8')
        return Image.fromarray(a)
    def compose(self,look):
        face=next(p for p in self.options['face_presets'] if p['id']==look.get('face_preset','clear'))
        anchors=self.catalog.get('anchors',{})
        axis=anchors.get('axis_x',627.5)
        belt_center=anchors.get('belt_y',550)
        foot_bounds=anchors.get('foot_bounds',[500,760])
        keys=list(look.get('items',[]))
        body_id=look.get('body','male')
        if body_id=='female' and face.get('body_variant'):
            body_id=face['body_variant']
        if self.options.get('ages'):
            years=look.get('age_years',0)
            thresholds=self.options['age_thresholds']
            inferred='elder' if years>=thresholds['elder'] else 'middle' if years>=thresholds['middle'] else 'adult'
            age=look.get('age',inferred)
            age_sex='female' if look.get('body')=='female' else 'male'
            if age!='adult':
                keys.append(f'age-{age_sex}-{age}')
            for field in ('beard','mark','makeup'):
                value=look.get(field,'none')
                if value!='none':
                    keys.append(f'{field}-common-{value}')
        if look.get('body','male') not in ('asante','female'):
            keys+=['nose-common-small']
        keys+=['eyes-common-'+look.get('eyes',face['eyes']),
               'mouth-common-'+look.get('mouth',face['mouth']),
               'brows-common-'+look.get('brows',face['brows'])]
        hair=look.get('hair','short')
        if hair:
            hair_key='hair-common-'+hair
            keys.append(hair_key)
            back=self.catalog['assets'].get(hair_key,{}).get('back_layer')
            if back:
                keys.append(back)
            elif hair=='long':
                keys.append('back-common-long-hair')
        # Render only supplied real assets; a typo is a build failure.
        for key in keys:
            if key not in self.catalog['assets']:raise KeyError(f'Missing asset: {key}')
        covered={part for key in keys for part in self.catalog['assets'][key].get('covers_attachments',[])}
        keys=[part for key in keys for part in (key,self.catalog['assets'][key].get('attached_layer'))
              if part and part not in covered]
        keys=[k for k in keys if not self.catalog['assets'][k].get('requires_hat') or self.catalog['assets'][k]['requires_hat'] in keys]
        hatmode=next((self.catalog['assets'][k].get('hair_mode') for k in keys
                      if self.catalog['assets'][k]['slot']=='hat'),None)
        if hatmode and hatmode!='crown':
            keys=[k for k in keys if not self.catalog['assets'][k].get('hat_incompatible')]
        if hatmode=='covered':
            keys=[('hair-common-short' if self.catalog['assets'][k]['slot']=='hair' else k) for k in keys
                  if not(self.catalog['assets'][k]['slot']=='back' and self.catalog['assets'][k].get('palette_role')=='hair')]
        waist=next((self.catalog['assets'][k].get('belt_anchor_y',belt_center) for k in keys
                    if self.catalog['assets'][k]['slot']=='robe'),belt_center)
        waistspan=next((self.catalog['assets'][k].get('belt_span') for k in keys
                      if self.catalog['assets'][k]['slot']=='robe'),None)
        skirtkey=next((k for k in keys if self.catalog['assets'][k].get('over_shoes')
                       and self.catalog['assets'][k].get('waist_y') is not None),None)
        tuck=any(self.catalog['assets'][k].get('tuck_under_skirt') for k in keys)
        if skirtkey and tuck:
            skirtrec=self.catalog['assets'][skirtkey];waist=skirtrec['waist_y'];waistspan=skirtrec.get('waist_span',waistspan)
        roman=any(k.startswith('robe-rome-') for k in keys)
        body_overlay=next((self.catalog['assets'][k].get('body_overlay') for k in keys
                          if self.catalog['assets'][k]['slot']=='robe'),None)
        feetcut=next((self.catalog['assets'][k].get('hide_feet_y') for k in keys
                      if self.catalog['assets'][k]['slot']=='shoes'),None)
        out=Image.new('RGBA',self.size)
        body=Image.open(ROOT/self.catalog['bodies'][body_id]).convert('RGBA')
        arm_covers=[self.catalog['assets'][k]['body_arms_clip'] for k in keys
                    if self.catalog['assets'][k].get('body_arms_clip')]
        if arm_covers:
            top,bottom,left,right=max(arm_covers,key=lambda clip:clip[1])
            draw=ImageDraw.Draw(body)
            draw.rectangle((0,top,left,bottom),fill=(0,0,0,0))
            draw.rectangle((right,top,self.size[0]-1,bottom),fill=(0,0,0,0))
        legs_cover=next((self.catalog['assets'][k] for k in keys
                         if self.catalog['assets'][k].get('hide_legs_from')),None)
        if legs_cover:
            ImageDraw.Draw(body).rectangle((foot_bounds[0],legs_cover['hide_legs_from'],
                                            foot_bounds[1],legs_cover['hide_legs_to']-1),fill=(0,0,0,0))
        if feetcut:
            body=body.copy();ImageDraw.Draw(body).rectangle((foot_bounds[0],feetcut,foot_bounds[1],self.size[1]-1),fill=(0,0,0,0))
        parts=[('body',None,None)]+[(self.catalog['assets'][k]['slot'],i,k) for i,k in enumerate(keys)]
        order=self.catalog['order']
        parts.sort(key=lambda p:order.index('shoes')+.5 if p[2] and self.catalog['assets'][p[2]].get('over_shoes') else order.index(p[0]))
        for slot,_,key in parts:
            if look.get('_front_coverage') and slot=='back':continue
            if slot=='body':
                if look.get('_no_body'):continue
                out.alpha_composite(body)
                if body_overlay:
                    patch=Image.open(ROOT/body_overlay).convert('RGBA')
                    out.alpha_composite(patch)
                continue
            rec=self.catalog['assets'][key];im,box=self.image(key)
            role=rec.get('palette_role')
            if role:
                color=look.get('hair_palette','ink')
                if role=='brows' and look.get('brow_palette','follow_hair')!='follow_hair':color=look['brow_palette']
                if role=='beard' and look.get('beard_palette','follow_hair')!='follow_hair':color=look['beard_palette']
                im=self.tint(im,self.palette('hair',color),role)
            if slot=='eyes':
                with Image.open(ROOT/rec['iris_mask']) as mm:mask=mm.convert('RGBA').crop(box)
                im=self.tint(im,self.palette('iris',look.get('iris_palette','amber')),'iris',mask)
            if rec.get('fabric_mask') and look.get('fabric_palette','original')!='original':
                palette=next(p for p in self.options['fabric_palettes'] if p['id']==look['fabric_palette'])
                with Image.open(ROOT/rec['fabric_mask']) as mask_file:
                    mask=np.asarray(mask_file.convert('RGBA').crop(box))[:,:,3]>0
                pixels=np.array(im)
                value=np.round(pixels[:,:,:3].astype(float)@[.24,.52,.24])
                pixels[mask,:3]=np.clip(value[mask,None]*np.array(palette['factor']),0,255).astype(np.uint8)
                im=Image.fromarray(pixels)
            if rec.get('tuck_under_skirt') and skirtkey:
                sk,sb=self.image(skirtkey);mask=Image.new('L',im.size)
                mask.paste(sk.getchannel('A'),(sb[0]-box[0],sb[1]-box[1]))
                a=np.array(im);cover=np.asarray(mask)>0;yy=np.indices(a.shape[:2])[0]+box[1]
                a[cover&(yy>=self.catalog['assets'][skirtkey]['waist_y'])]=0;im=Image.fromarray(a)
            if hatmode=='covered' and role=='hair':
                if slot=='back':continue
                a=np.array(im);yy,xx=np.indices(a.shape[:2]);xx+=box[0];yy+=box[1]
                # The hat covers the crown. Preserve a fitted front fringe
                # and natural hairline below its brim, rather than shaving a
                # rectangular bald strip through the whole forehead.
                fit=np.asarray(body.getchannel('A').crop(box))>0
                keep=(yy<=anchors.get('hair_bottom',277))&fit;a[~keep]=0;im=Image.fromarray(a)
            elif hatmode=='liangbatou' and role=='hair':
                a=np.array(im);a[np.indices(a.shape[:2])[0]+box[1]<anchors.get('liangbatou_start',88)]=0;im=Image.fromarray(a)
            x=box[0]
            if slot=='belt' and waistspan and rec.get('width_span'):
                scale=waistspan/rec['width_span']
                im=im.resize((max(1,round(im.width*scale)),im.height),Image.Resampling.NEAREST)
                x=round(axis+(box[0]-axis)*scale)
            out.alpha_composite(im,(x,box[1]+(waist-belt_center if slot=='belt' else 0)))
        return out

def font(n):
    for path in ['C:/Windows/Fonts/msyh.ttc','C:/Windows/Fonts/arial.ttf']:
        if Path(path).exists():return ImageFont.truetype(path,n)
    return ImageFont.load_default()

def make_preview(engine,looks,path,cols=4,face=False):
    if not looks:return
    if face:
        crop=tuple(engine.catalog.get('face_preview_crop',[475,10,785,315]))
        cw,ch=crop[2]-crop[0],crop[3]-crop[1]
    else:
        crop=tuple(engine.catalog.get('full_preview_crop',[300,0,955,1254]))
        ch=626
        cw=round(ch*(crop[2]-crop[0])/(crop[3]-crop[1]))
    pad=16;label=52;header=48;rows=math.ceil(len(looks)/cols)
    sheet=Image.new('RGB',(pad+cols*(cw+pad),header+rows*(ch+label+pad)),'#292935')
    d=ImageDraw.Draw(sheet);d.text((pad,12),'PixelFolk · 独立图层真实合成',font=font(22),fill='#e8d9d8')
    for i,look in enumerate(looks):
        x=pad+(i%cols)*(cw+pad);y=header+(i//cols)*(ch+label+pad)
        im=engine.compose(look)
        thumb=im.crop(crop).resize((cw,ch),Image.Resampling.NEAREST)
        d.rectangle((x,y,x+cw-1,y+ch-1),fill='#777681');sheet.paste(thumb,(x,y),thumb)
        d.text((x+cw/2,y+ch+7),look.get('name',look.get('id','')),font=font(18),anchor='mt',fill='#e9dce2')
        if look.get('subtitle'):d.text((x+cw/2,y+ch+30),look['subtitle'],font=font(13),anchor='mt',fill='#b8b2c4')
    sheet.save(path)

def previews(config=None):
    engine=PaperDoll();looks=json.loads(Path(config).read_text(encoding='utf-8')) if config else read('outfits.json');out=ROOT/'composed';out.mkdir(exist_ok=True)
    for look in looks:engine.compose(look).save(out/(look['id']+'.png'))
    make_preview(engine,looks,ROOT/'preview_outfits.png')
    facial=[]
    for p in engine.options['face_presets']:
        facial.append({'name':p['name'],'body':'female','face_preset':p['id'],'hair':'short','hair_palette':'navy','iris_palette':'blue'})
    for p in engine.options['iris_palettes']:
        facial.append({'name':'瞳色 · '+p['name'],'body':'female','hair':'long','iris_palette':p['id'],'hair_palette':'ink'})
    for p in engine.options['eyebrows']:
        facial.append({'name':'眉形 · '+p['name'],'body':'male','hair':'tied','brows':p['id'],'iris_palette':'amber'})
    make_preview(engine,facial,ROOT/'preview_faces.png',cols=4,face=True)
    hairs=[]
    for i,hair in enumerate(['short','tied','bun','long']):
        for color in ['ink','chestnut','navy','violet','silver','platinum']:
            hairs.append({'name':{'short':'男短发','tied':'男束发','bun':'女发髻','long':'女长发'}[hair]+' · '+
                          next(p['name'] for p in engine.options['hair_palettes'] if p['id']==color),
                          'body':'male' if i<2 else 'female','face_preset':'clear' if i<2 else 'gentle',
                          'hair':hair,'hair_palette':color,'iris_palette':'violet'})
    make_preview(engine,hairs,ROOT/'preview_hair.png',cols=6,face=True)
    if (ROOT/'mixes.json').exists():
        mixes=read('mixes.json');make_preview(engine,mixes,ROOT/'preview_mixes.png')
        for look in mixes:engine.compose(look).save(out/(look['id']+'.png'))
    parts_preview(engine)
    print(f'Composed {len(looks)} outfits, {len(facial)} face/iris/brow examples, {len(hairs)} hairstyle/color examples.')

def parts_preview(engine):
    entries=list(engine.catalog['assets'].items());cols=8;cw,ch,pad=166,205,12;rows=math.ceil(len(entries)/cols)
    out=Image.new('RGB',(pad+cols*(cw+pad),48+rows*(ch+pad)),'#292935');d=ImageDraw.Draw(out)
    d.text((pad,12),'PixelFolk · 实际独立透明图层',font=font(22),fill='#eadfe8')
    for i,(key,rec) in enumerate(entries):
        im,box=engine.image(key)
        if rec.get('palette_role'):im=engine.tint(im,engine.palette('hair','ink'),rec['palette_role'])
        im.thumbnail((cw-12,ch-44),Image.Resampling.NEAREST);x=pad+i%cols*(cw+pad);y=48+i//cols*(ch+pad)
        d.rectangle((x,y,x+cw-1,y+ch-1),fill='#777681')
        out.paste(im,(x+(cw-im.width)//2,y+8+(ch-44-im.height)//2),im)
        name=rec.get('name',key.replace('common-',''))
        d.text((x+cw/2,y+ch-29),name[:23],font=font(11),anchor='mt',fill='#f2e8f0')
    out.save(ROOT/'preview_parts.png')

def pack():
    cat=read('catalog.json');out=ROOT/'packed';out.mkdir(exist_ok=True)
    records=[]
    for key,rec in cat['assets'].items():
        im=Image.open(ROOT/rec['path']).convert('RGBA');box=tuple(rec['bbox'])
        records.append((key,im.crop(box),box,rec))
        if rec.get('iris_mask'):
            mm=Image.open(ROOT/rec['iris_mask']).convert('RGBA');mb=mm.getbbox()
            records.append(('$iris-'+key,mm.crop(mb),mb,{'slot':'mask','path':rec['iris_mask']}))
        if rec.get('fabric_mask'):
            mm=Image.open(ROOT/rec['fabric_mask']).convert('RGBA');mb=mm.getbbox()
            records.append(('$fabric-'+key,mm.crop(mb),mb,{'slot':'mask','path':rec['fabric_mask']}))
    for sex,path in cat['bodies'].items():
        im=Image.open(ROOT/path).convert('RGBA');box=im.getbbox();records.append(('body-'+sex,im.crop(box),box,{'slot':'body','path':path}))
    for sex,path in cat.get('body_overlays',{}).get('roman',{}).items():
        im=Image.open(ROOT/path).convert('RGBA');box=im.getbbox();records.append(('body-overlay-roman-'+sex,im.crop(box),box,{'slot':'body-overlay','path':path}))
    paths={rec['body_overlay'] for rec in cat['assets'].values() if rec.get('body_overlay')}
    packed_paths={rec['path'] for _,_,_,rec in records}
    for path in sorted(paths-packed_paths):
        im=Image.open(ROOT/path).convert('RGBA');box=im.getbbox()
        records.append(('$body-'+Path(path).stem,im.crop(box),box,{'slot':'body-overlay','path':path}))
    records.sort(key=lambda r:max(r[1].size),reverse=True)
    pages=[];assetmap={};pad=3;side=2048
    for key,im,box,rec in records:
        w,h=im.size;rw,rh=w+2*pad,h+2*pad;best=None
        for pi,page in enumerate(pages):
            for fi,(x,y,fw,fh) in enumerate(page['free']):
                if rw<=fw and rh<=fh:
                    score=(min(fw-rw,fh-rh),max(fw-rw,fh-rh))
                    if best is None or score<best[0]:best=(score,pi,fi)
        if best is None:
            pages.append({'im':Image.new('RGBA',(side,side)),'free':[(0,0,side,side)],'right':0,'bottom':0})
            best=((0,0),len(pages)-1,0)
        _,pi,fi=best;page=pages[pi];x,y,fw,fh=page['free'].pop(fi)
        page['im'].paste(im,(x+pad,y+pad))
        if fw>rw:page['free'].append((x+rw,y,fw-rw,rh))
        if fh>rh:page['free'].append((x,y+rh,fw,fh-rh))
        page['right']=max(page['right'],x+rw);page['bottom']=max(page['bottom'],y+rh)
        assetmap[key]={'page':pi,'rect':[x+pad,y+pad,w,h],'offset':[box[0],box[1]],'slot':rec['slot'],'source_path':rec['path']}
    descriptions=[]
    for i,page in enumerate(pages):
        pw=2**math.ceil(math.log2(page['right']));ph=2**math.ceil(math.log2(page['bottom']))
        path=f'atlas-{i}.png';page['im'].crop((0,0,pw,ph)).save(out/path)
        descriptions.append({'path':path,'size':[pw,ph],'rgba32_bytes':pw*ph*4})
    manifest={'version':2,'canvas':cat['canvas'],'pages':descriptions,'assets':assetmap,
              'rgba32_bytes':sum(p['rgba32_bytes'] for p in descriptions),
              'untrimmed_rgba32_bytes':len(records)*cat['canvas'][0]*cat['canvas'][1]*4}
    # Every item must reconstruct bit-for-bit from atlas crop+offset.
    for key,im,box,rec in records:
        meta=assetmap[key];x,y,w,h=meta['rect'];restored=pages[meta['page']]['im'].crop((x,y,x+w,y+h))
        assert restored.tobytes()==im.tobytes(),f'Atlas pixel mismatch: {key}'
    (out/'atlas.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2),encoding='utf-8')
    print(f'Packed {len(records)} sprites/masks into {len(pages)} atlases: {manifest["rgba32_bytes"]/1048576:.2f} MiB RGBA32 (no CPU copies/mips).')

def encode_png(im):
    b=io.BytesIO();im.save(b,format='PNG');return 'data:image/png;base64,'+base64.b64encode(b.getvalue()).decode()

def editor():
    engine=PaperDoll();cat=engine.catalog;assets={}
    for key,rec in cat['assets'].items():
        im,box=engine.image(key);entry={**rec,'offset':[box[0],box[1]],'image':encode_png(im)}
        if rec.get('iris_mask'):
            with Image.open(ROOT/rec['iris_mask']) as m:entry['mask']=encode_png(m.convert('RGBA').crop(box))
        if rec.get('fabric_mask'):
            with Image.open(ROOT/rec['fabric_mask']) as m:entry['fabric']=encode_png(m.convert('RGBA').crop(box))
        assets[key]=entry
    bodies={}
    for sex,path in cat['bodies'].items():
        im=Image.open(ROOT/path).convert('RGBA');box=im.getbbox();bodies[sex]={'image':encode_png(im.crop(box)),'offset':[box[0],box[1]]}
    payload={'canvas':cat['canvas'],'order':cat['order'],'assets':assets,'bodies':bodies,
             'anchors':cat.get('anchors',{}),'face_crop':cat.get('avatar_crop',cat.get('face_preview_crop',[465,0,795,330])),
             'full_crop':cat.get('full_preview_crop',[300,0,955,1254]),
             'options':engine.options,'outfits':read('outfits.json')+(read('mixes.json') if (ROOT/'mixes.json').exists() else [])}
    payload['overlays']={}
    for rec in cat['assets'].values():
        if rec.get('body_overlay'):
            path=rec['body_overlay'];im=Image.open(ROOT/path).convert('RGBA');box=im.getbbox()
            payload['overlays'][path]={'image':encode_png(im.crop(box)),'offset':[box[0],box[1]]}
    template=(ROOT/'editor_template.html').read_text(encoding='utf-8')
    (ROOT/'wardrobe.html').write_text(template.replace('/*__DATA__*/',json.dumps(payload,ensure_ascii=False)),encoding='utf-8')
    print('Wrote self-contained wardrobe.html with real image layers.')

def main():
    p=argparse.ArgumentParser();p.add_argument('command',choices=['compose','pack','editor','all']);a=p.parse_args()
    if a.command in ['compose','all']:previews()
    if a.command in ['pack','all']:pack()
    if a.command in ['editor','all']:editor()

if __name__=='__main__':main()
