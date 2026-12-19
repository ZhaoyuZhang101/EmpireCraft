using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 模组文化窗口：点击文化图层（铭牌、地块）或任何原版文化链接都会打开这里（见 CultureWindowRedirectPatch）。
//   概况   → 分布图(各城这一文化占几成)、天下文化的饼图、文明等级与政体与各分支施行了几项、奉行的国家、神力
//   制度   → 这个文化整条制度线的横树(不针对某个国家，所以不显示支持反对)，右边是点中的那一项
//   天下文化 → 各文化一张卡，点了换着看
// 科技、典籍、族群另开窗口，左栏目录是同一份(见 CultureNav)
public class CultureInfoWindow : ShellWindow<CultureInfoWindow>
{
    private const int RealmsPerPage = 5;

    private static string _pendingCulture = "", _pendingPage = CultureNav.Overview;

    private string _culture = "", _page = CultureNav.Overview, _selectedId = "";
    private PartyIdeology _selectedIdeology = PartyIdeology.Conservatism;
    private int _realmPage;
    private IReadOnlyList<InstitutionNodeView> _lineViews = Array.Empty<InstitutionNodeView>();
    private IReadOnlyList<InstitutionNodeView> _foreignViews = Array.Empty<InstitutionNodeView>();
    private Pane _board, _detail;

    public static void Open(string culture) => Open(culture, CultureNav.Overview);

    public static void Open(string culture, string page)
    {
        if (!CultureService.IsValidCulture(culture) && page != CultureNav.All) return;
        _pendingCulture = culture ?? "";
        _pendingPage = page;
        ScrollWindow.showWindow(nameof(CultureInfoWindow));
    }

    // 整体转化后原文化就此消亡：窗口改看转成的文化(见 InstitutionCultureWindow)
    public static void SelectCulture(string culture)
    {
        _pendingCulture = culture ?? "";
        if (Instance != null) Instance._culture = _pendingCulture;
    }

    protected override void OnOpen()
    {
        if (!string.Equals(_culture, _pendingCulture, StringComparison.Ordinal)) _selectedId = "";
        _culture = _pendingCulture;
        _page = _pendingPage;
        _realmPage = 0;
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    protected override void DrawRail()
    {
        // 返回时原文化可能已整个转成别的
        if (!CultureService.IsValidCulture(_culture)) _page = CultureNav.All;
        CultureNav.Draw(Shell, _culture, _page);
    }

    protected override void DrawPage(Pane page)
    {
        _board = page;
        _detail = null;
        if (_page == CultureNav.All)
        {
            DrawAll(page);
            return;
        }
        _lineViews = InstitutionSystem.BuildCultureLineView(_culture);
        _foreignViews = InstitutionSystem.BuildCultureForeignView(_culture);
        if (string.IsNullOrEmpty(_selectedId)) _selectedId = InstitutionTree.FirstOf(_lineViews);
        if (_page == CultureNav.Tree) DrawTree(page);
        else DrawOverview(page);
    }

    // ───────── 概况 ─────────
    private void DrawOverview(Pane page)
    {
        CultureCensus census = CultureCensus.Take();
        CultureCensus.Entry entry = census.Of(_culture);
        float people = 0f, world = 0f;
        foreach (City city in World.world?.cities ?? Enumerable.Empty<City>())
        {
            if (city?.data == null || city.isRekt()) continue;
            int count = city.getPopulationPeople();
            world += count;
            people += count * CultureService.GetCultureShare(city, _culture) / 100f;
        }
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityEngine.Events.UnityAction)>(),
            ("people", $"{UIHelper.ShortCount((int)people)} · {(world > 0f ? people / world * 100f : 0f):0.#}%", ShellColors.Text, LM.Get("culture_window_distribution")),
            ("city", entry.Cities.ToString(), ShellColors.Text, null), ("banners", entry.Realms.Count.ToString(), ShellColors.Text, null),
            ("crown", entry.Empires.Count.ToString(), ShellColors.Text, string.Join("\n", entry.Empires.Select(empire => empire.GetEmpireName()))));

        const float upper = 446f, left = 626f;
        Pane map = page.Card(0f, top, left, upper, LM.Get("culture_window_distribution"), "title", LM.Get("culture_info_map_hint"));
        Color32 ink = _culture.GetCultureColor();
        ShellMap.Cities(map, 0f, 0f, map.W, map.H, "culture:" + _culture, entry.Realms, LM.Get("mini_map_zoom_hint"),
            city =>
            {
                float share = CultureService.GetCultureShare(city, _culture) / 100f;
                return share < 0.02f ? null : RealmMiniMap.Mix(RealmMiniMap.QuietColor, ink, 0.2f + 0.8f * Mathf.Clamp01(share));
            }, null, null, city => city.kingdom?.capital == city && entry.Realms.Contains(city.kingdom) ? KingdomFlagSystem.FlagPicture(city.kingdom) : null,
            city => $"{city.kingdom?.GetKingdomName()} · {city.name}  {CultureService.GetCultureShare(city, _culture):0}%", CultureNav.OpenCity);

        float x = left + 8f, right = page.W - x;
        DrawWorld(page.Card(x, top, right, 214f, LM.Get(CultureNav.All), "open_book", census.All.Values.Count(item => item.Cities > 0).ToString()), census);
        DrawStanding(page.Card(x, top + 222f, right, upper - 222f, LM.Get(CultureNav.Tree), "bamboo",
            LM.Get(InstitutionDefinitionRegistry.GetLineNameKey(InstitutionSystem.GetCultureLine(_culture)))));

        float below = top + upper + 8f, tall = page.H - below;
        const float acts = 300f;
        DrawRealms(page.Card(0f, below, page.W - acts - 8f, tall, LM.Get("culture_info_realms"), "banners", entry.Realms.Count.ToString()), entry);
        DrawActions(page.Card(page.W - acts, below, acts, tall, LM.Get("culture_info_actions"), "staff"));
    }

    private void DrawWorld(Pane card, CultureCensus census)
    {
        List<CultureCensus.Entry> ordered = census.All.Values.Where(item => item.Cities > 0).OrderByDescending(item => item.Cities).ToList();
        if (ordered.Count == 0)
        {
            card.Empty("open_book", LM.Get("label_none"));
            return;
        }
        const int shown = 5;
        List<CultureCensus.Entry> listed = ordered.Take(shown).ToList();
        if (listed.All(item => item.Culture != _culture) && ordered.FirstOrDefault(item => item.Culture == _culture) is { } own) listed[listed.Count - 1] = own;
        int rest = census.Cities - listed.Sum(item => item.Cities);
        var parts = listed.Select(item => ((float)item.Cities, (Color32)item.Culture.GetCultureColor(), CultureIcons.Get(item.Culture))).ToList();
        if (rest > 0) parts.Add((rest, ShellColors.Blank, null));
        float side = card.Pie(parts, 0f, (card.H - 150f) / 2f, 34), at = side + 10f, wide = card.W - at, step = card.H / Mathf.Max(5, listed.Count);
        for (int i = 0; i < listed.Count; i++)
        {
            CultureCensus.Entry item = listed[i];
            float y = i * step;
            bool on = item.Culture == _culture;
            card.Fill(at, y + step / 2f - 6f, 12f, 12f, item.Culture.GetCultureColor());
            card.Text(item.Culture.GetCultureTranslate(), at + 20f, y, wide - 62f, step, on ? ShellColors.Gold : ShellColors.Text, 15f);
            card.Text($"{item.Cities * 100f / census.Cities:0}%", card.W - 42f, y, 42f, step, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            string culture = item.Culture;
            card.Hit(at, y, wide, step, () => Switch(culture), item.Culture.GetCultureTranslate(),
                string.Format(LM.Get("culture_nav_line"), item.Realms.Count, item.Cities));
        }
    }

    // 等级、政体、各分支施行了几项、立宪的制度基础
    private void DrawStanding(Pane card)
    {
        InstitutionCultureRanking ranking = InstitutionSystem.GetCultureRanking(_culture);
        List<InstitutionCultureRanking> rankings = InstitutionSystem.GetCultureRankings().ToList();
        int rank = rankings.FindIndex(item => item.Culture == _culture) + 1;
        bool ruled = InstitutionSystem.TryResolveCultureRegime(_culture, out RegimeType type);
        float half = (card.W - 6f) / 2f;
        card.Stat(0f, 0f, half, 42f, "ding", LM.Get("institution_civilization_level"), ranking.LevelName, ShellColors.Gold,
            string.Format(LM.Get("culture_window_level_line"), ranking.LevelName, ranking.Advancement, rank > 0 ? rank : rankings.Count + 1, Math.Max(1, rankings.Count)));
        string regime = ruled ? CompositeEmpireService.GetRegimeName(type) : LM.Get("label_none");
        card.Stat(half + 6f, 0f, half, 42f, "token", LM.Get("kov_regime"), regime, null, string.Format(LM.Get("culture_window_regime_line"), regime));

        int absorbed = InstitutionSystem.GetOrCreateCultureState(_culture)?.absorbed_node_ids.Count ?? 0;
        var branches = _lineViews.Where(view => !IdeologyInstitutionPaths.TryGetIdeology(view.Node.branch, out _)).GroupBy(view => view.Node.branch)
            .Select(group => (group.Key, held: group.Count(view => view.Status is InstitutionNodeStatus.Enacted or InstitutionNodeStatus.Absorbed or InstitutionNodeStatus.Superseded), all: group.Count()))
            .OrderByDescending(item => item.all).Take(6).ToList();
        float y = 48f, step = Mathf.Min(28f, (card.H - y - 26f) / 3f);
        for (int i = 0; i < branches.Count; i++)
        {
            (string branch, int held, int all) = branches[i];
            float x = i % 2 * (half + 6f), line = y + i / 2 * step;
            card.Picture(NodeIcons.Branch(branch), x, line, 24f, 24f);
            card.Bar(x + 30f, line + 9f, half - 74f, 8f, (held / (float)Mathf.Max(1, all), ShellColors.Gold));
            card.Text($"{held}/{all}", x + half - 42f, line, 42f, 26f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            card.Hit(x, line, half, 26f, () => Go(CultureNav.Tree), InstitutionTree.BranchName(branch, _culture),
                string.Format(LM.Get("culture_window_institution_line"), held, all, absorbed));
        }
        List<(string name, bool held)> features = InstitutionDefinitionRegistry.GetConstitutionRequiredFeatures(InstitutionSystem.GetCultureLine(_culture)).Select(feature =>
        {
            string key = $"institution_feature_{feature}", name = LM.Get(key);
            return (string.IsNullOrWhiteSpace(name) || name == key ? feature : name, InstitutionSystem.HasFeature(_culture, feature));
        }).ToList();
        if (features.Count == 0) return;
        card.Line(0f, card.H - 26f, card.W, "diet", LM.Get("culture_window_constitution_basis"), $"{features.Count(item => item.held)}/{features.Count}",
            features.All(item => item.held) ? ShellColors.Green : ShellColors.Text,
            string.Join("\n", features.Select(item => item.name.ColorString(item.held ? "#7DB86A" : "#D98C8C"))));
    }

    private void DrawRealms(Pane card, CultureCensus.Entry entry)
    {
        if (entry.Realms.Count == 0)
        {
            card.Empty("banners", LM.Get("culture_info_no_realm"));
            return;
        }
        int pages = (entry.Realms.Count + RealmsPerPage - 1) / RealmsPerPage;
        _realmPage = Mathf.Clamp(_realmPage, 0, pages - 1);
        float room = pages > 1 ? card.H - 30f : card.H, width = (card.W - 8f * (RealmsPerPage - 1)) / RealmsPerPage;
        List<Kingdom> shown = entry.Realms.Skip(_realmPage * RealmsPerPage).Take(RealmsPerPage).ToList();
        for (int i = 0; i < shown.Count; i++)
        {
            Kingdom kingdom = shown[i];
            Empire empire = entry.Empires.FirstOrDefault(item => item.CoreKingdom == kingdom);
            Pane cell = card.Cell(i * (width + 8f), 0f, width, room, empire != null);
            float flag = Mathf.Min(84f, (room - 46f) * 120f / 86f);
            cell.Flag(kingdom, (width - flag) / 2f, 6f, flag);
            cell.Text(empire != null ? empire.GetEmpireName() : kingdom.GetKingdomName(), 4f, room - 44f, width - 8f, 20f, empire != null ? ShellColors.Gold : ShellColors.Text, 15f,
                TextAnchor.MiddleCenter);
            cell.Text(string.Format(LM.Get("empire_cities_value"), kingdom.cities?.Count ?? 0), 4f, room - 24f, width - 8f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, room, () =>
            {
                if (empire != null) empire.SelectAndInspect();
                else KingdomOverviewWindow.Open(kingdom);
            }, empire != null ? empire.GetEmpireName() : kingdom.GetKingdomFullName());
        }
        card.Pager(card.W, card.H - 26f, _realmPage, pages, turn =>
        {
            _realmPage = turn;
            Refresh();
        });
    }

    private void DrawActions(Pane card)
    {
        float half = (card.W - 6f) / 2f, tall = (card.H - 6f) / 2f;
        card.Tile(0f, 0f, half, tall, "factory", LM.Get("culture_window_modernize"), null, null, false, true, ModernizeWorld, LM.Get("culture_info_modernize_tip"));
        card.Tile(half + 6f, 0f, half, tall, "imperial_seal", LM.Get("culture_convert_all"), null, null, false, true, () => InstitutionCultureWindow.OpenCulture(_culture),
            string.Format(LM.Get("culture_convert_all_tip"), _culture.GetCultureTranslate()));
        card.Tile(0f, tall + 6f, half, tall, "bamboo", LM.Get("institution_force_enact_all"), null, null, false, true, () => ForceEnact(true));
        card.Tile(half + 6f, tall + 6f, half, tall, "keys", LM.Get("culture_window_open_vanilla"), null, null, false, true,
            () => CultureWindowRedirectPatch.OpenVanilla(_culture), LM.Get("culture_info_vanilla_tip"));
    }

    private void ModernizeWorld()
    {
        CultureModernizationResult result = CultureModernizationSystem.ModernizeWorld();
        WorldTip.showNow(string.Format(LM.Get("culture_window_modernize_result"), result.Realms, result.States, result.Citizens, result.Parties), false, "top", 4f);
        Refresh();
    }

    private void Go(string page)
    {
        _page = page;
        Refresh();
    }

    private void Switch(string culture)
    {
        _pendingCulture = _culture = culture;
        _selectedId = "";
        _realmPage = 0;
        Go(CultureNav.Overview);
    }

    // ───────── 天下文化 ─────────
    private void DrawAll(Pane page)
    {
        List<string> cultures = InstitutionCultureWindow.Ordered();
        float top = RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[] { (LM.Get(CultureNav.All), true, null) },
            ("open_book", string.Format(LM.Get("institution_culture_count"), cultures.Count), ShellColors.Text, null));
        Pane card = page.Card(0f, top, page.W, page.H - top);
        CultureNav.Grid(card, cultures, _culture, null, Switch, "cultures:all");
    }

    // ───────── 制度树 ─────────
    private void DrawTree(Pane page)
    {
        InstitutionCultureRanking ranking = InstitutionSystem.GetCultureRanking(_culture);
        int held = _lineViews.Count(view => view.Status == InstitutionNodeStatus.Enacted);
        page.IconText("ding", $"{ranking.LevelName} · {ranking.Advancement}", 0f, 1f, ShellColors.Gold);
        page.IconText("bamboo", $"{held}/{_lineViews.Count}", 190f, 1f);
        page.Hit(0f, 0f, 280f, 30f, null, LM.Get(CultureNav.Tree), LM.Get("culture_window_tree_hint"));
        float picked = InstitutionTree.IdeologyPicker(page, page.W, 0f, _selectedIdeology, _culture, PickIdeology);
        InstitutionTree.Legend(page, page.W - picked - 16f, 3f, false);
        const float top = 38f, side = 262f;
        InstitutionTree.Draw(page, 0f, top, page.W - side - 8f, page.H - top, IdeologyInstitutionPaths.Visible(_lineViews, _selectedIdeology),
            IdeologyInstitutionPaths.Visible(_foreignViews, _selectedIdeology), _culture, ranking.Advancement, _selectedId, id =>
            {
                _selectedId = id;
                DrawDetail();
            }, Describe, "culture:" + _culture);
        DrawDetail();
    }

    private void PickIdeology(PartyIdeology ideology)
    {
        _selectedIdeology = ideology;
        _selectedId = _lineViews.FirstOrDefault(view => view.Node.branch == IdeologyInstitutionPaths.Branch(ideology))?.Node.id ?? _selectedId;
        Refresh();
    }

    private InstitutionNodeView FindView(string id) =>
        _lineViews.FirstOrDefault(view => view.Node.id == id) ?? _foreignViews.FirstOrDefault(view => view.Node.id == id);

    private void DrawDetail()
    {
        if (_detail != null) Destroy(_detail.Object);
        const float top = 38f, side = 262f;
        _detail = _board.Sub(_board.W - side, top, side, _board.H - top, "Detail");
        InstitutionNodeView view = FindView(_selectedId);
        if (view == null)
        {
            _detail.Style(ShellStyle.Card);
            _detail.Empty("bamboo", LM.Get("label_none"));
            return;
        }
        NodeDetail.Draw(_detail, InstitutionTree.IconOf(view), InstitutionSystem.GetNodeName(view.Node, _culture),
            InstitutionTree.BranchName(view.Node.branch, _culture) + " · " + InstitutionTree.StatusName(view.Status, true), InstitutionTree.ColorOf(view.Status),
            Describe(view).body, null, InstitutionSystem.IsForeignNode(_culture, view.Node) ? ForeignActions(view) : new[]
            {
                new NodeDetail.Action { Text = LM.Get("institution_force_enact"), Run = () => ForceEnact(false), Off = view.Status is InstitutionNodeStatus.Enacted or InstitutionNodeStatus.Absorbed },
                new NodeDetail.Action { Text = LM.Get("institution_force_enact_all"), Run = () => ForceEnact(true), Quiet = true }
            });
    }

    // 外来的制度：直接施行、拒学、重新开门、退回(见 InstitutionSystem.Adoption)
    private NodeDetail.Action[] ForeignActions(InstitutionNodeView view)
    {
        string id = view.Node.id;
        NodeDetail.Action Make(string key, Func<bool> run, bool quiet, string tip = null) => new()
            { Text = LM.Get(key), Run = () => { if (run()) Refresh(); }, Quiet = quiet, Tip = tip == null ? null : LM.Get(tip) };
        if (view.Status is InstitutionNodeStatus.Enacted or InstitutionNodeStatus.Absorbed)
            return new[] { Make("institution_return", () => InstitutionSystem.Return(_culture, id), true, "institution_return_tip") };
        if (view.Status == InstitutionNodeStatus.ForeignShunned)
            return new[] { Make("institution_unshun", () => InstitutionSystem.Shun(_culture, id, true), false) };
        return new[]
        {
            Make("institution_adopt_now", () => InstitutionSystem.ForceAdopt(_culture, id), false),
            Make("institution_shun", () => InstitutionSystem.Shun(_culture, id, false), true, "institution_shun_tip")
        };
    }

    private void ForceEnact(bool all)
    {
        if (!CultureService.IsValidCulture(_culture)) return;
        if (all) InstitutionSystem.ForceEnactAll(_culture);
        else if (!string.IsNullOrEmpty(_selectedId)) InstitutionSystem.ForceEnactNode(_culture, _selectedId);
        Refresh();
    }

    // 理念窗口的路线树也用这份说明
    internal static (string title, string body) Describe(InstitutionNodeView view)
    {
        string title = $"{InstitutionSystem.GetNodeName(view.Node, view.Culture)} · {InstitutionTree.StatusName(view.Status, true)}";
        var lines = new List<string> { InstitutionSystem.GetNodeDescription(view.Node, view.Culture) };
        string techLine = TechnologySystem.DescribeInstitutionTechLine(view.Culture, view.Node);
        if (techLine != null) lines.Add(techLine.ColorString("#9EF2FF"));
        if (InstitutionDefinitionRegistry.TryGetNodeRegime(view.Node, out RegimeType regime)) lines.Add($"→ {CompositeEmpireService.GetRegimeName(regime)}".ColorString("#C9A7E8"));
        if (!string.IsNullOrEmpty(view.Reason)) lines.Add(LM.Get(view.Reason).ColorString("#D98C8C"));
        if (InstitutionTree.IsForeign(view))
            lines.Add($"{LM.Get("institution_absorbed_from").Replace("{0}", LM.Get(InstitutionDefinitionRegistry.GetLineNameKey(view.Node.line)))}  ·  " +
                      $"{LM.Get("institution_exposure")} {view.Exposure:0}/{view.RequiredExposure:0}  ·  " +
                      $"{LM.Get("institution_contact_years")} {view.ContactYears}/{view.RequiredContactYears}");
        if (view.Node.politics.support_classes.Count > 0)
            lines.Add(string.Format(LM.Get("institution_long_term_benefits"),
                string.Join(LM.Get("list_separator"), view.Node.politics.support_classes.Keys.Select(item => LM.Get($"class_{item}")))).ColorString("#7DB86A"));
        if (view.Node.politics.oppose_classes.Count > 0)
            lines.Add(string.Format(LM.Get("institution_long_term_harms"),
                string.Join(LM.Get("list_separator"), view.Node.politics.oppose_classes.Keys.Select(item => LM.Get($"class_{item}")))).ColorString("#D98C8C"));
        return (title, string.Join("\n", lines));
    }
}
