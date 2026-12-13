using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 市场窗口的「贸易」页：商路(简图、通商政策、关税同盟、伙伴)、进出口、能通商的市场三签
public partial class MarketWindow
{
    private void DrawTrade(Pane page)
    {
        var facts = new List<(string, string, Color32, string)>
        {
            ("cash_coins", Money(_market.boughtFrom.Values.Sum()), ShellColors.Cyan, LM.Get("market_trade_imports")),
            ("ingots", Money(_market.soldTo.Values.Sum()), ShellColors.Green, LM.Get("market_trade_exports")),
            ("anchor", Percent(_market.seaOpen), _market.seaOpen < 0.999f ? ShellColors.Red : ShellColors.Green,
                LM.Get("market_trade_sea") + (_market.raidedMembers.Count > 0 ? "\n" + string.Format(LM.Get("market_trade_raided"), _market.raidedMembers.Count) : ""))
        };
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
        {
            (LM.Get("city_market_status"), _tab == 0, () => Tab(0)), (LM.Get("market_ui_flows"), _tab == 1, () => Tab(1)), (LM.Get("market_trade_links"), _tab == 2, () => Tab(2))
        }, facts.ToArray());
        if (_tab == 1)
        {
            float half = (page.W - 8f) / 2f;
            DrawFlow(page.Card(0f, top, half, page.H - top, LM.Get("market_imports_title"), "cash_coins", Money(_market.boughtFrom.Values.Sum())), _market.imports, Army);
            DrawFlow(page.Card(half + 8f, top, half, page.H - top, LM.Get("market_exports_title"), "ingots", Money(_market.soldTo.Values.Sum())), _market.exports, Made);
            return;
        }
        if (_tab == 2)
        {
            DrawLinks(page.Card(0f, top, page.W, page.H - top, LM.Get("market_links_title"), "road_connect"));
            return;
        }
        const float left = 600f, upper = 430f, policy = 258f;
        float x = left + 8f, right = page.W - x, below = top + upper + 8f;
        DrawRoutes(page.Card(0f, top, left, upper, LM.Get("city_market_status"), "sailboat", _market.linked.Count.ToString()));
        TradePolicy current = CommodityMarketSystem.PolicyOf(_leader);
        DrawPolicy(page.Card(x, top, right, policy, LM.Get("market_policy_title"), "seal", CommodityMarketSystem.PolicyName(current), true), current);
        DrawUnion(page.Card(x, top + policy + 8f, right, upper - policy - 8f, LM.Get("diplomacy_union_title"), "chain"));
        DrawPartners(page.Card(0f, below, page.W, page.H - below, LM.Get("market_partners_title"), "envoy"));
    }

    private string RouteTip(Kingdom kingdom)
    {
        CommodityMarketSystem.Market other = CommodityMarketSystem.MarketOf(kingdom);
        if (other == null) return kingdom.GetKingdomFullName();
        if (other == _market) return $"{kingdom.GetKingdomFullName()}  {DiplomacyLedger.MarketRole(kingdom, _market.leader)}";
        return $"{MarketMap.Name(other.leader)}  {LM.Get(CommodityMarketSystem.TradeBlock(_market, other) ?? "market_status_open")}";
    }

    // 商路图：本市场各国金、能通商的绿、别的压暗；点一国切到它的市场
    private void DrawRoutes(Pane card)
    {
        var mine = new HashSet<Kingdom>(_market.members.Where(Alive));
        var tones = new Dictionary<Kingdom, Color32?>();
        Color32? Tone(Kingdom kingdom)
        {
            if (kingdom == null) return null;
            if (tones.TryGetValue(kingdom, out Color32? tone)) return tone;
            if (mine.Contains(kingdom)) tone = kingdom == _leader ? ShellColors.Hex(0xD8AC45) : ShellColors.Hex(0xA07E32);
            else if (CommodityMarketSystem.MarketOf(kingdom)?.leader is { } leader && _market.linked.Contains(leader.id)) tone = ShellColors.Hex(0x4C7F50);
            return tones[kingdom] = tone;
        }
        var flagged = new HashSet<long>(new[] { _leader }.Concat(_market.linked.Select(id => World.world.kingdoms.get(id))).Where(kingdom => Alive(kingdom) && kingdom.capital != null)
            .Select(kingdom => kingdom.capital.id));
        ShellMap.Cities(card, 0f, 0f, card.W, card.H, "market_routes:" + _leader.id, mine, LM.Get("mini_map_zoom_hint"), city => Tone(city.kingdom), null,
            city => mine.Contains(city.kingdom), city => flagged.Contains(city.id) ? KingdomFlagSystem.FlagPicture(city.kingdom) : null,
            city => city.kingdom == null ? null : RouteTip(city.kingdom), city =>
            {
                if (CommodityMarketSystem.MarketOf(city.kingdom)?.leader is { } leader && leader != _leader && Alive(leader)) Switch(leader);
            });
    }

    // 通商政策：四选一，税率与一年的关税收入
    private void DrawPolicy(Pane card, TradePolicy current)
    {
        var policies = new[]
        {
            (policy: TradePolicy.Mercantile, icon: "cash_coins"), (TradePolicy.Free, "sailboat"), (TradePolicy.Protective, "shield"), (TradePolicy.Closed, "lock")
        };
        const float gap = 6f, tall = 62f;
        float wide = (card.W - gap) / 2f;
        Kingdom leader = _leader;
        for (int i = 0; i < policies.Length; i++)
        {
            (TradePolicy policy, string icon) = policies[i];
            string block = policy == current ? null : CommodityMarketSystem.CanSetPolicy(leader, policy);
            string hint = string.Format(LM.Get("market_policy_hint_" + policy.ToString().ToLowerInvariant()), Percent(CommodityMarketSystem.PolicyTariff(policy)));
            card.Tile(i % 2 * (wide + gap), i / 2 * (tall + gap), wide, tall, icon, CommodityMarketSystem.PolicyName(policy), null, null, policy == current, block == null,
                policy == current ? null : () =>
                {
                    if (CommodityMarketSystem.SetPolicy(leader, policy) is { } failure) Tell(failure);
                    Refresh();
                }, block == null ? hint : hint + "\n" + LM.Get(block));
        }
        float y = 2f * (tall + gap);
        Kingdom treaty = TradeRouteSystem.TreatyPartner(leader);
        string tip = treaty != null ? string.Format(LM.Get("market_policy_treaty"), treaty.GetKingdomName(), Percent(CommodityMarketSystem.PolicyTariff(TradePolicy.Free)))
            : TradeRouteSystem.ClosedByLaw(leader) ? LM.Get("market_policy_law") : null;
        card.Line(0f, y, card.W, "edict", LM.Get("market_ui_rate"), Percent(CommodityMarketSystem.PolicyTariff(current)), tip == null ? ShellColors.Gold : ShellColors.Orange, tip);
        card.Line(0f, y + 31f, card.W, "cash_coins", LM.Get("fiscal_source_Customs"), Money(_market.memberCustoms.Values.Sum()), ShellColors.Gold);
    }

    // 关税同盟：本国(没有就看领衔国)并入了谁；没并的列够得着的大国市场
    private void DrawUnion(Pane card)
    {
        Kingdom self = _focus ?? _leader;
        Kingdom union = CommodityMarketSystem.UnionOf(self);
        void Act(string failure)
        {
            WorldTip.showNow(LM.Get(failure ?? "diplomacy_union_done"), false, "top", 3f);
            Refresh();
        }
        if (Alive(union))
        {
            card.Flag(union, 0f, 4f, 90f);
            card.Text(union.GetKingdomName(), 104f, 8f, card.W - 104f, 26f, ShellColors.Gold, 18f);
            card.Text(string.Format(LM.Get("diplomacy_union_in"), union.GetKingdomName()), 104f, 36f, card.W - 104f, 24f, ShellColors.Muted, 14f);
            card.Button(LM.Get("diplomacy_union_leave"), 0f, card.H - 34f, card.W, 34f, () => Act(CommodityMarketSystem.LeaveUnion(self)), true);
            return;
        }
        // 只列够得着的(同宣战，见 DiplomacyActions.OutOfReach)
        List<Kingdom> leaders = Markets().Where(other => other.great && !other.members.Contains(self) && DiplomacyActions.CanReachUnion(self, other.leader))
            .Take(8).Select(other => other.leader).ToList();
        if (leaders.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        const float tall = 40f, gap = 5f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, leaders.Count * (tall + gap) - gap, "market_union");
        for (int i = 0; i < leaders.Count; i++)
        {
            Kingdom leader = leaders[i];
            Pane cell = list.Cell(0f, i * (tall + gap), list.W, tall);
            cell.Flag(leader, 8f, 6f, 38f);
            cell.Text(leader.GetKingdomName(), 56f, 0f, list.W - 140f, tall);
            cell.Button(LM.Get("market_ui_join"), list.W - 76f, 5f, 70f, 30f, () => Act(CommodityMarketSystem.JoinUnion(self, leader)), true, true,
                string.Format(LM.Get("diplomacy_union_join"), leader.GetKingdomName()));
        }
    }

    // 与一个市场买卖最多的几样物资
    private static List<string> Top(Dictionary<string, Dictionary<long, float>> flows, long partner) =>
        flows.Where(pair => Of(pair.Value, partner) > 0f).OrderByDescending(pair => Of(pair.Value, partner) * CommodityMarketSystem.BasePrice(pair.Key))
            .Take(2).Select(pair => pair.Key).ToList();

    // 伙伴：旗、卖出去的▲与买进来的▼、两头的钱、净额；按合计排
    private void DrawPartners(Pane card)
    {
        const int size = 6;
        List<Kingdom> partners = _market.boughtFrom.Keys.Union(_market.soldTo.Keys).OrderByDescending(id => Of(_market.boughtFrom, id) + Of(_market.soldTo, id))
            .Select(id => World.world.kingdoms.get(id)).Where(Alive).ToList();
        if (partners.Count == 0)
        {
            card.Empty("envoy", LM.Get("market_trade_none"));
            return;
        }
        _turn = Mathf.Clamp(_turn, 0, Pages(partners.Count, size) - 1);
        card.Pager(card.W, -38f, _turn, Pages(partners.Count, size), Turn);
        const float gap = 6f;
        float wide = (card.W - gap) / 2f, tall = (card.H - 2f * gap) / 3f, middle = tall / 2f;
        int index = 0;
        foreach (Kingdom leader in partners.Skip(_turn * size).Take(size))
        {
            float bought = Of(_market.boughtFrom, leader.id), sold = Of(_market.soldTo, leader.id), net = sold - bought, all = Mathf.Max(0.01f, sold + bought);
            Pane cell = card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall);
            index++;
            cell.Flag(leader, 8f, middle - 18f, 50f);
            cell.Text(leader.GetKingdomName(), 66f, 0f, 84f, tall);
            float x = 154f;
            foreach ((List<string> goods, string mark, Color32 color) in new[]
                     {
                         (Top(_market.exportsTo, leader.id), "▲", ShellColors.Green), (Top(_market.importsFrom, leader.id), "▼", ShellColors.Orange)
                     })
            {
                cell.Text(mark, x, 0f, 18f, tall, goods.Count > 0 ? color : ShellColors.Locked, 13f);
                for (int i = 0; i < goods.Count; i++) cell.Picture(GoodIcon(goods[i]), x + 18f + i * 30f, middle - 14f, 28f, 28f);
                x += 82f;
            }
            cell.Bar(x + 4f, middle - 5f, wide - x - 4f - 70f, 10f, (sold / all, Made), (bought / all, Wanted));
            cell.Text((net >= 0f ? "+" : "-") + Money(Mathf.Abs(net)), wide - 64f, 0f, 56f, tall, net >= 0f ? ShellColors.Green : ShellColors.Red, 16f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, wide, tall, () => Switch(leader), MarketMap.Name(leader), string.Format(LM.Get("market_partner_line"), Money(bought), Money(sold)));
        }
    }

    // 进口或出口的各样物资，按值多少钱排
    private void DrawFlow(Pane card, Dictionary<string, float> amounts, Color32 color)
    {
        var goods = CommodityMarketSystem.AllGoods.Where(good => Of(amounts, good.id) > 0f)
            .Select(good => (good, worth: Of(amounts, good.id) * (Of(_market.price, good.id) > 0f ? Of(_market.price, good.id) : good.price)))
            .OrderByDescending(item => item.worth).ToList();
        if (goods.Count == 0)
        {
            card.Empty("market", LM.Get("market_trade_none"));
            return;
        }
        const float tall = 52f, gap = 5f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, goods.Count * (tall + gap) - gap, "market_flow:" + color.r);
        float most = Mathf.Max(0.01f, goods[0].worth);
        for (int i = 0; i < goods.Count; i++)
        {
            (CommodityConfig good, float worth) = goods[i];
            Pane cell = list.Cell(0f, i * (tall + gap), list.W, tall);
            cell.Picture(GoodIcon(good.id), 9f, 8f, 36f, 36f);
            cell.Text(DiplomacyLedger.GoodName(good), 54f, 0f, 84f, tall);
            cell.Bar(142f, tall / 2f - 5f, list.W - 142f - 132f, 10f, (worth / most, color));
            cell.Text(Amount(Of(amounts, good.id)), list.W - 126f, 0f, 52f, tall, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Text(Money(worth), list.W - 70f, 0f, 60f, tall, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, list.W, tall, () => ShowGood(good.id));
        }
    }

    // 能通商的市场：旗、国力、外贸、成员数；点一个切过去
    private void DrawLinks(Pane card)
    {
        const int size = 14;
        List<CommodityMarketSystem.Market> links = Markets().Where(other => _market.linked.Contains(other.leader.id)).ToList();
        if (links.Count == 0)
        {
            card.Empty("road_connect", LM.Get("market_no_links"));
            return;
        }
        _turn = Mathf.Clamp(_turn, 0, Pages(links.Count, size) - 1);
        card.Pager(card.W, -38f, _turn, Pages(links.Count, size), Turn);
        const float gap = 6f;
        const int rows = size / 2;
        float wide = (card.W - gap) / 2f, tall = (card.H - (rows - 1) * gap) / rows, middle = tall / 2f, most = Mathf.Max(1f, links.Max(other => other.trade_value));
        int index = 0;
        foreach (CommodityMarketSystem.Market other in links.Skip(_turn * size).Take(size))
        {
            Kingdom leader = other.leader;
            Pane cell = card.Cell(index % 2 * (wide + gap), index / 2 * (tall + gap), wide, tall);
            index++;
            cell.Flag(leader, 10f, middle - 26f, 72f);
            cell.Text(leader.GetKingdomName(), 94f, middle - 26f, 140f, 26f, null, 17f);
            cell.Text(Kind(other), 94f, middle + 2f, 140f, 22f, other.great ? ShellColors.Gold : ShellColors.Muted, 14f);
            cell.Meter(240f, middle - 29f, wide - 250f, "cash_coins", "", other.trade_value / most, Made, Money(other.trade_value), 0f, 56f);
            cell.Line(240f, middle + 1f, wide - 250f, "banners", LM.Get("diplomacy_market_members"), other.members.Count.ToString());
            cell.Hit(0f, 0f, wide, tall, () => Switch(leader), MarketMap.Name(leader),
                string.Format(LM.Get("diplomacy_markets_line"), other.members.Count, Money(other.trade_value), Kind(other)));
        }
    }
}
