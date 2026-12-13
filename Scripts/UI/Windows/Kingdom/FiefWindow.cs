using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;

namespace EmpireCraft.Scripts.UI.Windows;

// 封地窗口(「卷册」宽窗口，用户 2026-12-11 定稿 Tasks/ui-mockups/county-wide.html)：西方叫伯爵领、周制叫采邑(见 WesternTitles 封地一节)。
//   · 左栏：封地名与文化 → 领主、现主人、归属年数、宣称 → 规矩；
//   · 右栏：宣称卡(被夺且旧领主还有宣称时：转正与失效两条进度) → 爵级(从封地往上四层，点开对应窗口) → 领主沿革。
public class FiefWindow : WideScrollWindow<FiefWindow>
{
    private static long _pending = -1L;
    private City _city;

    public static void Open(City city)
    {
        if (city?.data == null || city.isRekt()) return;
        _pending = city.getID();
        ScrollWindow.showWindow(nameof(FiefWindow));
    }

    protected override void OnOpen()
    {
        _city = World.world.cities.get(_pending) ?? SelectedMetas.selected_city;
    }

    private bool Valid => _city?.data != null && !_city.isRekt() && WesternTitles.KindOf(_city) != WesternTitles.FiefKind.None;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static string L(string key) => LM.Get(key);

    private static bool Caiyi(City city) => WesternTitles.KindOf(city) == WesternTitles.FiefKind.Caiyi;

    // 四层的叫法：西方 伯爵领/公爵领/王国/帝国，周制 采邑/封国/王土/天子
    private static string LayerName(City city, int level) => L(Caiyi(city)
        ? level switch { 0 => "fief_caiyi", 1 => "fief_fengguo", 2 => "fief_wangtu", _ => "fief_tianzi" }
        : level switch { 0 => "fief_county", 1 => "fief_duchy", 2 => "fief_kingdom", _ => "fief_empire" });

    private static string Years(int years) => string.Format(L("fief_years"), Math.Max(0, years));

    // ───────── 左栏 ─────────
    protected override void DrawRail(AutoVertLayoutGroup rail)
    {
        if (!Valid) return;
        City city = _city;
        float width = UIHelper.RailWidth - 8f;
        Kingdom lord = WesternTitles.LordOf(city);
        bool lost = lord != null && lord != city.kingdom;
        float claimLeft = WesternTitles.ClaimYearsLeft(city);

        var identity = rail.BeginRailCard(lost ? "FactionFrame" : "FactionFrame_dominate");
        identity.AddRailText((city.GetCityName() + LayerName(city, 0)).ColorString(WideKit.Gold), 10, 14f, wrap: true);
        string culture = CultureService.GetMainCulture(city, false);
        identity.AddRailText(((CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : L("label_none")))
            .ColorString(WideKit.Soft), 7, 10f);

        var stats = rail.BeginRailCard();
        int row = 0;
        stats.AddRailRow(width, L("fief_lord"), Alive(lord) ? lord.GetKingdomName() : L("fief_vacant"), WideKit.Gold, row++);
        stats.AddRailRow(width, L("fief_owner"), city.kingdom.GetKingdomName(), lost ? WideKit.Red : WideKit.Value, row++);
        stats.AddRailRow(width, L(lost ? "fief_occupied" : "fief_held"), Years((int)WesternTitles.OwnerYears(city)), WideKit.Value, row++);
        stats.AddRailRow(width, L("fief_claim"), claimLeft >= 0f ? lord.GetKingdomName() : L("fief_no_claim"),
            claimLeft >= 0f ? WideKit.Orange : WideKit.Green, row);

        var count = rail.BeginRailCard();
        row = 0;
        PersonView leader = city.LeaderPerson();
        count.AddRailRow(width, L("fief_count"), leader.Exists ? leader.Name : L("fief_vacant"), WideKit.Value, row++);
        if (FiefMap.PrivateText(city) is string troops)
            count.AddRailRow(width, L("fief_private"), troops, RoyalPower.PrivateTroops(city) > 0 ? WideKit.Orange : WideKit.Green, row++);
        if (RoyalPower.SeatOf(city) is City seat && seat != city)
            count.AddRailRow(width, L("fief_over"), seat.GetCityName(), WideKit.Red, row++);
        if (FiefFeud.Opponent(city) is City foe) count.AddRailRow(width, L("fief_feud"), foe.GetCityName(), WideKit.Red, row++);
        (string power, string powerHex) = RoyalPower.Text(city.kingdom);
        if (power != null) count.AddRailRow(width, L("royal_power"), power, powerHex, row);

        var rules = rail.BeginRailCard();
        rules.AddRailText(L("fief_rules").ColorString(WideKit.Gold), 8, 11f);
        rules.AddRailText(string.Format(L("fief_rules_text"), WesternTitles.LordYears, WesternTitles.ClaimYears).ColorString(WideKit.Soft),
            7, 40f, wrap: true);
    }

    // ───────── 右栏 ─────────
    protected override void DrawPage(AutoVertLayoutGroup page)
    {
        if (!Valid)
        {
            page.AddEmptyCard(PageWidth, "fief_none", L("fief_none_hint"));
            return;
        }
        City city = _city;
        page.AddPageHeader(PageWidth, LayerName(city, 0), city.GetCityName());
        try
        {
            DrawClaim(page, city);
            var columns = page.BeginColumns(PageWidth);
            DrawLadder(columns.BeginColumnCard(UIHelper.PageColumnWidth, L("fief_ladder")), city);
            DrawHistory(columns.BeginColumnCard(UIHelper.PageColumnWidth, L("fief_history")), city);
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogError($"封地窗口绘制失败({city.data?.name}): {exception}");
        }
    }

    private static void DrawClaim(AutoVertLayoutGroup page, City city)
    {
        float left = WesternTitles.ClaimYearsLeft(city);
        Kingdom lord = WesternTitles.LordOf(city);
        if (left < 0f || lord == null) return;
        string lordName = lord.GetKingdomName(), ownerName = city.kingdom.GetKingdomName();
        var card = page.BeginCard(PageWidth, L("fief_claim"), WideKit.Red, string.Format(L("fief_claim_head"), lordName));
        float held = WesternTitles.OwnerYears(city);
        float lostYears = WesternTitles.ClaimYears - left;
        card.AddBarRow(PageWidth, 0, string.Format(L("fief_bar_settle"), ownerName), held / WesternTitles.LordYears,
            $"{held:0} / {WesternTitles.LordYears}", WideKit.Value, WideKit.Red, "#1B1E17", labelWidth: 80f, barWidth: 140f);
        card.AddBarRow(PageWidth, 1, L("fief_bar_expire"), lostYears / WesternTitles.ClaimYears,
            $"{lostYears:0} / {WesternTitles.ClaimYears}", WideKit.Value, WideKit.Orange, "#1B1E17", labelWidth: 80f, barWidth: 140f);
        card.AddParagraph(PageWidth, string.Format(L("fief_claim_note"), ownerName, WesternTitles.LordYears, lordName), 6, WideKit.Muted);
    }

    private static void DrawLadder(AutoVertLayoutGroup card, City city)
    {
        float width = UIHelper.PageColumnWidth;
        int row = 0;
        // 往上：天子/帝国 → 王土/王国 → 封国/公爵领 → 本城
        Empire empire = city.kingdom.GetEmpire();
        if (empire != null && !empire.isRekt() && Alive(empire.CoreKingdom))
        {
            bool show = Caiyi(city) || !WesternTitles.StyledAsKingdom(empire);
            if (show)
            {
                string value = empire.GetEmpireFullName();
                if (!Caiyi(city))
                    value += " · " + L(PapacySystem.IsCrowned(empire) ? "fief_crowned" : "fief_uncrowned");
                Kingdom core = empire.CoreKingdom;
                card.AddValueRow(width, row++, LayerName(city, 3), value, WideKit.Value, () => KingdomOverviewWindow.Open(core), 40f);
            }
        }
        EmpireCore empireCore = city.GetEmpireCore();
        if (empireCore != null)
        {
            Empire legit = EmpireCoreManager.GetLegitimateEmpire(empireCore);
            string holder = legit != null && !legit.isRekt() ? legit.GetEmpireFullName() : L("fief_vacant");
            card.AddValueRow(width, row++, LayerName(city, 2), $"{RealmNamingSystem.CoreName(empireCore)} · {holder}", WideKit.Value, () =>
            {
                EmpireCraftMetaTypeLibrary.selected_empireCore = empireCore;
                ScrollWindow.showWindow(nameof(EmpireCoreWindow));
            }, 40f);
        }
        KingdomTitle title = city.GetTitle();
        if (title?.data != null && !title.isRekt())
        {
            Kingdom holder = title.main_kingdom;
            card.AddValueRow(width, row++, LayerName(city, 1),
                $"{title.data.name} · {(Alive(holder) ? holder.GetKingdomName() : L("fief_vacant"))}", WideKit.Value, () =>
                {
                    EmpireCraftMetaTypeLibrary.selected_kingdomTitle = title;
                    ScrollWindow.showWindow(nameof(KingdomTitleWindow));
                }, 40f);
        }
        Kingdom owner = city.kingdom;
        card.AddValueRow(width, row, LayerName(city, 0), $"{city.GetCityName()} · {owner.GetKingdomName()}", WideKit.Gold,
            () => KingdomOverviewWindow.Open(owner), 40f);
        card.AddParagraph(width, L("fief_ladder_hint"), 6, WideKit.Muted);
    }

    private static void DrawHistory(AutoVertLayoutGroup card, City city)
    {
        float width = UIHelper.PageColumnWidth;
        var history = city.GetOrCreate().county_history;
        if (history == null || history.Count == 0)
        {
            card.AddParagraph(width, L("label_none"), 7, WideKit.Muted);
            return;
        }
        for (int i = 0; i < history.Count; i++)
        {
            FiefEvent entry = history[i];
            int years = Date.getYearsSince(entry.at);
            string when = years <= 0 ? L("court_log_this_year") : string.Format(L("court_log_years_ago"), years);
            string text = entry.kind switch
            {
                WesternTitles.EventTaken => string.Format(L("fief_ev_taken"), entry.who, entry.from),
                WesternTitles.EventRegained => string.Format(L("fief_ev_regained"), entry.who),
                WesternTitles.EventAbolished => string.Format(L("fief_ev_abolished"), entry.who),
                _ => string.Format(L("fief_ev_lord"), entry.who)
            };
            string hex = entry.kind == WesternTitles.EventTaken ? WideKit.Red
                : entry.kind == WesternTitles.EventAbolished ? WideKit.Muted : WideKit.Soft;
            card.AddTimelineRow(width, i, when, text, hex);
        }
    }
}
