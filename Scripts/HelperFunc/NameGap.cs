using System;
using System.Text;

namespace EmpireCraft.Scripts.HelperFunc;

// 人名、国名、地名各段之间存着窄空格，拆姓名、拆国号都认它(见 OverallHelperFunc.SplitNameParts)，所以只在显示时去掉
// (用户 2026-12-18「可以把人名以及国名地名中间的窄空格去掉了」)：挨着中日文字的不显示，西文两段之间的照旧
public static class NameGap
{
    private static bool Gap(char c) => c is '\u200A' or '\u2009';
    private static bool Wide(char c) => c >= 0x2E80;

    // 搜名字：看见的是连着的，照看见的搜也要搜得到
    public static bool NameHas(this string name, string typed) =>
        Hide(name)?.IndexOf(Hide(typed) ?? "", StringComparison.OrdinalIgnoreCase) >= 0;

    // 改名框里：挨着中日文字的窄空格换成普通空格，看得见、打得出
    public static string ForEdit(string text) => Replace(text, " ");

    // 改完放回去：原名带窄空格的，挨着中日文字的空格还按窄空格存；一个字没动的原样还回去
    public static string FromEdit(string typed, string original)
    {
        if (original == null || typed == ForEdit(original)) return original ?? typed;
        var kept = new StringBuilder(typed.Length);
        for (int i = 0; i < typed.Length; i++)
            kept.Append(typed[i] == ' ' && (i > 0 && Wide(typed[i - 1]) || i + 1 < typed.Length && Wide(typed[i + 1])) ? '\u200A' : typed[i]);
        return kept.ToString();
    }

    public static string Hide(string text) => Replace(text, "");

    private static string Replace(string text, string with)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('\u200A') < 0 && text.IndexOf('\u2009') < 0) return text;
        var shown = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (!Gap(text[i]))
            {
                shown.Append(text[i]);
                continue;
            }
            int end = i;
            while (end < text.Length && Gap(text[end])) end++;
            if (i > 0 && Wide(text[i - 1]) || end < text.Length && Wide(text[end])) shown.Append(with);
            else shown.Append(text, i, end - i);
            i = end - 1;
        }
        return shown.ToString();
    }
}
