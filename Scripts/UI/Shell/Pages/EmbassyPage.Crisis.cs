using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 近代外交的危机一页：两国从两头的台阶往上逼，抗议、通牒、动员、对峙，再上去就是战火；当中的环是留给对方表态的时间
public sealed partial class EmbassyPage
{
    private int _crisisTab, _crisis = -1;

    private static readonly string[] StageIcons = { "edict", "seal", "helmet", "tank", "fire" };

    private static string CrisisIcon(int kind) => kind switch
    {
        CrisisSystem.Territory => "city", CrisisSystem.Proxy => "flag", CrisisSystem.Nuclear => "atom", CrisisSystem.Border => "title", _ => "tank"
    };

    private static string CrisisName(CrisisData crisis) =>
        crisis.kind == CrisisSystem.Territory && !string.IsNullOrEmpty(crisis.stake) ? F("embassy_crisis_of", crisis.stake) : F("embassy_crisis_of", CrisisSystem.KindName(crisis.kind));

    private static Color32 StageColor(int stage) => stage >= CrisisSystem.Standoff ? ShellColors.Red : stage >= CrisisSystem.Mobilise ? ShellColors.Orange : stage >= CrisisSystem.Ultimatum ? ShellColors.Gold : ShellColors.Muted;

    public void DrawCrises(Pane page)
    {
        List<CrisisData> active = CrisisSystem.Active.OrderByDescending(Ours).ThenByDescending(crisis => crisis.stage).ToList();
        List<CrisisData> list = _crisisTab == 0 ? active : CrisisSystem.Past.Take(16).ToList();
        CrisisData picked = list.FirstOrDefault(crisis => crisis.id == _crisis) ?? list.FirstOrDefault();
        int nuclear = WorldOrderSystem.Sovereigns().Count(empire => NuclearDoctrineSystem.IsNuclearPower(empire.CoreKingdom));
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
            {
                (L("crisis_outcome_0"), _crisisTab == 0, Do(() => _crisisTab = 0)), (L("claim_tab_3"), _crisisTab == 1, Do(() => _crisisTab = 1))
            },
            ("fire", active.Count.ToString(), active.Count > 0 ? ShellColors.Red : ShellColors.Muted, L("embassy_kpi_crises")),
            ("atom", nuclear.ToString(), ShellColors.Text, L("condition_nuclear_states")));

        // 本国有份的，本国在左
        bool first = picked == null || picked.b != _empire.id;
        Empire left = picked == null ? null : Alive(first ? picked.a : picked.b), right = picked == null ? null : Alive(first ? picked.b : picked.a);
        SceneCanvas canvas = ModernScenes.Brink(Stage, page.H - top, picked?.stage ?? -1);
        int leftStep = 0, rightStep = 0;
        if (picked != null)
        {
            // 轮到表态的一方还在下一阶
            int stage = Mathf.Clamp(picked.stage, 0, 4);
            bool leftMoves = picked.outcome == CrisisSystem.Open && (picked.turn == 0) == first, rightMoves = picked.outcome == CrisisSystem.Open && !leftMoves;
            leftStep = Mathf.Max(0, stage - (leftMoves ? 1 : 0));
            rightStep = Mathf.Max(0, stage - (rightMoves ? 1 : 0));
            ModernScenes.StandOn(canvas, leftStep, false);
            ModernScenes.StandOn(canvas, rightStep, true);
        }
        Pane scene = canvas.Place(page, 0f, top, Stage, page.H - top);
        DrawStairs(scene, picked, left, right, leftStep, rightStep);

        float width = page.W - Side;
        const float tall = 396f;
        if (picked == null) page.Card(Side, top, width, tall).Empty("bamboo", L("embassy_no_crisis"));
        else DrawCrisis(page, Side, top, width, tall, picked, first, left, right);
        DrawCrisisList(page, Side, top + tall + Gap, width, page.H - top - tall - Gap, list, picked);
    }

    private bool Ours(CrisisData crisis) => crisis.a == _empire.id || crisis.b == _empire.id;

    private void DrawStairs(Pane scene, CrisisData crisis, Empire left, Empire right, int leftStep, int rightStep)
    {
        for (int step = 0; step < 5; step++)
            for (int side = 0; side < 2; side++)
            {
                int at = side == 0 ? leftStep : rightStep;
                bool reached = crisis != null && step <= at, here = crisis != null && step == at;
                float wide = ModernScenes.StairWide * 2f, x = ModernScenes.StairX(step) * 2f, y = ModernScenes.StairY(step) * 2f;
                if (side == 1) x = scene.W - x - wide - 2f;
                scene.Icon(StageIcons[step], x + wide / 2f - 13f, y + 12f, 28f, !reached);
                if (step < 4)
                    scene.Text(CrisisSystem.StageName(step), x - 2f, y + 38f, wide + 4f, 20f, here ? ShellColors.Gold : reached ? ShellColors.Cream : ShellColors.Hex(0x3C3833), 14f, TextAnchor.MiddleCenter);
                scene.Hit(x, y, wide, 58f, null, CrisisSystem.StageName(step));
            }
        if (crisis == null)
        {
            scene.Text(L("embassy_no_crisis"), 0f, scene.H - 60f, scene.W, 30f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        bool open = crisis.outcome == CrisisSystem.Open;
        long mover = crisis.turn == 0 ? crisis.a : crisis.b;
        for (int side = 0; side < 2; side++)
        {
            Empire empire = side == 0 ? left : right;
            int step = side == 0 ? leftStep : rightStep;
            float centre = (ModernScenes.StairX(step) + ModernScenes.StairWide / 2f) * 2f, y = ModernScenes.StairY(step) * 2f - 48f - 42f;
            if (side == 1) centre = scene.W - centre;
            bool turn = open && empire != null && empire.id == mover;
            Ensign(scene, empire, centre - 27f, y, 50f, turn ? L("embassy_their_turn") : null, turn ? SceneCanvas.Picked : ShellColors.Edge);
        }
        // 当中的环：还剩多少工夫
        int months = CrisisSystem.MonthsLeft(crisis);
        Pane dial = scene.Sub(scene.W / 2f - 41f, 206f, 82f, 110f, "Clock");
        float ring = dial.Ring(3f, 0f, 35, open ? months / (float)Mathf.Max(1, ModernRules.Config.crises.step_months) : 1f, null, open ? ShellColors.Red : ShellColors.Blank, 1f);
        dial.Icon(open ? "swords" : crisis.outcome == CrisisSystem.War ? "fire" : "bamboo", 3f + ring / 2f - 14f, ring / 2f - 14f);
        dial.Fill(0f, ring + 3f, 82f, 26f, ShellColors.Edge);
        dial.Text(open ? Months(months) : PageBits.Ago(crisis.ended), 0f, ring + 3f, 82f, 26f, ShellColors.Cream, 15f, TextAnchor.MiddleCenter);
        if (open) dial.Hit(0f, 0f, 82f, 108f, null, Months(months), F("embassy_clock_tip", CrisisSystem.StageName(crisis.stage + 1)));

        // 所争的、调停的、热线
        Pane band = Band(scene, scene.H - 66f, 54f);
        string stake = crisis.kind == CrisisSystem.Territory && !string.IsNullOrEmpty(crisis.stake) ? crisis.stake : CrisisSystem.KindName(crisis.kind);
        band.Icon(CrisisIcon(crisis.kind), 12f, 13f);
        band.Text(stake, 46f, 13f, 190f, 28f, ShellColors.Gold);
        band.Hit(8f, 8f, 228f, 38f, null, CrisisName(crisis), CrisisSystem.KindName(crisis.kind));
        Empire helper = crisis.mediator >= 0 ? Alive(crisis.mediator) : null;
        band.Icon("envoy", 262f, 13f, 28f, helper == null);
        band.Text(L("embassy_mediation"), 296f, 13f, 66f, 28f, helper == null ? ShellColors.Muted : ShellColors.Cyan);
        if (helper != null) Ensign(band, helper, 364f, 10f, 44f, L("embassy_mediation"));
        bool hotline = CrisisSystem.Hotline(left, right);
        band.Icon("phone", 452f, 13f, 28f, !hotline);
        band.Text(L("embassy_hotline"), 486f, 13f, 80f, 28f, hotline ? ShellColors.Green : ShellColors.Muted);
        band.Fill(band.W - 26f, 23f, 8f, 8f, hotline ? ShellColors.Green : ShellColors.Blank);
        band.Hit(448f, 8f, band.W - 456f, 38f, null, L("embassy_hotline"), L("embassy_hotline_tip"));
    }

    private void DrawCrisis(Pane page, float x, float y, float width, float tall, CrisisData crisis, bool first, Empire left, Empire right)
    {
        bool open = crisis.outcome == CrisisSystem.Open;
        Pane card = page.Card(x, y, width, tall, CrisisName(crisis), "fire", open ? CrisisSystem.StageName(crisis.stage) : CrisisSystem.OutcomeName(crisis, _empire), true);
        Ensign(card, left, 2f, 4f, 66f);
        Ensign(card, right, card.W - 72f, 4f, 66f);
        card.Icon("swords", card.W / 2f - 14f, 14f);
        card.Text(left?.CoreKingdom.GetKingdomName() ?? (first ? crisis.name_a : crisis.name_b), 0f, 58f, card.W / 2f - 6f, 22f, ShellColors.Gold, 14f);
        card.Text(right?.CoreKingdom.GetKingdomName() ?? (first ? crisis.name_b : crisis.name_a), card.W / 2f + 6f, 58f, card.W / 2f - 6f, 22f, ShellColors.Gold, 14f, TextAnchor.MiddleRight);
        if (!open || left == null || right == null)
        {
            float row = 92f;
            card.Line(0f, row, card.W, CrisisIcon(crisis.kind), CrisisSystem.KindName(crisis.kind), crisis.stake, ShellColors.Text);
            card.Line(0f, row + 32f, card.W, StageIcons[Mathf.Clamp(crisis.stage, 0, 4)], L("embassy_reached"), CrisisSystem.StageName(crisis.stage), StageColor(crisis.stage));
            card.Line(0f, row + 64f, card.W, "compass", L("embassy_outcome"), CrisisSystem.OutcomeName(crisis, _empire), ShellColors.Gold);
            card.Line(0f, row + 96f, card.W, "calendar", L("embassy_ended"), PageBits.Ago(crisis.ended), ShellColors.Muted);
            return;
        }
        float at = 86f;
        DiplomacyLedger.Strength one = DiplomacyLedger.StrengthOf(left.CoreKingdom, false), two = DiplomacyLedger.StrengthOf(right.CoreKingdom, false);
        void Row(string icon, string a, float shareA, string b, float shareB, string title, string tip = null)
        {
            WarMap.Versus(card, 0f, at, card.W, icon, a, shareA, b, shareB, Blue, Crimson, title, tip);
            at += 30f;
        }
        (float armyA, float armyB) = WarMap.Shares(one.army, two.army);
        Row("helmet", UIHelper.ShortCount((long)one.army), armyA, UIHelper.ShortCount((long)two.army), armyB, L("diplomacy_power_army"));
        List<Empire> alliesA = CrisisSystem.Allies(left), alliesB = CrisisSystem.Allies(right);
        (float sideA, float sideB) = WarMap.Shares(alliesA.Count, alliesB.Count);
        Row("banners", alliesA.Count.ToString(), sideA, alliesB.Count.ToString(), sideB, L("diplomacy_kpi_allies"),
            string.Join("\n", alliesA.Take(8).Select(NameOf)) + "\n—\n" + string.Join("\n", alliesB.Take(8).Select(NameOf)));
        float calmA = Calm(left), calmB = Calm(right);
        Row("people", Mathf.RoundToInt(calmA * 100f).ToString(), calmA, Mathf.RoundToInt(calmB * 100f).ToString(), calmB, L("condition_mood"));
        bool nukeA = NuclearDoctrineSystem.IsNuclearPower(left.CoreKingdom), nukeB = NuclearDoctrineSystem.IsNuclearPower(right.CoreKingdom);
        Row("atom", L(nukeA ? "condition_nuclear_yes" : "condition_nuclear_no"), nukeA ? 1f : 0f, L(nukeB ? "condition_nuclear_yes" : "condition_nuclear_no"), nukeB ? 1f : 0f, L("condition_nuclear"));
        card.Fill(0f, at + 2f, card.W, 2f, ShellColors.Rule);
        at += 8f;
        float yield = CrisisSystem.YieldChance(crisis, !first);
        card.Text(L("embassy_yield_odds"), 2f, at, 160f, 24f, ShellColors.Muted, 15f);
        card.Text(Pct(yield), card.W - 82f, at, 80f, 24f, yield >= 0.5f ? ShellColors.Green : ShellColors.Orange, 16f, TextAnchor.MiddleRight);
        card.Bar(0f, at + 26f, card.W, 12f, (yield, yield >= 0.5f ? ShellColors.For : ShellColors.Orange));
        float half = (card.W - Gap) / 2f, foot = card.H - 82f;
        string outsider = Ours(crisis) ? null : "crisis_reason_outsider";
        Deed(card, 0f, foot, half, 38f, StageIcons[Mathf.Min(4, crisis.stage + 1)], CrisisSystem.StageName(crisis.stage + 1), L("embassy_hold_tip"), outsider ?? CrisisSystem.CanAct(crisis, _empire),
            () => CrisisSystem.Hold(crisis, _empire), false);
        Deed(card, half + Gap, foot, half, 38f, "whiteflag", L("embassy_yield"), L("embassy_yield_tip"), outsider, () => CrisisSystem.Yield(crisis, _empire));
        Deed(card, 0f, foot + 44f, half, 38f, "envoy", L("embassy_mediate"), CrisisSystem.Mediator(crisis) is { } helper ? NameOf(helper) : null, CrisisSystem.CanMediate(crisis), () => CrisisSystem.Mediate(crisis));
        Empire rival = left == _empire ? right : left;
        Deed(card, half + Gap, foot + 44f, half, 38f, "phone", L("condition_summit"), L("condition_summit_tip"), outsider ?? WorldOrderSystem.CanSummit(_empire, rival), () => WorldOrderSystem.Summit(_empire, rival));
    }

    // 民情：越高越稳
    private static float Calm(Empire empire) =>
        1f - Mathf.Clamp01((empire.data.constitutional_economy?.revolution_tension ?? 0f) / Mathf.Max(1f, RevolutionSystem.RipeAt));

    private void DrawCrisisList(Pane page, float x, float y, float width, float height, List<CrisisData> list, CrisisData picked)
    {
        Pane card = page.Card(x, y, width, height, L(_crisisTab == 0 ? "embassy_crises" : "claim_tab_3"), "compass", list.Count.ToString());
        float foot = _crisisTab == 0 && _other != null ? 44f : 0f, step = 68f;
        Pane rows = card.Scroll(0f, 0f, card.W + 6f, card.H - foot, list.Count * step, "embassy_crises_" + _crisisTab);
        for (int i = 0; i < list.Count; i++)
        {
            CrisisData crisis = list[i];
            bool on = crisis == picked;
            Pane row = rows.Cell(0f, i * step, rows.W, step - 6f, on);
            if (Alive(crisis.a) is { } a) row.Flag(a.CoreKingdom, 10f, 16f, 42f);
            if (Alive(crisis.b) is { } b) row.Flag(b.CoreKingdom, row.W - 52f, 16f, 42f);
            row.Icon(CrisisIcon(crisis.kind), 62f, 6f);
            row.Text(CrisisName(crisis), 94f, 6f, row.W - 152f, 28f, on ? ShellColors.Gold : ShellColors.Text, 15f);
            float wide = (row.W - 122f) / 5f;
            for (int k = 0; k < 5; k++) row.Fill(62f + k * wide, 40f, wide - 4f, 10f, k <= crisis.stage ? StageColor(crisis.stage) : ShellColors.Blank);
            row.Hit(0f, 0f, row.W, step - 6f, Do(() => _crisis = crisis.id), CrisisName(crisis), crisis.name_a + " — " + crisis.name_b + "\n" +
                (crisis.outcome == CrisisSystem.Open ? CrisisSystem.StageName(crisis.stage) : CrisisSystem.OutcomeName(crisis, _empire)));
        }
        if (foot > 0f)
            Deed(card, 0f, card.H - 38f, card.W, 38f, "fire", F("embassy_challenge_to", _other.CoreKingdom.GetKingdomName()), L("embassy_challenge_tip"), CrisisSystem.CanBegin(_empire, _other),
                () => CrisisSystem.Begin(_empire, _other));
    }
}
