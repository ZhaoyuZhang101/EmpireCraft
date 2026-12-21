using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 竖屏页共用的几样件：横滑的一排、小页签、人物卡、六格、眼下、要人。坐标同 Pane，能点的至少 36 高
internal static class TallBits
{
    public const float Gap = 8f, ChipHeight = 36f, RowHeight = 42f;
    private const float HeadHeight = Pane.CardPadY * 2f + Pane.CardHead + 2f;

    // 各排横滑到哪，重画时停在原处
    private static readonly Dictionary<string, float> Slid = new();

    // 一排东西：装得下就是这一块本身，装不下横滑，第 on 个总在屏上
    public static Pane SlideRow(this Pane pane, float x, float y, float width, float height, IReadOnlyList<float> widths, float gap, int on, string keep)
    {
        Pane view = pane.Sub(x, y, width, height, "SlideRow");
        float total = widths.Sum() + gap * Mathf.Max(0, widths.Count - 1);
        if (total <= width + 1f) return view;
        view.Object.AddComponent<RectMask2D>();
        view.Object.AddComponent<Image>().color = Color.clear;
        Pane row = view.Sub(0f, 0f, total, height, "Row");
        var scroll = view.Object.AddComponent<NestedScroll>();
        scroll.vertical = false;
        scroll.viewport = view.Rect;
        scroll.content = row.Rect;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        Slid.TryGetValue(keep, out float at);
        if (on >= 0)
        {
            float from = widths.Take(on).Sum() + gap * on;
            at = Mathf.Clamp(at, from + widths[on] - width, from);
        }
        Slid[keep] = at = Mathf.Clamp(at, 0f, total - width);
        row.Rect.anchoredPosition = new Vector2(-at * Pane.K, 0f);
        scroll.onValueChanged.AddListener(_ => Slid[keep] = -row.Rect.anchoredPosition.x / Pane.K);
        return row;
    }

    // 页里的小页签，铺满一排
    public static void Segments(this Pane pane, float y, float width, (string text, bool on, UnityAction action)[] chips, string keep)
    {
        const float gap = 4f;
        float[] widths = TallRules.Spread(chips.Select(chip => Pane.TextWidth(chip.text, 15f) + 22f).ToArray(), width, gap);
        Pane row = pane.SlideRow(0f, y, width, ChipHeight, widths, gap, Array.FindIndex(chips, chip => chip.on), keep);
        float at = 0f;
        for (int i = 0; i < chips.Length; i++)
        {
            (string text, bool on, UnityAction action) = chips[i];
            Pane chip = row.Sub(at, 0f, widths[i], ChipHeight, "Segment").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
            chip.Text(text, 2f, 0f, widths[i] - 4f, ChipHeight, on ? ShellColors.TabOn : ShellColors.Tab, 15f, TextAnchor.MiddleCenter);
            chip.Hit(0f, 0f, widths[i], ChipHeight, action);
            at += widths[i] + gap;
        }
    }

    // 一条读数：value 百分制，risk 为真是越高越糟
    public readonly struct Reading
    {
        public readonly string Label;
        public readonly float Value;
        public readonly bool Risk;

        public Reading(string label, float value, bool risk)
        {
            Label = label;
            Value = value;
            Risk = risk;
        }
    }

    // 人物卡：头像、名字、资质，右上一行小字，下面几条读数。点头像看人，点读数去细目
    public static void RulerCard(this PageBits.Stack stack, PersonView ruler, string role, string year, IReadOnlyList<Reading> readings, UnityAction more)
    {
        const float row = 23f, face = 64f, left = 88f;
        float tall = Mathf.Max(86f, 42f + readings.Count * row + 9f);
        stack.Add(tall, (pane, y, width, height) =>
        {
            Pane card = pane.Sub(0f, y, width, height, "Ruler").Style(ShellStyle.Card);
            float right = width - 12f, when = string.IsNullOrEmpty(year) ? 0f : Mathf.Min(Pane.TextWidth(year, 14f) + 2f, 130f), room = right - left - when - 8f;
            string name = ruler.Alive ? ruler.Name : LM.Get("office_vacant");
            float wide = Mathf.Min(Pane.TextWidth(name, 18f) + 2f, room);
            card.Text(name, left, 9f, wide, 28f, ruler.Alive ? ShellColors.Text : ShellColors.Orange, 18f);
            (string grade, Color32 color) = Grade(ruler, role);
            if (room - wide > 34f) card.Text(grade, left + wide + 8f, 9f, room - wide - 8f, 28f, color, 15f);
            if (when > 0f) card.Text(year, right - when, 9f, when, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            float label = Mathf.Min(96f, readings.Count == 0 ? 0f : readings.Max(item => Pane.TextWidth(item.Label, 14f)) + 2f);
            for (int i = 0; i < readings.Count; i++)
            {
                Reading item = readings[i];
                float at = 40f + i * row, worry = item.Risk ? item.Value : 100f - item.Value;
                card.Text(item.Label, left, at, label, row, ShellColors.Muted, 14f);
                card.Bar(left + label + 8f, at + 7f, right - 40f - left - label - 8f, 9f, (item.Value / 100f, PageBits.WorryBar(worry)));
                card.Text($"{item.Value:0}", right - 34f, at, 34f, row, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            }
            if (more != null) card.Hit(left, 38f, right - left, height - 38f, more);
            card.Avatar(ruler, 12f, (height - face) / 2f, face);
            if (!ruler.Alive) return;
            PersonView who = ruler;
            card.Hit(8f, 6f, left - 12f, height - 12f, () => ShellPeople.Open(who), who.Name, ShellPeople.Rank(who));
        });
    }

    // 资质说得出好坏的写资质(明君、昏君……)，寻常的写职位
    private static (string text, Color32 color) Grade(PersonView ruler, string role)
    {
        if (!ruler.Alive) return ("", ShellColors.Muted);
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(ruler);
        if (grade == RulerQualitySystem.Grade.Average) return (role, ShellColors.Gold);
        Color32 color = grade == RulerQualitySystem.Grade.Wise ? ShellColors.Green
            : grade == RulerQualitySystem.Grade.Minor ? ShellColors.Muted : ShellColors.Orange;
        string key = grade switch
        {
            RulerQualitySystem.Grade.Wise => "trait_" + RulerQualitySystem.Wise,
            RulerQualitySystem.Grade.Weak => "trait_" + RulerQualitySystem.Weak,
            RulerQualitySystem.Grade.Fatuous => "trait_" + RulerQualitySystem.Fatuous,
            RulerQualitySystem.Grade.Dissolute => "trait_" + RulerQualitySystem.Dissolute,
            RulerQualitySystem.Grade.Tyrant => "trait_" + RulerQualitySystem.Tyrant,
            _ => RulerQualitySystem.LegitimacyItem(grade).key
        };
        return (LM.Get(key), color);
    }

    // 主要的几个数，一行三格
    public static void Figures(this PageBits.Stack stack, (string icon, string name, string value, Color32 color, string more, Color32 moreColor, string page)[] cells,
        Action<string> open)
    {
        const int columns = 3;
        const float tall = 54f, gap = 6f;
        int rows = (cells.Length + columns - 1) / columns;
        stack.Add(rows * (tall + gap) - gap, (pane, y, width, _) =>
        {
            float cell = (width - gap * (columns - 1)) / columns;
            for (int i = 0; i < cells.Length; i++)
            {
                var item = cells[i];
                bool more = !string.IsNullOrEmpty(item.more);
                string to = item.page;
                pane.Stat(i % columns * (cell + gap), y + i / columns * (tall + gap), cell, tall, item.icon, item.name, item.value, more ? item.moreColor : item.color,
                    item.value + (more ? "\n" + item.more : ""), to == null ? null : () => open(to));
            }
        });
    }

    // 眼下要紧的事：图标、一句话、去处 ›
    public static void UrgentCard(this PageBits.Stack stack, List<(string icon, string text, Color32 color, string go, UnityAction open)> urgent)
    {
        const float step = RowHeight + 4f;
        stack.Add(HeadHeight + Mathf.Max(1, urgent.Count) * step - 4f, (pane, y, width, height) =>
        {
            Pane card = pane.Card(0f, y, width, height, LM.Get("empire_urgent_title"), "heat_flag", urgent.Count > 0 ? urgent.Count.ToString() : null);
            if (urgent.Count == 0)
            {
                card.Text(LM.Get("empire_urgent_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
                return;
            }
            for (int i = 0; i < urgent.Count; i++)
            {
                var item = urgent[i];
                Pane line = card.Cell(0f, i * step, card.W, RowHeight);
                string to = item.go + " ›";
                float go = Mathf.Min(Pane.TextWidth(to, 14f) + 4f, line.W * 0.34f);
                line.Icon(item.icon, 8f, 7f);
                line.Text(item.text, 42f, 0f, line.W - 56f - go, RowHeight, item.color, 15f);
                line.Text(to, line.W - go - 8f, 0f, go, RowHeight, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
                line.Hit(0f, 0f, line.W, RowHeight, item.open, item.text);
            }
        });
    }

    // 朝中要人：一人一行，点了看人
    public static void PeopleCard(this PageBits.Stack stack, List<(PersonView person, string role, string note, Sprite badge)> people)
    {
        const float tall = 60f, step = tall + 4f;
        if (people.Count == 0) return;
        stack.Add(HeadHeight + people.Count * step - 4f, (pane, y, width, height) =>
        {
            Pane card = pane.Card(0f, y, width, height, LM.Get("realm_court"), "palace");
            for (int i = 0; i < people.Count; i++)
            {
                (PersonView person, string role, string note, Sprite badge) = people[i];
                Pane row = card.Cell(0f, i * step, card.W, tall);
                float post = Mathf.Min(Pane.TextWidth(role, 14f) + 2f, 150f), left = 64f, right = row.W - 44f;
                row.Text(person.Alive ? person.Name : "—", left, 6f, right - left - post - 8f, 26f, ShellColors.Text);
                row.Text(role, right - post, 6f, post, 26f, ShellColors.Gold, 14f, TextAnchor.MiddleRight);
                row.Text(person.Alive ? note : LM.Get("office_vacant"), left, 31f, right - left, 22f, person.Alive ? ShellColors.Muted : ShellColors.Orange, 14f);
                row.Picture(badge, row.W - 38f, 16f, 28f, 28f);
                row.Avatar(person, 8f, 6f, 48f);
                PersonView who = person;
                if (person.Alive) row.Hit(0f, 0f, row.W, tall, () => ShellPeople.Open(who), person.Name, ShellPeople.Rank(person));
            }
        });
    }

    public static string AgeNote(PersonView person) => string.Join(" · ",
        new[] { ShellPeople.Peerage(person), string.Format(LM.Get("realm_age"), person.Age) }.Where(part => !string.IsNullOrWhiteSpace(part)));
}
