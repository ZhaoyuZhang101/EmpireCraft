# 生成汉字 -> 韩文读音表 Scripts/HelperFunc/KoreanReading.Data.cs(韩语界面显示前把汉字转成韩文读音用)。
#
# 数据来自 Unicode 官方 Unihan 数据库(https://www.unicode.org/Public/UCD/latest/ucd/Unihan.zip)：
#   Unihan_Readings.txt 的 kHangul(韩文读音，没有时用 kKorean 的耶鲁式罗马字拼)，Unihan_Variants.txt 的 kTraditionalVariant(简体 -> 繁体)。
# 简体字、韩国不通行的字形 Unihan 多半没有韩文读音，沿简繁和异体关系(kZVariant 等)借读音；繁体对应再参照仓库里的 OpenCC 表(Assets/Fonts/OpenCC/STCharacters.txt)。
# 一个字多个读音时取教育用汉字的读音(标 E)，没有就取 KS X 1001 的(标 0)，再没有取第一个。
# 词首音变(李 리→이、樂 락→낙)不在表里，由 KoreanReading 按规则处理，所以这里取本音。
#
# 用法：把 Unihan.zip 解压到仓库外的临时目录，然后
#   python Tools/LocaleSync/build_hangul_readings.py <解压目录>
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(ROOT, "Scripts", "HelperFunc", "KoreanReading.Data.cs")


# Unihan 里查不到、模组又用到的字(多是地名、姓氏和白话字)，手工补的读音
EXTRA = (
    "仉장勐맹厍사厙사唃각啥사圳천垃랍垅롱垛타垮과埂경埔포壠롱娀융婤주媱요嫘루嬗선尕가岢가峁묘峚밀峪욕嵇혜嵊승嵫자嶓파廆외怎즘愣릉懂동戛알扔잉扭뉴拴전挖알挡당挣쟁捭패掐겹掙쟁掸탄摔솔撂략撣탄擋당晗함晾량柠녕"
    "桩장棵과樁장橱주檬몽檸녕氧양汵금沭술洱이洳여浞착浠희涆한渑민溆서滦란漩선漵서潍유澠민濰유灤란牦모犛모犰구狁윤狠한狳여獾환玥월珧요珺군琊야璩거痪환瘓환皈귀盯정眙이眶광睺후砍감砝법砸잡碉조碚배碰팽碴사秭자"
    "窫알絀출綁방緱구繳교绌출绑방缑구缴교罩조羭유耜사脸검膛당臉검茌치荔려荼도莆보菏하葌간蒗랑蔻구虖호虢괵蜢맹蟜교謊황谎황賺잠赚잠趟당趴파跑포踢척躺당輶유逄방逛광逯록郓운郗치郾언鄄견鄆운鄜부鄩심鄫증鄯선酅휴"
    "酆풍鈄두鈾유鋁려钭두铀유铝려阂애霫습馏류騩귀鬃종鬻육鯱호"
    "桨장槳장"
)

VARIANT_FIELDS = ("kTraditionalVariant", "kZVariant", "kSemanticVariant", "kSpecializedSemanticVariant", "kCompatibilityVariant",
                  "kJapaneseNewVariant", "kJapaneseOldVariant")


def code_char(text):
    value = int(text[2:], 16)
    return chr(value) if value < 0x10000 else None


def pick(readings):
    entries = []
    for item in readings.split():
        hangul, _, tags = item.partition(":")
        if len(hangul) == 1 and "가" <= hangul <= "힣":
            entries.append((hangul, tags))
    for want in ("E", "0"):
        for hangul, tags in entries:
            if want in tags:
                return hangul
    return entries[0][0] if entries else None


# kKorean 用耶鲁式罗马字(SANG、PYENG、KWUN)，没有 kHangul 的字拿它拼出韩文
YALE_INITIALS = ["KK", "TT", "PP", "SS", "CC", "CH", "KH", "TH", "PH", "K", "N", "T", "L", "M", "P", "S", "C", "H", ""]
YALE_INITIAL_INDEX = {"K": 0, "KK": 1, "N": 2, "T": 3, "TT": 4, "L": 5, "M": 6, "P": 7, "PP": 8, "S": 9, "SS": 10, "": 11,
                      "C": 12, "CC": 13, "CH": 14, "KH": 15, "TH": 16, "PH": 17, "H": 18}
YALE_VOWELS = {"A": 0, "AY": 1, "YA": 2, "YAY": 3, "E": 4, "EY": 5, "YE": 6, "YEY": 7, "O": 8, "WA": 9, "WAY": 10, "OY": 11,
               "YO": 12, "WU": 13, "WE": 14, "WEY": 15, "WI": 16, "YU": 17, "U": 18, "UY": 19, "I": 20}
YALE_FINALS = {"": 0, "K": 1, "N": 4, "T": 7, "L": 8, "M": 16, "P": 17, "S": 19, "NG": 21}


def yale(word):
    for initial in YALE_INITIALS:
        if not word.startswith(initial):
            continue
        rest = word[len(initial):]
        for vowel in sorted(YALE_VOWELS, key=len, reverse=True):
            if rest.startswith(vowel) and rest[len(vowel):] in YALE_FINALS:
                code = (YALE_INITIAL_INDEX[initial] * 21 + YALE_VOWELS[vowel]) * 28 + YALE_FINALS[rest[len(vowel):]]
                return chr(0xAC00 + code)
    return None


def main(unihan_dir):
    reading = {}
    romanized = {}
    with open(os.path.join(unihan_dir, "Unihan_Readings.txt"), encoding="utf-8") as f:
        for line in f:
            parts = line.rstrip("\n").split("\t")
            if len(parts) != 3:
                continue
            ch = code_char(parts[0])
            if not ch:
                continue
            if parts[1] == "kHangul":
                hangul = pick(parts[2])
                if hangul:
                    reading[ch] = hangul
            elif parts[1] == "kKorean":
                hangul = yale(parts[2].split()[0])
                if hangul:
                    romanized[ch] = hangul
    for ch, hangul in romanized.items():
        reading.setdefault(ch, hangul)
    traditional = {}
    with open(os.path.join(unihan_dir, "Unihan_Variants.txt"), encoding="utf-8") as f:
        for line in f:
            parts = line.rstrip("\n").split("\t")
            if len(parts) == 3 and parts[1] in VARIANT_FIELDS:
                ch = code_char(parts[0])
                if ch:
                    forms = [c for c in (code_char(t.split("<")[0]) for t in parts[2].split()) if c]
                    traditional.setdefault(ch, []).extend(forms)
                    if parts[1] != "kTraditionalVariant":  # 异体关系是双向的
                        for form in forms:
                            traditional.setdefault(form, []).append(ch)
    with open(os.path.join(ROOT, "Assets", "Fonts", "OpenCC", "STCharacters.txt"), encoding="utf-8") as f:
        for line in f:
            if line.startswith("#") or "\t" not in line:
                continue
            simple, values = line.rstrip("\n").split("\t", 1)
            if len(simple) == 1:
                traditional.setdefault(simple, []).extend(c for c in values.split() if len(c) == 1)
    # 沿简繁、异体关系借读音，最多转两手(举 → 舉 → 擧)
    borrowed = 0
    for _ in range(2):
        found = {}
        for simple, forms in traditional.items():
            if simple in reading:
                continue
            for form in forms:
                if form in reading:
                    found[simple] = reading[form]
                    break
        reading.update(found)
        borrowed += len(found)
    for i in range(0, len(EXTRA), 2):
        reading.setdefault(EXTRA[i], EXTRA[i + 1])
    pairs = "".join(ch + reading[ch] for ch in sorted(reading))
    lines = [pairs[i:i + 240] for i in range(0, len(pairs), 240)]
    body = "\n".join(f'        "{line}"' + (" +" if i < len(lines) - 1 else ";") for i, line in enumerate(lines))
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("// 由 Tools/LocaleSync/build_hangul_readings.py 从 Unicode Unihan(kHangul)生成，不要手改。\n")
        f.write("// 一个汉字接一个韩文读音，两两成对；简体字借繁体字的读音。\n")
        f.write("namespace EmpireCraft.Scripts.HelperFunc;\n\n")
        f.write("public static partial class KoreanReading\n{\n")
        f.write(f"    // {len(reading)} 个字\n")
        f.write("    private const string Pairs =\n")
        f.write(body + "\n}\n")
    sys.stdout.buffer.write(f"{len(reading)} 个字(其中简体借读 {borrowed})，写到 {OUT}\n".encode("utf-8"))


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit("用法: python Tools/LocaleSync/build_hangul_readings.py <Unihan 解压目录>")
    main(sys.argv[1])
