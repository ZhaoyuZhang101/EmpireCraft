using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 史册里同一件事换着说法记了几遍(用户 2026-12-16 "历史记录有重复的，比如称帝，会多种说法来至少两遍")：
// 称帝时"称帝""定国号""登基""以某名分称帝"是几个系统各写各的，民变的"宣战""起事""苛政猛于虎"也是。
// 这里在读史册时把它们并成一条：留说得最全的那句，别的说法里独有的(年号、都城、名分)接在后头。
//   · 史册原文不动，旧存档一样管用；国史页(NationAnnals)、终端的史册(TerminalHost.Annals)都走这里；
//   · 只并同一时刻、说的是同一批人或国的：照语言文件里的句式认出是哪一种说法，再比对句中的名字；
//   · 只做字符串处理，不碰世界对象。
public sealed class HistoryTwins
{
    // 同一时刻：一个月是 5
    private const double Moment = 1d;
    // 一条最多往两边看几条
    private const int Reach = 40;

    // 留 Keep 那句，并掉 Drop 那句；Names 是要对得上的名字个数；Join 是接在后头的半句(按 Drop 句里各空的次序填)
    private readonly struct Rule
    {
        public readonly string Keep, Drop, Join;
        public readonly int Names;

        public Rule(string keep, string drop, int names, string join = null)
        {
            Keep = keep;
            Drop = drop;
            Names = names;
            Join = join;
        }
    }

    private sealed class Pattern
    {
        public string Key, Literal;
        public int Weight;
        public Regex Form;
    }

    private static readonly string[] Founded =
        { "history_new_empire", "history_new_empire_west", "history_new_kingdom_west", "history_new_government", "become_new_empire_log", "become_new_empire_west_log", "become_new_kingdom_west_log" };
    private static readonly string[] Named =
    {
        "history_empire_name_selected", "empire_name_reason_dominion", "empire_name_reason_own", "empire_name_reason_enfeoffed", "empire_name_reason_grand",
        "empire_name_reason_grand_meaning", "empire_name_reason_restored", "empire_name_reason_banner", "empire_name_reason_ancestral"
    };
    private static readonly string[] Routed = { "empire_formation_route_history", "empire_formation_route_history_king" };
    private static readonly string[] Enthroned = { "history_new_emperor", "history_new_emperor_west", "history_new_king_west", "history_new_head_of_state" };
    private static readonly string[] Accession =
    {
        "accession_history_deposed", "accession_history_coup", "accession_history_strife", "accession_history_palace_coup", "accession_history_usurp",
        "accession_history_military_coup", "accession_history_court_choice", "accession_history_acclaimed", "accession_history_partition",
        "accession_history_enthroned", "accession_history_fled", "accession_history_raised", "accession_history_restoration"
    };

    private static readonly List<Rule> Rules = Build();
    private static readonly HashSet<string> Opening = new(Founded.Concat(Named).Concat(Routed));

    private static List<Rule> Build()
    {
        var rules = new List<Rule>();
        void Add(string keep, string drop, int names, string join = null) => rules.Add(new Rule(keep, drop, names, join));

        // 即位：怎么上台的 > 篡位 > 称帝定国号 > 登基。都城、国号、年号、名分接在后头
        foreach (string keep in Accession.Concat(new[] { "history_powerful_minister_usurpation" }))
        {
            if (keep != "history_powerful_minister_usurpation") Add(keep, "history_powerful_minister_usurpation", 1);
            foreach (string drop in Founded.Take(4)) Add(keep, drop, 1, "annals_join_state");
            Add(keep, "become_new_empire_log", 1, "annals_join_name");
            Add(keep, "become_new_empire_west_log", 1, "annals_join_name");
            Add(keep, "become_new_kingdom_west_log", 1, "annals_join_name");
        }
        foreach (string keep in Accession.Concat(new[] { "history_powerful_minister_usurpation" }).Concat(Founded))
        {
            Add(keep, "history_new_emperor", 1, "annals_join_era");
            Add(keep, "history_new_emperor_west", 1);
            Add(keep, "history_new_king_west", 1);
            Add(keep, "history_new_head_of_state", 1);
            foreach (string drop in Routed) Add(keep, drop, 1, "annals_join_right");
            foreach (string drop in Named) Add(keep, drop, 1);
        }
        // 史书里的比世界消息里的全
        Add("history_new_empire", "become_new_empire_log", 1);
        Add("history_new_empire_west", "become_new_empire_west_log", 1);
        Add("history_new_kingdom_west", "become_new_kingdom_west_log", 1);

        // 起事：缘由那句最全(各地民变同一天起好几处，按起事的那一方认)
        string[] risings = { "harsh_uprising_history", "sect_revolt_history", "rite_revolt_history", "nation_independence_history" };
        foreach (string drop in risings) Add("rebellion_cause_history", drop, 1);
        Add("rebellion_cause_history", "history_war_declared", 1);
        foreach (string keep in risings) Add(keep, "history_war_declared", 1);

        // 开战、停战：各系统自己的说法比"某某向某某宣战""战争结束"说得明白
        foreach (string keep in new[] { "founder_unify_war_history", "unify_pacify_war_history", "steppe_feud_history" }) Add(keep, "history_war_declared", 2);
        Add("steppe_feud_draw_history", "history_war_ended_peace", 2);
        foreach (string keep in new[]
                 {
                     "war_reparations_signed", "war_reparations_signed_once", "tribal_war_tribute", "peace_withdraw_history", "war_peace_annexed",
                     "unify_annex_history", "unify_submit_history"
                 })
            foreach (string drop in new[] { "history_war_ended_peace", "history_war_ended_attacker_victory", "history_war_ended_defender_victory" }) Add(keep, drop, 2);

        Add("empire_join_member_war_history", "join_empire_war_log", 2);
        Add("small_state_submit_history", "history_join_taken_alliance", 2);
        Add("tianxia_tribute_history", "history_join_taken_alliance", 2);
        return rules;
    }

    private readonly Func<string, string> _say;
    private readonly List<Pattern> _patterns;
    private static readonly Regex Blank = new(@"(?:\{\d+[^}]*\}|\$\w+\$)+", RegexOptions.CultureInvariant);

    // say：语言键 → 当前语言的句子，没有的给空
    public HistoryTwins(Func<string, string> say)
    {
        _say = say;
        _patterns = Rules.SelectMany(rule => new[] { rule.Keep, rule.Drop }).Distinct().Select(Compile).Where(pattern => pattern != null)
            .OrderByDescending(pattern => pattern.Weight).ToList();
    }

    private Pattern Compile(string key)
    {
        string text = Tidy(_say(key));
        if (text.Length == 0) return null;
        // 挨着的几个空分不开，当一个
        string[] parts = Blank.Split(text);
        if (parts.Length < 2) return null;
        return new Pattern
        {
            Key = key, Literal = parts.OrderByDescending(part => part.Length).First(), Weight = parts.Sum(part => part.Length),
            Form = new Regex("^" + string.Join("(.+?)", parts.Select(Regex.Escape)) + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant)
        };
    }

    private static string Tidy(string text) => (text ?? "").Trim().TrimEnd('。', '.').TrimEnd();

    private (string key, string[] names) Read(string text)
    {
        text = Tidy(text);
        // 句子里固定的字多的先认(称帝两种说法，一种是另一种的开头)
        foreach (Pattern pattern in _patterns)
        {
            if (text.IndexOf(pattern.Literal, StringComparison.Ordinal) < 0) continue;
            Match match = pattern.Form.Match(text);
            if (match.Success) return (pattern.Key, match.Groups.Cast<Group>().Skip(1).Select(group => group.Value.Trim()).ToArray());
        }
        return (null, null);
    }

    // 各条并进哪一条：自己留着的写自己的序号，并掉的写并进去的那条，-1 整条不要。lines 的 text 会改成并好的句子。
    // before：剧本里开局前就在位了，或接的是剧本里的前代——开局那一刻自动写的"称帝、定国号"不是真事；
    // reigning：剧本已经写了这一位的即位，连自动写的"登基"也不要。没有时刻的(剧本前史)不参与合并
    public int[] Fold(IList<(double at, string text)> lines, bool before = false, bool reigning = false)
    {
        int count = lines.Count;
        var into = new int[count];
        var read = new (string key, string[] names)[count];
        double opened = before ? lines.Where(line => line.at >= 0d).Select(line => line.at).DefaultIfEmpty(-1d).Min() : -1d;
        bool Near(int one, int other) => lines[one].at >= 0d && lines[other].at >= 0d && Math.Abs(lines[one].at - lines[other].at) <= Moment;
        for (int i = 0; i < count; i++)
        {
            into[i] = i;
            bool crowd = i > 0 && Near(i, i - 1) || i + 1 < count && Near(i, i + 1);
            bool opening = before && lines[i].at >= 0d && lines[i].at - opened <= Moment;
            if (!crowd && !opening) continue;
            read[i] = Read(lines[i].text);
            if (opening && read[i].key != null && (Opening.Contains(read[i].key) || reigning && Enthroned.Contains(read[i].key))) into[i] = -1;
        }

        for (int i = 0; i < count; i++)
        {
            // 一字不差的
            for (int j = i - 1; into[i] == i && j >= 0 && i - j <= Reach && Near(i, j); j--)
                if (into[j] >= 0 && lines[j].text == lines[i].text) into[i] = j;
        }
        foreach (Rule rule in Rules)
            for (int i = 0; i < count; i++)
            {
                if (into[i] != i || read[i].key != rule.Drop) continue;
                int keeper = -1;
                for (int far = 1; far <= Reach && keeper < 0; far++)
                    foreach (int j in new[] { i - far, i + far })
                        if (keeper < 0 && j >= 0 && j < count && into[j] == j && read[j].key == rule.Keep && Near(i, j) && Same(read[j].names, read[i].names, rule.Names))
                            keeper = j;
                if (keeper < 0) continue;
                into[i] = keeper;
                string join = rule.Join == null ? "" : _say(rule.Join);
                if (string.IsNullOrEmpty(join)) continue;
                string more = string.Format(join, read[i].names.Concat(Enumerable.Repeat("", 4)).Cast<object>().ToArray());
                lines[keeper] = (lines[keeper].at, Tidy(lines[keeper].text) + more);
            }
        for (int i = 0; i < count; i++)
            for (int guard = 0; into[i] >= 0 && into[into[i]] != into[i] && guard < count; guard++) into[i] = into[into[i]];
        return into;
    }

    // 两句里的名字对得上：要对 need 个的，各找各的，不能两个都落在同一个上
    private static bool Same(string[] one, string[] other, int need)
    {
        if (need <= 1) return one.Length > 0 && other.Length > 0 && one.Any(name => Alike(name, other[0]));
        if (other.Length < 2) return false;
        for (int i = 0; i < one.Length; i++)
            for (int j = 0; j < one.Length; j++)
                if (i != j && Alike(one[i], other[0]) && Alike(one[j], other[1])) return true;
        return false;
    }

    // 同一个名字的长短写法：魏 / 魏 朝，夫余 / 大 夫余 匈鲁斯，渠州 / 渠州民变，单于都护府 宣慰司 / 单于都护府 羁縻州。
    // 单字的要自成一截(汉 朝里的汉)，不然汉会认到汉中头上
    private static bool Alike(string one, string other)
    {
        string a = Solid(one), b = Solid(other);
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;
        string shorter = a.Length <= b.Length ? a : b, longer = a.Length <= b.Length ? b : a;
        if (shorter.Length == 1) return (a.Length <= b.Length ? other : one).Split(' ').Contains(shorter);
        if (longer.IndexOf(shorter, StringComparison.Ordinal) >= 0) return true;
        int same = 0;
        while (same < shorter.Length && a[same] == b[same]) same++;
        return same >= 3 && same * 2 >= shorter.Length;
    }

    private static string Solid(string name)
    {
        var solid = new StringBuilder(name.Length);
        foreach (char c in name)
            if (!char.IsWhiteSpace(c)) solid.Append(c);
        return solid.ToString();
    }
}
