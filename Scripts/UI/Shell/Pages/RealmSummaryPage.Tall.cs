using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 王国总览「概要」的竖屏版：君主与国势、六个数、眼下、往来、要人，往下翻
public sealed partial class RealmSummaryPage
{
    private void DrawTall(Pane page, List<War> wars, string standing, (string text, bool on, UnityAction action)[] tabs)
    {
        page.Segments(0f, page.W, tabs, "realm_summary_tabs");
        const float top = TallBits.ChipHeight + TallBits.Gap;
        var stack = new PageBits.Stack();
        stack.RulerCard(_realm.RulerPerson(), LM.Get("village_statistics_king"), standing, new[]
        {
            new TallBits.Reading(LM.Get("empire_rail_warriors"), _realm.countTotalWarriors() * 100f / UnityEngine.Mathf.Max(1, _realm.countWarriorsMax()), false),
            new TallBits.Reading(LM.Get("label_harsh_rule"), HarshRuleSystem.GetRealmBurden(_realm), true),
            new TallBits.Reading(LM.Get("empire_rail_corruption"), (float)CorruptionSystem.GetRate(_realm) * 100f, true)
        }, null);
        stack.Figures(Figures(), _open);
        stack.UrgentCard(Urgent(wars).ToList());
        stack.Add(Pane.CardPadY * 2f + Pane.CardHead + 2f + 4f * 48f - 6f, (pane, y, width, height) =>
            DrawTies(pane.Card(0f, y, width, height, LM.Get("realm_ties"), "envoy"), wars));
        stack.PeopleCard(Notables().Skip(1).Select(item => (item.person, item.title, TallBits.AgeNote(item.person), item.badge)).ToList());
        stack.Draw(page, 0f, top, page.W, page.H - top, "realm_summary_tall:" + _realm.id, false);
    }
}
