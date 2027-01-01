using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国政各页(总览、国库、成员国、议会、教廷……)共用的几样小件
internal static class PageBits
{
    public const float LogLine = 30f;

    public static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    // 页头的几条后面添上王族种姓，悬停看整个文明的种姓册(见 CasteSystem)；不在种姓文明里的不添
    public static (string icon, string text, Color32 color, string tip)[] WithCaste(Kingdom realm, params (string icon, string text, Color32 color, string tip)[] facts)
    {
        (string text, string hex) = CasteSystem.RealmText(realm);
        return text == null ? facts : facts.Append(("gentry", text, Hex(hex),
            LM.Get(CasteSystem.Outer(realm) ? "caste_realm_tip_outer" : "caste_realm_tip") + "\n\n" + CasteSystem.Ledger(CasteSystem.OrderOf(realm)))).ToArray();
    }

    // 百分制、越高越糟的读数怎么上色
    public static Color32 Worry(float value) => value >= 60f ? ShellColors.Red : value >= 30f ? ShellColors.Orange : ShellColors.Green;

    public static Color32 WorryBar(float value) => value >= 60f ? ShellColors.Against : value >= 30f ? ShellColors.Hex(0xC07038) : ShellColors.For;

    public static Color32 Hex(string html) => ColorUtility.TryParseHtmlString(html, out Color color) ? color : ShellColors.Text;

    public static string Signed(long value) => (value > 0L ? "+" : "") + MoneyDisplay.Format(value);

    public static string Signed(float value) => (value > 0f ? "+" : "") + value.ToString("0.#");

    public static string Ago(double time)
    {
        int years = Date.getYearsSince(time);
        return years <= 0 ? LM.Get("court_log_this_year") : string.Format(LM.Get("court_log_years_ago"), years);
    }

    // 竖屏目录上标的数：正打着几场仗
    public static int WarCount(Kingdom kingdom) => kingdom.getWars().Count(war => war?.data != null && war.isAlive() && !war.hasEnded());

    // 目录里一项有要紧事：红底标数；0 不标
    public static RailNavItem Alarmed(RailNavItem item, int count)
    {
        item.Alarm = count > 0;
        item.Count = count > 0 ? count.ToString() : null;
        return item;
    }

    // 图标小钮(26 见方)；action 为空是灰的，照样能悬停看缘由
    public static void Mark(this Pane pane, float x, float y, string icon, bool on, UnityAction action, string title, string body = null)
    {
        Pane button = pane.Sub(x, y, 26f, 26f, "Mark").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
        button.Icon(icon, 2f, 2f, 22f, action == null);
        button.Hit(0f, 0f, 26f, 26f, action, title, body);
    }

    // 一列「图标 名目 …… 数」，超出就滚
    public static void Facts(this Pane card, IReadOnlyList<(string icon, string label, string value, Color32 color, string tip)> facts, string keep, int columns = 1)
    {
        const float row = 30f, gap = 18f;
        int lines = Mathf.CeilToInt(facts.Count / (float)columns);
        Pane list = card.Scroll(0f, 0f, card.W, card.H, lines * row, keep);
        float width = (list.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < facts.Count; i++)
        {
            var fact = facts[i];
            float x = i / lines * (width + gap), y = i % lines * row;
            if (i % lines % 2 == 1) list.Fill(x - 4f, y, width + 8f, row, ShellColors.Alpha(ShellColors.Cell, 0.55f));
            list.Line(x, y + 1f, width, fact.icon, fact.label, fact.value, fact.color, fact.tip);
        }
    }

    // 纪事：左边年份、右边折行的正文；没有就写 none
    public static void Log(this Pane card, IEnumerable<(string when, string text)> entries, string none, string keep, float whenWidth = 76f)
    {
        List<(string when, string text)> lines = entries.Where(entry => !string.IsNullOrEmpty(entry.text)).ToList();
        if (lines.Count == 0)
        {
            card.Text(none, 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float width = card.W - 14f - whenWidth;
        float[] heights = lines.Select(line => Mathf.Max(24f, ShellText.HeightOf(line.text, width, 14f) + 4f)).ToArray();
        Pane list = card.Scroll(0f, 0f, card.W, card.H, heights.Sum(), keep);
        float y = 0f;
        for (int i = 0; i < lines.Count; i++)
        {
            if (i % 2 == 1) list.Fill(0f, y, list.W, heights[i], ShellColors.Alpha(ShellColors.Cell, 0.55f));
            list.Text(lines[i].when, 4f, y + 1f, whenWidth - 8f, 22f, ShellColors.Muted, 13f);
            list.Paragraph(whenWidth, y + 2f, width, lines[i].text, ShellColors.Text, 14f);
            y += heights[i];
        }
    }

    // 竖着码的几张卡：先量高再摆，装不下整列滚
    public sealed class Stack
    {
        private readonly List<(float height, Action<Pane, float, float, float> draw)> _cards = new();

        public int Count => _cards.Count;

        // draw(容器, y, 宽, 高)
        public void Add(float height, Action<Pane, float, float, float> draw) => _cards.Add((height, draw));

        public void Draw(Pane page, float x, float y, float width, float height, string keep, bool stretchLast = true)
        {
            if (_cards.Count == 0) return;
            const float gap = 8f;
            float total = _cards.Sum(card => card.height) + gap * (_cards.Count - 1);
            Pane column = page.Scroll(x, y, width, height, total, keep);
            float at = 0f;
            for (int i = 0; i < _cards.Count; i++)
            {
                float tall = _cards[i].height;
                if (stretchLast && i == _cards.Count - 1 && total < height) tall += height - total;
                _cards[i].draw(column, at, column.W, tall);
                at += tall + gap;
            }
        }
    }
}
