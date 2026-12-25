using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 国家的几扇独立窗口(制度、科技、政体)的左栏：抬头同帝国 / 国情窗口，目录里别的项点了转到那一页，自己这扇亮着
public static class RealmNav
{
    public const string Institutions = "empire_page_institutions", Technology = "empire_page_technology", Regime = "kov_open_regime";

    private static Empire EmpireOf(Kingdom kingdom)
    {
        Empire empire = kingdom.GetEmpire();
        return empire?.data != null && empire.CoreKingdom == kingdom && !empire.isRekt() && !empire.IsArchived() ? empire : null;
    }

    public static void Draw(RealmShell shell, Kingdom kingdom, string current)
    {
        Empire empire = EmpireOf(kingdom);
        string facts = string.Join("\n", new[]
        {
            kingdom.GetRegime() is { } regime ? LM.Get("kov_regime") + "  " + BannerSystem.RegimeName(kingdom, LM.Get("regime_type_" + regime.type)) : null,
            LM.Get("kov_culture") + "  " + CultureService.GetRealmCulture(kingdom).GetCultureTranslate()
        }.Where(line => line != null));
        shell.DrawRail(kingdom, empire != null ? empire.GetEmpireName() : kingdom.GetKingdomFullName(), facts,
            string.Format(LM.Get("annals_years"), RealmAge.Years(kingdom)), current, Items(kingdom, empire));
    }

    private static IEnumerable<RailNavItem> Items(Kingdom kingdom, Empire empire)
    {
        // 竖屏的底栏五类处处一样：照两扇国家窗口的整份目录，点了翻到那边去
        if (TallLayout.On)
            return empire != null ? EmpireWindow.Directory(empire, id => EmpireWindow.Open(empire, id))
                : KingdomOverviewWindow.Directory(kingdom, id => KingdomOverviewWindow.Open(kingdom, id));
        RailNavItem Page(string id, string key, string icon) => new()
        {
            Id = id, Label = UIHelper.LocalizeOrRaw(key), Icon = ShellArt.Icon(icon), Tip = RailNav.TipOf(id),
            Open = () =>
            {
                if (empire != null) EmpireWindow.Open(empire, id);
                else KingdomOverviewWindow.Open(kingdom, id);
            }
        };
        RailNavItem Link(string id, string icon, UnityAction open, bool visible = true) => new()
        {
            Id = id, Label = LM.Get(id), Icon = ShellArt.Icon(icon), Tip = RailNav.TipOf(id), Open = open, Visible = visible
        };
        RailNavItem regime = Link(Regime, "token", () => RegimeWindow.Open(kingdom));
        RailNavItem institutions = Link(Institutions, "bamboo", () =>
        {
            if (empire != null) InstitutionWindow.Open(empire);
            else InstitutionWindow.Open(kingdom);
        });
        RailNavItem technology = Link(Technology, "compass", () => TechWindow.Open(kingdom));
        RailNavItem diplomacy = Link("diplomacy_window", "hu", () => DiplomacyWindow.Open(kingdom)), market = Link("market_window", "market", () => MarketWindow.Open(kingdom));
        RailNavItem company = Link("company_landscape_button", "factory", () => CompanyWindow.OpenRealm(kingdom), CompanySystem.RealmLine(CompanyRealm.Of(kingdom)) != null);
        return empire != null
            ? new[]
            {
                Page("", "empire_page_overview", "seal"), Page("empire_finance", "empire_page_treasury", "cash_coins"), Page("empire_members", "empire_members", "banners"),
                Page("empire_bureau", "empire_page_bureau", "palace"), Page("affairs_page", "affairs_page", "governance"), Page("empire_scales", "empire_scales", "sentencing"),
                Page("empire_law", "empire_law", "edict"), regime, institutions, technology, Page("empire_military", "empire_military", "military"), diplomacy, market, company,
                Page("past_emperors", "annals_title", "tablet")
            }
            : new[]
            {
                Page("realm_summary", "realm_summary", "seal"), Page("empire_page_bureau", "empire_page_bureau", "palace"), Page("affairs_page", "affairs_page", "governance"),
                Page("empire_decision_scale", "empire_decision_scale", "sentencing"), Page("kov_open_law", "kov_open_law", "edict"), regime, institutions, technology,
                Page("kingdom_military", "kingdom_military", "military"), Page("kcl_page", "kcl_page", "title"), diplomacy, market, company, Page("annals_title", "annals_title", "tablet")
            };
    }
}

// 一个文化在天下的分量：主文化是它的城、奉它的国与帝国、按份额折的人口；一次扫完各文化，同一帧里反复要不重扫
public sealed class CultureCensus
{
    public sealed class Entry
    {
        public string Culture;
        public int Cities, People;
        public readonly List<Kingdom> Realms = new();
        public readonly List<Empire> Empires = new();
    }

    private static CultureCensus _last;
    private static int _frame = -1;

    public readonly Dictionary<string, Entry> All = new(StringComparer.Ordinal);
    public int Cities;

    public static CultureCensus Take()
    {
        if (_last != null && _frame == Time.frameCount) return _last;
        _frame = Time.frameCount;
        return _last = new CultureCensus();
    }

    public Entry Of(string culture)
    {
        culture ??= "";
        if (!All.TryGetValue(culture, out Entry entry)) All[culture] = entry = new Entry { Culture = culture };
        return entry;
    }

    private CultureCensus()
    {
        foreach (City city in World.world?.cities ?? Enumerable.Empty<City>())
        {
            if (city?.data == null || city.isRekt()) continue;
            string culture = CultureService.GetMainCulture(city, initialize: false);
            if (!CultureService.IsValidCulture(culture)) continue;
            Entry entry = Of(culture);
            entry.Cities++;
            entry.People += city.getPopulationPeople();
            Cities++;
        }
        foreach (Kingdom kingdom in World.world?.kingdoms ?? Enumerable.Empty<Kingdom>())
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || !(kingdom.cities?.Count > 0)) continue;
            string culture = CultureService.GetRealmCulture(kingdom);
            if (CultureService.IsValidCulture(culture)) Of(culture).Realms.Add(kingdom);
        }
        foreach (Empire empire in ModClass.EMPIRE_MANAGER ?? Enumerable.Empty<Empire>())
        {
            if (empire?.data == null || empire.IsArchived() || empire.isRekt()) continue;
            string culture = CultureService.GetEmpireDefaultCulture(empire);
            if (CultureService.IsValidCulture(culture)) Of(culture).Empires.Add(empire);
        }
        foreach (Entry entry in All.Values) entry.Realms.Sort((a, b) => (b.cities?.Count ?? 0).CompareTo(a.cities?.Count ?? 0));
    }
}

// 文化一家的几扇窗口(概况、制度树、科技、典籍、族群)：左栏都是文化纹章 + 同一份目录
public static class CultureNav
{
    public const string Overview = "culture_nav_overview", Tree = "culture_nav_tree", Tech = "culture_nav_tech", Books = "culture_books_title", Species = "culture_nav_species",
        All = "culture_nav_all";

    public static void Draw(RealmShell shell, string culture, string current, int books = 0)
    {
        bool known = CultureService.IsValidCulture(culture);
        CultureCensus.Entry entry = CultureCensus.Take().Of(culture);
        var head = new RealmShell.RailHead
        {
            Centered = true, Icon = known ? CultureIcons.Get(culture) : ShellArt.Icon("open_book"),
            Nation = known ? (Color32)culture.GetCultureColor() : ShellArt.DefaultNation,
            Name = known ? culture.GetCultureTranslate() : LM.Get(Species),
            Line = known ? string.Format(LM.Get("culture_nav_line"), entry.Realms.Count, entry.Cities) : null,
            Foot = new List<(Sprite, string, UnityAction, string)> { (ShellArt.Icon("list"), LM.Get("culture_nav_switch"), () => CultureInfoWindow.Open(culture, All), null) }
        };
        if (known && CultureTraitWindow.CanEdit(culture))
            head.Foot.Add((ShellArt.Icon("seal"), LM.Get("language_traits"), () => CultureTraitWindow.Open(culture), LM.Get("trait_edit_tip")));
        RailNavItem Item(string id, string icon, UnityAction open, int count = 0) => new()
        {
            Id = id, Label = LM.Get(id), Icon = ShellArt.Icon(icon), Open = open, Count = count > 0 ? count.ToString() : null, Visible = known || id == Species
        };
        shell.DrawRail(head, current, new[]
        {
            Item(Overview, "governance", () => CultureInfoWindow.Open(culture, Overview)), Item(Tree, "bamboo", () => CultureInfoWindow.Open(culture, Tree)),
            Item(Tech, "compass", () => TechWindow.Open(culture)), Item(Books, "open_book", () => CultureBooksWindow.Open(culture), books),
            Item(Species, "people", () => CultureSpeciesPairWindow.Open(culture))
        });
    }

    public static void OpenCity(City city)
    {
        if (city?.data == null || city.isRekt()) return;
        SelectedMetas.selected_city = city;
        ScrollWindow.showWindow("city");
    }

    // 文化卡一片：纹章、名、制度线、等级、几国几城；marked 那张亮着，tag 写在右上
    public static void Grid(Pane pane, IReadOnlyList<string> cultures, string marked, string tag, Action<string> pick, string keep)
    {
        const int columns = 4;
        const float tall = 92f, gap = 8f;
        CultureCensus census = CultureCensus.Take();
        int rows = (cultures.Count + columns - 1) / columns;
        Pane list = pane.Scroll(0f, 0f, pane.W, pane.H, rows * (tall + gap) - gap, keep);
        float width = (list.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < cultures.Count; i++)
        {
            string culture = cultures[i];
            bool on = string.Equals(culture, marked, StringComparison.Ordinal);
            InstitutionCultureRanking ranking = InstitutionSystem.GetCultureRanking(culture);
            CultureCensus.Entry entry = census.Of(culture);
            Pane cell = list.Cell(i % columns * (width + gap), i / columns * (tall + gap), width, tall, on);
            cell.Fill(2f, 2f, 4f, tall - 4f, culture.GetCultureColor());
            cell.Picture(CultureIcons.Get(culture), 12f, 18f, 56f, 56f);
            float left = 78f, wide = width - left - 8f;
            cell.Text(culture.GetCultureTranslate(), left, 8f, wide, 24f, on ? ShellColors.Gold : ShellColors.Text, 18f);
            cell.Text($"{ranking.LevelName} · {ranking.Advancement}", left, 34f, wide, 22f, ShellColors.Gold, 14f);
            string line = on && tag != null ? tag : entry.Cities > 0 || entry.Realms.Count > 0
                ? string.Format(LM.Get("culture_nav_line"), entry.Realms.Count, entry.Cities)
                : LM.Get("institution_culture_no_realm");
            cell.Text(line, left, 60f, wide, 22f, on && tag != null ? ShellColors.Orange : ShellColors.Muted, 14f);
            cell.Hit(0f, 0f, width, tall, () => pick(culture), culture.GetCultureTranslate(),
                LM.Get(InstitutionDefinitionRegistry.GetLineNameKey(ranking.Line)) + LM.Get("institution_line_label"));
        }
    }
}
