"""抽简体 → 繁体对照(给小篆取字用，见 seal_fonts)：模组自己的文字本来就有简繁两份——
Locales/cz.json 对 ch.json(同键、等长的逐字对)、WorldMaps 里的 zh/tw 字段与 "简|英|繁" 三段式名字。
一个简体对上几个繁体的取出现最多的；只留"简体自己写不出、繁体写得出"的。
用法：python Tools/IconForge/seal_variants_build.py → source/fonts/seal_variants.txt"""
import collections
import glob
import io
import json
import os

import seal_fonts as sf

ROOT = os.path.dirname(os.path.dirname(sf.HERE))


def han(ch):
    return 0x3400 <= ord(ch) <= 0x9FFF


def main():
    pairs = collections.Counter()

    def feed(simp, trad):
        if not isinstance(simp, str) or not isinstance(trad, str) or len(simp) != len(trad):
            return
        for s, t in zip(simp, trad):
            if s != t and han(s) and han(t):
                pairs[(s, t)] += 1

    cz = json.load(io.open(os.path.join(ROOT, "Locales", "cz.json"), encoding="utf-8"))
    ch = json.load(io.open(os.path.join(ROOT, "Locales", "ch.json"), encoding="utf-8"))
    for key, value in cz.items():
        feed(value, ch.get(key))

    def walk(node):
        if isinstance(node, dict):
            feed(node.get("zh"), node.get("tw"))
            for value in node.values():
                walk(value)
        elif isinstance(node, list):
            for value in node:
                walk(value)
        elif isinstance(node, str) and node.count("|") == 2:
            a, _, c = node.split("|")
            feed(a, c)

    for path in glob.glob(os.path.join(ROOT, "WorldMaps", "**", "*.json"), recursive=True):
        try:
            walk(json.load(io.open(path, encoding="utf-8")))
        except Exception as error:
            print("skip", path, error)
    best = {}
    for (s, t), n in pairs.items():
        if sf.direct(s) or not sf.direct(t):
            continue
        if s not in best or n > best[s][1]:
            best[s] = (t, n)
    lines = ["# 简体 繁体：小篆取字时简体查不到就换繁体(seal_variants_build.py 生成，别手改)"]
    lines += ["%s %s" % (s, best[s][0]) for s in sorted(best)]
    io.open(sf.VARIANTS, "w", encoding="utf-8", newline="\n").write("\n".join(lines) + "\n")
    print(sf.VARIANTS, len(best), "对")


if __name__ == "__main__":
    main()
