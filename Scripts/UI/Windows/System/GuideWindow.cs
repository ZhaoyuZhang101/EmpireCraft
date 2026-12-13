using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Guide;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 入门(参考稿 Tasks/ui-mockups/full/e04.png)：头几步直接替人办，其余几页讲怎么看地图、国家与朝堂怎么转、词语与角标什么意思。
// 加一页：Pages 里加一项，条目写在 Entries；一条 = 文案键(<键> 是标题、<键>_text 是说明) + 图标(与游戏里那个按钮同一张)
public class GuideWindow : ShellWindow<GuideWindow>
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

    private UnityAction Go(string page) => () =>
    {
        _page = page;
        Refresh();
    };

    protected override void OnOpen() => _page = StartPage;

    protected override void DrawRail()
    {
        bool hidden = GuideSteps.Hidden;
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("compass"), Nation = ShellArt.DefaultNation, Name = LM.Get("guide_mod_name"),
            Line = string.Format(LM.Get("guide_progress"), GuideSteps.DoneCount, GuideSteps.All.Length),
            Title = LM.Get("guide_mod_name"), Facts = LM.Get("guide_mod_motto"),
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (ShellArt.Icon("governance"), LM.Get("mod_settings_button"), () => ScrollWindow.showWindow(nameof(ModSettingsWindow)), null),
                (ShellArt.Icon("heat_flag"), LM.Get("bug_report_button"), () => ScrollWindow.showWindow(nameof(BugReportWindow)), null),
                hidden
                    ? (null, LM.Get("guide_restart"), Restart, LM.Get("guide_restart_hint"))
                    : (null, LM.Get("guide_card_never"), () =>
                    {
                        GuideSteps.Hidden = true;
                        Refresh();
                    }, null)
            }
        }, _page, Pages.Select(page => new RailNavItem { Id = page.id, Label = LM.Get(page.id), Icon = RailNav.Icon(page.icon), Open = Go(page.id) }));
    }

    private void Restart()
    {
        GuideSteps.Restart();
        Refresh();
    }

    protected override void DrawPage(Pane page)
    {
        if (_page == StartPage) DrawStart(page);
        else if (_page == BadgesPage) DrawBadges(page);
        else DrawEntries(page, Pages.First(item => item.id == _page));
    }

    // 上半四步一步一行：办完的打勾可重看，眼下这步描金给「带我去」；下半常用图层一格一个，点一下就切过去
    private void DrawStart(Pane page)
    {
        const float gap = 8f, layers = 190f;
        GuideStep current = GuideSteps.Current;
        Pane card = page.Card(0f, 0f, page.W, page.H - layers - gap, LM.Get(StartPage), "staff", $"{GuideSteps.DoneCount} / {GuideSteps.All.Length}");
        float bottom = 44f, height = (card.H - bottom) / GuideSteps.All.Length - gap;
        for (int i = 0; i < GuideSteps.All.Length; i++)
        {
            GuideStep step = GuideSteps.All[i];
            bool now = step == current;
            Pane row = card.Cell(0f, i * (height + gap), card.W, height, now);
            row.Text(step.Done ? "✓" : (i + 1).ToString(), 16f, 0f, 34f, height, step.Done ? ShellColors.Green : now ? ShellColors.Gold : ShellColors.Muted, 28f,
                TextAnchor.MiddleCenter);
            row.Picture(step.Icon, 64f, (height - 56f) / 2f, 56f, 56f, !step.Done && !now);
            float text = card.W - 136f - 180f;
            row.Text(step.Title, 136f, height / 2f - 30f, text, 26f, step.Done || now ? ShellColors.Text : ShellColors.Muted, 19f);
            row.Text(step.Text, 136f, height / 2f - 2f, text, 40f, ShellColors.Muted, 15f, TextAnchor.UpperLeft, true);
            row.Button(step.Done ? LM.Get("guide_again") : step.DoLabel, card.W - 166f, (height - 36f) / 2f, 150f, 36f, () => step.Do(), !now, step.Available);
        }
        float half = (card.W - gap) / 2f;
        card.Button(LM.Get("guide_all_terms"), 0f, card.H - 36f, half, 36f, Go(TermsPage), true);
        card.Button(LM.Get("guide_restart"), half + gap, card.H - 36f, half, 36f, Restart, true, true, LM.Get("guide_restart"), LM.Get("guide_restart_hint"));

        Pane maps = page.Card(0f, page.H - layers, page.W, layers, LM.Get("guide_layers"), "title");
        (string key, string icon)[] shown = Entries["guide_page_map"];
        float width = (maps.W - (shown.Length - 1) * gap) / shown.Length;
        for (int i = 0; i < shown.Length; i++)
        {
            (string key, string icon) = shown[i];
            maps.Tile(i * (width + gap), 0f, width, maps.H, RailNav.Icon(icon), LM.Get(key), action: LayerOf(key), body: LM.Get(key + "_text"));
        }
    }

    // 说图层的那几条点一下就切过去；其余翻到讲地图的那页
    private UnityAction LayerOf(string key)
    {
        MetaType? layer = key switch
        {
            "guide_map_empire" => MetaTypeExtension.Empire,
            "guide_map_title" => MetaTypeExtension.KingdomTitle,
            "guide_map_tianxia" => MetaTypeExtension.Tianxia,
            "guide_map_gentry" => MetaTypeExtension.Gentry,
            _ => null
        };
        if (layer == null) return Go("guide_page_map");
        return () =>
        {
            ScrollWindow.hideAllEvent();
            if (World.world.getCachedMapMetaAsset()?.map_mode != layer.Value) EmpireCraftHotKeyLibrary.ToggleLayer(layer.Value);
        };
    }

    // 一条一格：大图标、名字、一两句话；两列摆满
    private void DrawEntries(Pane page, (string id, string icon) at)
    {
        (string key, string icon)[] entries = Entries[at.id];
        Pane card = page.Card(0f, 0f, page.W, page.H, LM.Get(at.id), RailNav.Icon(at.icon), entries.Length.ToString());
        const float gap = 8f;
        float width = (card.W - gap) / 2f;
        int rows = (entries.Length + 1) / 2;
        float height = Mathf.Min(150f, (card.H - (rows - 1) * gap) / rows);
        for (int i = 0; i < entries.Length; i++)
        {
            (string key, string icon) = entries[i];
            UnityAction layer = at.id == "guide_page_map" && key != "guide_map_pure" ? LayerOf(key) : null;
            Pane cell = card.Cell(i % 2 * (width + gap), i / 2 * (height + gap), width, height);
            cell.Picture(RailNav.Icon(icon), 14f, (height - 56f) / 2f, 56f, 56f);
            string text = LM.Get(key + "_text");
            float tall = Mathf.Min(height - 44f, ShellText.HeightOf(text, width - 100f)), top = (height - 28f - tall) / 2f;
            cell.Text(LM.Get(key), 84f, top, width - 100f, 26f, ShellColors.Gold, 18f);
            cell.Text(text, 84f, top + 28f, width - 100f, tall, ShellColors.Text, 15f, TextAnchor.UpperLeft, true);
            if (layer != null) cell.Hit(0f, 0f, width, height, layer, LM.Get(key), LM.Get("guide_layer_open"));
        }
    }

    private static void DrawBadges(Pane page)
    {
        Pane card = page.Card(0f, 0f, page.W, page.H, LM.Get(BadgesPage), "seal");
        card.Text(LM.Get("guide_badges_hint"), 0f, 0f, card.W, 26f, ShellColors.Muted, 15f);
        const float gap = 8f;
        float width = (card.W - gap) / 2f, height = (card.H - 34f - 2f * gap) / 3f;
        for (int i = 0; i < Badges.Length; i++)
        {
            (string key, string[] icons) = Badges[i];
            Pane cell = card.Cell(i % 2 * (width + gap), 34f + i / 2 * (height + gap), width, height);
            float start = (width - icons.Length * 70f + 14f) / 2f;
            for (int n = 0; n < icons.Length; n++) cell.Picture(RailNav.Icon(icons[n]), start + n * 70f, height / 2f - 70f, 56f, 56f);
            cell.Text(LM.Get(key), 10f, height / 2f, width - 20f, 26f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
            cell.Text(LM.Get(key + "_text"), 10f, height / 2f + 28f, width - 20f, 24f, ShellColors.Text, 15f, TextAnchor.MiddleCenter);
        }
    }
}
