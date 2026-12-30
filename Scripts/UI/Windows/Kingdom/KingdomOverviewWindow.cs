using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.General.UI.Prefabs;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 王国窗口：不管从地图、铭牌、列表还是别的窗口点一国都开这里(见 KingdomWindowRedirectPatch)。骨架与帝国窗口同一套(RealmShell)——
// 左栏国旗、君主、目录，右边一页。以前国务、律法、军事、法理各开一个窗口，现在都是这里的一页：
//   · 总览(概要 / 实力 / 民生)、官署、内政、谋划、决议、律法、军事、法理、国史；
//   · 政体、制度、外交、市场、公司、科技、国史条目仍是各自的窗口，目录里直接打开。
// 帝国中央的官署、内政、决议这些在帝国窗口里，目录点了转过去；帝国治下之国的律法按帝国论处，也转过去
public class KingdomOverviewWindow : AbstractWideWindow<KingdomOverviewWindow>, IBackRestorable, IShellRealm, IShellRedraw
{
    public const string Summary = "realm_summary", Court = "empire_page_bureau", Affairs = "affairs_page", Schemes = "scheme_page",
        Scales = "empire_decision_scale", Law = "kov_open_law", Military = "kingdom_military", Claims = "kcl_page", Annals = "annals_title", AiRule = "ai_ruler_page";

    private const float PageWidth = RealmShell.LegacyWidth;
    private static long _pending = -1L;
    private static string _pendingPage;
    private static int _pendingTab;
    // 点地图兵牌进来时要突出的军与城；窗口关上时清掉
    private static HashSet<long> _focusCorps;
    private static long _focusCity = -1L;

    private Kingdom _kingdom;
    private string _page = Summary;
    // 总览的小页(0 概要、1 实力、2 民生、3 民情)
    private int _tab;
    // 律法页看律法还是量刑天平(用户 2026-11-10 选"律法页加天平分页")
    private List<War> _wars = new();

    private AutoVertLayoutGroup _root;
    private GameObject _block;
    private int _generation;
    private RealmShell _shell;
    private RealmSummaryPage _summary;
    private CourtPage _court;
    private AffairsPage _affairs;
    private LawPage _law;
    private ScalesPage _scales;
    private SchemePage _schemes;
    private ClaimsPage _claims;
    private MilitaryPage _military;
    private AnnalsPage _annals;
    private AiRulerPage _ai;
    private AudiencePage _audience;
    private ThronePage _throne;
    private EstatesPage _estates;
    private TownsPage _towns;
    private ClassBoard _classes;

    public Kingdom ShellRealm => Alive(_kingdom) ? _kingdom : null;

    public static void Open(Kingdom kingdom) => Open(kingdom, null);

    public static void Open(Kingdom kingdom, string page) => Open(kingdom, page, 0);

    private static void Open(Kingdom kingdom, string page, int tab)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return;
        if (page != null && Moved(kingdom, page) is { } elsewhere)
        {
            elsewhere();
            return;
        }
        _pending = kingdom.id;
        _pendingPage = page;
        _pendingTab = tab;
        SelectedMetas.selected_kingdom = kingdom;
        SelectedObjects.setNanoObject(kingdom);
        ScrollWindow.showWindow(nameof(KingdomOverviewWindow));
    }

    // 直接打开民情页(阶级图层点过来)
    public static void OpenPeople(Kingdom kingdom) => Open(kingdom, null, Mood);

    public static void OpenMilitary(Kingdom kingdom, IEnumerable<long> focusCorps = null, long focusCity = -1L)
    {
        _focusCorps = focusCorps == null ? null : new HashSet<long>(focusCorps);
        _focusCity = focusCity;
        Open(kingdom, Military);
    }

    // 这一页归帝国窗口管的：给出怎么打开
    private static UnityAction Moved(Kingdom kingdom, string page)
    {
        Empire empire = kingdom.GetEmpire();
        bool core = empire?.CoreKingdom == kingdom && !empire.isRekt() && !empire.IsArchived();
        if (page == Law)
        {
            Empire realm = EmpireLawSystem.RealmEmpire(kingdom);
            return realm == null ? null : () => EmpireWindow.OpenLaw(realm);
        }
        if (!core) return null;
        string there = page switch
        {
            Court => "empire_bureau",
            Affairs => "affairs_page",
            Schemes => "scheme_page",
            Scales => "empire_scales",
            Claims => "kcl_page",
            Annals => "past_emperors",
            AiRule => AiRule,
            AudiencePage.Id => AudiencePage.Id,
            ThronePage.Id => ThronePage.Id,
            _ => null
        };
        return there == null ? null : () => EmpireWindow.Open(empire, there);
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    protected override void Init()
    {
        UIHelper.FixWideWindowScrollArea(BackgroundTransform);
        _root = UIHelper.SetupWideWindowContentRoot(ContentTransform, 3f, new RectOffset(3, 3, 3, 3));
        _shell = new RealmShell(BackgroundTransform);
        _summary = new RealmSummaryPage(OpenPage);
        _court = new CourtPage(() => OpenPage(Court)) { SchemeRequested = person => OpenSchemes(person, null) };
        _affairs = new AffairsPage(() => OpenPage(Affairs)) { SchemeRequested = OpenSchemes };
        _schemes = new SchemePage(() => OpenPage(Schemes));
        _law = new LawPage(() => OpenPage(Law));
        _scales = new ScalesPage(() => OpenPage(Scales));
        _claims = new ClaimsPage(() => OpenPage(Claims));
        _military = new MilitaryPage(() => OpenPage(Military));
        _annals = new AnnalsPage(() => OpenPage(Annals));
        _ai = new AiRulerPage(() => OpenPage(AiRule));
        _audience = new AudiencePage(() => OpenPage(AudiencePage.Id));
        _throne = new ThronePage(() => OpenPage(ThronePage.Id));
        _estates = new EstatesPage(() => OpenPage(EstatesPage.Id));
        _towns = new TownsPage(() => OpenPage(TownsPage.Id));
    }

    private sealed class BackState
    {
        public long Kingdom;
        public string Page;
        public int Tab;
    }

    public object CaptureBackState() => new BackState { Kingdom = _kingdom?.data == null ? -1L : _kingdom.id, Page = _page, Tab = _tab };

    public void PrepareBackRestore(object state)
    {
        if (state is not BackState back) return;
        _pending = back.Kingdom;
        _pendingPage = back.Page;
        _pendingTab = back.Tab;
    }

    public override void OnNormalEnable()
    {
        base.OnNormalEnable();
        UIHelper.FixWideWindowScrollArea(BackgroundTransform);
        StartCoroutine(UIHelper.StabilizeWideWindowScrollArea(BackgroundTransform));
        _kingdom = World.world.kingdoms.get(_pending) ?? SelectedMetas.selected_kingdom;
        _tab = _pendingTab;
        // 离开的工夫成了帝国中央、入了帝国：那一页不归这里管了，回总览
        string page = _pendingPage == null || Alive(_kingdom) && Moved(_kingdom, _pendingPage) != null ? Summary : _pendingPage;
        _pendingPage = null;
        _pendingTab = 0;
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
        _court.Reset();
        _affairs.Reset();
        _law.Reset();
        _scales.Reset();
        _schemes.Reset();
        _claims.Reset();
        _military.Reset();
        _annals.Reset();
        _ai.Reset();
        _audience.Reset();
        _throne.Reset();
        _estates.Reset();
        _towns.Reset();
        OpenPage(page);
    }

    public override void OnNormalDisable()
    {
        base.OnNormalDisable();
        _focusCorps = null;
        _focusCity = -1L;
        DropBlock();
        _shell?.Clear();
        _annals?.Reset();
    }

    private void DropBlock()
    {
        if (_block != null)
        {
            _block.SetActive(false);
            Destroy(_block);
        }
        _block = null;
    }

    private void OpenSchemes(PersonView person, string matter)
    {
        _schemes.Pick(person, matter);
        OpenPage(Schemes);
    }

    private void OpenTab(int tab)
    {
        _tab = tab;
        OpenPage(Summary);
    }

    private const int Mood = 3;

    // 民情(阶级那座台)只给自己做主的王国：在帝国里的看帝国那一份，附庸不跟着年结
    private (string text, bool on, UnityAction action)[] Tabs() => new[] { ("realm_tab_brief", 0), ("kov_strength", 1), ("empire_overview_tab_people", Mood), ("realm_tab_people", 2) }
        .Where(tab => tab.Item2 != Mood || InstitutionRealm.IsSovereignKingdom(_kingdom))
        .Select(tab => (LM.Get(tab.Item1), tab.Item2 == _tab, (UnityAction)(() => OpenTab(tab.Item2)))).ToArray();

    // ───────── 翻页 ─────────
    private void OpenPage(string page)
    {
        if (Alive(_kingdom) && Moved(_kingdom, page) is { } elsewhere)
        {
            elsewhere();
            return;
        }
        DropBlock();
        if (!Alive(_kingdom))
        {
            _shell.Clear();
            Legacy("KingdomOverviewWindow Title", null, body => body.AddEmptyCard(PageWidth, "kov_gone"));
            return;
        }
        Kingdom kingdom = _kingdom;
        ScrollWindow window = GetComponent<ScrollWindow>();
        if (window?.titleText != null) window.titleText.text = kingdom.GetKingdomFullName();
        _page = page is Court or Affairs or Schemes or Scales or Law or Military or Claims or Annals or AiRule or AudiencePage.Id or ThronePage.Id or EstatesPage.Id or TownsPage.Id ? page : Summary;
        _wars = kingdom.getWars().Where(war => war != null && !war.isRekt() && !war.hasEnded())
            .OrderByDescending(war => war.main_attacker == kingdom || war.main_defender == kingdom).ThenByDescending(war => war.getAge()).ToList();
        // 竖屏的页签、底栏占多高由目录定，所以先画目录再画页
        try
        {
            // 国号在标题条上，点国号或旁边的笔就地改(见 RealmRename)
            _shell.DrawRail(kingdom, kingdom.GetKingdomFullName(), string.Join("\n", Facts(kingdom)), string.Format(LM.Get("annals_years"), RealmAge.Years(kingdom)),
                _page, Directory(kingdom, OpenPage), text =>
                {
                    if (RealmRename.Apply(kingdom, text)) this.Later(RedrawShell);
                });
        }
        catch (Exception exception)
        {
            LogService.LogError($"王国窗口左栏绘制失败({kingdom.data?.name}): {exception}");
        }
        try
        {
            switch (_page)
            {
                case Court: _court.Draw(_shell, kingdom); break;
                case Affairs: _affairs.Draw(_shell, kingdom); break;
                case Schemes: _schemes.Draw(_shell, kingdom); break;
                case Claims: _claims.Draw(_shell, kingdom); break;
                case Annals: _annals.Draw(_shell, kingdom); break;
                case AiRule: _ai.Draw(_shell, kingdom); break;
                case AudiencePage.Id: _audience.Draw(_shell, kingdom); break;
                case ThronePage.Id: _throne.Draw(_shell, kingdom); break;
                case EstatesPage.Id: _estates.Draw(_shell, kingdom); break;
                case TownsPage.Id: _towns.Draw(_shell, kingdom); break;
                case Scales: _scales.Draw(_shell, kingdom); break;
                case Law: _law.Draw(_shell, kingdom); break;
                case Military:
                    _military.Draw(_shell, kingdom, new[] { kingdom }, _focusCorps, _focusCity);
                    break;
                default:
                    if (_tab == Mood && !InstitutionRealm.IsSovereignKingdom(kingdom)) _tab = 0;
                    if (_tab == 1) RealmStrengthPage.Draw(_shell, kingdom, _wars, Tabs());
                    else if (_tab == Mood) (_classes ??= new ClassBoard(() => OpenPage(Summary))).Draw(_shell, kingdom, Tabs());
                    else if (_tab == 2) RealmStrengthPage.DrawPeople(_shell, kingdom, Tabs(), () => OpenPage(Summary));
                    else _summary.Draw(_shell, kingdom, _wars, Standing(kingdom), Tabs());
                    break;
            }
        }
        catch (Exception exception)
        {
            LogService.LogError($"王国窗口「{_page}」页绘制失败({kingdom.data?.name}): {exception}");
        }
    }

    public void RedrawShell() => OpenPage(_page);

    // 国已亡时的空页
    private void Legacy(string title, (string text, bool on, UnityAction action)[] tabs, Action<AutoVertLayoutGroup> draw)
    {
        _shell.OpenLegacy();
        var body = _root.BeginVertGroup(pSpacing: UIHelper.CardGap, pAlignment: TextAnchor.UpperCenter, pPadding: new RectOffset(0, 0, 0, 6));
        UIHelper.FixPanelWidth(body.transform, PageWidth);
        _block = body.gameObject;
        if (tabs != null) body.AddTitleChips(PageWidth, LM.Get(title), 10, tabs);
        else body.AddPageHeader(PageWidth, title);
        draw(body);
        if (gameObject.activeInHierarchy) StartCoroutine(Settle(++_generation));
    }

    // 卡片层层套着自适应高度：等一帧、重建几遍再回到顶上
    private IEnumerator Settle(int generation)
    {
        yield return CoroutineHelper.wait_for_next_frame;
        ScrollWindow window = GetComponent<ScrollWindow>();
        if (generation != _generation || window?.transform_content == null) yield break;
        for (int pass = 0; pass < 3; pass++) LayoutRebuilder.ForceRebuildLayoutImmediate(window.transform_content);
        window.scrollRect?.StopMovement();
        if (window.scrollRect != null) window.scrollRect.verticalNormalizedPosition = 1f;
    }

    // ───────── 左栏 ─────────
    // 国旗的悬停：国家类别、身份、都城、政体、文化、宗教；旧制犹存写明缘由
    private static IEnumerable<string> Facts(Kingdom kingdom)
    {
        yield return LM.Get(kingdom.GetKingdomTypeDisplayKey()) + " · " + Standing(kingdom);
        if (kingdom.hasCapital()) yield return LM.Get("empire_rail_capital") + "  " + kingdom.capital.GetCityName();
        if (kingdom.GetRegime() is { } regime) yield return LM.Get("kov_regime") + "  " + BannerSystem.RegimeName(kingdom, LM.Get("regime_type_" + regime.type));
        yield return LM.Get("kov_culture") + "  " + CultureName(CultureService.GetRealmCulture(kingdom));
        if (kingdom.religion != null && !kingdom.religion.isRekt()) yield return LM.Get("kov_religion") + "  " + kingdom.religion.name;
        if (!LegacyInstitutionSystem.TryGet(kingdom, out string legacy)) yield break;
        yield return LegacyInstitutionSystem.Label(legacy).ColorString("#D9934A");
        yield return LegacyInstitutionSystem.Tooltip(kingdom, legacy);
    }

    // open 管本窗口的页怎么翻；竖屏时制度、科技、政体这几扇独立窗口也摆这一份(见 RealmNav)
    public static IEnumerable<RailNavItem> Directory(Kingdom kingdom, Action<string> open)
    {
        RailNavItem Page(string id, string icon) => new()
        {
            Id = id, Label = LM.Get(id), Icon = ShellArt.Icon(icon), Tip = RailNav.TipOf(id), Visible = true, Open = () => open(id)
        };
        RailNavItem Link(string id, string icon, UnityAction go, bool visible = true, string label = null) => new()
        {
            Id = id, Label = label ?? LM.Get(id), Icon = ShellArt.Icon(icon), Tip = RailNav.TipOf(id), Leaves = true, Open = go, Visible = visible
        };
        RailNavItem Throne()
        {
            (string label, string icon) = ThronePage.Label(kingdom);
            RailNavItem item = PageBits.Alarmed(Page(ThronePage.Id, icon), ThroneWarSystem.Of(kingdom) is { } contest ? ThroneWarSystem.Standing(contest).Count : 0);
            item.Label = LM.Get(label);
            item.Tip = RailNav.TipOf(label);
            item.Visible = ThronePage.Shown(kingdom);
            return item;
        }
        RailNavItem Estates()
        {
            RailNavItem item = PageBits.Alarmed(Page(EstatesPage.Id, "diet"), EstatesPage.Alarm(kingdom));
            item.Visible = EstatesPage.Shown(kingdom);
            return item;
        }
        RailNavItem Towns()
        {
            RailNavItem item = PageBits.Alarmed(Page(TownsPage.Id, "money_bag"), TownsPage.Alarm(kingdom));
            item.Visible = TownsPage.Shown(kingdom);
            return item;
        }
        Empire empire = kingdom.GetEmpire();
        bool inEmpire = empire?.CoreKingdom != null && !empire.isRekt() && !empire.IsArchived();
        return new[]
        {
            Page(Summary, "seal"),
            Link("kov_open_empire", "banners", () => empire.SelectAndInspect(), inEmpire, inEmpire ? empire.GetEmpireName() : ""),
            Page(Court, "palace"),
            Page(AudiencePage.Id, "hu"),
            // 继位次序、联姻与王朝(见 HeirLine)；西方王国争着王位的标红
            Throne(),
            // 国王与等级会议(见 EstatesSystem)：正开着会、联盟快起兵的标红
            Estates(),
            // 市镇、商盟、佣兵(见 Merchants)：有市求特许状、欠着佣兵的饷的标红
            Towns(),
            Page(Affairs, "governance"),
            Page(Schemes, "brush"),
            Page(Scales, "sentencing"),
            Link("kov_open_regime", "token", () => RegimeWindow.Open(kingdom)),
            Page(Law, "edict"),
            Link("empire_page_institutions", "bamboo", () => InstitutionWindow.Open(kingdom)),
            PageBits.Alarmed(Page(Military, "military"), TallLayout.On ? PageBits.WarCount(kingdom) : 0),
            Page(Claims, "title"),
            Link("diplomacy_window", "hu", () => DiplomacyWindow.Open(kingdom)),
            Link("market_window", "market", () => MarketWindow.Open(kingdom)),
            // 公司、商号(帝国成员看所在帝国的，见 CompanyWindow)
            Link("company_landscape_button", "factory", () => CompanyWindow.OpenRealm(kingdom), CompanySystem.RealmLine(CompanyRealm.Of(kingdom)) != null),
            Page(Annals, "tablet"),
            // 交给 AI 执政的：托付与历年决策
            Page(AiRule, "ai_mark"),
            Link("nation_wiki_open", "open_book", () => NationWikiWindow.Open(kingdom)),
            Link("empire_page_technology", "compass", () => TechWindow.Open(kingdom)),
            Link("kov_open_traits", "seal", () => KingdomTraitWindow.Open(kingdom)),
            // 原版统计只有原版界面有
            Link("kov_open_vanilla", "keys", () => KingdomWindowRedirectPatch.OpenVanilla(kingdom))
        };
    }

    // 身份：周室诸侯 / 帝国之主、帝国治下 / 朝贡国 / 封建附庸 / 独立。
    // 以前不看帝国：律令制的封国、藩王(国名同样带"国")在帝国里也显示"独立之国"(用户 2026-10-27 问"为什么迟迟不打燕国""他是独立国")
    private static string Standing(Kingdom kingdom)
    {
        // 傀儡排最前：伪满本身是帝国，以前只写"满洲国之主"，看不出是日本扶植的
        if (PuppetStateSystem.StandingLine(kingdom) is string puppet) return puppet;
        Empire sphere = ZhouEraSystem.SphereOf(kingdom);
        if (sphere != null) return string.Format(LM.Get("kov_standing_zhou"), sphere.GetEmpireName());
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.isRekt() && !empire.IsArchived())
            return string.Format(LM.Get(empire.CoreKingdom == kingdom ? "kov_standing_empire_core" : "kov_standing_empire_member"),
                empire.GetEmpireName());
        Empire suzerain = kingdom.HasTakenAlliance() ? kingdom.GetTakenAllianceEmpire() : null;
        if (suzerain != null && !suzerain.isRekt()) return string.Format(LM.Get("kov_standing_tributary"), suzerain.GetEmpireName());
        Kingdom metropole = ColonySystem.MetropoleOf(kingdom);
        if (Alive(metropole))
            return string.Format(LM.Get(ColonySystem.Of(kingdom)?.kind == ColonyState.Company ? "kov_standing_company" : "kov_standing_colony"),
                metropole.GetKingdomName());
        Kingdom lord = FeudalVassalService.GetOverlord(kingdom);
        if (Alive(lord)) return string.Format(LM.Get(WandererSystem.Federate(kingdom) != null ? "kov_standing_federate" : "kov_standing_vassal"), lord.GetKingdomName());
        return LM.Get("kov_standing_independent");
    }

    private static string CultureName(string culture)
    {
        if (string.IsNullOrWhiteSpace(culture)) return LM.Get("label_none");
        return OnomasticsRule.ALL_CULTURE_TRANSLATE.ContainsKey(culture) ? culture.GetCultureTranslate() : culture;
    }
}
