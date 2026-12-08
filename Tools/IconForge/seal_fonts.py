"""华夏旗上的小篆从哪套字库取(用户 2026-12-01 选"只补缺字")：
  · 霞鹜篆书(LXGWSeal-Regular.ttf，OFL 1.1)先用——定稿时就是它，只收二百来个字；
  · 没有的用全字库《说文解字》字型(ebas927.ttf，台湾数位发展部全字库，政府资料开放授权条款 1.0 版，
    见 source/fonts/EBAS-LICENSE.txt)，六千七百多字，字头是繁体；
  · 简体查不到的换成繁体再查(source/fonts/seal_variants.txt，由 seal_variants_build.py 从模组的简繁文字对照里抽)；
  · 还写不出的照换字表换一个字写(source/fonts/seal_homophones.txt：古字、同音字，由 seal_homophones_build.py 生成；
    用户 2026-12-08 "如果国名篆体没有的话就用同音字")。烘字时换成的字形记在原字名下，游戏里照原字查。
flag_variety、flag_creator 画字，flagkit_bake 烘字都走这里，游戏里(FlagKit)只认烘出来的那些字。
全字库的字比霞鹜瘦小：放大一成、描边多一档(EBAS_SCALE、EBAS_STROKE)，两套放一起分量相当。"""
import io
import os

HERE = os.path.dirname(os.path.abspath(__file__))
FONTS = os.path.join(HERE, "source", "fonts")
FONT_LXGW = os.path.join(FONTS, "LXGWSeal-Regular.ttf")
FONT_EBAS = os.path.join(FONTS, "ebas927.ttf")
VARIANTS = os.path.join(FONTS, "seal_variants.txt")
HOMOPHONES = os.path.join(FONTS, "seal_homophones.txt")
EBAS_SCALE = 1.1
EBAS_STROKE = 1.5     # 描边是霞鹜的几倍

_cmaps = {}
_variants = None
_homophones = None


def cmap(path):
    if path not in _cmaps:
        if os.path.exists(path):
            from fontTools.ttLib import TTFont
            _cmaps[path] = set(TTFont(path, lazy=True).getBestCmap())
        else:
            _cmaps[path] = set()
    return _cmaps[path]


def variants():
    """简体 → 繁体(只列简体自己写不出、繁体写得出的)"""
    global _variants
    if _variants is None:
        _variants = {}
        if os.path.exists(VARIANTS):
            for line in io.open(VARIANTS, encoding="utf-8"):
                parts = line.split()
                if len(parts) == 2 and not line.startswith("#"):
                    _variants[parts[0]] = parts[1]
    return _variants


def homophones():
    """写不出的字 → 换成的字(古字、同音字)"""
    global _homophones
    if _homophones is None:
        _homophones = {}
        if os.path.exists(HOMOPHONES):
            for line in io.open(HOMOPHONES, encoding="utf-8"):
                parts = line.rstrip("\n").split("\t")
                if len(parts) == 2 and not line.startswith("#"):
                    _homophones[parts[0]] = parts[1]
    return _homophones


def direct(ch):
    """这个字自己在哪套字库里：(字库路径, 是不是全字库) 或 None。只认基本多文种平面(游戏里按单个 char 查)"""
    code = ord(ch)
    if code > 0xFFFF:
        return None
    if code in cmap(FONT_LXGW):
        return FONT_LXGW, False
    if code in cmap(FONT_EBAS):
        return FONT_EBAS, True
    return None


def resolve(ch, homophones=True):
    """写这个字用哪套字库的哪个字形：(字库路径, 字形的字, 是不是全字库) 或 None。homophones=False 不看换字表"""
    hit = direct(ch)
    if hit:
        return hit[0], ch, hit[1]
    other = variants().get(ch)
    hit = direct(other) if other else None
    if hit:
        return hit[0], other, hit[1]
    if not homophones:
        return None
    swap = globals()["homophones"]().get(ch)
    return resolve(swap, homophones=False) if swap else None


def has(ch):
    return resolve(ch) is not None
