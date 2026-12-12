using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 宗族总览：页头(开族始祖 · 立族之年) → 大族一段(等第、恩义、施加影响，见 .House) → 主指标(在世/历代(世家写族众/谱上)、门第、田产、居官) → 门第(世家另列族众、势力、
// 荫户、部曲、坞堡) | 世系 → 门第走势 → 田产 | 族人分布 → 显赫族人
public partial class SpecificClanWindow
{
    private const int OverviewRows = 5, NotableCount = 6;
    // 门第走势上的横线：世家线(30)与丙、乙、甲等的分界
    private static readonly float[] PedigreeGuides = { GentrySystem.EnterAt, 40f, 55f, 70f };

    private void DrawOverview(AutoVertLayoutGroup page)
    {
        PersonalClanIdentity founder = SpecificClanManager.getPerson(_sc.founder);
        page.AddPageHeader(PageWidth, LM.Get("clan_page_overview"),
            founder == null ? null : string.Format(LM.Get("clan_overview_founder_chip"), founder.name),
            Year(_sc.established_timestamp));

        // 在位皇室不评门第，没有这一段
        if (_ruling == null && _sc.gentry_assessed) DrawHouse(page);

        List<ClanLandHoldingView> holdings = LandEconomySystem.GetSpecificClanHoldings(_sc);
        float share = holdings.Sum(holding => holding.Share);
        int officials = _living.Count(OnOffice);
        (string standing, string standingHex) = _standing;
        // 世家另记族众(远支旁系，见 GentrySystem.Kin)：头一格写族众、注谱上在世的人数
        int members = GentrySystem.Members(_sc, _living.Count);
        page.AddKpiRow(PageWidth,
            members > _living.Count
                ? (string.Format(LM.Get("clan_kpi_kin"), UIHelper.ShortCount(_living.Count)), UIHelper.ShortCount(members), WideKit.Green)
                : (string.Format(LM.Get("clan_kpi_living"), UIHelper.ShortCount(_people.Count)), UIHelper.ShortCount(_living.Count),
                    _living.Count > 0 ? WideKit.Green : WideKit.Red),
            (LM.Get("clan_kpi_pedigree"), _sc.gentry_assessed && _ruling == null
                ? Mathf.RoundToInt(GentrySystem.Pedigree(_sc)).ToString() : "—", standingHex),
            (string.Format(LM.Get("clan_kpi_land"), share.ToString("0.#")), string.Format(LM.Get("clan_kpi_cities"), holdings.Count),
                WideKit.Cyan),
            (LM.Get("clan_kpi_officials"), string.Format(LM.Get("clan_kpi_people"), officials), WideKit.Gold));
        DrawPopulationHint(page);

        var top = page.BeginColumns(PageWidth);
        DrawPedigreeCard(top.BeginColumnCard(UIHelper.PageColumnWidth, LM.Get("clan_card_pedigree"), WideKit.Gold,
            _sc.gentry && _sc.gentry_since >= 0d ? string.Format(LM.Get("clan_card_pedigree_since"), Year(_sc.gentry_since)) : null,
            "ui/icons/iconKingdom"), standing, standingHex);
        DrawLineageCard(top.BeginColumnCard(UIHelper.PageColumnWidth, LM.Get("clan_card_lineage"), WideKit.Gold,
            LM.Get("clan_card_lineage_more"), "ui/icons/iconFamily"));

        DrawTrendCard(page);
        DrawCourtCard(page);

        var middle = page.BeginColumns(PageWidth);
        var land = middle.BeginColumnCard(UIHelper.PageColumnWidth, LM.Get("clan_card_land"), WideKit.Gold,
            string.Format(LM.Get("clan_kpi_cities"), holdings.Count), "ui/icons/iconMoney");
        if (holdings.Count == 0) land.AddParagraph(UIHelper.PageColumnWidth, LM.Get("clan_overview_no_land"), 7, WideKit.Muted);
        int index = 0;
        foreach (ClanLandHoldingView holding in holdings.OrderByDescending(holding => holding.Share).Take(OverviewRows))
            land.AddValueRow(UIHelper.PageColumnWidth, index++, holding.CityName,
                $"{holding.Share:0.#}% · " + string.Format(LM.Get("clan_overview_city_rank"), holding.Rank),
                holding.Rank == 1 ? WideKit.Gold : WideKit.Green);

        var spread = middle.BeginColumnCard(UIHelper.PageColumnWidth, LM.Get("clan_card_spread"), WideKit.Gold, null,
            "ui/icons/iconCity");
        List<(City city, int recorded, int unrecorded)> places = GentrySystem.PopulationPlaces(_sc, _living);
        var byCity = places.Take(OverviewRows).ToList();
        if (byCity.Count == 0) spread.AddParagraph(UIHelper.PageColumnWidth, LM.Get("label_none"), 7, WideKit.Muted);
        index = 0;
        foreach ((City city, int recorded, int unrecorded) in byCity)
            spread.AddValueRow(UIHelper.PageColumnWidth, index++, city == null ? LM.Get("clan_population_unknown") : city.GetCityName(),
                string.Format(LM.Get("clan_kpi_people"), UIHelper.ShortCount(recorded + unrecorded)), WideKit.Cyan);
        int rest = places.Skip(OverviewRows).Sum(place => place.recorded + place.unrecorded);
        if (rest > 0)
            spread.AddValueRow(UIHelper.PageColumnWidth, index, LM.Get("clan_population_other_cities"),
                string.Format(LM.Get("clan_kpi_people"), UIHelper.ShortCount(rest)), WideKit.Cyan);
        if (GentrySystem.UnrecordedMembers(_sc, _living.Count) > 0)
            spread.AddParagraph(UIHelper.PageColumnWidth, LM.Get("clan_population_places_hint"), 6, WideKit.Muted);

        List<PersonalClanIdentity> notables = _living.OrderByDescending(OnOffice).ThenByDescending(Renown)
            .ThenBy(person => person.generation).Take(NotableCount).ToList();
        if (notables.Count == 0) return;
        var card = page.BeginCard(PageWidth, LM.Get("clan_card_notables"), WideKit.Gold, LM.Get("clan_card_notables_hint"),
            "ui/icons/iconKings");
        DrawTiles(card, notables.Select(person => (ClanRelation.NONE, person)), 2, Page.Biography);
    }

    // 族人现在在哪座城(虚拟族人按并入时所在的城)
    private static string CityName(PersonalClanIdentity person)
    {
        return GentrySystem.MemberCity(person)?.GetCityName();
    }

    private void DrawPopulationHint(AutoVertLayoutGroup page)
    {
        int unrecorded = GentrySystem.UnrecordedMembers(_sc, _living.Count);
        if (unrecorded <= 0) return;
        page.AddParagraph(PageWidth, string.Format(LM.Get("clan_population_hint"),
            UIHelper.ShortCount(GentrySystem.Members(_sc, _living.Count)), UIHelper.ShortCount(_living.Count),
            UIHelper.ShortCount(unrecorded)), 6, WideKit.Muted);
    }

    private void DrawPedigreeCard(AutoVertLayoutGroup card, string standing, string standingHex)
    {
        float width = UIHelper.PageColumnWidth;
        int index = 0;
        card.AddValueRow(width, index++, LM.Get("clan_pedigree_status"), standing, standingHex);
        // 在位皇室不评门第(见 GentrySystem)，存着的门第分是登基前的旧数，不显示
        if (_sc.gentry_assessed && _ruling == null)
        {
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_seat"), GentrySystem.JunWang(_sc), WideKit.Gold);
            float pedigree = GentrySystem.Pedigree(_sc);
            ColorUtility.TryParseHtmlString(WideKit.Orange, out Color orange);
            UIHelper.AddBarRow(card, width - 12f, LM.Get("clan_pedigree_score").ColorString(WideKit.Muted),
                Mathf.RoundToInt(pedigree).ToString().ColorString(WideKit.Orange), pedigree / 100f, orange);
            // 官·田·商三足(见 GentrySystem.Legs)：门第里官爵先世、田产、家资各占几分，悬停看全部分项
            if (_sc.gentry_parts != null)
            {
                (float office, float land, float wealth) = GentrySystem.Legs(_sc);
                var legs = card.AddValueRow(width, index++, LM.Get("gentry_legs_title"),
                    string.Format(LM.Get("gentry_legs_value"), office.ToString("0"), land.ToString("0"), wealth.ToString("0")), WideKit.Cyan);
                UIHelper.AttachTextTooltip(legs.gameObject, "clan_parts_" + _sc.id, LM.Get("gentry_parts_title"),
                    string.Join("\n", GentrySystem.PartIds.Select((id, i) => $"{GentrySystem.Term("gentry_part_" + id, _sc)} {GentrySystem.Part(_sc, i):0.#}")));
            }
            DrawPeerageRows(card, width, ref index);
            if (GentrySystem.IsLanded(_sc)) DrawGentryReach(card, width, ref index);
        }
        Empire patron = _sc.gentry_patron_empire_id >= 0 ? ModClass.EMPIRE_MANAGER?.get(_sc.gentry_patron_empire_id) : null;
        if (patron?.data != null && !patron.isRekt())
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_patron"), patron.GetEmpireName(), WideKit.Value);
        if (_sc.HasHistoryEmpire())
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_empire"), _sc.empire_name, WideKit.Red);
        if (!_sc.gentry_assessed || _ruling != null)
            card.AddParagraph(width, LM.Get("clan_pedigree_unassessed_hint"), 6, WideKit.Muted);
    }

    // 世爵(见 GentrySystem.Peerage)、宗子(点开看世系表)、同源各支挂世家之名的是哪一支、几年没人出仕
    private void DrawPeerageRows(AutoVertLayoutGroup card, float width, ref int index)
    {
        SpecificClan house = GentrySystem.GreatHouse(_sc);
        if (house != null && house != _sc)
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_house"), GentrySystem.JunWang(house), WideKit.Gold, () => ShowBranch(house));
        if (_sc.house?.peerage is { } peerage)
        {
            bool held = GentrySystem.HoldsPeerage(_sc);
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_peerage"), held
                    ? string.Format(LM.Get(peerage.perpetual ? "clan_pedigree_peerage_perpetual" : "clan_pedigree_peerage_value"),
                        GentrySystem.PeerageName(_sc), peerage.generation)
                    : string.Format(LM.Get("clan_pedigree_peerage_ended"), GentrySystem.PeerageName(_sc)),
                held ? WideKit.Orange : WideKit.Muted);
        }
        if (GentrySystem.HeadOf(house ?? _sc) is { } head)
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_head"), string.Format(LM.Get("clan_pedigree_head_value"), head.name,
                (house ?? _sc).house.heads.Count), WideKit.Gold, () => GentryLineageWindow.Open(house ?? _sc));
        float idle = GentrySystem.IsLanded(_sc) ? GentrySystem.IdleYears(_sc) : 0f;
        if (idle >= 1f)
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_idle"), string.Format(LM.Get("clan_pedigree_idle_value"), Mathf.RoundToInt(idle)),
                idle >= GentryHouseRules.IdleGrace ? WideKit.Red : WideKit.Value);
    }

    // 在朝(见 GentrySystem.Politics)：本族在中枢的人与官；没有人在中枢不画
    private void DrawCourtCard(AutoVertLayoutGroup page)
    {
        List<(PersonView person, string office)> held = GentrySystem.IsLanded(_sc)
            ? GentrySystem.SeatsOf(GentrySystem.RealmOf(_sc), _sc) : new List<(PersonView person, string office)>();
        if (held.Count == 0) return;
        var card = page.BeginCard(PageWidth, LM.Get("clan_card_court"), WideKit.Gold,
            string.Format(LM.Get("clan_court_chip"), held.Count), "ui/icons/company/patron");
        int index = 0;
        // 在中枢的族人按人认(纯净地图下的数据官员没有实体：点开宗族窗的本人概览)
        foreach ((PersonView person, string office) in held.Take(6))
        {
            PersonView target = person;
            card.AddValueRow(PageWidth, index++, office, person.Name, WideKit.Gold, () =>
            {
                if (target.Body != null) UIHelper.actorClick(target.Body);
                else if (target.Identity != null) ShowFor(target.Identity, Page.Profile);
            });
        }
    }

    // 世家的声势(见 GentrySystem.Kin)：族众与上限、势力、荫户、部曲、坞堡
    private void DrawGentryReach(AutoVertLayoutGroup card, float width, ref int index)
    {
        City seat = GentrySystem.Seat(_sc);
        int cap = Mathf.RoundToInt(Mathf.Max(GentrySystem.KinCap(_sc, seat), _living.Count));
        card.AddValueRow(width, index++, LM.Get("clan_pedigree_kin"),
            string.Format(LM.Get("clan_pedigree_kin_value"), UIHelper.ShortCount(GentrySystem.Members(_sc, _living.Count)),
                UIHelper.ShortCount(cap)), WideKit.Green);
        card.AddValueRow(width, index++, LM.Get("clan_pedigree_influence"),
            Mathf.RoundToInt(GentrySystem.Influence(_sc)).ToString(), WideKit.Gold);
        // 产业：家资合计(商号、庄园积蓄、庄园作价、承办分成)、自家作坊商号几处、承办官办厂几处(见 GentrySystem.Wealth)
        int firms = CompanySystem.All.Count(company => company.clan_id == _sc.id && !company.state);
        int contracts = CompanySystem.All.Count(company => company.state && company.contractor_clan_id == _sc.id);
        card.AddValueRow(width, index++, LM.Get("clan_pedigree_estate"), string.Format(LM.Get("clan_pedigree_estate_value"),
            UIHelper.ShortCount((long)GentrySystem.Wealth(_sc)), UIHelper.ShortCount((long)_sc.gentry_purse), firms, contracts), WideKit.Cyan);
        int sheltered = GentrySystem.ShelteredBy(_sc);
        if (sheltered > 0)
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_sheltered"),
                string.Format(LM.Get("clan_kpi_people"), UIHelper.ShortCount(sheltered)), WideKit.Cyan);
        int retainers = GentrySystem.Retainers(_sc);
        if (retainers > 0)
            card.AddValueRow(width, index++, LM.Get("clan_pedigree_retainers"),
                string.Format(LM.Get("clan_pedigree_retainers_value"), UIHelper.ShortCount(retainers)), WideKit.Orange);
        if (seat != null && GentrySystem.FortressOf(seat) == _sc)
            card.AddValueRow(width, index++, LM.Get("gentry_fortress_mark"),
                string.Format(LM.Get("clan_pedigree_fortress_value"), GentrySystem.FortressFactor(seat).ToString("0.00")), WideKit.Value);
    }

    // 世系：出自哪一支、分出了哪些支；点了到支派页看
    private void DrawLineageCard(AutoVertLayoutGroup card)
    {
        float width = UIHelper.PageColumnWidth;
        int index = 0;
        SpecificClan parent = _sc.parent_clan_id >= 0 ? SpecificClanManager.Get(_sc.parent_clan_id) : null;
        card.AddValueRow(width, index++, LM.Get("clan_lineage_from"),
            parent == null ? LM.Get("clan_lineage_root") : BranchName(parent), "#C9A7E8",
            parent == null ? null : () => ShowBranch(parent));
        List<SpecificClan> subs = SpecificClanManager._specificClans.ToList()
            .Where(clan => clan != null && clan.parent_clan_id == _sc.id).OrderBy(clan => clan.established_timestamp).ToList();
        foreach (SpecificClan sub in subs.Take(OverviewRows - 1))
        {
            SpecificClan target = sub;
            int living = sub.LivingPeople.Count;
            card.AddValueRow(width, index++, BranchName(sub),
                living > 0 ? $"{Reason(sub)} · " + string.Format(LM.Get("clan_kpi_people"), living) : LM.Get("clan_branch_extinct"),
                living > 0 ? WideKit.Soft : WideKit.Muted, () => ShowBranch(target));
        }
        if (subs.Count > OverviewRows - 1)
            card.AddValueRow(width, index, string.Format(LM.Get("clan_lineage_more"), subs.Count - (OverviewRows - 1)), "",
                WideKit.Muted, () => Go(Page.Branches));
        else if (subs.Count == 0)
            card.AddParagraph(width, LM.Get("clan_lineage_no_branch"), 6, WideKit.Muted);
        UIHelper.MakeClickable(card.gameObject, () => Go(Page.Branches));
    }

    private void ShowBranch(SpecificClan clan)
    {
        _branch = clan;
        _page = Page.Branches;
        Refresh(resetScroll: true);
    }

    // 门第走势：每年一柱(近 80 年)，横线是世家线与各等分界
    private void DrawTrendCard(AutoVertLayoutGroup page)
    {
        List<int> years = _sc.pedigree_years ?? new List<int>();
        List<int> values = _sc.pedigree_values ?? new List<int>();
        int count = Mathf.Min(years.Count, values.Count);
        // 没评过门第、或门第不到 20 的寒门(不记走势，见 GentrySystem.TrendFloor)，不画这张卡
        if (count == 0 && (!_sc.gentry_assessed || _ruling != null ||
                           !_sc.gentry && GentrySystem.Pedigree(_sc) < GentrySystem.TrendFloor)) return;
        var card = page.BeginCard(PageWidth, LM.Get("clan_card_trend"), WideKit.Gold,
            count == 0 ? null : string.Format(LM.Get("clan_card_trend_span"), count), "ui/icons/iconMoneyFlow");
        if (count < 2)
        {
            card.AddParagraph(PageWidth, LM.Get("clan_trend_waiting"), 7, WideKit.Muted);
            return;
        }
        List<float> series = values.Take(count).Select(value => (float)value).ToList();
        card.AddColumnChart(PageWidth, series, 100f, WideKit.Orange, 36f, PedigreeGuides);
        int high = series.IndexOf(series.Max()), low = series.IndexOf(series.Min());
        card.AddParagraph(PageWidth, string.Format(LM.Get("clan_trend_summary"), years[0], years[count - 1],
            values[high], years[high], values[low], years[low]), 6, WideKit.Muted);
    }
}
