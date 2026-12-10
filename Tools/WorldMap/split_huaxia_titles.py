"""一次性：华夏帝国法理按列国细分(秦蜀汉晋齐燕楚吴越，遼即满洲照旧)，王国法理拆出魏、宋、鲁、中山、湘。

- cities.json：新增地区(王国法理)、城改属、补商丘、华夏帝国法理重写
- eras/*.json 与几个 *_source.py：政权地盘(r)、文化表里写了旧地区的，补上拆出去的新地区，地盘不变
- 唐(high_tang、charlemagne)的 core 由 hanc 改 qin(长安在秦)，曹魏的 core 由 wei 改 hanc(洛阳在汉)
- demography.py / religion.py 拆分人口与宗教(随后重跑这两个生成器)

用法：python -I -X utf8 split_huaxia_titles.py <模组目录>
"""
import glob
import json
import os
import re
import sys

# 旧地区 -> 拆出的新地区
SPLIT = {
    "henan": ["daliang", "suiyang"],
    "hebei": ["zhongshan"],
    "qilu": ["zoulu"],
    "jingchu": ["xiang"],
}

NEW_REGIONS = {
    # 插在哪个旧地区后面: 地区行
    "henan": [
        {"id": "daliang", "zh": "大梁", "en": "Daliang", "c": "Huaxia", "tw": "大梁", "t": "魏|Wei|魏"},
        {"id": "suiyang", "zh": "睢阳", "en": "Suiyang", "c": "Huaxia", "tw": "睢陽", "t": "宋|Song|宋"},
    ],
    "hebei": [{"id": "zhongshan", "zh": "常山", "en": "Changshan", "c": "Huaxia", "tw": "常山", "t": "中山|Zhongshan|中山"}],
    "qilu": [{"id": "zoulu", "zh": "邹鲁", "en": "Zoulu", "c": "Huaxia", "tw": "鄒魯", "t": "鲁|Lu|魯"}],
    "jingchu": [{"id": "xiang", "zh": "湖湘", "en": "Huxiang", "c": "Huaxia", "tw": "湖湘", "t": "湘|Xiang|湘"}],
}
RENAME_REGION = {"henan": {"zh": "河洛", "en": "Heluo", "tw": "河洛"}}

MOVE = {"kaifeng": "daliang", "xuchang": "daliang", "chen": "suiyang", "dingzhou": "zhongshan", "zhending": "zhongshan",
        "qufu": "zoulu", "changsha": "xiang", "hengyang": "xiang"}

SHANGQIU = {"id": "shangqiu", "zh": "商丘", "en": "Shangqiu", "x": 115.65, "y": 34.42, "r": "suiyang", "k": 2,
            "alt": ["1006|睢阳|Suiyang|睢陽", "1912|归德|Guide|歸德"], "tw": "商丘"}

CORES = [
    {"id": "qin", "zh": "秦", "en": "Qin", "c": "Huaxia", "cap": "xian", "r": ["guanzhong", "longxi", "hexi", "hetao"],
     "share": ["hanzhong", "qinghai"], "tx": "Huaxia", "tw": "秦"},
    {"id": "shu", "zh": "蜀", "en": "Shu", "c": "Huaxia", "cap": "chengdu", "r": ["bashu", "hanzhong", "nanzhong"],
     "tx": "Huaxia", "tw": "蜀"},
    {"id": "hanc", "zh": "漢", "en": "Han", "c": "Huaxia", "cap": "luoyang", "r": ["henan", "daliang", "suiyang"],
     "tx": "Huaxia", "tw": "漢"},
    {"id": "jin", "zh": "晋", "en": "Jin", "c": "Huaxia", "cap": "taiyuan", "r": ["hedong", "hebei"],
     "share": ["hetao", "zhongshan"], "tx": "Huaxia", "tw": "晉"},
    {"id": "qi", "zh": "齐", "en": "Qi", "c": "Huaxia", "cap": "linzi", "r": ["qilu", "zoulu", "huaisi"],
     "tx": "Huaxia", "tw": "齊"},
    {"id": "yan", "zh": "燕", "en": "Yan", "c": "Huaxia", "cap": "beijing", "r": ["youyan", "zhongshan"],
     "share": ["hebei", "liaodong", "monan"], "tx": "Huaxia", "tw": "燕"},
    {"id": "chu", "zh": "楚", "en": "Chu", "c": "Huaxia", "cap": "jiangling", "r": ["jingchu", "xiang"],
     "share": ["huaisi", "jiangxi"], "tx": "Huaxia", "tw": "楚"},
    {"id": "wu", "zh": "吴", "en": "Wu", "c": "Huaxia", "cap": "nanjing", "r": ["jiangdong", "jiangxi"],
     "share": ["huaisi"], "tx": "Huaxia", "tw": "吳"},
    {"id": "yue", "zh": "越", "en": "Yue", "c": "Huaxia", "cap": "guangzhou",
     "r": ["minyue", "lingnan", "guangxi", "qiongya", "jiaozhi"], "tx": "Huaxia", "tw": "越"},
]
OLD_HUAXIA_CORES = {"hanc", "wei", "wu", "yan"}

# 政权的 core 改指
ERA_CORE = {"high_tang.json": {"hanc": "qin"}, "charlemagne.json": {"hanc": "qin"}, "three_kingdoms.json": {"wei": "hanc"}}


def dumps(obj):
    return json.dumps(obj, ensure_ascii=False)


def expand_list(match):
    body = match.group(0)
    for old, new in SPLIT.items():
        if '"%s"' % old in body and not all('"%s"' % n in body for n in new):
            body = body.replace('"%s"' % old, ", ".join('"%s"' % x for x in [old] + new), 1)
    return body


def expand_r_lists(text):
    # "r": [...] (json) 与 r=[...] / CHINA_REGIONS = [...] (python)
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
    cores_done = False
    for line in lines:
        s = line.strip()
        if not s.startswith('{"id"'):
            out.append(line)
            continue
        comma = s.endswith(",")
        obj = json.loads(s.rstrip(","))
        indent = line[:len(line) - len(line.lstrip())]
        if "t" in obj and "x" not in obj and "cap" not in obj:  # 地区
            if obj["id"] in RENAME_REGION:
                obj.update(RENAME_REGION[obj["id"]])
            out.append(indent + dumps(obj) + ("," if comma else ""))
            for extra in NEW_REGIONS.get(obj["id"], []):
                out.append(indent + dumps(extra) + ",")
            if not comma and obj["id"] in NEW_REGIONS:
                raise SystemExit("拆分地区在地区表末尾，手动处理")
            continue
        if "cap" in obj and "x" not in obj:  # 帝国法理
            if obj["id"] in OLD_HUAXIA_CORES:
                if not cores_done:
                    for core in CORES:
                        out.append(indent + dumps(core) + ",")
                    cores_done = True
                continue
            out.append(line)
            continue
        if "x" in obj:  # 城
            if obj["id"] in MOVE:
                obj["r"] = MOVE[obj["id"]]
                line = indent + dumps(obj) + ("," if comma else "")
            out.append(line)
            if obj["id"] == "chen":
                out.append(indent + dumps(SHANGQIU) + ",")
            continue
        out.append(line)
    text = "\n".join(out)
    json.loads(text)
    open(path, "w", encoding="utf-8", newline="\n").write(text)


def fix_eras(root):
    for path in glob.glob(os.path.join(root, "WorldMaps", "eras", "*.json")):
        text = open(path, encoding="utf-8").read()
        new = expand_culture(expand_r_lists(text))
        for old, to in ERA_CORE.get(os.path.basename(path), {}).items():
            new = new.replace('"core": "%s"' % old, '"core": "%s"' % to)
        json.loads(new)
        if new != text:
            open(path, "w", encoding="utf-8", newline="\n").write(new)
            print("era", os.path.basename(path))


def fix_sources(root):
    tools = os.path.join(root, "Tools", "WorldMap")
    for name in ["mongol_song_source.py", "sino_japanese_source.py", "song_jin_source.py"]:
        path = os.path.join(tools, name)
        text = open(path, encoding="utf-8").read()
        new = expand_r_lists(text)
        if name == "sino_japanese_source.py":
            new = new.replace('"id": "hengyang", "zh": "衡阳", "en": "Hengyang", "x": 112.57, "y": 26.9, "r": "jingchu"',
                              '"id": "hengyang", "zh": "衡阳", "en": "Hengyang", "x": 112.57, "y": 26.9, "r": "xiang"')
        if new != text:
            open(path, "w", encoding="utf-8", newline="\n").write(new)
            print("source", name)


# 人口按城分(-260 117 230 750 800 1190 1628 1937)：拆出的份额
POP_SHARE = {"henan": {"daliang": 0.3, "suiyang": 0.2}, "hebei": {"zhongshan": 0.35},
             "qilu": {"zoulu": 0.2}, "jingchu": {"xiang": 0.3}}


def fix_demography(root):
    path = os.path.join(root, "Tools", "WorldMap", "demography.py")
    text = open(path, encoding="utf-8").read()
    for old, parts in POP_SHARE.items():
        m = re.search(r'^([ \t]*)"%s": \[([^\]]*)\],[ \t]*$' % old, text, flags=re.M)
        if not m:
            if all('"%s":' % p in text for p in parts):
                continue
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
    if '"daliang"' in text:
        return
    text = text.replace('"qilu": H7, "huaisi": H7, "jingchu": H7, "jiangdong": H7, "jiangxi": H7,',
                        '"qilu": H7, "huaisi": H7, "jingchu": H7, "jiangdong": H7, "jiangxi": H7,\n'
                        '    "daliang": H7, "suiyang": H7, "zhongshan": H7, "zoulu": H7, "xiang": H7,')
    if '"daliang"' not in text:
        raise SystemExit("religion.py 没改上")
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
