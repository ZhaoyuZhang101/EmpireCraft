using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using NeoModLoader.General.UI.Window;
using NeoModLoader.api;
using System;
using System.Collections.Generic;
using System.Linq;

using UnityEngine;
using NeoModLoader.General.UI.Prefabs;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Data;

using UnityEngine.UI;
using EmpireCraft.Scripts.HelperFunc;

using NeoModLoader.General;
using System.Collections;
using DG.Tweening;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.api.attributes;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 宽窗口(480×380)：帝国窗口是内容最多的窗口，窄窗里财政、派系、行政区都要排长队
    public partial class EmpireWindow : AbstractWideWindow<EmpireWindow>, IBackRestorable, Shell.IShellRealm, Shell.IShellRedraw
    {
        private AutoVertLayoutGroup _root;
        // The ruler card is 68 units high with a 72-unit frame. Keep the scroll content just
        // below it; a larger shared padding creates a conspicuous hole on short tabs.
        private TextInput _empireNameInput;
        private Empire _empire;
        private Empire _textInputEmpire;
        private bool _textInputInitialized;
        private readonly Dictionary<string, GameObject> _groups = new Dictionary<string, GameObject>();
        private int _renderGeneration;
        // 横屏骨架：左栏国家档案常驻，右栏是当前页签内容(见 UIHelper 卷册组件)
        private const float MainWidth = Shell.RealmShell.LegacyWidth;
        // 固定左栏(国旗、君主、目录)与照像素直接摆的新页，见 Shell/RealmShell
        private Shell.RealmShell _shell;
        private Shell.Pages.CourtPage _court;
        private Shell.Pages.BodiesPage _bodies;
        private Shell.Pages.SchemePage _schemes;
        private Shell.Pages.AffairsPage _affairs;
        private Shell.Pages.LawPage _law;
        private Shell.Pages.ScalesPage _scales;
        private Shell.Pages.AnnalsPage _annals;
        private Shell.Pages.AiRulerPage _ai;
        private Shell.Pages.AudiencePage _audience;
        private Shell.Pages.ClaimsPage _claims;
        private Shell.Pages.MilitaryPage _military;
        private Shell.Pages.EmpireSummaryPage _summary;
        private Shell.Pages.TreasuryPage _treasury;
        private Shell.Pages.MembersPage _members;
        private Shell.Pages.SubjectsPage _subjects;
        private Shell.Pages.GentryPage _gentry;
        private Shell.Pages.DietPage _diet;
        private Shell.Pages.ConstitutionPage _constitution;
        private Shell.Pages.PapacyPage _papacy;
        private Shell.Pages.ConditionPage _condition;

        public Kingdom ShellRealm => _empire?.CoreKingdom;

        protected override void Init()
        {
            UIHelper.FixWideWindowScrollArea(BackgroundTransform);
            _root = UIHelper.SetupWideWindowContentRoot(ContentTransform, 3f, new RectOffset(3, 3, 3, 3));
            _shell = new Shell.RealmShell(BackgroundTransform);
            _bodies = new Shell.Pages.BodiesPage(() => OpenPage("empire_bureau"));
            _court = new Shell.Pages.CourtPage(() => OpenPage("empire_bureau"), () => EmpireBeaurauWindow.HasBodies(_empire), ShowBodies);
            _schemes = new Shell.Pages.SchemePage(() => OpenPage(Schemes));
            _affairs = new Shell.Pages.AffairsPage(() => OpenPage(Affairs));
            _claims = new Shell.Pages.ClaimsPage(() => OpenPage(Claims));
            _military = new Shell.Pages.MilitaryPage(() => OpenPage(Military));
            _annals = new Shell.Pages.AnnalsPage(() => OpenPage(Annals));
            _ai = new Shell.Pages.AiRulerPage(() => OpenPage(AiRule));
            _audience = new Shell.Pages.AudiencePage(() => OpenPage(Shell.Pages.AudiencePage.Id));
            _summary = new Shell.Pages.EmpireSummaryPage(() => OpenPage(Overview), OpenPage, OpenScalesPage, () => StartCompositeEmpireAdoption(_empire));
            _treasury = new Shell.Pages.TreasuryPage(() => OpenPage("empire_finance"), OpenPage);
            _members = new Shell.Pages.MembersPage(() => OpenPage(Members), person => OpenSchemes(person));
            _subjects = new Shell.Pages.SubjectsPage(() => OpenPage("empire_dependencies"), person => OpenSchemes(person));
            _gentry = new Shell.Pages.GentryPage(() => OpenPage("empire_gentry"));
            _diet = new Shell.Pages.DietPage(() => OpenPage("empire_diet"), () => ScrollWindow.hideAllEvent());
            _constitution = new Shell.Pages.ConstitutionPage(() => OpenPage("empire_constitution"));
            _papacy = new Shell.Pages.PapacyPage(() => OpenPage("empire_papacy"));
            _condition = new Shell.Pages.ConditionPage(() => OpenPage(Condition), OpenPage);
            _court.SchemeRequested = person => OpenSchemes(person);
            _affairs.SchemeRequested = OpenSchemes;
            _law = new Shell.Pages.LawPage(() => OpenPage("empire_law"));
            _scales = new Shell.Pages.ScalesPage(() => OpenPage("empire_scales"));
            // 国号输入框挂在窗口背景上(外壳整窗缩放时跟着缩)，摆在标题条正中；必须脱离布局并锚点居中
            _empireNameInput = Instantiate(TextInput.Prefab, BackgroundTransform);
            var inputElement = _empireNameInput.gameObject.GetComponent<LayoutElement>()
                               ?? _empireNameInput.gameObject.AddComponent<LayoutElement>();
            inputElement.ignoreLayout = true;
            var inputRect = (RectTransform)_empireNameInput.transform;
            inputRect.anchorMin = inputRect.anchorMax = inputRect.pivot = new Vector2(0.5f, 0.5f);
            _empireNameInput.Setup("", name_change);
        }
        public void Clear()
        {
            _renderGeneration++;
            foreach (var container in _groups)
            {
                if (container.Value == null) continue;
                container.Value.SetActive(false);
                Destroy(container.Value);
            }
            _groups.Clear();
            _shell?.Clear();
        }
        // 页头右侧是一排分页小签：一屏装不下的页分成几小页，各自一屏看完
        private AutoVertLayoutGroup BeginTabbedPage(string title, params (string label, bool on, UnityEngine.Events.UnityAction action)[] tabs) =>
            BeginPage(main => main.AddTitleChips(MainWidth, title, 10, tabs));

        private AutoVertLayoutGroup BeginPage(Action<AutoVertLayoutGroup> drawHeader)
        {
            _shell.OpenLegacy();
            RedrawRail();
            var main = _root.BeginVertGroup(pSpacing: 4, pAlignment: TextAnchor.UpperCenter, pPadding: new RectOffset(0, 0, 0, 6));
            UIHelper.FixPanelWidth(main.transform, MainWidth);
            // 一建好就登记：后面任何一项绘制出错，Clear() 也能把它删掉
            AddIntoGroup("page", main.gameObject);
            drawHeader(main);
            SyncNameInputText();
            return main;
        }

        private void RedrawRail()
        {
            if (_shell == null || _empire?.CoreKingdom == null) return;
            try
            {
                DrawRail();
            }
            catch (Exception exception)
            {
                NeoModLoader.services.LogService.LogError($"帝国窗口左栏绘制失败({_empire?.data?.name}): {exception}");
            }
        }

        // 窗口开着时国号变了也跟着刷新；玩家正在输入时不打断
        private void SyncNameInputText()
        {
            _empireNameInput?.transform.SetAsLastSibling();
            // 竖屏的标题条窄，国号照写在标题上；改国号在横屏的标题条里
            if (_empireNameInput != null) _empireNameInput.gameObject.SetActive(!Shell.TallLayout.On);
            if (_empireNameInput != null && !_empireNameInput.input.isFocused &&
                _empireNameInput.input.text != _empire.GetEmpireFullName())
                _empireNameInput.input.text = _empire.GetEmpireFullName();
        }

        // 左栏：国旗、君主、年号与目录；政体文化、傀儡与旧制、国号来历都收进国旗的悬停里
        private void DrawRail()
        {
            Kingdom core = _empire.CoreKingdom;
            bool republic = RepublicSystem.IsRepublic(_empire);
            // 穿越政体(元老院国家)：没有君主、皇室、年号(见 TransmigrantSystem)
            bool transmigrant = core.GetRegime()?.type == RegimeType.Transmigrant;
            var facts = new List<string>
            {
                $"{CompositeEmpireService.GetRegimeName(core.GetRegime().type)} · {GetCultureDisplayName(CultureService.GetRealmCulture(core))}"
            };
            // 傀儡政权(伪满)：标明扶植者与傀儡的约束(见 PuppetStateSystem)
            if (PuppetStateSystem.StandingLine(core) is string puppet)
            {
                facts.Add(puppet.ColorString("#F08A4B"));
                facts.Add(PuppetStateSystem.StandingTooltip(core));
            }
            // 旧制犹存：核心改从了文明更落后的文化，帝国的制度仍照旧制所属的文化(见 LegacyInstitutionSystem)
            if (LegacyInstitutionSystem.TryGet(core, out string legacy))
            {
                facts.Add(LegacyInstitutionSystem.Label(legacy).ColorString("#D9934A"));
                facts.Add(LegacyInstitutionSystem.Tooltip(core, legacy));
            }
            // 天下之名：国号来源(据有帝国法理、复国、天下之名)、各京、第二直隶(见 RealmNamingSystem)
            facts.Add(RealmNamingSystem.NameSourceLine(_empire));
            facts.Add(RealmNamingSystem.JingLine(_empire));
            facts.Add(RealmNamingSystem.ZhiliLine(_empire));
            // 兼领的称号、待复认的、得号进度(见 CoTitleSystem)
            facts.Add(CoTitleSystem.StandingLines(_empire));
            if (!republic && !transmigrant)
                // 名单里只有离位的，在位的另加一位(用户 2026-12-13：新朝头一位皇帝在位，显示"历经 0 帝")
                facts.Add("format_past_emperor".LocalFormat((_empire.data?.history_emperrors?.Count ?? 0) + (_empire.HasEmperorPerson() ? 1 : 0)));
            // 共和国显示其选定的纪年方式
            string year = republic ? RepublicSystem.GetCalendarText(_empire)
                : transmigrant ? string.Format(LM.Get("republic_common_era_format"), Date.getYearsSince(0d) + 1)
                : _empire.GetYearNameWithTime();
            _shell.DrawRail(core, _empire.GetEmpireFullName(), string.Join("\n", facts.Where(line => !string.IsNullOrWhiteSpace(line))),
                year, _page, Directory(_empire, OpenPage));
        }

        private void InitialTextInput()
        {
            string text = _empire.GetEmpireFullName();
            BackgroundTransform.GenerateTextInput(size: new Vector2(180f, 15f), default_text: text, input: _empireNameInput);
            // 标题条正中：外壳顶边往下 35 像素
            ((RectTransform)_empireNameInput.transform).anchoredPosition =
                new Vector2(0f, ((RectTransform)BackgroundTransform).rect.height * 0.5f + Shell.ShellFrame.Lift - 35f * Shell.Pane.K);
        }

        // Initialize the text input once. Re-opening the same empire must not overwrite
        // what the player is currently typing; switching to another empire should sync it.
        private void SyncEmpireNameInput(bool forceValueSync = false)
        {
            if (_empireNameInput == null || _empire == null) return;

            bool empireChanged = _textInputEmpire != _empire;

            if (!_textInputInitialized)
            {
                InitialTextInput();
                _textInputInitialized = true;
                _textInputEmpire = _empire;
                return;
            }

            if (forceValueSync || empireChanged)
            {
                _empireNameInput.input.text = _empire.GetEmpireFullName();
                _textInputEmpire = _empire;
            }

            _empireNameInput.transform.SetAsLastSibling();
        }

        private static string GetCultureDisplayName(string culture)
        {
            return CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : LM.Get("label_none");
        }

        private void StartCompositeEmpireAdoption(Empire empire)
        {
            // 要皇帝本人出面(CanAdoptCentralInstitutions 只收实体)：纯数据的皇帝这时才落成，没办成并回(见 KingdomRulerSummon)
            Actor emperor = KingdomRulerSummon.Take(empire, CompositeEmpireService.CanAdoptCentralInstitutions, out bool fresh);
            if (emperor == null) return;
            if (EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Start(PersonView.Of(emperor), "adopt_central_plains_institutions") != null)
            {
                TranslateHelper.LogCompositeEmpireAdoptionStarted(empire,
                    CompositeEmpireService.GetAdoptionStatus(empire));
                OpenPage(Overview);
            }
            else KingdomRulerSummon.Release(emperor, fresh);
        }

        // 财政页开着时，游戏时间走了(没暂停)才按最新账目重画；打开窗口游戏多半暂停着，账目不变就不重画。滚动位置不动
        private const float FinanceRefreshSeconds = 3f;

        private IEnumerator RefreshFinanceLater(int generation)
        {
            double drawnAt = World.world?.getCurWorldTime() ?? 0d;
            while (true)
            {
                yield return new WaitForSecondsRealtime(FinanceRefreshSeconds);
                if (generation != _renderGeneration || !gameObject.activeInHierarchy) yield break;
                // 正拖着滚动条、按着按钮时不换页面
                if ((World.world?.getCurWorldTime() ?? drawnAt) != drawnAt && !Input.GetMouseButton(0)) break;
            }
            OpenPage("empire_finance");
        }

        private IEnumerator RefreshScrollLayout(bool resetToTop)
        {
            // Several panels and the vanilla stats rows are activated over multiple frames.
            // Rebuild only after that work finishes so the ScrollRect sees their final height.
            yield return CoroutineHelper.wait_for_next_frame;
            if (ContentTransform == null) yield break;

            RectTransform contentRect = ContentTransform.GetComponent<RectTransform>();
            if (contentRect != null)
            {
                // 卡片/栏层层套着自适应高度：子级的新高度要到下一轮布局才被父级读到，连续重建几次一帧内收敛
                for (int pass = 0; pass < 3; pass++)
                    LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
                float preferredHeight = LayoutUtility.GetPreferredHeight(contentRect);
                if (preferredHeight > 0f)
                    contentRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, preferredHeight);
            }

            ScrollRect scrollRect = GetComponent<ScrollWindow>()?.scrollRect;
            if (scrollRect == null) yield break;
            scrollRect.vertical = true;
            scrollRect.StopMovement();
            if (resetToTop) scrollRect.verticalNormalizedPosition = 1f;
        }

        //显示行政窗口
        // 官僚页签：官制、议会/内阁、虚拟爵位直接画在右栏里(原来的独立官僚窗口并进来了)
        public void ShowBureau(WindowMetaTab pArg0)
        {
            Clear();
            if (_empire?.CoreKingdom == null || _empire.CoreKingdom.isRekt()) return;
            DrawShellPage(() => _court.Draw(_shell, _empire.CoreKingdom));
        }

        // 官署的「会议」：议会、内阁、诸侯会议、八旗、四等人
        private void ShowBodies() => _bodies.Draw(_shell, _empire, _court.Chips(_empire.data.centerOffice?.Harems?.Count > 0));

        // 照像素直接摆的新页：左栏照画，页面出错只丢这一页
        private void DrawShellPage(Action draw)
        {
            if (_empire?.CoreKingdom == null || _empire.CoreKingdom.isRekt())
            {
                Clear();
                return;
            }
            _renderGeneration++;
            RedrawRail();
            try
            {
                draw();
            }
            catch (Exception exception)
            {
                NeoModLoader.services.LogService.LogError($"帝国窗口「{_page}」页绘制失败({_empire?.data?.name}): {exception}");
            }
            SyncNameInputText();
        }

        public override void OnFirstEnable()
        {
            base.OnFirstEnable();
            UIHelper.FixWideWindowScrollArea(BackgroundTransform);
            _empire = EmpireCraftMetaTypeLibrary.selected_empire;
            if (_empire == null || _empire.isRekt())
            {
                Clear();
                return;
            }
            SyncEmpireNameInput(forceValueSync: true);
        }
        // 打开窗口时直接切到的页(只用一次)，如地图兵牌点进来的军团页
        private static string _pendingTab;
        // 国史页打开时选中的那一朝(只用一次)
        private static EmpireCraftHistory _pendingReign;

        // 翻到国史页；reign 不为空时选中那一朝
        public static void OpenAnnals(Empire empire, EmpireCraftHistory reign = null)
        {
            SelectedMetas.selected_kingdom = empire.CoreKingdom;
            EmpireCraftMetaTypeLibrary.selected_empire = empire;
            _pendingTab = Annals;
            _pendingReign = reign;
            ScrollWindow.showWindow(nameof(EmpireWindow));
        }

        // 返回时停在原来那页(见 WindowBackState)：记下在看的帝国与页，返回时按待开页切回
        private sealed class BackState
        {
            public Empire empire;
            public string tab;
            public int overview;
        }

        // 打开时总览停在哪一签：返回的停在原来那一签，阶级图层点过来的看民情
        private static int _pendingOverview;

        public static void OpenPeople(Empire empire)
        {
            if (empire?.CoreKingdom == null || empire.isRekt()) return;
            _pendingOverview = Shell.Pages.EmpireSummaryPage.People;
            Open(empire, Overview);
        }

        public object CaptureBackState() => new BackState { empire = _empire, tab = _page, overview = _summary?.Tab ?? 0 };

        public void PrepareBackRestore(object state)
        {
            if (state is not BackState back) return;
            if (back.empire != null && !back.empire.isRekt()) EmpireCraftMetaTypeLibrary.selected_empire = back.empire;
            _pendingTab = back.tab;
            _pendingOverview = back.overview;
        }

        public override void OnNormalEnable()
        {
            base.OnNormalEnable();
            string pendingTab = _pendingTab;
            _pendingTab = null;
            _summary.Tab = _pendingOverview;
            _pendingOverview = 0;
            _treasury.Reset();
            _members.Reset();
            _subjects.Reset();
            _gentry.Reset();
            _diet.Reset();
            _constitution.Reset();
            _papacy.Reset();
            _condition.Reset();
            _court.Reset();
            _schemes.Reset();
            _affairs.Reset();
            _law.Reset();
            _scales.Reset();
            _claims.Reset();
            _military.Reset();
            _annals.Reset();
            _ai.Reset();
            _audience.Reset();
            if (_pendingReign != null) _annals.Pick(_pendingReign);
            _pendingReign = null;
            UIHelper.FixWideWindowScrollArea(BackgroundTransform);
            StartCoroutine(UIHelper.StabilizeWideWindowScrollArea(BackgroundTransform));
            _empire = EmpireCraftMetaTypeLibrary.selected_empire;
            if (_empire == null || _empire.isRekt())
            {
                Clear();
                return;
            }
            // 国号可能在窗口关闭期间变了(军阀时期改称中央、临时政府等)，每次打开都按当前完整国号刷新
            SyncEmpireNameInput(forceValueSync: true);
            OpenPage(pendingTab ?? Overview);
        }

        public override void OnNormalDisable()
        {
            base.OnNormalDisable();
            ClearMilitaryFocus();
            Clear();
        }

        // 名称框显示与提示框、地图铭牌相同的完整国号；只有玩家真的改了名才生效
        public void name_change(string name) => Rename(_empire, name);

        // 改帝国国号(旗帜与颜色窗口的国号页也走这里)；没改成答 false
        public static bool Rename(Empire empire, string name)
        {
            if (empire?.CoreKingdom == null) return false;
            name = name?.Trim() ?? "";
            if (name.Length == 0 || name == empire.GetEmpireFullName()) return false;
            // 现代政权、军阀时期改称的政权(中央、临时政府)：国号不是"名号 + 类型"拼出来的，按玩家输入的完整国号定名
            if (empire.CoreKingdom.GetRegime()?.type == RegimeType.Modern ||
                empire.GetEmpireFullName() != empire.GetBaseEmpireFullName())
            {
                empire.CoreKingdom.SetCustomCountryName(name);
                empire.CoreKingdom.SetCustomCountrySuffix("");
                return true;
            }
            string typeKey = OverallHelperFunc.ResolveEmpireTypeKey(empire.CoreKingdom.GetRegime(), empire.CoreKingdom);
            name = TypedName.Realm(name, OverallHelperFunc.LocalizeDirectPrefix(empire.data), LM.Has(typeKey ?? "") ? LM.Get(typeKey) : "",
                OverallHelperFunc.SurnameSuffix(empire.data));
            empire.SetEmpireName(name);
            return true;
        }

        public void AddIntoGroup(string title, GameObject obj)
        {
            if (_groups.TryGetValue(title, out GameObject previous) && previous != null && previous != obj)
            {
                previous.SetActive(false);
                Destroy(previous);
            }
            _groups[title] = obj;
        }

    }
}
