"""县级治所的原始下载(见 county_seats_source.py)：维基文库四部地理志、中文维基百科与维基数据上的今县、今镇坐标。都限流，慢慢取，取过的不重取。

用法：python -I -X utf8 county_fetch.py <下载目录>
"""
import json, os, sys, time, urllib.parse, urllib.request

UA = "map-research-script/1.0 (offline gazetteer build)"
WS = "https://zh.wikisource.org/w/api.php?"
WP = "https://zh.wikipedia.org/w/api.php?"
WDAPI = "https://www.wikidata.org/w/api.php?"
# 维基数据：县、自治县、旗、县级市(区另按条目名认)
COUNTY_CLASSES = {"Q1289426", "Q1336099", "Q806869", "Q1070990"}


def fetch(url, accept="application/json"):
    for i in range(6):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": UA, "Accept": accept})
            with urllib.request.urlopen(req, timeout=300) as r:
                return json.load(r)
        except Exception as e:
            print("重试", i, e, file=sys.stderr)
            time.sleep(130)
    raise SystemExit("取不到：" + url)


def wikitext(title):
    for _ in range(3):
        d = fetch(WS + urllib.parse.urlencode({"action": "parse", "page": title, "prop": "wikitext", "redirects": "1", "format": "json", "formatversion": "2"}))
        if "error" in d:
            return None
        t = d["parse"]["wikitext"]
        if t.startswith(("#REDIRECT", "#重定向")):
            title = t.split("[[", 1)[1].split("]]", 1)[0]
            continue
        return t
    return None


def titles():
    out = ["新唐書 (維基文庫點校本)/卷0%s" % v for v in ("37", "38", "39", "40", "41", "42", "43上", "43下")]
    out += ["宋史/卷0%d" % v for v in range(85, 91)]
    out += ["明史/卷%d" % v for v in range(40, 47)]
    out += ["清史稿/卷%d" % v for v in range(54, 82)]
    return out


def main():
    cache = sys.argv[1]
    os.makedirs(os.path.join(cache, "raw"), exist_ok=True)
    for title in titles():
        path = os.path.join(cache, "raw", title.replace("/", "_").replace(" ", "") + ".txt")
        if os.path.exists(path):
            continue
        text = wikitext(title)
        if text is None:
            print("没有这页", title)
            continue
        open(path, "w", encoding="utf-8").write(text)
        print(len(text), title, flush=True)
        time.sleep(20)
    # 坐标：维基数据查询服务常限流(一分钟一次)，改走中文维基百科条目 → 维基数据条目的坐标与类别。
    # 县名单由 county_seats_source.py --names 写进 names.txt；每个名字试 某县、某区、某市、某旗、某镇、某乡
    names_path = os.path.join(cache, "names.txt")
    if not os.path.exists(names_path):
        print("先跑 county_seats_source.py <模组目录> --cache <下载目录> --names")
        return
    names = [line.strip() for line in open(names_path, encoding="utf-8") if line.strip()]
    wanted = [n + s for n in names for s in ("县", "区", "市", "旗", "镇", "乡")]
    items = {}
    for i in range(0, len(wanted), 50):
        d = fetch(WP + urllib.parse.urlencode({"action": "query", "prop": "pageprops", "ppprop": "wikibase_item", "redirects": "1",
                                               "format": "json", "formatversion": "2", "titles": "|".join(wanted[i:i + 50])}))
        for page in d.get("query", {}).get("pages", []):
            q = page.get("pageprops", {}).get("wikibase_item")
            if q:
                items.setdefault(q, page["title"])
        time.sleep(2)
    rows = []
    ids = list(items)
    for i in range(0, len(ids), 50):
        d = fetch(WDAPI + urllib.parse.urlencode({"action": "wbgetentities", "ids": "|".join(ids[i:i + 50]), "props": "claims", "format": "json"}))
        for q, entity in d.get("entities", {}).items():
            claims = entity.get("claims", {})
            try:
                at = claims["P625"][0]["mainsnak"]["datavalue"]["value"]
            except (KeyError, IndexError):
                continue
            kinds = {c["mainsnak"].get("datavalue", {}).get("value", {}).get("id") for c in claims.get("P31", [])}
            kind = "county" if kinds & COUNTY_CLASSES or items[q].endswith(("县", "区", "市", "旗")) else "town"
            rows.append({"id": q, "l": items[q], "c": "Point(%s %s)" % (at["longitude"], at["latitude"]), "k": kind})
        time.sleep(2)
    json.dump(rows, open(os.path.join(cache, "places.json"), "w", encoding="utf-8"), ensure_ascii=False)
    print("地名", len(rows))

if __name__ == "__main__":
    main()
