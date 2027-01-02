using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 问对成约的两块(参考稿 pa01、pa02)：面谈页右下的「成约」——彼方许、此方许两列条款点选凑约、来使一方的意愿、立约；
// 「旧约」一页——历年之约、逐条履行、守约与背约各有什么后果。规则见 AudienceParley、AudiencePacts
public sealed class AudiencePactView
{
    private const float Gap = 8f;

    private readonly Action _redraw;
    private AudiencePact _picked;
    private int _page;
    // 点了立约却没办成的缘由；动过别的就不再提
    private string _failed;
    private int _failedAt;

    public AudiencePactView(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _picked = null;
        _page = 0;
    }

    private static string Signed(int value) => value > 0 ? "+" + value : value.ToString();
    private static Color32 ToneOf(int value) => value > 0 ? ShellColors.Green : value < 0 ? ShellColors.Red : ShellColors.Muted;

    // ───────── 成约 ─────────
    public void DrawDeal(Pane card, AudienceGuest guest)
    {
        // 复命去了的：这一趟立了约就写约名
        if (AudienceBook.SentHome(guest.Host, guest.From))
        {
            AudiencePact made = AudiencePacts.Of(guest.Host).Find(pact => pact.Involves(guest.From.id) && World.world.getCurWorldTime() - pact.at < AudienceBook.Rules.envoy_gap_years * 60d);
            card.Empty("edict", made == null ? LM.Get("audience_why_sent_home") : string.Format(LM.Get("audience_pact_done"), made.name));
            return;
        }
        List<AudienceOption> options = AudienceParley.Options(guest);
        List<AudienceTermSay> draft = AudienceParley.Draft(guest, options);
        AudienceWill will = AudienceParley.Will(guest, options, draft);
        string why = AudienceParley.SignWhy(guest, options, draft, will);
        bool open = Audience.Ask == null, failed = _failed != null && _failedAt == AudienceBook.Revision;
        float half = (card.W - Gap) / 2f, foot = 42f, bar = card.H - foot - 36f;
        AudienceConsult consult = AudienceBook.ConsultOf(guest.Host, guest.From);
        List<string> refused = draft.Where(say => say.refused).Select(say => AudienceParley.Name(Of(say), say.size, guest)).ToList();
        float room = bar - 22f - (failed || consult != null || refused.Count > 0 ? 32f : 4f);
        foreach (bool ours in new[] { false, true })
        {
            float x = ours ? half + Gap : 0f;
            card.Text(LM.Get(ours ? "audience_ours" : "audience_theirs"), x, 0f, half, 20f, ours ? ShellColors.Orange : ShellColors.Cyan, 14f);
            List<AudienceTermSay> side = draft.Where(say => !say.refused && Of(say).Ours == ours).ToList();
            float height = Mathf.Min(50f, (room - 4f * Mathf.Max(0, side.Count - 1)) / Mathf.Max(1, side.Count));
            for (int i = 0; i < side.Count; i++) DrawTerm(card, x, 22f + i * (height + 4f), half, height, guest, options, side[i], Of(side[i]), will, open);
            if (side.Count == 0) card.Text(LM.Get("audience_no_terms"), x, 22f, half, 40f, ShellColors.Muted, 14f);
        }
        if (failed) card.Text(LM.Get(_failed), 0f, bar - 30f, card.W, 28f, ShellColors.Red);
        else if (consult != null)
        {
            // 国主点过头的没列进这份约：立了约他就回去了，先提一句
            bool missing = consult.state is AudienceConsult.Yes or AudienceConsult.More && !consult.asked.All(key => draft.Exists(say => say.key == key && say.on && !say.refused));
            string line = missing ? string.Format(LM.Get("audience_consult_left"), consult.what) : AudienceConsults.Line(consult);
            card.Icon("envoy", 0f, bar - 30f);
            card.Text(line, 34f, bar - 30f, card.W - 34f, 28f, missing ? ShellColors.Red : consult.state switch { AudienceConsult.Waiting => ShellColors.Cyan, AudienceConsult.No => ShellColors.Red, AudienceConsult.More => ShellColors.Orange, _ => ShellColors.Green }, 15f);
            card.Hit(0f, bar - 30f, card.W, 28f, null, line, LM.Get(consult.state == AudienceConsult.Waiting ? "audience_consult_tip" : "audience_reply_tip"));
        }
        else if (refused.Count > 0)
        {
            string names = string.Join(LM.Get("audience_comma"), refused), no = LM.Get("audience_refused");
            float y = bar - 30f, wide = Mathf.Min(card.W - 36f - Pane.TextWidth(no, 14f) - 12f, Pane.TextWidth(names) + 4f);
            card.Icon("broken_chain", 0f, y);
            card.Text(names, 34f, y, wide, 28f, ShellColors.Red);
            card.Text(no, 42f + wide, y, card.W - 42f - wide, 28f, ShellColors.Muted, 14f);
        }
        // 意愿：正中是肯签的界，左边不够、右边有余
        string label = string.Format(LM.Get("audience_will"), guest.From.GetKingdomName()), verdict = LM.Get(will.Accepts ? "audience_will_yes" : "audience_will_no");
        float left = Mathf.Min(120f, Pane.TextWidth(label, 14f) + 8f), right = Pane.TextWidth(verdict) + 8f;
        card.Text(label, 0f, bar, left, 28f, ShellColors.Muted, 14f);
        card.Bar(left, bar + 8f, card.W - left - right, 12f, (Mathf.Clamp01((50f + will.Value) / 100f), will.Accepts ? ShellColors.Hex(0x5F8F50) : ShellColors.Hex(0x8D3526)));
        card.Fill(left + (card.W - left - right) / 2f - 1f, bar + 5f, 2f, 18f, ShellColors.Muted);
        card.Text(verdict, card.W - right, bar, right, 28f, will.Accepts ? ShellColors.Green : ShellColors.Red, 16f, TextAnchor.MiddleRight);
        card.Hit(0f, bar, card.W, 28f, null, label + " " + Signed(will.Value), string.Join("\n", will.Parts.Select(part => part.label + " " + Signed(part.value))));
        // 来使自己不肯的，还可以请他国主定夺
        if (why == "audience_why_unwilling" && AudienceParley.Consultable(guest, options, draft))
        {
            card.Button(LM.Get("audience_consult"), 0f, card.H - foot, card.W, foot, () => AudienceParley.Refer(guest), false, open, LM.Get("audience_consult"),
                string.Format(LM.Get("audience_consult_about"), AudienceBook.Rules.consult_months), 18f);
            return;
        }
        card.Button(LM.Get("audience_sign"), 0f, card.H - foot, card.W, foot, () =>
        {
            // 点下去这一刻再算一遍；办不成的重画出新的缘由
            _failed = AudienceParley.Sign(guest);
            AudienceBook.Touch();
            _failedAt = AudienceBook.Revision;
        }, false, why == null && open, LM.Get("audience_sign"), why == null ? LM.Get("audience_sign_tip") : LM.Get(why), 18f);

        AudienceOption Of(AudienceTermSay say) => options.Find(option => option.Key == say.key);
    }

    private static void DrawTerm(Pane card, float x, float y, float width, float height, AudienceGuest guest, List<AudienceOption> options, AudienceTermSay say, AudienceOption option, AudienceWill will, bool open)
    {
        Pane cell = card.Cell(x, y, width, height, say.on);
        string name = AudienceParley.Name(option, say.size, guest), sub = AudienceParley.Sub(option, say.size, AudienceParley.Term(options, AudienceParley.Draft(guest, options)));
        float middle = height / 2f;
        cell.Icon(option.Kind.icon, 7f, middle - 14f, 28f, !say.on);
        cell.Text(name, 40f, middle - 21f, width - 64f, 22f, say.on ? ShellColors.Text : ShellColors.Muted);
        cell.Text(sub, 40f, middle, width - 64f, 20f, ShellColors.Muted, 14f);
        if (say.on) AudienceParts.Verdict(cell, width - 22f, middle - 7f, AudienceMark.True);
        else cell.Text("+", width - 24f, middle - 13f, 18f, 26f, ShellColors.Muted, 18f, TextAnchor.MiddleCenter);
        bool locked = AudienceParley.Locked(option);
        cell.Hit(0f, 0f, width, height, open && !locked ? () => AudienceParley.Toggle(guest, options, say.key) : null, name,
            sub + "\n" + string.Format(LM.Get("audience_fx_will"), Signed(will.Effects.TryGetValue(say.key, out int effect) ? effect : 0)) + (locked ? "\n" + LM.Get("audience_why_no_truce") : ""));
    }

    // ───────── 旧约 ─────────
    public static int ActiveOf(Kingdom realm) => AudiencePacts.Of(realm).Count(pact => pact.Active);

    public void DrawPacts(Pane page, float top, Kingdom realm, Kingdom from)
    {
        List<AudiencePact> pacts = AudiencePacts.Of(realm);
        const float side = 330f, row = 74f, step = 80f;
        float tall = page.H - top;
        Pane list = page.Card(0f, top, side, tall, LM.Get("audience_pacts_all"), "edict", string.Format(LM.Get("audience_pacts_count"), pacts.Count));
        if (pacts.Count == 0)
        {
            list.Empty("edict", LM.Get("audience_pacts_none"));
            DrawRules(page, side + Gap, top, page.W - side - Gap, tall);
            return;
        }
        if (_picked == null || !pacts.Contains(_picked)) _picked = pacts.Find(pact => pact.Active && from != null && pact.Involves(from.id)) ?? pacts[0];
        int kept = pacts.Count(pact => pact.kept && !pact.Defaulted(realm.id)), theirs = pacts.Count(pact => pact.breaker >= 0L && pact.breaker != realm.id), own = pacts.Count(pact => pact.breaker == realm.id);
        var sums = new List<(string icon, string key, int count, Color32 color)> { ("hands", "audience_pacts_kept", kept, ShellColors.Green), ("broken_chain", "audience_pacts_theirs", theirs, theirs > 0 ? ShellColors.Red : ShellColors.Muted) };
        if (own > 0) sums.Add(("broken_chain", "audience_pacts_own", own, ShellColors.Red));
        float bottom = list.H - sums.Count * 32f;
        for (int i = 0; i < sums.Count; i++) list.Line(0f, bottom + i * 32f, list.W, sums[i].icon, LM.Get(sums[i].key), string.Format(LM.Get("audience_times"), sums[i].count), sums[i].color);
        int rows = Mathf.Max(1, (int)((bottom - 34f) / step)), pages = (pacts.Count + rows - 1) / rows;
        _page = Mathf.Clamp(_page, 0, pages - 1);
        List<AudiencePact> shown = pacts.Skip(_page * rows).Take(rows).ToList();
        for (int i = 0; i < shown.Count; i++) DrawRow(list, i * step, row, shown[i], realm);
        list.Pager(list.W, bottom - 32f, _page, pages, turned =>
        {
            _page = turned;
            _redraw();
        });

        float x = side + Gap, wide = page.W - x;
        int count = Mathf.Max(1, _picked.clauses.Count);
        float each = Mathf.Min(66f, (tall - 220f - 54f) / count), upper = 54f + each * count;
        Pane card = page.Card(x, top, wide, upper, _picked.name, "edict", string.Format(LM.Get("audience_pact_made"), _picked.era), true);
        for (int i = 0; i < _picked.clauses.Count; i++) DrawClause(card, i * each, each - 6f, _picked, _picked.clauses[i]);
        DrawRules(page, x, top + upper + Gap, wide, tall - upper - Gap);
    }

    private void DrawRow(Pane list, float y, float height, AudiencePact pact, Kingdom realm)
    {
        Pane cell = list.Cell(0f, y, list.W, height, pact == _picked);
        long other = pact.Other(realm.id);
        Kingdom them = World.world.kingdoms.get(other);
        if (them?.data != null && !them.isRekt()) cell.Flag(them, 10f, 20f, 50f);
        else cell.Icon("flag", 21f, (height - 28f) / 2f, 28f, true);
        (string state, string sub, Color32 color) = StateOf(pact);
        float right = Mathf.Min(120f, Mathf.Max(Pane.TextWidth(state), Pane.TextWidth(sub, 14f)) + 4f), wide = list.W - 72f - right - 14f;
        cell.Text(pact.name, 72f, 12f, wide, 26f, ShellColors.Text, 17f);
        cell.Text(pact.NameOf(other) + " · " + pact.era, 72f, 38f, wide, 22f, ShellColors.Muted, 14f);
        cell.Text(state, list.W - right - 10f, 12f, right, 26f, color, 16f, TextAnchor.MiddleRight);
        cell.Text(sub, list.W - right - 10f, 38f, right, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        cell.Hit(0f, 0f, list.W, height, () =>
        {
            _picked = pact;
            _redraw();
        });
    }

    private static int Years(double from, double to) => Mathf.Max(0, (int)Math.Floor((to - from) / 60d + 0.0001d));

    private static (string state, string sub, Color32 color) StateOf(AudiencePact pact)
    {
        if (pact.Active) return (LM.Get("audience_pact_on"), string.Format(LM.Get("audience_years_left"), Mathf.Max(1, Mathf.CeilToInt((float)((pact.until - World.world.getCurWorldTime()) / 60d)))), ShellColors.Green);
        if (pact.breaker >= 0L) return (LM.Get("audience_pact_broken"), string.Format(LM.Get("audience_pact_breaker"), pact.NameOf(pact.breaker)), ShellColors.Red);
        return (LM.Get("audience_pact_over"), LM.Get(pact.arrears ? "audience_pact_short" : pact.kept ? "audience_pact_expired" : pact.clauses.Exists(clause => clause.years > 0) ? "audience_pact_gone" : "audience_pact_settled"), ShellColors.Muted);
    }

    private static void DrawClause(Pane card, float y, float height, AudiencePact pact, AudienceClause clause)
    {
        Pane cell = card.Cell(0f, y, card.W, height);
        float middle = height / 2f;
        Kingdom giver = World.world.kingdoms.get(clause.ours ? pact.host : pact.from);
        if (giver?.data != null && !giver.isRekt()) cell.Flag(giver, 12f, middle - 11f, 36f);
        else cell.Icon("flag", 16f, middle - 14f, 28f, true);
        cell.Icon(AudienceBook.Rules.terms.Find(kind => kind.id == clause.id)?.icon ?? "edict", 60f, middle - 14f);
        float name = Mathf.Min(190f, card.W * 0.34f), at = 96f + name + 10f;
        const float right = 112f;
        cell.Text(clause.what, 96f, middle - 14f, name, 28f, ShellColors.Text, 17f);
        double now = pact.Active ? World.world.getCurWorldTime() : pact.over;
        int gone = Math.Min(clause.years, Years(pact.at, now));
        float share = 1f;
        string state = LM.Get("audience_clause_done");
        Color32 color = ShellColors.Green;
        if (clause.years > 0)
        {
            bool counted = clause.id is "yearly" or "goods";
            int done = clause.id == "yearly" ? clause.paid : gone;
            share = done / (float)clause.years;
            // 岁币欠着几期：在行的、期满没付清的照应付的数，破了约的照接连欠的年数
            int owed = clause.id != "yearly" ? 0 : pact.Active || pact.arrears ? AudienceRules.Owed(clause, pact.at, clause.last) : clause.missed;
            color = owed > 0 ? ShellColors.Red : ShellColors.Text;
            state = owed > 0 ? string.Format(LM.Get("audience_clause_missed"), owed)
                : counted ? string.Format(LM.Get("audience_clause_paid"), done, clause.years) : string.Format(LM.Get("audience_years_left"), clause.years - gone);
            if (owed == 0 && done >= clause.years) (state, color) = (LM.Get("audience_clause_done"), ShellColors.Green);
        }
        cell.Bar(at, middle - 5f, card.W - at - right - 24f, 10f, (share, ShellColors.Hex(0xB08A3E)));
        cell.Text(state, card.W - right - 12f, middle - 14f, right, 28f, color, 16f, TextAnchor.MiddleRight);
    }

    // 守约、背约各有什么后果
    private static void DrawRules(Pane page, float x, float y, float width, float height)
    {
        AudienceRules rules = AudienceBook.Rules;
        float half = (width - Gap) / 2f;
        Pane keep = page.Card(x, y, half, height, LM.Get("audience_keep"), "hands"), broken = page.Card(x + half + Gap, y, half, height, LM.Get("audience_break"), "broken_chain");
        Two(keep, ("hands", LM.Get("audience_rule_opinion"), string.Format(LM.Get("audience_rule_yearly"), Signed(rules.pact_yearly)), rules.pact_yearly),
            ("envoy", LM.Get("audience_rule_envoys"), string.Format(LM.Get("audience_fx_will"), Signed(rules.trust_kept)), rules.trust_kept));
        Two(broken, ("broken_chain", LM.Get("audience_rule_opinion"), Signed(rules.breach_opinion), rules.breach_opinion),
            ("eye", string.Format(LM.Get("audience_rule_within"), rules.breach_years), string.Format(LM.Get("audience_rule_all"), Signed(rules.trust_broken)), rules.trust_broken));

        static void Two(Pane card, params (string icon, string title, string text, int tone)[] cells)
        {
            float tall = (card.H - 6f) / 2f;
            for (int i = 0; i < cells.Length; i++)
            {
                Pane cell = card.Cell(0f, i * (tall + 6f), card.W, tall);
                float size = tall >= 70f ? 56f : 28f;
                cell.Icon(cells[i].icon, 14f, (tall - size) / 2f, size);
                cell.Text(cells[i].title, size + 28f, tall / 2f - 25f, card.W - size - 36f, 26f);
                cell.Text(cells[i].text, size + 28f, tall / 2f + 1f, card.W - size - 36f, 24f, ToneOf(cells[i].tone));
            }
        }
    }
}
