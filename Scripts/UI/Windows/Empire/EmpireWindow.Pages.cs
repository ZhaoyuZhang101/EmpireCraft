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
    // 帝国窗口的目录(用户 2026-12-13 "ui 的层级逻辑不清晰")：左栏按国政 / 朝堂 / 对外 / 传承归类(见 RailNav)；
    // 各页的内容在 Shell/Pages 下，这里只管翻页
    // 加一页：在 DrawNav 里加一项(同窗口的页用 Page，另开窗口的用 Link)
    public partial class EmpireWindow
    {
        public const string Overview = "empire_controlled_kingdoms";
        public const string Members = "empire_members";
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
        private static bool PageVisible(Empire empire, string page)
        {
            Kingdom core = empire?.CoreKingdom;
            if (empire?.data == null || core == null) return false;
            return page switch
            {
                "empire_papacy" => PapacySystem.IsWestern(empire),
                "empire_diet" => core.GetRegime()?.type == Regimes.RegimeType.Feudalism && !PapacySystem.IsHolySee(empire),
                "empire_gentry" => GentrySystem.Lines.Contains(InstitutionSystem.GetCultureLine(CultureService.GetInstitutionCulture(core)) ?? "") ||
                                   GentrySystem.Of(empire).Count > 0,
                "empire_constitution" => ConstitutionSystem.Get(empire) != null,
                Condition => NationalProgramSystem.Applies(empire),
                Shell.Pages.ThronePage.Id => Shell.Pages.ThronePage.Shown(core),
                _ => true
            };
        }

        // 切到一页；那一页眼下没有(换了帝国、制度上没有)就回总览
        private void OpenPage(string page)
        {
            ShownPage = _page = PageVisible(_empire, page) ? page : Overview;
            switch (_page)
            {
                case "empire_finance":
                    DrawShellPage(() => _treasury.Draw(_shell, _empire.CoreKingdom));
                    if (gameObject.activeInHierarchy) StartCoroutine(RefreshFinanceLater(_renderGeneration));
                    break;
                case Condition: DrawShellPage(() => _condition.Draw(_shell, _empire.CoreKingdom)); break;
                case Members: DrawShellPage(() => _members.Draw(_shell, _empire.CoreKingdom)); break;
                case "empire_dependencies": DrawShellPage(() => _subjects.Draw(_shell, _empire.CoreKingdom)); break;
                case "empire_bureau": ShowBureau(null); break;
                case Affairs: DrawShellPage(() => _affairs.Draw(_shell, _empire.CoreKingdom)); break;
                case Schemes: DrawShellPage(() => _schemes.Draw(_shell, _empire.CoreKingdom)); break;
                case "empire_scales": DrawShellPage(() => _scales.Draw(_shell, _empire.CoreKingdom)); break;
                case "empire_gentry": DrawShellPage(() => _gentry.Draw(_shell, _empire.CoreKingdom)); break;
                case "empire_diet": DrawShellPage(() => _diet.Draw(_shell, _empire.CoreKingdom)); break;
                case "empire_constitution": DrawShellPage(() => _constitution.Draw(_shell, _empire.CoreKingdom)); break;
                case "empire_law": DrawShellPage(() => _law.Draw(_shell, _empire.CoreKingdom)); break;
                case Military: DrawShellPage(() => _military.Draw(_shell, _empire.CoreKingdom, _empire.kingdoms_list, _militaryFocusCorps, _militaryFocusCity)); break;
                case "empire_papacy": DrawShellPage(() => _papacy.Draw(_shell, _empire.CoreKingdom)); break;
                case Claims: DrawShellPage(() => _claims.Draw(_shell, _empire.CoreKingdom)); break;
                case Annals: DrawShellPage(() => _annals.Draw(_shell, _empire.CoreKingdom)); break;
                case AiRule: DrawShellPage(() => _ai.Draw(_shell, _empire.CoreKingdom)); break;
                case Shell.Pages.ThronePage.Id: DrawShellPage(() => _throne.Draw(_shell, _empire.CoreKingdom)); break;
                case Shell.Pages.AudiencePage.Id: DrawShellPage(() => _audience.Draw(_shell, _empire.CoreKingdom)); break;
                default:
                    ShownPage = _page = Overview;
                    DrawShellPage(() => _summary.Draw(_shell, _empire.CoreKingdom));
                    break;
            }
        }

        private const string Condition = "empire_condition", Schemes = "scheme_page", Affairs = "affairs_page", Annals = "past_emperors", Claims = "kcl_page", AiRule = "ai_ruler_page";

        // 翻到谋划页，选好这个人(matter 不为空时连事也选好)
        private void OpenSchemes(PersonView person, string matter = null)
        {
            _schemes.Pick(person, matter);
            OpenPage(Schemes);
        }

        public void RedrawShell() => OpenPage(_page);

        // 左栏目录：图标都取新界面那一套(GameResources/ui/shell)。open 管本窗口的页怎么翻；
        // 竖屏时制度、科技、政体这几扇独立窗口也摆这一份(见 RealmNav)，底栏五类处处一样
        public static IEnumerable<RailNavItem> Directory(Empire empire, Action<string> open)
        {
            // 竖屏的底栏要紧事标数；政体、市场、公司横屏从别处进，竖屏归进五类
            bool tall = Shell.TallLayout.On;
            Kingdom realm = empire.CoreKingdom;
            int wars = tall ? Shell.Pages.PageBits.WarCount(realm) : 0;
            RailNavItem Page(string id, string labelKey, string icon) => new()
            {
                Id = id, Label = UIHelper.LocalizeOrRaw(labelKey), Icon = Shell.ShellArt.Icon(icon), Tip = RailNav.TipOf(id),
                Visible = PageVisible(empire, id), Open = () => open(id)
            };
            RailNavItem Link(string id, string labelKey, string icon, UnityAction go, bool visible = true) => new()
            {
                Id = id, Label = UIHelper.LocalizeOrRaw(labelKey), Icon = Shell.ShellArt.Icon(icon), Tip = RailNav.TipOf(id), Leaves = true, Open = go, Visible = visible
            };
            return new[]
            {
                Page(Overview, "empire_page_overview", "seal"),
                Page("empire_finance", "empire_page_treasury", "cash_coins"),
                // 近代国家的国情：工潮、市面、民情、核与航天，阵营与公会(用户 2026-12-13)
                Page(Condition, "empire_condition", "globe"),
                Page(Members, "empire_members", "banners"),
                Page("empire_dependencies", "empire_dependencies", "envoy"),
                Page("empire_bureau", "empire_page_bureau", "palace"),
                // 召人上殿问话(用户 2026-12-16)
                Page(Shell.Pages.AudiencePage.Id, Shell.Pages.AudiencePage.Id, "hu"),
                // 继位次序、藩王、和亲(西方是王位、联姻，见 HeirLine)
                Page(Shell.Pages.ThronePage.Id, Shell.Pages.ThronePage.Label(realm).label, Shell.Pages.ThronePage.Label(realm).icon),
                Page(Affairs, "affairs_page", "governance"),
                Page(Schemes, "scheme_page", "brush"),
                Page("empire_scales", "empire_scales", "sentencing"),
                Page("empire_gentry", GentrySystem.Term("empire_gentry", empire), "gentry"),
                Page("empire_diet", "empire_diet", "diet"),
                Page("empire_constitution", "empire_constitution", "book"),
                Page("empire_law", "empire_law", "edict"),
                Link("empire_institutions", "empire_page_institutions", "bamboo", () => InstitutionWindow.Open(empire)),
                Shell.Pages.PageBits.Alarmed(Page("empire_military", "empire_military", "military"), wars),
                Link("empire_diplomacy", "empire_diplomacy", "hu", () => DiplomacyWindow.Open(empire.CoreKingdom)),
                // 法理与宣称：全国实占的、宣称的法理，可增删(用户 2026-12-13 "法理页呢")
                Page(Claims, "kcl_page", "title"),
                Page("empire_papacy", "empire_papacy", "temple"),
                Page(Annals, "annals_title", "tablet"),
                // 交给 AI 执政的：托付与历年决策
                Page(AiRule, AiRule, "ai_mark"),
                Link("empire_technology", "empire_page_technology", "compass", () => TechWindow.Open(empire)),
                Link("market_window", "market_window", "market", () => MarketWindow.Open(realm), tall),
                Link("company_landscape_button", "company_landscape_button", "factory", () => CompanyWindow.OpenRealm(realm),
                    tall && CompanySystem.RealmLine(CompanyRealm.Of(realm)) != null),
                Link(Shell.RealmNav.Regime, Shell.RealmNav.Regime, "token", () => RegimeWindow.Open(realm), tall),
                Link("nation_wiki_open", "nation_wiki_open", "open_book", () => NationWikiWindow.Open(empire)),
                Link("empire_setting", "empire_setting", "keys", () => ScrollWindow.showWindow(nameof(EmpireSettingWindow)))
            };
        }

        // 天平页的某一格(0 量刑、1 诉求、2 决议、3 朝局)
        private void OpenScalesPage(int scale)
        {
            _scales.Tab = scale;
            OpenPage("empire_scales");
        }
    }
}
