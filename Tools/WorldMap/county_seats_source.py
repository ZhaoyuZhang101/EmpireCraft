"""县级治所：大图开局在州府城之外另建的大县城，写进 WorldMaps/county_seats.json(时代 id → [[经度, 纬度, 简体, 繁体, 英文, 西语, 韩语], ...])。
游戏里由 WorldMapScenario.AddCountyCities 用(用户 2026-12-15 转群友"大幅的不应该更细节呢"，问答定"华夏各朝都补，只摆望县紧县")。

· 汉、三国(roman_empire、three_kingdoms)：anchors/han_sanguo.py 里写成"某郡·某县"的属县，坐标照抄(那份本来就按《续汉书·郡国志》逐县找过今地)。
  汉县不分望紧，锚点里有的都收。
· 唐(high_tang、charlemagne)：《新唐书·地理志》逐县标的等第，收赤、次赤、畿、次畿、望、紧。
· 宋金元(song_jin、crusades、mongol_song)：《宋史·地理志》逐县标的等第(北宋崇宁、宣和间)，同样收赤畿望紧；金、蒙古占了的北方县照样摆，
  归属由游戏按最近的城定。
· 明(ming_qing、lingao)：明代没有望紧，借《清史稿·地理志》各县的"冲繁疲难"：四字(最要缺)、三字(要缺)的县(各卷标法不一，见 qing_rows)，且县名在《明史·地理志》
  同一个省里有(清代新设的县不收)。
· 坐标：县名(简体)对维基数据里中国的县、区、县级市、旗、镇、乡(带坐标的条目)，取离所属州府治所最近的同名地，县级在 1.2°、乡镇级
  在 0.8° 以内才算(坐标走中文维基百科条目对到的维基数据)；对不上的(古县名今已不用的)不收。古今同名而换了地方的会对错，按大县多沿用至今来取舍。

原文取自维基文库(各史点校本，公有领域)，坐标取自维基数据(CC0)。原始下载不进仓库，存在 --cache 指的目录里。
英文是拼音、西语照抄、韩语照繁体转读音，见 place_names.py(要装 pypinyin)；游戏里旧的四栏写法照读，缺的英文、西语退回简体，韩语退回繁体。

用法：python -I -X utf8 county_seats_source.py <模组目录> --cache <下载目录>
  下载目录里要有 raw/*.txt(维基文库各卷 wikitext，文件名为页面名去空格、斜杠换下划线)与 places.json(维基数据地名表)，
  取法见同目录的 county_fetch.py(先取原文，跑本脚本加 --names 列县名，再跑一遍 county_fetch.py 取坐标)。
只补语言：python -I -X utf8 county_seats_source.py <模组目录> --langs
  不用下载目录：读现有的 county_seats.json，坐标和简繁照旧，英文、西语、韩语按 place_names.py 重写(改了读音表以后跑这个)。
"""
import glob
import importlib.util
import json
import math
import os
import re
import sys
from collections import Counter

from zhconv import convert

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import place_names  # noqa: E402

NOTE = "县级治所(大图开局另建城)：时代 → [经度, 纬度, 简体, 繁体, 英文, 西语, 韩语]，由 Tools/WorldMap/county_seats_source.py 生成，勿手改"

TOP = {"赤", "次赤", "畿", "次畿", "望", "紧", "本畿", "本次赤", "本赤", "本望", "本紧"}
LINE = re.compile(r"^([^\s，。、{}<>=|\[\]（）()：:]{1,5})[，。]\{\{\*\|(.*)$")
SUFFIX = re.compile(r"(各族自治县|自治县|自治旗|新区|县级市|街道|民族乡|县|区|市|旗|镇|乡)$")

TANG = ["high_tang", "charlemagne"]
SONG = ["song_jin", "crusades", "mongol_song"]
MING = ["ming_qing", "lingao"]
HAN = ["roman_empire", "three_kingdoms"]


def strip_refs(text):
    text = re.sub(r"<ref[^>]*>.*?</ref>", "", text, flags=re.S)
    return re.sub(r"<ref[^>]*/>", "", text)


# 宋史底本的旧字形
VARIANTS = str.maketrans({"髙": "高", "淸": "清", "靑": "青", "呉": "吴", "眞": "真", "黃": "黄", "冝": "宜", "嵗": "岁", "衞": "卫", "邨": "村"})


def simp(name):
    return convert(name.translate(VARIANTS), "zh-cn")


def read(cache, pattern):
    files = sorted(glob.glob(os.path.join(cache, "raw", pattern)))
    if not files:
        raise SystemExit("缺原文：" + pattern)
    return [strip_refs(open(f, encoding="utf-8").read()) for f in files]


COUNTY = re.compile(r"(?:^|\}\}|[。\n])\s*([\u4e00-\u9fff\U00020000-\U0002ffff]{1,5})[，。]\{\{\*\|\s*([^。，{}]{1,8})[。，}]")


def plain(text):
    text = re.sub(r"\{\{YL\|([^{}|]*)\}\}", r"\1", text)
    for _ in range(3):
        text = re.sub(r"-\{([^{}]*)\}-", r"\1", text)
    return text


def graded(texts):
    """新唐书、宋史地理志：=== 某州 === 一节里"县名，{{*|等第。…}}"(唐志前几卷一县一行，后几卷连成一行)。返回 [(州, 县, 等第)]"""
    rows = []
    for text in texts:
        for section in re.split(r"\n(?==+[^=\n]+=+\s*\n)", plain(text)):
            m = re.match(r"=+\s*([^=\n]+?)\s*=+\s*\n", section)
            if not m:
                continue
            pref = simp(re.split(r"[（(]", m.group(1))[0].strip())
            body = section[m.end():]
            for c in COUNTY.finditer(body):
                rows.append((pref, simp(c.group(1)), simp(c.group(2).strip())))
    return rows


SONG_COUNTY = re.compile(r"(?:^|[：\n])[\s\u3000]*([\u4e00-\u9fff\U00020000-\U0002ffff]{1,5})[，。][\s\u3000]*(赤|次赤|畿|次畿|望|緊|上|中|中下|下)[。，\n]")


def graded_song(texts):
    """宋史地理志：==== 某州 ==== 一节里"县N：甲，望。…"，往后每县一行"乙，紧。…"。州自己那行(某州，上，某郡)不算"""
    rows = []
    for text in texts:
        for section in re.split(r"\n(?==+[^=\n]+=+\s*\n)", plain(text)):
            m = re.match(r"=+\s*([^=\n]+?)\s*=+\s*\n", section)
            if not m:
                continue
            pref = simp(re.split(r"[（(]", m.group(1))[0].strip())
            for c in SONG_COUNTY.finditer(section[m.end():]):
                name = simp(c.group(1))
                if name == pref or re.search(r"(州|府|军|监)$", name):
                    continue
                rows.append((pref, name, simp(c.group(2))))
    return rows


# ---------------------------------------------------------------- 明清

QING_UNIT = re.compile(r"(?:^|[。\n；])[\s\u3000]*([\u4e00-\u9fff\U00020000-\U0002ffff]{1,6}?)：?((?:[衝沖繁疲難冲难简簡][，、]?){1,4})[。，]", re.M)
BOLD = "'" * 3


def qing_rows(texts):
    """清史稿地理志：各卷标法不一({{+|某府}}、加粗的某府、不带冒号)，先剥掉标记再认"某名(：)衝，繁，疲，難。"。
    以府、直隶州、直隶厅结尾的是上级，其后各县归它。返回 [(府, 县, 冲繁疲难几个字)]"""
    rows = []
    for text in texts:
        text = plain(text)
        text = re.sub(r"\{\{\+\+?\|([^{}|]*)\}\}", r"\1", text)
        text = text.replace("{{*|", "").replace("}}", "").replace(BOLD, "")
        pref = None
        for m in QING_UNIT.finditer(text):
            name = simp(m.group(1))
            marks = len(re.findall(r"[衝沖繁疲難冲难]", m.group(2)))
            if re.search(r"(府|直隶州|直隶厅)$", name):
                pref = name
                continue
            if pref is None or re.search(r"(厅|府)$", name):
                continue
            rows.append((pref, name, marks))
    return rows


def ming_names(texts):
    """明史地理志：各府下"县N：甲，乙…"或逐行"甲　…"，这里只要县名集合(去掉府州名)"""
    names = set()
    for text in texts:
        for line in text.splitlines():
            line = simp(line.strip())
            m = re.match(r"^([^\s，。、{}<>=|\[\]（）()：:]{1,5})[，。]?\s*\{\{\*\|", line)
            if m:
                names.add(m.group(1))
            m = re.match(r"^([^\s，。、{}<>=|\[\]（）()：:]{1,5})\s*(?:倚|府西|府东|府南|府北|州西|州东|州南|州北)", line)
            if m:
                names.add(m.group(1))
    return names


# ---------------------------------------------------------------- 坐标

def places(cache):
    rows = json.load(open(os.path.join(cache, "places.json"), encoding="utf-8"))
    table = {}
    seen = set()
    for row in rows:
        m = re.match(r"Point\(([-0-9.]+) ([-0-9.]+)\)", row["c"])
        if not m:
            continue
        lon, lat = float(m.group(1)), float(m.group(2))
        label = simp(row["l"])
        base = SUFFIX.sub("", label)
        if len(base) < 1 or (row["id"], base) in seen:
            continue
        seen.add((row["id"], base))
        table.setdefault(base, []).append((lon, lat, row["k"]))
    return table


def dist(a, b):
    lat = math.radians((a[1] + b[1]) / 2)
    return math.hypot((a[0] - b[0]) * math.cos(lat), a[1] - b[1])


def locate(table, name, parent):
    best = None
    for lon, lat, kind in table.get(name, []):
        d = dist((lon, lat), parent)
        limit = 1.2 if kind == "county" else 0.8
        if d > limit:
            continue
        score = d + (0 if kind == "county" else 0.4)
        if best is None or score < best[0]:
            best = (score, lon, lat)
    return None if best is None else (round(best[1], 2), round(best[2], 2))


def seat_table(mod, eras):
    """州府名(简体，去掉州府军监等字也收一份) → 坐标，取这几个时代的州府治所"""
    data = json.load(open(os.path.join(mod, "WorldMaps", "seat_names.json"), encoding="utf-8"))
    table = {}
    for era in eras:
        for key, names in data.get(era, {}).items():
            lon, lat = map(float, key.split(","))
            name = simp(names[0])
            table.setdefault(name, (lon, lat))
            short = re.sub(r"(府|州|军|监|路|郡|国)$", "", name)
            if short:
                table.setdefault(short, (lon, lat))
    return table


def parent_of(seats, pref):
    pref = re.sub(r"(都督府|都护府)$", "府", pref)
    pref = re.sub(r"直隶(州|厅)$", r"\1", pref)
    for name in (pref, re.sub(r"(府|州|军|监|路|郡|国|厅)$", "", pref)):
        if name in seats:
            return seats[name]
    return None


def resolve(rows, seats, table, label):
    out, missing_parent, missing_place = [], 0, 0
    for pref, name, *_ in rows:
        parent = parent_of(seats, pref)
        if parent is None:
            missing_parent += 1
            continue
        at = locate(table, name, parent)
        if at is None:
            missing_place += 1
            continue
        out.append(county_row(at[0], at[1], name))
    # 同一个点只留一份
    uniq = {}
    for row in out:
        uniq.setdefault((row[0], row[1]), row)
    print("%s：%d 县，对上 %d，州府对不上 %d，今地对不上 %d" % (label, len(rows), len(uniq), missing_parent, missing_place))
    return list(uniq.values())


def han(mod):
    spec = importlib.util.spec_from_file_location("han_sanguo", os.path.join(mod, "Tools", "WorldMap", "anchors", "han_sanguo.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    result = {}
    for era in HAN:
        rows = {}
        for polity in module.ANCHORS.get(era, {}).values():
            for anchors in polity.values():
                for raw, lon, lat in anchors:
                    if "·" not in raw:
                        continue
                    name = re.split(r"[(（]", raw.split("·", 1)[1], 1)[0].strip()
                    if not name or name.endswith("县") and len(name) > 4:
                        continue
                    rows.setdefault((round(lon, 2), round(lat, 2)), county_row(round(lon, 2), round(lat, 2), name))
        result[era] = list(rows.values())
        print("%s：锚点属县 %d" % (era, len(rows)))
    return result


def county_row(lon, lat, name, tw=None):
    """[经度, 纬度, 简体, 繁体, 英文, 西语, 韩语]"""
    tw = tw or convert(name, "zh-tw")
    return [lon, lat, name, tw] + place_names.langs(name, tw)


def write(mod, out):
    path = os.path.join(mod, "WorldMaps", "county_seats.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("{\n")
        keys = list(out.keys())
        for i, key in enumerate(keys):
            value = json.dumps(out[key], ensure_ascii=False, separators=(",", ":"))
            f.write(' %s: %s%s\n' % (json.dumps(key, ensure_ascii=False), value, "," if i < len(keys) - 1 else ""))
        f.write("}\n")
    print("写出", path)


def relang(mod):
    """只补语言：现有各行(旧的四栏或新的七栏)取前四栏，英文、西语、韩语重写"""
    path = os.path.join(mod, "WorldMaps", "county_seats.json")
    old = json.load(open(path, encoding="utf-8"))
    out = {"_note": NOTE}
    for key, rows in old.items():
        if key.startswith("_"):
            continue
        out[key] = [county_row(r[0], r[1], r[2], r[3] if len(r) > 3 else None) for r in rows if len(r) >= 3]
        print("%s：%d 县" % (key, len(out[key])))
    write(mod, out)


def main():
    mod = sys.argv[1]
    if "--langs" in sys.argv:
        relang(mod)
        return
    cache = sys.argv[sys.argv.index("--cache") + 1]
    if "--names" in sys.argv:
        tang = graded(read(cache, "新唐書*卷0[34]*.txt"))
        song = graded_song(read(cache, "宋史_卷08[5-9].txt") + read(cache, "宋史_卷090.txt"))
        ming = ming_names(read(cache, "明史_卷4[0-6].txt"))
        qing = [r for r in qing_rows(read(cache, "清史稿_卷[5-8][0-9].txt")) if r[2] >= 3 and r[1] in ming]
        names = sorted({r[1] for r in tang + song if r[2] in TOP} | {r[1] for r in qing})
        open(os.path.join(cache, "names.txt"), "w", encoding="utf-8").write("\n".join(names))
        print("县名", len(names))
        return
    table = places(cache)
    out = {"_note": NOTE}
    out.update(han(mod))

    tang = [r for r in graded(read(cache, "新唐書*卷0[34]*.txt")) if r[2] in TOP]
    tang_rows = resolve(tang, seat_table(mod, TANG), table, "唐")
    for era in TANG:
        out[era] = tang_rows

    song_all = graded_song(read(cache, "宋史_卷08[5-9].txt") + read(cache, "宋史_卷090.txt"))
    print("宋志等第：", Counter(r[2] for r in song_all).most_common(12))
    song = [r for r in song_all if r[2] in TOP]
    song_rows = resolve(song, seat_table(mod, SONG), table, "宋")
    for era in SONG:
        out[era] = song_rows

    ming = ming_names(read(cache, "明史_卷4[0-6].txt"))
    qing = qing_rows(read(cache, "清史稿_卷[5-8][0-9].txt"))
    print("清志字数：", Counter(r[2] for r in qing).most_common(), "明县名", len(ming))
    picked = [r for r in qing if r[2] >= 3 and r[1] in ming]
    ming_rows = resolve(picked, seat_table(mod, MING), table, "明")
    for era in MING:
        out[era] = ming_rows

    write(mod, out)


if __name__ == "__main__":
    main()
