using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 家世(参考稿 z03，用户 2026-12-16 认可)：左边从始祖一路到本人，隔得远的折成"历几代"，同辈并排；
// 右边门第起落(世家、豪族、平民三色)和家道大事
public partial class SpecificClanWindow
{
    private const float DescentWide = 474f;
    // 本人往上画到高祖；再往上只画始祖
    private const int NearElders = 4, MaxElders = 400;

    private void DrawDescent(Pane page)
    {
        var elders = new List<PersonalClanIdentity>();
        var seen = new HashSet<long> { _identity.id };
        for (PersonalClanIdentity up = Above(_identity); up != null && seen.Add(up.id) && elders.Count < MaxElders; up = Above(up)) elders.Add(up);
        string house = _sc == null ? LM.Get("label_none") : GentrySystem.IsLanded(_sc) ? GentrySystem.JunWang(_sc) : _sc.GetDisplayName();
        RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[] { (LM.Get("clanw_nav_descent"), true, null) },
            ("gentry", house, ShellColors.Gold, _standing.text), ("people", _living.Count.ToString(), ShellColors.Text, LM.Get("clanw_nav_members")));
        DrawElders(page.Card(0f, Top, DescentWide, BodyH, LM.Get("descent_line"), "tablet", string.Format(LM.Get("descent_generations"), elders.Count + 1)), elders);
        const float left = DescentWide + Gap, upper = 226f;
        float wide = page.W - left;
        DrawStandingCurve(page.Card(left, Top, wide, upper, LM.Get("descent_rank"), "gentry", house));
        DrawFortunes(page.Card(left, Top + upper + Gap, wide, BodyH - upper - Gap, LM.Get("descent_fortune"), "bamboo", null, true));
    }

    private static PersonalClanIdentity Above(PersonalClanIdentity person) =>
        HereditaryLine.LineParent(person) ?? SpecificClanManager.getPerson(person.father);

    // 他能被立为哪一国的储君：所在的国，或所在帝国的朝廷(诸王入继大统)；君位不世袭的没有
    private static Kingdom HeirRealm(PersonalClanIdentity person)
    {
        Kingdom home = Usable(KinRoster.KingdomOf(person));
        foreach (Kingdom realm in new[] { home?.GetEmpire()?.CoreKingdom, home })
            if (realm?.data != null && realm.HasRulerPerson() && realm.GetRegime()?.GetLeaderSelectMethod() == EmpireCraft.Scripts.Regimes.LeaderSelectMethod.Succession &&
                AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.DesignationPool(realm).Any(candidate => candidate.Identity?.id == person.id)) return realm;
        return null;
    }

    // 族谱上有官爵的写官爵，没有的只写辈分
    private static string KinRole(string key, PersonalClanIdentity person)
    {
        string post = Post(person);
        return post == LM.Get("clan_no_post") ? LM.Get(key) : LM.Get(key) + " · " + post;
    }

    private void DrawElders(Pane card, List<PersonalClanIdentity> elders)
    {
        const float cell = 56f, step = 80f, span = 190f, own = 168f, side = 140f;
        float middle = card.W / 2f, y = 0f;
        void Down(float to) => card.Fill(middle - 1f, y + cell, 3f, to - y - cell, ShellColors.Neutral);
        void Box(PersonalClanIdentity person, string role, float x, float width, bool on)
        {
            Pane box = card.Cell(x, y, width, cell, on);
            box.Avatar(PersonView.Of(person), 6f, 7f, 42f);
            box.Text(person.name, 54f, 6f, width - 58f, 23f, ShellColors.Gold, 15f);
            box.Text(role, 54f, 29f, width - 58f, 20f, ShellColors.Muted, 13f);
            if (!on) box.Hit(0f, 0f, width, cell, () => Focus(person), person.name, Caption(person) + "\n" + Life(person));
        }
        if (elders.Count > NearElders)
        {
            PersonalClanIdentity first = elders[elders.Count - 1];
            Box(first, KinRole("descent_founder", first), middle - span / 2f, span, false);
            int between = elders.Count - NearElders - 1;
            if (between == 0) Down(y + step);
            else
            {
                for (float at = y + cell; at < y + step + 26f; at += 10f) card.Fill(middle - 1f, at, 3f, 5f, ShellColors.Neutral);
                card.Text(string.Format(LM.Get("descent_gap"), between), middle + 14f, y + cell + 12f, card.W / 2f - 16f, 24f, ShellColors.Muted, 14f);
                y += 26f;
            }
            y += step;
        }
        for (int i = Mathf.Min(NearElders, elders.Count) - 1; i >= 0; i--)
        {
            Box(elders[i], KinRole("descent_gen_" + (i + 1), elders[i]), middle - span / 2f, span, false);
            Down(y + step);
            y += step;
        }
        // 同辈：本人居中，兄弟姊妹分在两边，至多各一位
        List<PersonalClanIdentity> siblings = SpecificClanManager.GetSiblingsWithRelation(_identity).Select(item => item.Item2)
            .Where(person => person != null && person.id != _identity.id).GroupBy(person => person.id).Select(group => group.First())
            .OrderByDescending(person => person.is_alive).ToList();
        if (siblings.Count > 0 && elders.Count > 0)
        {
            float from = side / 2f, to = siblings.Count > 1 ? card.W - side / 2f : middle;
            card.Fill(from, y - 12f, to - from, 3f, ShellColors.Neutral);
            card.Fill(from, y - 12f, 3f, 12f, ShellColors.Neutral);
            if (siblings.Count > 1) card.Fill(to, y - 12f, 3f, 12f, ShellColors.Neutral);
        }
        for (int i = 0; i < Mathf.Min(2, siblings.Count); i++)
            Box(siblings[i], LM.Get(siblings[i].is_alive ? "descent_sibling" : "descent_sibling_dead"), i == 0 ? 0f : card.W - side, side, false);
        Box(_identity, KinRole("descent_self", _identity), middle - own / 2f, own, true);
        y += cell + 14f;
        if (elders.Count == 0) card.Text(LM.Get("descent_no_elders"), 0f, y, card.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        // 左下添丁、右下立为储君：都是当场生效
        card.Button(LM.Get("descent_beget"), 0f, card.H - 32f, 110f, 32f, () =>
        {
            if (RoyalHouseSystem.Beget(_identity)) Refresh();
        }, quiet: true, enabled: RoyalHouseSystem.CanBeget(_identity), title: LM.Get("descent_beget"), body: LM.Get("descent_beget_tip"));
        if (HeirRealm(_identity) is Kingdom realm)
            card.Button(LM.Get("terminal_ov_heir_go"), card.W - 110f, card.H - 32f, 110f, 32f, () =>
            {
                PersonView heir = JudgedView(_identity);
                if (!heir.Alive) return;
                realm.DesignateHeir(heir);
                realm.SetHeir(heir);
                Refresh();
            }, quiet: true, enabled: !realm.HasDesignatedHeir() || realm.DesignatedHeirPerson().Identity?.id != _identity.id,
                title: LM.Get("terminal_ov_heir_go"), body: string.Format(LM.Get("descent_heir_tip"), realm.GetKingdomName()));
        if (elders.Count > 0 && siblings.Count > 2)
            card.Text(string.Format(LM.Get("descent_more_siblings"), siblings.Count - 2), 0f, y, card.W, 22f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
    }

    private static readonly Color32 GreatColor = ShellColors.Hex(0xB08A3E), LocalColor = ShellColors.Hex(0x4A7F86), PlainColor = ShellColors.Hex(0x626860);

    private void DrawStandingCurve(Pane card)
    {
        float chart = card.H - 50f;
        int count = _sc == null ? 0 : TrendCount;
        if (count < 2) card.Text(LM.Get("descent_rank_none"), 0f, 0f, card.W, chart, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else
        {
            List<int> years = _sc.pedigree_years, values = _sc.pedigree_values;
            int from = years[0], to = Mathf.Max(from + 1, Date.getCurrentYear()), at = 0;
            float full = Mathf.Max(60f, values.Take(count).Max() * 1.08f);
            card.Fill(0f, chart, card.W, 2f, ShellColors.Rule);
            for (float x = 0f; x + 4f <= card.W; x += 4f)
            {
                float year = from + x / card.W * (to - from);
                while (at + 1 < count && years[at + 1] <= year) at++;
                // 走势停了两年以上的，那以后是平民
                float value = year - years[at] > 2f ? 4f : values[at], tall = Mathf.Max(2f, Mathf.Round(value / full * (chart - 4f) / 2f) * 2f);
                Color32 color = value >= GentrySystem.EnterAt ? GreatColor : value >= GentrySystem.TrendFloor ? LocalColor : PlainColor;
                card.Fade(x, chart - tall, 4f, tall, color, ShellColors.Shade(color, 0.45f), false);
                card.Fill(x, chart - tall, 4f, 2f, ShellColors.Shade(color, 1.5f));
            }
            card.Text(string.Format(LM.Get("clan_lineage_year"), from), 0f, chart + 4f, 120f, 18f, ShellColors.Muted, 13f);
            card.Text(string.Format(LM.Get("clan_lineage_year"), to), card.W - 120f, chart + 4f, 120f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        }
        float left = 0f;
        foreach ((string key, Color32 color) in new[] { ("descent_great", GreatColor), ("descent_local", LocalColor), ("descent_plain", PlainColor) })
        {
            float wide = Pane.TextWidth(LM.Get(key), 14f) + 4f;
            card.Fill(left, card.H - 17f, 16f, 12f, color);
            card.Text(LM.Get(key), left + 22f, card.H - 22f, wide, 22f, ShellColors.Muted, 14f);
            left += wide + 40f;
        }
    }

    private void DrawFortunes(Pane card)
    {
        List<PersonalHistoryRecord> deeds = Deeds();
        deeds.Reverse();
        float tall = card.H - 42f;
        if (deeds.Count == 0) card.Text(LM.Get("descent_fortune_none"), 0f, 0f, card.W, tall, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else
        {
            Pane rows = card.Scroll(0f, 0f, card.W, tall, deeds.Count * PeopleKit.TimeStep, "clan_descent");
            for (int i = 0; i < deeds.Count; i++) DeedRow(rows, i * PeopleKit.TimeStep, rows.W, deeds[i]);
        }
        card.Buttons(0f, card.H - 34f, card.W, 34f, (LM.Get("descent_whole_clan"), () => Go(Page.Members), false, _sc != null, null),
            (LM.Get("clanw_nav_branches"), () => Go(Page.Branches), true, _sc != null && _branchCount > 0, null));
    }
}
