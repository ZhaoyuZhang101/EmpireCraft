using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 决议天平(帝国在「天平」页的一签，王国单独一页)：在办的、最近一回议的、成员国在办的；右边是眼下能议的事，
// 一格一件写读数(过一就算压得过)，挑中的列推力与阻力，点发起当场立项
public sealed class DecisionBoard
{
    private readonly Action _redraw;
    private string _picked;

    public DecisionBoard(Action redraw) => _redraw = redraw;

    public void Reset() => _picked = null;

    private static string KeyOf(DecisionSystem.Advice advice) => advice.id + "|" + advice.target;

    private static string NameOf(DecisionSystem.Advice advice) =>
        SchemePage.NameOf(advice.id) + (advice.targetName == null ? "" : " · " + advice.targetName);

    public void Draw(Pane page, float top, Kingdom realm)
    {
        float height = page.H - top;
        Empire empire = realm.GetEmpire();
        List<Kingdom> members = empire != null && !empire.isRekt() && empire.CoreKingdom == realm
            ? empire.kingdoms_list?.Where(member => member?.data != null && member != realm && !member.isRekt()).OrderBy(member => member.GetKingdomName()).ToList()
            : null;
        const float left = 420f;
        float running = members is { Count: > 0 } ? 222f : 300f;
        DrawCases(page, 0f, top, left, running, realm);
        float at = top + running + 8f, council = members is { Count: > 0 } ? 226f : height - running - 8f;
        DrawCouncil(page, 0f, at, left, council, DecisionSystem.LastCouncilOf(realm));
        if (members is { Count: > 0 }) DrawMembers(page, 0f, at + council + 8f, left, page.H - at - council - 8f, members);
        DrawOptions(page, left + 8f, top, page.W - left - 8f, height, realm);
    }

    private static string Weights(List<ScaleWeight> weights) => weights == null ? "" : string.Join("\n", weights.OrderByDescending(weight => weight.push)
        .ThenByDescending(weight => weight.factor).Select(weight => (weight.push ? "+ " : "- ") + LM.Get(weight.key) + " ×" + weight.factor.ToString("0.00")));

    private static void DrawCases(Pane page, float x, float y, float width, float height, Kingdom realm)
    {
        List<DecisionCase> cases = DecisionSystem.CasesOf(realm).OrderByDescending(item => item.progress / Mathf.Max(1f, item.effort)).ToList();
        Pane card = page.Card(x, y, width, height, LM.Get("decision_scale_running"), "edict", cases.Count.ToString());
        if (cases.Count == 0)
        {
            card.Empty("edict", LM.Get("decision_scale_running_none"));
            return;
        }
        const float step = 56f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, cases.Count * step, "decision_cases");
        for (int i = 0; i < cases.Count; i++)
        {
            DecisionCase item = cases[i];
            float share = item.progress / Mathf.Max(1f, item.effort);
            PersonView who = PersonView.Of(item.initiator, -1L);
            Pane row = list.Cell(0f, i * step, list.W, step - 6f);
            row.Avatar(who, 5f, 4f, 42f);
            row.Picture(SchemePage.IconOf(item.def), 54f, 8f, 32f, 32f);
            row.Text(SchemePage.NameOf(item.def), 94f, 3f, row.W - 150f, 24f);
            row.Bar(94f, 32f, row.W - 154f, 10f, (share, ShellColors.For));
            row.Text(Mathf.RoundToInt(share * 100f) + "%", row.W - 54f, 0f, 48f, step - 6f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            string reading = item.weights == null ? LM.Get("decision_scale_named")
                : (item.personal ? LM.Get("decision_scale_personal") + " " : "") + string.Format(LM.Get("decision_scale_ratio"), item.ratio) + "\n" + Weights(item.weights);
            row.Hit(0f, 0f, row.W, step - 6f, who.Exists ? () => ShellPeople.Open(who) : null, SchemePage.NameOf(item.def) + (who.Exists ? " · " + who.Name : ""),
                string.Format(LM.Get("decision_scale_progress"), item.progress, item.effort, DecisionSystem.PaceOf(item), Date.getMonthsSince(item.started),
                    DecisionSystem.LapseMonthsOf(item)) + "\n" + reading);
        }
    }

    private static Color32 OutcomeColor(string outcome) => outcome switch
    {
        "decision_outcome_started" => ShellColors.Green,
        "decision_outcome_skipped" => ShellColors.Muted,
        _ => ShellColors.Red
    };

    private static void DrawCouncil(Pane page, float x, float y, float width, float height, DecisionSystem.Council council)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("decision_scale_last"), "sentencing", council == null ? null : council.name + " · " + Date.getDate(council.at));
        if (council == null || council.options.Count == 0)
        {
            card.Empty("sentencing", LM.Get("decision_scale_last_none"));
            return;
        }
        const float step = 34f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, council.options.Count * step, "decision_council");
        for (int i = 0; i < council.options.Count; i++)
        {
            var option = council.options[i];
            float at = i * step;
            list.Picture(SchemePage.IconOf(option.def), 0f, at + 1f, 28f, 28f);
            list.Text(SchemePage.NameOf(option.def), 34f, at, 140f, 30f, ShellColors.Text, 15f);
            list.Balance(180f, at + 10f, 90f, 10f, Lean(option.ratio), ShellColors.For, ShellColors.Against);
            list.Text(LM.Get(option.outcome), 278f, at, list.W - 278f, 30f, OutcomeColor(option.outcome), 14f, TextAnchor.MiddleRight);
            list.Hit(0f, at, list.W, 30f, null, SchemePage.NameOf(option.def), string.Format(LM.Get("decision_scale_ratio"), option.ratio) + "\n" + Weights(option.weights));
        }
    }

    // 读数折成天平往哪边倒：1 持平，×3 满格
    private static float Lean(float ratio) => Mathf.Clamp(Mathf.Log(Mathf.Max(0.05f, ratio)) / Mathf.Log(3f), -1f, 1f);

    private static void DrawMembers(Pane page, float x, float y, float width, float height, List<Kingdom> members)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("decision_scale_members"), "houses", members.Count.ToString());
        const float step = 36f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, members.Count * step, "decision_members");
        for (int i = 0; i < members.Count; i++)
        {
            Kingdom member = members[i];
            List<DecisionCase> cases = DecisionSystem.CasesOf(member).ToList();
            DecisionSystem.Council council = DecisionSystem.LastCouncilOf(member);
            string tried = council?.options.Where(option => option.outcome == "decision_outcome_started").Select(option => SchemePage.NameOf(option.def)).FirstOrDefault();
            float at = i * step;
            list.Flag(member, 0f, at + 3f, 36f);
            list.Text(member.GetKingdomName(), 44f, at, 118f, 30f, ShellColors.Text, 15f);
            for (int n = 0; n < Mathf.Min(6, cases.Count); n++) list.Picture(SchemePage.IconOf(cases[n].def), 168f + n * 34f, at + 1f, 28f, 28f);
            if (cases.Count == 0) list.Text(LM.Get("label_none"), 168f, at, 80f, 30f, ShellColors.Locked, 14f);
            list.Hit(0f, at, list.W, 32f, () => KingdomOverviewWindow.Open(member), member.GetKingdomName(),
                string.Join(LM.Get("list_separator"), cases.Select(item => SchemePage.NameOf(item.def))) +
                (council == null ? "" : "\n" + string.Format(LM.Get("decision_scale_member_last"), tried ?? LM.Get("decision_scale_member_none"))));
        }
    }

    // 可议之事：办得成的亮着按读数排，办不成的灰着写缘由
    private void DrawOptions(Pane page, float x, float y, float width, float height, Kingdom realm)
    {
        PersonView ruler = realm.RulerPerson();
        List<DecisionSystem.Advice> all = ruler.Alive ? DecisionSystem.AdviseFor(ruler).OrderBy(advice => advice.blocked != null).ToList() : new List<DecisionSystem.Advice>();
        const float foot = 246f;
        Pane card = page.Card(x, y, width, height - foot - 8f, LM.Get("decision_scale_options"), "seal", $"{all.Count(advice => advice.blocked == null)} / {all.Count}");
        card.Hit(0f, -40f, card.W, 34f, null, LM.Get("decision_scale_title"), LM.Get("decision_scale_intro"));
        if (all.Count == 0)
        {
            card.Empty("seal", LM.Get("decision_scale_none_fit"));
            page.Card(x, page.H - foot, width, foot);
            return;
        }
        DecisionSystem.Advice picked = all.FirstOrDefault(advice => KeyOf(advice) == _picked) ?? all[0];
        const int columns = 5;
        const float tall = 96f;
        Pane grid = card.Scroll(0f, 0f, card.W, card.H, Mathf.Ceil(all.Count / (float)columns) * tall, "decision_options");
        float cell = (grid.W - 5f * (columns - 1)) / columns;
        for (int i = 0; i < all.Count; i++)
        {
            DecisionSystem.Advice advice = all[i];
            string key = KeyOf(advice);
            bool fit = advice.blocked == null;
            Pane box = grid.Cell(i % columns * (cell + 5f), i / columns * tall, cell, tall - 6f, advice == picked);
            box.Picture(SchemePage.IconOf(advice.id), (cell - 36f) / 2f, 6f, 36f, 36f, !fit);
            box.Text(NameOf(advice), 3f, 45f, cell - 6f, 20f, fit ? ShellColors.Text : ShellColors.Locked, 14f, TextAnchor.MiddleCenter);
            box.Text(advice.ratio.ToString("0.00"), 3f, 66f, cell - 6f, 18f, !fit ? ShellColors.Locked : advice.ratio >= DecisionScale.Threshold ? ShellColors.Green : ShellColors.Orange,
                14f, TextAnchor.MiddleCenter);
            box.Hit(0f, 0f, cell, tall - 6f, () =>
            {
                _picked = key;
                _redraw();
            }, NameOf(advice), fit ? null : LM.Get(advice.blocked));
        }
        DrawPicked(page.Card(x, page.H - foot, width, foot, NameOf(picked), SchemePage.IconOf(picked.id),
            picked == all[0] && picked.blocked == null && picked.ratio >= DecisionScale.Threshold ? LM.Get("decision_scale_advice") : null, true), realm, ruler, picked);
    }

    // 挑中的一件：左边读数与发起，右边推力、阻力两列
    private void DrawPicked(Pane card, Kingdom realm, PersonView ruler, DecisionSystem.Advice advice)
    {
        const float left = 172f;
        bool busy = Schemes.Busy(ruler);
        card.Text(advice.ratio.ToString("0.00"), 0f, 0f, left, 36f, advice.ratio >= DecisionScale.Threshold ? ShellColors.Green : ShellColors.Orange, 26f, TextAnchor.MiddleCenter);
        card.Balance(0f, 42f, left, 12f, Lean(advice.ratio), ShellColors.For, ShellColors.Against);
        if (advice.cost > 0) card.IconText("cash_coins", advice.cost.ToString(), 0f, 66f, ShellColors.Gold);
        card.Hit(0f, 0f, left, 98f, null, NameOf(advice), SchemePage.InfoOf(advice.id));
        string blocked = busy ? "decision_fail_busy" : advice.blocked;
        if (blocked != null) card.Text(LM.Get(blocked), 0f, 98f, left, 24f, ShellColors.Orange, 14f);
        string id = advice.id;
        long target = advice.target;
        card.Button(LM.Get("decision_scale_launch"), 0f, card.H - 36f, left, 36f, () =>
        {
            // 亲自发起按人办；点的那一刻重取在位的人
            PersonView now = realm.RulerPerson();
            string failed = now.Alive ? DecisionSystem.Launch(now, id, target) : "decision_outcome_unfit";
            WorldTip.showNow(failed != null ? LM.Get(failed) : SchemePage.NameOf(id), false, "top", 2.5f);
            _redraw();
        }, enabled: blocked == null, title: LM.Get("decision_scale_launch"), body: blocked == null ? null : LM.Get(blocked));

        float x = left + 16f, half = (card.W - x - 10f) / 2f;
        for (int side = 0; side < 2; side++)
        {
            bool push = side == 0;
            List<ScaleWeight> weights = (advice.weights ?? new List<ScaleWeight>()).Where(weight => weight.push == push).OrderByDescending(weight => weight.factor).ToList();
            float at = x + side * (half + 10f);
            card.Text(LM.Get(push ? "decision_scale_push" : "decision_scale_pull"), at, 0f, half, 24f, push ? ShellColors.Green : ShellColors.Red);
            Pane list = card.Scroll(at, 28f, half, card.H - 28f, weights.Count * 28f, push ? "decision_push" : "decision_pull");
            float most = Mathf.Max(1f, weights.Count == 0 ? 1f : weights[0].factor);
            for (int i = 0; i < weights.Count; i++)
            {
                list.Text(LM.Get(weights[i].key), 0f, i * 28f, list.W - 118f, 26f, ShellColors.Text, 14f);
                list.Bar(list.W - 112f, i * 28f + 9f, 60f, 8f, (weights[i].factor / most, push ? ShellColors.For : ShellColors.Against));
                list.Text("×" + weights[i].factor.ToString("0.00"), list.W - 48f, i * 28f, 48f, 26f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            }
        }
    }
}
