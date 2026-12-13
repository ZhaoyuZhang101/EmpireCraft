using System;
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

// 市场汇总(用户 2026-10-29 "我需要市场的总界面，比如我点击这个明市场进去的应该是明市场的汇总界面"
// "帝国模组的国家界面可以单独进入国家市场界面"；2026-12-13 照 Tasks/ui-mockups/full/c12、c13 换统一外壳)，数据都从 CommodityMarketSystem 的年度结算读：
//   · 左栏：市场的旗与名、大国/小国市场 → 总览、物资、成员、贸易 → 底下去本国的市场、去外交界面；
//   · 总览：市场简图、本国在这个市场里、各大市场(点一个切过去)、最缺与富余；
//   · 物资(MarketWindow.Goods.cs)：各物资的产需缺口，选一样看价格、产地、谁在要；再点「详情」看诊断、来源用途、有余货的市场；
//   · 成员：各成员国的身份、城数、一年产出与需求、奢侈品满足，点一个看那国的外交界面；
//   · 贸易(MarketWindow.Trade.cs)：商路图、通商政策、关税同盟、伙伴，进出口物资，能通商的市场。
// 入口：市场图层点地块(见 MarketMap)；国情窗口左栏「市场」；外交界面市场页里的汇总按钮与各大市场。
public partial class MarketWindow : ShellWindow<MarketWindow>, IShellRealm
{
    private enum Page { Overview, Goods, Members, Trade, Good }

    private static long _pendingLeader = -1L, _pendingFocus = -1L;
    private static string _pendingGood;

    private static readonly Color32 Made = ShellColors.Hex(0x5F8F50), Wanted = ShellColors.Hex(0xB98A34), Lack = ShellColors.Hex(0xA5432F),
        Luxury = ShellColors.Hex(0x6D4A7C), Army = ShellColors.Hex(0x3F5F93), Rest = ShellColors.Hex(0x3A3D33);

    private Page _page = Page.Overview;
    private long _leaderId = -1L, _focusId = -1L;
    private int _tab, _turn;
    private string _goodId;
    private Kingdom _leader, _focus;
    private CommodityMarketSystem.Market _market;

    public Kingdom ShellRealm => _focus ?? _leader;

    // 打开某国所在的市场；country 为真时把这国当作"本国"(总览里多一张本国在市场里的卡)
    public static void Open(Kingdom kingdom, bool country = true)
    {
        if (!Alive(kingdom)) return;
        Kingdom leader = CommodityMarketSystem.MarketOf(kingdom)?.leader;
        if (!Alive(leader)) leader = CommodityMarketSystem.RootOf(kingdom) ?? kingdom;
        _pendingLeader = leader.id;
        _pendingFocus = country ? kingdom.id : -1L;
        ScrollWindow.showWindow(nameof(MarketWindow));
    }

    // 直接打开某国所在市场的一样物资(产地图层点地块、外交界面市场页点物资行)
    public static void OpenGood(Kingdom kingdom, string good)
    {
        _pendingGood = good;
        Open(kingdom);
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    protected override void OnOpen()
    {
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
        if (_pendingLeader >= 0)
        {
            _leaderId = _pendingLeader;
            _focusId = _pendingFocus;
            _page = _pendingGood != null ? Page.Good : Page.Overview;
            _goodId = _pendingGood;
            _tab = _turn = 0;
        }
        _pendingLeader = _pendingFocus = -1L;
        _pendingGood = null;
    }

    private void Prepare()
    {
        _leader = World.world?.kingdoms?.get(_leaderId);
        _focus = World.world?.kingdoms?.get(_focusId);
        if (!Alive(_focus)) _focus = null;
        _market = Alive(_leader) ? CommodityMarketSystem.MarketOf(_leader) : null;
        if (_market != null && _market.leader != _leader) _market = null;
        if (_market == null && _focus != null) _market = CommodityMarketSystem.MarketOf(_focus);
        if (_market == null || !Alive(_market.leader)) _market = Markets().FirstOrDefault();
        _leader = _market?.leader ?? _leader;
        _leaderId = _leader?.id ?? -1L;
    }

    // 各大市场，按国力排
    private static IEnumerable<CommodityMarketSystem.Market> Markets() =>
        CommodityMarketSystem.AllMarkets.Where(market => Alive(market.leader)).OrderByDescending(market => market.power);

    private void Go(Page page)
    {
        _page = page;
        _tab = _turn = 0;
        Refresh();
    }

    private void Tab(int tab)
    {
        _tab = tab;
        _turn = 0;
        Refresh();
    }

    private void Turn(int page)
    {
        _turn = page;
        Refresh();
    }

    private void Switch(Kingdom leader)
    {
        _leaderId = leader.id;
        _turn = 0;
        Refresh();
    }

    private void ShowGood(string good)
    {
        _goodId = good;
        Go(Page.Good);
    }

    private static int Pages(int count, int size) => Mathf.Max(1, (count + size - 1) / size);

    // 数量：一年只有零点几份的小市场也看得出来
    private static string Amount(float value) =>
        value >= 10f ? Mathf.RoundToInt(value).ToString() : value >= 0.05f ? value.ToString("0.0") : value > 0f ? "<0.1" : "0";

    private string Title() => _leader == null ? LM.Get("market_window") : MarketMap.Name(_leader);

    private static string Kind(CommodityMarketSystem.Market market) => LM.Get(market.great ? "diplomacy_market_great" : "diplomacy_market_minor");

    private static string Money(float value) => UIHelper.ShortCount((long)Mathf.Round(value));

    private static string Percent(float value) => Mathf.RoundToInt(Mathf.Clamp01(value) * 100f) + "%";

    private static float Of(Dictionary<string, float> map, string key) => map.TryGetValue(key, out float value) ? value : 0f;

    private static float Of(Dictionary<long, float> map, long key) => map.TryGetValue(key, out float value) ? value : 0f;

    private float Surplus(string good) => Of(_market.supply, good) - Of(_market.demand, good);

    private static void Tell(string failure) => WorldTip.showNow(LM.Get(failure), false, "top", 3f);

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Prepare();
        bool ready = _market != null;
        RailNavItem Item(Page page, string icon, string key, int count = 0) => new()
        {
            Id = page.ToString(), Label = LM.Get(key), Icon = ShellArt.Icon(icon), Count = count > 0 ? count.ToString() : null, Open = () => Go(page)
        };
        var foot = new List<(Sprite icon, string text, UnityAction action, string tip)>();
        if (_focus != null && ready && !_market.members.Contains(_focus))
        {
            Kingdom focus = _focus;
            foot.Add((KingdomFlagSystem.BadgeIcon(focus), LM.Get("market_rail_country"), () =>
            {
                if (CommodityMarketSystem.MarketOf(focus)?.leader is { } leader && Alive(leader)) _leaderId = leader.id;
                Go(Page.Overview);
            }, focus.GetKingdomFullName()));
        }
        Kingdom diplomacy = _focus ?? _leader;
        if (Alive(diplomacy)) foot.Add((ShellArt.Icon("envoy"), LM.Get("market_open_diplomacy"), () => DiplomacyWindow.OpenMarket(diplomacy), null));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Nation = ShellArt.Nation(_leader), Flag = ready ? KingdomFlagSystem.FlagPicture(_leader) ?? KingdomFlagSystem.BadgePicture(_leader) : null,
            Icon = ready ? null : ShellArt.Icon("market"), Name = Title(), Line = ready ? $"{Kind(_market)} · {Markets().ToList().IndexOf(_market) + 1}" : null, Foot = foot
        }, (_page == Page.Good ? Page.Goods : _page).ToString(), new[]
        {
            Item(Page.Overview, "market", "market_page_overview"),
            Item(Page.Goods, "salt_pile", "market_page_goods", ready ? CommodityMarketSystem.AllGoods.Count(good => Of(_market.shortage, good.id) >= 0.05f) : 0),
            Item(Page.Members, "banners", "market_page_members", ready ? _market.members.Count : 0),
            Item(Page.Trade, "sailboat", "market_page_trade", ready ? _market.linked.Count : 0)
        });
    }

    protected override void DrawPage(Pane page)
    {
        if (_market == null)
        {
            page.Empty("market", LM.Get("diplomacy_market_pending"));
            page.Hit(0f, 0f, page.W, page.H, null, LM.Get("diplomacy_market_pending"), LM.Get("diplomacy_market_pending_hint"));
            return;
        }
        switch (_page)
        {
            case Page.Goods:
                DrawGoods(page);
                break;
            case Page.Members:
                DrawMembers(page);
                break;
            case Page.Trade:
                DrawTrade(page);
                break;
            case Page.Good when CommodityMarketSystem.TryGetGood(_goodId, out CommodityConfig good):
                DrawGood(page, good);
                break;
            case Page.Good:
                DrawGoods(page);
                break;
            default:
                DrawOverview(page);
                break;
        }
    }

    // ───────── 总览 ─────────
    private static Color32 ShortColor(float value) => value >= 0.5f ? ShellColors.Red : value > 0.05f ? ShellColors.Orange : ShellColors.Green;

    private void DrawOverview(Pane page)
    {
        float shortage = MarketMap.Shortage(_market);
        int level = MarketMap.Bucket(shortage);
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("city", _market.cities.ToString(), ShellColors.Text, LM.Get("market_kpi_cities")),
            ("cash_coins", Money(_market.trade_value), ShellColors.Green, LM.Get("diplomacy_market_trade")),
            ("salt_pile", $"{Percent(shortage)} {LM.Get("market_short_level_" + level)}", level >= 3 ? ShellColors.Red : level >= 1 ? ShellColors.Orange : ShellColors.Green,
                LM.Get("market_layer_shortage")),
            ("flag", UIHelper.ShortCount((long)_market.power), ShellColors.Gold, LM.Get("market_kpi_power")));
        const float left = 600f, upper = 420f, own = 206f;
        float x = left + 8f, right = page.W - x, below = top + upper + 8f, lower = page.H - below, half = (page.W - 8f) / 2f;
        DrawRoutes(page.Card(0f, top, left, upper, Title(), KingdomFlagSystem.BadgeIcon(_leader), Unit(_market.members.Count)));
        bool country = _focus != null && _market.members.Contains(_focus);
        if (country) DrawCountry(page.Card(x, top, right, own, string.Format(LM.Get("market_country_title"), _focus.GetKingdomName()), KingdomFlagSystem.BadgeIcon(_focus),
            DiplomacyLedger.MarketRole(_focus, _market.leader), true));
        float at = country ? top + own + 8f : top;
        DrawMarkets(page.Card(x, at, right, top + upper - at, LM.Get("market_rail_markets"), "market"));
        DrawGoodTiles(page.Card(0f, below, half, lower, LM.Get("market_short_title"), "broken_chain"), CommodityMarketSystem.AllGoods
            .Where(good => Of(_market.shortage, good.id) >= 0.05f).OrderByDescending(good => _market.shortage[good.id])
            .Select(good => (good, Percent(_market.shortage[good.id]), ShortColor(_market.shortage[good.id]))).ToList(), "market_no_short");
        DrawGoodTiles(page.Card(half + 8f, below, half, lower, LM.Get("market_surplus_title"), "salt_pile"), CommodityMarketSystem.AllGoods
            .Where(good => Surplus(good.id) >= 1f).OrderByDescending(good => Surplus(good.id) * good.price)
            .Select(good => (good, "+" + Amount(Surplus(good.id)), ShellColors.Green)).ToList(), "market_no_surplus");
    }

    private static string Unit(int members) => string.Format(LM.Get("diplomacy_chip_count"), members);

    // 一格一样物资，一行四格，多了可滚
    private void DrawGoodTiles(Pane card, List<(CommodityConfig good, string value, Color32 color)> goods, string none)
    {
        if (goods.Count == 0)
        {
            card.Empty("market", LM.Get(none));
            return;
        }
        const int columns = 4;
        const float gap = 6f;
        float tall = (card.H - gap) / 2f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (goods.Count + columns - 1) / columns * (tall + gap) - gap, "market_tiles:" + none);
        float wide = (list.W - (columns - 1) * gap) / columns;
        for (int i = 0; i < goods.Count; i++)
        {
            (CommodityConfig good, string value, Color32 color) = goods[i];
            float sold = Of(_market.exports, good.id);
            list.Tile(i % columns * (wide + gap), i / columns * (tall + gap), wide, tall, GoodIcon(good.id), DiplomacyLedger.GoodName(good), value, color, false, true,
                () => ShowGood(good.id), sold > 0f ? $"{LM.Get("diplomacy_goods_export")} {Amount(sold)}" : null, 40f);
        }
    }

    // 本国在这个市场里：产出与需求占全市场几成、奢侈品满足、关税同盟
    private void DrawCountry(Pane card)
    {
        _market.memberValue.TryGetValue(_focus.id, out (float made, float wanted) own);
        float made = _market.memberValue.Values.Sum(value => value.made), wanted = _market.memberValue.Values.Sum(value => value.wanted);
        float madeShare = made > 0f ? own.made / made : 0f, wantedShare = wanted > 0f ? own.wanted / wanted : 0f;
        float luxury = CommodityMarketSystem.LuxurySatisfaction(_focus), y = 4f;
        card.Meter(0f, y, card.W, "factory", LM.Get("market_country_made"), madeShare, Made, Percent(madeShare), 76f, 44f, Money(own.made));
        card.Meter(0f, y += 36f, card.W, "people", LM.Get("market_country_wanted"), wantedShare, Wanted, Percent(wantedShare), 76f, 44f, Money(own.wanted));
        card.Meter(0f, y += 36f, card.W, "wine", LM.Get("diplomacy_market_luxury"), luxury, Luxury, Percent(luxury), 76f);
        Kingdom union = CommodityMarketSystem.UnionOf(_focus);
        card.Line(0f, y + 36f, card.W, "chain", LM.Get("diplomacy_union_title"), union?.GetKingdomName() ?? LM.Get("label_none"),
            union != null ? ShellColors.Gold : ShellColors.Muted, null, () => Go(Page.Trade));
    }

    // 各大市场：旗、名、国力条、成员数；点一个切过去
    private void DrawMarkets(Pane card)
    {
        List<CommodityMarketSystem.Market> all = Markets().ToList();
        const float tall = 46f, gap = 5f;
        float most = Mathf.Max(1f, (float)all[0].power);
        Pane list = card.Scroll(0f, 0f, card.W, card.H, all.Count * (tall + gap) - gap, "market_all");
        for (int i = 0; i < all.Count; i++)
        {
            CommodityMarketSystem.Market other = all[i];
            Kingdom leader = other.leader;
            bool on = other == _market;
            Pane cell = list.Cell(0f, i * (tall + gap), list.W, tall, on);
            cell.Flag(leader, 8f, 6f, 46f);
            cell.Text(leader.GetKingdomName(), 64f, 0f, 108f, tall, on ? ShellColors.Gold : ShellColors.Text);
            cell.Bar(176f, tall / 2f - 5f, list.W - 176f - 66f, 10f, ((float)other.power / most, other.great ? Wanted : Rest));
            cell.IconText("people", other.members.Count.ToString(), list.W - 62f, tall / 2f - 14f, null, 15f, 28f);
            cell.Hit(0f, 0f, list.W, tall, () => Switch(leader), MarketMap.Name(leader),
                string.Format(LM.Get("diplomacy_markets_line"), other.members.Count, Money(other.trade_value), Kind(other)));
        }
    }

    // ───────── 成员 ─────────
    private void DrawMembers(Pane page)
    {
        const int size = 14;
        List<Kingdom> members = _market.members.Where(Alive).OrderByDescending(member => member == _market.leader)
            .ThenByDescending(member => _market.memberValue.TryGetValue(member.id, out (float made, float wanted) value) ? value.made : 0f).ToList();
        if (members.Count == 0)
        {
            page.Empty("banners", LM.Get("label_none"));
            return;
        }
        _turn = Mathf.Clamp(_turn, 0, Pages(members.Count, size) - 1);
        Pane card = page.Card(0f, 0f, page.W, page.H, LM.Get("market_members_all"), "banners", members.Count > size ? null : Unit(members.Count));
        card.Pager(card.W, -38f, _turn, Pages(members.Count, size), Turn);
        const float gap = 6f;
        const int rows = size / 2;
        float wide = (card.W - gap) / 2f, tall = (card.H - (rows - 1) * gap) / rows, middle = tall / 2f;
        float most = Mathf.Max(1f, _market.memberValue.Values.Select(value => Mathf.Max(value.made, value.wanted)).DefaultIfEmpty(1f).Max());
        int index = 0;
        foreach (Kingdom member in members.Skip(_turn * size).Take(size))
        {
            _market.memberValue.TryGetValue(member.id, out (float made, float wanted) value);
            float luxury = CommodityMarketSystem.LuxurySatisfaction(member);
            Pane cell = card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall, member == _focus);
            index++;
            cell.Flag(member, 10f, middle - 26f, 72f);
            cell.Text(member.GetKingdomName(), 94f, middle - 30f, 112f, 24f, member == _market.leader ? ShellColors.Gold : ShellColors.Text, 17f);
            cell.Text(DiplomacyLedger.MarketRole(member, _market.leader), 94f, middle - 5f, 112f, 20f, ShellColors.Muted, 14f);
            cell.Text(string.Format(LM.Get("company_unit_cities"), member.cities?.Count ?? 0), 94f, middle + 14f, 112f, 20f, ShellColors.Muted, 13f);
            cell.Meter(210f, middle - 29f, wide - 290f, "factory", "", value.made / most, Made, Money(value.made), 0f, 48f);
            cell.Meter(210f, middle + 1f, wide - 290f, "people", "", value.wanted / most, Wanted, Money(value.wanted), 0f, 48f);
            cell.Picture(GoodIcon("wine"), wide - 58f, middle - 28f, 28f, 28f);
            cell.Text(Percent(luxury), wide - 72f, middle + 2f, 56f, 24f, luxury >= 0.6f ? ShellColors.Green : luxury >= 0.3f ? ShellColors.Orange : ShellColors.Red, 15f,
                TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, wide, tall, () => DiplomacyWindow.OpenMarket(member), member.GetKingdomFullName(), string.Join("\n",
                $"{LM.Get("diplomacy_goods_made")} {Money(value.made)}", $"{LM.Get("diplomacy_goods_wanted")} {Money(value.wanted)}",
                $"{LM.Get("diplomacy_market_luxury")} {Percent(luxury)}"));
        }
    }
}
