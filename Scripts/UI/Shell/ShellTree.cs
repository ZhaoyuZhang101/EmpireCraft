using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.UI.Components;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 节点的几种样子(制度、科技共用)：已有金、可行绿、进行中青、可强推红、外来紫、作废蓝灰、未至灰
public enum TreeState { Owned, Ready, Doing, Forceable, Foreign, Retired, Locked }

// 横着长的树(制度树、科技树；参考稿 Tasks/ui-mockups/full/z04.png、a10.png)：
//   · 一行一个分支(车道)，底色从左往右淡出；一列一级/一个时代；同一级里互为前置的往右再分小列，其余同列的在车道里分几小行；
//   · 一个节点 = 52 见方的图标格 + 名字，边框颜色看状态，进行中的格底走进度；细说全在悬停；
//   · 左边车道名、顶上列名钉在边上，拖动缩放时跟着内容走但不放大；
//   · 拖拽、滚轮缩放用现成的 GraphView；点节点只挪选框，不重画整棵树(右侧详情由窗口自己重画)。
public sealed class ShellTree
{
    public sealed class Node
    {
        public string Id, Lane, Name, Title, Tip;
        public int Tier;
        public Sprite Icon;
        public TreeState State;
        public float Progress = -1f;
        public string Mark;          // 右上角的小字(★目标、✔ 加速)
        public IEnumerable<string> Requires = Array.Empty<string>();
    }

    public sealed class Lane
    {
        public string Id, Name, Tip;
        public Sprite Icon;
        public Color32 Color;
    }

    private const float ColumnWidth = 108f, RowHeight = 88f, LanePad = 7f, Box = 52f, Gutter = 70f, HeadHeight = 30f, BoxTop = 9f;

    // 各棵树上回看到哪(缩放、位置)：整页重画时停在原处
    private static readonly Dictionary<string, (float scale, Vector2 at)> Views = new();

    private readonly Dictionary<string, Vector2> _at = new(StringComparer.Ordinal);
    private GraphView _view;
    private Pane _ring;
    private Action<string> _pick;
    private string _keep;

    public static void Forget(string keep) => Views.Remove(keep);

    public static Color32 ColorOf(TreeState state) => state switch
    {
        TreeState.Owned => ShellColors.Hex(0xB08A3E),
        TreeState.Ready => ShellColors.Green,
        TreeState.Doing => ShellColors.Cyan,
        TreeState.Forceable => ShellColors.Red,
        TreeState.Foreign => ShellColors.Purple,
        TreeState.Retired => ShellColors.Hex(0x5F7088),
        _ => ShellColors.Hex(0x4A4D44)
    };

    // 图例一排，右缘对齐 right
    public static void Legend(Pane pane, float right, float y, params (TreeState state, string text)[] items)
    {
        foreach ((TreeState state, string text) in items.Reverse())
        {
            float width = Pane.TextWidth(text, 14f) + 2f;
            right -= width;
            pane.Text(text, right, y, width, 24f, state == TreeState.Locked ? ShellColors.Muted : ColorOf(state), 14f);
            pane.Fill(right - 18f, y + 6f, 12f, 12f, ColorOf(state));
            right -= 28f;
        }
    }

    // tiers：第几级 → 列名；current 那一级描虚线、打开时转到它跟前。keep：记住看到哪用的名字
    public static ShellTree Draw(Pane pane, float x, float y, float width, float height, IReadOnlyList<Lane> lanes,
        IReadOnlyDictionary<int, string> tiers, int current, IReadOnlyList<Node> nodes, string selected, Action<string> pick, string keep)
    {
        var tree = new ShellTree { _pick = pick, _keep = keep };
        tree.Build(pane, x, y, width, height, lanes, tiers, current, nodes, selected);
        return tree;
    }

    public void Home() => _view?.ResetView();

    public void Select(string id)
    {
        if (_ring == null) return;
        bool known = _at.TryGetValue(id ?? "", out Vector2 spot);
        _ring.Object.SetActive(known);
        if (known) _ring.Rect.anchoredPosition = new Vector2((spot.x - 6f) * Pane.K, -(spot.y - 6f) * Pane.K);
    }

    private void Build(Pane pane, float x, float y, float width, float height, IReadOnlyList<Lane> lanes, IReadOnlyDictionary<int, string> tiers,
        int current, IReadOnlyList<Node> nodes, string selected)
    {
        Pane frame = pane.Sub(x, y, width, height, "Tree").Style(ShellStyle.Cell);
        if (nodes.Count == 0) return;
        float viewWidth = width - Gutter - 4f, viewHeight = height - HeadHeight - 4f;
        Pane port = frame.Sub(Gutter + 2f, HeadHeight + 2f, viewWidth, viewHeight, "TreePort");
        _view = GraphView.Create(port.Rect, new Vector2(viewWidth, viewHeight) * Pane.K, GraphOrientation.Horizontal, Color.clear, "TreeView");
        _view.SetClampMargin(new Vector2(60f, 40f));

        // 有节点的列才排(理念那种从第七级起的树，前面不留一大截空)；同一级里按前置链的深浅分小列
        Dictionary<string, Node> known = nodes.GroupBy(node => node.Id).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var steps = new Dictionary<string, int>(StringComparer.Ordinal);
        int Step(Node node, int guard)
        {
            if (steps.TryGetValue(node.Id, out int done)) return done;
            if (guard > 24) return 0;
            int step = 0;
            foreach (string parent in node.Requires)
                if (known.TryGetValue(parent, out Node before) && before.Tier == node.Tier) step = Mathf.Max(step, Step(before, guard + 1) + 1);
            return steps[node.Id] = step;
        }
        int ColumnOf(Node node) => node.Tier * 100 + Step(node, 0);
        List<int> used = nodes.Select(ColumnOf).Distinct().OrderBy(column => column).ToList();
        var columnAt = new Dictionary<int, int>();
        var spans = new SortedDictionary<int, (int from, int to)>();
        for (int i = 0; i < used.Count; i++)
        {
            columnAt[used[i]] = i;
            int tier = used[i] / 100;
            spans[tier] = spans.TryGetValue(tier, out var span) ? (span.from, i) : (i, i);
        }

        // 每条车道里分小行：先跟着同车道的前置走，占了就往下找空的
        var rows = new Dictionary<string, int>(StringComparer.Ordinal);
        var laneRows = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Lane lane in lanes)
        {
            var taken = new HashSet<(int, int)>();
            int most = 0;
            foreach (Node node in nodes.Where(node => node.Lane == lane.Id).OrderBy(ColumnOf).ThenBy(node => node.Id, StringComparer.Ordinal))
            {
                int row = 0;
                foreach (string parent in node.Requires)
                    if (rows.TryGetValue(parent, out int line) && known[parent].Lane == lane.Id)
                    {
                        row = line;
                        break;
                    }
                int column = ColumnOf(node);
                if (taken.Contains((column, row)))
                    for (row = 0; taken.Contains((column, row));) row++;
                taken.Add((column, row));
                rows[node.Id] = row;
                most = Mathf.Max(most, row + 1);
            }
            laneRows[lane.Id] = most;
        }
        List<Lane> shown = lanes.Where(lane => laneRows[lane.Id] > 0).ToList();
        var laneTop = new Dictionary<string, float>(StringComparer.Ordinal);
        float bottom = 4f;
        foreach (Lane lane in shown)
        {
            laneTop[lane.Id] = bottom;
            bottom += laneRows[lane.Id] * RowHeight + 2f * LanePad + 6f;
        }
        float full = used.Count * ColumnWidth + 12f;
        var content = (RectTransform)_view.ContentTransform;
        // 先给内容层定大小，里面的面板从它左上角量起
        content.sizeDelta = new Vector2(full, bottom) * Pane.K;
        Pane body = Pane.Create(content, 0f, 0f, full, bottom, "TreeBody");

        foreach (Lane lane in shown)
        {
            float tall = laneRows[lane.Id] * RowHeight + 2f * LanePad;
            body.Fade(0f, laneTop[lane.Id], full, tall, ShellColors.Alpha(lane.Color, 0.42f), ShellColors.Alpha(lane.Color, 0.06f));
        }
        foreach (Node node in nodes)
            if (laneTop.TryGetValue(node.Lane, out float top) && rows.TryGetValue(node.Id, out int row))
                _at[node.Id] = new Vector2(columnAt[ColumnOf(node)] * ColumnWidth + (ColumnWidth - Box) / 2f, top + LanePad + row * RowHeight + BoxTop);
        if (spans.TryGetValue(current, out var now))
            body.Dashed(now.from * ColumnWidth + 4f, 0f, (now.to - now.from + 1) * ColumnWidth - 8f, bottom, ShellColors.Alpha(ShellColors.Gold, 0.5f));

        // 先画没通的线，通了的盖在上面
        foreach (Node node in nodes.OrderBy(node => node.State is TreeState.Locked or TreeState.Retired ? 0 : node.State == TreeState.Owned ? 1 : 2))
            foreach (string parent in node.Requires)
            {
                if (!_at.TryGetValue(parent, out Vector2 from) || !_at.TryGetValue(node.Id, out Vector2 to)) continue;
                bool live = node.State is not (TreeState.Locked or TreeState.Retired) && known[parent].State is TreeState.Owned or TreeState.Foreign;
                Link(body, from, to, live ? ColorOf(node.State) : ShellColors.Hex(0x45483F), live ? 4f : 3f);
            }
        foreach (Node node in nodes)
            if (_at.TryGetValue(node.Id, out Vector2 spot)) DrawNode(body, node, spot);
        _ring = body.Sub(0f, 0f, Box + 12f, Box + 12f, "Selected");
        _ring.Outline(0f, 0f, Box + 12f, Box + 12f, ShellColors.Cream, 3f);
        Select(selected);

        // 起始位置：按高缩到装得下(不小于七成)，当前那一列居中
        float scale = Mathf.Clamp(viewHeight / bottom, 0.7f, 1f);
        float wide = full * scale, focus = spans.TryGetValue(current, out var here) ? (here.to + 0.5f) * ColumnWidth * scale : 0f;
        float left = wide <= viewWidth ? 0f : Mathf.Clamp(viewWidth * 0.55f - focus, viewWidth - wide, 0f);
        var home = new Vector2((left + wide / 2f - viewWidth / 2f) * Pane.K, (viewHeight / 2f - bottom * scale / 2f) * Pane.K);
        _view.SetContent(new Vector2(full, bottom) * Pane.K, scale, home);
        if (Views.TryGetValue(_keep, out var last)) _view.RestoreView(last.scale, last.at);

        DrawRulers(frame, shown, laneTop, laneRows, spans, tiers, current, viewWidth, viewHeight, new Vector2(full, bottom));
    }

    private static void Link(Pane body, Vector2 from, Vector2 to, Color32 color, float thick)
    {
        float startY = from.y + Box / 2f - thick / 2f, endY = to.y + Box / 2f - thick / 2f;
        if (to.x > from.x)
        {
            float startX = from.x + Box, endX = to.x;
            if (Mathf.Abs(startY - endY) < 1f)
            {
                body.Fill(startX, startY, endX - startX, thick, color);
                return;
            }
            // 贴着后一个节点拐，长线不会横穿别的节点的名字
            float turn = endX - (ColumnWidth - Box) / 2f + 2f;
            body.Fill(startX, startY, turn - startX + thick, thick, color);
            body.Fill(turn, Mathf.Min(startY, endY), thick, Mathf.Abs(startY - endY) + thick, color);
            body.Fill(turn, endY, endX - turn, thick, color);
            return;
        }
        // 同一列(或倒着的)：从左边绕一下
        float side = to.x - 12f;
        body.Fill(side, startY, from.x - side, thick, color);
        body.Fill(side, Mathf.Min(startY, endY), thick, Mathf.Abs(startY - endY) + thick, color);
        body.Fill(side, endY, to.x - side, thick, color);
    }

    private void DrawNode(Pane body, Node node, Vector2 spot)
    {
        Color32 edge = ColorOf(node.State);
        bool dim = node.State is TreeState.Locked or TreeState.Retired;
        Pane holder = body.Sub(spot.x - (ColumnWidth - Box) / 2f, spot.y - 4f, ColumnWidth, RowHeight - 6f, "Node");
        float left = (ColumnWidth - Box) / 2f;
        holder.Fill(left, 4f, Box, Box, edge);
        holder.Fill(left + 3f, 7f, Box - 6f, Box - 6f, dim ? ShellColors.Hex(0x1C1D19) : ShellColors.Shade(edge, 0.3f));
        if (node.Progress >= 0f)
        {
            holder.Fill(left + 3f, 4f + Box - 9f, Box - 6f, 6f, ShellColors.Trough);
            holder.Fill(left + 3f, 4f + Box - 9f, (Box - 6f) * Mathf.Clamp01(node.Progress), 6f, ShellColors.Cyan);
        }
        holder.Picture(node.Icon, left + 12f, node.Progress >= 0f ? 13f : 16f, 28f, 28f, dim);
        if (!string.IsNullOrEmpty(node.Mark)) holder.Text(node.Mark, left + Box - 18f, 3f, 18f, 18f, ShellColors.Gold, 13f, TextAnchor.MiddleCenter);
        holder.Text(node.Name, 1f, Box + 5f, ColumnWidth - 2f, 20f, dim ? ShellColors.Muted : node.State == TreeState.Owned ? ShellColors.Text : edge, 14f, TextAnchor.MiddleCenter);
        string id = node.Id;
        holder.Hit(2f, 0f, ColumnWidth - 4f, RowHeight - 8f, () =>
        {
            Select(id);
            _pick?.Invoke(id);
        }, node.Title ?? node.Name, node.Tip);
    }

    private void DrawRulers(Pane frame, List<Lane> lanes, Dictionary<string, float> laneTop, Dictionary<string, int> laneRows,
        SortedDictionary<int, (int from, int to)> spans, IReadOnlyDictionary<int, string> tiers, int current, float viewWidth, float viewHeight, Vector2 full)
    {
        var ruler = frame.Object.AddComponent<TreeRuler>();
        ruler.View = _view;
        ruler.Keep = at => Views[_keep] = at;
        ruler.Full = full;
        ruler.Port = new Vector2(viewWidth, viewHeight);
        Pane side = frame.Sub(2f, HeadHeight + 2f, Gutter - 2f, viewHeight, "Lanes"), head = frame.Sub(Gutter + 2f, 2f, viewWidth, HeadHeight - 2f, "Columns");
        side.Object.AddComponent<UnityEngine.UI.RectMask2D>();
        head.Object.AddComponent<UnityEngine.UI.RectMask2D>();
        foreach (Lane lane in lanes)
        {
            Pane label = side.Sub(0f, 0f, side.W, 56f, "Lane");
            label.Fill(0f, 0f, 4f, 56f, lane.Color);
            label.Picture(lane.Icon, 21f, 2f, 28f, 28f);
            label.Text(lane.Name, 4f, 32f, side.W - 4f, 22f, ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            if (!string.IsNullOrEmpty(lane.Tip)) label.Hit(0f, 0f, side.W, 56f, null, lane.Name, lane.Tip);
            ruler.Lanes.Add((label.Rect, laneTop[lane.Id] + (laneRows[lane.Id] * RowHeight + 2f * LanePad) / 2f));
        }
        foreach (KeyValuePair<int, (int from, int to)> span in spans)
        {
            if (tiers == null || !tiers.TryGetValue(span.Key, out string name)) continue;
            Pane label = head.Sub(0f, 0f, ColumnWidth, HeadHeight - 2f, "Column");
            label.Text(name, 2f, 0f, ColumnWidth - 4f, HeadHeight - 2f, span.Key == current ? ShellColors.Gold : ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            ruler.Columns.Add((label.Rect, (span.Value.from + span.Value.to + 1) / 2f * ColumnWidth));
        }
        ruler.Place();
    }
}

// 车道名、列名跟着内容层走：只挪位置不缩放；顺手记下看到哪了
internal sealed class TreeRuler : MonoBehaviour
{
    public GraphView View;
    public Vector2 Full, Port;
    public Action<(float scale, Vector2 at)> Keep;
    public readonly List<(RectTransform rect, float center)> Lanes = new(), Columns = new();
    private (float scale, Vector2 at) _last = (-1f, Vector2.zero);

    private void LateUpdate() => Place();

    public void Place()
    {
        if (View == null || View.ContentTransform == null) return;
        (float scale, Vector2 at) = View.View;
        if (Mathf.Approximately(scale, _last.scale) && at == _last.at) return;
        _last = (scale, at);
        Keep?.Invoke(_last);
        // 内容层左上角在视口里的位置(参考稿像素、y 向下)
        float left = Port.x / 2f + at.x / Pane.K - Full.x * scale / 2f, top = Port.y / 2f - at.y / Pane.K - Full.y * scale / 2f;
        foreach ((RectTransform rect, float center) in Lanes) rect.anchoredPosition = new Vector2(0f, -(top + center * scale - 28f) * Pane.K);
        float spot = -1000f;
        foreach ((RectTransform rect, float center) in Columns)
        {
            float x = left + center * scale;
            // 缩得太小时隔几个写一个，免得叠字
            bool room = x - spot >= 64f;
            rect.gameObject.SetActive(room);
            if (!room) continue;
            spot = x;
            rect.anchoredPosition = new Vector2(x * Pane.K - rect.sizeDelta.x / 2f, 0f);
        }
    }
}
