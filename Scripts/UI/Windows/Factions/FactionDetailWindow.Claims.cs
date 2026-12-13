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
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 派系窗口「诉求」页：左边三条线的现况与诉求清单(独特/公共/添加)，右边挑中的一条——总览、天平/缘由/赞反/往期四签、处置
public partial class FactionDetailWindow
{
    private TemporaryFactionType? _claim;
    private int _claimTab;
    private bool _publicIssues, _addingClaim;

    private sealed class ClaimEntry
    {
        public TemporaryFaction Claim;
        public ClaimAgendaView View;

        public bool Ready => Claim.Active && !Claim.IsStarted() && Claim.CountDown <= 0 && View.CanPropose;

        // 一条诉求眼下的状态(清单与总览共用)
        public (string text, Color32 color) State(FactionDetailWindow window, Empire empire, CourtState court)
        {
            if (window.IsCurrent(court?.memorial, Claim))
                return (string.Format(LM.Get("faction_claim_state_stage"), LM.Get(CourtSystem.StageKey(empire, Mathf.Clamp(court.memorial.stage, 0, 4)))), ShellColors.Cyan);
            if (!Claim.Active) return (LM.Get("faction_claim_state_inactive"), ShellColors.Muted);
            if (Claim.IsStarted()) return (LM.Get("faction_claim_state_running"), ShellColors.Cyan);
            if (Claim.CountDown > 0) return (string.Format(LM.Get("faction_claim_state_cooldown"), Claim.CountDown), ShellColors.Muted);
            if (!View.CanPropose) return (LM.Get("faction_claim_state_blocked"), ShellColors.Orange);
            bool bill = court == null && empire != null && ParliamentBillSystem.Applies(empire);
            return (LM.Get(bill ? "faction_claim_state_eligible_bill" : "faction_claim_state_eligible"), ShellColors.Gold);
        }
    }

    private ClaimAgendaContext _agenda;

    private List<ClaimEntry> ClaimEntries(Empire empire)
    {
        _agenda = ClaimAgendaSystem.BuildContext(empire);
        return (_faction.TemporaryFactions ?? new List<TemporaryFaction>()).Where(claim => claim != null)
            .Select(claim => new ClaimEntry { Claim = claim, View = ClaimAgendaSystem.Evaluate(_agenda, _faction, claim) })
            .OrderByDescending(entry => entry.Claim.IsStarted()).ThenByDescending(entry => entry.View.CanPropose).ThenByDescending(entry => entry.View.Score).ToList();
    }

    private bool IsCurrent(CourtMemorial memorial, TemporaryFaction claim) =>
        memorial != null && claim != null && memorial.claim == claim.type.ToString() && memorial.proposer == _faction.GetID();

    // 若由本派上奏的天平读数：本派这条正在议就用当时的奏议(谈成的交换、神意改的表态与砝码都算)，否则按眼下的局面预估
    private sealed class ClaimOutlook
    {
        public bool Current;
        public CourtMemorial Memorial;
        public List<CourtScaleFactor> Draft;
        public float DraftPass;
        public List<(FixedFaction faction, int stance, float weight)> Stances;
        public float Support;
        public List<CourtScaleFactor> Approval;
        public float Chance;
    }

    private ClaimOutlook Outlook(Empire empire, CourtState court, TemporaryFaction claim)
    {
        CourtMemorial live = court?.memorial;
        bool current = IsCurrent(live, claim);
        var temp = new CourtMemorial { claim = claim.type.ToString(), proposer = _faction.GetID() };
        if (current)
        {
            temp.stage = live.stage;
            temp.bid = live.bid;
            temp.reviewed = live.reviewed;
            temp.drafted_by_ally = live.drafted_by_ally;
            temp.deals = live.deals;
            temp.stance_overrides = live.stance_overrides;
            temp.god_factors = live.god_factors;
        }
        var outlook = new ClaimOutlook { Current = current, Memorial = current ? live : temp };
        outlook.Draft = CourtSystem.DraftOutlook(empire, temp, claim, _faction);
        outlook.DraftPass = outlook.Draft.Aggregate(1f, (product, factor) => product * factor.value);
        outlook.Stances = CourtSystem.DebateStances(empire, claim, _faction, current ? live : null);
        outlook.Support = current && live.support >= 0f ? live.support : CourtSystem.SupportShare(outlook.Stances);
        temp.support = outlook.Support;
        outlook.Approval = CourtSystem.ApprovalFactors(empire, temp, claim.type, _faction);
        outlook.Chance = CourtSystem.Chance(outlook.Approval);
        return outlook;
    }

    private void DrawClaims(Pane page)
    {
        Empire empire = CurrentEmpire;
        CourtState court = empire != null && CourtSystem.Applies(empire) ? CourtSystem.State(empire) : null;
        CourtFactionState data = court != null ? CourtSystem.FactionState(empire, _faction) : null;
        bool parliament = court == null && empire != null && ParliamentBillSystem.Applies(empire);
        List<ClaimEntry> entries = ClaimEntries(empire);
        if (entries.All(entry => entry.Claim.type != _claim))
        {
            _claim = entries.Count == 0 ? null : entries[0].Claim.type;
            if (entries.Count > 0) _publicIssues = CourtIssues.IsPublic(_faction, entries[0].Claim.type);
        }
        void Section(bool isPublic, bool adding)
        {
            _publicIssues = isPublic;
            _addingClaim = adding;
            Refresh();
        }
        var facts = data != null
            ? new[]
            {
                ("ingots", $"{data.capital:0}", ShellColors.Gold, CourtCustoms.Text("court_col_capital", empire)),
                ("sun", $"{data.favor:0}", ShellColors.Text, CourtCustoms.Text("court_col_favor", empire)),
                ("heat_flag", $"{data.grievance:0}", data.grievance >= 60f ? ShellColors.Red : ShellColors.Text, CourtCustoms.Text("court_col_grievance", empire))
            }
            : new[] { ("crown", _faction.CentralRatio + "%", ShellColors.Gold, LM.Get("label_central_ratio")) };
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
        {
            (LM.Get("court_unique_issues"), !_publicIssues && !_addingClaim, () => Section(false, false)),
            (LM.Get("court_public_issues"), _publicIssues && !_addingClaim, () => Section(true, false)), (LM.Get("faction_claims_add"), _addingClaim, () => Section(_publicIssues, true))
        }, facts);

        const float left = 372f, now = 150f;
        DrawClaimNow(page.Card(0f, top, left, now, LM.Get("faction_card_claim_now"), "edict"), empire, court, parliament);
        Pane list = page.Card(0f, top + now + 8f, left, page.H - top - now - 8f, LM.Get(_addingClaim ? "faction_card_claim_picker" : "faction_card_claim_list"), "list",
            LM.Get(_addingClaim ? "faction_claims_pick_short" : court != null ? "faction_claims_odds" : parliament ? "faction_claims_vote" : "faction_claim_score"));
        if (_addingClaim) DrawClaimPicker(list, empire);
        else DrawClaimList(list, empire, court, entries.Where(entry => CourtIssues.IsPublic(_faction, entry.Claim.type) == _publicIssues).ToList(), parliament);

        float x = left + 8f;
        Pane right = page.Sub(x, top, page.W - x, page.H - top);
        ClaimEntry picked = entries.FirstOrDefault(entry => entry.Claim.type == _claim);
        if (picked == null) right.Card(0f, 0f, right.W, right.H).Empty("edict", LM.Get("faction_claims_none"));
        else DrawClaim(right, empire, court, picked, parliament);
    }

    // 现况：朝议、改革、革新三条线各到哪一步；正在推的可神力推进
    private void DrawClaimNow(Pane card, Empire empire, CourtState court, bool parliament)
    {
        void Track(int index, string icon, string label, string text, bool busy, UnityAction open, params (string mark, string tip, Func<bool> act)[] force)
        {
            float y = index * 33f, buttons = busy ? force.Length * 32f : 0f;
            card.Icon(icon, 0f, y);
            card.Text(text, 34f, y, card.W - 38f - buttons, 28f, busy ? ShellColors.Cyan : ShellColors.Muted, 14f);
            card.Hit(0f, y, card.W - buttons, 28f, open, label, text);
            if (!busy) return;
            for (int i = 0; i < force.Length; i++)
            {
                (string mark, string tip, Func<bool> act) = force[i];
                card.Square(card.W - buttons + i * 32f + 4f, y + 1f, mark, () =>
                {
                    if (act()) Refresh();
                }, tip);
            }
        }
        if (court?.memorial is { } memorial)
        {
            FixedFaction proposer = CourtSystem.FindFaction(empire, memorial.proposer);
            string who = proposer == _faction ? LM.Get("faction_claims_now_self") : proposer?.Name ?? "";
            string value = string.Format(LM.Get("faction_claims_now_value"), CourtSystem.IssueName(memorial.claim, empire), who,
                LM.Get(CourtSystem.StageKey(empire, Mathf.Clamp(memorial.stage, 0, 4))));
            var force = new List<(string, string, Func<bool>)> { ("›", LM.Get("faction_force_memorial"), () => CourtSystem.GodAdvance(empire)) };
            if (memorial.stage < 4) force.Add(("»", LM.Get("faction_force_approve"), () => CourtSystem.GodDecide(empire, "approve")));
            Track(0, "edict", LM.Get("faction_claims_now_label"), value, true, null, force.ToArray());
        }
        else Track(0, "edict", LM.Get("faction_claims_now_label"), LM.Get(court != null ? "faction_claims_now_idle" : parliament ? "faction_claims_now_parliament" : "faction_claims_now_plain"), false, null);
        InstitutionRealm realm = CurrentRealm();
        if (realm != null)
            Track(1, "bamboo", LM.Get("faction_inst_track"), TrackText(realm), realm.State?.active_reform != null, () => Go(Institution),
                ("›", LM.Get("faction_force_reform"), () => InstitutionSystem.GodAdvanceReform(realm, InstitutionSystem.GodReformStep, false)));
        if (empire?.CoreKingdom != null && TechTrackOn(empire))
            Track(2, "compass", LM.Get("faction_tech_track"), DriveText(empire), empire.data.tech_drive != null, () => Go(Tech),
                ("›", LM.Get("faction_force_tech"), () => TechDriveSystem.GodAdvance(empire, TechDriveSystem.GodStep, false)));
    }

    // 每行：图标、名字、状态、准奏率(议会制为能不能过)
    private void DrawClaimList(Pane card, Empire empire, CourtState court, List<ClaimEntry> entries, bool parliament)
    {
        if (entries.Count == 0)
        {
            card.Empty("edict", LM.Get("faction_claims_none"));
            return;
        }
        const float step = 46f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, entries.Count * step, "faction_claims:" + _publicIssues);
        for (int i = 0; i < entries.Count; i++)
        {
            TemporaryFaction claim = entries[i].Claim;
            (string state, Color32 color) = entries[i].State(this, empire, court);
            string odds = $"{entries[i].View.Score:0}";
            Color32 oddsColor = ShellColors.Text;
            if (court != null)
            {
                float chance = Outlook(empire, court, claim).Chance;
                (odds, oddsColor) = (Percent(chance), ChanceText(chance));
            }
            else if (parliament)
            {
                bool passed = ParliamentBillSystem.Count(empire, claim, _faction).Passed;
                (odds, oddsColor) = (LM.Get(passed ? "faction_claim_bill_pass" : "faction_claim_bill_fail"), Good(passed));
            }
            Pane row = list.Cell(0f, i * step, list.W, step - 6f, claim.type == _claim);
            row.Picture(ShellArt.Icon(IssueArt.Icon(claim.type)), 7f, 6f, 28f, 28f, !claim.Active);
            row.Text(TranslateHelper.GetTemporaryFactionClaimText(claim.type, empire), 42f, 0f, list.W - 196f, step - 6f, claim.Active ? ShellColors.Text : ShellColors.Locked);
            row.Text(state, list.W - 150f, 0f, 88f, step - 6f, color, 14f, TextAnchor.MiddleRight);
            row.Text(odds, list.W - 58f, 0f, 50f, step - 6f, oddsColor, 15f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, list.W, step - 6f, () =>
            {
                _claim = claim.type;
                Refresh();
            });
        }
    }

    // 添加诉求：各派系类型的诉求都列出来，点了加进本派，已有的亮着
    private void DrawClaimPicker(Pane card, Empire empire)
    {
        var owned = new HashSet<TemporaryFactionType>(_faction.TemporaryFactionTypesRecord ?? new List<TemporaryFactionType>());
        List<TemporaryFactionType> all = FactionManager.FactionConfig.Values.SelectMany(list => list).Concat(CourtIssues.PublicIssues).Distinct().OrderBy(type => (int)type).ToList();
        const int columns = 3;
        const float tall = 76f;
        Pane grid = card.Scroll(0f, 0f, card.W, card.H, (all.Count + columns - 1) / columns * tall, "faction_claim_picker");
        float width = (grid.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < all.Count; i++)
        {
            TemporaryFactionType type = all[i];
            grid.Tile(i % columns * (width + 6f), i / columns * tall, width, tall - 6f, IssueArt.Icon(type), TranslateHelper.GetTemporaryFactionClaimText(type, empire),
                on: owned.Contains(type), action: () =>
                {
                    _faction.TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
                    if (!_faction.TemporaryFactionTypesRecord.Contains(type)) _faction.TemporaryFactionTypesRecord.Add(type);
                    _faction.TemporaryFactions = _faction.ConvertToObjectFromFactionType();
                    _claim = type;
                    Refresh();
                });
        }
    }

    // ───────── 挑中的一条 ─────────
    private void DrawClaim(Pane page, Empire empire, CourtState court, ClaimEntry entry, bool parliament)
    {
        TemporaryFaction claim = entry.Claim;
        ClaimAgendaView agenda = entry.View;
        (string state, Color32 stateColor) = entry.State(this, empire, court);
        string blocker = !agenda.CanPropose && !string.IsNullOrEmpty(agenda.Blocker) && !claim.IsStarted() && !IsCurrent(court?.memorial, claim)
            ? LM.Has(agenda.Blocker) ? LM.Get(agenda.Blocker) : agenda.Blocker : null;
        const float upper = 150f, foot = 154f;

        Pane card = page.Card(0f, 0f, page.W, upper, TranslateHelper.GetTemporaryFactionClaimText(claim.type, empire), IssueArt.Icon(claim.type), state, true);
        float stance = CourtIssues.Stance(_faction, claim);
        int level = CourtIssues.StanceLevel(stance);
        float width = (card.W - 24f) / 5f;
        void Metric(int index, string icon, string key, string value, Color32 color, string tip = null) =>
            card.Stat(index * (width + 6f), 0f, width, 52f, icon, LM.Get(key), value, color, tip);
        Metric(0, "list", "faction_claim_score", $"{agenda.Score:0}", agenda.CanPropose ? ShellColors.Gold : ShellColors.Muted);
        Metric(1, "people", "faction_claim_support_short", $"{agenda.Support:0}/{agenda.Opposition:0}", Good(agenda.Support >= agenda.Opposition), LM.Get("faction_claim_support"));
        Metric(2, "token", "faction_claim_stance", $"{stance:0}", level > 0 ? ShellColors.Green : level < 0 ? ShellColors.Red : ShellColors.Muted, CourtSystem.StanceName(level));
        Metric(3, "calendar", "faction_claim_progress", $"{claim.progress:0}/{claim.progressMax:0}", claim.IsStarted() ? ShellColors.Cyan : ShellColors.Text);
        Metric(4, "cash_coins", "label_budget", claim.Budget.ToString(), ShellColors.Text);
        string technology = string.IsNullOrEmpty(agenda.TechnologyName) ? LM.Get("agenda_no_technology") : agenda.TechnologyName;
        string extra = _faction.IsParty
            ? string.Format(LM.Get("faction_claim_party_line"), agenda.PopulationShare,
                _agenda?.ParliamentSeats > 0 ? $"{agenda.LegislativeShare:0}%" : LM.Get("agenda_no_parliament"), agenda.Urgency, agenda.IdeologyStage, technology)
            : string.Format(LM.Get("faction_claim_tech_line"), technology, agenda.Urgency);
        string whole = extra;
        if (claim.type == TemporaryFactionType.提高福利 && empire?.data?.constitutional_economy is { } welfare)
            whole += "\n" + string.Format(LM.Get("agenda_welfare_line"), welfare.welfare_level, ConstitutionalEconomySystem.GetWelfareAnnualCost(empire, welfare.welfare_level),
                LM.Get(welfare.welfare_funded ? "agenda_welfare_funded" : "agenda_welfare_unfunded"));
        card.Text(blocker ?? extra, 0f, 60f, card.W, 26f, blocker != null ? ShellColors.Orange : ShellColors.Muted, 14f);
        card.Hit(0f, 60f, card.W, 26f, null, state, blocker != null ? blocker + "\n" + whole : whole);

        // 四签：天平、缘由、赞反、往期
        float middle = page.H - upper - foot - 16f;
        bool scales = court != null || parliament;
        if (!scales && _claimTab is 0 or 2) _claimTab = scales ? _claimTab : 1;
        if (court == null && _claimTab == 3) _claimTab = scales ? 0 : 1;
        Pane body = page.Card(0f, upper + 8f, page.W, middle, LM.Get("faction_tab_" + _claimTab), _claimTab switch { 1 => "bulb", 2 => "party_affairs", 3 => "tablet", _ => "sentencing" });
        var tabs = new List<(string, bool, UnityAction)>();
        foreach (int tab in new[] { 0, 1, 2, 3 })
        {
            if (tab is 0 or 2 && !scales || tab == 3 && court == null) continue;
            int target = tab;
            tabs.Add((LM.Get("faction_tab_" + tab), tab == _claimTab, () =>
            {
                _claimTab = target;
                Refresh();
            }));
        }
        body.Choice(body.W, -40f, tabs.ToArray());
        switch (_claimTab)
        {
            case 1: DrawClaimWhy(body, claim, stance); break;
            case 2: DrawClaimSides(body, empire, court, claim); break;
            case 3: DrawClaimRecords(body, empire, court, claim); break;
            default:
                if (court != null) DrawCourtScale(body, empire, court, claim);
                else DrawBillScale(body, empire, claim);
                break;
        }
        DrawClaimActions(page.Card(0f, page.H - foot, page.W, foot, LM.Get("faction_card_claim_actions"), "seal"), empire, court, claim, parliament);
    }

    // 为何要它 | 谁得谁失
    private void DrawClaimWhy(Pane card, TemporaryFaction claim, float stance)
    {
        float half = (card.W - 16f) / 2f;
        Pane why = card.Sub(0f, 0f, half, card.H), gain = card.Sub(half + 16f, 0f, half, card.H);
        why.Text(LM.Get("faction_card_claim_why"), 0f, 0f, half - 60f, 24f, ShellColors.Cyan, 14f);
        why.Text(Signed(stance), half - 60f, 0f, 60f, 24f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
        Rows(why, "faction_why", CourtIssues.Explain(_faction, claim).Select(part => new Row
        {
            Label = ClaimScalePanel.PartLabel(part), Value = Signed(part.value), Color = Good(part.value >= 0f), Lean = part.value / 50f
        }).ToList(), LM.Get("stance_reason_indifferent"), 28f, labelWidth: half * 0.5f);
        gain.Text(LM.Get("faction_card_claim_interests"), 0f, 0f, half, 24f, ShellColors.Cyan, 14f);
        Rows(gain, "faction_gain", ClassRows(Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>().Select(social => (social, FactionClassSystem.GetClaimClassEffect(claim.type, social)))
            .Where(item => Mathf.Abs(item.Item2) >= 1f), 40f), LM.Get("faction_claim_no_interests"), 28f);
    }

    private static List<Row> ClassRows(IEnumerable<(SocialClass social, float value)> effects, float full) => effects.OrderByDescending(item => item.value).Select(item => new Row
    {
        Icon = ShellArt.Icon(IssueArt.Icon(item.social)), Label = item.social.ToTranslate(), Value = item.value.ToString("+0.##;-0.##;0"), Color = Good(item.value >= 0f), Lean = item.value / full
    }).ToList();

    // 朝堂的天平：三环(票拟、廷议、批红) | 准奏砝码与谈成的交换；正在议的可加神意砝码(点一下换一档)
    private void DrawCourtScale(Pane card, Empire empire, CourtState court, TemporaryFaction claim)
    {
        ClaimOutlook outlook = Outlook(empire, court, claim);
        int stage = outlook.Current ? outlook.Memorial.stage : 0;
        bool editable = outlook.Current && CourtSystem.CanEditDebate(empire, out _), drafted = stage >= 2;
        float foot = editable ? 36f : 0f;
        Ring(card, 4f, 0f, drafted ? 1f : outlook.DraftPass, drafted || outlook.DraftPass >= 0.99f ? ShellColors.For : ShellColors.RingOn, LM.Get(CourtSystem.StageKey(empire, 1)),
            drafted ? LM.Get("faction_gate_passed") : Percent(outlook.DraftPass), string.Join("\n", outlook.Draft.Select(factor => $"{FactorText(factor)} {Percent(factor.value)}")));
        Ring(card, 118f, 0f, outlook.Support / 100f, outlook.Support >= CourtSystem.DebateThreshold ? ShellColors.For : ShellColors.Against, LM.Get(CourtSystem.StageKey(empire, 2)),
            $"{Mathf.RoundToInt(outlook.Support)}%", string.Format(LM.Get("faction_gate_threshold"), CourtSystem.DebateThreshold));
        Ring(card, 232f, 0f, outlook.Chance, ChanceRing(outlook.Chance), LM.Get(CourtSystem.StageKey(empire, 3)), Percent(outlook.Chance));
        float total = Mathf.Max(0.01f, outlook.Stances.Sum(item => item.weight));
        float yes = outlook.Stances.Where(item => item.stance > 0).Sum(item => item.weight) / total, no = outlook.Stances.Where(item => item.stance < 0).Sum(item => item.weight) / total;
        card.Bar(4f, 136f, 328f, 14f, (yes, ShellColors.For), (Mathf.Max(0f, 1f - yes - no), ShellColors.Neutral), (no, ShellColors.Against));
        card.Hit(4f, 128f, 328f, 30f, null, LM.Get(CourtSystem.StageKey(empire, 2)), $"{LM.Get("claim_scale_vote_yes")} {Percent(yes)}\n{LM.Get("claim_scale_vote_no")} {Percent(no)}");

        // 谈成的交换(廷议前，谁拿什么换了表态)
        List<CourtDeal> deals = outlook.Current ? outlook.Memorial.deals ?? new List<CourtDeal>() : new List<CourtDeal>();
        for (int i = 0; i < Mathf.Min(3, deals.Count); i++)
            card.Line(4f, 160f + i * 28f, 328f, "envoy", deals[i].partner_name, CourtSystem.StanceName(deals[i].after), deals[i].kind == "reneged" ? ShellColors.Red : ShellColors.Gold,
                string.Format(LM.Get("faction_claim_deal_label"), deals[i].partner_name, CourtSystem.StanceName(deals[i].before), CourtSystem.StanceName(deals[i].after)) + "\n" +
                ClaimScalePanel.DealTerms(deals[i]));

        Pane weights = card.Sub(350f, 0f, card.W - 350f, card.H - foot);
        Rows(weights, "faction_weights", outlook.Approval.Where(factor => Mathf.Abs(factor.value) >= 0.005f || factor.key == "court_scale_base").Select(factor => new Row
        {
            Label = FactorText(factor), Value = (factor.value >= 0f ? "+" : "") + Mathf.RoundToInt(factor.value * 100f),
            Color = factor.key.StartsWith("court_scale_divine_") ? ShellColors.Gold : Good(factor.value >= 0f), Tip = FactorText(factor)
        }).ToList(), LM.Get("label_none"));
        if (!editable) return;
        CourtMemorial live = outlook.Memorial;
        card.Chips(0f, card.H - 28f, CourtSystem.DivinePositive.Concat(CourtSystem.DivineNegative).Select(key =>
        {
            int value = CourtSystem.DivineApproval(live, key);
            return (CourtCustoms.Text("court_scale_divine_" + key, empire) + (value != 0 ? value.ToString(" +0; -0") : ""), value != 0, (UnityAction)(() =>
            {
                CourtSystem.CycleDivineApproval(empire, key);
                Refresh();
            }));
        }).ToArray());
    }

    // 议会的天平：赞成/反对/弃权三环(席位) | 各党怎么投
    private void DrawBillScale(Pane card, Empire empire, TemporaryFaction claim)
    {
        ParliamentBillSystem.Tally tally = ParliamentBillSystem.Count(empire, claim, _faction);
        float total = Math.Max(1, tally.Yes + tally.No + tally.Abstain);
        Ring(card, 4f, 0f, tally.Yes / total, ShellColors.For, LM.Get("claim_scale_vote_yes"), tally.Yes.ToString());
        Ring(card, 118f, 0f, tally.No / total, ShellColors.Against, LM.Get("claim_scale_vote_no"), tally.No.ToString());
        Ring(card, 232f, 0f, tally.Abstain / total, ShellColors.Neutral, LM.Get("claim_scale_vote_abstain"), tally.Abstain.ToString());
        card.Text(LM.Get(tally.Passed ? "claim_scale_bill_would_pass" : "claim_scale_bill_would_fail"), 0f, 134f, 336f, 28f, Good(tally.Passed), 17f, TextAnchor.MiddleCenter);
        Rows(card.Sub(350f, 0f, card.W - 350f, card.H), "faction_bill", tally.Parties.OrderByDescending(item => item.vote).ThenByDescending(item => item.seats).Select(item => new Row
        {
            Icon = ShellArt.Emblem(item.party, _kingdom), Label = item.party.Name, Value = item.seats.ToString(), Tip = MainReason(item.party, claim, item.vote),
            Color = item.vote > 0 ? ShellColors.Green : item.vote < 0 ? ShellColors.Red : ShellColors.Muted
        }).ToList(), LM.Get("label_none"));
    }

    // 赞成 | 反对(观望的列在后面)；本派这条正在议、还没批红时，点别派一行按神意改表态
    private void DrawClaimSides(Pane card, Empire empire, CourtState court, TemporaryFaction claim)
    {
        float half = (card.W - 16f) / 2f;
        Pane pro = card.Sub(0f, 0f, half, card.H), con = card.Sub(half + 16f, 0f, half, card.H);
        List<Row> yes, no;
        float plus, minus;
        bool editable = false;
        if (court != null)
        {
            ClaimOutlook outlook = Outlook(empire, court, claim);
            editable = outlook.Current && CourtSystem.CanEditDebate(empire, out _);
            List<Row> Side(Func<int, bool> match) => outlook.Stances.Where(item => match(item.stance)).OrderBy(item => item.stance).ThenByDescending(item => item.weight).Select(item =>
            {
                string id = item.faction.GetID(), cause = StanceCause(outlook, claim, item.faction, item.stance);
                bool open = editable && item.faction != _faction;
                return new Row
                {
                    Icon = ShellArt.Emblem(item.faction, _kingdom), Label = $"{item.faction.Name}  {cause}", Value = $"{item.weight:0.#}",
                    Color = item.stance > 0 ? ShellColors.Green : item.stance < 0 ? ShellColors.Red : ShellColors.Muted,
                    Tip = $"{CourtSystem.StanceName(item.stance)} · {cause}" + (open ? "\n" + LM.Get("faction_claim_edit_hint") : ""),
                    Action = !open ? null : () =>
                    {
                        CourtSystem.CycleStance(empire, id);
                        Refresh();
                    }
                };
            }).ToList();
            yes = Side(stance => stance > 0);
            no = Side(stance => stance <= 0);
            plus = outlook.Stances.Where(item => item.stance > 0).Sum(item => item.weight);
            minus = outlook.Stances.Where(item => item.stance < 0).Sum(item => item.weight);
        }
        else
        {
            ParliamentBillSystem.Tally tally = ParliamentBillSystem.Count(empire, claim, _faction);
            List<Row> Side(Func<int, bool> match) => tally.Parties.Where(item => match(item.vote)).OrderBy(item => item.vote).ThenByDescending(item => item.seats).Select(item => new Row
            {
                Icon = ShellArt.Emblem(item.party, _kingdom), Label = $"{item.party.Name}  {MainReason(item.party, claim, item.vote)}", Value = item.seats.ToString(),
                Color = item.vote > 0 ? ShellColors.Green : item.vote < 0 ? ShellColors.Red : ShellColors.Muted, Tip = MainReason(item.party, claim, item.vote)
            }).ToList();
            yes = Side(vote => vote > 0);
            no = Side(vote => vote <= 0);
            (plus, minus) = (tally.Yes, tally.No);
        }
        void Title(Pane side, string key, float value, Color32 color)
        {
            side.Text(LM.Get(key), 0f, 0f, half - 70f, 24f, color);
            side.Text($"{value:0.#}", half - 70f, 0f, 70f, 24f, color, 16f, TextAnchor.MiddleRight);
            side.Fill(0f, 26f, half, 2f, ShellColors.Rule);
        }
        Title(pro, "claim_scale_vote_yes", plus, ShellColors.Green);
        Title(con, "claim_scale_vote_no", minus, ShellColors.Red);
        Rows(pro, "faction_pro", yes, LM.Get("label_none"), 34f);
        Rows(con, "faction_con", no, LM.Get("label_none"), 34f);
    }

    // 本派这条以往几次的成败
    private void DrawClaimRecords(Pane card, Empire empire, CourtState court, TemporaryFaction claim)
    {
        List<CourtMemorialRecord> records = (court?.history ?? new List<CourtMemorialRecord>())
            .Where(record => record.claim == claim.type.ToString() && record.proposer == _faction.GetID()).OrderByDescending(record => record.closed).ToList();
        Rows(card, "faction_claim_past", RecordRows(empire, records, false), LM.Get("faction_claim_history_none"));
    }

    private static List<Row> RecordRows(Empire empire, IEnumerable<CourtMemorialRecord> records, bool named) => records.Select(record =>
    {
        int years = Date.getYearsSince(record.closed);
        string when = years <= 0 ? CourtCustoms.Text("court_log_this_year", empire) : string.Format(CourtCustoms.Text("court_log_years_ago", empire), years);
        string kind = ClaimScalePanel.OutcomeKind(record.outcome);
        bool won = ClaimScalePanel.Succeeded(record);
        return new Row
        {
            Icon = ShellArt.Icon(Enum.TryParse(record.claim, out TemporaryFactionType type) ? IssueArt.Icon(type) : "edict"),
            Label = named ? $"{CourtSystem.IssueName(record.claim, empire)} · {when}" : when, Value = LM.Get("claim_scale_outcome_" + kind),
            Color = won ? ShellColors.Green : kind == "void" ? ShellColors.Muted : ShellColors.Red, Tip = ClaimScalePanel.RecordTip(record)
        };
    }).ToList();

    // 处置：启用、地方可推、隐藏、作为谋划；发起(替本派上奏/提案)、移除；正在推的可强制推进
    private void DrawClaimActions(Pane card, Empire empire, CourtState court, TemporaryFaction claim, bool parliament)
    {
        void Flip(Action change)
        {
            change();
            Refresh();
        }
        var chips = new List<(string, bool, UnityAction)>
        {
            (LM.Get("faction_claim_active"), claim.Active, () => Flip(() => claim.Active = !claim.Active)),
            (LM.Get("faction_claim_local"), claim.canBePushByLocal, () => Flip(() => claim.canBePushByLocal = !claim.canBePushByLocal)),
            (LM.Get("faction_claim_hide"), claim.Hide, () => Flip(() => claim.Hide = !claim.Hide))
        };
        if (!_faction.IsParty)
            chips.Add((LM.Get("faction_claim_plot"), claim.ShowAsPlot, () => Flip(() =>
            {
                claim.ShowAsPlot = !claim.ShowAsPlot;
                var shown = EmpireCraft.Scripts.GeneralSystems.Decisions.Schemes.Of(_kingdom.RulerPerson());
                if ((EmpireCraft.Scripts.GeneralSystems.Decisions.Schemes.LabelOf(shown) ?? "") == claim.type.ToString())
                    EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Cancel(shown);
                if (claim.IsStarted()) claim.End();
            })));
        card.Chips(0f, 0f, chips.ToArray());

        // 只是判按钮亮不亮：朝廷挑中还没落成的族谱人也不落成(见 ClaimTargetRules.Preview)，点了发起再落成
        string blocked = ClaimTargetRules.Preview(() => CourtSystem.CannotGodPropose(empire, _faction, claim));
        // 目标规则写在数据里的决议(ClaimRules.json 的 target，见 ClaimTargetRules)：点发起先开选目标的窗口，可以指定，也可以让朝廷自己挑
        bool pick = ClaimTargetRules.Preview(() => CourtSystem.CanPickTarget(empire, _faction, claim));
        CourtMemorial live = court?.memorial;
        bool current = IsCurrent(live, claim), underway = claim.IsStarted() || current;
        // 目标：正在议、正在施行的写定下的目标(指定的标明)；还没发起的写不指定时朝廷会挑谁
        string target = underway || blocked == null ? claim.TargetLabel() : null, note = null;
        if (blocked != null && !pick && !underway) note = string.Format(LM.Get("faction_claim_cannot_propose"), LM.Has(blocked) ? LM.Get(blocked) : blocked);
        else if (!string.IsNullOrEmpty(target))
            note = string.Format(LM.Get(!underway ? "faction_claim_target_auto" : claim.HasDesignated ? "faction_claim_target_designated" : "faction_claim_target"), target);
        if (note != null) card.Text(note, 0f, 34f, card.W, 24f, blocked != null && !underway ? ShellColors.Orange : ShellColors.Muted, 14f);

        var buttons = new List<(string text, bool quiet, bool open, UnityAction action)>();
        void Do(Func<bool> act)
        {
            if (act()) Refresh();
        }
        if (current && live.stage < 4)
        {
            buttons.Add((LM.Get("faction_force_step"), true, true, () => Do(() => CourtSystem.GodAdvance(empire))));
            buttons.Add((LM.Get("faction_force_approve"), false, true, () => Do(() => CourtSystem.GodDecide(empire, "approve"))));
        }
        else if (claim.IsStarted())
        {
            buttons.Add((LM.Get("faction_force_hasten"), true, true, () => Flip(() => CourtSystem.GodHasten(claim, CourtSystem.HastenShare))));
            buttons.Add((LM.Get("faction_force_finish"), false, true, () => Flip(() => CourtSystem.GodHasten(claim, 1f))));
        }
        else
            buttons.Add((LM.Get(pick ? "faction_claim_propose_pick" : parliament ? "faction_claim_propose_bill" : "faction_claim_propose"), false, blocked == null || pick, () =>
            {
                if (pick) ClaimTargetWindow.Open(empire, _faction, claim);
                else Do(() => CourtSystem.GodPropose(empire, _faction, claim));
            }));
        buttons.Insert(0, (LM.Get("faction_claim_remove"), true, true, () => Flip(() =>
        {
            _faction.TemporaryFactions.Remove(claim);
            _faction.TemporaryFactionTypesRecord?.Remove(claim.type);
        })));
        ButtonRow(card, card.H - 36f, buttons);
    }

    private static void ButtonRow(Pane card, float y, List<(string text, bool quiet, bool open, UnityAction action)> buttons)
    {
        float width = (card.W - 6f * (buttons.Count - 1)) / Mathf.Max(1, buttons.Count);
        for (int i = 0; i < buttons.Count; i++) card.Button(buttons[i].text, i * (width + 6f), y, width, 36f, buttons[i].action, buttons[i].quiet, buttons[i].open);
    }

    // 一派为什么这么表态：上奏一派 / 神意改的 / 交换换来的 / 立场来由里与表态同向的最大一项
    private string StanceCause(ClaimOutlook outlook, TemporaryFaction claim, FixedFaction faction, int stance)
    {
        if (faction == _faction) return LM.Get("faction_claim_cause_proposer");
        if (outlook.Current && CourtSystem.StanceOverridden(outlook.Memorial, faction.GetID())) return LM.Get("stance_reason_divine");
        CourtDeal deal = outlook.Current ? CourtSystem.DealOf(outlook.Memorial, faction) : null;
        if (deal != null && deal.after == stance) return string.Format(LM.Get("faction_claim_cause_deal"), ClaimScalePanel.DealTerms(deal));
        return MainReason(faction, claim, stance);
    }

    private string FactorText(CourtScaleFactor factor)
    {
        string format = CourtCustoms.Text(factor.key, CurrentEmpire);
        if (string.IsNullOrEmpty(factor.arg)) return format;
        try
        {
            return string.Format(format, factor.arg.Split('|').Cast<object>().ToArray());
        }
        catch (FormatException)
        {
            return format;
        }
    }

    private static string MainReason(FixedFaction faction, TemporaryFaction claim, int stance)
    {
        (string key, string arg, float value) main = CourtIssues.Explain(faction, claim).FirstOrDefault(part => stance == 0 || Math.Sign(part.value) == Math.Sign(stance));
        return main.key == null ? LM.Get("stance_reason_indifferent") : ClaimScalePanel.PartLabel(main);
    }
}
