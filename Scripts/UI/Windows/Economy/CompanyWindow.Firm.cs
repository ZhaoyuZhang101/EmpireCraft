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

// 公司窗口的公司详情：概况(名号、股价、东家、各城、处置)、厂区、大事三签
public partial class CompanyWindow
{
    private (string, bool, UnityAction)[] FirmTabs(string middle) => new (string, bool, UnityAction)[]
    {
        (LM.Get("company_card_overview"), _tab == 0, () => Tab(0)), (middle, _tab == 1, () => Tab(1)), (LM.Get("company_card_notes"), _tab == 2, () => Tab(2))
    };

    private void DrawCompany(Pane page)
    {
        CompanyData company = _company;
        CompanyRealm realm = CompanySystem.HostOf(company);
        List<FactorySite> sites = CompanySystem.Sites(company);
        var facts = new List<(string, string, Color32, string)>();
        if (company.listed)
        {
            float change = StockMarketSystem.Change(company.prices);
            facts.Add(("edict", $"{company.price:0.0} {StockMarketSystem.ChangeText(change)}", MoveColor(change), LM.Get("company_card_stock")));
        }
        facts.Add(("calendar", string.Format(LM.Get("company_founded_years"), Date.getYearsSince(company.founded)), ShellColors.Text, LM.Get("company_founded")));
        float top = RealmShell.Head(page, FirmTabs(LM.Get("company_col_sites")), facts.ToArray());
        if (_tab == 1)
        {
            DrawSites(page, top, company, sites);
            return;
        }
        if (_tab == 2)
        {
            DrawNotes(page, top, company);
            return;
        }
        CompanyForm form = CompanyRules.FormOf(company);
        const float left = 378f, upper = 368f;
        float below = top + upper + 8f, lower = page.H - below;
        DrawOverview(page.Card(0f, top, left, upper, company.name, CompanyIcon(company), Tag(company).text), company, realm, form);
        Pane money = page.Card(left + 8f, top, page.W - left - 8f, upper, LM.Get(company.listed ? "company_card_stock" : "company_card_shares"),
            company.listed ? CoIcon("page_stocks") : TradeIcon(company.sector), null);
        float ledger = company.state ? 0f : 58f;
        if (company.listed) DrawStock(money, money.H - ledger, company);
        else DrawPeers(money, money.H - ledger, company, realm);
        if (ledger > 0f) DrawMoney(money, money.H - 52f, company);
        DrawOwner(page.Card(0f, below, 298f, lower, LM.Get("company_card_owner"), CoIcon("owner"), null), company);
        DrawSiteMap(page.Card(306f, below, 366f, lower, LM.Get("company_col_sites"), "factory", Unit("company_unit_sites", sites.Count)), company, realm, sites);
        DrawActions(page.Card(680f, below, page.W - 680f, lower, LM.Get("faction_card_claim_actions"), "seal", null, true), company, realm, form);
    }

    // 名号(可改)、四笔数，底下各项一行一条(多了可滚)
    private void DrawOverview(Pane card, CompanyData company, CompanyRealm realm, CompanyForm form)
    {
        int id = company.id;
        card.Picture(FormIcon(company), 0f, 0f, 56f, 56f);
        card.Input(66f, 0f, card.W - 66f, 30f, company.name, LM.Get("company_rename"), text =>
        {
            CompanySystem.Rename(CompanySystem.ById(id), text);
            Refresh();
        }, 16);
        card.Text(string.Join(" · ", new[] { CompanySystem.OwnershipName(company), TradeName(company), CompanyRules.Label(form) }.Where(text => !string.IsNullOrEmpty(text))),
            66f, 32f, card.W - 66f, 24f, ShellColors.Gold, 14f);
        float half = (card.W - 6f) / 2f;
        card.Stat(0f, 64f, half, 46f, "flag", LM.Get("company_reputation"), Mathf.RoundToInt(company.reputation).ToString(),
            company.reputation >= 60f ? ShellColors.Green : company.reputation < 30f ? ShellColors.Red : ShellColors.Text);
        card.Stat(half + 6f, 64f, half, 46f, "money_bag", LM.Get("company_worth"), Money(CompanySystem.Worth(company)), ShellColors.Gold);
        card.Stat(0f, 116f, half, 46f, "ingots", LM.Get("company_capital"), company.state ? "—" : Money(company.capital),
            company.capital < 0f ? ShellColors.Red : ShellColors.Text);
        card.Stat(half + 6f, 116f, half, 46f, "cash_coins", LM.Get("company_profit"), Money(company.profit), company.profit < 0f ? ShellColors.Red : ShellColors.Green);

        var lines = new List<Action<Pane, float>>();
        void Add(Sprite icon, string label, string value, Color32? color = null, UnityAction action = null, string tip = null) =>
            lines.Add((pane, y) => pane.Line(0f, y, pane.W, icon, label, value, color, tip, action));
        City home = CompanySystem.Home(company);
        if (home != null) Add(ShellArt.Icon("city"), LM.Get("company_home"), $"{home.GetCityName()} · {realm?.ShortName}", null, () => OpenCityWindow(home));
        if (realm != null)
        {
            List<CompanyData> peers = Peers(company, realm);
            int total = peers.Sum(other => other.scale);
            float share = total <= 0 ? 0f : company.scale / (float)total;
            lines.Add((pane, y) => pane.Meter(0f, y, pane.W, TradeIcon(company.sector), LM.Get("company_col_trade_share"), share, Palette[2], Pct(share), 76f, 44f,
                string.Format(LM.Get("company_share_rank"), peers.IndexOf(company) + 1, peers.Count), () => ShowRealm(realm)));
        }
        if (company.group_clan_id >= 0 && realm?.Conglomerates.FirstOrDefault(item => item.clan_id == company.group_clan_id) is { } house)
            Add(CoIcon("tag_group"), LM.Get("company_group"), house.name, ShellColors.Gold, () =>
            {
                _influence = "group";
                ShowRealm(realm, Page.Influence);
            });
        // 官办厂由大家族承办(官督商办，见 CompanySystem.Contracts)：点开那一族
        if (company.state && company.contractor_clan_id >= 0 && SpecificClanManager.Get(company.contractor_clan_id) is { } contractor)
            Add(ShellArt.Icon("gentry"), LM.Get("company_contractor"), company.contract_paid > 0f
                ? string.Format(LM.Get("company_contractor_value"), GentrySystem.JunWang(contractor), Money(company.contract_paid))
                : GentrySystem.JunWang(contractor), ShellColors.Gold, () => SpecificClanWindow.ShowClan(contractor));
        if (CompanySystem.Licensed(company))
            Add(CoIcon("tag_licensed"), LM.Get("company_tag_licensed"), string.Format(LM.Get("company_years_left"),
                Mathf.CeilToInt(Mathf.Max(0f, CompanyRules.Guild.license_years - Date.getYearsSince(company.licensed_at)))), ShellColors.Gold);
        if (CompanySystem.ForeignOwner(company) is { } foreign)
        {
            CompanyData parent = CompanySystem.ById(company.foreign_company_id);
            Add(CoIcon("tag_foreign"), LM.Get("company_foreign"), parent?.short_name ?? foreign.GetEmpireName(), ShellColors.Orange,
                parent == null ? null : () => Show(parent), foreign.GetEmpireFullName() + (parent == null ? "" : " · " + parent.name));
        }
        float gouge = realm == null ? 0f : CompanySystem.Markup(realm, company.sector);
        if (gouge != 0f)
            Add(ShellArt.Icon("market"), LM.Get("terminal_modern_phase"), (gouge > 0f ? "▲ " : "▼ ") + Pct(Mathf.Abs(gouge)), gouge > 0f ? ShellColors.Orange : ShellColors.Cyan,
                null, string.Format(LM.Get(form.guild ? "company_guild_line" : gouge > 0f ? "company_gouging_line" : "company_price_war_line"), TradeName(company),
                    Mathf.RoundToInt(Mathf.Abs(gouge) * 100f)));
        const float from = 170f, step = 29f;
        Pane list = card.Scroll(0f, from, card.W, card.H - from, lines.Count * step, "company_facts");
        for (int i = 0; i < lines.Count; i++) lines[i](list, i * step);
    }

    private static List<CompanyData> Peers(CompanyData company, CompanyRealm realm) => realm == null ? new List<CompanyData>()
        : Own(realm).Where(other => other.sector == company.sector).OrderByDescending(other => other.scale).ToList();

    // 股价：走势，下面现价、去年涨跌、市值；占卡上 height 高
    private static void DrawStock(Pane card, float height, CompanyData company)
    {
        float change = StockMarketSystem.Change(company.prices), curve = height - 60f, third = (card.W - 12f) / 3f, y = curve + 8f;
        if (company.prices is { Count: >= 2 }) card.Curve(0f, 0f, card.W, curve, company.prices, MoveFill(change), false);
        else card.Sub(0f, 0f, card.W, curve).Empty("market", LM.Get("company_stock_new"));
        card.Stat(0f, y, third, 46f, "edict", LM.Get("company_card_stock"), company.price.ToString("0.0"), ShellColors.Gold);
        card.Stat(third + 6f, y, third, 46f, "market", LM.Get("company_stock_change"), StockMarketSystem.ChangeText(change), MoveColor(change));
        card.Stat(2f * (third + 6f), y, third, 46f, "money_bag", LM.Get("stock_col_cap"), Money(company.price * StockMarketSystem.Shares));
    }

    // 没上市的：本行各家各占几成
    private void DrawPeers(Pane card, float height, CompanyData company, CompanyRealm realm)
    {
        List<CompanyData> peers = Peers(company, realm);
        float total = peers.Sum(other => other.scale);
        if (total <= 0f)
        {
            card.Sub(0f, 0f, card.W, height).Empty("factory", LM.Get("company_none"));
            return;
        }
        const int radius = 52;
        const float side = (2 * radius + 6) * 2f, row = 46f;
        card.Pie(Slices(peers.Select(other => other.scale / total)), 0f, (height - side) / 2f, radius, 26, TradeIcon(company.sector));
        Pane list = card.Scroll(side + 14f, 0f, card.W - side - 14f, height - 4f, peers.Count * (row + 5f), "company_peers");
        for (int i = 0; i < peers.Count; i++)
            DrawFirmRow(list, i * (row + 5f), row, peers[i], i < 4 ? Shade(i) : Rest, Pct(peers[i].scale / total), peers[i] == company ? ShellColors.Gold : ShellColors.Text);
    }

    // 去年的钱(见 CompanySystem.Capital.cs)：交的商税、分给东家的红、借给国库的国债、接的军需订单
    private static void DrawMoney(Pane card, float y, CompanyData company)
    {
        float wide = (card.W - 18f) / 4f;
        string Value(float value) => value > 0f ? Money(value) : "—";
        Color32 Shown(float value, Color32 color) => value > 0f ? color : ShellColors.Muted;
        float lent = CompanySystem.Lent(company);
        string tip = LM.Get("company_money_hint");
        card.Stat(0f, y, wide, 46f, "cash_coins", LM.Get("company_money_tax"), Value(company.tax_paid), Shown(company.tax_paid, ShellColors.Green), tip);
        card.Stat(wide + 6f, y, wide, 46f, "ingots", LM.Get("company_money_dividend"), Value(company.dividend), Shown(company.dividend, ShellColors.Gold), tip);
        card.Stat(2f * (wide + 6f), y, wide, 46f, "keys", LM.Get("company_money_lent"), Value(lent), Shown(lent, ShellColors.Orange), tip);
        card.Stat(3f * (wide + 6f), y, wide, 46f, "rifle_shells", LM.Get("company_money_orders"), Value(company.war_orders), Shown(company.war_orders, ShellColors.Red), tip);
    }

    // 东家其人(族谱里的真人，过世由子女接掌，见 CompanySystem.Capital.cs)：头像、靠山、股份的饼、生平近事
    private void DrawOwner(Pane card, CompanyData company)
    {
        PersonalClanIdentity person = company.state ? null : CompanySystem.Owner(company);
        float state = company.state ? 1f : company.state_share;
        Kingdom foreign = company.state ? null : CompanySystem.ForeignOwner(company)?.CoreKingdom;
        string family = string.IsNullOrEmpty(company.owner) ? Tag(company).text : string.Format(LM.Get("company_owner_family"), company.owner);
        if (company.state)
        {
            Pane cell = card.Cell(0f, 0f, card.W, 60f);
            cell.Flag(_realm?.Core, 8f, 8f, 66f);
            cell.Text(_realm?.ShortName, 84f, 8f, card.W - 92f, 22f);
            cell.Text(Tag(company).text, 84f, 30f, card.W - 92f, 22f, ShellColors.Cyan, 14f);
        }
        else
        {
            string name = person?.name ?? company.owner_name;
            card.Person(0f, 0f, card.W, 60f, PersonView.Of(person), string.IsNullOrEmpty(name) ? family : name, family,
                person != null ? string.Format(LM.Get("company_owner_years"), person.age) : string.IsNullOrEmpty(name) ? null : LM.Get("company_owner_dead"));
        }
        const int radius = 22;
        const float side = (2 * radius + 6) * 2f, x = side + 8f;
        Color32 holder = foreign != null ? KindColors[4] : KindColors[0];
        card.Pie(new List<(float, Color32, Sprite)> { (state, KindColors[1], null), (1f - state, holder, null) }, 0f, 68f, radius, 14, CoIcon("owner"));
        float y = 68f, wide = card.W - x;
        if (state < 1f)
        {
            Legend(card, x, y, wide, holder, foreign != null ? KingdomFlagSystem.BadgeIcon(foreign) : CoIcon("owner"),
                foreign != null ? foreign.GetKingdomName() : family, Pct(1f - state));
            y += 34f;
        }
        if (state > 0f)
        {
            Legend(card, x, y, wide, KindColors[1], CoIcon("tag_state"), LM.Get("company_holder_treasury"), Pct(state));
            y += 34f;
        }
        if (CompanySystem.Protected(company))
            card.Line(x, y, wide, CoIcon("patron"), LM.Get("company_patron"), company.patron_name, ShellColors.Gold, string.Format(LM.Get("company_patron_value"),
                company.patron_name, Mathf.Max(0, CompanyRules.Capital.patron_years - Date.getYearsSince(company.patron_since))));
        List<PersonalHistoryRecord> recent = person?.personal_history?.Where(record => record != null && record.major).ToList() ?? new List<PersonalHistoryRecord>();
        float from = 68f + side + 6f;
        foreach (PersonalHistoryRecord record in recent.Skip(Mathf.Max(0, recent.Count - 2)))
        {
            card.Text(record.content, 0f, from, card.W, 38f, ShellColors.Muted, 13f, TextAnchor.UpperLeft, true);
            from += 39f;
        }
    }

    // 各城的厂区：有它家厂的城照占本城产值几成上色，点一城去城市页
    private void DrawSiteMap(Pane card, CompanyData company, CompanyRealm realm, List<FactorySite> sites)
    {
        Dictionary<long, (City city, float share)> held = sites.Select(FactorySystem.CityOf).Where(city => city != null).Distinct().ToDictionary(city => city.id, city =>
        {
            CityBook book = BookOf(city);
            float mine = book.firms.TryGetValue(company, out Holding holding) ? holding.value : 0f;
            return (city, book.total <= 0f ? 0f : mine / book.total);
        });
        if (held.Count == 0 || realm == null)
        {
            card.Empty("factory", LM.Get("company_sites_none"));
            return;
        }
        var own = new HashSet<long>(realm.Cities.Select(city => city.id));
        Sprite mark = CompanyIcon(company);
        ShellMap.Cities(card, 0f, 0f, card.W, card.H, "company_sites:" + company.id, held.Values.Select(item => item.city.kingdom).Where(kingdom => kingdom != null).Distinct().ToList(),
            "", city => held.TryGetValue(city.id, out var item) ? Color32.Lerp(CityValueLow, CityValueHigh, item.share) : own.Contains(city.id) ? ShellColors.Blank : null,
            city => own.Contains(city.id) ? city.id : city.kingdom, city => held.ContainsKey(city.id), city => held.ContainsKey(city.id) ? mark : null,
            city => city.GetCityName() + (held.TryGetValue(city.id, out var item) ? " " + Pct(item.share) : ""), city =>
            {
                if (!held.ContainsKey(city.id)) return;
                _cityId = city.id;
                Go(Page.Cities);
            });
    }

    // 处置：改官营/民营、格局；国库入股、减持；皇商特许；令其捐纳、抄没(有靠山的抄不得)
    private void DrawActions(Pane card, CompanyData company, CompanyRealm realm, CompanyForm form)
    {
        if (realm == null) return;
        int id = company.id;
        bool licensed = CompanySystem.Licensed(company);
        var tiles = new List<(Sprite icon, string title, string line, Color32 color, bool enabled, UnityAction action, string tip)>
        {
            (CoIcon(company.state ? "tag_private" : "tag_state"), LM.Get(company.state ? "enterprise_to_private" : "enterprise_to_state"), null, ShellColors.Muted, true,
                () => ToggleState(id), LM.Get("company_nationalize_tip")),
            (CoIcon("page_landscape"), LM.Get("company_nav_landscape"), null, ShellColors.Muted, true, () =>
            {
                ShowRealm(realm);
                _sector = company.sector;
                Refresh();
            }, Word("company_landscape_sub"))
        };
        // 国库入股、减持(一回一成，见 CompanySystem.BuyStake)；商号的年代不入股
        if (StakeBlock(company) == null)
        {
            tiles.Add((ShellArt.Icon("cash_coins"), LM.Get("company_buy"), Money(Mathf.Max(1f, CompanySystem.Worth(company) * CompanySystem.StakeStep)), ShellColors.Gold, true,
                () => Toast(CompanySystem.BuyStake(CompanySystem.ById(id))), LM.Get("company_stake_buy")));
            tiles.Add((ShellArt.Icon("money_bag"), LM.Get("company_sell"), Pct(company.state_share), ShellColors.Cyan, company.state_share > 0.001f,
                () => Toast(CompanySystem.SellStake(CompanySystem.ById(id))), LM.Get("company_stake_sell")));
        }
        // 皇商特许(商号的年代)
        if (!company.state && form.license)
            tiles.Add((CoIcon("tag_licensed"), LM.Get(licensed ? "company_license_revoke" : "company_license_grant"), null, ShellColors.Muted, true,
                () => Toast(CompanySystem.Licensed(CompanySystem.ById(id)) ? CompanySystem.RevokeLicense(CompanySystem.ById(id)) : CompanySystem.GrantLicense(CompanySystem.ById(id))),
                LM.Get("company_licensed_hint")));
        if (!company.state && form.guild && company.foreign_empire_id < 0 && !(string.IsNullOrEmpty(company.owner_name) && string.IsNullOrEmpty(company.owner)))
        {
            bool shielded = CompanySystem.Protected(company);
            tiles.Add((CoIcon("act_donate"), LM.Get("company_act_donate"), null, ShellColors.Muted, true, () => Toast(CompanySystem.Donate(CompanySystem.ById(id))), null));
            tiles.Add((CoIcon("act_confiscate"), LM.Get("company_act_confiscate"), shielded ? LM.Get("company_patron") : null, ShellColors.Gold, !shielded,
                () => Toast(CompanySystem.Confiscate(CompanySystem.ById(id))), shielded ? company.patron_name : null));
        }
        const float gap = 6f;
        float tall = (card.H - 2f * gap) / 3f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (tiles.Count + 1) / 2 * (tall + gap) - gap, "company_actions");
        float wide = (list.W - gap) / 2f;
        for (int i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            list.Tile(i % 2 * (wide + gap), i / 2 * (tall + gap), wide, tall, tile.icon, tile.title, tile.line, tile.color, false, tile.enabled, tile.action, tile.tip);
        }
    }

    // ───────── 厂区 ─────────
    // 上面出的货，下面各片厂区：在哪座城、有哪些厂、用工、产值；点开厂区小窗口
    private void DrawSites(Pane page, float top, CompanyData company, List<FactorySite> sites)
    {
        if (sites.Count == 0)
        {
            page.Card(0f, top, page.W, page.H - top).Empty("factory", LM.Get("company_sites_none"));
            return;
        }
        var products = new Dictionary<string, float>();
        foreach (FactoryUnit unit in sites.SelectMany(site => site.units))
            if (CommodityMarketSystem.Table.factories.TryGetValue(unit.type, out CommodityRecipe recipe))
                foreach (KeyValuePair<string, float> output in recipe.outputs)
                    products[output.Key] = (products.TryGetValue(output.Key, out float sum) ? sum : 0f) + output.Value * Mathf.Max(1, unit.level);
        float from = top;
        if (products.Count > 0)
        {
            const int most = 6;
            Pane goods = page.Card(0f, top, page.W, 112f, LM.Get("company_products"), "market");
            float each = (goods.W - (most - 1) * 6f) / most;
            int at = 0;
            foreach (KeyValuePair<string, float> pair in products.OrderByDescending(pair => pair.Value).Take(most))
            {
                Pane cell = goods.Cell(at++ * (each + 6f), 0f, each, goods.H);
                cell.Picture(MarketWindow.GoodIcon(pair.Key), 8f, (goods.H - 32f) / 2f, 32f, 32f);
                cell.Text(GoodName(pair.Key), 46f, 0f, each - 92f, goods.H);
                cell.Text(pair.Value.ToString("0.#"), each - 48f, 0f, 40f, goods.H, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            }
            from += 120f;
        }
        const int size = 12;
        List<FactorySite> list = sites.OrderByDescending(site => site.units.Sum(FactorySystem.ValueOf)).ToList();
        _turn = Clamp(_turn, list.Count, size);
        Pane card = page.Card(0f, from, page.W, page.H - from, LM.Get("company_card_business"), "factory");
        card.Pager(card.W, -38f, _turn, Pages(list.Count, size), Turn);
        const float gap = 6f;
        float wide = (card.W - gap) / 2f, tall = (card.H - 5f * gap) / 6f, middle = tall / 2f, top1 = Mathf.Max(1f, list[0].units.Sum(FactorySystem.ValueOf));
        int index = 0;
        foreach (FactorySite site in list.Skip(_turn * size).Take(size))
        {
            City city = FactorySystem.CityOf(site);
            float value = site.units.Sum(FactorySystem.ValueOf);
            string units = string.Join(LM.Get("list_separator"), site.units.GroupBy(unit => unit.type)
                .Select(group => FactorySystem.TypeName(group.Key, city) + (group.Count() > 1 ? "×" + group.Count() : "")));
            Pane cell = card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall);
            index++;
            cell.Picture(TradeIcon(site.units.FirstOrDefault()?.type ?? ""), 9f, middle - 24f, 48f, 48f);
            cell.Text(FactorySystem.Label(site), 66f, middle - 26f, 170f, 24f);
            cell.Text(city?.GetCityName(), 66f, middle, 100f, 22f, ShellColors.Gold, 14f);
            cell.Icon("people", 240f, middle - 27f, 24f);
            cell.Text(site.units.Sum(FactorySystem.JobsOf).ToString("N0"), 268f, middle - 27f, 80f, 24f, ShellColors.Text, 15f);
            cell.Text(Money(value), wide - 90f, middle - 27f, 82f, 24f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            cell.Bar(240f, middle + 8f, wide - 250f, 10f, (value / top1, Palette[2]));
            cell.Hit(0f, 0f, wide, tall, () => FactoryWindow.Open(site), FactorySystem.Label(site), units);
        }
    }

    private static string GoodName(string id) =>
        CommodityMarketSystem.TryGetGood(id, out CommodityConfig good) ? DiplomacyLedger.GoodName(good) : id;

    // 大事记：近的在上
    private static void DrawNotes(Pane page, float top, CompanyData company)
    {
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("company_card_notes"), "open_book");
        List<CompanyNote> notes = company.notes?.Where(note => note != null).Reverse().ToList() ?? new List<CompanyNote>();
        if (notes.Count == 0)
        {
            card.Empty("open_book", LM.Get("company_notes_none"));
            return;
        }
        const float tall = 62f, gap = 6f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, notes.Count * (tall + gap) - gap, "company_notes:" + company.id);
        for (int i = 0; i < notes.Count; i++)
        {
            Pane cell = list.Cell(0f, i * (tall + gap), list.W, tall);
            cell.Text(string.Format(LM.Get("company_years_ago"), Date.getYearsSince(notes[i].at)), 12f, 0f, 110f, tall, ShellColors.Gold);
            cell.Fill(126f, 12f, 2f, tall - 24f, ShellColors.Rule);
            cell.Text(notes[i].text, 140f, 4f, list.W - 152f, tall - 8f, ShellColors.Text, 16f, TextAnchor.MiddleLeft, true);
        }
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
        if (_page == Page.Company && CompanySystem.Of(first) is { } now) _companyId = now.id;
        Refresh();
    }
}
