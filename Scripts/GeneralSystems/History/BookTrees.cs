using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册里的世系图：皇室世系表与各世家世系表共用。五世一图，太宽的一支一支分开；双框为君主(宗子)。
// 汉字的格子竖写(右起：称号、名讳、官职)，西文、韩文的横写三行。字画成图盖在上头(见 BookLetters)
public sealed class BookTrees
{
    public struct Card
    {
        public string Mark, Name, Office, Link, Order;
        public bool Double;
    }

    private const float Gap = 14f, TreeGap = 34f, Pad = 22f, OrderW = 18f, Widest = 860f;
    private const int Generations = 5;

    private readonly BookStyle _style;
    private readonly List<(string file, Task<byte[]> png)> _layers;
    private StringBuilder _svg;
    private BookLetters _letters;
    private bool _down;

    public BookTrees(BookStyle style, List<(string file, Task<byte[]> png)> layers)
    {
        _style = style;
        _layers = layers;
    }

    private float BoxH => _down ? 122f : 66f;
    private float RowH => BoxH + 46f;

    private float WidthOf(Card card)
    {
        if (!_down) return card.Double ? 148f : 136f;
        int columns = 1 + (card.Mark.Length > 0 ? 1 : 0) + (card.Office.Length > 0 ? 1 : 0);
        return card.Double ? 14f + Math.Max(2, columns) * 22f : 4f + Math.Max(2, columns) * 21f;
    }

    // consorts：画在旁边的正配(没有给 null)；split：太宽时各支分开画
    public string Draw(LineageTree tree, Func<LineageTree.Node, Card> cardOf, Dictionary<LineageTree.Node, Card> consorts, bool split, Func<int, string> number)
    {
        Dictionary<LineageTree.Node, Card> cards = tree.All.ToDictionary(node => node, cardOf);
        _down = !OverallHelperFunc.IsEnglishLanguage() && cards.Values.All(card => card.Name.Length == 0 || card.Name.Any(character => character >= 0x3400 && character <= 0x9FFF));
        tree.Arrange(node =>
        {
            Card card = cards[node];
            // 左边留出第几位的小字，右边留出正配
            node.Left = WidthOf(card) / 2f + (string.IsNullOrEmpty(card.Order) ? 0f : OrderW);
            node.Right = WidthOf(card) / 2f + (consorts != null && consorts.TryGetValue(node, out Card spouse) ? WidthOf(spouse) + 10f : 0f);
        }, Gap, TreeGap);
        // 分图：先按支，再按代
        var parts = new List<List<LineageTree.Node>>();
        var at = new List<LineageTree.Node>();
        foreach (LineageTree.Node root in tree.Roots)
        {
            List<LineageTree.Node> branch = Branch(root);
            if (split && at.Count > 0 && branch.Concat(at).Max(node => node.X + node.Right) - at.Min(node => node.X - node.Left) > Widest)
            {
                parts.Add(at);
                at = new List<LineageTree.Node>();
            }
            at.AddRange(branch);
        }
        if (at.Count > 0) parts.Add(at);
        List<(List<LineageTree.Node> nodes, int from)> charts = parts.SelectMany(part => part.GroupBy(node => node.Depth / Generations).OrderBy(group => group.Key)
            .Select(group => (group.ToList(), group.Key * Generations))).ToList();
        var html = new StringBuilder();
        for (int i = 0; i < charts.Count; i++)
        {
            if (charts.Count > 1) html.Append($"<p class=\"note\">{BookEpub.Esc(string.Format(LM.Get("epub_chart"), number(i + 1)))}</p>");
            html.Append(Chart(charts[i].nodes, charts[i].from, cards, consorts));
        }
        return html.ToString();
    }

    private static List<LineageTree.Node> Branch(LineageTree.Node root)
    {
        var all = new List<LineageTree.Node> { root };
        for (int i = 0; i < all.Count; i++) all.AddRange(all[i].Children);
        return all;
    }

    private string Chart(List<LineageTree.Node> nodes, int from, Dictionary<LineageTree.Node, Card> cards, Dictionary<LineageTree.Node, Card> consorts)
    {
        float left = nodes.Min(node => node.X - node.Left) - Pad, right = nodes.Max(node => node.X + node.Right) + Pad;
        // 人少的图不放大
        if (right - left < 420f) (left, right) = ((left + right) / 2f - 210f, (left + right) / 2f + 210f);
        float width = right - left, height = (nodes.Max(node => node.Depth) - from) * RowH + BoxH + 2f * Pad;
        float Top(LineageTree.Node node) => Pad + (node.Depth - from) * RowH;
        _letters = new BookLetters(left, width, height, 2f);
        _svg = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" viewBox=\"{F(left)} 0 {F(width)} {F(height)}\" class=\"tree\">");
        _svg.Append("<style>text{font-family:\"Songti TC\",\"Songti SC\",\"STSong\",\"SimSun\",\"Noto Serif CJK TC\",\"Batang\",serif}</style>");
        // 吊线
        foreach (LineageTree.Node node in nodes)
        {
            List<LineageTree.Node> kids = node.Children.Where(child => child.Depth < from + Generations).ToList();
            if (kids.Count == 0) continue;
            float y = Top(node), mid = y + BoxH + (RowH - BoxH) / 2f;
            float min = Math.Min(node.X, kids.Min(child => child.X)), max = Math.Max(node.X, kids.Max(child => child.X));
            var path = new StringBuilder($"M{F(node.X)} {F(y + BoxH)}V{F(mid)}M{F(min)} {F(mid)}H{F(max)}");
            foreach (LineageTree.Node child in kids) path.Append($"M{F(child.X)} {F(mid)}V{F(Top(child))}");
            _svg.Append($"<path d=\"{path}\" stroke=\"#5a4632\" stroke-width=\"2\" fill=\"none\"{(kids.All(child => child.Chained) ? " stroke-dasharray=\"6 5\"" : "")}/>");
        }
        foreach (LineageTree.Node node in nodes)
        {
            float y = Top(node);
            Card card = cards[node];
            // 接上一图的：顶上留一截线
            if (node.Depth == from && from > 0 && node.Parent != null)
                _svg.Append($"<path d=\"M{F(node.X)} {F(y - Pad + 4f)}V{F(y)}\" stroke=\"#5a4632\" stroke-width=\"2\" fill=\"none\" stroke-dasharray=\"3 4\"/>");
            Box(card, node.X, y, BoxH);
            if (consorts == null || !consorts.TryGetValue(node, out Card spouse)) continue;
            float edge = node.X + WidthOf(card) / 2f, x = edge + 10f + WidthOf(spouse) / 2f, drop = _down ? 14f : 0f, tie = y + (_down ? 44f : BoxH / 2f - 3f);
            _svg.Append($"<path d=\"M{F(edge)} {F(tie)}h10M{F(edge)} {F(tie + 6f)}h10\" stroke=\"#7b5f7f\" stroke-width=\"1.5\"/>");
            Box(spouse, x, y + drop, BoxH - drop);
        }
        if (!_letters.Empty)
        {
            string file = $"tree-{_layers.Count + 1}.png";
            _layers.Add((file, _letters.Start()));
            _svg.Append(_letters.Overlay(file));
        }
        return _svg.Append("</svg>").ToString();
    }

    private void Box(Card card, float x, float y, float h)
    {
        float w = WidthOf(card);
        // 颜色写本来的，装订时照样式换(见 BookEpub.Dress)
        const string red = "#8a2a1c", dim = "#6b5a44";
        if (card.Link != null) _svg.Append($"<a xlink:href=\"{card.Link}\">");
        _svg.Append($"<rect x=\"{F(x - w / 2f)}\" y=\"{F(y)}\" width=\"{F(w)}\" height=\"{F(h)}\" fill=\"#fbf5e6\" stroke=\"{(card.Double ? red : "#8d7b5e")}\" stroke-width=\"{(card.Double ? 2 : 1)}\"/>");
        if (card.Double) _svg.Append($"<rect x=\"{F(x - w / 2f + 3f)}\" y=\"{F(y + 3f)}\" width=\"{F(w - 6f)}\" height=\"{F(h - 6f)}\" fill=\"none\" stroke=\"{red}\" stroke-width=\"1\"/>");
        var parts = new List<(string text, float size, string color)>();
        if (card.Mark.Length > 0) parts.Add((card.Mark, card.Double ? 17f : 15f, card.Double ? red : dim));
        parts.Add((card.Name, 19f, _style.Ink));
        if (card.Office.Length > 0) parts.Add((card.Office, 15f, dim));
        if (_down)
        {
            float pitch = card.Double ? 22f : 21f, at = x + pitch * (parts.Count - 1) / 2f;
            foreach ((string text, float size, string color) in parts)
            {
                // 长的整列缩小，再长的截掉
                string shown = text.Length > 12 ? text.Substring(0, 11) + "…" : text;
                float step = Math.Min(size * 1.18f, (h - 16f) / Math.Max(1, shown.Length)), glyph = Math.Min(size, step * 0.96f);
                for (int i = 0; i < shown.Length; i++) Letter(shown[i].ToString(), at, y + 9f + glyph * 0.86f + i * step, glyph, color, w);
                at -= pitch;
            }
        }
        else
        {
            float row = 19f, at = y + h / 2f - row * (parts.Count - 1) / 2f + 5.5f;
            foreach ((string text, float size, string color) in parts)
            {
                float glyph = size * 0.82f;
                string shown = BookPlates.Fit(text, ref glyph, w - 14f);
                Letter(shown, x, at, glyph, color, w - 12f);
                at += row;
            }
        }
        for (int i = 0; i < (card.Order?.Length ?? 0) && i < 3; i++) Letter(card.Order[i].ToString(), x - w / 2f - OrderW / 2f - 2f, y + 16f + i * 16f, 15f, dim, OrderW);
        if (card.Link != null) _svg.Append("</a>");
    }

    private void Letter(string text, float x, float y, float size, string color, float limit)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        bool drawn = _letters.Write(text, x, y, size, color == "#8a2a1c" ? _style.Accent : color, "middle", limit);
        _svg.Append($"<text x=\"{F(x)}\" y=\"{F(y)}\" font-size=\"{F(size)}\" fill=\"{color}\" text-anchor=\"middle\"{(drawn ? " opacity=\"0\"" : "")}>{BookEpub.Esc(text)}</text>");
    }

    private static string F(float value) => value.ToString("0.#", global::System.Globalization.CultureInfo.InvariantCulture);
}
