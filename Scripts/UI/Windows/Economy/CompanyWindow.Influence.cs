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

// 公司窗口的「势力」页：财阀、特许公司、皇商、外国资本、国家资本，各是一个小签(没有的不列)
public partial class CompanyWindow
{
    private void DrawInfluence(Pane page)
    {
        if (_realm == null)
        {
            Nothing(page, 0f, "company_none");
            return;
        }
        List<ConglomerateData> houses = _realm.Conglomerates.OrderByDescending(item => item.share).ToList();
        List<CompanyData> charters = _hosted.Where(company => CompanySystem.IsCharter(company) && CompanySystem.CharterColony(company) != null).ToList();
        List<CompanyData> licensed = _own.Where(CompanySystem.Licensed).OrderByDescending(company => company.scale).ToList();
        List<(Empire empire, float share)> foreign = (_realm.ForeignControl ?? new Dictionary<long, float>()).OrderByDescending(pair => pair.Value)
            .Select(pair => (empire: ModClass.EMPIRE_MANAGER?.get(pair.Key), share: pair.Value)).Where(item => item.empire?.data != null).ToList();
        List<CompanyData> state = _own.Where(company => company.state).OrderByDescending(company => company.scale)
            .Concat(_own.Where(company => !company.state && company.state_share > 0f).OrderByDescending(company => company.state_share)).ToList();

        var kinds = new List<(string id, string name)>();
        if (houses.Count > 0) kinds.Add(("group", LM.Get("company_tag_group")));
        if (charters.Count > 0) kinds.Add(("charter", LM.Get("company_tag_charter")));
        if (licensed.Count > 0) kinds.Add(("licensed", LM.Get("company_tag_licensed")));
        if (foreign.Count > 0) kinds.Add(("foreign", LM.Get("company_tag_foreign")));
        if (state.Count > 0) kinds.Add(("state", KindName(1)));
        if (kinds.Count == 0)
        {
            Pane none = page.Card(0f, 0f, page.W, page.H);
            none.Empty("tower", LM.Get("company_influence_none"));
            none.Hit(0f, 0f, none.W, none.H, null, LM.Get("company_influence_none"), Word("company_influence_none_hint"));
            return;
        }
        string chosen = kinds.Any(kind => kind.id == _influence) ? _influence : kinds[0].id;
        float top = RealmShell.Head(page, kinds.Select(kind => (kind.name, kind.id == chosen, (UnityAction)(() =>
        {
            _influence = kind.id;
            _turn = 0;
            Refresh();
        }))).ToArray(), InfluenceFacts(charters.Count));
        switch (chosen)
        {
            case "group":
                DrawHouses(page, top, houses);
                break;
            case "charter":
                DrawCharterCards(page, top, charters);
                break;
            case "licensed":
                DrawLicensed(page, top, licensed);
                break;
            case "foreign":
                DrawForeign(page, top, foreign);
                break;
            default:
                DrawStateCapital(page, top, state);
                break;
        }
    }

    // 页首几笔：商号的年代看皇商、行会；王国看入股、上市；帝国看财阀、外资、捐助
    private (string, string, Color32, string)[] InfluenceFacts(int charters)
    {
        var facts = new List<(string, string, Color32, string)> { ("seal", Pct(ShareOf(company => company.state)), ShellColors.Cyan, Word("company_kpi_state")) };
        if (ShopEra)
        {
            facts.Add(("imperial_seal", _own.Count(CompanySystem.Licensed).ToString(), ShellColors.Gold, LM.Get("company_kpi_licensed")));
            facts.Add(("token", GuildCount.ToString(), ShellColors.Text, LM.Get("company_kpi_guilds")));
        }
        else if (_realm.IsEmpire)
        {
            float donated = _realm.Conglomerates.Where(house => !string.IsNullOrEmpty(house.party_id)).Sum(house => house.share * CompanyRules.Houses.donation_scale);
            facts.Add(("tower", Pct(_realm.Conglomerates.Sum(house => house.share)), ShellColors.Gold, LM.Get("company_kpi_houses")));
            facts.Add(("whiteflag", Pct(ShareOf(company => company.foreign_empire_id >= 0)), ShellColors.Orange, LM.Get("company_kpi_foreign")));
            if (donated > 0f) facts.Add(("money_bag", Money(donated), ShellColors.Gold, LM.Get("company_kpi_donations")));
        }
        else
        {
            facts.Add(("cash_coins", _own.Count(company => !company.state && company.state_share > 0f).ToString(), ShellColors.Cyan, LM.Get("company_kpi_stakes")));
            facts.Add(("edict", ListedCount.ToString(), ShellColors.Text, LM.Get("company_kpi_listed")));
        }
        if (charters > 0) facts.Add(("sailboat", charters.ToString(), ShellColors.Gold, LM.Get("company_kpi_charters")));
        return facts.ToArray();
    }

    // 一页四张(两列两行)的大卡
    private static (float x, float y, float width, float height) Quarter(Pane page, float top, int index, int count)
    {
        const float gap = 8f;
        float width = (page.W - gap) / 2f, height = (page.H - top - gap - (count > 4 ? 40f : 0f)) / 2f;
        return (index % 2 * (width + gap), top + index / 2 * (height + gap), width, height);
    }

    // ───────── 财阀 ─────────
    private void DrawHouses(Pane page, float top, List<ConglomerateData> houses)
    {
        _turn = Clamp(_turn, houses.Count, 4);
        page.Pager(page.W, page.H - 32f, _turn, Pages(houses.Count, 4), Turn);
        int index = 0;
        foreach (ConglomerateData house in houses.Skip(_turn * 4).Take(4))
        {
            (float x, float y, float width, float height) = Quarter(page, top, index++, houses.Count);
            DrawHouse(page.Card(x, y, width, height, house.name, CoIcon("tag_group"), Pct(house.share), house == houses[0]), house);
        }
    }

    // 财阀：旗下各行业的饼、旗下几家、捐助的政党、在朝、游说；旗下公司、拆分
    private void DrawHouse(Pane card, ConglomerateData house)
    {
        Empire empire = _realm.Empire;
        List<CompanyData> held = CompanySystem.GroupCompanies(empire, house.clan_id);
        List<IGrouping<string, CompanyData>> trades = held.GroupBy(company => company.sector).OrderByDescending(group => group.Sum(company => company.scale)).ToList();
        float scale = Mathf.Max(1f, held.Sum(company => company.scale));
        const int radius = 32;
        const float side = (2 * radius + 6) * 2f;
        card.Pie(Slices(trades.Select(group => group.Sum(company => company.scale) / scale)), 0f, 0f, radius, 16, CoIcon("tag_group"));
        card.Hit(0f, 0f, side, side, null, house.name,
            string.Join("\n", trades.Take(6).Select(group => $"{CompanyNaming.SectorName(group.Key)} {Pct(group.Sum(company => company.scale) / scale)}")));
        float x = side + 12f, width = card.W - x, y = 0f;
        card.Meter(x, y, width, "factory", LM.Get("company_house_share"), house.share, Palette[2], Pct(house.share), 76f);
        card.Line(x, y += 29f, width, CoIcon("form_firm"), LM.Get("company_house_holdings"), Unit("company_unit_firms", held.Count));
        FixedFaction party = PartySystem.GetParties(empire)?.FirstOrDefault(item => item != null && item.GetID() == house.party_id);
        card.Line(x, y += 29f, width, "money_bag", LM.Get("company_house_donate"), party == null ? LM.Get("company_house_donate_none")
                : string.Format(LM.Get("company_house_donate_line"), party.Name, Money(house.share * CompanyRules.Houses.donation_scale)),
            party == null ? ShellColors.Muted : ShellColors.Text);
        // 政府首脑按人认(纯净地图下多半没有实体，看族谱上的宗族)
        PersonView head = ParliamentSystem.GetHeadOfGovernmentPerson(empire);
        bool office = head.Exists && FactionPeople.ClanOf(head)?.id == house.clan_id;
        card.Line(x, y += 29f, width, "minister", LM.Get("company_house_office"), office ? head.Name : LM.Get("company_house_office_none"),
            office ? ShellColors.Orange : ShellColors.Muted, office ? string.Format(LM.Get("company_house_office_line"), head.Name) : null);
        // 游说(见 ConglomerateSystem.Lobby)：垄断越重，冲着财阀来的议题越提不上议程，合财阀意的越急
        float weight = ConglomerateSystem.Monopoly(empire) * (ConglomerateSystem.InOffice(empire) ? 1.5f : 1f);
        card.Line(x, y += 29f, width, "party_affairs", LM.Get("company_house_lobby_short"), weight <= 0f ? LM.Get("company_house_lobby_none") : Pct(weight),
            weight <= 0f ? ShellColors.Muted : ShellColors.Cyan,
            weight <= 0f ? null : string.Format(LM.Get("company_house_lobby_line"), Pct(Mathf.Min(0.6f, weight * 1.2f)), Pct(weight)));
        if (house.share >= ConglomerateSystem.BailoutShare)
            card.Line(0f, card.H - 70f, card.W, "broken_chain", LM.Get("company_house_too_big"), "!", ShellColors.Red, LM.Get("company_house_too_big_hint"));
        long clan = house.clan_id;
        bool largest = ConglomerateSystem.Largest(empire) == house;
        float half = (card.W - 6f) / 2f, foot = card.H - 34f;
        card.Button(LM.Get("company_house_firms_button"), 0f, foot, largest ? half : card.W, 34f, () => ShowGroup(clan), true);
        if (largest)
            card.Button(LM.Get("company_house_break_short"), half + 6f, foot, half, 34f, () =>
            {
                ConglomerateSystem.Break(empire);
                Refresh();
            }, false, ConglomerateSystem.CanBreak(empire));
    }

    // ───────── 特许公司 ─────────
    private static int People(Kingdom colony) => colony.cities.Where(city => city?.data != null && !city.isRekt())
        .Sum(city => city.getPopulationPeople());

    private void DrawCharterCards(Pane page, float top, List<CompanyData> charters)
    {
        _turn = Clamp(_turn, charters.Count, 4);
        page.Pager(page.W, page.H - 32f, _turn, Pages(charters.Count, 4), Turn);
        int index = 0;
        foreach (CompanyData company in charters.Skip(_turn * 4).Take(4))
        {
            (float x, float y, float width, float height) = Quarter(page, top, index++, charters.Count);
            DrawCharterCard(page.Card(x, y, width, height, company.name, CharterIcon, company.listed ? company.price.ToString("0.0") : null), company);
        }
    }

    // 总督、治下、分红、离收归国有还差几城、特许状剩几年；续、撤、详情
    private void DrawCharterCard(Pane card, CompanyData company)
    {
        Kingdom colony = CompanySystem.CharterColony(company);
        PersonView governor = colony.RulerPerson();
        card.Flag(colony, 0f, 4f, 72f);
        card.Person(82f, 0f, card.W - 82f, 56f, governor, governor.Exists ? governor.Name : LM.Get("company_charter_governor"),
            LM.Get("company_charter_governor"), null, false, null, colony);
        float y = 62f, half = (card.W - 12f) / 2f;
        card.Line(0f, y, half, "people", LM.Get("company_col_people"), UIHelper.ShortCount(People(colony)), null, string.Format(LM.Get("company_charter_rule_line"),
            colony.cities.Count, UIHelper.ShortCount(People(colony)), UIHelper.ShortCount(CompanySystem.CharterTroops(company))));
        card.Line(half + 12f, y, half, "cash_coins", LM.Get("company_money_dividend"), Money(company.profit), ShellColors.Gold,
            string.Format(LM.Get("company_charter_dividend_line"), Money(company.profit), Pct(company.state_share)));
        DrawCharterGauges(card, y += 31f, company, colony);
        int id = company.id;
        float third = (card.W - 12f) / 3f, foot = card.H - 34f;
        card.Button(LM.Get("company_charter_renew"), 0f, foot, third, 34f, () => Toast(CompanySystem.RenewCharter(CompanySystem.ById(id))), true);
        card.Button(LM.Get("company_charter_revoke"), third + 6f, foot, third, 34f, () => Toast(CompanySystem.RevokeCharter(CompanySystem.ById(id))), true);
        card.Button(LM.Get("company_charter_open"), 2f * (third + 6f), foot, third, 34f, () => Show(CompanySystem.ById(id)));
    }

    // 收归国有的门槛(城数)与特许状剩几年两道条(共高 57)
    private static void DrawCharterGauges(Pane card, float y, CompanyData company, Kingdom colony)
    {
        int cities = colony.cities.Count, limit = Mathf.Max(1, CompanySystem.NationalizeCities);
        card.Meter(0f, y, card.W, "city", LM.Get("company_charter_nationalize"), Mathf.Clamp01(cities / (float)limit), Palette[0], $"{cities}/{limit}", 76f, 60f,
            string.Format(LM.Get("company_charter_threshold"), limit));
        float left = CompanySystem.CharterYearsLeft(colony);
        card.Meter(0f, y + 29f, card.W, "edict", LM.Get("company_charter_left_short"), Mathf.Clamp01(left / Mathf.Max(1f, CompanyRules.Charter.years)), Palette[3],
            string.Format(LM.Get("company_years"), Mathf.CeilToInt(left)), 76f, 60f, LM.Get("company_charter_left_label"));
    }

    // ───────── 皇商 ─────────
    // 名号、行业、本行份额、特许还剩几年
    private void DrawLicensed(Pane page, float top, List<CompanyData> licensed)
    {
        const int size = 16;
        _turn = Clamp(_turn, licensed.Count, size);
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("company_card_licensed"), CoIcon("tag_licensed"), null);
        card.Pager(card.W, -38f, _turn, Pages(licensed.Count, size), Turn);
        card.Hit(0f, -38f, 200f, 32f, null, LM.Get("company_card_licensed"), LM.Get("company_licensed_hint"));
        const float gap = 6f;
        float wide = (card.W - gap) / 2f, tall = (card.H - 7f * gap) / 8f, middle = tall / 2f;
        int index = 0;
        foreach (CompanyData target in licensed.Skip(_turn * size).Take(size))
        {
            Pane cell = card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall);
            index++;
            int trade = _own.Where(other => other.sector == target.sector).Sum(other => other.scale);
            float share = trade <= 0 ? 0f : target.scale / (float)trade;
            float left = Mathf.Max(0f, CompanyRules.Guild.license_years - Date.getYearsSince(target.licensed_at));
            PersonView owner = OwnerOf(target);
            if (owner.Exists) cell.Avatar(owner, 9f, middle - 24f, 48f);
            else cell.Picture(FormIcon(target), 9f, middle - 24f, 48f, 48f);
            cell.Text(target.short_name, 66f, middle - 22f, 160f, 22f);
            cell.Text(OwnerText(target), 66f, middle + 1f, 160f, 20f, ShellColors.Gold, 14f);
            cell.Meter(232f, middle - 28f, wide - 242f, TradeIcon(target.sector), TradeName(target), share, Palette[2], Pct(share), 66f, 46f);
            cell.Meter(232f, middle, wide - 242f, "edict", LM.Get("company_charter_left_short"), left / Mathf.Max(1f, CompanyRules.Guild.license_years), Palette[3],
                string.Format(LM.Get("company_years"), Mathf.CeilToInt(left)), 66f, 46f);
            cell.Hit(0f, 0f, wide, tall, () => Show(target), target.name);
        }
    }

    // ───────── 外国资本 ─────────
    // 某国在本国各关键行业里各控几成："造船 52%、钢铁 21%"
    private string ForeignSectors(long empireId) => string.Join(LM.Get("list_separator"), _trades.Where(trade => CompanySystem.Strategic.Contains(trade.sector))
        .Select(trade => (trade.sector, share: trade.firms.Where(company => company.foreign_empire_id == empireId).Sum(company => company.scale) /
                                               (float)trade.total))
        .Where(item => item.share > 0f).OrderByDescending(item => item.share).Take(3)
        .Select(item => $"{CompanyNaming.SectorName(item.sector)} {Pct(item.share)}"));

    // 左边饼：各国与本国资本各控关键行业几成；右边各国一行(条上两道刻度：三成受其牵制、六成命脉操于其手)
    private void DrawForeign(Pane page, float top, List<(Empire empire, float share)> rows)
    {
        const int size = 8;
        (Empire first, float most) = rows[0];
        Pane left = page.Card(0f, top, 360f, page.H - top, LM.Get("company_card_foreign"), CoIcon("tag_foreign"), null);
        const int radius = 70;
        const float side = (2 * radius + 6) * 2f;
        List<(float, Color32, Sprite)> parts = Slices(rows.Select(item => item.share));
        parts.Add((Mathf.Max(0f, 1f - rows.Sum(item => item.share)), KindColors[0], null));
        left.Pie(parts, (left.W - side) / 2f, 0f, radius, 34, ShellArt.Icon("whiteflag"));
        float y = side + 10f;
        for (int i = 0; i < Mathf.Min(4, rows.Count); i++, y += 34f)
            Legend(left, 0f, y, left.W, Shade(i), KingdomFlagSystem.BadgeIcon(rows[i].empire.CoreKingdom), rows[i].empire.GetEmpireName(), Pct(rows[i].share));
        Legend(left, 0f, y, left.W, KindColors[0], KingdomFlagSystem.BadgeIcon(_realm.Core), _realm.ShortName, Pct(Mathf.Max(0f, 1f - rows.Sum(item => item.share))));
        if (most >= CompanySystem.InfluenceAt)
        {
            string warn = most >= CompanySystem.ControlAt
                ? string.Format(LM.Get("company_foreign_master_note"), first.GetEmpireFullName(), Pct(most))
                : string.Format(LM.Get("company_foreign_beholden_note"), first.GetEmpireFullName(), Pct(most), CompanySystem.BeholdenOpinion);
            left.Text(warn, 0f, left.H - 78f, left.W, 74f, ShellColors.Red, 14f, TextAnchor.UpperLeft, true);
        }

        _turn = Clamp(_turn, rows.Count, size);
        Pane card = page.Card(368f, top, page.W - 368f, page.H - top, LM.Get("company_col_strategic_hold"), "factory");
        card.Pager(card.W, -38f, _turn, Pages(rows.Count, size), Turn);
        const float gap = 6f;
        float tall = (card.H - (size - 1) * gap) / size, middle = tall / 2f;
        int row = 0;
        foreach ((Empire foreign, float share) in rows.Skip(_turn * size).Take(size))
        {
            Pane cell = card.Cell(0f, row++ * (tall + gap), card.W, tall, foreign == first);
            string sectors = ForeignSectors(foreign.id);
            bool heavy = share >= CompanySystem.InfluenceAt;
            float bar = card.W - 96f - 76f;
            cell.Flag(foreign.CoreKingdom, 10f, middle - 24f, 68f);
            cell.Text(foreign.GetEmpireName(), 92f, middle - 30f, 180f, 24f, heavy ? ShellColors.Red : ShellColors.Text);
            cell.Text(sectors, 280f, middle - 30f, card.W - 290f, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Bar(92f, middle + 6f, bar, 12f, (share, heavy ? Palette[0] : KindColors[2]));
            foreach (float mark in new[] { CompanySystem.InfluenceAt, CompanySystem.ControlAt })
                cell.Fill(92f + Mathf.Round(bar * mark / 2f) * 2f, middle + 2f, 2f, 20f, ShellColors.Cream);
            cell.Text(Pct(share), card.W - 74f, middle - 2f, 64f, 28f, heavy ? ShellColors.Red : ShellColors.Orange, 18f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, card.W, tall, CompanyRealm.Of(foreign) is { } realm ? () => ShowRealm(realm) : null, foreign.GetEmpireFullName(),
                string.Format(LM.Get("company_foreign_marks"), Pct(CompanySystem.InfluenceAt), Pct(CompanySystem.ControlAt)));
        }
    }

    // ───────── 国家资本 ─────────
    // 左边谁的钱(官办占几成)，右边官办的与国库入了股的各家
    private void DrawStateCapital(Pane page, float top, List<CompanyData> firms)
    {
        const int size = 18;
        List<CompanyData> held = firms.Where(company => company.state).ToList(), stakes = firms.Where(company => !company.state).ToList();
        float share = ShareOf(company => company.state);
        Pane left = page.Card(0f, top, 360f, page.H - top, Word("company_card_state_capital"), CoIcon("tag_state"), null);
        const int radius = 70;
        const float side = (2 * radius + 6) * 2f;
        left.Pie(new List<(float, Color32, Sprite)> { (share, KindColors[1], null), (1f - share, KindColors[0], null) }, (left.W - side) / 2f, 0f, radius, 34,
            ShellArt.Icon("seal"));
        float y = side + 12f;
        Legend(left, 0f, y, left.W, KindColors[1], CoIcon("tag_state"), KindName(1), Pct(share));
        Legend(left, 0f, y += 34f, left.W, KindColors[0], CoIcon("tag_private"), LM.Get("enterprise_private"), Pct(1f - share));
        left.Fill(0f, y += 40f, left.W, 2f, ShellColors.Rule);
        left.Line(0f, y += 6f, left.W, "seal", KindName(1), Unit("company_unit_firms", held.Count));
        if (stakes.Count > 0)
            left.Line(0f, y += 31f, left.W, "cash_coins", LM.Get("company_kpi_stakes"), Unit("company_unit_firms", stakes.Count), ShellColors.Cyan,
                string.Format(LM.Get("company_state_stakes_line"), stakes.Count, Pct(stakes.Max(company => company.state_share))));
        var leader = held.Select(company => (company, trade: _trades.FirstOrDefault(trade => trade.sector == company.sector)))
            .Where(item => item.trade != null).Select(item => (item.company, share: item.company.scale / (float)item.trade.total))
            .OrderByDescending(item => item.share).FirstOrDefault();
        if (leader.company != null)
            left.Line(0f, y + 31f, left.W, TradeIcon(leader.company.sector), leader.company.short_name, Pct(leader.share), ShellColors.Gold,
                string.Format(LM.Get("company_state_top_line"), leader.company.short_name, TradeName(leader.company), Pct(leader.share)), () => Show(leader.company));

        _turn = Clamp(_turn, firms.Count, size);
        Pane card = page.Card(368f, top, page.W - 368f, page.H - top, Word("company_page_directory"), "list");
        card.Pager(card.W, -38f, _turn, Pages(firms.Count, size), Turn);
        const float gap = 5f;
        const int rows = size / 2;
        float wide = (card.W - gap) / 2f, tall = (card.H - (rows - 1) * gap) / rows, middle = tall / 2f;
        int index = 0;
        foreach (CompanyData target in firms.Skip(_turn * size).Take(size))
        {
            Pane cell = card.Cell(index / rows * (wide + gap), index % rows * (tall + gap), wide, tall);
            index++;
            float part = target.state ? 1f : target.state_share;
            cell.Picture(CompanyIcon(target), 8f, middle - 20f, 40f, 40f);
            cell.Text(target.short_name, 56f, middle - 22f, 150f, 22f);
            cell.Text(Money(CompanySystem.Worth(target)), wide - 88f, middle - 22f, 80f, 22f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            cell.Bar(56f, middle + 8f, wide - 56f - 56f, 10f, (part, KindColors[1]));
            cell.Text(Pct(part), wide - 52f, middle + 1f, 44f, 24f, ShellColors.Cyan, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, wide, tall, () => Show(target), target.name, $"{TradeName(target)}\n" +
                (target.state ? Tag(target).text : string.Format(LM.Get("company_stake_line"), Pct(target.state_share))));
        }
    }
}
