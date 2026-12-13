using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国史(用户 2026-12-13 "君主世系改成国家历史吧""现在我想看详细的国家历史还得去个人里面一个个点开看")：一页看完一国的来龙去脉。
//   · 上：城数随年起落，各朝一色，大事标在曲线上，底下一段一位君主(宽窄按在位年数)；
//   · 左：世系，分朝代铺底；君主大卡，后妃与没即位的子女画小像，去世的压黑；可拖、滚轮缩放；
//   · 右：选中那一位的生平数字与在位大事，按纪年分节。
// 帝国、王国、已亡的帝国同一页，内容由 NationAnnals 归纳
public sealed class AnnalsPage
{
    private const int EventsPerPage = 120;
    // 君主多于这个数就不画后妃、没即位的子女，免得主干散开
    private const int KinRulers = 12;

    private readonly Action _redraw;
    private NationAnnals _annals;
    private object _subject;
    private int _selected = -1, _page;
    private string _kind;
    private EmpireCraftHistory _pending;
    private GraphView _graph;
    // 点一下重画时世系图停在原处；换到图外的一位时挪过去
    private (float scale, Vector2 at)? _view;

    public AnnalsPage(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _annals = null;
        _subject = null;
        _kind = null;
        _view = null;
        _graph = null;
    }

    // 下一次画时选中史册里的这一朝
    public void Pick(EmpireCraftHistory record) => _pending = record;

    public void Draw(RealmShell shell, Kingdom realm) => Draw(shell, realm, () => NationAnnals.Of(realm));

    public void Draw(RealmShell shell, object subject, Func<NationAnnals> read)
    {
        if (_annals == null || !ReferenceEquals(_subject, subject))
        {
            _subject = subject;
            _annals = read();
            _view = null;
            _selected = (_annals?.Reigns.Count ?? 0) - 1;
            _page = -1;
        }
        else if (_graph != null) _view = _graph.View;
        _graph = null;
        if (_pending != null && _annals != null)
        {
            int at = _annals.Reigns.FindIndex(reign => reign.Record == _pending);
            if (at >= 0) _selected = at;
            _pending = null;
            _view = null;
            _page = -1;
        }

        Pane page = shell.OpenPage();
        int count = _annals?.Reigns.Count ?? 0;
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get("annals_all"), _kind == null, () => Filter(null)) },
            ("calendar", string.Format(LM.Get("annals_years"), _annals?.Years ?? 0), ShellColors.Text, null),
            ("crown", count.ToString(), ShellColors.Text, LM.Get("annals_rulers")),
            ("city", string.Format(LM.Get("annals_peak"), _annals?.Peak ?? 0), ShellColors.Green, null));
        float x = Pane.TextWidth(LM.Get("annals_all"), 15f) + 26f + 5f;
        foreach (string kind in NationAnnals.Kinds)
        {
            string id = kind;
            x += page.IconChip(IconOf(kind), x, 0f, _kind == kind, () => Filter(_kind == id ? null : id), LM.Get("annals_kind_" + kind)) + 5f;
        }
        if (count == 0)
        {
            Pane empty = page.Card(0f, top, page.W, page.H - top);
            empty.Text(LM.Get("annals_none"), 0f, 0f, empty.W, empty.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        _selected = Mathf.Clamp(_selected, 0, count - 1);
        DrawCurve(page.Sub(0f, top, page.W, 150f, "Curve").Style(ShellStyle.Card));
        float below = top + 158f, height = page.H - below;
        string sum = string.Format(LM.Get("annals_rulers_n"), count) +
                     (_annals.Dynasties > 1 ? " · " + string.Format(LM.Get("annals_dynasties_n"), _annals.Dynasties) : "");
        DrawTree(page.Card(0f, below, 545f, height, LM.Get("annals_lineage"), "gentry", sum));
        AnnalsReign reign = _annals.Reigns[_selected];
        DrawReign(page.Card(553f, below, page.W - 553f, height, FullTitle(reign), "bamboo", $"{_selected + 1} / {count}", true), reign);
    }

    private void Filter(string kind)
    {
        _kind = kind;
        _page = -1;
        _redraw();
    }

    private void Select(int index, bool follow)
    {
        if (index == _selected) return;
        _selected = index;
        _page = -1;
        if (follow) _view = null;
        // _view 已按要不要跟过去定好，别在重画时又取回来
        else if (_graph != null) _view = _graph.View;
        if (follow) _graph = null;
        _redraw();
    }

    private static string IconOf(string kind) => kind switch
    {
        NationAnnals.Throne => "crown",
        NationAnnals.War => "swords",
        NationAnnals.Land => "city",
        NationAnnals.Diplomacy => "envoy",
        NationAnnals.Institution => "palace",
        _ => "people"
    };

    // 朝代名短的冠在前头(楚太宗)
    private static string FullTitle(AnnalsReign reign)
    {
        string dynasty = reign.Dynasty.TrimStart('\u0001');
        return dynasty.Length is > 0 and <= 2 && reign.Record != null && !reign.Current && !reign.Title.StartsWith(dynasty, StringComparison.Ordinal)
            ? dynasty + reign.Title : reign.Title;
    }

    // 一朝的底色：照那时的国旗
    private Color32 ColorOf(AnnalsReign reign) =>
        reign.Flag != null ? ShellArt.Nation(reign.Flag) : ShellArt.Nation(_annals.Kingdom);

    private static Sprite FlagOf(AnnalsReign reign) => reign.Flag == null ? null : KingdomFlagSystem.PictureOf(reign.Flag, false);

    // ───────── 城数起落 ─────────
    private void DrawCurve(Pane card)
    {
        const float width = 974f, height = 96f, step = 4f;
        Pane area = card.Sub(12f, 9f, width, height + 32f, "CurveBody");
        float years = Mathf.Max(0.5f, _annals.Reigns[_annals.Reigns.Count - 1].To), full = Mathf.Max(3f, _annals.Peak) * 1.06f;
        float X(float at) => Mathf.Clamp01(at / years) * width;
        float Top(float cities) => height - Mathf.Max(2f, cities / full * (height - 8f));

        for (float line = 0f; line < height; line += 24f)
            for (float at = 0f; at < width; at += 16f) area.Fill(at, line, 8f, 2f, ShellColors.Alpha(ShellColors.Rule, 0.6f));

        var tops = new float[Mathf.CeilToInt(width / step)];
        int point = 0, turn = 0;
        List<(float at, int cities)> points = _annals.Cities;
        Color32 color = ColorOf(_annals.Reigns[0]);
        for (int i = 0; i < tops.Length; i++)
        {
            float at = (i + 0.5f) * step / width * years;
            while (turn + 1 < _annals.Reigns.Count && _annals.Reigns[turn + 1].From <= at)
                if (_annals.Reigns[++turn].Dynasty != _annals.Reigns[turn - 1].Dynasty) color = ColorOf(_annals.Reigns[turn]);
            while (point + 1 < points.Count && points[point + 1].at <= at) point++;
            float cities = points.Count == 0 ? 0f : points[point].cities;
            if (point + 1 < points.Count && points[point].at <= at)
                cities = Mathf.Lerp(cities, points[point + 1].cities, Mathf.InverseLerp(points[point].at, points[point + 1].at, at));
            float y = tops[i] = Mathf.Round(Top(cities) / 2f) * 2f;
            area.Fade(i * step, y, step, height - y, color, ShellColors.Shade(color, 0.45f), false);
            area.Fill(i * step, y, step, 2f, ShellColors.Shade(color, 1.6f));
        }

        string dynasty = null;
        for (int i = 0; i < _annals.Reigns.Count; i++)
        {
            AnnalsReign reign = _annals.Reigns[i];
            int index = i;
            float left = X(reign.From), right = i + 1 < _annals.Reigns.Count ? X(_annals.Reigns[i + 1].From) : width;
            if (i > 0)
            {
                float y = tops[Mathf.Clamp((int)(left / step), 0, tops.Length - 1)];
                area.Fill(left - 1f, y, 2f, height - y, ShellColors.Edge);
            }
            if (reign.Dynasty != dynasty)
            {
                dynasty = reign.Dynasty;
                if (FlagOf(reign) is Sprite flag && left < width - 50f) area.Picture(flag, left + 4f, 1f, 44f, 32f);
            }
            // 太窄的让一道缝，不写字
            Pane band = area.Sub(left, height + 4f, Mathf.Max(3f, right - left - 2f), 26f, "Band").Style(i == _selected ? ShellStyle.CellOn : ShellStyle.Cell);
            band.Fill(0f, 23f, band.W, 3f, ColorOf(reign));
            if (band.W >= Pane.TextWidth(reign.Title, 14f) + 8f)
                band.Text(reign.Title, 2f, 0f, band.W - 4f, 23f, i == _selected ? ShellColors.Gold : ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            area.Hit(left, 34f, right - left, height - 4f, () => Select(index, true), $"{FullTitle(reign)} {reign.Name}", Brief(reign));
        }

        foreach ((AnnalsEvent told, int reign) in Landmarks(width, X))
        {
            float at = X(told.At), y = Mathf.Clamp(tops[Mathf.Clamp((int)(at / step), 0, tops.Length - 1)] - 30f, 0f, height - 30f);
            area.Icon(IconOf(told.Kind), Mathf.Clamp(at - 14f, 0f, width - 28f), y);
            area.Hit(Mathf.Clamp(at - 14f, 0f, width - 28f), y, 28f, 28f, () => Select(reign, true), $"{told.Era} {told.Month}".Trim(), told.Text + Moves(told, 99));
        }
    }

    private string Brief(AnnalsReign reign)
    {
        string text = string.Format(LM.Get("annals_span"), (int)reign.From + 1, Mathf.Max((int)reign.From + 1, (int)reign.To));
        if (reign.Relation.Length > 0) text += " · " + reign.Relation;
        if (reign.EndCities >= 0)
            text += "\n" + LM.Get("annals_cities") + " " + (reign.StartCities >= 0 ? reign.StartCities + " › " : "") + reign.EndCities;
        return text;
    }

    // 标在曲线上的大事：得失城池多的、非正常继位的；筛了类别就只挑那一类。挨得太近的只留大的
    private List<(AnnalsEvent told, int reign)> Landmarks(float width, Func<float, float> x)
    {
        var all = new List<(AnnalsEvent told, int reign, int score)>();
        for (int i = 0; i < _annals.Reigns.Count; i++)
        {
            AnnalsReign reign = _annals.Reigns[i];
            bool crowned = false;
            foreach (AnnalsEvent told in reign.Events)
            {
                if (_kind != null && told.Kind != _kind) continue;
                int score = 2 * (told.Gained.Count + told.Lost.Count) + (told.Kind == NationAnnals.War ? 1 : 0);
                if (told.Kind == NationAnnals.Throne && !crowned)
                {
                    crowned = true;
                    if (reign.Flagged || i > 0 && reign.Dynasty != _annals.Reigns[i - 1].Dynasty) score += 8;
                }
                if (score >= (_kind == null ? 3 : 0)) all.Add((told, i, score));
            }
        }
        var taken = new List<float>();
        var marks = new List<(AnnalsEvent, int)>();
        foreach ((AnnalsEvent told, int reign, int _) in all.OrderByDescending(item => item.score))
        {
            float at = x(told.At);
            if (taken.Any(other => Mathf.Abs(other - at) < 44f)) continue;
            taken.Add(at);
            marks.Add((told, reign));
            if (marks.Count >= 12) break;
        }
        return marks;
    }

    // ───────── 世系 ─────────
    private const float CardW = 162f, CardH = 74f, MiniW = 58f, RowStep = 106f, Elbow = 90f, TreeTop = 54f, Pad = 8f, TreeGap = 22f;
    private static readonly Color32 Blood = ShellColors.Hex(0x8D8468), Wedlock = ShellColors.Hex(0x7B5F7F);

    private void DrawTree(Pane body)
    {
        List<AnnalsReign> reigns = _annals.Reigns;
        var tree = new LineageTree(reigns.Select(reign => reign.Identity).ToList(), true);
        bool kin = tree.Rulers.Distinct().Count() <= KinRulers;
        var consorts = new Dictionary<LineageTree.Node, PersonalClanIdentity>();
        if (kin)
        {
            var known = new HashSet<long>(tree.All.Where(node => node.Identity != null).Select(node => node.Identity.id));
            foreach (LineageTree.Node node in tree.Rulers.Distinct().Where(node => node.Identity != null).ToList())
            {
                PersonalClanIdentity spouse = node.Identity.lover.identity > 0 ? SpecificClanManager.getPerson(node.Identity.lover.identity) : null;
                if (spouse != null && !known.Contains(spouse.id)) consorts[node] = spouse;
                foreach (PersonalClanIdentity child in SpecificClanManager.getChildren(node.Identity).Select(pair => pair.Item2)
                             .Where(child => child != null && child.sex == ActorSex.Male && !known.Contains(child.id)).OrderBy(LineageTree.Birth).Take(2))
                {
                    known.Add(child.id);
                    node.Children.Add(new LineageTree.Node { Identity = child, Parent = node });
                }
            }
        }
        tree.Arrange(node =>
        {
            node.Left = (node.Ruler ? CardW : MiniW) / 2f;
            node.Right = node.Left + (consorts.ContainsKey(node) ? MiniW + 6f : 0f);
        }, 12f, TreeGap);

        float width = Mathf.Max(body.W, tree.Width + 2f * Pad), height = Mathf.Max(body.H, TreeTop + tree.Rows * RowStep);
        float shift = (width - tree.Width) / 2f;
        _graph = GraphView.Create(body.Rect, new Vector2(body.W, body.H) * Pane.K, GraphOrientation.Vertical, Color.clear, "AnnalsTree");
        Pane canvas = Pane.Create(_graph.ContentTransform, 0f, 0f, width, height, "Tree");
        float X(LineageTree.Node node) => shift + node.X;
        float Y(LineageTree.Node node) => TreeTop + node.Depth * RowStep;

        // 分朝代铺底、挂旗：几棵树挨着排，同一朝的并成一块
        var bands = new List<(AnnalsReign reign, float left, float right)>();
        foreach (LineageTree.Node root in tree.Roots)
        {
            float left = float.MaxValue, right = 0f;
            foreach (LineageTree.Node node in Below(root))
            {
                left = Mathf.Min(left, X(node) - node.Left);
                right = Mathf.Max(right, X(node) + node.Right);
            }
            AnnalsReign first = reigns[LineageTree.FirstOrder(root)];
            if (bands.Count > 0 && bands[bands.Count - 1].reign.Dynasty == first.Dynasty) bands[bands.Count - 1] = (bands[bands.Count - 1].reign, bands[bands.Count - 1].left, right);
            else bands.Add((first, left, right));
        }
        for (int i = 0; i < bands.Count; i++)
        {
            float left = i == 0 ? 0f : (bands[i - 1].right + bands[i].left) / 2f + 2f;
            float right = i + 1 < bands.Count ? (bands[i].right + bands[i + 1].left) / 2f - 2f : width;
            Color32 tone = ColorOf(bands[i].reign);
            canvas.Fade(left, 0f, right - left, height, ShellColors.Alpha(tone, 0.28f), ShellColors.Alpha(tone, 0.08f), false);
            if (FlagOf(bands[i].reign) is Sprite flag) canvas.Picture(flag, left + 8f, 5f, 62f, 45f);
        }

        // 连线
        foreach (LineageTree.Node node in tree.All.Where(node => node.Children.Count > 0))
        {
            float x = X(node), y = Y(node), middle = y + Elbow, bottom = y + (node.Ruler ? CardH : 56f);
            bool chained = node.Children[0].Chained;
            Color32 color = chained ? ShellColors.Alpha(Blood, 0.45f) : Blood;
            float first = Mathf.Min(x, node.Children.Min(X)), last = Mathf.Max(x, node.Children.Max(X));
            canvas.Fill(x - 1f, bottom, 3f, middle - bottom, color);
            canvas.Fill(first - 1f, middle, last - first + 3f, 3f, color);
            foreach (LineageTree.Node child in node.Children) canvas.Fill(X(child) - 1f, middle, 3f, y + RowStep - middle, color);
        }
        // 查不到血缘的前后两位：一条相承的金线
        foreach ((LineageTree.Node from, LineageTree.Node to) in tree.Succession)
        {
            Color32 color = ShellColors.Alpha(ShellColors.Gold, 0.7f);
            float start = X(from) + CardW / 2f, y1 = Y(from) + CardH / 2f, end = X(to) - CardW / 2f, y2 = Y(to) + CardH / 2f, turn = end - 10f;
            canvas.Fill(Mathf.Min(start, turn), y1, Mathf.Abs(turn - start) + 2f, 2f, color);
            canvas.Fill(turn, Mathf.Min(y1, y2), 2f, Mathf.Abs(y2 - y1) + 2f, color);
            canvas.Fill(turn, y2, end - turn, 2f, color);
        }

        LineageTree.Node chosen = tree.Rulers[_selected];
        foreach (LineageTree.Node node in tree.All)
        {
            float x = X(node), y = Y(node);
            if (!node.Ruler)
            {
                DrawMini(canvas, node.Identity, x - MiniW / 2f, y, node.Identity.name, LineageTree.AncestorTitle(node.Identity));
                continue;
            }
            if (consorts.TryGetValue(node, out PersonalClanIdentity spouse))
            {
                canvas.Fill(x + CardW / 2f, y + 28f, 12f, 3f, Wedlock);
                DrawMini(canvas, spouse, x + CardW / 2f + 6f, y + 9f, spouse.name, LM.Get("annals_consort"));
            }
            DrawRuler(canvas, node == chosen ? _selected : node.Order, x - CardW / 2f, y, node == chosen);
        }

        Place(body, width, height, X(chosen), Y(chosen) + CardH / 2f);
    }

    private static IEnumerable<LineageTree.Node> Below(LineageTree.Node node) => new[] { node }.Concat(node.Children.SelectMany(Below));

    // 一开始装得下就全放下，装不下缩到还看得清为止，对准选中的那一位
    private void Place(Pane body, float width, float height, float x, float y)
    {
        Vector2 view = new Vector2(body.W, body.H) * Pane.K, content = new Vector2(width, height) * Pane.K;
        float scale = Mathf.Clamp(Mathf.Min(view.x / content.x, view.y / content.y), 0.7f, 1f);
        float Aim(float at, float all, float room) =>
            all * scale <= room + 0.5f ? 0f : Mathf.Clamp((all / 2f - at) * scale, -(all * scale - room) / 2f, (all * scale - room) / 2f);
        float down = content.y * scale <= view.y + 0.5f ? (view.y - content.y * scale) / 2f : -Aim(y * Pane.K, content.y, view.y);
        _graph.SetClampMargin(new Vector2(CardW, CardH) * Pane.K);
        _graph.SetContent(content, scale, new Vector2(Aim(x * Pane.K, content.x, view.x), down));
        if (_view.HasValue) _graph.RestoreView(_view.Value.scale, _view.Value.at);
    }

    private void DrawRuler(Pane canvas, int index, float x, float y, bool on)
    {
        AnnalsReign reign = _annals.Reigns[index];
        Pane card = canvas.Sub(x, y, CardW, CardH, "Ruler").Style(on ? ShellStyle.CellOn : ShellStyle.Cell);
        card.Fill(2f, 2f, 5f, CardH - 4f, ColorOf(reign));
        string years = string.Format(LM.Get("annals_years_short"), reign.Years);
        float yearsWidth = Pane.TextWidth(years, 13f) + 2f, text = CardW - 70f - 6f;
        card.Text(reign.Title, 70f, 5f, text - yearsWidth, 22f, ShellColors.Gold, 17f);
        card.Text(years, CardW - yearsWidth - 6f, 5f, yearsWidth, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        card.Text(reign.Name, 70f, 27f, text, 20f, ShellColors.Text, 14f);
        card.Text(reign.Relation, 70f, 48f, text, 20f, reign.Flagged ? ShellColors.Red : ShellColors.Cyan, 13f);
        card.Hit(0f, 0f, CardW, CardH, () => Select(index, false), $"{FullTitle(reign)} {reign.Name}", Brief(reign));
        // 头像在上头：点头像看人
        card.Avatar(reign.Person, 11f, 10f, 54f);
    }

    private static void DrawMini(Pane canvas, PersonalClanIdentity person, float x, float y, string name, string role)
    {
        Pane mini = canvas.Sub(x, y, MiniW, 58f, "Kin");
        mini.Hit(0f, 38f, MiniW, 20f, null, name, role);
        mini.Avatar(PersonView.Of(person), (MiniW - 38f) / 2f, 0f, 38f);
        mini.Text(name, 0f, 39f, MiniW, 17f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
    }

    // ───────── 选中那一位 ─────────
    private void DrawReign(Pane body, AnnalsReign reign)
    {
        body.Avatar(reign.Person, 0f, 0f, 84f);
        string span = string.Format(LM.Get("annals_span"), (int)reign.From + 1, Mathf.Max((int)reign.From + 1, (int)reign.To));
        float spanWidth = Pane.TextWidth(span, 14f) + 2f, titleWidth = Mathf.Min(150f, Pane.TextWidth(reign.Title, 20f) + 4f);
        body.Text(reign.Title, 96f, 0f, titleWidth, 28f, ShellColors.Gold, 20f);
        body.Text(reign.Name, 96f + titleWidth + 8f, 2f, body.W - 96f - titleWidth - spanWidth - 16f, 26f);
        body.Text(span, body.W - spanWidth, 2f, spanWidth, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        string line = string.Join(" · ", new[] { reign.Posthumous, reign.Era, reign.Relation }.Where(part => !string.IsNullOrWhiteSpace(part)));
        body.Text(line, 96f, 28f, body.W - 96f, 24f, reign.Flagged ? ShellColors.Orange : ShellColors.Muted, 14f);

        float x = 96f;
        void Fact(string icon, string text, Color32 color, string tip)
        {
            float width = body.IconText(icon, text, x, 54f, color, 16f, body.W - x - 31f);
            body.Hit(x, 54f, width, 28f, null, tip);
            x += width + 12f;
        }
        if (reign.EndCities >= 0)
            Fact("city", reign.StartCities >= 0 ? $"{reign.StartCities} › {reign.EndCities}" : reign.EndCities.ToString(),
                reign.StartCities > reign.EndCities ? ShellColors.Red : ShellColors.Green, LM.Get("annals_cities"));
        if (reign.Won >= 0)
        {
            Fact("swords", $"<color={ShellColors.Tag(ShellColors.Green)}>{reign.Won}</color> : <color={ShellColors.Tag(ShellColors.Red)}>{reign.Lost}</color>",
                ShellColors.Text, LM.Get("annals_wars"));
            Fact("heat_flag", reign.Rebellions.ToString(), reign.Rebellions > 0 ? ShellColors.Orange : ShellColors.Text, LM.Get("annals_rebellions"));
        }
        PersonalClanIdentity spouse = reign.Identity?.lover.identity > 0 ? SpecificClanManager.getPerson(reign.Identity.lover.identity) : null;
        if (spouse != null && body.W - x > 80f) Fact("phoenix", spouse.name, ShellColors.Text, LM.Get("annals_consort"));
        body.Fill(0f, 92f, body.W, 2f, ShellColors.Rule);

        List<AnnalsEvent> told = reign.Events.Where(item => _kind == null || item.Kind == _kind).ToList();
        int pages = Mathf.Max(1, (told.Count + EventsPerPage - 1) / EventsPerPage);
        if (_page < 0) _page = 0;
        _page = Mathf.Min(_page, pages - 1);
        float top = 98f;
        if (pages > 1)
        {
            body.Button("‹", body.W - 110f, top, 30f, 26f, () => Turn(-1), true, _page > 0);
            body.Text($"{_page + 1} / {pages}", body.W - 78f, top, 46f, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            body.Button("›", body.W - 30f, top, 30f, 26f, () => Turn(1), true, _page + 1 < pages);
            top += 30f;
        }
        DrawEvents(body, top, told.Skip(_page * EventsPerPage).Take(EventsPerPage).ToList());
    }

    private void Turn(int by)
    {
        _page += by;
        _redraw();
    }

    private void DrawEvents(Pane body, float top, List<AnnalsEvent> told)
    {
        float height = body.H - top;
        if (told.Count == 0)
        {
            body.Text(LM.Get("annals_no_events"), 0f, top, body.W, height, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        const float textX = 37f, monthWidth = 42f;
        float textWidth = body.W - 14f - textX - monthWidth, total = 0f;
        string era = null;
        var rows = new List<(AnnalsEvent told, bool header, float at, float text, string moves)>();
        foreach (AnnalsEvent item in told)
        {
            bool header = item.Era != era && item.Era.Length > 0;
            if (header) era = item.Era;
            string moves = Moves(item, 6).Trim('\n');
            float text = item.Text.Length == 0 ? 0f : Mathf.Ceil(PixelLabel.HeightOf(item.Text, 16f * Pane.K, textWidth * Pane.K) / Pane.K);
            rows.Add((item, header, total, text, moves));
            total += (header ? 25f : 0f) + Mathf.Max(30f, text + (moves.Length > 0 ? 20f : 0f)) + 6f;
        }
        Pane list = body.Scroll(0f, top, body.W, height, total);
        foreach ((AnnalsEvent item, bool header, float at, float text, string moves) in rows)
        {
            float y = at;
            if (header)
            {
                float width = Mathf.Min(list.W - 40f, Pane.TextWidth(item.Era, 14f) + 4f);
                list.Text(item.Era, 0f, y, width, 23f, ShellColors.Cyan, 14f);
                list.Fill(width + 6f, y + 11f, list.W - width - 10f, 2f, ShellColors.Rule);
                y += 25f;
            }
            list.Icon(IconOf(item.Kind), 2f, y);
            if (text > 0f) list.Text(item.Text, textX, y + (text < 24f ? 4f : 0f), textWidth, text, null, 16f, TextAnchor.UpperLeft, true);
            if (moves.Length > 0) list.Text(moves, textX, y + Mathf.Max(text + (text < 24f ? 3f : 0f), 0f), textWidth, 19f, null, 14f);
            list.Text(item.Month, textX + textWidth, y, monthWidth - 2f, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            if (item.ActorId > 0)
            {
                long id = item.ActorId;
                list.Hit(0f, y, list.W, Mathf.Max(28f, text), () => Show(id));
            }
        }
    }

    private static void Show(long id)
    {
        PersonView person = PersonView.Of(id, -1L);
        if (person.Exists) ShellPeople.Open(person);
    }

    // 得城绿、失城红；太多的只写前几座
    private static string Moves(AnnalsEvent told, int most)
    {
        string Names(List<string> names, string sign, Color32 color) => names.Count == 0 ? ""
            : $"<color={ShellColors.Tag(color)}>" + string.Join(" ", names.Take(most).Select(name => sign + name)) +
              (names.Count > most ? " …" + names.Count : "") + "</color>";
        string gained = Names(told.Gained, "+", ShellColors.Green), lost = Names(told.Lost, "-", ShellColors.Red);
        return gained.Length + lost.Length == 0 ? "" : "\n" + gained + (gained.Length > 0 && lost.Length > 0 ? " " : "") + lost;
    }
}
