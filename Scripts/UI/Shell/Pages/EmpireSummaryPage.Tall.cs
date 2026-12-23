using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 帝国总览「概要」的竖屏版(参考稿 Tasks/ui-mockups/phone-portrait-1.png ②)：君主与国势、六个数、眼下、派系、要人，往下翻
public sealed partial class EmpireSummaryPage
{
    private void DrawTall(Pane page, (string text, bool on, UnityAction action)[] tabs, List<War> wars, string year)
    {
        page.Segments(0f, page.W, tabs, "empire_summary_tabs");
        const float top = TallBits.ChipHeight + TallBits.Gap;
        if (_moving)
        {
            DrawMove(page, 0f, top, page.W, page.H - top);
            return;
        }
        var stack = new PageBits.Stack();
        // 正统、民族情绪之外再看一条：王朝积弊、独裁度，都没有的看苛政
        var readings = Readings();
        TallBits.Reading Of(int i) => new(readings[i].label, readings[i].value, readings[i].risk);
        PersonView shogun = MilitaryRegency.LeadingShogun(_realm), leader = shogun.Alive ? shogun : _empire.EmperorPerson;
        stack.RulerCard(leader, MilitaryRegency.LeaderTitle(_realm, HeadTitle(_empire, _realm)), year, new[] { Of(0), Of(1), Of(MonarchyLegitimacy.Applies(_empire) || Republic ? 3 : 2) },
            () => Turn(Detail));
        stack.Figures(Figures(Members()), _open);
        stack.Add(40f, (pane, y, width, height) => DrawCapitalBar(pane, 0f, y, width, height));
        stack.UrgentCard(Urgent(wars).ToList());
        TallFactions(stack);
        stack.PeopleCard(KeyPeople().Where(item => item.person.Alive || item.icon == "phoenix")
            .Where(item => !item.person.Alive || item.person.Id != leader.Id)
            .Select(item => (item.person, item.role, string.IsNullOrWhiteSpace(item.status) ? TallBits.AgeNote(item.person) : item.status, ShellArt.Icon(item.icon))).ToList());
        stack.Draw(page, 0f, top, page.W, page.H - top, "empire_summary_tall:" + _empire.id, false);
    }

    private void TallFactions(PageBits.Stack stack)
    {
        List<(FixedFaction faction, int share)> factions = FactionShares().Where(item => item.share > 0).OrderByDescending(item => item.share).ToList();
        if (factions.Count == 0) return;
        const float row = 36f, pie = 116f, head = Pane.CardPadY * 2f + Pane.CardHead + 2f;
        int rows = (factions.Count + 1) / 2;
        bool parties = factions.Any(item => item.faction.IsParty);
        stack.Add(head + Mathf.Max(pie, rows * row), (pane, y, width, height) =>
        {
            Pane card = pane.Card(0f, y, width, height, LM.Get(parties ? "empire_party_landscape" : "empire_faction_landscape"), "diet", factions.Count + " ›");
            pane.Hit(0f, y, width, 44f, () => Turn(Court));
            float total = Mathf.Max(1f, factions.Sum(item => item.share));
            float side = card.Pie(factions.Select(item => ((float)item.share, ShellArt.ColorOf(item.faction), (Sprite)null)).ToList(), 0f, (card.H - pie) / 2f, 26, 10);
            float left = side + 12f, cell = (card.W - left - 6f) / 2f, start = (card.H - rows * row) / 2f;
            for (int i = 0; i < factions.Count; i++)
            {
                FixedFaction faction = factions[i].faction;
                float x = left + i % 2 * (cell + 6f), at = start + i / 2 * row;
                string share = $"{factions[i].share / total:P0}";
                card.Fill(x, at + 4f, 4f, row - 8f, ShellArt.ColorOf(faction));
                card.Picture(ShellArt.Emblem(faction, _realm), x + 8f, at + 4f, 28f, 28f);
                card.Text(share, x + 40f, at, cell - 44f, row, ShellColors.Text, 16f, TextAnchor.MiddleRight);
                card.Hit(x, at, cell, row, () => UIHelper.OpenFactionDetail(faction, _realm), faction.Name, share);
            }
        });
    }
}
