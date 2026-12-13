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

// 公司窗口的「财富榜」与「股市」两页
public partial class CompanyWindow
{
    private static readonly Color32 Up = ShellColors.Hex(0x5F8F50), Down = ShellColors.Hex(0xA5432F), Flat = ShellColors.Hex(0x6B6A52);

    private static Color32 MoveColor(float change) => change > 0.004f ? ShellColors.Green : change < -0.004f ? ShellColors.Red : ShellColors.Muted;
    private static Color32 MoveFill(float change) => change > 0.004f ? Up : change < -0.004f ? Down : Flat;

    // ───────── 财富榜 ─────────
    private void DrawRich(Pane page)
    {
        const int size = 12;
        List<CompanyData> firms = StockMarketSystem.TopCompanies(size);
        if (firms.Count == 0)
        {
            Nothing(page, 0f, "company_none");
            return;
        }
        float most = Mathf.Max(1f, CompanySystem.Worth(firms[0]));
        Pane card = page.Card(0f, 0f, 548f, page.H, LM.Get("company_rich_firms"), CoIcon("page_rich"), null);
        const float gap = 5f;
        float tall = (card.H - (size - 1) * gap) / size, middle = tall / 2f;
        for (int i = 0; i < firms.Count; i++)
        {
            CompanyData company = firms[i];
            CompanyRealm host = CompanySystem.HostOf(company);
            float worth = CompanySystem.Worth(company);
            Pane cell = card.Cell(0f, i * (tall + gap), card.W, tall, i < 3);
            Rank(cell, i);
            cell.Flag(host?.Core, 40f, middle - 14f, 40f);
            cell.Picture(FormIcon(company), 88f, middle - 16f, 32f, 32f);
            cell.Text(company.short_name, 128f, middle - 21f, 130f, 21f);
            cell.Text(CompanySystem.IsCharter(company) ? Tag(company).text : TradeName(company), 128f, middle, 130f, 20f, Tag(company).color, 13f);
            cell.Bar(266f, middle - 5f, card.W - 266f - 74f, 10f, (Mathf.Max(0f, worth) / most, Palette[2]));
            cell.Text(Money(worth), card.W - 70f, 0f, 62f, tall, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, card.W, tall, () => Show(company), company.name, $"{host?.Name}\n{OwnerText(company)}");
        }
        Pane people = page.Card(556f, 0f, page.W - 556f, page.H, LM.Get("company_rich_families"), CoIcon("owner"), null);
        List<StockMarketSystem.Fortune> rich = StockMarketSystem.RichList(size);
        if (rich.Count == 0) people.Empty("people", LM.Get("company_rich_none"));
        for (int i = 0; i < rich.Count; i++) DrawFortune(people, i * (tall + gap), tall, rich[i], i, rich[0].wealth);
    }

    private static void Rank(Pane cell, int index) =>
        cell.Text((index + 1).ToString(), 8f, 0f, 26f, cell.H, index < 3 ? ShellColors.Gold : ShellColors.Muted, 16f, TextAnchor.MiddleCenter);

    // 富户一行：名次、族里出面的人、某氏(★ 财阀)、条、财富
    private void DrawFortune(Pane pane, float y, float height, StockMarketSystem.Fortune fortune, int index, float most)
    {
        Pane cell = pane.Cell(0f, y, pane.W, height);
        Rank(cell, index);
        PersonView owner = PersonView.Of(CompanySystem.All
            .Where(company => !company.state && (company.clan_id == fortune.clanId || company.group_clan_id == fortune.clanId))
            .OrderByDescending(company => company.clan_id == fortune.clanId).Select(CompanySystem.Owner).FirstOrDefault(person => person != null));
        float size = Mathf.Min(40f, height - 8f);
        cell.Avatar(owner, 38f, (height - size) / 2f, size);
        string name = string.Format(LM.Get("company_owner_family"), fortune.name) + (fortune.group ? " ★" : "");
        cell.Text(name, 86f, 0f, 92f, height, fortune.group ? ShellColors.Gold : ShellColors.Text);
        cell.Bar(182f, height / 2f - 5f, pane.W - 182f - 70f, 10f, (fortune.wealth / Mathf.Max(1f, most), Palette[2]));
        cell.Text(Money(fortune.wealth), pane.W - 66f, 0f, 58f, height, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        CompanyRealm host = fortune.host;
        cell.Hit(0f, 0f, pane.W, height, host == null ? null : () => ShowRealm(host, Page.Influence), name,
            $"{host?.Name}\n{LM.Get("company_col_firms")} {Unit("company_unit_firms", fortune.companies)}" +
            (fortune.group ? "\n" + LM.Get("company_rich_families_hint") : ""));
    }

    // ───────── 股市 ─────────
    private const int StockPageSize = 8;

    private void DrawStocks(Pane page)
    {
        StockExchangeData mine = StockMarketSystem.ExchangeOf(_realm);
        var facts = new List<(string icon, string text, Color32 color, string tip)>();
        if (mine != null && _tab == 0)
        {
            float change = StockMarketSystem.Change(mine.history);
            facts.Add(("market", $"{Mathf.RoundToInt(mine.index)} {StockMarketSystem.ChangeText(change)}", MoveColor(change), ExchangeTip(mine, change)));
            facts.Add(("edict", Unit("company_unit_stocks", ListedCount), ShellColors.Text, LM.Get("company_kpi_listed")));
        }
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
        {
            (LM.Get("company_rail_realm"), _tab == 0, () => Tab(0)), (LM.Get("company_realms_all"), _tab == 1, () => Tab(1))
        }, facts.ToArray());
        if (_tab == 1)
        {
            DrawExchanges(page, top, mine);
            return;
        }
        if (mine == null || _realm == null)
        {
            Nothing(page, top, "stock_none");
            return;
        }
        const float upper = 316f;
        Pane chart = page.Card(0f, top, 626f, upper, string.Format(LM.Get("stock_exchange_title"), _realm.ShortName), CoIcon("page_stocks"),
            string.Format(LM.Get("company_years"), Date.getYearsSince(mine.since)));
        if (mine.history is { Count: >= 2 }) chart.Curve(0f, 0f, chart.W, chart.H, mine.history, Palette[2], false);
        else chart.Empty("market", LM.Get("company_stock_new"));

        Pane rich = page.Card(634f, top, page.W - 634f, upper, LM.Get("company_card_richest"), "money_bag");
        List<StockMarketSystem.Fortune> fortunes = StockMarketSystem.RichList(200).Where(fortune => fortune.host == _realm).Take(5).ToList();
        float line = (rich.H - 4f * 5f) / 5f;
        for (int i = 0; i < fortunes.Count; i++) DrawFortune(rich, i * (line + 5f), line, fortunes[i], i, fortunes[0].wealth);
        if (fortunes.Count == 0) rich.Empty("people", LM.Get("company_rich_none"));

        List<CompanyData> listed = _hosted.Where(company => company.listed).OrderByDescending(company => company.price).ToList();
        _turn = Clamp(_turn, listed.Count, StockPageSize);
        Pane card = page.Card(0f, top + upper + 8f, page.W, page.H - top - upper - 8f, LM.Get("terminal_modern_phase"), "edict");
        card.Pager(card.W, -38f, _turn, Pages(listed.Count, StockPageSize), Turn);
        if (listed.Count == 0)
        {
            card.Empty("edict", LM.Get("stock_no_listed"));
            return;
        }
        const float gap = 5f;
        float wide = (card.W - gap) / 2f, tall = (card.H - 3f * gap) / 4f;
        int index = 0;
        foreach (CompanyData company in listed.Skip(_turn * StockPageSize).Take(StockPageSize))
        {
            DrawQuote(card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall), company);
            index++;
        }
    }

    private static string ExchangeTip(StockExchangeData exchange, float change) => string.Format(LM.Get("stock_exchange_header"),
        Mathf.RoundToInt(exchange.index), StockMarketSystem.ChangeText(change), Date.getYearsSince(exchange.since));

    // 国库入不入得了股：入不了返回原因键
    private static string StakeBlock(CompanyData company) => company.state ? "company_stake_state" : CompanySystem.IsCharter(company) ? "company_stake_charter"
        : company.foreign_empire_id >= 0 ? "company_stake_foreign" : CompanyRules.FormOf(company).stake ? null : "company_stake_era";

    // 一只股票：名号、走势、股价、涨跌，国库买进、卖出一成
    private void DrawQuote(Pane cell, CompanyData company)
    {
        bool charter = CompanySystem.IsCharter(company);
        float middle = cell.H / 2f, change = StockMarketSystem.Change(company.prices);
        int id = company.id;
        cell.Picture(CompanyIcon(company), 9f, middle - 16f, 32f, 32f);
        cell.Text(company.short_name, 49f, middle - (charter ? 22f : 14f), 84f, 28f);
        if (charter) cell.Text(LM.Get("company_tag_charter"), 49f, middle + 4f, 84f, 18f, ShellColors.Gold, 13f);
        cell.Curve(136f, middle - 18f, 122f, 36f, company.prices, MoveFill(change));
        cell.Text(company.price.ToString("0.0"), 262f, 0f, 54f, cell.H, ShellColors.Gold, 18f, TextAnchor.MiddleRight);
        cell.Text(StockMarketSystem.ChangeText(change), 318f, 0f, 52f, cell.H, MoveColor(change), 15f, TextAnchor.MiddleRight);
        cell.Hit(0f, 0f, 374f, cell.H, () => Show(company), company.name,
            $"{LM.Get("stock_col_cap")} {Money(company.price * StockMarketSystem.Shares)}\n{LM.Get("company_stake")} {Pct(company.state_share)}");
        string block = StakeBlock(company);
        bool held = company.state_share > 0.001f;
        float button = (cell.W - 380f - 16f) / 2f;
        cell.Button(LM.Get("company_buy"), 380f, middle - 15f, button, 30f, () => Toast(CompanySystem.BuyStake(CompanySystem.ById(id))), true, block == null,
            LM.Get("company_stake_buy"), block == null ? null : LM.Get(block), 15f);
        cell.Button(LM.Get("company_sell"), 386f + button, middle - 15f, button, 30f, () => Toast(CompanySystem.SellStake(CompanySystem.ById(id))), true,
            block == null && held, LM.Get("company_stake_sell"), held ? null : LM.Get("company_stake_none"), 15f);
    }

    // 各国交易所：国旗、股指、走势，点开改看那国的股市
    private void DrawExchanges(Pane page, float top, StockExchangeData mine)
    {
        const int size = 8;
        var all = StockMarketSystem.Exchanges.Select(exchange => (exchange, realm: StockMarketSystem.HostOf(exchange))).Where(item => item.realm?.Core?.data != null)
            .OrderByDescending(item => item.exchange.index).ToList();
        if (all.Count == 0)
        {
            Nothing(page, top, "stock_none");
            return;
        }
        _turn = Clamp(_turn, all.Count, size);
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("company_card_exchanges"), CoIcon("page_stocks"), null);
        card.Pager(card.W, -38f, _turn, Pages(all.Count, size), Turn);
        const float gap = 6f;
        float wide = (card.W - gap) / 2f, tall = (card.H - 3f * gap) / 4f;
        int index = 0;
        foreach ((StockExchangeData exchange, CompanyRealm realm) in all.Skip(_turn * size).Take(size))
        {
            float change = StockMarketSystem.Change(exchange.history);
            Pane cell = card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall, exchange == mine);
            index++;
            cell.Flag(realm.Core, 10f, 10f, 72f);
            cell.Text(realm.ShortName, 92f, 10f, 180f, 26f, exchange == mine ? ShellColors.Gold : ShellColors.Text, 18f);
            cell.Text(string.Format(LM.Get("company_years"), Date.getYearsSince(exchange.since)), 92f, 38f, 120f, 22f, ShellColors.Muted, 14f);
            cell.Text(Mathf.RoundToInt(exchange.index).ToString(), wide - 190f, 10f, 100f, 28f, ShellColors.Gold, 20f, TextAnchor.MiddleRight);
            cell.Text(StockMarketSystem.ChangeText(change), wide - 86f, 10f, 76f, 28f, MoveColor(change), 16f, TextAnchor.MiddleRight);
            cell.Curve(10f, 70f, wide - 20f, tall - 78f, exchange.history, MoveFill(change), false);
            cell.Hit(0f, 0f, wide, tall, () => ShowRealm(realm, Page.Stocks), string.Format(LM.Get("stock_exchange_title"), realm.Name), ExchangeTip(exchange, change));
        }
    }
}
