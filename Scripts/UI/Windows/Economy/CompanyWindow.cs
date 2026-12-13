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
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 公司窗口(用户 2026-11-25 "像素的建筑附上公司的名字可以点开查看经营业务""可股票和股市"；2026-12-13 照 Tasks/ui-mockups/full/c09~c11.png 换统一外壳)：
//   · 格局(CompanyWindow.Landscape.cs)：各行业一张饼，点一行右边看头几家、行情，下面是谁的钱；「天下」列各国工商，点一国改看它；
//   · 名录(同上)：本国各家，可按性质、行业、财阀筛，可搜；
//   · 公司详情(CompanyWindow.Firm.cs)：概况、厂区、大事；特许公司另一套(CompanyWindow.Charter.cs)：概况、治下、大事；
//   · 城市(CompanyWindow.Cities.cs)：各城按产值/官办占/家数上色，点城看本城各家；
//   · 势力(CompanyWindow.Influence.cs)：财阀、特许公司、皇商、外国资本、国家资本；
//   · 财富榜、股市(CompanyWindow.Stocks.cs)。
// 古代(商号的年代)界面里叫"商号"、"官办"(见 CompanyRules.forms)。
// 帝国与不在帝国里的王国(独立王国、部落、附庸、殖民地、军阀)都有自己的商号、公司(见 CompanyRealm)；王国没有财阀、外资。
// 入口：国情、帝国窗口，厂区小窗口里的公司一行，地图上点公司的厂区，城市窗口的「工商」一行
public partial class CompanyWindow : ShellWindow<CompanyWindow>, IShellRealm
{
    private enum Page { Company, Realm, Rich, Stocks, Industry, Influence, Cities }

    private static int _pendingCompany = -1;
    private static long _pendingEmpire = -1L, _pendingKingdom = -1L;
    private static long _pendingCity = -1L;
    private static int _pendingPage = -1;

    private Page _page = Page.Industry;
    // 各页自己的小签、翻页与搜索
    private int _tab, _turn, _turnSide;
    private string _search = "", _sector, _filter = "", _influence = "";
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
        ResetPage();
        _pendingPage = -1;
    }

    private void Prepare()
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

    public Kingdom ShellRealm => _realm?.Core;

    private void ResetPage()
    {
        _tab = _turn = _turnSide = 0;
        _search = _filter = "";
        _sector = null;
        _groupFilter = -1L;
    }

    private void Go(Page page)
    {
        _page = page;
        ResetPage();
        Refresh();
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

    // 名录只看一家财阀旗下的、只看一个行业的
    private void ShowGroup(long clanId)
    {
        _page = Page.Realm;
        ResetPage();
        _groupFilter = clanId;
        Refresh();
    }

    private void ShowTrade(string sector)
    {
        _page = Page.Realm;
        ResetPage();
        _sector = sector;
        Refresh();
    }

    private void Tab(int tab)
    {
        _tab = tab;
        _turn = _turnSide = 0;
        Refresh();
    }

    private void Turn(int page)
    {
        _turn = page;
        Refresh();
    }

    private static int Pages(int count, int size) => Mathf.Max(1, (count + size - 1) / size);

    private static int Clamp(int page, int count, int size) => Mathf.Clamp(page, 0, Pages(count, size) - 1);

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
        : TradeIcon(company.sector);

    internal static Sprite TradeIcon(string type) => Icon("ui/icons/factories/" + type, "ui/icons/citydev/factory");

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
    private static (string text, Color32 color) Tag(CompanyData company)
    {
        if (CompanySystem.IsCharter(company)) return (LM.Get("company_tag_charter"), ShellColors.Gold);
        bool shop = CompanyRules.FormOf(company).guild;
        if (company.state) return (LM.Get(shop ? "company_tag_state_shop" : "company_tag_state"), ShellColors.Cyan);
        if (company.foreign_empire_id >= 0) return (LM.Get("company_tag_foreign"), ShellColors.Orange);
        if (company.group_clan_id >= 0) return (LM.Get("company_tag_group"), ShellColors.Gold);
        if (CompanySystem.Licensed(company)) return (LM.Get("company_tag_licensed"), ShellColors.Gold);
        return (LM.Get(shop ? "company_tag_shop" : "company_tag_private"), ShellColors.Tab);
    }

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

    private void Toast(string error)
    {
        if (error != null) WorldTip.showNow(LM.Get(error), false, "top", 3f);
        Refresh();
    }

    // 份额的配色：头几家各一色，余下的并作一段灰
    private static readonly Color32[] Palette =
    {
        ShellColors.Hex(0xA5432F), ShellColors.Hex(0x3F5F93), ShellColors.Hex(0xB08A3E), ShellColors.Hex(0x4A7F86), ShellColors.Hex(0x6D4A7C)
    };
    private static readonly Color32 Rest = ShellColors.Hex(0x3A3D33);

    private static Color32 Shade(int index) => index < Palette.Length ? Palette[index] : Rest;

    // 排好的几家照次序上色成饼：头 named 家各一块，余下一块灰
    private static List<(float, Color32, Sprite)> Slices(IEnumerable<float> shares, int named = 4)
    {
        List<float> all = shares.ToList();
        var parts = all.Take(named).Select((share, i) => (share, Shade(i), (Sprite)null)).ToList();
        if (all.Count > named) parts.Add((all.Skip(named).Sum(), Rest, null));
        return parts;
    }

    // 饼图旁的一行图例：色条、图标、名目、数(高 32)
    private static void Legend(Pane pane, float x, float y, float width, Color32 color, Sprite icon, string name, string value, string tip = null,
        UnityAction action = null)
    {
        pane.Fill(x, y, 4f, 32f, color);
        pane.Line(x + 10f, y + 2f, width - 10f, icon, name, value, null, tip, action);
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
    // 悬停国旗看的那几笔：政体年份、上市、官办、财阀、外资占几成
    private string RealmFacts()
    {
        if (_realm == null) return null;
        Regime regime = _realm.Core?.GetRegime();
        var lines = new List<string>
        {
            string.Format(LM.Get("company_rail_year"), regime == null ? "" : CompositeEmpireService.GetRegimeName(regime.type), Date.getCurrentYear()),
            $"{Word("company_kpi_count")} {Unit("company_unit_firms", _own.Count)}",
            $"{Word("company_kpi_state")} {Pct(ShareOf(company => company.state))}"
        };
        if (ShopEra)
        {
            lines.Add($"{LM.Get("company_kpi_guilds")} {Unit("company_unit_count", GuildCount)}");
            lines.Add($"{LM.Get("company_kpi_licensed")} {Unit("company_unit_firms", _own.Count(CompanySystem.Licensed))}");
        }
        else
        {
            lines.Add($"{LM.Get("company_kpi_listed")} {Unit("company_unit_firms", ListedCount)}");
            if (_realm.IsEmpire)
            {
                lines.Add($"{LM.Get("company_kpi_group")} {Pct(ShareOf(company => company.group_clan_id >= 0))}");
                lines.Add($"{LM.Get("company_kpi_foreign")} {Pct(ShareOf(company => company.foreign_empire_id >= 0))}");
            }
        }
        return string.Join("\n", lines);
    }

    protected override void DrawRail()
    {
        Prepare();
        Kingdom core = _realm?.Core;
        bool realm = core?.data != null;
        RailNavItem Item(Page page, string icon, string label, string tip, int count) => new()
        {
            Id = page.ToString(), Label = LM.Get(label), Icon = CoIcon(icon), Tip = tip, Count = realm && count > 0 ? count.ToString() : null, Open = () => Go(page)
        };
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Nation = ShellArt.Nation(core), Flag = realm ? KingdomFlagSystem.FlagPicture(core) ?? KingdomFlagSystem.BadgePicture(core) : null,
            Icon = realm ? null : CoIcon("page_rich"), Name = realm ? _realm.ShortName : Word("company_window"),
            Line = realm ? Word("company_window") + " " + Unit("company_unit_firms", _hosted.Count)
                : LM.Get("company_window_world") + " " + Unit("company_unit_firms", CompanySystem.All.Count),
            Title = realm ? _realm.Name : null, Facts = RealmFacts()
        }, (_page == Page.Company ? Page.Realm : _page).ToString(), new[]
        {
            Item(Page.Industry, "page_landscape", "company_nav_landscape", Word("company_landscape_sub"), _trades.Count),
            Item(Page.Realm, "page_registry", "company_nav_directory", Word("company_page_directory"), _hosted.Count),
            Item(Page.Cities, "page_cities", "company_page_cities", Word("company_cities_sub"), _books.Count),
            Item(Page.Influence, "page_influence", "company_page_influence", Word("company_influence_sub"), 0),
            Item(Page.Rich, "page_rich", "company_page_rich", LM.Get("company_rich_sub"), 0),
            Item(Page.Stocks, "page_stocks", "company_page_stocks", LM.Get("company_stocks_sub"), ListedCount)
        });
    }

    protected override void DrawPage(Pane page)
    {
        switch (_page)
        {
            case Page.Company:
                if (CompanySystem.IsCharter(_company)) DrawCharter(page);
                else DrawCompany(page);
                break;
            case Page.Realm:
                DrawDirectory(page);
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

    // 没有东西可画：一张空卡，悬停看缘由
    private static void Nothing(Pane page, float top, string key)
    {
        Pane card = page.Card(0f, top, page.W, page.H - top);
        card.Empty("factory", LM.Get(key));
        card.Hit(0f, 0f, card.W, card.H, null, LM.Get(key), LM.Get(key + "_hint"));
    }
}
