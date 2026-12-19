using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 市场窗口的「物资」页与物资详情
public partial class MarketWindow
{
    // 物资的图标：外壳、厂区、矿产里现成的；没列的用原版资源图标
    private static readonly Dictionary<string, string> GoodIcons = new()
    {
        ["grain"] = "wheat", ["cloth"] = "loom", ["iron"] = "furnace", ["salt"] = "salt_pile", ["silk"] = "cocoons", ["wine"] = "wine", ["arms"] = "rifle_shells",
        ["tools"] = "axe", ["jewelry"] = "ingots", ["medicine"] = "flask",
        ["coal"] = "ui/icons/resources/iconRes_coal", ["copper"] = "ui/icons/resources/iconRes_copper", ["oil"] = "ui/icons/resources/iconRes_oil",
        ["saltpeter"] = "ui/icons/resources/iconRes_saltpeter", ["tea"] = "ui/icons/factories/tea_works", ["tobacco"] = "ui/icons/factories/tobacco_works",
        ["sugar"] = "ui/icons/factories/sugar_mill", ["porcelain"] = "ui/icons/factories/kiln", ["chemicals"] = "ui/icons/factories/chemical_plant",
        ["steel"] = "ui/icons/factories/steel_mill", ["automobiles"] = "ui/icons/factories/motor_works", ["appliances"] = "ui/icons/factories/electrical_works",
        ["provisions"] = "ui/icons/factories/flour_mill", ["cotton"] = "ui/icons/factories/weaving_mill", ["rubber"] = "ui/icons/factories/fertilizer_plant",
        ["spices"] = "ui/icons/factories/apothecary"
    };

    private static readonly Dictionary<string, string> VanillaIcons = new() { ["timber"] = "wood", ["stone"] = "stone", ["metal"] = "common_metals" };

    private static readonly Dictionary<string, Sprite> IconCache = new();

    // 公司窗口也用
    public static Sprite GoodIcon(string good)
    {
        if (good == null) return ShellArt.Icon("market");
        if (IconCache.TryGetValue(good, out Sprite cached) && cached != null) return cached;
        Sprite icon = !GoodIcons.TryGetValue(good, out string name) ? null : name.Contains("/") ? UIHelper.FirstSprite(name) : ShellArt.Icon(name);
        if (icon == null) icon = AssetManager.resources?.get(VanillaIcons.TryGetValue(good, out string vanilla) ? vanilla : good)?.getSpriteIcon();
        return IconCache[good] = icon != null ? icon : ShellArt.Icon("market");
    }

    private static readonly string[] Tiers = { "basic", "raw", "manufactured", "consumer", "luxury" };

    private float PriceOf(CommodityConfig good) => Of(_market.price, good.id) is var price and > 0f ? price : good.price;

    private static Color32 PriceColor(CommodityConfig good, float price) =>
        price >= good.price * 1.15f ? ShellColors.Red : price <= good.price * 0.85f ? ShellColors.Green : ShellColors.Gold;

    // ───────── 各物 ─────────
    // _tab：0 全部、1 缺口、2 富余、3 起是各类
    private void DrawGoods(Pane page)
    {
        List<CommodityConfig> all = CommodityMarketSystem.AllGoods.Where(good => Of(_market.supply, good.id) > 0f || Of(_market.demand, good.id) > 0f).ToList();
        var chips = new List<(string, bool, UnityAction)>
        {
            (LM.Get("scene_bazaar"), !_listed, () => Show(false)), (LM.Get("scene_ledger"), _listed, () => Show(true)),
            (LM.Get("empire_list_all"), _tab == 0, () => Tab(0)), (LM.Get("diplomacy_goods_short"), _tab == 1, () => Tab(1)), (LM.Get("market_surplus_title"), _tab == 2, () => Tab(2))
        };
        for (int i = 0; i < Tiers.Length; i++)
        {
            int tab = i + 3;
            if (_tab == tab || all.Any(good => good.tier == Tiers[tab - 3])) chips.Add((LM.Get("market_tier_" + Tiers[i]), _tab == tab, () => Tab(tab)));
        }
        int lacking = all.Count(good => Of(_market.shortage, good.id) >= 0.05f);
        float top = RealmShell.Head(page, chips.ToArray(), ("broken_chain", lacking.ToString(), lacking > 0 ? ShellColors.Red : ShellColors.Green, LM.Get("market_layer_shortage")),
            ("cash_coins", Money(_market.trade_value), ShellColors.Green, LM.Get("diplomacy_market_trade")));
        List<CommodityConfig> goods = all.Where(good => _tab switch
        {
            0 => true, 1 => Of(_market.shortage, good.id) >= 0.05f, 2 => Surplus(good.id) >= 1f, _ => good.tier == Tiers[Mathf.Clamp(_tab - 3, 0, Tiers.Length - 1)]
        }).ToList();
        if (_tab == 1) goods = goods.OrderByDescending(good => Of(_market.shortage, good.id)).ToList();
        if (_tab == 2) goods = goods.OrderByDescending(good => Surplus(good.id) * good.price).ToList();
        if (!_listed)
        {
            DrawBazaar(page, top, goods);
            return;
        }
        const float left = 626f;
        Pane card = page.Card(0f, top, left, page.H - top, LM.Get("diplomacy_goods_title"), "salt_pile", goods.Count.ToString());
        if (goods.Count == 0)
        {
            card.Empty("salt_pile", LM.Get(_tab == 1 ? "market_no_short" : _tab == 2 ? "market_no_surplus" : "label_none"));
            return;
        }
        CommodityConfig chosen = goods.FirstOrDefault(good => good.id == _goodId) ?? goods.OrderByDescending(good => Of(_market.shortage, good.id)).First();
        const int columns = 3;
        const float gap = 6f, tall = 85f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (goods.Count + columns - 1) / columns * (tall + gap) - gap, "market_goods:" + _tab);
        float wide = (list.W - (columns - 1) * gap) / columns;
        for (int i = 0; i < goods.Count; i++) DrawGoodCell(list.Cell(i % columns * (wide + gap), i / columns * (tall + gap), wide, tall, goods[i] == chosen), goods[i]);

        float x = left + 8f, right = page.W - x;
        float lack = Of(_market.shortage, chosen.id);
        DrawPrice(page.Card(x, top, right, 262f, DiplomacyLedger.GoodName(chosen), GoodIcon(chosen.id), LM.Get("market_tier_" + chosen.tier), true), chosen, lack);
        DrawOrigins(page.Card(x, top + 270f, right, 220f, LM.Get("market_good_makers"), "title"), chosen);
        Pane use = page.Card(x, top + 498f, right, page.H - top - 498f, LM.Get("market_good_demand"), "people", null);
        DrawDemandBar(use, chosen);
        float half = (use.W - 6f) / 2f, foot = use.H - 34f;
        string id = chosen.id;
        use.Button(LM.Get("market_ui_map"), 0f, foot, half, 34f, () => MarketMap.ShowGood(id), true, true, LM.Get("market_good_show_map"));
        use.Button(LM.Get("company_charter_open"), half + 6f, foot, half, 34f, () => ShowGood(id));
    }

    private void DrawGoodCell(Pane cell, CommodityConfig good)
    {
        float made = Of(_market.supply, good.id), wanted = Of(_market.demand, good.id), most = Mathf.Max(0.01f, Mathf.Max(made, wanted)), spare = made - wanted;
        string gap = (spare >= 0f ? "+" : "-") + Amount(Mathf.Abs(spare));
        cell.Picture(GoodIcon(good.id), 8f, 8f, 32f, 32f);
        cell.Text(DiplomacyLedger.GoodName(good), 46f, 8f, cell.W - 46f - 56f, 32f);
        cell.Text(gap, cell.W - 58f, 8f, 50f, 32f, spare >= 0f ? ShellColors.Green : ShortColor(Of(_market.shortage, good.id)), 16f, TextAnchor.MiddleRight);
        cell.Bar(10f, 48f, cell.W - 20f, 10f, (made / most, Made));
        cell.Bar(10f, 64f, cell.W - 20f, 10f, (wanted / most, Wanted));
        float price = PriceOf(good);
        cell.Hit(0f, 0f, cell.W, cell.H, () =>
        {
            _goodId = good.id;
            Refresh();
        }, DiplomacyLedger.GoodName(good), string.Join("\n",
            $"{LM.Get("diplomacy_goods_made")} {Amount(made)}", $"{LM.Get("diplomacy_goods_wanted")} {Amount(wanted)}",
            $"{LM.Get("diplomacy_goods_price")} {price:0.0}", $"{LM.Get("diplomacy_goods_short")} {Percent(Of(_market.shortage, good.id))}",
            $"{LM.Get("diplomacy_goods_import")} {Amount(Of(_market.imports, good.id))}", $"{LM.Get("diplomacy_goods_export")} {Amount(Of(_market.exports, good.id))}"));
    }

    // 缺几成、现价、底价，下面价格走势
    private void DrawPrice(Pane card, CommodityConfig good, float lack)
    {
        float third = (card.W - 12f) / 3f, price = PriceOf(good);
        card.Stat(0f, 0f, third, 46f, "broken_chain", LM.Get("diplomacy_goods_short"), Percent(lack), ShortColor(lack));
        card.Stat(third + 6f, 0f, third, 46f, "cash_coins", LM.Get("diplomacy_goods_price"), price.ToString("0.0"), PriceColor(good, price));
        card.Stat(2f * (third + 6f), 0f, third, 46f, "ingots", LM.Get("market_ui_base"), good.price.ToString("0.0"));
        DrawTrend(card.Sub(0f, 54f, card.W, card.H - 54f), good);
    }

    private void DrawTrend(Pane pane, CommodityConfig good)
    {
        List<float> history = CommodityMarketSystem.PriceHistory(_market, good.id)?.ToList() ?? new List<float>();
        if (history.Count >= 2) pane.Curve(0f, 0f, pane.W, pane.H, history, Wanted);
        else pane.Text(LM.Get("market_good_trend_empty"), 0f, 0f, pane.W, pane.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        pane.Hit(0f, 0f, pane.W, pane.H, null, LM.Get("market_good_trend"), string.Format(LM.Get("market_good_trend_hint"), history.Count, good.price.ToString("0.0")));
    }

    // 产地图：本市场出这样物资的城照产量上色
    private void DrawOrigins(Pane card, CommodityConfig good)
    {
        var made = new Dictionary<long, float>();
        foreach (City city in _market.members.Where(Alive).SelectMany(member => member.cities))
            if (city?.data != null && CommodityMarketSystem.CityMade(city, good.id) is var amount and > 0f) made[city.id] = amount;
        if (made.Count == 0)
        {
            card.Empty("farmland", LM.Get("market_good_no_maker"));
            return;
        }
        var mine = new HashSet<Kingdom>(_market.members.Where(Alive));
        float most = made.Values.Max();
        var marked = new HashSet<long>(made.OrderByDescending(pair => pair.Value).Take(5).Select(pair => pair.Key));
        Sprite icon = GoodIcon(good.id);
        ShellMap.Cities(card, 0f, 0f, card.W, card.H, "market_origins:" + _leader.id, mine, "", city => made.TryGetValue(city.id, out float amount)
                ? Color32.Lerp(ShellColors.Hex(0x4E5A33), ShellColors.Hex(0xA9C76A), Mathf.Sqrt(amount / most)) : mine.Contains(city.kingdom) ? ShellColors.Blank : null,
            null, null, city => marked.Contains(city.id) ? icon : null, city => city.GetCityName() + (made.TryGetValue(city.id, out float amount) ? " " + Amount(amount) : ""));
    }

    // 谁在要：民用、工厂、军需、储备各几份
    private List<(string name, Sprite icon, float amount, Color32 color)> Uses(CommodityConfig good)
    {
        float factory = Of(_market.demandFactory, good.id), army = Of(_market.demandArmy, good.id), reserve = Of(_market.demandReserve, good.id);
        float civil = Mathf.Max(0f, Of(_market.demand, good.id) - factory - army - reserve);
        return new List<(string, Sprite, float, Color32)>
        {
            (LM.Get("market_good_demand_civil"), ShellArt.Icon("people"), civil, Made), (LM.Get("market_good_demand_factory"), ShellArt.Icon("factory"), factory, Wanted),
            (LM.Get("market_good_demand_army"), ShellArt.Icon("swords"), army, Lack), (LM.Get("market_good_demand_reserve"), ShellArt.Icon("salt_pile"), reserve, Army)
        }.Where(item => item.Item3 > 0f).ToList();
    }

    private void DrawDemandBar(Pane card, CommodityConfig good)
    {
        List<(string name, Sprite icon, float amount, Color32 color)> uses = Uses(good);
        if (uses.Count == 0)
        {
            card.Text(LM.Get("market_good_no_demand"), 0f, 0f, card.W, card.H - 42f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float total = uses.Sum(item => item.amount), each = card.W / uses.Count;
        card.Bar(0f, 2f, card.W, 14f, uses.Select(item => (item.amount / total, item.color)).ToArray());
        for (int i = 0; i < uses.Count; i++)
        {
            card.IconText(uses[i].icon, Percent(uses[i].amount / total), i * each, 24f, uses[i].color, 15f, each - 34f);
            card.Hit(i * each, 20f, each, 34f, null, uses[i].name, Amount(uses[i].amount));
        }
    }

    // ───────── 物资详情 ─────────
    private void DrawGood(Pane page, CommodityConfig good)
    {
        float made = Of(_market.supply, good.id), wanted = Of(_market.demand, good.id), lacking = Of(_market.shortage, good.id), price = PriceOf(good);
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { ("< " + LM.Get("market_page_goods"), false, () => Go(Page.Goods)), (DiplomacyLedger.GoodName(good), true, null) },
            ("factory", Amount(made), ShellColors.Text, LM.Get("diplomacy_goods_made")), ("people", Amount(wanted), ShellColors.Text, LM.Get("diplomacy_goods_wanted")),
            ("cash_coins", price.ToString("0.0"), PriceColor(good, price), LM.Get("diplomacy_goods_price")),
            ("broken_chain", Percent(lacking), ShortColor(lacking), LM.Get("diplomacy_goods_short")),
            ("sailboat", $"{Amount(Of(_market.imports, good.id))} / {Amount(Of(_market.exports, good.id))}", ShellColors.Cyan,
                $"{LM.Get("diplomacy_goods_import")} / {LM.Get("diplomacy_goods_export")}"));
        const float first = 228f, second = 214f, wide = 560f, side = 326f;
        float x = wide + 8f, middle = top + first + 8f, last = middle + second + 8f;
        DrawTrend(page.Card(0f, top, wide, first, LM.Get("market_good_trend"), GoodIcon(good.id), price.ToString("0.0")), good);
        DrawDiagnosis(page.Card(x, top, page.W - x, first, LM.Get("market_good_diagnosis"), "sentencing", null, lacking >= 0.05f), good, made, wanted, lacking);
        DrawDemand(page.Card(0f, middle, side, second, LM.Get("market_good_demand"), "people"), good);
        DrawMakers(page.Card(side + 8f, middle, side, second, LM.Get("market_good_makers"), "factory"), good, made);
        DrawOrigins(page.Card(2f * (side + 8f), middle, page.W - 2f * (side + 8f), second, LM.Get("market_ui_map"), "title"), good);
        DrawSources(page.Card(0f, last, wide, page.H - last, LM.Get("market_good_sources"), "chain"), good);
        DrawWorld(page.Card(x, last, page.W - x, page.H - last, LM.Get("market_good_world"), "envoy"), good);
    }

    // 世上有余货的市场(不算本市场)
    private IEnumerable<CommodityMarketSystem.Market> Sellers(string good) =>
        CommodityMarketSystem.AllMarkets.Where(other => other != _market && Alive(other.leader) && SpareOf(other, good) > 0.01f)
            .OrderByDescending(other => SpareOf(other, good));

    private static float SpareOf(CommodityMarketSystem.Market market, string good) =>
        Mathf.Max(0f, Of(market.supply, good) - Of(market.demand, good) - Of(market.exports, good));

    private void DrawDiagnosis(Pane card, CommodityConfig good, float made, float wanted, float lacking)
    {
        List<(string text, Color32 color)> lines = Diagnose(good, made, wanted, lacking).ToList();
        const float tall = 46f;
        string id = good.id;
        Pane list = card.Scroll(0f, 0f, card.W, card.H - 42f, lines.Count * tall, "market_diagnosis");
        for (int i = 0; i < lines.Count; i++)
        {
            list.Fill(0f, i * tall + 4f, 4f, tall - 8f, lines[i].color);
            list.Text(lines[i].text, 12f, i * tall, list.W - 12f, tall, lines[i].color, 14f, TextAnchor.MiddleLeft, true);
        }
        card.Button(LM.Get("market_good_show_map"), 0f, card.H - 34f, card.W, 34f, () => MarketMap.ShowGood(id), true);
    }

    // 为什么缺：一句句说清楚
    private IEnumerable<(string text, Color32 color)> Diagnose(CommodityConfig good, float made, float wanted, float lacking)
    {
        if (wanted <= 0f)
        {
            yield return (LM.Get(made > 0f ? "market_diag_no_demand_made" : "market_diag_no_demand"), ShellColors.Muted);
            yield break;
        }
        if (lacking < 0.05f)
        {
            if (made >= wanted * 1.5f) yield return (string.Format(LM.Get("market_diag_glut"), (made / wanted).ToString("0.0")), ShellColors.Green);
            else yield return (LM.Get("market_diag_ok"), ShellColors.Green);
            yield break;
        }
        yield return made <= 0f ? (LM.Get("market_diag_no_source"), ShellColors.Red)
            : (string.Format(LM.Get("market_diag_low"), Percent(made / wanted)), ShellColors.Orange);
        float factory = Of(_market.demandFactory, good.id) / wanted;
        if (factory >= 0.5f) yield return (string.Format(LM.Get("market_diag_factory"), Percent(factory)), ShellColors.Text);
        if (_market.seaLimited.Contains(good.id) || _market.raidedMembers.Any(id => _market.memberMade.TryGetValue(id, out var own) && own.ContainsKey(good.id)))
            yield return (LM.Get("market_diag_raided"), ShellColors.Red);
        List<CommodityMarketSystem.Market> sellers = Sellers(good.id).ToList();
        int open = sellers.Count(other => CommodityMarketSystem.TradeBlock(_market, other) == null);
        if (_market.outOfMoney.Contains(good.id)) yield return (LM.Get("market_diag_purse"), ShellColors.Orange);
        else if (open > 0) yield return (string.Format(LM.Get("market_diag_tariff"), Percent(CommodityMarketSystem.PolicyTariff(_market.policy))), ShellColors.Orange);
        if (sellers.Count > open) yield return (string.Format(LM.Get("market_diag_blocked"), sellers.Count - open), ShellColors.Text);
        if (sellers.Count == 0) yield return (LM.Get("market_diag_world_short"), ShellColors.Text);
    }

    private void DrawDemand(Pane card, CommodityConfig good)
    {
        List<(string name, Sprite icon, float amount, Color32 color)> uses = Uses(good);
        if (uses.Count == 0)
        {
            card.Empty("people", LM.Get("market_good_no_demand"));
            return;
        }
        float total = uses.Sum(item => item.amount);
        DrawSplit(card, uses.Select(item => (item.name, item.icon, item.amount / total, item.color, Amount(item.amount))).ToList(), GoodIcon(good.id), "market_demand");
    }

    // 本市场产地：产量最多的几国
    private void DrawMakers(Pane card, CommodityConfig good, float made)
    {
        var makers = _market.members.Where(Alive).Select(member => (member, amount: _market.memberMade.TryGetValue(member.id, out var own) ? Of(own, good.id) : 0f))
            .Where(entry => entry.amount > 0f).OrderByDescending(entry => entry.amount).ToList();
        if (makers.Count == 0)
        {
            card.Empty("factory", LM.Get("market_good_no_maker"));
            return;
        }
        Color32[] colors = { Wanted, Made, Army, Lack, Luxury };
        DrawSplit(card, makers.Select((entry, i) => (entry.member.GetKingdomName(), KingdomFlagSystem.BadgeIcon(entry.member), made > 0f ? entry.amount / made : 0f,
            i < colors.Length ? colors[i] : Rest, Amount(entry.amount))).ToList(), GoodIcon(good.id), "market_makers");
    }

    // 左饼右图例
    private static void DrawSplit(Pane card, List<(string name, Sprite icon, float share, Color32 color, string tip)> parts, Sprite middle, string keep)
    {
        const int radius = 30;
        const float side = (2 * radius + 6) * 2f, row = 36f;
        card.Pie(parts.Select(part => (part.share, part.color, (Sprite)null)).ToList(), 0f, (card.H - side) / 2f, radius, 15, middle);
        Pane list = card.Scroll(side + 8f, 0f, card.W - side - 8f, card.H, parts.Count * row, keep);
        float y = Mathf.Max(0f, (card.H - parts.Count * row) / 2f);
        foreach ((string name, Sprite icon, float share, Color32 color, string tip) in parts)
        {
            list.Fill(0f, y, 4f, 32f, color);
            list.Line(10f, y + 2f, list.W - 10f, icon, name, Percent(share), null, tip);
            y += row;
        }
    }

    private static string ResourceName(string id)
    {
        if (MineralResourceSystem.Minerals.Any(mineral => mineral.id == id)) return MineralResourceSystem.NameOf(id);
        return AssetManager.resources.get(id)?.getTranslatedName() ?? id;
    }

    private static string BiomeName(string id) => AssetManager.biome_library.get(id)?.getLocaleID().Localize() ?? id;

    private static string EraName(int tier)
    {
        TechEraConfig era = TechnologySystem.Config.eras.FirstOrDefault(item => item.tier == tier);
        return era == null ? tier.ToString() : LM.Get(era.key);
    }

    // 来源与用途：从商品表读，缺货时照这个想办法
    private static void DrawSources(Pane card, CommodityConfig good)
    {
        var lines = new List<(string icon, string text)>();
        void Line(string icon, string key, IEnumerable<string> names)
        {
            string joined = string.Join(LM.Get("list_separator"), names.Distinct());
            if (joined.Length > 0) lines.Add((icon, string.Format(LM.Get(key), joined)));
        }
        CommodityFileConfig table = CommodityMarketSystem.Table;
        Line("peaks", "market_good_from_mine", good.resources.Keys.Select(ResourceName));
        Line("farmland", "market_good_from_land", good.biomes.Keys.Concat(good.prospect.Keys).Select(BiomeName));
        if (good.craft_per_thousand > 0f)
            lines.Add(("loom", string.Format(LM.Get(good.craft_cultures.Count > 0 ? "market_good_from_craft_some" : "market_good_from_craft"), good.craft_per_thousand.ToString("0.0#"))));
        Line("factory", "market_good_from_factory", table.factories.Where(pair => pair.Value.outputs.ContainsKey(good.id)).Select(pair => FactorySystem.TypeName(pair.Key)));
        Line("people", "market_good_for_people", good.needs.Keys.Select(cls => LM.Get("class_" + cls.ToLowerInvariant())));
        Line("furnace", "market_good_for_factory", table.factories.Where(pair => pair.Value.inputs.ContainsKey(good.id)).Select(pair => FactorySystem.TypeName(pair.Key)));
        Line("bulb", "market_good_for_tech", table.techs.Where(pair => pair.Value.Contains(good.id)).Select(pair => TechnologySystem.GetTechName(pair.Key)));
        Line("helmet", "market_good_for_arm", table.arms.Where(pair => pair.Value.Contains(good.id)).Select(pair => LM.Get("corps_arm_" + pair.Key.ToLowerInvariant())));
        if (good.per_soldier > 0f) lines.Add(("swords", string.Format(LM.Get("market_good_for_army"), good.per_soldier.ToString("0.0##"))));
        if (good.era > 0) lines.Add(("calendar", string.Format(LM.Get("market_good_era"), EraName(good.era))));
        if (lines.Count == 0)
        {
            card.Empty("chain", LM.Get("label_none"));
            return;
        }
        const float tall = 38f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, lines.Count * tall, "market_sources");
        for (int i = 0; i < lines.Count; i++)
        {
            list.Icon(lines[i].icon, 0f, i * tall + 5f);
            list.Text(lines[i].text, 36f, i * tall, list.W - 36f, tall, ShellColors.Text, 14f, TextAnchor.MiddleLeft, true);
            list.Hit(0f, i * tall, list.W, tall, null, LM.Get("market_good_sources"), lines[i].text);
        }
    }

    // 有余货的市场：余多少、卖什么价、通不通商；买过的写买了多少
    private void DrawWorld(Pane card, CommodityConfig good)
    {
        List<CommodityMarketSystem.Market> sellers = Sellers(good.id).Take(20).ToList();
        if (sellers.Count == 0)
        {
            card.Empty("envoy", LM.Get("market_good_world_none"));
            return;
        }
        Dictionary<long, float> bought = _market.importsFrom.TryGetValue(good.id, out var from) ? from : null;
        const float tall = 42f, gap = 5f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, sellers.Count * (tall + gap) - gap, "market_world");
        for (int i = 0; i < sellers.Count; i++)
        {
            CommodityMarketSystem.Market other = sellers[i];
            Kingdom leader = other.leader;
            string block = CommodityMarketSystem.TradeBlock(_market, other);
            float taken = bought == null ? 0f : Of(bought, leader.id), price = Of(other.price, good.id);
            string status = taken > 0f ? string.Format(LM.Get("market_status_bought"), Amount(taken)) : LM.Get(block ?? "market_status_open");
            Pane cell = list.Cell(0f, i * (tall + gap), list.W, tall);
            cell.Flag(leader, 8f, 6f, 42f);
            cell.Text(leader.GetKingdomName(), 60f, 0f, 92f, tall, block == null ? ShellColors.Text : ShellColors.Muted);
            cell.Text("+" + Amount(SpareOf(other, good.id)), 154f, 0f, 56f, tall, ShellColors.Green, 15f, TextAnchor.MiddleRight);
            cell.Text((price > 0f ? price : good.price).ToString("0.0"), 214f, 0f, 46f, tall, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            cell.Text(status, 266f, 0f, list.W - 274f, tall, block == null ? ShellColors.Green : ShellColors.Red, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, list.W, tall, () => Switch(leader), MarketMap.Name(leader),
                string.Format(LM.Get("market_good_world_line"), Amount(SpareOf(other, good.id)), (price > 0f ? price : good.price).ToString("0.0"), status));
        }
    }
}
