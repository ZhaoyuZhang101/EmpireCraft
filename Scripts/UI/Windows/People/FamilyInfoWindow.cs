using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Windows;

// 家族窗口(参考稿 Tasks/ui-mockups/family-window.png；原版家族窗口改道到这里，见 FamilyWindowRedirectPatch)。
//   世系 → 这一家的世系树：立家之人在上，一代一行，灰线所生、紫线婚配，家长金边；点人右边出他的卡。
//          左上是这一家所出的两家，右下是所属的宗族；底下一排家计。
//   家人 → 在世家人的名单(没进族谱的也在)
// 父母子女从模组族谱取：没进族谱的人上不了树；谱上接不到立家之人的平摆在最后一行。
// 接线排位置用 LineageTree、取景用 TreeKit，与宗族窗口的家族树同一套。
public class FamilyInfoWindow : ShellWindow<FamilyInfoWindow>
{
    private const string Tree = "family_nav_tree", Members = "family_nav_members";
    private const float NodeW = 150f, NodeH = 66f, SpouseW = 60f, RowH = 108f, ElbowDown = 90f, TreeHead = 46f, TreePad = 40f, Side = 232f, Gap = 8f;
    private static readonly Color32 Blood = ShellColors.Hex(0x8D8468), Wedlock = ShellColors.Hex(0x7B5F7F);

    private static Family _pendingFamily;

    private Family _family;
    private string _page = Tree;
    private PersonalClanIdentity _picked;

    private Dictionary<long, Vector2> _spots = new();
    private Pane _ring, _aside;

    public static bool Open(Family family)
    {
        if (!Alive(family) || !family.isSapient()) return false;
        _pendingFamily = family;
        ScrollWindow.showWindow(nameof(FamilyInfoWindow));
        return true;
    }

    private static bool Alive(Family family) => family?.data != null && !family.isRekt();

    protected override void OnOpen()
    {
        if (_family != _pendingFamily)
        {
            _picked = null;
            _page = Tree;
        }
        _family = _pendingFamily;
    }

    private List<Actor> Living() => !Alive(_family) ? new List<Actor>()
        : _family.units.Where(actor => actor?.data != null && actor.isAlive()).OrderByDescending(actor => actor.getAge()).ToList();

    private PersonalClanIdentity Head()
    {
        Actor alpha = Alive(_family) ? _family.getAlpha() : null;
        return alpha?.data == null ? null : SpecificClanManager.PersonByActorId(alpha.data.id);
    }

    protected override void DrawRail()
    {
        bool known = Alive(_family);
        Family family = _family;
        List<Actor> living = Living();
        var head = new RealmShell.RailHead
        {
            Rename = known ? text =>
            {
                if (MetaRename.Apply(family, text)) Refresh();
            } : null,
            Centered = true, Icon = ShellArt.Icon("phoenix"), Nation = known ? (Color32)_family.getColor().getColorMain() : ShellArt.DefaultNation,
            Name = known ? _family.data.name : LM.Get("label_none"), Line = known ? string.Format(LM.Get("family_rail_line"), living.Count, _family.getFoundedYear()) : null,
            Foot = new List<(Sprite, string, UnityAction, string)>()
        };
        if (known) head.Foot.Add((ShellArt.Icon("seal"), LM.Get("EmblemWindow Title"), () => EmblemWindow.Open(_family), LM.Get("emblem_open_tip")));
        if (known) head.Foot.Add((ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => FamilyWindowRedirectPatch.OpenVanilla(_family), null));
        RailNavItem Item(string id, string icon, int count = 0) => new()
        {
            Id = id, Label = LM.Get(id), Icon = ShellArt.Icon(icon), Open = () => Go(id), Count = count > 0 ? count.ToString() : null, Visible = known
        };
        Shell.DrawRail(head, _page, new[] { Item(Tree, "tablet"), Item(Members, "people", living.Count) });
    }

    private void Go(string page)
    {
        _page = page;
        Refresh();
    }

    protected override void DrawPage(Pane page)
    {
        _ring = _aside = null;
        if (!Alive(_family))
        {
            page.Empty("phoenix", LM.Get("label_none"));
            return;
        }
        if (_page == Members) DrawMembers(page);
        else DrawTree(page);
    }

    // ───────── 世系 ─────────
    private void DrawTree(Pane page)
    {
        List<Actor> living = Living();
        LineageTree tree = BuildTree(living, out Dictionary<LineageTree.Node, List<PersonalClanIdentity>> spouses, out HashSet<long> founders);
        List<LineageTree.Node> nodes = tree.All.Where(node => node.Identity != null).ToList();
        City home = living.Select(actor => actor.city).FirstOrDefault(city => city?.data != null && !city.isRekt());
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("people", string.Format(LM.Get("family_people_value"), living.Count), ShellColors.Gold, LM.Get("clan_members_living")),
            ("houses", home?.name ?? "—", ShellColors.Text, LM.Get("clan_profile_kpi_city")),
            ("calendar", string.Format(LM.Get("family_generations_value"), Mathf.Max(1, tree.Rows)), ShellColors.Text, null));

        const float ledger = 112f;
        float wide = page.W - Side - Gap, tall = page.H - top - ledger - Gap;
        Pane card = page.Card(0f, top, wide, tall, LM.Get(Tree), "tablet", LM.Get("family_tree_hint"));
        if (nodes.Count == 0) card.Empty("phoenix", LM.Get("family_tree_empty"));
        else
        {
            PersonalClanIdentity head = Head();
            if (_picked == null || !Known(nodes, spouses, _picked)) _picked = head != null && Known(nodes, spouses, head) ? head : nodes[0].Identity;
            DrawCanvas(card, tree, nodes, spouses, founders, head);
        }
        DrawOrigins(card);
        DrawLedger(page.Card(0f, top + tall + Gap, wide, ledger, LM.Get("family_ledger"), "houses"), living);

        const float clan = 112f;
        _aside = page.Sub(wide + Gap, top, Side, page.H - top - clan - Gap, "Picked");
        DrawPicked();
        DrawClan(page.Card(wide + Gap, page.H - clan, Side, clan, LM.Get("family_clan"), "gentry"));
    }

    private static bool Known(List<LineageTree.Node> nodes, Dictionary<LineageTree.Node, List<PersonalClanIdentity>> spouses, PersonalClanIdentity person) =>
        nodes.Any(node => node.Identity.id == person.id) || spouses.Values.Any(list => list.Any(spouse => spouse.id == person.id));

    // 取哪些人：在世家人与两位立家之人；父亲在这些人里就接在父亲下，不然接母亲；夫妻只有一方有上辈(或都没有)时另一方画在旁边
    private LineageTree BuildTree(List<Actor> living, out Dictionary<LineageTree.Node, List<PersonalClanIdentity>> spouses, out HashSet<long> founders)
    {
        var people = new Dictionary<long, PersonalClanIdentity>();
        void Take(PersonalClanIdentity person)
        {
            if (person != null) people[person.id] = person;
        }
        founders = new HashSet<long>();
        foreach (long id in new[] { _family.data.main_founder_id_1, _family.data.main_founder_id_2 })
        {
            PersonalClanIdentity founder = id > 0 ? SpecificClanManager.PersonByActorId(id) : null;
            if (founder == null) continue;
            Take(founder);
            founders.Add(founder.id);
        }
        foreach (Actor actor in living) Take(SpecificClanManager.PersonByActorId(actor.data.id));

        PersonalClanIdentity Up(PersonalClanIdentity person) =>
            people.TryGetValue(person.father, out PersonalClanIdentity father) ? father : people.TryGetValue(person.mother, out PersonalClanIdentity mother) ? mother : null;
        PersonalClanIdentity Mate(PersonalClanIdentity person) => person.hasLover() && person.lover.identity > 0 ? SpecificClanManager.getPerson(person.lover.identity) : null;

        // 谁画在配偶旁边：没有上辈在树上、配偶在树上的那一方(两方都没有上辈时女方靠过去)
        var beside = new Dictionary<long, long>();
        foreach (PersonalClanIdentity person in people.Values.OrderBy(LineageTree.Birth))
        {
            PersonalClanIdentity mate = Mate(person);
            if (mate == null || !people.ContainsKey(mate.id) || beside.ContainsKey(person.id) || beside.ContainsKey(mate.id) || Up(person) != null) continue;
            if (Up(mate) != null || person.sex != ActorSex.Male) beside[person.id] = mate.id;
        }

        var tree = new LineageTree(new List<PersonalClanIdentity>());
        Dictionary<long, LineageTree.Node> nodes = people.Values.Where(person => !beside.ContainsKey(person.id)).ToDictionary(person => person.id, person => new LineageTree.Node { Identity = person });
        LineageTree.Node NodeOf(PersonalClanIdentity person) =>
            person == null ? null : nodes.TryGetValue(person.id, out LineageTree.Node own) ? own : beside.TryGetValue(person.id, out long mate) && nodes.TryGetValue(mate, out LineageTree.Node other) ? other : null;
        var loose = new List<LineageTree.Node>();
        foreach (LineageTree.Node node in nodes.Values.OrderBy(node => LineageTree.Birth(node.Identity)).ToList())
        {
            LineageTree.Node parent = NodeOf(Up(node.Identity));
            if (parent == null || parent == node || LineageTree.RootOf(parent) == node)
            {
                loose.Add(node);
                continue;
            }
            node.Parent = parent;
            parent.Children.Add(node);
        }
        // 立家之人的树在前，接不上的在后
        HashSet<long> first = founders;
        tree.Roots.AddRange(loose.OrderByDescending(node => first.Contains(node.Identity.id) || beside.Any(pair => pair.Value == node.Identity.id && first.Contains(pair.Key)))
            .ThenByDescending(node => node.Children.Count));

        spouses = new Dictionary<LineageTree.Node, List<PersonalClanIdentity>>();
        var drawn = new HashSet<long>(nodes.Keys);
        foreach (LineageTree.Node node in nodes.Values)
        {
            var list = new List<PersonalClanIdentity>();
            foreach (KeyValuePair<long, long> pair in beside.Where(pair => pair.Value == node.Identity.id))
                if (drawn.Add(pair.Key)) list.Add(people[pair.Key]);
            PersonalClanIdentity mate = Mate(node.Identity);
            if (mate != null && drawn.Add(mate.id)) list.Add(mate);
            spouses[node] = list;
        }
        return tree;
    }

    private void DrawCanvas(Pane card, LineageTree tree, List<LineageTree.Node> nodes, Dictionary<LineageTree.Node, List<PersonalClanIdentity>> spouses, HashSet<long> founders,
        PersonalClanIdentity head)
    {
        tree.Arrange(node =>
        {
            node.Left = NodeW / 2f;
            node.Right = NodeW / 2f + (spouses.TryGetValue(node, out List<PersonalClanIdentity> list) ? list.Count * SpouseW : 0f);
        }, 12f, 24f);
        int rows = Mathf.Max(1, tree.Rows);
        // 接不上线的单个人：摆到最后一行
        foreach (LineageTree.Node root in tree.Roots.Where(root => root.Children.Count == 0 && root != tree.Roots[0])) root.Depth = rows - 1;

        float width = Mathf.Max(card.W, tree.Width + 2f * TreePad), height = Mathf.Max(card.H, TreeHead + rows * RowH), shift = (width - tree.Width) / 2f;
        float X(LineageTree.Node node) => shift + node.X;
        float Y(LineageTree.Node node) => TreeHead + node.Depth * RowH;
        GraphView graph = GraphView.Create(card.Rect, new Vector2(card.W, card.H) * Pane.K, GraphOrientation.Vertical, Color.clear, "FamilyTree");
        Pane canvas = Pane.Create(graph.ContentTransform, 0f, 0f, width, height, "Tree");

        for (int row = 0; row < rows; row++)
        {
            if (row % 2 == 0) canvas.Fill(0f, TreeHead + row * RowH - 12f, width, RowH, ShellColors.Alpha(ShellColors.Cell, 0.55f));
            canvas.Text(string.Format(LM.Get("clan_generation"), row + 1), width - 70f, TreeHead + row * RowH - 8f, 62f, 22f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        }
        foreach (LineageTree.Node node in tree.All.Where(node => node.Children.Count > 0))
        {
            // 有配偶在旁时从两人之间往下引
            float from = X(node) + (spouses[node].Count > 0 ? NodeW / 2f + 6f : 0f), y = Y(node), middle = y + ElbowDown;
            float left = Mathf.Min(from, node.Children.Min(X)), right = Mathf.Max(from, node.Children.Max(X));
            float start = spouses[node].Count > 0 ? y + 27f : y + NodeH;
            canvas.Fill(from - 1f, start, 3f, middle - start, Blood);
            canvas.Fill(left - 1f, middle, right - left + 3f, 3f, Blood);
            foreach (LineageTree.Node child in node.Children) canvas.Fill(X(child) - 1f, middle, 3f, Y(child) - middle, Blood);
        }

        _spots = new Dictionary<long, Vector2>();
        foreach (LineageTree.Node node in nodes)
        {
            DrawNode(canvas, node.Identity, X(node) - NodeW / 2f, Y(node), founders.Contains(node.Identity.id), head != null && head.id == node.Identity.id);
            float at = X(node) + NodeW / 2f;
            foreach (PersonalClanIdentity spouse in spouses[node])
            {
                canvas.Fill(at, Y(node) + 24f, 12f, 3f, Wedlock);
                DrawSpouse(canvas, spouse, at + 6f, Y(node) + 4f, head != null && head.id == spouse.id);
                at += SpouseW;
            }
        }
        _ring = canvas.Sub(0f, 0f, NodeW + 8f, NodeH + 8f, "Ring");
        _ring.Outline(0f, 0f, NodeW + 8f, NodeH + 8f, ShellColors.Gold, 3f);
        PlaceRing();

        Vector2 aim = _spots.TryGetValue(_picked?.id ?? -1L, out Vector2 spot) ? spot : new Vector2(width / 2f, 0f);
        TreeKit.Place(graph, card, width, height, aim, new Vector2(NodeW, NodeH));
        TreeKit.Tools(card, graph, width, height, nodes.Select(node => (X(node) - NodeW / 2f, Y(node), NodeW, NodeH,
            head != null && head.id == node.Identity.id ? ShellColors.Gold : node.Identity.is_alive ? ShellColors.Green : ShellColors.Locked)));

        // 图例
        float legend = card.W - 4f;
        void Mark(Color32 color, string text)
        {
            float size = Pane.TextWidth(text, 13f);
            legend -= size;
            card.Text(text, legend, 4f, size + 2f, 20f, ShellColors.Muted, 13f);
            legend -= 20f;
            card.Fill(legend, 13f, 14f, 3f, color);
            legend -= 12f;
        }
        Mark(ShellColors.Gold, LM.Get("family_head"));
        Mark(Blood, LM.Get("family_line_born"));
        Mark(Wedlock, LM.Get("family_line_wed"));
    }

    private static string Span(PersonalClanIdentity person) =>
        person.is_alive ? string.Format(LM.Get("realm_age"), person.age) : LM.Get("family_dead");

    private void DrawNode(Pane canvas, PersonalClanIdentity person, float x, float y, bool founder, bool head)
    {
        Pane cell = canvas.Sub(x, y, NodeW, NodeH, "Kin").Style(head ? ShellStyle.CellOn : ShellStyle.Cell);
        cell.Fill(2f, 2f, 4f, NodeH - 4f, head ? ShellColors.Gold : person.sex == ActorSex.Male ? ShellColors.Hex(0x4E7A8C) : ShellColors.Hex(0x8C5A78));
        const float left = 64f, wide = NodeW - left - 4f;
        string post = head ? LM.Get("family_head") : founder ? LM.Get("family_founder") : SpecificClanWindow.Post(person);
        cell.Text(person.name, left, 4f, wide, 20f, person.is_alive ? ShellColors.Text : ShellColors.Muted, 15f);
        cell.Text(post, left, 24f, wide, 18f, head || founder ? ShellColors.Gold : ShellColors.Muted, 13f);
        cell.Text(Span(person), left, 43f, wide, 18f, ShellColors.Muted, 13f);
        cell.Hit(0f, 0f, NodeW, NodeH, () => Pick(person), person.name, SpecificClanWindow.Post(person));
        cell.Avatar(PersonView.Of(person), 10f, 9f, 48f, action: () => Pick(person));
        _spots[person.id] = new Vector2(x + NodeW / 2f, y + NodeH / 2f);
    }

    private void DrawSpouse(Pane canvas, PersonalClanIdentity person, float x, float y, bool head)
    {
        Pane mini = canvas.Sub(x, y, SpouseW - 4f, 60f, "Spouse");
        mini.Hit(0f, 40f, mini.W, 20f, () => Pick(person), person.name, SpecificClanWindow.Post(person));
        mini.Avatar(PersonView.Of(person), (mini.W - 40f) / 2f, 0f, 40f, action: () => Pick(person));
        mini.Text(person.name, 0f, 41f, mini.W, 17f, head ? ShellColors.Gold : person.is_alive ? ShellColors.Text : ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        _spots[person.id] = new Vector2(x + mini.W / 2f, y + 29f);
    }

    // 点人只换右边的卡与金框，树不重画
    private void Pick(PersonalClanIdentity person)
    {
        _picked = person;
        PlaceRing();
        DrawPicked();
    }

    private void PlaceRing()
    {
        if (_ring == null) return;
        bool shown = _spots.TryGetValue(_picked?.id ?? -1L, out Vector2 spot);
        _ring.Object.SetActive(shown);
        if (shown) _ring.Rect.anchoredPosition = new Vector2(spot.x - NodeW / 2f - 4f, -(spot.y - NodeH / 2f - 4f)) * Pane.K;
    }

    // 所出：这一家是从哪两家分出来的，摆在树的左上角
    private void DrawOrigins(Pane card)
    {
        float x = 4f;
        foreach (Family origin in _family.getOriginFamilies())
        {
            if (!Alive(origin)) continue;
            Family target = origin;
            float wide = Mathf.Min(190f, Pane.TextWidth(origin.data.name, 13f) + 52f);
            Pane chip = card.Sub(x, 4f, wide, 30f, "Origin").Style(ShellStyle.Slot);
            chip.Icon("phoenix", 4f, 4f, 22f);
            chip.Text(origin.data.name, 30f, 0f, wide - 44f, 30f, ShellColors.Text, 13f);
            chip.Text("›", wide - 16f, 0f, 12f, 30f, ShellColors.Muted, 15f);
            chip.Hit(0f, 0f, wide, 30f, () =>
            {
                if (!Open(target)) FamilyWindowRedirectPatch.OpenVanilla(target);
            }, origin.data.name, LM.Get("family_origin_tip"));
            x += wide + 6f;
        }
    }

    // 家计：在世、男丁、在仕、未成年、家资
    private void DrawLedger(Pane card, List<Actor> living)
    {
        List<PersonView> views = living.Select(PersonView.Of).ToList();
        (string icon, string label, string value, Color32 color)[] stats =
        {
            ("people", LM.Get("clan_members_living"), views.Count.ToString(), ShellColors.Text),
            ("helmet", LM.Get("family_ledger_men"), views.Count(view => view.Male && view.Adult).ToString(), ShellColors.Text),
            ("hu", LM.Get("family_ledger_office"), views.Count(view => view.OnOffice).ToString(), ShellColors.Gold),
            ("phoenix", LM.Get("family_ledger_young"), views.Count(view => !view.Adult).ToString(), ShellColors.Text),
            ("money_bag", LM.Get("family_ledger_wealth"), UIHelper.ShortCount(views.Sum(view => (double)view.Money)), ShellColors.Text)
        };
        float wide = (card.W - 6f * (stats.Length - 1)) / stats.Length;
        for (int i = 0; i < stats.Length; i++)
            card.Stat(i * (wide + 6f), 0f, wide, card.H, stats[i].icon, stats[i].label, stats[i].value, stats[i].color);
    }

    // ───────── 右边：点中的人、本宗 ─────────
    private void DrawPicked()
    {
        if (_aside == null) return;
        foreach (Transform old in _aside.Rect) Object.Destroy(old.gameObject);
        PersonalClanIdentity person = _picked;
        if (person == null)
        {
            _aside.Card(0f, 0f, _aside.W, _aside.H).Empty("people", LM.Get("family_tree_empty"));
            return;
        }
        PersonView view = PersonView.Of(person);
        bool head = Head()?.id == person.id;
        Pane card = _aside.Card(0f, 0f, _aside.W, _aside.H, person.name, "minister", head ? LM.Get("family_head") : null, true);
        card.Avatar(view, (card.W - 92f) / 2f, 2f, 92f);
        float at = 98f;
        void Line(string text, float size, Color32 color)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            card.Text(text, 0f, at, card.W, size + 8f, color, size, TextAnchor.MiddleCenter);
            at += size + 8f;
        }
        Line(SpecificClanWindow.Post(person), 15f, ShellColors.Gold);
        Line(ShellPeople.PeerageBeside(SpecificClanWindow.Post(person), view), 14f, ShellColors.Purple);
        Line(view.Alive ? ShellPeople.Rank(view) : null, 14f, ShellColors.Muted);
        at += 4f;
        card.Fill(0f, at, card.W, 2f, ShellColors.Rule);
        at += 6f;
        void Row(string icon, string label, string value, Color32 color, UnityAction action = null)
        {
            if (string.IsNullOrWhiteSpace(value) || at + 30f > card.H - 38f) return;
            card.Line(0f, at, card.W, icon, label, value, color, action == null ? null : "", action);
            at += 30f;
        }
        Row("calendar", LM.Get("family_row_age"), Span(person), ShellColors.Text);
        Row("temple", LM.Get("clan_profile_kpi_renown"), view.Alive ? view.Renown.ToString() : null, ShellColors.Gold);
        City city = view.Alive ? view.City : null;
        Row("city", LM.Get("clan_profile_kpi_city"), city?.name, ShellColors.Cyan, city == null ? null : () => CultureNav.OpenCity(city));
        PersonalClanIdentity mate = person.hasLover() && person.lover.identity > 0 ? SpecificClanManager.getPerson(person.lover.identity) : null;
        Row("phoenix", LM.Get(person.sex == ActorSex.Male ? "clan_rel_wife" : "clan_rel_husband"), mate?.name, ShellColors.Text,
            mate != null && _spots.ContainsKey(mate.id) ? () => Pick(mate) : null);
        int children = SpecificClanManager.getChildren(person).Count(pair => pair.Item2 != null);
        Row("people", LM.Get("clanw_children"), children > 0 ? children.ToString() : null, ShellColors.Text);
        card.Button(LM.Get("court_page_view"), 0f, card.H - 32f, card.W, 32f, () => ShellPeople.Open(view));
    }

    // 本宗：点中的人(没有就家长)所属的宗族
    private void DrawClan(Pane card)
    {
        SpecificClan clan = (_picked ?? Head())?._specificClan ?? Head()?._specificClan;
        if (clan == null)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        Pane cell = card.Cell(0f, 0f, card.W, card.H);
        cell.Icon("gentry", 8f, (cell.H - 44f) / 2f, 44f);
        cell.Text(clan.name, 60f, cell.H / 2f - 22f, cell.W - 80f, 22f, ShellColors.Gold, 16f);
        cell.Text(string.Format(LM.Get("family_people_value"), clan.LivingPeople.Count), 60f, cell.H / 2f, cell.W - 80f, 20f, ShellColors.Muted, 13f);
        cell.Text("›", cell.W - 18f, 0f, 14f, cell.H, ShellColors.Muted, 16f);
        cell.Hit(0f, 0f, cell.W, cell.H, () => SpecificClanWindow.ShowClan(clan), clan.name, LM.Get("family_clan_tip"));
    }

    // ───────── 家人 ─────────
    private void DrawMembers(Pane page)
    {
        List<Actor> living = Living();
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("people", string.Format(LM.Get("family_people_value"), living.Count), ShellColors.Gold, LM.Get("clan_members_living")));
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get(Members), "people", living.Count.ToString());
        if (living.Count == 0)
        {
            card.Empty("people", LM.Get("label_none"));
            return;
        }
        const int columns = 3;
        const float tall = 74f;
        float wide = (card.W - 8f * (columns - 1) - 8f) / columns;
        Actor alpha = _family.getAlpha();
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (living.Count + columns - 1) / columns * (tall + 6f), "family:members");
        for (int i = 0; i < living.Count; i++)
        {
            Actor actor = living[i];
            PersonView view = PersonView.Of(actor);
            PersonalClanIdentity identity = SpecificClanManager.PersonByActorId(actor.data.id);
            string post = actor == alpha ? LM.Get("family_head") : identity != null ? SpecificClanWindow.Post(identity) : ShellPeople.Rank(view);
            list.Person(i % columns * (wide + 8f), i / columns * (tall + 6f), wide, tall, view, view.Name, post, string.Format(LM.Get("realm_age"), view.Age), actor == alpha);
        }
    }
}
