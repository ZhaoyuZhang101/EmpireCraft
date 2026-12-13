using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 量刑天平(帝国在「天平」页，王国在「律法」页)：本朝要人若犯寻常罪名会怎么判，情面最重的在前。
// 左边一格一人(罪责红条、情面绿条、若论罪的结果)，点一个右边列两边的砝码；添罪、保释、开审在人物窗口里
public sealed class SentencingBoard
{
    private readonly global::System.Action _redraw;
    private long _picked = -1L;

    public SentencingBoard(global::System.Action redraw) => _redraw = redraw;

    public void Reset() => _picked = -1L;

    public void Draw(Pane page, float top, Kingdom kingdom)
    {
        float height = page.H - top;
        Kingdom realm = EmpireLawSystem.RealmKingdom(kingdom);
        List<(PersonView person, string role, SentencingScaleInfo info)> people = realm == null
            ? new List<(PersonView, string, SentencingScaleInfo)>() : LawPanel.ScaleBoardPeople(realm);
        const float side = 330f;
        Pane card = page.Card(0f, top, page.W - side - 8f, height, LM.Get("law_scale_board_people"), "people", people.Count.ToString());
        card.Hit(0f, -36f, card.W, 30f, null, LM.Get("law_scale_board"), string.Join("\n", new[]
            { "law_scale_board_intro", "law_scale_rule_general", "law_scale_rule_royal", "law_scale_rule_heir" }.Select(key => LM.Get(key))));
        if (people.Count == 0)
        {
            card.Empty("people", LM.Get("law_scale_board_none"));
            page.Card(page.W - side, top, side, height, LM.Get("law_scale_board"), "sentencing");
            return;
        }
        int at = Mathf.Max(0, people.FindIndex(item => item.person.Id == _picked));
        const float step = 78f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, Mathf.Ceil(people.Count / 2f) * step, "sentencing");
        float width = (list.W - 6f) / 2f;
        for (int i = 0; i < people.Count; i++)
        {
            (PersonView person, string role, SentencingScaleInfo info) = people[i];
            long id = person.Id;
            Pane cell = list.Person(i % 2 * (width + 6f), i / 2 * step, width, step - 6f, person, person.Name, role, on: i == at, action: () =>
            {
                _picked = id;
                _redraw();
            }, textWidth: 92f);
            float left = 178f, room = width - left - 66f;
            cell.Bar(left, 24f, room, 9f, (Share(info.GuiltWeight), ShellColors.Against));
            cell.Bar(left, 40f, room, 9f, (Share(info.MercyWeight), info.MercyIgnored ? ShellColors.Neutral : ShellColors.For));
            cell.Text(EmpireLawSystem.ShiftText(info.Shift), width - 62f, 0f, 56f, step - 6f, ShiftColor(info.Shift), 15f, TextAnchor.MiddleRight);
        }
        DrawPerson(page.Card(page.W - side, top, side, height, people[at].person.Name, "sentencing", people[at].role, true), people[at].person, people[at].info);
    }

    // 分量(×1 起)折成条长：×4 满格
    private static float Share(float weight) => Mathf.Clamp01(weight / 4f);

    private static Color32 ShiftColor(int shift) => shift > 0 ? ShellColors.Red : shift < 0 ? ShellColors.Green : ShellColors.Text;

    private static void DrawPerson(Pane card, PersonView person, SentencingScaleInfo info)
    {
        card.Avatar(person, 0f, 0f, 76f, null, () => ShellPeople.Open(person));
        card.Text(EmpireLawSystem.ShiftText(info.Shift), 88f, 2f, card.W - 88f, 34f, ShiftColor(info.Shift), 24f);
        card.Text(LM.Get("law_scale_verdict"), 88f, 38f, card.W - 88f, 24f, ShellColors.Muted, 14f);
        // 天平：往右是罪责重，往左是情面重
        float lean = Mathf.Clamp(Mathf.Log(Mathf.Max(0.05f, info.Balance)) / Mathf.Log(4f), -1f, 1f);
        card.Balance(0f, 90f, card.W, 12f, lean, ShellColors.Against, ShellColors.For);
        card.Text($"{LM.Get("law_scale_mercy")} ×{info.MercyWeight:0.00}", 0f, 106f, card.W / 2f, 22f,
            info.MercyIgnored ? ShellColors.Locked : ShellColors.Green, 14f);
        card.Text($"{LM.Get("law_scale_guilt")} ×{info.GuiltWeight:0.00}", card.W / 2f, 106f, card.W / 2f, 22f, ShellColors.Red, 14f, TextAnchor.MiddleRight);
        card.Fill(0f, 134f, card.W, 2f, ShellColors.Rule);
        List<(LawFactor factor, bool guilt)> rows = info.Guilt.Select(factor => (factor, true)).Concat(info.Mercy.Select(factor => (factor, false))).ToList();
        const float foot = 40f;
        Pane list = card.Scroll(0f, 142f, card.W, card.H - 142f - foot, Mathf.Max(1, rows.Count) * 30f);
        if (rows.Count == 0) list.Text(LM.Get("law_scale_no_weights"), 0f, 0f, list.W, 30f, ShellColors.Muted, 15f);
        for (int i = 0; i < rows.Count; i++)
        {
            (LawFactor factor, bool guilt) = rows[i];
            bool ignored = !guilt && info.MercyIgnored;
            // 罪责加重、情面减轻都往坏里算是红，反过来是绿
            bool worse = guilt ? factor.Value > 1f : factor.Value < 1f;
            list.Line(0f, i * 30f, list.W, guilt ? "chain" : "shield", factor.Label, $"×{factor.Value:0.00}",
                ignored ? ShellColors.Locked : worse ? ShellColors.Red : ShellColors.Green);
        }
        card.Button(LM.Get("shell_open_person"), 0f, card.H - 32f, card.W, 32f, () => ShellPeople.Open(person));
    }
}
