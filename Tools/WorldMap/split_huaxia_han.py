"""一次性：漢帝国法理挪到汉水汉中，中原另立周(接 split_huaxia_kingdoms.py)。

- 新王国法理「宛」(南襄)：南阳(原属河洛)、襄阳(原属荆楚)
- 漢：首府汉中，汉中+宛，两块都兼属蜀；周：首府洛阳，韩魏宋
- 蜀不再正领汉中(改兼属)；楚兼属宛
- eras/*.json：政权地盘里有河洛/荆楚的补上宛，并把原来归它的南阳/襄阳点名，开局地盘不变；三国魏改挂周
- 源脚本只补地盘里的宛与点名城(手工核对)，demography/religion 补宛

用法：python -I -X utf8 split_huaxia_han.py <模组目录>
"""
import glob
import json
import os
import re
import sys

WAN = {"id": "wan", "zh": "南襄", "en": "Nanxiang", "c": "Huaxia", "tw": "南襄", "t": "宛|Wan|宛"}
PIN = {"henan": "nanyang", "jingchu": "xiangyang"}


def dumps(obj):
    return json.dumps(obj, ensure_ascii=False)


def fix_cities(root):
    path = os.path.join(root, "WorldMaps", "cities.json")
    lines = open(path, encoding="utf-8").read().split("\n")
    out = []
    for line in lines:
        s = line.strip()
        if not s.startswith('{"id"'):
            out.append(line)
            continue
        tail = "," if s.endswith(",") else ""
        indent = line[:len(line) - len(line.lstrip())]
        obj = json.loads(s.rstrip(","))
        oid = obj["id"]
        if "t" in obj and "x" not in obj and "cap" not in obj:
            out.append(line)
            if oid == "jingchu":
                out.append(indent + dumps(WAN) + ",")
            continue
        if "cap" in obj and "x" not in obj:
            if oid == "hanc":
                zhou = {"id": "zhou", "zh": "周", "en": "Zhou", "c": "Huaxia", "cap": "luoyang",
                        "r": ["henan", "daliang", "suiyang"], "tx": "Huaxia", "tw": "周"}
                obj = {"id": "hanc", "zh": "漢", "en": "Han", "c": "Huaxia", "cap": "hanzhong",
                       "r": ["hanzhong", "wan"], "tx": "Huaxia", "tw": "漢"}
                out.append(indent + dumps(obj) + ",")
                out.append(indent + dumps(zhou) + tail)
                continue
            if oid == "shu":
                obj["r"] = [r for r in obj["r"] if r != "hanzhong"]
                obj["share"] = obj.get("share", []) + ["hanzhong", "wan"]
            elif oid == "chu":
                obj["share"] = obj["share"] + ["wan"]
            else:
                out.append(line)
                continue
            out.append(indent + dumps(reorder(obj)) + tail)
            continue
        if "x" in obj and oid == "nanyang":
            obj["r"], obj["share"] = "wan", ["henan"]
            line = indent + dumps(obj) + tail
        elif "x" in obj and oid == "xiangyang":
            obj["r"], obj["share"] = "wan", ["jingchu", "hanzhong"]
            line = indent + dumps(obj) + tail
        out.append(line)
    text = "\n".join(out)
    json.loads(text)
    open(path, "w", encoding="utf-8", newline="\n").write(text)


def reorder(obj):
    keys = ["id", "zh", "en", "c", "cap", "r", "share"]
    res = {k: obj[k] for k in keys if k in obj}
    res.update({k: v for k, v in obj.items() if k not in res})
    return res


def fix_eras(root):
    for path in glob.glob(os.path.join(root, "WorldMaps", "eras", "*.json")):
        text = open(path, encoding="utf-8").read()
        data = json.loads(text)
        explicit = {}
        for p in data.get("polities", []):
            for c in p.get("cities", []) + [p.get("cap")]:
                explicit.setdefault(c, p["id"])
        lines = text.split("\n")
        changed = False
        for i, line in enumerate(lines):
            s = line.strip()
            if not s.startswith('{"id"') or '"r": [' not in s or '"cap"' not in s:
                continue
            obj = json.loads(s.rstrip(","))
            regs = obj.get("r", [])
            hit = [r for r in PIN if r in regs]
            if not hit or obj["id"] not in {p["id"] for p in data.get("polities", [])}:
                continue
            if "wan" not in regs:
                at = max(regs.index(r) for r in hit) + 1
                regs.insert(at, "wan")
            pins = obj.setdefault("cities", [])
            for r in hit:
                city = PIN[r]
                owner = explicit.get(city)
                if owner is None and city not in pins:
                    pins.append(city)
                    explicit[city] = obj["id"]
            if obj["id"] == "wei" and obj.get("core") == "hanc" and os.path.basename(path) == "three_kingdoms.json":
                obj["core"] = "zhou"
            tail = "," if s.endswith(",") else ""
            lines[i] = line[:len(line) - len(line.lstrip())] + dumps(obj) + tail
            changed = True
            print(os.path.basename(path), obj["id"], hit)
        if changed:
            new = "\n".join(lines)
            new = re.sub(r'^(  "culture": \{.*)"jingchu": ("[^"]*")', lambda m: m.group(0) + ', "wan": ' + m.group(2), new, flags=re.M) \
                if '"wan":' not in new else new
            json.loads(new)
            open(path, "w", encoding="utf-8", newline="\n").write(new)


def fix_demography(root):
    path = os.path.join(root, "Tools", "WorldMap", "demography.py")
    text = open(path, encoding="utf-8").read()
    if '"wan":' in text:
        return
    rows = {}
    for name, share in (("henan", 0.25), ("jingchu", 0.3)):
        m = re.search(r'^([ \t]*)"%s": \[([^\]]*)\],[ \t]*$' % name, text, flags=re.M)
        row = [int(x) for x in m.group(2).split(",")]
        part = [int(round(v * share / 5.0) * 5) for v in row]
        rows[name] = (m, row, part)
    wan = [a + b for a, b in zip(rows["henan"][2], rows["jingchu"][2])]
    for name in ("jingchu", "henan"):  # 后面的先换，位置不乱
        m, row, part = rows[name]
        indent = m.group(1)
        rest = [a - b for a, b in zip(row, part)]
        repl = '%s"%s": [%s],' % (indent, name, ", ".join(map(str, rest)))
        if name == "jingchu":
            repl += '\n%s"wan": [%s],' % (indent, ", ".join(map(str, wan)))
        text = text[:m.start()] + repl + text[m.end():]
    open(path, "w", encoding="utf-8", newline="\n").write(text)


def fix_religion(root):
    path = os.path.join(root, "Tools", "WorldMap", "religion.py")
    text = open(path, encoding="utf-8").read()
    if '"wan": "jingchu"' in text:
        return
    text, n = re.subn(r'(for _new, _old in \{)', r'\1"wan": "jingchu", ', text, count=1)
    if n != 1:
        raise SystemExit("religion.py 找不到细分表")
    open(path, "w", encoding="utf-8", newline="\n").write(text)


def main():
    root = sys.argv[1]
    fix_cities(root)
    fix_eras(root)
    fix_demography(root)
    fix_religion(root)
    print("ok")


if __name__ == "__main__":
    main()
