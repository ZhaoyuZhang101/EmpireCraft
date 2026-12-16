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
    // 变了就重画的数(不给就看 AI 执政的)、跳秒的字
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
        watch._time = time;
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
        if (_clock == null || _time == null || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.5f;
        _clock.Text = _time();
    }
}

// 「AI 执政」(参考稿 pa03~pa05)：国情窗口、帝国窗口左栏的一页，三面——
//   · 托付：左是君主与交不交，中是性格、职权，右是用度；没填接口、托付之前、在想、没有回话各有各的样子；
//   · 方略：几年之略走到哪一步、图上所图之地、平日照它行军开战、每月怎么分钱；
//   · 决策：历年办了什么、为什么、成没成，到今天国力涨落
public sealed class AiRulerPage
{
    private static readonly string[] Persons = { "hero", "keeper", "schemer", "fool" };
    private static readonly (string id, string icon)[] Powers =
    {
        ("diplomacy", "envoy"), ("war", "swords"), ("drill", "shield"), ("court", "hu"), ("heir", "crown"), ("policy", "governance"),
        ("tax", "cash_coins"), ("relief", "wheat"), ("build", "houses"), ("name", "flag"), ("reform", "bamboo"), ("move", "city")
    };
    private static readonly (string id, string power, string icon, Color32 color)[] Pots =
    {
        ("army", "drill", "shield", ShellColors.Red), ("build", "build", "houses", ShellColors.Gold), ("relief", "relief", "wheat", ShellColors.Green), ("keep", "", "cash_coins", ShellColors.Cyan)
    };
    private const int Rows = 10, Entrust = 0, Course = 1, Record = 2;
    private const float Gap = 10f;

    private readonly Action _redraw;
    private int _face;
    private bool _asking;
    private int _page, _picked = -1;
    private long _shown = -1L;
    // 没交出去之前先在这上头选好
    private AiRulerSeat _terms;

    public AiRulerPage(Action redraw) => _redraw = redraw;

    private static AiRulerRules Rules => AiRulerBook.Rules;

    public void Reset()
    {
        _face = Entrust;
        _asking = false;
        _page = 0;
        _picked = -1;
        _terms = null;
    }

    private static string Seconds(AiRulerSeat seat) => string.Format(LM.Get("ai_ruler_seconds"), (int)(AiRuler.AskOf(seat)?.Seconds ?? 0d));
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
        if (_face == Course && AiRulerCourse.Running(seat?.plan)) facts.Add(("calendar", string.Format(LM.Get("ai_ruler_plan_left"), AiRulerCourse.YearsLeft(seat.plan)), ShellColors.Text, null));
        if (_face == Record && seat != null) facts.Add(("edict", string.Format(LM.Get("ai_ruler_times"), seat.decisions.Count), ShellColors.Text, LM.Get("ai_ruler_record")));
        float top = RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[]
        {
            (LM.Get("ai_ruler_entrust"), _face == Entrust, () => Turn(Entrust)), (LM.Get("ai_ruler_strategy"), _face == Course, () => Turn(Course)),
            (LM.Get("ai_ruler_record"), _face == Record, () => Turn(Record))
        }, facts.ToArray());
        PixelLabel clock = null;
        if (_face == Record) DrawRecord(page, top, realm, seat);
        else if (_face == Course) DrawCourse(page, top, realm, seat);
        else if (_asking && !active) DrawConfirm(page, top, realm);
        else clock = DrawEntrust(page, top, realm, seat, active);
        AiRulerWatch.Attach(page, _redraw, clock, null, () => Seconds(seat));
    }

    private void Turn(int face)
    {
        _face = face;
        _asking = false;
        _redraw();
    }

    // ───────── 托付 ─────────
    private AiRulerSeat Terms(AiRulerSeat old)
    {
        ScribeSettings settings = ScribeSettings.Current;
        _terms ??= new AiRulerSeat
        {
            person = old?.person ?? "hero", powers = old?.powers.ToList() ?? Rules.powers.Except(Rules.powers_off).ToList(), interval = old?.interval ?? Rules.interval_years,
            provider = old?.provider ?? settings.provider, most = Rules.Most(old?.most ?? 0), spend = Rules.Spend(old?.spend ?? 0)
        };
        // 每回都看：中途去设置里填了别家，回来就用那家
        if (!settings.ReadyOf(AiRuler.ProviderOf(_terms))) _terms.provider = settings.Chosen?.id ?? settings.provider;
        return _terms;
    }

    private PixelLabel DrawEntrust(Pane page, float top, Kingdom realm, AiRulerSeat seat, bool active)
    {
        const float who = 268f, side = 246f;
        AiRulerSeat terms = active ? seat : Terms(seat);
        bool any = ScribeSettings.Current.Chosen != null || active && ScribeSettings.Current.ReadyOf(AiRuler.ProviderOf(seat));
        float tall = page.H - top, left = who + Gap, middle = page.W - who - side - 2f * Gap;
        PixelLabel clock = DrawWho(page.Card(0f, top, who, tall, LM.Get("ai_ruler_reign"), "crown", null, active), realm, seat, terms, active, any);

        const float nature = 146f;
        Pane card = page.Card(left, top, middle, nature, LM.Get("ai_ruler_person"), "people");
        float wide = (card.W - 3f * 6f) / 4f;
        for (int i = 0; i < Persons.Length; i++)
        {
            string id = Persons[i];
            card.Tile(i * (wide + 6f), 0f, wide, card.H, PersonIcon(id), PersonName(id), null, null, terms.person == id, true, () => Do(() => terms.person = id),
                LM.Get($"ai_ruler_person_{id}_tip"), 56f);
        }

        Pane duty = page.Card(left, top + nature + Gap, middle, tall - nature - Gap, LM.Get("ai_ruler_powers"), "edict",
            $"{Powers.Count(power => terms.Holds(power.id))} / {Powers.Length}", true);
        const float cellTall = 74f;
        wide = (duty.W - 2f * 8f) / 3f;
        for (int i = 0; i < Powers.Length; i++)
        {
            (string id, string icon) = Powers[i];
            bool on = terms.Holds(id);
            Pane cell = duty.Cell(i % 3 * (wide + 8f), i / 3 * (cellTall + 8f), wide, cellTall);
            cell.Icon(icon, 10f, (cellTall - 28f) / 2f, 28f, !on);
            cell.Text(LM.Get("ai_ruler_power_" + id), 44f, 0f, wide - 98f, cellTall, on ? ShellColors.Text : ShellColors.Muted);
            cell.Hit(0f, 0f, wide - 56f, cellTall, null, LM.Get("ai_ruler_power_" + id), LM.Get($"ai_ruler_power_{id}_tip"));
            cell.Toggle(wide - 52f, (cellTall - 22f) / 2f, on, () => Do(() =>
            {
                if (!terms.powers.Remove(id)) terms.powers.Add(id);
            }));
        }
        duty.Text(LM.Get("ai_ruler_powers_rest"), 0f, duty.H - 24f, duty.W, 22f, ShellColors.Muted, 14f);

        DrawBudget(page.Card(page.W - side, top, side, tall, LM.Get("ai_ruler_usage"), "cash_coins"), terms, seat);
        return clock;
    }

    private PixelLabel DrawWho(Pane card, Kingdom realm, AiRulerSeat seat, AiRulerSeat terms, bool active, bool any)
    {
        PixelLabel clock = null;
        PersonView ruler = realm.RulerPerson();
        ScribeProvider now = AiRuler.ProviderOf(terms);
        card.Avatar(ruler, card.W / 2f - 62f, 8f, 124f, null, null, realm);
        if (active)
        {
            card.Picture(AiRulerBadge.Picture(seat), card.W / 2f + 34f, 96f, 42f, 42f);
            card.Hit(card.W / 2f + 34f, 96f, 42f, 42f, null, Named(now), ScribeSettings.Current.AccountOf(now).model);
        }
        card.Text(ruler.Alive ? ruler.Name : LM.Get("label_none"), 0f, 138f, card.W, 30f, ShellColors.Gold, 20f, TextAnchor.MiddleCenter);
        card.Text(realm.GetKingdomFullName() + (ruler.Alive ? " · " + string.Format(LM.Get("realm_age"), ruler.Age) : ""), 0f, 168f, card.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        bool room = AiRuler.Serving < Rules.most_realms;
        string before = LM.Get("ai_ruler_as_before"), over = LM.Get("ai_ruler_hand_over");
        float chips = Pane.TextWidth(before, 15f) + Pane.TextWidth(over, 15f) + 40f;
        card.Chips((card.W - chips) / 2f, 200f, (before, !active, active ? () => Do(() => AiRuler.Recall(seat)) : null), (over, active, !active && any && room ? () =>
        {
            _asking = true;
            _redraw();
        } : null));

        float y = 240f;
        if (!any)
        {
            card.Icon("keys", card.W / 2f - 28f, y + 20f, 56f);
            card.Text(LM.Get("ai_ruler_unset"), 0f, y + 86f, card.W, 26f, ShellColors.Text, 16f, TextAnchor.MiddleCenter);
            card.Text(LM.Get("ai_ruler_unset_tip"), 0f, y + 112f, card.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            card.Button(LM.Get("ai_ruler_go_set"), card.W / 2f - 60f, y + 146f, 120f, 36f, ModSettingsWindow.OpenScribe);
            return null;
        }
        // 用哪一家：填好的不止一家才列出来挑，各国可以不同
        List<ScribeProvider> ready = ScribeArchive.Rules.providers.Where(ScribeSettings.Current.ReadyOf).ToList();
        if (ready.Count > 1 || !active)
        {
            int columns = Mathf.Max(1, Mathf.FloorToInt((card.W + 4f) / 44f));
            float row = Mathf.Min(ready.Count, columns) * 44f - 4f;
            for (int i = 0; i < ready.Count; i++)
            {
                ScribeProvider provider = ready[i];
                Pane cell = card.Cell((card.W - row) / 2f + i % columns * 44f, y + i / columns * 44f, 40f, 40f, provider.id == now.id);
                cell.Picture(AiRulerBadge.Picture(provider.id, "on"), 4f, 4f, 32f, 32f);
                string id = provider.id;
                cell.Hit(0f, 0f, 40f, 40f, () => Do(() => terms.provider = id), Named(provider), ScribeSettings.Current.AccountOf(provider).model);
            }
            y += (ready.Count + columns - 1) / columns * 44f + 6f;
        }
        card.Fill(0f, y, card.W, 2f, ShellColors.Rule);
        y += 8f;
        card.IconText("title", LM.Get("ai_ruler_strategy"), 0f, y, ShellColors.Gold);
        if (!string.IsNullOrEmpty(seat?.strategy))
        {
            card.Text(string.Format(LM.Get("ai_ruler_set_at"), seat.strategy_era), 100f, y, card.W - 100f, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            float words = Mathf.Min(ShellText.HeightOf(seat.strategy, card.W - 24f, 16f), 150f);
            Pane box = card.Cell(0f, y + 36f, card.W, words + 20f);
            box.Text(seat.strategy, 12f, 10f, card.W - 24f, words, ShellColors.Text, 16f, TextAnchor.UpperLeft, true);
            box.Hit(0f, 0f, box.W, box.H, () => Turn(Course), LM.Get("ai_ruler_strategy"), seat.strategy);
            y += words + 64f;
        }
        else
        {
            card.Text(LM.Get("ai_ruler_strategy_none"), 0f, y + 36f, card.W, 24f, ShellColors.Muted, 15f);
            y += 70f;
        }
        float foot = card.H - 66f;
        if (!active)
        {
            string note = seat?.stopped == "budget" ? "ai_ruler_stopped_budget" : !room ? "ai_ruler_full" : null;
            if (note != null) card.Paragraph(0f, foot + 20f, card.W, string.Format(LM.Get(note), Rules.most_realms), ShellColors.Orange, 14f);
            return null;
        }
        float half = (card.W - 6f) / 2f, middle = Mathf.Max(y, y + (foot - y - 148f) / 2f);
        if (AiRuler.Thinking(seat))
        {
            IconMotion.Attach(card.Icon("brush", card.W / 2f - 28f, middle, 56f), IconMotion.Kind.Write);
            card.Text(LM.Get("ai_ruler_thinking"), 0f, middle + 60f, card.W, 26f, ShellColors.Cyan, 16f, TextAnchor.MiddleCenter);
            clock = card.Text(Seconds(seat), 0f, middle + 86f, card.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            card.Button(LM.Get("ai_ruler_stop"), card.W / 2f - 55f, middle + 114f, 110f, 34f, () => AiRuler.Stop(seat), true);
        }
        else if (seat.failed.Length > 0)
        {
            card.Icon("broken_chain", card.W / 2f - 28f, middle, 56f);
            string why = LM.Get(seat.failed is "garbled" or "unset" ? "ai_ruler_failed_" + seat.failed : "scribe_failed_" + seat.failed);
            if (seat.failed_status > 0) why += " " + seat.failed_status;
            card.Text(why, 0f, middle + 60f, card.W, 26f, ShellColors.Red, 15f, TextAnchor.MiddleCenter);
            card.Text(LM.Get("ai_ruler_failed_tip"), 0f, middle + 86f, card.W, 22f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            card.Button(LM.Get("ai_ruler_recall"), 0f, middle + 114f, half, 34f, () => Do(() => AiRuler.Recall(seat)), true);
            card.Button(LM.Get("ai_ruler_again"), half + 6f, middle + 114f, half, 34f, () => AiRuler.AskNow(seat));
        }
        else
            card.Button(LM.Get("ai_ruler_ask_now"), card.W / 2f - 75f, foot - 52f, 150f, 36f, () => AiRuler.AskNow(seat), true, true,
                LM.Get("ai_ruler_ask_now"), LM.Get("ai_ruler_ask_now_tip"));
        card.Line(0f, foot, card.W, "calendar", LM.Get("ai_ruler_next"), AiRulerBadge.NextText(seat), ShellColors.Gold);
        card.Line(0f, foot + 34f, card.W, "edict", LM.Get("ai_ruler_made"), string.Format(LM.Get("ai_ruler_times"), seat.decisions.Count), ShellColors.Text);
        return clock;
    }

    private static string Named(ScribeProvider provider) => provider.name.Length > 0 ? provider.name : LM.Get("scribe_provider_" + provider.id);

    public static string Yuan(double value) => value.ToString(value < 10d ? "0.00" : "0.0", global::System.Globalization.CultureInfo.InvariantCulture);

    // 上头三行是这一国的：多久一问、一回几件、动用国库几成；底下的额度各国共用
    private void DrawBudget(Pane card, AiRulerSeat terms, AiRulerSeat seat)
    {
        ScribeSettings settings = ScribeSettings.Current;
        AiBudgetKind kind = AiRuler.KindOf(AiRuler.ProviderOf(terms));
        string wan = LM.Get("scribe_wan");
        float y = 0f;
        void Step(string icon, string label, string value, bool less, bool more, Action<int> turn, string tip)
        {
            Pane row = card.Cell(0f, y, card.W, 50f);
            row.Icon(icon, 8f, 11f);
            row.Text(label, 42f, 0f, 46f, 50f);
            row.Hit(0f, 0f, 88f, 50f, null, label, tip);
            row.Stepper(card.W - 128f, 12f, 120f, value, less ? () => turn(-1) : null, more ? () => turn(1) : null);
            y += 56f;
        }
        Step("calendar", LM.Get("ai_ruler_interval"), string.Format(LM.Get("ai_ruler_years"), terms.interval), terms.interval > 1, terms.interval < Rules.interval_most,
            by => Do(() => terms.interval += by), LM.Get("ai_ruler_interval_tip"));
        int most = Rules.Most(terms.most), spend = Rules.Spend(terms.spend);
        Step("edict", LM.Get("ai_ruler_each"), string.Format(LM.Get("ai_ruler_each_of"), most), most > 1, most < Rules.acts_most, by => Do(() => terms.most = most + by), LM.Get("ai_ruler_each_tip"));
        Step("money_bag", LM.Get("ai_ruler_spend"), string.Format(LM.Get("ai_ruler_spend_of"), spend), spend > 1, spend < Rules.spend_most, by => Do(() => terms.spend = spend + by),
            LM.Get("ai_ruler_spend_tip"));
        void Save(Action action) => Do(() =>
        {
            action();
            ScribeSettings.Save();
        });
        bool money = kind == AiBudgetKind.Money;
        if (money)
            Step("cash_coins", LM.Get("ai_ruler_budget"), string.Format(LM.Get("ai_ruler_yuan"), settings.ai_budget.ToString("0.#")), settings.ai_budget > Rules.budget_step, settings.ai_budget < Rules.budget_most,
                by => Save(() => settings.ai_budget += by * Rules.budget_step), LM.Get("ai_ruler_budget_tip"));
        else if (kind == AiBudgetKind.Tokens)
            Step("cash_coins", LM.Get("ai_ruler_budget"), ScribeRules.Count(settings.ai_token_budget, wan), settings.ai_token_budget > Rules.token_budget_step, settings.ai_token_budget < Rules.token_budget_most,
                by => Save(() => settings.ai_token_budget += by * Rules.token_budget_step), "token\n" + LM.Get("ai_ruler_budget_tip"));

        y = card.H - 214f;
        if (kind == AiBudgetKind.Free) card.Text(LM.Get("ai_ruler_free"), 0f, y, card.W, 24f, ShellColors.Muted, 14f);
        else
        {
            // 充值的没有另设的额度，余额就是
            (string label, string value, float share) = kind switch
            {
                AiBudgetKind.Prepaid => (LM.Get("relay_left"), (settings.relay_left < 0d ? "…" : "¥" + Yuan(RelayRules.Shown(Math.Max(0d, settings.relay_left)))) + " / " + Yuan(settings.relay_total),
                    settings.relay_total > 0d ? (float)(Math.Max(0d, settings.relay_left) / settings.relay_total) : 0f),
                AiBudgetKind.Money => (LM.Get("ai_ruler_spent"), $"¥{Yuan(settings.ai_spent)} / {settings.ai_budget:0.#}", (float)(settings.ai_spent / Math.Max(0.01f, settings.ai_budget))),
                _ => (LM.Get("ai_ruler_spent"), ScribeRules.Count(settings.ai_tokens, wan) + " / " + ScribeRules.Count(settings.ai_token_budget, wan), settings.ai_tokens / (float)Math.Max(1L, settings.ai_token_budget))
            };
            card.Text(label, 0f, y, 80f, 24f, ShellColors.Muted, 14f);
            card.Text(value, 80f, y, card.W - 80f, 24f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            share = Mathf.Clamp01(share);
            card.Bar(0f, y + 28f, card.W, 8f, (share, (kind == AiBudgetKind.Prepaid ? share < 0.2f : share > 0.8f) ? ShellColors.Red : ShellColors.Gold));
            card.Hit(0f, y, card.W, 38f, null, label, LM.Get("ai_ruler_budget_end"));
        }
        card.Line(0f, y + 44f, card.W, "edict", LM.Get("ai_ruler_asks_all"), string.Format(LM.Get("ai_ruler_times"), settings.ai_asks), ShellColors.Text,
            $"{LM.Get("ai_ruler_sent")} {ScribeRules.Count(settings.ai_sent, wan)}\n{LM.Get("ai_ruler_cached")} {ScribeRules.Count(settings.ai_cached, wan)}\n{LM.Get("ai_ruler_received")} {ScribeRules.Count(settings.ai_received, wan)}");
        if (kind is AiBudgetKind.Money or AiBudgetKind.Prepaid)
        {
            // 一年约花多少：照这一国问过的平均数与相隔几年算；加问的另算在问过的里头
            string each = seat is { asks: > 0 } ? "¥" + Yuan(seat.cost / seat.asks / Math.Max(1, terms.interval)) : "—";
            card.Line(0f, y + 76f, card.W, "brush", LM.Get("ai_ruler_a_year"), each, ShellColors.Text,
                seat == null ? null : $"{LM.Get("ai_ruler_cost_here")} ¥{Yuan(seat.cost)}\n{LM.Get("ai_ruler_asks")} {string.Format(LM.Get("ai_ruler_times"), seat.asks)}");
        }
        float half = (card.W - 6f) / 2f;
        card.Button(LM.Get("ai_ruler_reset"), 0f, card.H - 96f, half, 34f, AiRuler.ResetUsage, true, settings.ai_asks > 0, LM.Get("ai_ruler_reset"), LM.Get("ai_ruler_reset_tip"));
        card.Button(LM.Get("ai_ruler_go_set"), half + 6f, card.H - 96f, half, 34f, ModSettingsWindow.OpenScribe, true);
        if (kind != AiBudgetKind.Free) card.Text(LM.Get("ai_ruler_auto_cost"), 0f, card.H - 48f, card.W, 22f, ShellColors.Orange, 13f, TextAnchor.MiddleCenter);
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

    // ───────── 方略 ─────────
    private void DrawCourse(Pane page, float top, Kingdom realm, AiRulerSeat seat)
    {
        AiRulerPlan plan = seat?.plan;
        float tall = page.H - top;
        if (plan == null)
        {
            page.Card(0f, top, page.W, tall).Empty("title", LM.Get("ai_ruler_plan_none"));
            return;
        }
        const float steps = 146f, right = 400f;
        bool running = seat.active && AiRulerCourse.Running(plan);
        string years = ScribeSettings.Current.Language == "en" ? plan.years.ToString() : CorpsSystem.Chinese(plan.years);
        Pane course = page.Card(0f, top, page.W, steps, string.Format(LM.Get("ai_ruler_plan_of"), years), "title",
            string.Format(LM.Get("ai_ruler_set_at"), plan.era) + (running ? "" : " · " + LM.Get("ai_ruler_plan_over")), running);
        int now = AiRulerCourse.Current(plan), count = plan.steps.Count;
        float wide = (course.W - (count - 1) * 8f) / count;
        for (int i = 0; i < count; i++)
        {
            AiRulerStep step = plan.steps[i];
            bool on = running && i == now;
            (float share, string text) = AiRulerCourse.Progress(realm, step);
            Pane cell = course.Cell(i * (wide + 8f), 0f, wide, course.H, on);
            string state = step.done ? "✓ " + LM.Get("ai_ruler_step_done") : LM.Get(on ? "ai_ruler_step_now" : i == count - 1 ? "ai_ruler_step_last" : "ai_ruler_step_next");
            float room = Pane.TextWidth(state, 14f) + 4f;
            cell.Icon(StepIcon(step.kind), 10f, 8f, 28f, !step.done && !on);
            cell.Text(AiRulerCourse.NameOf(step), 46f, 8f, wide - 60f - room, 28f, on ? ShellColors.Gold : step.done ? ShellColors.Text : ShellColors.Muted, 17f);
            cell.Text(state, wide - room - 10f, 8f, room, 28f, step.done ? ShellColors.Green : on ? ShellColors.Cyan : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            string line = step.name.Length == 0 ? text : text.Length == 0 ? step.name : step.name + " · " + text;
            cell.Text(line, 12f, 38f, wide - 24f, 22f, ShellColors.Muted, 14f);
            if (on && step.kind != "other") cell.Bar(12f, course.H - 16f, wide - 24f, 8f, (share, ShellColors.Gold));
            cell.Hit(0f, 0f, wide, course.H, null, AiRulerCourse.NameOf(step), line);
        }

        top += steps + Gap;
        tall -= steps + Gap;
        var first = Alive(plan.first);
        Pane land = page.Card(0f, top, page.W - right - Gap, tall, LM.Get("ai_ruler_on_map"), "globe", first.Count > 0 ? LM.Get("ai_ruler_on_map_tip") : null);
        ShellMap.Realms(land, 0f, 0f, land.W, land.H, "ai_course:" + realm.id, new HashSet<Kingdom> { realm }, LM.Get("mini_map_zoom_hint"), kingdom => kingdom.GetKingdomFullName(),
            kingdom => KingdomOverviewWindow.Open(kingdom), first);

        float left = page.W - right;
        const float rules = 208f;
        bool war = running && seat.Holds("war");
        Pane daily = page.Card(left, top, right, rules, LM.Get("ai_ruler_daily"), "shield", LM.Get(war ? "ai_ruler_daily_tip" : "ai_ruler_daily_off"), war);
        var rows = new (string icon, string key, List<Kingdom> who, Color32 color, string tip)[]
        {
            ("swords", "ai_ruler_first", first, ShellColors.Red, LM.Get("ai_ruler_first_tip")), ("hands", "ai_ruler_spare", Alive(plan.spare), ShellColors.Green, LM.Get("ai_ruler_spare_tip")),
            ("eye", "ai_ruler_guard", Alive(plan.guard), ShellColors.Orange, string.Format(LM.Get("ai_ruler_guard_tip"), Mathf.RoundToInt(Rules.guard_share * 10f)))
        };
        float line2 = (daily.H - 12f) / 3f;
        for (int i = 0; i < rows.Length; i++)
        {
            (string icon, string key, List<Kingdom> who, Color32 color, string tip) = rows[i];
            Pane row = daily.Cell(0f, i * (line2 + 6f), daily.W, line2);
            row.Icon(icon, 10f, (line2 - 28f) / 2f, 28f, !war);
            row.Text(LM.Get(key), 46f, 0f, 46f, line2, ShellColors.Muted);
            float x = 96f;
            foreach (Kingdom other in who)
            {
                Kingdom realmOf = other;
                row.Flag(other, x, (line2 - 24f) / 2f, 36f, () => KingdomOverviewWindow.Open(realmOf));
                x += 44f;
            }
            if (who.Count == 0) row.Text("—", x, 0f, 40f, line2, ShellColors.Muted);
            else row.Text(tip, x, 0f, daily.W - x - 12f, line2, war ? color : ShellColors.Muted, 15f, TextAnchor.MiddleRight);
        }

        Pane purse = page.Card(left, top + rules + Gap, right, tall - rules - Gap, LM.Get("ai_ruler_split"), "cash_coins", LM.Get("ai_ruler_split_tip"));
        purse.Bar(0f, 0f, purse.W, 16f, Pots.Select(pot => (AiRulerCourse.Share(plan, pot.id) / 100f, pot.color)).ToArray());
        float each = (purse.H - 26f) / Pots.Length;
        for (int i = 0; i < Pots.Length; i++)
        {
            (string id, string power, string icon, Color32 color) = Pots[i];
            float y = 26f + i * each;
            // 没交出去的职权，这一份不替它花
            bool on = running && (power.Length == 0 || seat.Holds(power));
            purse.Fill(0f, y, 3f, each - 6f, color);
            purse.Icon(icon, 10f, y + (each - 34f) / 2f, 28f, !on);
            purse.Text(LM.Get("ai_ruler_pot_" + id), 46f, y, 150f, each - 6f, on ? ShellColors.Text : ShellColors.Muted);
            if (on && power.Length > 0 && seat.pots.TryGetValue(id, out double held) && held >= 1d)
                purse.Text(string.Format(LM.Get("ai_ruler_pot_held"), Short((long)held)), 180f, y, purse.W - 240f, each - 6f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            purse.Text(AiRulerCourse.Share(plan, id) + "%", purse.W - 56f, y, 56f, each - 6f, on ? ShellColors.Text : ShellColors.Muted, 16f, TextAnchor.MiddleRight);
            purse.Hit(0f, y, purse.W, each - 6f, null, LM.Get("ai_ruler_pot_" + id), LM.Get(on ? $"ai_ruler_pot_{id}_tip" : "ai_ruler_pot_off"));
        }
    }

    private static List<Kingdom> Alive(IEnumerable<long> ids) =>
        ids.Select(id => World.world.kingdoms.get(id)).Where(other => other?.data != null && !other.isRekt()).ToList();

    private static string StepIcon(string kind) => kind switch { "friend" => "hands", "take" => "swords", "rest" => "wheat", "arm" => "shield", "calm" => "people", _ => "flag" };

    // ───────── 决策 ─────────
    private void DrawRecord(Pane page, float top, Kingdom realm, AiRulerSeat seat)
    {
        const float list = 268f;
        float tall = page.H - top, left = list + Gap, wide = page.W - left;
        if (seat == null || seat.decisions.Count == 0)
        {
            page.Card(0f, top, page.W, tall).Empty("edict", LM.Get("ai_ruler_record_none"));
            return;
        }
        int count = seat.decisions.Count;
        if (_picked < 0 || _picked >= count) _picked = count - 1;
        Pane years = page.Card(0f, top, list, tall, LM.Get("ai_ruler_years_all"), "tablet", string.Format(LM.Get("ai_ruler_times"), count));
        int pages = (count + Rows - 1) / Rows;
        _page = Mathf.Clamp(_page, 0, pages - 1);
        for (int i = 0; i < Rows; i++)
        {
            int index = count - 1 - _page * Rows - i;
            if (index < 0) break;
            AiRulerDecision past = seat.decisions[index];
            Pane cell = years.Cell(0f, i * 59f, years.W, 54f, index == _picked);
            const float era = 72f;
            cell.Text(past.era, 8f, 0f, era, 54f, ShellColors.Cyan, 13f);
            cell.Text(past.title.Length > 0 ? past.title : LM.Get("ai_ruler_quiet"), era + 14f, 4f, years.W - era - 20f, 24f, index == _picked ? ShellColors.Gold : ShellColors.Text);
            for (int d = 0; d < past.deeds.Count; d++)
                cell.Text(past.deeds[d].done ? "✓" : "✗", era + 14f + d * 17f, 28f, 17f, 22f, past.deeds[d].done ? ShellColors.Green : ShellColors.Red, 15f);
            cell.Hit(0f, 0f, years.W, 54f, () =>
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
        const float why = 128f, after = 112f;
        Pane reason = page.Card(left, top, wide, why, made.era + " · " + LM.Get("ai_ruler_reason"), "brush", null, true);
        ScribeDesk.Mark(reason, reason.W, -36f);
        reason.Avatar(realm.RulerPerson(), 0f, 2f, 66f, null, null, realm);
        reason.Picture(AiRulerBadge.Picture(seat), 44f, 44f, 28f, 28f);
        reason.Hit(0f, 2f, 72f, 70f, null, LM.Get("ai_ruler_cause_" + made.cause), made.model);
        float said = ShellText.HeightOf(made.reason, reason.W - 96f, 16f);
        reason.Scroll(82f, 0f, reason.W - 82f, reason.H, said, "ai_ruler_reason").Paragraph(0f, 0f, reason.W - 96f, made.reason, ShellColors.Text, 16f);

        Pane deeds = page.Card(left, top + why + Gap, wide, tall - why - after - 2f * Gap, LM.Get("ai_ruler_deeds"), "edict", LM.Get("ai_ruler_deeds_tip"));
        if (made.deeds.Count == 0) deeds.Empty("sun", LM.Get("ai_ruler_no_deeds"));
        float row = (deeds.H + 6f) / Mathf.Max(5, made.deeds.Count);
        for (int i = 0; i < made.deeds.Count; i++) DrawDeed(deeds, i * row, row - 6f, made.deeds[i], realm);

        Pane since = page.Card(left, page.H - after, wide, after, LM.Get("ai_ruler_since"), "calendar");
        var rows = new (string icon, string key, long then, long now)[]
        {
            ("city", "ai_ruler_cities", made.cities, WarSituation.SideCities(realm)), ("cash_coins", "ai_ruler_money", made.money, realm.GetMoney()),
            ("helmet", "ai_ruler_army", made.army, WarSituation.SideWarriors(realm)), ("people", "ai_ruler_heart", made.heart, AiRulerBrief.Heart(realm))
        };
        float box = (since.W - 3f * 6f) / 4f;
        for (int i = 0; i < rows.Length; i++)
        {
            (string icon, string key, long then, long now) = rows[i];
            Pane cell = since.Cell(i * (box + 6f), 0f, box, since.H);
            float mid = since.H / 2f;
            cell.Icon(icon, 10f, mid - 14f);
            cell.Text(LM.Get(key), 48f, mid - 22f, box - 54f, 20f, ShellColors.Muted, 14f);
            string old = Short(then) + " › ";
            float at = Pane.TextWidth(old);
            cell.Text(old, 48f, mid - 2f, at + 2f, 24f);
            cell.Text(Short(now), 48f + at, mid - 2f, box - 54f - at, 24f, now > then ? ShellColors.Green : now < then ? ShellColors.Red : ShellColors.Text);
        }
    }

    private static string Short(long value) => Math.Abs(value) < 10000 ? value.ToString() : ScribeRules.Count(value, LM.Get("scribe_wan"));

    private static string DeedIcon(string act) => act switch
    {
        "declare" => "swords", "peace" => "hands", "ally" or "leave_alliance" or "pact" => "embassy", "marry" => "phoenix", "access_short" or "access_long" => "token", "gift" => "money_bag",
        "protect" => "shield", "take_tribute" or "tribute" => "envoy", "end_tribute" or "release_vassal" => "broken_chain", "vassalize" => "chain",
        "trade_war" or "trade_peace" or "trade" or "union_in" => "market", "tax" => "cash_coins", "rule" or "propose" => "hu", "affair" or "appoint" or "dismiss" or "chief" => "minister", "heir" => "crown",
        "refit" or "raise" => "shield", "arm" => "sword", "relief" => "wheat", "flourish" => "houses", "road" => "road_connect", "settle" => "wall",
        "realm_name" or "realm_suffix" or "flag" => "flag", "era_name" => "calendar", "city_name" or "move_capital" or "add_jing" or "remove_jing" or "set_zhili" => "city",
        "scheme" => "brush", "research" => "compass", "decree" or "institute" or "sinicize" => "bamboo", "retreat" => "city", "surname" => "gentry", _ => "edict"
    };

    // 这件事说的是什么：战争目标、换到哪档、怎么批的、改成什么名字
    private static string DeedText(AiRulerDeed deed)
    {
        string arrow = deed.to.Length > 0 ? $"{deed.from} › {deed.to}" : deed.value.Length > 0 && deed.from.Length > 0 ? $"{deed.from} › {deed.value}" : deed.from;
        string With(string text, string more) => more.Length == 0 ? text : text + " · " + more;
        return deed.act switch
        {
            "declare" => Enum.TryParse(deed.value, out WarGoal goal) ? WarGoalSystem.Name(goal) : "",
            "gift" or "peace" => deed.to,
            "rule" => deed.target + " · " + LM.Get("ai_ruler_ruling_" + deed.value),
            "affair" => deed.target + " · " + LM.Get("court_affair_o_" + deed.value),
            "propose" or "sinicize" or "retreat" or "relief" or "raise" or "flourish" or "road" or "research" or "institute" or "chief" or "move_capital" or "add_jing" or "remove_jing" or "set_zhili" => deed.target,
            "settle" => With(deed.target, LM.Get("ai_ruler_settle_" + deed.value)),
            "decree" => LM.Get("ai_ruler_decree_" + deed.value),
            "scheme" => With(deed.target, deed.to),
            "appoint" => With(deed.target, deed.to),
            "dismiss" => With(deed.target, deed.from),
            "heir" => deed.from.Length > 0 ? $"{deed.from} › {deed.target}" : deed.target,
            // 没改成的写想改成什么
            "realm_name" or "realm_suffix" or "era_name" or "city_name" or "surname" => deed.to.Length > 0 && deed.from.Length > 0 ? arrow : deed.value,
            "flag" => "",
            _ => arrow
        };
    }

    public static string DeedLine(AiRulerDeed deed) =>
        LM.Get("ai_ruler_act_" + deed.act) + " " + (AiRulerBook.Rules.Find(deed.act)?.target == true ? deed.target : DeedText(deed));

    private static void DrawDeed(Pane card, float y, float tall, AiRulerDeed deed, Kingdom realm)
    {
        const float outcome = 214f;
        Pane cell = card.Cell(0f, y, card.W, tall);
        string name = LM.Get("ai_ruler_act_" + deed.act);
        cell.Icon(DeedIcon(deed.act), 12f, (tall - 28f) / 2f);
        cell.Text(name, 50f, 0f, 78f, tall, ShellColors.Text, 17f);
        float x = 132f, end = card.W - outcome - 16f;
        if (AiRulerBook.Rules.Find(deed.act)?.target == true)
        {
            Kingdom target = World.world.kingdoms.get(deed.target_id);
            if (target?.data != null && !target.isRekt())
            {
                cell.Flag(target, x, (tall - 24f) / 2f, 36f);
                x += 46f;
            }
            float wide = Mathf.Min(Pane.TextWidth(deed.target) + 8f, end - x);
            cell.Text(deed.target, x, 0f, wide, tall);
            x += wide + 4f;
        }
        else if (deed.act == "flag" && deed.done) cell.Flag(realm, x, (tall - 24f) / 2f, 36f);
        string text = DeedText(deed);
        if (end - x > 20f) cell.Text(text, x, 0f, end - x, tall, ShellColors.Gold, 15f);
        if (text.Length > 0 && Pane.TextWidth(text, 15f) > end - x) cell.Hit(x, 0f, Mathf.Max(20f, end - x), tall, null, name, text);
        // 成了的写花了多少、得了什么；没成的写缘由
        string result = deed.done ? "✓ " + (deed.spent > 0L ? string.Format(LM.Get("ai_ruler_paid"), Short(deed.spent)) : LM.Get("ai_ruler_done")) : "✗ " + LM.Get("ai_ruler_undone");
        string small = deed.done ? deed.gain : deed.note.Length > 0 ? deed.note : LM.Get(deed.why);
        float mid = tall / 2f, right = card.W - outcome - 12f;
        cell.Text(result, right, small.Length > 0 ? mid - 22f : 0f, outcome, small.Length > 0 ? 22f : tall, deed.done ? ShellColors.Green : ShellColors.Red, 16f, TextAnchor.MiddleRight);
        if (small.Length > 0) cell.Text(small, right, mid, outcome, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
    }
}
