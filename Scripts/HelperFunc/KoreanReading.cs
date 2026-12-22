using System.Collections.Generic;
using System.Text;

namespace EmpireCraft.Scripts.HelperFunc;

// 韩语界面：模组照中文的逻辑起名、拼句子(见 OverallHelperFunc.ContentLanguage)；名字词库有韩语栏的直接取韩文(见 OverallHelperFunc.WordColumn)，
// 没有的取繁体，显示前在这里转成韩文：
// 汉字换成韩文读音(表在 KoreanReading.Data.cs，由 Unicode Unihan 生成；按词另有读法的照表里的词读，契丹 거란)，词首按头音法则改(李 리→이、樂 락→낙)，
// 词中元音、ㄴ 收音后的 렬、률 写 열、율(耶律 야율)；Tools/LocaleSync/csv_columns.py 的 korean_reading 照同一套规则写名字词库的韩语栏。
// 中文全角标点换成半角；译文里的两可助词(이(가)、을(를)、은(는)、과(와)、(으)로、(이)라)按前一个字有没有收音定形。
// Unity 文字(KoreanDisplayPatch)、像素字(PixelLabel)、铭牌、导出的书都走这里
public static partial class KoreanReading
{
    // 是不是韩语界面：切换语言时由 KoreanDisplayPatch 更新
    public static bool Active;

    private const int CacheLimit = 8192;
    private static readonly Dictionary<string, string> Cache = new();
    private static readonly object Gate = new();
    private static char[] _map;
    private static Dictionary<char, List<string>> _words;

    // 不是韩语界面原样返回
    public static string Display(string text) => Active ? Convert(text) : text;

    public static string Convert(string text)
    {
        if (string.IsNullOrEmpty(text) || !NeedsWork(text)) return text;
        lock (Gate)
        {
            if (Cache.TryGetValue(text, out string done)) return done;
            done = Particles(Readings(text));
            if (Cache.Count >= CacheLimit) Cache.Clear();
            Cache[text] = done;
            return done;
        }
    }

    // 一个汉字的韩文读音(本音，不按词首改)；查不到返回 '\0'
    public static char Reading(char character) => IsHan(character) ? Map()[character] : '\0';

    private static bool IsHan(char c) => c is >= '㐀' and <= '鿿' or >= '豈' and <= '﫿';

    private static bool NeedsWork(string text)
    {
        foreach (char c in text)
            if (c == '(' || IsHan(c) || Narrow(c) != null) return true;
        return false;
    }

    private static char[] Map()
    {
        if (_map != null) return _map;
        var map = new char[0x10000];
        for (int i = 0; i + 1 < Pairs.Length; i += 2) map[Pairs[i]] = Pairs[i + 1];
        return _map = map;
    }

    // 按词另有读法的：词头一个字 -> 这几条(词和读音连写)，长的在前
    private static Dictionary<char, List<string>> WordTable()
    {
        if (_words != null) return _words;
        var table = new Dictionary<char, List<string>>();
        foreach (string item in Words.Split(' '))
        {
            if (item.Length < 2) continue;
            if (!table.TryGetValue(item[0], out List<string> list)) table[item[0]] = list = new List<string>();
            list.Add(item);
        }
        foreach (List<string> list in table.Values) list.Sort((a, b) => b.Length.CompareTo(a.Length));
        return _words = table;
    }

    // text 从 at 起是表里的词：返回那一条(词和读音连写)
    private static string WordAt(string text, int at)
    {
        if (!WordTable().TryGetValue(text[at], out List<string> list)) return null;
        foreach (string item in list)
        {
            int half = item.Length / 2;
            if (at + half <= text.Length && string.CompareOrdinal(text, at, item, 0, half) == 0) return item;
        }
        return null;
    }

    // 中文标点换成韩文里用的半角写法；《》〈〉韩文本来也用，不换
    private static string Narrow(char c) => c switch
    {
        '，' or '、' => ",",
        '：' => ":",
        '；' => ";",
        '。' => ".",
        '！' => "!",
        '？' => "?",
        '（' => "(",
        '）' => ")",
        '【' => "[",
        '】' => "]",
        '「' or '」' or '‘' or '’' => "'",
        '『' or '』' or '“' or '”' => "\"",
        '～' => "~",
        '　' => " ",
        _ => null
    };

    private static string Readings(string text)
    {
        char[] map = Map();
        var output = new StringBuilder(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (IsHan(c))
            {
                string word = WordAt(text, i);
                if (word != null)
                {
                    int half = word.Length / 2;
                    for (int k = half; k < word.Length; k++) Syllable(output, word[k]);
                    i += half - 1;
                    continue;
                }
                char reading = map[c];
                if (reading == '\0') output.Append(c);
                else Syllable(output, reading);
                continue;
            }
            string narrow = Narrow(c);
            if (narrow == null)
            {
                output.Append(c);
                continue;
            }
            output.Append(narrow);
            // 逗号、句号这类后面紧跟着字的，补一个空格
            if (",.:;!?".IndexOf(narrow[0]) >= 0 && i + 1 < text.Length && SpaceBefore(text[i + 1])) output.Append(' ');
        }
        return output.ToString();
    }

    private static bool SpaceBefore(char next) =>
        !char.IsWhiteSpace(next) && Narrow(next) == null && ",.:;!?)]'\"”’》〉".IndexOf(next) < 0;

    // 前面是开头、空白或标点(含富文本标记的 >)：这个字是词首
    private static bool WordStart(StringBuilder output)
    {
        if (output.Length == 0) return true;
        char previous = output[output.Length - 1];
        return char.IsWhiteSpace(previous) || char.IsPunctuation(previous) || char.IsSymbol(previous);
    }

    // 接上一个字的读音：词首按头音法则改，词中照前一个字的收音改
    private static void Syllable(StringBuilder output, char reading)
    {
        if (WordStart(output)) output.Append(Initial(reading));
        else output.Append(AfterFinal(output[output.Length - 1], reading));
    }

    // 韩文正字法：词中前一个字是元音或 ㄴ 收音时，렬、률 写 열、율(나열、규율、야율)；前一个字不是韩文的不改
    private static char AfterFinal(char previous, char syllable)
    {
        if ((syllable != '렬' && syllable != '률') || previous is < '가' or > '힣') return syllable;
        int final = (previous - 0xAC00) % 28;
        if (final != 0 && final != 4) return syllable;
        return syllable == '렬' ? '열' : '율';
    }

    // 头音法则：词首的 ㄹ 在 ㅑㅒㅕㅖㅛㅠㅣ 前变 ㅇ、其余变 ㄴ；词首的 ㄴ 在这些元音前变 ㅇ
    private static char Initial(char syllable)
    {
        if (syllable is < '가' or > '힣') return syllable;
        int code = syllable - 0xAC00;
        int initial = code / 588, medial = code % 588 / 28, final = code % 28;
        bool yVowel = medial is 2 or 3 or 6 or 7 or 12 or 17 or 20;
        if (initial == 5) initial = yVowel ? 11 : 2;
        else if (initial == 2 && yVowel) initial = 11;
        else return syllable;
        return (char)(0xAC00 + (initial * 21 + medial) * 28 + final);
    }

    // 两可助词：X(Y) 里 X、Y 是一对的(이(가))，或括号里是 으、이 的((으)로、(이)라)
    private static string Particles(string text)
    {
        if (text.IndexOf('(') < 0) return text;
        var output = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(' && i + 2 < text.Length && text[i + 2] == ')')
            {
                char inner = text[i + 1];
                char particle = output.Length > 0 ? output[output.Length - 1] : '\0';
                if (Pair(particle, inner))
                {
                    output.Length--;
                    bool final = HasFinal(output, out _);
                    output.Append(particle switch
                    {
                        '이' => final ? '이' : '가',
                        '을' => final ? '을' : '를',
                        '은' => final ? '은' : '는',
                        _ => final ? '과' : '와'
                    });
                    i += 2;
                    continue;
                }
                if (inner is '으' or '이')
                {
                    bool final = HasFinal(output, out bool rieul);
                    // (으)로：收音是 ㄹ 的也只用 로
                    if (inner == '이' ? final : final && !rieul) output.Append(inner);
                    i += 2;
                    continue;
                }
            }
            output.Append(c);
        }
        return output.ToString();
    }

    private static bool Pair(char particle, char inner) =>
        particle == '이' && inner == '가' || particle == '을' && inner == '를' || particle == '은' && inner == '는' ||
        particle == '과' && inner == '와' || particle == '와' && inner == '과';

    // 助词前那个字有没有收音：跳过富文本标记和收尾的引号括号；数字按韩文念法，认不出的按有收音
    private static bool HasFinal(StringBuilder output, out bool rieul)
    {
        rieul = false;
        int at = output.Length - 1;
        while (at >= 0)
        {
            char c = output[at];
            if (c == '>')
            {
                int open = at - 1;
                while (open >= 0 && output[open] != '<') open--;
                if (open < 0) break;
                at = open - 1;
                continue;
            }
            if (")]'\"”’》〉".IndexOf(c) >= 0)
            {
                at--;
                continue;
            }
            break;
        }
        if (at < 0) return true;
        char last = output[at];
        if (last is >= '가' and <= '힣')
        {
            int final = (last - 0xAC00) % 28;
            rieul = final == 8;
            return final != 0;
        }
        if (last is >= '0' and <= '9')
        {
            if (last != '0')
            {
                rieul = last is '1' or '7' or '8';
                return last is '1' or '3' or '6' or '7' or '8';
            }
            // 末尾是 0：영、십、백、천、만都有收音
            return true;
        }
        if (last is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
        {
            char lower = char.ToLowerInvariant(last);
            rieul = lower == 'l';
            return lower is 'l' or 'm' or 'n';
        }
        return true;
    }
}
