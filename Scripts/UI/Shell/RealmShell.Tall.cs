using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 竖屏骨架：标题条(ShellFrame) → 这一类的页签 → 正文 → 左栏底下的去处 → 底栏五类。
// 已按竖屏重排的页用 OpenTall(374 宽)；还没重排的照旧在 998×722 的版面上画，缩到正文那么高、左右拖着看
public sealed partial class RealmShell
{
    public const float TallPad = 8f;
    private const float TabHeight = 44f, NavHeight = 66f, NavCell = 54f, GrabHeight = 14f, LeastZoom = 0.6f;

    // 旧版面横拖到哪；换了页就回到左边
    private float _wideX;
    private string _drawnPage;
    // 眼下是滚动区里的旧页
    private bool _legacy;
    // 眼下这一类的几页(左右划着换)，_at 是正看着的
    private List<RailNavItem> _pages = new();
    private int _at = -1;

    // 每一类上次看的是哪一页：点底栏回到那一页
    private static readonly Dictionary<string, string> LastSeen = new();

    // 画任何一块之前都先照眼下的屏幕摆好外壳
    public bool Tall
    {
        get
        {
            if (_frame == null) _frame = _background.GetComponent<ShellFrame>();
            _frame?.Fit();
            return _frame != null && TallLayout.On;
        }
    }

    private void ForgetTall()
    {
        _wideX = 0f;
        _drawnPage = null;
        _pages.Clear();
        _at = -1;
        _legacy = false;
        _scroll?.SetTall(null);
    }

    private Pane Create(Rect area, string name)
    {
        Pane pane = Pane.Create(_background, area.x, area.y, area.width, area.height, name);
        pane.Rect.SetAsLastSibling();
        return pane;
    }

    // 已按竖屏重排的页：宽 374、高随手机；装不下的自己用 Scroll。左右一划换页签
    public Pane OpenTall()
    {
        Drop(ref _page);
        _legacy = false;
        _scroll?.SetHidden(true);
        _page = Create(_frame.Body, "TallPage");
        Image catcher = _page.Object.AddComponent<Image>();
        catcher.color = Color.clear;
        _page.Object.AddComponent<PageSwipe>().Turned = Step;
        return _page;
    }

    private void Step(int by)
    {
        int next = _at + by;
        if (_at >= 0 && next >= 0 && next < _pages.Count) _pages[next].Open?.Invoke();
    }

    // 旧版面：缩到正文的高(最小六成)，横着拖；底下一条能抓的滑块，图、树这些自己接管拖动的也翻得过去
    private Pane OpenWideInTall()
    {
        Rect body = _frame.Body;
        float zoom = Mathf.Clamp((body.height - GrabHeight - 4f) / BodyHeight, LeastZoom, 1f), room = body.height - GrabHeight - 4f;
        _page = Create(body, "ShellPage");
        Pane view = _page.Sub(0f, 0f, body.width, room, "View");
        view.Object.AddComponent<RectMask2D>();
        Image catcher = view.Object.AddComponent<Image>();
        catcher.color = Color.clear;
        Pane sheet = view.Sub(0f, 0f, MainWidth, BodyHeight, "Sheet");
        sheet.Rect.localScale = new Vector3(zoom, zoom, 1f);
        var scroll = view.Object.AddComponent<NestedScroll>();
        scroll.horizontal = true;
        scroll.vertical = BodyHeight * zoom > room + 1f;
        scroll.viewport = view.Rect;
        scroll.content = sheet.Rect;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 24f;
        Pane track = _page.Sub(0f, body.height - GrabHeight, body.width, GrabHeight, "Track").Style(ShellStyle.Cell);
        Pane handle = track.Sub(0f, 0f, body.width, GrabHeight, "Handle").Style(ShellStyle.ChipOn);
        handle.Paint.raycastTarget = true;
        var bar = track.Object.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.LeftToRight;
        bar.handleRect = handle.Rect;
        bar.targetGraphic = handle.Paint;
        handle.Rect.offsetMin = handle.Rect.offsetMax = Vector2.zero;
        scroll.horizontalScrollbar = bar;
        float most = Mathf.Max(0f, MainWidth * zoom - body.width);
        sheet.Rect.anchoredPosition = new Vector2(-Mathf.Clamp(_wideX, 0f, most) * Pane.K, 0f);
        scroll.onValueChanged.AddListener(_ => _wideX = -sheet.Rect.anchoredPosition.x / Pane.K);
        return sheet;
    }

    // ───────── 目录 ─────────
    private void DrawTall(RailHead head, string current, IEnumerable<RailNavItem> items)
    {
        _frame.SetHead(head);
        _rail = Create(new Rect(0f, 0f, TallLayout.W, TallLayout.H), "ShellRail");
        List<RailNavItem> shown = items.Where(item => item is { Visible: true }).ToList();
        string page = TallRules.Page(current);
        if (_drawnPage != page) _wideX = 0f;
        _drawnPage = page;

        bool grouped = TallRules.Grouped(shown.Select(item => item.Id));
        string group = grouped ? TallRules.GroupOf(current) ?? TallRules.State : null;
        if (group != null && page != null) LastSeen[group] = page;
        _pages = grouped ? shown.Where(item => (TallRules.GroupOf(item.Id) ?? TallRules.State) == group).ToList() : shown;
        _at = _pages.FindIndex(item => TallRules.Page(item.Id) == page);

        float top = TallLayout.Top + ShellFrame.TallHeader + TallPad, low = TallLayout.H - TallLayout.Bottom;
        if (_pages.Count > 0)
        {
            DrawTabs(top, _pages, page);
            top += TabHeight + TallPad;
        }
        if (grouped)
        {
            low -= NavHeight;
            DrawGroups(low, shown, group);
        }
        if (head.Foot is { Count: > 0 })
        {
            low -= TabHeight + TallPad;
            DrawTallFoot(low + TallPad, head.Foot);
        }
        _frame.Body = new Rect(TallPad, top, TallLayout.W - 2f * TallPad, low - TallPad - top);
        // 旧页先开滚动区、后画目录：照刚定下的地方再摆一次
        if (_legacy) _scroll?.SetTall(_frame.Body);
    }

    // 一排页签：装得下就匀开铺满，装不下横滑；西文名字长，装不下时没选中的只留图标(按住看名字)
    private void DrawTabs(float y, List<RailNavItem> pages, string current)
    {
        const float gap = 5f;
        float room = TallLayout.W - 2f * TallPad;
        float Width(RailNavItem item, bool brief) => brief ? 46f : 42f + Pane.TextWidth(item.Label, 15f) + CountWidth(item);
        bool On(RailNavItem item) => TallRules.Page(item.Id) == current;
        bool narrow = OverallHelperFunc.IsEnglishLanguage() && pages.Sum(item => Width(item, false)) + gap * (pages.Count - 1) > room;
        float[] widths = TallRules.Spread(pages.Select(item => Width(item, narrow && !On(item))).ToArray(), room, gap);
        float at = 0f;
        Pane row = _rail.SlideRow(TallPad, y, room, TabHeight, widths, gap, pages.FindIndex(On), "shell_tabs:" + pages[0].Id);
        for (int i = 0; i < pages.Count; i++)
        {
            RailNavItem item = pages[i];
            bool on = On(item);
            float width = widths[i], count = CountWidth(item);
            Pane tab = row.Sub(at, 0f, width, TabHeight, "Tab").Style(on ? ShellStyle.CellOn : ShellStyle.Chip);
            at += width + gap;
            if (narrow && !on) tab.Picture(item.Icon, (width - 28f) / 2f, 8f, 28f, 28f);
            else
            {
                float label = Pane.TextWidth(item.Label, 15f) + 2f, left = Mathf.Max(4f, (width - 32f - label - count) / 2f);
                tab.Picture(item.Icon, left, 9f, 26f, 26f);
                tab.Text(item.Label, left + 31f, 0f, Mathf.Min(label, width - left - 33f), TabHeight, on ? ShellColors.TabOn : ShellColors.Tab, 15f);
                if (count > 0f) DrawCount(tab, item, left + 33f + label, 12f, count);
            }
            tab.Hit(0f, 0f, width, TabHeight, item.Open, item.Label, item.Tip);
        }
    }

    private static float CountWidth(RailNavItem item) => string.IsNullOrEmpty(item.Count) ? 0f : Pane.TextWidth(item.Count, 13f) + (item.Alarm ? 10f : 4f);

    private static void DrawCount(Pane tab, RailNavItem item, float x, float y, float width)
    {
        if (item.Alarm) tab.Sub(x, y, width, 20f, "Alarm").Fill(0f, 0f, width, 20f, ShellColors.Hex(0x96281E));
        tab.Text(item.Count, x, y, width, 20f, item.Alarm ? ShellColors.Cream : ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
    }

    private static readonly Dictionary<string, string> GroupIcons = new()
    {
        [TallRules.State] = "seal", [TallRules.Court] = "palace", [TallRules.Foreign] = "military", [TallRules.Livelihood] = "market", [TallRules.Legacy] = "tablet"
    };

    // 底栏五类：拇指够得着；这一类里有要紧事的，图标边上标数
    private void DrawGroups(float y, List<RailNavItem> items, string current)
    {
        Pane bar = _rail.Sub(0f, y, TallLayout.W, NavHeight + TallLayout.Bottom, "Groups");
        bar.Fill(0f, 0f, bar.W, 2f, ShellColors.CardRing);
        float width = (TallLayout.W - 2f * TallPad) / TallRules.Groups.Length;
        for (int i = 0; i < TallRules.Groups.Length; i++)
        {
            string group = TallRules.Groups[i];
            List<RailNavItem> pages = items.Where(item => (TallRules.GroupOf(item.Id) ?? TallRules.State) == group).ToList();
            bool on = group == current, any = pages.Count > 0;
            Pane cell = bar.Sub(TallPad + i * width + 1f, 7f, width - 2f, NavCell, "Group");
            if (on) cell.Style(ShellStyle.NavOn, ShellArt.DefaultNation);
            cell.Icon(GroupIcons[group], (cell.W - 28f) / 2f, 4f, 28f, !any);
            cell.Text(LM.Get(group), 1f, 32f, cell.W - 2f, 20f, on ? ShellColors.Cream : any ? ShellColors.Tab : ShellColors.Locked, 14f, TextAnchor.MiddleCenter);
            RailNavItem alarm = pages.Find(item => item.Alarm && !string.IsNullOrEmpty(item.Count));
            if (alarm != null) DrawCount(cell, alarm, cell.W / 2f + 12f, 2f, CountWidth(alarm));
            if (any) cell.Hit(0f, 0f, cell.W, cell.H, GroupOpener(group, pages, on));
        }
    }

    // 点一类：回到这一类上次看的那一页，没看过的开头一页；点正亮着的一类回它的头一页
    private static UnityAction GroupOpener(string group, List<RailNavItem> pages, bool on)
    {
        RailNavItem first = pages[0];
        if (on || !LastSeen.TryGetValue(group, out string seen)) return first.Open;
        return (pages.Find(item => TallRules.Page(item.Id) == seen) ?? first).Open;
    }

    private void DrawTallFoot(float y, List<(Sprite icon, string text, UnityAction action, string tip)> foot)
    {
        const float gap = 6f;
        float width = (TallLayout.W - 2f * TallPad - gap * (foot.Count - 1)) / foot.Count;
        for (int i = 0; i < foot.Count; i++)
        {
            (Sprite icon, string text, UnityAction action, string tip) = foot[i];
            Pane button = _rail.Sub(TallPad + i * (width + gap), y, width, TabHeight, "Foot").Style(ShellStyle.ButtonQuiet);
            float label = Pane.TextWidth(text, 15f) + 2f, picture = icon == null ? 0f : 32f, left = Mathf.Max(6f, (width - picture - label) / 2f);
            if (icon != null) button.Picture(icon, left, 8f, 28f, 28f);
            button.Text(text, left + picture, 0f, Mathf.Min(label, width - left - picture - 4f), TabHeight, ShellColors.Text, 15f);
            button.Hit(0f, 0f, width, TabHeight, action, text, tip);
        }
    }
}
