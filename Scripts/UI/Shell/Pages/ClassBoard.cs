using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 民情页(参考稿 Tasks/ui-mockups/build_classes.py，用户 2026-12-21 认可)：左边"一国之台"——台高是势力、人数是人口、火是怨气、头顶的石板是压制(见 .Stage.cs)；
// 右边三卡：时代潮、在闹的事、联手或谁拦着。点一座台，右边换成这个阶级凭什么强、为什么怨、归附哪派。
// 帝国总览与独立王国的总览共用；帝国另把朝政弊病、草原形势放在右边第二签
public sealed partial class ClassBoard
{
    private const float Left = 674f;

    private readonly Action _redraw;
    // 右边看哪一签：动静、弊病；点了哪座台(null 没点)
    private bool _second;
    private SocialClass? _pick;

    public ClassBoard(Action redraw) => _redraw = redraw;

    private static string L(string key) => LM.Get(key);
    private static Sprite Face(SocialClass social) => ShellArt.Icon(IssueArt.Icon(social));

    private void Change(Action change)
    {
        change();
        _redraw();
    }

    // 独立王国的民情页
    public void Draw(RealmShell shell, Kingdom realm, (string text, bool on, UnityAction action)[] tabs)
    {
        Pane page = shell.OpenPage();
        if (realm.GetRegime() == null) realm.LoadRegime();
        List<FixedFaction> factions = realm.GetRegime()?.GetPlayerFactions()?.Where(faction => faction != null).ToList() ?? new List<FixedFaction>();
        float top = RealmShell.Head(page, tabs, ("people", UIHelper.ShortCount(realm.getPopulationPeople()), ShellColors.Text, L("kov_kpi_population")));
        Draw(page, top, For(InstitutionRealm.Of(realm), realm, factions));
    }

    // second：右边第二签的名字与内容(帝国的朝政弊病、草原形势)，没有的不出签
    internal void Draw(Pane page, float top, Empire empire, List<FixedFaction> factions, string second = null, PageBits.Stack more = null) =>
        Draw(page, top, For(InstitutionRealm.Of(empire), empire.CoreKingdom, factions), second, more);

    internal void Draw(Pane page, float top, Model model, string second = null, PageBits.Stack more = null)
    {
        if (model.Of(_pick) == null) _pick = null;
        float y = page.Kpis(top, Figures(model)), height = page.H - y - 22f;
        if (model.Blocks.Count == 0) page.Card(0f, y, Left, height, L("class_board_title"), "people").Empty("people", L("faction_group_empty"));
        else DrawStage(page.TagCard(0f, y, Left, height, L("class_board_title"), "people"), model);
        float x = Left + Gap, width = page.W - x;
        bool other = more != null && more.Count > 0;
        if (!other) _second = false;
        Block pick = model.Of(_pick);
        if (other || pick != null)
        {
            var chips = new List<(string text, bool on, UnityAction action)>
            {
                (L("class_side_events"), pick == null && !_second, () => Change(() => { _pick = null; _second = false; }))
            };
            if (other) chips.Add((second, pick == null && _second, () => Change(() => { _pick = null; _second = true; })));
            if (pick != null) chips.Add((pick.Name, true, null));
            page.Chips(x, y, chips.ToArray());
            y += 36f;
            height -= 36f;
        }
        PageBits.Stack side = pick == null && _second ? more : new PageBits.Stack();
        if (pick != null) Detail(side, pick, model);
        else if (!_second) Events(side, model);
        side.Draw(page, x, y, width, height, pick != null ? "class_pick" : _second ? "empire_people_side" : "class_side", false);
        page.Hint(L("class_board_hint"));
    }

    // ───────── 页首四个数 ─────────
    private Kpi[] Figures(Model model)
    {
        Block ruler = model.Ruler, angry = model.Angriest;
        UnityAction Look(Block block) => block == null ? null : () => Change(() => _pick = block.Class);
        Block free = model.Blocks.Where(block => block.Free).OrderByDescending(block => block.Power).FirstOrDefault();
        // 单个都压得住，联起手来压不住的也算压不住了
        bool banded = model.Coalition.Count > 1 && model.Odds >= ClassRules.Config.rebel_ratio;
        if (banded) free = model.Of(model.Coalition[0]);
        string held = free != null ? "class_press_broken" : angry != null ? "class_press_hold" : "class_calm";
        string why = free != null ? string.Format(L(banded ? "class_press_banded" : "class_press_free"), free.Name) : angry == null ? null
            : string.Format(L(angry.Power < ClassRules.Config.lead_power ? "class_press_weak" : angry.Leads ? "class_press_wait" : "class_press_heavy"), angry.Name);
        return new[]
        {
            K(ruler == null ? ShellArt.Icon("crown") : Face(ruler.Class), L("class_kpi_ruler"), ruler?.Name ?? L("label_none"), ShellColors.Gold,
                ruler == null ? null : string.Format(L(ruler.Regard >= 0.1f ? "class_note_voice" : "class_note_power"), Percent(ruler.Power)), true, L("class_kpi_ruler_tip"), Look(ruler)),
            K(angry == null ? ShellArt.Icon("fire") : Face(angry.Class), L("class_kpi_angry"), angry?.Name ?? L("label_none"), angry == null ? ShellColors.Green : ShellColors.Red,
                angry?.Cause, false, angry?.LongCause, Look(angry)),
            K("broken_chain", L("class_kpi_press"), L(held), free != null ? ShellColors.Orange : ShellColors.Green, why, false, L("class_kpi_press_tip"), Look(free ?? angry)),
            K("cash_coins", L("class_kpi_loss"), model.Losses.Count == 0 ? L("label_none") : LossText(model.Losses[0].effect, model.Losses[0].value),
                model.Losses.Count == 0 ? ShellColors.Green : ShellColors.Red,
                OtherLosses(model), false,
                model.Losses.Count == 0 ? null : string.Join("\n", model.Losses.Select(loss => LossText(loss.effect, loss.value))))
        };
    }

    // 除了最大一项，别的也写上一两样，装不下就少写
    private static string OtherLosses(Model model)
    {
        List<string> parts = model.Losses.Skip(1).Take(2).Select(loss => LossText(loss.effect, loss.value)).ToList();
        while (parts.Count > 1 && Pane.TextWidth(string.Join(" · ", parts), 13f) > 160f) parts.RemoveAt(parts.Count - 1);
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static int Percent(float share) => Mathf.RoundToInt(share * 100f);

    // ───────── 右边：动静 ─────────
    private const float CardHead = 47f + Pane.CardPadY;

    private void Events(PageBits.Stack side, Model model)
    {
        const float row = 42f;
        List<Wave> waves = model.Waves.Take(3).ToList();
        side.Add(CardHead + (waves.Count == 0 ? 28f : waves.Count * row - 4f), (pane, y, width, height) =>
        {
            Pane card = pane.TagCard(0f, y, width, height, L("class_tide_title"), "water_wheel", (waves.Count == 0 ? null : L("class_tide_tag"), TagPlain));
            if (waves.Count == 0) card.Text(L("class_tide_none"), 0f, 0f, card.W, 24f, ShellColors.Muted, 14f);
            for (int i = 0; i < waves.Count; i++) DrawWave(card.Cell(0f, i * row, card.W, row - 4f), waves[i]);
        });
        // 底下还有第三张卡时少列一起，三张卡正好一屏；没列的进标题的悬停
        bool third = model.Coalition.Count > 1 || model.Standoff != null;
        List<Trouble> troubles = model.Troubles.Take(third ? 5 : 8).ToList();
        side.Add(CardHead + (troubles.Count == 0 ? 28f : BlockHeight(troubles.Count)), (pane, y, width, height) =>
        {
            Pane card = pane.TagCard(0f, y, width, height, L("class_acts_title"), "heat_flag",
                (troubles.Count == 0 ? null : string.Format(L("class_acts_count"), model.Troubles.Count), troubles.Count >= 4 ? TagRed : TagOrange));
            if (troubles.Count == 0)
            {
                card.IconText("wheat", L("class_acts_none"), 0f, 0f, ShellColors.Green, 14f, card.W - 34f);
                return;
            }
            card.Block(0f, 0f, card.W, troubles.Select(TroubleRow).ToList());
            if (model.Troubles.Count > troubles.Count)
                pane.Hit(0f, y, width, 40f, null, L("class_acts_title"), string.Join("\n", model.Troubles.Select(trouble => TroubleName(trouble) + " · " + YearsText(trouble))));
        });
        if (model.Coalition.Count > 1) Alliance(side, model);
        else if (model.Standoff != null) Refusal(side, model);
    }

    private static readonly Dictionary<string, string> WaveIcons = new()
    {
        ["bondage"] = "chain", ["fief"] = "title", ["land"] = "wheat", ["office"] = "hu", ["trade"] = "market", ["firearms"] = "powder_barrel",
        ["industry"] = "factory", ["letters"] = "open_book", ["masses"] = "people", ["machines"] = "atom"
    };

    private static void DrawWave(Pane cell, Wave wave)
    {
        cell.Icon(WaveIcons.TryGetValue(wave.Id, out string icon) ? icon : "water_wheel", 6f, 5f);
        const float size = 24f;
        List<SocialClass> up = wave.Up.Take(2).ToList(), down = wave.Down.Take(2).ToList();
        float right = (up.Count > 0 ? 16f + up.Count * size : 0f) + (down.Count > 0 ? 20f + down.Count * size : 0f) + 6f, room = cell.W - 42f - right - 6f;
        cell.Text(L("class_tide_" + wave.Id), 42f, 3f, room, 20f, ShellColors.Text, 14f);
        cell.Bar(42f, 26f, Mathf.Min(room, 96f), 7f, (wave.At, ShellColors.Hex(0x4F8F9A)));
        float at = cell.W - right;
        void Side(List<SocialClass> classes, string mark, Color32 tone)
        {
            if (classes.Count == 0) return;
            cell.Text(mark, at, 0f, 16f, cell.H, tone, 14f);
            at += 16f;
            foreach (SocialClass social in classes)
            {
                cell.Picture(Face(social), at, (cell.H - size) / 2f, size, size);
                at += size;
            }
            at += 4f;
        }
        Side(up, "▲", ShellColors.Green);
        Side(down, "▼", ShellColors.Red);
        var lines = new List<string> { string.Format(L("class_tide_at"), Percent(wave.At)) };
        void Name(string key, List<SocialClass> classes)
        {
            if (classes.Count > 0) lines.Add(L(key) + L("punct_colon") + ClassMovementSystem.Names(classes));
        }
        Name("class_tide_up", wave.Up);
        Name("class_tide_down", wave.Down);
        Name("class_tide_burden", wave.Burdened);
        cell.Hit(0f, 0f, cell.W, cell.H, null, L("class_tide_" + wave.Id), string.Join("\n", lines));
    }

    private static string TroubleName(Trouble trouble) => trouble.Class.ToTranslate() + " · " + L("class_act_" + trouble.Movement.act);

    private static string YearsText(Trouble trouble) => trouble.Years <= 0 ? L("class_act_new") : string.Format(L("class_act_years"), trouble.Years);

    private Row TroubleRow(Trouble trouble)
    {
        ClassMovement movement = trouble.Movement;
        (string answer, Color32 tone) = movement.blocked_by is { } blocker && movement.answer != ClassMovementSystem.Yield
            ? (string.Format(L("class_answer_blocked"), blocker.ToTranslate()), TagRed)
            : movement.answer switch
            {
                ClassMovementSystem.Yield => (L("class_answer_yield"), TagGreen),
                ClassMovementSystem.Buy => (L("class_answer_buy"), TagGreen),
                ClassMovementSystem.Guard => (L("class_answer_guard"), TagRed),
                _ => (L("class_answer_none"), TagPlain)
            };
        // 图标已经认得出是哪个阶级，英文字长就只写在闹什么
        string name = string.Format(L("class_act_row"), trouble.Class.ToTranslate(), L("class_act_" + movement.act));
        name = char.ToUpperInvariant(name[0]) + name.Substring(1);
        string years = YearsText(trouble);
        string tip = string.Join("\n", new[]
        {
            TroubleName(trouble), years + " · " + answer, trouble.Loss > 0f ? LossText(trouble.Effect, trouble.Loss) : null,
            movement.refused > 0 ? string.Format(L("class_act_refused"), movement.refused) : null
        }.Where(line => line != null));
        return R(Face(trouble.Class), name, null, null, tip, () => Change(() => _pick = trouble.Class)).WithNote(years).WithTag(answer, tone);
    }

    // 联手：带头的、入伙的，跟头上的压制比
    private void Alliance(PageBits.Stack side, Model model)
    {
        bool ready = model.Odds >= ClassRules.Config.rebel_ratio;
        SocialClass head = model.Coalition[0];
        string verdict = string.Format(L(ready ? "class_ally_ready_line" : "class_ally_wait_line"), head.ToTranslate());
        bool two = Pane.TextWidth(verdict, 14f) > 270f;
        side.Add(CardHead + 62f + (two ? 38f : 20f) + 4f, (pane, y, width, height) =>
        {
            Pane card = pane.TagCard(0f, y, width, height, L("class_ally_title"), "swords", (L(ready ? "class_ally_ready" : "class_ally_forming"), ready ? TagRed : TagOrange));
            float at = 0f;
            foreach (SocialClass social in model.Coalition.Take(5))
            {
                SocialClass member = social;
                string power = Percent(model.Of(social)?.Power ?? 0f) + "%";
                float wide = 26f + Pane.TextWidth(power, 13f) + 6f;
                card.Picture(Face(social), at, 2f, 24f, 24f);
                card.Text(power, at + 26f, 0f, wide - 26f, 28f, social == head ? ShellColors.Red : ShellColors.Text, 13f);
                card.Hit(at, 0f, wide, 28f, () => Change(() => _pick = member), social.ToTranslate(), L(social == head ? "class_ally_lead" : "class_ally_follow"));
                at += wide;
            }
            card.Tug(0f, 30f, card.W, model.Odds / (1f + model.Odds), ShellColors.Against, ShellColors.Hex(0x6B6A60), "swords", L("class_ally_tip"));
            card.Verdict(0f, 60f, card.W, verdict, ready);
        });
    }

    // 谁拦着：要的一方、不肯的一方，还有谁能拉来帮腔
    private void Refusal(PageBits.Stack side, Model model)
    {
        ClassMovementSystem.Standoff found = model.Standoff;
        string ask = L("class_ask_" + found.Ask);
        List<SocialClass> friends = found.Friends.Take(5).ToList();
        side.Add(CardHead + 88f, (pane, y, width, height) =>
        {
            Pane card = pane.TagCard(0f, y, width, height, L("class_block_title"), "sentencing", (ask, TagCyan), (L("class_block_fail"), TagRed));
            card.Picture(Face(found.Asker), 0f, 0f, 28f, 28f);
            card.Text(L("class_block_want"), 34f, 0f, 90f, 28f, ShellColors.Green, 14f);
            float at = card.W;
            foreach (SocialClass social in found.Against.Take(2))
            {
                at -= 28f;
                card.Picture(Face(social), at, 0f, 28f, 28f);
                at -= 2f;
            }
            card.Text(L("class_block_refuse"), at - 94f, 0f, 90f, 28f, ShellColors.Red, 14f, TextAnchor.MiddleRight);
            card.Tug(0f, 30f, card.W, found.Push / Mathf.Max(0.0001f, found.Push + found.Veto), ShellColors.For, ShellColors.Against, "sentencing",
                string.Format(L("class_block_line"), found.Blocker.ToTranslate(), ask) + "\n" + L("class_block_tip"));
            string text = L(friends.Count > 0 ? "class_block_friends" : "class_block_alone");
            float wide = Pane.TextWidth(text, 13f) + 6f;
            card.Text(text, 0f, 58f, wide, 28f, ShellColors.Muted, 13f);
            for (int i = 0; i < friends.Count; i++) card.Picture(Face(friends[i]), wide + 4f + i * 28f, 60f, 24f, 24f);
            if (friends.Count > 0) card.Hit(0f, 58f, card.W, 28f, null, text, ClassMovementSystem.Names(friends));
        });
    }

    // ───────── 右边：点开的那个阶级 ─────────
    private static readonly (string asset, string icon)[] Assets = { ("people", "people"), ("land", "farmland"), ("money", "cash_coins"), ("office", "hu"), ("arms", "helmet") };

    private void Detail(PageBits.Stack side, Block block, Model model)
    {
        const float row = 27f;
        // 凭什么强：五样家底各占全国几成，时势往哪边推
        float drift = block.Pull - block.Sway;
        string way = drift > 0.03f ? "class_sway_up" : drift < -0.03f ? "class_sway_down" : "class_sway_flat";
        side.Add(CardHead + Assets.Length * row, (pane, y, width, height) =>
        {
            Pane card = pane.TagCard(0f, y, width, height, L("class_pick_strong"), IssueArt.Icon(block.Class),
                (L(way), way == "class_sway_up" ? TagGreen : way == "class_sway_down" ? TagRed : TagPlain),
                (string.Format(L("class_power_value"), Percent(block.Power)), block.Ruling ? TagGold : TagPlain));
            pane.Hit(0f, y, width, 40f, null, L(way), L("class_sway_tip"));
            for (int i = 0; i < Assets.Length; i++)
            {
                block.Estates.TryGetValue(Assets[i].asset, out float share);
                card.Meter(0f, i * row, card.W, Assets[i].icon, L("class_estate_" + Assets[i].asset), share, ClassMap.Tone(block.Class), Percent(share) + "%", 60f, 44f, L("class_estate_tip"));
            }
        });
        // 为什么怨：缘由、组织起来几成、谁压着、带不带得了头
        bool calm = block.Anger < ClassMap.Restless;
        string cause = calm || string.IsNullOrEmpty(block.LongCause) ? null : block.LongCause;
        float said = cause == null ? 0f : Pane.TextWidth(cause, 14f) > 270f ? 42f : 24f;
        side.Add(CardHead + 2f * row + BlockHeight(1) + 4f + said, (pane, y, width, height) =>
        {
            Pane card = pane.TagCard(0f, y, width, height, L("class_pick_angry"), "fire",
                (L(block.Leads ? "class_lead_yes" : block.Power < ClassRules.Config.lead_power ? "class_lead_weak" : "class_lead_no"), block.Free ? TagRed : block.Leads ? TagOrange : TagPlain));
            pane.Hit(0f, y, width, 40f, null, L("class_lead"), L("class_lead_tip"));
            float at = said;
            if (cause != null) card.Verdict(0f, 0f, card.W, cause);
            card.Meter(0f, at, card.W, "heat_flag", L("class_anger"), block.Anger / 100f, PageBits.WorryBar(block.Anger), $"{block.Anger:0}", 76f, 36f);
            card.Meter(0f, at + row, card.W, "banners", L("class_mobilised"), block.Mobilised / 100f, ShellColors.Hex(0xC07038), $"{block.Mobilised:0}", 76f, 36f, L("class_mobilised_tip"));
            card.Block(0f, at + 2f * row + 4f, card.W, new[]
            {
                R("chain", L("class_held"), block.Pressers.Count == 0 ? L("label_none") : ClassMovementSystem.Names(block.Pressers), ShellColors.Text,
                    block.Pressers.Count == 0 ? L("class_held_tip") : ClassMovementSystem.Names(block.Pressers) + "\n" + L("class_held_tip"))
            });
        });
        // 归附哪派
        List<(FixedFaction faction, float support)> sides = block.Sides.Take(3).ToList();
        float label = sides.Count == 0 ? 60f : Mathf.Clamp(sides.Max(item => Pane.TextWidth(item.faction.Name, 15f)) + 2f, 60f, 140f);
        side.Add(CardHead + Mathf.Max(1, sides.Count) * 32f, (pane, y, width, height) =>
        {
            Pane card = pane.TagCard(0f, y, width, height, L("class_pick_side"), "party_affairs");
            if (sides.Count == 0) card.Text(L("class_side_none"), 0f, 0f, card.W, 28f, ShellColors.Muted, 14f);
            for (int i = 0; i < sides.Count; i++)
            {
                (FixedFaction faction, float support) = sides[i];
                card.Meter(0f, i * 32f, card.W, ShellArt.Emblem(faction, model.Seat), faction.Name, support / 100f, support >= 50f ? ShellColors.For : ShellColors.Neutral, $"{support:0}%", label, 44f,
                    "", () => UIHelper.OpenFactionDetail(faction, model.Seat));
            }
        });
    }
}
