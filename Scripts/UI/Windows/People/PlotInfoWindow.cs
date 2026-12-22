using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 谋划窗口(参考稿 Tasks/ui-mockups/plot-window.png；原版谋划窗口改道到这里，见 PlotWindowRedirectPatch)。
//   此谋     → 谋局(主谋 → 进度 → 对象)、同谋、事由、成败、处置(促成、挫败)
//   天下谋划 → 眼下在办的原版谋划，点了换着看
// 只管还照原版走的那些谋划(起事、夺位之类)；模组自己的谋划在国情窗口的谋划页(SchemePage)，两处不合并。
// 谋划怎么推进照原版，这里只看；「促成」把进度拉满让原版自己了结，「挫败」走原版的撤下。
public class PlotInfoWindow : ShellWindow<PlotInfoWindow>
{
    private const string This = "plot_nav_this", All = "plot_nav_all";
    private static readonly (float at, string label)[] Stages = { (0f, "plot_stage_start"), (0.5f, "plot_stage_gather"), (1f, "plot_stage_strike") };

    private static Plot _pendingPlot;
    private static string _pendingPage = This;

    private Plot _plot;
    private string _page = This;

    public static bool Open(Plot plot)
    {
        if (!Alive(plot)) return false;
        _pendingPlot = plot;
        _pendingPage = This;
        ScrollWindow.showWindow(nameof(PlotInfoWindow));
        return true;
    }

    private static bool Alive(Plot plot) => plot?.data != null && !plot.isRekt() && plot.getAsset() != null;

    protected override void OnOpen()
    {
        _plot = _pendingPlot;
        _page = _pendingPage;
    }

    private static List<Plot> Running() => (World.world?.plots?.list ?? new List<Plot>()).Where(plot => Alive(plot) && plot.isActive()).ToList();

    // 手改过名字的照改的(见 MetaRename)，其余写这类谋划的名目
    private static string NameOf(Plot plot) =>
        plot.data.custom_name && !string.IsNullOrWhiteSpace(plot.data.name) ? plot.data.name : LM.Get(plot.getAsset().getLocaleID());

    private static string Plain(string text) => string.IsNullOrEmpty(text) ? "" : Regex.Replace(text, "<[^>]+>", "");

    private static string Reason(Plot plot)
    {
        PlotAsset asset = plot.getAsset();
        string text = null;
        try { text = asset.get_formatted_description?.Invoke(plot); }
        catch (Exception) { }
        if (string.IsNullOrWhiteSpace(text)) text = LM.Get(asset.getDescriptionID());
        return Plain(text);
    }

    private static List<Actor> Supporters(Plot plot)
    {
        Actor author = plot.getAuthor();
        return plot.units.Where(actor => actor?.data != null && actor.isAlive() && actor != author).ToList();
    }

    protected override void DrawRail()
    {
        bool known = Alive(_plot);
        Actor author = known ? _plot.getAuthor() : null;
        Plot plot = _plot;
        var head = new RealmShell.RailHead
        {
            Rename = known ? text =>
            {
                if (MetaRename.Apply(plot, text, NameOf(plot))) Refresh();
            } : null,
            Centered = true, Icon = (known ? _plot.getSprite() : null) ?? ShellArt.Icon("brush"), Nation = ShellArt.DefaultNation,
            Name = known ? NameOf(_plot) : LM.Get(All),
            Line = known ? string.Format(LM.Get("plot_rail_line"), author != null && author.isAlive() ? author.getName() : _plot.data.founder_name) : null,
            Foot = new List<(Sprite, string, UnityAction, string)>()
        };
        if (known) head.Foot.Add((ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => PlotWindowRedirectPatch.OpenVanilla(_plot), null));
        RailNavItem Item(string id, string icon, int count = 0) => new()
        {
            Id = id, Label = LM.Get(id), Icon = ShellArt.Icon(icon), Open = () => Go(id), Count = count > 0 ? count.ToString() : null, Visible = known || id == All
        };
        Shell.DrawRail(head, _page, new[] { Item(This, "brush"), Item(All, "compass", Running().Count) });
    }

    protected override void DrawPage(Pane page)
    {
        if (!Alive(_plot)) _page = All;
        if (_page == All) DrawAll(page);
        else DrawThis(page);
    }

    private void Go(string page)
    {
        _pendingPage = _page = page;
        Refresh();
    }

    private void Switch(Plot plot)
    {
        _pendingPlot = _plot = plot;
        Go(This);
    }

    // ───────── 此谋 ─────────
    private void DrawThis(Pane page)
    {
        List<Actor> supporters = Supporters(_plot);
        int room = Mathf.Max(1, _plot.getMaxSupporters());
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("people", string.Format(LM.Get("plot_supporters_value"), supporters.Count, room), ShellColors.Gold, LM.Get("plot_supporters")),
            ("swords", string.Format(LM.Get("plot_power_value"), _plot.getPower()), ShellColors.Text, LM.Get("plot_power_tip")),
            ("calendar", _plot.getFoundedDate(), ShellColors.Text, LM.Get("plot_started")));

        const float board = 226f, side = 330f;
        DrawBoard(page.Card(0f, top, page.W, board, LM.Get("plot_board"), "brush", _plot.isActive() ? null : LM.Get("plot_over")));
        float below = top + board + 8f, tall = page.H - below, x = page.W - side;
        DrawSupporters(page.Card(0f, below, page.W - side - 8f, tall, LM.Get("plot_supporters"), "people", $"{supporters.Count} / {room}"), supporters, room);

        string reason = Reason(_plot);
        const float why = 126f, odds = 132f;
        Pane text = page.Card(x, below, side, why, LM.Get("plot_reason"), "tablet");
        text.Text(reason, 0f, 0f, text.W, text.H, ShellColors.Text, 14f, TextAnchor.UpperLeft);
        text.Hit(0f, 0f, text.W, text.H, null, LM.Get("plot_reason"), reason);
        DrawOdds(page.Card(x, below + why + 8f, side, odds, LM.Get("plot_odds"), "sentencing"), supporters.Count, room);
        DrawActions(page.Card(x, below + why + odds + 16f, side, tall - why - odds - 16f, LM.Get("plot_actions"), "staff", null, true));
    }

    // 谋局：主谋 → 进度 → 对象
    private void DrawBoard(Pane card)
    {
        const float end = 190f, face = 104f;
        Actor author = _plot.getAuthor();
        bool alive = author?.data != null && author.isAlive();
        if (alive)
        {
            PersonView view = PersonView.Of(author);
            card.Avatar(view, (end - face) / 2f, 0f, face, action: () => ShellPeople.Open(view), realm: author.kingdom);
            card.Text(view.Name, 0f, face + 4f, end, 24f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
            string post = ShellPeople.Rank(view);
            card.Text(string.IsNullOrEmpty(post) ? LM.Get("plot_author") : post + " · " + LM.Get("plot_author"), 0f, face + 28f, end, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        }
        else
        {
            card.Icon("people", (end - 72f) / 2f, 14f, 72f, true);
            card.Text(_plot.data.founder_name, 0f, face + 4f, end, 24f, ShellColors.Muted, 18f, TextAnchor.MiddleCenter);
            card.Text(LM.Get("plot_author_gone"), 0f, face + 28f, end, 20f, ShellColors.Red, 13f, TextAnchor.MiddleCenter);
        }
        card.Text("›", end, 40f, 24f, 40f, ShellColors.Muted, 26f, TextAnchor.MiddleCenter);
        card.Text("›", card.W - end - 24f, 40f, 24f, 40f, ShellColors.Muted, 26f, TextAnchor.MiddleCenter);
        DrawTarget(card, card.W - end, end);

        // 进度：百分数、一条带三道刻度的轨
        float progress = _plot.getProgress(), needed = Mathf.Max(1f, _plot.getProgressMax()), share = Mathf.Clamp01(progress / needed);
        float left = end + 48f, wide = card.W - 2f * end - 96f;
        card.Text($"{share * 100f:0}%", left, 10f, wide / 2f, 34f, ShellColors.Gold, 26f, TextAnchor.MiddleRight);
        card.Text($"{progress:0} / {needed:0}", left + wide / 2f + 8f, 16f, wide / 2f - 8f, 26f, ShellColors.Muted, 13f);
        float track = 66f;
        card.Bar(left, track, wide, 12f, (share, ShellColors.Gold));
        foreach ((float at, string label) in Stages)
        {
            bool reached = share >= at - 0.001f;
            float x = left + wide * at;
            card.Fill(x - 8f, track - 10f, 16f, 32f, ShellColors.CardEdge);
            card.Fill(x - 6f, track - 8f, 12f, 28f, reached ? ShellColors.Gold : ShellColors.Rule);
            card.Text(LM.Get(label), x - 50f, track + 28f, 100f, 20f, reached ? ShellColors.Gold : ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        }
        card.Hit(left - 10f, 0f, wide + 20f, track + 50f, null, LM.Get("plot_board"), LM.Get("plot_progress_tip"));
    }

    // 对象：王国、城、人、同盟、战事里有哪个画哪个；都没有就是为自己谋的
    private void DrawTarget(Pane card, float x, float wide)
    {
        void Label(string name, string kind, UnityAction open)
        {
            card.Text(name, x, 108f, wide, 24f, ShellColors.Red, 18f, TextAnchor.MiddleCenter);
            card.Text(LM.Get("plot_target") + " · " + kind, x, 132f, wide, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            if (open != null) card.Hit(x, 0f, wide, 152f, open, name, kind);
        }
        if (_plot.target_actor?.data != null && _plot.target_actor.isAlive())
        {
            PersonView view = PersonView.Of(_plot.target_actor);
            card.Avatar(view, x + (wide - 104f) / 2f, 0f, 104f, action: () => ShellPeople.Open(view), realm: _plot.target_actor.kingdom);
            Label(view.Name, LM.Get("plot_target_person"), null);
        }
        else if (_plot.target_kingdom?.data != null && !_plot.target_kingdom.isRekt())
        {
            Kingdom kingdom = _plot.target_kingdom;
            card.Flag(kingdom, x + (wide - 150f) / 2f, 2f, 150f);
            Label(kingdom.GetKingdomName(), LM.Get("plot_target_realm"), () => KingdomOverviewWindow.Open(kingdom));
        }
        else if (_plot.target_city?.data != null && !_plot.target_city.isRekt())
        {
            City city = _plot.target_city;
            card.Icon("city", x + (wide - 88f) / 2f, 8f, 88f);
            Label(city.name, LM.Get("plot_target_city"), () => CultureNav.OpenCity(city));
        }
        else if (_plot.target_alliance?.data != null && !_plot.target_alliance.isRekt())
        {
            Alliance alliance = _plot.target_alliance;
            card.Icon("chain", x + (wide - 88f) / 2f, 8f, 88f);
            Label(alliance.data.name, LM.Get("plot_target_alliance"), () => DiplomacyWindow.OpenAlliance(alliance));
        }
        else if (_plot.target_war?.data != null && !_plot.target_war.isRekt())
        {
            card.Icon("swords", x + (wide - 88f) / 2f, 8f, 88f);
            Label(_plot.target_war.data.name, LM.Get("plot_target_war"), null);
        }
        else
        {
            card.Icon("seal", x + (wide - 88f) / 2f, 8f, 88f, true);
            card.Text(LM.Get("plot_target_self"), x, 108f, wide, 24f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
        }
    }

    private void DrawSupporters(Pane card, List<Actor> supporters, int room)
    {
        const int columns = 2;
        const float tall = 70f;
        float wide = (card.W - 8f * (columns - 1) - 8f) / columns;
        // 空位：把眼下这几行补齐，至少露出一排还能拉人的虚框
        int fits = Mathf.Max(columns, (int)(card.H / (tall + 6f)) * columns);
        int slots = Mathf.Min(room, Mathf.Max(fits, (supporters.Count / columns + 1) * columns));
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (slots + columns - 1) / columns * (tall + 6f), "plot:supporters");
        for (int i = 0; i < slots; i++)
        {
            float x = i % columns * (wide + 8f), y = i / columns * (tall + 6f);
            if (i >= supporters.Count)
            {
                list.Dashed(x, y, wide, tall, ShellColors.Rule);
                list.Text("+", x, y, wide, tall, ShellColors.Muted, 18f, TextAnchor.MiddleCenter);
                continue;
            }
            PersonView view = PersonView.Of(supporters[i]);
            list.Person(x, y, wide, tall, view, view.Name, ShellPeople.Rank(view), string.Format(LM.Get("realm_age"), view.Age), realm: supporters[i].kingdom);
        }
    }

    // 成败：势、同谋、主谋的才智(才智越高，每回添的进度越多)
    private void DrawOdds(Pane card, int supporters, int room)
    {
        Actor author = _plot.getAuthor();
        int wit = author?.data != null && author.isAlive() ? PersonView.Of(author).Stat("intelligence") : 0;
        (string icon, string label, float share, string value, Color32 color, string tip)[] rows =
        {
            ("swords", LM.Get("plot_power"), Mathf.Clamp01(_plot.getPower() / 100f), _plot.getPower().ToString(), ShellColors.Gold, LM.Get("plot_power_tip")),
            ("people", LM.Get("plot_supporters"), Mathf.Clamp01(supporters / (float)room), $"{supporters} / {room}", ShellColors.Text, LM.Get("plot_supporters_tip")),
            ("open_book", LM.Get("plot_wit"), Mathf.Clamp01(wit / 30f), wit.ToString(), ShellColors.Green, LM.Get("plot_wit_tip"))
        };
        float row = Mathf.Min(30f, card.H / rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            float y = i * row;
            card.Icon(rows[i].icon, 0f, y + (row - 24f) / 2f, 24f);
            card.Text(rows[i].label, 30f, y, 44f, row, ShellColors.Text, 14f);
            card.Bar(78f, y + row / 2f - 5f, card.W - 78f - 64f, 9f, (rows[i].share, ShellColors.Gold));
            card.Text(rows[i].value, card.W - 60f, y, 60f, row, rows[i].color, 15f, TextAnchor.MiddleRight);
            card.Hit(0f, y, card.W, row, null, rows[i].label, rows[i].tip);
        }
    }

    private void DrawActions(Pane card)
    {
        bool active = _plot.isActive();
        float half = (card.W - 6f) / 2f;
        card.Tile(0f, 0f, half, card.H, "seal", LM.Get("plot_force"), null, null, false, active, Force, LM.Get("plot_force_tip"));
        card.Tile(half + 6f, 0f, half, card.H, "axe", LM.Get("plot_foil"), null, null, false, active, Foil, LM.Get("plot_foil_tip"));
    }

    // 促成：进度拉满，让原版照常了结(办得成办不成仍看原版当时的条件)
    private void Force()
    {
        if (!Alive(_plot) || !_plot.isActive()) return;
        float needed = _plot.getProgressMax();
        _plot.data.progress_current = needed;
        _plot.progress_target = needed;
        Actor author = _plot.getAuthor();
        if (author?.data != null && author.isAlive()) _plot.updateProgressTarget(author, 0f);
        Refresh();
    }

    private void Foil()
    {
        if (!Alive(_plot) || !_plot.isActive()) return;
        World.world.plots.cancelPlot(_plot);
        Refresh();
    }

    // ───────── 天下谋划 ─────────
    private void DrawAll(Pane page)
    {
        List<Plot> plots = Running().OrderByDescending(plot => plot.getProgress() / Mathf.Max(1f, plot.getProgressMax())).ToList();
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get(All), true, null) }, ("brush", plots.Count.ToString(), ShellColors.Text, null));
        Pane card = page.Card(0f, top, page.W, page.H - top);
        if (plots.Count == 0)
        {
            card.Empty("brush", LM.Get("plot_none"));
            return;
        }
        const int columns = 3;
        const float tall = 78f;
        float wide = (card.W - 8f * (columns - 1) - 8f) / columns;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (plots.Count + columns - 1) / columns * (tall + 6f), "plots:all");
        for (int i = 0; i < plots.Count; i++)
        {
            Plot plot = plots[i];
            Actor author = plot.getAuthor();
            float share = Mathf.Clamp01(plot.getProgress() / Mathf.Max(1f, plot.getProgressMax()));
            Pane cell = list.Cell(i % columns * (wide + 8f), i / columns * (tall + 6f), wide, tall, plot == _plot);
            Sprite sprite = plot.getSprite();
            if (sprite != null) cell.Picture(sprite, 8f, 8f, 44f, 44f);
            else cell.Icon("brush", 8f, 8f, 44f);
            cell.Text(NameOf(plot), 60f, 4f, wide - 116f, 24f, plot == _plot ? ShellColors.Gold : ShellColors.Text, 16f);
            cell.Text($"{share * 100f:0}%", wide - 54f, 4f, 46f, 24f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            cell.Text(author?.data != null && author.isAlive() ? $"{author.getName()} · {author.kingdom?.GetKingdomName()}" : plot.data.founder_name, 60f, 28f, wide - 68f, 20f,
                ShellColors.Muted, 13f);
            cell.Bar(60f, 56f, wide - 68f, 8f, (share, ShellColors.Gold));
            cell.Hit(0f, 0f, wide, tall, () => Switch(plot), NameOf(plot), Reason(plot));
        }
    }
}
