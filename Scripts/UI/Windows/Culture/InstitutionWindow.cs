using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 制度窗口(参考稿 Tasks/ui-mockups/full/z04.png)：
//   制度 → 横着的制度树，底下是眼下的改革与君主立宪(王国是君威)，右边是点中的那项制度与能做的事
//   经济 / 民情 / 街头 → 市面、劳工、产业；民意、党禁选举、阶层怨气；抗争与革命形势(都是帝国朝廷的事，王国没有)
//   文化等级 → 各文化的文明等级，可手动升降
// 画后几页的在 InstitutionWindow.State.cs，文字在 InstitutionWindow.Text.cs
public partial class InstitutionWindow : ShellWindow<InstitutionWindow>, IShellRealm
{
    private const string Tree = "tree", Economy = "economy", Mood = "mood", Street = "street", Ranks = "ranks";
    private const float Top = 38f, Side = 252f;

    // 看的是哪个政权：帝国，或独立王国/部落(简化朝堂，见 InstitutionRealm)。从帝国、王国窗口打开时由 Open 记下
    private static InstitutionRealm _pendingRealm;
    // 从王国窗口打开的那一国(从帝国窗口打开为空)：改从文化时只改这一国，从帝国窗口进来的改整个帝国
    private static Kingdom _pendingKingdom;
    // 浏览别的文化(见 InstitutionCultureWindow)：空 = 看本国。选文化窗口回来时沿用，所以是静态的；Open 时清掉
    private static string _browseCulture = "";

    private string _page = Tree;
    // 打开窗口时看的政权(本国/本帝国)；浏览别的文化时 _realm 换成那个文化的样本政权(没有就为空，只看文化本身)
    private InstitutionRealm _homeRealm, _realm;
    private bool _browsing;
    // 上回定样本政权时浏览的文化：选文化窗口改了 _browseCulture，回来重定
    private string _resolved = "";
    // 附庸、王国改革关闭时的王国：只能看不能推
    private bool _readOnly;
    private string _culture = "", _selectedId = "";
    private PartyIdeology _selectedIdeology = PartyIdeology.Conservatism;
    private IReadOnlyList<InstitutionNodeView> _lineViews = Array.Empty<InstitutionNodeView>();
    private IReadOnlyList<InstitutionNodeView> _foreignViews = Array.Empty<InstitutionNodeView>();
    private Pane _board, _detail;

    // 帝国才有的栏目(宪法、舆论、社会动荡、街头、理念)仍按帝国取数；王国为空
    private Empire _empire => _realm?.Empire;
    public Kingdom ShellRealm => IsUsable(_homeRealm) ? _homeRealm.Core : null;

    // 页首文化按钮用的选文化窗口随本窗口一起注册
    protected override void OnInit() => InstitutionCultureWindow.Register();

    // 帝国：制度改革、立宪、舆论全套
    public static void Open(Empire empire)
    {
        if (empire?.data == null || empire.isRekt()) return;
        _pendingRealm = InstitutionRealm.Of(empire);
        _pendingKingdom = null;
        _browseCulture = "";
        ScrollWindow.showWindow(nameof(InstitutionWindow));
    }

    // 王国：帝国核心、成员国打开所在帝国；独立王国/部落按简化朝堂；附庸只读
    public static void Open(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return;
        _pendingRealm = InstitutionRealm.Of(kingdom);
        _pendingKingdom = kingdom;
        _browseCulture = "";
        ScrollWindow.showWindow(nameof(InstitutionWindow));
    }

    // 选文化窗口选定后(见 InstitutionCultureWindow)：浏览这个文化，空 = 回本国；回到本窗口时生效
    public static void BrowseCulture(string culture) => _browseCulture = culture ?? "";

    protected override void OnOpen()
    {
        _homeRealm = _pendingRealm ?? InstitutionRealm.Of(EmpireCraftMetaTypeLibrary.selected_empire);
        _page = Tree;
        Resolve();
    }

    // ───────── 看哪一国 ─────────
    // 本国；浏览别的文化时换成那个文化的样本政权(城最多的帝国，没有就独立王国)，都没有为空
    private void Resolve()
    {
        _selectedId = "";
        _browsing = false;
        _realm = _homeRealm;
        if (!string.IsNullOrEmpty(_browseCulture))
        {
            if (!CultureService.IsValidCulture(_browseCulture) || string.Equals(_browseCulture, HomeCulture(), StringComparison.Ordinal)) _browseCulture = "";
            else
            {
                _browsing = true;
                _realm = InstitutionCultureWindow.SampleRealm(_browseCulture);
            }
        }
        _resolved = _browseCulture;
        _selectedIdeology = (_empire != null ? PartySystem.GetGovernmentParty(_empire)?.Ideology : null) ?? PartyIdeology.Conservatism;
    }

    private string HomeCulture() => IsUsable(_homeRealm) ? _homeRealm.Culture : "";

    private void Browse(string culture)
    {
        _browseCulture = culture ?? "";
        Resolve();
        Refresh();
    }

    private void CycleCulture(int direction)
    {
        List<string> cultures = InstitutionCultureWindow.Ordered();
        if (cultures.Count == 0) return;
        int index = cultures.IndexOf(_browsing ? _culture : HomeCulture());
        Browse(cultures[index < 0 ? 0 : (index + direction + cultures.Count) % cultures.Count]);
    }

    // 改从文化改的是谁：从王国窗口进来的只改这一国；从帝国窗口进来的改整个帝国(核心连同全部成员国)
    private (Kingdom kingdom, bool wholeEmpire) ConvertTarget()
    {
        if (_pendingKingdom?.data != null && !_pendingKingdom.isRekt() && _homeRealm != null && _homeRealm.Is(InstitutionRealm.Of(_pendingKingdom)))
            return (_pendingKingdom, false);
        return IsUsable(_homeRealm) ? (_homeRealm.Core, _homeRealm.IsEmpire) : (null, false);
    }

    private static bool IsUsable(InstitutionRealm realm) =>
        realm != null && (realm.IsEmpire ? realm.Empire.data != null && !realm.Empire.isRekt() : realm.IsAlive) &&
        realm.Core != null && !realm.Core.isRekt() && realm.Core.GetRegime() != null &&
        CultureService.IsValidCulture(realm.Culture);

    // 每画一遍重取：返回 false = 本国没了、也没在浏览
    private bool Prepare()
    {
        if (_resolved != _browseCulture) Resolve();
        _lineViews = _foreignViews = Array.Empty<InstitutionNodeView>();
        if (_browsing && !IsUsable(_realm))
        {
            // 浏览的文化眼下没有自主的帝国或独立王国：树与文明等级按文化本身(同文化窗口)，没有改革、立宪与朝堂态势
            _realm = null;
            _readOnly = true;
            _culture = _browseCulture;
            _lineViews = InstitutionSystem.BuildCultureLineView(_culture);
        }
        else
        {
            if (!IsUsable(_realm)) return false;
            if (_realm.IsEmpire) InstitutionSystem.MigrateEmpire(_empire);
            else InstitutionSystem.EnsureRealmState(_realm);
            // 浏览别的文化只看不改；推制度的开关关了也能推的：原始政体的部落(见 InstitutionSystem.KingdomReformsEnabledFor)
            _readOnly = _browsing || !_realm.IsEmpire && (!InstitutionSystem.KingdomReformsEnabledFor(_realm.Kingdom) || !_realm.IsSovereign);
            _culture = _realm.Culture;
            _lineViews = InstitutionSystem.BuildLineView(_realm);
        }
        _foreignViews = InstitutionSystem.BuildCultureForeignView(_culture, _browsing ? null : _realm);
        if (FindView(_selectedId) == null) _selectedId = InstitutionTree.FirstOf(_lineViews);
        // 王国的简化朝堂、只看文化本身时没有朝廷那几页
        if (_empire == null && _page is Economy or Mood or Street) _page = Tree;
        return true;
    }

    private void Go(string page)
    {
        _page = page;
        Refresh();
    }

    protected override void DrawRail()
    {
        Kingdom realm = ShellRealm;
        if (realm != null) RealmNav.Draw(Shell, realm, RealmNav.Institutions);
        else CultureNav.Draw(Shell, _browseCulture, CultureNav.Tree);
    }

    protected override void DrawPage(Pane page)
    {
        _board = page;
        _detail = null;
        if (!Prepare())
        {
            page.Empty("bamboo", LM.Get("label_none"));
            page.Button(LM.Get("institution_culture_browse"), page.W / 2f - 90f, page.H - 60f, 180f, 34f,
                () => InstitutionCultureWindow.OpenBrowse(_homeRealm, ""), true);
            return;
        }
        var tabs = new List<(string, bool, UnityAction)> { (LM.Get("empire_page_institutions"), _page == Tree, () => Go(Tree)) };
        if (_empire != null)
        {
            tabs.Add((LM.Get("institution_tab_economy"), _page == Economy, () => Go(Economy)));
            tabs.Add((LM.Get("institution_tab_mood"), _page == Mood, () => Go(Mood)));
            tabs.Add((LM.Get("institution_tab_street"), _page == Street, () => Go(Street)));
        }
        tabs.Add((LM.Get("institution_tab_ranks"), _page == Ranks, () => Go(Ranks)));
        page.Chips(0f, 0f, tabs.ToArray());
        DrawTools(page);
        switch (_page)
        {
            case Economy: DrawEconomy(page); break;
            case Mood: DrawMood(page); break;
            case Street: DrawStreet(page); break;
            case Ranks: DrawRanks(page); break;
            default: DrawTree(page); break;
        }
    }

    // 页首右边：文化与等级、改革速度、换着浏览、改从(神力)。浏览中换成「‹ 某 ›」与回本国
    private void DrawTools(Pane page)
    {
        float right = page.W;
        if (_browsing)
        {
            string home = LM.Get("institution_culture_home");
            float wide = Pane.TextWidth(home, 15f) + 26f;
            page.Button(home, right - wide, 0f, wide, 30f, () => Browse(""), false, true, null, null, 15f);
            right -= wide + 10f;
            string name = _culture.GetCultureTranslate();
            float text = Pane.TextWidth(name) + 33f;
            page.Square(right - 26f, 2f, "›", () => CycleCulture(1), null);
            page.IconText(CultureIcons.Get(_culture), name, right - 32f - text, 1f, ShellColors.Orange);
            page.Hit(right - 32f - text, 0f, text, 30f, () => InstitutionCultureWindow.OpenBrowse(_homeRealm, _culture), string.Format(LM.Get("institution_culture_browsing"), name),
                _realm != null ? string.Format(LM.Get("institution_culture_sample"), _realm.Name) : LM.Get("institution_culture_no_sample"));
            page.Square(right - 62f - text, 2f, "‹", () => CycleCulture(-1), null);
            return;
        }
        void Button(string key, string title, string tip, UnityAction run)
        {
            string text = LM.Get(key);
            float wide = Pane.TextWidth(text, 15f) + 26f;
            right -= wide;
            page.Button(text, right, 0f, wide, 30f, run, true, true, title, tip, 15f);
            right -= 6f;
        }
        (Kingdom target, bool whole) = ConvertTarget();
        if (target != null)
        {
            string name = whole && target.GetEmpire() is { } empire ? empire.GetEmpireName() : target.GetKingdomName();
            Button("institution_culture_convert_short", LM.Get("institution_culture_convert"), string.Format(LM.Get(whole
                ? "institution_culture_convert_tip_empire" : "institution_culture_convert_tip_kingdom"), name), () => InstitutionCultureWindow.OpenConvert(target, whole));
        }
        Button("institution_culture_browse_short", LM.Get("institution_culture_browse"), LM.Get("institution_culture_browse_tip"),
            () => InstitutionCultureWindow.OpenBrowse(_homeRealm, ""));
        right -= 6f;

        void Fact(Sprite icon, string text, Color32 color, string title, string tip)
        {
            float wide = Pane.TextWidth(text) + 33f;
            right -= wide;
            page.IconText(icon, text, right, 1f, color);
            page.Hit(right, 0f, wide, 30f, null, title, tip);
            right -= 10f;
        }
        InstitutionReformEnvironment environment = InstitutionSystem.GetReformEnvironment(_realm, null);
        Fact(ShellArt.Icon("compass"), $"×{environment.SpeedMultiplier:0.00}", environment.AdvancedBorderEmpires > 0 ? ShellColors.Cyan : ShellColors.Text,
            LM.Get("institution_env_speed"), FormatEnvironment(environment, "#B8C6CC"));
        InstitutionCultureRanking ranking = InstitutionSystem.GetCultureRanking(_culture);
        (string level, float _) = BuildLevelLine(ranking);
        Fact(CultureIcons.Get(_culture), $"{_culture.GetCultureTranslate()} · {ranking.LevelName}", ShellColors.Gold,
            LM.Get(InstitutionDefinitionRegistry.GetLineNameKey(ranking.Line)) + LM.Get("institution_line_label"), level + "\n" + LM.Get("institution_tagline"));
        // 旧制犹存：改从了文明更落后的文化，制度仍照旧制所属的文化，悬停看缘由与何时作罢
        if (LegacyInstitutionSystem.TryGet(_realm.Core, out string legacy))
            Fact(ShellArt.Icon("tablet"), LegacyInstitutionSystem.Label(legacy), ShellColors.Orange, LM.Get("legacy_institution_tip_title"), LegacyInstitutionSystem.Tooltip(_realm.Core, legacy));
        // 附庸只能看；王国改革在设置里关了也只能看
        if (_readOnly)
            Fact(ShellArt.Icon("lock"), LM.Get("institution_view_only"), ShellColors.Red, LM.Get("institution_view_only"),
                LM.Get(InstitutionSystem.KingdomReformsEnabledFor(_realm.Kingdom) ? "institution_realm_not_sovereign" : "institution_kingdom_reforms_off"));
    }

    // ───────── 制度树 ─────────
    private void DrawTree(Pane page)
    {
        const float legend = 30f, bottom = 236f, gap = 8f;
        float width = page.W - Side - gap, tall = page.H - Top - legend - bottom - gap;
        // 理念车道要执政党推，王国没有政党：不画理念节点
        bool ideology = _empire != null;
        IReadOnlyList<InstitutionNodeView> Visible(IReadOnlyList<InstitutionNodeView> views) => ideology
            ? IdeologyInstitutionPaths.Visible(views, _selectedIdeology)
            : views.Where(view => !IdeologyInstitutionPaths.TryGetIdeology(view.Node.branch, out _)).ToList();
        if (ideology)
        {
            PartyIdeology? governing = PartySystem.GetGovernmentParty(_empire)?.Ideology;
            InstitutionTree.IdeologyPicker(page, 206f, Top - 2f, _selectedIdeology, _culture, PickIdeology, string.Format(LM.Get("ideology_route_view_status"),
                PartySystem.GetIdeologyName(_selectedIdeology), governing.HasValue ? PartySystem.GetIdeologyName(governing.Value) : LM.Get("label_none")));
        }
        InstitutionTree.Legend(page, width, Top, _realm != null);
        InstitutionReformState reform = _realm?.State?.active_reform;
        InstitutionTree.Draw(page, 0f, Top + legend, width, tall, Visible(_lineViews), Visible(_foreignViews), _culture,
            InstitutionSystem.GetCultureRanking(_culture).Advancement, _selectedId, id =>
            {
                _selectedId = id;
                DrawDetail();
            }, BuildNodeTooltip, "institution:" + _culture, view => reform != null && view.Node.id == reform.node_id ? reform.progress / 100f : -1f);

        float y = Top + legend + tall + gap;
        if (_realm == null)
        {
            Pane note = page.Card(0f, y, width, bottom, LM.Get("institution_card_reform"), "edict");
            note.Text(LM.Get("institution_culture_only_note"), 0f, 0f, note.W, note.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter, true);
        }
        else
        {
            const float left = 282f;
            DrawReform(page.Card(0f, y, left, bottom, LM.Get("institution_card_reform"), "edict", reform != null ? GetStageName(reform.stage) : null), reform);
            if (_empire != null) DrawConstitution(page, left + gap, y, width - left - gap, bottom);
            else DrawAuthority(page.Card(left + gap, y, width - left - gap, bottom, LM.Get("realm_authority_title"), "crown", LM.Get("realm_court_ruler_decides")));
        }
        DrawDetail();
    }

    private void PickIdeology(PartyIdeology ideology)
    {
        _selectedIdeology = ideology;
        _selectedId = _lineViews.FirstOrDefault(view => view.Node.branch == IdeologyInstitutionPaths.Branch(ideology))?.Node.id ?? _selectedId;
        Refresh();
    }

    // 眼下的改革：哪一项、到几成；没有就写几项可推。底下是改革环境
    private void DrawReform(Pane card, InstitutionReformState reform)
    {
        InstitutionNodeConfig node = reform != null ? InstitutionDefinitionRegistry.Get(reform.node_id) : null;
        InstitutionReformEnvironment environment = InstitutionSystem.GetReformEnvironment(_realm, node);
        if (reform != null)
        {
            if (node != null) card.Picture(NodeIcons.Institution(node.id, node.branch), 0f, 0f, 28f, 28f);
            string name = InstitutionSystem.ReformName(reform, _culture);
            card.Text(name, 33f, 0f, card.W - 80f, 28f, ShellColors.Gold);
            card.Text($"{reform.progress:0}%", card.W - 46f, 0f, 46f, 28f, ShellColors.Cyan, 16f, TextAnchor.MiddleRight);
            card.Bar(0f, 31f, card.W, 8f, (reform.progress / 100f, ShellColors.Cyan));
            string id = reform.node_id;
            card.Hit(0f, 0f, card.W, 40f, () =>
            {
                _selectedId = id;
                Refresh();
            }, name, $"{GetStageName(reform.stage)} {reform.progress:0}%");
        }
        else
        {
            int available = _lineViews.Count(view => view.Status == InstitutionNodeStatus.Available);
            card.Text(available > 0 ? string.Format(LM.Get("institution_reform_ready"), available) : LM.Get("institution_reform_none"), 0f, 4f, card.W, 28f,
                available > 0 ? ShellColors.Green : ShellColors.Muted);
        }
        float step = Mathf.Min(28f, (card.H - 44f) / 5f), y = 44f;
        void Row(string icon, string key, string value, Color32? color = null)
        {
            card.Line(0f, y, card.W, icon, LM.Get(key), value, color);
            y += step;
        }
        Row("open_book", "institution_env_same_culture", environment.SameCultureCountries.ToString());
        Row("banners", "institution_env_realms", environment.SameCultureRealms.ToString());
        Row("envoy", "institution_env_advanced", environment.AdvancedBorderEmpires.ToString());
        Row("compass", "institution_env_speed", $"×{environment.SpeedMultiplier:0.00}",
            environment.AdvancedBorderEmpires > 0 ? ShellColors.Cyan : environment.SameCultureRealms > 1 ? ShellColors.Gold : ShellColors.Text);
        Row("calendar", "institution_env_years", environment.EffectiveMinimumYears.ToString());
    }

    // 王国没有正统与立宪：君威多少、从哪来，够不够推制度
    private void DrawAuthority(Pane card)
    {
        int authority = RealmAuthority.Get(_realm.Kingdom);
        Color32 color = authority >= 55 ? ShellColors.Green : authority >= 35 ? ShellColors.Gold : ShellColors.Red;
        float side = card.Pie(new List<(float, Color32, Sprite)> { (Mathf.Clamp(authority, 0, 100), color, null), (Mathf.Max(0.01f, 100 - authority), ShellColors.Blank, null) },
            0f, 0f, 34, 22, ShellArt.Icon("crown"));
        card.Text(authority.ToString(), 0f, side, side, 26f, color, 20f, TextAnchor.MiddleCenter);
        card.Hit(0f, 0f, side, side + 26f, null, LM.Get("realm_authority_title"), BuildAuthorityTooltip() + "\n" + LM.Get("realm_court_ruler_decides_desc"));
        float left = side + 14f, width = card.W - left, y = 0f;
        List<(string key, int value)> items = RealmAuthority.Breakdown(_realm.Kingdom).Select(item => (item.key, (int)item.value)).ToList();
        Pane list = card.Scroll(left, 0f, width, card.H, items.Count * 28f);
        foreach ((string key, int value) in items)
        {
            list.Line(0f, y, list.W, value >= 0 ? "staff" : "broken_chain", LM.Get(key), $"{(value >= 0 ? "+" : "")}{value}", value >= 0 ? ShellColors.Green : ShellColors.Red);
            y += 28f;
        }
    }

    // 君主立宪：左边是支持制宪的占几成，右边几样条件，底下写卡在哪一步与能做的事
    private void DrawConstitution(Pane page, float x, float y, float width, float height)
    {
        ConstitutionalEconomyView view = ConstitutionalEconomySystem.GetView(_empire);
        ConstitutionConfig config = InstitutionDefinitionRegistry.Global.constitution;
        ParliamentView parliament = ParliamentSystem.GetView(_empire);
        ConstitutionalEconomyState state = _empire.data.constitutional_economy;
        List<string> notes = BuildConstitutionNotes(view, config, parliament, out bool start);
        bool republic = RepublicSystem.IsRepublic(_empire), transition = RepublicSystem.IsTransitioning(_empire);
        if (republic || transition) start = false;
        string stage = transition ? LM.Get(state.republic_transition_stage == 1 ? "republic_provisional_stage" : "republic_drafting_stage") : "";
        if (transition)
            notes.Add(string.Format(LM.Get("republic_transition_progress"), stage, Math.Max(0, 3 - Date.getYearsSince(state.republic_transition_started))).ColorString("#65D6C4"));
        else if (RepublicSystem.CanAbolish(_empire)) notes.Add(LM.Get("republic_abolition_available").ColorString("#65D6C4"));
        // 强制萌芽只在还没萌芽时出现；已萌芽才可能出现"发起制宪"，两者不会同时显示；浏览别的文化只看不改
        bool budding = !_browsing && !republic && !view.budding && !view.constitutional, force = !_browsing && !republic && ConstitutionalEconomySystem.CanForceConstitution(_empire);
        start &= !_browsing;

        string status = state?.is_republic == true
            ? transition ? stage : string.Format(LM.Get("republic_status"), PartySystem.GetIdeologyName(state.republic_ideology))
            : LM.Get(view.constitutional ? "constitution_status_enacted" : view.reforming ? "constitution_status_reforming" : "constitution_status_pending");
        Pane card = page.Card(x, y, width, height, LM.Get("constitution_title"), "diet", status);
        bool enough = view.parliamentary_support >= config.support_threshold;
        float side = card.Pie(new List<(float, Color32, Sprite)>
        {
            (Mathf.Clamp(view.parliamentary_support, 0f, 100f), enough ? ShellColors.For : ShellColors.Orange, null),
            (Mathf.Max(0.01f, 100f - view.parliamentary_support), ShellColors.Blank, null)
        }, 0f, 0f, 30, 18, ShellArt.Icon("diet"));
        string label = LM.Get(parliament.Exists ? "constitution_stat_support" : "constitution_stat_faction_support");
        card.Text($"{view.parliamentary_support:0}%", 0f, side - 4f, side, 24f, enough ? ShellColors.Green : ShellColors.Orange, 18f, TextAnchor.MiddleCenter);
        card.Hit(0f, 0f, side, side + 20f, null, label, $"{view.parliamentary_support:0}% / {config.support_threshold:0}%\n" + string.Join("\n", notes));

        float left = side + 12f, room = card.W - left, cell = (room - 6f) / 2f;
        (string icon, string key, string value, bool ok)[] stats =
        {
            ("market", "constitution_stat_merchants", $"{view.merchant_households}/{view.total_households}", false),
            ("factory", "constitution_stat_budding", view.budding ? LM.Get("constitution_budding_yes") : $"{view.budding_years}/{config.budding_years}", view.budding),
            ("sailboat", "constitution_stat_voyages", view.voyages.ToString(), false),
            ("envoy", "constitution_stat_foreign", view.foreign_voyages.ToString(), false),
            ("cash_coins", "constitution_stat_gold", view.delivered_gold.ToString(), false),
            ("calendar", "constitution_stat_stability", $"{view.culture_years}/{config.stable_culture_years}", view.culture_years >= config.stable_culture_years)
        };
        for (int i = 0; i < stats.Length; i++)
            card.Stat(left + i % 2 * (cell + 6f), i / 2 * 42f, cell, 40f, stats[i].icon, LM.Get(stats[i].key), stats[i].value, stats[i].ok ? ShellColors.Green : ShellColors.Text);

        var buttons = new List<(string key, Func<Empire, bool> run)>();
        if (start) buttons.Add(("constitution_start", ConstitutionalEconomySystem.StartReform));
        if (budding) buttons.Add(("constitution_force_budding", ConstitutionalEconomySystem.ForceBudding));
        if (force) buttons.Add(("constitution_force_enact", ConstitutionalEconomySystem.ForceConstitution));
        if (notes.Count > 0)
        {
            card.Text(notes[notes.Count - 1], left, 127f, room, 20f, ShellColors.Text, 14f);
            card.Hit(left, 127f, room, 20f, null, LM.Get("constitution_title"), string.Join("\n", notes));
        }
        if (buttons.Count == 0) return;
        float wide = (room - 6f * (buttons.Count - 1)) / buttons.Count;
        for (int i = 0; i < buttons.Count; i++)
        {
            Func<Empire, bool> run = buttons[i].run;
            card.Button(LM.Get(buttons[i].key), left + i * (wide + 6f), card.H - 32f, wide, 32f, () =>
            {
                if (run(_empire)) Refresh();
            }, i > 0 || !start, true, LM.Get(buttons[i].key), null, 14f);
        }
    }

    // ───────── 右边：点中的那项制度 ─────────
    private InstitutionNodeView FindView(string id) =>
        _lineViews.FirstOrDefault(view => view.Node.id == id) ?? _foreignViews.FirstOrDefault(view => view.Node.id == id);

    private void DrawDetail()
    {
        if (_detail != null) Destroy(_detail.Object);
        _detail = _board.Sub(_board.W - Side, Top, Side, _board.H - Top, "Detail");
        InstitutionNodeView view = FindView(_selectedId);
        if (view == null)
        {
            _detail.Style(ShellStyle.Card);
            _detail.Empty("bamboo", LM.Get("label_none"));
            return;
        }
        string body = BuildNodeTooltip(view).body;
        if (_browsing) body += "\n" + LM.Get("institution_culture_readonly").ColorString("#D9934A");
        bool held = view.Status is InstitutionNodeStatus.Enacted or InstitutionNodeStatus.Absorbed;
        bool foreign = InstitutionSystem.IsForeignNode(_culture, view.Node);
        // 外来的要学得到了才谈得上支持反对
        bool open = _realm != null && !held && view.Status != InstitutionNodeStatus.Superseded &&
                    (!InstitutionTree.IsForeign(view) || view.Status == InstitutionNodeStatus.ForeignReady && !_browsing);
        InstitutionReformState reform = view.Status == InstitutionNodeStatus.Reforming ? _realm?.State?.active_reform : null;
        List<InstitutionNodeConfig> requires = held || foreign ? new List<InstitutionNodeConfig>() : InstitutionDefinitionRegistry.GetAllPrerequisites(view.Node)
            .Select(id => InstitutionDefinitionRegistry.Get(id)).Where(node => node != null).Take(3).ToList();
        float middle = (open ? 176f : 0f) + (reform != null ? 50f : 0f) + requires.Count * 30f;
        NodeDetail.Draw(_detail, InstitutionTree.IconOf(view), InstitutionSystem.GetNodeName(view.Node, _culture),
            InstitutionTree.BranchName(view.Node.branch, _culture) + " · " + InstitutionTree.StatusName(view.Status, _realm == null), InstitutionTree.ColorOf(view.Status), body, null,
            Actions(view, held), middle, middle <= 0f ? null : (card, top) =>
            {
                if (open) top = DrawBalance(card, top, view);
                if (reform != null)
                {
                    card.Meter(0f, top, card.W, "edict", GetStageName(reform.stage), reform.progress / 100f, ShellColors.Cyan, $"{reform.progress:0}%");
                    FixedFaction sponsor = InstitutionSystem.GetReformSponsor(_realm, reform);
                    card.Text($"{LM.Get("institution_radicalism")} {reform.radicalism:0}%", 0f, top + 26f, 96f, 22f, ShellColors.Muted, 14f);
                    card.Text(string.Format(LM.Get("institution_reform_sponsor"), sponsor?.Name ?? LM.Get("institution_reform_origin_ruler")), 96f, top + 26f, card.W - 96f, 22f,
                        ShellColors.Gold, 14f, TextAnchor.MiddleRight);
                    top += 50f;
                }
                foreach (InstitutionNodeConfig node in requires)
                {
                    bool done = InstitutionSystem.IsPrerequisiteHeld(_culture, node.id);
                    Pane row = card.Cell(0f, top, card.W, 28f);
                    row.Picture(NodeIcons.Institution(node.id, node.branch), 4f, 1f, 26f, 26f);
                    row.Text(InstitutionSystem.GetNodeName(node, _culture), 36f, 0f, card.W - 62f, 28f, done ? ShellColors.Text : ShellColors.Muted, 15f);
                    row.Fill(card.W - 20f, 8f, 12f, 12f, done ? ShellColors.Green : ShellColors.Red);
                    top += 30f;
                }
            });
    }

    // 支持反对的饼图：支持的各派各一块(挂派系圆徽)，阶层的合成一块绿，反对的合成一块红
    private float DrawBalance(Pane card, float top, InstitutionNodeView view)
    {
        List<FixedFaction> factions = _realm.Core?.GetRegime()?.GetPlayerFactions() ?? new List<FixedFaction>();
        var parts = new List<(float, Color32, Sprite)>();
        float factional = 0f;
        foreach (KeyValuePair<FactionType, float> pair in view.Node.politics.support_factions)
        {
            float weight = InstitutionSystem.GetFactionContribution(_realm, pair.Key, pair.Value);
            if (weight < 0.5f) continue;
            FixedFaction faction = factions.FirstOrDefault(item => item != null && item.Type == pair.Key);
            parts.Add((weight, faction == null ? ShellColors.For : ShellArt.ColorOf(faction), faction == null ? null : ShellArt.Emblem(faction, _realm.Core)));
            factional += weight;
        }
        if (view.Support - factional > 0.5f) parts.Add((view.Support - factional, ShellColors.For, null));
        if (view.Opposition > 0.5f) parts.Add((view.Opposition, ShellColors.Against, null));
        parts.Add((Mathf.Max(0.01f, 100f - view.Support - view.Opposition), ShellColors.Blank, null));
        const float side = 148f;
        card.Pie(parts, (card.W - side) / 2f, top, 34);
        float half = card.W / 2f - 4f;
        card.Text($"{LM.Get("institution_support")} {view.Support:0}%", 0f, top + side, half, 24f, ShellColors.Green, 15f, TextAnchor.MiddleRight);
        card.Text($"{LM.Get("institution_opposition")} {view.Opposition:0}%", half + 8f, top + side, half, 24f, ShellColors.Red, 15f);
        return top + 176f;
    }

    // 回退已掌握的、直接点亮(连同前置)都是神力，附庸也能用；推动改革要本国能推。浏览别的文化、已被取代的不给钮。
    // 外来制度：学得到了可以采纳(当一次变法来推)，也可以拒学、重新开门、直接施行；学来的能退回(连同拒学，见 InstitutionSystem.Adoption)
    private List<NodeDetail.Action> Actions(InstitutionNodeView view, bool held)
    {
        var actions = new List<NodeDetail.Action>();
        if (_browsing || view.Status == InstitutionNodeStatus.Superseded) return actions;
        string id = view.Node.id;
        if (InstitutionSystem.IsForeignNode(_culture, view.Node))
        {
            void Add(string key, Func<bool> run, bool quiet = true, string tip = null) => actions.Add(new NodeDetail.Action
                { Text = LM.Get(key), Run = () => Done(id, run()), Quiet = quiet, Tip = tip == null ? null : LM.Get(tip) });
            if (held)
            {
                Add("institution_return", () => InstitutionSystem.Return(_culture, id), tip: "institution_return_tip");
                return actions;
            }
            if (view.Status == InstitutionNodeStatus.ForeignShunned)
            {
                Add("institution_unshun", () => InstitutionSystem.Shun(_culture, id, true), false);
                return actions;
            }
            if (!_readOnly && view.Status == InstitutionNodeStatus.Available) Add("institution_adopt", () => InstitutionSystem.StartReform(_realm, id), false);
            if (!_readOnly && view.Status == InstitutionNodeStatus.Forceable) Add("institution_force_reform", () => InstitutionSystem.StartReform(_realm, id, true), false);
            Add("institution_adopt_now", () => InstitutionSystem.ForceAdopt(_culture, id));
            Add("institution_shun", () => InstitutionSystem.Shun(_culture, id, false), tip: "institution_shun_tip");
            return actions;
        }
        if (held)
        {
            actions.Add(new NodeDetail.Action { Text = LM.Get("institution_force_revoke"), Run = () => ForceRevoke(id), Quiet = true });
            return actions;
        }
        if (!_readOnly && view.Status == InstitutionNodeStatus.Available)
            actions.Add(new NodeDetail.Action { Text = LM.Get("institution_start_reform"), Run = () => StartReform(id, false) });
        if (!_readOnly && view.Status == InstitutionNodeStatus.Forceable)
            actions.Add(new NodeDetail.Action { Text = LM.Get("institution_force_reform"), Run = () => StartReform(id, true), Tip = LM.Get("institution_force_reform") });
        actions.Add(new NodeDetail.Action { Text = LM.Get("institution_force_enact"), Run = () => ForceEnact(id, false), Quiet = true });
        actions.Add(new NodeDetail.Action { Text = LM.Get("institution_force_enact_all"), Run = () => ForceEnact(id, true), Quiet = true });
        return actions;
    }

    private void Done(string nodeId, bool done)
    {
        if (!done) return;
        _selectedId = nodeId;
        Refresh();
    }

    private void ForceEnact(string nodeId, bool all)
    {
        if (all) InstitutionSystem.ForceEnactAll(_culture);
        else InstitutionSystem.ForceEnactNode(_culture, nodeId);
        _selectedId = nodeId;
        Refresh();
    }

    private void ForceRevoke(string nodeId)
    {
        if (InstitutionSystem.ForceRevokeNode(_culture, nodeId) <= 0) return;
        _selectedId = nodeId;
        Refresh();
    }

    // 不能叫 Start：Unity 会把它当成生命周期方法调用并报错 "Start() can not take parameters"
    private void StartReform(string nodeId, bool force)
    {
        if (!InstitutionSystem.StartReform(_realm, nodeId, force)) return;
        _selectedId = nodeId;
        Refresh();
    }
}
