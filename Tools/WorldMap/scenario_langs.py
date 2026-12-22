"""预设剧本(WorldMaps)里上界面的名字和文字补西语 es、韩语 ko(用户 2026-12-22"预设剧本名字也补上西语韩语"，范围是全部上界面的字)。

两种写法(游戏里 WorldMapData.Pick / PickParts 读，没写的西语用英文、韩语用繁体再转读音)：
  - "简体|英文|繁体" 的字段(人名姓 fam、名 giv、头衔、年号、党名、旧称 alt、大事记 ev、事件文字 text……)后面接 "|西语|韩语"；
    带年份前缀的("到某年|简体|英文|繁体"、"630~|…")照样接在最后。
  - 有 zh、en、tw 字段的对象(地区、城、国家、帝国法理、王国法理、王朝、无人区、山口、剧本本身)加 es、ko 字段；
    剧本简介 dzh、den、dtw 加 des、dko。

怎么填(和名字词库同一套，见 Tools/LocaleSync/csv_columns.py 开头、es_glossary.md、ko_glossary.md)：
  - 韩语：中国、朝鲜一系(HANZI_CULTURES)的人名、地名、国号、官名照读音表把繁体转成韩文(和显示时的转换一致)；
    别的文化的专名、描述性的名字、整句交给子代理翻(外来语写法、日本照日语读音……)。
  - 西语：人名、年号照抄英文；别的名字和整句交给子代理翻(拼音、罗马字的专名照英文，通用词照译，地名有通行西语写法的用西语)。
  - 已经写了的西语、韩语不动，只补空着的。

改文件只替换那一个字符串、插入新字段，别处逐字节不动(各文件由不同的生成脚本写，格式不一)。
译文记在本目录的 scenario_es.json、scenario_ko.json(键 = 类别|文化|简体|英文)，生成脚本重跑以后再 apply 一遍就补回去。

用法(工作目录放在仓库外)：
  python Tools/WorldMap/scenario_langs.py status                各文件要补多少、还缺多少译文
  python Tools/WorldMap/scenario_langs.py export <工作目录>      要翻的拆成 NNN.src.json(照文件里的说明翻成同目录的 NNN.out.json)
  python Tools/WorldMap/scenario_langs.py verify <NNN.out.json>  单批自查
  python Tools/WorldMap/scenario_langs.py merge <工作目录>       校验通过的记进 scenario_es.json、scenario_ko.json
  python Tools/WorldMap/scenario_langs.py apply                  写进各剧本文件
  python Tools/WorldMap/scenario_langs.py check                  整体校验：都补齐了、韩语没有汉字、西语没有汉字、JSON 读得回
"""
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Tools", "LocaleSync"))
import csv_columns as cc  # noqa: E402  读音表、韩文判断与名字词库同一套

MEM = {"es": os.path.join(HERE, "scenario_es.json"), "ko": os.path.join(HERE, "scenario_ko.json")}
CSV_KO = os.path.join(ROOT, "Tools", "LocaleSync", "csv_ko.json")
HANZI = cc.HANZI_CULTURES
HAN = cc.HAN
HANGUL = cc.HANGUL
# 年份前缀："-771"、"630~"、"100~600"、"~1200"
YEAR = re.compile(r"^\s*-?\d*\s*(~\s*-?\d*)?\s*$")
WIDE_PUNCT = re.compile(r"[、，。：；！？（）【】《》「」『』]")
CHUNK = 220


def out(text):
    sys.stdout.buffer.write((text + "\n").encode("utf-8"))


def targets():
    files = ["cities.json", "history.json", "wilderness.json", "plateau_passes.json", "religions.json"]
    files = [os.path.join(ROOT, "WorldMaps", f) for f in files]
    files += sorted(glob.glob(os.path.join(ROOT, "WorldMaps", "eras", "*.json")))
    return [f for f in files if os.path.exists(f)]


def rel(path):
    return os.path.relpath(path, ROOT).replace("\\", "/")


# ---------- 带位置的 JSON 读法 ----------

class Node:
    __slots__ = ("kind", "start", "end", "members", "items", "value")

    def __init__(self, kind, start):
        self.kind, self.start, self.end = kind, start, start
        self.members, self.items, self.value = None, None, None


def scan(text):
    n = len(text)

    def ws(i):
        while i < n and text[i] in " \t\r\n":
            i += 1
        return i

    def string_end(i):
        i += 1
        while True:
            c = text[i]
            if c == "\\":
                i += 2
            elif c == '"':
                return i + 1
            else:
                i += 1

    def value(i):
        c = text[i]
        if c == "{":
            node = Node("obj", i)
            node.members = []
            i += 1
            while True:
                j = ws(i)
                if text[j] == "}":
                    node.end = j + 1
                    return node, j + 1
                gap = text[i:j]
                ke = string_end(j)
                key = json.loads(text[j:ke])
                k = ws(ke)
                assert text[k] == ":", (k, text[k - 20:k + 20])
                v, i = value(ws(k + 1))
                node.members.append((key, j, v, gap))
                i = ws(i)
                if text[i] == ",":
                    i += 1
                    continue
                assert text[i] == "}", (i, text[i - 20:i + 20])
                node.end = i + 1
                return node, i + 1
        if c == "[":
            node = Node("arr", i)
            node.items = []
            i = ws(i + 1)
            if text[i] == "]":
                node.end = i + 1
                return node, i + 1
            while True:
                v, i = value(ws(i))
                node.items.append(v)
                i = ws(i)
                if text[i] == ",":
                    i += 1
                    continue
                assert text[i] == "]", (i, text[i - 20:i + 20])
                node.end = i + 1
                return node, i + 1
        if c == '"':
            node = Node("str", i)
            node.end = string_end(i)
            node.value = json.loads(text[i:node.end])
            return node, node.end
        node = Node("lit", i)
        j = i
        while j < n and text[j] not in ",]} \t\r\n":
            j += 1
        node.end = j
        return node, j

    root, _ = value(ws(0))
    return root


def member(node, key):
    for k, _, v, _ in node.members or []:
        if k == key:
            return v
    return None


def literal(node):
    return node.value if node is not None and node.kind == "str" else None


# ---------- 找要补的地方 ----------

class Slot:
    """一处要补的：pipe = 竖线名字的字符串；obj = 带 zh/en/tw 字段的对象；desc = 剧本简介 dzh/den/dtw。"""
    __slots__ = ("file", "kind", "node", "role", "culture", "zh", "en", "tw", "es", "ko", "prefix", "surname", "fields", "owner")

    def __init__(self, **kw):
        for k in self.__slots__:
            setattr(self, k, kw.get(k))

    def key(self):
        return f"{self.role}|{self.culture or ''}|{self.zh}|{self.en}"


def split_pipe(text):
    """"简体|英文|繁体[|西语|韩语]" 或 "年份|简体|英文|繁体[…]" → (前缀, [名字各段])；不是名字的返回 None。"""
    if not isinstance(text, str) or text.count("|") < 1:
        return None
    parts = text.split("|")
    prefix = None
    if len(parts) >= 3 and parts[0].strip() and YEAR.match(parts[0]):
        prefix, parts = parts[0], parts[1:]
    if len(parts) < 3 or len(parts) > 5:
        return None
    if not (HAN.search(parts[0]) or HAN.search(parts[2])):
        return None
    return prefix, parts


ROLE_BY_KEY = {"fam": "fam", "giv": "giv", "ev": "sent", "text": "sent"}


def collect(path):
    # 不转换换行(history.json 在工作区是 CRLF)，位置和写回都照原样
    text = open(path, encoding="utf-8-sig", newline="").read()
    root = scan(text)
    data = json.loads(text)
    name = rel(path)
    slots = []
    regions = {}
    cities = {}
    if name.endswith("cities.json"):
        regions = {r["id"]: r.get("c", "") for r in data.get("regions", [])}
    else:
        base = json.load(open(os.path.join(ROOT, "WorldMaps", "cities.json"), encoding="utf-8-sig"))
        regions = {r["id"]: r.get("c", "") for r in base.get("regions", [])}
        cities = {c["id"]: c.get("r", "") for c in base.get("cities", [])}
    era_culture = data.get("culture", {}) if "/eras/" in name else {}
    # 人名属于哪国(国家、王朝的英文名)：同一文化同名的人各国读法不同(英格兰的 Charles 찰스、法国的 샤를)，见 KO_BY_OWNER
    owner = [None]

    def region_culture(region):
        return era_culture.get(region) or regions.get(region, "")

    def add_pipe(node, key, culture, role=None, surname=None):
        sp = split_pipe(node.value)
        if not sp:
            return
        prefix, parts = sp
        role = role or ROLE_BY_KEY.get(key, "name")
        slots.append(Slot(file=name, kind="pipe", node=node, role=role, culture=culture, zh=parts[0], en=parts[1], tw=parts[2],
                          es=parts[3] if len(parts) > 3 else None, ko=parts[4] if len(parts) > 4 else None, prefix=prefix,
                          surname=surname, owner=owner[0]))

    def add_obj(node, culture):
        zh, en = literal(member(node, "zh")), literal(member(node, "en"))
        if zh and en is not None:
            tw = literal(member(node, "tw")) or zh
            slots.append(Slot(file=name, kind="obj", node=node, role="name", culture=culture, zh=zh, en=en or zh, tw=tw,
                              es=literal(member(node, "es")), ko=literal(member(node, "ko")), fields=("zh", "en", "tw", "es", "ko")))
        dzh, den = literal(member(node, "dzh")), literal(member(node, "den"))
        if dzh and den:
            slots.append(Slot(file=name, kind="desc", node=node, role="sent", culture=None, zh=dzh, en=den,
                              tw=literal(member(node, "dtw")) or dzh, es=literal(member(node, "des")), ko=literal(member(node, "dko")),
                              fields=("dzh", "den", "dtw", "des", "dko")))

    def walk(node, culture, key=None, role=None, surname=None):
        if node.kind == "str":
            add_pipe(node, key, culture, role, surname)
        elif node.kind == "arr":
            for item in node.items:
                walk(item, culture, key, role, surname)
        elif node.kind == "obj":
            add_obj(node, culture)
            for k, _, v, _ in node.members:
                if k.startswith("_") or k in ("zh", "en", "tw", "es", "ko", "dzh", "den", "dtw", "des", "dko"):
                    continue
                walk(v, culture, k, role, surname)

    top = root.members
    for key, _, node, _ in top:
        if key.startswith("_"):
            continue
        if name.endswith("cities.json") and key == "tianxia":
            for tx, _, v, _ in node.members:
                walk(v, "Huaxia" if tx == "Huaxia" else tx, tx)
        elif name.endswith("cities.json") and key in ("regions", "cores"):
            for item in node.items:
                walk(item, literal(member(item, "c")) or "")
        elif name.endswith("cities.json") and key == "cities":
            for item in node.items:
                walk(item, regions.get(literal(member(item, "r")) or "", ""))
        elif name.endswith("history.json") and key == "dynasties":
            for d in node.items:
                culture = literal(member(d, "c")) or ""
                owner[0] = literal(member(d, "en"))
                fam = split_pipe(literal(member(d, "fam")) or "")
                surname = fam[1][0] if fam else None
                add_obj(d, culture)
                for k, _, v, _ in d.members:
                    if k in ("rulers", "people"):
                        for person in v.items:
                            add_obj(person, culture)
                            for pk, _, pv, _ in person.members:
                                if pk == "n":
                                    walk(pv, culture, pk, "full", surname)
                                elif not pk.startswith("_"):
                                    walk(pv, culture, pk)
                    elif not k.startswith("_") and k not in ("zh", "en", "tw"):
                        walk(v, culture, k)
        elif name.endswith("wilderness.json") and key == "units":
            for unit in node.items:
                add_obj(unit, None)
                for k, _, v, _ in unit.members:
                    if k == "c" and v.kind == "obj":
                        for cul, _, cv, _ in v.members:
                            walk(cv, cul, "c")
                    elif not k.startswith("_") and k not in ("zh", "en", "tw", "es", "ko"):
                        walk(v, None, k)
        elif "/eras/" in name and key == "polities":
            for polity in node.items:
                owner[0] = literal(member(polity, "en"))
                walk(polity, literal(member(polity, "c")) or "")
            owner[0] = None
        elif "/eras/" in name and key == "titles":
            for title in node.items:
                cap = literal(member(title, "cap")) or ""
                walk(title, region_culture(cities.get(cap, "")))
        elif "/eras/" in name and key == "cores":
            for core in node.items:
                rs = member(core, "r")
                first = literal(rs.items[0]) if rs is not None and rs.kind == "arr" and rs.items else ""
                walk(core, region_culture(first or ""))
        else:
            walk(node, None, key)
        owner[0] = None
    # 剧本本身(名字、简介)
    add_obj(root, None)
    return text, root, slots


# ---------- 译文 ----------

def load_mem():
    mem = {}
    for lang, path in MEM.items():
        mem[lang] = json.load(open(path, encoding="utf-8")) if os.path.exists(path) else {}
    return mem


_CSV_KO = None


def csv_ko():
    global _CSV_KO
    if _CSV_KO is None:
        _CSV_KO = json.load(open(CSV_KO, encoding="utf-8")) if os.path.exists(CSV_KO) else {}
    return _CSV_KO


# 人名、年号、单字法理名：英文就是专名(拼音、罗马字、西文名)，西语照抄；带 the、of 这类通用词的交给子代理
PROPER_ROLES = {"fam", "giv", "full"}
PROPER_KEYS = ("era_name",)
PINYIN = re.compile(r"[A-Z][a-zāáǎàēéěèīíǐìōóǒòūúǔùǖǘǚǜü']+")
NAME_PARTICLES = {"al", "el", "ibn", "bin", "bint", "ben", "von", "van", "der", "den", "de", "da", "di", "du", "le", "la", "des", "del",
                  "y", "zu", "ap", "ad", "ud", "ul", "ha", "bar", "abu", "ab", "o"}


def plain_proper(en):
    for word in re.split(r"[\s\-]+", en.strip()):
        bare = word.strip("()'\".,")
        if not bare:
            continue
        if re.fullmatch(r"[IVXLC]+", bare):
            continue
        if bare[0].islower() and bare.lower() not in NAME_PARTICLES:
            return False
        if bare.lower() in ("the", "of", "and"):
            return False
    return True


# 读音表(KoreanReading.Data.cs)逐字读，下面这几处照韩语标准写法另改(显示时的转换还是表里的读法)
HAN_WORDS = {"契丹": "거란", "韃靼": "달단", "汴": "변"}


def yeol_yul(text):
    """韩文正字法：元音或 ㄴ 收音后的"렬、률"写"열、율"(耶律 야율、規律 규율)。"""
    out = []
    for c in text:
        code = ord(c) - 0xAC00
        if out and 0 <= code < 11172 and code // 588 == 5 and code % 28 == 8 and code % 588 // 28 in (6, 17):
            prev = ord(out[-1]) - 0xAC00
            if 0 <= prev < 11172 and prev % 28 in (0, 4):
                c = chr(0xAC00 + (11 * 21 + code % 588 // 28) * 28 + 8)
        out.append(c)
    return "".join(out)


def han_reading(slot):
    """中国、朝鲜一系的名字照读音表转韩文；转不全(表里没有的字)返回 None。"""
    tw = slot.tw or slot.zh
    for word, reading in HAN_WORDS.items():
        tw = tw.replace(word, reading)
    korea = slot.culture == "Korea"
    if slot.role == "fam":
        text = cc.korean_reading(tw, head=True, surname=True)
    elif slot.role == "giv":
        text = cc.korean_reading(tw, head=korea)
    elif slot.role == "full":
        sur = slot.surname
        if sur and slot.zh.startswith(sur) and len(slot.zh) > len(sur):
            cut = len(sur)
            text = cc.korean_reading(tw[:cut], head=True, surname=True) + cc.korean_reading(tw[cut:], head=korea)
        elif korea and len(tw) >= 2:
            text = cc.korean_reading(tw[:1], head=True, surname=True) + cc.korean_reading(tw[1:], head=True)
        else:
            text = cc.korean_reading(tw, head=True, surname=True)
    else:
        text = cc.korean_reading(tw, head=True)
    text = yeol_yul(text)
    return None if HAN.search(text) else text


# 同一文化里同名、各国读法不同的人名：(键, 所属国家的英文名) → 韩语
KO_BY_OWNER = {
    ("giv|Frankish|查理|Charles", "England"): "찰스",
    ("giv|Frankish|腓力|Philip", "Spain"): "펠리페",
    ("giv|Frankish|威廉|William", "Achaea"): "기욤",
}


def wanted(slot, mem):
    """(西语, 韩语)：已有的照旧；记录里有的、照抄、读音转的补上；还没有的为 None。"""
    es, ko = slot.es or None, slot.ko or None
    key = slot.key()
    if ko is None and slot.owner:
        ko = KO_BY_OWNER.get((key, slot.owner))
    if es is None:
        if slot.role in PROPER_ROLES and plain_proper(slot.en):
            es = slot.en
        elif slot.role == "name" and slot.culture in HANZI and PINYIN.fullmatch(slot.en or ""):
            es = slot.en  # 一个词的拼音地名、国名(Luoyang、Chang'an)
        else:
            es = mem["es"].get(key)
    if ko is None:
        if slot.role != "sent" and slot.culture in HANZI:
            ko = han_reading(slot)
        if ko is None:
            ko = mem["ko"].get(key)
        if ko is None and slot.role in ("fam", "giv", "full", "name") and slot.culture:
            ko = csv_ko().get(f"ko_translit|{slot.culture}|{slot.en}|{slot.tw}")
    return es, ko


# ---------- 子命令 ----------

def all_slots():
    result = []
    for path in targets():
        text, root, slots = collect(path)
        result.append((path, text, root, slots))
    return result


def cmd_status():
    mem = load_mem()
    tot = miss_es = miss_ko = done = 0
    for path, _, _, slots in all_slots():
        n = len(slots)
        m_es = m_ko = d = 0
        for s in slots:
            es, ko = wanted(s, mem)
            m_es += es is None
            m_ko += ko is None
            d += bool(s.es) and bool(s.ko)
        tot += n
        miss_es += m_es
        miss_ko += m_ko
        done += d
        out(f"{rel(path):40s} {n:5d} 处  已写 {d:5d}  缺西语 {m_es:5d}  缺韩语 {m_ko:5d}")
    out(f"合计 {tot} 处，已写 {done}，缺西语 {miss_es}，缺韩语 {miss_ko}")


NOTES = (
    "把剧本里的名字和文字译成西班牙语(es)和韩语(ko)。每项给了简体 zh、英文 en、繁体 tw，kind 说明是什么，culture 是哪种文化(空的看名字自己判断)，"
    "need 是要译的语言(只写 need 里的)。\n"
    "kind=name/fam/giv/full(名字：国号、地名、城名、山川、头衔、党名、朝代、人名)：\n"
    "  es：照英文译。中、日、朝、越等亚洲拼音或罗马字的人名、地名、国号、朝代名照英文原样(Han、Chang'an、Tokugawa、Goguryeo)；"
    "西方和其它地区的人名照英文拼法；国家、地区、城市、河山等地名有通行西语写法的用西语写法(Greece→Grecia、Rome→Roma、London→Londres、"
    "Cyprus→Chipre、Byzantium→Bizancio)，没有的照英文；通用词照译(Kingdom of X→Reino de X、Northern Wei→Wei del Norte、Han Wall→Muralla Han、"
    "Chairman→Presidente、Communist Party of China→Partido Comunista de China)。专名首字母大写；简短。\n"
    "  ko：写成韩文(한글)，不许有汉字。中国、朝鲜的人名、地名、国号、朝代、官名照韩语汉字音读繁体 tw，不加空格(長安→장안、唐太宗→당태종、"
    "太行山→태행산)；外国专名用韩国通行的外来语写法(罗马→로마、法兰西→프랑스、拜占庭→비잔티움、成吉思汗→칭기즈 칸)：日本、琉球照日语读音"
    "(德川家康→도쿠가와 이에야스、江户→에도)，越南照越南语，满洲照满语(努尔哈赤→누르하치)，藏照藏语，蒙古、突厥照原语，希腊照古希腊语惯例，"
    "西欧照各自语言；描述性的部分照意思翻(王国 왕국、帝国 제국、山脉 산맥、沙漠 사막、英属 영국령、共和国 공화국)。\n"
    "kind=sent(大事记、事件文字、剧本简介，整句)：es 照英文译成书面西语；ko 照中文 zh 译成韩语，用 하다체 书面语(~했다、~이다)，"
    "原文是短标题的译成简短的名词形或 하다체；专名写法同上；不许有汉字，标点用半角(, . : ; ( ))或韩语习惯。\n"
    "都不许出现竖线 |、换行；不加解释和括号说明。输出写成同名的 .out.json：{\"编号\": {\"es\": \"…\", \"ko\": \"…\"}}，编号一个不少。")


def pending(mem):
    """还缺译文的(去重)：键 → 条目。"""
    items = {}
    for _, _, _, slots in all_slots():
        for s in slots:
            es, ko = wanted(s, mem)
            need = [l for l, v in (("es", es), ("ko", ko)) if v is None]
            if not need:
                continue
            key = s.key()
            item = items.setdefault(key, {"kind": s.role, "culture": s.culture or "", "zh": s.zh, "en": s.en, "tw": s.tw, "need": []})
            for l in need:
                if l not in item["need"]:
                    item["need"].append(l)
    return items


def cmd_export(work):
    os.makedirs(work, exist_ok=True)
    mem = load_mem()
    items = pending(mem)
    # 整句和名字分开批，同文化的排在一起
    order = sorted(items.items(), key=lambda kv: (kv[1]["kind"] == "sent", kv[1]["culture"], kv[1]["zh"]))
    batch, n = [], 0
    for key, item in order:
        batch.append((key, item))
        size = sum(len(i["zh"]) + len(i["en"]) for _, i in batch)
        if len(batch) >= CHUNK or size > 9000:
            n += 1
            write_batch(work, n, batch)
            batch = []
    if batch:
        n += 1
        write_batch(work, n, batch)
    out(f"{len(items)} 条，{n} 批 → {work}")


def write_batch(work, n, batch):
    doc = {"notes": NOTES, "items": {}, "keys": {}}
    for i, (key, item) in enumerate(batch, 1):
        doc["items"][str(i)] = item
        doc["keys"][str(i)] = key
    with open(os.path.join(work, f"{n:03d}.src.json"), "w", encoding="utf-8") as f:
        json.dump(doc, f, ensure_ascii=False, indent=1)


def problems(src, res):
    bad = []
    for i, item in src["items"].items():
        r = res.get(i)
        if not isinstance(r, dict):
            bad.append(f"{i} 缺")
            continue
        for l in item["need"]:
            v = r.get(l)
            if not isinstance(v, str) or not v.strip():
                bad.append(f"{i} {l} 空")
                continue
            if "|" in v or "\n" in v:
                bad.append(f"{i} {l} 有竖线或换行：{v}")
            if HAN.search(v):
                bad.append(f"{i} {l} 有汉字：{v}")
            if l == "ko" and not HANGUL.search(v):
                bad.append(f"{i} ko 没有韩文：{v}")
            if l == "ko" and WIDE_PUNCT.search(v):
                bad.append(f"{i} ko 有全角标点：{v}")
            if item["kind"] != "sent" and len(v) > 3 * max(len(item["en"]), len(item["zh"]) * 2) + 12:
                bad.append(f"{i} {l} 太长：{v}")
    return bad


def cmd_verify(path):
    src = json.load(open(path.replace(".out.json", ".src.json"), encoding="utf-8"))
    res = json.load(open(path, encoding="utf-8"))
    bad = problems(src, res)
    for b in bad[:60]:
        out(b)
    out(f"{len(src['items'])} 条，问题 {len(bad)} 处")
    return not bad


def cmd_merge(work):
    mem = load_mem()
    added = skipped = 0
    for src_path in sorted(glob.glob(os.path.join(work, "*.src.json"))):
        out_path = src_path.replace(".src.json", ".out.json")
        if not os.path.exists(out_path):
            out(f"没有译文：{os.path.basename(out_path)}")
            continue
        src = json.load(open(src_path, encoding="utf-8"))
        res = json.load(open(out_path, encoding="utf-8"))
        bad = problems(src, res)
        bad_ids = {b.split(" ")[0] for b in bad}
        for i, item in src["items"].items():
            if i in bad_ids:
                skipped += 1
                continue
            key = src["keys"][i]
            for l in item["need"]:
                mem[l][key] = res[i][l].strip()
                added += 1
        if bad:
            out(f"{os.path.basename(out_path)}：{len(bad)} 处有问题没收(重翻这几条再 merge)")
    for lang, path in MEM.items():
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(dict(sorted(mem[lang].items())), f, ensure_ascii=False, indent=0)
            f.write("\n")
    out(f"记下 {added} 条译文，{skipped} 条没收")


def edits_for(text, slots, mem):
    edits = []
    missing = 0
    for s in slots:
        es, ko = wanted(s, mem)
        if es is None or ko is None:
            missing += 1
            continue
        if s.kind == "pipe":
            parts = s.node.value.split("|")
            prefix = [parts[0]] if s.prefix is not None else []
            names = parts[len(prefix):]
            new = names[:3] + [names[3] if len(names) > 3 and names[3] else es, names[4] if len(names) > 4 and names[4] else ko]
            value = "|".join(prefix + new)
            if value != s.node.value:
                edits.append((s.node.start, s.node.end, json.dumps(value, ensure_ascii=False)))
            continue
        fzh, fen, ftw, fes, fko = s.fields
        members = s.node.members
        names = [m[0] for m in members]
        add = []
        for field, val in ((fes, es), (fko, ko)):
            node = member(s.node, field)
            if node is None:
                add.append((field, val))
            elif node.kind == "str" and not node.value:
                edits.append((node.start, node.end, json.dumps(val, ensure_ascii=False)))
        if not add:
            continue
        anchor = ftw if ftw in names else fen if fen in names else fzh
        idx = names.index(anchor)
        gap = members[idx][3] if idx > 0 else (members[idx + 1][3] if idx + 1 < len(members) else " ")
        if fes in names:
            idx = max(idx, names.index(fes))
        anchor_end = members[idx][2].end
        piece = "".join("," + gap + json.dumps(field, ensure_ascii=False) + ": " + json.dumps(val, ensure_ascii=False) for field, val in add)
        edits.append((anchor_end, anchor_end, piece))
    return edits, missing


def splice(text, edits):
    for start, end, piece in sorted(edits, key=lambda e: (e[0], e[1]), reverse=True):
        text = text[:start] + piece + text[end:]
    return text


def cmd_apply():
    mem = load_mem()
    total = missing_all = 0
    for path, text, root, slots in all_slots():
        edits, missing = edits_for(text, slots, mem)
        missing_all += missing
        if not edits:
            continue
        new = splice(text, edits)
        json.loads(new)  # 写坏了就别写
        raw = open(path, "rb").read()
        bom = raw.startswith(b"\xef\xbb\xbf")
        tmp = path + ".langs_tmp"
        with open(tmp, "wb") as f:
            f.write((b"\xef\xbb\xbf" if bom else b"") + new.encode("utf-8"))
        os.replace(tmp, path)
        total += len(edits)
        out(f"{rel(path)}：改 {len(edits)} 处")
    out(f"合计改 {total} 处；还缺译文 {missing_all} 处")


def cmd_check():
    bad = 0
    for path, text, root, slots in all_slots():
        for s in slots:
            where = f"{rel(path)} {s.zh[:20]}"
            if not s.es or not s.ko:
                out(f"没补齐 {where}")
                bad += 1
                continue
            if HAN.search(s.ko) or not HANGUL.search(s.ko):
                out(f"韩语不对 {where}: {s.ko}")
                bad += 1
            if HAN.search(s.es):
                out(f"西语有汉字 {where}: {s.es}")
                bad += 1
    out(f"问题 {bad} 处")
    return bad == 0


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "status"
    if cmd == "status":
        cmd_status()
    elif cmd == "export":
        cmd_export(sys.argv[2])
    elif cmd == "verify":
        sys.exit(0 if cmd_verify(sys.argv[2]) else 1)
    elif cmd == "merge":
        cmd_merge(sys.argv[2])
    elif cmd == "apply":
        cmd_apply()
    elif cmd == "check":
        sys.exit(0 if cmd_check() else 1)
    else:
        out(__doc__)


if __name__ == "__main__":
    main()
