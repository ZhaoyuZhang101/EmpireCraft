"""Verify the adult wardrobe's atlas, equipment and real browser export."""

import json
import re
import subprocess
import tempfile

import numpy as np
from PIL import Image

from build_layers import ROOT, SIZE, render
from appearance_policy import dye_quote, eligible_outfits, natural_hair


def verify_assets():
    render.ROOT=ROOT
    engine=render.PaperDoll()
    outfits=render.read('outfits.json')
    accessories=render.read('accessory_stats.json')['items']
    atlas=render.read('packed/atlas.json')
    variants=render.read('mixes.json')
    for item, bonuses in accessories.items():
        assert engine.catalog['assets'][item]['bonuses']==bonuses, item
    assert {o['id'] for o in outfits}=={
        'ming-m','tang-m','qing-m','rome-m','tang-f','ming-f','qing-f','rome-f',
        'ming-emperor','pope-m','mongol-m','abbasid-m','viking-m','asante-m',
        'ming-dao','ming-casual','ming-dachang',
        'ming-army','modern-uniform','modern-suit','modern-casual','modern-female',
        'modern-floral','modern-pleated','modern-evening',
    }
    with_pages=[Image.open(ROOT/'packed'/page['path']).convert('RGBA') for page in atlas['pages']]
    for key, rec in atlas['assets'].items():
        x,y,w,h=rec['rect']
        sprite=with_pages[rec['page']].crop((x,y,x+w,y+h))
        frame=Image.new('RGBA',SIZE)
        frame.paste(sprite,rec['offset'])
        expected=Image.open(ROOT/rec['source_path']).convert('RGBA')
        assert np.array_equal(frame,expected), key
    for look in outfits+variants:
        sprite=engine.compose(look)
        assert sprite.size==SIZE and sprite.getbbox(), look['id']
    blouse_mix=next(look for look in outfits if look['id']=='modern-pleated')
    blouse_mix=dict(blouse_mix,items=['robe-modern-bow-blouse-f','legs-ming-xunshang-m'])
    belted=dict(blouse_mix,items=blouse_mix['items']+['belt-rome-gold'])
    waist=(410,550,614,615)
    assert not np.array_equal(engine.compose(blouse_mix).crop(waist),engine.compose(belted).crop(waist))
    blends={look['id']:look for look in variants}
    skirt=np.asarray(engine.compose(blends['mix-mamian-blouse']))[577:760,467:557].astype(np.int16)
    assert np.all(skirt[:,:,3]==255) and np.all(skirt[:,:,0]>skirt[:,:,1]*1.38), 'Visible undershirt below the waistband'
    sleeve_key='robe-modern-evening-sleeves'
    sleeve,box=engine.image(sleeve_key)
    cardigan,coat_box=engine.image('outer-modern-cardigan')
    sleeve_frame=Image.new('RGBA',SIZE)
    sleeve_frame.paste(sleeve,box[:2])
    coat_frame=Image.new('RGBA',SIZE)
    coat_frame.paste(cardigan,coat_box[:2])
    sleeve_pixels=np.asarray(sleeve_frame)
    exposed=(sleeve_pixels[:,:,3]>0)&(np.asarray(coat_frame)[:,:,3]==0)
    assert exposed.sum()>50, 'Expected some cap sleeve to extend beyond the cardigan'
    standalone=next(look for look in outfits if look['id']=='modern-evening')
    assert np.array_equal(np.asarray(engine.compose(standalone))[exposed],sleeve_pixels[exposed])
    covered=np.asarray(engine.compose(blends['mix-evening-cardigan']))
    assert not np.all(covered[exposed]==sleeve_pixels[exposed],axis=1).any(), 'Cap sleeve pixels escape the cardigan'
    casual=next(look for look in outfits if look['id']=='ming-casual')
    original=np.asarray(engine.compose(casual))
    dyed=np.asarray(engine.compose(dict(casual,fabric_palette='indigo')))
    deltas=np.any(original!=dyed,axis=2)
    key='robe-ming-casual-m'
    mask=np.array(Image.open(ROOT/engine.catalog['assets'][key]['fabric_mask']))[:,:,3]>0
    assert deltas.sum()>5000 and not np.any(deltas&~mask)
    # Near the shoulder crest, almost all opaque robe pixels should change
    # color. The former horizontal mask started below this region.
    robe=np.array(Image.open(ROOT/engine.catalog['assets'][key]['path']).convert('RGBA'))
    shoulder=np.zeros(mask.shape,dtype=bool)
    shoulder[306:346,366:450]=True
    shoulder[306:346,575:664]=True
    cropped=shoulder&(robe[:,:,3]>0)
    assert cropped.sum()>500 and mask[cropped].mean()>.90, 'Dye seam on shoulder'
    plain={'body':'male','face_preset':'clear','hair':'short','items':[]}
    age_delta=np.any(np.array(engine.compose(plain))!=np.array(engine.compose(dict(plain,age_years=62))),axis=2)
    beard_delta=np.any(np.array(engine.compose(plain))!=np.array(engine.compose(dict(plain,beard='full'))),axis=2)
    assert age_delta.sum()>500 and not age_delta[285:].any()
    assert beard_delta.sum()>500 and not beard_delta[:193].any() and not beard_delta[330:].any()
    look=dict(body='female',face_preset='cute',hair='long')
    base=np.asarray(engine.compose(look))
    dressed=np.asarray(engine.compose(dict(look,makeup='red')))
    makeup=np.any(base!=dressed,axis=2)
    assert makeup.sum()>60 and not makeup[:178].any() and not makeup[278:].any()
    hairstyles=engine.options.get('anime_hairstyles',[])
    for style in hairstyles:
        hair=style['id']
        portrait={'body':style['body'],'face_preset':'gentle' if style['body']=='female' else 'clear','hair':hair}
        ink=np.asarray(engine.compose(dict(portrait,hair_palette='ink')))
        violet=np.asarray(engine.compose(dict(portrait,hair_palette='violet')))
        assert np.array_equal(ink[:,:,3],violet[:,:,3]) and np.any(ink!=violet), hair
        record=engine.catalog['assets']['hair-common-'+hair]
        if record.get('back_layer'):
            assert record['back_layer'] in atlas['assets'], hair
            with_hat=dict(portrait,items=['hat-ming-wusha'])
            assert np.array_equal(engine.compose(with_hat),engine.compose(dict(with_hat,hair='short'))), hair
    assert natural_hair('China',17)=='ink' and natural_hair('China',20,'elder')=='silver'
    assert {natural_hair('Roma',i) for i in range(20)}=={'blond','copper','ink'}
    assert dye_quote('modern','violet',120)==(24,96)
    assert dye_quote('modern','#7551a8',120)==(36,84)
    assert not eligible_outfits(outfits,'India','Origins')
    assert not eligible_outfits(outfits,'','Origins')
    assert all(look['culture']=='huaxia' for look in eligible_outfits(outfits,'China','Huaxia'))
    return {
        'outfits':len(outfits),'mixes':len(variants),'equipment':len(accessories),
        'independent_image_layers':len(engine.catalog['assets']),
        'atlas_roundtrips':len(atlas['assets']),
        'atlas_rgba32_MiB':atlas['rgba32_bytes']/1048576,
        'untrimmed_rgba32_MiB':round(atlas['untrimmed_rgba32_bytes']/1048576,2),
        'fabric_deltas_confined_to_mask':True,
        'shoulders_dye_without_horizontal_cutoff':True,
        'age_and_beard_independent':True,
        'makeup_and_cute_face_independent':True,
        'culture_and_dye_rules_verified':True,
        'unanchored_skirt_preserves_robe_belt_anchor':True,
        'mamian_waist_and_evening_sleeve_mixes_verified':True,
        'anime_hairstyles_verified':len(hairstyles),
    }


def verify_browser():
    wardrobe=ROOT/'wardrobe.html'
    source=wardrobe.read_text(encoding='utf-8').split('<script>',1)[1].split('</script>',1)[0]
    subprocess.run(['node','--check'],input=source,encoding='utf-8',check=True)
    chrome=r'C:\Program Files\Google\Chrome\Application\chrome.exe'
    with tempfile.TemporaryDirectory(prefix='pixelfolk-',dir=ROOT) as profile:
        result=subprocess.run([chrome,'--headless=new','--disable-gpu','--no-first-run',
            '--disable-extensions','--hide-scrollbars','--disable-background-networking',
            f'--user-data-dir={profile}','--window-size=1440,1080','--virtual-time-budget=22000',
            '--dump-dom',f'--screenshot={ROOT/"preview_editor.png"}',wardrobe.as_uri()+'?selftest=1'],
            capture_output=True,encoding='utf-8',errors='replace',timeout=55,check=True)
    match=re.search(r'<body\b([^>]*)>',result.stdout)
    body=match.group(1) if match else ''
    assert 'data-selftest="passed"' in body, (body,result.stderr[-1200:])
    count=re.search(r'data-testvariants="(\d+)"',body)
    return {'browser_renders':int(count.group(1)), 'browser_equipment_bonus_verified':True,
            'browser_png_export_verified':True}


if __name__=='__main__':
    report=verify_assets()
    report.update(verify_browser())
    report['passed']=True
    (ROOT/'validation.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(report,ensure_ascii=False,indent=2))
