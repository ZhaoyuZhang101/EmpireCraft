using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 成员国：疆域图(各国本色、向背、人口、兵力四种上色)、选中的一国、名单。签按本朝实有的类别分(封国、行省、军府……)
public sealed class MembersPage : RealmListPage
{
    private const float Upper = 424f, MapWidth = 626f, Tall = 62f;
    private const int Columns = 3, MaxKinds = 4;

    public MembersPage(Action redraw, Action<PersonView> scheme) : base(redraw, scheme)
    {
    }

    protected override void Draw(Pane page)
    {
        List<Kingdom> members = Empire.kingdoms_list.Where(PageBits.Alive).ToList();
        if (!members.Contains(Core)) members.Insert(0, Core);
        Dictionary<Kingdom, float> amount = members.ToDictionary(member => member, member => Mode switch
        {
            2 => (float)member.getPopulationPeople(),
            3 => member.countTotalWarriors(),
            _ => member.countCities()
        });
        float most = Mathf.Max(1f, amount.Values.Max());
        // 中央在最前，其余按城数(或所选的那一项)从多到少；看向背时最不服的在前
        members = (Mode == 1 ? members.OrderByDescending(member => member == Core).ThenBy(Opinion)
            : members.OrderByDescending(member => member == Core).ThenByDescending(member => amount[member])).ToList();
        List<string> kinds = members.Where(member => member != Core).GroupBy(member => member.GetKingdomTypeDisplayKey())
            .OrderByDescending(group => group.Count()).Take(MaxKinds).Select(group => group.Key).ToList();
        Filter = Mathf.Clamp(Filter, 0, kinds.Count);
        var chips = new List<(string, bool, UnityAction)> { (LM.Get("religion_filter_all"), Filter == 0, () => Sift(0)) };
        for (int i = 0; i < kinds.Count; i++)
        {
            int filter = i + 1;
            chips.Add((LM.Get(kinds[i]), Filter == filter, () => Sift(filter)));
        }
        int wavering = members.Count(member => SchismSystem.StatusText(member) != null);
        var facts = new List<(string, string, Color32, string)>
        {
            ("banners", members.Count.ToString(), ShellColors.Text, string.Format(LM.Get("empire_realms_chip"), members.Count)),
            ("city", members.Sum(member => member.countCities()).ToString(), ShellColors.Text, LM.Get("kov_kpi_cities"))
        };
        if (wavering > 0) facts.Add(("broken_chain", wavering.ToString(), ShellColors.Red, LM.Get("empire_member_wavering")));
        float top = RealmShell.Head(page, chips.ToArray(), facts.ToArray());
        float used = chips.Sum(chip => Pane.TextWidth(chip.Item1, 16f) + 32f);
        if (used < 640f)
            page.Search(used + 6f, 0f, 150f, Word, LM.Get("diplomacy_search"), word =>
            {
                Word = word;
                At = 0;
                Redraw();
            });

        List<Kingdom> shown = members.Where(member => (Filter == 0 || member != Core && member.GetKingdomTypeDisplayKey() == kinds[Filter - 1]) && Matches(member)).ToList();
        float y = top + Upper + 8f, height = page.H - y;
        int rows = Mathf.Max(1, Mathf.FloorToInt((height - 50f) / (Tall + 6f))), size = rows * Columns;
        Kingdom current = shown.Count == 0 ? null : shown[Chosen(shown)];

        Pane map = page.Card(0f, top, MapWidth, Upper, LM.Get("empire_members_map"), "compass");
        string[] modes = { "empire_map_own", "empire_map_loyalty", "kov_kpi_population", "kov_kpi_army" };
        page.Choice(MapWidth - 10f, top + 6f, modes.Select((key, i) => (LM.Get(key), Mode == i, (UnityAction)(() => Shade(i)))).ToArray());
        var mine = new HashSet<Kingdom>(members);
        Map(map, "empire:members:" + Empire.id, mine, LM.Get(Mode == 1 ? "empire_map_loyalty_legend" : Mode >= 2 ? "empire_map_shade" : "mini_map_zoom_hint"), member =>
            {
                if (!mine.Contains(member)) return null;
                if (Mode >= 2) return Tint(Mode == 2 ? ShellColors.Cyan : ShellColors.Orange, amount[member] / most);
                if (Mode == 0) return ShellMap.Tone(member, member == Core);
                return member == Core ? RealmMiniMap.OwnGold : SchismSystem.StatusText(member) != null ? ShellColors.Against
                    : Opinion(member) >= 20 ? ShellColors.For : Opinion(member) <= -20 ? ShellColors.Hex(0xC07038) : ShellColors.Neutral;
            }, current, mine, member => mine.Contains(member) ? $"{member.GetKingdomFullName()}  {Line(member)}" : member.GetKingdomFullName(),
            member =>
            {
                if (shown.Contains(member)) Pick(member, shown, size);
                else if (!mine.Contains(member)) KingdomOverviewWindow.Open(member);
            });

        float x = MapWidth + 8f;
        if (current == null) page.Card(x, top, page.W - x, Upper, LM.Get("empire_members"), "banners").Empty("banners", LM.Get("label_none"));
        else DrawCurrent(page, x, top, page.W - x, current, members);

        Pane list = page.Card(0f, y, page.W, height, LM.Get("treasury_roster"), "list");
        int pages = Mathf.Max(1, Mathf.CeilToInt(shown.Count / (float)size));
        At = Mathf.Clamp(At, 0, pages - 1);
        page.Pager(page.W - 11f, y + 7f, At, pages, turn =>
        {
            At = turn;
            Redraw();
        });
        float cell = (list.W - 6f * (Columns - 1)) / Columns;
        for (int i = 0; i < size && At * size + i < shown.Count; i++)
        {
            Kingdom member = shown[At * size + i];
            Pane row = list.Cell(i % Columns * (cell + 6f), i / Columns * (Tall + 6f), cell, Tall, member == current);
            row.Flag(member, 8f, 12f, 52f);
            string schism = SchismSystem.StatusText(member), wars = Wars(member);
            string value = Mode == 2 ? UIHelper.ShortCount(member.getPopulationPeople()) : Mode == 3 ? UIHelper.ShortCount(member.countTotalWarriors())
                : string.Format(LM.Get("empire_cities_value"), member.countCities());
            row.Text(member.GetKingdomName(), 68f, 6f, cell - 68f - 90f, 24f, schism != null ? ShellColors.Red : member == Core ? ShellColors.Gold : ShellColors.Text);
            row.Text(value, cell - 90f, 6f, 82f, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            if (member == Core) row.Text(LM.Get("empire_member_core"), 68f, 32f, cell - 100f, 22f, ShellColors.Muted, 14f);
            else
            {
                int opinion = Opinion(member);
                row.Icon("shield", 66f, 31f, 24f);
                row.Bar(96f, 39f, cell - 106f - (wars == null ? 0f : 28f), 8f,
                    ((Mathf.Clamp(opinion, -100, 100) + 100f) / 200f, opinion >= 20 ? ShellColors.For : opinion <= -20 ? ShellColors.Against : ShellColors.Hex(0xB08A3E)));
            }
            if (wars != null) row.Icon("swords", cell - 34f, 31f, 24f);
            row.Hit(0f, 0f, cell, Tall, () => Pick(member, shown, size), member.GetKingdomFullName(), Line(member) + (wars == null ? "" : "\n" + wars));
        }
        if (shown.Count == 0) list.Text(LM.Get("label_none"), 0f, 0f, list.W, list.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
    }

    private string Line(Kingdom member)
    {
        string schism = SchismSystem.StatusText(member);
        return (schism != null ? schism.ColorString(ShellColors.Tag(ShellColors.Red)) + " · " : "") + (member == Core ? LM.Get("empire_member_core") : LM.Get(member.GetKingdomTypeDisplayKey())) +
               " · " + string.Format(LM.Get("empire_cities_value"), member.countCities()) + "  " +
               string.Format(LM.Get("empire_member_people"), UIHelper.ShortCount(member.getPopulationPeople())) + "  " +
               string.Format(LM.Get("empire_member_troops"), UIHelper.ShortCount(member.countTotalWarriors()));
    }

    private void DrawCurrent(Pane page, float x, float y, float width, Kingdom member, List<Kingdom> members)
    {
        double power = member.GetNationalPower();
        Pane card = page.Card(x, y, width, Upper, member.GetKingdomName(), "banners",
            string.Format(LM.Get("empire_rank_value"), 1 + members.Count(other => other.GetNationalPower() > power)), true);
        string schism = SchismSystem.StatusText(member);
        float at = Identity(card, member, schism ?? (member == Core ? LM.Get("empire_member_core") : LM.Get(member.GetKingdomTypeDisplayKey())), schism != null ? ShellColors.Red : ShellColors.Muted);
        float half = (card.W - 6f) / 2f;
        card.Stat(0f, at, half, 54f, "city", LM.Get("kov_kpi_cities"), member.countCities().ToString());
        card.Stat(half + 6f, at, half, 54f, "people", LM.Get("kov_kpi_population"), UIHelper.ShortCount(member.getPopulationPeople()));
        card.Stat(0f, at + 60f, half, 54f, "helmet", LM.Get("kov_kpi_army"), UIHelper.ShortCount(member.countTotalWarriors()));
        bool ledger = TreasurySystem.Enabled(member);
        card.Stat(half + 6f, at + 60f, half, 54f, "ingots", LM.Get(member == Core ? "label_national_treasury" : "treasury_tribute"),
            !ledger ? "—" : MoneyDisplay.Format(member == Core ? member.GetTreasuryBalance() : TreasurySystem.Report(member).transfer_out), ShellColors.Gold,
            ledger && member != Core ? TreasurySystem.TaxSharingText(member) : null);
        at += 124f;
        if (member != Core)
        {
            at = Feeling(card, at, member, LM.Get("diplomacy_group_opinion"));
            float troops = member.countTotalWarriors() / (float)Mathf.Max(1, members.Sum(other => other.countTotalWarriors()));
            if (ledger)
            {
                int central = TreasurySystem.TaxShares(member).central;
                card.Meter(0f, at, card.W, "ingots", LM.Get("empire_member_share"), central / 100f, ShellColors.Gold, central + "%", 76f, 44f, TreasurySystem.TaxSharingText(member));
                at += 33f;
            }
            card.Meter(0f, at, card.W, "swords", LM.Get("empire_member_arms"), troops, troops >= 0.3f ? ShellColors.Against : ShellColors.Hex(0xC07038), $"{troops:P0}", 76f, 44f,
                LM.Get("empire_member_arms_tip"));
        }
        float wide = (card.W - 12f) / 3f, foot = card.H - 34f;
        PersonView ruler = member.RulerPerson();
        card.Button(LM.Get("kov_page"), 0f, foot, wide, 32f, () => KingdomOverviewWindow.Open(member));
        card.Button(LM.Get("scheme_page"), wide + 6f, foot, wide, 32f, () => Scheme(ruler), true, ruler.Alive);
        card.Button(LM.Get("empire_diplomacy"), 2f * (wide + 6f), foot, wide, 32f, () => DiplomacyWindow.Open(Core, member), true, member != Core);
    }
}
