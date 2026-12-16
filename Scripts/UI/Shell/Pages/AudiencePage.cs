using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 「召见」：王国、帝国窗口左栏的一页，两副样子——
//   · 名册(参考稿 y02)：可召之人八个一页，有事可问的在前；右边是选中的人与能问什么，点「召见」到人物窗口面谈；
//   · 对质(参考稿 y03)：两人同在殿上，各说各的，各自照实情核
public sealed class AudiencePage
{
    public const string Id = "audience_page";
    private const int Rows = 8;
    private const float Gap = 8f;

    // 从人物窗口请来对质的两位；窗口打开时取走
    private static (int world, long host, long a, long b)? _pending;

    private readonly Action _redraw;
    private string _group = "";
    private int _page;
    private long _host = -1L, _picked = -1L, _a = -1L, _b = -1L;
    // 名册要扫全朝的人，翻页、选人时接着用；有了新问答、换了国才重列
    private List<AudienceEntry> _entries;
    private int _listed = -1;
    private string _draft = "";
    private double _faced = -1d;

    public AudiencePage(Action redraw) => _redraw = redraw;

    public static void OpenFace(Kingdom host, PersonView a, PersonView b)
    {
        _pending = (ScribeArchive.World, host.id, a.Identity.id, b.Identity.id);
        KingdomOverviewWindow.Open(host, Id);
    }

    public void Reset()
    {
        _group = _draft = "";
        _page = 0;
        _entries = null;
        _picked = _a = _b = -1L;
        if (_pending is not { } pair) return;
        _pending = null;
        if (pair.world != ScribeArchive.World) return;
        (_host, _a, _b) = (pair.host, pair.a, pair.b);
        _faced = World.world.getCurWorldTime();
    }

    public void Draw(RealmShell shell, Kingdom realm)
    {
        Pane page = shell.OpenPage();
        if (_host != realm.id)
        {
            Reset();
            _host = realm.id;
        }
        PixelLabel clock = null;
        AudienceGuest a = One(_a, realm), b = One(_b, realm);
        if (a != null && b != null) clock = DrawFace(page, realm, a, b);
        else DrawRoster(page, realm);
        AiRulerWatch.Attach(page, _redraw, clock, () => AudienceBook.Revision, AudienceParts.Seconds);
    }

    // 对质途中人没了、去了别国，就回名册
    private static AudienceGuest One(long id, Kingdom realm) =>
        id >= 0 && Audience.GuestOf(SpecificClanManager.getPerson(id)) is { } guest && guest.Host == realm && Audience.Why(guest) == null ? guest : null;

    private static Color32 ToneOf(int tone) => tone < 0 ? ShellColors.Red : tone > 0 ? ShellColors.Cyan : ShellColors.Text;

    // ───────── 名册 ─────────
    private void DrawRoster(Pane page, Kingdom realm)
    {
        if (_entries == null || _listed != AudienceBook.Revision)
        {
            _entries = AudienceRoster.Of(realm);
            _listed = AudienceBook.Revision;
        }
        List<AudienceEntry> shown = _entries.Where(entry => _group.Length == 0 || entry.Group == _group).ToList();
        (string, bool, UnityAction) Chip(string group) => (LM.Get("audience_g_" + (group.Length == 0 ? "all" : group)), _group == group, () =>
        {
            _group = group;
            _page = 0;
            _redraw();
        });
        float top = RealmShell.Head(page, new[] { Chip("") }.Concat(AudienceRoster.Groups.Select(Chip)).ToArray(),
            ("people", string.Format(LM.Get("audience_count"), shown.Count), ShellColors.Text, null));
        const float side = 296f;
        float left = page.W - side - Gap, tall = page.H - top;
        Pane list = page.Card(0f, top, left, tall, LM.Get("audience_roster"), "people", LM.Get("audience_roster_order"));
        if (shown.Count == 0)
        {
            list.Empty("people", LM.Get("audience_roster_none"));
            return;
        }
        int pages = (shown.Count + Rows - 1) / Rows;
        _page = Mathf.Clamp(_page, 0, pages - 1);
        List<AudienceEntry> here = shown.Skip(_page * Rows).Take(Rows).ToList();
        AudienceEntry picked = shown.Find(entry => entry.Guest.Who.Identity.id == _picked) ?? here[0];
        float foot = pages > 1 ? 34f : 0f, wide = (list.W - Gap) / 2f, height = (list.H - foot - Gap * 3f) / 4f;
        for (int i = 0; i < here.Count; i++)
        {
            AudienceEntry entry = here[i];
            AudienceGuest guest = entry.Guest;
            Pane cell = list.Cell(i % 2 * (wide + Gap), i / 2 * (height + Gap), wide, height, entry == picked);
            const float size = 66f;
            cell.Avatar(guest.Who, 12f, (height - size) / 2f, size, guest.Faction, null, guest.From ?? realm);
            float at = size + 28f, middle = height / 2f, name = Mathf.Min(wide - at - 60f, Pane.TextWidth(guest.Who.Name, 18f) + 4f);
            cell.Text(guest.Who.Name, at, middle - 28f, name, 26f, ShellColors.Text, 18f);
            cell.Text(guest.Post, at + name + 8f, middle - 27f, wide - at - name - 16f, 24f, ShellColors.Muted, 14f);
            AudienceTopic topic = entry.Topics[0];
            bool pressing = topic.Weight >= AudienceTopic.Pressing;
            cell.Icon(topic.Icon, at, middle + 1f, 28f, !pressing);
            cell.Text(pressing ? topic.Line : LM.Get("audience_t_quiet"), at + 34f, middle + 1f, wide - at - 42f, 28f, pressing ? ToneOf(topic.Tone) : ShellColors.Muted);
            long id = guest.Who.Identity.id;
            cell.Hit(0f, 0f, wide, height, () =>
            {
                _picked = id;
                _redraw();
            });
        }
        list.Pager(list.W, list.H - 28f, _page, pages, turned =>
        {
            _page = turned;
            _picked = -1L;
            _redraw();
        });
        DrawPicked(page.Card(left + Gap, top, side, tall, picked.Guest.Who.Name, "hu", null, true), realm, picked);
    }

    private static void DrawPicked(Pane card, Kingdom realm, AudienceEntry entry)
    {
        AudienceGuest guest = entry.Guest;
        PersonView who = guest.Who;
        card.Avatar(who, card.W / 2f - 58f, 6f, 116f, guest.Faction, () => ShellPeople.Open(who), guest.From ?? realm);
        card.Text(guest.Post, 0f, 130f, card.W, 26f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
        string line = string.Join(" · ", new[] { guest.Faction?.Name, who.Identity._specificClan?.GetDisplayName(), string.Format(LM.Get("realm_age"), who.Age) }
            .Where(text => !string.IsNullOrEmpty(text)));
        card.Text(line, 0f, 156f, card.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        card.Fill(0f, 184f, card.W, 2f, ShellColors.Rule);
        float y = 192f;
        if (guest.Envoy)
        {
            card.Line(0f, y, card.W, "envoy", LM.Get("audience_purpose"), entry.Topics[0].Line, ShellColors.Cyan);
            card.Line(0f, y + 34f, card.W, "hands", LM.Get("audience_ties"), DiplomacyLedger.Opinion(guest.From, guest.Host).ToString(), ShellColors.Text);
            y += 68f;
        }
        else
        {
            if (guest.Faction is { } faction)
            {
                float favor = CourtSystem.FactionState(realm.GetEmpire(), faction).favor;
                card.Meter(0f, y, card.W, "gentry", LM.Get("court_col_favor"), favor / 100f, ShellColors.Gold, Mathf.RoundToInt(favor).ToString(), 56f, 40f,
                    string.Format(LM.Get("audience_favor_tip"), faction.Name));
                y += 34f;
            }
            PersonalClanIdentity foe = (who.Identity.ties ?? new List<PersonalTie>()).Where(tie => tie is { kind: PersonalTieSystem.Rival })
                .Select(tie => SpecificClanManager.getPerson(tie.other)).FirstOrDefault(person => person is { is_alive: true });
            card.Line(0f, y, card.W, "swords", LM.Get("audience_foe"), foe == null ? LM.Get("label_none") : foe.name, foe == null ? ShellColors.Muted : ShellColors.Red);
            string ambition = who.Identity.ambition;
            card.Line(0f, y + 34f, card.W, "flag", LM.Get("clan_tie_ambition"), string.IsNullOrEmpty(ambition) ? LM.Get("label_none") : LM.Get("ambition_" + ambition),
                string.IsNullOrEmpty(ambition) ? ShellColors.Muted : ShellColors.Text);
            y += 68f;
        }
        card.Fill(0f, y + 2f, card.W, 2f, ShellColors.Rule);
        card.Text(LM.Get("audience_may_ask"), 0f, y + 8f, card.W, 24f, ShellColors.Muted, 14f);
        y += 36f;
        bool ready = Audience.Provider != null;
        // 点一句就召来当面问；没填接口的先上殿，殿上会指去设置
        foreach ((string icon, string text) in AudienceTalk.Suggestions(guest, null))
        {
            Pane cell = card.Cell(0f, y, card.W, 40f);
            cell.Icon(icon, 10f, 6f);
            cell.Text(text, 46f, 0f, card.W - 52f, 40f);
            cell.Hit(0f, 0f, card.W, 40f, () =>
            {
                if (ready && Audience.Ask == null) Audience.Speak(guest, text);
                Summon(guest);
            }, text, LM.Get("audience_cost"));
            y += 46f;
        }
        card.Button(LM.Get("audience_summon"), 0f, card.H - 42f, card.W, 42f, () => Summon(guest), false, true, null, null, 18f);
    }

    private static void Summon(AudienceGuest guest)
    {
        Audience.Receive(guest);
        SpecificClanWindow.ShowFor(guest.Who.Identity, SpecificClanWindow.Page.Audience);
    }

    // ───────── 对质 ─────────
    private PixelLabel DrawFace(Pane page, Kingdom realm, AudienceGuest a, AudienceGuest b)
    {
        // 这一场里两人各自最近说的一句
        AudienceTurn Of(AudienceGuest guest, AudienceGuest other) =>
            AudienceBook.Of(guest.Who.Identity.id)?.turns.LastOrDefault(turn => turn.at >= _faced && turn.face == other.Who.Name);
        AudienceTurn left = Of(a, b), right = Of(b, a), last = right == null || left != null && left.at > right.at ? left : right;
        int round = AudienceBook.Of(a.Who.Identity.id)?.turns.Count(turn => turn.at >= _faced && turn.face == b.Who.Name) ?? 0;
        var facts = new List<(string, string, Color32, string)>();
        if (round > 0) facts.Add(("brush", string.Format(LM.Get("audience_round"), round), ShellColors.Text, null));
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
        {
            (LM.Get("audience_roster"), false, () =>
            {
                _a = _b = -1L;
                _redraw();
            }),
            (a.Who.Name + " · " + b.Who.Name, true, null)
        }, facts.ToArray());

        const float stageHeight = 300f, cards = 200f;
        Pane stage = AudienceParts.Hall(page, realm, 0f, top, page.W, stageHeight);
        AudienceParts.Providers(stage);
        // 站在话框上头
        void Stand(float feet)
        {
            stage.Figure(a.Who, page.W * 0.33f, feet, 7f, null, () => ShellPeople.Open(a.Who), realm);
            stage.Figure(b.Who, page.W * 0.67f, feet, 7f, null, () => ShellPeople.Open(b.Who), realm);
        }
        PixelLabel clock = null;
        bool Ours(AudienceAsk ask) => ask?.Other.Identity != null && (ask.Guest.Who.Identity.id == a.Who.Identity.id || ask.Guest.Who.Identity.id == b.Who.Identity.id);
        if (Audience.Provider == null) AudienceParts.Unset(stage);
        else if (Ours(Audience.Ask)) clock = AudienceParts.Thinking(stage);
        else if (Ours(Audience.Trouble?.Ask)) AudienceParts.NoReply(stage);
        else if (last != null)
        {
            AudienceGuest speaker = last == left ? a : b;
            Stand(Mathf.Min(222f, AudienceParts.Speech(stage, speaker.Post + " " + speaker.Who.Name, last.mood, last.say) - 4f));
        }
        else Stand(222f);

        float y = top + stageHeight + Gap, half = (page.W - Gap) / 2f;
        Side(page.Card(0f, y, half, cards, a.Who.Name, "hu", a.Post, last != null && last == left), left);
        Side(page.Card(half + Gap, y, half, cards, b.Who.Name, "hu", b.Post, last != null && last == right), right);
        y += cards + Gap;
        // 点名问一个人，只算一次花费；没问过时先一并问
        var questions = new List<(string, string, Action)>();
        void Point(AudienceGuest one, AudienceGuest other, AudienceTurn said)
        {
            string next = said?.next.FirstOrDefault();
            if (next != null) questions.Add(("hu", string.Format(LM.Get("audience_point"), one.Who.Name, next), () => Audience.Speak(one, next, other.Who, both: false)));
        }
        Point(a, b, left);
        Point(b, a, right);
        foreach (string key in new[] { "audience_q_face", "audience_q_blame" })
            if (questions.Count < 2) questions.Add(("swords", LM.Get(key), () => Audience.Speak(a, LM.Get(key), b.Who)));
        AudienceParts.Questions(page, 0f, y, page.W, questions);
        y += 38f + Gap;
        AudienceParts.AskBox(page, 0f, y, page.W, LM.Get("audience_hint_both"), () => _draft, text => _draft = text, words =>
        {
            // 话里只点了一人的名，就只问他
            bool first = words.Contains(a.Who.Name), second = words.Contains(b.Who.Name);
            if (second && !first) Audience.Speak(b, words, a.Who, both: false);
            else Audience.Speak(a, words, b.Who, both: first == second);
        });
        AudienceParts.Deeds(page, 0f, y + 38f + Gap, page.W, AudienceActs.OfPair(a, b), a, b);
        return clock;
    }

    private static void Side(Pane card, AudienceTurn turn)
    {
        if (turn == null || turn.marks.Count == 0)
        {
            card.Text(LM.Get(turn == null ? "audience_not_spoken" : "audience_marks_empty"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        // 卡片放得下两条，不实的、瞒着的先摆
        float y = 0f;
        foreach (AudienceMark mark in turn.marks.OrderBy(mark => mark.verdict == AudienceMark.True).Take(2))
        {
            AudienceParts.Mark(card, 0f, y, card.W, mark);
            y += 68f;
        }
    }
}
