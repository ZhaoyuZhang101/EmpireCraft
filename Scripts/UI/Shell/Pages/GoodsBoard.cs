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

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 物资、市场、工商三张卡：帝国的国库页与王国的民生页共用
internal static class GoodsBoard
{
    // 物资产需(见 GoodsLedger)：上面粮食四项，下面一样物资一行——一年产多少、要多少，盈亏与库存。
    // 原版小人自己采集、吃饭不经过物资账，没开无小人模式时只列库存
    public static void Goods(Pane card, IEnumerable<City> cities, float granary, string keep)
    {
        GoodsSummary summary = GoodsLedger.Summarize((cities ?? Enumerable.Empty<City>()).Where(city => city?.data != null && !city.isRekt()).ToList());
        GoodsRow food = summary.food;
        float cell = (card.W - 18f) / 4f, fed = food.need <= 0f ? 1f : Mathf.Clamp01(food.used / food.need), stock = food.stock + granary;
        string note = summary.tracked ? summary.estimated ? LM.Get("goods_estimated") : null : LM.Get("goods_untracked_hint");
        card.Stat(0f, 0f, cell, 50f, "farmland", LM.Get("goods_food_made"), summary.tracked ? Amount(food.made) : "—", ShellColors.Green, note);
        card.Stat(cell + 6f, 0f, cell, 50f, "people", LM.Get("goods_food_need"), summary.tracked ? Amount(food.need) : "—", null, note);
        card.Stat(2f * (cell + 6f), 0f, cell, 50f, "houses", LM.Get("goods_food_stock"), Amount(stock), stock < food.reserve ? ShellColors.Orange : ShellColors.Text, note);
        card.Stat(3f * (cell + 6f), 0f, cell, 50f, "ding", LM.Get("goods_food_fed"), summary.tracked ? fed.ToString("P0") : "—",
            fed >= 0.95f ? ShellColors.Green : fed >= 0.8f ? ShellColors.Orange : ShellColors.Red, note);

        // 表头与各行的列位：名目、年产年需(一条对比)、盈亏、库存
        float width = card.W - 14f, balanceAt = width - 150f, stockAt = width - 70f, barAt = 130f, bar = balanceAt - barAt - 70f;
        void Head(string key, float x, float w, TextAnchor anchor) => card.Text(LM.Get(key), x, 56f, w, 20f, ShellColors.Muted, 13f, anchor);
        Head("goods_col_name", 34f, 90f, TextAnchor.MiddleLeft);
        Head("goods_col_made", barAt, bar / 2f, TextAnchor.MiddleLeft);
        Head("goods_col_need", barAt + bar / 2f, bar / 2f + 60f, TextAnchor.MiddleRight);
        Head("goods_col_balance", balanceAt, 72f, TextAnchor.MiddleRight);
        Head("goods_col_stock", stockAt, 66f, TextAnchor.MiddleRight);
        card.Fill(0f, 77f, card.W, 2f, ShellColors.Rule);

        var rows = new List<(GoodsRow row, string name, Sprite icon)> { (food, LM.Get("goods_food"), AssetManager.resources?.get("wheat")?.getSpriteIcon()) };
        foreach (GoodsRow row in summary.others)
        {
            ResourceAsset asset = AssetManager.resources?.get(row.key);
            rows.Add((row, asset?.getTranslatedName() ?? row.key, asset?.getSpriteIcon()));
        }
        const float tall = 30f;
        Pane list = card.Scroll(0f, 82f, card.W, card.H - 82f, rows.Count * tall, keep);
        for (int i = 0; i < rows.Count; i++)
        {
            (GoodsRow row, string name, Sprite icon) = rows[i];
            float y = i * tall;
            if (i % 2 == 1) list.Fill(0f, y, list.W, tall, ShellColors.Alpha(ShellColors.Cell, 0.55f));
            if (icon != null) list.Picture(icon, 4f, y + 3f, 24f, 24f);
            list.Text(name, 34f, y, barAt - 38f, tall, ShellColors.Text, 15f);
            list.Text(Amount(row.stock), stockAt, y, 66f, tall, row.reserve > 0f && row.stock < row.reserve ? ShellColors.Orange : ShellColors.Text, 15f, TextAnchor.MiddleRight);
            if (!summary.tracked) continue;
            // 产(绿)盖在需(红)上：露出红的就是缺口
            float most = Mathf.Max(row.made, row.need, 0.01f);
            list.Fill(barAt, y + 10f, bar, 10f, ShellColors.Trough);
            list.Fill(barAt, y + 10f, Mathf.Round(bar * row.need / most), 10f, ShellColors.Against);
            list.Fill(barAt, y + 10f, Mathf.Round(bar * row.made / most), 10f, ShellColors.For);
            list.Text($"{Amount(row.made)}/{Amount(row.need)}", barAt + bar + 4f, y, 66f, tall, row.shortage > 0.05f ? ShellColors.Red : ShellColors.Muted, 13f);
            float balance = row.balance;
            list.Text((balance > 0.05f ? "+" : balance < -0.05f ? "−" : "") + Amount(Mathf.Abs(balance)), balanceAt, y, 72f, tall,
                balance > 0.05f ? ShellColors.Green : balance < -0.05f ? ShellColors.Red : ShellColors.Muted, 15f, TextAnchor.MiddleRight);
        }
    }

    public static (string text, Color32 color) FoodState(IEnumerable<City> cities)
    {
        GoodsSummary summary = GoodsLedger.Summarize((cities ?? Enumerable.Empty<City>()).Where(city => city?.data != null && !city.isRekt()).ToList());
        if (!summary.tracked) return (LM.Get("goods_untracked_chip"), ShellColors.Muted);
        float balance = summary.food.balance;
        return balance >= 0f ? (string.Format(LM.Get("goods_food_surplus"), Amount(balance)), ShellColors.Green)
            : (string.Format(LM.Get("goods_food_deficit"), Amount(-balance)), ShellColors.Red);
    }

    // 所在的商品市场：谁的市场、通商政策、物价、一年的出口进口关税、最缺的物资与缺货的影响
    public static void Market(Pane page, float x, float y, float width, float height, Kingdom focus, IEnumerable<Kingdom> realm)
    {
        CommodityMarketSystem.Market market = focus?.data == null || focus.isRekt() ? null : CommodityMarketSystem.MarketOf(focus);
        Pane card = page.Card(x, y, width, height, LM.Get("economy_market_title"), "market", market == null ? null : MarketMap.Name(market.leader));
        if (market == null)
        {
            card.Empty("market", LM.Get("diplomacy_market_pending"));
            card.Hit(0f, 0f, card.W, card.H, null, LM.Get("diplomacy_market_pending"), LM.Get("diplomacy_market_pending_hint"));
            return;
        }
        List<Kingdom> members = (realm ?? new[] { focus }).Where(PageBits.Alive).ToList();
        float price = CommodityMarketSystem.PriceLevel(focus);
        (float exports, float imports, float customs) = CommodityMarketSystem.TradeOf(members);
        float half = (card.W - 6f) / 2f;
        card.Stat(0f, 0f, half, 50f, "heat_flag", LM.Get("economy_market_price"), price.ToString("0.00"),
            price >= 1.5f ? ShellColors.Red : price >= 1.15f ? ShellColors.Orange : ShellColors.Green);
        card.Stat(half + 6f, 0f, half, 50f, "edict", LM.Get("market_policy_title"), CommodityMarketSystem.PolicyName(CommodityMarketSystem.PolicyOf(market.leader)));
        float third = (card.W - 12f) / 3f;
        void Trade(int i, string icon, string key, float value, Color32 color)
        {
            card.IconText(icon, MoneyDisplay.Format(Mathf.RoundToInt(value)), i * (third + 6f), 58f, color, 15f, third - 34f);
            card.Hit(i * (third + 6f), 58f, third, 28f, null, LM.Get(key));
        }
        Trade(0, "sailboat", "diplomacy_goods_export", exports, ShellColors.Green);
        Trade(1, "anchor", "diplomacy_goods_import", imports, ShellColors.Cyan);
        Trade(2, "token", "fiscal_source_Customs", customs, ShellColors.Gold);
        float at = 92f;
        // 最缺的几样：一样一行，条越长越缺；缺货此刻对本国的影响在悬停里
        City sample = focus.capital ?? focus.cities.FirstOrDefault();
        string effects = sample == null ? null : string.Format(LM.Get("economy_market_effects"), Mathf.RoundToInt((1f - CommodityMarketSystem.OutputFactor(sample)) * 100f),
            Mathf.RoundToInt(-CommodityMarketSystem.NecessityStability(sample)), Mathf.RoundToInt(CommodityMarketSystem.LuxurySatisfaction(focus) * 100f));
        bool raided = market.raidedMembers.Count > 0;
        int rows = Mathf.Max(1, Mathf.FloorToInt((card.H - at - 40f - (raided ? 30f : 0f)) / 30f));
        var shorts = CommodityMarketSystem.AllGoods.Where(good => market.shortage.TryGetValue(good.id, out float value) && value >= 0.05f)
            .OrderByDescending(good => market.shortage[good.id]).Take(rows).ToList();
        if (shorts.Count == 0) card.IconText("market", LM.Get("market_no_short"), 0f, at, ShellColors.Green, 15f, card.W - 34f);
        for (int i = 0; i < shorts.Count; i++)
        {
            float lack = market.shortage[shorts[i].id];
            card.Meter(0f, at + i * 30f, card.W, (Sprite)null, DiplomacyLedger.GoodName(shorts[i]), lack, PageBits.WorryBar(lack * 100f), $"{lack:P0}", 70f);
        }
        if (effects != null) card.Hit(0f, at, card.W, Mathf.Max(1, shorts.Count) * 30f, null, LM.Get("economy_market_title"), effects);
        if (raided)
            card.IconText("sailboat", string.Format(LM.Get("market_trade_raided"), market.raidedMembers.Count), 0f, card.H - 68f, ShellColors.Red, 14f, card.W - 34f);
        card.Button(LM.Get("economy_market_open"), 0f, card.H - 34f, card.W, 32f, () => MarketWindow.Open(focus), true);
    }

    // 工商：本国公司(商号)几家、头号是谁，去年交的商税、借给国库的国债、军需订单与供应，三个去处直达公司窗口
    public static bool HasCompanies(CompanyRealm realm) => CompanySystem.RealmLine(realm) != null;

    public static void Companies(Pane page, float x, float y, float width, float height, CompanyRealm realm, Kingdom core, Action<int> open)
    {
        List<CompanyData> own = CompanySystem.All.Where(company => !CompanySystem.IsCharter(company) && CompanySystem.HostOf(company) == realm).ToList();
        long lent = (StateDebtSystem.Bonds(core) ?? new List<StateBond>()).Where(bond => bond.company_id > 0).Sum(bond => Math.Max(0L, bond.principal));
        float tax = own.Sum(company => company.tax_paid), orders = own.Sum(company => company.war_orders), supply = CompanySystem.Munition(core);
        Pane card = page.Card(x, y, width, height, LM.Get(CompanySystem.RealmForm(realm).guild ? "empire_company_card_shop" : "empire_company_card"), "factory", own.Count.ToString());
        card.Text(CompanySystem.RealmLine(realm), 0f, 0f, card.W, 24f, ShellColors.Muted, 14f);
        card.Hit(0f, 0f, card.W, 24f, null, CompanySystem.RealmLine(realm));
        card.Line(0f, 28f, card.W, "cash_coins", LM.Get("company_kpi_tax"), MoneyDisplay.Format((long)tax), ShellColors.Green);
        card.Line(0f, 58f, card.W, "seal", LM.Get("company_kpi_lent"), MoneyDisplay.Format(lent), lent > 0L ? ShellColors.Orange : ShellColors.Muted);
        card.Line(0f, 88f, card.W, "rifle_shells", LM.Get("company_kpi_orders"), MoneyDisplay.Format((long)orders), orders > 0f ? ShellColors.Red : ShellColors.Muted);
        card.Line(0f, 118f, card.W, "shield", LM.Get("company_kpi_supply"), $"{supply:P0}", supply > 0f ? ShellColors.Cyan : ShellColors.Muted);
        float third = (card.W - 12f) / 3f;
        (string key, int target)[] doors = { ("company_landscape_button", 4), ("company_page_rich", 2), ("company_page_stocks", 3) };
        for (int i = 0; i < doors.Length; i++)
        {
            int target = doors[i].target;
            card.Button(LM.Get(doors[i].key), i * (third + 6f), card.H - 34f, third, 32f, () => open(target), true, true, null, null, 14f);
        }
    }

    // 不到 10 留一位小数，大数按万、亿缩写
    public static string Amount(double value)
    {
        double absolute = Math.Abs(value);
        if (absolute < 0.05d) return "0";
        return absolute < 10d ? value.ToString("0.#") : UIHelper.ShortCount(value);
    }
}
