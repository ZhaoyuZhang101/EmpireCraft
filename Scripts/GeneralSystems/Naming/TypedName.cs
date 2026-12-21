using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 手打的姓名怎么分姓和名：有空格照空格分；没有空格的中日文姓名，先看词库里的姓(取最长的，复姓在内)，再看原来的姓，
// 都对不上而全名不过三字的取头一字；其余的整个算名字，姓不动
public static class TypedName
{
    private static readonly char[] Gaps = { ' ', '\u200A', '\u2009', '\u3000' };

    public static (string surname, string given) Split(string typed, string current, bool givenFirst, ICollection<string> known)
    {
        typed = typed?.Trim() ?? "";
        current ??= "";
        string[] parts = typed.Split(Gaps, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return ("", "");
        if (parts.Length > 1) return givenFirst ? (parts[1], parts[0]) : (parts[0], parts[1]);
        if (typed == current) return ("", "");
        if (typed[0] < 0x2E80) return ("", typed);
        if (givenFirst)
            return current.Length > 0 && typed.EndsWith(current, StringComparison.Ordinal) ? (current, typed.Substring(0, typed.Length - current.Length)) : ("", typed);
        string surname = (known ?? Array.Empty<string>())
            .Where(name => !string.IsNullOrEmpty(name) && name.Length < typed.Length && typed.StartsWith(name, StringComparison.Ordinal))
            .OrderByDescending(name => name.Length).FirstOrDefault() ?? "";
        if (current.Length > surname.Length && current.Length < typed.Length && typed.StartsWith(current, StringComparison.Ordinal)) surname = current;
        if (surname.Length == 0 && typed.Length is 2 or 3) surname = typed.Substring(0, 1);
        return surname.Length == 0 ? ("", typed) : (surname, typed.Substring(surname.Length));
    }

    // 改名框里打的对照眼下显示的姓名，没变的那一段回空串(不动)。written：名字上眼下写着的姓(可能是氏、带性别后缀；没写姓的为空)；
    // tail：王号的序数("二世")，这种名字没有姓，去掉序数整个是名
    public static (string surname, string given) Edit(string typed, string written, string tail, bool givenFirst, ICollection<string> known)
    {
        typed = typed?.Trim(Gaps) ?? "";
        if (!string.IsNullOrEmpty(tail))
            return ("", typed.EndsWith(tail, StringComparison.Ordinal) ? typed.Substring(0, typed.Length - tail.Length).Trim(Gaps) : typed);
        if (string.IsNullOrEmpty(written) && typed.IndexOfAny(Gaps) < 0) return ("", typed);
        (string surname, string given) = Split(typed, written, givenFirst, known);
        return (surname == written ? "" : surname, given);
    }

    // 宗族名里的姓："李""李氏""李 氏"都是李
    public static string Surname(string typed, string suffix)
    {
        string name = typed?.Split(Gaps, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        bool glued = !string.IsNullOrEmpty(suffix) && suffix[0] >= 0x2E80 && name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal);
        return glued ? name.Substring(0, name.Length - suffix.Length) : name;
    }

    // 国号连着类别一气打下来的("大明帝国")：去掉紧挨着的类别与方位，免得再拼一遍
    public static string Realm(string typed, string prefix, string type, string tail)
    {
        string name = typed?.Trim() ?? "";
        if (Glued(tail) && name.Length > tail.Length && name.EndsWith(tail, StringComparison.Ordinal)) name = name.Substring(0, name.Length - tail.Length).Trim();
        if (Glued(type) && name.Length > type.Length && name.EndsWith(type, StringComparison.Ordinal)) name = name.Substring(0, name.Length - type.Length).Trim();
        if (Glued(prefix) && name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.Ordinal)) name = name.Substring(prefix.Length).Trim();
        return name;
    }

    private static bool Glued(string part) => !string.IsNullOrEmpty(part) && part.Any(c => c >= 0x2E80);
}
