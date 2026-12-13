using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 总览的「天下大势」(周制，见 ZhouEraSystem)：左边列国(国力、爵位、与王室的关系，立霸、赐胙)，
// 右边时代与霸主(召集会盟、推进时代)、四夷(号召攘夷)、列国纪事
public sealed partial class EmpireSummaryPage
{
    private void DrawZhouTab(Pane page, float top)
    {
        ZhouEraState state = ZhouEraSystem.State(_empire);
        const float left = 660f;
        List<Kingdom> vassals = ZhouEraSystem.Vassals(_empire).OrderByDescending(ZhouEraSystem.Power).ToList();
        DrawStates(page.Card(0f, top, left, page.H - top, LM.Get("zhou_kpi_vassals"), "banners", vassals.Count.ToString()), state, vassals);
        var side = new PageBits.Stack();
        AddEra(side, state, vassals.Count);
        AddBarbarians(side, state);
        side.Add(200f, (pane, y, width, tall) => pane.Card(0f, y, width, tall, LM.Get("zhou_log_title"), "tablet")
            .Log(state.log.Take(16).Select(entry => (PageBits.Ago(entry.time), entry.text)), LM.Get("zhou_log_none"), "empire_zhou_log"));
        side.Draw(page, left + 8f, top, page.W - left - 8f, page.H - top, "empire_zhou_side");
    }

    private void DrawStates(Pane card, ZhouEraState state, List<Kingdom> vassals)
    {
        if (vassals.Count == 0)
        {
            card.Empty("banners", LM.Get("faction_group_empty"));
            return;
        }
        int strongest = Mathf.Max(1, vassals.Max(ZhouEraSystem.Power));
        const float tall = 62f;
        Pane rows = card.Scroll(0f, 0f, card.W, card.H, vassals.Count * (tall + 5f), "empire_zhou_states");
        for (int i = 0; i < vassals.Count; i++)
        {
            Kingdom vassal = vassals[i];
            Pane row = rows.Cell(0f, i * (tall + 5f), rows.W, tall, state.hegemon_id == vassal.id);
            row.Hit(0f, 0f, row.W, tall, () => KingdomOverviewWindow.Open(vassal));
            row.Flag(vassal, 9f, 10f, 58f);
            row.Text(vassal.GetKingdomName(), 78f, 6f, 110f, 24f);
            row.Text(ZhouRank(vassal), 78f, 32f, 110f, 22f, ShellColors.Orange, 14f);
            row.Icon("crown", 192f, 4f, 26f);
            row.Bar(222f, 13f, 130f, 10f, (ZhouEraSystem.Power(vassal) / (float)strongest, ShellColors.Gold));
            row.Text(string.Format(LM.Get("zhou_size"), vassal.cities.Count, vassal.countTotalWarriors()), 362f, 4f, 116f, 26f, ShellColors.Muted, 14f);
            row.Text(ZhouRelation(state, vassal), 192f, 32f, 286f, 24f, ShellColors.Text, 14f);
            float at = row.W - 8f;
            if (state.era == ZhouEraSystem.Spring && state.hegemon_id != vassal.id)
            {
                at -= 64f;
                row.Button(LM.Get("zhou_god_make_hegemon"), at, 16f, 62f, 30f, () =>
                {
                    ZhouEraSystem.HoldConference(_empire, state, vassal);
                    _redraw();
                }, true, true, null, null, 15f);
            }
            if (!ZhouEraSystem.CanGrantZuo(_empire, vassal)) continue;
            at -= 64f;
            row.Button(LM.Get("zhou_god_bestow"), at, 16f, 62f, 30f, () =>
            {
                ZhouEraSystem.GrantZuo(_empire, vassal);
                _redraw();
            }, false, true, LM.Get("zhou_god_bestow"), string.Format(LM.Get("zhou_zuo_hint"), MoneyDisplay.Format(ZhouEraSystem.ZuoCost(_empire))), 15f);
        }
    }

    private void AddEra(PageBits.Stack side, ZhouEraState state, int vassals)
    {
        // 东迁过的写"东迁后 N 年"
        string era = LM.Get("zhou_era_" + state.era);
        string header = state.eastward_at >= 0d && state.era >= ZhouEraSystem.Spring
            ? string.Format(LM.Get("zhou_header_eastward"), era, Date.getYearsSince(state.eastward_at))
            : string.Format(LM.Get("zhou_header"), era, state.era_since < 0d ? 0 : Date.getYearsSince(state.era_since));
        bool warring = state.era >= ZhouEraSystem.Warring;
        Kingdom leader = World.world.kingdoms.get(warring ? state.coalition_target : state.hegemon_id);
        var acts = new List<(string text, Action act)>();
        if (state.era == ZhouEraSystem.Spring) acts.Add((LM.Get("zhou_god_conference"), () => ZhouEraSystem.HoldConference(_empire, state, null)));
        if (state.era < ZhouEraSystem.Unified) acts.Add((LM.Get("zhou_god_advance_" + state.era), () => ZhouEraSystem.GodAdvance(_empire)));
        // 科技推时代：进入下一时代须先有的科技
        string gate = TechnologySystem.IsEnabled ? ZhouEraSystem.GateTech(state.era) : null;
        side.Add(56f + 122f + (gate != null ? 30f : 0f) + (acts.Count > 0 ? 38f : 0f), (pane, y, width, tall) =>
        {
            Pane card = pane.Card(0f, y, width, tall, LM.Get("zhou_title"), "ding", header, true);
            pane.Hit(0f, y, width, 40f, null, era, LM.Get("zhou_rule_" + state.era));
            float half = (card.W - 6f) / 2f;
            card.Stat(0f, 0f, half, 56f, "calendar", LM.Get("zhou_kpi_era"), era, ShellColors.Gold, LM.Get("zhou_rule_" + state.era));
            Pane chief = card.Cell(half + 6f, 0f, half, 56f);
            chief.Text(LM.Get(warring ? "zhou_kpi_coalition" : "zhou_kpi_hegemon"), 10f, 6f, half - 68f, 20f, ShellColors.Muted, 13f);
            chief.Text(leader == null ? "—" : leader.GetKingdomName(), 10f, 25f, half - 68f, 24f, warring ? ShellColors.Red : ShellColors.Text, 17f);
            if (PageBits.Alive(leader)) chief.Flag(leader, half - 56f, 11f, 48f, () => KingdomOverviewWindow.Open(leader));
            card.Stat(0f, 62f, half, 56f, "banners", LM.Get("zhou_kpi_vassals"), vassals.ToString());
            card.Stat(half + 6f, 62f, half, 56f, "sun", LM.Get("zhou_kpi_mandate"), _empire.Mandate.ToString(), PageBits.Worry(100f - _empire.Mandate));
            float at = 122f;
            if (gate != null)
            {
                bool ready = ZhouEraSystem.TechReady(_empire, state.era);
                string text = string.Format(LM.Get(ready ? "zhou_tech_gate_ready" : "zhou_tech_gate"), LM.Get("zhou_era_" + (state.era + 1)), TechnologySystem.GetTechName(gate));
                card.IconText("bulb", text, 0f, at, ready ? ShellColors.Green : ShellColors.Orange, 14f, card.W - 34f);
                at += 30f;
            }
            float wide = (card.W - 6f * Mathf.Max(0, acts.Count - 1)) / Mathf.Max(1, acts.Count);
            for (int i = 0; i < acts.Count; i++)
            {
                Action act = acts[i].act;
                card.Button(acts[i].text, i * (wide + 6f), at + 4f, wide, 32f, () =>
                {
                    act();
                    _redraw();
                }, i > 0);
            }
        });
    }

    // 四夷：正在侵犯诸侯的夷狄可号召攘夷、共援被犯之国；与天下接壤的可兴师讨之(几年一次)
    private void AddBarbarians(PageBits.Stack side, ZhouEraState state)
    {
        if (state.era > ZhouEraSystem.Spring) return;
        var targets = ZhouEraSystem.RepelTargets(_empire).Take(4).ToList();
        if (targets.Count == 0) return;
        side.Add(56f + targets.Count * 49f, (pane, y, width, tall) =>
        {
            Pane card = pane.Card(0f, y, width, tall, LM.Get("zhou_repel_header"), "swords");
            int cooldown = ZhouEraSystem.RepelCooldown(_empire);
            for (int i = 0; i < targets.Count; i++)
            {
                (Kingdom barbarian, Kingdom victim) = targets[i];
                Pane row = card.Cell(0f, i * 49f, card.W, 44f);
                row.Flag(barbarian, 7f, 8f, 40f, () => KingdomOverviewWindow.Open(barbarian));
                string what = victim != null ? string.Format(LM.Get("zhou_repel_invading"), barbarian.GetKingdomName(), victim.GetKingdomName())
                    : string.Format(LM.Get("zhou_repel_bordering"), barbarian.GetKingdomName());
                row.Text(what, 54f, 0f, row.W - 54f - 92f, 44f, victim != null ? ShellColors.Red : ShellColors.Text, 14f);
                bool wait = victim == null && cooldown > 0;
                row.Button(LM.Get(victim != null ? "zhou_god_repel" : "zhou_god_campaign"), row.W - 88f, 7f, 82f, 30f, () =>
                {
                    ZhouEraSystem.CallToRepel(_empire, barbarian);
                    _redraw();
                }, victim == null, !wait, wait ? string.Format(LM.Get("zhou_repel_cooldown"), cooldown) : null, null, 14f);
            }
        });
    }

    public static string ZhouRank(Kingdom kingdom)
    {
        var office = kingdom.GetOffice();
        return office == null ? "—" : LM.Get(DynastyNaming.RankKey(office.regimeType, office.officeType, kingdom));
    }

    // 与王室的关系：霸主、称王/僭越、变法、合纵、正在征伐谁
    private string ZhouRelation(ZhouEraState state, Kingdom vassal)
    {
        var tags = new List<string>();
        void Tag(string key, Color32 color, string name = null) =>
            tags.Add((name == null ? LM.Get(key) : string.Format(LM.Get(key), name)).ColorString(ShellColors.Tag(color)));
        if (state.hegemon_id == vassal.id) Tag("zhou_tag_hegemon", ShellColors.Gold);
        if (state.kings.Contains(vassal.id)) Tag(state.era == ZhouEraSystem.Spring ? "zhou_tag_usurper" : "zhou_tag_king", ShellColors.Red);
        if (ZhouEraSystem.HasZuo(state, vassal)) Tag("zhou_tag_zuo", ShellColors.Gold);
        if (state.reforms.Contains(vassal.id)) Tag("zhou_tag_reform", ShellColors.Green);
        if (state.coalition_target == vassal.id) Tag("zhou_tag_dominant", ShellColors.Red);
        else if (state.coalition.Contains(vassal.id)) Tag("zhou_tag_coalition", ShellColors.Cyan);
        else if (state.horizontal.Contains(vassal.id)) Tag("zhou_tag_horizontal", ShellColors.Text);
        if (state.era == ZhouEraSystem.Spring && state.defiant.Contains(vassal.id)) Tag("zhou_tag_defiant", ShellColors.Orange);
        if (ZhouEraSystem.MinistersRising(vassal)) Tag("zhou_tag_ministers", ShellColors.Muted);
        foreach (War war in Wars(vassal).Take(2))
        {
            Kingdom foe = war.isAttacker(vassal) ? war.main_defender : war.main_attacker;
            if (foe != null) Tag(ZhouEraSystem.IsBarbarian(_empire, foe) ? "zhou_tag_repel" : "zhou_tag_war", ShellColors.Red, foe.GetKingdomName());
        }
        if (tags.Count == 0) Tag(state.era >= ZhouEraSystem.Warring ? "zhou_tag_quiet" : "zhou_tag_loyal", ShellColors.Muted);
        return string.Join(" ", tags);
    }
}
