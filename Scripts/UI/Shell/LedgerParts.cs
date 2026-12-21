using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 界面规范(独立仓库 docs/design/ui-style.md)的成套小件，坐标同 Pane(参考稿像素)：
// 页首一排等大主指标、标题行右边带状态签的卡、深色明细块、条件勾、橙色结论句、拉锯条、图例。
// 一页一问、主指标一排、2×2 等大卡(签 → 图 → 明细 → 结论)的排法见政制页(EmpireSummaryPage.Government.cs)
public static class LedgerParts
{
    public const float KpiHeight = 70f, Gap = 8f, RowHeight = 26f;

    // 状态签的底色：金(制度、身份)、绿(好)、红(警)、橙(留意)、青(结构)、灰(平常)
    public static readonly Color32 TagGold = ShellColors.Hex(0x6A5520), TagGreen = ShellColors.Hex(0x3F5A34), TagRed = ShellColors.Hex(0x7A2C20),
        TagOrange = ShellColors.Hex(0x7A5424), TagCyan = ShellColors.Hex(0x2E5560), TagPlain = ShellColors.Hex(0x4D4A3A);

    private static readonly Color32 BlockFill = ShellColors.Hex(0x1B1D17);

    public struct Kpi
    {
        public Sprite Icon;
        public string Label, Value, Note, Tip;
        public Color32? Color;
        public bool On;
        public UnityAction Action;
    }

    public static Kpi K(string icon, string label, string value, Color32? color = null, string note = null, bool on = false, string tip = null,
        UnityAction action = null) => K(ShellArt.Icon(icon), label, value, color, note, on, tip, action);

    public static Kpi K(Sprite icon, string label, string value, Color32? color = null, string note = null, bool on = false, string tip = null,
        UnityAction action = null) => new() { Icon = icon, Label = label, Value = value, Color = color, Note = note, On = on, Tip = tip, Action = action };

    // 页首一排等大主指标；返回下一行的 y
    public static float Kpis(this Pane page, float y, params Kpi[] items)
    {
        if (items == null || items.Length == 0) return y;
        float width = (page.W - Gap * (items.Length - 1)) / items.Length;
        for (int i = 0; i < items.Length; i++)
        {
            Kpi item = items[i];
            Pane cell = page.Sub(i * (width + Gap), y, width, KpiHeight, "Kpi").Style(item.On ? ShellStyle.CardOn : ShellStyle.Card);
            cell.Picture(item.Icon, 12f, (KpiHeight - 44f) / 2f, 44f, 44f);
            bool note = !string.IsNullOrEmpty(item.Note);
            float top = note ? 6f : 12f;
            cell.Text(item.Label, 66f, top, width - 74f, 18f, ShellColors.Muted, 13f);
            cell.Text(item.Value, 66f, top + 17f, width - 74f, 28f, item.Color ?? ShellColors.Text, 21f);
            if (note) cell.Text(item.Note, 66f, top + 44f, width - 74f, 16f, ShellColors.Muted, 13f);
            if (item.Tip != null || item.Action != null) cell.Hit(0f, 0f, width, KpiHeight, item.Action, item.Label, item.Tip);
        }
        return y + KpiHeight + Gap;
    }

    // 带状态签的卡：标题行右边一串小签(右缘对齐)，返回里面能用的那块(同 Pane.Card)
    public static Pane TagCard(this Pane page, float x, float y, float width, float height, string title, string icon,
        params (string text, Color32 tone)[] tags)
    {
        Pane card = page.WholeCard(x, y, width, height, title, icon, null);
        float right = width - Pane.CardPadX;
        if (tags != null)
            for (int i = tags.Length - 1; i >= 0; i--)
            {
                if (string.IsNullOrEmpty(tags[i].text)) continue;
                float wide = Pane.TextWidth(tags[i].text, 13f) + 14f;
                right -= wide;
                Tag(card, right, Pane.CardPadY + 1f, tags[i].text, tags[i].tone);
                right -= 4f;
            }
        float top = Pane.CardPadY + Pane.CardHead + 2f;
        return card.Sub(Pane.CardPadX, top, width - 2f * Pane.CardPadX, height - top - Pane.CardPadY, "CardBody");
    }

    // 一个小签；返回宽
    public static float Tag(this Pane pane, float x, float y, string text, Color32 tone, string tip = null)
    {
        float width = Pane.TextWidth(text, 13f) + 14f;
        Pane tag = pane.Sub(x, y, width, 22f, "Tag");
        tag.Fill(0f, 0f, width, 22f, ShellColors.CardEdge);
        tag.Fill(2f, 2f, width - 4f, 18f, tone);
        tag.Fill(2f, 2f, width - 4f, 2f, ShellColors.Shade(tone, 1.35f));
        tag.Text(text, 2f, 0f, width - 4f, 22f, ShellColors.Cream, 13f, TextAnchor.MiddleCenter);
        if (tip != null) tag.Hit(0f, 0f, width, 22f, null, text, tip);
        return width;
    }

    // ───────── 深色明细 ─────────
    public struct Row
    {
        public Sprite Icon;
        public string Label, Value, Note, Tag, Tip;
        public Color32? Color;
        public Color32 Tone;
        public UnityAction Action;
        // 名目后面一道进度条(HasBar 为真才画)
        public bool HasBar;
        public float Share;
        public Color32 BarColor;
    }

    public static Row R(string icon, string label, string value, Color32? color = null, string tip = null, UnityAction action = null) =>
        R(string.IsNullOrEmpty(icon) ? null : ShellArt.Icon(icon), label, value, color, tip, action);

    public static Row R(Sprite icon, string label, string value, Color32? color = null, string tip = null, UnityAction action = null) =>
        new() { Icon = icon, Label = label, Value = value, Color = color, Tip = tip, Action = action };

    public static Row WithTag(this Row row, string tag, Color32 tone)
    {
        row.Tag = tag;
        row.Tone = tone;
        return row;
    }

    public static Row WithBar(this Row row, float share, Color32 color)
    {
        row.HasBar = true;
        row.Share = Mathf.Clamp01(share);
        row.BarColor = color;
        return row;
    }

    public static Row WithNote(this Row row, string note)
    {
        row.Note = note;
        return row;
    }

    public static float BlockHeight(int rows) => rows * RowHeight + 6f;

    // 深色底的一块，一行一件：图标、名目、(灰字注)、(小签)……右边的数；返回占的高
    public static float Block(this Pane pane, float x, float y, float width, IReadOnlyList<Row> rows)
    {
        float height = BlockHeight(rows.Count);
        Pane block = pane.Sub(x, y, width, height, "Block");
        block.Fill(0f, 0f, width, height, ShellColors.CardEdge);
        block.Fill(2f, 2f, width - 4f, height - 4f, BlockFill);
        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            float top = 3f + i * RowHeight, at = 8f;
            if (row.Icon != null)
            {
                block.Picture(row.Icon, at, top + 1f, 24f, 24f);
                at += 30f;
            }
            float value = string.IsNullOrEmpty(row.Value) ? 0f : Mathf.Min(width * 0.55f, Pane.TextWidth(row.Value, 14f) + 4f);
            float label = Mathf.Min(Pane.TextWidth(row.Label, 14f) + 4f, width - at - value - 16f);
            block.Text(row.Label, at, top, label, RowHeight, ShellColors.Text, 14f);
            at += label + 8f;
            if (!string.IsNullOrEmpty(row.Note))
            {
                float note = Mathf.Min(Pane.TextWidth(row.Note, 13f) + 4f, width - at - value - 16f);
                if (note > 12f) block.Text(row.Note, at, top, note, RowHeight, ShellColors.Muted, 13f);
                at += note + 8f;
            }
            if (row.HasBar)
            {
                float tag = string.IsNullOrEmpty(row.Tag) ? 0f : Pane.TextWidth(row.Tag, 13f) + 22f;
                float bar = Mathf.Min(150f, width - at - value - 16f - tag);
                if (bar > 24f)
                {
                    block.Bar(at, top + 10f, bar, 7f, (row.Share, row.BarColor));
                    at += bar + 8f;
                }
            }
            if (!string.IsNullOrEmpty(row.Tag) && at + Pane.TextWidth(row.Tag, 13f) + 14f < width - value - 8f)
                block.Tag(at, top + 2f, row.Tag, row.Tone);
            if (value > 0f) block.Text(row.Value, width - 8f - value, top, value, RowHeight, row.Color ?? ShellColors.Text, 14f, TextAnchor.MiddleRight);
            if (row.Tip != null || row.Action != null) block.Hit(2f, top, width - 4f, RowHeight, row.Action, row.Label, row.Tip);
        }
        return height;
    }

    // 条件勾：✓/✗、名目、进度条、右边的数(满足绿、不满足红)；返回占的高
    public static float Checks(this Pane pane, float x, float y, float width, IReadOnlyList<(bool ok, string label, string value, float share, string tip)> rows)
    {
        float height = BlockHeight(rows.Count);
        Pane block = pane.Sub(x, y, width, height, "Checks");
        block.Fill(0f, 0f, width, height, ShellColors.CardEdge);
        block.Fill(2f, 2f, width - 4f, height - 4f, BlockFill);
        for (int i = 0; i < rows.Count; i++)
        {
            (bool ok, string label, string value, float share, string tip) = rows[i];
            float top = 3f + i * RowHeight;
            Color32 tone = ok ? ShellColors.Green : ShellColors.Red;
            block.Text(ok ? "✓" : "✗", 8f, top, 16f, RowHeight, tone, 15f, TextAnchor.MiddleCenter);
            float valueWidth = Mathf.Min(width * 0.4f, Pane.TextWidth(value ?? "", 14f) + 4f);
            float labelWidth = Mathf.Min(Pane.TextWidth(label, 14f) + 4f, width - 40f - valueWidth - 100f);
            block.Text(label, 30f, top, labelWidth, RowHeight, ShellColors.Text, 14f);
            if (share >= 0f)
            {
                float bar = Mathf.Min(96f, width - 30f - labelWidth - valueWidth - 28f);
                if (bar > 24f) block.Bar(30f + labelWidth + 10f, top + 10f, bar, 6f, (Mathf.Clamp01(share), ok ? ShellColors.For : ShellColors.Against));
            }
            block.Text(value, width - 8f - valueWidth, top, valueWidth, RowHeight, tone, 14f, TextAnchor.MiddleRight);
            if (tip != null) block.Hit(2f, top, width - 4f, RowHeight, null, label, tip);
        }
        return height;
    }

    // 橙色结论句(red 为真是红的警句、good 为真是绿的)；返回占的高
    public static float Verdict(this Pane pane, float x, float y, float width, string text, bool red = false, bool good = false)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        bool two = Pane.TextWidth(text, 14f) > width - 4f;
        float height = two ? 38f : 20f;
        pane.Text(text, x, y, width, height, red ? ShellColors.Red : good ? ShellColors.Green : ShellColors.Orange, 14f, TextAnchor.MiddleLeft, two);
        return height;
    }

    // 拉锯条：左边一方占 left(0~1)，交界处摆一个图标
    public static void Tug(this Pane pane, float x, float y, float width, float left, Color32 leftColor, Color32 rightColor, string icon = null,
        string tip = null)
    {
        left = Mathf.Clamp01(left);
        pane.Fill(x, y + 4f, width, 16f, ShellColors.CardEdge);
        pane.Fill(x + 2f, y + 6f, width - 4f, 12f, rightColor);
        pane.Fill(x + 2f, y + 6f, (width - 4f) * left, 12f, leftColor);
        if (!string.IsNullOrEmpty(icon)) pane.Icon(icon, x + 2f + (width - 4f) * left - 12f, y, 24f);
        if (tip != null) pane.Hit(x, y, width, 24f, null, null, tip);
    }

    // 占比条(各段按份额)，外面一道黑边
    public static void Shares(this Pane pane, float x, float y, float width, float height, IReadOnlyList<(float share, Color32 color)> parts, string tip = null)
    {
        pane.Fill(x, y, width, height, ShellColors.CardEdge);
        var bars = new (float, Color32)[parts.Count];
        float total = 0f;
        foreach ((float share, Color32 _) in parts) total += Mathf.Max(0f, share);
        for (int i = 0; i < parts.Count; i++) bars[i] = (total <= 0f ? 0f : Mathf.Max(0f, parts[i].share) / total, parts[i].color);
        pane.Bar(x + 2f, y + 2f, width - 4f, height - 4f, bars);
        if (tip != null) pane.Hit(x, y, width, height, null, null, tip);
    }

    // 图例：小方块加字，一行排不下就折行；返回占的高
    public static float Legend(this Pane pane, float x, float y, float width, IReadOnlyList<(string text, Color32 color)> items)
    {
        float at = 0f, line = 0f;
        foreach ((string text, Color32 color) in items)
        {
            float wide = 18f + Pane.TextWidth(text, 13f) + 14f;
            if (at > 0f && at + wide > width)
            {
                at = 0f;
                line += 20f;
            }
            pane.Fill(x + at, y + line + 5f, 10f, 10f, ShellColors.CardEdge);
            pane.Fill(x + at + 2f, y + line + 7f, 6f, 6f, color);
            pane.Text(text, x + at + 16f, y + line, wide - 16f, 20f, ShellColors.Muted, 13f);
            at += wide;
        }
        return line + 20f;
    }

    // 时间线：一排方格(图标)连一道线，格下名字与年份，on 的描金；返回占的高
    public static float Timeline(this Pane pane, float x, float y, float width, IReadOnlyList<(Sprite icon, string name, string note, bool on, string tip)> nodes)
    {
        if (nodes.Count == 0) return 0f;
        float step = width / nodes.Count;
        if (nodes.Count > 1) pane.Fill(x + step / 2f, y + 18f, step * (nodes.Count - 1), 2f, ShellColors.Rule);
        for (int i = 0; i < nodes.Count; i++)
        {
            (Sprite icon, string name, string note, bool on, string tip) = nodes[i];
            float middle = x + step * i + step / 2f;
            Pane box = pane.Sub(middle - 19f, y, 38f, 38f, "Node");
            box.Fill(0f, 0f, 38f, 38f, on ? ShellColors.RingOn : ShellColors.CardRing);
            box.Fill(2f, 2f, 34f, 34f, on ? ShellColors.CellOn : ShellColors.Cell);
            box.Picture(icon, 5f, 5f, 28f, 28f);
            pane.Text(name, middle - step / 2f + 2f, y + 40f, step - 4f, 20f, on ? ShellColors.Gold : ShellColors.Text, 13f, TextAnchor.MiddleCenter);
            pane.Text(note, middle - step / 2f + 2f, y + 58f, step - 4f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            if (tip != null) pane.Hit(middle - step / 2f, y, step, 76f, null, name, tip);
        }
        return 76f;
    }

    // 浮在页面最上层的一块(指着什么时的说明、选单)：黑边、金线、深底；live 为真的里面点得动，否则不挡鼠标
    public static Pane Floating(this Pane page, float x, float y, float width, float height, bool live = false)
    {
        Pane tip = page.Sub(x, y, width, height, "Floating");
        tip.Rect.SetAsLastSibling();
        CanvasGroup group = tip.Object.AddComponent<CanvasGroup>();
        group.blocksRaycasts = group.interactable = live;
        tip.Fill(0f, 0f, width, height, ShellColors.Edge);
        tip.Fill(2f, 2f, width - 4f, height - 4f, ShellColors.RingOn);
        tip.Fill(4f, 4f, width - 8f, height - 8f, ShellColors.Hex(0x14130F));
        return tip;
    }

    // 页底一行提示
    public static void Hint(this Pane page, string text) =>
        page.Text("· " + text, 0f, page.H - 18f, page.W, 18f, ShellColors.Muted, 13f);

    // 页签行右边那一句"这页答什么"
    public static void Question(this Pane page, string name, string text, float y = 0f)
    {
        string line = text;
        float width = Pane.TextWidth(line, 15f) + 4f, head = Pane.TextWidth(name, 15f) + 4f;
        page.Text(line, page.W - width, y, width, 30f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        page.Text("··········", page.W - width - 84f, y, 80f, 30f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        page.Text(name, page.W - width - 88f - head, y, head, 30f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
    }
}
