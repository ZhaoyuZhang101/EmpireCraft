using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Guide;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 入门(参考稿 Tasks/ui-mockups/friendly-ui-2.png)：头几步直接替人办，其余几页讲怎么看地图、国家与朝堂怎么转、词语与角标什么意思。
// 加一页：Pages 里加一项，条目写在 Entries；一条 = 文案键(<键> 是标题、<键>_text 是说明) + 图标
public class GuideWindow : WideScrollWindow<GuideWindow>
{
    private const string StartPage = "guide_page_start", TermsPage = "guide_page_terms", BadgesPage = "guide_page_badges";

    private static readonly (string id, string icon)[] Pages =
    {
        (StartPage, "ui/icons/godpowers/empire_layer"),
        ("guide_page_map", "ui/icons/iconToolTitleLayer"),
        ("guide_page_realm", "ui/icons/iconKingdom"),
        ("guide_page_court", "TabBureau"),
        ("guide_page_war", "TabMilitary"),
        (TermsPage, "ui/icons/iconBooks"),
        (BadgesPage, "ui/icons/iconToolTitleCreate")
    };

    private static readonly Dictionary<string, (string key, string icon)[]> Entries = new()
    {
        ["guide_page_map"] = new[]
        {
            ("guide_map_empire", "ui/icons/godpowers/empire_layer"),
            ("guide_map_title", "ui/icons/iconToolTitleLayer"),
            ("guide_map_tianxia", "ui/icons/godpowers/tianxia_layer"),
            ("guide_map_gentry", "ui/icons/godpowers/gentry_layer"),
            ("guide_map_pure", "ui/icons/iconCity")
        },
        ["guide_page_realm"] = new[]
        {
            ("guide_realm_kingdom", "ui/icons/iconKingdom"),
            ("guide_realm_empire", "ui/icons/iconCrown"),
            ("guide_realm_found", "ui/icons/godpowers/empire_form"),
            ("guide_realm_subject", "TabDependencies"),
            ("guide_realm_law", "TabInstitutions")
        },
        ["guide_page_court"] = new[]
        {
            ("guide_court_memorial", "TabSentencing"),
            ("guide_court_faction", "TabBureau"),
            ("guide_court_gentry", "TabGentry"),
            ("guide_court_heir", "TabDynasty")
        },
        ["guide_page_war"] = new[]
        {
            ("guide_war_cause", "ui/icons/godpowers/diplomacy"),
            ("guide_war_front", "TabMilitary"),
            ("guide_war_peace", "ui/icons/iconWar"),
            ("guide_war_order", "ui/icons/godpowers/corps_command")
        },
        [TermsPage] = new[]
        {
            ("guide_term_title", "ui/icons/iconToolTitleLayer"),
            ("guide_term_core", "ui/icons/iconToolCoreLayer"),
            ("guide_term_tianxia", "ui/icons/godpowers/tianxia_layer"),
            ("guide_term_scale", "TabSentencing"),
            ("guide_term_legitimacy", "ui/icons/iconCrown"),
            ("guide_term_regime", "TabConstitution"),
            ("guide_term_faction", "TabBureau"),
            ("guide_term_gentry", "TabGentry"),
            ("guide_term_subject", "TabDependencies"),
            ("guide_term_share", "ui/icons/iconToolTitleShare")
        }
    };

    // 角标的意思 → 用它的几个按钮(画法见 Tools/IconForge/imperial_forge.py 的 BADGES)
    private static readonly (string key, string[] icons)[] Badges =
    {
        ("guide_badge_new", new[] { "ui/icons/iconToolTitleCreate", "ui/icons/godpowers/place_city", "ui/icons/godpowers/place_village" }),
        ("guide_badge_join", new[] { "ui/icons/iconToolTitleAdd", "ui/icons/iconToolCoreAddTitle", "ui/icons/godpowers/create_empire" }),
        ("guide_badge_leave", new[] { "ui/icons/iconToolTitleRemove", "ui/icons/iconToolTianxiaLeave", "ui/icons/godpowers/remove_empire" }),
        ("guide_badge_undo", new[] { "ui/icons/iconToolCoreDestroy", "ui/icons/godpowers/raze_settlement" }),
        ("guide_badge_up", new[] { "ui/icons/godpowers/empire_form", "ui/icons/godpowers/build_palace" }),
        ("guide_badge_share", new[] { "ui/icons/iconToolTitleShare", "ui/icons/iconToolCoreShare", "ui/icons/iconToolTianxiaShare" })
    };

    private string _page = StartPage;

    private void Go(string page)
    {
        _page = page;
        Refresh(resetScroll: true);
    }

    protected override void OnOpen() => _page = StartPage;

    protected override void DrawRail(AutoVertLayoutGroup rail)
    {
        var title = rail.AddRailTitle(LM.Get("guide_mod_name"));
        foreach (string line in LM.Get("guide_mod_motto").Split('\n')) title.AddRailText(line.ColorString(WideKit.Muted), 7, 10f);
        var menu = rail.BeginRailMenu(LM.Get("guide_contents"));
        foreach ((string id, string icon) in Pages)
            menu.AddRailOption(RailNav.Icon(icon), LM.Get(id), null, id == _page, () => Go(id), 1);
        var links = rail.BeginRailMenu();
        links.AddRailLink(RailNav.Icon("ui/icons/iconOptions"), LM.Get("mod_settings_button"), () => ScrollWindow.showWindow(nameof(ModSettingsWindow)));
        links.AddRailLink(RailNav.Icon("ui/icons/iconDebug"), LM.Get("bug_report_button"), () => ScrollWindow.showWindow(nameof(BugReportWindow)));
    }

    protected override void DrawPage(AutoVertLayoutGroup page)
    {
        if (_page == StartPage)
        {
            DrawStart(page);
            return;
        }
        if (_page == BadgesPage)
        {
            DrawBadges(page);
            return;
        }
        page.AddPageTitle(PageWidth, _page);
        if (_page == TermsPage)
        {
            DrawTerms(page, Entries[TermsPage]);
            return;
        }
        foreach ((string key, string icon) in Entries[_page])
        {
            var card = page.BeginPanel(PageWidth);
            card.AddCardHead(PageWidth, RailNav.Icon(icon), key);
            card.AddParagraph(PageWidth, LM.Get(key + "_text"));
        }
    }

    private void DrawStart(AutoVertLayoutGroup page)
    {
        page.AddPageTitle(PageWidth, StartPage, string.Format(LM.Get("guide_progress"), GuideSteps.DoneCount, GuideSteps.All.Length));
        GuideStep current = GuideSteps.Current;
        for (int i = 0; i < GuideSteps.All.Length; i++)
        {
            GuideStep step = GuideSteps.All[i];
            var card = page.BeginPanel(PageWidth, gold: step == current);
            if (step.Done) card.AddCardHead(PageWidth, step.Icon, $"{i + 1}  {step.Title}", tags: (LM.Get("guide_done"), WideKit.Green));
            else card.AddCardHead(PageWidth, step.Icon, $"{i + 1}  {step.Title}");
            card.AddParagraph(PageWidth, step.Text);
            card.BeginButtonStrip(PageWidth).AddPixelButton(step.Done ? LM.Get("guide_again") : step.DoLabel,
                step.Done ? WideKit.ButtonTone.Plain : WideKit.ButtonTone.Gold, () => step.Do(), step.Available);
        }
        page.AddGoRow(PageWidth, 0, RailNav.Icon("ui/icons/iconBooks"), LM.Get("guide_first_terms"), LM.Get("guide_all_terms"),
            () => Go(TermsPage), WideKit.Gold);
        DrawTerms(page, Entries[TermsPage].Take(4).ToArray());
        page.AddGoRow(PageWidth, 0, RailNav.Icon("ui/icons/godpowers/empire_layer"), LM.Get("guide_restart_hint"), LM.Get("guide_restart"), () =>
        {
            GuideSteps.Restart();
            Refresh(resetScroll: true);
        }, WideKit.Muted);
    }

    private static void DrawTerms(AutoVertLayoutGroup page, IList<(string key, string icon)> terms) =>
        page.AddCardGrid(PageWidth, terms, 2, (row, width, term) =>
        {
            var card = row.BeginPanel(width);
            card.AddCardHead(width, RailNav.Icon(term.icon), term.key, WideKit.Cyan);
            card.AddParagraph(width, LM.Get(term.key + "_text"));
        });

    private static void DrawBadges(AutoVertLayoutGroup page)
    {
        page.AddPageTitle(PageWidth, BadgesPage, LM.Get("guide_badges_hint"));
        page.AddCardGrid(PageWidth, Badges, 2, (row, width, badge) =>
        {
            var card = row.BeginPanel(width);
            card.AddCardHead(width, null, badge.key);
            var icons = card.BeginHoriGroup(new Vector2(width - 12f, 22f), TextAnchor.MiddleLeft, 6, new RectOffset(2, 0, 0, 0));
            foreach (string icon in badge.icons) UIHelper.AddLayoutIcon(icons.transform, RailNav.Icon(icon), 20f);
            card.AddParagraph(width, LM.Get(badge.key + "_text"));
        });
    }
}
