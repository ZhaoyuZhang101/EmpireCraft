using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一任在位的起止(世界时间，剧本前史早于开局的为负)与在位年数
public struct ReignSpan
{
    public double From, To;
    public int Years;
}

// 史册各页落在哪一段时间：按页上记事的时刻排，不按在位年数首尾相加。
// 在位年数是抹掉零头的整数，两任之间还有空位，加出来的轴越往后越偏，记事跟着落错年份、落到别人名下
public static class ReignClock
{
    public const double Year = 60d;

    // 头一年算第一年，在世、已故、国祚都照这个数
    public static int Count(double from, double to) => Math.Max(0, (int)Math.Floor((to - from) / Year + 1e-6d)) + 1;

    // living：末页是当今的，从 since 在位到 end；否则 end 是亡国(或眼下)那一刻，只用来放没有时刻的页
    public static ReignSpan[] Lay(IReadOnlyList<EmpireCraftHistory> pages, bool living, double since, double end)
    {
        int count = pages.Count;
        var spans = new ReignSpan[count];
        var known = new bool[count];
        double before = double.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            (double first, double last) = Told(pages[i]);
            if (living && i == count - 1)
            {
                double from = since <= end ? since : first >= 0d ? first : end;
                spans[i] = new ReignSpan { From = Math.Min(end, Math.Max(from, before)), To = end, Years = Count(from, end) };
                known[i] = true;
                continue;
            }
            if (last < 0d) continue;
            // 剧本里开局前就在位的：记事从开局起，在位年数却更长，照年数往前推
            double begin = Math.Max(before, Math.Min(first, last - Math.Max(0, pages[i].total_time) * Year));
            before = Math.Max(begin, last);
            spans[i] = new ReignSpan { From = begin, To = before, Years = Count(begin, before) };
            known[i] = true;
        }

        // 没有时刻的(剧本写的先帝)：后头有人的接在他前头，后头没人的接在前一位后头
        for (int i = count - 1; i >= 0; i--)
        {
            if (known[i] || i + 1 < count && !known[i + 1]) continue;
            int previous = i - 1;
            while (previous >= 0 && !known[previous]) previous--;
            if (i + 1 == count && previous >= 0) continue;
            double to = i + 1 < count ? spans[i + 1].From : end, floor = previous >= 0 ? spans[previous].To : double.NegativeInfinity;
            spans[i] = Untold(pages[i], Math.Min(to, Math.Max(floor, to - Length(pages[i]) * Year)), to);
            known[i] = true;
        }
        for (int i = 1; i < count; i++)
        {
            if (known[i]) continue;
            double from = spans[i - 1].To;
            spans[i] = Untold(pages[i], from, Math.Max(from, Math.Min(end, from + Length(pages[i]) * Year)));
            known[i] = true;
        }
        return spans;
    }

    // 本朝从哪一页起：开国之君那页；分出去另立的朝廷抄着旧朝史册的，从姓氏、国号都换了的那页起
    public static int DynastyStart(IReadOnlyList<EmpireCraftHistory> pages)
    {
        for (int i = pages.Count - 1; i > 0; i--)
        {
            EmpireCraftHistory page = pages[i], before = pages[i - 1];
            if (page.is_republic != before.is_republic) return i;
            if (!page.is_republic && page.is_first) return i;
            if (!page.is_republic && Differ(NameOf(page), NameOf(before)) && Differ(page.royal_surname, before.royal_surname)) return i;
        }
        return 0;
    }

    private static ReignSpan Untold(EmpireCraftHistory page, double from, double to) => new() { From = from, To = to, Years = Length(page) };

    private static int Length(EmpireCraftHistory page) => Math.Max(1, page.total_time);

    private static string NameOf(EmpireCraftHistory page) => string.IsNullOrWhiteSpace(page.dynasty_name) ? page.empire_name : page.dynasty_name;

    private static bool Differ(string one, string other) => !string.IsNullOrWhiteSpace(one) && !string.IsNullOrWhiteSpace(other) && one != other;

    // 头一条、末一条有时刻的记事；都没有为 -1
    private static (double first, double last) Told(EmpireCraftHistory page)
    {
        double first = -1d, last = -1d;
        foreach (HistoryDescription item in page.descriptions ?? Enumerable.Empty<HistoryDescription>())
        {
            if (item == null || item.timestamp < 0d) continue;
            if (first < 0d || item.timestamp < first) first = item.timestamp;
            if (item.timestamp > last) last = item.timestamp;
        }
        return (first, last);
    }
}
