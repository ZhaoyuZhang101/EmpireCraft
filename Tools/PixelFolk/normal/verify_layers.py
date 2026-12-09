"""Verify the adult wardrobe's atlas, equipment and real browser export."""

import json
import re
import subprocess
import tempfile

import numpy as np
from PIL import Image

from build_layers import ROOT, SIZE, render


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
    return {
        'outfits':len(outfits),'mixes':len(variants),'equipment':len(accessories),
        'independent_image_layers':len(engine.catalog['assets']),
        'atlas_roundtrips':len(atlas['assets']),
        'atlas_rgba32_MiB':atlas['rgba32_bytes']/1048576,
        'untrimmed_rgba32_MiB':round(atlas['untrimmed_rgba32_bytes']/1048576,2),
        'fabric_deltas_confined_to_mask':True,
        'shoulders_dye_without_horizontal_cutoff':True,
        'age_and_beard_independent':True,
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
