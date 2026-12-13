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

// 战争窗口的「议和」(参考稿 b08；规则见 PeaceTable)：左边攻方所求(守方付的代价)、右边守方所求(攻方付的代价)，一行一项，点了撤下；
// 中间看一国的意愿账(所得、所失、战局、疲敝、势头……)，两国都肯就签，不肯的也能强令；
// 下面点图取舍城池，右下一格一种条款，有几样可挑的(赔款分档、岁供分矿、哪座城)点开再挑
public partial class WarInfoWindow
{
    private const int MaxPickCities = 40, MaxTipItems = 4;

    // 正在替哪一边添条款：false = 守方付、true = 攻方付
    private bool _peaceByAttacker;
    // 点开了哪一种条款(PeaceTermKind，-1 = 没点开)
    private int _peaceKind = -1;
    // 意愿账看谁的：-1 = 不肯的那一国、0 攻、1 守
    private int _willSide = -1;

    private static readonly PeaceTermKind[] TermKinds =
    {
        PeaceTermKind.City, PeaceTermKind.Indemnity, PeaceTermKind.Tribute, PeaceTermKind.Renounce, PeaceTermKind.Vassal, PeaceTermKind.Install,
        PeaceTermKind.Trade, PeaceTermKind.Convert, PeaceTermKind.Puppet, PeaceTermKind.Protectorate, PeaceTermKind.Lease, PeaceTermKind.Mandate
    };

    private static string TermIcon(PeaceTermKind kind) => kind switch
    {
        PeaceTermKind.City => "city",
        PeaceTermKind.Indemnity => "ingots",
        PeaceTermKind.Tribute => "token",
        PeaceTermKind.Renounce => "title",
        PeaceTermKind.Vassal => "chain",
        PeaceTermKind.Install => "crown",
        PeaceTermKind.Trade => "market",
        PeaceTermKind.Convert => "temple",
        PeaceTermKind.Puppet => "seal",
        PeaceTermKind.Protectorate => "shield",
        PeaceTermKind.Lease => "keys",
        PeaceTermKind.Mandate => "governance",
        _ => "edict"
    };

    private static string TermName(PeaceTermKind kind) => LM.Get("war_term_" + kind.ToString().ToLowerInvariant());

    private void DrawPeace(Pane page)
    {
        War war = _war;
        if (!PeaceTable.Usable(war))
        {
            Pane empty = page.Card(0f, 0f, page.W, page.H, LM.Get("war_page_peace"), "whiteflag");
            empty.Empty("whiteflag", LM.Get("war_peace_unusable"));
            empty.Hit(0f, 0f, empty.W, empty.H, null, LM.Get("war_page_peace"), LM.Get("peace_unusable_hint"));
            return;
        }
        PeaceDeal deal = PeaceTable.Draft(war), offer = PeaceTable.Offer(war);
        PeaceBasis basis = PeaceTable.Basis(war);
        (PeaceOpinion a, PeaceOpinion d) = PeaceTable.Evaluate(war, deal, basis);
        int years = (int)WarSituation.WarYears(war);
        float top = Head(page, new (string, bool, UnityAction)[]
            {
                (LM.Get("peace_btn_offer"), false, () => Set(() => PeaceTable.ResetToOffer(war))),
                (LM.Get("peace_btn_mediate"), false, () => Set(() => PeaceTable.Mediate(war))),
                (LM.Get("peace_btn_clear"), false, () => Set(() => PeaceTable.Clear(war))),
                // 开战的一方自己收兵：算打输了、照败方赔款(见 PeaceTable.Withdraw)
                (Format("peace_btn_withdraw", NameOf(war.main_attacker)), false, () =>
                {
                    if (PeaceTable.Withdraw(war, true)) Go(Page.Chronicle);
                    else Refresh();
                })
            },
            ("token", LM.Get("war_goal"), ShellColors.Gold, WarCatalog.GoalText(war) + "\n" + LM.Get("peace_kpi_offer") + LM.Get("peace_tip_colon") + PeaceTable.Describe(war, offer)),
            ("swords", N(basis.attacker.Total) + " / " + N(basis.defender.Total), AttackInk, LM.Get("peace_tip_leverage_title") + "\n" + LeverageTip(war, basis)),
            ("heat_flag", N(basis.attackerWear.Total) + " / " + N(basis.defenderWear.Total), ShellColors.Orange, LM.Get("peace_tip_wear_title") + "\n" + WearTip(war, basis)),
            ("calendar", Format("war_years_fought", years), years >= WarPeaceRules.MinWarYears ? ShellColors.Green : ShellColors.Muted,
                Format(years >= WarPeaceRules.MinWarYears ? "peace_header_open" : "peace_header_wait", years, WarPeaceRules.MinWarYears) + "\n" + LM.Get("war_row_truce") + " " + WarDisplay.TruceLimit(war)));

        const float tall = 372f, middle = 230f;
        float side = (page.W - middle - 2f * Gap) / 2f;
        DrawDemands(page, 0f, top, side, tall, war, deal, basis, false, d);
        DrawWill(page.Card(side + Gap, top, middle, tall, LM.Get("war_card_will"), "whiteflag", null, true), war, deal, basis, a, d);
        DrawDemands(page, side + middle + 2f * Gap, top, side, tall, war, deal, basis, true, a);

        float y = top + tall + Gap, x = Left + Gap;
        DrawCession(page.Card(0f, y, Left, page.H - y, LM.Get("war_card_pick"), "title", LM.Get("war_pick_hint")), war, deal);
        DrawTerms(page, x, y, page.W - x, page.H - y, war, deal, basis);
    }

    // 一国所求 = 对面一国付的代价(byAttacker = 攻方付)
    private void DrawDemands(Pane page, float x, float y, float width, float height, War war, PeaceDeal deal, PeaceBasis basis, bool byAttacker, PeaceOpinion giver)
    {
        Kingdom taker = byAttacker ? war.main_defender : war.main_attacker, payer = byAttacker ? war.main_attacker : war.main_defender;
        Pane card = page.Card(x, y, width, height, Format("settle_card_claims", NameOf(taker)), byAttacker ? "shield" : "swords");
        page.Flag(taker, x + width - 51f, y + 6f, 40f, () => OpenKingdom(taker));
        List<PeaceTerm> terms = deal.terms.Where(term => term.by_attacker == byAttacker).ToList();
        const float step = 45f, foot = 34f;
        // 开战一方台上没放东西：直接列出它罢兵要付的赔款，点一下放上台
        PeaceTerm pay = terms.Count == 0 && byAttacker ? PeaceTable.WithdrawTerm(war) : null;
        if (terms.Count == 0 && pay == null) card.Empty("edict", Format("war_no_demand", NameOf(payer)));
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H - foot, (terms.Count + (pay != null ? 1 : 0)) * step, byAttacker ? "peace_attacker" : "peace_defender");
        for (int i = 0; i < terms.Count; i++)
        {
            PeaceTerm term = terms[i];
            (string label, string tag, string tagHex) = PeaceTable.Label(war, term);
            string note = string.IsNullOrEmpty(tag) ? "" : tag.ColorString(tagHex ?? WideKit.Muted);
            if (term.added) note += " " + LM.Get("peace_tag_new").ColorString(WideKit.Orange);
            DrawTerm(list, i * step, TermIcon(term.kind), label, note, N(PeaceTable.Value(war, term, basis)), true, () => Set(() => PeaceTable.Remove(war, term)), null);
        }
        if (pay != null)
            DrawTerm(list, 0f, TermIcon(pay.kind), PeaceTable.Label(war, pay).label, "", N(PeaceTable.Value(war, pay, basis)), false, () => Set(() => PeaceTable.Toggle(war, pay)), LM.Get("peace_tag_withdraw"));
        int realm = byAttacker ? basis.attackerRealm : basis.defenderRealm;
        card.Meter(0f, card.H - 28f, card.W, "ingots", "", realm > 0 ? Mathf.Clamp01(giver.loss / (float)realm) : 0f, byAttacker ? DefendInk : ShellColors.Gold, N(giver.loss), 0f, 70f,
            Format("war_sum_tip", NameOf(payer), N(realm)));
    }

    // 台上一项：图标、条款、小字、折价、×；on = 已在台上
    private static void DrawTerm(Pane list, float y, string icon, string label, string note, string value, bool on, UnityAction action, string tip)
    {
        Pane row = list.Cell(0f, y, list.W, 40f, on);
        row.Icon(icon, 8f, 6f);
        float price = Pane.TextWidth(value) + 4f, aside = string.IsNullOrEmpty(note) ? 0f : Mathf.Min(110f, Pane.TextWidth(note, 13f) + 4f);
        row.Text(label, 42f, 0f, list.W - 42f - 34f - price - aside - 6f, 40f, on ? ShellColors.Text : ShellColors.Muted, 15f);
        if (aside > 0f) row.Text(note, list.W - 34f - price - aside, 0f, aside, 40f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        row.Text(value, list.W - 30f - price, 0f, price, 40f, on ? ShellColors.Gold : ShellColors.Muted, 16f, TextAnchor.MiddleRight);
        row.Text(on ? "×" : "+", list.W - 24f, 0f, 18f, 40f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
        row.Hit(0f, 0f, list.W, 40f, action, label, string.IsNullOrEmpty(tip) ? note : tip);
    }

    // ───────── 成否 ─────────
    private void DrawWill(Pane card, War war, PeaceDeal deal, PeaceBasis basis, PeaceOpinion a, PeaceOpinion d)
    {
        int side = _willSide >= 0 ? _willSide : a.Accepts ? 1 : 0;
        float half = (card.W - 6f) / 2f;
        for (int i = 0; i < 2; i++)
        {
            int which = i;
            PeaceOpinion will = i == 0 ? a : d;
            Kingdom kingdom = i == 0 ? war.main_attacker : war.main_defender;
            Pane cell = card.Cell(i * (half + 6f), 0f, half, 34f, side == i);
            cell.Flag(kingdom, 5f, 6f, 30f);
            cell.Text(Signed(will.Total), 38f, 0f, half - 43f, 34f, will.Accepts ? ShellColors.Green : ShellColors.Red, 14f, TextAnchor.MiddleRight);
            string text = Signed(will.Total) + " · " + LM.Get(will.Accepts ? "peace_accept" : "peace_refuse");
            cell.Hit(0f, 0f, half, 34f, () => Set(() => _willSide = which), Format("peace_tip_will_title", NameOf(kingdom), text), WillTip(war, will, i == 0, basis));
        }
        PeaceOpinion shown = side == 0 ? a : d;
        // 环：想停的分量(绿)对不想停的分量(红)
        var parts = new List<(string icon, string key, int value)>
        {
            ("cash_coins", "war_will_gain", shown.gain), ("city", "war_will_loss", -shown.loss), ("swords", "war_will_standing", shown.standing),
            ("heat_flag", "war_will_wear", shown.wear), ("flag", "war_will_momentum", -shown.momentum), ("shield", "war_will_desperate", -shown.desperate),
            ("people", "war_will_nation", -shown.nation)
        };
        float plus = parts.Where(part => part.value > 0).Sum(part => part.value), minus = -parts.Where(part => part.value < 0).Sum(part => part.value);
        float share = plus + minus <= 0f ? 1f : plus / (plus + minus);
        const int radius = 22;
        float ring = (2f * radius + 6f) * 2f, x = (card.W - ring) / 2f;
        card.Pie(new List<(float, Color32, Sprite)> { (share, ShellColors.For, null), (1f - share, ShellColors.Against, null) }, x, 38f, radius, 13, ShellArt.Icon("whiteflag"));
        (string left, string right) = PeaceTable.Hint(war, deal, basis, a, d);
        card.Hit(x, 38f, ring, ring, null, left, right);

        List<(string icon, string key, int value)> rows = parts.Where(part => part.value != 0).OrderByDescending(part => Math.Abs(part.value)).ToList();
        Pane list = card.Scroll(0f, 144f, card.W + 6f, card.H - 144f - 42f, rows.Count * 26f, "peace_will");
        string tip = WillTip(war, shown, side == 0, basis);
        for (int i = 0; i < rows.Count; i++)
            list.Line(0f, i * 26f, list.W, rows[i].icon, LM.Get(rows[i].key), Signed(rows[i].value), rows[i].value > 0 ? ShellColors.Green : ShellColors.Red, tip);
        // 两国都肯就签约，否则只能强令(神力裁定)
        bool both = a.Accepts && d.Accepts;
        card.Button(LM.Get(both ? "peace_btn_sign" : "peace_btn_force"), 0f, card.H - 36f, card.W, 36f, () =>
        {
            if (PeaceTable.Sign(war, !both)) Go(Page.Chronicle);
            else Refresh();
        }, quiet: !both, title: left, body: right);
    }

    // ───────── 选城 ─────────
    private void DrawCession(Pane card, War war, PeaceDeal deal)
    {
        var attackers = new HashSet<Kingdom>(WarDisplay.Side(war, true));
        var defenders = new HashSet<Kingdom>(WarDisplay.Side(war, false));
        var targets = new HashSet<City>(Targets(war));
        var given = new HashSet<long>(deal.terms.Where(term => term.IsCity).Select(term => term.city_id));
        var marks = new List<WarMap.Mark>();
        foreach (City city in targets.Concat(given.Select(id => World.world.cities.get(id))).Where(city => city?.data != null && !city.isRekt()).Distinct())
        {
            if (!WarMap.TryTile(city, out Vector2 at)) continue;
            bool on = given.Contains(city.id);
            marks.Add(new WarMap.Mark
            {
                Tile = at, Picture = ShellArt.Icon(on ? "city" : "token"), Action = () => ToggleCity(war, city),
                Text = city.GetCityName() + "  " + LM.Get(on ? "war_term_city" : "war_goal").ColorString(WideKit.Gold) + "  " + WarDisplay.Progress(war, city).text
            });
        }
        WarMap.Draw(card, 0f, 0f, card.W, card.H, "war:peace:" + war.data.id, new WarMap.Look
        {
            Focus = new[] { war.main_attacker, war.main_defender }.Where(Living).ToList(), Tone = kingdom => ToneOf(war, kingdom, attackers, defenders),
            Stripe = city => given.Contains(city.id) ? GoalTone : (Color32?)null, Flags = new[] { war.main_attacker, war.main_defender }.Where(Living).ToList(), Marks = marks,
            Tell = (kingdom, city) => Tell(war, kingdom, city, attackers, defenders), PickCity = city => ToggleCity(war, city)
        });
    }

    // 点城：在台上的撤下，不在的放上割让(只有主攻、主守两国自己的城进台子)
    private void ToggleCity(War war, City city)
    {
        if (city?.data == null || city.isRekt()) return;
        bool attacker = city.kingdom == war.main_attacker;
        if (!attacker && city.kingdom != war.main_defender)
        {
            WorldTip.showNow(LM.Get("war_pick_main_only"), false, "top", 3f);
            return;
        }
        PeaceTerm held = PeaceTable.Draft(war).terms.FirstOrDefault(term => term.IsCity && term.city_id == city.id);
        if (held != null) PeaceTable.Remove(war, held);
        else PeaceTable.Toggle(war, new PeaceTerm { kind = PeaceTermKind.City, by_attacker = attacker, city_id = city.id });
        Refresh();
    }

    // ───────── 添条款 ─────────
    private void DrawTerms(Pane page, float x, float y, float width, float height, War war, PeaceDeal deal, PeaceBasis basis)
    {
        bool byAttacker = _peaceByAttacker;
        Pane card = page.Card(x, y, width, height, LM.Get("war_card_terms"), "edict");
        page.Choice(x + width - 9f, y + 5f, (NameOf(war.main_attacker), !byAttacker, () => Set(() => _peaceByAttacker = false)), (NameOf(war.main_defender), byAttacker, () => Set(() => _peaceByAttacker = true)));
        List<(PeaceTerm term, string reason)> options = PeaceTable.Options(war, byAttacker);
        if (_peaceKind >= 0)
        {
            List<(PeaceTerm term, string reason)> picks = options.Where(option => (int)option.term.kind == _peaceKind).Take(MaxPickCities).ToList();
            card.Button("‹ " + TermName((PeaceTermKind)_peaceKind), 0f, 0f, card.W, 30f, () => Set(() => _peaceKind = -1), quiet: true, size: 15f);
            if (picks.Count == 0)
            {
                card.Text(LM.Get("settle_pick_none"), 0f, 40f, card.W, 40f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
                return;
            }
            Pane list = card.Scroll(0f, 36f, card.W + 6f, card.H - 36f, picks.Count * 36f, "peace_pick:" + _peaceKind);
            for (int i = 0; i < picks.Count; i++)
            {
                (PeaceTerm term, string reason) = picks[i];
                (string label, string tag, string tagHex) = PeaceTable.Label(war, term);
                Option(list, i * 36f, TermIcon(term.kind), label, string.IsNullOrEmpty(tag) ? "" : tag.ColorString(tagHex ?? WideKit.Muted),
                    reason != null ? LM.Get(reason) : N(PeaceTable.Value(war, term, basis)), deal.Has(term), reason == null, () => Set(() => PeaceTable.Toggle(war, term)),
                    reason != null ? LM.Get(reason) : null);
            }
            return;
        }
        const int columns = 4;
        const float gap = 5f;
        float wide = (card.W - gap * (columns - 1)) / columns, tall = (card.H - gap * 2f) / 3f;
        for (int i = 0; i < TermKinds.Length; i++)
        {
            PeaceTermKind kind = TermKinds[i];
            List<(PeaceTerm term, string reason)> picks = options.Where(option => option.term.kind == kind).ToList();
            List<(PeaceTerm term, string reason)> open = picks.Where(option => option.reason == null).ToList();
            int held = deal.terms.Count(term => term.kind == kind && term.by_attacker == byAttacker);
            string reason = open.Count > 0 ? null : LM.Get(picks.Count > 0 ? picks[0].reason : "settle_pick_none");
            // 只有一样可挑的直接上台；几样的点开再挑
            bool single = open.Count == 1 && kind != PeaceTermKind.City;
            string price = single ? N(PeaceTable.Value(war, open[0].term, basis)) : null;
            card.Tile(i % columns * (wide + gap), i / columns * (tall + gap), wide, tall, TermIcon(kind), TermName(kind), null, null, held > 0, open.Count > 0 || held > 0, () => Set(() =>
            {
                if (single) PeaceTable.Toggle(war, open[0].term);
                else _peaceKind = (int)kind;
            }), reason ?? (single ? PeaceTable.Label(war, open[0].term).label + "  " + price : null));
        }
    }

    // 可挑的一行(高 32)：图标、名目、小字、价或缘由；on = 已选，灰 = 挑不了
    private static void Option(Pane list, float y, string icon, string label, string note, string value, bool on, bool enabled, UnityAction action, string tip)
    {
        Pane row = list.Cell(0f, y, list.W, 32f, on);
        row.Icon(icon, 6f, 2f, 28f, !enabled);
        float price = Mathf.Min(list.W * 0.45f, Pane.TextWidth(value, 14f) + 4f), aside = string.IsNullOrEmpty(note) ? 0f : Mathf.Min(120f, Pane.TextWidth(note, 13f) + 4f);
        row.Text(label, 40f, 0f, list.W - 54f - price - aside, 32f, !enabled ? ShellColors.Locked : on ? ShellColors.Gold : ShellColors.Text, 15f);
        if (aside > 0f) row.Text(note, list.W - 12f - price - aside, 0f, aside, 32f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        row.Text(value, list.W - 8f - price, 0f, price, 32f, !enabled ? ShellColors.Locked : ShellColors.Gold, 14f, TextAnchor.MiddleRight);
        row.Hit(0f, 0f, list.W, 32f, enabled ? action : null, label, string.IsNullOrEmpty(tip) ? note : tip);
    }

    // ───────── 明细 ─────────
    // 意愿明细：所得、所失、战局、疲敝、势头、死战逐项
    private static string WillTip(War war, PeaceOpinion opinion, bool attacker, PeaceBasis basis)
    {
        Kingdom self = attacker ? war.main_attacker : war.main_defender, other = attacker ? war.main_defender : war.main_attacker;
        int selfLeverage = attacker ? basis.attacker.Total : basis.defender.Total;
        int otherLeverage = attacker ? basis.defender.Total : basis.attacker.Total;
        PeaceTermRules.Wear wear = attacker ? basis.attackerWear : basis.defenderWear;
        var lines = new List<string>
        {
            LM.Get("peace_tip_formula"),
            Format("peace_tip_gain", Signed(opinion.gain)) + Items(war, opinion.gains),
            Format("peace_tip_loss", Signed(-opinion.loss)) + Items(war, opinion.losses),
            Format("peace_tip_standing", Signed(opinion.standing), NameOf(other), N(otherLeverage), NameOf(self), N(selfLeverage)),
            Format("peace_tip_wear", Signed(opinion.wear)) + WearParts(wear),
            Format("peace_tip_momentum", Signed(-opinion.momentum)),
            opinion.desperate > 0 ? Format("peace_tip_desperate", Signed(-opinion.desperate)) : LM.Get("peace_tip_desperate_none")
        };
        // 民族意识：近代割让、立傀儡他国本土，失地一方另记(见 PeaceTermRules 民族意识一节)
        if (opinion.nation > 0) lines.Add(Format("peace_tip_nation", Signed(-opinion.nation)) + Items(war, opinion.nations));
        return string.Join("\n", lines);
    }

    private static string Items(War war, List<(PeaceTerm term, int value)> items)
    {
        if (items.Count == 0) return "";
        string list = string.Join(LM.Get("list_separator"), items.Take(MaxTipItems).Select(item => PeaceTable.Label(war, item.term).label + " " + N(item.value)));
        if (items.Count > MaxTipItems) list += LM.Get("peace_tip_more");
        return LM.Get("peace_tip_colon") + list;
    }

    private static string WearParts(PeaceTermRules.Wear wear)
    {
        var parts = new List<string>();
        if (wear.years > 0) parts.Add(Format("peace_wear_years", wear.yearCount, N(wear.years)));
        if (wear.unpaid > 0) parts.Add(Format("peace_wear_unpaid", wear.unpaidMonths, N(wear.unpaid)));
        if (wear.food > 0) parts.Add(Format("peace_wear_food", Mathf.RoundToInt(wear.foodShort * 100f), N(wear.food)));
        if (wear.collapse > 0) parts.Add(Format("peace_wear_collapse", N(wear.collapse)));
        if (wear.occupation > 0) parts.Add(Format("peace_wear_occupation", wear.occupiedCities, N(wear.occupation)));
        return parts.Count == 0 ? "" : LM.Get("peace_tip_colon") + string.Join(LM.Get("list_separator"), parts);
    }

    // 筹码明细：两边各一行
    private static string LeverageTip(War war, PeaceBasis basis)
    {
        string Line(Kingdom kingdom, PeaceTermRules.Leverage leverage) => Format("peace_tip_leverage_line", NameOf(kingdom), N(leverage.Total), N(leverage.taken), N(leverage.occupied),
            leverage.ratio, N(leverage.strength));
        return Line(war.main_attacker, basis.attacker) + "\n" + Line(war.main_defender, basis.defender) + "\n" + Format("peace_tip_leverage_note", PeaceTermRules.StrengthCap);
    }

    private static string WearTip(War war, PeaceBasis basis)
    {
        string Line(Kingdom kingdom, PeaceTermRules.Wear wear)
        {
            string parts = WearParts(wear);
            return NameOf(kingdom) + " " + N(wear.Total) + (parts.Length > 0 ? parts : LM.Get("peace_tip_colon") + LM.Get("peace_wear_none"));
        }
        return Line(war.main_attacker, basis.attackerWear) + "\n" + Line(war.main_defender, basis.defenderWear) + "\n" + Format("peace_tip_wear_note", WarPeaceRules.MinWarYears);
    }
}
