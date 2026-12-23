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

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 总览的「朝局」：左边派系格局(饼图 + 一派一行：占比、圣眷、怨望、资本、今年动作，锁定/加占比/改投/合并/移除)，
// 右边议立新君、当前奏议、清议、分裂进程、纪事
public sealed partial class EmpireSummaryPage
{
    private const float BoardWidth = 620f;

    // 文字按本朝文化(见 CourtCustoms：西方叫恩宠、不满，近代叫信任……)
    private string L(string key) => CourtCustoms.Text(key, _empire);

    private List<FixedFaction> Factions()
    {
        if (_realm.GetRegime() == null) _realm.LoadRegime();
        List<FixedFaction> factions = _realm.GetRegime()?.GetPlayerFactions()?.Where(faction => faction != null).ToList() ?? new List<FixedFaction>();
        FactionClassSystem.EnsureEmpireProfiles(_empire, factions);
        foreach (FixedFaction faction in factions) faction.Update();
        return factions;
    }

    // 朋党按权画：阶级派系一块(连投靠它的学说朋党)，投靠了的不单独占块，不投靠任何一方的按影响单独一块(见 CliqueSystem.Power)
    private List<(FixedFaction faction, int share)> FactionShares()
    {
        List<FixedFaction> factions = Factions();
        bool cliques = factions.Any(faction => faction.IsClique && CliqueSystem.IsClassClique(faction));
        return factions.Select(faction => (faction, !cliques || !faction.IsClique ? Mathf.Max(0, faction.CentralRatio)
            : CliqueSystem.IsClassClique(faction) ? CliqueSystem.Power(faction)
            : CliqueSystem.Patron(_empire, faction) == null ? Mathf.Max(0, faction.CentralRatio) : 0)).ToList();
    }

    private void DrawCourtTab(Pane page, float top)
    {
        float height = page.H - top;
        var side = new PageBits.Stack();
        CourtState state = CourtSystem.Applies(_empire) ? CourtSystem.State(_empire) : null;
        if (state != null)
        {
            AddSuccession(side, state);
            AddMemorial(side, state);
            AddEasternPalace(side);
            AddQingyi(side, state);
        }
        AddSchism(side);
        if (state != null)
            side.Add(200f, (pane, y, width, tall) => pane.Card(0f, y, width, tall, L("court_log_title"), "tablet")
                .Log(state.log.Take(12).Select(entry => (PageBits.Ago(entry.time), entry.text)), LM.Get("zhou_log_none"), "empire_court_log"));
        float left = side.Count > 0 ? BoardWidth : page.W;
        DrawFactionBoard(page, top, left, height, state);
        side.Draw(page, left + 8f, top, page.W - left - 8f, height, "empire_court_side");
    }

    // ───────── 派系格局 ─────────
    private void DrawFactionBoard(Pane page, float top, float width, float height, CourtState state)
    {
        List<(FixedFaction faction, int share)> shares = FactionShares();
        Regime regime = _realm.GetRegime();
        List<FixedFaction> factions = shares.Select(item => item.faction).ToList();
        FixedFaction dominant = regime?.GetDominateFaction();
        bool parties = factions.Any(faction => faction.IsParty), partyMode = PartySystem.IsActive(_empire);
        Pane card = page.Card(0f, top, width, height, LM.Get(parties ? "empire_party_landscape" : "empire_faction_landscape"), "diet",
            dominant == null ? null : string.Format(LM.Get("faction_overview_dominant"), dominant.Name));
        const float side = 172f;
        if (shares.Any(item => item.share > 0))
            card.Pie(shares.Where(item => item.share > 0).OrderByDescending(item => item.share)
                .Select(item => ((float)item.share, ShellArt.ColorOf(item.faction), ShellArt.Emblem(item.faction, _realm))).ToList(), 0f, 4f, 40);
        float y = side + 14f;
        if (state != null)
        {
            if (state.crisis_years > 0)
            {
                card.Line(0f, y, side, "axe", string.Format(L("court_lbl_crisis"), state.crisis_years), null, null,
                    string.Format(L("court_crisis_status"), state.crisis_years, Mathf.RoundToInt(CourtSystem.BoycottShare(_empire))));
                y += 30f;
            }
            // 门阀：中枢几席出自大家族、把持度
            GentrySystem.CourtPicture gentry = GentrySystem.Picture(_empire);
            if (gentry.gentrySeats > 0)
            {
                int level = GentrySystem.GripLevel(_empire);
                card.Meter(0f, y, side, "gentry", GentrySystem.Term("empire_gentry", _empire), GentrySystem.Grip(_empire),
                    level == 2 ? ShellColors.Against : level == 1 ? ShellColors.Hex(0xC07038) : ShellColors.Neutral,
                    $"{GentrySystem.Grip(_empire):P0}", 44f, 40f,
                    string.Format(LM.Get("court_gentry_status"), GentrySystem.Term("empire_gentry", _empire), gentry.gentrySeats, gentry.seats,
                        Mathf.RoundToInt(GentrySystem.Grip(_empire) * 100f), LM.Get("gentry_grip_" + level)) + "\n" + LM.Get("gentry_court_hint"),
                    () => _open("empire_gentry"));
                y += 30f;
            }
        }
        if (partyMode) DrawFoundable(card, y, side);
        // 恢复默认、存为默认
        card.Button(LM.Get("recover_faction"), 0f, card.H - 66f, side, 30f, () =>
        {
            regime?.RecoverFactions();
            ActionLibrary.showWhisperTip(FactionManager.Save() ? "save_success" : "save_failed");
            _redraw();
        }, true, true, LM.Get("recover_faction"), LM.Get("recover_faction_description"), 14f);
        card.Button(LM.Get("save_faction"), 0f, card.H - 32f, side, 30f, () =>
        {
            if (regime == null) return;
            FactionManager.Config.PlayerRegimeFactions[regime.type] = regime.GetPlayerFactions().Select(faction => faction.DeepClone()).ToList();
            ActionLibrary.showWhisperTip(FactionManager.Save() ? "save_success" : "save_failed");
        }, true, true, LM.Get("save_faction"), LM.Get("save_faction_description"), 14f);

        // 华夏朋党：阶级派系(帝国的骨架)与学说朋党分两组，各带小标题
        float tall = state != null ? 92f : 64f;
        const float gap = 5f, header = 24f;
        bool cliques = factions.Any(faction => faction.IsClique);
        var groups = cliques
            ? new List<(string title, List<FixedFaction> members)>
            {
                (LM.Get("faction_group_class"), factions.Where(CliqueSystem.IsClassClique).OrderByDescending(CliqueSystem.Power).ToList()),
                (LM.Get("faction_group_school"), factions.Where(faction => !CliqueSystem.IsClassClique(faction)).OrderByDescending(faction => faction.CentralRatio).ToList())
            }
            : new List<(string title, List<FixedFaction> members)> { (null, factions.OrderByDescending(faction => faction.CentralRatio).ToList()) };
        // 空席：固定派系三席、朋党八席；政党另有组党一栏
        bool room = !partyMode && FactionEditor.HasRoom(_realm);
        float content = groups.Sum(group => (group.title == null ? 0f : header + (group.members.Count == 0 ? header : 0f)) + group.members.Count * (tall + gap)) +
                        (room ? 40f : 0f);
        Pane list = card.Scroll(side + 12f, 0f, card.W - side - 12f, card.H, content, "empire_faction_board");
        float row = 0f;
        foreach ((string title, List<FixedFaction> members) in groups)
        {
            if (title != null)
            {
                list.Text(title, 0f, row, list.W, 22f, ShellColors.Muted, 14f);
                row += header;
                if (members.Count == 0)
                {
                    list.Text(LM.Get("faction_group_empty"), 0f, row, list.W, 22f, ShellColors.Locked, 14f);
                    row += header;
                }
            }
            foreach (FixedFaction faction in members)
            {
                DrawFaction(list, row, tall, faction, regime, dominant == faction, state);
                row += tall + gap;
            }
        }
        if (!room) return;
        list.Dashed(0f, row, list.W, 34f, ShellColors.Rule);
        list.Text("+ " + LM.Get("empire_add_faction_slot"), 0f, row, list.W, 34f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        list.Hit(0f, row, list.W, 34f, () => UIHelper.OpenSelectionWindow(_realm), LM.Get("add_faction"), LM.Get("add_faction_description"));
    }

    // 可组建的理念：点一枚徽章就组党，够不够格悬停看
    private void DrawFoundable(Pane card, float y, float width)
    {
        Dictionary<PartyIdeology, int> counts = IdeologyPopulationSystem.GetEmpireCounts(_empire);
        int total = counts?.Values.Sum() ?? 0;
        if (total <= 0) return;
        List<PartyIdeology> foundable = Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>()
            .Where(ideology => counts.TryGetValue(ideology, out int supporters) && supporters >= total * IdeologyPopulationSystem.PartyFoundingShare).ToList();
        if (foundable.Count == 0) return;
        card.Text(LM.Get("party_found_strip"), 0f, y, width, 22f, ShellColors.Muted, 14f);
        for (int i = 0; i < foundable.Count; i++)
        {
            PartyIdeology ideology = foundable[i];
            bool can = PartySystem.CanPlayerFound(_empire, ideology, out string reason);
            Pane chip = card.Cell(i % 4 * 43f, y + 24f + i / 4 * 43f, 40f, 40f);
            chip.Picture(ShellArt.Emblem(ideology), 4f, 4f, 32f, 32f, !can);
            chip.Hit(0f, 0f, 40f, 40f, () =>
            {
                if (PartySystem.PlayerFoundParty(_empire, ideology) != null) _redraw();
                else ActionLibrary.showWhisperTip(reason);
            }, string.Format(LM.Get("party_found_button"), PartySystem.GetIdeologyName(ideology)), LM.Get(can ? "party_found_tip" : reason));
        }
    }

    private void DrawFaction(Pane list, float y, float tall, FixedFaction faction, Regime regime, bool dominant, CourtState state)
    {
        Pane row = list.Cell(0f, y, list.W, tall, dominant);
        row.Fill(2f, 2f, 3f, tall - 4f, ShellArt.ColorOf(faction));
        (string title, string body) = UIHelper.FactionTip(faction, _realm);
        row.Hit(0f, 0f, row.W, tall, () => UIHelper.OpenFactionDetail(faction, _realm), title ?? faction.Name, body);
        row.Avatar(faction.GetLeaderPerson(), 11f, 6f, 52f, faction, null, _realm);
        const float x = 74f;
        // 学说朋党只有影响；阶级派系写权(并入投靠它的学说朋党)
        bool school = faction.IsClique && !CliqueSystem.IsClassClique(faction);
        string share = school ? string.Format(LM.Get("faction_influence_share"), faction.CentralRatio) : $"{CliqueSystem.Power(faction)}%";

        // 右上角一排小钮：锁定、加占比、改投、合并、移除
        FixedFaction partner = faction.IsParty ? PartySystem.FindMergePartner(_empire, faction) : null;
        float at = row.W - 32f;
        // 政党：× 是解散(党员各投立场最近的党)；派系：× 是从格局里移除
        string removeKey = faction.IsParty ? "dissolve_party" : "remove_faction";
        row.Mark(at, 6f, "axe", false, () =>
        {
            if (!faction.IsParty) regime.GetPlayerFactions().Remove(faction);
            else if (!PartySystem.DissolveParty(_empire, faction)) ActionLibrary.showWhisperTip("party_dissolve_last");
            _redraw();
        }, LM.Get(removeKey), LM.Get(removeKey + "_description"));
        at -= 28f;
        if (partner != null)
        {
            row.Mark(at, 6f, "party_affairs", false, () =>
            {
                if (PartySystem.MergeParties(_empire, faction)) _redraw();
            }, LM.Get("merge_party"), string.Format(LM.Get("merge_party_tip"), faction.Name, partner.Name));
            at -= 28f;
        }
        if (school)
        {
            bool locked = CliqueSystem.PatronLocked(_empire, faction);
            row.Mark(at, 6f, "chain", locked, () =>
            {
                CliqueSystem.CyclePatron(_empire, faction);
                _redraw();
            }, LM.Get("faction_realign"), LM.Get(locked ? "faction_realign_locked" : "faction_realign_auto"));
            at -= 28f;
        }
        Dictionary<FixedFaction, int> ratios = _realm.GetOrCreate().FactionRatio;
        // 统一战线的政协友党到了占比上限就加不动
        bool capped = PartyBanSystem.IsConsultative(_empire, faction) && ratios != null && ratios.TryGetValue(faction, out int ratio) &&
                      ratio >= PartyBanSystem.ConsultativeRatioCap;
        row.Mark(at, 6f, "staff", false, capped ? null : () =>
            {
                if (_realm.TryIncreaseFactionRatio(faction, UIHelper.FactionRatioStep)) _redraw();
            }, LM.Get(capped ? "consultative_ratio_capped_title" : "faction_ratio_up"),
            capped ? string.Format(LM.Get("consultative_ratio_capped_body"), PartyBanSystem.ConsultativeRatioCap) : LM.Get("faction_ratio_up_description"));
        at -= 28f;
        row.Mark(at, 6f, "lock", faction.Force, () =>
        {
            faction.Force = !faction.Force;
            if (faction.Force)
                foreach (FixedFaction other in regime.GetPlayerFactions().Where(other => other != faction)) other.Force = false;
            _redraw();
        }, LM.Get("lock_faction_1"), LM.Get("lock_faction_1_description"));

        float shareWidth = Pane.TextWidth(share) + 4f;
        row.Text(faction.Name, x, 6f, at - x - shareWidth - 12f, 26f, dominant ? ShellColors.Gold : ShellColors.Text);
        row.Text(share, at - shareWidth - 6f, 6f, shareWidth, 26f, school ? ShellColors.Muted : dominant ? ShellColors.Gold : ShellColors.Text, 16f, TextAnchor.MiddleRight);
        row.Text(FactionNote(faction, dominant, state != null), x, 34f, row.W - x - 8f, 22f, ShellColors.Muted, 14f);
        if (state == null) return;
        CourtFactionState data = CourtSystem.FactionState(_empire, faction);
        float part = (row.W - x - 72f) / 2f;
        void Gauge(float left, string icon, float value, Color32 color, string label)
        {
            row.Icon(icon, left, 60f);
            row.Bar(left + 32f, 69f, part - 32f - 34f, 10f, (value / 100f, color));
            row.Text($"{value:0}", left + part - 32f, 60f, 28f, 28f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            row.Hit(left, 60f, part, 28f, null, label);
        }
        Gauge(x, "sun", data.favor, ShellColors.Gold, L("court_col_favor"));
        Gauge(x + part, "heat_flag", data.grievance, ShellColors.Against, L("court_col_grievance"));
        row.IconText("ingots", $"{data.capital:0}", row.W - 68f, 60f, ShellColors.Text, 14f, 32f);
        row.Hit(row.W - 68f, 60f, 62f, 28f, null, L("court_col_capital"));
    }

    // 派系行的第二行字：主导、倾向、投靠谁、罢朝、今年做了什么
    private string FactionNote(FixedFaction faction, bool dominant, bool court)
    {
        var parts = new List<string>();
        string Dye(string text, Color32 color) => text.ColorString(ShellColors.Tag(color));
        if (dominant) parts.Add(Dye(LM.Get("empire_faction_dominant_short"), ShellColors.Gold));
        if (faction.IsParty && PartyBanSystem.IsConsultative(_empire, faction)) parts.Add(LM.Get("party_consultative_short"));
        // 古代学说按本朝堂的文化线叫(见 CultureDoctrines)
        parts.Add(IdeologyFamilies.FactionLeaning(faction, FactionEditor.CultureOf(_realm)));
        if (faction.IsClique && CliqueSystem.IsClassClique(faction))
        {
            if (!faction.HasLeader) parts.Add(LM.Get("faction_dormant"));
        }
        else if (faction.IsClique)
        {
            if (CliqueSystem.OfficialSchool(_empire) == faction.Ideology) parts.Add(Dye(LM.Get("faction_official_school"), ShellColors.Gold));
            FixedFaction patron = CliqueSystem.Patron(_empire, faction);
            parts.Add(patron == null ? LM.Get("faction_patron_none") : string.Format(LM.Get("faction_patron"), patron.Name));
        }
        if (court)
        {
            CourtFactionState data = CourtSystem.FactionState(_empire, faction);
            if (CourtSystem.IsBoycotting(data)) parts.Insert(0, Dye(L("court_boycotting"), ShellColors.Red));
            if (!string.IsNullOrEmpty(data.last_action)) parts.Add($"{L("court_action_" + data.last_action)} {data.last_action_detail}".TrimEnd());
        }
        return string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    // ───────── 议立新君 ─────────
    // 皇位空缺、群臣议立期间：人选、各派拥立与支持、定策者，每位人选一个钦定按钮
    private void AddSuccession(PageBits.Stack side, CourtState state)
    {
        CourtSuccession council = state.succession;
        if (council == null || council.gave_up || council.stage < 0 || council.candidates == null) return;
        const float tall = 56f;
        side.Add(56f + council.candidates.Count * (tall + 5f) + 26f, (pane, y, width, height) =>
        {
            Pane card = pane.Card(0f, y, width, height, L("court_succession_title"), "crown",
                string.Format(L(council.outsider ? "court_succession_header_acclaim" : "court_succession_header"), L("court_succession_stage_" + council.stage)), true);
            float at = 0f;
            for (int i = 0; i < council.candidates.Count; i++)
            {
                int index = i;
                bool chosen = council.stage >= 2 && council.chosen == i, open = council.stage < 2;
                Pane row = card.Cell(0f, at, card.W, tall, chosen);
                float room = card.W - 18f - (open ? 76f : 0f);
                row.Text(SuccessionCouncilSystem.Describe(council.candidates[i]), 9f, 4f, room, 24f, chosen ? ShellColors.Gold : ShellColors.Text, 15f);
                if (council.stage >= 1)
                {
                    float x = 9f;
                    foreach (FixedFaction faction in CourtSystem.Factions(_empire).Where(faction => council.backing.TryGetValue(faction.GetID(), out int backed) && backed == index))
                    {
                        row.Picture(ShellArt.Emblem(faction, _realm), x, 28f, 24f, 24f);
                        row.Hit(x, 28f, 24f, 24f, null, faction.Name);
                        x += 26f;
                    }
                    // 大家族的拥立
                    if (council.backing.TryGetValue(GentrySystem.GentryBackerKey, out int gentry) && gentry == index)
                    {
                        row.Icon("gentry", x, 28f, 24f);
                        row.Hit(x, 28f, 24f, 24f, null, GentrySystem.Term("empire_gentry", _empire));
                        x += 26f;
                    }
                    row.Text(x > 9f ? $"{SuccessionCouncilSystem.Support(council, index):0}%" : L("court_succession_nobody"), x + 2f, 28f, Mathf.Max(40f, room - x), 24f,
                        ShellColors.Muted, 14f);
                }
                if (open)
                    row.Button(L("court_succession_god"), row.W - 78f, (tall - 30f) / 2f, 70f, 30f, () =>
                    {
                        if (SuccessionCouncilSystem.GodChoose(_empire, index)) _redraw();
                    }, false, true, null, null, 15f);
                at += tall + 5f;
            }
            (PersonView decider, string role) = council.stage >= 2 ? (default(PersonView), council.decider_role) : SuccessionCouncilSystem.Decider(_empire);
            card.Text(string.Format(L("court_succession_decider"), L("court_succession_decider_" + role), council.stage >= 2 ? council.decider : decider.Name),
                0f, at, card.W, 24f, ShellColors.Muted, 14f);
        });
    }

    // ───────── 当前奏议 ─────────
    private void AddMemorial(PageBits.Stack side, CourtState state)
    {
        CourtMemorial memorial = state.memorial;
        bool open = memorial != null && memorial.stage < 4, debated = memorial is { stances: { Count: > 0 } };
        // 施行经费(见 ClaimTuning)：准奏施行时从国库支出
        TemporaryFaction claim = memorial == null ? null : CourtSystem.FindClaim(_empire, memorial);
        int cost = claim == null ? 0 : claim.BudgetPaid ? claim.PaidBudget : claim.Budget;
        side.Add(56f + 34f + (cost > 0 ? 30f : 0f) + (debated ? 108f : 0f) + 74f + (open ? 34f : 0f), (pane, y, width, height) =>
        {
            FixedFaction proposer = CourtSystem.FindFaction(_empire, memorial?.proposer);
            Pane card = pane.Card(0f, y, width, height, memorial == null ? L("court_title") : CourtSystem.IssueName(memorial.claim, _empire), "list",
                memorial == null ? L("court_no_memorial") : string.Format(L("court_memorial_header"), proposer?.Name ?? "", L("court_status_" + memorial.stage)), open);
            pane.Hit(0f, y, width, 40f, () => _scales(1), L("court_title"), string.Format(L("court_how_body"), CourtSystem.ProposalCost, CourtSystem.DebateThreshold));
            // 五步进度
            int current = memorial == null ? -1 : memorial.stage switch { 0 => 1, 1 => 2, 2 or 3 => 3, _ => 4 };
            float step = (card.W - 16f) / 5f;
            for (int i = 0; i < 5; i++)
            {
                Pane box = card.Cell(i * (step + 4f), 0f, step, 28f, i == current);
                box.Text(L(CourtSystem.StageKey(_empire, i)), 2f, 0f, step - 4f, 28f,
                    current < 0 || i > current ? ShellColors.Locked : i < current ? ShellColors.Green : ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
            }
            float at = 34f;
            if (cost > 0)
            {
                card.IconText("cash_coins", string.Format(L("court_memorial_cost"), cost), 0f, at, ShellColors.Gold, 15f);
                at += 30f;
            }
            if (debated)
            {
                DrawDebate(card, at, memorial);
                at += 108f;
            }
            DrawDecider(card, at, state, memorial, proposer);
            if (!open) return;
            at += 74f;
            float wide = (card.W - 12f) / 3f;
            string[] decisions = { "approve", "reject", "shelve" };
            for (int i = 0; i < decisions.Length; i++)
            {
                string decision = decisions[i];
                card.Button(L("court_god_" + decision), i * (wide + 6f), at, wide, 32f, () =>
                {
                    if (CourtSystem.GodDecide(_empire, decision)) _redraw();
                }, i > 0);
            }
        });
    }

    // 廷议：赞成、中立、反对三块的环图，旁边各列哪几派
    private void DrawDebate(Pane card, float y, CourtMemorial memorial)
    {
        List<FixedFaction> known = CourtSystem.Factions(_empire).Where(faction => memorial.stances.ContainsKey(faction.GetID())).ToList();
        float Weight(FixedFaction faction) => memorial.weights.TryGetValue(faction.GetID(), out float weight) ? weight : 0f;
        var sides = new (int stance, string label, Color32 color)[]
        {
            (1, L("court_stance_support"), ShellColors.For), (0, L("court_stance_neutral"), ShellColors.Neutral), (-1, L("court_stance_oppose"), ShellColors.Against)
        };
        bool At(FixedFaction faction, int stance) => Math.Sign(memorial.stances[faction.GetID()]) == stance;
        if (known.Sum(Weight) > 0f)
            card.Pie(sides.Select(side => (known.Where(faction => At(faction, side.stance)).Sum(Weight), side.color, (Sprite)null)).ToList(), 0f, y, 22, 13);
        string support = memorial.support < 0f ? "—" : $"{memorial.support:0}%";
        card.Text(support, 0f, y + 36f, 100f, 28f, ShellColors.Text, 16f, TextAnchor.MiddleCenter);
        card.Hit(0f, y, 100f, 100f, null, string.Format(L("court_debate_label"), support.TrimEnd('%'), CourtSystem.DebateThreshold));
        for (int i = 0; i < sides.Length; i++)
        {
            var side = sides[i];
            float line = y + 4f + i * 32f, x = 112f;
            card.Fill(x, line + 4f, 4f, 22f, side.color);
            card.Text(side.label, x + 10f, line, 46f, 30f, ShellColors.Muted, 14f);
            x += 60f;
            foreach (FixedFaction faction in known.Where(faction => At(faction, side.stance)))
            {
                if (x + 28f > card.W) break;
                card.Picture(ShellArt.Emblem(faction, _realm), x, line + 1f, 28f, 28f);
                card.Hit(x, line + 1f, 28f, 28f, () => UIHelper.OpenFactionDetail(faction, _realm), faction.Name, $"{Weight(faction):0.#}");
                x += 31f;
            }
        }
    }

    // 批红者按人认(纯净地图下权臣、议程官多半没有实体)
    private void DrawDecider(Pane card, float y, CourtState state, CourtMemorial memorial, FixedFaction proposer)
    {
        (PersonView decider, string role) = CourtSystem.DeciderPerson(_empire);
        // 穿越政权的首领是执委会主席，不是皇帝
        string post = role != "emperor" ? L("court_decider_" + role)
            : TransmigrantSystem.Governs(_empire) ? L(DynastyNaming.RankKey(RegimeType.Transmigrant, 0, _realm))
            : L(decider.Alive && decider.Sex == ActorSex.Female ? "actor_emperor_G" : "actor_emperor_B");
        string strategy = string.IsNullOrEmpty(state.strategy) ? "" : L("court_strategy_" + state.strategy);
        if (role == "heir") strategy = post;
        string target = CourtSystem.FindFaction(_empire, state.strategy_target)?.Name;
        if (!string.IsNullOrEmpty(target)) strategy += $"({target})";
        // 权臣、太后代批时显示的是辅政者的权势(挟制进度)，不是皇帝的威权
        bool regency = role == "minister" && decider.Alive && CourtSystem.MinisterPerson(_empire).Id == decider.Id;
        string line = string.Format(L(regency ? "court_decider_line_minister" : "court_decider_line"), strategy,
            regency ? _empire.data.powerful_minister_progress : _empire.Legitimacy);
        Pane row = card.Person(0f, y, card.W, 68f, decider.Alive ? decider : default, decider.Alive ? decider.Name : LM.Get("label_none"), post, line, false, null, null, null,
            string.IsNullOrEmpty(state.strategy) ? null : L("court_strategy_desc_" + state.strategy), card.W - 82f - 66f);
        if (memorial is not { stage: 2 or 3 } || proposer == null || !Enum.TryParse(memorial.claim, out TemporaryFactionType issue)) return;
        float chance = CourtSystem.ApprovalChance(_empire, memorial, issue, proposer);
        row.Text($"{chance:P0}", row.W - 64f, 0f, 56f, 68f, chance >= 0.5f ? ShellColors.Green : ShellColors.Orange, 20f, TextAnchor.MiddleRight);
        row.Hit(row.W - 64f, 0f, 60f, 68f, null, string.Format(L("court_assent_estimate"), Mathf.RoundToInt(chance * 100f)));
    }

    // ───────── 东宫 ─────────
    // 太子、三位属官，监国的写在卡片右上角；点了看人
    private void AddEasternPalace(PageBits.Stack side)
    {
        PersonView crown = EasternPalace.Crown(_empire);
        List<(string post, PersonView person)> staff = crown.Alive ? EasternPalace.Staff(_empire) : null;
        if (staff == null || staff.Count == 0) return;
        bool regent = EasternPalace.Regent(_empire).Alive;
        side.Add(56f + (staff.Count + 1) * 30f, (pane, y, width, height) =>
        {
            Pane card = pane.Card(0f, y, width, height, LM.Get("east_palace_card"), "phoenix", regent ? L("court_decider_heir") : null, regent);
            pane.Hit(0f, y, width, 40f, null, LM.Get("east_palace_card"), LM.Get("east_palace_desc"));
            card.Line(0f, 0f, card.W, "crown", RoyalStyle.HeirOf(crown.Identity), crown.Name, ShellColors.Gold, null, () => ShellPeople.Open(crown));
            for (int i = 0; i < staff.Count; i++)
            {
                PersonView who = staff[i].person;
                card.Line(0f, (i + 1) * 30f, card.W, "calligraphy", EasternPalace.PostName(staff[i].post), who.Name, null,
                    FactionPeople.FactionOf(who, _empire)?.Name, () => ShellPeople.Open(who));
            }
        });
    }

    // ───────── 清议 ─────────
    // 士林舆论、待定夺的丁忧死谏、起居注、致仕老臣与守制官员
    private void AddQingyi(PageBits.Stack side, CourtState state)
    {
        if (!QingyiSystem.Applies(_empire)) return;
        var lines = new List<(string icon, string text, Color32 color, string tip)>();
        List<CourtDiaryEntry> diary = state.diary?.Where(entry => entry != null && !entry.struck).ToList() ?? new List<CourtDiaryEntry>();
        if (diary.Count > 0)
        {
            int faults = QingyiSystem.Faults(_empire);
            lines.Add(("open_book", string.Format(L("court_diary_line"), faults), faults >= 4 ? ShellColors.Red : ShellColors.Text,
                string.Join("\n", diary.Take(8).Select(entry => entry.text)) + "\n\n" + L("court_diary_hint")));
        }
        double now = World.world?.getCurWorldTime() ?? 0d;
        if (state.chill_until > 0d && now < state.chill_until) lines.Add(("axe", L("court_chill_line"), ShellColors.Red, null));
        if (state.mizhe) lines.Add(("envoy", L("court_mizhe_line"), ShellColors.Gold, null));
        List<CourtRetiree> retirees = state.retirees?.Where(retiree => retiree != null && PersonView.Of(retiree.actor, retiree.kin).Alive).ToList();
        if (retirees is { Count: > 0 })
            lines.Add(("houses", string.Format(L("court_retiree_line"), retirees.Count), ShellColors.Text, string.Join("\n", retirees.Take(10).Select(retiree =>
                string.Format(L("court_retiree_item"), retiree.name, retiree.office, CourtSystem.FindFaction(_empire, retiree.faction)?.Name ?? "—")))));
        if (state.mourners is { Count: > 0 })
        {
            string names = string.Join(LM.Get("list_separator"), state.mourners.Where(mourner => mourner != null).Take(6).Select(mourner =>
                string.Format(L("court_mourner_item"), mourner.name, Mathf.Max(0, Mathf.CeilToInt((float)((mourner.until - now) / 5d))))));
            lines.Add(("temple", string.Format(L("court_mourners"), names), ShellColors.Text, null));
        }
        CourtAffair affair = state.affair;
        string story = affair == null ? null : QingyiSystem.Describe(_empire, affair);
        // 量折行的宽：右栏卡片里能写字的宽，留出滚动条
        float storyHeight = story == null ? 0f : ShellText.HeightOf(story, 998f - BoardWidth - 8f - 2f * Pane.CardPadX - 14f);
        side.Add(56f + 32f + lines.Count * 30f + (affair == null ? 0f : storyHeight + 26f + 38f), (pane, y, width, height) =>
        {
            float value = QingyiSystem.Get(_empire);
            Pane card = pane.Card(0f, y, width, height, L("court_qingyi_name"), "calligraphy", L(QingyiSystem.LevelKey(value)), affair != null);
            pane.Hit(0f, y, width, 40f, null, L("court_qingyi_name"), L("court_qingyi_desc"));
            card.Bar(0f, 8f, card.W - 44f, 10f, (value / 100f, value >= 70f ? ShellColors.For : value <= 30f ? ShellColors.Against : ShellColors.Gold));
            card.Text($"{value:0}", card.W - 40f, 0f, 40f, 26f, ShellColors.Text, 16f, TextAnchor.MiddleRight);
            float at = 32f;
            if (affair != null)
            {
                at += card.Paragraph(0f, at, card.W, story, ShellColors.Gold);
                int left = Mathf.Max(0, QingyiSystem.AffairMonths - Date.getMonthsSince(affair.since));
                card.Text(string.Format(L("court_affair_left"), left), 0f, at, card.W, 22f, ShellColors.Muted, 14f);
                at += 26f;
                string[] options = QingyiSystem.OptionsOf(affair) ?? new string[0];
                float wide = (card.W - 6f * Mathf.Max(0, options.Length - 1)) / Mathf.Max(1, options.Length);
                for (int i = 0; i < options.Length; i++)
                {
                    string option = options[i];
                    int cost = QingyiSystem.Cost(_empire, option);
                    card.Button(L("court_affair_o_" + option) + (cost > 0 ? $" {cost}" : ""), i * (wide + 6f), at, wide, 32f, () =>
                    {
                        if (QingyiSystem.Resolve(_empire, option, false) != null) _redraw();
                    }, i > 0, true, null, null, 14f);
                }
                at += 38f;
            }
            foreach ((string icon, string text, Color32 color, string tip) in lines)
            {
                card.IconText(icon, text, 0f, at, color, 14f, card.W - 34f);
                if (tip != null) card.Hit(0f, at, card.W, 28f, null, text, tip);
                at += 30f;
            }
        });
    }

    // ───────── 分裂进程 ─────────
    private void AddSchism(PageBits.Stack side)
    {
        if (!SchismSystem.Active(_empire)) return;
        int stage = SchismSystem.StageOf(_empire);
        List<Kingdom> members = SchismSystem.Members(_empire);
        string claimant = SchismSystem.ClaimantLabel(_empire), hint = SchismSystem.ResolveHint(_empire);
        bool rising = stage == SchismSystem.Rising;
        side.Add(56f + 30f + 42f + (claimant != null ? 30f : 0f) + (rising ? 30f : 0f) + (hint != null ? 30f : 0f), (pane, y, width, height) =>
        {
            Pane card = pane.Card(0f, y, width, height, LM.Get("schism_card_title"), "broken_chain",
                $"{SchismSystem.KindLabel(_empire)} · {SchismSystem.StageLabel(_empire)}", true);
            card.Line(0f, 0f, card.W, "calendar", LM.Get("schism_row_time"), SchismSystem.TimeLabel(_empire), ShellColors.Orange);
            float at = 30f;
            string key = stage == SchismSystem.Warning ? "schism_row_unstable" : rising ? "schism_row_watching" : "schism_row_breakaway";
            float x = card.IconText("banners", LM.Get(key), 0f, at + 5f, ShellColors.Text, 15f, 110f) + 10f;
            if (members.Count == 0) card.Text(LM.Get("label_none"), x, at, 100f, 38f, ShellColors.Muted);
            foreach (Kingdom member in members)
            {
                if (x + 44f > card.W) break;
                card.Flag(member, x, at + 3f, 44f, () => _open(EmpireWindow.Members));
                x += 50f;
            }
            at += 42f;
            if (claimant != null)
            {
                card.Line(0f, at, card.W, "crown", LM.Get("schism_row_claimant"), claimant);
                at += 30f;
            }
            if (rising)
            {
                float momentum = SchismSystem.Momentum(_empire, update: false);
                card.Line(0f, at, card.W, "heat_flag", LM.Get("schism_row_momentum"), string.Format(LM.Get("schism_momentum_value"), momentum.ToString("0.0#")),
                    momentum > 1f ? ShellColors.Red : momentum < 1f ? ShellColors.Green : ShellColors.Text);
                at += 30f;
            }
            if (hint != null) card.Line(0f, at, card.W, "seal", LM.Get("schism_row_resolve"), hint, ShellColors.Green, hint);
        });
    }
}
