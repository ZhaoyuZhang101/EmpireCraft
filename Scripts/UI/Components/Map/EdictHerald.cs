#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// AI 执政的诏书、一生关口、神谕回话上屏(参考稿 pc04、pd02；用户 2026-12-19"弹窗加个开关""调整下让他不要挡信息")：
//   · 只占左下角一小块，不罩全屏、不拦地图上的点击；一次只摆一张，后来的排着；
//   · 摆十来秒自己收成一枚小签(点开再看)，开着窗口时让开；
//   · 小事(一般的诏、国书往来)只在牌子上方冒一行，几秒就走；
//   · 牌上「不再弹出」= AI 设置里的弹窗开关，关了一张都不摆。
public static class EdictHerald
{
    private const float RefWidth = 1600f, RefHeight = 900f, Wide = 360f, Zoom = 1.35f;
    private const float ShowSeconds = 14f, OracleSeconds = 22f, ToastSeconds = 6f;
    private const int MostQueued = 6, MostToasts = 3, MostKept = 8;

    private sealed class Entry
    {
        public string Kind = "", Title = "", Era = "", Line = "", Sub = "";
        public Kingdom Realm;
        public PersonView Who, Other;
    }

    private static readonly Queue<Entry> Waiting = new();
    private static readonly List<Entry> Kept = new();
    private static readonly List<(string text, Kingdom realm, float until)> Toasts = new();
    private static Entry _current;
    private static float _until;
    private static bool _folded, _dirty;
    private static object _world;
    private static GameObject _root;
    private static RectTransform _host;

    // ───────── 交来的 ─────────
    public static void Card(string kind, Kingdom realm, PersonView who, string title, string era, string line, string sub, long other = -1L)
    {
        if (!AiRulerLife.Popups || realm?.data == null || string.IsNullOrEmpty(line)) return;
        var entry = new Entry { Kind = kind, Realm = realm, Who = who, Title = title ?? "", Era = era ?? "", Line = line, Sub = sub ?? "", Other = AiRulerLife.Person(other) };
        while (Waiting.Count >= MostQueued) Waiting.Dequeue();
        Waiting.Enqueue(entry);
        _dirty = true;
    }

    public static void Toast(Kingdom realm, string text)
    {
        if (!AiRulerLife.Popups || string.IsNullOrEmpty(text)) return;
        Toasts.Add((text, realm, Time.unscaledTime + ToastSeconds));
        if (Toasts.Count > MostToasts) Toasts.RemoveAt(0);
        _dirty = true;
    }

    // 关了弹窗开关：当场全收
    public static void Clear()
    {
        Waiting.Clear();
        Toasts.Clear();
        Kept.Clear();
        _current = null;
        _folded = false;
        _dirty = true;
        if (_root != null) _root.SetActive(false);
    }

    // ───────── 每帧 ─────────
    public static void Update()
    {
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            Clear();
        }
        if (!AiRulerLife.Popups)
        {
            if (_current != null || Waiting.Count > 0 || Toasts.Count > 0) Clear();
            return;
        }
        float now = Time.unscaledTime;
        if (Toasts.RemoveAll(toast => toast.until <= now || toast.realm?.data == null) > 0) _dirty = true;
        if (_current != null && !_folded && now >= _until) Fold();
        if ((_current == null || _folded) && Waiting.Count > 0) Next(now);
        bool any = _current != null || Toasts.Count > 0 || Kept.Count > 0;
        bool show = any && !ScrollWindow.isWindowActive() && !FullScreen.IsOpen;
        if (!show)
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            return;
        }
        Ensure();
        if (!_root.activeSelf)
        {
            _root.SetActive(true);
            _dirty = true;
        }
        // 底下神力栏会随界面缩放、收放而变高变矮：半秒量一回，牌子总摆在它上面
        if (now >= _measureAt)
        {
            _measureAt = now + 0.5f;
            float floor = Floor();
            if (Mathf.Abs(floor - _host.anchoredPosition.y) > 1f) _host.anchoredPosition = new Vector2(14f, floor);
        }
        if (_dirty) Draw();
    }

    private static void Next(float now)
    {
        _current = Waiting.Dequeue();
        _folded = false;
        _until = now + (_current.Kind == "oracle" ? OracleSeconds : ShowSeconds);
        Kept.Add(_current);
        if (Kept.Count > MostKept) Kept.RemoveAt(0);
        _dirty = true;
    }

    private static void Fold()
    {
        _folded = true;
        _dirty = true;
    }

    private static void Dismiss()
    {
        _current = null;
        if (Waiting.Count == 0) Kept.Clear();
        _dirty = true;
    }

    private static void Unfold()
    {
        _current ??= Kept.LastOrDefault();
        if (_current == null) return;
        _folded = false;
        _until = Time.unscaledTime + ShowSeconds;
        _dirty = true;
    }

    private static void TurnOff()
    {
        ScribeSettings.Current.ai_popups = false;
        ScribeSettings.Save();
        Clear();
    }

    // ───────── 画 ─────────
    private static void Ensure()
    {
        if (_root != null) return;
        _root = new GameObject("EmpireCraftEdictHerald", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Object.DontDestroyOnLoad(_root);
        Canvas canvas = _root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1;
        CanvasScaler scaler = _root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        _host = (RectTransform)new GameObject("Herald", typeof(RectTransform)).transform;
        _host.SetParent(_root.transform, false);
        // 左下角，让开底下的神力栏
        _host.anchorMin = _host.anchorMax = _host.pivot = Vector2.zero;
        _host.anchoredPosition = new Vector2(14f, Floor());
        _host.localScale = Vector3.one * (Zoom / Pane.K / 2f);
    }

    private static float _measureAt;
    private static Transform _bar;
    private static readonly Vector3[] Corners = new Vector3[4];

    // 原版底栏顶边折成本画布的单位，再空 8；找不到底栏就用 104
    private static float Floor()
    {
        try
        {
            if (_bar == null && CanvasMain.instance?.canvas_ui != null)
                _bar = CanvasMain.instance.canvas_ui.transform.Find("CanvasBottom/BottomElements/BottomElementsMover");
            if (_bar is not RectTransform rect || !rect.gameObject.activeInHierarchy) return 104f;
            Canvas canvas = CanvasMain.instance.canvas_ui;
            Camera eye = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            rect.GetWorldCorners(Corners);
            float top = 0f;
            for (int i = 0; i < 4; i++) top = Mathf.Max(top, RectTransformUtility.WorldToScreenPoint(eye, Corners[i]).y);
            // 本画布按高 900 缩放(matchWidthOrHeight = 1)
            float units = top * RefHeight / Mathf.Max(1f, Screen.height);
            return Mathf.Clamp(units + 8f, 8f, RefHeight * 0.6f);
        }
        catch
        {
            return 104f;
        }
    }

    private static void Draw()
    {
        _dirty = false;
        for (int i = _host.childCount - 1; i >= 0; i--) Object.Destroy(_host.GetChild(i).gameObject);
        float y = 0f;
        // 自下往上：牌子(或小签)，上面一行行小事
        if (_current != null && !_folded) y += DrawCard(_current) + 8f;
        else if (Kept.Count > 0) y += DrawChip() + 8f;
        foreach ((string text, Kingdom realm, float _) in Toasts.AsEnumerable().Reverse())
            y += DrawToast(text, realm, y) + 5f;
        _host.sizeDelta = new Vector2(Wide * Pane.K, y * Pane.K);
    }

    // 牌子：标题条(国旗、名目、年号)，头像与一句话，底下办了什么与按钮。返回高
    private static float DrawCard(Entry entry)
    {
        bool two = entry.Other.Exists;
        float textWide = Wide - (two ? 150f : 92f);
        string said = "“" + entry.Line + "”";
        float body = Mathf.Max(70f, Mathf.Min(PixelLabel.HeightOf(said, 17f, textWide - 4f), 17f * 1.3f * 5f) + 16f), tall = 42f + body + (entry.Sub.Length > 0 ? 24f : 0f) + 40f;
        Pane card = Pane.Create(_host, 0f, 0f, Wide, tall, "Card").Style(ShellStyle.Card);
        Pin(card, tall);
        card.Paint.raycastTarget = true;
        card.Outline(0f, 0f, Wide, tall, ShellColors.Brass);
        Pane head = card.Sub(2f, 2f, Wide - 4f, 38f, "Head").Style(ShellStyle.Header, ShellArt.Nation(entry.Realm));
        head.Flag(entry.Realm, 6f, 5f, 34f);
        head.Icon(Icon(entry.Kind), 44f, 7f, 24f);
        head.Text(entry.Title, 72f, 0f, Wide - 232f, 38f, ShellColors.Cream, 17f);
        head.Text(entry.Era, Wide - 158f, 0f, 86f, 38f, ShellColors.Hex(0xD8C9A0), 13f, TextAnchor.MiddleRight);
        // 定位：镜头飞到这一国近来办事的城(见 AiRulerMap.Focus)，没有就飞到都城
        Kingdom realm = entry.Realm;
        Pane locate = head.Sub(Wide - 66f, 6f, 26f, 26f, "Locate").Style(ShellStyle.ChipOn);
        locate.Icon("compass", 2f, 2f, 22f);
        locate.Hit(0f, 0f, 26f, 26f, () => Locate(realm), LM.Get("ai_ruler_herald_locate"));
        head.Square(Wide - 36f, 6f, "–", Fold, LM.Get("ai_ruler_herald_fold"));
        float x = 10f;
        card.Avatar(entry.Who, x, 48f, 56f, null, entry.Who.Alive ? () => ShellPeople.Open(entry.Who) : null, entry.Realm);
        if (two)
        {
            card.Avatar(entry.Other, x + 60f, 48f, 56f, null, entry.Other.Alive ? () => ShellPeople.Open(entry.Other) : null, entry.Realm);
            x += 60f;
        }
        card.Text(said, x + 66f, 44f, textWide, body, ShellColors.Hex(0xF1E4C0), 17f, TextAnchor.MiddleLeft, true);
        float at = 42f + body;
        if (entry.Sub.Length > 0)
        {
            card.Text(entry.Sub, 10f, at, Wide - 20f, 22f, ShellColors.Gold, 14f);
            at += 24f;
        }
        card.Text(entry.Realm.GetKingdomName() + (entry.Who.Alive ? " · " + entry.Who.Name : ""), 10f, at + 4f, 150f, 28f, ShellColors.Hex(0x9A9280), 13f);
        card.Button(LM.Get("ai_ruler_herald_off"), Wide - 214f, at + 4f, 110f, 28f, TurnOff, true, size: 13f,
            title: LM.Get("ai_ruler_herald_off"), body: LM.Get("ai_ruler_herald_off_tip"));
        card.Button(LM.Get("ai_ruler_herald_ok"), Wide - 98f, at + 4f, 88f, 28f, Dismiss, size: 14f);
        return tall;
    }

    // 收起来的小签：「诏」与件数，点开再看
    private static float DrawChip()
    {
        const float wide = 74f, tall = 34f;
        Pane chip = Pane.Create(_host, 0f, 0f, wide, tall, "Chip").Style(ShellStyle.ChipOn);
        Pin(chip, tall);
        chip.Paint.raycastTarget = true;
        chip.Icon("tablet", 6f, 5f, 24f);
        chip.Text(Kept.Count.ToString(), 34f, 0f, 34f, tall, ShellColors.Cream, 15f);
        chip.Hit(0f, 0f, wide, tall, Unfold, LM.Get("ai_ruler_herald_chip"), LM.Get("ai_ruler_herald_chip_tip"));
        return tall;
    }

    private static float DrawToast(string text, Kingdom realm, float y)
    {
        float wide = Mathf.Min(Wide, Pane.TextWidth(text, 14f) + 52f);
        const float tall = 30f;
        Pane toast = Pane.Create(_host, 0f, 0f, wide, tall, "Toast").Style(ShellStyle.Cell);
        Pin(toast, tall, y);
        toast.Paint.raycastTarget = false;
        if (realm?.data != null) toast.Flag(realm, 4f, 3f, 24f);
        toast.Text(text, 34f, 0f, wide - 40f, tall, ShellColors.Text, 14f);
        return tall;
    }

    // 从下往上摆：y 是离底的高
    private static void Pin(Pane pane, float tall, float y = 0f)
    {
        RectTransform rect = pane.Rect;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(0f, y * Pane.K);
    }

    private static void Locate(Kingdom realm)
    {
        if (AiRulerMap.Focus(realm) is { } city) World.world.locatePosition(city.city_center);
    }

    private static string Icon(string kind) => kind switch { "oracle" => "sun", "story" => "open_book", _ => "tablet" };
}
#endif
