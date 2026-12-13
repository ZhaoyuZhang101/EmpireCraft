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

// 公司窗口的「格局」与「名录」两页
public partial class CompanyWindow
{
    // ───────── 格局 ─────────
    private const int TradePageSize = 8, RealmPageSize = 12;

    private void DrawIndustry(Pane page)
    {
        var facts = new List<(string icon, string text, Color32 color, string tip)>();
        if (_own.Count > 0 && _tab == 0)
        {
            int total = _own.Sum(company => company.scale);
            float top5 = total <= 0 ? 0f : _own.OrderByDescending(company => company.scale).Take(5).Sum(company => company.scale) / (float)total;
            facts.Add(("factory", Money(_own.Sum(company => company.value)), ShellColors.Text, Word("company_kpi_output")));
            facts.Add(("tower", Pct(top5), ShellColors.Orange, LM.Get("company_kpi_top5")));
            if (ShopEra) facts.Add(("token", GuildCount.ToString(), ShellColors.Text, LM.Get("company_kpi_guild_trades")));
            else
            {
                int gouging = _trades.Count(trade => !CompanySystem.HasGuild(_realm, trade.sector) && CompanySystem.Markup(_realm, trade.sector) >= 0.05f);
                facts.Add(("cash_coins", gouging.ToString(), gouging > 0 ? ShellColors.Red : ShellColors.Text, LM.Get("company_kpi_gouging")));
            }
            facts.Add(("seal", Pct(ShareOf(company => company.state)), ShellColors.Cyan, Word("company_kpi_state")));
            if (_realm.IsEmpire && !ShopEra)
                facts.Add(("whiteflag", Pct(ShareOf(company => company.foreign_empire_id >= 0)), ShellColors.Orange, LM.Get("company_kpi_foreign")));
        }
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
        {
            (LM.Get("scene_street"), _tab == 0 && !_listed, () => Street(false)), (LM.Get("scene_ledger"), _tab == 0 && _listed, () => Street(true)),
            (LM.Get("company_window_world"), _tab == 1, () => Tab(1))
        }, facts.ToArray());
        if (_tab == 1)
        {
            DrawRealms(page, top);
            return;
        }
        if (_realm == null || _trades.Count == 0)
        {
            Nothing(page, top, "company_none");
            return;
        }
        float height = page.H - top;
        Trade chosen = _trades.FirstOrDefault(trade => trade.sector == _sector) ?? _trades[0];
        _turn = Clamp(_turn, _trades.Count, TradePageSize);
        if (!_listed)
        {
            DrawStreet(page, top, height, chosen);
            return;
        }
        int pages = Pages(_trades.Count, TradePageSize);
        Pane card = page.Card(0f, top, 650f, height, LM.Get("company_card_trades"), "factory", pages > 1 ? null : Unit("company_unit_trades", _trades.Count));
        card.Pager(card.W, -38f, _turn, pages, Turn);
        const float gap = 6f;
        float wide = (card.W - gap) / 2f, tall = (card.H - 3f * gap) / 4f;
        int index = 0;
        foreach (Trade trade in _trades.Skip(_turn * TradePageSize).Take(TradePageSize))
        {
            DrawTradeCell(card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall, trade == chosen), trade);
            index++;
        }
        DrawTrade(page.Card(658f, top, page.W - 658f, 410f, CompanyNaming.SectorName(chosen.sector), TradeIcon(chosen.sector), Concentration(chosen).text, true), chosen);
        DrawMoneySplit(page.Card(658f, top + 418f, page.W - 658f, height - 418f, LM.Get("company_card_whose"), "money_bag"));
    }

    private void DrawTradeCell(Pane cell, Trade trade)
    {
        const int radius = 30;
        float side = (2 * radius + 6) * 2f, at = side + 20f, width = cell.W - at - 12f, y = cell.H / 2f - 46f;
        cell.Pie(Slices(trade.firms.Select(company => company.scale / (float)trade.total), 3), 8f, (cell.H - side) / 2f, radius, 15, TradeIcon(trade.sector));
        (string text, Color32 color) tag = Concentration(trade);
        float chip = Pane.TextWidth(tag.text, 13f) + 14f;
        cell.Text(CompanyNaming.SectorName(trade.sector), at, y, width - chip - 4f, 26f, ShellColors.Text, 18f);
        cell.Sub(at + width - chip, y + 2f, chip, 22f).Style(ShellStyle.Chip).Text(tag.text, 0f, 0f, chip, 22f, tag.color, 13f, TextAnchor.MiddleCenter);
        CompanyData lead = trade.firms[0];
        float share = lead.scale / (float)trade.total;
        cell.Text(FirmName(lead), at, y + 27f, width, 24f, ShellColors.Gold);
        cell.Bar(at, y + 60f, width - 46f, 10f, (share, Palette[0]));
        cell.Text(Pct(share), at + width - 42f, y + 51f, 42f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        (string text, Color32 color) mood = Mood(trade);
        if (mood.text != null) cell.Text(mood.text, at, y + 76f, width, 22f, mood.color, 13f);
        cell.Hit(0f, 0f, cell.W, cell.H, () =>
        {
            _sector = trade.sector;
            Refresh();
        }, CompanyNaming.SectorName(trade.sector), string.Join("\n", trade.firms.Take(6)
            .Select(company => $"{FirmName(company)}  {Pct(company.scale / (float)trade.total)}")));
    }

    // 集中程度：外资过半、国企为主、独占、寡头、竞争
    private (string text, Color32 color) Concentration(Trade trade)
    {
        float stateShare = trade.firms.Where(company => company.state).Sum(company => company.scale) / (float)trade.total;
        float foreignShare = trade.firms.Where(company => company.foreign_empire_id >= 0).Sum(company => company.scale) / (float)trade.total;
        IGrouping<long, CompanyData> lead = trade.firms.Where(company => !company.state).GroupBy(Controller)
            .OrderByDescending(group => group.Sum(company => company.scale)).FirstOrDefault();
        float top = lead == null ? 0f : lead.Sum(company => company.scale) / (float)trade.total;
        if (foreignShare >= 0.5f) return (LM.Get("company_chip_foreign_led"), ShellColors.Orange);
        if (stateShare >= 0.5f) return (Word("company_chip_state_led"), ShellColors.Cyan);
        if (top >= CompanyRules.Numbers.gouge_from) return (LM.Get("company_chip_monopoly"), ShellColors.Red);
        return trade.firms.Count >= 2 && (trade.firms[0].scale + trade.firms[1].scale) / (float)trade.total >= 0.6f
            ? (LM.Get("company_chip_oligopoly"), ShellColors.Orange) : (LM.Get("company_chip_competitive"), ShellColors.Green);
    }

    // 行情：行会定价、抬价、价格战、皇商专营；没有就是空
    private (string text, Color32 color) Mood(Trade trade)
    {
        float gouge = CompanySystem.Markup(_realm, trade.sector);
        if (CompanySystem.HasGuild(_realm, trade.sector))
            return (string.Format(LM.Get("company_chip_guild"), Pct(CompanyRules.Guild.guild_markup)), ShellColors.Gold);
        if (gouge >= 0.05f) return (string.Format(LM.Get("company_chip_gouging"), Pct(gouge)), ShellColors.Red);
        if (gouge < 0f) return (string.Format(LM.Get("company_chip_price_war"), Pct(-gouge)), ShellColors.Cyan);
        return trade.firms.Any(CompanySystem.Licensed) ? (LM.Get("company_tag_licensed"), ShellColors.Gold) : (null, ShellColors.Text);
    }

    // 外国握着这一行几成：关键行业外资过半另说
    private static (string brief, string full) ForeignNote(Trade trade)
    {
        var holders = trade.firms.Where(company => company.foreign_empire_id >= 0 && CompanySystem.ForeignOwner(company) != null)
            .GroupBy(company => company.foreign_empire_id)
            .Select(group => (empire: CompanySystem.ForeignOwner(group.First()), share: group.Sum(company => company.scale) / (float)trade.total))
            .OrderByDescending(item => item.share).ToList();
        if (holders.Count == 0) return (null, null);
        (Empire empire, float share) = holders[0];
        string key = CompanySystem.Strategic.Contains(trade.sector) && holders.Sum(item => item.share) >= 0.5f
            ? "company_trade_foreign_majority" : "company_trade_foreign_hold";
        return ($"{empire.GetEmpireName()} {Pct(share)}",
            string.Format(LM.Get(key), empire.GetEmpireFullName(), CompanyNaming.SectorName(trade.sector), Pct(share)));
    }

    // 选中的行业：头几家、行情、厂区、用工、外资(没有外资看军需、产值)
    private void DrawTrade(Pane card, Trade trade)
    {
        const int named = 3;
        for (int i = 0; i < Mathf.Min(named, trade.firms.Count); i++)
            DrawFirmRow(card, i * 58f, 52f, trade.firms[i], Palette[i], Pct(trade.firms[i].scale / (float)trade.total));
        float y = named * 58f;
        card.Fill(0f, y, card.W, 2f, ShellColors.Rule);
        y += 6f;
        (string text, Color32 color) mood = Mood(trade);
        card.Line(0f, y, card.W, "market", LM.Get("terminal_modern_phase"), mood.text ?? LM.Get("company_mood_flat"), mood.text == null ? ShellColors.Muted : mood.color);
        List<FactorySite> sites = trade.firms.SelectMany(CompanySystem.Sites).ToList();
        card.Line(0f, y += 29f, card.W, "factory", LM.Get("company_col_sites"), Unit("company_unit_sites", sites.Count));
        card.Line(0f, y += 29f, card.W, "people", LM.Get("company_col_jobs"), sites.Sum(site => site.units.Sum(FactorySystem.JobsOf)).ToString("N0"));
        float orders = trade.firms.Sum(company => company.war_orders);
        (string brief, string full) foreign = ForeignNote(trade);
        // 打仗时军工行业接官府订单(见 CompanySystem.WarOrders)
        string ordersLine = orders > 0f ? $"{LM.Get("company_money_orders")} {Money(orders)}" : null;
        if (foreign.brief != null)
            card.Line(0f, y += 29f, card.W, "whiteflag", LM.Get("company_tag_foreign"), foreign.brief, ShellColors.Orange,
                ordersLine == null ? foreign.full : foreign.full + "\n" + ordersLine);
        else if (orders > 0f) card.Line(0f, y += 29f, card.W, "rifle_shells", LM.Get("company_money_orders"), Money(orders), ShellColors.Red);
        else card.Line(0f, y += 29f, card.W, "cash_coins", LM.Get("company_col_output"), Money(trade.value), ShellColors.Gold);
        CompanyData lead = trade.firms[0];
        int id = lead.id;
        float half = (card.W - 6f) / 2f, foot = card.H - 34f;
        card.Button(LM.Get("company_nav_directory") + " " + Unit("company_unit_firms", trade.firms.Count), 0f, foot, half, 34f, () => ShowTrade(trade.sector), true);
        card.Button(LM.Get(lead.state ? "enterprise_to_private" : "enterprise_to_state"), half + 6f, foot, half, 34f, () => ToggleState(id), false, true, lead.name,
            LM.Get("company_nationalize_tip"));
    }

    // 公司一行：色条、东家头像(官办、外资、没有东家的画形态小图)、名号、东家，右边一个数
    private void DrawFirmRow(Pane pane, float y, float height, CompanyData company, Color32 color, string value, Color32? valueColor = null, string tip = null)
    {
        float width = pane.W;
        Pane cell = pane.Cell(0f, y, width, height);
        cell.Fill(8f, 8f, 8f, height - 16f, color);
        float size = Mathf.Min(40f, height - 10f), left = 24f;
        PersonView owner = OwnerOf(company);
        if (owner.Exists) cell.Avatar(owner, left, (height - size) / 2f, size);
        else cell.Picture(FormIcon(company), left, (height - size) / 2f, size, size);
        left += size + 8f;
        float wide = Pane.TextWidth(value, 16f) + 6f;
        cell.Text(FirmName(company), left, height / 2f - 20f, width - left - wide - 12f, 20f);
        cell.Text(OwnerText(company), left, height / 2f, width - left - wide - 12f, 19f, Tag(company).color, 13f);
        cell.Text(value, width - wide - 8f, 0f, wide, height, valueColor ?? ShellColors.Gold, 16f, TextAnchor.MiddleRight);
        cell.Hit(0f, 0f, width, height, () => Show(company), company.name, tip ?? $"{TradeName(company)} · {Tag(company).text}");
    }

    private static PersonView OwnerOf(CompanyData company) =>
        company.state || CompanySystem.IsCharter(company) ? default : PersonView.Of(CompanySystem.Owner(company));

    // 东家一句：某氏；没有的写性质
    private static string OwnerText(CompanyData company) => company.state || string.IsNullOrEmpty(company.owner) || company.foreign_empire_id >= 0
        ? Tag(company).text : string.Format(LM.Get("company_owner_family"), company.owner);

    // ───────── 谁的钱 ─────────
    // 民营、官办、财阀、皇商、外资各占工业几成
    private static readonly string[] Kinds = { "private", "state", "group", "licensed", "foreign" };

    private static readonly Color32[] KindColors =
    {
        ShellColors.Hex(0x8A7434), ShellColors.Hex(0x8D3526), ShellColors.Hex(0x6D4A7C), ShellColors.Hex(0x5F8F50), ShellColors.Hex(0x4A7F86)
    };

    private static int KindOf(CompanyData company) => company.state ? 1 : company.foreign_empire_id >= 0 ? 4
        : company.group_clan_id >= 0 ? 2 : CompanySystem.Licensed(company) ? 3 : 0;

    private string KindName(int kind) => kind switch
    {
        0 => LM.Get(ShopEra ? "company_tag_shop" : "company_tag_private"),
        1 => LM.Get(ShopEra ? "company_tag_state_shop" : "company_tag_state"),
        2 => LM.Get("company_tag_group"),
        3 => LM.Get("company_tag_licensed"),
        _ => LM.Get("company_tag_foreign")
    };

    private void DrawMoneySplit(Pane card)
    {
        var shares = Enumerable.Range(0, Kinds.Length).Select(kind => (kind, share: ShareOf(company => KindOf(company) == kind)))
            .Where(item => item.share > 0f).OrderByDescending(item => item.share).ToList();
        if (shares.Count == 0)
        {
            card.Empty("money_bag", LM.Get("company_none"));
            return;
        }
        const int radius = 32;
        float side = (2 * radius + 6) * 2f;
        card.Pie(shares.Select(item => (item.share, KindColors[item.kind], (Sprite)null)).ToList(), 0f, (card.H - side) / 2f, radius, 16, ShellArt.Icon("money_bag"));
        float y = (card.H - shares.Count * 34f) / 2f;
        foreach ((int kind, float share) in shares)
        {
            int target = kind;
            Legend(card, side + 8f, y, card.W - side - 8f, KindColors[kind], CoIcon("tag_" + Kinds[kind]), KindName(kind), Pct(share), null, () => ShowKind(target));
            y += 34f;
        }
    }

    private void ShowKind(int kind)
    {
        _page = Page.Realm;
        ResetPage();
        _filter = Kinds[kind];
        Refresh();
    }

    // ───────── 天下各国 ─────────
    // 国旗、年产值、家数、头号、官办占；点一国改看它
    private void DrawRealms(Pane page, float top)
    {
        var realms = CompanySystem.All.Where(company => !CompanySystem.IsCharter(company)).Select(company => (company, host: CompanySystem.HostOf(company)))
            .Where(item => item.host?.Core?.data != null).GroupBy(item => item.host.Key)
            .Select(group => (realm: group.First().host, firms: group.Select(item => item.company).ToList()))
            .OrderByDescending(item => item.firms.Sum(company => company.value)).ToList();
        if (realms.Count == 0)
        {
            Nothing(page, top, "company_none");
            return;
        }
        _turn = Clamp(_turn, realms.Count, RealmPageSize);
        int pages = Pages(realms.Count, RealmPageSize);
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("company_card_realms"), "banners", pages > 1 ? null : realms.Count.ToString());
        card.Pager(card.W, -38f, _turn, pages, Turn);
        const float gap = 6f;
        float wide = (card.W - gap) / 2f, tall = (card.H - 5f * gap) / 6f, most = Mathf.Max(1f, realms[0].firms.Sum(company => company.value));
        int index = 0;
        foreach ((CompanyRealm realm, List<CompanyData> firms) in realms.Skip(_turn * RealmPageSize).Take(RealmPageSize))
        {
            float output = firms.Sum(company => company.value), middle = tall / 2f;
            int scale = firms.Sum(company => company.scale);
            float state = scale <= 0 ? 0f : firms.Where(company => company.state).Sum(company => company.scale) / (float)scale;
            CompanyData lead = firms.OrderByDescending(CompanySystem.Worth).First();
            bool on = realm == _realm;
            Pane cell = card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall, on);
            index++;
            cell.Flag(realm.Core, 10f, middle - 26f, 72f);
            cell.Text(realm.ShortName, 94f, middle - 40f, 170f, 24f, on ? ShellColors.Gold : ShellColors.Text, 18f);
            cell.Text(Unit("company_unit_firms", firms.Count), wide - 110f, middle - 40f, 100f, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Icon("factory", 94f, middle - 14f);
            cell.Bar(128f, middle - 5f, wide - 128f - 78f, 10f, (output / most, Palette[2]));
            cell.Text(Money(output), wide - 74f, middle - 14f, 64f, 28f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            cell.Text(lead.short_name, 94f, middle + 15f, 200f, 22f, ShellColors.Gold, 14f);
            cell.Text($"{LM.Get("company_tag_state")} {Pct(state)}", wide - 140f, middle + 15f, 130f, 22f, ShellColors.Cyan, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, wide, tall, () => ShowRealm(realm), realm.Name, $"{LM.Get("company_col_top")} {lead.name}");
        }
    }

    // ───────── 名录 ─────────
    private const int DirectoryPageSize = 20;

    private void Filter(string filter)
    {
        _filter = filter;
        _turn = 0;
        Refresh();
    }

    private bool Passes(CompanyData company) => _filter switch
    {
        "" => true,
        "charter" => CompanySystem.IsCharter(company),
        "listed" => company.listed,
        _ => !CompanySystem.IsCharter(company) && Kinds[KindOf(company)] == _filter
    };

    private void DrawDirectory(Pane page)
    {
        ConglomerateData house = _groupFilter >= 0 ? _realm?.Conglomerates.FirstOrDefault(item => item.clan_id == _groupFilter) : null;
        List<CompanyData> pool = _hosted.Where(company => (house == null || company.group_clan_id == house.clan_id) &&
                                                          (_sector == null || company.sector == _sector)).ToList();
        List<CompanyData> list = pool.Where(Passes)
            .Where(company => _search.Length == 0 || company.name.Contains(_search) || company.owner?.Contains(_search) == true)
            .OrderByDescending(CompanySystem.Worth).ToList();
        var chips = new List<(string, bool, UnityAction)> { (LM.Get("empire_list_all"), _filter == "", () => Filter("")) };
        for (int i = 0; i < Kinds.Length; i++)
        {
            string id = Kinds[i];
            int kind = i;
            if (_filter == id || pool.Any(company => !CompanySystem.IsCharter(company) && KindOf(company) == kind))
                chips.Add((KindName(i), _filter == id, () => Filter(id)));
        }
        if (_filter == "charter" || pool.Any(CompanySystem.IsCharter)) chips.Add((LM.Get("company_tag_charter"), _filter == "charter", () => Filter("charter")));
        if (_filter == "listed" || pool.Any(company => company.listed)) chips.Add((LM.Get("company_kpi_listed"), _filter == "listed", () => Filter("listed")));
        if (house != null || _sector != null)
            chips.Add(((house?.name ?? CompanyNaming.SectorName(_sector)) + " ×", true, () =>
            {
                _sector = null;
                _groupFilter = -1L;
                Filter("");
            }));
        float top = RealmShell.Head(page, chips.ToArray(), ("list", Unit("company_unit_firms", list.Count), ShellColors.Text, null));
        page.Search(page.W - 290f, 0f, 190f, _search, LM.Get("company_search"), text =>
        {
            _search = text;
            _turn = 0;
            Refresh();
        });
        if (pool.Count == 0)
        {
            Nothing(page, top, "company_none");
            return;
        }
        _turn = Clamp(_turn, list.Count, DirectoryPageSize);
        Pane card = page.Card(0f, top, page.W, page.H - top, Word("company_page_directory"), "list");
        card.Pager(card.W, -38f, _turn, Pages(list.Count, DirectoryPageSize), Turn);
        if (list.Count == 0)
        {
            card.Empty("list", LM.Get("company_search_none"));
            return;
        }
        const float gap = 5f;
        const int rows = DirectoryPageSize / 2;
        float wide = (card.W - gap) / 2f, tall = (card.H - (rows - 1) * gap) / rows, most = Mathf.Max(1f, _hosted.Max(CompanySystem.Worth));
        int index = 0;
        foreach (CompanyData company in list.Skip(_turn * DirectoryPageSize).Take(DirectoryPageSize))
        {
            DrawDirectoryCell(card.Cell(index / rows * (wide + gap), index % rows * (tall + gap), wide, tall), company, most);
            index++;
        }
    }

    private void DrawDirectoryCell(Pane cell, CompanyData company, float most)
    {
        bool charter = CompanySystem.IsCharter(company);
        float middle = cell.H / 2f, gouge = charter ? 0f : CompanySystem.Markup(_realm, company.sector), worth = CompanySystem.Worth(company);
        (string text, Color32 color) tag = Tag(company);
        cell.Picture(CompanyIcon(company), 8f, middle - 20f, 40f, 40f);
        cell.Text(FirmName(company), 56f, middle - 21f, 190f, 21f);
        string trade = charter ? LM.Get("company_sector_charter") : TradeName(company) + (gouge >= 0.05f ? " ▲" : gouge < 0f ? " ▼" : "");
        cell.Text(trade, 56f, middle, 92f, 20f, gouge >= 0.05f ? ShellColors.Orange : gouge < 0f ? ShellColors.Cyan : ShellColors.Muted, 14f);
        cell.Text(tag.text, 152f, middle, 92f, 20f, tag.color, 14f);
        cell.Bar(254f, middle - 5f, cell.W - 254f - 76f, 10f, (Mathf.Max(0f, worth) / most, Palette[2]));
        cell.Text(Money(worth), cell.W - 72f, 0f, 64f, cell.H, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
        cell.Hit(0f, 0f, cell.W, cell.H, () => Show(company), company.name, string.Join("\n", OwnerText(company),
            $"{LM.Get("company_col_scale")} {company.scale}", $"{LM.Get("company_profit")} {Money(company.profit)}",
            $"{LM.Get("company_reputation")} {Mathf.RoundToInt(company.reputation)}"));
    }
}
