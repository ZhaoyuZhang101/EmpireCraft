"""一次性：华夏王国法理再细分(接 split_huaxia_titles.py)，按现有城拆出十块，不加新城。

凉→凉+敦煌，蜀→蜀+巴，滇→滇+南诏+夜郎，晋→晋+代，徐→徐+淮南，荆→荆+鄂，扬→吴+会稽，桂→桂+邕，辽东→辽东+辽西。
- cities.json：新增地区、城改属、帝国法理补上新地区
- eras/*.json 与 *_source.py：政权地盘(r)、文化表里写了旧地区的补上新地区，地盘不变；源脚本里新城的地区改过来
- demography.py 拆人口，religion.py 新地区照旧地区(随后重跑这两个生成器)

用法：python -I -X utf8 split_huaxia_kingdoms.py <模组目录>
"""
import glob
import json
import os
import re
import sys

SPLIT = {
    "hexi": ["guasha"], "bashu": ["ba"], "nanzhong": ["nanzhao", "yelang"], "hedong": ["dai"], "huaisi": ["huainan"],
    "jingchu": ["ezhou"], "jiangdong": ["kuaiji"], "guangxi": ["yongzhou"], "liaodong": ["liaoxi"],
}


def R(id, zh, en, tw, t):
    return {"id": id, "zh": zh, "en": en, "tw": tw, "t": t}


NEW_REGIONS = {
    "hexi": [R("guasha", "瓜沙", "Guasha", "瓜沙", "敦煌|Dunhuang|敦煌")],
    "bashu": [R("ba", "巴渝", "Bayu", "巴渝", "巴|Ba|巴")],
    "nanzhong": [R("nanzhao", "洱海", "Erhai", "洱海", "南诏|Nanzhao|南詔"),
                 R("yelang", "黔中", "Qianzhong", "黔中", "夜郎|Yelang|夜郎")],
    "hedong": [R("dai", "代北", "Daibei", "代北", "代|Dai|代")],
    "huaisi": [R("huainan", "淮南", "Huainan", "淮南", "淮南|Huainan|淮南")],
    "jingchu": [R("ezhou", "江夏", "Jiangxia", "江夏", "鄂|E|鄂")],
    "jiangdong": [R("kuaiji", "两浙", "Liangzhe", "兩浙", "会稽|Kuaiji|會稽")],
    "guangxi": [R("yongzhou", "邕州", "Yongzhou", "邕州", "邕|Yong|邕")],
    "liaodong": [R("liaoxi", "辽西", "Liaoxi", "遼西", "辽西|Liaoxi|遼西")],
}
RETITLE = {"jiangdong": "吴|Wu|吳"}

MOVE = {"jiuquan": "guasha", "dunhuang": "guasha", "chongqing": "ba", "langzhong": "ba", "diaoyu": "ba",
        "dali": "nanzhao", "guiyang": "yelang", "datong": "dai", "shouchun": "huainan", "yangzhou": "huainan",
        "wuchang": "ezhou", "hangzhou": "kuaiji", "shaoxing": "kuaiji", "nanning": "yongzhou", "hepu": "yongzhou",
        "ningyuan": "liaoxi", "jinzhou": "liaoxi"}

# 帝国法理：r 里旧地区后补新地区；share 追加
CORE_SHARE = {"jin": [], "wu": [], "yan": ["dai", "liaoxi"], "chu": ["huainan"]}

# 源脚本里新城的地区
SOURCE_CITY = {"ming_qing_source.py": ["ningyuan", "jinzhou"], "mongol_song_source.py": ["diaoyu"]}

POP_SHARE = {"hexi": {"guasha": 0.3}, "bashu": {"ba": 0.4}, "nanzhong": {"nanzhao": 0.3, "yelang": 0.3},
             "hedong": {"dai": 0.2}, "huaisi": {"huainan": 0.5}, "jingchu": {"ezhou": 0.3},
             "jiangdong": {"kuaiji": 0.4}, "guangxi": {"yongzhou": 0.4}, "liaodong": {"liaoxi": 0.3}}


def dumps(obj):
    return json.dumps(obj, ensure_ascii=False)


def expand_ids(ids):
    out = []
    for x in ids:
        if x not in out:
            out.append(x)
        for n in SPLIT.get(x, []):
            if n not in ids and n not in out:
                out.append(n)
    return out


def expand_list(match):
    body = match.group(0)
    for old, new in SPLIT.items():
        if '"%s"' % old in body and not all('"%s"' % n in body for n in new):
            body = body.replace('"%s"' % old, ", ".join('"%s"' % x for x in [old] + new), 1)
    return body


def expand_r_lists(text):
    text = re.sub(r'"r": \[[^\]]*\]', expand_list, text)
    text = re.sub(r'\br=\[[^\]]*\]', expand_list, text)
    text = re.sub(r'CHINA_REGIONS = \[[^\]]*\]', expand_list, text)
    return text


def expand_culture(text):
    def one(match):
        body = match.group(0)
        for old, new in SPLIT.items():
            m = re.search(r'"%s": ("[^"]*")' % old, body)
            if m and not any('"%s":' % n in body for n in new):
                body = body.replace(m.group(0), ", ".join('"%s": %s' % (x, m.group(1)) for x in [old] + new), 1)
        return body
    return re.sub(r'^  "culture": \{.*\},?$', one, text, flags=re.M)


def fix_cities(root):
    path = os.path.join(root, "WorldMaps", "cities.json")
    lines = open(path, encoding="utf-8").read().split("\n")
    out = []
    for line in lines:
        s = line.strip()
        if not s.startswith('{"id"'):
            out.append(line)
            continue
        comma = s.endswith(",")
        obj = json.loads(s.rstrip(","))
        indent = line[:len(line) - len(line.lstrip())]
        tail = "," if comma else ""
        if "t" in obj and "x" not in obj and "cap" not in obj:  # 地区
            if obj["id"] in RETITLE:
                obj["t"] = RETITLE[obj["id"]]
            out.append(indent + dumps(obj) + tail)
            if obj["id"] in NEW_REGIONS:
                if not comma:
                    raise SystemExit("拆分地区在地区表末尾，手动处理")
                for extra in NEW_REGIONS[obj["id"]]:
                    extra = dict(extra)
                    extra["c"] = obj["c"]
                    ordered = {k: extra[k] for k in ("id", "zh", "en", "c", "tw", "t")}
                    out.append(indent + dumps(ordered) + ",")
            continue
        if "cap" in obj and "x" not in obj:  # 帝国法理
            changed = False
            if any(x in SPLIT for x in obj["r"]):
                obj["r"] = expand_ids(obj["r"])
                changed = True
            for extra in CORE_SHARE.get(obj["id"], []):
                obj.setdefault("share", [])
                if extra not in obj["share"]:
                    obj["share"].append(extra)
                    changed = True
            out.append(indent + dumps(obj) + tail if changed else line)
            continue
        if "x" in obj and obj["id"] in MOVE:
            obj["r"] = MOVE[obj["id"]]
            line = indent + dumps(obj) + tail
        out.append(line)
    text = "\n".join(out)
    json.loads(text)
    open(path, "w", encoding="utf-8", newline="\n").write(text)


def fix_eras(root):
    for path in glob.glob(os.path.join(root, "WorldMaps", "eras", "*.json")):
        text = open(path, encoding="utf-8").read()
        new = expand_culture(expand_r_lists(text))
        json.loads(new)
        if new != text:
            open(path, "w", encoding="utf-8", newline="\n").write(new)
            print("era", os.path.basename(path))


def fix_sources(root):
    tools = os.path.join(root, "Tools", "WorldMap")
    for name in ["mongol_song_source.py", "sino_japanese_source.py", "song_jin_source.py", "ming_qing_source.py"]:
        path = os.path.join(tools, name)
        text = open(path, encoding="utf-8").read()
        new = expand_r_lists(text)
        for city in SOURCE_CITY.get(name, []):
            new, n = re.subn(r'(\{"id": "%s", [^}]*?"r": ")[a-z_]+(")' % city, r'\g<1>%s\2' % MOVE[city], new)
            if n != 1:
                raise SystemExit("%s 里城 %s 没改上" % (name, city))
        # 源脚本里的 r=[...] 已带上新地区，城的 "r": "liaodong" 等被 expand 误伤与否：只匹配列表，不会
        if new != text:
            open(path, "w", encoding="utf-8", newline="\n").write(new)
            print("source", name)


def fix_demography(root):
    path = os.path.join(root, "Tools", "WorldMap", "demography.py")
    text = open(path, encoding="utf-8").read()
    for old, parts in POP_SHARE.items():
        if all('"%s":' % p in text for p in parts):
            continue
        m = re.search(r'^([ \t]*)"%s": \[([^\]]*)\],[ \t]*$' % old, text, flags=re.M)
        if not m:
            raise SystemExit("demography 找不到 " + old)
        row = [int(x) for x in m.group(2).split(",")]
        indent = m.group(1)
        rows = {}
        rest = row[:]
        for name, share in parts.items():
            rows[name] = [int(round(v * share / 5.0) * 5) for v in row]
            rest = [a - b for a, b in zip(rest, rows[name])]
        lines = ['%s"%s": [%s],' % (indent, old, ", ".join(map(str, rest)))]
        lines += ['%s"%s": [%s],' % (indent, n, ", ".join(map(str, r))) for n, r in rows.items()]
        text = text[:m.start()] + "\n".join(lines) + text[m.end():]
    open(path, "w", encoding="utf-8", newline="\n").write(text)


def fix_religion(root):
    path = os.path.join(root, "Tools", "WorldMap", "religion.py")
    text = open(path, encoding="utf-8").read()
    if "# 王国法理细分" in text:
        return
    anchor = "\n\ndef main():"
    pairs = ", ".join('"%s": "%s"' % (n, old) for old, news in SPLIT.items() for n in news)
    block = ("\n# 王国法理细分：拆出的地区照原地区\nfor _new, _old in {%s}.items():\n    REGIONS[_new] = REGIONS[_old]\n" % pairs)
    if text.count(anchor) != 1:
        raise SystemExit("religion.py 找不到 main")
    text = text.replace(anchor, block + anchor)
    open(path, "w", encoding="utf-8", newline="\n").write(text)


def main():
    root = sys.argv[1]
    fix_cities(root)
    fix_eras(root)
    fix_sources(root)
    fix_demography(root)
    fix_religion(root)
    print("ok")


if __name__ == "__main__":
    main()
