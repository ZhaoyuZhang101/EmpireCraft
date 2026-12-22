"""州府治所城名：给 WorldMaps/eras/*.json 里每个治所锚点(polities[].seats、divisions[].seats)按坐标对回
Tools/WorldMap/anchors/*.py 里的州府名，换成该时代当年的名字，写进 WorldMaps/seat_names.json。
游戏里由 WorldMapScenario.SeatCities 用：中、大图开局时，不与剧本城重合的州、府、军、监治所各建一座城，
用这里的名字(用户 2026-12-11 "之前不是让你用详尽的历史地图和数据去一比一的刻画城市吗"：宋金剧本中国本部只有 68 座城，
一座城分到四五个州的地，"洛阳干到长江边上""郑州干到晋阳""幽州一路打到辽东半岛""整个台湾都算福州")。

· 宋金、元宋、明清各时代的治所是从 1190、1628 年那份按坐标抄过去的(见 song_jin_source.py 等)，所以按坐标对名字；
  同一坐标在几个时代的锚点里都有，取年份最近的那份。
· 只有州、府、军、监、郡、国这一级建城；属县(名字里注了"属县"、以"县"结尾，或写成"某郡·某县"的边缘县)仍只当锚点，不建城。
  (anchors/han_sanguo.py 文件头原写"只用来划界，不建城"，用户 2026-12-11 要一比一刻画，郡国治所也建城。)
· 改名表 RENAMES：(旧名, 新名, 改名年份)，按该时代年份取当时的名字(依据见 anchors/song_ming.py 文件头)。
· 每个名字写 [简体, 繁体, 英文, 西语, 韩语]：英文是拼音(地名和通名分开写：Zunyi Fu)、西语照抄、韩语照繁体转读音，
  见 place_names.py(要装 pypinyin)。
  游戏里旧的两栏写法照读，缺的英文、西语退回简体，韩语退回繁体。

用法：python -I -X utf8 seat_names_source.py <模组目录>
"""
import glob
import json
import os
import re
import sys

from zhconv import convert

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import place_names  # noqa: E402

RENAMES = [
    # 南宋：1190 以前已改的
    ("虔州", "赣州", 1153), ("建州", "建宁府", 1162), ("洪州", "隆兴府", 1165), ("鼎州", "常德府", 1165),
    ("剑州", "隆庆府", 1165), ("宣州", "宁国府", 1166), ("恭州", "重庆府", 1189),
    # 南宋：1190 以后才改的
    ("秀州", "嘉兴府", 1195), ("明州", "庆元府", 1195), ("舒州", "安庆府", 1195), ("英州", "英德府", 1195),
    ("蜀州", "崇庆府", 1196), ("嘉州", "嘉定府", 1196), ("兴州", "沔州", 1207), ("筠州", "瑞州", 1225),
    ("邵州", "宝庆府", 1225), ("湖州", "安吉州", 1225), ("果州", "顺庆府", 1227), ("盱眙军", "招信军", 1228),
    ("黔州", "绍庆府", 1234), ("温州", "瑞安府", 1265), ("严州", "建德府", 1265), ("宜州", "庆远府", 1265),
    ("忠州", "咸淳府", 1265),
    # 金
    ("析津府", "大兴府", 1153), ("汴京", "开封府", 1153), ("济州", "隆州", 1189), ("北安州", "兴州", 1200),
    ("奉圣州", "德兴府", 1209),
]
LEVEL = re.compile(r"(州|府|军|监|郡|国|路|城|司|卫|厅)$")


def clean(raw):
    name = re.split(r"[(（〔]", raw, 1)[0].strip()
    note = raw[len(name):]
    # 属县、"某郡·某县"(汉三国、唐、战国用来把界撑到当年范围的边缘县)只当锚点
    if "属县" in note or "·" in name or name.endswith("县") or name.endswith("縣"):
        return None
    return name if name else None


def in_year(name, year):
    for old, new, when in RENAMES:
        if year < when and name == new:
            return old
        if year >= when and name == old:
            return new
    return name


def key(lon, lat):
    return "%.2f,%.2f" % (round(float(lon), 2), round(float(lat), 2))


def main():
    root = sys.argv[1] if len(sys.argv) > 1 else "."
    here = os.path.dirname(os.path.abspath(__file__))
    years = {}
    eras = {}
    for path in sorted(glob.glob(os.path.join(root, "WorldMaps", "eras", "*.json"))):
        with open(path, encoding="utf-8") as f:
            data = json.load(f)
        era = os.path.splitext(os.path.basename(path))[0]
        years[era] = data["year"]
        eras[era] = data
    # 坐标 → [(锚点时代年份, 原名)]
    names = {}
    for path in sorted(glob.glob(os.path.join(here, "anchors", "*.py"))):
        scope = {}
        with open(path, encoding="utf-8") as f:
            exec(f.read(), scope)
        for era, polities in scope["ANCHORS"].items():
            for groups in polities.values():
                for seats in groups.values():
                    for raw, lon, lat in seats:
                        names.setdefault(key(lon, lat), []).append((years.get(era, 0), raw))
    out = {}
    total = cities = 0
    for era, data in eras.items():
        year = data["year"]
        table = {}
        for polity in data["polities"]:
            groups = [polity.get("seats") or []] + [d.get("seats") or [] for d in polity.get("divisions", [])]
            for seats in groups:
                for lon, lat in seats:
                    total += 1
                    hits = names.get(key(lon, lat))
                    if not hits:
                        continue
                    raw = min(hits, key=lambda hit: abs(hit[0] - year))[1]
                    name = clean(raw)
                    if name is None:
                        continue
                    name = in_year(name, year)
                    tw = convert(name, "zh-tw")
                    table[key(lon, lat)] = [name, tw] + place_names.langs(name, tw, split=True)
                    cities += 1
        if table:
            out[era] = table
    with open(os.path.join(root, "WorldMaps", "seat_names.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write("{\n")
        f.write(' "_note": "州府治所城名(坐标 → [简体, 繁体, 英文, 西语, 韩语])，由 Tools/WorldMap/seat_names_source.py 生成，勿手改",\n')
        items = list(out.items())
        for i, (era, table) in enumerate(items):
            f.write(' "%s": %s%s\n' % (era, json.dumps(table, ensure_ascii=False, sort_keys=True), "," if i < len(items) - 1 else ""))
        f.write("}\n")
    for era, table in out.items():
        print(era, years[era], len(table), "个州府")
    print("治所", total, "个，建城", cities, "个")


if __name__ == "__main__":
    main()
