using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世系树：把一串前后相承的人(历代君主、历代宗子)连同连起他们的祖先接成树，再排好位置。只算不画，
// 国史页(AnnalsPage)与世家世系表(LineageChartWindow)共用。
//   · 沿帝系往上(一般是父亲)接到已有的人为止；前后两位不在一棵树上的，沿父母两边找共同祖先接起来；
//   · 开国之人之上至多留 AncestorsAboveFounder 代；查不到血缘的前后两位记进 Succession，另画一条相承线；
//   · 谱上对不上的人(剧本写的先君)单独一格；chainLoose 时前后相接竖着排，不然几十位横铺一长条
public sealed class LineageTree
{
    private const int AncestorsAboveFounder = 3, MaxTraceGenerations = 12;

    public sealed class Node
    {
        public PersonalClanIdentity Identity;
        // 第几位(0 起)；只为连线画出来的祖先为 -1
        public int Order = -1;
        public Node Parent;
        public readonly List<Node> Children = new();
        // 竖着接在前一位下面、但没有血缘可查
        public bool Chained;
        // 画多宽：中心往左、往右各多少；由画的人先定(measure)
        public float Left, Right;
        public float X;
        public int Depth;
        public bool Ruler => Order >= 0;
    }

    public readonly List<Node> Roots = new();
    // 按先后，一位一个(同一人两度在位的指向同一格)
    public readonly List<Node> Rulers = new();
    public readonly List<(Node from, Node to)> Succession = new();
    public float Width { get; private set; }
    public int Rows { get; private set; }

    public IEnumerable<Node> All => Roots.SelectMany(Walk);

    public LineageTree(IReadOnlyList<PersonalClanIdentity> people, bool chainLoose = false)
    {
        var nodes = new Dictionary<long, Node>();
        var loose = new List<Node>();
        for (int i = 0; i < people.Count; i++)
        {
            PersonalClanIdentity identity = people[i];
            if (identity == null)
            {
                var single = new Node { Order = i };
                // 前一位也是谱上没有的：接在他下面
                if (chainLoose && i > 0 && people[i - 1] == null)
                {
                    single.Parent = Rulers[i - 1];
                    single.Chained = true;
                    single.Parent.Children.Add(single);
                }
                else loose.Add(single);
                Rulers.Add(single);
                continue;
            }
            Node node = Get(nodes, identity);
            if (!node.Ruler) node.Order = i;
            Rulers.Add(node);
            Node child = node;
            for (int step = 0; step < 40 && child.Parent == null; step++)
            {
                PersonalClanIdentity father = LineParent(child.Identity, nodes);
                if (father == null) break;
                bool existed = nodes.ContainsKey(father.id);
                Node parent = Get(nodes, father);
                // 谱里父子成环的旧档：不接
                if (RootOf(parent) == child) break;
                child.Parent = parent;
                if (!parent.Children.Contains(child)) parent.Children.Add(child);
                if (existed) break;
                child = parent;
            }
        }
        for (int i = 1; i < Rulers.Count; i++)
            if (RootOf(Rulers[i - 1]) != RootOf(Rulers[i])) Connect(Rulers[i - 1], Rulers[i], nodes);
        foreach (Node top in nodes.Values.Where(node => node.Parent == null).ToList())
        {
            Node root = top;
            while (!root.Ruler && root.Children.Count == 1 && GenerationsToRuler(root) > AncestorsAboveFounder)
            {
                root = root.Children[0];
                root.Parent = null;
            }
            if (!Roots.Contains(root) && Walk(root).Any(node => node.Ruler)) Roots.Add(root);
        }
        Roots.AddRange(loose);
        Roots.Sort((a, b) => FirstOrder(a).CompareTo(FirstOrder(b)));
        for (int i = 1; i < Rulers.Count; i++)
            if (RootOf(Rulers[i - 1]) != RootOf(Rulers[i])) Succession.Add((Rulers[i - 1], Rulers[i]));
    }

    private static IEnumerable<Node> Walk(Node node)
    {
        yield return node;
        foreach (Node child in node.Children)
        foreach (Node below in Walk(child))
            yield return below;
    }

    public static Node RootOf(Node node)
    {
        for (int guard = 0; guard < 400 && node?.Parent != null; guard++) node = node.Parent;
        return node;
    }

    // 这一支里最早的一位
    public static int FirstOrder(Node node) =>
        Walk(node).Where(found => found.Ruler).Select(found => found.Order).DefaultIfEmpty(int.MaxValue).Min();

    private static Node Get(Dictionary<long, Node> nodes, PersonalClanIdentity identity)
    {
        if (!nodes.TryGetValue(identity.id, out Node node)) nodes[identity.id] = node = new Node { Identity = identity };
        return node;
    }

    private static int GenerationsToRuler(Node node)
    {
        int generations = 0;
        while (node is { Ruler: false } && node.Children.Count == 1)
        {
            node = node.Children[0];
            generations++;
        }
        return generations;
    }

    // 帝系那一边的父母：一般是父亲；母亲是已在树上的君主(父亲不是)，或与本人同宗而父亲不同宗时接母亲
    // (允许女主的文化里女君所生的子女是皇族，沿父亲会接到配偶身上，与先帝断开)
    private static PersonalClanIdentity LineParent(PersonalClanIdentity person, Dictionary<long, Node> nodes)
    {
        PersonalClanIdentity father = person.father > 0 ? SpecificClanManager.getPerson(person.father) : null;
        PersonalClanIdentity mother = person.mother > 0 ? SpecificClanManager.getPerson(person.mother) : null;
        if (mother == null || father == null) return father;
        bool motherIn = nodes.ContainsKey(mother.id), fatherIn = nodes.ContainsKey(father.id);
        if (motherIn != fatherIn) return motherIn ? mother : father;
        return mother.specific_clan_id == person.specific_clan_id && father.specific_clan_id != person.specific_clan_id ? mother : father;
    }

    // 两位隔得远(堂亲、叔侄、宗室入继)：沿父母两边往上找最近的共同祖先，把两条路上的人都接上
    // (用户 2026-10-15："把他们之间有关系的所有角色卡片都放上去直到连上")
    private static void Connect(Node a, Node b, Dictionary<long, Node> nodes)
    {
        if (a?.Identity == null || b?.Identity == null) return;
        (Dictionary<long, int> distA, Dictionary<long, long> downA) = Ancestry(a.Identity);
        (Dictionary<long, int> distB, Dictionary<long, long> downB) = Ancestry(b.Identity);
        long best = -1L;
        int bestDistance = int.MaxValue;
        foreach (KeyValuePair<long, int> pair in distA)
            if (distB.TryGetValue(pair.Key, out int other) && pair.Value + other < bestDistance)
            {
                best = pair.Key;
                bestDistance = pair.Value + other;
            }
        if (best < 0) return;
        Link(b, best, downB, nodes);
        Link(a, best, downA, nodes);
    }

    // 往上的祖先：到本人隔几代，以及路上往下一步是谁
    private static (Dictionary<long, int> distance, Dictionary<long, long> down) Ancestry(PersonalClanIdentity start)
    {
        var distance = new Dictionary<long, int> { [start.id] = 0 };
        var down = new Dictionary<long, long>();
        var queue = new Queue<PersonalClanIdentity>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            PersonalClanIdentity person = queue.Dequeue();
            int depth = distance[person.id];
            if (depth >= MaxTraceGenerations) continue;
            foreach (long parentId in new[] { person.father, person.mother })
            {
                if (parentId <= 0 || distance.ContainsKey(parentId)) continue;
                PersonalClanIdentity parent = SpecificClanManager.getPerson(parentId);
                if (parent == null) continue;
                distance[parentId] = depth + 1;
                down[parentId] = person.id;
                queue.Enqueue(parent);
            }
        }
        return (distance, down);
    }

    // 从共同祖先一路往下接到这一位(路上已有的人换到这条线上)
    private static void Link(Node start, long ancestorId, Dictionary<long, long> down, Dictionary<long, Node> nodes)
    {
        var path = new List<long>();
        for (long id = ancestorId; ; id = down[id])
        {
            path.Add(id);
            if (id == start.Identity.id || !down.ContainsKey(id) || path.Count > MaxTraceGenerations + 2) break;
        }
        if (path[path.Count - 1] != start.Identity.id) return;
        for (int i = 1; i < path.Count; i++)
        {
            PersonalClanIdentity upper = SpecificClanManager.getPerson(path[i - 1]), lower = SpecificClanManager.getPerson(path[i]);
            if (upper == null || lower == null) return;
            Node parent = Get(nodes, upper), child = Get(nodes, lower);
            if (child.Parent == parent) continue;
            // 防环：要接上的上一代不能是这人自己的后代
            if (Walk(child).Contains(parent)) return;
            child.Parent?.Children.Remove(child);
            child.Parent = parent;
            if (!parent.Children.Contains(child)) parent.Children.Add(child);
        }
    }

    // ───────── 添上家人 ─────────
    // 帝王不多(至多 rulers 位)时，每位添上正配与至多 sons 个儿子(按出生)，谱上已有的不重复；返回各位的正配(画在旁边，不进树)。
    // 史书页的世系图、书册的世系表共用
    public Dictionary<Node, PersonalClanIdentity> AddKin(int rulers, int sons)
    {
        var consorts = new Dictionary<Node, PersonalClanIdentity>();
        if (Rulers.Distinct().Count() > rulers) return consorts;
        var known = new HashSet<long>(All.Where(node => node.Identity != null).Select(node => node.Identity.id));
        foreach (Node node in Rulers.Distinct().Where(node => node.Identity != null).ToList())
        {
            PersonalClanIdentity spouse = node.Identity.lover.identity > 0 ? SpecificClanManager.getPerson(node.Identity.lover.identity) : null;
            if (spouse != null && !known.Contains(spouse.id)) consorts[node] = spouse;
            foreach (PersonalClanIdentity child in SpecificClanManager.getChildren(node.Identity).Select(pair => pair.Item2)
                         .Where(child => child != null && child.sex == ActorSex.Male && !known.Contains(child.id)).OrderBy(Birth).Take(sons))
            {
                known.Add(child.id);
                node.Children.Add(new Node { Identity = child, Parent = node });
            }
        }
        return consorts;
    }

    // ───────── 排位置 ─────────
    // 各格先由 measure 定宽，叶子挨着排，父亲居子女正中，一代一行；gap 为同行两格的空，treeGap 为两棵树之间的空。
    // 排完 X 是中心、Width 是总宽、Rows 是几代
    public void Arrange(Action<Node> measure, float gap, float treeGap)
    {
        Rows = 0;
        float at = 0f;
        foreach (Node root in Roots) at = Place(root, 0, at, measure, gap) + treeGap;
        Width = Math.Max(0f, at - treeGap);
    }

    // 从 left 起排这一支，返回它的右边
    private float Place(Node node, int depth, float left, Action<Node> measure, float gap)
    {
        node.Depth = depth;
        Rows = Math.Max(Rows, depth + 1);
        measure(node);
        if (node.Children.Count == 0)
        {
            node.X = left + node.Left;
            return node.X + node.Right;
        }
        // 子女按在位先后排，没在位的支脉排后
        List<Node> ordered = node.Children.OrderBy(FirstOrder).ToList();
        node.Children.Clear();
        node.Children.AddRange(ordered);
        float at = left, right = left;
        foreach (Node child in node.Children)
        {
            right = Place(child, depth + 1, at, measure, gap);
            at = right + gap;
        }
        node.X = (node.Children[0].X + node.Children[node.Children.Count - 1].X) / 2f;
        // 自己比子女们宽：整支往右让
        float lack = left - (node.X - node.Left);
        if (lack > 0f)
        {
            foreach (Node below in Walk(node)) below.X += lack;
            right += lack;
        }
        return Math.Max(right, node.X + node.Right);
    }

    // ───────── 称谓 ─────────
    // 对上一位的亲属称谓(父母两边都算，见 LineageKinship)；子女写第几子
    public static string KinTerm(PersonalClanIdentity previous, PersonalClanIdentity current) =>
        previous == null || current == null ? ""
        : current.father == previous.id || current.mother == previous.id ? ChildOrder(previous, current)
        : LineageKinship.Term(previous, current);

    // 第几子(按出生先后，同性别排)
    private static string ChildOrder(PersonalClanIdentity parent, PersonalClanIdentity child)
    {
        int order = SpecificClanManager.getChildren(parent).Select(pair => pair.Item2)
            .Where(person => person != null && person.sex == child.sex)
            .OrderBy(Birth).ThenBy(person => person.id).ToList().FindIndex(person => person.id == child.id) + 1;
        bool daughter = child.sex == ActorSex.Female;
        if (order == 1) return LM.Get(daughter ? "lineage_rel_daughter_first" : "lineage_rel_son_first");
        if (order <= 0) return LM.Get(daughter ? "lineage_rel_daughter" : "lineage_rel_son");
        return string.Format(LM.Get(daughter ? "lineage_rel_daughter_n" : "lineage_rel_son_n"), Numeral(order));
    }

    private static readonly string[] Digits = { "", "一", "二", "三", "四", "五", "六", "七", "八", "九" };

    public static string Numeral(int n)
    {
        string language = LocalizedTextManager.instance?.language;
        if (language != "cz" && language != "ch" && language != "ko" || n >= 100) return n.ToString();
        if (n < 10) return Digits[n];
        return (n / 10 == 1 ? "" : Digits[n / 10]) + "十" + Digits[n % 10];
    }

    public static long Birth(PersonalClanIdentity person)
    {
        var match = global::System.Text.RegularExpressions.Regex.Match(person?.birthday ?? "", @"([\d,]+)年(\d+)月(\d+)日");
        if (!match.Success || !long.TryParse(match.Groups[1].Value.Replace(",", ""), out long year))
            return long.MaxValue / 2 + (person?.id ?? 0) % 1000000;
        return year * 10000 + int.Parse(match.Groups[2].Value) * 100 + int.Parse(match.Groups[3].Value);
    }

    // 只为连线画出来的祖先写什么：谥号、王号、封号、官职
    public static string AncestorTitle(PersonalClanIdentity identity)
    {
        if (!string.IsNullOrWhiteSpace(identity?.posthumous_name)) return identity.posthumous_name;
        if (!string.IsNullOrWhiteSpace(identity?.prince_title)) return identity.prince_title;
        return identity?.ownedTitleNames?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ??
               (!string.IsNullOrWhiteSpace(identity?.officeName) ? identity.officeName : "");
    }
}
