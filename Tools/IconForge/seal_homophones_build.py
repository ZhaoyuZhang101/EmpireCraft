"""篆书缺字换字表(用户 2026-12-08 "如果国名篆体没有的话就用同音字")：模组文字里出现过、两套篆书字库连简繁都写不出的字，
换一个写得出的字来写，写进 source/fonts/seal_homophones.txt(每行"原字<TAB>换成的字")，seal_fonts.resolve 认它。
  · 先看古字：《说文》字头是本字、今字是后起写法的(魏的本字是巍)，写本字(GUZI)；
  · 再看同音字表：独立游戏那边 Tools/FontBake/build_homophones.py 按读音生成的 ShuoWen-Homophones.txt
    (同音同调 > 同音异调 > 多音字的其它读音，同档取常用字)，换成的字我们写得出才用；
  · 繁体字头查不到的先换回简体(OpenCC 简繁表)再照上面两步查。
用法：python seal_homophones_build.py <ShuoWen-Homophones.txt> <OpenCC-STCharacters.txt>"""
import glob
import io
import os
import re
import sys

import seal_fonts as sf

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(sf.FONTS, "seal_homophones.txt")

# 古字(本字)：今字是后起写法，《说文》收的是本字
GUZI = {"魏": "巍"}


def load_pairs(path):
    pairs = {}
    for line in io.open(path, encoding="utf-8"):
        if line.startswith("#") or "\t" not in line:
            continue
        a, b = line.rstrip("\n").split("\t")[:2]
        pairs[a] = b
    return pairs


def to_traditional(path):
    forward = {}
    for line in io.open(path, encoding="utf-8"):
        if line.startswith("#") or "\t" not in line:
            continue
        simple, variants = line.rstrip("\n").split("\t")
        forward[simple] = [v for v in variants.split(" ") if len(v) == 1 and v != simple]
    return forward


def to_simplified(path):
    back = {}
    for line in io.open(path, encoding="utf-8"):
        if line.startswith("#") or "\t" not in line:
            continue
        simple, variants = line.rstrip("\n").split("\t")
        for v in variants.split(" "):
            if len(v) == 1 and v != simple:
                back.setdefault(v, simple)
    return back


def mod_chars():
    han = re.compile("[一-鿿]")
    texts = [os.path.join(ROOT, "Locales", "cz.json"), os.path.join(ROOT, "Locales", "ch.json")]
    texts += glob.glob(os.path.join(ROOT, "WorldMaps", "**", "*.json"), recursive=True)
    chars = set()
    for path in texts:
        chars.update(han.findall(io.open(path, encoding="utf-8", errors="ignore").read()))
    return chars


def writable(ch):
    """不经换字表就写得出(本字、或简体换繁体)"""
    return ch is not None and sf.resolve(ch, homophones=False) is not None


def main():
    homophones = load_pairs(sys.argv[1])
    simplify = to_simplified(sys.argv[2])
    traditional = to_traditional(sys.argv[2])
    table, left = {}, []
    for ch in sorted(mod_chars()):
        if writable(ch):
            continue
        pick = None
        # 本字、简体、各个繁体写法依次试：先试本身(繁简互换)，再古字，再同音字
        for key in [ch, simplify.get(ch)] + traditional.get(ch, []):
            if key is None:
                continue
            for cand in (key, GUZI.get(key), homophones.get(key)):
                if cand and cand != ch and writable(cand):
                    pick = cand
                    break
            if pick:
                break
        if pick:
            table[ch] = pick
        else:
            left.append(ch)
    with io.open(OUT, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("# 篆书缺字换字表：seal_homophones_build.py 生成(古字 > 同音字，繁体先换回简体)\n")
        for ch in sorted(table):
            fh.write(ch + "\t" + table[ch] + "\n")
    print(OUT, len(table), "换字；仍写不出", len(left))
    sys.stdout.reconfigure(encoding="utf-8")
    print("".join(left))


if __name__ == "__main__":
    main()
