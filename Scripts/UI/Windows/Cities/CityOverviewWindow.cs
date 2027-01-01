using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 城市窗口(2026-12-13 照 Tasks/ui-mockups/full/d01~d05)：不管从哪里点一座城都开这里(见 CityWindowRedirectPatch)。
// 原版城市窗口的长清单、村镇与厂区小窗口、城貌小窗口、文化地名历史都收进来，一事一页：
//   概况、人口(本文件)；财政、产业、土地(CityOverviewWindow.Economy.cs)；营建、村镇、地名(CityOverviewWindow.Build.cs)。
// 封地、谋划、天下等另有窗口的，左栏或卡上直接打开；原版窗口里的书籍、装备、家族等，左栏「原版界面」进去
public partial class CityOverviewWindow : ShellWindow<CityOverviewWindow>, IShellRealm
{
    public const string Overview = "overview", People = "people", Fiscal = "fiscal", Industry = "industry", Land = "land", Build = "build",
        Villages = "villages", Names = "names";

    private static long _pendingCity = -1L;
    private static string _pendingPage, _pendingSite;
    private static int _pendingTab;

    private long _cityId = -1L;
    private string _page = Overview;
    private int _tab, _turn;
    // 村镇页选中的一处：s12 = 村镇 12，f3 = 厂区 3
    private string _site;
    // 地名页手动添进来、还没起名的文化
    private HashSet<string> _added = new();

    private City Town => _cityId >= 0L && World.world?.cities?.get(_cityId) is { data: not null } city && !city.isRekt() ? city : null;

    public Kingdom ShellRealm => Town?.kingdom is { data: not null } kingdom && !kingdom.isRekt() && !kingdom.isNeutral() ? kingdom : null;

    public static void Open(City city, string page = null, int tab = 0)
    {
        if (city?.data == null || city.isRekt()) return;
        SelectedMetas.selected_city = city;
        Show(city.data.id, page ?? Overview, tab, null);
    }

    // 点地图上的村镇、厂区：开村镇页并选中那一处；不归哪座城的也看得了
    public static void OpenSite(string site, City city)
    {
        if (city != null) SelectedMetas.selected_city = city;
        Show(city?.data?.id ?? -1L, Villages, 0, site);
    }

    private static void Show(long city, string page, int tab, string site)
    {
        _pendingCity = city;
        _pendingPage = page;
        _pendingTab = tab;
        _pendingSite = site;
        ScrollWindow.showWindow(nameof(CityOverviewWindow));
    }

    protected override void OnOpen()
    {
        _cityId = _pendingPage != null ? _pendingCity : SelectedMetas.selected_city?.data?.id ?? -1L;
        _page = _pendingPage ?? Overview;
        _tab = _pendingTab;
        _site = _pendingSite;
        _turn = 0;
        _added = new HashSet<string>();
        _pendingPage = _pendingSite = null;
        _pendingTab = 0;
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    public override void OnNormalDisable()
    {
        base.OnNormalDisable();
        DropPreview();
    }

    private void Turn(string page, int tab = 0)
    {
        _page = page;
        _tab = tab;
        _turn = 0;
        Refresh();
    }

    // 窗口里换看另一座城(点图上的邻城)
    private void Visit(City city)
    {
        _cityId = city.data.id;
        SelectedMetas.selected_city = city;
        _site = null;
        _added = new HashSet<string>();
        ClaimTargetMap.ForgetViews();
        Turn(_page, _tab);
    }

    private static void Say(string text)
    {
        if (!string.IsNullOrEmpty(text)) WorldTip.showNow(text, false, "top", 3f);
    }

    private static string Money(double amount) => MoneyDisplay.Format(amount);
    private static string Count(double amount) => UIHelper.ShortCount(amount);

    private static Color32 Sign(double value) => value >= 0d ? ShellColors.Green : ShellColors.Red;

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        City city = Town;
        var window = GetComponent<ScrollWindow>();
        if (window?.titleText != null) window.titleText.text = city == null ? LM.Get("CityOverviewWindow Title") : city.GetCityName();
        Kingdom kingdom = ShellRealm;
        if (city == null)
        {
            Shell.DrawRail(new RealmShell.RailHead
            {
                Centered = true, Icon = ShellArt.Icon("houses"), Name = LM.Get("settlement_unowned"), Line = "", Nation = ShellArt.DefaultNation
            }, Villages, new[]
            {
                new RailNavItem { Id = Villages, Label = LM.Get("cityw_villages"), Icon = ShellArt.Icon("houses"), Open = Refresh }
            });
            return;
        }
        RailNavItem Page(string id, string icon, string count = null) => new()
        {
            Id = id, Label = LM.Get("cityw_" + id), Icon = ShellArt.Icon(icon), Count = count, Open = () => Turn(id)
        };
        int sites = RuralSettlementSystem.InCity(city).Count + FactorySystem.Count(city);
        int books = LibrarySystem.In(city).Count;
        bool fief = WesternTitles.KindOf(city) != WesternTitles.FiefKind.None;
        var foot = new List<(Sprite, string, UnityAction, string)>();
        if (kingdom != null)
            foot.Add((KingdomFlagSystem.FlagPicture(kingdom) ?? KingdomFlagSystem.BadgePicture(kingdom), kingdom.GetKingdomName(),
                () => KingdomOverviewWindow.Open(kingdom), kingdom.GetKingdomFullName()));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("city"), Nation = ShellArt.Nation(kingdom), Name = city.GetCityName(), Line = Standing(city),
            Title = LM.Get("cityw_locate"), Open = () => Locate(city), Foot = foot,
            Rename = text =>
            {
                Rename(city, text);
                this.Later(Refresh);
            }
        }, _page, new[]
        {
            Page(Overview, "city"), Page(People, "people"), Page(Fiscal, "cash_coins"), Page(Industry, "factory"), Page(Land, "farmland"),
            Page(Build, "wall"), Page(Villages, "houses", sites > 0 ? sites.ToString() : null), Page(Names, "tablet"),
            new RailNavItem
            {
                Id = "books", Label = LM.Get("library_city"), Icon = ShellArt.Icon("open_book"), Leaves = true, Count = books.ToString(), Visible = books > 0,
                Open = () => CultureBooksWindow.Open(city)
            },
            new RailNavItem
            {
                Id = "fief", Label = LM.Get("fief_tab"), Icon = ShellArt.Icon("token"), Leaves = true, Visible = fief, Open = () => FiefWindow.Open(city)
            },
            new RailNavItem
            {
                Id = "vanilla", Label = LM.Get("cityw_vanilla"), Icon = ShellArt.Icon("book"), Leaves = true, Tip = LM.Get("cityw_vanilla_tip"),
                Open = () => CityWindowRedirectPatch.OpenVanilla(city)
            }
        });
    }

    // 都城、陪京，其余写"城"
    internal static string Standing(City city) =>
        MultiCapitalSystem.IsJing(city) && MultiCapitalSystem.JingNameOf(city) is { Length: > 0 } jing ? jing
        : city.kingdom?.capital == city ? LM.Get("cityw_capital") : LM.Get("cityw_town");

    private static void Locate(City city)
    {
        ScrollWindow.hideAllEvent();
        World.world.locatePosition(city.city_center);
    }

    protected override void DrawPage(Pane page)
    {
        City city = Town;
        if (city == null && _page != Villages)
        {
            page.Empty("city", LM.Get("city_style_none"));
            return;
        }
        switch (_page)
        {
            case People: DrawPeople(page, city); break;
            case Fiscal: DrawFiscal(page, city); break;
            case Industry: DrawIndustry(page, city); break;
            case Land: DrawLand(page, city); break;
            case Build: DrawBuild(page, city); break;
            case Villages: DrawVillages(page, city); break;
            case Names: DrawNames(page, city); break;
            default: DrawOverview(page, city); break;
        }
    }

    private static readonly (string, bool, UnityAction)[] NoChips = Array.Empty<(string, bool, UnityAction)>();

    private static float Head(Pane page, City city, (string text, bool on, UnityAction action)[] chips = null)
    {
        bool seat = city.kingdom?.capital == city || MultiCapitalSystem.IsJing(city);
        var facts = new List<(string, string, Color32, string)>();
        if (seat) facts.Add(("crown", Standing(city), ShellColors.Gold, null));
        facts.Add(("people", Count(city.getPopulationPeople()), ShellColors.Text, LM.Get("cityw_population")));
        facts.Add(("calendar", city.getFoundedDate(), ShellColors.Muted, LM.Get("cityw_founded") + (string.IsNullOrEmpty(city.data.founder_name)
            ? "" : "\n" + string.Format(LM.Get("cityw_founder"), city.data.founder_name))));
        return RealmShell.Head(page, chips ?? NoChips, facts.ToArray());
    }

    // ───────── 概况 ─────────
    private void DrawOverview(Pane page, City city)
    {
        float top = Head(page, city);
        Pane plan = page.WholeCard(0f, top, 586f, 438f, LM.Get("cityw_plan"), "city");
        DrawTownView(plan, 11f, 45f, 564f, 382f, city);
        if (PureMapMode.Enabled) plan.Button(LM.Get("cityw_panorama"), 490f, 7f, 85f, 30f, () => OpenPlan(city));

        DrawLeader(page.WholeCard(598f, top, 400f, 172f, LM.Get("cityw_leader"), "diet"), city);
        DrawState(page.WholeCard(598f, top + 184f, 400f, 254f, LM.Get("cityw_state"), "list"), city);

        float low = top + 450f, tall = 722f - low;
        DrawResidents(page.WholeCard(0f, low, 375f, tall, LM.Get("cityw_residents"), "people"), city);
        DrawClans(page.WholeCard(387f, low, 375f, tall, LM.Get("city_great_clans"), "gentry"), city, 3);
        DrawClaims(page.WholeCard(774f, low, 224f, tall, LM.Get("cityw_claims"), "title"), city);
    }

    private static void OpenPlan(City city)
    {
        ScrollWindow.hideAllEvent();
        CityPlanScreen.Open(city);
    }

    // ── 城郭图：平面图算一次几十到上百毫秒，城没改动就一直用这张；纯净地图没开时画四邻简图
    private static Texture2D _preview;
    private static Sprite _previewSprite;
    private static string _previewKey;

    private static void DropPreview()
    {
        if (_previewSprite != null) Destroy(_previewSprite);
        if (_preview != null) Destroy(_preview);
        _previewSprite = null;
        _preview = null;
        _previewKey = null;
    }

    private void DrawTownView(Pane pane, float x, float y, float width, float height, City city)
    {
        string key = $"{city.data.id}|{CityPlanEditing.PlanKey(city)}|{CityPlanEditing.Revision}";
        if (_preview == null || _previewKey != key)
        {
            DropPreview();
            _preview = CityPlanEditing.RenderPreview(city, out int _, out int _, out int _, out int _, out int _);
            if (_preview != null)
            {
                _preview.filterMode = FilterMode.Point;
                _previewSprite = Sprite.Create(_preview, new Rect(0f, 0f, _preview.width, _preview.height), new Vector2(0.5f, 0.5f), 1f);
                _previewKey = key;
            }
        }
        if (_previewSprite == null)
        {
            LandMap.Town(pane, x, y, width, height, "city_home", city, LM.Get("mini_map_zoom_hint"), null, Visit);
            return;
        }
        Pane frame = pane.Cell(x, y, width, height);
        frame.Picture(_previewSprite, 4f, 4f, width - 8f, height - 8f);
        frame.Hit(0f, 0f, width, height, () => OpenPlan(city), LM.Get("cityw_panorama"), CityPlanEditing.Summary(city));
    }

    // ── 守臣
    private void DrawLeader(Pane card, City city)
    {
        PersonView leader = city.LeaderPerson();
        bool vacant = !leader.Alive;
        card.Avatar(leader, 11f, 45f, 72f, null, vacant ? null : () => ShellPeople.Open(leader), city.kingdom);
        string post = CityLeaders.Seat(city)?.GetOfficeName(city);
        if (string.IsNullOrEmpty(post)) post = LM.Get("village_statistics_leader");
        card.Text(vacant ? LM.Get("office_vacant") : leader.Name, 94f, 46f, 290f, 24f, vacant ? ShellColors.Orange : ShellColors.Text, 18f);
        card.Text(post, 94f, 70f, 290f, 22f, ShellColors.Gold, 15f);
        if (!vacant)
            card.Text(string.Join(" · ", new[] { ShellPeople.Rank(leader), ShellPeople.Peerage(leader), Tenure(city, leader) }
                .Where(part => !string.IsNullOrEmpty(part))), 94f, 93f, 290f, 22f, ShellColors.Muted, 14f);
        const float wide = (378f - 12f) / 3f;
        card.Button(LM.Get("shell_open_person"), 11f, 127f, wide, 34f, () => ShellPeople.Open(leader), true, !vacant);
        bool can = CityLeaders.DataMode(city);
        card.Button(LM.Get("cityw_replace"), 17f + wide, 127f, wide, 34f, () =>
        {
            CityLeaders.Vacate(city);
            CityLeaders.Fill(city);
            Refresh();
        }, true, can, LM.Get("cityw_replace"), LM.Get(can ? "cityw_replace_tip" : "cityw_need_pure_map"));
        card.Button(LM.Get("scheme_page"), 23f + 2f * wide, 127f, wide, 34f,
            () => KingdomOverviewWindow.Open(city.kingdom, KingdomOverviewWindow.Schemes), true, ShellRealm != null);
    }

    private static string Tenure(City city, PersonView leader)
    {
        LeaderEntry last = city.data.past_rulers?.LastOrDefault();
        return last != null && last.id == leader.Id
            ? string.Format(LM.Get("cityw_tenure"), Mathf.Max(0, Date.getYearsSince(last.timestamp_ago)))
            : string.Format(LM.Get("cityw_age"), leader.Age);
    }

    // ── 城况
    private void DrawState(Pane card, City city)
    {
        CityPopulationData data = CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Get(city) : null;
        const float wide = (378f - 8f) / 2f;
        string growth = null;
        if (data != null)
        {
            CityPopulationSystem.GrowthFactors factors = CityPopulationSystem.GetGrowthFactors(city, data);
            growth = $"{LM.Get("city_pop_growth")} {factors.BirthRate - factors.DeathRate:+0.0%;-0.0%;0.0%}";
        }
        card.Stat(11f, 45f, wide, 48f, "people", LM.Get("cityw_population"), Count(city.getPopulationPeople()), null, growth, () => Turn(People));
        long cash = city.GetTreasuryBalance();
        card.Stat(19f + wide, 45f, wide, 48f, "cash_coins", LM.Get("cityw_coffer"), Money(cash), Sign(cash), LM.Get("ruler_money"), () => Turn(Fiscal));
        card.Stat(11f, 99f, wide, 48f, "ingots", LM.Get("cityw_income"), data == null ? "-" : Money(data.last_income), ShellColors.Gold,
            LM.Get("city_pop_income"), () => Turn(Industry));
        CityStabilityData state = CityStabilitySystem.State(city);
        card.Stat(19f + wide, 99f, wide, 48f, "shield", LM.Get("cityw_garrison"), state == null ? "-" : CityStabilitySystem.GarrisonText(city), null,
            LM.Get("city_garrison"), () => Turn(Fiscal, 1));
        const float at = 155f;
        float calm = state == null ? 0f : CityStabilitySystem.Effective(city);
        card.Meter(11f, at, 378f, "heat_flag", LM.Get("cityw_calm"), calm / 100f, calm >= 50f ? ShellColors.Green : ShellColors.Red,
            state == null ? "-" : $"{calm:0}", 48f, 44f, state?.pressure_detail ?? "", () => Turn(Fiscal, 1));
        bool known = AdministrativeControlSystem.Known(city);
        float control = AdministrativeControlSystem.Get(city);
        card.Meter(11f, at + 30f, 378f, "edict", LM.Get("cityw_control"), control, ShellColors.Gold, known ? $"{control:P0}" : "-", 48f, 44f,
            AdministrativeControlSystem.Describe(city) ?? "", () => Turn(Fiscal, 1));
        string culture = CultureService.GetMainCulture(city, false);
        float spread = CultureRadiation.Ready ? CultureRadiation.Share(city, culture) : -1f;
        card.Meter(11f, at + 60f, 378f, "edification", LM.Get("cityw_edification"), Mathf.Max(0f, spread), ShellColors.Cyan,
            spread < 0f ? "-" : $"{spread:P0}", 48f, 44f, string.IsNullOrEmpty(culture) ? "" : culture.GetCultureTranslate(), () => Turn(People));
    }

    // ── 饼图配色：阶层、文化、地权按次序取
    private static readonly Color32[] Palette =
    {
        ShellColors.Hex(0xB8893A), ShellColors.Hex(0x6E8F4E), ShellColors.Hex(0x4F7C8C), ShellColors.Hex(0xA5532F), ShellColors.Hex(0x7E6596),
        ShellColors.Hex(0x9A8F6A), ShellColors.Hex(0x5C6A94), ShellColors.Hex(0x8C4A5C), ShellColors.Hex(0x4E7A63), ShellColors.Hex(0x6B6F66)
    };

    private static Color32 Hue(int index) => Palette[index % Palette.Length];

    private static List<(string name, float share)> Shares<TKey>(Dictionary<TKey, float> counts, Func<TKey, string> name)
    {
        float total = counts?.Values.Sum() ?? 0f;
        return total <= 0f ? new List<(string, float)>()
            : counts.Where(pair => pair.Value > 0f).OrderByDescending(pair => pair.Value).Select(pair => (name(pair.Key), pair.Value / total)).ToList();
    }

    // 一张环饼加旁边的名单；radius 是饼半径(格)
    private static void PieList(Pane card, float x, float y, float width, float height, int radius, string middle, List<(string name, float share)> shares,
        string scroll)
    {
        if (shares.Count == 0)
        {
            card.Text(LM.Get("label_none"), x, y, width, height, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float side = (2 * radius + 6) * 2f;
        card.Pie(shares.Select((part, i) => (part.share, Hue(i), (Sprite)null)).ToList(), x, y + (height - side) / 2f, radius, radius / 2, ShellArt.Icon(middle));
        float left = x + side + 10f, wide = width - side - 10f;
        Pane list = card.Scroll(left, y, wide, height, shares.Count * 26f, scroll);
        float first = Mathf.Max(0f, (height - shares.Count * 26f) / 2f);
        for (int i = 0; i < shares.Count; i++)
        {
            list.Fill(0f, first + i * 26f + 7f, 12f, 12f, Hue(i));
            list.Text(shares[i].name, 18f, first + i * 26f, list.W - 64f, 26f, ShellColors.Text, 15f);
            list.Text($"{shares[i].share:P0}", list.W - 46f, first + i * 26f, 46f, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        }
    }

    private static List<(string name, float share)> Classes(City city) =>
        CityPopulationSystem.AbstractPopulationEnabled && CityPopulationSystem.Get(city) != null
            ? Shares(CityPopulationSystem.GetClassCounts(city), socialClass => socialClass.ToTranslate()) : new List<(string, float)>();

    private static List<(string name, float share)> Cultures(City city) =>
        CityPopulationSystem.AbstractPopulationEnabled && CityPopulationSystem.Get(city) != null
            ? Shares(CityPopulationSystem.GetCultureCounts(city), culture => string.IsNullOrEmpty(culture) ? "-" : culture.GetCultureTranslate())
            : CultureService.GetCityCultureShares(city, false)?.Where(pair => pair.Value > 0f).OrderByDescending(pair => pair.Value)
                .Select(pair => (pair.Key.GetCultureTranslate(), pair.Value / 100f)).ToList() ?? new List<(string, float)>();

    private void DrawResidents(Pane card, City city)
    {
        List<(string name, float share)> classes = Classes(city);
        bool byClass = classes.Count > 0;
        PieList(card, 11f, 45f, 353f, card.H - 54f, 39, byClass ? "people" : "calligraphy", byClass ? classes : Cultures(city), "city_residents");
        card.Hit(0f, 0f, card.W, 40f, () => Turn(People));
    }

    // ── 大族：族长、郡望、门第、田产占几成
    private static void DrawClans(Pane card, City city, int most)
    {
        List<SpecificClan> clans = GentrySystem.LeadingIn(city).Take(most).ToList();
        if (clans.Count == 0)
        {
            card.Empty("gentry", LM.Get("cityw_no_clans"));
            return;
        }
        float step = Mathf.Min(66f, (card.H - 54f) / most), width = card.W - 22f, middle = (step - 5f) / 2f;
        for (int i = 0; i < clans.Count; i++)
        {
            SpecificClan clan = clans[i];
            int stance = GentrySystem.Stance(clan, GentrySystem.RealmOf(clan));
            PersonView head = GentrySystem.HeadOf(clan)?.identity is { } identity ? PersonView.Of(-1L, identity) : default;
            float land = LandEconomySystem.ClanShare(city, clan);
            string feeling = LM.Get(stance > 0 ? "gentry_stance_loyal" : stance < 0 ? "gentry_stance_estranged" : "gentry_stance_neutral");
            Pane cell = card.Person(11f, 45f + i * step, width, step - 5f, head, GentrySystem.JunWang(clan), GentrySystem.Standing(clan), null, false, null,
                city.kingdom, () => SpecificClanWindow.ShowClan(clan), $"{LM.Get("city_land_owner")} {land:0.#}%", width - step - 130f);
            cell.Text(feeling, width - 108f, middle - 22f, 98f, 20f,
                stance > 0 ? ShellColors.Green : stance < 0 ? ShellColors.Red : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Bar(width - 108f, middle + 4f, 98f, 10f, (land / 100f, ShellColors.Gold));
        }
    }

    // ── 法理：王国法理、帝国法理、天下；迁都、陪京由君主下旨(见 RulerDecrees)
    private void DrawClaims(Pane card, City city)
    {
        KingdomTitle title = city.GetTitle();
        EmpireCore core = city.GetEmpireCore();
        EmpireCore lead = TianxiaSystem.LeadOf(city);
        void Row(float y, string icon, string text, string kind, UnityAction action)
        {
            bool none = string.IsNullOrEmpty(text);
            Pane cell = card.Cell(11f, y, 202f, 30f);
            cell.Icon(icon, 5f, 1f);
            cell.Text(none ? LM.Get("label_none") : text, 38f, 0f, 160f, 30f, none ? ShellColors.Locked : ShellColors.Text, 15f);
            cell.Hit(0f, 0f, 202f, 30f, none ? null : action, kind);
        }
        Row(45f, "title", title?.data?.name, LM.Get("cityw_claim_kingdom"), () =>
        {
            EmpireCraftMetaTypeLibrary.selected_kingdomTitle = title;
            ScrollWindow.showWindow(nameof(KingdomTitleWindow));
        });
        Row(78f, "imperial_seal", core == null ? null : RealmNamingSystem.CoreName(core), LM.Get("cityw_claim_empire"), () =>
        {
            EmpireCraftMetaTypeLibrary.selected_empireCore = core;
            ScrollWindow.showWindow(nameof(EmpireCoreWindow));
        });
        Row(111f, "sun", lead == null ? null : TianxiaSystem.Name(lead), LM.Get("tianxia_label"), () => TianxiaWindow.Open(lead));
        // 左边下旨迁都，右边当场迁(见 DirectCapital)
        Decree(card, 11f, 152f, city, RulerDecrees.MoveCapital, 156f);
        Kingdom court = DirectCapital.CourtOf(city);
        card.IconButton("palace", 173f, 152f, 40f, 33f, () =>
        {
            Say(DirectCapital.Move(court, city) ? string.Format(LM.Get("capital_move_done"), city.GetCityName()) : LM.Get("mil_failed"));
            Refresh();
        }, LM.Get("capital_move_title"), LM.Get("capital_move_here_tip"), enabled: DirectCapital.CanMove(court, city), red: true);
        Decree(card, 11f, 190f, city, MultiCapitalSystem.IsJing(city) ? RulerDecrees.RemoveJing : RulerDecrees.AddJing);
    }

    private void Decree(Pane card, float x, float y, City city, string id, float width = 202f)
    {
        Kingdom own = ShellRealm, realm = own?.GetEmpire()?.CoreKingdom ?? own;
        PersonView ruler = realm?.RulerPerson() ?? default;
        bool fit = ruler.Alive && RulerDecrees.Candidates(id, ruler).Contains(city);
        // 不归中央动的，看本国之主动不动得了(王国迁自己的都)
        if (!fit && own != null && own != realm && own.RulerPerson() is { Alive: true } local && RulerDecrees.Candidates(id, local).Contains(city))
            (realm, ruler, fit) = (own, local, true);
        int have = RulerDecrees.Authority(realm), need = RulerDecrees.MinAuthority(id);
        bool enough = have >= need;
        card.Button(LM.Get("plot_" + id), x, y, width, 33f, () =>
        {
            string refused = DecisionSystem.Launch(ruler, id, city.data.id);
            Say(LM.Get(refused ?? "cityw_decree_sent"));
            Refresh();
        }, true, fit && enough, LM.Get("plot_" + id), enough ? LM.Get(fit ? "plot_" + id + "_info_base" : "decision_outcome_unfit")
            : string.Format(LM.Get("affairs_need_authority"), need, have));
    }

    // ───────── 人口 ─────────
    private void DrawPeople(Pane page, City city)
    {
        float top = Head(page, city);
        CityPopulationData data = CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Get(city) : null;
        const float wide = (998f - 5f * 6f) / 6f;
        int people = city.getPopulationPeople();
        float at = 0f;
        void Stat(string icon, string label, string value, Color32? color = null, string tip = null)
        {
            page.Stat(at, top, wide, 52f, icon, label, value, color, tip);
            at += wide + 6f;
        }
        if (data != null)
        {
            CityPopulationSystem.GrowthFactors factors = CityPopulationSystem.GetGrowthFactors(city, data);
            float growth = factors.BirthRate - factors.DeathRate;
            Stat("people", LM.Get("cityw_population"), Count(people), null, string.Format(LM.Get("city_pop_scale_format"), people,
                CityPopulationSystem.Households(city), CityPopulationSystem.PeoplePerSlot(city)));
            Stat("houses", LM.Get("cityw_households"), Count(CityPopulationSystem.Households(city)), null,
                string.Format(LM.Get("city_pop_economy_scale_format"), CityPopulationSystem.PeoplePerSlot(city)));
            Stat("calendar", LM.Get("cityw_growth"), $"{growth:+0.0%;-0.0%;0.0%}", Sign(growth),
                string.Format(LM.Get("cityw_growth_tip"), $"{factors.BirthRate:P1}", $"{factors.DeathRate:P1}"));
            Stat("wheat", LM.Get("cityw_food"), $"{factors.FoodPerCapita:0.0}", factors.Famine ? ShellColors.Red : null,
                string.Format(LM.Get("city_pop_food_format"), factors.FoodPerCapita, factors.Famine ? LM.Get("city_pop_famine") : ""));
            Stat("axe", LM.Get("cityw_jobs"), data.last_workforce > 0f ? $"{Mathf.Clamp01(data.last_jobs / data.last_workforce):P0}" : "-", null,
                LM.Get("city_pop_employment"));
            Stat("flag", LM.Get("cityw_levied"), Count(data.levied), data.levied > 0f ? ShellColors.Orange : null, LM.Get("city_pop_legions"));
        }
        else
        {
            Stat("people", LM.Get("cityw_population"), people.ToString());
            Stat("houses", LM.Get("city_plan_kind_house"), $"{city.countBuildingsType("type_house", false)}/{city.status?.houses_max ?? 0}");
            Stat("list", LM.Get("cityw_capacity"), city.getPopulationMaximum().ToString());
        }

        float row = top + 64f;
        const float third = (998f - 24f) / 3f, tall = 290f;
        PieList(page.WholeCard(0f, row, third, tall, LM.Get("cityw_classes"), "people"), 11f, 45f, third - 22f, tall - 54f, 34, "people", Classes(city),
            "city_classes");
        string main = CultureService.GetMainCulture(city, false);
        Pane cultures = page.WholeCard(third + 12f, row, third, tall, LM.Get("cityw_cultures"), "calligraphy",
            string.IsNullOrEmpty(main) ? null : main.GetCultureTranslate());
        PieList(cultures, 11f, 45f, third - 22f, tall - 54f, 34, "calligraphy", Cultures(city), "city_cultures");
        (string strong, float strongShare) = CultureRadiation.Ready ? CultureRadiation.Dominant(city) : (null, 0f);
        if (!string.IsNullOrEmpty(strong))
            cultures.Hit(0f, 0f, third, 40f, null, LM.Get("cityw_edification"), $"{strong.GetCultureTranslate()} {strongShare:P0}");
        Pane species = page.WholeCard(2f * (third + 12f), row, third, tall, LM.Get("cityw_species"), "banners", city.getFounderSpecies()?.id is { } founder
            ? string.Format(LM.Get("cityw_founded_by"), LM.Get(founder)) : null);
        List<(string name, float share)> kinds = data != null ? Shares(CityPopulationSystem.GetSpeciesCounts(city), id => LM.Get(id))
            : new List<(string, float)>();
        PieList(species, 11f, 45f, third - 22f, tall - 88f, 28, "banners", kinds, "city_species");
        int rank = EthnicRankSystem.MainRank(city, out EthnicRankRules.Scheme scheme);
        if (scheme != EthnicRankRules.Scheme.None)
            species.Line(11f, tall - 37f, third - 22f, "list", LM.Get("city_ethnic_rank"), EthnicRankSystem.RankName(scheme, rank, city.kingdom?.GetEmpire()),
                rank == EthnicRankRules.Ruling ? ShellColors.Gold : rank == EthnicRankRules.Late ? ShellColors.Red : ShellColors.Text);
        else if (CasteSystem.CityText(city) is { text: not null } caste)
            species.Line(11f, tall - 37f, third - 22f, "gentry", LM.Get("caste_city_label"), caste.text, EmpireCraft.Scripts.UI.Shell.Pages.PageBits.Hex(caste.hex), CasteSystem.Ledger(CasteSystem.OrderOf(city)));

        row += tall + 12f;
        float rest = 722f - row;
        DrawJobs(page.WholeCard(0f, row, 560f, rest, LM.Get("cityw_employment"), "axe"), city, data);
        DrawLimits(page.WholeCard(572f, row, 426f, rest, LM.Get("cityw_people_tools"), "houses"), city);
    }

    private static void DrawJobs(Pane card, City city, CityPopulationData data)
    {
        UrbanEmploymentReport report = UrbanEmploymentSystem.GetReport(city);
        string stage = $"urban_production_stage_{report.Stage}";
        card.Line(11f, 45f, 538f, "water_wheel", LM.Get("city_production_stage"), LM.Get(stage), ShellColors.Gold,
            report.Stage > 0 ? LM.Get(stage + "_desc") : null);
        card.Meter(11f, 77f, 538f, "factory", LM.Get("city_workshop_employment"), report.Capacity > 0 ? report.Employed / (float)report.Capacity : 0f,
            ShellColors.Green, $"{report.Employed}/{report.Capacity}", 130f, 90f);
        const float wide = (538f - 18f) / 4f;
        (string icon, string key, int value)[] sources =
        {
            ("city", "cityw_job_buildings", report.Buildings), ("market", "cityw_job_merchants", report.Merchants),
            ("sailboat", "cityw_job_voyages", report.RecentVoyages), ("factory", "cityw_job_factories", report.Factories)
        };
        for (int i = 0; i < sources.Length; i++)
            card.Stat(11f + i * (wide + 6f), 113f, wide, 48f, sources[i].icon, LM.Get(sources[i].key), sources[i].value.ToString(), null,
                LM.Get("city_job_sources"));
        card.Line(11f, 171f, 538f, "people", LM.Get("city_worker_population"), report.Workers.ToString());
        card.Line(11f, 201f, 538f, "axe", LM.Get("city_job_seekers"), report.AvailableResidents.ToString());
        if (data != null && data.last_wage_inflow > 0f)
            card.Line(11f, 231f, 538f, "cash_coins", LM.Get("city_enterprise_wages"),
                string.Format(LM.Get("city_enterprise_wages_format"), Money(data.last_wage_inflow)), ShellColors.Gold);
    }

    private void DrawLimits(Pane card, City city)
    {
        const float width = 404f, half = (width - 8f) / 2f;
        bool on = city.GetMaxPopulationLimitStats();
        card.Line(11f, 47f, width, "houses", LM.Get("cityw_capacity"), Count(city.getPopulationMaximum()));
        card.Line(11f, 77f, width, "city", LM.Get("city_plan_kind_house"), $"{city.countBuildingsType("type_house", false)}/{city.status?.houses_max ?? 0}");
        // 人口：直接填数
        bool can = CityPopulationSystem.AbstractPopulationEnabled;
        card.Icon("people", 11f, 109f);
        card.Text(LM.Get("cityw_population"), 44f, 109f, 130f, 28f, ShellColors.Text, 15f);
        if (can)
        {
            string now = city.getPopulationPeople().ToString();
            card.Input(236f, 108f, 179f, 30f, now, null, text =>
            {
                // 没改过的不算：离开输入框也会交一回，这工夫人口可能已经涨了
                if (text == now || !int.TryParse(text, out int people) || people < 0) return;
                EmpireCraft.Scripts.GodPowers.CityResourcePowers.SetPopulation(city, people);
                Refresh();
            }, 8);
        }
        card.Icon("lock", 11f, 145f);
        card.Text(LM.Get("cityw_limit"), 44f, 145f, 130f, 28f, ShellColors.Text, 15f);
        card.Toggle(180f, 148f, on, () =>
        {
            if (on) city.CloseMaxPopulationLimit();
            else city.OpenMaxPopulationLimit();
            Refresh();
        }, LM.Get("population_limit_title"));
        if (on)
            card.Input(236f, 144f, 179f, 30f, city.GetMaxPopulation().ToString(), null, text =>
            {
                if (int.TryParse(text, out int limit) && limit > 0) city.SetMaxPopulation(limit);
                Refresh();
            }, 9);
        void Change(bool more)
        {
            EmpireCraft.Scripts.GodPowers.CityResourcePowers.ChangePopulation(city, more);
            Refresh();
        }
        card.Button(LM.Get("city_window_people_add"), 11f, 186f, half, 34f, () => Change(true), false, can);
        card.Button(LM.Get("city_window_people_remove"), 19f + half, 186f, half, 34f, () => Change(false), true, can);
    }
}
