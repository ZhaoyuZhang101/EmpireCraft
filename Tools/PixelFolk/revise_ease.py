"""Rebuild only the revised loose-cut garments from saved generated sources."""
import json
from PIL import Image
import build_native as b

def main():
    cat=json.loads((b.ROOT/'catalog.json').read_text(encoding='utf-8'))
    b.ASSETS=cat['assets']
    male=Image.open(b.ROOT/'bodies/male.png').convert('RGBA')
    female=Image.open(b.ROOT/'bodies/female.png').convert('RGBA')
    b.HAND_MASK=b.hand_mask(male)|b.hand_mask(female)
    b.apply_ease_updates(male)
    (b.ROOT/'catalog.json').write_text(json.dumps(cat,ensure_ascii=False,indent=2),encoding='utf-8')
    path=b.SRC/'registration.json'
    records=json.loads(path.read_text(encoding='utf-8'));records.update(b.SOURCE_REGISTRATION)
    path.write_text(json.dumps(records,indent=2),encoding='utf-8')
    print('Rebuilt three loose robes, independent cuffs and surcoat; original body unchanged.')

if __name__=='__main__':main()
