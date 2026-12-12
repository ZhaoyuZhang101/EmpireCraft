using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 帝国窗口的目录与总览页(用户 2026-12-13 "ui 的层级逻辑不清晰"，参考稿 Tasks/ui-mockups/friendly-ui-3.png)：
    //   · 左栏目录按国政 / 朝堂 / 对外 / 传承归类(见 RailNav)，代替窗口外侧一列只有图标的页签；
    //   · 总览页先给四个主指标与「眼下最要紧」，每一条点了就到能看清、能动手的那一页；
    //   · 成员国页一行一国，点开国情。
    // 加一页：在 DrawNav 里加一项(同窗口的页用 Page，另开窗口的用 Link)
    public partial class EmpireWindow
    {
        public const string Overview = "empire_controlled_kingdoms";
        private const string Members = "empire_members";
        private const int MaxUrgent = 4;

        // 眼下在看哪一页(返回时按它切回，见 CaptureBackState)
        private string _page = Overview;

        // 眼下(或最近一次)画的是哪一页，首次引导据此认"翻过朝堂"
        public static string ShownPage { get; private set; }

        public static bool IsCourtPage(string page) => page is "empire_bureau" or "empire_scales" or "empire_gentry" or "empire_diet"
            or "empire_constitution" or "empire_law";

        // 直接打开某帝国的某一页
        public static void Open(Empire empire, string page = null)
        {
            if (empire?.CoreKingdom == null || empire.isRekt()) return;
            SelectedMetas.selected_kingdom = empire.CoreKingdom;
            EmpireCraft.Scripts.GameLibrary.EmpireCraftMetaTypeLibrary.selected_empire = empire;
            _pendingTab = page;
            ScrollWindow.showWindow(nameof(EmpireWindow));
        }

        // 制度上没有的页不列(用户 2026-10-27："如果一个帝国制度上就没有教廷之类的，那么他的卡片就不要加那个侧边按钮"
        // "就像西方没有世家一样，也不要加上去")：教廷只给西方一系；帝国议会只给封建制帝国(教宗国除外)；
        // 大家族各文明各有一套(世家、名门、名家、望族、贵种，见 GentrySystem.Lines)，或本朝已有世家；宪法只给已立宪的
        private bool PageVisible(string page)
        {
            Kingdom core = _empire?.CoreKingdom;
            if (_empire?.data == null || core == null) return false;
            return page switch
            {
                "empire_papacy" => PapacySystem.IsWestern(_empire),
                "empire_diet" => core.GetRegime()?.type == Regimes.RegimeType.Feudalism && !PapacySystem.IsHolySee(_empire),
                "empire_gentry" => GentrySystem.Lines.Contains(InstitutionSystem.GetCultureLine(CultureService.GetInstitutionCulture(core)) ?? "") ||
                                   GentrySystem.Of(_empire).Count > 0,
                "empire_constitution" => ConstitutionSystem.Get(_empire) != null,
                _ => true
            };
        }

        // 切到一页；那一页眼下没有(换了帝国、制度上没有)就回总览
        private void OpenPage(string page)
        {
            ShownPage = _page = PageVisible(page) ? page : Overview;
            switch (_page)
            {
                case "empire_finance": ShowFinance(null); break;
                case Members: ShowMembers(); break;
                case "empire_dependencies": ShowDependencies(null); break;
                case "empire_bureau": ShowBureau(null); break;
                case "empire_scales": ShowScales(null); break;
                case "empire_gentry": ShowGentry(null); break;
                case "empire_diet": ShowDiet(null); break;
                case "empire_constitution": ShowConstitution(null); break;
                case "empire_law": ShowLaw(null); break;
                case "empire_military": ShowMilitary(null); break;
                case "empire_papacy": ShowPapacy(null); break;
                case "past_emperors": ShowEmperors(null); break;
                default:
                    ShownPage = _page = Overview;
                    StartCoroutine(ShowKingdomList());
                    break;
            }
        }

        private void DrawNav(AutoVertLayoutGroup rail)
        {
            Empire empire = _empire;
            RailNavItem Page(string id, string labelKey, string icon) => new()
            {
                Id = id, Label = UIHelper.LocalizeOrRaw(labelKey), Icon = RailNav.Icon(icon), Tip = RailNav.TipOf(id),
                Visible = PageVisible(id), Open = () => OpenPage(id)
            };
            RailNavItem Link(string id, string labelKey, string icon, UnityAction open) => new()
            {
                Id = id, Label = UIHelper.LocalizeOrRaw(labelKey), Icon = RailNav.Icon(icon), Tip = RailNav.TipOf(id), Leaves = true, Open = open
            };
            rail.AddRailNav(_page,
                (RailNav.State, new[]
                {
                    Page(Overview, "empire_page_overview", "ui/icons/iconCrown"),
                    Page("empire_finance", "empire_page_treasury", "ui/icons/iconMoney"),
                    Page(Members, "empire_members", "ui/icons/iconKingdomList"),
                    Page("empire_dependencies", "empire_dependencies", "TabDependencies")
                }),
                (RailNav.Court, new[]
                {
                    Page("empire_bureau", "empire_page_bureau", "TabBureau"),
                    Page("empire_scales", "empire_scales", "TabSentencing"),
                    Page("empire_gentry", GentrySystem.Term("empire_gentry", empire), "TabGentry"),
                    Page("empire_diet", "empire_diet", "TabDiet"),
                    Page("empire_constitution", "empire_constitution", "TabConstitution"),
                    Page("empire_law", "empire_law", "ui/icons/iconWorldLaws"),
                    Link("empire_institutions", "empire_page_institutions", "TabInstitutions", () => InstitutionWindow.Open(empire))
                }),
                (RailNav.Foreign, new[]
                {
                    Page("empire_military", "empire_military", "TabMilitary"),
                    Link("empire_diplomacy", "empire_diplomacy", "ui/icons/godpowers/diplomacy", () => DiplomacyWindow.Open(empire.CoreKingdom)),
                    Page("empire_papacy", "empire_papacy", "TabPapacy")
                }),
                (RailNav.Legacy, new[]
                {
                    Page("past_emperors", DynastyNaming.Term(empire, "past_emperors"), "TabDynasty"),
                    Link("nation_wiki_open", "nation_wiki_open", "ui/icons/iconBooks", () => NationWikiWindow.Open(empire)),
                    Link("empire_technology", "empire_page_technology", "ui/icons/iconKnowledge", () => TechWindow.Open(empire)),
                    Link("empire_setting", "empire_setting", "TabSetting", () => ScrollWindow.showWindow(nameof(EmpireSettingWindow)))
                }));
        }

        // ───────── 总览：主指标与眼下最要紧 ─────────
        private void DrawSummary(AutoVertLayoutGroup page)
        {
            Empire empire = _empire;
            Kingdom core = empire.CoreKingdom;
            double power = empire.GetNationalPower();
            int rank = 1 + ModClass.EMPIRE_MANAGER.list.Count(other => other != null && other != empire && !other.isRekt() &&
                                                                       !other.IsArchived() && other.GetNationalPower() > power);
            long balance = TreasurySystem.Enabled(core) ? TreasurySystem.Report(core).operating_balance : 0L;
            page.AddKpiRow(MainWidth,
                (LM.Get("kov_kpi_power"), string.Format(LM.Get("kov_power_rank"), ShortCount(power), rank), WideKit.Gold),
                (LM.Get("kov_kpi_cities"), LiveMembers().Sum(kingdom => kingdom.countCities()).ToString(), WideKit.Value),
                (LM.Get("kov_kpi_population"), ShortCount(empire.CountPopulation()), WideKit.Cyan),
                (LM.Get("empire_rail_balance"), (balance > 0 ? "+" : "") + MoneyDisplay.Format(balance), balance < 0 ? WideKit.Red : WideKit.Green));

            var card = page.BeginPanel(MainWidth, gold: true);
            card.AddCardHead(MainWidth, null, "empire_urgent_title");
            List<(string icon, string text, string go, UnityAction open)> urgent = Urgent().Take(MaxUrgent).ToList();
            if (urgent.Count == 0)
            {
                card.AddListRow(MainWidth, 0, RailNav.Icon("ui/icons/iconCrown"), LM.Get("empire_urgent_none"), null,
                    titleHex: WideKit.Green, titleWidth: 240f);
                return;
            }
            for (int i = 0; i < urgent.Count; i++)
                card.AddGoRow(MainWidth, i, RailNav.Icon(urgent[i].icon), urgent[i].text, urgent[i].go, urgent[i].open);
        }

        // 眼下最要紧的事，按轻重排：大位空悬、分裂、交战、国库、奏议、储位
        private IEnumerable<(string icon, string text, string go, UnityAction open)> Urgent()
        {
            Empire empire = _empire;
            Kingdom core = empire.CoreKingdom;
            CourtState court = CourtSystem.Applies(empire) ? CourtSystem.State(empire) : null;
            if (court?.succession is { gave_up: false, stage: >= 0 })
                yield return ("ui/icons/iconKings", LM.Get("empire_urgent_succession"), LM.Get("empire_urgent_go_scales"), () => OpenScalesPage(1));
            if (SchismSystem.Active(empire))
                yield return ("ui/icons/iconKingdom", string.Format(LM.Get("empire_urgent_schism"), SchismSystem.KindLabel(empire), SchismSystem.StageLabel(empire)),
                    LM.Get("empire_urgent_go_members"), () => OpenPage(Members));
            List<War> wars = core.getWars().Where(war => war?.data != null && war.isAlive() && !war.hasEnded())
                .OrderByDescending(war => war.getDeadAttackers() + war.getDeadDefenders()).ToList();
            if (wars.Count > 0)
            {
                Kingdom foe = wars[0].isAttacker(core) ? wars[0].main_defender : wars[0].main_attacker;
                yield return ("TabMilitary", string.Format(LM.Get("empire_urgent_war"), foe?.GetKingdomName() ?? "?", wars.Count),
                    LM.Get("empire_urgent_go_military"), () => OpenPage("empire_military"));
            }
            if (TreasurySystem.Enabled(core))
            {
                long treasury = core.GetTreasuryBalance();
                if (treasury <= 0L)
                    yield return ("ui/icons/iconMoney", LM.Get("empire_urgent_broke"), LM.Get("empire_urgent_go_treasury"), () => OpenPage("empire_finance"));
                else if (TreasurySystem.Report(core).operating_balance < 0L)
                    yield return ("ui/icons/iconMoney", LM.Get("empire_urgent_deficit"), LM.Get("empire_urgent_go_treasury"), () => OpenPage("empire_finance"));
            }
            if (court?.memorial != null && !string.IsNullOrEmpty(court.memorial.claim))
                yield return ("TabSentencing", string.Format(LM.Get("empire_urgent_memorial"), CourtSystem.IssueName(court.memorial.claim, empire)),
                    LM.Get("empire_urgent_go_scales"), () => OpenScalesPage(1));
            Regimes.RegimeType? regime = core.GetRegime()?.type;
            if (!RepublicSystem.IsRepublic(empire) && regime != Regimes.RegimeType.Transmigrant && regime != Regimes.RegimeType.ClassicalRepublic &&
                empire.HasEmperorPerson() && !core.GetHeirPerson().Exists)
                yield return ("ui/icons/iconChildren", LM.Get("empire_urgent_heir"), LM.Get("empire_urgent_go_lineage"), () => OpenPage("past_emperors"));
        }

        // 天平页的某一格(0 量刑、1 诉求、2 决议、3 朝局)
        private void OpenScalesPage(int scale)
        {
            _scalesPage = scale;
            OpenPage("empire_scales");
        }

        // ───────── 成员国 ─────────
        private List<Kingdom> LiveMembers() =>
            _empire.kingdoms_list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).ToList();

        // 一行一国：中央在最前，其余按城数；类别、城、人口、兵，离心割据的标红。点一行打开国情
        private void ShowMembers()
        {
            Clear();
            Kingdom core = _empire?.CoreKingdom;
            if (core == null || core.isRekt()) return;
            List<Kingdom> members = LiveMembers().OrderByDescending(kingdom => kingdom == core).ThenByDescending(kingdom => kingdom.countCities()).ToList();
            var page = BeginPage("empire_members", string.Format(LM.Get("empire_members_chip"), members.Count));
            var card = page.BeginCard(MainWidth, "empire_members", WideKit.Gold, LM.Get("empire_members_hint"), "ui/icons/iconKingdomList");
            for (int i = 0; i < members.Count; i++)
            {
                Kingdom kingdom = members[i];
                string schism = SchismSystem.StatusText(kingdom);
                string detail = string.Format(LM.Get("empire_members_row"), LM.Get(kingdom.GetKingdomTypeDisplayKey()), kingdom.countCities(),
                    ShortCount(kingdom.getPopulationPeople()), ShortCount(kingdom.countTotalWarriors()));
                if (schism != null) detail = schism.ColorString(WideKit.Red) + "  " + detail;
                card.AddListRow(MainWidth, i, RailNav.Icon("ui/icons/" + WarBadge.IconFor(kingdom, "iconKingdom")), kingdom.GetKingdomName(), detail,
                    () => KingdomOverviewWindow.Open(kingdom), kingdom.getColor().color_text, 90f);
            }
            StartCoroutine(RefreshScrollLayout(resetToTop: true));
        }
    }
}
