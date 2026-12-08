using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Prefabs;
using NeoModLoader.General.UI.Window;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Cell =EmpireCraft.Scripts.UI.Components.WideKit.Cell;
using Tone = EmpireCraft.Scripts.UI.Components.WideKit.ButtonTone;

namespace EmpireCraft.Scripts.UI.Windows;

// 公司窗口(用户 2026-11-25 "像素的建筑附上公司的名字可以点开查看经营业务""然后再写个财富榜""可股票和股市"；
// 2026-11-28 "现在公司能被清晰的被玩家看到吗""每个国家和城市有哪些公司""以及他们的份额""势力""资本主义的发展主要依赖于他们"，
// 看过参考稿 Tasks/ui-mockups/company-landscape.png 后"照这个做"；11-29 嫌"界面非常的简陋"，照稿重做观感)：卷册宽窗口——
//   · 左栏：「本国」卡(国名、政体与年份、公司几家、上市几家、国企/财阀/外资各占工业几成；商号的年代换成官办、行会、皇商)；
//     页签(图标 + 右侧计数)；
//   · 产业格局：四格主指标；行业卡两栏(卡头行业图标、集中程度与行情小标；叠色占比条 + 图例；头三家的表；外资占比的提醒)；
//   · 势力：四格主指标；财阀卡两栏(经济份额条、旗下、捐助、在朝、游说、大而不倒、旗下公司、拆分)；特许公司卡；皇商；外国资本表；国家资本；
//   · 城市：上面本国简图(各城按产值/官办占/商号数上色，点城；12-01 代替原来的各城表)，下面选中那座城整宽
//     (四格、叠色条、各家的表、在地图上看厂区、城市窗口)；
//   · 公司详情：主指标、概况(各项一行一行在 DrawCompanyFacts，按钮在 DrawCompanyActions)、份额、股价、经营业务、大事记；
//     特许公司另一套：治下各城、特许状、股东与分红、收归国有、董事会、股价；
//   · 公司名录(可只看某家财阀旗下)、财富榜、股市(特许公司标「特许」)。
// 古代(商号的年代)界面里叫"商号"、"官办"(见 CompanyRules.forms)。
// 帝国与不在帝国里的王国(独立王国、部落、附庸、殖民地、军阀)都有自己的商号、公司(见 CompanyRealm)；王国没有财阀、外资。
// 入口：国情窗口产业卡的「公司格局」(王国在文明制度窗口左栏)、厂区小窗口里的公司一行、地图上点公司的厂区、城市窗口的「工商」一行(只看)。
// 部件都在 WideKit 的「像素数据页」一段(描边小标、色点、图例、内嵌表、刻度条、凸起按钮)。
public class CompanyWindow : WideScrollWindow<CompanyWindow>
{
    private enum Page { Company, Realm, Rich, Stocks, Industry, Influence, Cities }

    private static int _pendingCompany = -1;
    private static long _pendingEmpire = -1L, _pendingKingdom = -1L;
    private static long _pendingCity = -1L;
    private static int _pendingPage = -1;

    private Page _page = Page.Industry;
    private int _companyId = -1;
    // 看的是哪个政权：帝国记帝国编号，不在帝国里的王国记王国编号
    private long _realmEmpire = -1L, _realmKingdom = -1L;
    private long _cityId = -1L;
    // 公司名录只看这家财阀旗下的(财阀卡的「旗下公司」；-1 = 全部)
    private long _groupFilter = -1L;
    private CompanyData _company;
    private CompanyRealm _realm;
    // 每次重画前取一遍(见 Prepare)：本国名下的全部公司(含特许公司)、不含特许公司的、各行业、有公司的城
    private List<CompanyData> _hosted = new();
    private List<CompanyData> _own = new();
    private List<Trade> _trades = new();
    private List<CityBook> _books = new();

    private static void Pend(CompanyRealm realm)
    {
        _pendingEmpire = realm?.Empire?.id ?? -1L;
        _pendingKingdom = realm != null && !realm.IsEmpire ? realm.Kingdom.id : -1L;
    }

    private void SetRealm(CompanyRealm realm)
    {
        _realmEmpire = realm?.Empire?.id ?? -1L;
        _realmKingdom = realm != null && !realm.IsEmpire ? realm.Kingdom.id : -1L;
        _realm = realm;
    }

    // 份额条的配色：头几家各一色(参考稿的金、青、橙、灰绿、紫)，余下的并作一段灰
    private static readonly string[] Palette = { "#D6AC4E", "#7FD8EA", "#E9A85B", "#A7B98A", "#B48CE0" };
    private const string Rest = "#5D6450";

    public static void Open(CompanyData company)
    {
        if (company == null) return;
        _pendingCompany = company.id;
        Pend(CompanySystem.HostOf(company));
        _pendingCity = -1L;
        _pendingPage = (int)Page.Company;
        ScrollWindow.showWindow(nameof(CompanyWindow));
    }

    // page：1 公司名录、2 财富榜、3 股市、4 产业格局、5 势力、6 城市
    public static void OpenRealm(Empire empire, int page = 4) => OpenRealm(CompanyRealm.Of(empire), page);

    // 不在帝国里的王国(在帝国里的按所在帝国)
    public static void OpenRealm(Kingdom kingdom, int page = 4) => OpenRealm(CompanyRealm.Of(kingdom), page);

    private static void OpenRealm(CompanyRealm realm, int page)
    {
        _pendingCompany = -1;
        Pend(realm);
        _pendingCity = -1L;
        _pendingPage = Mathf.Clamp(page, 1, 6);
        ScrollWindow.showWindow(nameof(CompanyWindow));
    }

    public static void OpenCity(City city)
    {
        if (city?.kingdom == null) return;
        _pendingCompany = -1;
        Pend(CompanyRealm.Of(city));
        _pendingCity = city.id;
        _pendingPage = (int)Page.Cities;
        ScrollWindow.showWindow(nameof(CompanyWindow));
    }

    protected override void OnOpen()
    {
        // 城市页的简图：打开时重新取样，不接着上回看的那一片
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
        if (_pendingPage < 0) return;
        _page = (Page)_pendingPage;
        _companyId = _pendingCompany;
        _realmEmpire = _pendingEmpire;
        _realmKingdom = _pendingKingdom;
        _cityId = _pendingCity;
        _groupFilter = -1L;
        _pendingPage = -1;
    }

    protected override void Prepare()
    {
        _company = CompanySystem.ById(_companyId);
        // 王国后来并进了帝国的，改看那个帝国
        _realm = _realmEmpire >= 0 ? CompanyRealm.Of(ModClass.EMPIRE_MANAGER?.get(_realmEmpire))
            : _realmKingdom >= 0 ? CompanyRealm.Of(World.world?.kingdoms?.get(_realmKingdom)) : null;
        if (_page == Page.Company && (_company == null || CompanySystem.HostOf(_company) == null)) _page = Page.Industry;
        _hosted = _realm == null ? new List<CompanyData>() : CompanySystem.All.Where(company => CompanySystem.HostOf(company) == _realm).ToList();
        _own = _hosted.Where(company => !CompanySystem.IsCharter(company)).ToList();
        _trades = Trades(_own);
        _books = _realm == null ? new List<CityBook>()
            : _realm.Cities.Select(BookOf).Where(book => book.firms.Count > 0).OrderByDescending(book => book.total).ToList();
    }

    private void Go(Page page)
    {
        _page = page;
        _groupFilter = -1L;
        Refresh(resetScroll: true);
    }

    private void Show(CompanyData company)
    {
        if (company == null) return;
        _companyId = company.id;
        if (CompanySystem.HostOf(company) is { } realm) SetRealm(realm);
        Go(Page.Company);
    }

    private void ShowRealm(CompanyRealm realm, Page page = Page.Industry)
    {
        if (realm == null) return;
        SetRealm(realm);
        Go(page);
    }

    // 公司名录只看一家财阀旗下的
    private void ShowGroup(long clanId)
    {
        _page = Page.Realm;
        _groupFilter = clanId;
        Refresh(resetScroll: true);
    }

    #region 取数与叫法

    private static string Money(float value) => UIHelper.ShortCount((long)Mathf.Round(value));

    private static string Pct(float share) => Mathf.RoundToInt(share * 100f) + "%";

    private static string Unit(string key, int count) => string.Format(LM.Get(key), count);

    private static Sprite Icon(params string[] paths) => UIHelper.FirstSprite(paths);

    private static Sprite CharterIcon => Icon("ui/icons/factories/charter", "ui/icons/iconShip");

    // 公司窗口的图标都由 Tools/IconForge/company_forge.py 生成(ui/icons/company/*)：页签、企业形态、性质、东家与钱
    private static Sprite CoIcon(string name) => Icon("ui/icons/company/" + name);

    // 企业形态小图：商号招牌、公司厂房、有限公司股票、集团楼群；官办、国企用官印，特许公司用汽船(编辑器自定的形态按公司算)
    private static Sprite FormIcon(CompanyData company) => CompanySystem.IsCharter(company) ? CoIcon("tag_charter")
        : company.state ? CoIcon("tag_state") : FormIcon(CompanyRules.FormOf(company));

    private static Sprite FormIcon(CompanyForm form) => Icon("ui/icons/company/form_" + (form?.id ?? "firm"), "ui/icons/company/form_firm");

    private static Sprite CompanyIcon(CompanyData company) => CompanySystem.IsCharter(company) ? CharterIcon
        : FactoryWindow.IconOf(company.sector) ?? Icon("ui/icons/citydev/factory");

    private static string TradeName(CompanyData company) => CompanyNaming.SectorName(company.sector);

    // 古代(商号的年代)换个叫法：有"键_shop"的用它
    private bool ShopEra => _realm != null && CompanySystem.RealmForm(_realm).guild;

    private string Word(string key)
    {
        if (!ShopEra) return LM.Get(key);
        string shop = LM.Get(key + "_shop");
        return string.IsNullOrEmpty(shop) || shop == key + "_shop" ? LM.Get(key) : shop;
    }

    // 性质小标：特许、官办/国企、外资、财阀、皇商、商号/私企
    private static (string text, string hex) Tag(CompanyData company)
    {
        if (CompanySystem.IsCharter(company)) return (LM.Get("company_tag_charter"), WideKit.Gold);
        bool shop = CompanyRules.FormOf(company).guild;
        if (company.state) return (LM.Get(shop ? "company_tag_state_shop" : "company_tag_state"), WideKit.Cyan);
        if (company.foreign_empire_id >= 0) return (LM.Get("company_tag_foreign"), WideKit.Orange);
        if (company.group_clan_id >= 0) return (LM.Get("company_tag_group"), WideKit.Gold);
        if (CompanySystem.Licensed(company)) return (LM.Get("company_tag_licensed"), WideKit.Gold);
        return (LM.Get(shop ? "company_tag_shop" : "company_tag_private"), WideKit.Soft);
    }

    // 一列性质小标该给多宽(按这几家里最长的那个)
    private static float TagColumn(IEnumerable<CompanyData> companies) =>
        Mathf.Max(20f, companies.Select(company => WideKit.TagWidth(Tag(company).text)).DefaultIfEmpty(0f).Max());

    private ConglomerateData HouseOf(CompanyData company) =>
        company.group_clan_id < 0 || _realm == null ? null : _realm.Conglomerates.FirstOrDefault(house => house.clan_id == company.group_clan_id);

    // 公司名(财阀旗下的写"公司 · 集团名")
    private string FirmName(CompanyData company) =>
        HouseOf(company) is { } house ? $"{company.short_name} · {house.name}" : company.short_name;

    private static List<CompanyData> Own(CompanyRealm realm) =>
        CompanySystem.All.Where(company => !CompanySystem.IsCharter(company) && CompanySystem.HostOf(company) == realm).ToList();

    // 本国工业(按厂的档次)里这一类公司占几成
    private float ShareOf(Func<CompanyData, bool> pick)
    {
        int total = _own.Sum(company => company.scale);
        return total <= 0 ? 0f : _own.Where(pick).Sum(company => company.scale) / (float)total;
    }

    private int ListedCount => _hosted.Count(company => company.listed);

    private int GuildCount => _trades.Count(trade => CompanySystem.HasGuild(_realm, trade.sector));

    // 谁说了算：财阀旗下的并作一家，外资按控股国并
    private static long Controller(CompanyData company) =>
        company.group_clan_id >= 0 ? company.group_clan_id + 1_000_000_000L
        : company.foreign_empire_id >= 0 ? -company.foreign_empire_id - 2L : -1_000_000_000L - company.id;

    private sealed class Trade
    {
        public string sector;
        public List<CompanyData> firms;
        public int total;
        public float value;
    }

    private static List<Trade> Trades(IEnumerable<CompanyData> own) => own.GroupBy(company => company.sector)
        .Select(group => new Trade
        {
            sector = group.Key, firms = group.OrderByDescending(company => company.scale).ToList(),
            total = group.Sum(company => company.scale), value = group.Sum(company => company.value)
        })
        .Where(trade => trade.total > 0).OrderByDescending(trade => trade.total).ToList();

    // 一家公司在一座城里的产业：产值、几片厂区、用工，以及产值最大的那片
    private sealed class Holding
    {
        public float value;
        public int sites, jobs;
        public FactorySite biggest;
        public float biggestValue;
    }

    private sealed class CityBook
    {
        public City city;
        public float total;
        public FactorySite biggest;
        public float biggestValue;
        public readonly Dictionary<CompanyData, Holding> firms = new();
    }

    private static CityBook BookOf(City city)
    {
        var book = new CityBook { city = city };
        foreach (FactorySite site in FactorySystem.InCity(city))
        {
            CompanyData company = CompanySystem.Of(site);
            float value = site.units.Sum(FactorySystem.ValueOf);
            book.total += value;
            if (book.biggest == null || value > book.biggestValue)
            {
                book.biggest = site;
                book.biggestValue = value;
            }
            if (company == null) continue;
            if (!book.firms.TryGetValue(company, out Holding held)) book.firms[company] = held = new Holding();
            held.value += value;
            held.sites++;
            held.jobs += site.units.Sum(FactorySystem.JobsOf);
            if (held.biggest == null || value > held.biggestValue)
            {
                held.biggest = site;
                held.biggestValue = value;
            }
        }
        return book;
    }

    // 叠色条与图例：头 named 家各一色，余下的并作"其余 N 家"
    private static (List<(float share, string hex)> parts, List<(string hex, string text)> legend) Split(IList<(string name, float share)> ranked,
        int named)
    {
        var parts = new List<(float share, string hex)>();
        var legend = new List<(string hex, string text)>();
        for (int i = 0; i < Mathf.Min(named, ranked.Count); i++)
        {
            parts.Add((ranked[i].share, Palette[i % Palette.Length]));
            legend.Add((Palette[i % Palette.Length], $"{ranked[i].name} {Pct(ranked[i].share)}"));
        }
        if (ranked.Count > named)
        {
            float rest = ranked.Skip(named).Sum(item => item.share);
            parts.Add((rest, Rest));
            legend.Add((Rest, string.Format(LM.Get("company_legend_rest"), ranked.Count - named, Pct(rest))));
        }
        return (parts, legend);
    }

    private void Toast(string error)
    {
        if (error != null) WorldTip.showNow(LM.Get(error), false, "top", 3f);
        Refresh();
    }

    private static void Locate(FactorySite site)
    {
        if (site == null || World.world == null || MoveCamera.instance == null) return;
        (int x0, int y0, int side) = FactorySystem.Footprint(site);
        WorldTile tile = World.world.GetTile(x0 + side / 2, y0 + side / 2) ?? World.world.GetTile(site.x, site.y);
        if (tile == null) return;
        ScrollWindow.hideAllEvent();
        MoveCamera.instance.focusOn(tile.posV3);
    }

    private static void Locate(City city)
    {
        WorldTile tile = city?.getTile();
        if (tile == null || MoveCamera.instance == null) return;
        ScrollWindow.hideAllEvent();
        MoveCamera.instance.focusOn(tile.posV3);
    }

    private static void OpenCityWindow(City city)
    {
        if (city?.data == null || city.isRekt()) return;
        SelectedMetas.selected_city = city;
        ScrollWindow.showWindow("city");
    }

    #endregion

    // ───────── 左栏 ─────────
    protected override void DrawRail(AutoVertLayoutGroup rail)
    {
        DrawRealmCard(rail);
        DrawRailTabs(rail);
    }

    private string RegimeLine()
    {
        Regime regime = _realm?.Core?.GetRegime();
        string name = regime == null ? "" : CompositeEmpireService.GetRegimeName(regime.type);
        return string.Format(LM.Get("company_rail_year"), name, Date.getCurrentYear());
    }

    // 「本国」卡：国名、政体与年份，下面一小张表
    private void DrawRealmCard(AutoVertLayoutGroup rail)
    {
        Sprite icon = _realm == null ? CoIcon("page_rich") : FormIcon(CompanySystem.RealmForm(_realm));
        if (_realm == null)
        {
            var world = rail.AddRailIdentity(icon, Word("company_window"), LM.Get("company_window_world"));
            world.BeginInset(UIHelper.RailWidth, 8f).AddLedgerPair(0, LM.Get("company_kpi_count"),
                Unit("company_unit_firms", CompanySystem.All.Count));
            return;
        }
        var card = rail.AddRailIdentity(icon, LM.Get("company_rail_realm"), _realm.Name, RegimeLine());
        var table = card.BeginInset(UIHelper.RailWidth, 8f);
        int row = 0;
        table.AddLedgerPair(row++, Word("company_kpi_count"), Unit("company_unit_firms", _own.Count));
        if (ShopEra)
        {
            table.AddLedgerPair(row++, Word("company_kpi_state"), Pct(ShareOf(company => company.state)), WideKit.Cyan);
            table.AddLedgerPair(row++, LM.Get("company_kpi_guilds"), Unit("company_unit_count", GuildCount));
            table.AddLedgerPair(row, LM.Get("company_kpi_licensed"), Unit("company_unit_firms", _own.Count(CompanySystem.Licensed)), WideKit.Gold);
            return;
        }
        table.AddLedgerPair(row++, LM.Get("company_kpi_listed"), Unit("company_unit_firms", ListedCount));
        table.AddLedgerPair(row++, Word("company_kpi_state"), Pct(ShareOf(company => company.state)), WideKit.Cyan);
        if (!_realm.IsEmpire) return;
        table.AddLedgerPair(row++, LM.Get("company_kpi_group"), Pct(ShareOf(company => company.group_clan_id >= 0)), WideKit.Gold);
        table.AddLedgerPair(row, LM.Get("company_kpi_foreign"), Pct(ShareOf(company => company.foreign_empire_id >= 0)), WideKit.Orange);
    }

    // 页签：图标 + 名称 + 右侧计数
    private void DrawRailTabs(AutoVertLayoutGroup rail)
    {
        var tabs = rail.BeginRailTabs();
        if (_company != null)
            tabs.AddRailTab(CompanyIcon(_company), _company.short_name, Tag(_company).text, _page == Page.Company, () => Go(Page.Company));
        bool realm = _realm != null;
        tabs.AddRailTab(CoIcon("page_landscape"), LM.Get("company_page_landscape"),
            realm ? Unit("company_unit_trades", _trades.Count) : null, _page == Page.Industry, () => Go(Page.Industry));
        tabs.AddRailTab(CoIcon("page_influence"), LM.Get("company_page_influence"), null, _page == Page.Influence,
            () => Go(Page.Influence));
        tabs.AddRailTab(CoIcon("page_cities"), LM.Get("company_page_cities"), realm ? Unit("company_unit_cities", _books.Count) : null,
            _page == Page.Cities, () => Go(Page.Cities));
        tabs.AddRailTab(CoIcon("page_registry"), Word("company_page_directory"), realm ? Unit("company_unit_firms", _hosted.Count) : null,
            _page == Page.Realm, () => Go(Page.Realm));
        tabs.AddRailTab(CoIcon("page_rich"), LM.Get("company_page_rich"), null, _page == Page.Rich,
            () => Go(Page.Rich));
        tabs.AddRailTab(CoIcon("page_stocks"), LM.Get("company_page_stocks"),
            realm ? Unit("company_unit_stocks", ListedCount) : null, _page == Page.Stocks, () => Go(Page.Stocks));
    }

    protected override void DrawPage(AutoVertLayoutGroup page)
    {
        switch (_page)
        {
            case Page.Company:
                if (CompanySystem.IsCharter(_company)) DrawCharter(page);
                else DrawCompany(page);
                break;
            case Page.Realm:
                DrawRealm(page);
                break;
            case Page.Rich:
                DrawRich(page);
                break;
            case Page.Stocks:
                DrawStocks(page);
                break;
            case Page.Influence:
                DrawInfluence(page);
                break;
            case Page.Cities:
                DrawCities(page);
                break;
            default:
                DrawIndustry(page);
                break;
        }
    }

    private bool NoRealm(AutoVertLayoutGroup page, string title)
    {
        if (_realm != null) return false;
        page.AddPageTitle(PageWidth, title);
        page.AddEmptyCard(PageWidth, "company_none", LM.Get("company_none_hint"));
        return true;
    }

    // 页底的灰字说明
    private static void Footnote(AutoVertLayoutGroup page, string text) => page.AddParagraph(PageWidth, "· " + text, 6, WideKit.Muted);

    // ───────── 产业格局 ─────────
    private void DrawIndustry(AutoVertLayoutGroup page)
    {
        if (NoRealm(page, LM.Get("company_page_landscape"))) return;
        page.AddPageTitle(PageWidth, LM.Get("company_page_landscape"), Word("company_landscape_sub"));
        if (_own.Count == 0)
        {
            page.AddEmptyCard(PageWidth, "company_none", LM.Get("company_none_hint"));
            return;
        }
        DrawIndustryKpis(page);
        page.AddCardGrid(PageWidth, _trades.Take(12).ToList(), 2, DrawTradeCard);
        if (_trades.Count > 12) page.AddParagraph(PageWidth, string.Format(LM.Get("company_more_trades"), _trades.Count - 12), 6, WideKit.Muted);
        Footnote(page, LM.Get("company_landscape_hint"));
    }

    private void DrawIndustryKpis(AutoVertLayoutGroup page)
    {
        int total = _own.Sum(company => company.scale);
        float top5 = total <= 0 ? 0f : _own.OrderByDescending(company => company.scale).Take(5).Sum(company => company.scale) / (float)total;
        (string, string, string) output = (Word("company_kpi_output"), Money(_own.Sum(company => company.value)), WideKit.Gold);
        (string, string, string) head = (LM.Get("company_kpi_top5"), Pct(top5), WideKit.Orange);
        (string, string, string) state = (Word("company_kpi_state"), Pct(ShareOf(company => company.state)), WideKit.Cyan);
        if (ShopEra)
        {
            int guilds = GuildCount;
            page.AddKpiCards(PageWidth, 0, output, head,
                (LM.Get("company_kpi_guild_trades"), Unit("company_unit_count", guilds), guilds > 0 ? WideKit.Orange : WideKit.Value), state);
            return;
        }
        int gouging = _trades.Count(trade => !CompanySystem.HasGuild(_realm, trade.sector) && CompanySystem.Markup(_realm, trade.sector) >= 0.05f);
        page.AddKpiCards(PageWidth, 0, output, head,
            (LM.Get("company_kpi_gouging"), Unit("company_unit_count", gouging), gouging > 0 ? WideKit.Red : WideKit.Value),
            _realm.IsEmpire ? (LM.Get("company_kpi_foreign_short"), Pct(ShareOf(company => company.foreign_empire_id >= 0)), WideKit.Orange) : state);
    }

    // 一个行业一张卡：卡头小标、叠色条、图例、头三家、外资提醒
    private void DrawTradeCard(AutoHoriLayoutGroup row, float width, Trade trade)
    {
        const int named = 3;
        var card = row.BeginPanel(width);
        card.AddCardHead(width, FactoryWindow.IconOf(trade.sector), CompanyNaming.SectorName(trade.sector), WideKit.Gold, null,
            TradeChips(trade).ToArray());
        var ranked = trade.firms.Select(company => (company.short_name, company.scale / (float)trade.total)).ToList();
        (List<(float share, string hex)> parts, List<(string hex, string text)> legend) = Split(ranked, named);
        card.AddSegmentBar(width, parts);
        card.AddLegend(width, legend);
        var table = card.BeginInset(width);
        List<CompanyData> top = trade.firms.Take(named).ToList();
        float tagWidth = TagColumn(top);
        for (int i = 0; i < top.Count; i++)
        {
            CompanyData target = top[i];
            (string text, string hex) tag = Tag(target);
            table.AddLedgerRow(i, Palette[i], FormIcon(target), FirmName(target), WideKit.Value, false, () => Show(target),
                Cell.Tag(tag.text, tag.hex, tagWidth), Cell.Text(Pct(target.scale / (float)trade.total), WideKit.Value, 22f));
        }
        if (ForeignNote(trade) is { } note) card.AddParagraph(width, note, 6, WideKit.Orange);
    }

    // 卡头小标：集中程度(外资过半、国企为主、独占、寡头、竞争) + 行情(行会定价、抬价、价格战、皇商)
    private List<(string text, string hex)> TradeChips(Trade trade)
    {
        var chips = new List<(string text, string hex)>();
        float stateShare = trade.firms.Where(company => company.state).Sum(company => company.scale) / (float)trade.total;
        float foreignShare = trade.firms.Where(company => company.foreign_empire_id >= 0).Sum(company => company.scale) / (float)trade.total;
        IGrouping<long, CompanyData> lead = trade.firms.Where(company => !company.state).GroupBy(Controller)
            .OrderByDescending(group => group.Sum(company => company.scale)).FirstOrDefault();
        float top = lead == null ? 0f : lead.Sum(company => company.scale) / (float)trade.total;
        if (foreignShare >= 0.5f) chips.Add((LM.Get("company_chip_foreign_led"), WideKit.Orange));
        else if (stateShare >= 0.5f) chips.Add((Word("company_chip_state_led"), WideKit.Cyan));
        else if (top >= CompanyRules.Numbers.gouge_from) chips.Add((LM.Get("company_chip_monopoly"), WideKit.Red));
        else if (trade.firms.Count >= 2 && (trade.firms[0].scale + trade.firms[1].scale) / (float)trade.total >= 0.6f)
            chips.Add((LM.Get("company_chip_oligopoly"), WideKit.Orange));
        else chips.Add((LM.Get("company_chip_competitive"), WideKit.Green));
        float gouge = CompanySystem.Markup(_realm, trade.sector);
        if (CompanySystem.HasGuild(_realm, trade.sector))
            chips.Add((string.Format(LM.Get("company_chip_guild"), Pct(CompanyRules.Guild.guild_markup)), WideKit.Gold));
        else if (gouge >= 0.05f) chips.Add((string.Format(LM.Get("company_chip_gouging"), Pct(gouge)), WideKit.Red));
        else if (gouge < 0f) chips.Add((string.Format(LM.Get("company_chip_price_war"), Pct(-gouge)), WideKit.Cyan));
        else if (trade.firms.Any(CompanySystem.Licensed)) chips.Add((LM.Get("company_tag_licensed"), WideKit.Gold));
        // 打仗时军工行业接官府订单(见 CompanySystem.WarOrders)
        float orders = trade.firms.Sum(company => company.war_orders);
        if (orders > 0f) chips.Add((string.Format(LM.Get("company_chip_war_orders"), Money(orders)), WideKit.Red));
        return chips;
    }

    // 外国握着这一行几成：关键行业外资过半另说
    private static string ForeignNote(Trade trade)
    {
        var holders = trade.firms.Where(company => company.foreign_empire_id >= 0 && CompanySystem.ForeignOwner(company) != null)
            .GroupBy(company => company.foreign_empire_id)
            .Select(group => (empire: CompanySystem.ForeignOwner(group.First()), share: group.Sum(company => company.scale) / (float)trade.total))
            .OrderByDescending(item => item.share).ToList();
        if (holders.Count == 0) return null;
        (Empire empire, float share) = holders[0];
        string sector = CompanyNaming.SectorName(trade.sector);
        if (CompanySystem.Strategic.Contains(trade.sector) && holders.Sum(item => item.share) >= 0.5f)
            return string.Format(LM.Get("company_trade_foreign_majority"), empire.GetEmpireFullName(), sector, Pct(share));
        return share >= 0.15f ? string.Format(LM.Get("company_trade_foreign_hold"), empire.GetEmpireFullName(), sector, Pct(share)) : null;
    }

    // ───────── 势力 ─────────
    private void DrawInfluence(AutoVertLayoutGroup page)
    {
        if (NoRealm(page, LM.Get("company_page_influence"))) return;
        page.AddPageTitle(PageWidth, LM.Get("company_page_influence"), Word("company_influence_sub"));
        DrawInfluenceKpis(page);
        bool any = false;
        List<ConglomerateData> houses = _realm.Conglomerates.OrderByDescending(item => item.share).ToList();
        if (houses.Count > 0)
        {
            any = true;
            page.AddCardGrid(PageWidth, houses, 2, (row, width, house) => DrawHouseCard(row, width, house, house == houses[0]));
        }
        foreach (CompanyData charter in _hosted.Where(CompanySystem.IsCharter))
            any |= DrawCharterCard(page, charter);
        any |= DrawLicensedCard(page);
        any |= DrawForeignCard(page);
        any |= DrawStateCapitalCard(page);
        if (!any) page.AddEmptyCard(PageWidth, "company_influence_none", Word("company_influence_none_hint"));
    }

    private void DrawInfluenceKpis(AutoVertLayoutGroup page)
    {
        (string, string, string) state = (Word("company_kpi_state"), Pct(ShareOf(company => company.state)), WideKit.Cyan);
        int charters = _hosted.Count(CompanySystem.IsCharter);
        (string, string, string) charter = (LM.Get("company_kpi_charters"), Unit("company_unit_firms", charters), WideKit.Gold);
        if (ShopEra)
        {
            page.AddKpiCards(PageWidth, 0,
                (LM.Get("company_kpi_licensed"), Unit("company_unit_firms", _own.Count(CompanySystem.Licensed)), WideKit.Gold), state,
                (LM.Get("company_kpi_guilds"), Unit("company_unit_count", GuildCount), WideKit.Value), charter);
            return;
        }
        if (!_realm.IsEmpire)
        {
            page.AddKpiCards(PageWidth, -1, state,
                (LM.Get("company_kpi_stakes"), Unit("company_unit_firms", _own.Count(company => !company.state && company.state_share > 0f)), WideKit.Cyan),
                charter, (LM.Get("company_kpi_listed"), Unit("company_unit_firms", ListedCount), WideKit.Value));
            return;
        }
        float donated = _realm.Conglomerates.Where(house => !string.IsNullOrEmpty(house.party_id))
            .Sum(house => house.share * CompanyRules.Houses.donation_scale);
        page.AddKpiCards(PageWidth, -1,
            (LM.Get("company_kpi_houses"), Pct(_realm.Conglomerates.Sum(house => house.share)), WideKit.Gold),
            (LM.Get("company_kpi_foreign"), Pct(ShareOf(company => company.foreign_empire_id >= 0)), WideKit.Orange), state,
            (LM.Get("company_kpi_donations"), Money(donated), WideKit.Gold));
    }

    // 游说(见 ConglomerateSystem.Lobby)：垄断越重，冲着财阀来的议题越提不上议程，合财阀意的越急
    private static string LobbyLine(Empire empire)
    {
        float weight = ConglomerateSystem.Monopoly(empire) * (ConglomerateSystem.InOffice(empire) ? 1.5f : 1f);
        if (weight <= 0f) return LM.Get("company_house_lobby_none");
        return string.Format(LM.Get("company_house_lobby_line"), Pct(Mathf.Min(0.6f, weight * 1.2f)), Pct(weight));
    }

    // 财阀卡：经济份额条(五成一道刻度)、旗下、捐助、在朝、游说；大而不倒、旗下公司、拆分
    private void DrawHouseCard(AutoHoriLayoutGroup row, float width, ConglomerateData house, bool lead)
    {
        Empire empire = _realm.Empire;
        List<CompanyData> held = CompanySystem.GroupCompanies(empire, house.clan_id);
        var card = row.BeginPanel(width, lead);
        card.AddCardHead(width, CoIcon("tag_group"), house.name);
        card.AddGaugeRow(width, LM.Get("company_house_share"), house.share, WideKit.Gold, Pct(house.share), WideKit.Gold, 34f, 22f, 0.5f);
        var table = card.BeginInset(width);
        const float label = 18f;
        int line = 0;
        string trades = string.Join("、", held.GroupBy(company => company.sector).OrderByDescending(group => group.Sum(company => company.scale))
            .Take(3).Select(group => CompanyNaming.SectorName(group.Key)));
        table.AddLedgerPair(line++, LM.Get("company_house_holdings"), string.Format(LM.Get("company_house_holdings_line"), held.Count, trades),
            WideKit.Value, label);
        FixedFaction party = PartySystem.GetParties(empire)?.FirstOrDefault(item => item != null && item.GetID() == house.party_id);
        table.AddLedgerPair(line++, LM.Get("company_house_donate"), party == null ? LM.Get("company_house_donate_none")
            : string.Format(LM.Get("company_house_donate_line"), party.Name, Money(house.share * CompanyRules.Houses.donation_scale)),
            party == null ? WideKit.Muted : WideKit.Value, label);
        // 政府首脑按人认(纯净地图下多半没有实体，看族谱上的宗族)
        PersonView head = ParliamentSystem.GetHeadOfGovernmentPerson(empire);
        bool office = head.Exists && FactionPeople.ClanOf(head)?.id == house.clan_id;
        table.AddLedgerPair(line++, LM.Get("company_house_office"), office ? string.Format(LM.Get("company_house_office_line"), head.Name)
            : LM.Get("company_house_office_none"), office ? WideKit.Orange : WideKit.Muted, label);
        table.AddLedgerPair(line, LM.Get("company_house_lobby_short"), LobbyLine(empire), WideKit.Cyan, label);
        var buttons = card.BeginButtonStrip(width);
        if (house.share >= ConglomerateSystem.BailoutShare)
        {
            var tag = buttons.AddTag(LM.Get("company_house_too_big"), WideKit.Red, 12f);
            UIHelper.AttachTextTooltip(tag.gameObject, "company_house_too_big", LM.Get("company_house_too_big"), LM.Get("company_house_too_big_hint"));
        }
        long clan = house.clan_id;
        buttons.AddPixelButton(LM.Get("company_house_firms_button"), Tone.Plain, () => ShowGroup(clan));
        if (ConglomerateSystem.Largest(empire) == house)
            buttons.AddPixelButton(LM.Get("company_house_break_short"), Tone.Red, () =>
            {
                ConglomerateSystem.Break(empire);
                Refresh();
            }, ConglomerateSystem.CanBreak(empire));
    }

    private static int People(Kingdom colony) => colony.cities.Where(city => city?.data != null && !city.isRekt())
        .Sum(city => city.getPopulationPeople());

    private static (string text, string hex)[] CharterChips(CompanyData company)
    {
        var chips = new List<(string text, string hex)> { (LM.Get("company_tag_charter"), WideKit.Gold) };
        if (company.listed)
        {
            float change = StockMarketSystem.Change(company.prices);
            chips.Add((string.Format(LM.Get("company_charter_price"), company.price.ToString("0.0")) + " " + StockMarketSystem.ChangeText(change),
                change >= 0f ? WideKit.Green : WideKit.Red));
        }
        return chips.ToArray();
    }

    // 特许公司卡(势力页)：左边治下、总督、分红，右边离收归国有的门槛、特许状剩几年，续、撤、公司详情
    private bool DrawCharterCard(AutoVertLayoutGroup page, CompanyData company)
    {
        Kingdom colony = CompanySystem.CharterColony(company);
        if (colony == null) return false;
        var card = page.BeginPanel(PageWidth);
        card.AddCardHead(PageWidth, CharterIcon, company.name, WideKit.Gold, null, CharterChips(company));
        float inner = PageWidth - 12f;
        float left = Mathf.Floor((inner - UIHelper.CardGap) * 0.52f), right = inner - UIHelper.CardGap - left;
        var columns = card.BeginColumns(inner);
        var info = columns.BeginColumn(left).BeginInset(left + 12f);
        const float label = 24f;
        int line = 0;
        info.AddLedgerPair(line++, LM.Get("company_charter_rule"), string.Format(LM.Get("company_charter_rule_line"), colony.cities.Count,
            UIHelper.ShortCount(People(colony)), UIHelper.ShortCount(CompanySystem.CharterTroops(company))), WideKit.Value, label);
        // 总督(殖民地之主)按人认(君主改纯数据后多半没有实体，见 KingdomRulers)
        if (colony.RulerPerson() is { Exists: true } governor)
            info.AddLedgerPair(line++, LM.Get("company_charter_governor"), governor.Name, WideKit.Value, label);
        info.AddLedgerPair(line, LM.Get("company_charter_dividend"), string.Format(LM.Get("company_charter_dividend_line"), Money(company.profit),
            Pct(company.state_share)), WideKit.Gold, label);
        var side = columns.BeginColumn(right);
        DrawCharterGauges(side, right + 12f, company, colony);
        int id = company.id;
        var buttons = side.BeginButtonStrip(right + 12f);
        buttons.AddPixelButton(LM.Get("company_charter_renew"), Tone.Plain, () => Toast(CompanySystem.RenewCharter(CompanySystem.ById(id))));
        buttons.AddPixelButton(LM.Get("company_charter_revoke"), Tone.Red, () => Toast(CompanySystem.RevokeCharter(CompanySystem.ById(id))));
        buttons.AddPixelButton(LM.Get("company_charter_open"), Tone.Gold, () => Show(CompanySystem.ById(id)));
        return true;
    }

    // 收归国有的门槛(城数)与特许状剩几年两道条
    private static void DrawCharterGauges(AutoVertLayoutGroup parent, float cardWidth, CompanyData company, Kingdom colony)
    {
        int cities = colony.cities.Count, limit = Mathf.Max(1, CompanySystem.NationalizeCities);
        parent.AddParagraph(cardWidth, string.Format(LM.Get("company_charter_threshold"), limit), 6, WideKit.Muted);
        parent.AddGaugeRow(cardWidth, LM.Get("company_col_city"), cities / (float)limit, WideKit.Orange, $"{cities}/{limit}", WideKit.Value, 14f, 26f);
        float left = CompanySystem.CharterYearsLeft(colony);
        parent.AddParagraph(cardWidth, LM.Get("company_charter_left_label"), 6, WideKit.Muted);
        parent.AddGaugeRow(cardWidth, LM.Get("company_unit_year_short"), left / Mathf.Max(1f, CompanyRules.Charter.years), WideKit.Cyan,
            string.Format(LM.Get("company_years"), Mathf.CeilToInt(left)), WideKit.Value, 14f, 26f);
    }

    // 皇商(商号的年代)：名号、行业、本行份额、特许还剩几年
    private bool DrawLicensedCard(AutoVertLayoutGroup page)
    {
        List<CompanyData> licensed = _own.Where(CompanySystem.Licensed).OrderByDescending(company => company.scale).ToList();
        if (licensed.Count == 0) return false;
        var card = page.BeginPanel(PageWidth);
        card.AddCardHead(PageWidth, CoIcon("tag_licensed"), LM.Get("company_card_licensed"));
        var table = card.BeginInset(PageWidth);
        table.AddLedgerHeader(LM.Get("company_col_name"), Cell.Text(LM.Get("company_col_trade"), null, 46f),
            Cell.Text(LM.Get("company_col_trade_share"), null, 40f), Cell.Text(LM.Get("company_col_license_left"), null, 44f));
        for (int i = 0; i < licensed.Count; i++)
        {
            CompanyData target = licensed[i];
            int trade = _own.Where(other => other.sector == target.sector).Sum(other => other.scale);
            float left = Mathf.Max(0f, CompanyRules.Guild.license_years - Date.getYearsSince(target.licensed_at));
            table.AddLedgerRow(i, WideKit.Gold, FormIcon(target), target.short_name, WideKit.Value, false, () => Show(target),
                Cell.Text(TradeName(target), WideKit.Soft, 46f), Cell.Text(Pct(trade <= 0 ? 0f : target.scale / (float)trade), WideKit.Value, 40f),
                Cell.Text(string.Format(LM.Get("company_years"), Mathf.CeilToInt(left)), WideKit.Gold, 44f));
        }
        card.AddParagraph(PageWidth, LM.Get("company_licensed_hint"), 6, WideKit.Muted);
        return true;
    }

    // 某国在本国各关键行业里各控几成："造船 52%、钢铁 21%"
    private string ForeignSectors(long empireId) => string.Join("、", _trades.Where(trade => CompanySystem.Strategic.Contains(trade.sector))
        .Select(trade => (trade.sector, share: trade.firms.Where(company => company.foreign_empire_id == empireId).Sum(company => company.scale) /
                                               (float)trade.total))
        .Where(item => item.share > 0f).OrderByDescending(item => item.share).Take(3)
        .Select(item => $"{CompanyNaming.SectorName(item.sector)} {Pct(item.share)}"));

    // 外国资本：各国在本国关键行业里控着几成(三成受其牵制、六成命脉操于其手)
    private bool DrawForeignCard(AutoVertLayoutGroup page)
    {
        Dictionary<long, float> control = _realm.ForeignControl;
        if (control == null || control.Count == 0) return false;
        var rows = control.OrderByDescending(pair => pair.Value).Select(pair => (empire: ModClass.EMPIRE_MANAGER?.get(pair.Key), share: pair.Value))
            .Where(item => item.empire?.data != null).ToList();
        if (rows.Count == 0) return false;
        var card = page.BeginPanel(PageWidth);
        card.AddCardHead(PageWidth, CoIcon("tag_foreign"), LM.Get("company_card_foreign"));
        var table = card.BeginInset(PageWidth);
        const float bar = 100f, share = 24f;
        table.AddLedgerHeader(LM.Get("company_col_country"), Cell.Text(LM.Get("company_col_strategic_hold"), null, bar, TextAnchor.MiddleLeft),
            Cell.Text(LM.Get("company_col_share_short"), null, share));
        for (int i = 0; i < rows.Count; i++)
        {
            (Empire foreign, float value) = rows[i];
            string sectors = ForeignSectors(foreign.id);
            string name = foreign.GetEmpireFullName() + (sectors.Length > 0 ? (" · " + sectors).ColorString(WideKit.Muted) : "");
            table.AddLedgerRow(i, null, null, name, WideKit.Value, false, null,
                Cell.Bar(value, WideKit.Orange, bar, CompanySystem.InfluenceAt, CompanySystem.ControlAt),
                Cell.Text(Pct(value), value >= CompanySystem.InfluenceAt ? WideKit.Red : WideKit.Orange, share));
        }
        (Empire top, float most) = rows[0];
        if (most >= CompanySystem.ControlAt)
            card.AddParagraph(PageWidth, string.Format(LM.Get("company_foreign_master_note"), top.GetEmpireFullName(), Pct(most)), 6, WideKit.Red);
        else if (most >= CompanySystem.InfluenceAt)
            card.AddParagraph(PageWidth, string.Format(LM.Get("company_foreign_beholden_note"), top.GetEmpireFullName(), Pct(most),
                CompanySystem.BeholdenOpinion), 6, WideKit.Red);
        card.AddParagraph(PageWidth, string.Format(LM.Get("company_foreign_marks"), Pct(CompanySystem.InfluenceAt), Pct(CompanySystem.ControlAt)),
            6, WideKit.Muted);
        return true;
    }

    // 国家资本：国企、官办占工业几成，国库入了股的；下面列出来可点
    private bool DrawStateCapitalCard(AutoVertLayoutGroup page)
    {
        List<CompanyData> stateFirms = _own.Where(company => company.state).OrderByDescending(company => company.scale).ToList();
        List<CompanyData> stakes = _own.Where(company => !company.state && company.state_share > 0f).OrderByDescending(company => company.state_share).ToList();
        if (stateFirms.Count == 0 && stakes.Count == 0) return false;
        float stateShare = ShareOf(company => company.state);
        var card = page.BeginPanel(PageWidth);
        card.AddCardHead(PageWidth, CoIcon("tag_state"), Word("company_card_state_capital"));
        card.AddGaugeRow(PageWidth, Word("company_kpi_state"), stateShare, WideKit.Cyan, Pct(stateShare), WideKit.Cyan, 46f, 26f);
        var notes = new List<(string hex, string text)> { (null, string.Format(Word("company_state_firms_line"), stateFirms.Count)) };
        if (stakes.Count > 0) notes.Add((null, string.Format(LM.Get("company_state_stakes_line"), stakes.Count, Pct(stakes.Max(company => company.state_share)))));
        var leader = stateFirms.Select(company => (company, trade: _trades.FirstOrDefault(trade => trade.sector == company.sector)))
            .Where(item => item.trade != null).Select(item => (item.company, share: item.company.scale / (float)item.trade.total))
            .OrderByDescending(item => item.share).FirstOrDefault();
        if (leader.company != null)
            notes.Add((null, string.Format(LM.Get("company_state_top_line"), leader.company.short_name, TradeName(leader.company), Pct(leader.share))));
        card.AddLegend(PageWidth, notes);
        var table = card.BeginInset(PageWidth);
        int row = 0;
        foreach (CompanyData company in stateFirms.Take(6))
        {
            CompanyData target = company;
            table.AddLedgerRow(row++, WideKit.Cyan, FormIcon(company), company.short_name, WideKit.Value, false, () => Show(target),
                Cell.Text(TradeName(company), WideKit.Soft, 46f), Cell.Tag(Tag(company).text, WideKit.Cyan, 46f),
                Cell.Text(Money(CompanySystem.Worth(company)), WideKit.Gold, 34f));
        }
        foreach (CompanyData company in stakes.Take(6))
        {
            CompanyData target = company;
            table.AddLedgerRow(row++, Rest, FormIcon(company), company.short_name, WideKit.Value, false, () => Show(target),
                Cell.Text(TradeName(company), WideKit.Soft, 46f),
                Cell.Text(string.Format(LM.Get("company_stake_line"), Pct(company.state_share)), WideKit.Cyan, 46f, TextAnchor.MiddleLeft),
                Cell.Text(Money(CompanySystem.Worth(company)), WideKit.Gold, 34f));
        }
        return true;
    }

    // ───────── 城市 ─────────
    // 上面本国简图(点城)，下面选中那座城的详情(整宽)
    private const float CityMapWidth = PageWidth - 12f, CityMapHeight = 180f;
    // 上色分几档；图上至多标几座城(放得够大，一格不超过两块地时多标些)
    private const int CityMapSteps = 5, CityMapLabels = 12, CityMapLabelsNear = 24;
    private static readonly Color32 MapValueLow = new(104, 96, 54, 255), MapValueHigh = new(243, 195, 74, 255), MapStateLow = new(58, 82, 86, 255),
        MapEmpty = new(66, 68, 54, 255), MapMarker = new(242, 238, 226, 255);
    private static readonly Color MapLabel = new(0.95f, 0.93f, 0.89f);
    // 简图上色：0 产值、1 官办(国企)占、2 商号(公司)数
    private int _cityMapMode;
    private SimpleText _cityMapHover;

    private void DrawCities(AutoVertLayoutGroup page)
    {
        if (NoRealm(page, LM.Get("company_page_cities"))) return;
        page.AddPageTitle(PageWidth, LM.Get("company_page_cities"), Word("company_cities_sub"));
        if (_books.Count == 0)
        {
            page.AddEmptyCard(PageWidth, "company_none", LM.Get("company_none_hint"));
            return;
        }
        CityBook chosen = _books.FirstOrDefault(book => book.city.id == _cityId) ?? _books[0];
        _cityId = chosen.city.id;
        DrawCityMap(page, chosen);
        DrawCityDetail(page.BeginPanel(PageWidth, true), PageWidth, chosen);
    }

    // 本国简图(用户 2026-12-01 "这里的各城能换成地图吗"，代替原来左栏的各城表)：底图、缩放拖动同外交、选目标那张(RealmMiniMap +
    // ClaimTargetMap)；本国各城按产值、官办(国企)占、商号(公司)数上色，越亮越多，选中的城描白框；产值(或所选那一项)前几的城标点写名，
    // 放大后多写几个；指着一座城，图下那一行换成它的数，点一下下面的详情改看它。图停在哪一片按本国记着，换上色、换城都不跳
    private void DrawCityMap(AutoVertLayoutGroup page, CityBook chosen)
    {
        var card = page.BeginPanel(PageWidth);
        card.AddCardHead(PageWidth, CoIcon("page_cities"), Word("company_card_city_map"), WideKit.Gold,
            string.Format(LM.Get("company_city_map_note"), _books.Count));
        var realmCities = new HashSet<long>();
        var realmKingdoms = new HashSet<Kingdom>();
        foreach (City city in _realm.Cities)
        {
            realmCities.Add(city.id);
            if (city.kingdom?.data != null) realmKingdoms.Add(city.kingdom);
        }
        RectInt home;
        try
        {
            RealmMiniMap.MapData full = RealmMiniMap.Snapshot();
            home = RealmMiniMap.Region(full, realmKingdoms, CityMapWidth / CityMapHeight);
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][公司] 城市简图没画成: {exception.Message}");
            return;
        }
        ClaimTargetMap view = null;
        card.AddChipRow(CityMapWidth,
            (LM.Get("company_city_map_value"), _cityMapMode == 0, (UnityAction)(() => SetCityMapMode(0))),
            (Word("company_kpi_state_short"), _cityMapMode == 1, (UnityAction)(() => SetCityMapMode(1))),
            (Word("company_kpi_count"), _cityMapMode == 2, (UnityAction)(() => SetCityMapMode(2))),
            (LM.Get("mini_map_home"), false, (UnityAction)(() => view?.Home())),
            (LM.Get("mini_map_whole"), false, (UnityAction)(() => view?.Whole())));

        Dictionary<long, CityBook> byCity = _books.ToDictionary(book => book.city.id);
        int mode = _cityMapMode;
        float Measure(CityBook book) => mode == 1 ? StateShare(book) : mode == 2 ? book.firms.Count : book.total;
        float top = mode == 1 ? 1f : Mathf.Max(1f, _books.Max(Measure));
        Color32 low = mode == 1 ? MapStateLow : MapValueLow, high = mode == 1 ? RealmMiniMap.Cyan : MapValueHigh;
        string legend = CityMapLegend();
        long chosenId = chosen.city.id;
        _cityMapHover = null;

        // 按图上现在看的这一片(地块坐标)画一帧
        ClaimTargetMap.Frame Draw(RectInt tiles)
        {
            RealmMiniMap.MapData map = RealmMiniMap.Snapshot(tiles);
            int kingdoms = map.Kingdoms.Count, cities = map.Cities.Count;
            // 各国：本国(连同帝国里的成员国)没城的地按"没有工坊"压暗，别国淡淡带点国色
            var ownKingdom = new bool[kingdoms];
            var kingdomColor = new Color32[kingdoms];
            for (int i = 0; i < kingdoms; i++)
            {
                ownKingdom[i] = realmKingdoms.Contains(map.Kingdoms[i]);
                kingdomColor[i] = ownKingdom[i] ? MapEmpty : RealmMiniMap.Mix(RealmMiniMap.KingdomColor(map.Kingdoms[i]), RealmMiniMap.Grey, 0.8f);
            }
            // 各城：本国有工坊的按所选那一项分五档上色
            var books = new CityBook[cities];
            var own = new bool[cities];
            var cityColor = new Color32[cities];
            int chosenAt = -1;
            for (int i = 0; i < cities; i++)
            {
                long id = map.Cities[i].id;
                if (id == chosenId) chosenAt = i;
                own[i] = realmCities.Contains(id);
                if (!own[i] || !byCity.TryGetValue(id, out CityBook book)) continue;
                books[i] = book;
                int step = Mathf.Clamp(Mathf.RoundToInt(Measure(book) / top * CityMapSteps), 0, CityMapSteps);
                cityColor[i] = RealmMiniMap.Mix(low, high, step / (float)CityMapSteps);
            }

            int width = map.Width, height = map.Height;
            var pixels = new Color32[width * height];
            var cell = new int[width * height];   // 画边线用的分组：水 -2、无主 -1、本国的城按城(国数 + 城)、其余按国
            var inside = new bool[width * height];
            for (int at = 0; at < pixels.Length; at++)
            {
                int owner = map.Owner[at];
                if (owner < 0)
                {
                    pixels[at] = owner == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
                    cell[at] = owner;
                    continue;
                }
                int city = map.City[at];
                if (city >= 0 && own[city])
                {
                    pixels[at] = books[city] != null ? cityColor[city] : MapEmpty;
                    cell[at] = kingdoms + city;
                    inside[at] = true;
                    continue;
                }
                pixels[at] = kingdomColor[owner];
                cell[at] = owner;
                inside[at] = ownKingdom[owner];
            }
            // 边线：城与城之间淡、本国外沿深，选中的城描白框
            int chosenCell = chosenAt >= 0 ? kingdoms + chosenAt : int.MinValue;
            var lit = new bool[pixels.Length];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int at = y * width + x, g = cell[at];
                for (int side = 0; side < 2; side++)
                {
                    int other = side == 0 ? (x + 1 < width ? at + 1 : -1) : (y + 1 < height ? at + width : -1);
                    if (other < 0 || cell[other] == g) continue;
                    int h = cell[other];
                    if (g == chosenCell || h == chosenCell)
                    {
                        pixels[at] = pixels[other] = RealmMiniMap.White;
                        lit[at] = lit[other] = true;
                    }
                    else if ((g >= 0 || h >= 0) && !lit[at])
                        pixels[at] = RealmMiniMap.Mix(pixels[at], RealmMiniMap.Ink, inside[at] != inside[other] ? 0.8f : 0.5f);
                }
            }

            var frame = new ClaimTargetMap.Frame { Width = width, Height = height, Pixels = pixels };
            // 城标与城名：选中的必标，其余按所选那一项从大到小取前几个(放大后多些)
            int limit = map.Step <= 2 ? CityMapLabelsNear : CityMapLabels, named = 0;
            foreach (int i in Enumerable.Range(0, cities).Where(i => books[i] != null)
                         .OrderByDescending(i => i == chosenAt).ThenByDescending(i => Measure(books[i])))
            {
                if (i != chosenAt && named >= limit) break;
                WorldTile tile = map.Cities[i].getTile();
                if (tile == null || tile.x < map.X0 || tile.y < map.Y0) continue;
                int mx = (tile.x - map.X0) / map.Step, my = (tile.y - map.Y0) / map.Step;
                if (mx >= width || my >= height) continue;
                if (i != chosenAt) named++;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int px = mx + dx, py = my + dy;
                    if (px < 0 || py < 0 || px >= width || py >= height) continue;
                    pixels[py * width + px] = dx == 0 && dy == 0 ? i == chosenAt ? RealmMiniMap.White : MapMarker : RealmMiniMap.Ink;
                }
                frame.AddLabel(mx, my + 4, map.Cities[i].GetCityName(), i == chosenAt ? Color.white : MapLabel, i == chosenAt ? 7 : 6);
            }

            frame.OnClick = (x, y) =>
            {
                int city = map.City[y * width + x];
                if (city < 0 || books[city] == null || map.Cities[city].id == _cityId) return;
                _cityId = map.Cities[city].id;
                Refresh();
            };
            frame.OnHover = (x, y) =>
            {
                if (_cityMapHover?.text == null) return;
                _cityMapHover.text.text = (x < 0 ? null : CityMapHover(map, books, own, ownKingdom, x, y)) ?? legend;
            };
            if (_cityMapHover?.text != null) _cityMapHover.text.text = legend;
            return frame;
        }

        view = ClaimTargetMap.Create(card.transform, CityMapWidth, CityMapHeight, home, Draw, "company:" + _realm.Key);
        _cityMapHover = card.AddParagraph(PageWidth, legend, 6, WideKit.Soft);
    }

    private void SetCityMapMode(int mode)
    {
        if (_cityMapMode == mode) return;
        _cityMapMode = mode;
        Refresh();
    }

    // 本城工坊产值里官办(国企)占几成
    private static float StateShare(CityBook book) =>
        book.total <= 0f ? 0f : book.firms.Where(pair => pair.Key.state).Sum(pair => pair.Value.value) / book.total;

    // 图例(字色即图上的颜色)
    private string CityMapLegend() => string.Join("  ",
        Word(_cityMapMode == 1 ? "company_city_map_legend_state" : _cityMapMode == 2 ? "company_city_map_legend_count" : "company_city_map_legend_value")
            .ColorString(_cityMapMode == 1 ? WideKit.Cyan : WideKit.Gold),
        Word("company_city_map_legend_empty").ColorString("#8C8E78"),
        LM.Get("company_city_map_legend_other").ColorString("#8A8F80"),
        LM.Get("company_city_map_legend_picked").ColorString("#FFFFFF"),
        LM.Get("mini_map_zoom_hint").ColorString(WideKit.Muted));

    // 指着图上哪一格：本国有工坊的城写产值、厂区、几家、官办占；没工坊的写"没有工坊"；别国只写国名
    private string CityMapHover(RealmMiniMap.MapData map, CityBook[] books, bool[] own, bool[] ownKingdom, int x, int y)
    {
        int at = y * map.Width + x, owner = map.Owner[at];
        if (owner < 0) return null;
        int city = map.City[at];
        if (city < 0 || !own[city])
            return map.Kingdoms[owner].GetKingdomName().ColorString(WideKit.Soft) + "  " +
                   (ownKingdom[owner] ? Word("company_city_map_empty") : LM.Get("company_city_map_other")).ColorString(WideKit.Muted);
        string name = map.Cities[city].GetCityName().ColorString(WideKit.Gold);
        CityBook book = books[city];
        if (book == null) return name + "  " + Word("company_city_map_empty").ColorString(WideKit.Muted);
        string numbers = string.Format(Word("company_city_map_hover"), Money(book.total), book.firms.Values.Sum(held => held.sites),
            book.firms.Count, Pct(StateShare(book)));
        return name + "  " + numbers.ColorString(WideKit.Value) +
               (book.city.id == _cityId ? "" : "  " + LM.Get("company_city_map_click").ColorString(WideKit.Muted));
    }

    // 选中的城：四格、各家占本城产值几成、各家的厂区与用工
    private void DrawCityDetail(AutoVertLayoutGroup card, float width, CityBook book)
    {
        List<KeyValuePair<CompanyData, Holding>> ranked = book.firms.OrderByDescending(pair => pair.Value.value).ToList();
        float Share(Holding held) => book.total <= 0f ? 0f : held.value / book.total;
        KeyValuePair<CompanyData, Holding> top = ranked[0];
        card.AddCardHead(width, CoIcon("page_cities"), book.city.GetCityName(), WideKit.Gold,
            string.Format(LM.Get("company_city_top_note"), top.Key.short_name, Pct(Share(top.Value))));
        float foreign = ranked.Where(pair => pair.Key.foreign_empire_id >= 0).Sum(pair => Share(pair.Value));
        float state = ranked.Where(pair => pair.Key.state).Sum(pair => Share(pair.Value));
        card.AddKpiCards(width - 12f, -1,
            (LM.Get("company_col_sites"), Unit("company_unit_sites", ranked.Sum(pair => pair.Value.sites)), WideKit.Value),
            (Word("company_kpi_count"), Unit("company_unit_firms", ranked.Count), WideKit.Value),
            (LM.Get("company_kpi_jobs"), ranked.Sum(pair => pair.Value.jobs).ToString("N0"), WideKit.Value),
            _realm.IsEmpire && !ShopEra
                ? (LM.Get("company_kpi_foreign_short"), Pct(foreign), WideKit.Orange)
                : (Word("company_kpi_state_short"), Pct(state), WideKit.Cyan));
        card.AddParagraph(width, Word("company_city_split_hint"), 6, WideKit.Muted);
        (List<(float share, string hex)> parts, List<(string hex, string text)> legend) =
            Split(ranked.Select(pair => (pair.Key.short_name, Share(pair.Value))).ToList(), 4);
        card.AddSegmentBar(width, parts);
        card.AddLegend(width, legend);

        var table = card.BeginInset(width);
        List<CompanyData> shown = ranked.Take(12).Select(pair => pair.Key).ToList();
        float tagWidth = TagColumn(shown);
        const float site = 52f, jobs = 24f;
        table.AddLedgerHeader(LM.Get("company_col_name"), Cell.Text(LM.Get("company_col_kind"), null, tagWidth, TextAnchor.MiddleLeft),
            Cell.Text(LM.Get("company_col_sites"), null, site, TextAnchor.MiddleLeft), Cell.Text(LM.Get("company_col_jobs"), null, jobs));
        for (int i = 0; i < shown.Count; i++)
        {
            CompanyData target = shown[i];
            Holding held = book.firms[target];
            (string text, string hex) tag = Tag(target);
            string siteName = FactorySystem.Label(held.biggest) + (held.sites > 1 ? $" +{held.sites - 1}" : "");
            table.AddLedgerRow(i, i < 4 ? Palette[i] : Rest, FormIcon(target), target.short_name, WideKit.Value, false, () => Show(target),
                Cell.Tag(tag.text, tag.hex, tagWidth),
                Cell.IconText(FactoryWindow.IconOf(held.biggest?.units.FirstOrDefault()?.type ?? ""), siteName, WideKit.Soft, site),
                Cell.Text(held.jobs.ToString("N0"), WideKit.Value, jobs));
        }
        if (ranked.Count > 12) card.AddParagraph(width, string.Format(LM.Get("company_more_firms"), ranked.Count - 12), 6, WideKit.Muted);
        City city = book.city;
        FactorySite biggest = book.biggest;
        var buttons = card.BeginButtonStrip(width);
        buttons.AddPixelButton(LM.Get("company_city_locate"), Tone.Plain, () => Locate(biggest), biggest != null);
        buttons.AddPixelButton(LM.Get("company_city_window"), Tone.Gold, () => OpenCityWindow(city));
    }

    // ───────── 公司 ─────────
    // 公司详情：页头、主指标；左栏概况(DrawOverview：名号、各项、行情、按钮)，右栏份额与股价；经营业务、大事记
    private void DrawCompany(AutoVertLayoutGroup page)
    {
        CompanyData company = _company;
        CompanyRealm realm = CompanySystem.HostOf(company);
        CompanyForm form = CompanyRules.FormOf(company);
        page.AddPageTitle(PageWidth, company.name, string.Join("  ·  ",
            new[] { CompanySystem.OwnershipName(company), TradeName(company), CompanyRules.Label(form) }.Where(text => !string.IsNullOrEmpty(text))));
        DrawCompanyKpis(page, company);
        List<FactorySite> sites = CompanySystem.Sites(company);
        float half = UIHelper.PageColumnWidth;
        var columns = page.BeginColumns(PageWidth);
        var left = columns.BeginColumn(half);
        DrawOverview(left, half, company, realm, form);
        DrawOwner(left, half, company, realm, form);
        var right = columns.BeginColumn(half);
        DrawMoney(right, half, company);
        DrawShares(right, half, company, realm, sites);
        DrawStock(right, half, company);
        DrawBusiness(page, PageWidth, company, sites);
        DrawNotes(page, PageWidth, company);
    }

    private static void DrawCompanyKpis(AutoVertLayoutGroup page, CompanyData company)
    {
        page.AddKpiCards(PageWidth, 3,
            (LM.Get("company_reputation"), Mathf.RoundToInt(company.reputation).ToString(),
                company.reputation >= 60f ? WideKit.Green : company.reputation < 30f ? WideKit.Red : WideKit.Value),
            (LM.Get("company_capital"), company.state ? "—" : Money(company.capital), company.capital < 0f ? WideKit.Red : WideKit.Value),
            (LM.Get("company_profit"), Money(company.profit), company.profit < 0f ? WideKit.Red : WideKit.Green),
            (LM.Get("company_worth"), Money(CompanySystem.Worth(company)), WideKit.Gold));
    }

    // 概况卡：名号(可改) + 各项(DrawCompanyFacts) + 行情一句 + 按钮(DrawCompanyActions)
    private void DrawOverview(AutoVertLayoutGroup column, float width, CompanyData company, CompanyRealm realm, CompanyForm form)
    {
        var card = column.BeginPanel(width);
        (string text, string hex) tag = Tag(company);
        card.AddCardHead(width, CompanyIcon(company), LM.Get("company_card_overview"), WideKit.Gold, null, (tag.text, tag.hex));
        DrawRenameInput(card, width, company);
        var facts = card.BeginInset(width);
        int row = 0;
        DrawCompanyFacts(facts, company, realm, ref row);
        float gouge = CompanySystem.Markup(realm, company.sector);
        if (gouge != 0f)
            card.AddParagraph(width, string.Format(LM.Get(form.guild ? "company_guild_line" : gouge > 0f ? "company_gouging_line" : "company_price_war_line"),
                TradeName(company), Mathf.RoundToInt(Mathf.Abs(gouge) * 100f)), 6, gouge > 0f ? WideKit.Orange : WideKit.Cyan);
        DrawCompanyActions(card, width, company, realm, form);
    }

    // 东家其人(族谱里的真人，过世由子女接掌，见 CompanySystem.Capital.cs)：名字年纪(实体人可点开)、靠山、生平近事；
    // 商号的年代、本国的私家商号可令其捐纳助饷、抄没家产(有靠山的抄不得)
    private void DrawOwner(AutoVertLayoutGroup column, float width, CompanyData company, CompanyRealm realm, CompanyForm form)
    {
        if (company.state || CompanySystem.IsCharter(company) || string.IsNullOrEmpty(company.owner_name) && string.IsNullOrEmpty(company.owner)) return;
        var card = column.BeginPanel(width, gold: true);
        card.AddCardHead(width, CoIcon("owner"), LM.Get("company_card_owner"), WideKit.Gold,
            string.IsNullOrEmpty(company.owner) ? null : string.Format(LM.Get("company_owner_family"), company.owner));
        PersonalClanIdentity person = CompanySystem.Owner(company);
        Actor actor = person == null || person.is_virtual ? null : person._actor;
        bool living = actor?.data != null && !actor.isRekt() && actor.isAlive();
        var facts = card.BeginInset(width);
        int row = 0;
        const float label = 28f;
        string name = person?.name ?? company.owner_name;
        if (!string.IsNullOrEmpty(name))
            facts.AddLedgerPair(row++, LM.Get("company_owner_person"),
                person != null ? string.Format(LM.Get("company_owner_age"), name, person.age) : string.Format(LM.Get("company_owner_gone"), name),
                WideKit.Gold, label, living ? () => UIHelper.actorClick(actor) : null);
        if (CompanySystem.Protected(company))
            facts.AddLedgerPair(row++, LM.Get("company_patron"), string.Format(LM.Get("company_patron_value"), company.patron_name,
                Mathf.Max(0, CompanyRules.Capital.patron_years - Date.getYearsSince(company.patron_since))), WideKit.Gold, label);
        List<PersonalHistoryRecord> recent = person?.personal_history?.Where(record => record != null && record.major).ToList() ?? new List<PersonalHistoryRecord>();
        bool first = true;
        foreach (PersonalHistoryRecord record in recent.Skip(Mathf.Max(0, recent.Count - 2)))
        {
            facts.AddLedgerPair(row++, first ? LM.Get("company_owner_recent") : "", record.content, WideKit.Soft, label);
            first = false;
        }
        if (!form.guild || company.foreign_empire_id >= 0 || realm == null) return;
        int id = company.id;
        var strip = card.BeginButtonStrip(width);
        strip.AddPixelButton(LM.Get("company_act_donate"), Tone.Gold, () => Toast(CompanySystem.Donate(CompanySystem.ById(id))));
        strip.AddPixelButton(LM.Get("company_act_confiscate"), Tone.Red, () => Toast(CompanySystem.Confiscate(CompanySystem.ById(id))),
            !CompanySystem.Protected(company));
    }

    // 去年的钱(见 CompanySystem.Capital.cs)：交的商税、分给东家的红、借给国库的国债、接的军需订单
    private void DrawMoney(AutoVertLayoutGroup column, float width, CompanyData company)
    {
        if (company.state || CompanySystem.IsCharter(company)) return;
        var card = column.BeginPanel(width);
        card.AddCardHead(width, CoIcon("tax"), LM.Get("company_card_money"), WideKit.Gold);
        var table = card.BeginInset(width);
        const float value = 40f;
        long lent = CompanySystem.Lent(company);
        int row = 0;
        table.AddLedgerRow(row++, null, CoIcon("tax"), LM.Get("company_money_tax"), WideKit.Value, false, null,
            Cell.Text(company.tax_paid > 0f ? Money(company.tax_paid) : "—", company.tax_paid > 0f ? WideKit.Green : WideKit.Muted, value));
        table.AddLedgerRow(row++, null, CoIcon("tag_private"), LM.Get("company_money_dividend"), WideKit.Value, false, null,
            Cell.Text(company.dividend > 0f ? Money(company.dividend) : "—", company.dividend > 0f ? WideKit.Gold : WideKit.Muted, value));
        table.AddLedgerRow(row++, null, CoIcon("lent"), LM.Get("company_money_lent"), WideKit.Value, false, null,
            Cell.Text(lent > 0L ? Money(lent) : "—", lent > 0L ? WideKit.Orange : WideKit.Muted, value));
        table.AddLedgerRow(row, null, CoIcon("war_orders"), LM.Get("company_money_orders"), WideKit.Value, false, null,
            Cell.Text(company.war_orders > 0f ? Money(company.war_orders) : "—", company.war_orders > 0f ? WideKit.Red : WideKit.Muted, value));
        card.AddParagraph(width, LM.Get("company_money_hint"), 6, WideKit.Muted);
    }

    // 名号可改(地图上标的简称跟着换；改过的不随改组换名)
    private void DrawRenameInput(AutoVertLayoutGroup card, float width, CompanyData company)
    {
        int renameId = company.id;
        TextInput nameInput = Instantiate(TextInput.Prefab, null);
        nameInput.Setup(company.name, text =>
        {
            CompanySystem.Rename(CompanySystem.ById(renameId), text);
            Refresh();
        });
        nameInput.SetSize(new Vector2(width - 16f, 18f));
        Text inputText = nameInput.input.textComponent;
        if (inputText != null)
        {
            inputText.resizeTextMinSize = 6;
            inputText.resizeTextMaxSize = 10;
        }
        nameInput.input.characterLimit = 16;
        card.AddChild(nameInput.gameObject);
    }

    // 概况各项：一行一项(标签定宽、值靠左)，可点的跳过去；新的项照这个样子往后加
    private void DrawCompanyFacts(AutoVertLayoutGroup facts, CompanyData company, CompanyRealm realm, ref int row)
    {
        const float label = 28f;
        City home = CompanySystem.Home(company);
        facts.AddLedgerPair(row++, LM.Get("company_home"), home == null ? "" : $"{home.GetCityName()} · {realm?.ShortName ?? ""}", WideKit.Value, label,
            home == null ? null : () => OpenCityWindow(home));
        facts.AddLedgerPair(row++, LM.Get("company_founded"), string.Format(LM.Get("company_founded_years"), Date.getYearsSince(company.founded)),
            WideKit.Value, label);
        if (!company.state && !string.IsNullOrEmpty(company.owner))
            facts.AddLedgerPair(row++, LM.Get("company_owner"), string.Format(LM.Get("company_owner_family"), company.owner), WideKit.Value, label);
        if (company.group_clan_id >= 0 && realm != null && realm.Conglomerates.FirstOrDefault(item => item.clan_id == company.group_clan_id) is { } house)
            facts.AddLedgerPair(row++, LM.Get("company_group"), house.name, WideKit.Gold, label, () => ShowRealm(realm, Page.Influence));
        if (company.state_share > 0f)
            facts.AddLedgerPair(row++, LM.Get("company_stake"), Pct(company.state_share), WideKit.Cyan, label);
        // 官办厂由大家族承办(官督商办，见 CompanySystem.Contracts)：点开那一族
        if (company.state && company.contractor_clan_id >= 0 && SpecificClanManager.Get(company.contractor_clan_id) is { } contractor)
            facts.AddLedgerPair(row++, LM.Get("company_contractor"), company.contract_paid > 0f
                    ? string.Format(LM.Get("company_contractor_value"), GentrySystem.JunWang(contractor), Money(company.contract_paid))
                    : GentrySystem.JunWang(contractor), WideKit.Gold, label,
                () => SpecificClanWindow.ShowClan(contractor));
        if (CompanySystem.Licensed(company))
            facts.AddLedgerPair(row++, LM.Get("company_tag_licensed"), string.Format(LM.Get("company_years_left"),
                Mathf.CeilToInt(Mathf.Max(0f, CompanyRules.Guild.license_years - Date.getYearsSince(company.licensed_at)))), WideKit.Gold, label);
        if (CompanySystem.ForeignOwner(company) is { } foreign)
        {
            CompanyData parent = CompanySystem.ById(company.foreign_company_id);
            facts.AddLedgerPair(row++, LM.Get("company_foreign"), foreign.GetEmpireFullName() + (parent == null ? "" : " · " + parent.name),
                WideKit.Orange, label, parent == null ? null : () => Show(parent));
        }
    }

    // 概况卡底的按钮：改官营/民营、产业格局；国库入股、减持；皇商特许
    private void DrawCompanyActions(AutoVertLayoutGroup card, float width, CompanyData company, CompanyRealm realm, CompanyForm form)
    {
        if (realm == null) return;
        int id = company.id;
        var main = card.BeginButtonStrip(width);
        main.AddPixelButton(LM.Get(company.state ? "enterprise_to_private" : "enterprise_to_state"), Tone.Plain, () => ToggleState(id));
        main.AddPixelButton(LM.Get("company_page_landscape"), Tone.Gold, () => ShowRealm(realm));
        // 国库入股、减持(一回一成，见 CompanySystem.BuyStake)；商号的年代不入股
        if (!company.state && company.foreign_empire_id < 0 && form.stake)
        {
            var stake = card.BeginButtonStrip(width);
            stake.AddPixelButton(LM.Get("company_stake_buy"), Tone.Plain, () => Toast(CompanySystem.BuyStake(CompanySystem.ById(id))));
            stake.AddPixelButton(LM.Get("company_stake_sell"), Tone.Plain, () => Toast(CompanySystem.SellStake(CompanySystem.ById(id))));
        }
        // 皇商特许(商号的年代)
        if (!company.state && form.license)
            card.BeginButtonStrip(width).AddPixelButton(LM.Get(CompanySystem.Licensed(company) ? "company_license_revoke" : "company_license_grant"),
                CompanySystem.Licensed(company) ? Tone.Red : Tone.Gold, () => Toast(CompanySystem.Licensed(CompanySystem.ById(id))
                    ? CompanySystem.RevokeLicense(CompanySystem.ById(id))
                    : CompanySystem.GrantLicense(CompanySystem.ById(id))));
    }

    // 份额：在本国这一行里占几成、排第几；在各城的厂区产值里占几成(点城去城市页)
    private void DrawShares(AutoVertLayoutGroup column, float width, CompanyData company, CompanyRealm realm, List<FactorySite> sites)
    {
        if (realm == null) return;
        List<CompanyData> peers = Own(realm).Where(other => other.sector == company.sector).OrderByDescending(other => other.scale).ToList();
        int total = peers.Sum(other => other.scale);
        if (total <= 0) return;
        var card = column.BeginPanel(width);
        card.AddCardHead(width, CompanyIcon(company), LM.Get("company_card_shares"), WideKit.Gold,
            string.Format(LM.Get("company_share_rank"), peers.IndexOf(company) + 1, peers.Count));
        float share = company.scale / (float)total;
        UIHelper.MakeClickable(card.AddGaugeRow(width, string.Format(LM.Get("company_share_trade"), TradeName(company)), share, WideKit.Gold,
            Pct(share), WideKit.Gold, 44f, 24f).gameObject, () => ShowRealm(realm));
        foreach (City city in sites.Select(FactorySystem.CityOf).Where(city => city != null).Distinct().Take(6))
        {
            CityBook book = BookOf(city);
            float mine = book.firms.TryGetValue(company, out Holding held) ? held.value : 0f;
            float cityShare = book.total <= 0f ? 0f : mine / book.total;
            long cityId = city.id;
            UIHelper.MakeClickable(card.AddGaugeRow(width, city.GetCityName(), cityShare, WideKit.Cyan, Pct(cityShare), WideKit.Value, 44f, 24f)
                .gameObject, () =>
            {
                _cityId = cityId;
                Go(Page.Cities);
            });
        }
    }

    // 股价：每股、去年涨跌、市值，柱状走势
    private static void DrawStock(AutoVertLayoutGroup parent, float width, CompanyData company)
    {
        if (!company.listed) return;
        IList<float> prices = company.prices ?? new List<float>();
        float change = StockMarketSystem.Change(prices);
        var card = parent.BeginPanel(width);
        card.AddCardHead(width, CoIcon("page_stocks"), LM.Get("company_card_stock"), WideKit.Gold,
            $"{company.price:0.0} {StockMarketSystem.ChangeText(change)}");
        if (prices.Count >= 2) card.AddBlockChart(width, prices, prices.Max() * 1.1f, change >= 0f ? WideKit.Green : "#E05A4F", 32f);
        else card.AddParagraph(width, LM.Get("company_stock_new"), 6, WideKit.Muted);
        card.AddLegend(width, new List<(string hex, string text)>
            { (null, string.Format(LM.Get("company_stock_cap_line"), Money(company.price * StockMarketSystem.Shares))) });
    }

    // 经营业务：旗下各片厂区(城、厂、用工、产值)与出的货
    private static void DrawBusiness(AutoVertLayoutGroup page, float width, CompanyData company, List<FactorySite> sites)
    {
        var card = page.BeginPanel(width);
        card.AddCardHead(width, Icon("ui/icons/godpowers/factory_medium", "ui/icons/citydev/factory"), LM.Get("company_card_business"), WideKit.Gold,
            string.Format(LM.Get("company_business_header"), sites.Count, sites.Sum(site => site.units.Sum(FactorySystem.JobsOf)),
                Mathf.RoundToInt(company.value)));
        if (sites.Count > 0)
        {
            var table = card.BeginInset(width);
            const float units = 120f, jobs = 26f, value = 30f;
            table.AddLedgerHeader(LM.Get("company_col_site"), Cell.Text(LM.Get("company_col_units"), null, units, TextAnchor.MiddleLeft),
                Cell.Text(LM.Get("company_col_jobs"), null, jobs), Cell.Text(LM.Get("company_col_output"), null, value));
            int row = 0;
            foreach (FactorySite site in sites.OrderByDescending(site => site.units.Sum(FactorySystem.ValueOf)))
            {
                FactorySite target = site;
                City city = FactorySystem.CityOf(site);
                string unitText = string.Join("、", site.units.GroupBy(unit => unit.type)
                    .Select(group => FactorySystem.TypeName(group.Key, city) + (group.Count() > 1 ? "×" + group.Count() : "")));
                table.AddLedgerRow(row++, null, FactoryWindow.IconOf(site.units.FirstOrDefault()?.type ?? ""),
                    $"{city?.GetCityName() ?? ""} · {FactorySystem.Label(site)}", WideKit.Value, false, () => FactoryWindow.Open(target),
                    Cell.Text(unitText, WideKit.Soft, units, TextAnchor.MiddleLeft), Cell.Text(site.units.Sum(FactorySystem.JobsOf).ToString("N0"), WideKit.Value, jobs),
                    Cell.Text(Money(site.units.Sum(FactorySystem.ValueOf)), WideKit.Gold, value));
            }
        }
        var products = new Dictionary<string, float>();
        foreach (FactorySite site in sites)
            foreach (FactoryUnit unit in site.units)
                if (CommodityMarketSystem.Table.factories.TryGetValue(unit.type, out CommodityRecipe recipe))
                    foreach (KeyValuePair<string, float> output in recipe.outputs)
                        products[output.Key] = (products.TryGetValue(output.Key, out float sum) ? sum : 0f) + output.Value * Mathf.Max(1, unit.level);
        if (products.Count > 0)
            card.AddParagraph(width, LM.Get("company_products") + "：" + string.Join("、", products.OrderByDescending(pair => pair.Value)
                .Select(pair => GoodName(pair.Key) + " " + pair.Value.ToString("0.#"))), 6, WideKit.Soft);
    }

    private static string GoodName(string id) =>
        CommodityMarketSystem.TryGetGood(id, out CommodityConfig good) ? DiplomacyLedger.GoodName(good) : id;

    // 大事记：近的在上
    private static void DrawNotes(AutoVertLayoutGroup page, float width, CompanyData company)
    {
        if (company.notes == null || company.notes.Count == 0) return;
        var card = page.BeginPanel(width);
        card.AddCardHead(width, CoIcon("page_registry"), LM.Get("company_card_notes"));
        int row = 0;
        foreach (CompanyNote note in company.notes.AsEnumerable().Reverse())
            card.AddTimelineRow(width, row++, string.Format(LM.Get("company_years_ago"), Date.getYearsSince(note.at)), note.text, WideKit.Soft);
    }

    // 收归国有、发卖民营：旗下各片厂区一起改(见 CompanySystem.Reassign)
    private void ToggleState(int companyId)
    {
        CompanyData company = CompanySystem.ById(companyId);
        if (company == null) return;
        bool toState = !company.state;
        FactorySite first = null;
        foreach (FactorySite site in CompanySystem.Sites(company))
        {
            site.state = toState;
            CompanySystem.Reassign(site);
            first ??= site;
        }
        if (CompanySystem.Of(first) is { } now) _companyId = now.id;
        Refresh();
    }

    // ───────── 特许公司 ─────────
    // 特许公司详情：经营业务换成治下的城和军队，加特许状、股东与分红、收归国有、董事会
    private void DrawCharter(AutoVertLayoutGroup page)
    {
        CompanyData company = _company;
        Kingdom colony = CompanySystem.CharterColony(company);
        Kingdom metropole = ColonySystem.MetropoleOf(colony);
        if (colony == null || metropole == null)
        {
            page.AddPageTitle(PageWidth, company.name);
            page.AddEmptyCard(PageWidth, "company_charter_gone", LM.Get("company_charter_gone_hint"));
            return;
        }
        page.AddPageTitle(PageWidth, company.name, string.Join("  ·  ", LM.Get("company_kind_charter"),
            string.Format(LM.Get("company_charter_metropole"), metropole.GetKingdomFullName()),
            string.Format(LM.Get("company_charter_seat_line"), colony.capital?.GetCityName() ?? "")));
        page.AddKpiCards(PageWidth, 0,
            (LM.Get(company.listed ? "stock_col_cap" : "company_worth"), Money(CompanySystem.Worth(company)), WideKit.Gold),
            (LM.Get("company_charter_dividend"), Money(company.profit), WideKit.Gold),
            (LM.Get("company_charter_rule"), Unit("company_unit_cities", colony.cities.Count), WideKit.Value),
            (LM.Get("company_charter_troops"), UIHelper.ShortCount(CompanySystem.CharterTroops(company)), WideKit.Value));
        float half = UIHelper.PageColumnWidth;
        var columns = page.BeginColumns(PageWidth);
        DrawCharterLands(columns.BeginColumn(half), half, colony);
        var right = columns.BeginColumn(half);
        DrawCharterStatute(right, half, company, colony, metropole);
        DrawCharterHolders(right, half, company);
        DrawCharterNationalize(right, half, company, colony);
        if (company.listed)
        {
            var lower = page.BeginColumns(PageWidth);
            DrawCharterBoard(lower.BeginColumn(half), half, company, colony);
            DrawStock(lower.BeginColumn(half), half, company);
        }
        else DrawCharterBoard(page, PageWidth, company, colony);
        DrawNotes(page, PageWidth, company);
    }

    // 治下(代替厂区)：各城人口、驻军(驻扎在那里的军团)、出的货
    private static void DrawCharterLands(AutoVertLayoutGroup column, float width, Kingdom colony)
    {
        List<City> cities = colony.cities.Where(city => city?.data != null && !city.isRekt())
            .OrderByDescending(city => city == colony.capital).ThenByDescending(city => city.getPopulationPeople()).ToList();
        var card = column.BeginPanel(width);
        card.AddCardHead(width, CoIcon("page_cities"), LM.Get("company_card_charter_lands"), WideKit.Gold,
            string.Format(LM.Get("company_charter_people"), UIHelper.ShortCount(People(colony))));
        var garrison = new Dictionary<long, float>();
        foreach (CorpsData corps in CorpsSystem.Of(colony))
            garrison[corps.home_city_id] = (garrison.TryGetValue(corps.home_city_id, out float sum) ? sum : 0f) + corps.strength;
        var table = card.BeginInset(width);
        const float people = 22f, troops = 24f, goods = 34f;
        table.AddLedgerHeader(LM.Get("company_col_city"), Cell.Text(LM.Get("company_col_people"), null, people, TextAnchor.MiddleLeft),
            Cell.Text(LM.Get("company_col_garrison"), null, troops, TextAnchor.MiddleLeft), Cell.Text(LM.Get("company_col_goods"), null, goods, TextAnchor.MiddleLeft));
        Sprite icon = CoIcon("page_cities");
        int row = 0;
        foreach (City city in cities.Take(12))
        {
            City target = city;
            string name = city.GetCityName() + (city == colony.capital ? " " + LM.Get("company_charter_seat").ColorString(WideKit.Muted) : "");
            string made = string.Join("、", CommodityMarketSystem.AllGoods.Select(good => (good, made: CommodityMarketSystem.CityMade(city, good.id)))
                .Where(item => item.made > 0f).OrderByDescending(item => item.made).Take(2).Select(item => DiplomacyLedger.GoodName(item.good)));
            table.AddLedgerRow(row++, null, icon, name, WideKit.Value, false, () => OpenCityWindow(target),
                Cell.Text(UIHelper.ShortCount(city.getPopulationPeople()), WideKit.Value, people, TextAnchor.MiddleLeft),
                Cell.Text(UIHelper.ShortCount(garrison.TryGetValue(city.id, out float men) ? men : 0f), WideKit.Value, troops, TextAnchor.MiddleLeft),
                Cell.Text(made, WideKit.Soft, goods, TextAnchor.MiddleLeft));
        }
        if (cities.Count > 12) card.AddParagraph(width, string.Format(LM.Get("company_more_cities"), cities.Count - 12), 6, WideKit.Muted);
        int corpsCount = CorpsSystem.Of(colony).Count;
        var buttons = card.BeginButtonStrip(width);
        buttons.AddPixelButton(LM.Get("company_charter_locate"), Tone.Plain, () => Locate(colony.capital), colony.capital != null);
        buttons.AddPixelButton(string.Format(LM.Get("company_charter_corps"), corpsCount), Tone.Plain, () => KingdomMilitaryWindow.Open(colony),
            corpsCount > 0);
    }

    // 特许状：条文、还剩几年、续过几回、续一回的特许费；续、撤
    private void DrawCharterStatute(AutoVertLayoutGroup column, float width, CompanyData company, Kingdom colony, Kingdom metropole)
    {
        float left = CompanySystem.CharterYearsLeft(colony);
        ColonyState colonyState = ColonySystem.Of(colony);
        var card = column.BeginPanel(width);
        card.AddCardHead(width, CoIcon("form_corp"), LM.Get("company_card_charter"));
        card.AddParagraph(width, string.Format(LM.Get("company_charter_text"), metropole.GetKingdomFullName(), colony.GetKingdomFullName(),
            CompanyRules.Charter.years), 6, WideKit.Soft);
        card.AddGaugeRow(width, LM.Get("company_charter_left_short"), left / Mathf.Max(1f, CompanyRules.Charter.years), WideKit.Cyan,
            string.Format(LM.Get("company_years"), Mathf.CeilToInt(left)), WideKit.Value, 20f, 26f);
        var table = card.BeginInset(width);
        table.AddLedgerPair(0, LM.Get("company_charter_renewals"), (colonyState?.charter_renewals ?? 0).ToString());
        table.AddLedgerPair(1, LM.Get("company_charter_fee"), Money(CompanySystem.RenewFee(colony)), WideKit.Gold);
        int id = company.id;
        var buttons = card.BeginButtonStrip(width);
        buttons.AddPixelButton(string.Format(LM.Get("company_charter_renew_years"), CompanyRules.Charter.years), Tone.Plain,
            () => Toast(CompanySystem.RenewCharter(CompanySystem.ById(id))));
        buttons.AddPixelButton(LM.Get("company_charter_revoke_full"), Tone.Red, () => Toast(CompanySystem.RevokeCharter(CompanySystem.ById(id))));
    }

    // 大股东的叫法：是本国财阀的写财阀名，否则"某氏"
    private string HolderName(CompanyHolder holder) =>
        _realm?.Conglomerates.FirstOrDefault(house => house.clan_id == holder.clan_id)?.name ?? string.Format(LM.Get("company_owner_family"), holder.owner);

    // 股东与分红：国库、各家大股东、散户各占几成，年分红照股份分
    private void DrawCharterHolders(AutoVertLayoutGroup column, float width, CompanyData company)
    {
        List<CompanyHolder> holders = company.holders ?? new List<CompanyHolder>();
        float retail = CompanySystem.RetailShare(company);
        var shares = new List<(string name, float share, string hex)> { (LM.Get("company_holder_treasury"), company.state_share, WideKit.Cyan) };
        string[] colors = { WideKit.Gold, "#A7B98A", "#B48CE0" };
        for (int i = 0; i < holders.Count; i++) shares.Add((HolderName(holders[i]), holders[i].share, colors[i % colors.Length]));
        shares.Add((LM.Get("company_holder_retail"), retail, Rest));
        var card = column.BeginPanel(width);
        card.AddCardHead(width, CoIcon("owner"), LM.Get("company_card_charter_holders"), WideKit.Gold,
            string.Format(LM.Get("company_charter_dividend_header"), Money(company.profit)));
        card.AddSegmentBar(width, shares.Select(item => (item.share, item.hex)).ToList());
        card.AddLegend(width, shares.Select(item => (item.hex, $"{item.name} {Pct(item.share)}")).ToList());
        string split = string.Join("，", shares.Where(item => item.share > 0f).Take(3)
            .Select(item => $"{item.name} {Money(company.profit * item.share)}"));
        card.AddParagraph(width, string.Format(LM.Get("company_charter_split_line"), split), 6, WideKit.Muted);
        card.AddParagraph(width, LM.Get("company_charter_dividend_hint"), 6, WideKit.Muted);
    }

    // 收归国有：城数到门槛或亏空成债就收归国有；也可照市值买下
    private void DrawCharterNationalize(AutoVertLayoutGroup column, float width, CompanyData company, Kingdom colony)
    {
        int cities = colony.cities.Count, limit = Mathf.Max(1, CompanySystem.NationalizeCities);
        long balance = colony.GetTreasuryBalance();
        var card = column.BeginPanel(width);
        card.AddCardHead(width, CoIcon("tag_state"), LM.Get("company_card_charter_nationalize"));
        card.AddParagraph(width, LM.Get("company_charter_nationalize_hint"), 6, WideKit.Muted);
        card.AddGaugeRow(width, LM.Get("company_col_city"), cities / (float)limit, WideKit.Orange, $"{cities}/{limit}", WideKit.Value, 20f, 26f);
        card.AddGaugeRow(width, LM.Get("company_charter_debt"), balance < 0 ? 1f : 0f, WideKit.Red,
            balance < 0 ? Money(-balance) : LM.Get("company_charter_debt_none"), balance < 0 ? WideKit.Red : WideKit.Green, 20f, 26f);
        int id = company.id;
        card.BeginButtonStrip(width).AddPixelButton(string.Format(LM.Get("company_charter_buyout"), Money(CompanySystem.BuyOutCost(company))), Tone.Red,
            () => Toast(CompanySystem.BuyOutCharter(CompanySystem.ById(id))));
    }

    // 董事会：总督、各家大股东(董事)、国库那份、离心
    private void DrawCharterBoard(AutoVertLayoutGroup parent, float width, CompanyData company, Kingdom colony)
    {
        var card = parent.BeginPanel(width);
        card.AddCardHead(width, CoIcon("patron"), LM.Get("company_card_charter_board"));
        var table = card.BeginInset(width);
        int row = 0;
        string Label(string key) => (LM.Get(key) + " ").ColorString(WideKit.Muted);
        if (colony.RulerPerson() is { Exists: true } governor)
        {
            var clan = governor.Identity?._specificClan;
            string surname = clan == null ? "" : CompanySystem.Surname(clan);
            float tagWidth = string.IsNullOrEmpty(surname) ? 0f : WideKit.TagWidth(string.Format(LM.Get("company_owner_family"), surname));
            if (tagWidth > 0f)
                table.AddLedgerRow(row++, null, null, Label("company_charter_governor") + governor.Name, WideKit.Value, false, null,
                    Cell.Tag(string.Format(LM.Get("company_owner_family"), surname), "#A7B98A", tagWidth));
            else table.AddLedgerRow(row++, null, null, Label("company_charter_governor") + governor.Name);
        }
        foreach (CompanyHolder holder in company.holders ?? new List<CompanyHolder>())
        {
            string name = HolderName(holder);
            bool house = _realm?.Conglomerates.Any(item => item.clan_id == holder.clan_id) == true;
            table.AddLedgerRow(row++, null, null, Label("company_charter_director") + string.Format(LM.Get("company_owner_family"), holder.owner),
                WideKit.Value, false, null, Cell.Tag(house ? name : Pct(holder.share), house ? WideKit.Gold : WideKit.Soft,
                    Mathf.Max(22f, WideKit.TagWidth(house ? name : Pct(holder.share)))));
        }
        if (company.state_share > 0f)
            table.AddLedgerRow(row++, null, null, Label("company_holder_treasury") + string.Format(LM.Get("company_stake_line"), Pct(company.state_share)),
                WideKit.Value, false, null, Cell.Tag(LM.Get("company_holder_treasury"), WideKit.Cyan, Mathf.Max(22f, WideKit.TagWidth(LM.Get("company_holder_treasury")))));
        float autonomy = ColonySystem.Of(colony)?.autonomy ?? 0f;
        table.AddLedgerPair(row, LM.Get("company_charter_autonomy"), Mathf.RoundToInt(autonomy) + "/100", autonomy >= 70f ? WideKit.Red : WideKit.Soft);
    }

    // ───────── 公司名录 ─────────
    private void DrawRealm(AutoVertLayoutGroup page)
    {
        if (NoRealm(page, Word("company_page_directory"))) return;
        ConglomerateData filter = _groupFilter >= 0 ? _realm.Conglomerates.FirstOrDefault(house => house.clan_id == _groupFilter) : null;
        List<CompanyData> list = _hosted.Where(company => filter == null || company.group_clan_id == filter.clan_id)
            .OrderByDescending(CompanySystem.Worth).ToList();
        page.AddPageTitle(PageWidth, Word("company_page_directory"), filter != null
            ? string.Format(LM.Get("company_directory_group"), filter.name, list.Count)
            : string.Format(Word("company_count"), list.Count));
        if (filter != null)
            page.BeginButtonStrip(PageWidth + 12f).AddPixelButton(LM.Get("company_directory_all"), Tone.Plain, () =>
            {
                _groupFilter = -1L;
                Refresh(resetScroll: true);
            });
        if (list.Count == 0)
        {
            page.AddEmptyCard(PageWidth, "company_none", LM.Get("company_none_hint"));
            return;
        }
        var card = page.BeginPanel(PageWidth);
        card.AddCardHead(PageWidth, CoIcon("page_registry"), LM.Get("company_card_list"));
        var table = card.BeginInset(PageWidth);
        List<CompanyData> shown = list.Take(40).ToList();
        float tagWidth = TagColumn(shown);
        const float trade = 40f, scale = 22f, worth = 34f;
        table.AddLedgerHeader(LM.Get("company_col_name"), Cell.Text(LM.Get("company_col_trade"), null, trade, TextAnchor.MiddleLeft),
            Cell.Text(LM.Get("company_col_kind"), null, tagWidth, TextAnchor.MiddleLeft), Cell.Text(LM.Get("company_col_scale"), null, scale),
            Cell.Text(LM.Get("company_worth"), null, worth));
        for (int i = 0; i < shown.Count; i++)
        {
            CompanyData target = shown[i];
            float gouge = CompanySystem.Markup(_realm, target.sector);
            (string text, string hex) tag = Tag(target);
            string tradeText = CompanySystem.IsCharter(target) ? LM.Get("company_sector_charter")
                : TradeName(target) + (gouge >= 0.05f ? " ▲" : gouge < 0f ? " ▼" : "");
            table.AddLedgerRow(i, null, CompanyIcon(target), FirmName(target), WideKit.Value, false, () => Show(target),
                Cell.Text(tradeText, gouge >= 0.05f ? WideKit.Orange : gouge < 0f ? WideKit.Cyan : WideKit.Soft, trade, TextAnchor.MiddleLeft),
                Cell.Tag(tag.text, tag.hex, tagWidth), Cell.Text(target.scale.ToString(), WideKit.Value, scale),
                Cell.Text(Money(CompanySystem.Worth(target)), WideKit.Gold, worth));
        }
        if (list.Count > 40) card.AddParagraph(PageWidth, string.Format(LM.Get("company_more_firms"), list.Count - 40), 6, WideKit.Muted);
    }

    // ───────── 财富榜 ─────────
    private void DrawRich(AutoVertLayoutGroup page)
    {
        page.AddPageTitle(PageWidth, LM.Get("company_page_rich"), LM.Get("company_rich_sub"));
        List<CompanyData> top = StockMarketSystem.TopCompanies(12);
        if (top.Count == 0)
        {
            page.AddEmptyCard(PageWidth, "company_none", LM.Get("company_none_hint"));
            return;
        }
        const float realm = 64f, trade = 40f, worth = 36f;
        var firms = page.BeginPanel(PageWidth);
        firms.AddCardHead(PageWidth, CoIcon("page_rich"), LM.Get("company_rich_firms"));
        var table = firms.BeginInset(PageWidth);
        table.AddLedgerHeader(LM.Get("company_col_name"), Cell.Text(LM.Get("company_col_realm"), null, realm, TextAnchor.MiddleLeft),
            Cell.Text(LM.Get("company_col_trade"), null, trade, TextAnchor.MiddleLeft), Cell.Text(LM.Get("company_worth"), null, worth));
        for (int i = 0; i < top.Count; i++)
        {
            CompanyData target = top[i];
            (string text, string hex) tag = Tag(target);
            bool charter = CompanySystem.IsCharter(target);
            table.AddLedgerRow(i, i < 3 ? Palette[i] : null, FormIcon(target), $"{i + 1}. {target.short_name}", WideKit.Value, false, () => Show(target),
                Cell.Text(CompanySystem.HostOf(target)?.ShortName ?? "", WideKit.Soft, realm, TextAnchor.MiddleLeft),
                charter ? Cell.Tag(tag.text, tag.hex, trade) : Cell.Text(TradeName(target), WideKit.Soft, trade, TextAnchor.MiddleLeft),
                Cell.Text(Money(CompanySystem.Worth(target)), WideKit.Gold, worth));
        }
        List<StockMarketSystem.Fortune> rich = StockMarketSystem.RichList(12);
        if (rich.Count == 0) return;
        var people = page.BeginPanel(PageWidth);
        people.AddCardHead(PageWidth, CoIcon("owner"), LM.Get("company_rich_families"), WideKit.Gold, LM.Get("company_rich_families_hint"));
        var families = people.BeginInset(PageWidth);
        const float count = 26f;
        families.AddLedgerHeader(LM.Get("company_col_family"), Cell.Text(LM.Get("company_col_realm"), null, realm, TextAnchor.MiddleLeft),
            Cell.Text(LM.Get("company_col_firms"), null, count), Cell.Text(LM.Get("company_col_wealth"), null, worth));
        for (int i = 0; i < rich.Count; i++)
        {
            StockMarketSystem.Fortune fortune = rich[i];
            CompanyRealm host = fortune.host;
            families.AddLedgerRow(i, fortune.group ? WideKit.Gold : null, null,
                $"{i + 1}. " + string.Format(LM.Get("company_owner_family"), fortune.name) + (fortune.group ? " ★" : ""), WideKit.Value, false,
                host == null ? null : () => ShowRealm(host, Page.Influence),
                Cell.Text(host?.ShortName ?? "", WideKit.Soft, realm, TextAnchor.MiddleLeft), Cell.Text(fortune.companies.ToString(), WideKit.Value, count),
                Cell.Text(Money(fortune.wealth), WideKit.Gold, worth));
        }
    }

    // ───────── 股市 ─────────
    private void DrawStocks(AutoVertLayoutGroup page)
    {
        page.AddPageTitle(PageWidth, LM.Get("company_page_stocks"), LM.Get("company_stocks_sub"));
        if (StockMarketSystem.Exchanges.Count == 0)
        {
            page.AddEmptyCard(PageWidth, "stock_none", LM.Get("stock_none_hint"));
            return;
        }
        StockExchangeData mine = StockMarketSystem.ExchangeOf(_realm);
        foreach (StockExchangeData exchange in StockMarketSystem.Exchanges.OrderByDescending(item => item == mine).ThenByDescending(item => item.index).Take(8))
        {
            CompanyRealm realm = StockMarketSystem.HostOf(exchange);
            if (realm == null) continue;
            IList<float> history = exchange.history ?? new List<float>();
            float change = StockMarketSystem.Change(history);
            var card = page.BeginPanel(PageWidth, exchange == mine);
            card.AddCardHead(PageWidth, CoIcon("page_stocks"), string.Format(LM.Get("stock_exchange_title"), realm.Name),
                exchange == mine ? WideKit.Gold : WideKit.Cyan,
                string.Format(LM.Get("stock_exchange_header"), Mathf.RoundToInt(exchange.index), StockMarketSystem.ChangeText(change),
                    Date.getYearsSince(exchange.since)));
            if (exchange != mine)
            {
                card.BeginButtonStrip(PageWidth).AddPixelButton(LM.Get("stock_view_exchange"), Tone.Plain, () => ShowRealm(realm, Page.Stocks));
                continue;
            }
            if (history.Count >= 2) card.AddBlockChart(PageWidth, history, history.Max() * 1.1f, change >= 0f ? WideKit.Green : "#E05A4F", 32f);
            List<CompanyData> listed = CompanySystem.All.Where(company => company.listed && CompanySystem.HostOf(company) == realm)
                .OrderByDescending(company => company.price).Take(30).ToList();
            if (listed.Count == 0)
            {
                card.AddParagraph(PageWidth, LM.Get("stock_no_listed"), 6, WideKit.Muted);
                continue;
            }
            var table = card.BeginInset(PageWidth);
            const float price = 34f, move = 34f, cap = 40f;
            table.AddLedgerHeader(LM.Get("company_col_name"), Cell.Text(LM.Get("stock_col_price"), null, price),
                Cell.Text(LM.Get("stock_col_change"), null, move), Cell.Text(LM.Get("stock_col_cap"), null, cap));
            for (int i = 0; i < listed.Count; i++)
            {
                CompanyData target = listed[i];
                float delta = StockMarketSystem.Change(target.prices);
                string name = target.short_name + (CompanySystem.IsCharter(target) ? " " + LM.Get("company_tag_charter").ColorString(WideKit.Gold) : "");
                table.AddLedgerRow(i, null, CompanyIcon(target), name, WideKit.Value, false, () => Show(target),
                    Cell.Text(target.price.ToString("0.0"), WideKit.Value, price),
                    Cell.Text(StockMarketSystem.ChangeText(delta), delta >= 0f ? WideKit.Green : WideKit.Red, move),
                    Cell.Text(Money(target.price * StockMarketSystem.Shares), WideKit.Gold, cap));
            }
        }
    }
}
