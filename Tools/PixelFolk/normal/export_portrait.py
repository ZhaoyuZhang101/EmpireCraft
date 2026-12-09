"""Render one v2 look to a native transparent PNG for UI integration."""

import argparse
import json
from pathlib import Path

from build_layers import ROOT, render


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    source=parser.add_mutually_exclusive_group(required=True)
    source.add_argument('--preset', help='ID from outfits.json or mixes.json')
    source.add_argument('--look-json',type=Path,help='A look object or a single look exported by the wardrobe')
    parser.add_argument('--years',type=int,help='Use the configured age thresholds')
    parser.add_argument('--beard',help='Beard ID from appearance_presets.json')
    parser.add_argument('--beard-color',help='Palette ID or #RRGGBB')
    parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args()

    render.ROOT=ROOT
    if args.preset:
        presets=render.read('outfits.json')+render.read('mixes.json')
        found=next((look for look in presets if look['id']==args.preset),None)
        if found is None:
            parser.error(f'unknown preset: {args.preset}')
        look=found.copy()
    else:
        look=json.loads(args.look_json.read_text(encoding='utf-8-sig'))
        if isinstance(look,list) and len(look)==1:
            look=look[0]
        if not isinstance(look,dict):
            parser.error('expected one look object')

    if args.years is not None:
        if args.years<0:
            parser.error('age must be nonnegative')
        look.pop('age',None)
        look['age_years']=args.years
    if args.beard:
        look['beard']=args.beard
    if args.beard_color:
        look['beard_palette']=args.beard_color
    try:
        portrait=render.PaperDoll().compose(look)
    except (KeyError, ValueError, StopIteration) as error:
        parser.error(f'invalid look: {error}')
    args.output.parent.mkdir(parents=True,exist_ok=True)
    portrait.save(args.output)
    print(f'{portrait.width}×{portrait.height} RGBA to {args.output}')


if __name__=='__main__':
    main()
