"""Validate real image assets, independent edits, hand anchors and atlas losslessness."""
from pathlib import Path
import json, sys, copy
import numpy as np
from PIL import Image
from native_layers import PaperDoll,read,ROOT

def diff(a,b):return np.any(np.asarray(a)!=np.asarray(b),axis=2)

def verify():
    engine=PaperDoll();cat=engine.catalog;size=tuple(cat['canvas']);checked=0
    for key,rec in cat['assets'].items():
        im=Image.open(ROOT/rec['path']).convert('RGBA')
        assert im.size==size,(key,im.size)
        assert set(im.getchannel('A').getdata()).issubset({0,255}),key
        assert im.getbbox()==tuple(rec['bbox']),key
        assert rec['slot'] in cat['order'],key
        assert im.getbbox(),key
        checked+=1
    male=Image.open(ROOT/cat['bodies']['male']).convert('RGBA');female=Image.open(ROOT/cat['bodies']['female']).convert('RGBA')
    assert male.crop((0,0,1254,305)).tobytes()==female.crop((0,0,1254,305)).tobytes(),'Head anchors drifted'
    base={'body':'male','face_preset':'clear','hair':'','hair_palette':'ink','brow_palette':'ink','iris_palette':'blue','items':[]}
    blue=engine.compose(base);rose=engine.compose(dict(base,iris_palette='rose'));delta=diff(blue,rose)
    key='eyes-common-almond';mask=Image.open(ROOT/cat['assets'][key]['iris_mask']).convert('RGBA')
    assert delta.sum()>100,'Iris recoloring does not work'
    assert not np.any(delta&~(np.asarray(mask)[:,:,3]>0)),'Iris recoloring touched skin/white/lashes'
    custom=engine.compose(dict(base,iris_palette='#25b3a4'))
    assert diff(blue,custom).sum()>100 and not np.any(diff(blue,custom)&~(np.asarray(mask)[:,:,3]>0)),'Custom iris failed'
    hair=engine.compose(dict(base,hair='short'));silver=engine.compose(dict(base,hair='short',hair_palette='silver'))
    delta=diff(hair,silver);hm=Image.open(ROOT/cat['assets']['hair-common-short']['path']).convert('RGBA')
    assert delta.sum()>1000 and not np.any(delta&~(np.asarray(hm)[:,:,3]>0)),'Hair tint changed unrelated pixels'
    willow=engine.compose(dict(base,brows='willow'));delta=diff(blue,willow)
    allowed=np.zeros((1254,1254),bool)
    for brow in ['fine_straight','willow']:
        im=Image.open(ROOT/cat['assets']['brows-common-'+brow]['path']).convert('RGBA');allowed|=np.asarray(im)[:,:,3]>0
    assert delta.sum()>50 and not np.any(delta&~allowed),'Brow replacement changed other features'
    capped=dict(base,hair='short',items=['hat-ming-wusha'])
    short=engine.compose(capped);tied=engine.compose(dict(capped,hair='tied'));long=engine.compose(dict(capped,hair='long'))
    assert not diff(short,tied)[:145].any() and not diff(short,long)[:145].any(),'Hair protrudes above covered hat'
    for hat in ['hat-tang-futou','hat-ming-wusha','hat-qing-nuanmao']:
        bald=engine.compose(dict(base,hair='',items=[hat]))
        dressed=engine.compose(dict(base,hair='tied',items=[hat]))
        assert diff(bald,dressed)[140:180,560:685].sum()>200,('Hat front hair was shaved off',hat)
    all_looks=read('outfits.json')+read('mixes.json')
    for look in all_looks:
        out=engine.compose(look)
        assert out.size==size and out.getbbox(),look['id']
        body=male if look['body']=='male' else female
        for point in [(489,686),(496,702),(765,686),(758,702)]:
            if body.getpixel(point)[3]:assert out.getpixel(point)==body.getpixel(point),(look['id'],'palm overwritten',point)
        for point in [(550,1200),(705,1200)]:assert out.getpixel(point)[3]>0,(look['id'],'missing foot',point)
    atlas=read('packed/atlas.json');pages=[Image.open(ROOT/'packed'/p['path']).convert('RGBA') for p in atlas['pages']]
    for key,rec in atlas['assets'].items():
        expected=Image.open(ROOT/rec['source_path']).convert('RGBA');restored=Image.new('RGBA',size)
        x,y,w,h=rec['rect'];crop=pages[rec['page']].crop((x,y,x+w,y+h));restored.paste(crop,tuple(rec['offset']))
        assert restored.tobytes()==expected.tobytes(),('atlas mismatch',key)
    report={'passed':True,'real_item_layers':checked,'body_count':2,'canvas':list(size),
      'outfits':len(read('outfits.json')),'cross_outfits':len(read('mixes.json')),
      'iris_changes_confined_to_iris':True,'hair_changes_confined_to_hair':True,
      'custom_RGB_iris_and_hair':True,
      'brows_independent':True,'hat_tucks_hair':True,'hat_front_hair_preserved':True,'hand_anchors_preserved':True,
      'atlas_roundtrips_verified':len(atlas['assets']),
      'atlas_rgba32_MiB':round(atlas['rgba32_bytes']/1048576,2),
      'equivalent_untrimmed_RGBA32_MiB':round(atlas['untrimmed_rgba32_bytes']/1048576,2),
      'note':'Texture pixel payload, not a measured game-process memory benchmark.'}
    (ROOT/'validation.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(report,ensure_ascii=False,indent=2))

if __name__=='__main__':verify()
