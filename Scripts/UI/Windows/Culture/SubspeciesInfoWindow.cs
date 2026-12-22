using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 亚种窗口(参考稿 Tasks/ui-mockups/subspecies-window.png；原版亚种窗口改道到这里，见 SubspeciesWindowRedirectPatch)。
//   概况     → 演化谱系(从左到右一代一列：祖先、同源旁支、本族、后裔；演化成的那一支金线)、天下族群饼图、
//              分布图(各城为主的族群)、体质六条、特质
//   天下族群 → 各族群一格，点了换着看
// 族群怎么繁衍、演化照原版走，这里只是看。有城的族群按各城为主的族群数人头(和文化、语言窗口同一口径)，没有城的按在世个体数。
public class SubspeciesInfoWindow : ShellWindow<SubspeciesInfoWindow>
{
    private const string Overview = "subspecies_nav_overview", All = "subspecies_nav_all";
    private const float NodeW = 150f, NodeH = 60f, ColStep = 184f, RowStep = 68f, TreePad = 14f;
    private const int MaxLeaves = 5;
    private static readonly Color32 Blood = ShellColors.Hex(0x8D8468);
    private static readonly (string stat, string icon, string label, Color32 color)[] Stats =
    {
        ("lifespan", "gourd", "subspecies_stat_lifespan", ShellColors.Gold), ("health", "shield", "subspecies_stat_health", ShellColors.Gold),
        ("damage", "swords", "subspecies_stat_damage", ShellColors.Gold), ("speed", "bridle", "subspecies_stat_speed", ShellColors.Gold),
        ("offspring", "wheat", "subspecies_stat_offspring", ShellColors.Green), ("intelligence", "open_book", "subspecies_stat_intelligence", ShellColors.Cyan)
    };

    private static Subspecies _pendingSubspecies;
    private static string _pendingPage = Overview;

    private Subspecies _subspecies;
    private string _page = Overview;

    private sealed class Tally
    {
        public int Cities;
        public float People;
        public readonly HashSet<Kingdom> Realms = new();
    }

    // 谱系上的一格：Kind 为空是已绝、只剩编号的祖先
    private sealed class Node
    {
        public Subspecies Kind;
        public readonly List<Node> Children = new();
        public int Depth;
        public float Row;
        public bool Evolved;
    }

    public static bool Open(Subspecies subspecies)
    {
        if (!Alive(subspecies)) return false;
        _pendingSubspecies = subspecies;
        _pendingPage = Overview;
        ScrollWindow.showWindow(nameof(SubspeciesInfoWindow));
        return true;
    }

    private static bool Alive(Subspecies subspecies) => subspecies?.data != null && !subspecies.isRekt();

    protected override void OnOpen()
    {
        _subspecies = _pendingSubspecies;
        _page = _pendingPage;
        RealmMiniMap.Invalidate();
    }

    private static IEnumerable<Subspecies> Everyone() => (World.world?.subspecies?.list ?? new List<Subspecies>()).Where(Alive);

    private static Dictionary<Subspecies, Tally> Census(out int cities, out float people)
    {
        var all = new Dictionary<Subspecies, Tally>();
        cities = 0;
        people = 0f;
        foreach (City city in World.world?.cities ?? Enumerable.Empty<City>())
        {
            if (city?.data == null || city.isRekt()) continue;
            int count = city.getPopulationPeople();
            cities++;
            people += count;
            Subspecies main = city.getMainSubspecies();
            if (!Alive(main)) continue;
            if (!all.TryGetValue(main, out Tally tally)) all[main] = tally = new Tally();
            tally.Cities++;
            tally.People += count;
            if (city.kingdom != null && !city.kingdom.isRekt()) tally.Realms.Add(city.kingdom);
        }
        return all;
    }

    private static Color32 Ink(Subspecies subspecies) => (Color32)subspecies.getColor().getColorMain();

    private static Sprite Face(Subspecies subspecies)
    {
        try { return subspecies.getUnitSpriteForBanner(); }
        catch (Exception) { return null; }
    }

    private static string SpeciesName(Subspecies subspecies)
    {
        ActorAsset asset = subspecies.getActorAsset();
        return asset == null ? "" : LM.Get(asset.getLocaleID());
    }

    private static string Count(Subspecies subspecies, Dictionary<Subspecies, Tally> census) =>
        census.TryGetValue(subspecies, out Tally tally) && tally.People > 0f ? UIHelper.ShortCount((int)tally.People) : UIHelper.ShortCount(subspecies.countUnits());

    protected override void DrawRail()
    {
        bool known = Alive(_subspecies);
        Subspecies subspecies = _subspecies;
        var head = new RealmShell.RailHead
        {
            Rename = known ? text =>
            {
                if (MetaRename.Apply(subspecies, text)) Refresh();
            } : null,
            Centered = true, Icon = (known ? Face(_subspecies) : null) ?? ShellArt.Icon("people"), Nation = known ? Ink(_subspecies) : ShellArt.DefaultNation,
            Name = known ? _subspecies.data.name : LM.Get(All),
            Line = known ? string.Format(LM.Get("subspecies_rail_line"), SpeciesName(_subspecies), _subspecies.getGeneration()) : null,
            Foot = new List<(Sprite, string, UnityAction, string)>()
        };
        if (known) head.Foot.Add((ShellArt.Icon("seal"), LM.Get("EmblemWindow Title"), () => EmblemWindow.Open(_subspecies), LM.Get("emblem_open_tip")));
        if (known) head.Foot.Add((ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => SubspeciesWindowRedirectPatch.OpenVanilla(_subspecies), null));
        RailNavItem Item(string id, string icon, int count = 0) => new()
        {
            Id = id, Label = LM.Get(id), Icon = ShellArt.Icon(icon), Open = () => Go(id), Count = count > 0 ? count.ToString() : null, Visible = known || id == All
        };
        Shell.DrawRail(head, _page, new[] { Item(Overview, "people"), Item(All, "compass", Everyone().Count()) });
    }

    protected override void DrawPage(Pane page)
    {
        if (!Alive(_subspecies)) _page = All;
        if (_page == All) DrawAll(page);
        else DrawOverview(page);
    }

    private void Go(string page)
    {
        _pendingPage = _page = page;
        Refresh();
    }

    private void Switch(Subspecies subspecies)
    {
        _pendingSubspecies = _subspecies = subspecies;
        RealmMiniMap.Invalidate();
        Go(Overview);
    }

    // ───────── 概况 ─────────
    private void DrawOverview(Pane page)
    {
        Dictionary<Subspecies, Tally> census = Census(out _, out float people);
        Tally own = census.TryGetValue(_subspecies, out Tally found) ? found : new Tally();
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("people", own.People > 0f ? $"{UIHelper.ShortCount((int)own.People)} · {(people > 0f ? own.People / people * 100f : 0f):0.#}%" : UIHelper.ShortCount(_subspecies.countUnits()),
                ShellColors.Gold, LM.Get("subspecies_people_tip")),
            ("city", own.Cities.ToString(), ShellColors.Text, null), ("banners", own.Realms.Count.ToString(), ShellColors.Text, null),
            ("calendar", _subspecies.getFoundedDate(), ShellColors.Text, null));

        const float upper = 300f, world = 198f;
        DrawLineage(page.Card(0f, top, page.W - world - 8f, upper, LM.Get("subspecies_lineage"), "bamboo", LM.Get("subspecies_lineage_hint")), census);
        DrawWorld(page.Card(page.W - world, top, world, upper, LM.Get(All), "compass", Everyone().Count().ToString()), census);

        float below = top + upper + 8f, tall = page.H - below;
        const float map = 420f, body = 236f;
        Pane chart = page.Card(0f, below, map, tall, LM.Get("language_distribution"), "title", LM.Get("subspecies_map_hint"));
        Color32 ink = Ink(_subspecies);
        ShellMap.Cities(chart, 0f, 0f, chart.W, chart.H, "subspecies:" + _subspecies.getID(), own.Realms.ToList(), LM.Get("mini_map_zoom_hint"),
            city => city.getMainSubspecies() == _subspecies ? ink : (Color32?)null, null, null,
            city => city.kingdom?.capital == city && own.Realms.Contains(city.kingdom) ? KingdomFlagSystem.FlagPicture(city.kingdom) : null,
            city => $"{city.kingdom?.GetKingdomName()} · {city.name}  {(Alive(city.getMainSubspecies()) ? city.getMainSubspecies().data.name : LM.Get("label_none"))}", CultureNav.OpenCity);
        DrawBody(page.Card(map + 8f, below, body, tall, LM.Get("subspecies_body"), "helmet"));
        DrawTraits(page.Card(map + body + 16f, below, page.W - map - body - 16f, tall, LM.Get("language_traits"), "seal"));
        page.Button(LM.Get("trait_edit"), page.W - 11f - 64f, below + 6f, 64f, 26f, () => SubspeciesTraitWindow.Open(_subspecies), quiet: true, title: LM.Get("trait_edit"),
            body: LM.Get("trait_edit_tip"), size: 14f);
    }

    // ───────── 演化谱系 ─────────
    // 往上找到还查得到的最早祖先，再往下铺：只展开通往本族的那一线和本族的后裔，别的旁支只画到它自己
    private Node BuildLineage(out Node self)
    {
        var parents = new List<Subspecies>();
        Subspecies top = _subspecies;
        for (int guard = 0; guard < 12; guard++)
        {
            Subspecies up = top.hasParentSubspecies() ? World.world.subspecies.get(top.data.parent_subspecies) : null;
            if (!Alive(up) || up == top || parents.Contains(up)) break;
            parents.Add(up);
            top = up;
        }
        var path = new HashSet<Subspecies>(parents) { _subspecies };
        ILookup<long, Subspecies> born = Everyone().Where(kind => kind.hasParentSubspecies()).ToLookup(kind => kind.data.parent_subspecies);
        Node mine = null;
        Node Make(Subspecies kind, int depth, bool evolved)
        {
            var node = new Node { Kind = kind, Depth = depth, Evolved = evolved };
            if (kind == _subspecies) mine = node;
            if (!path.Contains(kind) || depth > 12) return node;
            long into = kind.data.evolved_into_subspecies;
            List<Subspecies> children = born[kind.getID()].Where(child => child != kind).OrderByDescending(child => path.Contains(child))
                .ThenByDescending(child => child.getID() == into).ThenByDescending(child => child.countUnits()).Take(MaxLeaves).ToList();
            Subspecies form = into > 0 ? World.world.subspecies.get(into) : null;
            if (Alive(form) && form != kind && !children.Contains(form) && !path.Contains(form)) children.Add(form);
            foreach (Subspecies child in children) node.Children.Add(Make(child, depth + 1, child.getID() == into));
            return node;
        }
        Node root = Make(top, 0, false);
        // 最早的祖先已绝：留一格灰的
        if (top.hasParentSubspecies() && !Alive(World.world.subspecies.get(top.data.parent_subspecies)))
        {
            var gone = new Node();
            gone.Children.Add(root);
            void Push(Node node)
            {
                node.Depth++;
                foreach (Node child in node.Children) Push(child);
            }
            Push(root);
            root = gone;
        }
        self = mine;
        return root;
    }

    private static IEnumerable<Node> Walk(Node node) => new[] { node }.Concat(node.Children.SelectMany(Walk));

    private void DrawLineage(Pane card, Dictionary<Subspecies, Tally> census)
    {
        Node root = BuildLineage(out Node self);
        float next = 0f;
        void Place(Node node)
        {
            foreach (Node child in node.Children) Place(child);
            node.Row = node.Children.Count == 0 ? next++ : node.Children.Average(child => child.Row);
        }
        Place(root);
        List<Node> nodes = Walk(root).ToList();
        int columns = nodes.Max(node => node.Depth) + 1;
        float width = Mathf.Max(card.W, 2f * TreePad + (columns - 1) * ColStep + NodeW), height = Mathf.Max(card.H, 2f * TreePad + (next - 1f) * RowStep + NodeH);
        float shiftX = (width - ((columns - 1) * ColStep + NodeW)) / 2f, shiftY = (height - ((next - 1f) * RowStep + NodeH)) / 2f;
        float X(Node node) => shiftX + node.Depth * ColStep;
        float Y(Node node) => shiftY + node.Row * RowStep;
        GraphView graph = GraphView.Create(card.Rect, new Vector2(card.W, card.H) * Pane.K, GraphOrientation.Vertical, Color.clear, "SubspeciesLineage");
        Pane canvas = Pane.Create(graph.ContentTransform, 0f, 0f, width, height, "Tree");

        for (int column = 0; column < columns; column += 2) canvas.Fill(shiftX + column * ColStep - 8f, 0f, NodeW + 16f, height, ShellColors.Alpha(ShellColors.Cell, 0.55f));
        foreach (Node node in nodes.Where(node => node.Children.Count > 0))
        {
            float from = X(node) + NodeW, y = Y(node) + NodeH / 2f, turn = from + (ColStep - NodeW) / 2f;
            float up = Mathf.Min(y, node.Children.Min(Y) + NodeH / 2f), down = Mathf.Max(y, node.Children.Max(Y) + NodeH / 2f);
            canvas.Fill(from, y - 1f, turn - from, 3f, Blood);
            canvas.Fill(turn - 1f, up - 1f, 3f, down - up + 3f, Blood);
            foreach (Node child in node.Children)
            {
                float at = Y(child) + NodeH / 2f;
                canvas.Fill(turn, at - 1f, X(child) - turn, 3f, child.Evolved ? ShellColors.Gold : Blood);
                if (child.Evolved) canvas.Text(LM.Get("subspecies_evolved"), turn + 2f, at - 20f, X(child) - turn, 18f, ShellColors.Gold, 12f);
            }
        }
        foreach (Node node in nodes) DrawKind(canvas, node, X(node), Y(node), census);

        Vector2 aim = self == null ? new Vector2(width / 2f, height / 2f) : new Vector2(X(self) + NodeW / 2f, Y(self) + NodeH / 2f);
        TreeKit.Place(graph, card, width, height, aim, new Vector2(NodeW, NodeH));
        TreeKit.Tools(card, graph, width, height, nodes.Select(node => (X(node), Y(node), NodeW, NodeH,
            node.Kind == _subspecies ? ShellColors.Gold : node.Kind == null ? ShellColors.Locked : ShellColors.Green)));
    }

    private void DrawKind(Pane canvas, Node node, float x, float y, Dictionary<Subspecies, Tally> census)
    {
        Subspecies kind = node.Kind;
        bool own = kind == _subspecies;
        Pane cell = canvas.Sub(x, y, NodeW, NodeH, "Kind").Style(own ? ShellStyle.CellOn : ShellStyle.Cell);
        const float left = 56f, wide = NodeW - left - 4f;
        if (kind == null)
        {
            cell.Icon("people", 8f, 8f, 44f, true);
            cell.Text(LM.Get("subspecies_ancestor"), left, 8f, wide, 20f, ShellColors.Muted, 15f);
            cell.Text(LM.Get("subspecies_gone"), left, 30f, wide, 18f, ShellColors.Red, 13f);
            return;
        }
        Sprite face = Face(kind);
        if (face != null) cell.Picture(face, 8f, 8f, 44f, 44f);
        else cell.Icon("people", 8f, 8f, 44f);
        cell.Text(kind.data.name, left, 2f, wide, 20f, own ? ShellColors.Gold : ShellColors.Text, 15f);
        cell.Text(string.Format(LM.Get("subspecies_generation"), kind.getGeneration()), left, 21f, wide, 18f, ShellColors.Muted, 13f);
        cell.Text(Count(kind, census), left, 38f, wide, 18f, ShellColors.Muted, 13f);
        cell.Hit(0f, 0f, NodeW, NodeH, own ? null : () => Switch(kind), kind.data.name, SpeciesName(kind));
    }

    private void DrawWorld(Pane card, Dictionary<Subspecies, Tally> census)
    {
        // 有城的按人口，一座城都没有时按个体数
        List<(Subspecies kind, float share)> ordered = (census.Count > 0
            ? census.Select(item => (item.Key, item.Value.People)) : Everyone().Select(kind => (kind, (float)kind.countUnits())))
            .Where(item => item.Item2 > 0f).OrderByDescending(item => item.Item2).ToList();
        float total = ordered.Sum(item => item.share);
        if (ordered.Count == 0 || total <= 0f)
        {
            card.Empty("people", LM.Get("label_none"));
            return;
        }
        List<(Subspecies kind, float share)> listed = ordered.Take(4).ToList();
        if (listed.All(item => item.kind != _subspecies) && ordered.FirstOrDefault(item => item.kind == _subspecies) is { kind: not null } own) listed[listed.Count - 1] = own;
        float rest = total - listed.Sum(item => item.share);
        var parts = listed.Select(item => (item.share, Ink(item.kind), (Sprite)null)).ToList();
        if (rest > 0f) parts.Add((rest, ShellColors.Blank, null));
        float side = card.Pie(parts, (card.W - 150f) / 2f, 0f, 34, 17, ShellArt.Icon("people")), at = Mathf.Max(150f, side) + 6f;
        float step = Mathf.Min(28f, (card.H - at) / Mathf.Max(1, listed.Count));
        for (int i = 0; i < listed.Count; i++)
        {
            Subspecies kind = listed[i].kind;
            float y = at + i * step;
            card.Fill(0f, y + step / 2f - 6f, 12f, 12f, Ink(kind));
            card.Text(kind.data.name, 20f, y, card.W - 66f, step, kind == _subspecies ? ShellColors.Gold : ShellColors.Text, 15f);
            card.Text($"{listed[i].share * 100f / total:0}%", card.W - 42f, y, 42f, step, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            card.Hit(0f, y, card.W, step, () => Switch(kind), kind.data.name, SpeciesName(kind));
        }
    }

    // 体质：六条，各条按天下各族群里最高的那个定满格；底下通到这个种族所配的文化
    private void DrawBody(Pane card)
    {
        List<Subspecies> everyone = Everyone().ToList();
        const float row = 30f;
        for (int i = 0; i < Stats.Length; i++)
        {
            (string stat, string icon, string label, Color32 color) = Stats[i];
            float value = _subspecies.base_stats[stat], most = Mathf.Max(1f, everyone.Max(kind => kind.base_stats[stat]));
            float y = i * row;
            card.Icon(icon, 0f, y + 2f, 24f);
            card.Text(LM.Get(label), 30f, y, 34f, 28f, ShellColors.Text, 14f);
            card.Bar(68f, y + 10f, card.W - 68f - 50f, 9f, (Mathf.Clamp01(value / most), color));
            card.Text(value.ToString("0.#"), card.W - 46f, y, 46f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            card.Hit(0f, y, card.W, 28f, null, LM.Get(label), string.Format(LM.Get("subspecies_stat_tip"), most.ToString("0.#")));
        }
        string culture = OverallHelperFunc.GetCultureFromSpecies(_subspecies.data.species_id);
        if (!CultureService.IsValidCulture(culture) || card.H < Stats.Length * row + 40f) return;
        Pane line = card.Cell(0f, card.H - 36f, card.W, 36f);
        line.Icon("open_book", 6f, 6f, 24f);
        line.Text(LM.Get("subspecies_culture"), 36f, 0f, 60f, 36f, ShellColors.Text, 14f);
        line.Text(culture.GetCultureTranslate() + " ›", 96f, 0f, line.W - 104f, 36f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
        line.Hit(0f, 0f, line.W, 36f, () => CultureInfoWindow.Open(culture), culture.GetCultureTranslate(), LM.Get("subspecies_culture_tip"));
    }

    private void DrawTraits(Pane card)
    {
        List<SubspeciesTrait> traits = _subspecies.getTraits().ToList();
        if (traits.Count == 0)
        {
            card.Empty("seal", LM.Get("label_none"));
            return;
        }
        const int columns = 3;
        const float tall = 74f;
        float wide = (card.W - 6f * (columns - 1) - 8f) / columns;
        int rows = (traits.Count + columns - 1) / columns;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows * (tall + 6f), "subspecies:traits");
        for (int i = 0; i < traits.Count; i++)
        {
            SubspeciesTrait trait = traits[i];
            list.Tile(i % columns * (wide + 6f), i / columns * (tall + 6f), wide, tall, trait.getSprite(), trait.getTranslatedName(), null, null, false, true, null,
                trait.getTranslatedDescription());
        }
    }

    // ───────── 天下族群 ─────────
    private void DrawAll(Pane page)
    {
        Dictionary<Subspecies, Tally> census = Census(out _, out _);
        List<Subspecies> kinds = Everyone().OrderByDescending(kind => census.TryGetValue(kind, out Tally tally) ? tally.People : 0f)
            .ThenByDescending(kind => kind.countUnits()).ToList();
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get(All), true, null) }, ("people", kinds.Count.ToString(), ShellColors.Text, null));
        Pane card = page.Card(0f, top, page.W, page.H - top);
        if (kinds.Count == 0)
        {
            card.Empty("people", LM.Get("label_none"));
            return;
        }
        const int columns = 4;
        const float tall = 64f;
        float wide = (card.W - 8f * (columns - 1) - 8f) / columns;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (kinds.Count + columns - 1) / columns * (tall + 6f), "subspecies:all");
        for (int i = 0; i < kinds.Count; i++)
        {
            Subspecies kind = kinds[i];
            Tally tally = census.TryGetValue(kind, out Tally found) ? found : new Tally();
            Pane cell = list.Cell(i % columns * (wide + 8f), i / columns * (tall + 6f), wide, tall, kind == _subspecies);
            Sprite face = Face(kind);
            if (face != null) cell.Picture(face, 8f, 8f, 48f, 48f);
            else cell.Icon("people", 8f, 8f, 48f);
            cell.Text(kind.data.name, 64f, 6f, wide - 72f, 26f, kind == _subspecies ? ShellColors.Gold : ShellColors.Text, 16f);
            cell.Text($"{SpeciesName(kind)} · {Count(kind, census)}" + (tally.Cities > 0 ? " · " + string.Format(LM.Get("empire_cities_value"), tally.Cities) : ""),
                64f, 32f, wide - 72f, 22f, ShellColors.Muted, 13f);
            cell.Hit(0f, 0f, wide, tall, () => Switch(kind), kind.data.name);
        }
    }
}
