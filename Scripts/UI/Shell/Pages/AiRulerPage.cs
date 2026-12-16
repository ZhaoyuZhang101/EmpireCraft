using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 名册有变动、在问的那次有了结果时叫页面重画一次；在想的时候每过一会儿只更新秒数
public sealed class AiRulerWatch : MonoBehaviour
{
    private Action _redraw;
    private PixelLabel _clock;
    // 变了就重画的数、跳秒的字；不给就看 AI 执政的
    private Func<int> _stamp;
    private Func<string> _time;
    private int _seen;
    private float _next;

    public static void Attach(Pane pane, Action redraw, PixelLabel clock = null, Func<int> stamp = null, Func<string> time = null)
    {
        var watch = pane.Object.AddComponent<AiRulerWatch>();
        watch._redraw = redraw;
        watch._clock = clock;
        watch._stamp = stamp ?? (() => AiRulerBook.Revision * 2 + (AiRuler.BalanceBusy ? 1 : 0));
        watch._time = time ?? AiRulerPage.Seconds;
        watch._seen = watch._stamp();
    }

    private void Update()
    {
        if (_seen != _stamp())
        {
            // 重画会拆掉这块面板，只叫一次
            enabled = false;
            _redraw?.Invoke();
            return;
        }
        if (_clock == null || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.5f;
        _clock.Text = _time();
    }
}

// 「AI 执政」(参考稿 x01、x02、x04)：国情窗口、帝国窗口左栏的一页，两面——
//   · 托付：左是君主与交不交，中是性格、职权、方略，右是额度；没填接口、托付之前、在想、没有回话各有各的样子；
//   · 决策：历年办了什么、为什么、成没成，到今天国力涨落
public sealed class AiRulerPage
{
    private static readonly string[] Persons = { "hero", "keeper", "schemer", "fool" };
    private static readonly (string id, string icon)[] Powers =
        { ("diplomacy", "envoy"), ("war", "swords"), ("tax", "cash_coins"), ("policy", "edict"), ("court", "hu"), ("heir", "crown") };
    private const int Rows = 10;

    private readonly Action _redraw;
    private bool _record, _asking;
    private int _page, _picked = -1;
    private long _shown = -1L;
    // 没交出去之前先在这上头选好
    private AiRulerSeat _terms;

    public AiRulerPage(Action redraw) => _redraw = redraw;

    private static AiRulerRules Rules => AiRulerBook.Rules;

    public void Reset()
    {
        _record = _asking = false;
        _page = 0;
        _picked = -1;
        _terms = null;
    }

    public static string Seconds() => string.Format(LM.Get("ai_ruler_seconds"), (int)(AiRuler.Ask?.Seconds ?? 0d));
    public static string PersonName(string id) => LM.Get("ai_ruler_person_" + id);
    public static string PersonIcon(string id) => id switch { "hero" => "sword", "keeper" => "wall", "schemer" => "brush", _ => "wine" };

    private void Do(Action action)
    {
        action();
        AiRulerBook.Touch();
    }

    public void Draw(RealmShell shell, Kingdom realm)
    {
        Pane page = shell.OpenPage();
        if (_shown != realm.id)
        {
            Reset();
            _shown = realm.id;
        }
        AiRulerSeat seat = AiRulerBook.Of(realm);
        bool active = seat is { active: true };
        var facts = new List<(string, string, Color32, string)>();
        if (active) facts.Add(("imperial_seal", AiRulerBadge.StateText(seat), seat.failed.Length > 0 ? ShellColors.Muted : ShellColors.Cyan, null));
        if (seat != null) facts.Add(("edict", string.Format(LM.Get("ai_ruler_times"), seat.decisions.Count), ShellColors.Text, LM.Get("ai_ruler_record")));
        float top = RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[]
        {
            (LM.Get("ai_ruler_entrust"), !_record, () => Turn(false)), (LM.Get("ai_ruler_record"), _record, () => Turn(true))
        }, facts.ToArray());
        PixelLabel clock = null;
        if (_record) DrawRecord(page, top, realm, seat);
        else if (_asking && !active) DrawConfirm(page, top, realm);
        else clock = DrawEntrust(page, top, realm, seat, active);
        AiRulerWatch.Attach(page, _redraw, clock);
    }

    private void Turn(bool record)
    {
        _record = record;
        _asking = false;
        _redraw();
    }

    // ───────── 托付 ─────────
    private AiRulerSeat Terms(AiRulerSeat old)
    {
        ScribeSettings settings = ScribeSettings.Current;
        _terms ??= new AiRulerSeat
        {
            person = old?.person ?? "hero", powers = old?.powers.ToList() ?? Rules.powers.ToList(), interval = old?.interval ?? Rules.interval_years,
            provider = old?.provider ?? settings.provider
        };
        // 每回都看：中途去设置里填了别家，回来就用那家
        if (!settings.ReadyOf(AiRuler.ProviderOf(_terms))) _terms.provider = settings.Chosen?.id ?? settings.provider;
        return _terms;
    }

    private PixelLabel DrawEntrust(Pane page, float top, Kingdom realm, AiRulerSeat seat, bool active)
    {
        const float who = 262f, side = 258f, gap = 8f;
        AiRulerSeat terms = active ? seat : Terms(seat);
        bool any = ScribeSettings.Current.Chosen != null || active && ScribeSettings.Current.ReadyOf(AiRuler.ProviderOf(seat));
        float tall = page.H - top, middle = page.W - who - side - 2f * gap;
        PixelLabel clock = DrawWho(page.Card(0f, top, who, tall, realm.GetKingdomName(), "crown", null, active), realm, seat, terms, active, any);

        Pane nature = page.Card(who + gap, top, middle, 196f, LM.Get("ai_ruler_person"), "people");
        float wide = (nature.W - gap) / 2f;
        for (int i = 0; i < Persons.Length; i++)
        {
            string id = Persons[i];
            bool on = terms.person == id;
            Pane cell = nature.Cell(i % 2 * (wide + gap), i / 2 * 74f, wide, 68f, on);
            cell.Icon(PersonIcon(id), 10f, 20f);
            cell.Text(PersonName(id), 48f, 10f, wide - 56f, 26f, on ? ShellColors.Gold : ShellColors.Text, 18f);
            cell.Text(LM.Get($"ai_ruler_person_{id}_tip"), 48f, 37f, wide - 56f, 22f, ShellColors.Muted, 14f);
            cell.Hit(0f, 0f, wide, 68f, () => Do(() => terms.person = id));
        }

        Pane duty = page.Card(who + gap, top + 204f, middle, 262f, LM.Get("ai_ruler_powers"), "edict");
        for (int i = 0; i < Powers.Length; i++)
        {
            (string id, string icon) = Powers[i];
            Pane cell = duty.Cell(i % 2 * (wide + gap), i / 2 * 50f, wide, 44f, terms.Holds(id));
            cell.Icon(icon, 8f, 8f);
            cell.Text(LM.Get("ai_ruler_power_" + id), 44f, 0f, wide - 100f, 44f);
            cell.Hit(0f, 0f, wide - 56f, 44f, null, LM.Get("ai_ruler_power_" + id), LM.Get($"ai_ruler_power_{id}_tip"));
            cell.Toggle(wide - 52f, 11f, terms.Holds(id), () => Do(() =>
            {
                if (!terms.powers.Remove(id)) terms.powers.Add(id);
            }));
        }
        string[] locked = { "reform", "move" };
        for (int i = 0; i < locked.Length; i++)
        {
            Pane cell = duty.Cell(i * (wide + gap), 150f, wide, 44f);
            cell.Icon("lock", 8f, 8f, 28f, true);
            cell.Text(LM.Get("ai_ruler_power_" + locked[i]), 44f, 0f, wide - 52f, 44f, ShellColors.Locked);
            cell.Hit(0f, 0f, wide, 44f, null, LM.Get("ai_ruler_power_" + locked[i]), LM.Get("ai_ruler_power_locked"));
        }
        duty.Text(LM.Get("ai_ruler_powers_rest"), 0f, 198f, duty.W, 20f, ShellColors.Muted, 13f);

        Pane plan = page.Card(who + gap, top + 474f, middle, tall - 474f, LM.Get("ai_ruler_strategy"), "title", seat?.strategy_era);
        if (string.IsNullOrEmpty(seat?.strategy)) plan.Empty("title", LM.Get("ai_ruler_strategy_none"));
        else plan.Paragraph(0f, 2f, plan.W, seat.strategy, ShellColors.Text, 17f);

        DrawBudget(page.Card(page.W - side, top, side, tall, LM.Get("ai_ruler_usage"), "cash_coins"), terms, seat);
        return clock;
    }

    private PixelLabel DrawWho(Pane card, Kingdom realm, AiRulerSeat seat, AiRulerSeat terms, bool active, bool any)
    {
        PixelLabel clock = null;
        PersonView ruler = realm.RulerPerson();
        card.Avatar(ruler, card.W / 2f - 55f, 4f, 110f, null, null, realm);
        if (active) card.Picture(AiRulerBadge.Picture(seat), card.W / 2f + 28f, 78f, 42f, 42f);
        card.Text(ruler.Alive ? ruler.Name : LM.Get("label_none"), 0f, 122f, card.W, 28f, ShellColors.Gold, 19f, TextAnchor.MiddleCenter);
        float half = (card.W - 6f) / 2f;
        void Side(float x, string key, bool on, UnityEngine.Events.UnityAction pick)
        {
            Pane cell = card.Cell(x, 158f, half, 42f, on);
            cell.Text(LM.Get(key), 0f, 0f, half, 42f, on ? ShellColors.Gold : ShellColors.Muted, 17f, TextAnchor.MiddleCenter);
            if (!on && pick != null) cell.Hit(0f, 0f, half, 42f, pick);
        }
        bool room = AiRuler.Serving < Rules.most_realms;
        Side(0f, "ai_ruler_as_before", !active, active ? () => Do(() => AiRuler.Recall(seat)) : null);
        Side(half + 6f, "ai_ruler_hand_over", active, any && room ? () =>
        {
            _asking = true;
            _redraw();
        } : null);

        float y = 212f;
        if (!any)
        {
            card.Icon("keys", card.W / 2f - 28f, y + 10f, 56f);
            card.Text(LM.Get("ai_ruler_unset"), 0f, y + 76f, card.W, 26f, ShellColors.Text, 16f, TextAnchor.MiddleCenter);
            card.Text(LM.Get("ai_ruler_unset_tip"), 0f, y + 102f, card.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            card.Button(LM.Get("ai_ruler_go_set"), card.W / 2f - 60f, y + 136f, 120f, 36f, ModSettingsWindow.OpenScribe);
            return null;
        }
        // 用哪一家：填好了的里头挑，各国可以不同
        card.Text(LM.Get("ai_ruler_model"), 0f, y, card.W, 22f, ShellColors.Muted, 14f);
        y += 24f;
        float at = 0f;
        ScribeProvider now = AiRuler.ProviderOf(terms);
        foreach (ScribeProvider provider in ScribeArchive.Rules.providers.Where(ScribeSettings.Current.ReadyOf))
        {
            Pane cell = card.Cell(at, y, 44f, 44f, provider.id == now.id);
            cell.Picture(AiRulerBadge.Picture(provider.id, "on"), 5f, 5f, 34f, 34f);
            string id = provider.id;
            cell.Hit(0f, 0f, 44f, 44f, () => Do(() => terms.provider = id), provider.name.Length > 0 ? provider.name : LM.Get("scribe_provider_" + id),
                ScribeSettings.Current.AccountOf(provider).model);
            at += 48f;
            if (at + 44f <= card.W) continue;
            at = 0f;
            y += 48f;
        }
        if (at > 0f) y += 48f;
        card.Text(ScribeSettings.Current.AccountOf(now).model, 0f, y, card.W, 22f, ShellColors.Cyan, 14f);
        y += 30f;
        if (!active)
        {
            string note = seat?.stopped == "budget" ? "ai_ruler_stopped_budget" : !room ? "ai_ruler_full" : null;
            if (note != null) card.Paragraph(0f, y, card.W, string.Format(LM.Get(note), Rules.most_realms), ShellColors.Orange, 14f);
            return null;
        }
        card.Line(0f, y, card.W, "calendar", LM.Get("ai_ruler_tip_next"), AiRulerBadge.NextText(seat), ShellColors.Gold);
        card.Line(0f, y + 32f, card.W, "edict", LM.Get("ai_ruler_asks"), string.Format(LM.Get("ai_ruler_times"), seat.asks), ShellColors.Text);
        y += 72f;
        card.Fill(0f, y, card.W, 2f, ShellColors.Rule);
        y += 10f;
        if (AiRuler.Thinking(seat))
        {
            IconMotion.Attach(card.Icon("brush", card.W / 2f - 28f, y, 56f), IconMotion.Kind.Write);
            card.Text(LM.Get("ai_ruler_thinking"), 0f, y + 60f, card.W, 26f, ShellColors.Cyan, 16f, TextAnchor.MiddleCenter);
            clock = card.Text(Seconds(), 0f, y + 86f, card.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            card.Button(LM.Get("ai_ruler_stop"), card.W / 2f - 55f, y + 114f, 110f, 34f, () => AiRuler.Stop(), true);
        }
        else if (seat.failed.Length > 0)
        {
            card.Icon("broken_chain", card.W / 2f - 28f, y, 56f);
            string why = LM.Get(seat.failed is "garbled" or "unset" ? "ai_ruler_failed_" + seat.failed : "scribe_failed_" + seat.failed);
            if (seat.failed_status > 0) why += " " + seat.failed_status;
            card.Text(why, 0f, y + 60f, card.W, 26f, ShellColors.Red, 15f, TextAnchor.MiddleCenter);
            card.Text(LM.Get("ai_ruler_failed_tip"), 0f, y + 86f, card.W, 22f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            card.Button(LM.Get("ai_ruler_recall"), 0f, y + 114f, half, 34f, () => Do(() => AiRuler.Recall(seat)), true);
            card.Button(LM.Get("ai_ruler_again"), half + 6f, y + 114f, half, 34f, () => AiRuler.AskNow(seat), false, AiRuler.Ask == null);
        }
        else
            card.Button(LM.Get("ai_ruler_ask_now"), card.W / 2f - 75f, y + 10f, 150f, 36f, () => AiRuler.AskNow(seat), true, AiRuler.Ask == null,
                LM.Get("ai_ruler_ask_now"), LM.Get("ai_ruler_ask_now_tip"));
        return clock;
    }

    public static string Yuan(double value) => value.ToString(value < 10d ? "0.00" : "0.0", global::System.Globalization.CultureInfo.InvariantCulture);

    // 额度是各国共用的：相隔几年、总额多少、已花多少
    private void DrawBudget(Pane card, AiRulerSeat terms, AiRulerSeat seat)
    {
        ScribeSettings settings = ScribeSettings.Current;
        AiBudgetKind kind = AiRuler.KindOf(AiRuler.ProviderOf(terms));
        string wan = LM.Get("scribe_wan");
        void Save(Action action) => Do(() =>
        {
            action();
            ScribeSettings.Save();
        });
        card.Text(LM.Get("ai_ruler_interval"), 0f, 2f, 70f, 26f);
        card.Stepper(card.W - 140f, 2f, 140f, string.Format(LM.Get("ai_ruler_years"), terms.interval),
            terms.interval > 1 ? () => Do(() => terms.interval--) : null, terms.interval < Rules.interval_most ? () => Do(() => terms.interval++) : null);
        float y = 40f;
        if (kind == AiBudgetKind.Free) card.Empty("cash_coins", LM.Get("ai_ruler_free"));
        else if (kind == AiBudgetKind.Prepaid)
        {
            // 充值的没有另设的额度，余额就是
            double rest = Math.Max(0d, settings.relay_left);
            const int radius = 31;
            const float side = (2 * radius + 6) * 2f;
            float share = settings.relay_total > 0d ? Mathf.Clamp01((float)(rest / settings.relay_total)) : 0f, left = (card.W - side) / 2f;
            card.Text(LM.Get("relay_left"), 0f, y, card.W, 26f);
            y += 38f;
            card.Pie(new (float, Color32, Sprite)[] { (share, share < 0.2f ? ShellColors.Red : ShellColors.Gold, null), (1f - share, ShellColors.Trough, null) }, left, y + 4f, radius, 23);
            card.Text(settings.relay_left < 0d ? "…" : Yuan(RelayRules.Shown(rest)), left, y + 46f, side, 28f, ShellColors.Gold, 20f, TextAnchor.MiddleCenter);
            card.Text("/ " + string.Format(LM.Get("ai_ruler_yuan"), Yuan(settings.relay_total)), left, y + 73f, side, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            card.Text(LM.Get("ai_ruler_budget_end"), 0f, y + side + 10f, card.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        }
        else
        {
            bool money = kind == AiBudgetKind.Money;
            card.Text(LM.Get("ai_ruler_budget"), 0f, y, 70f, 26f);
            card.Hit(0f, y, 70f, 26f, null, LM.Get("ai_ruler_budget"), LM.Get("ai_ruler_budget_tip"));
            if (money)
                card.Stepper(card.W - 140f, y, 140f, string.Format(LM.Get("ai_ruler_yuan"), settings.ai_budget.ToString("0.#")),
                    settings.ai_budget > Rules.budget_step ? () => Save(() => settings.ai_budget -= Rules.budget_step) : null,
                    settings.ai_budget < Rules.budget_most ? () => Save(() => settings.ai_budget += Rules.budget_step) : null);
            else
                card.Stepper(card.W - 140f, y, 140f, ScribeRules.Count(settings.ai_token_budget, wan),
                    settings.ai_token_budget > Rules.token_budget_step ? () => Save(() => settings.ai_token_budget -= Rules.token_budget_step) : null,
                    settings.ai_token_budget < Rules.token_budget_most ? () => Save(() => settings.ai_token_budget += Rules.token_budget_step) : null, "token");
            y += 38f;
            float share = Mathf.Clamp01(money ? (float)(settings.ai_spent / Math.Max(0.01f, settings.ai_budget))
                : settings.ai_tokens / (float)Math.Max(1L, settings.ai_token_budget));
            const int radius = 31;
            const float side = (2 * radius + 6) * 2f;
            float left = (card.W - side) / 2f;
            card.Pie(new (float, Color32, Sprite)[] { (share, share > 0.8f ? ShellColors.Red : ShellColors.Gold, null), (1f - share, ShellColors.Trough, null) },
                left, y + 4f, radius, 23);
            card.Text(money ? Yuan(settings.ai_spent) : ScribeRules.Count(settings.ai_tokens, wan), left, y + 46f, side, 28f, ShellColors.Gold, 20f, TextAnchor.MiddleCenter);
            card.Text("/ " + (money ? string.Format(LM.Get("ai_ruler_yuan"), settings.ai_budget.ToString("0.#")) : ScribeRules.Count(settings.ai_token_budget, wan)),
                left, y + 73f, side, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            y += side + 10f;
            card.Text(LM.Get("ai_ruler_budget_end"), 0f, y, card.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        }
        y = card.H - 238f;
        card.Fill(0f, y - 6f, card.W, 2f, ShellColors.Rule);
        card.Line(0f, y, card.W, "edict", LM.Get("ai_ruler_asks_all"), string.Format(LM.Get("ai_ruler_times"), settings.ai_asks), ShellColors.Text);
        card.Line(0f, y + 32f, card.W, "envoy", LM.Get("ai_ruler_sent"), ScribeRules.Count(settings.ai_sent, wan), ShellColors.Text);
        card.Line(0f, y + 64f, card.W, "brush", LM.Get("ai_ruler_received"), ScribeRules.Count(settings.ai_received, wan), ShellColors.Text);
        if (seat != null && kind is (AiBudgetKind.Money or AiBudgetKind.Prepaid))
            card.Line(0f, y + 96f, card.W, "cash_coins", LM.Get("ai_ruler_cost_here"), string.Format(LM.Get("ai_ruler_yuan"), Yuan(seat.cost)), ShellColors.Text);
        card.Button(LM.Get("ai_ruler_reset"), 0f, card.H - 100f, card.W, 34f, AiRuler.ResetUsage, true, settings.ai_asks > 0, LM.Get("ai_ruler_reset"), LM.Get("ai_ruler_reset_tip"));
        card.Button(LM.Get("ai_ruler_go_set"), 0f, card.H - 60f, card.W, 34f, ModSettingsWindow.OpenScribe, true);
        if (kind != AiBudgetKind.Free) card.Text(LM.Get("ai_ruler_auto_cost"), 0f, card.H - 22f, card.W, 20f, ShellColors.Orange, 13f, TextAnchor.MiddleCenter);
    }

    // 交出去之前讲明：多久一问、额度多少、往后自动花费
    private void DrawConfirm(Pane page, float top, Kingdom realm)
    {
        AiRulerSeat terms = Terms(AiRulerBook.Of(realm));
        ScribeSettings settings = ScribeSettings.Current;
        ScribeProvider provider = AiRuler.ProviderOf(terms);
        const float width = 520f, height = 360f;
        Pane card = page.Card((page.W - width) / 2f, top + (page.H - top - height) / 2f, width, height, realm.GetKingdomName(), "imperial_seal", null, true);
        card.Picture(AiRulerBadge.Picture(provider.id, "on"), card.W / 2f - 44f, 6f, 88f, 88f);
        card.Text(string.Format(LM.Get("ai_ruler_confirm"), PersonName(terms.person)), 0f, 104f, card.W, 32f, ShellColors.Gold, 20f, TextAnchor.MiddleCenter);
        string cost = AiRuler.KindOf(provider) switch
        {
            AiBudgetKind.Free => LM.Get("ai_ruler_free"),
            AiBudgetKind.Prepaid => string.Format(LM.Get("relay_confirm"), settings.relay_left < 0d ? "…" : Yuan(RelayRules.Shown(settings.relay_left))),
            AiBudgetKind.Money => string.Format(LM.Get("ai_ruler_confirm_money"), settings.ai_budget.ToString("0.#"), Yuan(settings.ai_spent)),
            _ => string.Format(LM.Get("ai_ruler_confirm_tokens"), ScribeRules.Count(settings.ai_token_budget, LM.Get("scribe_wan")))
        };
        card.Paragraph(20f, 146f, card.W - 40f, string.Format(LM.Get("ai_ruler_confirm_tip"), terms.interval) + "\n" + cost + "\n" + LM.Get("ai_ruler_confirm_sent"), ShellColors.Text, 15f);
        card.Button(LM.Get("ai_ruler_never_mind"), card.W / 2f - 150f, card.H - 48f, 140f, 38f, () =>
        {
            _asking = false;
            _redraw();
        }, true);
        card.Button(LM.Get("ai_ruler_hand_over"), card.W / 2f + 10f, card.H - 48f, 140f, 38f, () =>
        {
            _asking = false;
            _terms = null;
            AiRuler.Entrust(realm, terms);
            AiRulerBook.Touch();
        });
    }

    // ───────── 决策 ─────────
    private void DrawRecord(Pane page, float top, Kingdom realm, AiRulerSeat seat)
    {
        const float list = 290f, gap = 8f;
        float tall = page.H - top, left = list + gap, wide = page.W - left;
        if (seat == null || seat.decisions.Count == 0)
        {
            page.Card(0f, top, page.W, tall).Empty("edict", LM.Get("ai_ruler_record_none"));
            return;
        }
        int count = seat.decisions.Count;
        if (_picked < 0 || _picked >= count) _picked = count - 1;
        Pane years = page.Card(0f, top, list, tall, LM.Get("ai_ruler_years_all"), "tablet", count.ToString());
        int pages = (count + Rows - 1) / Rows;
        _page = Mathf.Clamp(_page, 0, pages - 1);
        for (int i = 0; i < Rows; i++)
        {
            int index = count - 1 - _page * Rows - i;
            if (index < 0) break;
            AiRulerDecision past = seat.decisions[index];
            Pane cell = years.Cell(0f, i * 60f, years.W, 55f, index == _picked);
            cell.Text(past.title.Length > 0 ? past.title : LM.Get("ai_ruler_quiet"), 10f, 3f, years.W - 20f, 26f, index == _picked ? ShellColors.Gold : ShellColors.Text);
            cell.Text(past.era, 10f, 29f, years.W - 100f, 22f, ShellColors.Cyan, 13f);
            float at = years.W - 10f;
            for (int d = past.deeds.Count - 1; d >= 0; d--)
            {
                at -= 18f;
                cell.Text(past.deeds[d].done ? "✓" : "✗", at, 28f, 18f, 22f, past.deeds[d].done ? ShellColors.Green : ShellColors.Red, 15f, TextAnchor.MiddleCenter);
            }
            cell.Hit(0f, 0f, years.W, 55f, () =>
            {
                _picked = index;
                _redraw();
            });
        }
        if (pages > 1)
            years.Pager(years.W, years.H - 26f, _page, pages, to =>
            {
                _page = to;
                _redraw();
            });

        AiRulerDecision made = seat.decisions[_picked];
        Pane reason = page.Card(left, top, wide, 190f, made.era, "brush");
        float mark = ScribeDesk.Mark(reason, reason.W, 0f);
        reason.Text(made.title, 88f, 0f, reason.W - 96f - mark, 28f, ShellColors.Gold, 18f);
        reason.Avatar(realm.RulerPerson(), 2f, 4f, 72f, null, null, realm);
        Pane words = reason.Scroll(88f, 32f, reason.W - 88f, reason.H - 58f, ShellText.HeightOf(made.reason, reason.W - 100f, 16f), "ai_ruler_reason");
        words.Paragraph(0f, 0f, reason.W - 100f, made.reason, ShellColors.Text, 16f);
        reason.Text($"{LM.Get("ai_ruler_cause_" + made.cause)} · {made.model}", 88f, reason.H - 22f, reason.W - 88f, 20f, ShellColors.Muted, 13f);

        Pane deeds = page.Card(left, top + 198f, wide, 266f, LM.Get("ai_ruler_deeds"), "edict", LM.Get("ai_ruler_deeds_tip"));
        if (made.deeds.Count == 0) deeds.Empty("sun", LM.Get("ai_ruler_no_deeds"));
        for (int i = 0; i < made.deeds.Count; i++) DrawDeed(deeds, i * 73f, made.deeds[i]);

        Pane since = page.Card(left, top + 472f, wide, tall - 472f, LM.Get("ai_ruler_since"), "calendar", made.era);
        var rows = new (string icon, string key, long then, long now)[]
        {
            ("city", "ai_ruler_cities", made.cities, WarSituation.SideCities(realm)), ("cash_coins", "ai_ruler_money", made.money, realm.GetMoney()),
            ("helmet", "ai_ruler_army", made.army, WarSituation.SideWarriors(realm)), ("people", "ai_ruler_heart", made.heart, AiRulerBrief.Heart(realm))
        };
        float box = (since.W - 3f * gap) / 4f;
        for (int i = 0; i < rows.Length; i++)
        {
            (string icon, string key, long then, long now) = rows[i];
            Pane cell = since.Cell(i * (box + gap), 0f, box, since.H);
            float mid = since.H / 2f;
            cell.Icon(icon, box / 2f - 21f, mid - 66f, 42f);
            cell.Text(LM.Get(key), 0f, mid - 20f, box, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            cell.Text($"{Short(then)} › {Short(now)}", 0f, mid + 4f, box, 28f, now > then ? ShellColors.Green : now < then ? ShellColors.Red : ShellColors.Text, 18f,
                TextAnchor.MiddleCenter);
        }
    }

    private static string Short(long value) => Math.Abs(value) < 10000 ? value.ToString() : ScribeRules.Count(value, LM.Get("scribe_wan"));

    private static string DeedIcon(string act) => act switch
    {
        "declare" => "swords", "peace" => "hands", "ally" or "leave_alliance" or "pact" => "embassy", "marry" => "phoenix", "access_short" => "token", "gift" => "money_bag",
        "trade_war" or "trade_peace" or "trade" => "market", "tax" => "cash_coins", "rule" or "propose" => "hu", "affair" => "minister", "heir" => "crown", _ => "edict"
    };

    // 这件事说的是什么：战争目标、换到哪档、怎么批的
    private static string DeedText(AiRulerDeed deed)
    {
        string arrow = deed.to.Length > 0 ? $"{deed.from} › {deed.to}" : deed.value.Length > 0 && deed.from.Length > 0 ? $"{deed.from} › {deed.value}" : deed.from;
        return deed.act switch
        {
            "declare" => Enum.TryParse(deed.value, out WarGoal goal) ? WarGoalSystem.Name(goal) : "",
            "gift" or "peace" => deed.to,
            "rule" => deed.target + " · " + LM.Get("ai_ruler_ruling_" + deed.value),
            "affair" => deed.target + " · " + LM.Get("court_affair_o_" + deed.value),
            "propose" => deed.target,
            "heir" => deed.from.Length > 0 ? $"{deed.from} › {deed.target}" : deed.target,
            _ => arrow
        };
    }

    public static string DeedLine(AiRulerDeed deed) =>
        LM.Get("ai_ruler_act_" + deed.act) + " " + (AiRulerBook.Rules.Find(deed.act)?.target == true ? deed.target : DeedText(deed));

    private static void DrawDeed(Pane card, float y, AiRulerDeed deed)
    {
        Pane cell = card.Cell(0f, y, card.W, 67f);
        Color32 tone = deed.done ? ShellColors.Green : ShellColors.Red;
        cell.Fill(0f, 4f, 4f, 59f, tone);
        cell.Icon(DeedIcon(deed.act), 16f, 19f);
        cell.Text(LM.Get("ai_ruler_act_" + deed.act), 54f, 0f, 110f, 67f, ShellColors.Text, 17f);
        float x = 168f, end = card.W - 210f;
        if (AiRulerBook.Rules.Find(deed.act)?.target == true)
        {
            Kingdom target = World.world.kingdoms.get(deed.target_id);
            if (target?.data != null && !target.isRekt())
            {
                cell.Flag(target, x, 20f, 40f);
                x += 50f;
            }
            float wide = Mathf.Min(Pane.TextWidth(deed.target) + 8f, end - x);
            cell.Text(deed.target, x, 0f, wide, 67f);
            x += wide + 8f;
        }
        string text = DeedText(deed);
        cell.Text(text, x, 0f, end - x, 67f, ShellColors.Gold, 15f);
        if (Pane.TextWidth(text, 15f) > end - x) cell.Hit(x, 0f, end - x, 67f, null, LM.Get("ai_ruler_act_" + deed.act), text);
        cell.Text((deed.done ? "✓ " : "✗ ") + LM.Get(deed.done ? "ai_ruler_done" : "ai_ruler_undone"), card.W - 206f, deed.done ? 0f : 8f, 194f, deed.done ? 67f : 26f, tone, 16f,
            TextAnchor.MiddleRight);
        if (!deed.done) cell.Text(LM.Get(deed.why), card.W - 206f, 34f, 194f, 24f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
    }
}
