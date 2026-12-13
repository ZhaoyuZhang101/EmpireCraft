using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 诉求天平(「天平」页的一签)：现议——朝堂各派怎么站、各派的议题一格一件、挑中的一件两环(廷议、批红)加砝码；
// 换票——三栏的交换台；立诉求——挑派系、挑议题；往期——办完的、正施行的、地方在推的。
// 议会国家没有奏议，同一张版面改看下一件议案的表决。规则与说法都在 CourtSystem / ParliamentBillSystem / ClaimScalePanel
public sealed class ClaimsScaleBoard
{
    public const int Now = 0, Trade = 1, Propose = 2, Past = 3;

    private readonly Action _redraw;
    private int _section;
    // 现议：挑中看的议题(空 = 眼下这件奏议，没有就头一件)
    private string _issue;
    private string _faction, _partner;
    private bool _all;

    private Empire _empire;
    private bool _court, _bills;

    // 各派能提的议题：验条件要查目标，一个月内只算一次(办了事就清)
    private sealed class Candidate
    {
        public FixedFaction Faction;
        public TemporaryFaction Claim;
        public bool Pick;
        public string Blocked;
    }

    private List<Candidate> _candidates;
    private (long empire, int month) _stamp = (-1L, -1);

    public ClaimsScaleBoard(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _section = Now;
        _issue = _faction = _partner = null;
        _all = false;
        _candidates = null;
    }

    private static string L(string key) => ClaimScalePanel.L(key);

    private void Redo()
    {
        _candidates = null;
        _redraw();
    }

    private void Turn(int section)
    {
        _section = section;
        _redraw();
    }

    // 页首右边的小页签；返回这一国有没有这几页
    public void Head(Pane page, Empire empire)
    {
        Bind(empire);
        var keys = new List<int> { Now };
        if (_court) keys.Add(Trade);
        if (_court || _bills) keys.Add(Propose);
        keys.Add(Past);
        if (!keys.Contains(_section)) _section = Now;
        page.Choice(page.W - 38f, 0f, keys.Select(key => (L("claim_tab_" + key), key == _section, (UnityAction)(() => Turn(key)))).ToArray());
        page.Square(page.W - 30f, 0f, "?", null, LM.Get("claim_scale_title") + "\n" + L(_court ? "claim_scale_intro_court" : "claim_scale_intro_other"));
    }

    private void Bind(Empire empire)
    {
        if (_empire != empire) _candidates = null;
        _empire = empire;
        ClaimScalePanel.Use(empire);
        _court = CourtSystem.Applies(empire);
        _bills = !_court && ParliamentBillSystem.Applies(empire);
    }

    public void Draw(Pane page, float top, Empire empire)
    {
        Bind(empire);
        switch (_section)
        {
            case Trade: DrawTrade(page, top); break;
            case Propose: DrawPropose(page, top); break;
            case Past: DrawPast(page, top); break;
            default:
                if (_court || _bills) DrawNow(page, top);
                else DrawPast(page, top);
                break;
        }
    }

    // ───────── 一件议题的账 ─────────
    private sealed class View
    {
        public FixedFaction Proposer;
        public TemporaryFaction Claim;
        public CourtMemorial Memorial;
        public Candidate Candidate;
        public List<(FixedFaction faction, string id, string name, int stance, float weight)> Rows = new();
        public float Support, Line, Chance;
        public List<CourtScaleFactor> Factors = new();
        public bool Times;
    }

    private View ViewOf(Candidate candidate)
    {
        CourtMemorial memorial = _court ? CourtSystem.State(_empire)?.memorial : null;
        var view = new View { Proposer = candidate.Faction, Claim = candidate.Claim, Candidate = candidate, Line = _court ? CourtSystem.DebateThreshold : 50f };
        if (memorial != null && CourtSystem.FindClaim(_empire, memorial) == candidate.Claim) view.Memorial = memorial;
        if (_bills)
        {
            (FixedFaction sponsor, TemporaryFaction next, ParliamentBillSystem.Tally tally) = ParliamentBillSystem.Preview(_empire);
            if (next != null && tally != null && next.type == candidate.Claim.type && sponsor == candidate.Faction)
                view.Rows = tally.Parties.Select(item => (item.party, item.party.GetID(), item.party.Name, item.vote, (float)item.seats)).ToList();
            else
            {
                Dictionary<string, int> seats = (_empire.data.constitutional_economy.parliament_seats ?? new()).GroupBy(seat => seat.faction_id ?? "")
                    .ToDictionary(group => group.Key, group => group.Count());
                view.Rows = CourtSystem.Factions(_empire).Select(faction => (faction, faction.GetID(), faction.Name,
                    faction == candidate.Faction ? 1 : CourtIssues.StanceLevel(CourtIssues.Stance(faction, candidate.Claim)),
                    seats.TryGetValue(faction.GetID(), out int count) ? count : (float)faction.CentralRatio)).ToList();
            }
            view.Chance = PartyFinanceSystem.Approval(_empire) / 100f;
            foreach (KeyValuePair<string, float> part in _empire.data.constitutional_economy.government_approval_parts ?? new Dictionary<string, float>())
                if (Mathf.Abs(part.Value) >= 0.5f) view.Factors.Add(new CourtScaleFactor { key = part.Key, value = part.Value / 100f });
        }
        else if (view.Memorial is { stage: >= 2 } && memorial.stances.Count > 0)
            view.Rows = memorial.stances.Select(pair =>
            {
                FixedFaction faction = CourtSystem.FindFaction(_empire, pair.Key);
                return (faction, pair.Key, faction?.Name ?? pair.Key, pair.Value, memorial.weights.TryGetValue(pair.Key, out float weight) ? weight : 0f);
            }).ToList();
        else
            view.Rows = CourtSystem.DebateStances(_empire, candidate.Claim, candidate.Faction, view.Memorial)
                .Select(item => (item.faction, item.faction.GetID(), item.faction.Name, item.stance, item.weight)).ToList();
        view.Rows = view.Rows.OrderByDescending(row => row.stance).ThenByDescending(row => row.weight).ToList();
        view.Support = view.Memorial is { stage: >= 2, support: >= 0f } ? memorial.support
            : ClaimScalePanel.Share(view.Rows.Select(row => (row.name, row.stance, row.weight)).ToList());
        if (_bills) return view;
        // 批红：议过的用实际赞成率，没议的拿预估的赞成率估；施行中的看施行各项倍数
        if (view.Memorial is { stage: >= 4 })
        {
            view.Claim.MonthlyRate(view.Factors, out _);
            view.Times = true;
            view.Chance = view.Claim.progressMax <= 0f ? 0f : view.Claim.progress / view.Claim.progressMax;
            return view;
        }
        var preview = view.Memorial is { stage: >= 2 } ? memorial : new CourtMemorial { support = view.Support, bid = view.Memorial?.bid ?? 0f };
        view.Factors = CourtSystem.ApprovalFactors(_empire, preview, candidate.Claim.type, candidate.Faction)
            .Where(factor => Mathf.Abs(factor.value) >= 0.005f).ToList();
        view.Chance = CourtSystem.Chance(view.Factors);
        return view;
    }

    private List<FixedFaction> Factions()
    {
        List<FixedFaction> factions = CourtSystem.Factions(_empire).Where(faction => faction != null && !faction.Ban).ToList();
        return factions.Count > 0 ? factions : _empire.CoreKingdom?.GetRegime()?.GetPlayerFactions()?.Where(faction => faction != null && !faction.Ban).ToList()
                                              ?? new List<FixedFaction>();
    }

    // 眼下这件奏议在前，能上奏的其次；同一派同类只留一条
    private List<Candidate> Candidates()
    {
        int month = World.world == null ? 0 : Date.getMonthsSince(0d);
        if (_candidates != null && _stamp == (_empire.id, month)) return _candidates;
        _stamp = (_empire.id, month);
        CourtMemorial memorial = _court ? CourtSystem.State(_empire)?.memorial : null;
        TemporaryFaction current = memorial == null ? null : CourtSystem.FindClaim(_empire, memorial);
        _candidates = new List<Candidate>();
        foreach (FixedFaction faction in Factions())
        foreach (TemporaryFaction claim in (faction.TemporaryFactions ?? new List<TemporaryFaction>()).Where(claim => claim != null)
                     .GroupBy(claim => claim.type).Select(group => group.FirstOrDefault(claim => claim == current) ?? group.First()))
        {
            // 只是判亮不亮：挑中还没落成的族谱人也不落成(见 ClaimTargetRules.Preview)
            bool pick = ClaimTargetRules.Preview(() => CourtSystem.CanPickTarget(_empire, faction, claim));
            _candidates.Add(new Candidate
            {
                Faction = faction, Claim = claim, Pick = pick,
                Blocked = pick ? null : ClaimTargetRules.Preview(() => CourtSystem.CannotGodPropose(_empire, faction, claim))
            });
        }
        _candidates = _candidates.OrderByDescending(item => item.Claim == current).ThenBy(item => item.Blocked != null).ToList();
        return _candidates;
    }

    private static string KeyOf(Candidate candidate) => candidate.Faction.GetID() + "|" + candidate.Claim.type;

    private string NameOf(TemporaryFactionType type) => TranslateHelper.GetTemporaryFactionClaimText(type, _empire);

    // ───────── 现议 ─────────
    private void DrawNow(Pane page, float top)
    {
        List<Candidate> all = Candidates();
        const float left = 417f, upper = 382f;
        float lower = top + upper + 8f, rest = page.H - lower;
        if (all.Count == 0)
        {
            page.Card(0f, top, page.W, page.H - top).Empty("edict", L("claim_scale_no_memorial"));
            return;
        }
        CourtMemorial memorial = _court ? CourtSystem.State(_empire)?.memorial : null;
        Candidate picked = all.FirstOrDefault(item => KeyOf(item) == _issue) ?? PreviewPick(all) ?? all[0];
        View view = ViewOf(picked);
        DrawHall(page, 0f, top, left, upper, view);

        float right = page.W - left - 8f;
        Pane grid = page.Card(left + 8f, top, right, upper, L("claim_issue_card"), "edict", all.Count.ToString());
        const int columns = 6;
        const float tall = 110f;
        Pane list = grid.Scroll(0f, 0f, grid.W, grid.H, Mathf.Ceil(all.Count / (float)columns) * tall, "claim_issues");
        float cell = (list.W - 5f * (columns - 1)) / columns;
        for (int i = 0; i < all.Count; i++)
        {
            Candidate item = all[i];
            string key = KeyOf(item);
            bool running = memorial != null && i == 0 && CourtSystem.FindClaim(_empire, memorial) == item.Claim;
            Pane box = list.Cell(i % columns * (cell + 5f), i / columns * tall, cell, tall - 6f, item == picked);
            box.Picture(ShellArt.Icon(IssueArt.Icon(item.Claim.type)), (cell - 40f) / 2f, 8f, 40f, 40f, item.Blocked != null && !running);
            Sprite emblem = ShellArt.Emblem(item.Faction, _empire.CoreKingdom);
            if (emblem != null) box.Picture(emblem, cell - 26f, 4f, 22f, 22f);
            box.Text(NameOf(item.Claim.type), 3f, 52f, cell - 6f, 20f, item.Blocked != null && !running ? ShellColors.Locked : ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            string note = running ? L("court_status_" + memorial.stage) : item.Blocked == null ? L("claim_propose_ready") : "";
            box.Text(note, 3f, 74f, cell - 6f, 18f, running ? ShellColors.Gold : ShellColors.Green, 13f, TextAnchor.MiddleCenter);
            box.Hit(0f, 0f, cell, tall - 6f, () =>
            {
                _issue = key;
                _redraw();
            }, NameOf(item.Claim.type), item.Faction.Name + (item.Blocked == null || running ? "" : "\n" + ClaimScalePanel.BlockedText(item.Blocked)));
        }
        const float side = 236f;
        DrawIssue(page, 0f, lower, page.W - side - 10f, rest, view);
        float x = page.W - side, half = (rest - 8f) * 0.55f;
        DrawLocal(page, x, lower, side, half);
        DrawHistoryShort(page, x, lower + half + 8f, side, rest - half - 8f);
    }

    private Candidate PreviewPick(List<Candidate> all)
    {
        if (!_bills) return null;
        (FixedFaction sponsor, TemporaryFaction claim, ParliamentBillSystem.Tally _) = ParliamentBillSystem.Preview(_empire);
        return claim == null ? null : all.FirstOrDefault(item => item.Faction == sponsor && item.Claim.type == claim.type);
    }

    private static Color32 StanceColor(int stance) => stance > 0 ? ShellColors.Green : stance < 0 ? ShellColors.Red : ShellColors.Muted;

    private static string StanceName(int stance) => L(stance > 0 ? "court_stance_support" : stance < 0 ? "court_stance_oppose" : "court_stance_neutral");

    // 朝堂：左边各派分量的饼，右边谁提的、谁来批；下面一派一行，点了按神意改表态
    private void DrawHall(Pane page, float x, float y, float width, float height, View view)
    {
        Pane card = page.Card(x, y, width, height, L("claim_hall_card"), "party_affairs", NameOf(view.Claim.type));
        const int radius = 40;
        const float side = (2 * radius + 6) * 2f;
        card.Pie(view.Rows.Where(row => row.weight > 0f).Select(row => (row.weight, row.faction == null ? ShellColors.Neutral : ShellArt.ColorOf(row.faction),
            row.faction == null ? null : ShellArt.Emblem(row.faction, _empire.CoreKingdom))).ToList(), 0f, 0f, radius);
        float left = side + 12f, room = card.W - left;
        PersonView leader = view.Proposer.GetLeaderPerson();
        card.Person(left, 4f, room, 78f, leader, view.Proposer.Name, leader.Alive ? leader.Name : LM.Get("office_vacant"), L("claim_propose_who"), faction: view.Proposer);
        if (_court)
        {
            (PersonView decider, string role) = CourtSystem.DeciderPerson(_empire);
            card.Person(left, 90f, room, 78f, decider, decider.Alive ? decider.Name : LM.Get("label_none"), L("court_decider_" + role), L("claim_scale_step_decide"));
        }
        else
        {
            PersonView ruler = _empire.CoreKingdom.RulerPerson();
            ConstitutionalEconomyState state = _empire.data.constitutional_economy;
            card.Person(left, 90f, room, 78f, ruler, ruler.Alive ? ruler.Name : LM.Get("label_none"), $"{state.government_seats} / {state.parliament_seats?.Count ?? 0}",
                L("claim_scale_government_seats"));
        }
        float top = side + 8f, total = Mathf.Max(0.01f, view.Rows.Sum(row => row.weight));
        bool editable = view.Memorial != null && CourtSystem.CanEditDebate(_empire, out _);
        const float step = 34f;
        Pane list = card.Scroll(0f, top, card.W, card.H - top, view.Rows.Count * step - 4f, "claim_hall");
        for (int i = 0; i < view.Rows.Count; i++)
        {
            (FixedFaction faction, string id, string name, int stance, float weight) = view.Rows[i];
            (string reason, string tip) = ClaimScalePanel.StanceReason(_empire, view.Memorial, view.Claim, view.Proposer, faction, stance);
            Pane row = list.Cell(0f, i * step, list.W, step - 4f);
            if (faction != null) row.Picture(ShellArt.Emblem(faction, _empire.CoreKingdom), 4f, 2f, 26f, 26f);
            row.Text(name, 36f, 0f, 92f, 30f, ShellColors.Text, 15f);
            row.Text(Mathf.RoundToInt(100f * weight / total) + "%", 130f, 0f, 44f, 30f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Text(reason, 182f, 0f, row.W - 182f - 54f, 30f, ShellColors.Muted, 14f);
            row.Text(StanceName(stance), row.W - 50f, 0f, 44f, 30f, StanceColor(stance), 15f, TextAnchor.MiddleRight);
            bool open = editable && faction != null && faction != view.Proposer;
            row.Hit(0f, 0f, row.W, 30f, open ? () =>
            {
                CourtSystem.CycleStance(_empire, id);
                _redraw();
            } : faction == null ? null : () => UIHelper.OpenFactionDetail(faction, _empire.CoreKingdom), name, tip + (open ? "\n" + L("claim_scale_stance_edit_hint") : ""));
        }
    }

    // 圆环：几成、正中写数、下面写名目
    private static void Ring(Pane pane, float x, float y, float value, Color32 color, string name, string text, string tip)
    {
        const int radius = 22;
        const float side = (2 * radius + 6) * 2f;
        float share = Mathf.Clamp01(value);
        pane.Pie(new List<(float, Color32, Sprite)> { (share, color, null), (Mathf.Max(0.0001f, 1f - share), ShellColors.Trough, null) }, x, y, radius, 15);
        pane.Text(text, x, y, side, side, ShellColors.Text, 18f, TextAnchor.MiddleCenter);
        pane.Text(name, x, y + side, side, 20f, ShellColors.Gold, 15f, TextAnchor.MiddleCenter);
        pane.Hit(x, y, side, side + 20f, null, name, tip);
    }

    private static Color32 ChanceColor(float chance) => chance >= 0.6f ? ShellColors.For : chance >= 0.3f ? ShellColors.RingOn : ShellColors.Against;

    // 挑中的一件：廷议环、批红环(施行中改看进度)，右边砝码一条条，下面赞反条与动作
    private void DrawIssue(Pane page, float x, float y, float width, float height, View view)
    {
        CourtMemorial memorial = view.Memorial;
        Pane card = page.Card(x, y, width, height, NameOf(view.Claim.type), IssueArt.Icon(view.Claim.type),
            memorial != null ? L("court_status_" + memorial.stage) : view.Proposer.Name, true);
        bool contest = _court && CourtSystem.CanContest(_empire, view.Proposer);
        string debate = string.Format(L("claim_scale_debate_value"), Mathf.RoundToInt(view.Support), view.Line);
        if (_court && view.Support < view.Line) debate += "\n" + L(contest ? "claim_scale_debate_contest" : "claim_scale_debate_fail");
        Ring(card, 0f, 0f, view.Support / 100f, view.Support >= view.Line ? ShellColors.For : contest ? ShellColors.RingOn : ShellColors.Against,
            _bills ? L("claim_scale_bill_preview") : L("claim_scale_step_debate"), Mathf.RoundToInt(view.Support) + "%", debate);
        string second = _bills ? L("claim_scale_approval") : L(view.Times ? "claim_scale_step_run" : "claim_scale_step_decide");
        string run = null;
        if (view.Times)
        {
            float rate = view.Claim.MonthlyRate(new List<CourtScaleFactor>(), out bool blocked);
            float left = Mathf.Max(0f, view.Claim.progressMax - view.Claim.progress);
            run = string.Format(L("claim_scale_run_value"), Mathf.RoundToInt(view.Claim.progress), Mathf.RoundToInt(view.Claim.progressMax), rate.ToString("0.00"),
                blocked ? L("claim_scale_run_blocked") : rate <= 0f ? "—" : string.Format(L("claim_scale_run_months"), Mathf.CeilToInt(left / rate)));
            if (memorial.factors is { Count: > 0 }) run += "\n" + L("claim_scale_decide_recorded") + " " + ClaimScalePanel.Percent(memorial.approval);
        }
        else if (memorial is { roll: >= 0f }) run = ClaimScalePanel.RollText(memorial.approval, memorial.roll, memorial.decision);
        Ring(card, 108f, 0f, view.Chance, view.Times ? ShellColors.Cyan : ChanceColor(view.Chance), second, ClaimScalePanel.Percent(view.Chance), run);

        // 得利、受损的阶层：绿底一排、红底一排
        float at = 126f, foot = card.H - 34f;
        foreach (bool gain in new[] { true, false })
        {
            List<(SocialClass social, float effect)> classes = Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>()
                .Select(social => (social, FactionClassSystem.GetClaimClassEffect(view.Claim.type, social)))
                .Where(item => gain ? item.Item2 >= 1f : item.Item2 <= -1f).OrderByDescending(item => Mathf.Abs(item.Item2)).Take(6).ToList();
            card.Fill(0f, at, 4f, 30f, gain ? ShellColors.For : ShellColors.Against);
            for (int i = 0; i < classes.Count; i++)
            {
                card.Icon(IssueArt.Icon(classes[i].social), 10f + i * 33f, at + 1f);
                card.Hit(10f + i * 33f, at, 32f, 30f, null, classes[i].social.ToTranslate(), $"{classes[i].effect:+0;-0}");
            }
            if (classes.Count == 0) card.Text(LM.Get("label_none"), 12f, at, 60f, 30f, ShellColors.Locked, 14f);
            card.Hit(0f, at, 8f, 30f, null, L(gain ? "claim_scale_why_gain" : "claim_scale_why_loss"));
            at += 34f;
        }

        // 砝码：票拟还没过的先看递不递得上去
        const float listX = 226f;
        var rows = new List<(string label, float lean, string value, Color32 color)>();
        if (memorial is { stage: 0 })
            rows.AddRange(CourtSystem.DraftOutlook(_empire, memorial, view.Claim, view.Proposer).Select(factor =>
                (L("claim_scale_step_draft") + " · " + ClaimScalePanel.FactorLabel(factor), factor.value * 2f - 1f, ClaimScalePanel.Percent(factor.value),
                    factor.value >= 0.6f ? ShellColors.Green : factor.value >= 0.3f ? ShellColors.Gold : ShellColors.Red)));
        rows.AddRange(view.Factors.Select(factor => view.Times
            ? (ClaimScalePanel.FactorLabel(factor), Mathf.Clamp(factor.value - 1f, -1f, 1f), $"×{factor.value:0.00}", factor.value >= 1f ? ShellColors.Green : ShellColors.Red)
            : (ClaimScalePanel.FactorLabel(factor), Mathf.Clamp(factor.value * 2f, -1f, 1f), ClaimScalePanel.Points(factor.value),
                factor.value > 0f ? ShellColors.Green : ShellColors.Red)));
        bool divine = memorial != null && CourtSystem.CanEditDebate(_empire, out _);
        float listH = foot - 8f - (divine ? 36f : 0f), room = card.W - listX;
        Pane list = card.Scroll(listX, 0f, room, listH, rows.Count * 27f, "claim_weights");
        for (int i = 0; i < rows.Count; i++)
        {
            (string label, float lean, string value, Color32 color) = rows[i];
            list.Text(label, 0f, i * 27f, list.W - 224f, 26f, ShellColors.Text, 14f);
            list.Balance(list.W - 216f, i * 27f + 8f, 160f, 10f, lean, ShellColors.For, ShellColors.Against);
            list.Text(value, list.W - 50f, i * 27f, 50f, 26f, color, 15f, TextAnchor.MiddleRight);
        }
        // 神意砝码：点一下换一档(见 CourtSystem.Divine)
        if (divine)
            card.Chips(listX, listH + 4f, CourtSystem.DivinePositive.Concat(CourtSystem.DivineNegative).Select(key =>
            {
                int value = CourtSystem.DivineApproval(memorial, key);
                return (L("court_scale_divine_" + key) + (value == 0 ? "" : value.ToString(" +0; -0")), value != 0, (UnityAction)(() =>
                {
                    CourtSystem.CycleDivineApproval(_empire, key);
                    _redraw();
                }));
            }).ToArray());

        float total = Mathf.Max(0.01f, view.Rows.Sum(row => row.weight));
        float yes = view.Rows.Where(row => row.stance > 0).Sum(row => row.weight) / total, no = view.Rows.Where(row => row.stance < 0).Sum(row => row.weight) / total;
        card.Bar(0f, foot + 10f, 208f, 14f, (yes, ShellColors.For), (1f - yes - no, ShellColors.Neutral), (no, ShellColors.Against));
        card.Hit(0f, foot, 208f, 32f, null, L("claim_hall_card"), string.Format(L("claim_scale_bill_votes"), Mathf.RoundToInt(yes * 100f) + "%",
            Mathf.RoundToInt(no * 100f) + "%", Mathf.RoundToInt((1f - yes - no) * 100f) + "%"));
        DrawActions(card, listX, foot, room, view);
    }

    private void DrawActions(Pane card, float x, float y, float room, View view)
    {
        var actions = new List<(string text, bool quiet, bool open, UnityAction action, string tip)>();
        void Do(Func<bool> act)
        {
            if (act()) Redo();
        }
        CourtMemorial memorial = view.Memorial;
        if (memorial == null) actions.Add(ProposeAction(view.Candidate));
        else if (memorial.stage < 4)
        {
            actions.Add((LM.Get("faction_force_step"), true, true, () => Do(() => CourtSystem.GodAdvance(_empire)), null));
            actions.Add((L("claim_propose_reject"), true, true, () => Do(() => CourtSystem.GodDecide(_empire, "reject")), null));
            actions.Add((LM.Get("faction_force_approve"), false, true, () => Do(() => CourtSystem.GodDecide(_empire, "approve")), null));
        }
        else
        {
            actions.Add(("×" + memorial.rate_factor.ToString("0.#"), true, true, () =>
            {
                CourtSystem.CycleRate(_empire);
                Redo();
            }, string.Format(L("claim_scale_rate_chip"), memorial.rate_factor.ToString("0.#"))));
            actions.Add((LM.Get("faction_force_hasten"), true, true, () => Do(() => CourtSystem.GodHasten(view.Claim, CourtSystem.HastenShare)), null));
            actions.Add((LM.Get("faction_force_finish"), false, true, () => Do(() => CourtSystem.GodHasten(view.Claim, 1f)), null));
        }
        float wide = Mathf.Min(150f, (room - 6f * (actions.Count - 1)) / actions.Count), at = x + room - actions.Count * (wide + 6f) + 6f;
        foreach ((string text, bool quiet, bool open, UnityAction action, string tip) in actions)
        {
            card.Button(text, at, y, wide, 32f, action, quiet, open, tip == null ? null : text, tip);
            at += wide + 6f;
        }
    }

    // 上奏：要选目标的去选目标，办不成的灰着写缘由
    private (string, bool, bool, UnityAction, string) ProposeAction(Candidate item)
    {
        string text = LM.Get(item.Pick ? "faction_claim_propose_pick" : _court ? "faction_claim_propose" : "faction_claim_propose_bill");
        return (text, false, item.Blocked == null, () =>
        {
            if (item.Pick)
            {
                ClaimTargetWindow.Open(_empire, item.Faction, item.Claim);
                _candidates = null;
                return;
            }
            if (!CourtSystem.GodPropose(_empire, item.Faction, item.Claim)) return;
            _section = Now;
            _issue = null;
            Redo();
        }, item.Blocked != null ? ClaimScalePanel.BlockedText(item.Blocked) : L(item.Pick ? "claim_propose_pick_hint" : "claim_propose_ready_hint"));
    }

    // ───────── 立诉求 ─────────
    // 左边各派，右边这一派的议题(可连别派的也列出来，先记到本派名下)，下面一条写挑中的与动作
    private void DrawPropose(Pane page, float top)
    {
        List<FixedFaction> factions = Factions();
        float height = page.H - top;
        if (factions.Count == 0)
        {
            page.Card(0f, top, page.W, height).Empty("party_affairs", L("claim_propose_no_faction"));
            return;
        }
        FixedFaction chosen = factions.FirstOrDefault(faction => faction.GetID() == _faction) ?? factions[0];
        const float side = 262f;
        Pane who = page.Card(0f, top, side, height, L("claim_propose_who"), "party_affairs", factions.Count.ToString());
        const float step = 66f;
        Pane names = who.Scroll(0f, 0f, who.W, who.H, factions.Count * step, "claim_propose_who");
        for (int i = 0; i < factions.Count; i++)
        {
            FixedFaction faction = factions[i];
            PersonView leader = faction.GetLeaderPerson();
            Pane cell = names.Cell(0f, i * step, names.W, step - 6f, faction == chosen);
            cell.Fill(2f, 2f, 4f, step - 10f, ShellArt.ColorOf(faction));
            cell.Picture(ShellArt.Emblem(faction, _empire.CoreKingdom), 10f, 8f, 44f, 44f);
            cell.Text(faction.Name, 62f, 8f, names.W - 120f, 22f, faction == chosen ? ShellColors.Gold : ShellColors.Text);
            cell.Text(leader.Alive ? leader.Name : LM.Get("office_vacant"), 62f, 31f, names.W - 120f, 20f, ShellColors.Muted, 14f);
            cell.Text(faction.CentralRatio + "%", names.W - 56f, 0f, 50f, step - 6f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, names.W, step - 6f, () =>
            {
                _faction = faction.GetID();
                _issue = null;
                _redraw();
            });
        }

        List<(TemporaryFactionType type, Candidate item)> rows = Candidates().Where(item => item.Faction == chosen).Select(item => (item.Claim.type, item)).ToList();
        if (_all)
        {
            var owned = new HashSet<TemporaryFactionType>(rows.Select(row => row.type));
            rows.AddRange(FactionManager.FactionConfig.Values.SelectMany(list => list).Concat(CourtIssues.PublicIssues).Distinct()
                .Where(type => !owned.Contains(type)).OrderBy(type => (int)type).Select(type => (type, (Candidate)null)));
        }
        float x = side + 8f, width = page.W - x, foot = 84f;
        Pane what = page.Card(x, top, width, height - foot - 8f, L("claim_propose_what"), "edict");
        what.Choice(what.W, -40f, (L("claim_propose_all"), _all, () =>
        {
            _all = !_all;
            _redraw();
        }));
        if (rows.Count == 0)
        {
            what.Empty("edict", L("claim_propose_none"));
            return;
        }
        string Key(TemporaryFactionType type) => chosen.GetID() + "|" + type;
        int at = Mathf.Max(0, rows.FindIndex(row => Key(row.type) == _issue));
        const int columns = 7;
        const float tall = 96f;
        Pane grid = what.Scroll(0f, 0f, what.W, what.H, Mathf.Ceil(rows.Count / (float)columns) * tall, "claim_propose");
        float wide = (grid.W - 5f * (columns - 1)) / columns;
        for (int i = 0; i < rows.Count; i++)
        {
            (TemporaryFactionType type, Candidate item) = rows[i];
            bool ready = item is { Blocked: null };
            grid.Tile(i % columns * (wide + 5f), i / columns * tall, wide, tall - 6f, IssueArt.Icon(type), NameOf(type),
                ready ? L("claim_propose_ready") : item == null ? L("claim_propose_not_own") : null, ready ? ShellColors.Green : ShellColors.Muted, i == at, true, () =>
                {
                    _issue = Key(type);
                    _redraw();
                }, item?.Blocked != null ? ClaimScalePanel.BlockedText(item.Blocked) : null, 36f);
        }

        // 挑中的一条
        (TemporaryFactionType pickedType, Candidate picked) = rows[at];
        Pane bar = page.Card(x, page.H - foot, width, foot, null, (Sprite)null, null, true);
        bar.Icon(IssueArt.Icon(pickedType), 0f, (bar.H - 48f) / 2f, 48f);
        bar.Text(NameOf(pickedType), 60f, 2f, bar.W - 240f, 26f, ShellColors.Gold, 18f);
        string state = picked == null ? L("claim_propose_adopt_hint") : picked.Blocked != null ? ClaimScalePanel.BlockedText(picked.Blocked)
            : L(picked.Pick ? "claim_propose_pick_hint" : "claim_propose_ready_hint");
        bar.Text(state, 60f, 30f, bar.W - 240f, 24f, picked is { Blocked: null } ? ShellColors.Green : ShellColors.Muted, 14f);
        if (picked == null)
            bar.Button(L("claim_propose_adopt"), bar.W - 170f, (bar.H - 36f) / 2f, 170f, 36f, () =>
            {
                // 记到本派名下，选中它，接着就能发起
                chosen.TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
                if (!chosen.TemporaryFactionTypesRecord.Contains(pickedType)) chosen.TemporaryFactionTypesRecord.Add(pickedType);
                chosen.TemporaryFactions = chosen.ConvertToObjectFromFactionType();
                _issue = Key(pickedType);
                Redo();
            });
        else
        {
            (string text, bool _, bool open, UnityAction action, string tip) = ProposeAction(picked);
            bar.Button(text, bar.W - 170f, (bar.H - 36f) / 2f, 170f, 36f, action, false, open, text, tip);
        }
    }

    // ───────── 换票 ─────────
    // 左边可谈的各派，中间两边的筹码与要它改投成什么，右边能拿出来的筹码；底下对方肯不肯
    private void DrawTrade(Pane page, float top)
    {
        float height = page.H - top;
        if (!CourtSystem.CanBargain(_empire, out CourtMemorial memorial, out TemporaryFaction claim, out FixedFaction proposer))
        {
            page.Card(0f, top, page.W, height).Empty("envoy", L("claim_trade_closed"));
            return;
        }
        var partners = CourtSystem.DebateStances(_empire, claim, proposer, memorial).Where(item => item.faction != proposer &&
            !CourtSystem.IsBoycotting(CourtSystem.FactionState(_empire, item.faction)) && CourtSystem.BaseStance(_empire, claim, proposer, item.faction) < 1).ToList();
        CourtFactionState mine = CourtSystem.FactionState(_empire, proposer);
        PersonView leader = proposer.GetLeaderPerson();
        const float side = 262f;
        Pane own = page.Card(0f, top, side, 172f, proposer.Name, ShellArt.Emblem(proposer, _empire.CoreKingdom), NameOf(claim.type), true);
        own.Line(0f, 0f, own.W, "ingots", L("court_lbl_capital"), Mathf.RoundToInt(mine.capital).ToString(), ShellColors.Gold);
        own.Line(0f, 30f, own.W, "money_bag", L("claim_trade_purse"), leader.Exists ? leader.Money.ToString() : "—", ShellColors.Gold);
        own.Line(0f, 60f, own.W, "list", L("claim_trade_promise"), $"{mine.owed.Values.Sum()} / {CourtSystem.MaxPromises}", ShellColors.Text,
            string.Join("\n", CourtSystem.Ledger(_empire).Select(item => string.Format(L("claim_scale_ledger_item"), item.debtor, item.creditor, item.count))));
        own.Hit(0f, -40f, own.W, 34f, null, L("claim_scale_table"), L("claim_scale_table_rule"));

        Pane who = page.Card(0f, top + 180f, side, height - 180f, L("claim_trade_with"), "party_affairs", partners.Count.ToString());
        if (partners.Count == 0)
        {
            who.Empty("party_affairs", LM.Get("label_none"));
            page.Card(side + 8f, top, page.W - side - 8f, height).Empty("envoy", L("claim_scale_table_none"));
            return;
        }
        if (partners.All(item => item.faction.GetID() != _partner)) _partner = partners[0].faction.GetID();
        const float step = 60f;
        Pane names = who.Scroll(0f, 0f, who.W, who.H, partners.Count * step, "claim_trade_with");
        for (int i = 0; i < partners.Count; i++)
        {
            (FixedFaction faction, int stance, float _) = partners[i];
            string id = faction.GetID();
            bool dealt = CourtSystem.DealOf(memorial, faction) != null;
            Pane cell = names.Cell(0f, i * step, names.W, step - 6f, id == _partner);
            cell.Picture(ShellArt.Emblem(faction, _empire.CoreKingdom), 8f, 7f, 40f, 40f);
            cell.Text(faction.Name, 56f, 6f, names.W - 112f, 22f, id == _partner ? ShellColors.Gold : ShellColors.Text);
            cell.Text(StanceName(stance), 56f, 28f, names.W - 112f, 20f, StanceColor(stance), 14f);
            cell.Hit(0f, 0f, names.W, step - 6f, () =>
            {
                _partner = id;
                _redraw();
            });
            if (dealt)
                cell.Button(L("claim_trade_undo"), names.W - 52f, 12f, 46f, 30f, () =>
                {
                    CourtSystem.Cancel(_empire, id);
                    Redo();
                }, quiet: true, size: 14f);
        }

        FixedFaction partner = CourtSystem.FindFaction(_empire, _partner);
        if (partner == null) return;
        int before = CourtSystem.BaseStance(_empire, claim, proposer, partner);
        float score = CourtIssues.Stance(partner, claim);
        CourtSystem.DealDraft draft = CourtSystem.Draft(_empire, _partner);
        if (draft.after <= before) draft.after = before + 1;
        float x = side + 8f, mid = 372f, last = page.W - x - mid - 8f;
        const float verdict = 222f;

        // 要它改投成什么、已摆上台的筹码
        Pane want = page.Card(x, top, mid, height - verdict - 8f, string.Format(L("claim_scale_table_wants"), partner.Name),
            ShellArt.Emblem(partner, _empire.CoreKingdom), CourtSystem.StanceName(before));
        want.Hit(0f, -40f, want.W, 34f, null, string.Format(L("claim_scale_table_now"), CourtSystem.StanceName(before), Mathf.RoundToInt(score)), L("claim_scale_table_switch_rule"));
        int[] options = new[] { 1, 0 }.Where(after => after > before).ToArray();
        float half = (want.W - 6f * (options.Length - 1)) / options.Length;
        for (int i = 0; i < options.Length; i++)
        {
            int after = options[i];
            Pane cell = want.Cell(i * (half + 6f), 0f, half, 54f, draft.after == after);
            cell.Text(L(after > 0 ? "claim_scale_table_to_support" : "claim_scale_table_to_abstain"), 10f, 0f, half - 64f, 54f, after > 0 ? ShellColors.Green : ShellColors.Text);
            cell.Text("-" + CourtSystem.SwitchCost(before, after, score), half - 56f, 0f, 48f, 54f, ShellColors.Orange, 16f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, half, 54f, () =>
            {
                draft.after = after;
                _redraw();
            });
        }
        want.Text(string.Format(L("claim_scale_table_gives"), proposer.Name), 0f, 64f, want.W, 26f, ShellColors.Gold);
        Pane table = want.Scroll(0f, 92f, want.W, want.H - 92f, draft.terms.Count * 40f);
        if (draft.terms.Count == 0) table.Text(L("claim_scale_table_gives_none"), 0f, 0f, table.W, 36f, ShellColors.Muted, 15f);
        for (int i = 0; i < draft.terms.Count; i++)
            Term(table, i * 40f, proposer, partner, draft, draft.terms[i], CourtSystem.CannotPay(_empire, proposer, partner, draft.terms[i], draft.terms), true);

        // 对方肯不肯
        CourtSystem.DealOpinion opinion = CourtSystem.Evaluate(_empire, memorial, claim, proposer, partner, draft.terms, draft.after);
        bool affordable = draft.terms.All(term => CourtSystem.CannotPay(_empire, proposer, partner, term, draft.terms) == null);
        Pane will = page.Card(x, page.H - verdict, mid, verdict, L("claim_scale_table_will"), "sentencing",
            affordable ? L("claim_scale_table_afford_yes") : L("claim_scale_table_afford_no"), opinion.Accepts && affordable);
        float most = Mathf.Max(10f, Mathf.Abs(opinion.Total) * 1.15f, opinion.gain, opinion.loss);
        will.Text($"{opinion.Total:+0;-0;0}", 0f, 0f, 76f, 34f, opinion.Accepts ? ShellColors.Green : ShellColors.Red, 24f);
        will.Text(L(opinion.Accepts ? "peace_accept" : "peace_refuse"), will.W - 90f, 0f, 90f, 34f, opinion.Accepts ? ShellColors.Green : ShellColors.Red, 18f, TextAnchor.MiddleRight);
        will.Balance(0f, 38f, will.W, 12f, opinion.Total / most, ShellColors.For, ShellColors.Against);
        will.Hit(0f, 0f, will.W, 54f, null, partner.Name,
            string.Join("\n", opinion.items.Select(item => $"{ClaimScalePanel.DealItemLabel(item.key, item.arg)} {item.value:+0;-0;0}")));
        float button = (will.W - 6f) / 2f;
        void After(Action act)
        {
            act();
            Redo();
        }
        will.Button(L("peace_btn_mediate"), 0f, 64f, button, 34f, () => After(() => CourtSystem.Mediate(_empire, _partner)), quiet: true);
        will.Button(L("peace_btn_clear"), button + 6f, 64f, button, 34f, () => After(() => CourtSystem.ClearDraft(_empire)), quiet: true);
        will.Button(L("claim_scale_table_force"), 0f, 106f, button, 34f, () => After(() => CourtSystem.Sign(_empire, _partner, true)), quiet: true);
        will.Button(L("claim_scale_table_sign"), button + 6f, 106f, button, 34f, () => After(() => CourtSystem.Sign(_empire, _partner, false)),
            enabled: opinion.Accepts && affordable);

        // 能拿出来的筹码，点了放上台、再点撤下
        List<(CourtTerm term, string reason)> offers = CourtSystem.Options(_empire, proposer, partner, draft.terms);
        Pane pool = page.Card(x + mid + 8f, top, last, height, string.Format(L("claim_scale_table_pick"), proposer.Name), "ingots", offers.Count.ToString());
        pool.Hit(0f, -40f, pool.W, 34f, null, string.Format(L("claim_scale_table_pick"), proposer.Name), L("claim_scale_table_pick_hint"));
        Pane all = pool.Scroll(0f, 0f, pool.W, pool.H, offers.Count * 40f, "claim_trade_terms");
        for (int i = 0; i < offers.Count; i++) Term(all, i * 40f, proposer, partner, draft, offers[i].term, offers[i].reason, false);
    }

    private static string TermIcon(CourtTerm term) => term.kind switch
    {
        "capital" => "ingots",
        "money" => "money_bag",
        "promise" => "list",
        "ally" => "envoy",
        "office" => "hu",
        "withdraw" => "broken_chain",
        _ => "edict"
    };

    private void Term(Pane list, float y, FixedFaction proposer, FixedFaction partner, CourtSystem.DealDraft draft, CourtTerm term, string reason, bool onTable)
    {
        bool on = draft.terms.Any(item => item.Key == term.Key), open = reason == null || on;
        Pane row = list.Cell(0f, y, list.W, 36f, on && !onTable);
        row.Icon(TermIcon(term), 6f, 4f, 28f, !open);
        row.Text(ClaimScalePanel.TermLabel(term), 40f, 0f, row.W - 88f, 36f, !open ? ShellColors.Locked : on ? ShellColors.Gold : ShellColors.Text, 15f);
        row.Text("+" + CourtSystem.TermValue(_empire, proposer, partner, term), row.W - 46f, 0f, 40f, 36f, !open ? ShellColors.Locked : reason != null ? ShellColors.Red : ShellColors.Green,
            15f, TextAnchor.MiddleRight);
        row.Hit(0f, 0f, row.W, 36f, open ? () =>
        {
            CourtSystem.Toggle(_empire, _partner, term);
            _redraw();
        } : null, ClaimScalePanel.TermLabel(term), reason == null ? null : L(reason));
    }

    // ───────── 往期、施行、地方 ─────────
    private sealed class Closed
    {
        public string Claim, Who, Outcome, Tip;
        public double At;
        public bool Good;
        public float Support;
        public bool Void;
    }

    private List<Closed> History()
    {
        if (_court)
            return (CourtSystem.State(_empire)?.history ?? new List<CourtMemorialRecord>()).Select(record => new Closed
            {
                Claim = record.claim, Who = record.proposer_name, At = record.closed, Good = ClaimScalePanel.Succeeded(record),
                Void = ClaimScalePanel.OutcomeKind(record.outcome) == "void", Support = record.stances.Count > 0 ? record.support : -1f,
                Outcome = L("claim_scale_outcome_" + ClaimScalePanel.OutcomeKind(record.outcome)), Tip = ClaimScalePanel.RecordTip(record)
            }).ToList();
        if (!_bills) return new List<Closed>();
        return (_empire.data.constitutional_economy.parliament_bills ?? new List<ParliamentBillRecord>()).Select(bill => new Closed
        {
            Claim = bill.claim, Who = bill.sponsor_name, At = bill.proposed, Good = bill.outcome is "completed" or "running",
            Support = bill.yes + bill.no > 0 ? 100f * bill.yes / (bill.yes + bill.no) : -1f,
            Outcome = L("claim_scale_bill_outcome_" + (string.IsNullOrEmpty(bill.outcome) ? "rejected" : bill.outcome)),
            Tip = string.Format(L("claim_scale_bill_votes"), bill.yes, bill.no, bill.abstain) + "\n" + string.Join("\n", bill.votes
                .OrderByDescending(pair => bill.seats.TryGetValue(pair.Key, out int seats) ? seats : 0).Select(pair =>
                    (bill.names.TryGetValue(pair.Key, out string name) ? name : pair.Key) + " " + (bill.seats.TryGetValue(pair.Key, out int seats) ? seats : 0) + " · " +
                    L(pair.Value > 0 ? "claim_scale_vote_yes" : pair.Value < 0 ? "claim_scale_vote_no" : "claim_scale_vote_abstain")))
        }).ToList();
    }

    private static string IconOf(string claim) => Enum.TryParse(claim, out TemporaryFactionType type) ? IssueArt.Icon(type) : "edict";

    private static string When(double at)
    {
        int years = Date.getYearsSince(at);
        return years <= 0 ? L("court_log_this_year") : string.Format(L("court_log_years_ago"), years);
    }

    private void DrawHistoryShort(Pane page, float x, float y, float width, float height)
    {
        List<Closed> past = History();
        Pane card = page.Card(x, y, width, height, L(_bills ? "claim_scale_bills" : "claim_scale_history"), "book", past.Count.ToString());
        card.Hit(0f, -40f, card.W, 34f, () => Turn(Past));
        if (past.Count == 0) card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        for (int i = 0; i < past.Count && (i + 1) * 30f <= card.H + 2f; i++)
        {
            Closed item = past[i];
            card.Line(0f, i * 30f, card.W, IconOf(item.Claim), CourtSystem.IssueName(item.Claim, _empire), item.Good ? "✓" : item.Void ? "—" : "×",
                item.Good ? ShellColors.Green : item.Void ? ShellColors.Muted : ShellColors.Red, item.Outcome + " · " + When(item.At) + "\n" + item.Tip);
        }
    }

    private List<(Kingdom kingdom, TemporaryPushProgress push)> Pushes() => (_empire.kingdoms_list ?? new List<Kingdom>())
        .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != _empire.CoreKingdom)
        .Select(kingdom => (kingdom, kingdom.GetOrCreate().PushProgress)).Where(item => item.PushProgress?.StartedToPushTf == true).ToList();

    private void DrawLocal(Pane page, float x, float y, float width, float height)
    {
        List<(Kingdom kingdom, TemporaryPushProgress push)> pushes = Pushes();
        Pane card = page.Card(x, y, width, height, L("claim_scale_local"), "houses", pushes.Count.ToString());
        card.Hit(0f, -40f, card.W, 34f, null, L("claim_scale_local"), L("claim_scale_local_rule"));
        if (pushes.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        const float step = 42f;
        bool busy = _empire.RunningTemporaryFaction?.IsStarted() == true;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, pushes.Count * step, "claim_local");
        for (int i = 0; i < pushes.Count; i++)
        {
            (Kingdom kingdom, TemporaryPushProgress push) = pushes[i];
            (int add, int performance, bool affordable, int months) = push.Outlook();
            PersonView pusher = push.GetPusherPerson();
            string state = push.Progress >= 100 ? L(busy ? "claim_scale_local_waiting" : "claim_scale_local_ready") : !affordable ? L("claim_scale_local_broke")
                : string.Format(L(months < 0 ? "claim_scale_local_value_short" : "claim_scale_local_value"), add, pusher.Renown, months);
            list.Flag(kingdom, 0f, i * step + 2f, 34f);
            list.Text(CourtSystem.IssueName(push.TfType, _empire), 42f, i * step, list.W - 42f, 22f, ShellColors.Text, 15f);
            list.Bar(42f, i * step + 26f, list.W - 42f, 8f, (push.Progress / 100f, !affordable || months < 0 ? ShellColors.Against : ShellColors.RingOn));
            list.Hit(0f, i * step, list.W, step - 4f, () => KingdomOverviewWindow.Open(kingdom), kingdom.GetKingdomName() + " · " + CourtSystem.IssueName(push.TfType, _empire),
                state + "\n" + string.Format(L("claim_scale_local_tip"), pusher.Name, performance, add, push.Progress));
        }
    }

    private void DrawPast(Pane page, float top)
    {
        List<Closed> past = History();
        float height = page.H - top;
        const float side = 360f;
        float width = page.W - side - 8f;
        Pane card = page.Card(0f, top, width, height, L(_bills ? "claim_scale_bills" : "claim_scale_history"), "book",
            past.Count == 0 ? null : string.Format(L("claim_scale_history_header"), past.Count(item => item.Good), past.Count));
        if (past.Count == 0) card.Empty("book", L(_bills ? "claim_scale_bills_none" : "claim_scale_history_none"));
        const float step = 50f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, past.Count * step, "claim_history");
        for (int i = 0; i < past.Count; i++)
        {
            Closed item = past[i];
            Pane row = list.Cell(0f, i * step, list.W, step - 6f);
            row.Icon(IconOf(item.Claim), 8f, 8f);
            row.Text(CourtSystem.IssueName(item.Claim, _empire), 44f, 0f, 170f, 44f);
            row.Text(item.Who, 218f, 0f, 110f, 44f, ShellColors.Muted, 14f);
            if (item.Support >= 0f) row.Bar(334f, 18f, 84f, 8f, (item.Support / 100f, ShellColors.For), (1f - item.Support / 100f, ShellColors.Against));
            row.Text(item.Outcome, 428f, 0f, row.W - 428f - 70f, 44f, item.Good ? ShellColors.Green : item.Void ? ShellColors.Muted : ShellColors.Red, 15f);
            row.Text(When(item.At), row.W - 68f, 0f, 62f, 44f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, row.W, 44f, null, CourtSystem.IssueName(item.Claim, _empire), item.Tip);
        }

        // 不走奏议、正在施行的那一件
        const float running = 250f;
        TemporaryFaction run = _empire.RunningTemporaryFaction;
        Pane now = page.Card(width + 8f, top, side, running, L("claim_scale_running"), "edict");
        if (run?.IsStarted() != true) now.Empty("edict", LM.Get("label_none"));
        else
        {
            var factors = new List<CourtScaleFactor>();
            float rate = run.MonthlyRate(factors, out bool blocked);
            FixedFaction faction = CourtSystem.FindFaction(_empire, run.factionID);
            string how = run.IsLocallyPushed ? string.Format(L("claim_scale_running_local"), run.GetKingdom()?.data?.name ?? "")
                : _court ? CourtSystem.IsMemorialClaim(_empire, run) ? null : L("claim_scale_running_direct") : L("claim_scale_running_government");
            float share = run.progressMax <= 0f ? 0f : run.progress / run.progressMax;
            now.Icon(IssueArt.Icon(run.type), 0f, 0f, 44f);
            now.Text(NameOf(run.type), 54f, 0f, now.W - 114f, 24f, ShellColors.Gold, 17f);
            now.Text(string.Join(" · ", new[] { faction?.Name, how }.Where(text => !string.IsNullOrEmpty(text))), 54f, 24f, now.W - 114f, 20f, ShellColors.Muted, 14f);
            now.Text(ClaimScalePanel.Percent(share), now.W - 60f, 0f, 60f, 44f, ShellColors.Text, 20f, TextAnchor.MiddleRight);
            now.Bar(0f, 52f, now.W, 12f, (share, blocked ? ShellColors.Against : ShellColors.Cyan));
            float left = Mathf.Max(0f, run.progressMax - run.progress);
            now.Hit(0f, 0f, now.W, 66f, null, NameOf(run.type), string.Format(L("claim_scale_run_value"), Mathf.RoundToInt(run.progress), Mathf.RoundToInt(run.progressMax),
                rate.ToString("0.00"), blocked ? L("claim_scale_run_blocked") : rate <= 0f ? "—" : string.Format(L("claim_scale_run_months"), Mathf.CeilToInt(left / rate))));
            Pane weights = now.Scroll(0f, 74f, now.W, now.H - 74f, factors.Count * 27f);
            for (int i = 0; i < factors.Count; i++)
            {
                weights.Text(ClaimScalePanel.FactorLabel(factors[i]), 0f, i * 27f, weights.W - 60f, 26f, ShellColors.Text, 14f);
                weights.Text($"×{factors[i].value:0.00}", weights.W - 56f, i * 27f, 56f, 26f, factors[i].value >= 1f ? ShellColors.Green : ShellColors.Red, 15f, TextAnchor.MiddleRight);
            }
        }
        DrawLocal(page, width + 8f, top + running + 8f, side, height - running - 8f);
    }
}
