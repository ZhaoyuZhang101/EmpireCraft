using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 战争窗口的「结算」「战功」两页(规则见 WarSettlement、WarPointRules)：
//   · 结算：页首三步(报所求、裁定、和约生效)；左边战胜各国，点一家看它的所求与还能求什么，图上点城也能报、撤；
//     右下是裁定记录与照战功自动分、清空、进下一步、立即生效；
//   · 战功：仗还在打时列各家眼下的战功与两边失地，战功怎么记；另一签是点数价目(城价、矿藏、远近与归属、条款)，
//     数字都取自 WarPointRules / PeaceTermRules，改规则这里跟着变
public partial class WarInfoWindow
{
    private const int MaxSettleCities = 60;

    // 结算页：看的是哪一家(-1 = 主战胜国)、按哪类筛
    private long _settleBuyer = -1L;
    private int _settleFilter;
    // 战功页：0 战功、1 价目
    private int _priceTab;

    private static readonly string[] PricedMinerals = { "uranium", "oil", "rare_earth", "gold", "silver", "saltpeter", "aluminium", "coal", "sulfur", "copper" };

    private static string Percent(double share) => Mathf.RoundToInt((float)(share * 100d)) + "%";
    private static string Times(double factor) => "×" + factor.ToString("0.##");

    // ───────── 结算 ─────────
    private void DrawSettlement(Pane page)
    {
        War war = _war;
        WarSettlementData data = WarSettlement.Find(war);
        Kingdom loser = data != null ? WarSettlement.Loser(data) : null;
        if (data == null || loser?.data == null)
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get("war_page_settlement"), "ding").Empty("ding", LM.Get(war.hasEnded() ? "settle_closed_hint" : "settle_pending_hint"));
            return;
        }
        int merit = data.victors.Sum(victor => victor.merit), spent = data.claims.Sum(claim => claim.price);
        int left = data.victors.Sum(victor => Math.Max(0, WarSettlement.Left(data, victor.kingdom_id)));
        float top = Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("ingots", N(merit), ShellColors.Gold, LM.Get("settle_kpi_merit") + "\n" + Format("settle_tip_merit", WarPointRules.TakenCityBonus + 1d, WarPointRules.KillPointsPerThousand, WarPointRules.BattlePoints)),
            ("title", N(data.loser_realm), DefendInk, LM.Get("settle_kpi_realm") + "\n" + Format("settle_tip_realm", NameOf(loser), Percent(data.lost_share), Percent(WarPointRules.DefeatShare)) + "\n" +
                LM.Get(data.deep ? "settle_tip_deep" : "settle_tip_shallow")),
            ("edict", N(spent), ShellColors.Green, LM.Get("settle_kpi_claimed") + "\n" + WarSettlement.Describe(data)),
            ("money_bag", N(left), ShellColors.Orange, LM.Get("settle_kpi_left") + "\n" + Format("settle_tip_left", MoneyDisplay.Format(WarSettlement.LeftoverMoney(data)))));
        string[] steps = { "settle_step_claim", "settle_step_rule", "settle_step_effect" };
        for (int i = 0; i < steps.Length; i++) Chip(page, i * 128f, 0f, 122f, LM.Get(steps[i]), Math.Min(1, data.stage) == i, null, LM.Get("settle_step_tip_" + i));

        SettlementVictor chosen = WarSettlement.Victor(data, _settleBuyer) ?? WarSettlement.Victor(data, data.lead_id) ?? data.victors.FirstOrDefault();
        Kingdom buyer = chosen != null ? World.world.kingdoms.get(chosen.kingdom_id) : null;
        if (!Living(buyer)) buyer = null;
        const float tall = 372f, victors = 280f;
        float half = (page.W - victors - 2f * Gap) / 2f;
        DrawVictors(page.Card(0f, top, victors, tall, LM.Get("settle_card_victors"), "crown", data.victors.Count.ToString()), data, loser, chosen);
        DrawClaims(page.Card(victors + Gap, top, half, tall, Format("settle_card_claims", NameOf(buyer)), "swords", null, true), data, loser, chosen, buyer);
        DrawSettlePicker(page, victors + half + 2f * Gap, top, half, tall, data, loser, chosen, buyer);

        float y = top + tall + Gap, x = Left + Gap, width = page.W - x;
        DrawSpoils(page.Card(0f, y, Left, page.H - y, LM.Get("war_card_pick"), "title", LM.Get("war_pick_hint")), war, data, loser, chosen, buyer);
        Pane card = page.Card(x, y, width, page.H - y, LM.Get("settle_card_rulings"), "sentencing", Format("settle_header_month", Math.Min(3, WarSettlement.Months(data) + 1)));
        const float foot = 78f;
        if (data.rulings.Count == 0) card.Text(LM.Get("war_no_rulings"), 0f, 0f, card.W, card.H - foot, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else
        {
            List<float> heights = data.rulings.Select(ruling => PixelLabel.HeightOf(ruling, 14f, card.W - 8f) + 8f).ToList();
            Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H - foot, heights.Sum(), "settle_rulings");
            float at = 0f;
            for (int i = 0; i < data.rulings.Count; i++)
            {
                list.Text(data.rulings[i], 0f, at, card.W - 8f, heights[i], ShellColors.Text, 14f, wrap: true);
                at += heights[i];
            }
        }
        bool any = chosen != null && data.claims.Any(claim => claim.buyer_id == chosen.kingdom_id);
        float button = (card.W - 8f) / 2f, low = card.H - foot + 6f;
        card.Button(LM.Get("settle_btn_auto"), 0f, low, button, 33f, () => Set(() => WarSettlement.AutoAssign(data)), true, data.stage == 0, size: 15f);
        card.Button(LM.Get("settle_btn_clear"), button + 8f, low, button, 33f, () => Set(() => WarSettlement.Clear(data, chosen.kingdom_id)), true, any, size: 15f);
        card.Button(LM.Get(data.stage == 0 ? "settle_btn_rule" : "settle_btn_effect"), 0f, low + 39f, button, 33f, () =>
        {
            WarSettlement.Advance(data);
            AfterSettle();
        }, size: 15f);
        card.Button(LM.Get("settle_btn_now"), button + 8f, low + 39f, button, 33f, () =>
        {
            WarSettlement.ApplyNow(data);
            AfterSettle();
        }, size: 15f);
    }

    // 生效了(结算已收)就去战报看和约那一条，否则留在这页
    private void AfterSettle()
    {
        if (WarSettlement.Find(_war) != null) Refresh();
        else Go(Page.Chronicle);
    }

    private void DrawVictors(Pane card, WarSettlementData data, Kingdom loser, SettlementVictor chosen)
    {
        const float step = 60f, foot = 48f;
        List<SettlementVictor> victors = data.victors.Where(victor => World.world.kingdoms.get(victor.kingdom_id)?.data != null).ToList();
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H - foot, victors.Count * step, "settle_victors");
        for (int i = 0; i < victors.Count; i++)
        {
            SettlementVictor victor = victors[i];
            Kingdom kingdom = World.world.kingdoms.get(victor.kingdom_id);
            int left = WarSettlement.Left(data, victor.kingdom_id);
            Pane row = list.Cell(0f, i * step, list.W, step - 5f, victor == chosen);
            row.Flag(kingdom, 7f, 10f, 48f);
            row.Text(kingdom.GetKingdomName(), 64f, 4f, list.W - 150f, 26f, victor.kingdom_id == data.lead_id ? ShellColors.Gold : ShellColors.Text);
            row.Text(N(victor.merit), list.W - 84f, 4f, 76f, 26f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            row.Bar(64f, 36f, list.W - 72f, 8f, (victor.merit > 0 ? Mathf.Clamp01((victor.merit - left) / (float)victor.merit) : 0f, left < 0 ? ShellColors.Red : ShellColors.Green));
            row.Hit(0f, 0f, list.W, step - 5f, () => Set(() => _settleBuyer = victor.kingdom_id), kingdom.GetKingdomName() + (victor.kingdom_id == data.lead_id ? " " + LM.Get("settle_tag_lead") : ""),
                Format("settle_tip_victor", N(victor.merit), N(victor.occupation), N(victor.cities), N(victor.kills), N(victor.battles), N(victor.merit - left)));
        }
        Pane lost = card.Cell(0f, card.H - foot + 6f, card.W, foot - 6f);
        lost.Flag(loser, 7f, 6f, 42f);
        lost.Text(Format("settle_loser_row", NameOf(loser)), 58f, 0f, card.W - 130f, foot - 6f, ShellColors.Muted, 15f);
        lost.Text(Percent(data.lost_share), card.W - 70f, 0f, 62f, foot - 6f, data.deep ? ShellColors.Red : ShellColors.Text, 16f, TextAnchor.MiddleRight);
        lost.Hit(0f, 0f, card.W, foot - 6f, () => OpenKingdom(loser), NameOf(loser), Format(data.deep ? "settle_header_deep" : "settle_header_shallow", NameOf(loser)));
    }

    private void DrawClaims(Pane card, WarSettlementData data, Kingdom loser, SettlementVictor chosen, Kingdom buyer)
    {
        if (chosen == null || buyer == null)
        {
            card.Empty("edict", LM.Get("settle_pick_none"));
            return;
        }
        List<SettlementClaim> claims = data.claims.Where(claim => claim.buyer_id == chosen.kingdom_id).ToList();
        if (claims.Count == 0) card.Empty("edict", Format("settle_claims_none", NameOf(buyer)));
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H - 34f, claims.Count * 45f, "settle_claims");
        for (int i = 0; i < claims.Count; i++)
        {
            SettlementClaim claim = claims[i];
            (string label, string tag, string tagHex) = WarSettlement.Label(data, claim);
            string note = string.IsNullOrEmpty(tag) ? "" : tag.ColorString(tagHex ?? WideKit.Muted);
            if (claim.added) note += " " + LM.Get("peace_tag_new").ColorString(WideKit.Orange);
            DrawTerm(list, i * 45f, TermIcon((PeaceTermKind)claim.kind), label, note, N(claim.price), true, () => Set(() => WarSettlement.Remove(data, claim)), ClaimTip(data, loser, buyer, claim));
        }
        int spent = WarSettlement.Spent(data.claims, chosen.kingdom_id);
        card.Meter(0f, card.H - 28f, card.W, "ingots", "", chosen.merit > 0 ? Mathf.Clamp01(spent / (float)chosen.merit) : 0f, spent > chosen.merit ? ShellColors.Red : ShellColors.Gold,
            N(spent) + " / " + N(chosen.merit), 0f, 120f, LM.Get("settle_spent"));
    }

    // 还能求什么：按类列，标点数；够不着、战功不够的灰着写缘由；已报的点了撤下
    private void DrawSettlePicker(Pane page, float x, float y, float width, float height, WarSettlementData data, Kingdom loser, SettlementVictor chosen, Kingdom buyer)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("war_card_terms"), "edict");
        if (chosen == null || buyer == null)
        {
            card.Empty("edict", LM.Get("settle_pick_none"));
            return;
        }
        string[] filters = { "peace_cat_all", "peace_cat_city", "peace_cat_money", "peace_cat_realm", "war_cat_other" };
        float chip = (card.W - 16f) / 5f;
        for (int i = 0; i < filters.Length; i++)
        {
            int filter = i;
            Chip(card, i * (chip + 4f), 0f, chip, LM.Get(filters[i]), _settleFilter == i, () => Set(() => _settleFilter = filter));
        }
        int left = WarSettlement.Left(data, chosen.kingdom_id), cities = 0;
        var options = new List<(SettlementClaim claim, string reason)>();
        foreach ((SettlementClaim claim, string reason) in WarSettlement.Options(data, buyer))
        {
            int category = PeaceTable.Category(new PeaceTerm { kind = (PeaceTermKind)claim.kind });
            if (_settleFilter != 0 && category != _settleFilter || category == 1 && ++cities > MaxSettleCities) continue;
            options.Add((claim, reason));
        }
        if (options.Count == 0) card.Text(LM.Get("settle_pick_none"), 0f, 120f, card.W, 40f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        Pane list = card.Scroll(0f, 36f, card.W + 6f, card.H - 36f, options.Count * 36f, "settle_pick:" + _settleFilter);
        for (int i = 0; i < options.Count; i++)
        {
            (SettlementClaim claim, string reason) = options[i];
            (string label, string tag, string tagHex) = WarSettlement.Label(data, claim);
            SettlementClaim held = WarSettlement.Claimed(data, buyer.id, claim);
            bool shortOf = reason == null && held == null && claim.price > left;
            string note = string.IsNullOrEmpty(tag) ? "" : tag.ColorString(tagHex ?? WideKit.Muted);
            string tip = reason != null ? LM.Get(reason) : ClaimTip(data, loser, buyer, claim);
            if (shortOf) tip = Format("settle_short", N(claim.price)) + "\n" + tip;
            // 这座城别家也求了：裁定时战功高者得
            if (reason == null && WarSettlement.IsCity(claim) && WarSettlement.Contender(data, claim.city_id, buyer.id) is SettlementVictor rival)
            {
                string hex = rival.merit >= chosen.merit ? WideKit.Red : WideKit.Orange;
                note = LM.Get("war_contested").ColorString(hex);
                tip = Format("settle_tag_contested", NameOf(World.world.kingdoms.get(rival.kingdom_id)), N(rival.merit)).ColorString(hex) + "\n" + tip;
            }
            Option(list, i * 36f, TermIcon((PeaceTermKind)claim.kind), label, note, reason != null ? LM.Get(reason) : N((held ?? claim).price), held != null, reason == null && !shortOf,
                () => Set(() => ToggleClaim(data, buyer, claim)), tip);
        }
    }

    private static void ToggleClaim(WarSettlementData data, Kingdom buyer, SettlementClaim claim)
    {
        SettlementClaim held = WarSettlement.Claimed(data, buyer.id, claim);
        if (held != null) WarSettlement.Remove(data, held);
        else WarSettlement.Add(data, buyer, claim);
    }

    // 战果图：战败国各城，谁求了就打谁的颜色斜纹；点城报上、撤下
    private void DrawSpoils(Pane card, War war, WarSettlementData data, Kingdom loser, SettlementVictor chosen, Kingdom buyer)
    {
        var owners = new Dictionary<long, Kingdom>();
        foreach (SettlementClaim claim in data.claims.Where(WarSettlement.IsCity))
            if (World.world.kingdoms.get(claim.buyer_id) is Kingdom kingdom && (!owners.ContainsKey(claim.city_id) || kingdom == buyer)) owners[claim.city_id] = kingdom;
        var victors = new HashSet<Kingdom>(data.victors.Select(victor => World.world.kingdoms.get(victor.kingdom_id)).Where(Living));
        var marks = new List<WarMap.Mark>();
        foreach (long id in owners.Keys)
        {
            City city = World.world.cities.get(id);
            if (city?.data == null || !WarMap.TryTile(city, out Vector2 at)) continue;
            marks.Add(new WarMap.Mark { Tile = at, Picture = KingdomFlagSystem.FlagPicture(owners[id]), Text = city.GetCityName() + " → " + NameOf(owners[id]), Action = () => Pick(city) });
        }
        void Pick(City city)
        {
            if (buyer == null || chosen == null || city?.data == null) return;
            (SettlementClaim claim, string reason) = WarSettlement.Options(data, buyer).Where(option => WarSettlement.IsCity(option.Item1) && option.Item1.city_id == city.id)
                .OrderByDescending(option => WarSettlement.Claimed(data, buyer.id, option.Item1) != null).FirstOrDefault();
            if (claim == null) return;
            bool held = WarSettlement.Claimed(data, buyer.id, claim) != null;
            if (!held && (reason != null || claim.price > WarSettlement.Left(data, chosen.kingdom_id)))
            {
                WorldTip.showNow(reason != null ? LM.Get(reason) : Format("settle_short", N(claim.price)), false, "top", 3f);
                return;
            }
            ToggleClaim(data, buyer, claim);
            Refresh();
        }
        WarMap.Draw(card, 0f, 0f, card.W, card.H, "war:spoils:" + war.data.id, new WarMap.Look
        {
            Focus = new[] { loser, buyer }.Where(Living).ToList(),
            Tone = kingdom => kingdom == loser ? DefendTone : kingdom == buyer ? AttackTone : victors.Contains(kingdom) ? RealmMiniMap.Mix(AttackTone, RealmMiniMap.QuietColor, 0.4f) : (Color32?)null,
            Stripe = city => owners.TryGetValue(city.id, out Kingdom owner) ? owner == buyer ? GoalTone : ShellArt.Nation(owner) : (Color32?)null,
            Flags = new[] { loser, buyer }.Where(Living).ToList(), Marks = marks,
            Tell = (kingdom, city) => (city != null ? city.GetCityName() + "  " : "") + NameOf(kingdom), PickCity = Pick
        });
    }

    // 一项所求的价是怎么来的：城按地、户、生计、港口、关城、官道、矿藏逐项列，再乘远近与归属
    private static string ClaimTip(WarSettlementData data, Kingdom loser, Kingdom buyer, SettlementClaim claim)
    {
        var kind = (PeaceTermKind)claim.kind;
        if (WarSettlement.IsCity(claim))
        {
            City city = World.world.cities.get(claim.city_id);
            return city?.data != null ? CityTip(data, loser, buyer, city, kind) : "";
        }
        if (kind == PeaceTermKind.Tribute) return Format("settle_tip_tribute", Percent(WarPointRules.TributeShare), WarPointRules.TributeFloor);
        if (kind == PeaceTermKind.Indemnity) return Format("settle_tip_indemnity", PeaceTermRules.MoneyYearsPerHousehold);
        double share = kind switch
        {
            PeaceTermKind.Vassal => PeaceTermRules.VassalShare,
            PeaceTermKind.Protectorate => PeaceTermRules.ProtectorateShare,
            PeaceTermKind.Install => PeaceTermRules.InstallShare,
            PeaceTermKind.Convert => PeaceTermRules.ConvertShare,
            _ => PeaceTermRules.TradeShare
        };
        return Format("settle_tip_share", NameOf(loser), N(PeaceTermRules.RealmValue(loser)), Percent(share));
    }

    private static string CityTip(WarSettlementData data, Kingdom loser, Kingdom buyer, City city, PeaceTermKind kind)
    {
        WarPointRules.CityPoints points = WarPointRules.Of(city);
        if (points == null) return "";
        WarPointRules.Quote quote = WarSettlement.Quote(data, buyer, city);
        var lines = new List<string>
        {
            Format("settle_tip_zones", points.zones, WarPointRules.ZonePoints, N(points.zones * WarPointRules.ZonePoints)),
            Format("settle_tip_households", N(points.households), WarPointRules.HouseholdPoints, N(points.households * WarPointRules.HouseholdPoints))
        };
        if (points.industry > 0) lines.Add(Format("settle_tip_industry", points.industry, WarPointRules.IndustryPerLevel, N(points.industry * WarPointRules.IndustryPerLevel)));
        if (points.port) lines.Add(Format("settle_tip_port", WarPointRules.PortPoints));
        if (points.forts > 0) lines.Add(Format("settle_tip_forts", points.forts, WarPointRules.FortPoints, N(points.forts * WarPointRules.FortPoints)));
        if (points.roads > 0) lines.Add(Format("settle_tip_roads", points.roads, WarPointRules.RoadPoints, N(points.roads * WarPointRules.RoadPoints)));
        foreach ((string id, int grade, int value, bool cooling) in points.minerals)
            lines.Add(Format(cooling ? "settle_tip_mineral_spent" : "settle_tip_mineral", WarCatalog.ResourceName(id), grade, N(value)));
        int minerals = (int)Math.Round(quote.minerals);
        if (points.minerals.Count > 0 && minerals != points.mineralTotal)
            lines.Add(Format("settle_tip_mineral_buyer", NameOf(buyer), N(points.mineralTotal), N(minerals), Times(WarPointRules.MineralLacking), Times(WarPointRules.MineralUnminable)));
        lines.Add(Format("settle_tip_subtotal", N(quote.land + minerals)));
        if (!quote.Reachable) lines.Add(LM.Get("settle_reason_unreachable"));
        else if (quote.overseas) lines.Add(Format("settle_tip_overseas", Times(quote.distance)));
        else if (quote.hops == 0) lines.Add(Format("settle_tip_adjacent", Times(quote.distance)));
        else if (quote.hops > 0 && quote.hops <= WarPointRules.MaxHops) lines.Add(Format("settle_tip_hops", quote.hops, Times(quote.distance)));
        else lines.Add(Format("settle_tip_far", Times(quote.distance)));
        if (quote.deJure) lines.Add(Format("settle_tip_dejure", NameOf(buyer), Times(quote.ownership)));
        else if (quote.ownHeld >= WarPointRules.HeldShare) lines.Add(Format("settle_tip_held", NameOf(buyer), Percent(quote.ownHeld), Times(quote.ownership)));
        else if (quote.allyHeld >= WarPointRules.HeldShare) lines.Add(Format("settle_tip_ally_held", Percent(quote.allyHeld), Times(quote.ownership)));
        int nation = WarSettlement.Nation(loser, buyer, city, kind);
        if (nation > 0) lines.Add(Format("settle_tip_nation", N(nation)));
        int price = quote.price + nation;
        if (kind == PeaceTermKind.Lease)
        {
            lines.Add(Format("settle_tip_lease", Times(PeaceTermRules.LeaseShare)));
            price = Math.Max(1, (int)Math.Round(price * PeaceTermRules.LeaseShare));
        }
        if (quote.Reachable) lines.Add(Format("settle_tip_total", N(price)));
        return string.Join("\n", lines);
    }

    // ───────── 战功 ─────────
    private void DrawPrices(Pane page)
    {
        War war = _war;
        bool live = !war.hasEnded() && WarSettlement.Applies(war);
        WarMerit.Sheet sheet = live ? WarMerit.Of(war) : null;
        (string, bool, UnityAction)[] tabs =
        {
            (LM.Get("war_rail_merit"), _priceTab == 0, () => Set(() => _priceTab = 0)), (LM.Get("war_page_prices"), _priceTab == 1, () => Set(() => _priceTab = 1))
        };
        float top = sheet == null ? Head(page, tabs, ("ingots", LM.Get("settle_prices_chip"), ShellColors.Muted, LM.Get("settle_prices_hint")))
            : Head(page, tabs, ("title", Percent(sheet.attackerShare) + " / " + Percent(sheet.defenderShare), ShellColors.Orange,
                Format("settle_live_header", Percent(sheet.attackerShare), Percent(sheet.defenderShare)) + "\n" + Format("settle_merit_defeat_value", Percent(WarPointRules.DefeatShare))));
        if (_priceTab == 1)
        {
            DrawPriceList(page, top);
            return;
        }
        const float rules = 6f * 32f + 54f;
        float tall = page.H - top - rules - Gap;
        Pane card = page.Card(0f, top, page.W, tall, LM.Get("settle_live_title"), "ingots");
        if (sheet == null) card.Empty("ingots", LM.Get(war.hasEnded() ? "settle_closed_hint" : "war_no_merit"));
        else DrawLiveMerit(card, war, sheet);

        Pane note = page.Card(0f, top + tall + Gap, page.W, rules, LM.Get("settle_price_merit"), "book");
        (string icon, string label, string value, Color32 color)[] lines =
        {
            ("flag", "settle_merit_occupation", LM.Get("settle_merit_occupation_value"), ShellColors.Text),
            ("city", "settle_merit_cities", Format("settle_merit_cities_value", Times(1d + WarPointRules.TakenCityBonus)), ShellColors.Text),
            ("axe", "settle_merit_kills", Format("settle_merit_kills_value", WarPointRules.KillPointsPerThousand), ShellColors.Text),
            ("swords", "settle_merit_battles", Format("settle_merit_battles_value", WarPointRules.BattlePoints), ShellColors.Text),
            ("whiteflag", "settle_merit_defeat", Format("settle_merit_defeat_value", Percent(WarPointRules.DefeatShare)), ShellColors.Red),
            ("calendar", "settle_merit_months", Format("settle_merit_months_value", WarSettlement.RulingMonth, WarSettlement.EffectMonth), ShellColors.Cyan)
        };
        for (int i = 0; i < lines.Length; i++) note.Line(0f, i * 32f, note.W, lines[i].icon, LM.Get(lines[i].label), lines[i].value, lines[i].color, lines[i].value);
    }

    // 各家眼下的战功：旗、名、占地破城歼敌会战四段叠一条、合计；底下两边失地
    private static void DrawLiveMerit(Pane card, War war, WarMerit.Sheet sheet)
    {
        (string key, Color32 color)[] kinds =
        {
            ("settle_live_occupation", ShellColors.Gold), ("settle_live_cities", ShellColors.Cyan), ("settle_live_kills", ShellColors.Red), ("settle_live_battles", ShellColors.Purple)
        };
        float at = 0f;
        foreach ((string key, Color32 color) in kinds)
        {
            card.Fill(at, 8f, 12f, 12f, color);
            card.Text(LM.Get(key), at + 18f, 0f, 80f, 28f, ShellColors.Muted, 14f);
            at += 34f + Pane.TextWidth(LM.Get(key), 14f);
        }
        var rows = WarDisplay.Side(war, true).Select(kingdom => (kingdom, attack: true)).Concat(WarDisplay.Side(war, false).Select(kingdom => (kingdom, attack: false)))
            .OrderByDescending(pair => sheet.Of(pair.kingdom).Total).ToList();
        float most = Mathf.Max(1f, rows.Count == 0 ? 1f : rows.Max(pair => sheet.Of(pair.kingdom).Total));
        const float foot = 68f;
        Pane list = card.Scroll(0f, 32f, card.W + 6f, card.H - 32f - foot, rows.Count * 42f, "war_merit");
        for (int i = 0; i < rows.Count; i++)
        {
            (Kingdom kingdom, bool attack) = rows[i];
            WarMerit.Entry entry = sheet.Of(kingdom);
            Pane row = list.Cell(0f, i * 42f, list.W, 38f);
            row.Flag(kingdom, 6f, 4f, 42f);
            row.Text(kingdom.GetKingdomName(), 58f, 0f, 160f, 38f, attack ? AttackInk : DefendInk);
            row.Bar(224f, 13f, list.W - 224f - 96f, 12f, (entry.occupation / most, kinds[0].color), (entry.cities / most, kinds[1].color), (entry.kills / most, kinds[2].color), (entry.battles / most, kinds[3].color));
            row.Text(N(entry.Total), list.W - 90f, 0f, 82f, 38f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, list.W, 38f, () => OpenKingdom(kingdom), kingdom.GetKingdomFullName(), string.Join("\n", LM.Get(kinds[0].key) + " " + N(entry.occupation),
                LM.Get(kinds[1].key) + " " + N(entry.cities), LM.Get(kinds[2].key) + " " + N(entry.kills), LM.Get(kinds[3].key) + " " + N(entry.battles)));
        }
        void Lost(float y, Kingdom kingdom, double share, Color32 color) => card.Meter(0f, y, card.W, "title", Format("settle_live_lost", NameOf(kingdom)), Mathf.Clamp01((float)share), color, Percent(share),
            180f, 60f, Format("settle_merit_defeat_value", Percent(WarPointRules.DefeatShare)));
        Lost(card.H - 60f, war.main_attacker, sheet.attackerShare, AttackTone);
        Lost(card.H - 30f, war.main_defender, sheet.defenderShare, DefendTone);
    }

    private static void DrawPriceList(Pane page, float top)
    {
        float half = (page.W - Gap) / 2f, tall = (page.H - top - Gap) / 2f;
        void List(int index, string icon, string key, string right, string note, List<(string label, string value, Color32 color)> rows)
        {
            float x = index % 2 * (half + Gap), y = top + index / 2 * (tall + Gap);
            Pane card = page.Card(x, y, half, tall, LM.Get(key), icon, right);
            if (note != null) page.Hit(x, y, half, 40f, null, LM.Get(key), LM.Get(note));
            Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, rows.Count * 30f, key);
            for (int i = 0; i < rows.Count; i++) list.Line(0f, i * 30f, list.W, (Sprite)null, rows[i].label, rows[i].value, rows[i].color);
        }
        (string, string, Color32) Row(string key, string value, Color32? color = null) => (LM.Get(key), value, color ?? ShellColors.Gold);

        List(0, "farmland", "settle_price_land", LM.Get("settle_price_unit"), null, new List<(string, string, Color32)>
        {
            Row("settle_price_zone", N(WarPointRules.ZonePoints)), Row("settle_price_household", WarPointRules.HouseholdPoints.ToString()), Row("settle_price_industry", N(WarPointRules.IndustryPerLevel)),
            Row("settle_price_port", N(WarPointRules.PortPoints)), Row("settle_price_fort", N(WarPointRules.FortPoints)), Row("settle_price_road", N(WarPointRules.RoadPoints))
        });
        // 同一档的矿并成一行(档见 WarObjective.Value)
        List<(string, string, Color32)> minerals = PricedMinerals.GroupBy(WarObjective.Value).OrderByDescending(group => group.Key)
            .Select(grade => (string.Join(LM.Get("list_separator"), grade.Select(MineralResourceSystem.NameOf)), N(grade.Key * WarPointRules.MineralPerGrade), ShellColors.Gold)).ToList();
        minerals.Add(Row("settle_grade_other", N(WarObjective.Value("") * WarPointRules.MineralPerGrade)));
        minerals.Add(Row("war_resource_pasture", N(WarPointRules.PastureGrade * WarPointRules.MineralPerGrade)));
        minerals.Add(Row("settle_price_depleted", Times(WarPointRules.MineralDepleted), ShellColors.Orange));
        minerals.Add(Row("settle_price_lacking", Times(WarPointRules.MineralLacking), ShellColors.Red));
        minerals.Add(Row("settle_price_unminable", Times(WarPointRules.MineralUnminable), ShellColors.Green));
        minerals.Add(Row("settle_price_tribute", Percent(WarPointRules.TributeShare), ShellColors.Text));
        List(1, "peaks", "settle_price_mineral", Format("settle_price_per_grade", WarPointRules.MineralPerGrade), null, minerals);

        var reach = new List<(string, string, Color32)>();
        for (int hops = 0; hops < WarPointRules.HopFactors.Length; hops++)
            reach.Add((hops == 0 ? LM.Get("settle_price_adjacent") : Format(hops == WarPointRules.HopFactors.Length - 1 ? "settle_price_hops_more" : "settle_price_hops", hops),
                Times(WarPointRules.HopFactors[hops]), ShellColors.Gold));
        reach.Add(Row("settle_price_overseas", Times(WarPointRules.OverseasFactor)));
        reach.Add((Format("settle_price_too_far", WarPointRules.MaxHops), LM.Get("settle_price_no"), ShellColors.Red));
        reach.Add(Row("settle_price_dejure", Times(WarPointRules.DeJureFactor), ShellColors.Green));
        reach.Add(Row("settle_price_held", Times(WarPointRules.HeldFactor), ShellColors.Green));
        reach.Add(Row("settle_price_ally_held", Times(WarPointRules.AllyHeldFactor), ShellColors.Red));
        List(2, "compass", "settle_price_reach", LM.Get("settle_price_factor"), "settle_price_reach_note", reach);

        List(3, "edict", "settle_price_terms", LM.Get("settle_price_of_realm"), "settle_price_terms_note", new List<(string, string, Color32)>
        {
            Row("settle_price_vassal", Percent(PeaceTermRules.VassalShare)), Row("settle_price_protectorate", Percent(PeaceTermRules.ProtectorateShare)),
            Row("settle_price_install", Percent(PeaceTermRules.InstallShare)), Row("settle_price_convert", Percent(PeaceTermRules.ConvertShare)), Row("settle_price_trade", Percent(PeaceTermRules.TradeShare)),
            Row("settle_price_lease", Times(PeaceTermRules.LeaseShare), ShellColors.Text), Row("settle_price_money", Format("settle_price_money_value", PeaceTermRules.MoneyYearsPerHousehold), ShellColors.Text)
        });
    }
}
