using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册里的一篇表或志(用户 2026-12-25 "总之要做成详细的百科全书""就围绕当时那个朝代的")：几张小表连着排，
// 由 BookGazette 从世界里抄来，字已去掉标签。哪一篇没有内容就不出
// 篇首的整幅图：没有、分省图、胜负与城数、往来图
public enum BookLead { None, Provinces, Campaign, Web }

// 一张小表画成什么样：照列、条形、名牌、书、家人名牌、时间轴、历年名目、起讫条、旗帜(见 BookFigures)
public enum BookLook { Table, Bars, Cards, Volumes, Family, Moments, Tags, Spans, Banners }

public sealed class BookSheet
{
    public BookLead Lead;
    // 志(false)还是表(true)
    public bool Table;
    public string Title = "", Note = "";
    public readonly List<BookGrid> Grids = new();
    public bool Empty => Grids.All(grid => grid.Rows.Count == 0);
}

public sealed class BookGrid
{
    public string Caption = "";
    public string[] Heads = Array.Empty<string>();
    public readonly List<BookCell[]> Rows = new();
    public BookLook Look;
    // 条形的满格是多少(几张条形要能互比时给；0 为本表最大的)
    public float Full;
    // 起讫条两头的年份
    public string From = "", To = "";
    // 叙事的一栏靠左排(从 0 数；没有为 -1)
    public int Prose = -1;
    // 小标题写的是哪一国、哪一省：别处提到它链到这里
    public string Place;
}

// 一段名分或战事，落在整条时间的几成到几成
public sealed class BookSpan
{
    public float From, To;
    public string Kind = "";
}

public sealed class BookCell
{
    // 一格里可以有几个人
    public readonly List<(string text, long person)> Parts = new();
    // 这一格写的是哪座城、哪一国：别处提到它链到这里
    public string Place;
    // 户口这类大数照写阿拉伯数字，不换汉字
    public bool Raw;
    // 画图用：旗徽、图标(哪一类)、名目下的小字、长短、各段起讫；Faint 是缺任、已亡的
    public PlateImage Image;
    public string Mark = "", Note = "";
    public float Value;
    public bool Faint;
    public readonly List<BookSpan> Spans = new();

    public static implicit operator BookCell(string text) => Of(text);

    public static BookCell Number(long value) => new() { Raw = true, Value = value, Parts = { (value.ToString(), -1L) } };

    public static BookCell Of(string text, long person = -1L, string place = null)
    {
        var cell = new BookCell { Place = place };
        if (!string.IsNullOrWhiteSpace(text)) cell.Parts.Add((text, person));
        return cell;
    }
}

// 各篇之间互相点过去：人名到本纪、世家、列传，城名到地理志，国名到邦交志。
// 同一篇里一个名字只链头一回；重名的、单字的不链
public sealed class BookIndex
{
    private readonly Dictionary<string, string> _links = new();
    private readonly HashSet<string> _twice = new();
    private Dictionary<char, List<string>> _byHead;

    public void Add(string name, string href)
    {
        name = (name ?? "").Trim();
        if (name.Length < 2 || string.IsNullOrEmpty(href) || _twice.Contains(name)) return;
        if (_links.TryGetValue(name, out string other))
        {
            if (other == href) return;
            _links.Remove(name);
            _twice.Add(name);
        }
        else _links[name] = href;
        _byHead = null;
    }

    // 转义好的一段字，名字带上链接；self 是本篇的文件名，seen 记本篇链过的
    public string Weave(string text, string self, HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(text) || _links.Count == 0) return BookEpub.Esc(text);
        _byHead ??= _links.Keys.GroupBy(name => name[0]).ToDictionary(group => group.Key, group => group.OrderByDescending(name => name.Length).ToList());
        var html = new StringBuilder();
        int plain = 0;
        for (int i = 0; i < text.Length;)
        {
            string found = !_byHead.TryGetValue(text[i], out List<string> names) ? null
                : names.FirstOrDefault(name => string.CompareOrdinal(text, i, name, 0, name.Length) == 0 && Whole(text, i, name.Length));
            if (found == null)
            {
                i++;
                continue;
            }
            string href = _links[found];
            if (!href.StartsWith(self + "#", StringComparison.Ordinal) && href != self && seen.Add(found))
            {
                html.Append(BookEpub.Esc(text.Substring(plain, i - plain))).Append($"<a class=\"ref\" href=\"{href}\">{BookEpub.Esc(found)}</a>");
                plain = i + found.Length;
            }
            i += found.Length;
        }
        return html.Append(BookEpub.Esc(text.Substring(plain))).ToString();
    }

    // 西文名字要整词
    private static bool Whole(string text, int at, int length)
    {
        bool Latin(int i) => i >= 0 && i < text.Length && text[i] < 0x2E80 && char.IsLetterOrDigit(text[i]);
        return !(Latin(at - 1) && Latin(at)) && !(Latin(at + length - 1) && Latin(at + length));
    }
}

// 旧史册只记城名：把当年的城单对到今天的城上，好照着画出当年的疆域
public static class BookTerritory
{
    public sealed class Town
    {
        // 全名(洛阳郡)与用过的本名(洛阳、旧称)
        public string Full = "";
        public readonly HashSet<string> Names = new();
        public float X, Y;
    }

    // 去掉郡、县、府这些随制度变的通名
    public static string Bare(string name)
    {
        name = (name ?? "").Trim();
        int gap = name.IndexOfAny(new[] { '\u200A', '\u2009', '\u2006' });
        return gap > 0 ? name.Substring(0, gap) : name;
    }

    // 返回对上的城(在 towns 里的位置)。先认全名，再认独一份的本名；几座城同名的，取离已对上的最近的
    public static HashSet<int> Match(IEnumerable<string> names, IReadOnlyList<Town> towns)
    {
        var full = new Dictionary<string, int>();
        var bare = new Dictionary<string, List<int>>();
        for (int i = 0; i < towns.Count; i++)
        {
            if (towns[i].Full.Length > 0 && !full.ContainsKey(towns[i].Full)) full[towns[i].Full] = i;
            foreach (string name in towns[i].Names)
            {
                if (!bare.TryGetValue(name, out List<int> list)) bare[name] = list = new List<int>();
                list.Add(i);
            }
        }
        var found = new HashSet<int>();
        var unsure = new List<List<int>>();
        foreach (string name in names.Distinct())
        {
            bare.TryGetValue(Bare(name), out List<int> same);
            if (full.TryGetValue(name, out int exact)) found.Add(exact);
            else if (same is { Count: 1 }) found.Add(same[0]);
            else if (same != null) unsure.Add(same);
        }
        if (unsure.Count == 0) return found;
        float cx = found.Count == 0 ? 0f : found.Average(i => towns[i].X), cy = found.Count == 0 ? 0f : found.Average(i => towns[i].Y);
        foreach (List<int> same in unsure)
        {
            List<int> free = same.Where(i => !found.Contains(i)).ToList();
            if (free.Count == 0) continue;
            found.Add(free.OrderBy(i => (towns[i].X - cx) * (towns[i].X - cx) + (towns[i].Y - cy) * (towns[i].Y - cy)).First());
        }
        return found;
    }
}
