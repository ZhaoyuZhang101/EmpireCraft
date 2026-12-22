# 机翻语言的同步工具：西语 es 照英文翻，韩语 ko 照简体中文翻(韩语走中文逻辑，见 ko_glossary.md)。
#
# 五份语言文件每次改文字都一起改(用户 2026-12-22"以后有新东西统统要适配五种语言")：西语照英文、韩语照简体直接写进 es.json、ko.json，
# 写完跑 stamp 记下是照哪版原文写的，再跑 check。漏了的条目加载器会逐条退回 en.json，下面这一轮用来补漏、补原文改过的：
#   python Tools/LocaleSync/locale_sync.py --lang ko stamp             手写的译文记进 <语言>.source.json(只记还没有记录的)
#   python Tools/LocaleSync/locale_sync.py --lang ko status            看有多少条没翻、原文改过
#   python Tools/LocaleSync/locale_sync.py --lang ko export <工作目录>  把要翻的条目拆成 NNN.src.json
#   (照 <语言>_glossary.md 把每个 NNN.src.json 翻成同目录的 NNN.<语言>.json)
#   python Tools/LocaleSync/locale_sync.py verify-chunk <NNN.ko.json>   单批自查(语言看文件名)
#   python Tools/LocaleSync/locale_sync.py --lang ko merge <工作目录>   校验通过的并进 Locales/<语言>.json
#   python Tools/LocaleSync/locale_sync.py --lang ko check             整份校验(占位符、标签、换行等)
#
# 每条译文是照哪版原文翻的，记在 <语言>.source.json(键 -> 原文的哈希)。
# 这个记录不能放进 Locales：加载器会把 Locales 下每个 .json 都当成一种语言读进去。
# 工作目录放在仓库外(例如临时目录)，不要放进 Mods。
# 名字词库(Locales 下的 csv)的西语、韩语两栏另用同目录的 csv_columns.py 补。
import collections
import hashlib
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))

# source：照哪份翻；ref：校验名单逗号时参照的另一份(原文是中文时，句中的半角逗号不算名单)；chunk_bytes：每批原文的 UTF-8 字节数；no_han：译文不许有汉字；no_fullwidth：译文不许有全角标点
LANGS = {
    "es": {"source": "en", "chunk_bytes": 24000, "no_han": False, "no_fullwidth": False},
    "ko": {"source": "cz", "ref": "en", "chunk_bytes": 20000, "no_han": True, "no_fullwidth": True},
}

FMT = re.compile(r"\{\d+(?:[:,][^}]*)?\}")
VAR = re.compile(r"\$[A-Za-z_][A-Za-z0-9_]*\$")
TAG = re.compile(r"</?(?:color|b|i|u|s|size|sprite|mark|sup|sub|br|alpha|font)(?:[= ][^>]*)?/?>", re.I)
CJK = re.compile(r"[㐀-鿿豈-﫿]")
FULLWIDTH = re.compile(r"[、。《-】〔-〛！-～]")
WORDY = re.compile(r"[A-Za-z㐀-鿿豈-﫿]")
TIGHT_COMMA = re.compile(r",(?! )")
THOUSANDS = re.compile(r"(?<=\d),(?=\d)")


def out(text):
    sys.stdout.buffer.write((text + "\n").encode("utf-8", "replace"))


def load(path):
    if not os.path.exists(path):
        return {}
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def save(path, data):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write("\n")
    os.replace(tmp, path)


def digest(text):
    return hashlib.sha1(text.encode("utf-8")).hexdigest()[:12]


def bare(text):
    return TAG.sub("", VAR.sub("", FMT.sub("", text)))


def needs_translation(text, cfg):
    rest = bare(text)
    return bool(WORDY.search(rest) or (cfg["no_fullwidth"] and FULLWIDTH.search(rest)))


def list_commas(text):
    # 名单逗号：不带空格的逗号，不算占位符里的和千位分隔(10,000)
    return len(TIGHT_COMMA.findall(THOUSANDS.sub("", FMT.sub("", text))))


def problems(src, tr, cfg=LANGS["es"], ref=None):
    """译文和原文比，返回问题列表(空 = 合格)。"""
    found = []
    if not isinstance(tr, str):
        return ["不是字符串"]
    if src.strip() and not tr.strip():
        return ["空译文"]
    for name, rx in (("占位符", FMT), ("变量", VAR), ("富文本标签", TAG)):
        a, b = collections.Counter(rx.findall(src)), collections.Counter(rx.findall(tr))
        if a != b:
            found.append(f"{name}不一致 原文{sorted(a.elements())} 译文{sorted(b.elements())}")
    if src.count("\n") != tr.count("\n"):
        found.append(f"换行数不一致 原文{src.count(chr(10))} 译文{tr.count(chr(10))}")
    # 中文标点(、：)换成半角后要带空格，原文以全角标点开头/结尾时译文可以多一个空格
    if src[:1].isspace() != tr[:1].isspace() and not (FULLWIDTH.match(src[:1]) and tr[:1] == " "):
        found.append("开头空白不一致")
    if src[-1:].isspace() != tr[-1:].isspace() and not (FULLWIDTH.match(src[-1:]) and tr[-1:] == " "):
        found.append("结尾空白不一致")
    if CJK.search(tr) and (cfg["no_han"] or not CJK.search(src)):
        found.append("译文里出现汉字")
    if cfg["no_fullwidth"] and FULLWIDTH.search(tr):
        found.append(f"译文里有全角标点 {''.join(sorted(set(FULLWIDTH.findall(tr))))}")
    commas = list_commas(src)
    if commas and (ref is None or list_commas(ref) == commas) and commas != list_commas(tr):
        found.append(f"逗号分隔的名单项数不一致(原文 {commas} 个不带空格的逗号)")
    limit = len(src) * (6 if CJK.search(src) else 3) + 30
    if len(tr) > limit:
        found.append("译文比原文长太多")
    return found


def tokens_compatible(src, tr):
    return all(collections.Counter(rx.findall(src)) == collections.Counter(rx.findall(tr)) for rx in (FMT, VAR, TAG))


class Paths:
    def __init__(self, lang):
        if lang not in LANGS:
            raise SystemExit(f"不认识的语言 {lang}，可选 {sorted(LANGS)}")
        self.lang = lang
        self.cfg = LANGS[lang]
        self.src = os.path.join(ROOT, "Locales", self.cfg["source"] + ".json")
        self.target = os.path.join(ROOT, "Locales", lang + ".json")
        self.source = os.path.join(HERE, lang + ".source.json")
        self.ref = load(os.path.join(ROOT, "Locales", self.cfg["ref"] + ".json")) if self.cfg.get("ref") else {}


def rebuild(p, translations, source):
    """按当前原文的顺序写出目标语言文件：占位符和当前原文对不上的旧译文丢掉(退回英文)，
    不用翻的条目照抄原文(原版同名键在这门语言里另有译文，照抄才能盖住)。"""
    src = load(p.src)
    result, kept_source, dropped = {}, {}, []
    for key, text in src.items():
        if key in translations:
            if tokens_compatible(text, translations[key]):
                result[key] = translations[key]
                if key in source:
                    kept_source[key] = source[key]
                continue
            dropped.append(key)
        if not needs_translation(text, p.cfg):
            result[key] = text
            kept_source[key] = digest(text)
    save(p.target, result)
    save(p.source, kept_source)
    return result, dropped


def cmd_status(p):
    src, tr, source = load(p.src), load(p.target), load(p.source)
    todo = [k for k, v in src.items() if needs_translation(v, p.cfg)]
    missing = [k for k in todo if k not in tr]
    stale = [k for k in todo if k in tr and source.get(k) != digest(src[k])]
    obsolete = [k for k in tr if k not in src]
    out(f"原文({p.cfg['source']}) {len(src)} 条，要翻 {len(todo)} 条")
    out(f"已翻且是最新 {len(todo) - len(missing) - len(stale)}，没翻 {len(missing)}，原文改过 {len(stale)}，原文已删 {len(obsolete)}")
    for title, keys in (("没翻", missing), ("原文改过", stale)):
        if keys:
            out(f"  {title}例：{keys[:8]}")


def cmd_export(p, work):
    os.makedirs(work, exist_ok=True)
    src, tr, source = load(p.src), load(p.target), load(p.source)
    keys = [k for k, v in src.items() if needs_translation(v, p.cfg) and (k not in tr or source.get(k) != digest(v))]
    chunks, current, size = [], {}, 0
    for k in keys:
        cost = len((k + src[k]).encode("utf-8")) + 8
        if current and size + cost > p.cfg["chunk_bytes"]:
            chunks.append(current)
            current, size = {}, 0
        current[k] = src[k]
        size += cost
    if current:
        chunks.append(current)
    for i, chunk in enumerate(chunks, 1):
        save(os.path.join(work, f"{i:03d}.src.json"), chunk)
    out(f"{len(keys)} 条拆成 {len(chunks)} 批，放在 {work}")


def verify_pair(src_chunk, tr_chunk, cfg, ref):
    issues = []
    for k in src_chunk:
        if k not in tr_chunk:
            issues.append((k, ["漏了这条"]))
    for k in tr_chunk:
        if k not in src_chunk:
            issues.append((k, ["多出来的键(键名不能改)"]))
            continue
        found = problems(src_chunk[k], tr_chunk[k], cfg, ref.get(k) if cfg.get("ref") else None)
        if found:
            issues.append((k, found))
    return issues


def cmd_verify_chunk(path):
    m = re.search(r"\.([a-z]{2})\.json$", path)
    if not m or m.group(1) not in LANGS:
        out("文件名要是 NNN.<语言>.json")
        return 2
    src_path = path[:m.start()] + ".src.json"
    try:
        tr_chunk = load(path)
    except json.JSONDecodeError as e:
        out(f"JSON 解析失败：{e}")
        return 1
    cfg = LANGS[m.group(1)]
    ref = load(os.path.join(ROOT, "Locales", cfg["ref"] + ".json")) if cfg.get("ref") else {}
    issues = verify_pair(load(src_path), tr_chunk, cfg, ref)
    for k, found in issues:
        out(f"{k}: {'；'.join(found)}")
    out("合格" if not issues else f"{len(issues)} 条有问题")
    return 1 if issues else 0


def cmd_merge(p, work):
    tr, source = load(p.target), load(p.source)
    accepted, rejected = 0, {}
    for name in sorted(os.listdir(work)):
        m = re.fullmatch(r"(\d+)\." + re.escape(p.lang) + r"\.json", name)
        if not m:
            continue
        src_chunk = load(os.path.join(work, f"{m.group(1)}.src.json"))
        try:
            tr_chunk = load(os.path.join(work, name))
        except json.JSONDecodeError as e:
            out(f"{name} 解析失败，整批跳过：{e}")
            rejected.update({k: ["整批解析失败"] for k in src_chunk})
            continue
        for k, text in tr_chunk.items():
            if k not in src_chunk:
                continue
            found = problems(src_chunk[k], text, p.cfg, p.ref.get(k) if p.cfg.get("ref") else None)
            if found:
                rejected[k] = found
                continue
            tr[k] = text
            source[k] = digest(src_chunk[k])  # 记翻译时那版原文，期间原文又改了下次 status 会报
            accepted += 1
        for k in src_chunk:
            if k not in tr_chunk:
                rejected.setdefault(k, ["漏翻"])
    _, dropped = rebuild(p, tr, source)
    save(os.path.join(work, "rejects.json"), rejected)
    out(f"收下 {accepted} 条，退回 {len(rejected)} 条(见 {os.path.join(work, 'rejects.json')})，占位符跟当前原文对不上而丢掉 {len(dropped)} 条")


def cmd_stamp(p):
    src, tr, source = load(p.src), load(p.target), load(p.source)
    keys = [k for k in tr if k in src and k not in source and needs_translation(src[k], p.cfg)]
    for k in keys:
        source[k] = digest(src[k])
    _, dropped = rebuild(p, tr, source)
    out(f"记下 {len(keys)} 条手写的译文" + (f"，例如 {keys[:5]}" if keys else "") +
        (f"；占位符跟原文对不上而丢掉 {len(dropped)} 条：{dropped[:5]}" if dropped else ""))


def cmd_check(p):
    src, tr, source = load(p.src), load(p.target), load(p.source)
    errors, stale = [], 0
    for k, text in tr.items():
        if k not in src:
            continue
        if not tokens_compatible(src[k], text):
            errors.append(f"{k}: 占位符/变量/标签和当前原文对不上")
        elif source.get(k) == digest(src[k]):
            if needs_translation(src[k], p.cfg):
                errors.extend(f"{k}: {x}" for x in problems(src[k], text, p.cfg, p.ref.get(k) if p.cfg.get("ref") else None))
        else:
            stale += 1
    for e in errors[:50]:
        out(e)
    out(f"{p.lang}.json {len(tr)} 条，错误 {len(errors)}，原文改过待重翻 {stale}")
    return 1 if errors else 0


def main(argv):
    lang = "es"
    if "--lang" in argv:
        i = argv.index("--lang")
        lang = argv[i + 1]
        del argv[i:i + 2]
    if not argv:
        out("用法见文件开头")
        return 2
    cmd = argv[0]
    if cmd == "verify-chunk" and len(argv) > 1:
        return cmd_verify_chunk(argv[1])
    p = Paths(lang)
    if cmd == "status":
        cmd_status(p)
    elif cmd == "export" and len(argv) > 1:
        cmd_export(p, argv[1])
    elif cmd == "merge" and len(argv) > 1:
        cmd_merge(p, argv[1])
    elif cmd == "stamp":
        cmd_stamp(p)
    elif cmd == "check":
        return cmd_check(p)
    else:
        out("用法见文件开头")
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
