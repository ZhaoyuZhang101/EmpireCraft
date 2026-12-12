using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 战争窗口的「结算」「点数价目」两页(用户 2026-12-08"做一个结算窗口, 然后放在帝国的战争"；示意图 Tasks/ui-mockups/war-settlement.png ①~④)：
    //   · 结算：三步(报所求、裁定、和约生效)，主指标(战功合计、败方全境、已定所求、余点)；左边战胜各国(点一家看它的所求，悬停看战功怎么来的)，
    //     右边这一家的所求(可撤、可添，悬停看城价明细)；添加所求按类列(够不着、战功不够的灰着写原因)；裁定记录；
    //     照战功自动分、清空、进下一步、立即生效(规则见 WarSettlement)；
    //   · 点数价目：城价、矿藏、远近与归属、条款、战功怎么记(数字都取自 WarPointRules / PeaceTermRules，改规则这里跟着变)；
    //     仗还在打时再列眼下各家战功与两边失点。
    public partial class WarInfoWindow
    {
        private const int MaxSettleCitiesAll = 8, MaxSettleCities = 40;
        // 结算页：看的是哪一家(-1 = 主战胜国)、添加所求开没开、按哪类筛
        private long _settleBuyer = -1L;
        private bool _settleAdding;
        private int _settleFilter;

        private static readonly string[] PricedMinerals =
            { "uranium", "oil", "rare_earth", "gold", "silver", "saltpeter", "aluminium", "coal", "sulfur", "copper" };

        private static void Nothing()
        {
        }

        private static string Percent(double share) => Mathf.RoundToInt((float)(share * 100d)) + "%";

        private static string Times(double factor) => "×" + factor.ToString("0.##");

        // ───────── 结算 ─────────
        private void DrawSettlement(AutoVertLayoutGroup page)
        {
            War war = _war;
            WarSettlementData data = WarSettlement.Find(war);
            Kingdom loser = data != null ? WarSettlement.Loser(data) : null;
            if (data == null || loser?.data == null)
            {
                page.AddPageHeader(PageWidth, LM.Get("war_page_settlement"));
                page.AddEmptyCard(PageWidth, LM.Get("war_page_settlement"), LM.Get(war.hasEnded() ? "settle_closed_hint" : "settle_pending_hint"));
                return;
            }
            int month = Math.Min(3, WarSettlement.Months(data) + 1);
            page.AddPageHeader(PageWidth, LM.Get("war_page_settlement"), string.Format(LM.Get("settle_header_month"), month),
                string.Format(LM.Get(data.deep ? "settle_header_deep" : "settle_header_shallow"), loser.GetKingdomName()));
            var steps = page.AddChipRow(PageWidth,
                (LM.Get("settle_step_claim"), data.stage == 0, Nothing),
                (LM.Get("settle_step_rule"), data.stage >= 1, Nothing),
                (LM.Get("settle_step_effect"), false, Nothing));
            for (int i = 0; i < steps.transform.childCount && i < 3; i++)
                UIHelper.AttachTextTooltip(steps.transform.GetChild(i).gameObject, "settle_step_" + i,
                    LM.Get(i == 0 ? "settle_step_claim" : i == 1 ? "settle_step_rule" : "settle_step_effect"), LM.Get("settle_step_tip_" + i));

            int merit = data.victors.Sum(victor => victor.merit), spent = data.claims.Sum(claim => claim.price);
            int left = data.victors.Sum(victor => Math.Max(0, WarSettlement.Left(data, victor.kingdom_id)));
            var kpis = page.AddKpiRow(PageWidth,
                (LM.Get("settle_kpi_merit"), N(merit), WideKit.Gold),
                (LM.Get("settle_kpi_realm"), N(data.loser_realm), WarDisplay.DefendText),
                (LM.Get("settle_kpi_claimed"), N(spent), WideKit.Green),
                (LM.Get("settle_kpi_left"), N(left), WideKit.Orange));
            if (kpis.transform.childCount >= 4)
            {
                UIHelper.AttachTextTooltip(kpis.transform.GetChild(0).gameObject, "settle_kpi_merit", LM.Get("settle_kpi_merit"),
                    string.Format(LM.Get("settle_tip_merit"), WarPointRules.TakenCityBonus + 1d, WarPointRules.KillPointsPerThousand,
                        WarPointRules.BattlePoints));
                UIHelper.AttachTextTooltip(kpis.transform.GetChild(1).gameObject, "settle_kpi_realm", LM.Get("settle_kpi_realm"),
                    string.Format(LM.Get("settle_tip_realm"), loser.GetKingdomName(), Percent(data.lost_share), Percent(WarPointRules.DefeatShare)) +
                    "\n" + LM.Get(data.deep ? "settle_tip_deep" : "settle_tip_shallow"));
                UIHelper.AttachTextTooltip(kpis.transform.GetChild(2).gameObject, "settle_kpi_claimed", LM.Get("settle_kpi_claimed"),
                    WarSettlement.Describe(data));
                UIHelper.AttachTextTooltip(kpis.transform.GetChild(3).gameObject, "settle_kpi_left", LM.Get("settle_kpi_left"),
                    string.Format(LM.Get("settle_tip_left"), MoneyDisplay.Format(WarSettlement.LeftoverMoney(data))));
            }

            SettlementVictor chosen = WarSettlement.Victor(data, _settleBuyer) ?? WarSettlement.Victor(data, data.lead_id) ??
                                      data.victors.FirstOrDefault();
            Kingdom buyer = chosen != null ? World.world.kingdoms.get(chosen.kingdom_id) : null;
            var columns = page.BeginColumns(PageWidth);
            DrawVictors(columns, data, loser, chosen);
            DrawClaims(columns, data, loser, chosen, buyer);
            if (_settleAdding && buyer?.data != null && !buyer.isRekt()) DrawSettlePicker(page, data, loser, chosen, buyer);
            if (data.rulings.Count > 0)
            {
                var rulings = page.BeginCard(PageWidth, LM.Get("settle_card_rulings"), WideKit.Cyan, data.rulings.Count.ToString());
                foreach (string ruling in data.rulings) rulings.AddParagraph(PageWidth, ruling, 7, WideKit.Soft);
            }
            bool any = chosen != null && data.claims.Any(claim => claim.buyer_id == chosen.kingdom_id);
            page.AddActionRow(PageWidth,
                (LM.Get("settle_btn_auto"), WideKit.Value, data.stage == 0, () =>
                {
                    WarSettlement.AutoAssign(data);
                    Refresh();
                }),
                (LM.Get("settle_btn_clear"), WideKit.Value, any, () =>
                {
                    WarSettlement.Clear(data, chosen.kingdom_id);
                    Refresh();
                }),
                (LM.Get(data.stage == 0 ? "settle_btn_rule" : "settle_btn_effect"), WideKit.Cyan, true, () =>
                {
                    WarSettlement.Advance(data);
                    AfterSettle();
                }),
                (LM.Get("settle_btn_now"), WideKit.Gold, true, () =>
                {
                    WarSettlement.ApplyNow(data);
                    AfterSettle();
                }));
        }

        // 生效了(结算已收)就去战报看和约那一条，否则留在这页
        private void AfterSettle()
        {
            if (WarSettlement.Find(_war) != null)
            {
                Refresh();
                return;
            }
            _settleAdding = false;
            Go(Page.Chronicle);
        }

        private void DrawVictors(AutoHoriLayoutGroup columns, WarSettlementData data, Kingdom loser, SettlementVictor chosen)
        {
            var card = columns.BeginColumnCard(ColumnWidth, LM.Get("settle_card_victors"), WarDisplay.AttackText,
                string.Format(LM.Get("settle_victors_count"), data.victors.Count));
            int row = 0;
            foreach (SettlementVictor victor in data.victors)
            {
                Kingdom kingdom = World.world.kingdoms.get(victor.kingdom_id);
                if (kingdom?.data == null) continue;
                SettlementVictor target = victor;
                bool on = victor == chosen;
                int left = WarSettlement.Left(data, victor.kingdom_id);
                string detail = string.Format(LM.Get("settle_victor_detail"), N(victor.merit), N(Math.Max(0, left)));
                string name = kingdom.GetKingdomName() + (victor.kingdom_id == data.lead_id ? " " + LM.Get("settle_tag_lead") : "");
                Sprite badge = KingdomFlagSystem.BadgeIcon(kingdom);
                var line = card.AddListRow(ColumnWidth, row++, badge, name, detail, () =>
                {
                    _settleBuyer = target.kingdom_id;
                    _settleAdding = false;
                    Refresh();
                }, on ? WideKit.Gold : WideKit.Soft, 66f - (badge != null ? 13f : 0f));
                UIHelper.AttachTextTooltip(line.gameObject, "settle_victor_" + victor.kingdom_id, kingdom.GetKingdomName(),
                    string.Format(LM.Get("settle_tip_victor"), N(victor.merit), N(victor.occupation), N(victor.cities), N(victor.kills),
                        N(victor.battles), N(victor.merit - left)));
            }
            card.AddValueRow(ColumnWidth, 1, string.Format(LM.Get("settle_loser_row"), loser.GetKingdomName()),
                string.Format(LM.Get(data.deep ? "settle_lost_deep" : "settle_lost_shallow"), Percent(data.lost_share)),
                data.deep ? WideKit.Red : WideKit.Soft, () => OpenKingdom(loser), (ColumnWidth - 20f) * 0.5f);
        }

        private void DrawClaims(AutoHoriLayoutGroup columns, WarSettlementData data, Kingdom loser, SettlementVictor chosen, Kingdom buyer)
        {
            string buyerName = buyer?.data != null ? buyer.GetKingdomName() : "—";
            List<SettlementClaim> claims = chosen == null ? new List<SettlementClaim>()
                : data.claims.Where(claim => claim.buyer_id == chosen.kingdom_id).ToList();
            var card = columns.BeginColumnCard(ColumnWidth, string.Format(LM.Get("settle_card_claims"), buyerName), WideKit.Gold,
                string.Format(LM.Get("peace_items"), claims.Count));
            if (chosen == null || buyer?.data == null) return;
            int row = 0;
            if (claims.Count == 0) card.AddParagraph(ColumnWidth, string.Format(LM.Get("settle_claims_none"), buyerName), 7, WideKit.Muted);
            foreach (SettlementClaim claim in claims)
            {
                (string label, string tag, string tagHex) = WarSettlement.Label(data, claim);
                if (claim.added)
                {
                    string mark = LM.Get("peace_tag_new").ColorString(WideKit.Orange);
                    tag = string.IsNullOrEmpty(tag) ? mark : tag.ColorString(tagHex ?? WideKit.Muted) + " " + mark;
                    tagHex = WideKit.Muted;
                }
                SettlementClaim target = claim;
                var line = card.AddTermRow(ColumnWidth, row++, TermIcon(new PeaceTerm { kind = (PeaceTermKind)claim.kind }), label, tag, tagHex,
                    N(claim.price), () =>
                    {
                        WarSettlement.Remove(data, target);
                        Refresh();
                    });
                AttachClaimTip(line.gameObject, data, loser, buyer, claim, label);
            }
            card.AddActionRow(ColumnWidth - 12f, (string.Format(LM.Get("settle_add"), buyerName), _settleAdding ? WideKit.Gold : WideKit.Cyan, true, () =>
            {
                _settleAdding = !_settleAdding;
                _settleFilter = 0;
                Refresh();
            }));
            int spent = WarSettlement.Spent(data.claims, chosen.kingdom_id);
            card.AddValueRow(ColumnWidth, 1, LM.Get("settle_spent"), $"{N(spent)} / {N(chosen.merit)}",
                spent > chosen.merit ? WideKit.Red : WideKit.Gold);
        }

        // 添加所求(示意图 ②)：按类列这一家能求的，标点数；够不着、战功不够的灰着写原因；已报的点了撤下
        private void DrawSettlePicker(AutoVertLayoutGroup page, WarSettlementData data, Kingdom loser, SettlementVictor chosen, Kingdom buyer)
        {
            var card = page.BeginCard(PageWidth, string.Format(LM.Get("settle_pick_title"), buyer.GetKingdomName(), loser.GetKingdomName()),
                WideKit.Cyan, LM.Get("settle_pick_hint"));
            card.AddChipRow(PageWidth - 12f,
                (LM.Get("peace_cat_all"), _settleFilter == 0, () => SetSettleFilter(0)),
                (LM.Get("peace_cat_city"), _settleFilter == 1, () => SetSettleFilter(1)),
                (LM.Get("peace_cat_money"), _settleFilter == 2, () => SetSettleFilter(2)),
                (LM.Get("peace_cat_realm"), _settleFilter == 3, () => SetSettleFilter(3)),
                (LM.Get("peace_cat_other"), _settleFilter == 4, () => SetSettleFilter(4)));
            int row = 0, cities = 0, left = WarSettlement.Left(data, chosen.kingdom_id);
            foreach ((SettlementClaim claim, string reason) in WarSettlement.Options(data, buyer))
            {
                int category = PeaceTable.Category(new PeaceTerm { kind = (PeaceTermKind)claim.kind });
                if (_settleFilter != 0 && category != _settleFilter) continue;
                if (category == 1 && ++cities > (_settleFilter == 1 ? MaxSettleCities : MaxSettleCitiesAll)) continue;
                (string label, string tag, string tagHex) = WarSettlement.Label(data, claim);
                SettlementClaim held = WarSettlement.Claimed(data, buyer.id, claim);
                bool on = held != null, blocked = reason != null, shortOf = !blocked && !on && claim.price > left;
                bool dim = blocked || shortOf;
                string text = label.ColorString(dim ? WideKit.Muted : on ? WideKit.Gold : WideKit.Value);
                if (!string.IsNullOrEmpty(tag)) text += " " + tag.ColorString(dim ? WideKit.Muted : tagHex ?? WideKit.Muted);
                // 这座城别家也求了：裁定时战功高者得
                if (!blocked && WarSettlement.IsCity(claim) && WarSettlement.Contender(data, claim.city_id, buyer.id) is SettlementVictor rival)
                    text += " " + string.Format(LM.Get("settle_tag_contested"), World.world.kingdoms.get(rival.kingdom_id)?.GetKingdomName() ?? "—",
                        N(rival.merit)).ColorString(rival.merit >= chosen.merit ? WideKit.Red : WideKit.Orange);
                string right = blocked ? LM.Get(reason)
                    : on ? string.Format(LM.Get("settle_on_list"), N(held.price))
                    : shortOf ? string.Format(LM.Get("settle_short"), N(claim.price)) : N(claim.price);
                SettlementClaim target = claim;
                var line = card.AddValueRow(PageWidth, row++, text, right, dim ? WideKit.Muted : on ? WideKit.Gold : WideKit.Soft,
                    blocked || shortOf ? null : () =>
                    {
                        if (on) WarSettlement.Remove(data, held);
                        else WarSettlement.Add(data, buyer, target);
                        Refresh();
                    }, (PageWidth - 20f) * 0.66f);
                if (!blocked) AttachClaimTip(line.gameObject, data, loser, buyer, claim, label);
            }
            if (row == 0) card.AddParagraph(PageWidth, LM.Get("settle_pick_none"), 7, WideKit.Muted);
        }

        private void SetSettleFilter(int filter)
        {
            _settleFilter = filter;
            Refresh();
        }

        // 一项所求的价是怎么来的(示意图 ④)：城按地、户、生计、港口、关城、官道、矿藏逐项列，再乘远近与归属
        private static void AttachClaimTip(GameObject target, WarSettlementData data, Kingdom loser, Kingdom buyer, SettlementClaim claim, string label)
        {
            var kind = (PeaceTermKind)claim.kind;
            string body;
            if (WarSettlement.IsCity(claim))
            {
                City city = World.world.cities.get(claim.city_id);
                body = city?.data != null ? CityTip(data, loser, buyer, city, kind) : "";
            }
            else if (kind == PeaceTermKind.Tribute)
                body = string.Format(LM.Get("settle_tip_tribute"), Percent(WarPointRules.TributeShare), WarPointRules.TributeFloor);
            else if (kind == PeaceTermKind.Indemnity)
                body = string.Format(LM.Get("settle_tip_indemnity"), PeaceTermRules.MoneyYearsPerHousehold);
            else
            {
                double share = kind switch
                {
                    PeaceTermKind.Vassal => PeaceTermRules.VassalShare,
                    PeaceTermKind.Protectorate => PeaceTermRules.ProtectorateShare,
                    PeaceTermKind.Install => PeaceTermRules.InstallShare,
                    PeaceTermKind.Convert => PeaceTermRules.ConvertShare,
                    _ => PeaceTermRules.TradeShare
                };
                body = string.Format(LM.Get("settle_tip_share"), loser.GetKingdomName(), N(PeaceTermRules.RealmValue(loser)), Percent(share));
            }
            if (string.IsNullOrEmpty(body)) return;
            UIHelper.AttachTextTooltip(target, $"settle_claim_{buyer.id}_{claim.kind}_{claim.city_id}_{claim.tier}_{claim.resource}", label, body);
        }

        private static string CityTip(WarSettlementData data, Kingdom loser, Kingdom buyer, City city, PeaceTermKind kind)
        {
            WarPointRules.CityPoints points = WarPointRules.Of(city);
            if (points == null) return "";
            WarPointRules.Quote quote = WarSettlement.Quote(data, buyer, city);
            var lines = new List<string>
            {
                string.Format(LM.Get("settle_tip_zones"), points.zones, WarPointRules.ZonePoints, N(points.zones * WarPointRules.ZonePoints)),
                string.Format(LM.Get("settle_tip_households"), N(points.households), WarPointRules.HouseholdPoints,
                    N(points.households * WarPointRules.HouseholdPoints))
            };
            if (points.industry > 0)
                lines.Add(string.Format(LM.Get("settle_tip_industry"), points.industry, WarPointRules.IndustryPerLevel,
                    N(points.industry * WarPointRules.IndustryPerLevel)));
            if (points.port) lines.Add(string.Format(LM.Get("settle_tip_port"), WarPointRules.PortPoints));
            if (points.forts > 0)
                lines.Add(string.Format(LM.Get("settle_tip_forts"), points.forts, WarPointRules.FortPoints, N(points.forts * WarPointRules.FortPoints)));
            if (points.roads > 0)
                lines.Add(string.Format(LM.Get("settle_tip_roads"), points.roads, WarPointRules.RoadPoints, N(points.roads * WarPointRules.RoadPoints)));
            foreach ((string id, int grade, int value, bool cooling) in points.minerals)
                lines.Add(string.Format(LM.Get(cooling ? "settle_tip_mineral_spent" : "settle_tip_mineral"), WarCatalog.ResourceName(id), grade, N(value)));
            int minerals = (int)Math.Round(quote.minerals);
            if (points.minerals.Count > 0 && minerals != points.mineralTotal)
                lines.Add(string.Format(LM.Get("settle_tip_mineral_buyer"), buyer.GetKingdomName(), N(points.mineralTotal), N(minerals),
                    Times(WarPointRules.MineralLacking), Times(WarPointRules.MineralUnminable)));
            lines.Add(string.Format(LM.Get("settle_tip_subtotal"), N(quote.land + minerals)));
            if (!quote.Reachable) lines.Add(LM.Get("settle_reason_unreachable"));
            else if (quote.overseas) lines.Add(string.Format(LM.Get("settle_tip_overseas"), Times(quote.distance)));
            else if (quote.hops == 0) lines.Add(string.Format(LM.Get("settle_tip_adjacent"), Times(quote.distance)));
            else if (quote.hops > 0 && quote.hops <= WarPointRules.MaxHops)
                lines.Add(string.Format(LM.Get("settle_tip_hops"), quote.hops, Times(quote.distance)));
            else lines.Add(string.Format(LM.Get("settle_tip_far"), Times(quote.distance)));
            if (quote.deJure) lines.Add(string.Format(LM.Get("settle_tip_dejure"), buyer.GetKingdomName(), Times(quote.ownership)));
            else if (quote.ownHeld >= WarPointRules.HeldShare)
                lines.Add(string.Format(LM.Get("settle_tip_held"), buyer.GetKingdomName(), Percent(quote.ownHeld), Times(quote.ownership)));
            else if (quote.allyHeld >= WarPointRules.HeldShare)
                lines.Add(string.Format(LM.Get("settle_tip_ally_held"), Percent(quote.allyHeld), Times(quote.ownership)));
            int nation = WarSettlement.Nation(loser, buyer, city, kind);
            if (nation > 0) lines.Add(string.Format(LM.Get("settle_tip_nation"), N(nation)));
            int price = quote.price + nation;
            if (kind == PeaceTermKind.Lease)
            {
                lines.Add(string.Format(LM.Get("settle_tip_lease"), Times(PeaceTermRules.LeaseShare)));
                price = Math.Max(1, (int)Math.Round(price * PeaceTermRules.LeaseShare));
            }
            if (quote.Reachable) lines.Add(string.Format(LM.Get("settle_tip_total"), N(price)));
            return string.Join("\n", lines);
        }

        // ───────── 点数价目 ─────────
        private void DrawPrices(AutoVertLayoutGroup page)
        {
            War war = _war;
            page.AddPageHeader(PageWidth, LM.Get("war_page_prices"), LM.Get("settle_prices_chip"));
            page.AddEmptyCard(PageWidth, LM.Get("settle_prices_title"), LM.Get("settle_prices_hint"));
            // 仗还在打：眼下各家战功与两边失点
            if (!war.hasEnded() && WarSettlement.Applies(war)) DrawLiveMerit(page, war);

            var first = page.BeginColumns(PageWidth);
            var land = first.BeginColumnCard(ColumnWidth, LM.Get("settle_price_land"), WideKit.Gold, LM.Get("settle_price_unit"));
            int row = 0;
            land.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_zone"), N(WarPointRules.ZonePoints));
            land.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_household"), N(WarPointRules.HouseholdPoints));
            land.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_industry"), N(WarPointRules.IndustryPerLevel));
            land.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_port"), N(WarPointRules.PortPoints));
            land.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_fort"), N(WarPointRules.FortPoints));
            land.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_road"), N(WarPointRules.RoadPoints));

            var mineral = first.BeginColumnCard(ColumnWidth, LM.Get("settle_price_mineral"), WideKit.Cyan,
                string.Format(LM.Get("settle_price_per_grade"), WarPointRules.MineralPerGrade));
            row = 0;
            // 同一档的矿并成一行(档见 WarObjective.Value)
            foreach (IGrouping<int, string> grade in PricedMinerals.GroupBy(WarObjective.Value).OrderByDescending(group => group.Key))
                mineral.AddValueRow(ColumnWidth, row++, string.Join(LM.Get("list_separator"), grade.Select(MineralResourceSystem.NameOf)),
                    N(grade.Key * WarPointRules.MineralPerGrade), WideKit.Value, null, (ColumnWidth - 20f) * 0.66f);
            mineral.AddValueRow(ColumnWidth, row++, LM.Get("settle_grade_other"), N(WarObjective.Value("") * WarPointRules.MineralPerGrade),
                WideKit.Value, null, (ColumnWidth - 20f) * 0.66f);
            mineral.AddValueRow(ColumnWidth, row++, LM.Get("war_resource_pasture"), N(WarPointRules.PastureGrade * WarPointRules.MineralPerGrade),
                WideKit.Value, null, (ColumnWidth - 20f) * 0.66f);
            mineral.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_depleted"), Times(WarPointRules.MineralDepleted), WideKit.Orange);
            mineral.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_lacking"), Times(WarPointRules.MineralLacking), WideKit.Red);
            mineral.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_unminable"), Times(WarPointRules.MineralUnminable), WideKit.Green);
            mineral.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_tribute"), Percent(WarPointRules.TributeShare), WideKit.Soft);

            var second = page.BeginColumns(PageWidth);
            var reach = second.BeginColumnCard(ColumnWidth, LM.Get("settle_price_reach"), WarDisplay.AttackText, LM.Get("settle_price_factor"));
            row = 0;
            for (int hops = 0; hops < WarPointRules.HopFactors.Length; hops++)
                reach.AddValueRow(ColumnWidth, row++, hops == 0 ? LM.Get("settle_price_adjacent")
                    : string.Format(LM.Get(hops == WarPointRules.HopFactors.Length - 1 ? "settle_price_hops_more" : "settle_price_hops"), hops),
                    Times(WarPointRules.HopFactors[hops]));
            reach.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_overseas"), Times(WarPointRules.OverseasFactor));
            reach.AddValueRow(ColumnWidth, row++, string.Format(LM.Get("settle_price_too_far"), WarPointRules.MaxHops),
                LM.Get("settle_price_no"), WideKit.Red, null, (ColumnWidth - 20f) * 0.66f);
            reach.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_dejure"), Times(WarPointRules.DeJureFactor), WideKit.Green);
            reach.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_held"), Times(WarPointRules.HeldFactor), WideKit.Green);
            reach.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_ally_held"), Times(WarPointRules.AllyHeldFactor), WideKit.Red);
            reach.AddParagraph(ColumnWidth, LM.Get("settle_price_reach_note"), 6, WideKit.Muted);

            var terms = second.BeginColumnCard(ColumnWidth, LM.Get("settle_price_terms"), WideKit.Green, LM.Get("settle_price_of_realm"));
            row = 0;
            terms.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_vassal"), Percent(PeaceTermRules.VassalShare));
            terms.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_protectorate"), Percent(PeaceTermRules.ProtectorateShare));
            terms.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_install"), Percent(PeaceTermRules.InstallShare));
            terms.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_convert"), Percent(PeaceTermRules.ConvertShare));
            terms.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_trade"), Percent(PeaceTermRules.TradeShare));
            terms.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_lease"), Times(PeaceTermRules.LeaseShare), WideKit.Soft);
            terms.AddValueRow(ColumnWidth, row++, LM.Get("settle_price_money"),
                string.Format(LM.Get("settle_price_money_value"), PeaceTermRules.MoneyYearsPerHousehold), WideKit.Soft, null, (ColumnWidth - 20f) * 0.34f);
            terms.AddParagraph(ColumnWidth, LM.Get("settle_price_terms_note"), 6, WideKit.Muted);

            var merit = page.BeginCard(PageWidth, LM.Get("settle_price_merit"), WideKit.Gold);
            row = 0;
            float labelWidth = (PageWidth - 20f) * 0.3f;
            merit.AddValueRow(PageWidth, row++, LM.Get("settle_merit_occupation"), LM.Get("settle_merit_occupation_value"), WideKit.Soft, null, labelWidth);
            merit.AddValueRow(PageWidth, row++, LM.Get("settle_merit_cities"),
                string.Format(LM.Get("settle_merit_cities_value"), Times(1d + WarPointRules.TakenCityBonus)), WideKit.Soft, null, labelWidth);
            merit.AddValueRow(PageWidth, row++, LM.Get("settle_merit_kills"),
                string.Format(LM.Get("settle_merit_kills_value"), WarPointRules.KillPointsPerThousand), WideKit.Soft, null, labelWidth);
            merit.AddValueRow(PageWidth, row++, LM.Get("settle_merit_battles"),
                string.Format(LM.Get("settle_merit_battles_value"), WarPointRules.BattlePoints), WideKit.Soft, null, labelWidth);
            merit.AddValueRow(PageWidth, row++, LM.Get("settle_merit_defeat"),
                string.Format(LM.Get("settle_merit_defeat_value"), Percent(WarPointRules.DefeatShare)), WideKit.Red, null, labelWidth);
            merit.AddValueRow(PageWidth, row++, LM.Get("settle_merit_months"),
                string.Format(LM.Get("settle_merit_months_value"), WarSettlement.RulingMonth, WarSettlement.EffectMonth), WideKit.Cyan, null, labelWidth);
        }

        private static void DrawLiveMerit(AutoVertLayoutGroup page, War war)
        {
            WarMerit.Sheet sheet = WarMerit.Of(war);
            var card = page.BeginCard(PageWidth, LM.Get("settle_live_title"), WideKit.Orange,
                string.Format(LM.Get("settle_live_header"), Percent(sheet.attackerShare), Percent(sheet.defenderShare)));
            const float nameWidth = 96f;
            card.AddTableRow(PageWidth, -1, null, LM.Get("settle_live_name"), nameWidth, (LM.Get("settle_live_occupation"), null),
                (LM.Get("settle_live_cities"), null), (LM.Get("settle_live_kills"), null), (LM.Get("settle_live_battles"), null),
                (LM.Get("settle_live_total"), null));
            int row = 0;
            foreach ((Kingdom kingdom, bool attack) in WarDisplay.Side(war, true).Select(kingdom => (kingdom, true))
                         .Concat(WarDisplay.Side(war, false).Select(kingdom => (kingdom, false)))
                         .Where(pair => pair.kingdom?.data != null).OrderByDescending(pair => sheet.Of(pair.kingdom).Total).Take(MaxParties))
            {
                WarMerit.Entry entry = sheet.Of(kingdom);
                card.AddTableRow(PageWidth, row++, KingdomFlagSystem.BadgeIcon(kingdom), kingdom.GetKingdomName(), nameWidth,
                    (N(entry.occupation), WideKit.Soft), (N(entry.cities), WideKit.Soft), (N(entry.kills), WideKit.Soft),
                    (N(entry.battles), WideKit.Soft), (N(entry.Total), attack ? WarDisplay.AttackText : WarDisplay.DefendText));
            }
            card.AddBarRow(PageWidth, 0, string.Format(LM.Get("settle_live_lost"), war.main_attacker?.GetKingdomName() ?? "—"),
                (float)sheet.attackerShare, Percent(sheet.attackerShare), sheet.attackerShare >= WarPointRules.DefeatShare ? WideKit.Red : WideKit.Soft,
                WarDisplay.DefendBar, WarDisplay.AttackBar, null, 110f, 120f);
            card.AddBarRow(PageWidth, 1, string.Format(LM.Get("settle_live_lost"), war.main_defender?.GetKingdomName() ?? "—"),
                (float)sheet.defenderShare, Percent(sheet.defenderShare), sheet.defenderShare >= WarPointRules.DefeatShare ? WideKit.Red : WideKit.Soft,
                WarDisplay.AttackBar, WarDisplay.DefendBar, null, 110f, 120f);
        }
    }
}
