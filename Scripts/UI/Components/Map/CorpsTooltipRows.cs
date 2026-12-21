using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.UI.Components;

// 兵牌悬停里逐支列军的排版(纯算式，便于单测；用在 CorpsMapRenderer.ShowCounterTooltip)。
// 原版悬停左右两栏是叠在一起的两段字，互不让位：番号、统领写在左边，兵种、兵力、组织度、任务写在右边，
// 两头一长就叠成一团。这里按栏宽挑写法：右边从最细的写法起，整张表都放得下才用，放不下就少写几样；
// 最短的写法还放不下的，番号截断。
public static class CorpsTooltipRows
{
    // 原版悬停(tooltip_normal)正文栏宽、字号，左右两段之间至少空多少
    public const float Width = 94f, Gap = 4f;
    private const float FontSize = 6f, Narrow = 0.52f;

    // 一段字多宽：汉字一个字号，数字、字母、标点约半个(按群友截图量的；UIHelper.EstimateTextWidth 按 0.6 估，会截得过头)
    public static float Measure(string text)
    {
        float width = 0f;
        foreach (char c in text ?? "") width += c >= 0x2E80 ? FontSize : FontSize * Narrow;
        return width;
    }

    // 用第几种写法：values 每行按从细到简排好，各行写法数一样
    public static int Level(IReadOnlyList<float> names, IReadOnlyList<float[]> values, float width = Width)
    {
        int levels = values.Count == 0 ? 0 : values.Min(row => row.Length);
        for (int level = 0; level < levels; level++)
        {
            bool fits = true;
            for (int i = 0; i < names.Count && fits; i++) fits = names[i] + Gap + values[i][level] <= width;
            if (fits) return level;
        }
        return Math.Max(0, levels - 1);
    }

    // 番号放不下的截断，末尾加省略号
    public static string Trim(string name, float room)
    {
        if (string.IsNullOrEmpty(name) || Measure(name) <= room) return name;
        int length = name.Length;
        while (length > 1 && Measure(name.Substring(0, length) + "…") > room) length--;
        return name.Substring(0, length).TrimEnd() + "…";
    }

    // 番号里已经带着国名的(帝国成员的军叫"江南镇军丙字营")不再另写一遍国名
    public static string WithRealm(string name, string realm) =>
        string.IsNullOrEmpty(realm) || name != null && name.Contains(realm) ? name : $"{realm} {name}";
}
