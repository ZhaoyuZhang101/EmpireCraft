using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 外交窗口里近代国家的四页(用户 2026-12-13 认可的参考稿)，规则见 GeneralSystems/Diplomacy/Modern：
//   邦交(本文件)：谈判厅，顶上五级邦交、桌上五份条约、底下是承认；「总署」是把各国的旗按邦交深浅摆在五层架上；
//   危机、公会、谍报见同名的另外三个文件。
// 窗口管选哪两国(本国 _empire、对方 _other)，点旗换对方走 _choose
public sealed partial class EmbassyPage
{
    private const float Gap = 8f, Side = SceneParts.SideLeft, Stage = SceneParts.StageWidth;
    private readonly Action _redraw;
    private readonly Action<Kingdom> _choose;
    private Empire _empire, _other;
    private int _desk, _treaty, _price;

    public EmbassyPage(Action redraw, Action<Kingdom> choose)
    {
        _redraw = redraw;
        _choose = choose;
    }

    // 打开窗口时：直接看两国的进谈判厅，否则先看总署
    public void Reset(bool pair)
    {
        _desk = pair ? 1 : 0;
        _treaty = _price = 0;
        _crisisTab = _hallTab = _intelTab = 0;
        _crisis = _motion = -1;
        _op = 0;
    }

    public void Pair(Empire empire, Empire other)
    {
        _empire = empire;
        _other = other != null && other != empire && WorldOrderSystem.Sovereign(other) ? other : null;
    }

    // ───────── 共用 ─────────
    private static string L(string key) => LM.Get(key);
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static string Pct(float share) => Mathf.RoundToInt(share * 100f) + "%";
    private static string Money(long value) => MoneyDisplay.Format(value);
    private static string Months(int months) => F("embassy_months", months);
    private static string Years(int years) => F("condition_years", years);
    private static string NameOf(Empire empire) => empire?.GetEmpireFullName() ?? "—";
    private static Empire Alive(long id) => ModernDiplomacySystem.Living(id);

    private static readonly Color32 Blue = ShellColors.Hex(0x547CAA), Crimson = ShellColors.Hex(0xB03C30), Strip = ShellColors.Hex(0x181814);

    // 办不成就把缘由说出来，办成了重画
    private void Act(string error)
    {
        if (error != null) ActionLibrary.showWhisperTip(error);
        else _redraw();
    }

    private void Deed(Pane pane, float x, float y, float width, float height, string icon, string text, string tip, string why, Func<string> run, bool quiet = true) =>
        pane.Deed(x, y, width, height, icon, text, tip, why, () => Act(run()), quiet);

    private UnityAction Do(Action action) => () =>
    {
        action();
        _redraw();
    };

    private void Pick(Empire empire)
    {
        if (empire != null && empire != _empire) _choose(empire.CoreKingdom);
    }

    // 一面小旗：本国描暗金，眼下的对方描亮金；tint 有值就描那个色(公会里是票色)。国家没了的画一面灰旗
    private void Ensign(Pane pane, Empire empire, float x, float y, float width, string note = null, Color32? tint = null, UnityAction action = null)
    {
        if (empire == null)
        {
            pane.Icon("flag", x + width / 2f - 12f, y + 4f, 24f, true);
            return;
        }
        Color32 edge = tint ?? (empire == _other ? SceneCanvas.Picked : empire == _empire ? ShellColors.RingOn : ShellColors.Edge);
        pane.Ensign(empire.CoreKingdom, x, y, width, edge, action ?? (empire == _empire ? null : () => Pick(empire)), NameOf(empire), note);
    }

    // 场景底下的一条黑牌
    private static Pane Band(Pane stage, float y, float height)
    {
        Pane band = stage.Sub(24f, y, stage.W - 48f, height, "Band");
        band.Fill(0f, 0f, band.W, height, ShellColors.Edge);
        band.Fill(2f, 2f, band.W - 4f, height - 4f, Strip);
        return band;
    }

    private static readonly Color32[] LevelColors = { ShellColors.Red, ShellColors.Muted, ShellColors.Orange, ShellColors.Green, ShellColors.Cyan };

    private int Opinion(Empire other) => DiplomacyLedger.Opinion(_empire.CoreKingdom, other.CoreKingdom);
    private static Color32 Tint(int opinion) => opinion >= 30 ? ShellColors.Green : opinion > -30 ? ShellColors.Text : opinion > -70 ? ShellColors.Orange : ShellColors.Red;

    private static void Nobody(Pane page, float top) =>
        page.Card(Side, top, page.W - Side, page.H - top).Empty("globe", L("condition_no_other"));

    // ───────── 邦交 ─────────
    // more：窗口另加的签(态度、操作)
    public void DrawEnvoys(Pane page, params (string, bool, UnityAction)[] more)
    {
        List<Empire> states = WorldOrderSystem.Sovereigns().Where(state => state != _empire).ToList();
        if (_other == null) _desk = 0;
        int treaties = TreatySystem.Of(_empire).Count();
        float top = RealmShell.Head(page, EnvoyChips(more),
            ("embassy", states.Count(state => EnvoySystem.Level(_empire, state) >= EnvoySystem.Charge).ToString(), ShellColors.Green, L("embassy_kpi_relations")),
            ("hands", treaties.ToString(), ShellColors.Cyan, L("embassy_kpi_treaties")),
            ("cash_coins", Money(_empire.CoreKingdom.GetMoney()), ShellColors.Gold, L("label_treasury")));
        if (_desk == 0) DrawRegistry(page, top, states);
        else DrawParley(page, top);
        if (_other == null)
        {
            Nobody(page, top);
            return;
        }
        float width = page.W - Side;
        const float hero = 336f;
        DrawHero(page, Side, top, width, hero);
        if (_desk == 0) DrawTreatyList(page, Side, top + hero + Gap, width, page.H - top - hero - Gap);
        else DrawTreaty(page, Side, top + hero + Gap, width, page.H - top - hero - Gap);
    }

    public (string, bool, UnityAction)[] EnvoyChips((string, bool, UnityAction)[] more)
    {
        bool mine = !more.Any(chip => chip.Item2);
        var chips = new List<(string, bool, UnityAction)> { (L("embassy_tab_registry"), mine && _desk == 0, Do(() => Desk(0))) };
        if (_other != null) chips.Add((_other.CoreKingdom.GetKingdomName(), mine && _desk == 1, Do(() => Desk(1))));
        chips.AddRange(more);
        return chips.ToArray();
    }

    // 从别的页点回来时窗口要先切页，见 DiplomacyWindow.Modern
    public Action Enter;

    private void Desk(int desk)
    {
        _desk = desk;
        Enter?.Invoke();
    }

    // 旗架：越往上邦交越深，一层里国力大的在前
    private void DrawRegistry(Pane page, float top, List<Empire> states)
    {
        Pane stage = ModernScenes.Registry(Stage, page.H - top).Place(page, 0f, top, Stage, page.H - top);
        ILookup<int, Empire> shelves = states.OrderByDescending(state => state.GetNationalPower()).ToLookup(state => EnvoySystem.Level(_empire, state));
        for (int row = 0; row < 5; row++)
        {
            int level = EnvoySystem.Cordial - row;
            List<Empire> flags = shelves[level].ToList();
            float y = (ModernScenes.ShelfTop + row * ModernScenes.ShelfStep) * 2f;
            stage.Text(EnvoySystem.LevelName(level), 24f, y + 22f, 76f, 28f, flags.Count == 0 ? ShellColors.Locked : LevelColors[level], 17f, TextAnchor.MiddleCenter);
            stage.Text(flags.Count.ToString(), 24f, y + 52f, 76f, 28f, flags.Count == 0 ? ShellColors.Locked : ShellColors.Cream, 20f, TextAnchor.MiddleCenter);
            // 国多了旗就小、排两三行
            (float size, int columns, int lines) = flags.Count <= 8 ? (54f, 8, 1) : flags.Count <= 16 ? (46f, 8, 2) : flags.Count <= 24 ? (38f, 12, 2) : (34f, 12, 3);
            float step = 528f / columns, tall = size * 86f / 120f + 4f, pitch = 110f / lines;
            int room = columns * lines, shown = flags.Count > room ? room - 1 : flags.Count;
            for (int i = 0; i < shown; i++)
                Ensign(stage, flags[i], 108f + i % columns * step, y + i / columns * pitch + (pitch - tall) / 2f + 1f, size, L("diplomacy_map_mode_opinion") + " " + PageBits.Signed((float)Opinion(flags[i])));
            if (flags.Count > shown)
                stage.Text("+" + (flags.Count - shown), 108f + (columns - 1) * step, y + (lines - 1) * pitch, step, pitch, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        }
    }

    // 对方的大像卡与八样可办的事
    private void DrawHero(Pane page, float x, float y, float width, float height)
    {
        int opinion = Opinion(_other), level = EnvoySystem.Level(_empire, _other);
        Pane body = page.NationHero(x, y, width, height, _other.CoreKingdom, NameOf(_other), PageBits.Signed((float)opinion), Tint(opinion), Do(() => Desk(1)), 108f);
        float half = (body.W - Gap) / 2f, step = (body.H + 5f) / 4f, tall = step - 5f;
        void Put(int at, string icon, string text, string tip, string why, Func<string> run, bool quiet = true) =>
            Deed(body, at % 2 * (half + Gap), at / 2 * step, half, tall, icon, text, tip, why, run, quiet);

        int next = Mathf.Min(EnvoySystem.Cordial, level + 1);
        Put(0, "embassy", L("embassy_raise"), F("embassy_raise_tip", EnvoySystem.LevelName(next)), EnvoySystem.CanRaise(_empire, _other), () => EnvoySystem.Raise(_empire, _other), false);
        Put(1, "envoy", L("embassy_recall"), L("embassy_recall_tip"), EnvoySystem.CanRecall(_empire, _other), () => EnvoySystem.Recall(_empire, _other));
        Put(2, "broken_chain", L("envoy_level_0"), L("embassy_sever_tip"), EnvoySystem.CanSever(_empire, _other), () => EnvoySystem.Sever(_empire, _other));
        if (!EnvoySystem.Recognises(_empire, _other))
            Put(3, "seal", L("embassy_recognise"), L("embassy_recognise_tip"), EnvoySystem.CanRecognise(_empire, _other), () => EnvoySystem.Recognise(_empire, _other), false);
        else
            Put(3, "seal", L("embassy_withdraw"), L("embassy_withdraw_tip"), EnvoySystem.CanWithdraw(_empire, _other), () => EnvoySystem.Withdraw(_empire, _other));
        bool aiding = ForeignAidSystem.Find(_empire, _other, ForeignAidSystem.Economic) != null;
        Put(4, "cash_coins", L(aiding ? "condition_aid_stop" : "condition_aid"),
            F(aiding ? "condition_aid_stop_tip" : "condition_aid_tip", Money(ForeignAidSystem.AmountOf(_empire, ForeignAidSystem.Economic)), ModernRules.Statecraft.aid_years),
            aiding ? null : ForeignAidSystem.CanGive(_empire, _other, ForeignAidSystem.Economic),
            () => aiding ? ForeignAidSystem.Stop(_empire, _other, ForeignAidSystem.Economic) : ForeignAidSystem.Give(_empire, _other, ForeignAidSystem.Economic));
        Put(5, "phone", L("condition_summit"), L("condition_summit_tip"), WorldOrderSystem.CanSummit(_empire, _other), () => WorldOrderSystem.Summit(_empire, _other));
        bool sanctioning = WorldOrderSystem.SanctionBy(_empire, _other) != null;
        Put(6, "chain", L(sanctioning ? "condition_lift" : "condition_sanction"), L(sanctioning ? "condition_lift_tip" : "condition_sanction_tip"),
            sanctioning ? null : WorldOrderSystem.CanSanction(_empire, _other),
            () => sanctioning ? WorldOrderSystem.LiftSanction(_empire, _other) : WorldOrderSystem.ImposeSanction(_empire, _other));
        Put(7, "fire", L("embassy_challenge"), L("embassy_challenge_tip"), CrisisSystem.CanBegin(_empire, _other), () => CrisisSystem.Begin(_empire, _other));
    }

    // ───────── 谈判厅 ─────────
    // 两国之间的这份约；驻军不管谁驻谁
    private TreatyData Signed(int kind) => TreatySystem.Find(_empire, _other, kind) ?? (kind == TreatySystem.Base ? TreatySystem.Find(_other, _empire, kind) : null);

    private static string TreatyIcon(int kind) => kind switch
    {
        TreatySystem.NonAggression => "shield", TreatySystem.Defence => "hands", TreatySystem.Trade => "market", TreatySystem.Base => "base", _ => "atom"
    };

    private void DrawParley(Pane page, float top)
    {
        Pane stage = ModernScenes.Parley(Stage, page.H - top).Place(page, 0f, top, Stage, page.H - top);
        int level = EnvoySystem.Level(_empire, _other);
        foreach ((Empire empire, float pole) in new[] { (_empire, 30f), (_other, stage.W - 34f) })
        {
            stage.Fill(pole, 250f, 4f, 130f, ShellColors.Hex(0x96743E));
            stage.Fill(pole - 2f, 246f, 8f, 6f, SceneCanvas.Picked);
            Ensign(stage, empire, empire == _empire ? pole + 4f : pole - 56f, 254f, 52f);
        }
        // 五级邦交
        Pane ladder = Band(stage, 14f, 62f);
        ladder.Fill(54f, 19f, ladder.W - 108f, 4f, ShellColors.Hex(0x544A34));
        for (int i = 0; i < 5; i++)
        {
            float centre = 56f + i * (ladder.W - 112f) / 4f;
            bool on = i == level;
            ladder.Fill(centre - 8f, 13f, 16f, 16f, on ? ShellColors.Cream : ShellColors.Edge);
            ladder.Fill(centre - 6f, 15f, 12f, 12f, i <= level ? LevelColors[i] : ShellColors.Blank);
            ladder.Text(EnvoySystem.LevelName(i), centre - 56f, 33f, 112f, 22f, on ? LevelColors[i] : ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        }
        for (int kind = 0; kind < TreatySystem.Kinds; kind++) DrawPaper(stage, kind, 78f + kind * 103f, 424f);
        DrawRecognition(stage);
    }

    // 桌上的一份约：签了的是米色纸、盖着红印；谈得了的半明；谈不了的压暗
    private void DrawPaper(Pane stage, int kind, float x, float y)
    {
        TreatyData treaty = Signed(kind);
        string why = treaty != null ? null : TreatySystem.CanPropose(kind, _empire, _other);
        bool on = kind == _treaty, open = why == null;
        Pane paper = stage.Sub(x, y, 92f, 112f, "Treaty");
        paper.Fill(0f, 0f, 92f, 112f, on ? SceneCanvas.Picked : ShellColors.Edge);
        paper.Fill(3f, 3f, 86f, 106f, treaty != null ? ShellColors.Hex(0xE2D6B4) : open ? ShellColors.Hex(0xAAA084) : ShellColors.Hex(0x605E4E));
        Color32 rule = open ? ShellColors.Hex(0x968868) : ShellColors.Hex(0x4E4C3E);
        for (int i = 0; i < 3; i++) paper.Fill(14f, 68f + i * 8f, i == 2 ? 40f : 64f, 2f, rule);
        if (treaty != null)
        {
            paper.Fill(60f, 82f, 22f, 22f, ShellColors.Hex(0x96241C));
            paper.Outline(63f, 85f, 16f, 16f, ShellColors.Hex(0xCE5A46));
        }
        paper.Icon(TreatyIcon(kind), 32f, 10f, 28f, !open);
        paper.Text(TreatySystem.KindName(kind), 3f, 42f, 86f, 22f, open ? ShellColors.Hex(0x3A281C) : ShellColors.Hex(0x302E26), 15f, TextAnchor.MiddleCenter);
        paper.Hit(0f, 0f, 92f, 112f, Do(() =>
        {
            _treaty = kind;
            _price = 0;
        }), TreatySystem.KindName(kind), L("treaty_" + kind + "_tip") + (why == null ? "" : "\n" + L(why).ColorString("#D98C8C")));
        if (treaty != null) stage.Text(Years(TreatySystem.YearsLeft(treaty)), x, y + 114f, 92f, 24f, ShellColors.Cream, 15f, TextAnchor.MiddleCenter);
        else if (on && open) stage.Text(L("embassy_talking"), x, y + 114f, 92f, 24f, ShellColors.Orange, 15f, TextAnchor.MiddleCenter);
    }

    // 还在争取承认的政权：先看这两国，再看别家
    private void DrawRecognition(Pane stage)
    {
        RecognitionData item = EnvoySystem.Pending(_other) ?? EnvoySystem.Pending(_empire) ?? ModernDiplomacySystem.Data.recognitions.FirstOrDefault();
        Empire subject = item == null ? null : Alive(item.subject);
        if (subject == null) return;
        int others = Mathf.Max(1, WorldOrderSystem.Sovereigns().Count - 1), yes = item.yes.Count(id => id != subject.id && Alive(id) != null);
        Pane band = Band(stage, stage.H - 66f, 54f);
        band.Icon("seal", 12f, 13f);
        band.Text(L("embassy_recognise"), 46f, 13f, 70f, 28f, ShellColors.Gold, 15f);
        Ensign(band, subject, 114f, 10f, 44f, L("envoy_reason_" + (EnvoySystem.Recognises(_empire, subject) ? "recognised" : "not_recognised")));
        float wide = band.W - 270f;
        band.Bar(174f, 20f, wide, 14f, (yes / (float)others, Blue), (1f - yes / (float)others, Crimson));
        float mark = 174f + wide * ModernRules.Config.envoys.recognition_share;
        band.Fill(mark - 1f, 14f, 3f, 26f, ShellColors.Cream);
        band.Text(yes + " : " + Mathf.Max(0, others - yes), band.W - 88f, 13f, 76f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        band.Hit(170f, 8f, wide + 90f, 38f, null, L("embassy_recognise"), F("embassy_recognise_count", yes, others));
    }

    // ───────── 条约 ─────────
    private static string WeightIcon(string key) => key switch
    {
        "treaty_will_opinion" => "wine", "treaty_will_envoy" => "embassy", "treaty_will_power" => "crown", "treaty_will_needless" or "treaty_will_bloc" => "banners",
        "treaty_will_common_foe" => "swords", "treaty_will_dragged" or "treaty_will_threatened" => "fire", "treaty_will_market" => "market", "treaty_will_pride" => "flag",
        "treaty_will_nuclear" => "atom", "treaty_will_tension" => "tank", "treaty_will_poor" => "money_bag", "treaty_will_breach" => "broken_chain", "treaty_will_price" => "cash_coins",
        _ => "edict"
    };

    private void DrawTreaty(Pane page, float x, float y, float width, float height)
    {
        TreatyData treaty = Signed(_treaty);
        Pane card = page.Card(x, y, width, height, TreatySystem.KindName(_treaty), TreatyIcon(_treaty), Years(treaty != null ? TreatySystem.YearsLeft(treaty)
            : ModernRules.Config.treaties.years[_treaty]), treaty != null);
        float at = 2f + Mathf.Max(26f, card.Paragraph(2f, 2f, card.W - 4f, L("treaty_" + _treaty + "_tip"), ShellColors.Text, 15f));
        if (_treaty == TreatySystem.Base)
        {
            // 谁付钱：已签的看谁驻谁
            bool guest = treaty == null || treaty.a == _empire.id;
            card.Line(0f, at, card.W, "cash_coins", L("embassy_rent"), (guest ? "-" : "+") + Money(treaty?.rent ?? TreatySystem.RentOf(_empire)), guest ? ShellColors.Red : ShellColors.Green);
            at += 30f;
        }
        card.Fill(0f, at + 3f, card.W, 2f, ShellColors.Rule);
        at += 10f;
        if (treaty != null)
        {
            card.Line(0f, at, card.W, "wine", L("diplomacy_map_mode_opinion"), PageBits.Signed((float)ModernRules.Config.treaties.opinion[_treaty]), ShellColors.Green);
            Deed(card, 0f, card.H - 40f, card.W, 40f, "broken_chain", L("embassy_denounce"), F("embassy_denounce_tip", ModernRules.Config.treaties.breach_years),
                TreatySystem.CanDenounce(_treaty, _empire, _other), () => TreatySystem.Denounce(_treaty, _empire, _other));
            return;
        }
        List<(string key, int value)> parts = TreatySystem.Weigh(_treaty, _empire, _other, _price);
        int will = parts.Sum(part => part.value), need = TreatySystem.AgreeAt;
        Color32 color = will >= need ? ShellColors.Green : will >= need * 0.6f ? ShellColors.Orange : ShellColors.Red;
        card.Text(L("embassy_will"), 2f, at, 160f, 24f, ShellColors.Muted, 15f);
        card.Text(will + " / " + need, card.W - 120f, at, 118f, 24f, color, 16f, TextAnchor.MiddleRight);
        at += 26f;
        card.Bar(0f, at, card.W, 14f, (Mathf.Clamp01(will / 100f), color));
        card.Fill(card.W * need / 100f - 1f, at - 4f, 3f, 22f, ShellColors.Cream);
        at += 22f;
        // 砝码：四个一行，至多两行，分量重的在前
        List<(string key, int value)> shown = parts.Where(part => part.value != 0).OrderByDescending(part => Mathf.Abs(part.value)).Take(8).ToList();
        for (int i = 0; i < shown.Count; i++)
        {
            float left = i % 4 * (card.W / 4f), line = at + i / 4 * 29f;
            card.Icon(WeightIcon(shown[i].key), left, line, 26f);
            card.Text(PageBits.Signed((float)shown[i].value), left + 28f, line, card.W / 4f - 30f, 26f, shown[i].value > 0 ? ShellColors.Green : ShellColors.Red, 15f);
            card.Hit(left, line, card.W / 4f, 26f, null, L(shown[i].key), PageBits.Signed((float)shown[i].value));
        }
        // 加价
        float row = card.H - 76f;
        int most = TreatySystem.PriceMax;
        card.Text(L("treaty_will_price"), 2f, row, 52f, 28f, ShellColors.Text, 15f);
        card.Square(58f, row + 1f, "−", _price > 0 ? Do(() => _price--) : null);
        float cell = 118f / most;
        for (int i = 0; i < most; i++)
        {
            card.Fill(90f + i * cell, row + 5f, cell - 3f, 18f, ShellColors.Trough);
            card.Fill(92f + i * cell, row + 7f, cell - 7f, 14f, i < _price ? ShellColors.Gold : ShellColors.Blank);
        }
        card.Square(212f, row + 1f, "+", _price < most ? Do(() => _price++) : null);
        card.Text("-" + Money(TreatySystem.PriceOf(_empire, _price)), card.W - 66f, row, 64f, 28f, _price > 0 ? ShellColors.Red : ShellColors.Locked, 15f, TextAnchor.MiddleRight);
        string why = TreatySystem.CanPropose(_treaty, _empire, _other, _price) ?? (will < need ? "treaty_reason_unwilling" : null);
        Deed(card, 0f, card.H - 40f, card.W, 40f, "edict", L("embassy_propose"), null, why, () =>
        {
            string error = TreatySystem.Propose(_treaty, _empire, _other, _price);
            if (error == null) _price = 0;
            return error;
        }, false);
    }

    // 总署右下：本国签下的各份约，点了进谈判厅
    private void DrawTreatyList(Pane page, float x, float y, float width, float height)
    {
        List<TreatyData> list = TreatySystem.Of(_empire).OrderBy(treaty => TreatySystem.YearsLeft(treaty)).ToList();
        Pane card = page.Card(x, y, width, height, L("embassy_kpi_treaties"), "hands", list.Count.ToString());
        if (list.Count == 0)
        {
            card.Empty("hands", L("embassy_no_treaties"));
            return;
        }
        const float step = 46f;
        Pane rows = card.Scroll(0f, 0f, card.W + 6f, card.H, list.Count * step, "embassy_treaties");
        for (int i = 0; i < list.Count; i++)
        {
            TreatyData treaty = list[i];
            Empire partner = Alive(treaty.a == _empire.id ? treaty.b : treaty.a);
            Pane row = rows.Cell(0f, i * step, rows.W, step - 5f, partner != null && partner == _other);
            if (partner != null) row.Flag(partner.CoreKingdom, 8f, 6f, 40f);
            row.Icon(TreatyIcon(treaty.kind), 58f, 6f);
            row.Text(TreatySystem.KindName(treaty.kind), 92f, 0f, row.W - 170f, step - 5f, ShellColors.Text, 15f);
            row.Text(Years(TreatySystem.YearsLeft(treaty)), row.W - 74f, 0f, 66f, step - 5f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, row.W, step - 5f, () =>
            {
                _treaty = treaty.kind;
                _price = 0;
                _desk = 1;
                if (partner == _other) _redraw();
                else Pick(partner);
            }, NameOf(partner), TreatySystem.KindName(treaty.kind) + " · " + L("treaty_" + treaty.kind + "_tip"));
        }
    }
}
