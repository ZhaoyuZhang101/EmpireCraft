"""汉语拼音 → 韩文：照韩国外来语标记法的中国语音节表(국립국어원 「중국어의 표기」)。

用在近现代的中国人名、地名：辛亥革命(1912)以后的照中文发音写(毛泽东 마오쩌둥、上海 상하이)，以前的照旧读汉字音(KoreanReading)。
有通行写法的照通行写法(CONVENTIONAL：香港 홍콩、澳门 마카오、台湾 대만、中国 중국)。

· 声母：b ㅂ p ㅍ m ㅁ f ㅍ d ㄷ t ㅌ n ㄴ l ㄹ g ㄱ k ㅋ h ㅎ j ㅈ q ㅊ x ㅅ zh ㅈ ch ㅊ sh ㅅ r ㄹ z ㅉ c ㅊ s ㅆ
· zh ch sh r z c s 后的 i 写 ㅡ(즈、츠、스、르、쯔、쓰)；ㅈ ㅉ ㅊ 后的 ㅑ ㅖ ㅛ ㅠ 写 ㅏ ㅔ ㅗ ㅜ(jia 자、jie 제、jiu 주、qiang 창)
· 不按头音法则改(李 리、刘 류)；名字连写(마오쩌둥)；地名末尾的 省、县、区、旗 照汉字音(산시성、서우현、항진기)，市 见 convert

读音：英文栏是拼音的逐字对上照英文栏(多音字就这样挑：长治 Changzhi 창즈、南安 Nanan 난안)；对不上的(威妥玛拼法 Chiang Kai-shek)用 pypinyin 按词取，
姓另有表(单 shan、万俟 moqi)，地名另有常读错的字(PLACE_CHARS)。
单独跑：python -I -X utf8 zh_hangul.py 毛泽东 上海 …    看转出来的韩文
"""
import re

# 整个名字的通行写法(优先于音节表)
CONVENTIONAL = {
    "香港": "홍콩", "澳门": "마카오", "澳門": "마카오", "台湾": "대만", "臺灣": "대만", "台灣": "대만",
    "中国": "중국", "中國": "중국", "满洲": "만주", "滿洲": "만주", "蒙古": "몽골", "西藏": "티베트",
    # 外语地名的汉字音译，韩国通行照原语(和词库会话 china-mandarin/overrides.json 一致)
    "鄂尔多斯": "오르도스", "鄂爾多斯": "오르도스", "阿勒泰": "알타이", "日喀则": "시가체", "日喀則": "시가체",
}
# 地名末尾的通名照汉字音
SUFFIX_HANJA = {"省": "성", "市": "시", "县": "현", "縣": "현", "区": "구", "區": "구", "旗": "기"}

_L = {"b": 7, "p": 17, "m": 6, "f": 17, "d": 3, "t": 16, "n": 2, "l": 5, "g": 0, "k": 15, "h": 18, "j": 12, "q": 14, "x": 9,
      "zh": 12, "ch": 14, "sh": 9, "r": 5, "z": 13, "c": 14, "s": 10, "": 11}
INITIALS = ("zh", "ch", "sh", "b", "p", "m", "f", "d", "t", "n", "l", "g", "k", "h", "j", "q", "x", "r", "z", "c", "s")
# 韵母 → 韩文音节(元音, 收音)序列：第一个接声母，后面的用 ㅇ 起头
# 元音序号(ㅏ0 ㅐ1 ㅑ2 ㅒ3 ㅓ4 ㅔ5 ㅕ6 ㅖ7 ㅗ8 ㅘ9 ㅙ10 ㅚ11 ㅛ12 ㅜ13 ㅝ14 ㅞ15 ㅟ16 ㅠ17 ㅡ18 ㅢ19 ㅣ20)，收音 ㄴ4 ㅇ21
A, YA, EO, E, YE, O, WA, YO, U, WO, WE, WI, YU, EU, I = 0, 2, 4, 5, 7, 8, 9, 12, 13, 14, 15, 16, 17, 18, 20
N_, NG = 4, 21
FINALS = {
    "a": [(A, 0)], "o": [(O, 0)], "e": [(EO, 0)], "ai": [(A, 0), (I, 0)], "ei": [(E, 0), (I, 0)], "ao": [(A, 0), (O, 0)],
    "ou": [(EO, 0), (U, 0)], "an": [(A, N_)], "en": [(EO, N_)], "ang": [(A, NG)], "eng": [(EO, NG)], "ong": [(U, NG)],
    "i": [(I, 0)], "ia": [(YA, 0)], "ie": [(YE, 0)], "iao": [(YA, 0), (O, 0)], "iu": [(YU, 0)], "ian": [(YE, N_)], "in": [(I, N_)],
    "iang": [(YA, NG)], "ing": [(I, NG)], "iong": [(YU, NG)],
    "u": [(U, 0)], "ua": [(WA, 0)], "uo": [(WO, 0)], "uai": [(WA, 0), (I, 0)], "ui": [(U, 0), (I, 0)], "uan": [(WA, N_)],
    "un": [(U, N_)], "uang": [(WA, NG)],
    "ü": [(WI, 0)], "üe": [(WE, 0)], "üan": [(WI, 0), (A, N_)], "ün": [(WI, N_)],
}
# 零声母音节
STANDALONE = {
    "a": "아", "o": "오", "e": "어", "ai": "아이", "ei": "에이", "ao": "아오", "ou": "어우", "an": "안", "en": "언", "ang": "앙",
    "eng": "엉", "er": "얼", "yi": "이", "ya": "야", "ye": "예", "yao": "야오", "you": "유", "yan": "옌", "yin": "인", "yang": "양",
    "ying": "잉", "yong": "융", "wu": "우", "wa": "와", "wo": "워", "wai": "와이", "wei": "웨이", "wan": "완", "wen": "원",
    "wang": "왕", "weng": "웡", "yu": "위", "yue": "웨", "yuan": "위안", "yun": "윈",
}
_PALATAL = {YA: A, YE: E, YO: O, YU: U}


def _compose(lead, vowel, tail):
    return chr(0xAC00 + (lead * 21 + vowel) * 28 + tail)


def _split(syllable):
    for ini in INITIALS:
        if syllable.startswith(ini) and len(syllable) > len(ini):
            return ini, syllable[len(ini):]
    return "", syllable


def syllable_hangul(syllable):
    """一个拼音音节(不带调，ü 可写 v)→ 韩文；不是拼音音节的返回 None。"""
    s = syllable.lower().replace("v", "ü").replace("u:", "ü")
    if s in STANDALONE:
        return STANDALONE[s]
    ini, fin = _split(s)
    if not ini:
        return None
    if ini in ("j", "q", "x") and fin.startswith("u"):
        fin = "ü" + fin[1:]
    if ini in ("n", "l") and fin == "ue":
        fin = "üe"
    if fin == "i" and ini in ("zh", "ch", "sh", "r", "z", "c", "s"):
        units = [(EU, 0)]
    else:
        units = FINALS.get(fin)
    if not units:
        return None
    vowel, tail = units[0]
    lead = _L[ini]
    if lead in (12, 13, 14):
        vowel = _PALATAL.get(vowel, vowel)
    out = [_compose(lead, vowel, tail)]
    out += [_compose(11, v, t) for v, t in units[1:]]
    return "".join(out)


_SYLLABLES = None


def _valid():
    global _SYLLABLES
    if _SYLLABLES is None:
        found = set(STANDALONE)
        for ini in INITIALS:
            for fin in list(FINALS) + ["i", "u", "ue", "uan", "un"]:
                if syllable_hangul(ini + fin):
                    found.add(ini + fin)
        _SYLLABLES = found
    return _SYLLABLES


HAN = re.compile(r"[\u3400-\u9fff\U00020000-\U0002ffff]")
# 姓的读法(多音字作姓)：单 shan、曾 zeng、解 xie……
SURNAME = {"单": "shan", "單": "shan", "曾": "zeng", "解": "xie", "区": "ou", "區": "ou", "仇": "qiu", "朴": "piao", "查": "zha",
           "乐": "yue", "樂": "yue", "盖": "ge", "蓋": "ge", "缪": "miao", "繆": "miao", "翟": "zhai", "覃": "qin", "召": "shao",
           "尉": "yu", "秘": "bi", "种": "chong", "種": "chong", "员": "yun", "員": "yun", "臧": "zang", "长": "chang", "長": "chang",
           "重": "chong", "华": "hua", "華": "hua", "过": "guo", "過": "guo", "宁": "ning", "寧": "ning", "纪": "ji", "紀": "ji",
           "鈄": "tou", "钭": "tou", "万俟": "moqi", "萬俟": "moqi"}
# 地名里 pypinyin 常读错的字(英文栏不是拼音、只能靠 pypinyin 时用)：昌都 du、库尔勒 le、阿图什 shi、浪卡子 ka、漯河 luo
PLACE_CHARS = {"都": "du", "勒": "le", "什": "shi", "卡": "ka", "漯": "luo"}
PLACE_WORDS = {"六安": ["lu", "an"], "朝阳": ["chao", "yang"], "朝陽": ["chao", "yang"]}  # 整词的地名读法，英文栏也不看
# 英文栏比汉字多出一个通名音节的(单字县名 赵 Zhaoxian)：补上韩文通名
EXTRA_SUFFIX = {"xian": "현"}


def _readings(char):
    from pypinyin import Style, pinyin
    return set(pinyin(char, style=Style.NORMAL, heteronym=True, v_to_u=True)[0])


def _spellings(reading):
    """一个读音在英文栏里可能的拼法：ü 写成 u、v 的都算。"""
    forms = {reading}
    if "ü" in reading:
        forms |= {reading.replace("ü", "u"), reading.replace("ü", "v")}
    return forms


def align(zh, en, surname=False):
    """英文栏照各字的读音逐字对上(南安 Nanan → nan an，不是 na nan)：
    对上了返回 (各字拼音, 多出来的通名音节或 None)；英文栏不是这个名字的拼音(威妥玛拼法、外文)返回 None。"""
    chars = HAN.findall(zh or "")
    if not en or not chars:
        return None
    text = re.sub(r"[\s'’\-·]", "", en.lower()).replace("shaan", "shan")  # 陕西 Shaanxi
    if not text.isascii() and "ü" not in text or not text.replace("ü", "u").isalpha():
        return None
    cands = []
    for i, c in enumerate(chars):
        rs = _readings(c)
        if surname and i == 0 and c in SURNAME:
            rs = rs | {SURNAME[c]}
        cands.append(sorted(rs, key=len, reverse=True))
    memo = {}

    def go(k, pos):
        if (k, pos) in memo:
            return memo[(k, pos)]
        result = None
        if k == len(chars):
            rest = text[pos:]
            if not rest:
                result = ([], None)
            elif rest in EXTRA_SUFFIX:
                result = ([], rest)
        else:
            # 先找拼法一模一样的读音，再找 ü 写成 u、v 的(鹿 Lu 是 lu，不是 lü)
            for exact in (True, False):
                for r in cands[k]:
                    for form in ({r} if exact else _spellings(r) - {r}):
                        if text.startswith(form, pos):
                            tail = go(k + 1, pos + len(form))
                            if tail is not None:
                                result = ([r] + tail[0], tail[1])
                                break
                    if result:
                        break
                if result:
                    break
        memo[(k, pos)] = result
        return result

    return go(0, 0)


def pinyin_of(zh, en=None, surname=False, place=False):
    """名字各字的拼音：英文栏对得上的照英文栏(多音字就这样挑)，对不上的用 pypinyin 按词取。"""
    from pypinyin import Style, lazy_pinyin
    chars = HAN.findall(zh)
    joined = "".join(chars)
    if place and joined in PLACE_WORDS:
        return list(PLACE_WORDS[joined])  # 六安 lu an：英文栏常写成 Liu'an
    hit = align(zh, en, surname)
    if hit:
        return hit[0]
    default = lazy_pinyin(joined, style=Style.NORMAL, v_to_u=True)
    if surname and len(chars) >= 2 and joined[:2] in SURNAME:
        default[:2] = [SURNAME[joined[:2]][:2], SURNAME[joined[:2]][2:]]
    elif surname and chars and chars[0] in SURNAME:
        default[0] = SURNAME[chars[0]]
    if place:
        default = [PLACE_CHARS.get(c, d) for c, d in zip(chars, default)]
    return default


def matches(zh, en):
    """英文栏是不是这个名字的汉语拼音(各字都对得上，不多不少)。"""
    hit = align(zh, en)
    return bool(hit) and hit[1] is None


def _syllables(zh, en, surname, place):
    out = []
    for py in pinyin_of(zh, en, surname, place):
        h = syllable_hangul(py)
        if not h:
            return None
        out.append(h)
    return "".join(out)


def convert(zh, en=None, surname=False, place=False):
    """中文名字 → 照中文发音的韩文；有通行写法的照通行写法。surname：是姓(多音字照姓的读法)；place：是地名。转不出来的返回 None。
    地名末尾的 省、县、区 照汉字音(성、현、구)；市、旗 只在英文栏省掉它时照汉字音(山南市 Shannan 산난시、杭锦旗 Hanggin Banner 항진기)，
    英文栏带着的算名字(沙市 Shashi 사스、社旗 Sheqi 서치)。"""
    if not zh:
        return None
    if zh in CONVENTIONAL:
        return CONVENTIONAL[zh]
    if len(zh) >= 2 and zh[-1] in SUFFIX_HANJA and not (zh[-1] in "市旗" and matches(zh, en)):
        stem = zh[:-1]
        stem_en = re.sub(r"(?i)[\s\-]*(sheng|shi|xian|qu|qi|province|city|county|district|banner)$", "", en or "").strip() or None
        body = convert(stem, stem_en, surname, place)
        return body + SUFFIX_HANJA[zh[-1]] if body else None
    if not all(HAN.match(c) for c in zh):
        return None
    body = _syllables(zh, en, surname, place)
    hit = align(zh, en, surname)
    if body and hit and hit[1]:
        body += EXTRA_SUFFIX[hit[1]]
    return body


if __name__ == "__main__":
    import sys
    for name in sys.argv[1:]:
        print(name, convert(name))
