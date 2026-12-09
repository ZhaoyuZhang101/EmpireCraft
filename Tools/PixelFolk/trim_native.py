"""Losslessly trim native PNG layers and retain their virtual-canvas offsets.

python Tools/PixelFolk/trim_native.py image.png --out directory
Writes trimmed PNG + manifest.json. Does not resize, quantize, or warp pixels.
"""
from pathlib import Path
import argparse
import json
from PIL import Image

def trim(sources, out):
    out.mkdir(parents=True,exist_ok=True)
    entries=[];names=set();original_bytes=0;trimmed_bytes=0
    for source in sources:
        if source.stem in names:raise ValueError(f'Duplicate asset ID: {source.stem}')
        names.add(source.stem)
        im=Image.open(source).convert('RGBA')
        # Invisible RGB does not affect output, and should not block verification.
        im.putdata([p if p[3] else (0,0,0,0) for p in im.getdata()])
        box=im.getbbox()
        if box is None:raise ValueError(f'Empty layer: {source}')
        crop=im.crop(box)
        restore=Image.new('RGBA',im.size)
        restore.paste(crop,(box[0],box[1]))
        assert restore.tobytes()==im.tobytes(),'Offset reconstruction changed pixels'
        crop.save(out/source.name)
        full_bytes=im.width*im.height*4;part_bytes=crop.width*crop.height*4
        original_bytes+=full_bytes;trimmed_bytes+=part_bytes
        entries.append({'id':source.stem,'file':source.name,'source':str(source),
                        'virtual_canvas':list(im.size),'offset_xy':[box[0],box[1]],
                        'stored_size':list(crop.size),'rgba32_bytes_before':full_bytes,
                        'rgba32_bytes_after':part_bytes,'pixel_perfect_restore':True})
    data={'version':1,'resized':False,'colors_changed':False,'assets':entries,
          'rgba32_bytes_before':original_bytes,'rgba32_bytes_after':trimmed_bytes,
          'pixel_storage_saved_percent':round(100*(1-trimmed_bytes/original_bytes),2),
          'memory_note':'Pixel payload only; excludes atlas padding, mipmaps and CPU-readable copies.'}
    (out/'manifest.json').write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(data,ensure_ascii=False,indent=2))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('sources',nargs='+',type=Path)
    p.add_argument('--out',type=Path,required=True);a=p.parse_args();trim(a.sources,a.out)
