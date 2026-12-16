using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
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
//   · 页首换到「史书」：左目录、右正文，史官(玩家自己填的写作接口)照史料写成，见 ScribeDesk；
//   · 页首换到「源流」「往来」：这一国从哪来、之后各国怎么来，与诸国历年的名分(见 AnnalsPage.Origins、AnnalsPage.Ties)；
//   · 右：选中那一位的生平数字，底下两页：在位大事(按纪年分节)、一生功过(一杆秤，左功右过，末了是谥议)。
// 帝国、王国、已亡的帝国同一页，内容由 NationAnnals 归纳
public sealed partial class AnnalsPage
{
    private const int EventsPerPage = 120;
    // 君主多于这个数就不画后妃、没即位的子女，免得主干散开
    private const int KinRulers = 12;

    private readonly Action _redraw;
    private NationAnnals _annals;
    private object _subject;
    private int _selected = -1, _page;
    private string _kind;
    // 右边看的是功过还是大事；换一位君主照旧
    private bool _merits;
    private EmpireCraftHistory _pending;
    private GraphView _graph;
    // 点一下重画时世系图停在原处；换到图外的一位时挪过去
    private (float scale, Vector2 at)? _view;

    // 看史书而不是世系；史书里看的是通史还是选中那一朝
    // _whole 时 _sum 为真 = 总论，否则通史
    private bool _whole, _sum;
    // 眼下看哪一页：世系、源流、往来、史书
    private const int Lineage = 0, Origins = 1, Ties = 2, Book = 3;
    private int _tab;
    private bool _book => _tab == Book;
    private readonly ScribeDesk _desk = new();

    public AnnalsPage(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _annals = null;
        _subject = null;
        _kind = _bond = null;
        _view = null;
        _graph = null;
        _realm = _other = 0;
        _storyPage = -1;
    }

    // 下一次画时选中史册里的这一朝
    public void Pick(EmpireCraftHistory record) => _pending = record;

    // 下一次画时翻到史书的总论(亡国提示点进来)
    public void PickSummary()
    {
        _tab = Book;
        _whole = _sum = true;
    }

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
        var views = new List<(string, bool, UnityAction)> { (LM.Get("annals_lineage"), _tab == Lineage, () => SetTab(Lineage)),
            (LM.Get("annals_origins"), _tab == Origins, () => SetTab(Origins)), (LM.Get("annals_ties"), _tab == Ties, () => SetTab(Ties)), (LM.Get("scribe_book"), _book, () => SetTab(Book)) };
        if (_tab == Lineage) views.Add((LM.Get("annals_all"), _kind == null, () => Filter(null)));
        float top = RealmShell.Head(page, views.ToArray(),
            ("calendar", string.Format(LM.Get("annals_years"), _annals?.Years ?? 0), ShellColors.Text, null),
            ("crown", count.ToString(), ShellColors.Text, LM.Get("annals_rulers")),
            ("city", string.Format(LM.Get("annals_peak"), _annals?.Peak ?? 0), ShellColors.Green, null));
        float x = views.Sum(view => Pane.TextWidth(view.Item1, 15f) + 26f + 5f);
        foreach (string kind in _tab == Lineage ? NationAnnals.Kinds : Array.Empty<string>())
        {
            string id = kind;
            x += page.IconChip(IconOf(kind), x, 0f, _kind == kind, () => Filter(_kind == id ? null : id), LM.Get("annals_kind_" + kind)) + 5f;
        }
        if (_tab == Ties)
            foreach (string kind in RealmLedgerRules.Kinds)
            {
                string id = kind;
                x += page.IconChip(BondOf(kind).icon, x, 0f, _bond == kind, () => SiftBond(id), LM.Get("realm_tie_" + kind)) + 5f;
            }
        if (count == 0)
        {
            Pane empty = page.Card(0f, top, page.W, page.H - top);
            empty.Text(LM.Get("annals_none"), 0f, 0f, empty.W, empty.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        _selected = Mathf.Clamp(_selected, 0, count - 1);
        if (_tab is Origins or Ties)
        {
            if (_tab == Origins) DrawOrigins(page, top);
            else DrawTies(page, top);
            return;
        }
        DrawCurve(page.Sub(0f, top, page.W, 150f, "Curve").Style(ShellStyle.Card));
        float below = top + 158f, height = page.H - below;
        if (_book)
        {
            DrawBook(page, below, height);
            return;
        }
        string sum = string.Format(LM.Get("annals_rulers_n"), count) +
                     (_annals.Dynasties > 1 ? " · " + string.Format(LM.Get("annals_dynasties_n"), _annals.Dynasties) : "");
        DrawTree(page.Card(0f, below, 545f, height, LM.Get("annals_lineage"), "gentry", sum));
        AnnalsReign reign = _annals.Reigns[_selected];
        DrawReign(page.Card(553f, below, page.W - 553f, height, FullTitle(reign), "bamboo", $"{_selected + 1} / {count}", true), reign);
    }

    private void SetTab(int tab)
    {
        if (_tab == tab) return;
        _tab = tab;
        if (_graph != null) _view = _graph.View;
        _redraw();
    }

    // ───────── 史书 ─────────
    // 左目录：通史与各朝，写过的打勾；右边是史官的案头
    private void DrawBook(Pane page, float below, float height)
    {
        const float side = 206f, row = 53f;
        int written = _annals.Reigns.Count(reign => ScribeArchive.Get(ScribeSources.KeyOf(_annals, reign)) != null);
        Pane toc = page.Card(0f, below, side, height, LM.Get("scribe_contents"), "bamboo", $"{written} / {_annals.Reigns.Count}");
        DrawBatch(toc, toc.H - 34f);
        Pane list = toc.Scroll(0f, 0f, toc.W, toc.H - 42f, 82f + _annals.Reigns.Count * row - 5f, "annals_book");
        // 最上面两篇说整个国家：总论(兴衰得失)、全史
        foreach (bool sum in new[] { true, false })
        {
            bool picked = sum, on = _whole && _sum == sum;
            Pane cell = list.Cell(0f, sum ? 0f : 41f, list.W, 36f, on);
            cell.Icon(sum ? "governance" : "tablet", 8f, 4f);
            cell.Text(LM.Get(sum ? "scribe_summary" : "scribe_whole"), 46f, 0f, list.W - 80f, 36f, on ? ShellColors.Gold : ShellColors.Text);
            Tick(cell, sum ? ScribeSources.SummaryKey(_annals) : ScribeSources.KeyOf(_annals, null));
            cell.Hit(0f, 0f, list.W, 36f, () =>
            {
                if (on) return;
                _whole = true;
                _sum = picked;
                _redraw();
            }, LM.Get(sum ? "scribe_summary" : "scribe_whole"), LM.Get(sum ? "scribe_summary_tip" : "scribe_whole_tip"));
        }
        for (int i = 0; i < _annals.Reigns.Count; i++)
        {
            AnnalsReign reign = _annals.Reigns[i];
            int index = i;
            bool on = !_whole && i == _selected;
            Pane cell = list.Cell(0f, 82f + i * row, list.W, 48f, on);
            cell.Fill(2f, 2f, 4f, 44f, ColorOf(reign));
            cell.Text(reign.Title, 56f, 3f, list.W - 84f, 22f, ShellColors.Gold);
            cell.Text(reign.Name, 56f, 24f, list.W - 84f, 20f, ShellColors.Muted, 14f);
            Tick(cell, ScribeSources.KeyOf(_annals, reign));
            cell.Hit(0f, 0f, list.W, 48f, () =>
            {
                if (on) return;
                _whole = false;
                _selected = index;
                _page = -1;
                _redraw();
            }, $"{FullTitle(reign)} {reign.Name}", Brief(reign));
            cell.Avatar(reign.Person, 10f, 4f, 40f);
        }

        AnnalsReign chosen = _whole ? null : _annals.Reigns[_selected];
        bool summary = _whole && _sum;
        ScribeSource facts = summary ? ScribeSources.Summary(_annals) : null;
        string key = summary ? facts.Key : ScribeSources.KeyOf(_annals, chosen), book = ScribeSources.BookTitle(_annals),
            chapter = summary ? LM.Get("scribe_summary") : ScribeSources.ChapterTitle(chosen);
        Pane card = page.WholeCard(side + 8f, below, page.W - side - 8f, height, $"{book} · {chapter}", "brush", null, true);
        if (ScribeArchive.Get(key) != null) ScribeDesk.Mark(card, card.W - Pane.CardPadX, 8f);
        _desk.Key = key;
        _desk.Title = chapter;
        _desk.Spine = book;
        _desk.Facts = facts?.Facts.Count ?? ScribeSources.CountOf(_annals, chosen);
        _desk.Source = () => facts ?? ScribeSources.Of(_annals, chosen);
        _desk.Publish = () => ScribeSources.Publish(_annals);
        _desk.Subject = ScribeSources.KeyOf(_annals);
        _desk.Fallback = LM.Get("scribe_unset_annals");
        _desk.Redraw = _redraw;
        _desk.Draw(card.Sub(Pane.CardPadX, 45f, card.W - 2f * Pane.CardPadX, height - 45f - Pane.CardPadY, "Desk"), 0f);
    }

    // 一键写完历代本传：在位的不写、写过的跳过；写着时显示正写几篇、还剩几篇，可以停笔
    private void DrawBatch(Pane toc, float y)
    {
        if (HistoryScribe.Batching)
        {
            toc.Text(string.Format(LM.Get("scribe_all_writing"), HistoryScribe.BatchNow, HistoryScribe.BatchLeft), 2f, y, toc.W - 76f, 34f, ShellColors.Cyan, 15f);
            toc.Button(LM.Get("scribe_stop"), toc.W - 68f, y, 68f, 34f, HistoryScribe.StopBatch, true, true, LM.Get("scribe_stop"), LM.Get("scribe_all_stop_tip"));
            return;
        }
        NationAnnals annals = _annals;
        List<AnnalsReign> left = ScribeSources.Unwritten(annals);
        bool ready = ScribeSettings.Current.Ready;
        toc.Button(left.Count == 0 ? LM.Get("scribe_all_done") : string.Format(LM.Get("scribe_all"), left.Count), 0f, y, toc.W, 34f, () => HistoryScribe.WriteAll(left.Select(reign =>
                (ScribeSources.KeyOf(annals, reign), ScribeSources.ChapterTitle(reign), (Func<ScribeSource>)(() => ScribeSources.Of(annals, reign))))), false,
            ready && left.Count > 0, LM.Get("scribe_all_title"),
            !ready ? LM.Get("scribe_unset") : left.Count == 0 ? LM.Get("scribe_all_none") : string.Format(LM.Get("scribe_all_tip"), left.Count) +
            (ScribeSettings.Current.PieceCost is > 0d and var each ? "\n" + string.Format(LM.Get("scribe_all_cost"), "¥" + AiRulerPage.Yuan(each * left.Count)) : ""));
    }

    private void Tick(Pane cell, string key)
    {
        bool writing = HistoryScribe.Writing(key), done = ScribeArchive.Get(key) != null;
        // 正在写的：一支走动的小笔
        if (writing) IconMotion.Attach(cell.Icon("brush", cell.W - 42f, (cell.H - 22f) / 2f, 22f), IconMotion.Kind.Write);
        else if (!done && HistoryScribe.Queued(key)) cell.Text("…", cell.W - 30f, 0f, 22f, cell.H, ShellColors.Cyan, 16f, TextAnchor.MiddleCenter);
        // 没写成的：点开看缘由
        else if (HistoryScribe.FailureOf(key) != null) cell.Text("!", cell.W - 30f, 0f, 22f, cell.H, ShellColors.Red, 16f, TextAnchor.MiddleCenter);
        else cell.Text(done ? "✓" : "—", cell.W - 30f, 0f, 22f, cell.H, done ? ShellColors.Green : ShellColors.Locked, 16f, TextAnchor.MiddleCenter);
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

        float top = 98f;
        // 没有功过可称的(王国、共和国、剧本前史)只有大事
        if (reign.Merits.Count > 0 || !string.IsNullOrEmpty(reign.Record?.shi_reason))
        {
            body.Chips(0f, top, (LM.Get("annals_deeds"), !_merits, () => Turn(false)), (LM.Get("annals_merits"), _merits, () => Turn(true)));
            if (_merits)
            {
                DrawMerits(body, top + 34f, reign);
                return;
            }
        }

        List<AnnalsEvent> told = reign.Events.Where(item => _kind == null || item.Kind == _kind).ToList();
        int pages = Mathf.Max(1, (told.Count + EventsPerPage - 1) / EventsPerPage);
        if (_page < 0) _page = 0;
        _page = Mathf.Min(_page, pages - 1);
        if (pages > 1)
        {
            body.Button("‹", body.W - 110f, top, 30f, 26f, () => Turn(-1), true, _page > 0);
            body.Text($"{_page + 1} / {pages}", body.W - 78f, top, 46f, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            body.Button("›", body.W - 30f, top, 30f, 26f, () => Turn(1), true, _page + 1 < pages);
            top += 30f;
        }
        else if (reign.Merits.Count > 0 || !string.IsNullOrEmpty(reign.Record?.shi_reason)) top += 34f;
        DrawEvents(body, top, told.Skip(_page * EventsPerPage).Take(EventsPerPage).ToList());
    }

    private void Turn(int by)
    {
        _page += by;
        _redraw();
    }

    private void Turn(bool merits)
    {
        if (_merits == merits) return;
        _merits = merits;
        _redraw();
    }

    // ───────── 功过 ─────────
    private const float MeritRow = 30f, DebateH = 78f;

    private void DrawMerits(Pane body, float top, AnnalsReign reign)
    {
        List<PosthumousMerit> good = reign.Merits.Where(merit => merit.Points > 0).OrderByDescending(merit => merit.Points).ToList(),
            bad = reign.Merits.Where(merit => merit.Points < 0).OrderBy(merit => merit.Points).ToList();
        int plus = good.Sum(merit => merit.Points), minus = -bad.Sum(merit => merit.Points);
        bool debated = !string.IsNullOrEmpty(reign.Record?.shihao_name) && reign.Record.shihao_name != PosthumousNameGenerator.ScriptedTitle;
        float bottom = body.H - (debated ? DebateH : 0f);

        DrawScale(body.Sub((body.W - 408f) / 2f, top, 408f, 108f, "Scale"), plus, minus);
        body.Text(plus.ToString(), 0f, top + 34f, 60f, 28f, ShellColors.Green, 22f);
        body.Text(LM.Get("annals_merit_good"), 0f, top + 62f, 60f, 20f, ShellColors.Muted, 14f);
        body.Text(minus.ToString(), body.W - 60f, top + 34f, 60f, 28f, ShellColors.Red, 22f, TextAnchor.MiddleRight);
        body.Text(LM.Get("annals_merit_bad"), body.W - 60f, top + 62f, 60f, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        top += 110f;

        float height = bottom - top - 4f;
        Pane list = body.Scroll(0f, top, body.W, height, Mathf.Max(good.Count, bad.Count) * MeritRow);
        float column = (list.W - 8f) / 2f, most = Mathf.Max(1, reign.Merits.Select(merit => Math.Abs(merit.Points)).DefaultIfEmpty(1).Max());
        for (int i = 0; i < good.Count; i++) DrawMerit(list.Cell(0f, i * MeritRow, column, MeritRow - 3f), good[i], reign, most);
        for (int i = 0; i < bad.Count; i++) DrawMerit(list.Cell(column + 8f, i * MeritRow, column, MeritRow - 3f), bad[i], reign, most);
        if (debated) DrawDebate(body.Sub(0f, bottom, body.W, DebateH, "Debate"), reign);
    }

    private static void DrawMerit(Pane row, PosthumousMerit merit, AnnalsReign reign, float most)
    {
        bool good = merit.Points > 0;
        string name = LM.Get(ScribeSources.MeritKey(merit)), points = (good ? "+" : "-") + Math.Abs(merit.Points);
        row.Fill(2f, row.H - 5f, (row.W - 4f) * Math.Abs(merit.Points) / most, 3f, ShellColors.Hex(good ? 0x37522C : 0x5A2A22));
        row.Icon(MeritIcon(merit.Key), 4f, 0f, 26f);
        float wide = Pane.TextWidth(points, 16f) + 4f;
        row.Text(name, 36f, 0f, row.W - 44f - wide, row.H - 3f);
        row.Text(points, row.W - wide - 7f, 0f, wide, row.H - 3f, good ? ShellColors.Green : ShellColors.Red, 16f, TextAnchor.MiddleRight);
        row.Hit(0f, 0f, row.W, row.H, null, $"{name} {points}", MeritNote(merit.Key, reign.Facts));
    }

    private static string MeritIcon(string key) => key switch
    {
        "founder" => "imperial_seal", "restorer" => "sun", "expand" or "loss" => "city", "war" => "swords",
        "crushed" or "revolt_lost" => "heat_flag", "mandate" => "ding", "years" => "calendar", "controlled" => "chain", "fault" => "bamboo", _ => "crown"
    };

    // 这一条是怎么来的：只写数
    private static string MeritNote(string key, ReignFacts facts) => key switch
    {
        "expand" => $"{LM.Get("annals_cities")} {facts.Start} › {Math.Max(facts.Max, facts.End)}",
        "loss" => $"{LM.Get("annals_cities")} {(facts.KnownStart ? facts.Start : facts.Max)} › {facts.End}",
        "war" => $"{LM.Get("annals_wars")}　{facts.Won} : {facts.Lost}",
        "crushed" => $"{LM.Get("annals_rebellions")} {facts.Rebellions - facts.RebellionsLost} / {facts.Rebellions}",
        "revolt_lost" => $"{LM.Get("annals_rebellions")} {facts.RebellionsLost} / {facts.Rebellions}",
        "mandate" => $"{facts.StartMandate} › {facts.EndMandate}",
        "years" => string.Format(LM.Get("annals_years"), facts.Years),
        "fault" => string.Format(LM.Get("posthumous_merit_fault_note"), facts.Faults),
        _ => ""
    };

    // 一杆秤：横梁往重的那头倾，两盘各堆砝码(六分一块，至多九块)。画在 204 × 54 的格子上，一格两个像素
    private static void DrawScale(Pane area, int good, int bad)
    {
        const int middle = 102, arm = 66, high = 12, cord = 24;
        Color32 brass = ShellColors.Hex(0xB08A3E), dark = ShellColors.Hex(0x6E5224), light = ShellColors.Hex(0xECC870);
        void Dots(int x, int y, int width, int height, Color32 color) => area.Fill(x * 2f, y * 2f, width * 2f, height * 2f, color);
        Dots(middle - 1, 7, 3, 43, brass);
        Dots(middle + 1, 7, 1, 43, dark);
        Dots(middle - 11, 50, 23, 2, brass);
        Dots(middle - 15, 52, 31, 2, dark);

        float tilt = Mathf.Clamp((good - bad) / 6f, -9f, 9f);
        if (good != bad && Mathf.Abs(tilt) < 1f) tilt = Mathf.Sign(tilt);
        int Level(int x) => high - Mathf.RoundToInt(tilt * x / arm);
        // 横梁按高低一段一段画
        for (int from = -arm; from <= arm;)
        {
            int to = from, y = Level(from);
            while (to + 1 <= arm && Level(to + 1) == y) to++;
            Dots(middle + from, y, to - from + 1, 1, light);
            Dots(middle + from, y + 1, to - from + 1, 1, brass);
            from = to + 1;
        }
        Dots(middle - 3, 9, 7, 7, light);
        Dots(middle - 1, 11, 3, 3, dark);
        Dots(middle - 1, 4, 3, 4, light);

        void Plate(int side, int weight, Color32 color)
        {
            int x = middle + side * arm, y = Level(side * arm), plate = y + cord;
            for (int i = 0; i < 22; i++)
            {
                int spread = i * 17 / 21;
                Dots(x - spread, y + 2 + i, 1, 1, dark);
                Dots(x + spread, y + 2 + i, 1, 1, dark);
            }
            Dots(x - 19, plate, 39, 1, light);
            Dots(x - 16, plate + 1, 33, 2, brass);
            Dots(x - 11, plate + 3, 23, 1, dark);
            int blocks = weight <= 0 ? 0 : Mathf.Min(9, Mathf.CeilToInt(weight / 6f));
            for (int row = 0; blocks > 0; row++)
            {
                int count = Mathf.Min(4 - row, blocks);
                blocks -= count;
                for (int i = 0; i < count; i++)
                {
                    int left = x - count * 4 + i * 8, floor = plate - 1 - row * 4;
                    Dots(left, floor - 3, 7, 4, ShellColors.Shade(color, 0.55f));
                    Dots(left, floor - 3, 6, 3, color);
                }
            }
        }
        Plate(-1, good, ShellColors.Green);
        Plate(1, bad, ShellColors.Red);
    }

    // 谥议：朝臣所拟 → 嗣君(或权臣)定夺 → 定谥；后世改过的，画旧谥 → 改谥
    private void DrawDebate(Pane area, AnnalsReign reign)
    {
        EmpireCraftHistory record = reign.Record;
        bool revised = !string.IsNullOrEmpty(record.shi_former), overruled = !revised && !string.IsNullOrEmpty(record.shi_draft);
        string settled = LM.Get(record.shihao_name), draft = revised ? record.shi_former.Split('·').Last().Trim() : overruled ? LM.Get(record.shi_draft) : settled;
        string lean = revised ? "revised" : overruled ? record.shi_lean : "agreed";
        area.Fill(0f, 0f, area.W, 2f, ShellColors.Rule);

        float Tile(string text, string caption, bool final, float x, bool right)
        {
            float size = text.Length > 3 ? 18f : 25f, width = Mathf.Clamp(Pane.TextWidth(text, size) + 20f, 46f, 130f), left = right ? x - width : x;
            Pane tile = area.Sub(left, 8f, width, 46f, "Shi").Style(final ? ShellStyle.CellOn : ShellStyle.Cell);
            if (final) tile.Fill(2f, 2f, width - 4f, 42f, ShellColors.Hex(0x7D241B));
            tile.Text(text, 2f, 0f, width - 4f, 46f, final ? ShellColors.Hex(0xFFEFC4) : ShellColors.Muted, size, TextAnchor.MiddleCenter);
            area.Text(caption, left - 20f, 55f, width + 40f, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return width;
        }
        float first = Tile(draft, LM.Get(revised ? "posthumous_board_former" : "posthumous_board_draft"), false, 0f, false) + 10f;
        float last = area.W - Tile(settled, LM.Get("posthumous_board_final"), true, area.W, true) - 10f, middle = (first + last) / 2f;
        Color32 line = ShellColors.Hex(0x8D8468);
        area.Fill(first, 31f, middle - 28f - first, 2f, line);
        area.Fill(middle + 28f, 31f, last - 10f - middle - 28f, 2f, line);
        area.Text("›", last - 10f, 20f, 12f, 24f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
        area.Text(LM.Get("posthumous_board_" + lean), middle - 60f, 55f, 120f, 20f,
            lean == "agreed" || lean == "filial" ? ShellColors.Green : revised ? ShellColors.Gold : ShellColors.Red, 14f, TextAnchor.MiddleCenter);

        string note = string.IsNullOrEmpty(record.shi_reason) ? "" : LM.Get(record.shi_reason);
        if (revised) note += (note.Length > 0 ? "\n" : "") + LM.Get("posthumous_board_former") + " " + record.shi_former;
        area.Hit(0f, 2f, area.W, area.H - 2f, null, $"{FullTitle(reign)} · {settled}", note);
        // 点头像看人，放在悬停层上头
        AnnalsReign heir = _annals.Reigns.SkipWhile(other => other != reign).Skip(1).FirstOrDefault();
        if (revised || lean == "minister" || heir == null) area.Icon(lean == "minister" ? "minister" : "brush", middle - 18f, 10f, 36f);
        else area.Avatar(heir.Person, middle - 21f, 9f, 42f);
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
