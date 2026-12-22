# 名字词库(Locales 下的 csv)和各政体的称谓表(Scripts/Regimes/Configs/<政体>/OfficialType.csv，政体编辑器的模板同样)
# 补西语 es、韩语 ko 两栏：表头在繁体 ch 后面接 es,ko。
#
# 加载器读 csv 的规矩(NML LM.ParseCSV，核心垫片同样)：每一格都照写进那种语言，空格子会写成空字；
# 一行比表头短，缺的那几栏不写(西语退回英文，韩语由 KoreanDisplayPatch 拿繁体栏顶上)；字里不能有半角逗号。
# 所以这里每行要么 es、ko 都填，要么只填 es(ko 留给繁体栏顶上)，要么两栏都不写。
#
# 怎么填(用户 2026-12-22 定"全部写韩文、直接起名""专名沿用英文拼法，只翻普通词")：
#   es：人名地名国号这类专名照抄英文栏；普通词(书名、模板、地形荒野、宗教、党名……)照英文翻成西语。
#   ko：汉字文化(HANZI_CULTURES)和各文化的汉字词(地形、荒野、宗教……)照读音表(KoreanReading.Data.cs)把繁体栏转成韩文，
#       名字的后半(名)不按词首改；别的文化的专名照原文发音音译成韩文，书名和书名模板照英文按意思翻。
#       近现代中国文化(Culture_China)的城名、姓、名照中文发音写(上海 상하이、毛泽东 마오쩌둥)，用 zh_hangul.py。
#       别的文化的荒野名、未定名党名、词根名、姓氏和城堡后缀、宗教名、日本村名用字、绰号，和通用荒野词库的真实地名，
#       也交给 ko_translit(TRANSLIT_LIB、WILD_LIB)；日本、琉球、越南的宗教名和后缀照汉字读音(HANZI_PLACE_CULTURES)。
#
# 用法(工作目录放在仓库外)：
#   python Tools/LocaleSync/csv_columns.py status                    各类要填多少、还缺多少
#   python Tools/LocaleSync/csv_columns.py export <工作目录>          把要人工(子代理)翻的拆成 NNN.<任务>.src.json
#   (照文件里的说明翻成同目录的 NNN.<任务>.out.json：{"编号": "译文"})
#   python Tools/LocaleSync/csv_columns.py verify <NNN.任务.out.json>   单批自查
#   python Tools/LocaleSync/csv_columns.py merge <工作目录>           校验通过的记进 csv_<语言>.json
#   python Tools/LocaleSync/csv_columns.py apply                     把译文写进各 csv 的 es、ko 两栏
#   python Tools/LocaleSync/csv_columns.py check                     整体校验(表头、空格子、逗号、韩语栏不留汉字)
# 译文记在 csv_es.json、csv_ko.json(键 = 任务|文化|英文|繁体)，以后词库加了条目再跑一轮就只翻新的。
# 新加的行照规矩五栏一起写(用户 2026-12-22"以后有新东西统统要适配五种语言")：手写的格子 apply 不动，export 也不再导出；
# 只有照抄英文的西语格和空着的韩语格才拿译文记录填。
import glob
import json
import os
import re
import sys
import unicodedata

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
LOCALES = os.path.join(ROOT, "Locales")
# 称谓表：官职、爵位、国家与行政区类别、后妃称号(加载器同样按 csv 读，见 RegimeSystem.init)
TITLE_TABLES = [os.path.join(ROOT, "Scripts", "Regimes", "Configs", "*", "OfficialType.csv"),
                os.path.join(ROOT, "RegimeEditor", "CustomRegimeTemplate", "OfficialType.csv")]

# 韩语栏照汉字读音转写的文化(本来就用汉字起名)
HANZI_CULTURES = {"Huaxia", "China", "Shanhai", "Aosong", "Korea"}
# 其中近现代的中国文化，城名、姓、名照中文发音写(北京 베이징、台北 타이베이、单 산，用户 12-22 定，辛亥革命为界)，
# 和预设剧本用同一套转写(zh_hangul.py)；国名、书名、宗教名照旧读汉字音。华夏、山海这些古代文化照旧读汉字音
MANDARIN_CULTURES = {"China"}
MANDARIN_LIB = re.compile(r"^(CityNames|ClanNames|FamilyNames|UnitNames(Male|Female))$")
# 专名词库：西语照抄英文；别的文化的韩语照发音音译
NAME_LIB = re.compile(r"^(CityNames|UnitNames(?!Rootword)|Unit(Male|Female)Names|ClanNames|FamilyNames|CountryNames|KingdomNames|Surnames|"
                      r"VillageNames|TownNames|MiddenClanNames|Ancient(Male|Female)Names|AncientTribes|AncientSurnames|AncientKuni|"
                      r"GrandNames|AncestralDynasties|GreekLetters|EnglishLetters|YurtWords)")
# 别的文化里照发音起的名字(荒野名、未定名的党和武装、词根名、姓氏和城堡后缀、宗教名)：西语照旧，韩语照发音音译。
# 12-22 以前这些按繁体逐字读(阿爾卑斯 아이비사、dorf 多夫 다부)，已改过一轮；描述性的英文照 ko_translit 的说明按意思翻。
# 宗教名意译、音译混着：意译的(森林崇拜 삼림숭배)汉字音就对，音译的(遜尼派 손니파、濕婆 습파)不成话，12-22 也改过一轮；
# 新行交给 ko_translit，由译的人分辨
# 日本的村名用字、地形用字(中野 중야、川 천)和维京绰号(反叛者 반반자)12-22 也照这个改过：村名照日语读，绰号照意思写
TRANSLIT_LIB = re.compile(r"^(Wild(Mountain|Desert|Tundra|Jungle|Swamp|Lava|Plateau)|Untitled[A-Za-z]+|Provisional[A-Za-z]+|"
                          r"UnitNamesRootword|SurnameSuffix|FortSuffix|ReligionNames|VillageWords|"
                          r"Terrain(Coast|Desert|Forest|Hill|Mountain|Plain|Prefix|Swamp|Water)|UnitNickNames)$")
# 汉字文化圈(日本、琉球、越南)：宗教名、姓氏和城堡后缀照汉字读音(神道 신도、村 촌、関 관)，荒野名、党名、村名用字照当地读音。
# 满洲、藏、游牧的荒野名、宗教名里中国地名和蒙古、藏语音译混着(長白山 장백산、阿爾泰 알타이)，一并交给 ko_translit 分辨
HANZI_PLACE_CULTURES = {"Japan", "Ryukyu", "Viet"}
HANZI_PLACE_LIB = re.compile(r"^(ReligionNames|SurnameSuffix|FortSuffix)$")
# 通用荒野词库(Cultures/Wilderness)的名字是世界各地的真实地名(Sahara 撒哈拉)，韩语照通行写法音译；后缀、方位、大某某照汉字读音
WILD_LIB = re.compile(r"^Wild(Mountain|Desert|Tundra|Jungle|Swamp|Lava|Plateau)$")
# 名(姓后面那段)：韩语不按词首改(诸葛亮 제갈량、张辽 장료)；朝鲜文化的名照朝鲜人名的习惯，头一个字按词首改(禮 예、蓮 연)，第二个字起不改
GIVEN_LIB = re.compile(r"^(UnitNames|Unit(Male|Female)Names|Ancient(Male|Female)Names)")
HEAD_GIVEN_CULTURES = {"Korea"}
# 姓氏词库：作姓另有读法的字(金 김、沈 심、車 차、單于 선우)。游戏显示时的转换不知道哪个字是姓，只有这里按姓读
SURNAME_LIB = re.compile(r"^(Surnames|FamilyNames|ClanNames|AncientSurnames)$")
SURNAME_READING = {"金": "김", "沈": "심", "車": "차", "單": "선"}
# 读音表外临时补的字(生成脚本自己用)。选错的字、按词另有读法的词(契丹 거란)和游戏显示也要认的生僻字，
# 改 Tools/LocaleSync/build_hangul_readings.py 的 FIXES、WORDS、EXTRA，重新生成读音表，两边一起生效
CHAR_READING = {}
# 书名、书名模板：别的文化(和通用书库)的韩语照英文按意思翻
BOOK_LIB = re.compile(r"^(Book|Books|LandmarkBook|IdeologyBooks)")
# 城内标注(UrbanLabels/Labels.csv)：坊里、官署、店铺的叫法，韩语照英文按意思翻(汉字读音像"하반집시"不成话)
LABEL_LIB = re.compile(r"^Labels$")
HAN = re.compile(r"[\u3400-\u9fff\uf900-\ufaff]")
HANGUL = re.compile(r"[\uac00-\ud7a3]")
VAR = re.compile(r"\$[A-Za-z_][A-Za-z0-9_]*\$")
FMT = re.compile(r"\{\w+\}")

TASK_NOTES = {
    "es_translate": "把英文(en)翻成西班牙语。是游戏里的书名、书名模板、地形荒野名、宗教名、党名、官名这类普通词或短语。"
                    "$xxx$ 变量、{0}、{city} 占位符原样保留；开头的 _ (表示前面带空格)原样保留；| 分隔的是几个候选，逐个翻、个数不变；"
                    "不许出现半角逗号(要停顿用分号或改写)；保持简短，首字母大小写照英文。专名(人名地名)照抄不译。",
    "ko_translit": "把专名音译成韩文(한글)。en 是原文拼写，ch 是中文音译仅供参考；culture 说明是哪种文化(按该语言的实际发音，"
                   "照韩国国立国语院外来语标记法：日本、琉球照日语读音，越南照越南语，满洲照满语，藏照藏语，游牧照蒙古、突厥语，"
                   "Frankish 照法语，Germanic 照德语，Roma 照拉丁语，Slavonic 照俄语等斯拉夫语，Viking 照古诺尔斯语，Arab 照阿拉伯语，"
                   "Persepolis 照波斯语，India 照印地/梵语，Egypt 照古埃及名的通行韩文写法，Kosher 照希伯来语，Aztec 照纳瓦特尔语，"
                   "Zulu/Bantu/Swahili/Ojibwe 照原语，ElfFancy 是奇幻名照英文读音，Western/Corporate 照英语，"
                   "Wilderness 是世界各地的真实地名，照韩语通行写法(Sahara 사하라、Himalayas 히말라야)，中国地名照汉字音(天山 천산)，日本地名照日语)。"
                   "en 若是描述性的英文短语(如 Trade Zone)就按意思翻成韩语。"
                   "各文化的荒野名里的中国地名照汉字音(長白山 장백산、青海湖 청해호)，蒙古、藏、突厥、俄语音译名照原语(Altai 알타이、Nam Co 남초)。"
                   "日本的村名用字、地形用字(lib 是 VillageWords、Terrain*)照日语读音，字头写词首形、地形字写词中形(Taka 다카、kawa 카와)。"
                   "绰号(lib 是 UnitNickNames)照意思写成直接修饰名字的定语，不加“자”，引号照 ch(“Brave” → “용감한”、“Combatant” → “싸움꾼”)；"
                   "原版起名按空格切词，绰号里不能有空格(“Fearless” 写 “대담한”，不写 “두려움 없는”)。"
                   "宗教名(lib 是 ReligionNames)：神名、教派名照原文发音(Sunni 수니파、Shiva Religion 시바 신앙、Mormonism 모르몬교)，"
                   "意译的照韩语通行说法(Forest Worship 삼림숭배、Christianity 기독교、Catholicism 천주교)，"
                   "佛教部派照韩国佛教的汉字音(Sautrāntika 經量部 경량부、Sarvāstivāda 說一切有部 설일체유부)。只用韩文和必要的空格，不许有汉字、半角逗号；"
                   "原文里的 _ 开头、| 分隔、结尾的 !(表示整名)原样保留。",
    "ko_title": "把称谓译成韩语(한글)：官职、爵位、国家与行政区类别、后妃称号。culture 是政体(LvLing 律令制、ZhouFeudalism 周制分封、"
                "HuaxiaOrigin 华夏上古、Banner 八旗、Transmigrant 澳宋穿越、Republic 共和、ClassicalRepublic 古典共和、Colonial 殖民地、"
                "Feudalism 西欧封建、OriginFeudalism 原始封建、Origin 原始部落、YouMu 游牧、NomadFeudalism 游牧封建、Arabic 阿拉伯、Bakufu 日本幕府、"
                "CustomRegimeTemplate 编辑器模板)。ch 是繁体原名、en 是英文。华夏一系和汉字称谓照韩语汉字音(國王 국왕、京畿 경기、宸妃 신비、知府 지부)；"
                "西欧爵位照韩语惯用译名(Duke 공작、Count 백작、Grand Duchy 대공국)；阿拉伯、游牧、日本等外来称谓照韩语通行写法"
                "(Caliph 칼리프、Sultan 술탄、Emir 에미르、Khan 칸、Noyan 노얀、Shōgun 쇼군、Daimyō 다이묘，天皇 천황)；"
                "键带 _japan、_viet、_korea、_india 等后缀的是那种文化的叫法，照那种文化在韩语里的通行写法。"
                "{0} 之类占位符原样保留；不许有汉字、半角逗号；保持简短。",
    "ko_translate": "把英文(en)按意思翻成韩语(한글)。是游戏里的书名、书名模板或城内坊里、官署、店铺的叫法。$xxx$ 变量、{0}、{city} 占位符原样保留，按韩语语序摆放"
                    "(例：$word$ of $kingdom$ → $kingdom$의 $word$)；书名号可以用 《》；用 | 隔开的是几个候选，逐个翻、个数不变；"
                    "不许有汉字、半角逗号；保持简短。",
}
CHUNK = {"es_translate": 450, "ko_translit": 700, "ko_translate": 350, "ko_title": 450}


def out(text):
    sys.stdout.buffer.write((text + "\n").encode("utf-8"))


# ---------- 读音表(和 KoreanReading.cs 同一套规则、同一张表) ----------

_READING = None
_WORDS = None


def reading_map():
    global _READING, _WORDS
    if _READING is None:
        src = open(os.path.join(ROOT, "Scripts", "HelperFunc", "KoreanReading.Data.cs"), encoding="utf-8").read()
        body = src[src.index("Pairs ="):]
        text = "".join(re.findall(r'"((?:[^"\\]|\\.)*)"', body))
        _READING = {}
        units = text.encode("utf-16-le")
        chars = [units[i:i + 2].decode("utf-16-le", "surrogatepass") for i in range(0, len(units), 2)]
        for i in range(0, len(chars) - 1, 2):
            _READING[chars[i]] = chars[i + 1]
        # 按词另有读法的：词头一个字 -> [(词, 读音)]，长的在前
        _WORDS = {}
        for item in re.search(r'Words = "([^"]*)"', src).group(1).split():
            half = len(item) // 2
            _WORDS.setdefault(item[0], []).append((item[:half], item[half:]))
        for items in _WORDS.values():
            items.sort(key=lambda w: -len(w[0]))
    return _READING


def word_at(text, at):
    """text 从 at 起是读音表里的词：返回 (词, 读音)"""
    reading_map()
    for word, sound in _WORDS.get(text[at], ()):
        if text.startswith(word, at):
            return word, sound
    return None


NARROW = {"，": ",", "、": ",", "：": ":", "；": ";", "。": ".", "！": "!", "？": "?", "（": "(", "）": ")", "【": "[", "】": "]",
          "「": "'", "」": "'", "『": '"', "』": '"', "～": "~", "　": " "}


def initial(s):
    code = ord(s) - 0xAC00
    if not 0 <= code < 11172:
        return s
    ini, med, fin = code // 588, code % 588 // 28, code % 28
    y = med in (2, 3, 6, 7, 12, 17, 20)
    if ini == 5:
        ini = 11 if y else 2
    elif ini == 2 and y:
        ini = 11
    else:
        return s
    return chr(0xAC00 + (ini * 21 + med) * 28 + fin)


def after_final(previous, s):
    """韩文正字法：词中前一个字是元音或 ㄴ 收音时，렬、률 写 열、율(나열、규율、야율)；前一个字不是韩文的不改"""
    prev = ord(previous) - 0xAC00
    if s not in "렬률" or not 0 <= prev < 11172 or prev % 28 not in (0, 4):
        return s
    return "열" if s == "렬" else "율"


def word_start(buf):
    """和 KoreanReading.WordStart 一样：开头、空白、标点和符号后面算词首"""
    if not buf:
        return True
    p = buf[-1]
    return p.isspace() or unicodedata.category(p)[0] in "PS"


def syllable(buf, s, head):
    if word_start(buf):
        buf.append(initial(s) if head else s)
    else:
        buf.append(after_final(buf[-1], s))


def korean_reading(text, head=True, surname=False, after=""):
    """汉字转韩文读音，规则同 KoreanReading.Readings(表里的词照词读，词首按头音法则改，词中 렬、률 照前一个字定写法)。
    head：词首按头音法则改(名字的"名"不改)；surname：开头是姓(金 김)；
    after：紧挨在前面、同一个词里已经写出的韩文(分开读姓和名时传姓)，名的头一个字按它定 렬、률 的写法"""
    m = reading_map()
    if surname and text[:1] in SURNAME_READING:
        text = SURNAME_READING[text[0]] + text[1:]
    buf = list(after)
    i = 0
    while i < len(text):
        c = text[i]
        if HAN.match(c):
            word = word_at(text, i)
            if word:
                for s in word[1]:
                    syllable(buf, s, head)
                i += len(word[0])
                continue
            r = CHAR_READING.get(c) or m.get(c)
            if not r or r == "\0":
                buf.append(c)
            else:
                syllable(buf, r, head)
            i += 1
            continue
        n = NARROW.get(c)
        buf.append(c if n is None else n)
        i += 1
    # 名单分隔的逗号不能留(加载器按逗号分栏)
    return "".join(buf[len(after):]).replace(",", "·")


# ---------- 词库 ----------

class Csv:
    def __init__(self, path):
        self.path = path
        raw = open(path, "rb").read()
        self.bom = raw.startswith(b"\xef\xbb\xbf")
        text = raw.decode("utf-8-sig")
        self.nl = "\r\n" if "\r\n" in text else "\n"
        self.trailing = text.endswith(("\n",))
        self.lines = text.replace("\r\n", "\n").split("\n")
        if self.trailing:
            self.lines.pop()
        self.head = self.lines[0].split(",") if self.lines else []
        rel = os.path.relpath(path, LOCALES).replace("\\", "/")
        parts = rel.split("/")
        self.rel = rel if not rel.startswith("..") else os.path.relpath(path, ROOT).replace("\\", "/")
        self.culture = parts[1][len("Culture_"):] if len(parts) > 2 and parts[1].startswith("Culture_") else ""
        # 称谓表：所在政体目录(给译的人看是哪种政体)
        self.regime = os.path.basename(os.path.dirname(path)) if self.rel.startswith(("Scripts/", "RegimeEditor/")) else ""
        name = os.path.basename(path)[:-4]
        lib = name[len(self.culture):] if self.culture and name.startswith(self.culture) else name
        self.lib = re.sub(r"\d+$", "", lib)
        digits = re.search(r"(\d+)$", lib)
        self.part = int(digits.group(1)) if digits else 0

    def col(self, name):
        return self.head.index(name) if name in self.head else -1

    def rows(self):
        """(行号, 格子) ：有键、有逗号的数据行"""
        for i, line in enumerate(self.lines[1:], 1):
            if "," not in line:
                continue
            cells = line.split(",")
            if cells[0].strip():
                yield i, cells

    def save(self):
        text = self.nl.join(self.lines) + (self.nl if self.trailing else "")
        data = text.encode("utf-8")
        open(self.path, "wb").write((b"\xef\xbb\xbf" if self.bom else b"") + data)


def all_csvs():
    paths = sorted(glob.glob(os.path.join(LOCALES, "**", "*.csv"), recursive=True))
    for pattern in TITLE_TABLES:
        paths += sorted(glob.glob(pattern))
    for path in paths:
        c = Csv(path)
        if c.col("en") > 0 and (c.col("ch") > 0 or c.col("cz") > 0):
            yield c


def mandarin_reading(text, en, surname=False, place=False):
    """照中文发音的韩文(zh_hangul，读音要 pypinyin)；转不出来的返回 None，交给 ko_translit"""
    if HERE not in sys.path:
        sys.path.insert(0, HERE)
    import zh_hangul
    return zh_hangul.convert(text, en or None, surname=surname, place=place)


def is_name(c):
    return bool(c.culture) and bool(NAME_LIB.match(c.lib))


def plan(c, cells):
    """这一行 es、ko 各怎么来：返回 ((方式, 值或键), (方式, 值或键))，方式 = copy(已定的字) / task(要翻的任务键)"""
    en_i, ch_i, cz_i = c.col("en"), c.col("ch"), c.col("cz")
    en = cells[en_i].strip() if en_i < len(cells) else ""
    ch = cells[ch_i].strip() if 0 < ch_i < len(cells) and cells[ch_i].strip() else (cells[cz_i].strip() if 0 < cz_i < len(cells) else "")
    special = lambda v: v in ("", "_", " ") or not re.search(r"[A-Za-z㐀-鿿가-힣]", v)
    # es
    if not en or special(en):
        es = ("copy", en if en else ch)
    elif is_name(c):
        es = ("copy", en)
    else:
        es = ("task", f"es_translate||{en}|")
    # ko
    hanzi = c.culture in HANZI_CULTURES or not c.culture
    if c.regime:
        ko = ("task", f"ko_title|{c.regime}|{en}|{ch}") if (en or ch) and not special(en or ch) else ("copy", korean_reading(ch or en))
    elif not c.culture and (BOOK_LIB.match(c.lib) or LABEL_LIB.match(c.lib)) and en and not special(en):
        ko = ("task", f"ko_translate||{en}|")
    elif en and not special(en) and HAN.search(ch) and (
            c.culture and not hanzi and TRANSLIT_LIB.match(c.lib) and not (
                c.culture in HANZI_PLACE_CULTURES and HANZI_PLACE_LIB.match(c.lib))
            or c.rel.startswith("Cultures/Wilderness/") and WILD_LIB.match(c.lib)):
        ko = ("task", f"ko_translit|{c.culture or 'Wilderness'}|{en}|{ch}")
    elif c.culture in MANDARIN_CULTURES and MANDARIN_LIB.match(c.lib) and HAN.search(ch):
        simp = cells[cz_i].strip() if 0 < cz_i < len(cells) else ""
        reading = mandarin_reading(simp or ch, en, surname=bool(SURNAME_LIB.match(c.lib)), place=c.lib == "CityNames")
        ko = ("copy", reading) if reading else ("task", f"ko_translit|{c.culture}|{en}|{ch}")
    elif hanzi or not (is_name(c) or BOOK_LIB.match(c.lib)):
        source = ch if ch else en
        given = bool(GIVEN_LIB.match(c.lib))
        head = not given or c.culture in HEAD_GIVEN_CULTURES and c.part <= 1
        ko = ("copy", korean_reading(source, head=head, surname=bool(SURNAME_LIB.match(c.lib))) if HAN.search(source) else source)
    elif BOOK_LIB.match(c.lib):
        ko = ("task", f"ko_translate||{en}|") if en and not special(en) else ("copy", korean_reading(ch or en))
    else:
        ko = ("task", f"ko_translit|{c.culture}|{en}|{ch}") if en and not special(en) else ("copy", korean_reading(ch or en))
    return es, ko


def memory(lang):
    path = os.path.join(HERE, f"csv_{lang}.json")
    return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else {}


def save_memory(lang, data):
    path = os.path.join(HERE, f"csv_{lang}.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(dict(sorted(data.items())), f, ensure_ascii=False, indent=0)
        f.write("\n")


def resolve(choice, mem):
    kind, value = choice
    if kind == "copy":
        return value
    return mem.get(value)


def written(c, cells):
    """这一行已经写在 es、ko 两栏里的(手写的或上回填的)；照抄英文的西语算没写"""
    es_i, ko_i = c.col("es"), c.col("ko")
    en_i = c.col("en")
    en = cells[en_i].strip() if 0 < en_i < len(cells) else ""
    es = cells[es_i].strip() if 0 < es_i < len(cells) else ""
    ko = cells[ko_i].strip() if 0 < ko_i < len(cells) else ""
    return (es if es != en else ""), ko


def collect():
    tasks = {}
    stats = {"files": 0, "rows": 0}
    for c in all_csvs():
        stats["files"] += 1
        for _, cells in c.rows():
            stats["rows"] += 1
            en_i, ch_i = c.col("en"), c.col("ch")
            en = cells[en_i].strip() if en_i < len(cells) else ""
            ch = cells[ch_i].strip() if 0 < ch_i < len(cells) else ""
            have = written(c, cells)
            for lang, choice in enumerate(plan(c, cells)):
                if choice[0] == "task" and not have[lang]:
                    key = choice[1]
                    task = key.split("|", 1)[0]
                    culture = key.split("|")[1] if task in ("ko_translit", "ko_title") else ""
                    tasks.setdefault(key, {"task": task, "culture": culture, "lib": c.lib, "en": en,
                                           "ch": ch if task in ("ko_translit", "ko_title") else ""})
    return tasks, stats


def cmd_status():
    tasks, stats = collect()
    mem = {"es": memory("es"), "ko": memory("ko")}
    out(f"词库 {stats['files']} 份 {stats['rows']} 行")
    by = {}
    for key, t in tasks.items():
        lang = t["task"][:2]
        done = key in mem[lang]
        b = by.setdefault(t["task"], [0, 0])
        b[0] += 1
        b[1] += done
    for task, (n, done) in sorted(by.items()):
        out(f"  {task}: {n} 条，已有 {done}，待翻 {n - done}")


def cmd_export(work):
    os.makedirs(work, exist_ok=True)
    tasks, _ = collect()
    mem = {"es": memory("es"), "ko": memory("ko")}
    pending = {}
    for key, t in tasks.items():
        if key not in mem[t["task"][:2]]:
            pending.setdefault(t["task"], []).append((key, t))
    n = 0
    for task, items in sorted(pending.items()):
        items.sort(key=lambda kv: (kv[1]["culture"], kv[1]["lib"], kv[1]["en"]))
        size = CHUNK[task]
        for start in range(0, len(items), size):
            n += 1
            chunk = items[start:start + size]
            doc = {"task": task, "note": TASK_NOTES[task],
                   "items": [{"id": str(i), "culture": t["culture"], "lib": t["lib"], "en": t["en"], "ch": t["ch"]}
                             for i, (_, t) in enumerate(chunk)],
                   "keys": [k for k, _ in chunk]}
            path = os.path.join(work, f"{n:03d}.{task}.src.json")
            json.dump(doc, open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    out(f"导出 {n} 批到 {work}")


def problems(task, en, tr):
    found = []
    if not isinstance(tr, str) or not tr.strip():
        return ["空译文"]
    if "," in tr:
        found.append("有半角逗号")
    if "\n" in tr or "\r" in tr:
        found.append("有换行")
    if sorted(VAR.findall(en)) != sorted(VAR.findall(tr)) or sorted(FMT.findall(en)) != sorted(FMT.findall(tr)):
        found.append("变量或占位符不一致")
    if en.count("|") != tr.count("|"):
        found.append("| 分隔数不一致")
    if en.startswith("_") != tr.startswith("_"):
        found.append("开头的 _ 不一致")
    if en.endswith("!") != tr.endswith("!"):
        found.append("结尾的 ! 不一致(! 表示整名、不接后缀)")
    if task.startswith("ko"):
        if HAN.search(tr):
            found.append("韩语里有汉字")
        if not HANGUL.search(VAR.sub("", tr)) and re.search(r"[A-Za-z]", VAR.sub("", en)):
            found.append("韩语里没有韩文")
    if len(tr) > len(en) * 4 + 20:
        found.append("比原文长太多")
    return found


def cmd_verify(res):
    """单批自查：NNN.<任务>.out.json 对照同名 .src.json"""
    src = res[:-len(".out.json")] + ".src.json"
    doc = json.load(open(src, encoding="utf-8"))
    tr = json.load(open(res, encoding="utf-8"))
    bad = 0
    for item in doc["items"]:
        p = problems(doc["task"], item["en"], tr.get(item["id"]))
        if p:
            bad += 1
            out(f"#{item['id']} {item['en']!r} -> {tr.get(item['id'])!r}: {'；'.join(p)}")
    out(f"{os.path.basename(res)}：{len(doc['items'])} 条，不合格 {bad} 条")
    return bad


def cmd_merge(work):
    mem = {"es": memory("es"), "ko": memory("ko")}
    good = bad = 0
    for src in sorted(glob.glob(os.path.join(work, "*.src.json"))):
        res = src[:-len(".src.json")] + ".out.json"
        if not os.path.exists(res):
            out(f"缺译文 {os.path.basename(res)}")
            continue
        doc = json.load(open(src, encoding="utf-8"))
        tr = json.load(open(res, encoding="utf-8"))
        lang = doc["task"][:2]
        for item, key in zip(doc["items"], doc["keys"]):
            value = tr.get(item["id"])
            value = value.strip() if isinstance(value, str) else value
            p = problems(doc["task"], item["en"], value)
            if p:
                bad += 1
                if bad <= 40:
                    out(f"  {os.path.basename(res)} #{item['id']} {item['en']!r} -> {value!r}: {'；'.join(p)}")
                continue
            mem[lang][key] = value
            good += 1
    save_memory("es", mem["es"])
    save_memory("ko", mem["ko"])
    out(f"并入 {good} 条，不合格 {bad} 条")


def cmd_apply():
    mem = {"es": memory("es"), "ko": memory("ko")}
    changed = missing_es = missing_ko = 0
    for c in all_csvs():
        es_i, ko_i = c.col("es"), c.col("ko")
        if es_i < 0:
            c.head = c.head + ["es", "ko"]
        elif ko_i != es_i + 1 or ko_i != len(c.head) - 1:
            out(f"表头 es、ko 不在末尾，跳过 {c.rel}")
            continue
        base = len(c.head) - 2
        lines = list(c.lines)
        lines[0] = ",".join(c.head)
        for i, cells in c.rows():
            if len(cells) > len(c.head):
                out(f"  逗号比表头多 {c.rel}:{i + 1}")
                continue
            es_choice, ko_choice = plan(c, cells)
            es, ko = resolve(es_choice, mem["es"]), resolve(ko_choice, mem["ko"])
            # 已经写着的格子留着(手写的五栏)，照抄英文的西语、空着的韩语才拿译文记录填
            have_es, have_ko = written(c, cells) if es_i >= 0 else ("", "")
            if have_es:
                es = have_es
            if have_ko:
                ko = have_ko
            body = cells[:base]
            # 中间缺栏(没有繁体)的补上简体，免得 es 落进繁体栏
            while len(body) < base:
                body.append(body[c.col("cz")] if c.col("cz") > 0 and len(body) > c.col("cz") else "")
            if es is None:
                missing_es += 1
                es = cells[c.col("en")].strip()
            if ko is None or ko == "":
                missing_ko += 1
                lines[i] = ",".join(body + [es])
            else:
                lines[i] = ",".join(body + [es, ko])
        if lines != c.lines:
            c.lines = lines
            c.save()
            changed += 1
    out(f"改了 {changed} 份；西语缺译文照抄英文 {missing_es} 行，韩语缺译文留给繁体栏 {missing_ko} 行")


def cmd_check():
    errors = 0
    rows = filled = 0
    for c in all_csvs():
        if c.head[-2:] != ["es", "ko"]:
            out(f"表头没有 es,ko：{c.rel}")
            errors += 1
            continue
        es_i, ko_i = len(c.head) - 2, len(c.head) - 1
        for i, cells in c.rows():
            rows += 1
            where = f"{c.rel}:{i + 1}"
            if len(cells) > len(c.head):
                out(f"逗号比表头多 {where}")
                errors += 1
                continue
            if len(cells) > es_i and cells[es_i] == "" and cells[c.col("en")] != "":
                out(f"西语空格子 {where}")
                errors += 1
            if len(cells) > ko_i:
                filled += 1
                ko = cells[ko_i]
                if ko == "" and cells[c.col("en")] != "":
                    out(f"韩语空格子 {where}")
                    errors += 1
                elif HAN.search(ko):
                    if errors < 60:
                        out(f"韩语栏有汉字 {where}: {ko}")
                    errors += 1
    out(f"{rows} 行，韩语栏填了 {filled} 行；问题 {errors} 处")
    return errors


def main(argv):
    if not argv:
        out(__doc__ or "")
        return 1
    cmd = argv[0]
    if cmd == "status":
        cmd_status()
    elif cmd == "export":
        cmd_export(argv[1])
    elif cmd == "verify":
        return 1 if cmd_verify(argv[1]) else 0
    elif cmd == "merge":
        cmd_merge(argv[1])
    elif cmd == "apply":
        cmd_apply()
    elif cmd == "check":
        return 1 if cmd_check() else 0
    elif cmd == "read":
        out(korean_reading(argv[1], head=len(argv) < 3))
    else:
        out(f"不认识的命令 {cmd}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
