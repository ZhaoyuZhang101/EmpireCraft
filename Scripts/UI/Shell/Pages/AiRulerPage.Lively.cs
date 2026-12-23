using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 「AI 执政」的生气几页(参考稿 pc01~05、pd01~04，用户 2026-12-19)：
//   · 托付页底下一条「生气」：人格记忆、朝议、天意、诏书国书、一生、左右六个开关(总开关在天下窗口 AI 诸国页)；
//   · 心迹：心绪三条与记着的事 | 一生关口 | 列传(史官案头)；
//   · 神谕：托梦、天书、异象写一句降下，君主的回话与往来几回、信神多少；
//   · 左右：身边的人各图什么、亲疏、递来的话，君主怎么回；
//   · 国书：本国收发的国书与回书。决策页的「诏与朝议」看那一回的诏书与批红
public sealed partial class AiRulerPage
{
    private static readonly (string id, string icon)[] Livelies =
    {
        ("mind", "people"), ("council", "hu"), ("omens", "sun"), ("edicts", "tablet"), ("story", "open_book"), ("retinue", "minister")
    };
    private static readonly string[] Forms = AiRulerOmens.Forms;
    private static readonly string[] FormIcons = { "sun", "tablet", "eye" };
    private int _form;
    private string _oracleText = "";
    private int _mindView;
    private readonly ScribeDesk _desk = new();

    private static bool LivelyOn(AiRulerSeat terms, string id) => id switch
    {
        "mind" => terms.mind, "council" => terms.council, "omens" => terms.omens, "edicts" => terms.edicts, "story" => terms.story, _ => terms.retinue
    };

    private static void LivelyFlip(AiRulerSeat terms, string id)
    {
        switch (id)
        {
            case "mind": terms.mind = !terms.mind; break;
            case "council": terms.council = !terms.council; break;
            case "omens": terms.omens = !terms.omens; break;
            case "edicts": terms.edicts = !terms.edicts; break;
            case "story": terms.story = !terms.story; break;
            default: terms.retinue = !terms.retinue; break;
        }
    }

    // ───────── 托付页的「生气」：用度卡中间的空处(y 到 bottom) ─────────
    //   地方够：一行字「生气」，两列三行，每格图标、两字名、开关；不够：三列两行，只摆图标与开关(名字与细说都在悬停)
    private void DrawLively(Pane card, float y, float bottom, AiRulerSeat terms)
    {
        bool all = AiRulerLife.On;
        float room = bottom - y;
        if (room < 70f) return;
        bool roomy = room >= 136f;
        if (roomy)
        {
            card.IconText("sun", LM.Get("ai_ruler_lively"), 0f, y, ShellColors.Gold, 15f);
            if (!all) card.Text(LM.Get("ai_ruler_lively_off"), card.W - 120f, y, 120f, 24f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            y += 28f;
        }
        int columns = roomy ? 2 : 3;
        const float tall = 34f;
        float wide = (card.W - (columns - 1) * 6f) / columns;
        for (int i = 0; i < Livelies.Length; i++)
        {
            (string id, string icon) = Livelies[i];
            bool on = all && LivelyOn(terms, id);
            string name = LM.Get("ai_ruler_lively_" + id);
            Pane cell = card.Cell(i % columns * (wide + 6f), y + i / columns * (tall + 4f), wide, tall);
            cell.Icon(icon, 5f, 5f, 24f, !on);
            if (roomy) cell.Text(LM.Get("ai_ruler_lively_short_" + id), 32f, 0f, wide - 82f, tall, on ? ShellColors.Text : ShellColors.Muted, 14f);
            cell.Hit(0f, 0f, wide - 48f, tall, null, name, LM.Get($"ai_ruler_lively_{id}_tip") + (all ? "" : "\n" + LM.Get("ai_ruler_lively_off")));
            if (all) cell.Toggle(wide - 47f, 6f, LivelyOn(terms, id), () => Do(() => LivelyFlip(terms, id)), name, LM.Get($"ai_ruler_lively_{id}_tip"));
        }
    }

    // 页头右边：心绪、信神
    private void LivelyFacts(List<(string, string, Color32, string)> facts, AiRulerSeat seat, Kingdom realm)
    {
        if (seat == null || !AiRulerLife.On) return;
        if (_face == Mind && seat.heart.Length > 0) facts.Add(("people", seat.heart, ShellColors.Gold, LM.Get("ai_ruler_heart_said")));
        if (_face == Oracle) facts.Add(("sun", string.Format(LM.Get("ai_ruler_faith_fact"), seat.faith), ShellColors.Gold, LM.Get("ai_ruler_faith")));
        if (_face == Aides) facts.Add(("people", string.Format(LM.Get("ai_ruler_people_count"), seat.aides.Count), ShellColors.Text, null));
    }

    // 决策页「诏与朝议」：诏书原话，再一道道奏章与批红
    private static string CourtText(AiRulerDecision made)
    {
        var lines = new List<string>();
        if (made.edict.Length > 0) lines.Add(string.Format(LM.Get("ai_ruler_edict_line"), made.edict));
        foreach (AiRulerMemo memo in made.memos)
            lines.Add(string.Format(LM.Get("ai_ruler_memo_line"), memo.name, memo.post, memo.text,
                memo.ruling.Length > 0 ? LM.Get("ai_ruler_ruling_word_" + memo.ruling) : LM.Get("ai_ruler_ruling_word_none"), memo.say));
        return string.Join("\n", lines);
    }

    // ───────── 心迹 ─────────
    private void DrawMind(Pane page, float top, Kingdom realm, AiRulerSeat seat)
    {
        const float left = 330f, right = 330f;
        float tall = page.H - top, middle = page.W - left - right - 2f * Gap;
        double now = World.world.getCurWorldTime();

        // 左：心绪三条，记着的事
        Pane heart = page.Card(0f, top, left, tall, LM.Get("ai_ruler_mind_heart"), "people", seat.heart_era);
        (int anger, int pride, int fear) = AiRulerMind.Mood(seat, realm);
        heart.Meter(0f, 0f, heart.W, "sword", LM.Get("ai_ruler_mood_anger"), anger / 100f, ShellColors.Red, anger.ToString(), 60f, 34f, LM.Get("ai_ruler_mood_anger_tip"));
        heart.Meter(0f, 32f, heart.W, "crown", LM.Get("ai_ruler_mood_pride"), pride / 100f, ShellColors.Gold, pride.ToString(), 60f, 34f, LM.Get("ai_ruler_mood_pride_tip"));
        heart.Meter(0f, 64f, heart.W, "eye", LM.Get("ai_ruler_mood_fear"), fear / 100f, ShellColors.Cyan, fear.ToString(), 60f, 34f, LM.Get("ai_ruler_mood_fear_tip"));
        heart.Text(LM.Get("ai_ruler_mind_memories"), 0f, 102f, heart.W, 24f, ShellColors.Gold, 15f);
        List<AiRulerMemory> memories = seat.memories.OrderBy(memory => memory.kind == "vow" ? (memory.state == AiRulerTrack.Going ? 0 : 2) : 1)
            .ThenByDescending(memory => AiRulerMind.Weight(memory, now)).ToList();
        if (!seat.mind) heart.Text(LM.Get("ai_ruler_lively_closed"), 0f, 132f, heart.W, 24f, ShellColors.Muted, 14f);
        else if (memories.Count == 0) heart.Text(LM.Get("ai_ruler_mind_none"), 0f, 132f, heart.W, 24f, ShellColors.Muted, 14f);
        float row = 54f, room = heart.H - 130f, full = memories.Count * row - 5f;
        Pane field = full > room ? heart.Scroll(0f, 130f, heart.W, room, full, "aiMemories") : heart.Sub(0f, 130f, heart.W, room, "Memories");
        float span = full > room ? heart.W - 14f : heart.W;
        for (int i = 0; i < memories.Count; i++) DrawMemory(field, i * row, span, row - 5f, memories[i], now);

        // 中：一生关口
        Pane life = page.Card(left + Gap, top, middle, tall, LM.Get("ai_ruler_life"), "tablet", string.Format(LM.Get("ai_ruler_life_count"), seat.moments.Count), true);
        if (!seat.story) life.Empty("open_book", LM.Get("ai_ruler_lively_closed"));
        else if (seat.moments.Count == 0) life.Empty("open_book", LM.Get("ai_ruler_life_none"));
        List<AiRulerMoment> moments = seat.moments.AsEnumerable().Reverse().ToList();
        const float step = 58f;
        float length = moments.Count * step - 5f;
        Pane lane = length > life.H ? life.Scroll(0f, 0f, life.W, life.H, length, "aiLife") : life;
        float lineWide = length > life.H ? life.W - 14f : life.W;
        for (int i = 0; i < moments.Count && seat.story; i++)
        {
            AiRulerMoment moment = moments[i];
            Pane cell = lane.Cell(0f, i * step, lineWide, step - 5f, i == 0);
            cell.Text(moment.era, 8f, 0f, 92f, step - 5f, ShellColors.Cyan, 13f);
            cell.Icon(MomentIcon(moment.kind), 104f, (step - 5f - 26f) / 2f, 26f);
            cell.Text(moment.text, 140f, 4f, lineWide - 150f, 22f, ShellColors.Text, 15f);
            cell.Text(moment.line.Length > 0 ? "“" + moment.line + "”" : LM.Get("ai_ruler_life_waiting"), 140f, 26f, lineWide - 150f, 22f,
                moment.line.Length > 0 ? ShellColors.Gold : ShellColors.Muted, 14f);
        }

        // 右：列传(史官案头，同族谱窗口)
        Pane bio = page.Card(page.W - right, top, right, tall, LM.Get("ai_ruler_biography"), "open_book");
        PersonalClanIdentityView(bio, realm);
    }

    private void PersonalClanIdentityView(Pane card, Kingdom realm)
    {
        var person = realm.RulerPerson().Identity;
        if (person == null)
        {
            card.Empty("open_book", LM.Get("ai_ruler_biography_none"));
            return;
        }
        string key = ScribeSources.KeyOf(person);
        _desk.Key = key;
        _desk.Title = ScribeSources.LifeTitle(person);
        _desk.Facts = 1;
        _desk.Source = () => ScribeSources.Of(person);
        _desk.Publish = () => ScribeSources.Publish(person, true);
        _desk.Subject = key;
        _desk.Culture = ScribeSources.CultureOf(person, realm);
        _desk.Fallback = LM.Get("ai_ruler_biography_unset");
        _desk.Redraw = _redraw;
        _desk.Draw(card, 0f);
    }

    private static void DrawMemory(Pane field, float y, float width, float tall, AiRulerMemory memory, double now)
    {
        bool vow = memory.kind == "vow";
        Color32 tone = memory.kind switch
        {
            "grudge" or "elder" => ShellColors.Red, "favor" => ShellColors.Green, "vow" => memory.state == AiRulerTrack.Done ? ShellColors.Green : memory.state == AiRulerTrack.Failed ? ShellColors.Muted : ShellColors.Gold,
            _ => ShellColors.Orange
        };
        Pane cell = field.Cell(0f, y, width, tall, vow && memory.state == AiRulerTrack.Going);
        cell.Fill(0f, 0f, 4f, tall, tone);
        Kingdom other = memory.target >= 0 ? World.world.kingdoms.get(memory.target) : null;
        float x = 10f;
        if (other?.data != null)
        {
            cell.Flag(other, x, (tall - 30f) / 2f, 30f);
            x += 38f;
        }
        else
        {
            cell.Icon(memory.kind == "heaven" ? "sun" : "brush", x, (tall - 24f) / 2f, 24f);
            x += 32f;
        }
        string head = LM.Get("ai_ruler_mind_kind_" + memory.kind) + (vow ? " · " + LM.Get(memory.state == AiRulerTrack.Done ? "ai_ruler_vow_done" : memory.state == AiRulerTrack.Failed ? "ai_ruler_vow_failed" : "ai_ruler_vow_going") : "");
        cell.Text(head + (other?.data != null ? " · " + other.GetKingdomName() : ""), x, 3f, width - x - 46f, 20f, tone, 13f);
        cell.Text(memory.text, x, 22f, width - x - 46f, 22f, ShellColors.Text, 14f);
        // 轻重：几颗点
        int weight = AiRulerMind.Weight(memory, now);
        for (int i = 0; i < 3; i++) cell.Fill(width - 38f + i * 11f, tall / 2f - 4f, 8f, 8f, i < weight ? tone : ShellColors.Trough);
        cell.Hit(0f, 0f, width, tall, null, memory.era, memory.lord ? LM.Get("ai_ruler_mind_lord_self") : LM.Get("ai_ruler_mind_lord_elder"));
    }

    private static string MomentIcon(string kind) => kind switch { "throne" => "crown", "marry" => "phoenix", "birth" => "people", "war" => "swords", _ => "tablet" };

    // ───────── 神谕 ─────────
    private void DrawOracle(Pane page, float top, Kingdom realm, AiRulerSeat seat)
    {
        const float right = 330f;
        float tall = page.H - top, left = page.W - right - Gap;
        Pane scene = page.Card(0f, top, left, tall, LM.Get("ai_ruler_oracle"), "sun", null, true);
        AiRulerOracle last = seat.oracles.LastOrDefault();
        float sceneTall = scene.H - 96f;
        Pane sky = scene.Sub(0f, 0f, scene.W, sceneTall, "Sky");
        sky.Fill(0f, 0f, scene.W, sceneTall, ShellColors.Hex(0x161B30));
        sky.Fill(0f, sceneTall * 0.62f, scene.W, sceneTall * 0.38f, ShellColors.Hex(0x22263A));
        sky.Avatar(realm.RulerPerson(), scene.W / 2f - 44f, sceneTall * 0.30f, 88f, null, null, realm);
        if (last != null)
        {
            sky.Text("“" + last.text + "”", 20f, 14f, scene.W - 40f, 30f, ShellColors.Hex(0xF3DFA0), 18f, TextAnchor.MiddleCenter);
            string answer = last.answered_at >= 0d ? last.answer : AiRuler.Thinking(seat) ? LM.Get("ai_ruler_oracle_thinking") : LM.Get("ai_ruler_oracle_waiting");
            Pane said = sky.Sub(12f, sceneTall - 92f, scene.W - 24f, 80f, "Said").Style(ShellStyle.Card);
            said.Text(realm.RulerPerson().Name + (last.belief.Length > 0 ? " · " + LM.Get("ai_ruler_belief_" + last.belief) : ""), 10f, 4f, scene.W - 44f, 22f,
                last.belief == "reject" ? ShellColors.Red : ShellColors.Gold, 14f);
            said.Text(answer, 10f, 26f, scene.W - 44f, 50f, ShellColors.Text, 16f, TextAnchor.UpperLeft, true);
        }
        else sky.Text(LM.Get("ai_ruler_oracle_hint"), 20f, 14f, scene.W - 40f, 30f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);

        // 三种降神谕的法子，再加面谕：召见君主本人，就是上天当面跟他说话，可以连着谈
        float y = sceneTall + 8f, wide = (scene.W - Forms.Length * 6f) / (Forms.Length + 1);
        PersonView lord = realm.RulerPerson();
        Pane talk = scene.Cell(Forms.Length * (wide + 6f), y, wide, 38f);
        talk.IconText("hu", LM.Get("ai_ruler_oracle_talk"), wide / 2f - 34f, 5f);
        talk.Hit(0f, 0f, wide, 38f, () =>
        {
            if (lord is { Alive: true, Identity: not null }) SpecificClanWindow.ShowFor(lord.Identity, SpecificClanWindow.Page.Audience);
        }, LM.Get("ai_ruler_oracle_talk"), LM.Get("ai_ruler_oracle_talk_tip"));
        for (int i = 0; i < Forms.Length; i++)
        {
            int at = i;
            Pane chip = scene.Cell(i * (wide + 6f), y, wide, 38f, _form == i);
            chip.IconText(FormIcons[i], LM.Get("ai_ruler_oracle_" + Forms[i]), wide / 2f - 34f, 5f);
            chip.Hit(0f, 0f, wide, 38f, () =>
            {
                _form = at;
                _redraw();
            }, LM.Get("ai_ruler_oracle_" + Forms[i]), LM.Get($"ai_ruler_oracle_{Forms[i]}_tip"));
        }
        int wait = AiRulerOmens.Wait(seat);
        bool can = seat.active && wait == 0;
        scene.Input(0f, y + 46f, scene.W - 108f, 38f, _oracleText, LM.Get("ai_ruler_oracle_input"), text => _oracleText = text, AiRulerBook.Rules.lively.oracle_chars);
        scene.Button(LM.Get("ai_ruler_oracle_send"), scene.W - 100f, y + 46f, 100f, 38f, () =>
        {
            if (AiRulerOmens.Send(seat, realm, Forms[_form], _oracleText)) _oracleText = "";
            _redraw();
        }, false, can, LM.Get("ai_ruler_oracle_send"),
            !seat.active ? LM.Get("ai_ruler_oracle_inactive") : wait > 0 ? string.Format(LM.Get("ai_ruler_oracle_wait"), wait) : LM.Get("ai_ruler_oracle_send_tip"));

        // 右：往来几回、信神
        Pane past = page.Card(page.W - right, top, right, tall, LM.Get("ai_ruler_oracle_past"), "sun", string.Format(LM.Get("ai_ruler_times"), seat.oracles.Count));
        List<AiRulerOracle> shown = seat.oracles.AsEnumerable().Reverse().ToList();
        float room = past.H - 120f, row = 62f;
        if (shown.Count == 0) past.Text(LM.Get("ai_ruler_oracle_none"), 0f, 0f, past.W, 28f, ShellColors.Muted, 14f);
        for (int i = 0; i < shown.Count && (i + 1) * row <= room + 5f; i++)
        {
            AiRulerOracle one = shown[i];
            Pane cell = past.Cell(0f, i * row, past.W, row - 5f, i == 0);
            cell.Icon(one.form == AiRulerOmens.Talk ? "hu" : FormIcons[Mathf.Max(0, global::System.Array.IndexOf(Forms, one.form))], 8f, 14f, 26f);
            cell.Text($"{one.era} · {one.text}", 42f, 3f, past.W - 50f, 22f, ShellColors.Text, 14f);
            Color32 tone = one.belief switch { "obey" => ShellColors.Green, "reject" => ShellColors.Red, "half" => ShellColors.Cyan, _ => ShellColors.Muted };
            // 应允了的是天命：写应允的事与办到哪儿(在行、已办、过期)
            string then = one.charge.Length > 0 ? " · " + string.Format(LM.Get("ai_ruler_charge_line"), one.charge, LM.Get(ChargeState(one)))
                : one.then.Length > 0 ? " · " + one.then : "";
            cell.Text((one.belief.Length > 0 ? LM.Get("ai_ruler_belief_" + one.belief) : LM.Get("ai_ruler_oracle_waiting")) + then, 42f, 27f, past.W - 50f, 22f, tone, 13f);
            if (one.answer.Length > 0) cell.Hit(0f, 0f, past.W, row - 5f, null, one.text, one.answer);
        }
        past.Meter(0f, past.H - 108f, past.W, "people", LM.Get("ai_ruler_faith"), seat.faith / 100f, ShellColors.Gold, seat.faith.ToString(), 60f, 34f);
        past.Line(0f, past.H - 74f, past.W, "cash_coins", LM.Get("ai_ruler_oracle_cost"), AiRulerPage.Yuan(AiRuler.Each(seat).cost));
        past.Paragraph(0f, past.H - 40f, past.W, LM.Get("ai_ruler_faith_tip"), ShellColors.Muted, 13f);
    }

    private static string ChargeState(AiRulerOracle oracle) =>
        oracle.state == AiRulerTrack.Done ? "ai_ruler_charge_done" : AiRulerOmens.Lapsed(oracle) ? "ai_ruler_charge_lapsed" : "ai_ruler_charge_going";

    // ───────── 左右 ─────────
    private void DrawAides(Pane page, float top, Kingdom realm, AiRulerSeat seat)
    {
        const float right = 330f;
        float tall = page.H - top, left = page.W - right - Gap;
        Pane list = page.Card(0f, top, left, tall, LM.Get("ai_ruler_aides_people"), "people", string.Format(LM.Get("ai_ruler_people_count"), seat.aides.Count), true);
        Pane pick = page.Card(page.W - right, top, right, tall, LM.Get("ai_ruler_aides_pick"), "sentencing", seat.aides.FirstOrDefault()?.era ?? "");
        if (!seat.retinue)
        {
            list.Empty("minister", LM.Get("ai_ruler_lively_closed"));
            return;
        }
        if (seat.aides.Count == 0)
        {
            list.Empty("minister", LM.Get("ai_ruler_aides_none"));
            return;
        }
        AiRulerLively set = AiRulerBook.Rules.lively;
        float row = Mathf.Min(104f, (list.H + 6f) / Mathf.Max(4, seat.aides.Count));
        for (int i = 0; i < seat.aides.Count; i++)
        {
            AiRulerAide aide = seat.aides[i];
            PersonView who = AiRulerLife.Person(aide.person);
            string role = set.roles.TryGetValue(aide.role, out string named) ? named : aide.role;
            Pane cell = list.Person(0f, i * row, list.W, row - 6f, who, aide.name, role, null, i == 0, null, realm, null, null, list.W - 260f);
            string aim = set.aims.TryGetValue(aide.aim, out string wanted) ? wanted : aide.aim;
            float aimWide = Pane.TextWidth(aim, 14f) + 44f;
            Pane chip = cell.Sub(list.W - aimWide - 10f, 8f, aimWide, 30f, "Aim").Style(ShellStyle.Chip);
            chip.IconText(AimIcon(aide.aim), aim, 6f, 3f, ShellColors.Text, 14f);
            Color32 tone = aide.lean >= 60 ? ShellColors.Green : aide.lean >= set.lean_sore ? ShellColors.Orange : ShellColors.Red;
            cell.Meter(list.W - 250f, 44f, 240f, "people", LeanWord(aide.lean, set), aide.lean / 100f, tone, aide.lean.ToString(), 50f, 30f, LM.Get("ai_ruler_lean_tip"));
            if (aide.say.Length > 0) cell.Text(aide.say, 84f, row - 34f, list.W - 96f, 24f, ShellColors.Hex(0xE6DCC0), 14f);
        }
        float y = 0f;
        foreach (AiRulerAide aide in seat.aides)
        {
            if (y + 64f > pick.H) break;
            string aim = set.aims.TryGetValue(aide.aim, out string wanted) ? wanted : aide.aim;
            Color32 tone = aide.grant switch { "yes" => ShellColors.Gold, "part" => ShellColors.Cyan, "no" => ShellColors.Red, _ => ShellColors.Muted };
            Pane cell = pick.Cell(0f, y, pick.W, 58f, aide.grant == "yes");
            cell.Text($"{aide.name} · {aim}", 10f, 3f, pick.W - 20f, 22f, tone, 15f);
            string answer = aide.grant.Length > 0 ? LM.Get("ai_ruler_grant_" + aide.grant) + (aide.reply.Length > 0 ? " · " + aide.reply : "") : LM.Get("ai_ruler_grant_none");
            cell.Text(answer, 10f, 28f, pick.W - 20f, 22f, ShellColors.Muted, 13f);
            y += 64f;
        }
        pick.Paragraph(0f, pick.H - 44f, pick.W, LM.Get("ai_ruler_aides_tip"), ShellColors.Muted, 13f);
    }

    private static string LeanWord(int lean, AiRulerLively set) =>
        LM.Get(lean >= 75 ? "ai_ruler_lean_close" : lean >= 55 ? "ai_ruler_lean_loyal" : lean >= set.lean_sore ? "ai_ruler_lean_cool" : "ai_ruler_lean_sore");

    private static string AimIcon(string aim) => aim.Split('_')[0] switch { "heir" => "crown", "consort" => "phoenix", "minister" => "minister", _ => "military" };

    // ───────── 国书 ─────────
    private void DrawLetters(Pane page, float top, Kingdom realm, AiRulerSeat seat)
    {
        float tall = page.H - top;
        List<AiRulerLetter> letters = AiRulerLetters.Of(realm);
        Pane card = page.Card(0f, top, page.W, tall, LM.Get("ai_ruler_letters"), "tablet", string.Format(LM.Get("ai_ruler_letter_count"), letters.Count), true);
        if (!seat.edicts)
        {
            card.Empty("tablet", LM.Get("ai_ruler_lively_closed"));
            return;
        }
        if (letters.Count == 0)
        {
            card.Empty("tablet", LM.Get("ai_ruler_letters_none"));
            return;
        }
        const float row = 92f;
        float full = letters.Count * row - 6f;
        Pane field = full > card.H ? card.Scroll(0f, 0f, card.W, card.H, full, "aiLetters") : card;
        float wide = full > card.H ? card.W - 14f : card.W;
        for (int i = 0; i < letters.Count; i++)
        {
            AiRulerLetter letter = letters[i];
            bool mine = letter.from == realm.id;
            Pane cell = field.Cell(0f, i * row, wide, row - 6f, i == 0);
            Kingdom from = World.world.kingdoms.get(letter.from), to = World.world.kingdoms.get(letter.to);
            if (from?.data != null) cell.Flag(from, 10f, 10f, 34f);
            cell.Text("›", 48f, 10f, 16f, 34f, ShellColors.Muted, 18f);
            if (to?.data != null) cell.Flag(to, 64f, 10f, 34f);
            cell.Text($"{letter.from_name} › {letter.to_name} · {LM.Get("ai_ruler_letter_kind_" + letter.kind)}", 108f, 4f, wide - 260f, 22f, mine ? ShellColors.Gold : ShellColors.Cyan, 15f);
            cell.Text(letter.era, wide - 150f, 4f, 140f, 22f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            cell.Text("“" + letter.text + "”", 108f, 26f, wide - 118f, 26f, ShellColors.Text, 15f);
            string answer = letter.answered_at >= 0d ? string.Format(LM.Get("ai_ruler_letter_answered"), letter.to_name, letter.answer) : LM.Get("ai_ruler_letter_unanswered");
            cell.Text(answer, 108f, 54f, wide - 118f, 24f, letter.answered_at >= 0d ? ShellColors.Hex(0xE6DCC0) : ShellColors.Muted, 14f);
        }
    }
}
