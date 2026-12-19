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
        watch._stamp = stamp ?? (() => AiRulerBook.Revision * 2 + (AiLedger.Busy ? 1 : 0));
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

// 「AI 执政」(参考稿 pa03~pa05、pb01~pb03)：国情窗口、帝国窗口左栏的一页，四面——
//   · 托付：左是君主与交不交，中是性格、挡位(放权几成、写得多细)、职权，右是用度；没填接口、托付之前、在想、没有回话各有各的样子；
//   · 方略：几年之略走到哪一步、图上所图之地、平日照它行军开战、每月怎么分钱；
//   · 成效：说过要办的每一件，眼下多少、要多少，是成了、停滞还是落空，卡在哪；
//   · 决策：历年办了什么、当时什么形势、每件事为什么办、后来怎样，历年国力走势
public sealed partial class AiRulerPage
{
    private static readonly string[] Persons = { "self", "hero", "keeper", "schemer", "fool" };
    private static readonly (string id, string icon)[] Powers =
    {
        ("diplomacy", "envoy"), ("war", "swords"), ("drill", "shield"), ("court", "hu"), ("heir", "crown"), ("policy", "governance"),
        ("tax", "cash_coins"), ("relief", "wheat"), ("build", "houses"), ("name", "flag"), ("reform", "bamboo"), ("move", "city")
    };
    private static readonly (string id, string power, string icon, Color32 color)[] Pots =
    {
        ("army", "drill", "shield", ShellColors.Red), ("build", "build", "houses", ShellColors.Gold), ("relief", "relief", "wheat", ShellColors.Green), ("keep", "", "cash_coins", ShellColors.Cyan)
    };
    private static readonly string[] Freedoms = { "strict", "usual", "free", "sole" }, Details = { "brief", "usual", "full" }, Filters = { "all", "war", "pact", "rule" }, Views = { "reason", "then", "later", "court" };
    private const int Rows = 8, Entrust = 0, Course = 1, Result = 2, Record = 3, Mind = 4, Oracle = 5, Aides = 6, Letters = 7;
    private const float Gap = 10f;

    private readonly Action _redraw;
    private int _face;
    private bool _asking;
    private int _page, _picked = -1, _filter, _view, _goals, _state;
    private long _shown = -1L;
    // 没交出去之前先在这上头选好
    private AiRulerSeat _terms;

    public AiRulerPage(Action redraw) => _redraw = redraw;

    private static AiRulerRules Rules => AiRulerBook.Rules;

    public void Reset()
    {
        _face = Entrust;
        _asking = false;
        _page = _filter = _view = _goals = _state = 0;
        _picked = -1;
        _terms = null;
    }

    private static string Seconds(AiRulerSeat seat) => string.Format(LM.Get("ai_ruler_seconds"), (int)(AiRuler.AskOf(seat)?.Seconds ?? 0d));
    public static string PersonName(string id) => LM.Get("ai_ruler_person_" + id);
    public static string PersonIcon(string id) => id switch { "self" => "people", "hero" => "sword", "keeper" => "wall", "schemer" => "brush", _ => "wine" };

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
        List<AiRulerGoal> goals = _face == Result && seat != null ? AiRulerTally.Goals(seat, realm) : null;
        if (goals != null) facts.Add(("crown", string.Format(LM.Get("ai_ruler_goal_sum"), goals.Count(goal => goal.Track.state == AiRulerTrack.Done), goals.Count), ShellColors.Green, null));
        if (_face == Record && seat != null) facts.Add(("edict", string.Format(LM.Get("ai_ruler_times"), seat.decisions.Count), ShellColors.Text, LM.Get("ai_ruler_record")));
        // 生气几页：有过托付、总开关开着才摆
        bool lively = seat != null && AiRulerLife.On;
        if (!lively && _face >= Mind) _face = Entrust;
        LivelyFacts(facts, seat, realm);
        var tabs = new List<(string, bool, UnityEngine.Events.UnityAction)> { (LM.Get("ai_ruler_entrust"), _face == Entrust, () => Turn(Entrust)) };
        if (lively) tabs.AddRange(new (string, bool, UnityEngine.Events.UnityAction)[]
        {
            (LM.Get("ai_ruler_mind"), _face == Mind, () => Turn(Mind)), (LM.Get("ai_ruler_oracle"), _face == Oracle, () => Turn(Oracle)), (LM.Get("ai_ruler_aides"), _face == Aides, () => Turn(Aides))
        });
        tabs.AddRange(new (string, bool, UnityEngine.Events.UnityAction)[]
        {
            (LM.Get("ai_ruler_strategy"), _face == Course, () => Turn(Course)), (LM.Get("ai_ruler_result"), _face == Result, () => Turn(Result)), (LM.Get("ai_ruler_record"), _face == Record, () => Turn(Record))
        });
        if (lively) tabs.Add((LM.Get("ai_ruler_letters"), _face == Letters, () => Turn(Letters)));
        float top = RealmShell.Head(page, tabs.ToArray(), facts.ToArray());
        PixelLabel clock = null;
        if (_face == Mind) DrawMind(page, top, realm, seat);
        else if (_face == Oracle) DrawOracle(page, top, realm, seat);
        else if (_face == Aides) DrawAides(page, top, realm, seat);
        else if (_face == Letters) DrawLetters(page, top, realm, seat);
        else if (_face == Record) DrawRecord(page, top, realm, seat);
        else if (_face == Result) DrawResult(page, top, realm, seat, goals);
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
            person = old?.person ?? "self", mind = old?.mind ?? true, council = old?.council ?? true, omens = old?.omens ?? true, edicts = old?.edicts ?? true,
            story = old?.story ?? true, retinue = old?.retinue ?? true, powers = old?.powers.ToList() ?? Rules.powers.Except(Rules.powers_off).ToList(), interval = old?.interval ?? Rules.interval_years,
            provider = old?.provider ?? settings.provider, most = Rules.Most(old?.most ?? 0), spend = Rules.Spend(old?.spend ?? 0),
            freedom = old?.freedom ?? 0, detail = old?.detail ?? 0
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

        const float nature = 146f, gear = 178f;
        Pane card = page.Card(left, top, middle, nature, LM.Get("ai_ruler_person"), "people");
        float wide = (card.W - (Persons.Length - 1) * 6f) / Persons.Length;
        for (int i = 0; i < Persons.Length; i++)
        {
            string id = Persons[i];
            card.Tile(i * (wide + 6f), 0f, wide, card.H, PersonIcon(id), PersonName(id), null, null, terms.person == id, true, () => Do(() => terms.person = id),
                LM.Get($"ai_ruler_person_{id}_tip"), 56f);
        }

        DrawGear(page, left, top + nature + Gap, middle, gear, terms);

        float at = top + nature + gear + 2f * Gap;
        Pane duty = page.Card(left, at, middle, page.H - at, LM.Get("ai_ruler_powers"), "edict",
            $"{Powers.Count(power => terms.Holds(power.id))} / {Powers.Length}", true);
        float cellTall = Mathf.Min(62f, (duty.H + 8f) / Mathf.Ceil(Powers.Length / 3f) - 8f);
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

        DrawBudget(page.Card(page.W - side, top, side, tall, LM.Get("ai_ruler_usage"), "cash_coins"), terms, seat);
        return clock;
    }

    // 挡位：放权越高，一回办得越多、花得越多、门槛越低；详略管写多细。右上是换到这一挡每问约花多少
    private void DrawGear(Pane page, float x, float y, float width, float height, AiRulerSeat terms)
    {
        (double cost, long tokens) = AiRuler.Each(terms);
        string each = cost > 0d ? "¥" + Yuan(cost) : tokens > 0L ? ScribeRules.Count(tokens, LM.Get("scribe_wan")) + " token" : LM.Get("ai_ruler_gear_free");
        Pane card = page.Card(x, y, width, height, LM.Get("ai_ruler_gear"), "compass", string.Format(LM.Get("ai_ruler_gear_each"), each), true);
        const float label = 46f;
        float tall = (card.H - 8f) / 2f;
        void Line(float at, string title, string[] names, int now, Func<int, string> tip, Action<int> set)
        {
            card.Text(title, 0f, at, label, tall, ShellColors.Muted);
            float wide = (card.W - label - (names.Length - 1) * 8f) / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                int level = i + 1;
                bool on = level == now;
                Pane cell = card.Cell(label + i * (wide + 8f), at, wide, tall, on);
                cell.Text(LM.Get(names[i]), 4f, tall / 2f - 23f, wide - 8f, 24f, on ? ShellColors.Gold : ShellColors.Text, 17f, TextAnchor.MiddleCenter);
                float dots = names.Length * 12f - 4f;
                for (int dot = 0; dot < names.Length; dot++)
                    cell.Fill((wide - dots) / 2f + dot * 12f, tall / 2f + 9f, 8f, 8f, dot < level ? ShellColors.Gold : ShellColors.Trough);
                cell.Hit(0f, 0f, wide, tall, () => Do(() => set(level)), LM.Get(names[i]), tip(level));
            }
        }
        string Free(int level)
        {
            AiRulerFreedom free = Rules.Freedom(level);
            string text = string.Format(LM.Get("ai_ruler_freedom_tip"), free.acts, free.spend, free.tax, free.name_years);
            if (free.opinion != 0) text += "\n" + string.Format(LM.Get(free.opinion > 0 ? "ai_ruler_freedom_tight" : "ai_ruler_freedom_loose"), Math.Abs(free.opinion));
            return free.summon > 0 ? text + "\n" + string.Format(LM.Get("ai_ruler_freedom_summon"), free.summon) : text;
        }
        int freedom = AiRulerRules.Level(terms.freedom, Freedoms.Length), detail = AiRulerRules.Level(terms.detail, Details.Length);
        Line(0f, LM.Get("ai_ruler_freedom"), Freedoms.Select(id => "ai_ruler_freedom_" + id).ToArray(), freedom, Free, level => AiRuler.Regear(terms, level, detail));
        Line(tall + 8f, LM.Get("ai_ruler_detail"), Details.Select(id => "ai_ruler_detail_" + id).ToArray(), detail, level => LM.Get($"ai_ruler_detail_{Details[level - 1]}_tip"), level => AiRuler.Regear(terms, freedom, level));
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

    public static string Yuan(double value) => AiRulerRules.Yuan(value);

    private static int Percent(long part, long whole) => whole <= 0L ? 0 : Mathf.RoundToInt(100f * part / whole);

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

        // 生气开关摆在设定与余额之间的空处(中间一栏已被职权占满)
        DrawLively(card, y + 2f, card.H - 254f, terms);
        y = card.H - 246f;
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
        // 用度看板(用户 2026-12-20 选「用量看板」)：共问几次(悬停看每回平均与上一回)、命中缓存几成、一年约花多少(悬停分执政、问对、修史)
        long asks = Math.Max(1, settings.ai_asks);
        AiRulerDecision last = seat?.decisions.LastOrDefault(made => made.sent > 0L);
        string lastAsk = last == null ? "" : "\n" + string.Format(LM.Get("ai_ruler_last_ask"), ScribeRules.Count(last.sent, wan), Percent(last.cached, last.sent),
            ScribeRules.Count(last.received, wan), last.cost > 0d ? "¥" + Yuan(last.cost) : "—");
        card.Line(0f, y + 44f, card.W, "edict", LM.Get("ai_ruler_asks_all"), string.Format(LM.Get("ai_ruler_times"), settings.ai_asks), ShellColors.Text,
            $"{LM.Get("ai_ruler_sent")} {ScribeRules.Count(settings.ai_sent, wan)}\n{LM.Get("ai_ruler_cached")} {ScribeRules.Count(settings.ai_cached, wan)}\n{LM.Get("ai_ruler_received")} {ScribeRules.Count(settings.ai_received, wan)}\n" +
            string.Format(LM.Get("ai_ruler_each_ask"), ScribeRules.Count(settings.ai_sent / asks, wan), ScribeRules.Count(settings.ai_received / asks, wan)) + lastAsk);
        float hit = settings.ai_sent > 0L ? Mathf.Clamp01(settings.ai_cached / (float)settings.ai_sent) : 0f;
        card.Meter(0f, y + 76f, card.W, "eye", LM.Get("ai_ruler_hit"), hit, hit >= 0.6f ? ShellColors.Green : ShellColors.Gold,
            settings.ai_sent > 0L ? Percent(settings.ai_cached, settings.ai_sent) + "%" : "—", tip: LM.Get("ai_ruler_hit_tip"));
        if (kind is AiBudgetKind.Money or AiBudgetKind.Prepaid)
        {
            // 一年约花多少：照这一国问过的平均数与相隔几年算；加问的另算在问过的里头
            string each = seat is { asks: > 0 } ? "¥" + Yuan(seat.cost / seat.asks / Math.Max(1, terms.interval)) : "—";
            double ruled = Math.Max(0d, settings.ai_cost - settings.audience_cost);
            string split = string.Format(LM.Get("ai_ruler_split_rule"), Yuan(ruled)) + "\n" + string.Format(LM.Get("ai_ruler_split_audience"), Yuan(settings.audience_cost), settings.audience_asks) +
                           "\n" + string.Format(LM.Get("ai_ruler_split_scribe"), Yuan(settings.scribe_cost));
            card.Line(0f, y + 108f, card.W, "brush", LM.Get("ai_ruler_a_year"), each, ShellColors.Text,
                (seat == null ? "" : $"{LM.Get("ai_ruler_cost_here")} ¥{Yuan(seat.cost)}\n{LM.Get("ai_ruler_asks")} {string.Format(LM.Get("ai_ruler_times"), seat.asks)}\n\n") + split);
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

    // ───────── 成效 ─────────
    private static (string key, string icon, Color32 color, Color32 bar) Look(int state) => state switch
    {
        AiRulerTrack.Done => ("done", "crown", ShellColors.Green, ShellColors.For), AiRulerTrack.Stalled => ("stalled", "compass", ShellColors.Orange, ShellColors.Orange),
        AiRulerTrack.Failed => ("failed", "broken_chain", ShellColors.Red, ShellColors.Against), _ => ("going", "calendar", ShellColors.Cyan, ShellColors.Gold)
    };

    private void DrawResult(Pane page, float top, Kingdom realm, AiRulerSeat seat, List<AiRulerGoal> goals)
    {
        float tall = page.H - top;
        if (goals == null || goals.Count == 0)
        {
            page.Card(0f, top, page.W, tall).Empty("crown", LM.Get("ai_ruler_goal_none"));
            return;
        }
        const float list = 268f, row = 58f;
        Pane sum = page.Card(0f, top, list, tall, LM.Get("ai_ruler_goal_tally"), "tablet");
        int[] states = { AiRulerTrack.Done, AiRulerTrack.Going, AiRulerTrack.Stalled, AiRulerTrack.Failed };
        bool Is(AiRulerGoal goal, int state) => goal.Track.state == state || state == AiRulerTrack.Going && goal.Track.state == 0;
        for (int i = 0; i < states.Length; i++)
        {
            int state = states[i];
            (string key, string icon, Color32 color, _) = Look(state);
            Pane cell = sum.Cell(0f, i * 62f, sum.W, 56f, _state == state);
            cell.Icon(icon, 12f, 14f);
            cell.Text(LM.Get("ai_ruler_goal_" + key), 52f, 0f, 120f, 56f, ShellColors.Muted);
            cell.Text(goals.Count(goal => Is(goal, state)).ToString(), sum.W - 80f, 0f, 68f, 56f, color, 22f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, sum.W, 56f, () => Filter(_state == state ? 0 : state));
        }
        List<string> stuck = AiRulerTally.Stuck(goals);
        if (stuck.Count > 0)
        {
            string text = string.Join("\n", stuck);
            float room = sum.H - 256f - 36f, words = ShellText.HeightOf(text, sum.W - 24f, 15f), high = Mathf.Min(room, words + 20f), y = sum.H - high;
            sum.IconText("edict", LM.Get("ai_ruler_goal_stuck"), 0f, y - 36f, ShellColors.Gold);
            Pane box = sum.Cell(0f, y, sum.W, high);
            box.Scroll(12f, 10f, sum.W - 24f, high - 20f, words, "ai_ruler_stuck").Paragraph(0f, 0f, sum.W - 24f, text, ShellColors.Text, 15f);
        }

        Pane card = page.Card(list + Gap, top, page.W - list - Gap, tall, LM.Get("ai_ruler_goal_said"), "edict", string.Format(LM.Get("ai_ruler_each_of"), goals.Count), true);
        (string, bool, UnityEngine.Events.UnityAction) Chip(string key, int state) => (LM.Get(key), _state == state, () => Filter(state));
        card.Chips(0f, 0f, Chip("ai_ruler_goal_all", 0), Chip("ai_ruler_goal_going", AiRulerTrack.Going), Chip("ai_ruler_goal_stalled", AiRulerTrack.Stalled), Chip("ai_ruler_goal_done", AiRulerTrack.Done),
            Chip("ai_ruler_goal_failed", AiRulerTrack.Failed));
        card.Text(LM.Get("ai_ruler_goal_tip"), card.W - 260f, 0f, 260f, 30f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        List<AiRulerGoal> shown = _state == 0 ? goals : goals.Where(goal => Is(goal, _state)).ToList();
        int rows = Mathf.Max(1, Mathf.FloorToInt((card.H - 38f - 30f) / (row + 6f))), pages = Mathf.Max(1, (shown.Count + rows - 1) / rows);
        _goals = Mathf.Clamp(_goals, 0, pages - 1);
        for (int i = 0; i < rows && _goals * rows + i < shown.Count; i++) DrawGoal(card, 38f + i * (row + 6f), row, shown[_goals * rows + i], realm);
        card.Pager((card.W + 110f) / 2f, card.H - 26f, _goals, pages, to =>
        {
            _goals = to;
            _redraw();
        });
    }

    private void Filter(int state)
    {
        _state = state;
        _goals = 0;
        _redraw();
    }

    private static void DrawGoal(Pane card, float y, float tall, AiRulerGoal goal, Kingdom realm)
    {
        const float title = 216f, status = 108f;
        (string key, _, Color32 color, Color32 bar) = Look(goal.Track.state);
        Pane cell = card.Cell(0f, y, card.W, tall);
        cell.Icon(goal.Step != null ? StepIcon(goal.Step.kind) : DeedIcon(goal.Deed.act), 12f, (tall - 28f) / 2f);
        string name = AiRulerTally.TitleOf(goal);
        cell.Text(name, 52f, 5f, title, 26f, ShellColors.Text, 17f);
        cell.Text(goal.Source, 52f, 31f, title, 20f, ShellColors.Muted, 14f);
        float left = 52f + title + 12f, middle = cell.W - left - status - 24f, want = goal.Want.Length > 0 ? Mathf.Min(Pane.TextWidth(goal.Want, 14f) + 6f, middle / 2f) : 0f;
        cell.Text(goal.Now, left, 8f, middle - want - 6f, 22f, ShellColors.Text, 15f);
        if (want > 0f) cell.Text(goal.Want, left + middle - want, 8f, want, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        cell.Bar(left, 34f, middle, 9f, (Mathf.Clamp01(goal.Share), bar));
        string mark = goal.Track.state switch { AiRulerTrack.Done => "✓ ", AiRulerTrack.Failed => "✗ ", _ => "" };
        cell.Text(mark + LM.Get("ai_ruler_goal_" + key), cell.W - status - 12f, 5f, status, 26f, color, 16f, TextAnchor.MiddleRight);
        cell.Text(goal.When, cell.W - status - 12f, 31f, status, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        var tip = new List<string> { goal.Now };
        if (goal.Deed?.reason.Length > 0) tip.Add(goal.Deed.reason);
        if (goal.Why.Length > 0 && goal.Why != goal.Now) tip.Add(goal.Why);
        cell.Hit(0f, 0f, cell.W, tall, null, name, string.Join("\n", tip.Where(line => line.Length > 0)));
    }

    // ───────── 决策 ─────────
    // 这一回里有没有战事、交涉、政事
    private static bool Within(AiRulerDecision made, int filter) => filter == 0 || made.deeds.Any(deed => (Rules.Find(deed.act)?.power switch { "war" or "drill" => 1, "diplomacy" => 2, _ => 3 }) == filter);

    private void DrawRecord(Pane page, float top, Kingdom realm, AiRulerSeat seat)
    {
        const float list = 268f;
        float tall = page.H - top, left = list + Gap, wide = page.W - left;
        if (seat == null || seat.decisions.Count == 0)
        {
            page.Card(0f, top, page.W, tall).Empty("edict", LM.Get("ai_ruler_record_none"));
            return;
        }
        List<int> shown = Enumerable.Range(0, seat.decisions.Count).Where(i => Within(seat.decisions[i], _filter)).Reverse().ToList();
        int count = shown.Count;
        if (_picked < 0 || _picked >= seat.decisions.Count) _picked = seat.decisions.Count - 1;
        Pane years = page.Card(0f, top, list, tall, LM.Get("ai_ruler_years_all"), "tablet", string.Format(LM.Get("ai_ruler_times"), count));
        years.Chips(0f, 0f, Filters.Select((id, i) => (LM.Get("ai_ruler_filter_" + id), _filter == i, (UnityEngine.Events.UnityAction)(() =>
        {
            _filter = i;
            _page = 0;
            List<int> left2 = Enumerable.Range(0, seat.decisions.Count).Where(at => Within(seat.decisions[at], i)).ToList();
            if (left2.Count > 0 && !left2.Contains(_picked)) _picked = left2[left2.Count - 1];
            _redraw();
        }))).ToArray());
        int pages = Mathf.Max(1, (count + Rows - 1) / Rows);
        _page = Mathf.Clamp(_page, 0, pages - 1);
        for (int i = 0; i < Rows; i++)
        {
            if (_page * Rows + i >= count) break;
            int index = shown[_page * Rows + i];
            AiRulerDecision past = seat.decisions[index];
            Pane cell = years.Cell(0f, 38f + i * 59f, years.W, 54f, index == _picked);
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
        const float why = 142f, after = 132f;
        Pane reason = page.Card(left, top, wide, why, made.era, "brush", null, true);
        reason.Choice(reason.W, -38f, Views.Select((id, i) => (LM.Get("ai_ruler_view_" + id), _view == i, (UnityEngine.Events.UnityAction)(() =>
        {
            _view = i;
            _redraw();
        }))).ToArray());
        string words = _view switch { 1 => made.situation, 2 => Looked(realm, made), 3 => CourtText(made), _ => made.reason };
        if (words.Length == 0) words = LM.Get("ai_ruler_view_none");
        reason.Avatar(realm.RulerPerson(), 0f, 2f, 66f, null, null, realm);
        reason.Picture(AiRulerBadge.Picture(seat), 44f, 44f, 28f, 28f);
        reason.Hit(0f, 2f, 72f, 70f, null, LM.Get("ai_ruler_cause_" + made.cause), made.model);
        float said = ShellText.HeightOf(words, reason.W - 96f, 16f);
        reason.Scroll(82f, 0f, reason.W - 82f, reason.H, said, "ai_ruler_reason" + _view).Paragraph(0f, 0f, reason.W - 96f, words, ShellColors.Text, 16f);

        Pane deeds = page.Card(left, top + why + Gap, wide, tall - why - after - 2f * Gap, LM.Get("ai_ruler_deeds"), "edict", LM.Get("ai_ruler_deeds_tip"));
        if (made.deeds.Count == 0) deeds.Empty("sun", LM.Get("ai_ruler_no_deeds"));
        // 一回至多二十来件：摆不下就滚
        float row = Mathf.Max(46f, (deeds.H + 5f) / Mathf.Clamp(made.deeds.Count, 5, 6)), full = made.deeds.Count * row - 5f;
        Pane field = full > deeds.H ? deeds.Scroll(0f, 0f, deeds.W, deeds.H, full, "ai_ruler_deeds" + _picked) : deeds;
        float span = full > deeds.H ? deeds.W - 14f : deeds.W;
        for (int i = 0; i < made.deeds.Count; i++) DrawDeed(field, i * row, span, row - 5f, made.deeds[i], realm);

        Pane since = page.Card(left, page.H - after, wide, after, LM.Get("ai_ruler_trend"), "calendar", LM.Get("ai_ruler_trend_tip"));
        var rows = new (string icon, string key, long then, long now, Func<AiRulerDecision, long> past)[]
        {
            ("city", "ai_ruler_cities", made.cities, WarSituation.SideCities(realm), old => old.cities), ("cash_coins", "ai_ruler_money", made.money, realm.GetMoney(), old => old.money),
            ("helmet", "ai_ruler_army", made.army, WarSituation.SideWarriors(realm), old => old.army), ("people", "ai_ruler_heart", made.heart, AiRulerBrief.Heart(realm), old => old.heart)
        };
        float box = (since.W - 3f * 6f) / 4f;
        for (int i = 0; i < rows.Length; i++)
        {
            (string icon, string key, long then, long now, Func<AiRulerDecision, long> past) = rows[i];
            Pane cell = since.Cell(i * (box + 6f), 0f, box, since.H);
            Color32 tone = now > then ? ShellColors.Green : now < then ? ShellColors.Red : ShellColors.Text;
            cell.Icon(icon, 8f, 4f, 24f);
            string last = Short(now), old = Short(then) + " › ";
            float end = Pane.TextWidth(last, 15f) + 2f, at = Pane.TextWidth(old, 15f) + 2f;
            cell.Text(LM.Get(key), 38f, 4f, box - 48f - end - at, 24f, ShellColors.Muted, 14f);
            cell.Text(old, box - 8f - end - at, 4f, at, 24f, ShellColors.Text, 15f);
            cell.Text(last, box - 8f - end, 4f, end, 24f, tone, 15f);
            List<float> curve = seat.decisions.Select(one => (float)past(one)).Append(now).ToList();
            float high = since.H - 38f, mark = 10f + (box - 20f) * _picked / Mathf.Max(1, curve.Count - 1);
            cell.Curve(10f, 32f, box - 20f, high, curve, now < then ? ShellColors.Red : ShellColors.Green, false);
            Pane dots = cell.Sub(mark, 32f, 2f, high, "Mark");
            for (float y = 0f; y < high; y += 6f) dots.Fill(0f, y, 2f, 3f, ShellColors.Gold);
        }
    }

    // 回顾：这一回说过的事，后来各怎样
    private static string Looked(Kingdom realm, AiRulerDecision made) => string.Join("\n", made.deeds.Select(deed => (line: DeedLine(deed).Trim(), later: Then(realm, deed))).Where(item => item.later.Length > 0)
        .Select(item => string.Format(LM.Get("ai_ruler_stuck"), item.line, item.later)));

    private static string Then(Kingdom realm, AiRulerDeed deed) => !deed.done && deed.later.Length == 0 ? ""
        : deed.state is AiRulerTrack.Going or AiRulerTrack.Stalled ? LM.Get("ai_ruler_goal_" + Look(deed.state).key) : AiRulerTally.Later(realm, deed);

    private static string Short(long value) => Math.Abs(value) < 10000 ? value.ToString() : ScribeRules.Count(value, LM.Get("scribe_wan"));

    internal static string DeedIcon(string act) => AiRulerReach.Icon(act) ?? act switch
    {
        "declare" => "swords", "peace" => "hands", "ally" or "leave_alliance" or "pact" => "embassy", "marry" => "phoenix", "access_short" or "access_long" => "token", "gift" => "money_bag",
        "protect" => "shield", "take_tribute" or "tribute" => "envoy", "end_tribute" or "release_vassal" => "broken_chain", "vassalize" or "control_vassal" => "chain", "annex_vassal" => "imperial_seal",
        "trade_war" or "trade_peace" or "trade" or "union_in" => "market", "tax" => "cash_coins", "rule" or "propose" => "hu", "affair" or "appoint" or "dismiss" or "chief" => "minister", "heir" => "crown",
        "refit" or "raise" => "shield", "arm" => "sword", "relief" or "lighten" => "wheat", "cleanse" => "sentencing", "summon" => "envoy", "stand" => "wall", "yield" => "hands", "aid" => "embassy", "flourish" => "houses", "road" => "road_connect", "settle" => "wall",
        "realm_name" or "realm_suffix" or "main_title" or "flag" => "flag", "era_name" => "calendar", "city_name" or "move_capital" or "add_jing" or "remove_jing" or "set_zhili" => "city",
        "scheme" => "brush", "research" => "compass", "decree" or "institute" or "sinicize" => "bamboo", "retreat" => "city", "surname" => "gentry",
        "consort" => "phoenix", "beget" => "people", "kin_post" => "minister", "ennoble" => "title", "jail" or "execute" => "sentencing", "demote" => "veto",
        "seize_firm" or "take_firm" => "market", "seize_clan" => "gentry", _ => "edict"
    };

    // 这件事说的是什么：战争目标、换到哪档、怎么批的、改成什么名字
    private static string DeedText(AiRulerDeed deed)
    {
        string arrow = deed.to.Length > 0 ? $"{deed.from} › {deed.to}" : deed.value.Length > 0 && deed.from.Length > 0 ? $"{deed.from} › {deed.value}" : deed.from;
        string With(string text, string more) => more.Length == 0 ? text : text + " · " + more;
        return AiRulerReach.Text(deed) ?? deed.act switch
        {
            "declare" => Enum.TryParse(deed.value, out WarGoal goal) ? WarGoalSystem.Name(goal) : "",
            "gift" or "peace" => deed.to,
            "summon" => With(deed.target, deed.to),
            "yield" => LM.Get("ai_ruler_yield_" + deed.value),
            "rule" => deed.target + " · " + LM.Get("ai_ruler_ruling_" + deed.value),
            "affair" => deed.target + " · " + LM.Get("court_affair_o_" + deed.value),
            "propose" or "sinicize" or "retreat" or "relief" or "raise" or "flourish" or "road" or "research" or "institute" or "chief" or "move_capital" or "add_jing" or "remove_jing" or "set_zhili" => deed.target,
            "settle" => With(deed.target, LM.Get("ai_ruler_settle_" + deed.value)),
            "decree" => LM.Get("ai_ruler_decree_" + deed.value),
            "scheme" => With(deed.target, deed.to),
            "appoint" or "kin_post" => With(deed.target, deed.to),
            // 对人物下手：哪家、哪个人(抄得多少、押几年写在右边成果里)
            "seize_firm" or "take_firm" or "seize_clan" or "consort" or "beget" or "ennoble" or "jail" or "execute" or "demote" => deed.target,
            "dismiss" => With(deed.target, deed.from),
            "heir" => deed.from.Length > 0 ? $"{deed.from} › {deed.target}" : deed.target,
            // 没改成的写想改成什么
            "realm_name" or "realm_suffix" or "main_title" or "era_name" or "city_name" or "surname" => deed.to.Length > 0 && deed.from.Length > 0 ? arrow : deed.value,
            "flag" => "",
            _ => arrow
        };
    }

    public static string DeedLine(AiRulerDeed deed) =>
        LM.Get("ai_ruler_act_" + deed.act) + " " + (AiRulerBook.Rules.Find(deed.act)?.target == true ? deed.target : DeedText(deed));

    private static void DrawDeed(Pane card, float y, float width, float tall, AiRulerDeed deed, Kingdom realm)
    {
        const float outcome = 234f;
        Pane cell = card.Cell(0f, y, width, tall);
        // 写了缘由的分两行：上头是事，底下灰字是为什么办
        float upper = deed.reason.Length > 0 ? tall / 2f + 3f : tall, lift = deed.reason.Length > 0 ? 1f : 0f;
        string name = LM.Get("ai_ruler_act_" + deed.act);
        cell.Icon(DeedIcon(deed.act), 12f, (tall - 28f) / 2f);
        cell.Text(name, 50f, 0f, 78f, tall, ShellColors.Text, 17f);
        float x = 132f, end = width - outcome - 16f;
        if (deed.reason.Length > 0)
        {
            cell.Text(deed.reason, x, upper - 2f, end - x, tall - upper, ShellColors.Muted, 14f);
            if (Pane.TextWidth(deed.reason, 14f) > end - x) cell.Hit(x, upper, end - x, tall - upper, null, name, deed.reason);
        }
        if (AiRulerBook.Rules.Find(deed.act)?.target == true)
        {
            Kingdom target = World.world.kingdoms.get(deed.target_id);
            if (target?.data != null && !target.isRekt())
            {
                cell.Flag(target, x, (upper - 20f) / 2f + lift, 30f);
                x += 38f;
            }
            float wide = Mathf.Min(Pane.TextWidth(deed.target) + 8f, end - x);
            cell.Text(deed.target, x, lift, wide, upper);
            x += wide + 4f;
        }
        else if (deed.act == "flag" && deed.done) cell.Flag(realm, x, (tall - 24f) / 2f, 36f);
        string text = DeedText(deed);
        if (end - x > 20f) cell.Text(text, x, lift, end - x, upper, ShellColors.Gold, 15f);
        if (text.Length > 0 && Pane.TextWidth(text, 15f) > end - x) cell.Hit(x, 0f, Mathf.Max(20f, end - x), upper, null, name, text);
        // 成了的写花了多少、得了什么；没成的写缘由
        string result = deed.done ? "✓ " + (deed.spent > 0L ? string.Format(LM.Get("ai_ruler_paid"), Short(deed.spent)) : LM.Get("ai_ruler_done")) : "✗ " + LM.Get("ai_ruler_undone");
        string later = Then(realm, deed), small = later.Length > 0 && deed.done ? string.Format(LM.Get("ai_ruler_then_later"), later) : deed.done ? deed.gain : deed.note.Length > 0 ? deed.note : LM.Get(deed.why);
        float mid = tall / 2f, right = width - outcome - 12f;
        if (deed.done && later.Length > 0 && deed.gain.Length > 0) result += " · " + deed.gain;
        cell.Text(result, right, small.Length > 0 ? mid - 22f : 0f, outcome, small.Length > 0 ? 22f : tall, deed.done ? ShellColors.Green : ShellColors.Red, 16f, TextAnchor.MiddleRight);
        if (small.Length > 0) cell.Text(small, right, mid, outcome, 20f, deed.done && later.Length > 0 ? ShellColors.Cyan : ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        if (Pane.TextWidth(small, 13f) > outcome) cell.Hit(right, 0f, outcome, tall, null, name, small);
    }
}
