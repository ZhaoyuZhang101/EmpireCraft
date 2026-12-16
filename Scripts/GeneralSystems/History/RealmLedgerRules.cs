using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;

namespace EmpireCraft.Scripts.GeneralSystems;

// 列国账里只认数的那些算法：名分的起讫、源流图怎么排。不碰世界对象(见 RealmLedger、AnnalsPage.Origins)
public static class RealmLedgerRules
{
    public const string Member = "member", Tribute = "tribute", Vassal = "vassal", Puppet = "puppet", Colony = "colony", War = "war";
    public static readonly string[] Kinds = { Tribute, Vassal, Member, Puppet, Colony, War };

    // 一段名分怎么收的场。war：两国眼下在交战；turned：换成了同一家的另一种名分
    public static string EndOf(string kind, bool war, bool turned, bool lordGone, string subjectEnd, bool byLord)
    {
        if (turned) return "turned";
        if (subjectEnd != null) return byLord ? subjectEnd == "conquered" ? "destroyed" : "merged" : "lost";
        if (lordGone) return "lordless";
        if (kind == War) return "peace";
        if (war) return "revolt";
        return kind switch { Member => "seceded", Tribute => "lapsed", _ => "free" };
    }

    // 和上一轮对一遍：没了的收尾，新有的开头。now 里一项 = (上家, 下家, 名分)
    public static void Compare(List<RealmTie> ties, HashSet<(int a, int b, string kind)> seen, double time, Func<RealmTie, bool, string> end)
    {
        var open = new HashSet<(int, int, string)>();
        foreach (RealmTie tie in ties)
        {
            if (tie.to >= 0d) continue;
            if (seen.Contains((tie.a, tie.b, tie.kind)))
            {
                open.Add((tie.a, tie.b, tie.kind));
                continue;
            }
            tie.to = time;
            tie.end = end(tie, tie.kind != War && seen.Any(item => item.kind != War && item.a == tie.a && item.b == tie.b));
        }
        foreach ((int a, int b, string kind) in seen.OrderBy(item => item.a).ThenBy(item => item.b))
        {
            if (open.Contains((a, b, kind))) continue;
            // 断了不到一年又续上的接着算
            RealmTie last = ties.FindLast(tie => tie.a == a && tie.b == b && tie.kind == kind);
            if (last != null && last.to >= 0d && time - last.to < 60d && kind != War)
            {
                last.to = -1d;
                last.end = null;
            }
            else ties.Add(new RealmTie { a = a, b = b, kind = kind, from = time });
        }
    }

    // 记得太多时丢最不要紧的：先丢收了场的、最短的
    public static void TrimTies(List<RealmTie> ties, int cap)
    {
        if (ties.Count <= cap) return;
        var drop = new HashSet<RealmTie>(ties.Where(tie => tie.to >= 0d).OrderBy(tie => (tie.to - tie.from) * (tie.kind == War ? 0.5d : 1d)).Take(ties.Count - cap * 9 / 10));
        ties.RemoveAll(drop.Contains);
    }

    // 丢掉亡了、没有后继、没做过帝国、也没有往来记着的小国，最早的先丢
    public static void TrimRealms(List<RealmEntry> realms, List<RealmTie> ties, int cap)
    {
        if (realms.Count <= cap) return;
        var used = new HashSet<int>(realms.Select(item => item.mother).Concat(realms.Select(item => item.ender)).Concat(ties.SelectMany(tie => new[] { tie.a, tie.b })));
        var drop = new HashSet<RealmEntry>(realms.Where(item => item.to >= 0d && item.empire_at < 0d && !used.Contains(item.n)).OrderBy(item => item.to).Take(realms.Count - cap * 9 / 10));
        realms.RemoveAll(drop.Contains);
    }

    public sealed class Branch
    {
        public RealmEntry Realm;
        public int Row, Depth;
        public bool Own;
    }

    // 源流图的行：往上数几代母国(只取这一条线)，再是本国(改过朝代的几条)，再是从它们分出来的各国，一支一支往下排。
    // hidden：旋起旋灭、没有后继的小国有几个没画
    public static List<Branch> Tree(IReadOnlyList<RealmEntry> realms, ICollection<int> own, int up, int cap, double shortest, out int hidden)
    {
        var byId = realms.ToDictionary(item => item.n);
        var children = realms.Where(item => item.mother > 0 && item.mother != item.n).GroupBy(item => item.mother).ToDictionary(group => group.Key, group => group.OrderBy(item => item.from).ThenBy(item => item.n).ToList());
        var rows = new List<Branch>();
        var seen = new HashSet<int>();
        int left = 0;
        List<RealmEntry> mine = realms.Where(item => own.Contains(item.n)).OrderBy(item => item.from).ThenBy(item => item.n).ToList();
        if (mine.Count > 0)
        {
            var chain = new List<RealmEntry>();
            for (int at = mine[0].mother; chain.Count < up && byId.TryGetValue(at, out RealmEntry elder) && !own.Contains(at) && !chain.Contains(elder); at = elder.mother) chain.Add(elder);
            chain.Reverse();
            foreach (RealmEntry elder in chain)
            {
                seen.Add(elder.n);
                rows.Add(new Branch { Realm = elder, Row = rows.Count });
            }
            int depth = chain.Count;
            foreach (RealmEntry item in mine)
            {
                seen.Add(item.n);
                rows.Add(new Branch { Realm = item, Row = rows.Count, Depth = depth, Own = true });
            }
            foreach (RealmEntry item in mine) Walk(item.n, depth + 1);
        }
        hidden = left;
        return rows;

        void Walk(int n, int depth)
        {
            if (!children.TryGetValue(n, out List<RealmEntry> list)) return;
            foreach (RealmEntry child in list)
            {
                if (seen.Contains(child.n)) continue;
                bool passing = child.to >= 0d && child.to - child.from < shortest && child.empire_at < 0d && !children.ContainsKey(child.n);
                if (passing || rows.Count >= cap)
                {
                    left++;
                    continue;
                }
                seen.Add(child.n);
                rows.Add(new Branch { Realm = child, Row = rows.Count, Depth = depth });
                if (depth < 12) Walk(child.n, depth + 1);
            }
        }
    }
}
