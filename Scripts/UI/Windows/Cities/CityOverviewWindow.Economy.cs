using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 城市窗口的财政(收支 / 治理)、产业、土地三页
public partial class CityOverviewWindow
{
    private (string, bool, UnityAction)[] Tabs(params string[] keys) => keys.Select((key, i) =>
        (LM.Get(key), _tab == i, (UnityAction)(() => Turn(_page, i)))).ToArray();

    // ───────── 财政 ─────────
    private void DrawFiscal(Pane page, City city)
    {
        _tab = Mathf.Clamp(_tab, 0, 1);
        float top = Head(page, city, Tabs("cityw_fiscal_flow", "cityw_fiscal_rule"));
        if (_tab == 1) DrawGovernance(page, city, top);
        else DrawFlows(page, city, top);
    }

    private void DrawFlows(Pane page, City city, float top)
    {
        bool on = TreasurySystem.Enabled(city);
        Pane chart = page.WholeCard(0f, top, 736f, 298f, LM.Get("fiscal_chart_title"), "cash_coins");
        if (on) DrawChart(chart, 11f, 45f, 714f, 242f, MonthlyFlows(city));
        else chart.Empty("cash_coins", LM.Get("fiscal_chart_no_record"));

        Pane kept = page.WholeCard(748f, top, 250f, 298f, LM.Get("cityw_kept"), "money_bag");
        long cash = city.GetTreasuryBalance();
        kept.Stat(11f, 45f, 228f, 54f, "cash_coins", LM.Get("cityw_coffer"), Money(cash), Sign(cash), LM.Get("ruler_money"));
        if (on)
        {
            kept.Line(11f, 107f, 228f, "lock", LM.Get("cityw_reserve"), Money(TreasurySystem.SafetyReserve(city)), ShellColors.Orange,
                LM.Get("fiscal_safety_reserve"));
            kept.Line(11f, 137f, 228f, "ingots", LM.Get("cityw_available"), Money(TreasurySystem.DiscretionaryBalance(city)), ShellColors.Green,
                LM.Get("fiscal_available"));
        }
        kept.Line(11f, 167f, 228f, "wheat", LM.Get("cityw_grain"), city.getTotalFood().ToString());
        if (on)
        {
            TreasuryReport report = TreasurySystem.Report(city);
            kept.Line(11f, 197f, 228f, "palace", LM.Get("cityw_sent_up"), Money(report.transfer_out), ShellColors.Muted, LM.Get("fiscal_transfers") + "\n" +
                TreasurySystem.TransferText(report));
            kept.Line(11f, 227f, 228f, "envoy", LM.Get("cityw_sent_down"), Money(report.transfer_in), ShellColors.Muted, LM.Get("fiscal_transfers") + "\n" +
                TreasurySystem.TransferText(report));
            kept.Line(11f, 257f, 228f, "list", LM.Get("fiscal_chart_net"), Money(report.operating_balance), Sign(report.operating_balance),
                $"{LM.Get("fiscal_operating_balance")}\n{LM.Get("fiscal_cash_balance")} {Money(report.cash_balance)}\n{TreasurySystem.SpendingText(report)}");
        }

        float low = top + 310f, tall = 722f - low;
        Dictionary<string, long> earned = null, spent = null;
        Dictionary<string, long> shared = null;
        if (on)
        {
            TreasuryReport report = TreasurySystem.Report(city);
            earned = report.income_sources;
            spent = report.expense_sources;
            shared = report.tax_transfer_sources;
        }
        DrawSources(page.WholeCard(0f, low, 305f, tall, LM.Get("fiscal_chart_in"), "ingots", on ? Money(TreasurySystem.Report(city).income) : null), earned, shared,
            ShellColors.For, "city_income");
        DrawSources(page.WholeCard(317f, low, 305f, tall, LM.Get("fiscal_chart_out"), "money_bag", on ? Money(TreasurySystem.Report(city).expense) : null), spent, null,
            ShellColors.Against, "city_expense");
        DrawPolicies(page.WholeCard(634f, low, 364f, tall, LM.Get("cityw_policy"), "edict", null, true), city, 342f);
    }

    // 近十二个月逐月的进出(国家的见 TreasurySystem.MonthlyFlows)：下标 0 是十一个月前
    private static (int month, long earned, long spent)[] MonthlyFlows(City city)
    {
        var months = new (int month, long earned, long spent)[12];
        double now = World.world.getCurWorldTime();
        for (int ago = 11; ago >= 0; ago--) months[11 - ago].month = Date.getMonth(now - ago * 5d);
        List<TreasuryPeriod> periods = city.GetOrCreate().treasury?.periods;
        if (periods == null) return months;
        foreach (TreasuryPeriod period in periods)
        {
            if (period == null || period.timestamp > now) continue;
            int ago = Date.getMonthsSince(period.timestamp);
            if (ago is < 0 or > 11) continue;
            months[11 - ago].earned += period.income?.Values.Sum() ?? 0L;
            months[11 - ago].spent += period.expense?.Values.Sum() ?? 0L;
        }
        return months;
    }

    // 绿的往上是进，红的往下是出；指着哪个月看哪个月的数
    private static void DrawChart(Pane card, float x, float y, float width, float height, (int month, long earned, long spent)[] months)
    {
        const float foot = 22f;
        float room = height - foot, most = Mathf.Max(1f, months.Max(month => Mathf.Max(month.earned, month.spent)));
        float up = Mathf.Max(1f, months.Max(month => (float)month.earned)), down = Mathf.Max(0f, months.Max(month => (float)month.spent));
        float axis = y + Mathf.Clamp(up / (up + down), 0.15f, 0.85f) * room, scale = Mathf.Min((axis - y) / up, down > 0f ? (y + room - axis) / down : most);
        float step = width / months.Length, bar = Mathf.Round(step * 0.5f / 2f) * 2f;
        for (int i = 0; i < months.Length; i++)
        {
            (int month, long earned, long spent) = months[i];
            float left = x + i * step + (step - bar) / 2f, rise = Mathf.Round(earned * scale / 2f) * 2f, fall = Mathf.Round(spent * scale / 2f) * 2f;
            if (rise > 0f) card.Fade(left, axis - rise, bar, rise, ShellColors.For, ShellColors.Shade(ShellColors.For, 0.55f), false);
            if (fall > 0f) card.Fade(left, axis + 2f, bar, fall - 2f, ShellColors.Against, ShellColors.Shade(ShellColors.Against, 0.6f), false);
            bool now = i == months.Length - 1;
            string name = now ? LM.Get("fiscal_chart_current") : string.Format(LM.Get("fiscal_chart_month"), month);
            card.Text(name, x + i * step, y + room, step, foot, now ? ShellColors.Gold : ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            card.Hit(x + i * step, y, step, height, null, name, earned == 0L && spent == 0L ? LM.Get("fiscal_chart_no_record")
                : $"{LM.Get("fiscal_chart_in")} {Money(earned)}\n{LM.Get("fiscal_chart_out")} {Money(spent)}\n{LM.Get("fiscal_chart_net")} {Money(earned - spent)}");
        }
        card.Fill(x, axis, width, 2f, ShellColors.Rule);
    }

    private static string SourceIcon(string source) => source switch
    {
        "ResidentTax" or "SharedResidentTax" => "people",
        "LandTax" or "SharedLandTax" => "farmland",
        "IndustrialTax" or "SharedIndustrialTax" or "PublicEnterprise" => "factory",
        "CommercialTax" or "SharedCommercialTax" or "PublicTrade" or "Customs" => "market",
        "Military" or "War" or "MilitaryArrears" => "swords",
        "Garrison" or "GarrisonArrears" => "shield",
        "Governance" or "Administration" or "GovernanceArrears" => "governance",
        "Construction" => "wall",
        "Research" => "open_book",
        "Welfare" => "wheat",
        "Maintenance" => "broken_chain",
        "Diplomacy" or "Gift" or "Tribute" => "envoy",
        "InternalTransfer" or "ImperialLevy" => "envoy",
        "Palace" => "palace",
        "Rites" => "ding",
        "Tithe" => "temple",
        "Borrowing" or "DebtInterest" or "DebtPrincipal" or "Scrip" => "list",
        _ => "cash_coins"
    };

    private static void DrawSources(Pane card, Dictionary<string, long> sources, Dictionary<string, long> shared, Color32 color, string scroll)
    {
        var rows = (sources ?? new Dictionary<string, long>()).Where(pair => pair.Value > 0L).Select(pair => (pair.Key, pair.Value, down: false))
            .Concat((shared ?? new Dictionary<string, long>()).Where(pair => pair.Value > 0L).Select(pair => (pair.Key, pair.Value, down: true)))
            .OrderByDescending(row => row.Value).ToList();
        if (rows.Count == 0)
        {
            card.Empty("cash_coins", LM.Get("label_none"));
            return;
        }
        float width = card.W - 22f, most = rows[0].Value;
        Pane list = card.Scroll(11f, 45f, width, card.H - 54f, rows.Count * 32f, scroll);
        for (int i = 0; i < rows.Count; i++)
        {
            (string source, long amount, bool down) = rows[i];
            string name = LM.Get((down ? "fiscal_transfer_source_" : "fiscal_source_") + source);
            list.Meter(0f, i * 32f, list.W, SourceIcon(source), name, amount / most, down ? ShellColors.Gold : color, Money(amount), 108f, 62f, "");
        }
    }

    private void DrawPolicies(Pane card, City city, float width)
    {
        CityStabilityData state = CityStabilitySystem.State(city);
        void Policy(float y, string icon, string key, int value, Action<int> set)
        {
            card.Icon(icon, 11f, y);
            card.Text(LM.Get(key), 44f, y, 110f, 28f, ShellColors.Text, 15f);
            card.Stepper(11f + width - 190f, y + 1f, 190f, CityStabilitySystem.PolicyText(value), value > -1 ? () => { set(value - 1); Refresh(); } : null,
                value < 2 ? () => { set(value + 1); Refresh(); } : null);
        }
        if (state != null)
        {
            Policy(47f, "governance", "city_governance_policy", state.governance_policy, value => state.governance_policy = value);
            Policy(81f, "shield", "city_garrison_policy", state.garrison_policy, value => state.garrison_policy = value);
        }
        card.Line(11f, 119f, width, "cash_coins", LM.Get("tax"), $"{city.kingdom.GetTaxRate():0%}", ShellColors.Gold);
        if (TreasurySystem.Enabled(city))
            card.Text($"{LM.Get("cityw_tax_shares")} {TreasurySystem.TaxSharingText(city)}", 44f, 147f, width - 33f, 40f, ShellColors.Muted, 14f, TextAnchor.UpperLeft, true);
        if (state == null) return;
        card.Line(11f, 189f, width, "money_bag", LM.Get("city_stability_cost"), CityStabilitySystem.CostText(state), ShellColors.Text);
        card.Line(11f, 219f, width, "calendar", LM.Get("city_stability_unfunded"), state.unfunded_months.ToString(),
            state.unfunded_months > 0 ? ShellColors.Orange : ShellColors.Muted);
        card.Line(11f, 249f, width, "list", LM.Get("city_stability_arrears"), Money(state.arrears), state.arrears > 0 ? ShellColors.Orange : ShellColors.Muted);
    }

    private void DrawGovernance(Pane page, City city, float top)
    {
        CityStabilityData state = CityStabilitySystem.State(city);
        const float half = 493f, inner = half - 22f;
        Pane calm = page.WholeCard(0f, top, half, 300f, LM.Get("city_stability"), "heat_flag");
        if (state == null) calm.Empty("heat_flag", LM.Get("label_none"));
        else
        {
            float now = CityStabilitySystem.Effective(city);
            calm.Meter(11f, 49f, inner, "heat_flag", LM.Get("cityw_calm"), now / 100f, now >= 50f ? ShellColors.Green : ShellColors.Red, $"{now:0}", 110f, 60f,
                LM.Get("city_stability"));
            calm.Meter(11f, 83f, inner, "people", LM.Get("cityw_calm_base"), state.stability / 100f, ShellColors.Gold, $"{state.stability:0}", 110f, 60f,
                LM.Get("city_stability_base"));
            calm.Meter(11f, 117f, inner, "compass", LM.Get("cityw_calm_goal"), state.natural_stability / 100f, ShellColors.Cyan, $"{state.natural_stability:0}", 110f,
                60f, LM.Get("city_stability_base"));
            calm.Meter(11f, 151f, inner, "governance", LM.Get("city_governance_quality"), state.governance_quality / 100f, ShellColors.Purple,
                $"{state.governance_quality:0}", 110f, 60f);
            float need = Mathf.Max(1, state.garrison_required);
            calm.Meter(11f, 185f, inner, "shield", LM.Get("cityw_garrison"), state.garrison_actual / need, ShellColors.Green, CityStabilitySystem.GarrisonText(city), 110f,
                110f, LM.Get("city_garrison"));
            if (MultiCapitalSystem.IsJing(city))
                calm.Line(11f, 223f, inner, "crown", Standing(city), MultiCapitalSystem.DescribeStability(city), ShellColors.Gold);
        }
        Pane pressure = page.WholeCard(half + 12f, top, half, 300f, LM.Get("city_stability_pressure"), "heat_flag");
        List<string> lines = string.IsNullOrWhiteSpace(state?.pressure_detail) ? new List<string>() : RebellionSystem.DetailLines(state.pressure_detail).ToList();
        if (lines.Count == 0) pressure.Empty("heat_flag", LM.Get("label_none"));
        else
        {
            // 两列排，少滚动
            int rows = (lines.Count + 1) / 2;
            Pane list = pressure.Scroll(11f, 45f, inner, 246f, rows * 26f, "city_pressure");
            for (int i = 0; i < lines.Count; i++)
                list.Text(lines[i], i / rows * (list.W / 2f), i % rows * 26f, list.W / 2f - 6f, 26f, ShellColors.Orange, 14f);
        }

        float low = top + 312f, tall = 722f - low;
        Pane reach = page.WholeCard(0f, low, half, tall, LM.Get("admin_control"), "edict");
        float control = AdministrativeControlSystem.Get(city);
        bool known = AdministrativeControlSystem.Known(city);
        reach.Meter(11f, 49f, inner, "edict", LM.Get("cityw_control"), control, ShellColors.Gold, known ? $"{control:P0}" : "-", 110f, 60f);
        if (AdministrativeControlSystem.Describe(city) is { } where) reach.Text(where, 44f, 79f, inner - 33f, 26f, ShellColors.Muted, 14f);
        if (AdministrativeControlSystem.DescribeCapacity(city.kingdom) is { } capacity)
            reach.Line(11f, 113f, inner, "governance", LM.Get("admin_capacity"), capacity, ShellColors.Text);
        CityValueSnapshot value = city.GetCityStrategicValue();
        reach.Meter(11f, 151f, inner, "city", LM.Get("city_value"), value.Total / 100f, ShellColors.Gold, value.Total.ToString(), 110f, 60f);
        if (value.IsIsolated) reach.Text(LM.Get("city_value_isolated"), 44f, 181f, inner - 33f, 26f, ShellColors.Orange, 14f);
        DrawPolicies(page.WholeCard(half + 12f, low, half, tall, LM.Get("cityw_policy"), "edict", null, true), city, inner);
    }

    // ───────── 产业 ─────────
    private void DrawIndustry(Pane page, City city)
    {
        float top = Head(page, city);
        CityPopulationData data = CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Get(city) : null;
        const float half = 493f;

        // 物价与商路
        (string text, Color32 color) road = FrontSystem.SiegeText(data) is string siege ? (siege, ShellColors.Red) : MarketSystem.Blockaded(city)
            ? (data != null && data.siege_famine_months > 0 ? string.Format(LM.Get("city_market_siege_famine"), data.siege_famine_months)
                : LM.Get("city_market_blockaded"), ShellColors.Red)
            : city.kingdom != null && city.kingdom.hasEnemies() ? (LM.Get("city_market_embargo"), ShellColors.Orange) : (LM.Get("cityw_trade_open"), ShellColors.Green);
        Pane market = page.WholeCard(0f, top, half, 164f, LM.Get("city_market_prices"), "market");
        const float quarter = (half - 22f - 18f) / 4f;
        (string icon, string key, MarketSystem.Good good)[] goods =
        {
            ("wheat", "cityw_good_food", MarketSystem.Good.Food), ("axe", "cityw_good_wood", MarketSystem.Good.Wood),
            ("wall", "cityw_good_stone", MarketSystem.Good.Stone), ("ingots", "cityw_good_metal", MarketSystem.Good.Metal)
        };
        for (int i = 0; i < goods.Length; i++)
            market.Stat(11f + i * (quarter + 6f), 45f, quarter, 50f, goods[i].icon, LM.Get(goods[i].key), $"{MarketSystem.Price(city, goods[i].good):0.0}",
                ShellColors.Gold, string.Format(LM.Get("cityw_stock"), MarketSystem.Stock(city, goods[i].good)));
        market.Line(11f, 101f, 471f, "road_connect", LM.Get("city_market_status"), road.text, road.color);
        if (data != null)
            market.Line(11f, 129f, 471f, "envoy", LM.Get("city_market_trade"), string.Format(LM.Get("city_market_trade_format"),
                Mathf.RoundToInt(data.last_market_bought), Mathf.RoundToInt(Mathf.Max(data.last_market_sold, data.market_sold_month))));

        // 民间的钱
        Pane purse = page.WholeCard(half + 12f, top, half, 164f, LM.Get("cityw_private"), "money_bag");
        if (data == null) purse.Empty("money_bag", LM.Get("cityw_need_pure_map"));
        else
        {
            const float third = (half - 22f - 12f) / 3f;
            (string icon, string label, string value, string tip)[] cells =
            {
                ("ingots", "cityw_income", Money(data.last_income), LM.Get("city_pop_income")),
                ("money_bag", "city_pop_savings", data.private_savings < 0f ? "-" : Money(data.private_savings),
                    string.Format(LM.Get("city_pop_savings_format"), Money(Mathf.Max(0f, data.private_savings)), Money(data.last_consumption))),
                ("cash_coins", "city_pop_cash", Money(EnterpriseSystem.Cash(data)), null),
                ("list", "cityw_tax_paid", Money(data.last_tax_income), LM.Get("city_pop_tax")),
                ("furnace", "city_enterprise_pool", Money(data.investment_pool),
                    string.Format(LM.Get("city_enterprise_pool_format"), Money(data.investment_pool), Money(data.last_private_investment))),
                ("factory", "city_enterprise_public", StateFirms(city, data, out string firms), firms)
            };
            for (int i = 0; i < cells.Length; i++)
                purse.Stat(11f + i % 3 * (third + 6f), 45f + i / 3 * 55f, third, 50f, cells[i].icon, LM.Get(cells[i].label), cells[i].value, null, cells[i].tip);
        }

        // 生计、公司、矿藏
        float row = top + 176f;
        const float part = (998f - 24f) / 3f, tall = 252f;
        DrawTrades(page.WholeCard(0f, row, part, tall, LM.Get("cityw_trades"), "bamboo"), city, data);
        DrawCompanies(page.WholeCard(part + 12f, row, part, tall, LM.Get("city_companies"), "locomotive"), city);
        DrawDeposits(page.WholeCard(2f * (part + 12f), row, part, tall, LM.Get("city_deposits"), "peaks"), city);

        // 厂区
        row += tall + 12f;
        List<FactorySite> sites = FactorySystem.InCity(city);
        float rest = 722f - row;
        Pane works = page.WholeCard(0f, row, 998f, rest, LM.Get("cityw_factories"), "factory");
        if (sites.Count == 0)
        {
            works.Empty("factory", LM.Get("cityw_no_factories"));
            return;
        }
        const int perPage = 5;
        int pages = (sites.Count + perPage - 1) / perPage;
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        works.Pager(987f, 8f, _turn, pages, to => { _turn = to; Refresh(); });
        const float wide = (976f - 4f * 8f) / perPage;
        for (int i = 0; i < perPage && _turn * perPage + i < sites.Count; i++)
        {
            FactorySite site = sites[_turn * perPage + i];
            FactoryUnit first = site.units.OrderByDescending(FactorySystem.ValueOf).FirstOrDefault();
            works.Tile(11f + i * (wide + 8f), 45f, wide, rest - 56f, first != null ? FactoryWindow.IconOf(first.type) : ShellArt.Icon("factory"),
                FactorySystem.Label(site), $"{Money(site.units.Sum(FactorySystem.ValueOf))} · {LM.Get(site.state ? "enterprise_state" : "enterprise_private")}",
                ShellColors.Gold, false, true, () => Pick("f" + site.id), string.Join("\n", site.units.Select(unit => string.Format(LM.Get("factory_window_unit"),
                    FactorySystem.TypeName(unit.type, city), unit.level, FactorySystem.JobsOf(unit), Mathf.RoundToInt(FactorySystem.ValueOf(unit))))));
        }
    }

    private static string StateFirms(City city, CityPopulationData data, out string tip)
    {
        EnterpriseSystem.CountEnterprises(city, out int all, out int owned);
        tip = string.Format(LM.Get("city_enterprise_public_format"), owned, all, Money(data.last_public_profit));
        return $"{owned}/{all}";
    }

    // 城郊各行的份数；没有村镇规矩时(非纯净地图)看原版的矿场、伐木场。牧群、废墟、皮革短缺跟在后面
    private static void DrawTrades(Pane card, City city, CityPopulationData data)
    {
        float width = card.W - 22f, at = 45f;
        string[] icons = { "wheat", "axe", "peaks", "cocoons", "sailboat" };
        float[] shares = Enumerable.Range(0, LivelihoodSystem.Count).Select(trade => LivelihoodSystem.Active ? LivelihoodSystem.Shares(city, trade) : 0f).ToArray();
        float most = Mathf.Max(1f, shares.Max());
        if (LivelihoodSystem.Active)
            for (int trade = 0; trade < shares.Length; trade++)
            {
                int level = trade is LivelihoodSystem.Mine or LivelihoodSystem.Forest && shares[trade] > 0f ? LivelihoodSystem.Level(city, trade) : 0;
                card.Meter(11f, at, width, icons[trade], LivelihoodSystem.Name(trade), shares[trade] / most, ShellColors.For, shares[trade].ToString("0"), 60f, 36f,
                    level > 0 ? string.Format(LM.Get("cityw_level"), level) : "");
                at += 28f;
            }
        else
        {
            int mine = 0, lumber = 0;
            if (city.buildings != null)
                foreach (Building building in city.buildings)
                {
                    if (building?.asset == null || building.isUnderConstruction()) continue;
                    int tier = IndustryBuildingSystem.Tier(building.asset);
                    if (IndustryBuildingSystem.IsMine(building.asset)) mine = Mathf.Max(mine, tier);
                    if (IndustryBuildingSystem.IsLumber(building.asset)) lumber = Mathf.Max(lumber, tier);
                }
            card.Line(11f, at, width, "peaks", LM.Get("city_industry_tier"), $"{mine} / {lumber}", null, string.Format(LM.Get("city_industry_tier_format"), mine, lumber));
            at += 28f;
        }
        float herd = data?.herd ?? 0f, capacity = AnimalHusbandrySystem.HerdCapacity(city);
        if (capacity > 0f || herd > 0f)
        {
            card.Line(11f, at, width, "cocoons", LM.Get("city_herd"), string.Format(LM.Get("city_herd_format"), Mathf.RoundToInt(herd), Mathf.RoundToInt(capacity)));
            at += 28f;
        }
        float shortage = IdeologyPopulationSystem.GoodsShortage(city);
        if (shortage > 0f) card.Line(11f, at, width, "broken_chain", LM.Get("city_leather_shortage"), $"{shortage:P0}", ShellColors.Orange);
    }

    // 各家商号、公司在本城的厂区产值，大的在前
    private static void DrawCompanies(Pane card, City city)
    {
        var values = new Dictionary<CompanyData, float>();
        float total = 0f;
        foreach (FactorySite site in FactorySystem.InCity(city))
        {
            float value = site.units.Sum(FactorySystem.ValueOf);
            total += value;
            if (CompanySystem.Of(site) is not { } company) continue;
            values.TryGetValue(company, out float sum);
            values[company] = sum + value;
        }
        if (values.Count == 0)
        {
            card.Empty("locomotive", LM.Get("cityw_no_companies"));
            return;
        }
        float width = card.W - 22f;
        Pane list = card.Scroll(11f, 45f, width, card.H - 98f, values.Count * 30f, "city_companies");
        int row = 0;
        foreach (KeyValuePair<CompanyData, float> pair in values.OrderByDescending(pair => pair.Value))
        {
            CompanyData company = pair.Key;
            float share = total <= 0f ? 0f : pair.Value / total;
            list.Meter(0f, row++ * 30f, list.W, (Sprite)null, company.short_name, share, ShellColors.Gold, $"{share:P0}", 130f, 48f, company.name,
                () => CompanyWindow.Open(company));
        }
        card.Button(LM.Get("cityw_companies_open"), 11f, card.H - 43f, width, 32f, () => CompanyWindow.OpenCity(city), true);
    }

    private static void DrawDeposits(Pane card, City city)
    {
        var deposits = MineralResourceSystem.Deposits(city);
        if (deposits.Count == 0)
        {
            card.Empty("peaks", LM.Get("label_none"));
            return;
        }
        Pane list = card.Scroll(11f, 45f, card.W - 22f, card.H - 54f, deposits.Count * 30f, "city_deposits");
        for (int i = 0; i < deposits.Count; i++)
        {
            (string id, bool minable, float remaining, int cooldown) = deposits[i];
            list.Meter(0f, i * 30f, list.W, SpriteTextureLoader.getSprite(MineralResourceSystem.IconOf(id)), MineralResourceSystem.NameOf(id),
                cooldown > 0 ? 0f : remaining, minable ? ShellColors.Gold : ShellColors.Locked, cooldown > 0 ? "0" : $"{remaining:P0}", 74f, 48f,
                cooldown > 0 ? string.Format(LM.Get("cityw_deposit_spent"), cooldown)
                : minable ? "" : string.Format(LM.Get("cityw_deposit_tier"), MineralResourceSystem.RequiredTier(id)));
        }
    }

    // ───────── 土地 ─────────
    private void DrawLand(Pane page, City city)
    {
        float top = Head(page, city);
        CityLandReport land = LandEconomySystem.GetReport(city);
        Pane owners = page.WholeCard(0f, top, 600f, 330f, LM.Get("cityw_owners"), "farmland");
        if (land.Holders.Count == 0) owners.Empty("farmland", LM.Get("label_none"));
        else
        {
            List<(string name, float share)> holders = land.Holders.Select(holder => (holder.Name, holder.Share / 100f)).ToList();
            float others = 1f - holders.Sum(holder => holder.share);
            if (others > 0.005f) holders.Add((LM.Get("cityw_owner_rest"), others));
            PieList(owners, 11f, 45f, 578f, 276f, 60, "farmland", holders, "city_owners");
        }

        Pane rules = page.WholeCard(612f, top, 386f, 330f, LM.Get("city_land_system"), "edict");
        const float width = 364f;
        rules.Line(11f, 49f, width, "seal", LM.Get("city_land_system"), LM.Get(land.MarketOpen ? "cityw_land_open" : "cityw_land_closed"),
            land.MarketOpen ? ShellColors.Green : ShellColors.Gold, LM.Get(land.MarketOpen ? "city_land_system_open" : "city_land_system_closed"));
        rules.Line(11f, 83f, width, "road_connect", LM.Get("city_household_migration"), LM.Get(land.MigrationBlocked ? "cityw_migrate_no" : "cityw_migrate_yes"),
            land.MigrationBlocked ? ShellColors.Red : ShellColors.Green,
            LM.Get(land.MigrationBlocked ? "city_household_migration_blocked" : "city_household_migration_free"));
        bool crowded = land.LandlessPopulationRatio >= LandEconomySystem.RebellionLandlessThreshold;
        rules.Meter(11f, 117f, width, "broken_chain", LM.Get("cityw_landless"), land.LandlessPopulationRatio, crowded ? ShellColors.Red : ShellColors.Orange,
            $"{land.LandlessPopulationRatio:P0}", 60f, 48f, LM.Get("city_landless_population"));
        float at = 151f;
        if (city.GetOrCreate().manchu_city)
        {
            rules.Line(11f, at, width, "banners", LM.Get("city_manchu_city"), LM.Get("city_manchu_city_value"), ShellColors.Gold);
            at += 34f;
        }
        if (ShuiTuSystem.DescribeCity(city, out string soil, out string effect, out string tint))
        {
            Color32 color = ColorUtility.TryParseHtmlString(tint, out Color parsed) ? (Color32)parsed : ShellColors.Text;
            rules.Icon("bamboo", 11f, at);
            rules.Text(LM.Get("shuitu"), 44f, at, 80f, 28f, ShellColors.Text, 15f);
            rules.Text(soil, 44f, at + 28f, width - 33f, 40f, color, 14f, TextAnchor.UpperLeft, true);
            if (effect != null) rules.Text(effect, 44f, at + 70f, width - 33f, 40f, color, 14f, TextAnchor.UpperLeft, true);
        }

        float low = top + 342f, tall = 722f - low;
        DrawClans(page.WholeCard(0f, low, 600f, tall, LM.Get("city_great_clans"), "gentry"), city, 4);
        Pane sway = page.WholeCard(612f, low, 386f, tall, LM.Get("city_gentry_sway"), "shield");
        List<(string label, string value)> effects = GentrySystem.CitySway(city);
        if (effects.Count == 0) sway.Empty("shield", LM.Get("label_none"));
        for (int i = 0; i < effects.Count; i++)
            sway.Stat(11f, 45f + i * 58f, width, 52f, i == 0 ? "cash_coins" : "shield", effects[i].label, effects[i].value,
                effects[i].value.StartsWith("+", StringComparison.Ordinal) ? ShellColors.Green : ShellColors.Red);
    }
}
