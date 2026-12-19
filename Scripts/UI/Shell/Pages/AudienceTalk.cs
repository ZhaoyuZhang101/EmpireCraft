using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 「问对」(参考稿 y01、y04、pa01、pa02)：人物窗口的一页。左边殿上一问一答、现成问句、自己写一句、处置；右边所问、言外(话里几句真几句假)、此前，
// 来使的右边是来意、言外、成约。另两面：旧约(历年之约)、旧录(历来的问答与处置)
public sealed class AudienceTalk
{
    private const float StageWidth = 640f, Gap = 8f;

    private readonly Action _redraw;
    private enum Face { Talk, Pacts, Record }

    private readonly AudiencePactView _pacts;
    private Face _face;
    private int _page;
    private long _person = -1L;
    private string _draft = "";
    // 不肯说的那块牌子收起来了(按那一问的时间认)
    private double _hushed = -1d;

    public AudienceTalk(Action redraw)
    {
        _redraw = redraw;
        _pacts = new AudiencePactView(redraw);
    }

    public void Reset()
    {
        _face = Face.Talk;
        _pacts.Reset();
        _page = 0;
        _draft = "";
        _hushed = -1d;
    }

    public void Draw(Pane page, AudienceGuest guest)
    {
        string why = Audience.Why(guest);
        AudienceRecord record = guest == null ? null : AudienceBook.Of(guest.Who.Identity.id);
        // 已故的、不在任何国的：还能翻旧录
        if (guest == null)
        {
            page.Empty("hu", LM.Get(why));
            return;
        }
        if (_person != guest.Who.Identity.id)
        {
            Reset();
            _person = guest.Who.Identity.id;
        }
        if (why != null && record != null) _face = Face.Record;
        // 旧约是国与国的事：来使、君主自己的页上才有
        bool bound = guest.Envoy || guest.Heaven && AudiencePacts.Of(guest.Host).Count > 0;
        if (!bound && _face == Face.Pacts) _face = Face.Talk;
        (string, bool, UnityAction) Chip(Face face, string key) => (LM.Get(key), _face == face, () => Turn(face));
        var chips = new List<(string, bool, UnityAction)> { Chip(Face.Talk, "audience_talk") };
        if (bound) chips.Add(Chip(Face.Pacts, "audience_pacts"));
        chips.Add(Chip(Face.Record, "audience_record"));
        float top = RealmShell.Head(page, chips.ToArray(), _face == Face.Pacts
            ? new[] { ("edict", string.Format(LM.Get("audience_pacts_on"), AudiencePactView.ActiveOf(guest.Host)), ShellColors.Cyan, (string)null) } : Facts(guest).ToArray());
        PixelLabel clock = null;
        if (_face == Face.Record) DrawRecord(page, top, record);
        else if (_face == Face.Pacts) _pacts.DrawPacts(page, top, guest.Host, guest.From);
        else if (why != null) page.Empty("hu", LM.Get(why));
        else clock = DrawTalk(page, top, guest, record);
        AiRulerWatch.Attach(page, _redraw, clock, () => AudienceBook.Revision, AudienceParts.Seconds);
    }

    private void Turn(Face face)
    {
        _face = face;
        _redraw();
    }

    private static List<(string, string, Color32, string)> Facts(AudienceGuest guest)
    {
        var facts = new List<(string, string, Color32, string)>();
        if (guest.Envoy) facts.Add(("envoy", LM.Get("audience_g_envoy"), ShellColors.Cyan, guest.From.GetKingdomFullName()));
        if (guest.Faction is { } faction)
        {
            float favor = CourtSystem.FactionState(guest.Host.GetEmpire(), faction).favor;
            facts.Add(("gentry", $"{LM.Get("court_col_favor")} {Mathf.RoundToInt(favor)}", ShellColors.Text, string.Format(LM.Get("audience_favor_tip"), faction.Name)));
        }
        PersonalClanIdentity self = guest.Who.Identity;
        if (!guest.Envoy && !string.IsNullOrEmpty(self.ambition) && !self.ambition_done)
            facts.Add(("flag", string.Format(LM.Get("audience_f_ambition"), LM.Get("ambition_" + self.ambition)), ShellColors.Muted, null));
        return facts;
    }

    // ───────── 面谈 ─────────
    private PixelLabel DrawTalk(Pane page, float top, AudienceGuest guest, AudienceRecord record)
    {
        List<AudienceDeed> deeds = AudienceActs.Of(guest);
        float foot = deeds.Count > 0 ? 50f + Gap : 0f, height = page.H - top, stageHeight = height - 38f * 2f - Gap * 2f - foot;
        AudienceTurn last = record?.turns.LastOrDefault();
        PixelLabel clock = null;
        Pane stage = AudienceParts.Hall(page, guest.Host, 0f, top, StageWidth, stageHeight);
        AudienceParts.Providers(stage);
        bool mine = Audience.Ask?.Guest.Who.Identity.id == guest.Who.Identity.id, trouble = Audience.Trouble?.Ask.Guest.Who.Identity.id == guest.Who.Identity.id,
            silent = last is { refused: true } && _hushed != last.at;
        float feet = stageHeight - 148f;
        // 人站在话框上头：话长框高就往里站
        void Stand() { if (!guest.Heaven) stage.Figure(guest.Who, StageWidth / 2f, feet, 10f, null, null, guest.From ?? guest.Host); }
        bool plain = Audience.Provider != null && !mine && !trouble && !silent && last != null;
        if (!plain) Stand();
        if (Audience.Provider == null) AudienceParts.Unset(stage);
        else if (mine) clock = AudienceParts.Thinking(stage);
        else if (trouble) AudienceParts.NoReply(stage);
        else if (silent)
            AudienceParts.Silent(stage, guest, last, () =>
            {
                _hushed = last.at;
                _redraw();
            });
        else if (last != null)
        {
            feet = Mathf.Min(feet, AudienceParts.Speech(stage, guest.Post + " " + guest.Who.Name, last.mood, last.say) - 4f);
            Stand();
        }

        float y = top + stageHeight + Gap;
        AudienceParts.Questions(page, 0f, y, StageWidth, Suggestions(guest, last).Select(item => (item.icon, item.text, (Action)(() => Audience.Speak(guest, item.text)))).ToList());
        y += 38f + Gap;
        AudienceParts.AskBox(page, 0f, y, StageWidth, LM.Get("audience_hint"), () => _draft, text => _draft = text, words => Audience.Speak(guest, words));
        if (deeds.Count > 0) AudienceParts.Deeds(page, 0f, y + 38f + Gap, StageWidth, deeds, guest);

        float side = StageWidth + Gap, wide = page.W - side;
        if (guest.Envoy)
        {
            const float purpose = 104f, beyond = 186f;
            DrawPurpose(page.Card(side, top, wide, purpose, LM.Get("audience_purpose"), "envoy"), guest);
            DrawBeyond(page.Card(side, top + purpose + Gap, wide, beyond, LM.Get("audience_beyond"), "eye", LM.Get("audience_checked")), last);
            _pacts.DrawDeal(page.Card(side, top + purpose + beyond + Gap * 2f, wide, height - purpose - beyond - Gap * 2f, LM.Get("audience_pact"), "edict", LM.Get("audience_pact_hint"), true), guest);
            return clock;
        }
        const float asked = 92f;
        Pane ask = page.Card(side, top, wide, asked, LM.Get("audience_asked"), "brush", last == null ? null : string.Format(LM.Get("audience_nth"), record.turns.Count));
        ask.Text(last == null ? LM.Get("audience_not_yet") : last.ask, 0f, 0f, ask.W, 30f, last == null ? ShellColors.Muted : ShellColors.Text, 17f);
        // 上天问交给 AI 执政的君主：他表的态与应允的事(记进天命，随后照办)
        if (last is { heed.Length: > 0 }) ask.Text(HeedLine(last), 0f, 30f, ask.W, 24f, HeedTone(last.heed), 14f);
        const float before = 92f;
        DrawMarks(page.Card(side, top + asked + Gap, wide, height - asked - before - Gap * 2f, LM.Get("audience_beyond"), "eye", LM.Get("audience_checked"), last is { marks.Count: > 0 }), record, last);
        Pane past = page.Card(side, top + height - before, wide, before, LM.Get("audience_before"), "tablet");
        AudienceTurn old = record == null || record.turns.Count < 2 ? null : record.turns[record.turns.Count - 2];
        if (old == null) past.Text(LM.Get("audience_first"), 0f, 0f, past.W, 32f, ShellColors.Muted);
        else
        {
            Pane cell = past.Cell(0f, 0f, past.W, 34f);
            cell.Text(old.ask, 10f, 0f, past.W - 20f, 34f);
            cell.Hit(0f, 0f, past.W, 34f, () => Turn(Face.Record), old.ask, old.say);
        }
        return clock;
    }

    public static string HeedLine(AudienceTurn turn) => LM.Get("audience_heed_" + turn.heed) + (turn.charge.Length > 0 ? LM.Get("punct_colon") + turn.charge : "");

    private static Color32 HeedTone(string heed) => heed switch { "obey" => ShellColors.Green, "half" => ShellColors.Cyan, _ => ShellColors.Red };

    // 上回答话带出来的追问；没有就按他眼下的处境
    public static List<(string icon, string text)> Suggestions(AudienceGuest guest, AudienceTurn last)
    {
        List<(string icon, string text)> found = (last?.next ?? new List<string>()).Select(text => ("brush", text)).ToList();
        foreach (AudienceTopic topic in AudienceRoster.Topics(guest))
            if (found.Count < 3 && !found.Exists(item => item.text == topic.Ask)) found.Add((topic.Icon, topic.Ask));
        return found.Take(3).ToList();
    }

    private static void DrawPurpose(Pane card, AudienceGuest guest)
    {
        card.Flag(guest.From, 0f, 0f, 62f);
        card.Text(AudienceRoster.Topics(guest)[0].Line, 74f, 0f, card.W - 74f, 24f, ShellColors.Text, 17f);
        War war = AiRulerActs.WarBetween(guest.Host, guest.From);
        card.Text(string.Format(LM.Get("audience_f_ties"), DiplomacyLedger.Opinion(guest.From, guest.Host)) + (war == null ? "" : " · " + string.Format(LM.Get("audience_f_war_years"), (int)WarSituation.WarYears(war))),
            74f, 24f, card.W - 74f, 20f, ShellColors.Muted, 14f);
    }

    // 来使的右栏窄：只摆两条，不实与隐瞒的在前；全的在旧录里
    private static void DrawBeyond(Pane card, AudienceTurn last)
    {
        List<AudienceMark> marks = (last?.marks ?? new List<AudienceMark>()).OrderBy(mark => mark.verdict == AudienceMark.True).Take(2).ToList();
        for (int i = 0; i < marks.Count; i++) AudienceParts.Mark(card, 0f, i * 68f, card.W, marks[i]);
        if (marks.Count == 0) card.Text(LM.Get(last == null ? "audience_marks_none" : "audience_marks_empty"), 0f, (card.H - 24f) / 2f, card.W, 24f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
    }

    private static void DrawMarks(Pane card, AudienceRecord record, AudienceTurn last)
    {
        float y = 0f;
        foreach (AudienceMark mark in last?.marks ?? new List<AudienceMark>())
        {
            AudienceParts.Mark(card, 0f, y, card.W, mark);
            y += 68f;
        }
        if (y == 0f) card.Text(LM.Get(last == null ? "audience_marks_none" : "audience_marks_empty"), 0f, 60f, card.W, 24f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        int truths = record?.truths ?? 0, all = truths + (record?.lies ?? 0);
        card.Meter(0f, card.H - 56f, card.W, "eye", LM.Get("audience_credit"), all == 0 ? 0f : truths / (float)all, ShellColors.Orange,
            all == 0 ? LM.Get("audience_credit_none") : string.Format(LM.Get("audience_credit_of"), all, truths), 72f, 92f, LM.Get("audience_credit_tip"));
        AudienceParts.Legend(card, 2f, card.H - 24f);
    }

    // ───────── 旧录 ─────────
    private void DrawRecord(Pane page, float top, AudienceRecord record)
    {
        const int rows = 4;
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("audience_record"), "tablet");
        List<AudienceTurn> turns = record == null ? new List<AudienceTurn>() : Enumerable.Reverse(record.turns).ToList();
        if (turns.Count == 0)
        {
            card.Empty("tablet", LM.Get("audience_first"));
            return;
        }
        int pages = (turns.Count + rows - 1) / rows;
        _page = Mathf.Clamp(_page, 0, pages - 1);
        float tall = (card.H - 34f) / rows;
        List<AudienceTurn> shown = turns.Skip(_page * rows).Take(rows).ToList();
        for (int i = 0; i < shown.Count; i++)
        {
            AudienceTurn turn = shown[i];
            const float marks = 300f;
            Pane cell = card.Cell(0f, i * tall, card.W, tall - 6f);
            cell.Text(turn.era, 12f, 8f, 110f, 22f, ShellColors.Cyan, 14f);
            cell.Text(turn.ask, 126f, 8f, cell.W - marks - 146f, 22f, ShellColors.Gold);
            cell.Text(string.Format(LM.Get("audience_quote"), turn.say), 12f, 36f, cell.W - marks - 32f, tall - 74f, ShellColors.Text, 15f, TextAnchor.UpperLeft, true);
            string tail = string.Join(" · ", new[] { turn.mood, turn.face.Length > 0 ? string.Format(LM.Get("audience_face_with"), turn.face) : "", turn.heed.Length > 0 ? HeedLine(turn) : "", turn.deal }
                .Where(text => text.Length > 0));
            cell.Text(tail, 12f, tall - 34f, cell.W - marks - 32f, 22f, ShellColors.Muted, 14f);
            cell.Fill(cell.W - marks - 10f, 8f, 2f, tall - 22f, ShellColors.Rule);
            for (int at = 0; at < turn.marks.Count; at++)
            {
                AudienceMark mark = turn.marks[at];
                float y = 8f + at * 28f;
                AudienceParts.Verdict(cell, cell.W - marks + 4f, y + 6f, mark.verdict);
                cell.Text(mark.verdict == AudienceMark.Hidden ? mark.real : mark.says, cell.W - marks + 28f, y, marks - 40f, 26f, ShellColors.Text, 14f);
                cell.Hit(cell.W - marks, y, marks, 26f, null, mark.says, mark.real);
            }
        }
        card.Pager(card.W, card.H - 28f, _page, pages, turned =>
        {
            _page = turned;
            _redraw();
        });
    }
}
