using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 世系图(统一外壳)的通用部分：把一串前后相承的人连同连起他们的祖先，画成自上而下的头像树。
//   · 子类给出有哪些人、每格写什么(Entries)、图名(ChartTitle)、左栏(DrawRail)；
//   · 这里管沿父系往上找祖先、接成树、排位置、画人与连线。开国之人之上至多留三代；查不到血缘的前后两位另画一条淡的相承线；
//   · 拖动平移、滚轮或左下的钮缩放，右下缩影；点人打开他的家族树。
// 建树、排位置在 LineageTree(与国史页共用)，取景在 TreeKit(与家族树共用)。子类：GentryLineageWindow(世家历代宗子)
public abstract class LineageChartWindow<T> : ShellWindow<T> where T : LineageChartWindow<T>
{
    private const float NodeW = 190f, NodeH = 92f, RowH = 132f, Pad = 60f, TopPad = 24f, HeadH = 38f;
    private static readonly Color32 Blood = ShellColors.Hex(0x8D8468);

    // 相承的一位：谱上对不上的 person 为空，单独一格
    protected sealed class Entry
    {
        public PersonalClanIdentity person;
        public string name = "";
        // 上行、副题(没有就不占行)、下行(怎么继的)；flagged = 不是正常相承，下行标红
        public string title = "", subtitle = "", relation = "";
        public bool flagged;
    }

    protected abstract string ChartTitle { get; }

    // 按相承先后
    protected abstract List<Entry> Entries();

    protected override void DrawPage(Pane page)
    {
        List<Entry> entries = Entries();
        int irregular = entries.Count(entry => entry.flagged);
        RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[] { (string.Format(LM.Get("lineage_chart_title"), ChartTitle ?? ""), true, null) },
            ("tablet", entries.Count.ToString(), ShellColors.Gold, string.Format(LM.Get("clan_lineage_generations_value"), entries.Count)),
            ("broken_chain", irregular.ToString(), irregular > 0 ? ShellColors.Red : ShellColors.Muted, LM.Get("clanw_irregular")));
        Pane card = page.Card(0f, HeadH, page.W, page.H - HeadH);
        if (entries.Count == 0) card.Empty("tablet", LM.Get("label_none"));
        else DrawChart(card, entries);
    }

    private void DrawChart(Pane card, List<Entry> entries)
    {
        var tree = new LineageTree(entries.Select(entry => entry.person).ToList());
        tree.Arrange(node => node.Left = node.Right = NodeW / 2f, 14f, 24f);
        List<LineageTree.Node> all = tree.All.ToList();
        float width = Mathf.Max(card.W, tree.Width + 2f * Pad), height = Mathf.Max(card.H, TopPad + tree.Rows * RowH), shift = (width - tree.Width) / 2f;
        float X(LineageTree.Node node) => shift + node.X;
        float Y(LineageTree.Node node) => TopPad + node.Depth * RowH;
        GraphView graph = GraphView.Create(card.Rect, new Vector2(card.W, card.H) * Pane.K, GraphOrientation.Vertical, Color.clear, "LineageViewport");
        Pane canvas = Pane.Create(graph.ContentTransform, 0f, 0f, width, height, "Tree");

        // 继位线：前后两代查不到血缘(外姓入继、族谱缺人)时也连起来，淡一些，垫在最底下
        Color32 succession = ShellColors.Alpha(ShellColors.Gold, 0.45f);
        foreach ((LineageTree.Node from, LineageTree.Node to) in tree.Succession)
        {
            float start = X(from) + NodeW / 2f, y1 = Y(from) + NodeH / 2f, end = X(to) - NodeW / 2f, y2 = Y(to) + NodeH / 2f, turn = end - 10f;
            canvas.Fill(Mathf.Min(start, turn), y1, Mathf.Abs(turn - start) + 2f, 2f, succession);
            canvas.Fill(turn, Mathf.Min(y1, y2), 2f, Mathf.Abs(y2 - y1) + 2f, succession);
            canvas.Fill(turn, y2, end - turn, 2f, succession);
        }
        foreach (LineageTree.Node node in all.Where(node => node.Children.Count > 0))
        {
            float x = X(node), y = Y(node), middle = y + NodeH + (RowH - NodeH) / 2f;
            float left = Mathf.Min(x, node.Children.Min(X)), right = Mathf.Max(x, node.Children.Max(X));
            canvas.Fill(x - 1f, y + NodeH, 3f, middle - y - NodeH, Blood);
            canvas.Fill(left - 1f, middle, right - left + 3f, 3f, Blood);
            foreach (LineageTree.Node child in node.Children) canvas.Fill(X(child) - 1f, middle, 3f, Y(child) - middle, Blood);
        }
        foreach (LineageTree.Node node in all) DrawNode(canvas, node, node.Ruler ? entries[node.Order] : null, X(node) - NodeW / 2f, Y(node));

        // 太高太宽就从最近一代看起
        LineageTree.Node last = all.Where(node => node.Ruler).OrderByDescending(node => node.Order).FirstOrDefault();
        TreeKit.Place(graph, card, width, height, last == null ? new Vector2(width / 2f, 0f) : new Vector2(X(last), Y(last) + NodeH / 2f), new Vector2(NodeW, NodeH));
        TreeKit.Tools(card, graph, width, height, all.Select(node => (X(node) - NodeW / 2f, Y(node), NodeW, NodeH, node.Ruler ? ShellColors.Gold : ShellColors.Locked)));
    }

    private static void DrawNode(Pane canvas, LineageTree.Node node, Entry entry, float x, float y)
    {
        bool ruler = entry != null;
        PersonalClanIdentity person = node.Identity;
        string name = person?.name ?? entry?.name ?? "?", title = ruler ? entry.title : LineageTree.AncestorTitle(person), relation = entry?.relation ?? "";
        Pane cell = canvas.Sub(x, y, NodeW, NodeH, "Kin").Style(ruler ? ShellStyle.CellOn : ShellStyle.Cell);
        const float left = 76f, wide = NodeW - left - 6f;
        cell.Text(title, left, 5f, wide, 20f, ruler ? ShellColors.Gold : ShellColors.Muted, 14f);
        cell.Text(name, left, 25f, wide, 22f, person is { is_alive: false } ? ShellColors.Muted : ShellColors.Text, 17f);
        cell.Text(entry?.subtitle, left, 47f, wide, 18f, ShellColors.Cream, 13f);
        cell.Text(relation, left, 67f, wide, 18f, ruler && entry.flagged ? ShellColors.Red : ShellColors.Muted, 13f);
        if (person == null) cell.Picture(ShellArt.Icon("people"), 10f, 18f, 56f, 56f, true);
        else
        {
            void Show() => SpecificClanWindow.ShowFor(person, SpecificClanWindow.Page.Tree);
            cell.Hit(0f, 0f, NodeW, NodeH, Show, name, string.Join("\n", new[] { title, entry?.subtitle, relation }.Where(line => !string.IsNullOrEmpty(line))));
            cell.Avatar(PersonView.Of(person), 10f, 16f, 60f, action: Show);
        }
        // 第几位(按相承先后)，图上分支多时看得出顺序
        if (ruler && node.Ruler)
        {
            Pane badge = cell.Sub(4f, 4f, 26f, 20f, "Order").Style(ShellStyle.ChipOn);
            badge.Text(LineageTree.Numeral(node.Order + 1), 0f, 0f, 26f, 20f, ShellColors.TabOn, 12f, TextAnchor.MiddleCenter);
        }
    }
}
