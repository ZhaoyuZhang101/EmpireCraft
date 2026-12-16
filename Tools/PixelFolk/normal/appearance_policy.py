"""Natural hair defaults and mock-economy quotes for a v2 look."""

import json
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parent
RULES = json.loads((ROOT/'hair_rules.json').read_text(encoding='utf-8'))


def portrait_culture(realm_culture, institution_line=''):
    """Resolve costume culture without treating a shared line as ethnicity."""
    canonical = RULES['alias'].get(realm_culture,realm_culture)
    if canonical in RULES['natural'] and canonical != 'generic':
        return canonical
    # Origins is shared by multiple cultures, including India.
    # Unknown cultures use neutral visuals until a curated wardrobe exists.
    return 'generic'


def eligible_outfits(outfits, realm_culture, institution_line='', era='historical', body=None):
    culture = portrait_culture(realm_culture,institution_line)
    return [
        look for look in outfits
        if look.get('era') == era
        and (look.get('culture') == culture or (era == 'modern' and look.get('culture') == 'generic'))
        and (body is None or look.get('body') == body)
    ]


def natural_hair(culture, person_id=None, age='adult'):
    """Use stable FNV-1a so repeated views of one person agree."""
    if age in RULES['age_colors']:
        return RULES['age_colors'][age]
    culture = portrait_culture(culture)
    choices = RULES['natural'].get(culture,RULES['natural']['generic'])
    if person_id is None:
        return choices[0]
    hash_value = 2166136261
    for value in str(person_id).encode('utf-8'):
        hash_value = (hash_value ^ value) * 16777619 & 0xffffffff
    return choices[hash_value % len(choices)]


def dye_quote(era, color, balance):
    """Return price and remaining balance. Caller owns the actual debit."""
    dye = RULES['dye']
    if era != dye['era']:
        raise ValueError('Hair dye is available only in the modern era')
    if color in dye['palettes']:
        price = dye['price']
    elif re.fullmatch(r'#[0-9A-Fa-f]{6}',color):
        price = dye['custom_price']
    else:
        raise ValueError('Invalid dye color')
    if balance < price:
        raise ValueError('Insufficient funds')
    return price,balance-price
