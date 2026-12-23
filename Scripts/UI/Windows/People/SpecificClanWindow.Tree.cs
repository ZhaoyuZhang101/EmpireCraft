using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Windows;

// 家族树(参考稿 c05)：一代一行，拖动平移、滚轮或右下角的钮缩放，点人右边出他的卡，已故的头像偏暗。三种看法：
//   · 主干：宗子一线，每位带上几个子女与配偶；· 全族：谱上的人都接起来(人多时先摆在世的与他们的先人)；
//   · 本人：祖父、父母、兄弟姐妹、配偶、子女、孙辈。
// 接线与排位置用 LineageTree(国史世系、世家世系表同一套)，这里只管取哪些人、怎么画。
public partial class SpecificClanWindow
{
    private enum TreeScope { Main, Clan, Self }

    private const float NodeW = 150f, NodeH = 66f, SpouseW = 60f, RowH = 108f, ElbowDown = 90f, TreeHead = 22f, TreePad = 70f;
    private const int MaxTreePeople = 180, MaxLine = 60, MainChildren = 4, MaxSpouses = 3;
    private static readonly Color32 Blood = ShellColors.Hex(0x8D8468), Wedlock = ShellColors.Hex(0x7B5F7F);

    private TreeScope _treeScope = TreeScope.Main;
    private string _treeSearch = "", _treeKey;
    // 右边卡上的人；空 = 当前人物
    private PersonalClanIdentity _picked;
    private (float scale, Vector2 at)? _treeView;

    private GraphView _graph;
    private Dictionary<long, Vector2> _spots = new();
    private Pane _ring, _aside;

    private PersonalClanIdentity Picked => _picked ?? _identity;

    // 整页重画前把眼下的缩放与位置记下来
    private void KeepTreeView()
    {
        if (_graph?.ContentTransform != null) _treeView = _graph.View;
        _graph = null;
        _ring = _aside = null;
    }

    private void SetScope(TreeScope scope)
    {
        _treeScope = scope;
        Refresh();
    }

    private void DrawTree(Pane page)
    {
        if (_sc == null) _treeScope = TreeScope.Self;
        LineageTree tree = BuildTree(out int hidden);
        List<LineageTree.Node> nodes = tree.All.Where(node => node.Identity != null).ToList();
        int living = nodes.Count(node => node.Identity.is_alive);
        var chips = new List<(string, bool, UnityEngine.Events.UnityAction)>();
        if (_sc != null)
        {
            chips.Add((LM.Get("clanw_tree_main"), _treeScope == TreeScope.Main, () => SetScope(TreeScope.Main)));
            chips.Add((LM.Get("clanw_tree_clan"), _treeScope == TreeScope.Clan, () => SetScope(TreeScope.Clan)));
        }
        chips.Add((LM.Get("clanw_tree_self"), _treeScope == TreeScope.Self, () => SetScope(TreeScope.Self)));
        RealmShell.Head(page, chips.ToArray(),
            ("people", living.ToString(), ShellColors.Green, LM.Get("clan_members_living")),
            ("tablet", (nodes.Count - living).ToString(), ShellColors.Muted, LM.Get("clan_members_dead")));
        float chipsWidth = chips.Sum(chip => Pane.TextWidth(chip.Item1, 15f) + 31f);
        page.Search(chipsWidth + 10f, 0f, 190f, _treeSearch, LM.Get("input_name_for_unit"), FindInTree);

        Pane card = page.Card(0f, Top, 758f, BodyH);
        if (nodes.Count == 0)
        {
            card.Empty("phoenix", LM.Get("clan_members_none"));
            return;
        }
        if (nodes.All(node => node.Identity.id != Picked?.id)) _picked = DefaultPick(nodes);
        DrawCanvas(card, tree, nodes, hidden);
        _aside = page.Sub(758f + Gap, Top, page.W - 758f - Gap, BodyH, "Picked");
        DrawPicked();
    }

    // 选中的人不在这张树上：当前人物在就他，再不然宗子、头一位在世的
    private PersonalClanIdentity DefaultPick(List<LineageTree.Node> nodes)
    {
        if (_identity != null && nodes.Any(node => node.Identity.id == _identity.id)) return _identity;
        return (nodes.LastOrDefault(node => node.Ruler) ?? nodes.FirstOrDefault(node => node.Identity.is_alive) ?? nodes[0]).Identity;
    }

    private void FindInTree(string text)
    {
        _treeSearch = text;
        if (text.Length > 0)
        {
            bool Hit(PersonalClanIdentity person) => person?.name != null && person.name.NameHas(text);
            PersonalClanIdentity found = _people.Where(person => _spots.ContainsKey(person.id) && Hit(person)).OrderByDescending(person => person.is_alive).FirstOrDefault();
            if (found == null && _people.Where(Hit).OrderByDescending(person => person.is_alive).FirstOrDefault() is { } elsewhere)
            {
                // 树上没摆出来的人：以他为中心看
                _identity = elsewhere;
                _treeScope = TreeScope.Self;
                found = elsewhere;
            }
            if (found != null) _picked = found;
            else WorldTip.showNow(LM.Get("clan_members_none"), false, "top", 2f);
            _treeKey = null;
        }
        this.Later(Refresh);
    }

    // ───────── 取哪些人 ─────────
    private LineageTree BuildTree(out int hidden)
    {
        hidden = 0;
        switch (_treeScope)
        {
            case TreeScope.Main: return MainTree();
            case TreeScope.Clan: return ClanTree(out hidden);
            default: return SelfTree();
        }
    }

    // 宗子一线(太长的留开族始祖与近几十代)，每位补几个没在线上的子女
    private LineageTree MainTree()
    {
        List<PersonalClanIdentity> line = MainLine(_sc, out _);
        if (line.Count > MaxLine) line = line.Take(1).Concat(line.Skip(line.Count - MaxLine + 1)).ToList();
        var tree = new LineageTree(line);
        var known = new HashSet<long>(tree.All.Where(node => node.Identity != null).Select(node => node.Identity.id));
        foreach (LineageTree.Node node in tree.Rulers.Distinct().ToList())
            foreach (PersonalClanIdentity child in ChildrenOf(node.Identity).Where(child => !known.Contains(child.id))
                         .OrderByDescending(child => child.is_alive).ThenBy(LineageTree.Birth).Take(MainChildren).OrderBy(LineageTree.Birth).ToList())
            {
                known.Add(child.id);
                node.Children.Add(new LineageTree.Node { Identity = child, Parent = node });
            }
        return tree;
    }

    private static IEnumerable<PersonalClanIdentity> ChildrenOf(PersonalClanIdentity person) => person == null
        ? Enumerable.Empty<PersonalClanIdentity>() : SpecificClanManager.getChildren(person).Select(pair => pair.Item2).Where(child => child != null);

    // 全族：在世的与他们的先人先上，有空再摆其余的；嫁进来的画在配偶旁边，不单独成枝
    private LineageTree ClanTree(out int hidden)
    {
        Dictionary<long, PersonalClanIdentity> all = _people.Where(person => !person.is_concubine).GroupBy(person => person.id)
            .ToDictionary(group => group.Key, group => group.First());
        PersonalClanIdentity Up(PersonalClanIdentity person) =>
            all.TryGetValue(person.father, out PersonalClanIdentity father) ? father : all.TryGetValue(person.mother, out PersonalClanIdentity mother) ? mother : null;
        var chosen = new HashSet<long>();
        void Take(PersonalClanIdentity person)
        {
            var path = new List<long>();
            for (PersonalClanIdentity at = person; at != null && !chosen.Contains(at.id) && !path.Contains(at.id); at = Up(at)) path.Add(at.id);
            if (chosen.Count + path.Count <= MaxTreePeople) chosen.UnionWith(path);
        }
        foreach (PersonalClanIdentity person in all.Values.OrderByDescending(person => person == _identity || person == _picked)
                     .ThenByDescending(person => person.is_alive).ThenBy(person => person.generation).ThenBy(LineageTree.Birth))
        {
            if (chosen.Count >= MaxTreePeople) break;
            Take(person);
        }
        hidden = all.Count - chosen.Count;

        var tree = new LineageTree(new List<PersonalClanIdentity>());
        Dictionary<long, LineageTree.Node> nodes = chosen.ToDictionary(id => id, id => new LineageTree.Node { Identity = all[id] });
        foreach (LineageTree.Node node in nodes.Values.OrderBy(node => node.Identity.generation).ThenBy(node => LineageTree.Birth(node.Identity)))
        {
            PersonalClanIdentity up = Up(node.Identity);
            if (up == null || !nodes.TryGetValue(up.id, out LineageTree.Node parent) || LineageTree.RootOf(parent) == node)
            {
                tree.Roots.Add(node);
                continue;
            }
            node.Parent = parent;
            parent.Children.Add(node);
        }
        return tree;
    }

    // 本人：祖父 → 父(母) → 兄弟姐妹与本人 → 子女 → 孙辈
    private LineageTree SelfTree()
    {
        var tree = new LineageTree(new List<PersonalClanIdentity>());
        var seen = new HashSet<long> { _identity.id };
        LineageTree.Node Make(PersonalClanIdentity person, LineageTree.Node parent)
        {
            var node = new LineageTree.Node { Identity = person, Parent = parent };
            parent?.Children.Add(node);
            return node;
        }
        PersonalClanIdentity Get(long id) => id > 0 ? SpecificClanManager.getPerson(id) : null;
        PersonalClanIdentity father = Get(_identity.father), mother = Get(_identity.mother), top = father ?? mother;
        PersonalClanIdentity elder = top == null ? null : Get(top.father) ?? Get(top.mother);
        LineageTree.Node root = null;
        if (elder != null && seen.Add(elder.id)) root = Make(elder, null);
        LineageTree.Node above = null;
        if (top != null && seen.Add(top.id))
        {
            above = Make(top, root);
            root ??= above;
        }
        var row = new List<PersonalClanIdentity> { _identity };
        if (above != null)
            row.AddRange(SpecificClanManager.GetSiblingsWithRelation(_identity).Select(item => item.Item2).Where(person => person != null && seen.Add(person.id)));
        foreach (PersonalClanIdentity person in row.OrderBy(Born).ToList())
        {
            LineageTree.Node node = Make(person, above);
            if (person != _identity) continue;
            root ??= node;
            foreach (PersonalClanIdentity child in ChildrenOf(person).Where(child => seen.Add(child.id)).OrderBy(Born).ToList())
            {
                LineageTree.Node below = Make(child, node);
                foreach (PersonalClanIdentity grandchild in ChildrenOf(child).Where(other => seen.Add(other.id)).OrderBy(Born).Take(6).ToList())
                    Make(grandchild, below);
            }
        }
        tree.Roots.Add(root);
        return tree;
    }

    // 画在旁边的配偶：主干看宗子的，本人看本人与父亲的；树上已有的不重复画
    private List<PersonalClanIdentity> SpousesOf(LineageTree.Node node, HashSet<long> known)
    {
        var spouses = new List<PersonalClanIdentity>();
        PersonalClanIdentity person = node.Identity;
        bool wanted = person != null && (_treeScope == TreeScope.Main ? node.Ruler
            : _treeScope == TreeScope.Self && (person == _identity || person.id == _identity.father || person.id == _identity.mother));
        if (!wanted) return spouses;
        void Add(long id)
        {
            PersonalClanIdentity spouse = id > 0 ? SpecificClanManager.getPerson(id) : null;
            if (spouse != null && spouses.Count < MaxSpouses && known.Add(spouse.id)) spouses.Add(spouse);
        }
        Add(person.lover.identity);
        if (person == _identity) foreach ((long _, long id) in person.concubines ?? new List<(long, long)>()) Add(id);
        // 生母不是正妻的也画上
        if (_treeScope == TreeScope.Self && person.id == _identity.father) Add(_identity.mother);
        return spouses;
    }

    // ───────── 画 ─────────
    private void DrawCanvas(Pane card, LineageTree tree, List<LineageTree.Node> nodes, int hidden)
    {
        var known = new HashSet<long>(nodes.Select(node => node.Identity.id));
        Dictionary<LineageTree.Node, List<PersonalClanIdentity>> spouses = nodes.ToDictionary(node => node, node => SpousesOf(node, known));
        tree.Arrange(node =>
        {
            node.Left = NodeW / 2f;
            node.Right = NodeW / 2f + (node.Identity != null && spouses.TryGetValue(node, out List<PersonalClanIdentity> list) ? list.Count * SpouseW : 0f);
        }, 12f, 24f);

        // 几棵不相连的树按各自的世次错开，同一世摆在同一行
        int first = _sc == null || tree.Roots.Count < 2 ? 0 : tree.Roots.Where(root => root.Identity != null).Select(root => GenerationOf(root.Identity)).DefaultIfEmpty(0).Min();
        int rows = 1;
        foreach (LineageTree.Node root in tree.Roots)
        {
            int down = first > 0 && root.Identity != null ? Mathf.Max(0, GenerationOf(root.Identity) - first) : 0;
            foreach (LineageTree.Node node in Under(root))
            {
                node.Depth += down;
                rows = Mathf.Max(rows, node.Depth + 1);
            }
        }

        float width = Mathf.Max(card.W, tree.Width + 2f * TreePad), height = Mathf.Max(card.H, TreeHead + rows * RowH);
        float shift = (width - tree.Width) / 2f;
        float X(LineageTree.Node node) => shift + node.X;
        float Y(LineageTree.Node node) => TreeHead + node.Depth * RowH;
        _graph = GraphView.Create(card.Rect, new Vector2(card.W, card.H) * Pane.K, GraphOrientation.Vertical, Color.clear, "ClanTree");
        Pane canvas = Pane.Create(_graph.ContentTransform, 0f, 0f, width, height, "Tree");

        // 隔行浅带，行首写几世
        for (int row = 0; row < rows; row++)
        {
            if (row % 2 == 0) canvas.Fill(0f, TreeHead + row * RowH - 12f, width, RowH, ShellColors.Alpha(ShellColors.Cell, 0.55f));
            LineageTree.Node sample = _sc == null ? null : nodes.FirstOrDefault(node => node.Depth == row && node.Identity._specificClan == _sc);
            if (sample != null)
                canvas.Text(string.Format(LM.Get("clan_generation"), GenerationOf(sample.Identity)), 6f, TreeHead + row * RowH + 20f, 62f, 24f, ShellColors.Muted, 14f);
        }

        foreach (LineageTree.Node node in tree.All.Where(node => node.Children.Count > 0))
        {
            float x = X(node), y = Y(node), middle = y + ElbowDown;
            float left = Mathf.Min(x, node.Children.Min(X)), right = Mathf.Max(x, node.Children.Max(X));
            canvas.Fill(x - 1f, y + NodeH, 3f, middle - y - NodeH, Blood);
            canvas.Fill(left - 1f, middle, right - left + 3f, 3f, Blood);
            foreach (LineageTree.Node child in node.Children) canvas.Fill(X(child) - 1f, middle, 3f, Y(child) - middle, Blood);
        }
        // 谱上断了的前后两位宗子：一条相承的金线
        foreach ((LineageTree.Node from, LineageTree.Node to) in tree.Succession)
        {
            Color32 color = ShellColors.Alpha(ShellColors.Gold, 0.7f);
            float start = X(from) + NodeW / 2f, y1 = Y(from) + NodeH / 2f, end = X(to) - NodeW / 2f, y2 = Y(to) + NodeH / 2f, turn = end - 10f;
            canvas.Fill(Mathf.Min(start, turn), y1, Mathf.Abs(turn - start) + 2f, 2f, color);
            canvas.Fill(turn, Mathf.Min(y1, y2), 2f, Mathf.Abs(y2 - y1) + 2f, color);
            canvas.Fill(turn, y2, end - turn, 2f, color);
        }

        _spots = new Dictionary<long, Vector2>();
        foreach (LineageTree.Node node in nodes)
        {
            DrawNode(canvas, node, X(node) - NodeW / 2f, Y(node));
            float at = X(node) + NodeW / 2f;
            foreach (PersonalClanIdentity spouse in spouses[node])
            {
                canvas.Fill(at, Y(node) + 24f, 12f, 3f, Wedlock);
                DrawSpouse(canvas, spouse, at + 6f, Y(node) + 4f);
                at += SpouseW;
            }
        }
        _ring = canvas.Sub(0f, 0f, NodeW + 8f, NodeH + 8f, "Ring");
        _ring.Outline(0f, 0f, NodeW + 8f, NodeH + 8f, ShellColors.Gold, 3f);
        PlaceRing();

        Vector2 aim = _spots.TryGetValue(Picked?.id ?? -1L, out Vector2 spot) ? spot : new Vector2(width / 2f, 0f);
        PlaceView(card, width, height, aim);
        TreeKit.Tools(card, _graph, width, height, nodes.Select(node => (X(node) - NodeW / 2f, Y(node), NodeW, NodeH,
            node.Ruler ? ShellColors.Gold : node.Identity.is_alive ? ShellColors.Green : ShellColors.Locked)));
        if (hidden > 0) card.Text(string.Format(LM.Get("clanw_tree_hidden"), hidden), 110f, card.H - 28f, 240f, 26f, ShellColors.Muted, 13f);
    }

    private static IEnumerable<LineageTree.Node> Under(LineageTree.Node node) => new[] { node }.Concat(node.Children.SelectMany(Under));

    private void DrawNode(Pane canvas, LineageTree.Node node, float x, float y)
    {
        PersonalClanIdentity person = node.Identity;
        Pane cell = canvas.Sub(x, y, NodeW, NodeH, "Kin").Style(person == _identity ? ShellStyle.CellOn : ShellStyle.Cell);
        cell.Fill(2f, 2f, 4f, NodeH - 4f, node.Ruler ? ShellColors.Gold : person.sex == ActorSex.Male ? ShellColors.Hex(0x4E7A8C) : ShellColors.Hex(0x8C5A78));
        bool alive = person.is_alive;
        const float left = 64f, wide = NodeW - left - 4f;
        string post = Post(person);
        cell.Text(person.name, left, 4f, wide, 20f, alive ? ShellColors.Text : ShellColors.Muted, 15f);
        cell.Text(post, left, 24f, wide, 18f, OnOffice(person) || !alive && HasPost(person) || GentrySystem.RecordedPeerage(person).Length > 0 ? ShellColors.Gold : ShellColors.Muted, 13f);
        cell.Text(Span(person), left, 43f, wide, 18f, ShellColors.Muted, 13f);
        // 先铺点击区再摆头像：头像框自己也接点击
        cell.Hit(0f, 0f, NodeW, NodeH, () => PickKin(person), person.name, post + "\n" + Life(person));
        cell.Avatar(PersonView.Of(person), 10f, 9f, 48f, action: () => PickKin(person));
        _spots[person.id] = new Vector2(x + NodeW / 2f, y + NodeH / 2f);
    }

    private static bool HasPost(PersonalClanIdentity person) =>
        !string.IsNullOrWhiteSpace(person.posthumous_name) || !string.IsNullOrWhiteSpace(person.prince_title) ||
        !string.IsNullOrWhiteSpace(person.princess_place) || !string.IsNullOrWhiteSpace(person.officeName);

    // 树上的生卒：在世写岁数，故人写起止年
    private static string Span(PersonalClanIdentity person) => person.is_alive
        ? string.Format(LM.Get("realm_age"), person.age) : $"{YearOf(person.birthday)}–{YearOf(person.deathday)}";

    private void DrawSpouse(Pane canvas, PersonalClanIdentity person, float x, float y)
    {
        Pane mini = canvas.Sub(x, y, SpouseW - 4f, 60f, "Spouse");
        mini.Hit(0f, 40f, mini.W, 20f, () => PickKin(person), person.name, Life(person));
        mini.Avatar(PersonView.Of(person), (mini.W - 40f) / 2f, 0f, 40f, action: () => PickKin(person));
        mini.Text(person.name, 0f, 41f, mini.W, 17f, person.is_alive ? ShellColors.Text : ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        _spots[person.id] = new Vector2(x + mini.W / 2f, y + 29f);
    }

    // 点人只换右边的卡与金框，树不重画
    private void PickKin(PersonalClanIdentity person)
    {
        _picked = person;
        PlaceRing();
        DrawPicked();
    }

    private void PlaceRing()
    {
        if (_ring == null) return;
        bool shown = _spots.TryGetValue(Picked?.id ?? -1L, out Vector2 spot);
        _ring.Object.SetActive(shown);
        if (shown) _ring.Rect.anchoredPosition = new Vector2(spot.x - NodeW / 2f - 4f, -(spot.y - NodeH / 2f - 4f)) * Pane.K;
    }

    // 同一张树重画时停在原处，换了树对准选中的人
    private void PlaceView(Pane card, float width, float height, Vector2 aim)
    {
        TreeKit.Place(_graph, card, width, height, aim, new Vector2(NodeW, NodeH));
        string key = $"{_treeScope}_{(_treeScope == TreeScope.Self ? _identity.id : _sc.id)}";
        if (_treeKey == key && _treeView.HasValue) _graph.RestoreView(_treeView.Value.scale, _treeView.Value.at);
        _treeKey = key;
    }

    // ───────── 右边的人物卡 ─────────
    private void DrawPicked()
    {
        if (_aside == null) return;
        foreach (Transform old in _aside.Rect) Object.Destroy(old.gameObject);
        PersonalClanIdentity person = Picked;
        if (person == null) return;
        PersonView view = PersonView.Of(person);
        Pane card = _aside.Card(0f, 0f, _aside.W, _aside.H, null, (Sprite)null, null, on: true);
        card.Avatar(view, (card.W - 92f) / 2f, 2f, 92f, ShellPeople.Faction(view, Realm));
        float at = 98f;
        void Line(string text, float size, Color32 color)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            card.Text(text, 0f, at, card.W, size + 8f, color, size, TextAnchor.MiddleCenter);
            at += size + 8f;
        }
        Line(person.name, 19f, person.is_alive ? ShellColors.Text : ShellColors.Muted);
        Line(Post(person), 15f, ShellColors.Gold);
        Line(ShellPeople.PeerageBeside(Post(person), view), 14f, ShellColors.Purple);
        Line(view.Alive ? ShellPeople.Rank(view) : null, 14f, ShellColors.Muted);
        ClanRelation relation = person == _identity ? ClanRelation.SELF : SpecificClanManager.CalcRelation(_identity, person);
        Line(relation == ClanRelation.NONE || relation == ClanRelation.SELF ? null : string.Format(LM.Get("clanw_kin_of"), _identity.name, RelationTag(relation, person)),
            14f, PeopleKit.Tone(RelationHex(relation)));
        at += 4f;
        card.Fill(0f, at, card.W, 2f, ShellColors.Rule);
        at += 6f;

        float foot = card.H - 3f * 36f;
        var rows = new List<(string icon, string label, string value, Color32 color, UnityEngine.Events.UnityAction action)>
        {
            ("calendar", person._specificClan == null ? LM.Get("clanw_born") : string.Format(LM.Get("clan_generation"),
                person._specificClan == _sc ? GenerationOf(person) : Mathf.Max(1, person.generation)), Span(person), ShellColors.Text, null)
        };
        void Row(string icon, string label, string value, Color32 color, UnityEngine.Events.UnityAction action = null)
        {
            if (!string.IsNullOrWhiteSpace(value)) rows.Add((icon, label, value, color, action));
        }
        Row("temple", LM.Get("clan_profile_kpi_renown"), view.Alive ? view.Renown.ToString() : null, ShellColors.Gold);
        Row("city", LM.Get("clan_profile_kpi_city"), ProfilePlace(view, false), ShellColors.Cyan);
        void Kin(string key, PersonalClanIdentity other)
        {
            if (other != null) Row(other.sex == ActorSex.Male ? "minister" : "phoenix", LM.Get(key), other.name, ShellColors.Text, () => PickKin(other));
        }
        Kin("clanw_father", person.father > 0 ? SpecificClanManager.getPerson(person.father) : null);
        Kin("clanw_mother", person.mother > 0 ? SpecificClanManager.getPerson(person.mother) : null);
        Kin(person.sex == ActorSex.Male ? "clan_rel_wife" : "clan_rel_husband", person.hasLover() ? SpecificClanManager.getPerson(person.lover.identity) : null);
        List<PersonalClanIdentity> children = ChildrenOf(person).OrderBy(Born).ToList();
        Row("people", LM.Get("clanw_children"), children.Count > 0 ? children.Count.ToString() : null, ShellColors.Text);

        Pane list = card.Scroll(0f, at, card.W + 6f, foot - at - 6f, rows.Count * 30f + children.Count * 28f, "clan_pick");
        float y = 0f;
        foreach ((string icon, string label, string value, Color32 color, UnityEngine.Events.UnityAction action) in rows)
        {
            list.Line(0f, y, list.W, icon, label, value, color, action == null ? null : "", action);
            y += 30f;
        }
        foreach (PersonalClanIdentity child in children)
        {
            PersonalClanIdentity target = child;
            list.Text(child.name, 33f, y, list.W - 90f, 26f, child.is_alive ? ShellColors.Text : ShellColors.Muted, 14f);
            list.Text(Span(child), list.W - 90f, y, 90f, 26f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            list.Hit(0f, y, list.W, 26f, () => PickKin(target), child.name, Post(child) + "\n" + Life(child));
            y += 28f;
        }

        card.Button(LM.Get("court_page_view"), 0f, foot, card.W, 32f, () => Focus(person, Page.Profile));
        card.Button(LM.Get("clanw_tree_center"), 0f, foot + 36f, card.W, 32f, () =>
        {
            _treeScope = TreeScope.Self;
            _treeKey = null;
            Focus(person);
        }, quiet: true, enabled: !(person == _identity && _treeScope == TreeScope.Self));
        card.Button(LM.Get("scheme_page"), 0f, foot + 72f, card.W, 32f, () => PeopleKit.Scheme(view), quiet: true, enabled: PeopleKit.CanScheme(view));
    }
}
