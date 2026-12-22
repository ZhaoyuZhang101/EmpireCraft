"""州府治所城、县城名的英文、西语、韩语(seat_names_source.py、county_seats_source.py 共用)。
两份名单只有简繁，英文、西语界面以前直接显示汉字。

· 英文：拼音不带调，首字母大写、音节连写，a、o、e 开头的音节前加撇号(Chang'an、Xi'an)，ü 照写(Lü)，和 cities.json 的城名一个拼法。
  州府名单的地名和通名分开写，通名首字母大写(用户 2026-12-22"分开写")：Zunyi Fu、Qinghe Jun、Youyang Xuanweisi；
  州照旧连写(Xuzhou)，城、关、道、都多半是地名本身(彭城、嘉峪关、狄道、信都)，也连写。县城名单的名字不带通名，不分。
  按词取音用 pypinyin(pip install pypinyin，只在生成时用)；古地名的特殊读音它多半读错，照下面 WORDS、CHARS 两张表改
  (依据《汉书·地理志》颜师古注、《续汉书·郡国志》李贤注的反切和今地名读音)。
· 西语：拼音专名照抄英文(同剧本城名，见 scenario_langs.py)。
· 韩语：繁体按读音表转(csv_columns.korean_reading：和游戏显示时的 KoreanReading 同一张表、同一套规则，表里的词照词读，
  词首照头音法则改)。读音表还没收的生僻字、按地名另有读法的词先照下面 KO_CHARS、KO_WORDS 补(表里有了的字照表)；
  都转不全的留空(游戏里退回繁体，显示时再转读音)。读音表改了以后重跑两个生成脚本(county_seats_source.py 加 --langs)。

单独跑：python -I -X utf8 place_names.py 名字…    看这些名字转出来的英文、韩语
"""
import os
import re
import sys

from pypinyin import Style, lazy_pinyin
from zhconv import convert

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "..", "LocaleSync"))
import csv_columns as cc  # noqa: E402

# 整词读音(名字里出现这个词就照它读，优先于 CHARS)：词 → 各字拼音，空格隔开
WORDS = {
    "会稽": "kuai ji", "阳夏": "yang jia", "六合": "lu he", "朝歌": "zhao ge", "朝那": "zhu nuo", "琅邪": "lang ya",
    "洪洞": "hong tong", "什邡": "shi fang", "允吾": "yan ya", "冤句": "yuan qu", "句町": "gou ding", "句章": "gou zhang",
    "曲阿": "qu e", "祝阿": "zhu e", "东阿": "dong e", "沙羡": "sha yi", "盱台": "xu yi", "乌氏": "wu zhi", "朱提": "shu shi",
    "不其": "fu ji", "召陵": "shao ling", "圜阳": "yin yang", "孱陵": "chan ling", "於陵": "wu ling", "阏与": "yu yu",
    "繁阳": "po yang", "般阳": "pan yang", "牛鞞": "niu bi", "取虑": "qiu lü", "庲降": "lai xiang", "番和": "pan he",
    "番禺": "pan yu", "长子": "zhang zi", "长官": "zhang guan", "单于": "chan yu", "乐清": "yue qing", "乐亭": "lao ting",
    "龟兹": "qiu ci", "犍为": "qian wei", "铅山": "yan shan", "六安": "lu an", "浚仪": "jun yi", "重庆": "chong qing",
    "重安": "chong an", "尉犁": "yu li", "阳翟": "yang di", "中牟": "zhong mu", "牟平": "mu ping",
}
# 单字读音(地名里的习惯读法)：不在 WORDS 里的这些字一律照此读
CHARS = {
    "都": "du", "长": "chang", "单": "shan", "冯": "ping", "蔚": "yu", "隩": "yu", "巂": "xi", "解": "xie", "勒": "le",
    "枹": "fu", "泷": "shuang", "濬": "xun", "镡": "xin", "黾": "mian", "沓": "ta",
}
# 整名读音：一个字的古县、古邑名(别的名字里同一个字照常读：宁番卫、天全六番招讨司)
NAMES = {"阿": "e", "六": "lu", "番": "po", "蕃": "pi", "盖": "ge", "徙": "si"}
# 汉字记音的外语地名：不按拼音、汉字音读，英文(西语照抄)、韩语照原语写，和 cities.json 的剧本城一致(满语 Hetu Ala、Ula)
FOREIGN = {"赫图阿拉": ("Hetu Ala", "허투알라"), "乌拉城": ("Ula", "울라성")}
SYLLABLE = re.compile(r"[a-zü]+")
# 州府名单里分开写的通名(长的在前认)：多字的当一个词(Duhufu、Xuanweisi、Zhongwei)
SUFFIXES = sorted([
    "都护府", "军民府", "宣慰司", "宣抚司", "安抚司", "招讨司", "长官司", "军司", "前屯卫", "左卫", "右卫", "中卫", "前卫", "后卫",
    "前王庭", "后王庭", "属国", "都督", "都尉", "守捉", "侨治",
    "府", "郡", "军", "卫", "国", "部", "镇", "所", "路", "堡", "监", "寨", "营", "尹", "壁",
], key=len, reverse=True)
# 通名不止一段的，照这里分(蜀郡西部都尉：蜀郡的西部都尉)；整个是一个专名的不拆(宣府=宣府镇，不是宣某府)
SEGMENTS = {"蜀郡西部都尉": ["蜀郡", "西部", "都尉"], "宣府": ["宣府"]}
# 读音表(KoreanReading.Data.cs)没收的生僻字：古县名用到的，照韩国汉字音补(词首照样按头音法则改)
KO_CHARS = {
    "闐": "전", "洭": "광", "婺": "무", "莋": "작", "崞": "곽", "嶲": "수", "巂": "수", "庲": "래", "枹": "부", "汧": "견",
    "灊": "잠", "鞞": "비", "砫": "주", "虒": "사", "腄": "추", "邔": "기", "郿": "미", "鄃": "수", "鄚": "막", "鄨": "별",
    "鄮": "무", "鄳": "맹", "麊": "미",
}
for _c, _r in KO_CHARS.items():
    if cc.reading_map().get(_c) in (None, "", "\0"):
        cc.CHAR_READING.setdefault(_c, _r)
# 韩语按地名另有读法的(繁体)：單 作地名读 선(單州 선주)；父 作地名读 보(單父 선보、城父 성보、父城 보성)；
# 盱臺=盱眙 우이；烏氏 的氏同月氏读 지
KO_WORDS = {"單": "선", "父": "보", "盱臺": "우이", "烏氏": "오지"}


def syllables(zh):
    """简体名 → 每字一个拼音(小写、不带调)；认不出的字原样留着。名字已是简体，不再转(於陵转了就成"于陵")"""
    if zh in NAMES:
        return NAMES[zh].split()
    out = lazy_pinyin(zh, style=Style.NORMAL, v_to_u=True, errors=lambda chars: list(chars))
    if len(out) != len(zh):
        out = [lazy_pinyin(c, style=Style.NORMAL, v_to_u=True, errors=lambda chars: list(chars))[0] for c in zh]
    fixed = [False] * len(zh)
    for word in sorted(WORDS, key=len, reverse=True):
        start = zh.find(word)
        while start >= 0:
            if not any(fixed[start:start + len(word)]):
                for i, reading in enumerate(WORDS[word].split()):
                    out[start + i] = reading
                    fixed[start + i] = True
            start = zh.find(word, start + 1)
    for i, c in enumerate(zh):
        if not fixed[i] and c in CHARS:
            out[i] = CHARS[c]
    return out


def segments(zh):
    """州府名拆成地名、通名两段(遵义府 → 遵义、府)；没有通名的、整个就是通名的不拆"""
    if zh in SEGMENTS:
        return SEGMENTS[zh]
    for suffix in SUFFIXES:
        if zh.endswith(suffix) and len(zh) > len(suffix):
            return [zh[:-len(suffix)], suffix]
    return [zh]


def joined(parts):
    text = parts[0]
    for p in parts[1:]:
        text += ("'" if p[0] in "aoe" else "") + p
    return text[:1].upper() + text[1:]


def english(zh, split=False):
    """拼音名：Chang'an、Chengdufu、Qiulü；split 时地名和通名分开写(Chengdu Fu)。有认不出的字返回 None"""
    parts = syllables(zh)
    if not all(SYLLABLE.fullmatch(p) for p in parts):
        return None
    if not split:
        return joined(parts)
    words, at = [], 0
    for piece in segments(zh):
        words.append(joined(parts[at:at + len(piece)]))
        at += len(piece)
    return " ".join(words)


def korean(tw):
    """繁体 → 韩文读音；转不全返回空串"""
    for word, reading in KO_WORDS.items():
        tw = tw.replace(word, reading)
    text = cc.korean_reading(tw, head=True)
    return "" if cc.HAN.search(text) else text


def langs(zh, tw, split=False):
    """[英文, 西语, 韩语]：split 时英文、西语的地名和通名分开写(州府名单)；拼音认不出时英文、西语留空(游戏里退回简体)"""
    if zh in FOREIGN:
        en, ko = FOREIGN[zh]
        return [en, en, ko]
    en = english(zh, split) or ""
    return [en, en, korean(tw or convert(zh, "zh-tw"))]


if __name__ == "__main__":
    for name in sys.argv[1:]:
        tw = convert(name, "zh-tw")
        cc.out("%s %s %s | 州府写法 %s" % (name, tw, " ".join(langs(name, tw)), english(name, True)))
