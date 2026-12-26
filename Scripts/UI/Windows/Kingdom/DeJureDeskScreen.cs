using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static EmpireCraft.Scripts.UI.Shell.FullScreen;

namespace EmpireCraft.Scripts.UI.Windows;

// 法理台(用户 2026-12-14 "设计法理的界面能更直观吗"，照参考稿 dejure-desk)：全屏一张法理图，王国法理、帝国法理、天下三层同一套工具——
//   先点一片选中，再按住拖过别的块，松手就归它；新建、移出、兼属、首府都是点一下；暂停时照样能用，改完当场更新，能撤销重做。
// 左边工具与清单，中间地图(见 DeJureDeskMap)，右边选中那片的名字、颜色、首府、各块，王国法理另有亲疏滑条。改动走 DeJureEditing
public static class DeJureDeskScreen
{
    private enum Tool { Select, Brush, Create, Remove, Share, Seat }

    private static readonly (Tool tool, string key, string icon)[] Tools =
    {
        (Tool.Select, "select", "eye"), (Tool.Brush, "brush", "brush"), (Tool.Create, "create", "flag"),
        (Tool.Remove, "remove", "axe"), (Tool.Share, "share", "chain"), (Tool.Seat, "seat", "crown")
    };

    private static readonly (DeJureLayer layer, string key, string icon)[] Layers =
    {
        (DeJureLayer.Title, "title", "title"), (DeJureLayer.Core, "core", "imperial_seal"), (DeJureLayer.Tianxia, "tianxia", "globe")
    };

    private const float HeaderHeight = 54f, StatusHeight = 28f, Margin = 10f, LeftWidth = 230f, RightWidth = 316f,
        BodyHeight = RefHeight - HeaderHeight - StatusHeight - 14f;
    private const float PanelSeconds = 1f, MessageSeconds = 6f, ClickSlop = 6f;

    private static GameObject _root;
    private static RectTransform _canvasRect, _viewport, _left, _right, _headHost, _tip, _legend;
    private static PixelLabel _status, _tipText;
    private static MapView _view;
    private static DeJureDeskMap _map;
    private static MapBox _world;

    private static DeJureLayer _layer = DeJureLayer.Title;
    private static Tool _tool = Tool.Brush;
    private static object _selected;
    private static string _filter = "", _message;
    private static float _messageAt = -100f, _panelAt = -100f;
    private static bool _palette, _names, _repaint, _relabel;
    private static string _headKey, _leftKey, _rightKey;
    private static int _viewVersion = -1;
    private static List<(KingdomTitle title, TitleAffinitySystem.Parts parts)> _links = new();
    // 亲疏各行的次序：选中一块时亲的在前，之后改了亲疏也不挪位置，免得接着点点到别的行；换选别的块才重排
    private static readonly List<long> _linkOrder = new();
    private static KingdomTitle _linkOwner;

    // 涂抹：按下的位置、正拖着要划过来的各块
    private static bool _pressed, _stroking;
    private static Vector2 _pressAt, _strokeAt;
    private static readonly List<object> Pending = new();
    private static readonly HashSet<object> PendingSet = new();

    private static string T(string key) => LM.Get("dejure_desk_" + key);
    private static string T(string key, params object[] args) => string.Format(LM.Get("dejure_desk_" + key), args);
    private static string LayerName => T("layer_" + Layers[(int)_layer].key);
    private static string UnitWord => T("unit_" + Layers[(int)_layer].key);

    public static void Open()
    {
        if (World.world?.cities == null || SmoothLoader.isLoading()) return;
        Close();
        try
        {
            _world = World.world;
            Build();
            _map.Survey();
            _view.Bounds(0, 0, _map.Width, _map.Height);
            _view.FitSoon();
            Changed();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 法理台打开失败: {exception}");
            Close();
        }
    }

    public static void Close()
    {
        _map?.Dispose();
        if (_root != null) UnityEngine.Object.Destroy(_root);
        _root = null;
        _map = null;
        _view = null;
        _world = null;
        _selected = null;
        _linkOwner = null;
        _links = new List<(KingdomTitle title, TitleAffinitySystem.Parts parts)>();
        _message = null;
        _filter = "";
        _palette = _names = false;
        _headKey = _leftKey = _rightKey = null;
        _viewVersion = -1;
        CancelStroke();
    }

    internal static Color32 ColorOf(DeJureLayer layer, object group) => Hex(group switch
    {
        KingdomTitle title => DeJureMap.Colors(false)[DeJureMap.IndexOf(title)],
        EmpireCore core when layer == DeJureLayer.Tianxia => TianxiaMap.HexOf(core),
        EmpireCore core => DeJureMap.Colors(true)[DeJureMap.IndexOf(core)],
        _ => null
    });

    private static Color32 Hex(string hex) => ColorUtility.TryParseHtmlString(hex ?? "", out Color color) ? color : Color.gray;

    #region 搭界面

    private static void Build()
    {
        _root = Create<DeJureDeskHost>("EmpireCraftDeJureDesk");
        _canvasRect = (RectTransform)_root.transform;

        RectTransform header = Child("Header", _canvasRect);
        Place(header, new Vector2(0f, 1f), Vector2.one, new Vector2(Margin, -HeaderHeight), new Vector2(-Margin, -8f));
        ShellPaint.Attach(header.gameObject, ShellStyle.Header);
        Pane left = Pane.Create(Host(header, "Title", false), 0f, 0f, 180f, 46f, "Title");
        left.Icon("title", 10f, 9f);
        left.Text(LM.Get("dejure_desk"), 46f, 0f, 120f, 46f, ShellColors.Cream, 20f);
        _headHost = Host(header, "Actions", false);

        RectTransform status = Child("Status", _canvasRect);
        Place(status, Vector2.zero, new Vector2(1f, 0f), new Vector2(Margin, 4f), new Vector2(-Margin, 4f + StatusHeight));
        ShellPaint.Attach(status.gameObject, ShellStyle.Cell);
        _status = Label(status, "Text", 15f, ShellColors.Text, TextAnchor.MiddleLeft, new Vector2(12f, 0f), new Vector2(-12f, 0f));

        RectTransform body = Child("Body", _canvasRect);
        Place(body, Vector2.zero, Vector2.one, new Vector2(Margin, StatusHeight + 9f), new Vector2(-Margin, -HeaderHeight - 5f));
        RectTransform area = Child("MapArea", body);
        Place(area, Vector2.zero, Vector2.one, new Vector2(LeftWidth + Margin, 0f), new Vector2(-(RightWidth + Margin), 0f));
        ShellPaint.Attach(area.gameObject, ShellStyle.Card);
        _viewport = Child("Viewport", area);
        Place(_viewport, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));
        Fill(_viewport, new Color(0.10f, 0.15f, 0.18f, 1f), true);
        _viewport.gameObject.AddComponent<RectMask2D>();
        RectTransform picture = Child("Map", _viewport);
        picture.anchorMin = picture.anchorMax = picture.pivot = new Vector2(0.5f, 0.5f);
        RawImage image = picture.gameObject.AddComponent<RawImage>();
        image.raycastTarget = false;
        RectTransform lines = Over("Lines"), names = Over("Names"), pills = Over("Pills");
        _map = new DeJureDeskMap(image, lines, names, pills);
        _view = new MapView(_viewport, picture);
        // 亲疏图例：地图左下角，选中王国法理时才有
        _legend = Child("Legend", _viewport);
        _legend.anchorMin = _legend.anchorMax = _legend.pivot = Vector2.zero;
        _legend.anchoredPosition = new Vector2(8f, 8f + TitleBondView.LegendHeight);
        _legend.sizeDelta = Vector2.zero;
        _legend.localScale = new Vector3(1f / Pane.K, 1f / Pane.K, 1f);
        TitleBondView.Legend(_legend, 0f, 0f);
        _legend.gameObject.SetActive(false);
        _left = Host(body, "Left", false);
        _right = Host(body, "Right", true);

        _tip = Child("Tip", _canvasRect);
        _tip.anchorMin = _tip.anchorMax = new Vector2(0.5f, 0.5f);
        _tip.pivot = new Vector2(0f, 1f);
        ShellPaint.Attach(_tip.gameObject, ShellStyle.CellOn);
        _tipText = Label(_tip, "Text", 15f, ShellColors.Cream, TextAnchor.MiddleLeft, new Vector2(11f, 2f), new Vector2(0f, -2f));
        _tip.gameObject.SetActive(false);
    }

    private static RectTransform Over(string name)
    {
        RectTransform rect = Child(name, _viewport);
        Place(rect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        return rect;
    }

    #endregion

    #region 每帧

    internal static void Tick(DeJureDeskHost host)
    {
        if (_root == null || host == null || host.gameObject != _root) return;
        // 换存档、清场：静静关掉
        if (ModClass.IS_CLEAR || SmoothLoader.isLoading() || World.world != _world || World.world?.cities == null)
        {
            Close();
            return;
        }
        try
        {
            bool typing = Typing();
            if (!typing && Input.GetKeyDown(KeyCode.Escape))
            {
                if (!_stroking)
                {
                    Close();
                    return;
                }
                CancelStroke();
            }
            if (!typing && !_stroking && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
            {
                if (Input.GetKeyDown(KeyCode.Z)) Back(true);
                else if (Input.GetKeyDown(KeyCode.Y)) Back(false);
            }
            // 滑条、按钮点完还选着，空格、回车会再按一次(输入框点下去隔一帧才算在打字，不能清)
            GameObject picked = EventSystem.current?.currentSelectedGameObject;
            if (picked != null && picked.GetComponent<InputField>() == null) EventSystem.current.SetSelectedGameObject(null);

            _view.Tick();
            HandleMouse();
            // 世界自己也在变(城扩张、建城、战事)：每秒核对一次，变了才重画
            if (Time.unscaledTime - _panelAt >= PanelSeconds && !_stroking) Sync();
            if (_repaint)
            {
                _repaint = false;
                _relabel = true;
                _map.Paint(_layer, _selected, new HashSet<object>(_links.Select(link => (object)link.title)), PendingSet,
                    _selected == null ? new HashSet<object>() : new HashSet<object>(DeJureEditing.Shared(_layer, _selected)));
            }
            if (_relabel || _viewVersion != _view.Version)
            {
                _relabel = false;
                _viewVersion = _view.Version;
                _map.Label(_layer, _view, _viewport.rect, _selected, _links, PendingSet);
            }
            UpdateTip();
            UpdateStatus();
        }
        catch (Exception exception)
        {
            // 出错就关掉，免得全屏盖着回不去
            LogService.LogWarning($"[EmpireCraft] 法理台出错，已关闭: {exception}");
            Close();
        }
    }

    private static bool Typing()
    {
        GameObject selected = EventSystem.current?.currentSelectedGameObject;
        InputField input = selected == null ? null : selected.GetComponent<InputField>();
        return input != null && input.isFocused;
    }

    // 改过、换层、换选中：当场重认归属、重画、重排两边
    private static void Changed()
    {
        _repaint = true;
        Sync();
    }

    private static void Sync()
    {
        _panelAt = Time.unscaledTime;
        if (_selected != null && !DeJureEditing.Exists(_layer, _selected)) _selected = null;
        if (_map.Refresh(_layer)) _repaint = true;
        List<(KingdomTitle title, TitleAffinitySystem.Parts parts)> links = new();
        if (_selected is KingdomTitle title)
        {
            TitleAffinitySystem.Fresh();
            if (title != _linkOwner) _linkOrder.Clear();
            _linkOwner = title;
            links = KingdomTitleWindow.Keep(TitleAffinitySystem.Neighbours(title), _linkOrder, link => link.title.id);
        }
        if (!Same(links, _links)) _repaint = true;
        _links = links;
        _legend.gameObject.SetActive(_links.Count > 0);
        RefreshHead();
        // 正在打字时不重排，免得输入框没了
        if (Typing()) return;
        RefreshLeft();
        RefreshRight();
    }

    private static bool Same(List<(KingdomTitle title, TitleAffinitySystem.Parts parts)> a, List<(KingdomTitle title, TitleAffinitySystem.Parts parts)> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].title != b[i].title || a[i].parts.total != b[i].parts.total || a[i].parts.pinned != b[i].parts.pinned) return false;
        return true;
    }

    private static bool Under(Vector2 mouse, out City city, out object unit, out object group)
    {
        city = null;
        unit = group = null;
        return RectTransformUtility.RectangleContainsScreenPoint(_viewport, mouse, null) && _view.ScreenToWorld(mouse, out Vector2 world) &&
               _map.At(world, out city, out unit, out group);
    }

    private static void HandleMouse()
    {
        Vector2 mouse = Input.mousePosition;
        bool inside = RectTransformUtility.RectangleContainsScreenPoint(_viewport, mouse, null);
        _view.HandleMouse(mouse, inside, _tool == Tool.Select);
        if (Input.GetMouseButtonDown(0) && inside)
        {
            _pressed = true;
            _pressAt = mouse;
        }
        bool moved = (mouse - _pressAt).sqrMagnitude > ClickSlop * ClickSlop;
        if (_pressed && _tool == Tool.Brush && moved && !_stroking && Input.GetMouseButton(0))
        {
            if (_selected == null)
            {
                _pressed = false;
                Say(T("need_select", LayerName));
                return;
            }
            _stroking = true;
            _view.ScreenToWorld(_pressAt, out _strokeAt);
        }
        if (_stroking) Sweep(mouse);
        if (!Input.GetMouseButtonUp(0)) return;
        bool click = _pressed && !_stroking && inside && !moved;
        _pressed = false;
        if (_stroking) EndStroke();
        else if (click) Click(mouse);
    }

    // 从上一处到光标逐段取块，拖得快也不漏；拖出图外不算
    private static void Sweep(Vector2 mouse)
    {
        if (!_view.ScreenToWorld(mouse, out Vector2 world)) return;
        if (RectTransformUtility.RectangleContainsScreenPoint(_viewport, mouse, null))
        {
            int before = Pending.Count, steps = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(_strokeAt, world) / 2f), 1, 512);
            for (int i = 0; i <= steps; i++)
            {
                if (!_map.At(Vector2.Lerp(_strokeAt, world, i / (float)steps), out _, out object unit, out object group)) continue;
                if (unit != null && group != _selected && PendingSet.Add(unit)) Pending.Add(unit);
            }
            if (Pending.Count > before)
            {
                _repaint = true;
                RefreshRight();
            }
        }
        _strokeAt = world;
    }

    private static void CancelStroke()
    {
        _pressed = _stroking = false;
        if (Pending.Count > 0) _repaint = true;
        Pending.Clear();
        PendingSet.Clear();
    }

    private static void EndStroke()
    {
        List<object> units = Pending.ToList();
        CancelStroke();
        if (units.Count > 0) Give(units);
    }

    private static void Give(List<object> units)
    {
        string names = Names(units.Select(DeJureEditing.UnitName).ToList());
        int moved = DeJureEditing.Assign(_layer, _selected, units);
        Say(moved > 0 ? T("say_assigned", names, GroupName(_selected)) : T("say_failed"));
        Changed();
    }

    private static void Click(Vector2 mouse)
    {
        if (!Under(mouse, out City city, out object unit, out object group))
        {
            if (_tool is Tool.Select or Tool.Brush) Select(null);
            return;
        }
        if (_tool is Tool.Select or Tool.Brush)
        {
            // 无主的没得选，涂抹时点一下就划过来
            if (_tool == Tool.Brush && group == null && unit != null && _selected != null) Give(new List<object> { unit });
            else Select(group);
            return;
        }
        if (unit == null)
        {
            Say(T("no_unit", UnitWord));
            return;
        }
        string name = DeJureEditing.UnitName(unit);
        switch (_tool)
        {
            case Tool.Create:
                if (group != null && DeJureEditing.Units(_layer, group).Count <= 1)
                {
                    Select(group);
                    Say(T("say_alone", name));
                    return;
                }
                object made = DeJureEditing.Create(_layer, unit);
                if (made != null) _selected = made;
                Say(made == null ? T("say_failed") : T("say_created", GroupName(made)));
                break;
            case Tool.Remove:
                string from = GroupName(group);
                Say(DeJureEditing.Remove(_layer, unit) ? T("say_removed", name, from) : T("say_failed"));
                break;
            case Tool.Share:
                if (_selected == null)
                {
                    Say(T("need_select", LayerName));
                    return;
                }
                City had = DeJureEditing.Seat(_layer, _selected);
                bool? on = DeJureEditing.ToggleShare(_layer, _selected, unit);
                string note = on == false && _layer == DeJureLayer.Core ? DeJureShareSystem.SeatNote((EmpireCore)_selected, had, (KingdomTitle)unit) : "";
                Say(on == null ? T("say_failed") : T(on.Value ? "say_shared" : "say_unshared", name, GroupName(_selected)) + note);
                break;
            case Tool.Seat:
                object seated = city == null ? null : DeJureEditing.SetSeat(_layer, city, _selected);
                if (seated != null) _selected = seated;
                Say(seated == null ? T("say_failed") : T("say_seat", GroupName(seated), city.GetCityName()));
                break;
        }
        Changed();
    }

    private static void Select(object group)
    {
        _selected = group;
        _linkOwner = null;
        _palette = false;
        Pane.ForgetScroll("dejure_desk_links");
        Pane.ForgetScroll("dejure_desk_units");
        Changed();
    }

    private static void Back(bool undo)
    {
        if (!(undo ? DeJureEditing.Undo() : DeJureEditing.Redo())) return;
        Say(T(undo ? "say_undone" : "say_redone"));
        Changed();
    }

    private static void Show(DeJureLayer layer)
    {
        if (_layer == layer) return;
        // 换层时带着选中的往上走：王国法理 → 它的帝国法理 → 它的天下；往下走：天下 → 它的主核心
        object next = _selected is KingdomTitle title ? EmpireCoreManager.LawfulCoreOf(title) : _selected;
        if (layer == DeJureLayer.Tianxia) next = TianxiaSystem.Lead(next as EmpireCore);
        else if (layer == DeJureLayer.Title) next = null;
        _layer = layer;
        if (layer == DeJureLayer.Tianxia && _tool == Tool.Seat) _tool = Tool.Brush;
        Select(next);
    }

    private static string GroupName(object group) => group == null ? T("none") : DeJureEditing.GroupName(_layer, group);

    private static string Names(List<string> names) =>
        names.Count <= 4 ? string.Join(T("comma"), names) : T("and_more", string.Join(T("comma"), names.Take(3)), names.Count);

    private static void Say(string text)
    {
        _message = text;
        _messageAt = Time.unscaledTime;
    }

    private static void UpdateTip()
    {
        Vector2 mouse = Input.mousePosition;
        string text = null;
        if (_stroking)
        {
            if (Pending.Count > 0)
                text = Names(Pending.Select(DeJureEditing.UnitName).ToList()) + "  " +
                       Names(Pending.Select(unit => GroupName(DeJureEditing.Group(_layer, unit))).Distinct().ToList()) + " → " + GroupName(_selected);
        }
        else if (!_view.Panning && Under(mouse, out City city, out object unit, out object group))
        {
            string place = city == null ? "" : city.GetCityName(), own = unit == null || _layer == DeJureLayer.Title ? "" : DeJureEditing.UnitName(unit);
            text = string.Join(" · ", new[] { place, own, GroupName(group) }.Where(part => !string.IsNullOrEmpty(part)));
        }
        bool show = !string.IsNullOrEmpty(text) & RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, mouse, null, out Vector2 local);
        if (_tip.gameObject.activeSelf != show) _tip.gameObject.SetActive(show);
        if (!show) return;
        if (_tipText.Text != text) _tipText.Text = text;
        float width = Pane.TextWidth(text, 15f) + 24f;
        Rect canvas = _canvasRect.rect;
        _tip.sizeDelta = new Vector2(width, 30f);
        _tip.anchoredPosition = new Vector2(Mathf.Min(local.x + 18f, canvas.xMax - width - 4f), Mathf.Max(local.y - 22f, canvas.yMin + 66f));
    }

    private static void UpdateStatus()
    {
        bool fresh = !string.IsNullOrEmpty(_message) && Time.unscaledTime - _messageAt <= MessageSeconds;
        string text = fresh ? _message.ColorString("#F2EEE2") : !string.IsNullOrEmpty(HoverLine) ? HoverLine.ColorString("#C9D2C4")
            : (ToolHint(_tool) + T("hint_view")).ColorString("#8FA0A8");
        if (_status.Text != text) _status.Text = text;
    }

    private static string ToolHint(Tool tool) => T("hint_" + Tools[(int)tool].key + (tool == Tool.Seat && _layer == DeJureLayer.Core ? "_core" : ""), LayerName, UnitWord);

    #endregion

    #region 顶栏与左栏

    private static void RefreshHead()
    {
        float total = Mathf.Max(900f, _canvasRect.rect.width - 2f * Margin);
        string key = $"{_layer}|{DeJureEditing.CanUndo}|{DeJureEditing.CanRedo}|{total:0}";
        if (key == _headKey) return;
        _headKey = key;
        Empty(_headHost);
        Pane head = Pane.Create(_headHost, 0f, 0f, total, 46f, "Head");
        float x = 160f;
        foreach ((DeJureLayer layer, string name, string icon) in Layers)
        {
            string text = T("layer_" + name);
            float width = Pane.TextWidth(text, 16f) + 58f;
            bool on = layer == _layer;
            Pane chip = head.Sub(x, 6f, width, 34f, "Layer").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
            chip.Icon(icon, 8f, 3f);
            chip.Text(text, 42f, 0f, width - 48f, 34f, on ? ShellColors.TabOn : ShellColors.Tab);
            Tap(chip, () => Show(layer), T("hint_layer_" + name));
            x += width + 6f;
        }
        float right = total - 6f;
        foreach ((string text, UnityAction action, bool on) in new (string, UnityAction, bool)[]
                 {
                     ("×", Close, true), (T("fit"), _view.Fit, true), (T("redo"), () => Back(false), DeJureEditing.CanRedo),
                     (LM.Get("city_plan_ui_undo"), () => Back(true), DeJureEditing.CanUndo)
                 })
        {
            float width = Mathf.Max(56f, Pane.TextWidth(text, 15f) + 34f);
            right -= width;
            Pane button = head.Sub(right, 7f, width, 32f, "Act").Style(on ? ShellStyle.ButtonQuiet : ShellStyle.ButtonOff);
            button.Text(text, 4f, 0f, width - 8f, 32f, on ? ShellColors.Cream : ShellColors.Locked, 15f, TextAnchor.MiddleCenter);
            if (on) Tap(button, action, null);
            right -= 8f;
        }
    }

    private static void RefreshLeft()
    {
        List<(object group, string name, int count)> rows = DeJureEditing.Groups(_layer)
            .Select(group => (group, name: GroupName(group), count: DeJureEditing.Units(_layer, group).Count))
            .Where(row => _filter.Length == 0 || row.name.NameHas(_filter))
            .OrderByDescending(row => row.count).ThenBy(row => row.name, StringComparer.Ordinal).ToList();
        var key = new StringBuilder($"{_layer}|{_tool}|{_filter}|{Id(_selected)}");
        foreach ((object group, string name, int count) in rows)
            key.Append('|').Append(Id(group)).Append(name).Append(count).Append(ShellColors.Tag(ColorOf(_layer, group)));
        if (key.ToString() == _leftKey) return;
        _leftKey = key.ToString();
        Empty(_left);
        Pane card = Pane.Create(_left, 0f, 0f, LeftWidth, BodyHeight, "Left").Style(ShellStyle.Card);
        card.Text(T("tools"), 12f, 8f, 120f, 26f, ShellColors.Gold, 15f);
        for (int i = 0; i < Tools.Length; i++)
        {
            (Tool tool, string name, string icon) = Tools[i];
            bool on = tool == _tool, usable = tool != Tool.Seat || _layer != DeJureLayer.Tianxia;
            Pane cell = card.Cell(11f + i % 3 * 71f, 38f + i / 3 * 79f, 66f, 74f, on);
            cell.Icon(icon, 19f, 9f, 28f, !usable);
            cell.Text(T("tool_" + name), 2f, 42f, 62f, 26f, !usable ? ShellColors.Locked : on ? ShellColors.Gold : ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            Tap(cell, usable ? () => Use(tool) : null, usable ? ToolHint(tool) : T("no_seat"));
        }
        card.Text(LayerName, 12f, 200f, 140f, 26f, ShellColors.Gold, 15f);
        card.Text(rows.Count.ToString(), 140f, 200f, 78f, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        card.Search(11f, 228f, 208f, _filter, T("find"), text =>
        {
            _filter = text;
            if (_root != null) RefreshLeft();
        });
        Pane list = card.Scroll(11f, 266f, 208f, BodyHeight - 277f, rows.Count * 37f, "dejure_desk_list" + _layer);
        for (int i = 0; i < rows.Count; i++)
        {
            (object group, string name, int count) = rows[i];
            bool on = group == _selected;
            Pane row = list.Cell(0f, i * 37f, list.W, 34f, on);
            Swatch(row, 8f, 8f, 18f, 18f, ColorOf(_layer, group));
            row.Text(name, 34f, 0f, list.W - 100f, 34f, on ? ShellColors.Gold : ShellColors.Text);
            row.Icon(UnitIcon, list.W - 62f, 3f);
            row.Text(count.ToString(), list.W - 34f, 0f, 26f, 34f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            Tap(row, () =>
            {
                Select(group);
                Locate();
            }, name);
        }
    }

    private static string UnitIcon => _layer == DeJureLayer.Title ? "city" : Layers[(int)_layer - 1].icon;

    private static void Use(Tool tool)
    {
        _tool = tool;
        _message = null;
        CancelStroke();
        RefreshLeft();
    }

    private static void Locate()
    {
        if (_map.AreaOf(_selected) is Rect area) _view.Focus(area);
    }

    private static long Id(object item) => item switch
    {
        City city => city.data?.id ?? -1L,
        KingdomTitle title => title.id,
        EmpireCore core => core.id,
        _ => -1L
    };

    private static void Swatch(Pane pane, float x, float y, float width, float height, Color32 color)
    {
        pane.Fill(x, y, width, height, ShellColors.Edge);
        pane.Fill(x + 2f, y + 2f, width - 4f, height - 4f, color);
    }

    #endregion

    #region 右栏

    private static void RefreshRight()
    {
        List<object> units = _selected == null ? new List<object>() : DeJureEditing.Units(_layer, _selected);
        List<object> shared = _selected == null ? new List<object>() : DeJureEditing.Shared(_layer, _selected);
        City seat = _selected == null ? null : DeJureEditing.Seat(_layer, _selected);
        var title = _selected as KingdomTitle;
        EmpireCore above = Above();
        List<KingdomTitle> rank = TitleImportanceSystem.Rank(title);
        int place = rank.IndexOf(title) + 1;
        bool centre = TitleImportanceSystem.IsCentre(title);
        var key = new StringBuilder($"{_layer}|{Id(_selected)}|{GroupName(_selected)}|{title?.data.province_name}|{title?.data.prefecture_name}|{PrefectureNaming.AutoName(title)}|{seat?.GetCityName()}|{AboveName(above)}|{_palette}|{place}/{rank.Count}|{centre}");
        if (_selected != null) key.Append(ShellColors.Tag(ColorOf(_layer, _selected)));
        key.Append(SubKey());
        if (_names) key.Append("|names:").Append(string.Join(",", CultureService.CultureKeys.Select(culture => CultureNames.Of(_selected, culture))));
        foreach (object unit in units.Concat(shared).Concat(Pending)) key.Append('|').Append(Id(unit)).Append(DeJureEditing.UnitName(unit));
        key.Append('#').Append(units.Count).Append('#').Append(shared.Count);
        foreach ((KingdomTitle other, TitleAffinitySystem.Parts parts) in _links)
            key.Append('|').Append(other.data.name).Append($"{parts.total:0}").Append(parts.pinned).Append(ShellColors.Tag(ColorOf(DeJureLayer.Title, other)));
        if (key.ToString() == _rightKey) return;
        _rightKey = key.ToString();
        Empty(_right);
        Pane side = Pane.Create(_right, -RightWidth, 0f, RightWidth, BodyHeight, "Right");
        if (_selected == null)
        {
            Pane none = side.WholeCard(0f, 0f, RightWidth, 120f, T("selected", LayerName), Layers[(int)_layer].icon);
            none.Text(T("empty", LayerName), 11f, 45f, RightWidth - 22f, 60f, ShellColors.Muted, 15f, TextAnchor.MiddleLeft, true);
            return;
        }
        float top = Details(side, title, seat, above, rank.Count, place, centre) + 8f, height = title != null ? 160f : BodyHeight - top;
        UnitCard(side, top, height, units, shared);
        if (title != null) LinkCard(side, top + height + 8f, BodyHeight - top - height - 8f, title);
        if (_palette && _layer != DeJureLayer.Tianxia) Palette(side);
        else if (_names && _layer != DeJureLayer.Tianxia) NamesCard(side);
    }

    // 上一级：王国法理的帝国法理、帝国法理的天下
    private static EmpireCore Above() => _selected switch
    {
        KingdomTitle title => EmpireCoreManager.LawfulCoreOf(title),
        EmpireCore core when _layer == DeJureLayer.Core => TianxiaSystem.Lead(core),
        _ => null
    };

    private static string AboveName(EmpireCore above) =>
        above == null ? T("none") : DeJureEditing.GroupName(_layer == DeJureLayer.Title ? DeJureLayer.Core : DeJureLayer.Tianxia, above);

    // 选中那片的名字、颜色、首府、上级；返回卡片的高
    private static float Details(Pane side, KingdomTitle title, City seat, EmpireCore above, int kin, int place, bool centre)
    {
        const float inner = RightWidth - 22f;
        object group = _selected;
        DeJureLayer layer = _layer;
        var core = layer == DeJureLayer.Core ? group as EmpireCore : null;
        bool sub = !string.IsNullOrEmpty(core?.sub_tianxia_name);
        List<EmpireCore> fellows = sub ? SubTianxia.Fellows(core).Where(other => other != core).ToList() : new List<EmpireCore>();
        List<string> joins = sub && fellows.Count == 0 && above != null
            ? SubTianxia.NamesIn(above).Where(name => name != core.sub_tianxia_name).ToList() : new List<string>();
        float height = title != null ? 295f : core != null ? 230f + (sub ? 66f : 0f) + (fellows.Count + joins.Count > 0 ? 32f : 0f) : 120f, y = 45f;
        Pane card = side.WholeCard(0f, 0f, RightWidth, height, T("selected", LayerName), Layers[(int)layer].icon);
        Pane swatch = card.Sub(RightWidth - 46f, 8f, 32f, 24f, "Color");
        Swatch(swatch, 0f, 0f, 32f, 24f, ColorOf(layer, group));
        if (layer != DeJureLayer.Tianxia)
            Tap(swatch, () =>
            {
                _palette = !_palette;
                RefreshRight();
            }, T("color"));
        void Caption(string icon, string text)
        {
            card.Icon(icon, 11f, y + 1f);
            card.Text(text, 44f, y, 84f, 30f, null, 15f);
        }
        Caption(Layers[(int)layer].icon, T("name"));
        // 名字后面一格打开「各文化名」：给每种文化各配一个名
        float nameWidth = layer == DeJureLayer.Tianxia ? inner - 105f : inner - 139f;
        if (layer != DeJureLayer.Tianxia)
        {
            Pane book = card.Sub(RightWidth - 41f, y, 30f, 30f, "CultureNames").Style(_names ? ShellStyle.ChipOn : ShellStyle.Chip);
            book.Icon("open_book", 1f, 1f);
            Tap(book, () =>
            {
                _names = !_names;
                _palette = false;
                RefreshRight();
            }, LM.Get("culture_names") + " · " + LM.Get("culture_names_rule"));
        }
        card.Input(116f, y, nameWidth, 30f, GroupName(group), "", text =>
        {
            DeJureEditing.Rename(layer, group, text);
            if (_root != null) Changed();
        });
        y += 33f;
        if (title != null)
        {
            Caption("tablet", LM.Get("province_name"));
            card.Input(116f, y, inner - 105f, 30f, title.data.province_name, "", text =>
            {
                DeJureEditing.RenameProvince(title, text);
                if (_root != null) Changed();
            });
            y += 33f;
            Caption("city", LM.Get("prefecture_name"));
            card.Input(116f, y, inner - 105f, 30f, title.data.prefecture_name, PrefectureNaming.AutoName(title), text =>
            {
                DeJureEditing.RenamePrefecture(title, text);
                if (_root != null) Changed();
            });
            y += 33f;
        }
        Caption("city", T("tool_seat"));
        card.Text(seat == null ? T("none") : seat.GetCityName(), 130f, y, inner - 119f, 30f, null, 15f, TextAnchor.MiddleRight);
        y += 32f;
        if (layer == DeJureLayer.Tianxia) return height;
        DeJureLayer up = layer + 1;
        Caption(Layers[(int)up].icon, T("layer_" + Layers[(int)up].key));
        Pane link = card.Sub(130f, y, inner - 119f, 30f, "Above");
        link.Text(AboveName(above), 0f, 0f, link.W, 30f, above == null ? ShellColors.Muted : ShellColors.Gold, 15f, TextAnchor.MiddleRight);
        if (above != null) Tap(link, () => Show(up), T("go_above"));
        y += 32f;
        if (title != null)
        {
            // 地区中心的开关，旁边写同系里按重要度排第几
            Caption("crown", LM.Get("title_centre"));
            card.Text(TitleImportanceSystem.PlaceText(kin, place), 122f, y, 132f, 30f, kin > 1 && place == 1 ? ShellColors.Gold : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            Pane toggle = card.Sub(261f, y + 4f, 44f, 22f, "Centre");
            toggle.Toggle(0f, 0f, centre, null);
            Tap(toggle, () =>
            {
                DeJureEditing.SetCentre(title, !centre);
                Changed();
            }, LM.Get(centre ? "title_centre_unset" : "title_centre_set") + " · " + LM.Get("title_centre_note"));
            y += 34f;
        }
        if (core != null) y = SubRows(card, core, above, sub, fellows, joins, y);
        const float half = (inner - 8f) / 2f;
        card.Button(T("locate"), 11f, y, half, 32f, Locate, true, size: 15f);
        card.Button(T("destroy"), 19f + half, y, half, 32f, () =>
        {
            string name = GroupName(group);
            Say(DeJureEditing.Destroy(layer, group) ? T("say_destroyed", name) : T("say_failed"));
            Changed();
        }, true, size: 15f);
        return height;
    }

    // 子天下(见 SubTianxia)：开关、子天下名，同名的其他几片(点了跳过去)或同一天下里已有的子天下(点了并进去)；返回下一行的 y
    private static float SubRows(Pane card, EmpireCore core, EmpireCore above, bool sub, List<EmpireCore> fellows, List<string> joins, float y)
    {
        const float inner = RightWidth - 22f;
        string realm = AboveName(above), name = GroupName(core);
        bool lead = above == core;
        card.Icon("envoy", 11f, y + 1f);
        card.Text(T("sub"), 44f, y, 84f, 30f, null, 15f);
        Pane toggle = card.Sub(261f, y + 4f, 44f, 22f, "Sub");
        toggle.Toggle(0f, 0f, sub, null);
        string rules = T("sub_rules", realm);
        if (lead && !sub) Tap(toggle, null, T("sub_lead", realm));
        else
            Tap(toggle, () =>
            {
                bool done = DeJureEditing.SetSubTianxia(core, sub ? "" : name);
                Say(!done ? T("say_failed") : sub ? T("say_sub_off", name) : T("say_sub_on", name, realm));
                Changed();
            }, sub ? T("sub_on", core.sub_tianxia_name, realm, rules) : T("sub_off", realm, rules));
        y += 34f;
        if (!sub) return y;
        card.Icon("tablet", 11f, y + 1f);
        card.Text(T("sub_name"), 44f, y, 84f, 30f, null, 15f);
        card.Input(116f, y, inner - 105f, 30f, core.sub_tianxia_name, name, text =>
        {
            DeJureEditing.SetSubTianxia(core, string.IsNullOrWhiteSpace(text) ? name : text);
            if (_root != null) Changed();
        });
        y += 33f;
        // 亲疏三档：内藩可并入，外藩、远藩不并入(见 SubTianxia.Standing)
        card.Icon("hands", 11f, y + 1f);
        card.Text(LM.Get("tianxia_sub_tier"), 44f, y, 70f, 30f, null, 15f);
        const float part = (inner - 105f - 8f) / 3f;
        for (int tier = SubTianxia.Inner; tier <= SubTianxia.Far; tier++)
        {
            int pick = tier;
            bool on = core.sub_tianxia_tier == tier;
            Pane chip = card.Sub(116f + tier * (part + 4f), y + 2f, part, 26f, "Tier").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
            chip.Text(TianxiaWindow.TierName(tier), 0f, 0f, part, 26f, on ? ShellColors.Gold : ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            Tap(chip, () =>
            {
                if (DeJureEditing.SetSubTier(core, pick)) Changed();
            }, TianxiaWindow.TierName(tier) + LM.Get("punct_colon") + TianxiaWindow.TierTip(tier));
        }
        y += 33f;
        if (fellows.Count + joins.Count == 0) return y;
        card.Text(T(fellows.Count > 0 ? "sub_fellows" : "sub_join"), 44f, y, 70f, 30f, ShellColors.Muted, 14f);
        float x = 116f;
        foreach (EmpireCore other in fellows)
            x = SubChip(card, x, y, GroupName(other), false, () => Select(other), T("sub_go", GroupName(other)));
        foreach (string target in joins)
            x = SubChip(card, x, y, target, true, () =>
            {
                Say(DeJureEditing.SetSubTianxia(core, target) ? T("say_sub_joined", name, target) : T("say_failed"));
                Changed();
            }, T("sub_join_tip", target));
        return y + 32f;
    }

    // 一枚小签，放不下就不放；返回下一枚的 x
    private static float SubChip(Pane card, float x, float y, string text, bool join, UnityAction action, string tip)
    {
        float width = Pane.TextWidth(text, 14f) + (join ? 32f : 18f);
        if (x + width > RightWidth - 11f) return x;
        Pane chip = card.Sub(x, y + 2f, width, 26f, "SubChip").Style(join ? ShellStyle.ChipOn : ShellStyle.Chip);
        chip.Text(text, 8f, 0f, width - (join ? 24f : 10f), 26f, join ? ShellColors.Gold : ShellColors.Text, 14f);
        if (join) chip.Text("+", width - 20f, 0f, 14f, 26f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
        Tap(chip, action, tip);
        return x + width + 6f;
    }

    // 右栏重画的依据里加上子天下：名字、同名的几片、天下里已有的子天下名
    private static string SubKey()
    {
        if (_layer != DeJureLayer.Core || _selected is not EmpireCore core) return "";
        EmpireCore lead = TianxiaSystem.Lead(core);
        return "|sub:" + core.sub_tianxia_name + "|" + core.sub_tianxia_tier + "|" + (lead == core) + "|" + string.Join(",", SubTianxia.Fellows(core).Select(other => other.id + GroupName(other))) +
               "|" + (lead == null ? "" : string.Join(",", SubTianxia.NamesIn(lead)));
    }

    private static void Lock(Pane pane, float x, float y, Action release)
    {
        Pane cell = pane.Sub(x, y, 28f, 28f, "Lock");
        cell.Icon("lock", 0f, 0f);
        Tap(cell, () =>
        {
            release();
            Changed();
        }, T("unpin"));
    }

    // 各文化名：盖在下面的卡片上
    private static void NamesCard(Pane side)
    {
        const float top = 80f;
        Pane board = side.Sub(0f, top, RightWidth, BodyHeight - top, "CultureNamesBoard").Style(ShellStyle.CardOn);
        object group = _selected;
        DeJureLayer layer = _layer;
        CultureNamesView.Draw(board, 11f, 11f, RightWidth - 22f, BodyHeight - top - 22f, 1, group, (culture, name) =>
        {
            DeJureEditing.SetCultureName(layer, group, culture, name);
            if (_root != null) Changed();
        }, "dejure_desk_names");
    }

    // 调色板：盖在下面的卡片上；头一格交还自动
    private static void Palette(Pane side)
    {
        IReadOnlyList<string> colors = DeJureMap.Colors(_layer == DeJureLayer.Core);
        int now = _selected is KingdomTitle title ? title.data.map_color : ((EmpireCore)_selected).map_color;
        const int columns = 7;
        Pane board = side.Sub(0f, 40f, RightWidth, 18f + (colors.Count / columns + 1) * 40f, "Palette").Style(ShellStyle.CardOn);
        for (int i = -1; i < colors.Count; i++)
        {
            int index = i, at = i + 1;
            Pane cell = board.Sub(13f + at % columns * 42f, 11f + at / columns * 40f, 36f, 34f, "Swatch");
            if (i < 0)
            {
                cell.Style(now < 0 ? ShellStyle.ChipOn : ShellStyle.Chip);
                cell.Text("A", 0f, 0f, 36f, 34f, ShellColors.Text, 16f, TextAnchor.MiddleCenter);
            }
            else
            {
                cell.Fill(0f, 0f, 36f, 34f, now == i ? ShellColors.Cream : ShellColors.Edge);
                cell.Fill(3f, 3f, 30f, 28f, Hex(colors[i]));
            }
            Tap(cell, () =>
            {
                DeJureEditing.SetColor(_selected, index);
                _palette = false;
                Changed();
            }, T(i < 0 ? "color_auto" : "color"));
        }
    }

    private static void UnitCard(Pane side, float y, float height, List<object> units, List<object> shared)
    {
        Pane card = side.WholeCard(0f, y, RightWidth, height, UnitWord, UnitIcon, (units.Count + Pending.Count).ToString());
        const float width = RightWidth - 22f, room = width - 14f;
        // 0 本来的、1 兼属进来的、2 正拖着要划进来的
        List<(object unit, int kind, string text)> chips = units.Select(unit => (unit, 0)).Concat(shared.Select(unit => (unit, 1)))
            .Concat(Pending.Select(unit => (unit, 2))).Select(item => (item.Item1, item.Item2, DeJureEditing.UnitName(item.Item1))).ToList();
        // 先排一遍量出总高
        var spots = new List<Rect>();
        float x = 0f, top = 0f;
        foreach ((object _, int kind, string text) in chips)
        {
            float w = Mathf.Min(room, Pane.TextWidth(text, 15f) + (kind == 1 ? 64f : 38f));
            if (x > 0f && x + w > room)
            {
                x = 0f;
                top += 34f;
            }
            spots.Add(new Rect(x, top, w, 30f));
            x += w + 6f;
        }
        Pane area = card.Scroll(11f, 45f, width, height - 55f, top + 30f, "dejure_desk_units");
        for (int i = 0; i < chips.Count; i++)
        {
            (object unit, int kind, string text) = chips[i];
            Rect spot = spots[i];
            Pane chip = area.Sub(spot.x, spot.y, spot.width, 30f, "Unit").Style(kind == 2 ? ShellStyle.ChipOn : ShellStyle.Chip);
            if (kind == 1) chip.Icon("chain", 3f, 1f);
            float at = kind == 1 ? 33f : 9f;
            chip.Text(text, at, 0f, spot.width - at - 22f, 30f, kind == 2 ? ShellColors.Gold : kind == 1 ? ShellColors.Cyan : ShellColors.Text, 15f);
            chip.Text(kind == 2 ? "+" : "×", spot.width - 22f, 0f, 16f, 30f, kind == 2 ? ShellColors.Gold : ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            if (kind != 2) Tap(chip, () => TakeOff(unit, kind == 1), T(kind == 1 ? "chip_shared" : "chip_remove", text));
        }
    }

    private static void TakeOff(object unit, bool shared)
    {
        string name = DeJureEditing.UnitName(unit), from = GroupName(_selected);
        bool done = shared ? DeJureEditing.ToggleShare(_layer, _selected, unit) == false : DeJureEditing.Remove(_layer, unit);
        Say(done ? T(shared ? "say_unshared" : "say_removed", name, from) : T("say_failed"));
        Changed();
    }

    private static void LinkCard(Pane side, float y, float height, KingdomTitle title)
    {
        Pane card = side.WholeCard(0f, y, RightWidth, height, LM.Get("title_affinity_short"), "road_connect", T("pin_hint"));
        Pane list = card.Scroll(11f, 45f, RightWidth - 22f, height - 55f, _links.Count * 40f, "dejure_desk_links");
        for (int i = 0; i < _links.Count; i++)
        {
            (KingdomTitle other, TitleAffinitySystem.Parts parts) = _links[i];
            float top = i * 40f;
            Pane row = list.Sub(0f, top, 276f, 38f, "Link");
            Pane name = row.Sub(0f, 2f, 84f, 34f, "Other");
            Swatch(name, 0f, 8f, 18f, 18f, ColorOf(DeJureLayer.Title, other));
            name.Text(other.data.name, 24f, 0f, 60f, 34f);
            Tap(name, () => Select(other), other.data.name);
            TitleBondView.Choice(row, 90f, 2f, 48f, 32f, parts, value =>
            {
                DeJureEditing.PinAffinity(title, other, value);
                Changed();
            }, (cell, action, head, body) => Tap(cell, action, body == null ? head : head + " · " + body));
            if (parts.pinned) Lock(row, 246f, 4f, () => DeJureEditing.PinAffinity(title, other, null));
            // 整行垫一块接悬停的底，指着哪一行就在旁边摆出缘由
            row.Object.AddComponent<Image>().color = Color.clear;
            row.Object.AddComponent<FullScreenPeek>().Shown = on => Peek(on ? row : null, title, other, parts);
        }
    }

    private static GameObject _peek;

    // 亲疏的缘由：档、分数与四个分项，摆在右栏左边、与那一行齐平；右栏重排时跟着清掉
    private static void Peek(Pane row, KingdomTitle title, KingdomTitle other, TitleAffinitySystem.Parts parts)
    {
        if (_peek != null) UnityEngine.Object.Destroy(_peek);
        _peek = null;
        if (row == null || _right == null || title.isRekt() || other.isRekt()) return;
        const float width = 270f;
        TitleBond bond = TitleAffinitySystem.Bond(parts);
        string[] lines = TitleBondView.Detail(parts).Split('\n');
        float[] shares =
        {
            parts.geography / TitleAffinitySystem.MaxGeography, parts.culture / TitleAffinitySystem.MaxCulture,
            parts.core / TitleAffinitySystem.MaxCore, parts.history / TitleAffinitySystem.MaxHistory
        };
        float height = 54f + lines.Length * 26f, at = -_right.InverseTransformPoint(row.Rect.position).y / Pane.K;
        Pane card = Pane.Create(_right, -RightWidth - width - 6f, Mathf.Clamp(at - 10f, 0f, BodyHeight - height), width, height, "Peek").Style(ShellStyle.CardOn);
        _peek = card.Object;
        card.Icon(TitleBondView.Icon(bond), 12f, 8f);
        string score = TitleBondView.Score(parts);
        float tail = Pane.TextWidth(score, 14f) + 2f;
        card.Text(title.data.name + " · " + other.data.name, 46f, 8f, width - 66f - tail, 28f, ShellColors.Gold);
        card.Text(score, width - 12f - tail, 8f, tail, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        card.Fill(12f, 40f, width - 24f, 2f, ShellColors.Rule);
        for (int i = 0; i < lines.Length; i++)
        {
            card.Text(lines[i], 14f, 46f + i * 26f, 148f, 26f, null, 15f);
            if (i < shares.Length) card.Bar(166f, 54f + i * 26f, 90f, 10f, (Mathf.Clamp01(shares[i]), TitleBondView.Tint(bond)));
        }
        foreach (Graphic part in card.Object.GetComponentsInChildren<Graphic>()) part.raycastTarget = false;
    }

    #endregion
}

// 法理台的每帧输入与定时核对，挂在全屏画布上，画布关掉随之销毁
public sealed class DeJureDeskHost : MonoBehaviour
{
    private void Update() => DeJureDeskScreen.Tick(this);
}
