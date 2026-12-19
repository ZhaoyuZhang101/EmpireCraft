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

namespace EmpireCraft.Scripts.UI.Windows;

// 公司窗口的特许公司详情：概况(特许状、股价、股东、收归国有、董事会)、治下各城、大事
public partial class CompanyWindow
{
    private void DrawCharter(Pane page)
    {
        CompanyData company = _company;
        Kingdom colony = CompanySystem.CharterColony(company);
        Kingdom metropole = ColonySystem.MetropoleOf(colony);
        if (colony == null || metropole == null)
        {
            Pane gone = page.Card(0f, 0f, page.W, page.H, company.name, CharterIcon, null);
            gone.Empty("sailboat", LM.Get("company_charter_gone"));
            gone.Hit(0f, 0f, gone.W, gone.H, null, LM.Get("company_charter_gone"), LM.Get("company_charter_gone_hint"));
            return;
        }
        var facts = new List<(string, string, Color32, string)>();
        if (company.listed)
        {
            float change = StockMarketSystem.Change(company.prices);
            facts.Add(("edict", $"{company.price:0.0} {StockMarketSystem.ChangeText(change)}", MoveColor(change), LM.Get("company_card_stock")));
        }
        facts.Add(("city", Unit("company_unit_cities", colony.cities.Count), ShellColors.Text, LM.Get("company_charter_rule")));
        float top = RealmShell.Head(page, FirmTabs(LM.Get("company_card_charter_lands")), facts.ToArray());
        if (_tab == 1)
        {
            DrawCharterLands(page, top, colony);
            return;
        }
        if (_tab == 2)
        {
            DrawNotes(page, top, company);
            return;
        }
        const float left = 378f, upper = 346f;
        float below = top + upper + 8f, lower = page.H - below;
        DrawCharterStatute(page.Card(0f, top, left, upper, company.name, CharterIcon, LM.Get("company_tag_charter"), true), company, colony, metropole);
        Pane right = page.Card(left + 8f, top, page.W - left - 8f, upper, LM.Get(company.listed ? "company_card_stock" : "company_card_charter_lands"),
            CoIcon(company.listed ? "page_stocks" : "page_cities"), null);
        if (company.listed) DrawStock(right, right.H, company);
        else DrawColonyMap(right, right.H, colony);
        DrawCharterHolders(page.Card(0f, below, 326f, lower, LM.Get("company_card_charter_holders"), CoIcon("owner"), Money(company.profit)), company);
        DrawCharterBoard(page.Card(334f, below, 344f, lower, LM.Get("company_card_charter_board"), CoIcon("patron"), null), company, colony);
        DrawCharterNationalize(page.Card(686f, below, page.W - 686f, lower, LM.Get("company_charter_nationalize"), CoIcon("tag_state"), null), company, colony);
    }

    // 特许状：四笔数、宗主、还剩几年、续过几回、特许费；续、撤
    private void DrawCharterStatute(Pane card, CompanyData company, Kingdom colony, Kingdom metropole)
    {
        float half = (card.W - 6f) / 2f, y = 100f;
        card.Stat(0f, 0f, half, 44f, "money_bag", LM.Get(company.listed ? "stock_col_cap" : "company_worth"), Money(CompanySystem.Worth(company)), ShellColors.Gold);
        card.Stat(half + 6f, 0f, half, 44f, "cash_coins", LM.Get("company_charter_dividend"), Money(company.profit), ShellColors.Gold);
        card.Stat(0f, 50f, half, 44f, "people", LM.Get("company_col_people"), UIHelper.ShortCount(People(colony)));
        card.Stat(half + 6f, 50f, half, 44f, "swords", LM.Get("company_charter_troops"), UIHelper.ShortCount(CompanySystem.CharterTroops(company)));
        card.Line(0f, y, card.W, KingdomFlagSystem.BadgeIcon(metropole), metropole.GetKingdomFullName(), colony.capital?.GetCityName(), ShellColors.Gold,
            string.Format(LM.Get("company_charter_text"), metropole.GetKingdomFullName(), colony.GetKingdomFullName(), CompanyRules.Charter.years));
        float left = CompanySystem.CharterYearsLeft(colony);
        card.Meter(0f, y += 29f, card.W, "edict", LM.Get("company_charter_left_short"), Mathf.Clamp01(left / Mathf.Max(1f, CompanyRules.Charter.years)), Palette[3],
            string.Format(LM.Get("company_years"), Mathf.CeilToInt(left)), 60f, 60f, LM.Get("company_charter_left_label"));
        card.Line(0f, y += 29f, card.W, "calendar", LM.Get("company_charter_renewals"), (ColonySystem.Of(colony)?.charter_renewals ?? 0).ToString());
        card.Line(0f, y + 29f, card.W, "ingots", LM.Get("company_charter_fee"), Money(CompanySystem.RenewFee(colony)), ShellColors.Gold);
        int id = company.id;
        float foot = card.H - 34f;
        card.Button(string.Format(LM.Get("company_charter_renew_years"), CompanyRules.Charter.years), 0f, foot, half, 34f,
            () => Toast(CompanySystem.RenewCharter(CompanySystem.ById(id))));
        card.Button(LM.Get("company_charter_revoke_full"), half + 6f, foot, half, 34f, () => Toast(CompanySystem.RevokeCharter(CompanySystem.ById(id))), true);
    }

    // 大股东的叫法：是本国财阀的写财阀名，否则"某氏"
    private string HolderName(CompanyHolder holder) =>
        _realm?.Conglomerates.FirstOrDefault(house => house.clan_id == holder.clan_id)?.name ?? string.Format(LM.Get("company_owner_family"), holder.owner);

    // 股东：国库、各家大股东、散户各占几成，年分红照股份分(悬停看各分多少)
    private void DrawCharterHolders(Pane card, CompanyData company)
    {
        var shares = new List<(string name, float share, Color32 color, Sprite icon)>
            { (LM.Get("company_holder_treasury"), company.state_share, KindColors[1], CoIcon("tag_state")) };
        Color32[] colors = { Palette[2], Palette[3], Palette[4], Palette[1] };
        List<CompanyHolder> holders = company.holders ?? new List<CompanyHolder>();
        for (int i = 0; i < holders.Count; i++) shares.Add((HolderName(holders[i]), holders[i].share, colors[i % colors.Length], CoIcon("owner")));
        shares.Add((LM.Get("company_holder_retail"), CompanySystem.RetailShare(company), Rest, ShellArt.Icon("people")));
        shares = shares.Where(item => item.share > 0f).ToList();
        const int radius = 30;
        const float side = (2 * radius + 6) * 2f, x = side + 8f;
        card.Pie(shares.Select(item => (item.share, item.color, (Sprite)null)).ToList(), 0f, (card.H - side) / 2f, radius, 15, CoIcon("owner"));
        Pane list = card.Scroll(x, 0f, card.W - x, card.H, shares.Count * 36f, "company_holders");
        float y = Mathf.Max(0f, (card.H - shares.Count * 36f) / 2f);
        foreach ((string name, float share, Color32 color, Sprite icon) in shares)
        {
            Legend(list, 0f, y, list.W, color, icon, name, Pct(share),
                $"{LM.Get("company_money_dividend")} {Money(company.profit * share)}\n{LM.Get("company_charter_dividend_hint")}");
            y += 36f;
        }
    }

    // 收归国有：城数到门槛或亏空成债就收归国有；也可照市值买下
    private void DrawCharterNationalize(Pane card, CompanyData company, Kingdom colony)
    {
        int cities = colony.cities.Count, limit = Mathf.Max(1, CompanySystem.NationalizeCities), id = company.id;
        long balance = colony.GetTreasuryBalance();
        float share = Mathf.Clamp01(cities / (float)limit);
        const int radius = 32;
        const float side = (2 * radius + 6) * 2f;
        card.Pie(new List<(float, Color32, Sprite)> { (share, Palette[0], null), (1f - share, Rest, null) }, (card.W - side) / 2f, 0f, radius, 16, ShellArt.Icon("seal"));
        card.Line(0f, side + 8f, card.W, "city", LM.Get("company_col_city"), $"{cities}/{limit}", ShellColors.Orange, LM.Get("company_charter_nationalize_hint"));
        card.Line(0f, side + 39f, card.W, "broken_chain", LM.Get("company_charter_debt"), balance < 0 ? Money(-balance) : LM.Get("company_charter_debt_none"),
            balance < 0 ? ShellColors.Red : ShellColors.Green, LM.Get("company_charter_nationalize_hint"));
        card.Button(string.Format(LM.Get("company_charter_buyout"), Money(CompanySystem.BuyOutCost(company))), 0f, card.H - 34f, card.W, 34f,
            () => Toast(CompanySystem.BuyOutCharter(CompanySystem.ById(id))));
    }

    // 董事会：总督、各家大股东(董事)、离心
    private void DrawCharterBoard(Pane card, CompanyData company, Kingdom colony)
    {
        PersonView governor = colony.RulerPerson();
        SpecificClan clan = governor.Identity?._specificClan;
        string surname = clan == null ? "" : CompanySystem.Surname(clan);
        card.Person(0f, 0f, card.W, 62f, governor, governor.Exists ? governor.Name : LM.Get("company_charter_governor"), LM.Get("company_charter_governor"),
            string.IsNullOrEmpty(surname) ? null : string.Format(LM.Get("company_owner_family"), surname), true, null, colony);
        List<CompanyHolder> holders = company.holders ?? new List<CompanyHolder>();
        const float tall = 42f, gap = 5f, from = 68f;
        Pane list = card.Scroll(0f, from, card.W, card.H - from - 34f, holders.Count * (tall + gap), "company_board");
        for (int i = 0; i < holders.Count; i++)
        {
            CompanyHolder holder = holders[i];
            bool house = _realm?.Conglomerates.Any(item => item.clan_id == holder.clan_id) == true;
            Pane cell = list.Cell(0f, i * (tall + gap), list.W, tall);
            cell.Picture(CoIcon(house ? "tag_group" : "owner"), 9f, 7f, 28f, 28f);
            cell.Text(HolderName(holder), 46f, 0f, 120f, tall, house ? ShellColors.Gold : ShellColors.Text);
            cell.Text(LM.Get("company_charter_director"), 170f, 0f, 70f, tall, ShellColors.Muted, 14f);
            cell.Text(Pct(holder.share), list.W - 60f, 0f, 50f, tall, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            long id = holder.clan_id;
            cell.Hit(0f, 0f, list.W, tall, () =>
            {
                if (SpecificClanManager.Get(id) is { } target) SpecificClanWindow.ShowClan(target);
            });
        }
        float autonomy = ColonySystem.Of(colony)?.autonomy ?? 0f;
        card.Meter(0f, card.H - 28f, card.W, "broken_chain", LM.Get("company_charter_autonomy"), autonomy / 100f, autonomy >= 70f ? Palette[0] : Palette[2],
            Mathf.RoundToInt(autonomy).ToString());
    }

    private void DrawColonyMap(Pane card, float height, Kingdom colony) =>
        ShellMap.Cities(card, 0f, 0f, card.W, height, "company_colony:" + colony.id, new[] { colony }, LM.Get("mini_map_zoom_hint"),
            city => city.kingdom == colony ? CityValueHigh : null, city => city.kingdom == colony ? city.id : city.kingdom, city => city == colony.capital, null,
            city => city.GetCityName(), city =>
            {
                if (city.kingdom == colony) OpenCityWindow(city);
            });

    // 治下(代替厂区)：左图右表，各城人口、驻军(驻扎在那里的军团)、出的货
    private void DrawCharterLands(Pane page, float top, Kingdom colony)
    {
        Pane map = page.Card(0f, top, 500f, page.H - top, LM.Get("company_card_charter_lands"), CoIcon("page_cities"), null);
        DrawColonyMap(map, map.H - 42f, colony);
        int corpsCount = CorpsSystem.Of(colony).Count;
        float half = (map.W - 6f) / 2f, foot = map.H - 34f;
        map.Button(LM.Get("company_charter_locate"), 0f, foot, half, 34f, () => Locate(colony.capital), true, colony.capital != null);
        map.Button(string.Format(LM.Get("company_charter_corps"), corpsCount), half + 6f, foot, half, 34f, () => KingdomOverviewWindow.OpenMilitary(colony), true,
            corpsCount > 0);

        List<City> cities = colony.cities.Where(city => city?.data != null && !city.isRekt())
            .OrderByDescending(city => city == colony.capital).ThenByDescending(city => city.getPopulationPeople()).ToList();
        var garrison = new Dictionary<long, float>();
        foreach (CorpsData corps in CorpsSystem.Of(colony))
            garrison[corps.home_city_id] = (garrison.TryGetValue(corps.home_city_id, out float sum) ? sum : 0f) + corps.strength;
        Pane card = page.Card(508f, top, page.W - 508f, page.H - top, LM.Get("company_col_city"), "city", Unit("company_unit_cities", cities.Count));
        const float tall = 56f, gap = 5f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, cities.Count * (tall + gap) - gap, "company_lands:" + colony.id);
        for (int i = 0; i < cities.Count; i++)
        {
            City city = cities[i];
            bool seat = city == colony.capital;
            Pane cell = list.Cell(0f, i * (tall + gap), list.W, tall, seat);
            cell.Icon(seat ? "palace" : "city", 10f, 14f);
            cell.Text(city.GetCityName(), 46f, 0f, 120f, tall, seat ? ShellColors.Gold : ShellColors.Text);
            cell.IconText("people", UIHelper.ShortCount(city.getPopulationPeople()), 172f, 14f, null, 15f, 70f);
            cell.IconText("swords", UIHelper.ShortCount(garrison.TryGetValue(city.id, out float men) ? men : 0f), 276f, 14f, null, 15f, 70f);
            List<CommodityConfig> made = CommodityMarketSystem.AllGoods.Select(good => (good, made: CommodityMarketSystem.CityMade(city, good.id)))
                .Where(item => item.made > 0f).OrderByDescending(item => item.made).Take(2).Select(item => item.good).ToList();
            for (int g = 0; g < made.Count; g++) cell.Picture(MarketWindow.GoodIcon(made[g].id), list.W - 72f + g * 32f, 14f, 28f, 28f);
            cell.Hit(0f, 0f, list.W, tall, () => OpenCityWindow(city), city.GetCityName() + (seat ? " " + LM.Get("company_charter_seat") : ""),
                $"{LM.Get("company_col_goods")} {string.Join(LM.Get("list_separator"), made.Select(DiplomacyLedger.GoodName))}");
        }
    }
}
