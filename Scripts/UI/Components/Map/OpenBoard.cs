#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Terminal;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 开盘模式的直播牌子(参考稿 Tasks/ui-mockups/phone-open.png ⑤)：右上角入局的二维码、下面国力榜，底下大事横幅。
// 终端窗口里一个开关管这三样。开着窗口、看着 AI 势力图层时让开
public static class OpenBoard
{
    private const float RefWidth = 1600f, RefHeight = 900f, Wide = 200f, Zoom = 1.35f, RefreshSeconds = 1f, Row = 28f, BannerTall = 54f, BannerZoom = 1.5f;
    private const float FlagTall = 86f / 120f;
    private static readonly Color32 Player = ShellColors.Hex(0x8FE3D2);
    // 上横幅的事：图标、颜色。后面的字是 open_event_<哪一种>
    private static readonly Dictionary<string, (string icon, Color32 color)> Kinds = new()
    {
        ["war"] = ("swords", ShellColors.Red), ["rise"] = ("fire", ShellColors.Orange), ["ally"] = ("shield", ShellColors.Green),
        ["unally"] = ("broken_chain", ShellColors.Orange), ["fell"] = ("broken_chain", ShellColors.Red), ["submit"] = ("title", ShellColors.Gold)
    };

    private static GameObject _root;
    private static RectTransform _side, _banner;
    private static string _drawn = "";
    private static float _checkAt, _bannerEnd;
    private static int _seen;
    private static readonly Queue<TerminalHost.OpenEvent> Waiting = new();

    // 每帧(ModClass.Update 调)
    public static void Tick()
    {
        bool live = TerminalHost.OpenOn && TerminalHost.OpenBoardWanted && TerminalHost.Running;
        bool show = live && World.world != null && !ScrollWindow.isWindowActive() && !FullScreen.IsOpen && !AiRealmMap.Active;
        if (!show)
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            // 牌子收着时出的事不补放
            _seen = TerminalHost.OpenEvents.Count == 0 ? 0 : TerminalHost.OpenEvents[TerminalHost.OpenEvents.Count - 1].Id;
            Waiting.Clear();
            _bannerEnd = 0f;
            return;
        }
        Ensure();
        if (!_root.activeSelf)
        {
            _root.SetActive(true);
            Clear(_banner);
            _drawn = "";
        }
        Banner();
        if (Time.unscaledTime < _checkAt && _drawn.Length > 0) return;
        _checkAt = Time.unscaledTime + RefreshSeconds;
        List<TerminalHost.OpenInfo> rows = TerminalHost.OpenInfos.Where(info => info.Listed).Take(OpenModeRules.Config.board_rows).ToList();
        string key = TerminalHost.PairUrl() + "|" + TerminalHost.OpenPresent + "|" + TerminalHost.OpenFree + "|" + LM.Get("open_board_scan") + "|" +
                     string.Join(",", rows.Select(info => info.Id + info.Name + TerminalHost.OpenPlayer(info.Realm) + Power(info.Power)));
        if (key == _drawn) return;
        _drawn = key;
        DrawSide(rows);
    }

    private static string Power(double value) => value >= 1000000d ? (value / 1000000d).ToString("0.0") + "M" : value >= 10000d ? (value / 1000d).ToString("0") + "K" : value.ToString("0");

    private static void Ensure()
    {
        if (_root != null) return;
        _root = new GameObject("EmpireCraftOpenBoard", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Object.DontDestroyOnLoad(_root);
        Canvas canvas = _root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1;
        CanvasScaler scaler = _root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        _side = Host("Side", new Vector2(1f, 1f), new Vector2(-14f, -96f), Zoom);
        // 底下让开原版的工具栏
        _banner = Host("Banner", new Vector2(0.5f, 0f), new Vector2(0f, 176f), BannerZoom);
    }

    private static RectTransform Host(string name, Vector2 corner, Vector2 at, float zoom)
    {
        var host = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        host.SetParent(_root.transform, false);
        host.anchorMin = host.anchorMax = host.pivot = corner;
        host.anchoredPosition = at;
        host.localScale = Vector3.one * (zoom / Pane.K / 2f);
        return host;
    }

    private static void Clear(RectTransform host)
    {
        for (int i = host.childCount - 1; i >= 0; i--) Object.Destroy(host.GetChild(i).gameObject);
    }

    private static void DrawSide(List<TerminalHost.OpenInfo> rows)
    {
        Clear(_side);
        const float code = 150f, scan = code + 66f;
        float board = rows.Count > 0 ? 40f + rows.Count * Row + 6f : 0f, tall = scan + (board > 0f ? 8f + board : 0f);
        Pane card = Pane.Create(_side, 0f, 0f, Wide, scan, "Scan").Style(ShellStyle.Card);
        card.Outline(0f, 0f, Wide, scan, ShellColors.Brass);
        Texture2D picture = TerminalConnectCard.Code(TerminalHost.PairUrl());
        if (picture != null)
        {
            RawImage image = card.Sub((Wide - code) / 2f, 10f, code, code, "Code").Object.AddComponent<RawImage>();
            image.texture = picture;
            image.raycastTarget = false;
        }
        card.Text(LM.Get("open_board_scan"), 0f, code + 12f, Wide, 26f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
        card.Text(string.Format(LM.Get("open_board_crowd"), TerminalHost.OpenPresent, TerminalHost.OpenFree), 0f, code + 38f, Wide, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        if (board > 0f)
        {
            Pane list = Pane.Create(_side, 0f, scan + 8f, Wide, board, "Board").Style(ShellStyle.Card);
            list.Outline(0f, 0f, Wide, board, ShellColors.Brass);
            list.Icon("crown", 10f, 9f, 22f);
            list.Text(LM.Get("open_board_power"), 38f, 6f, Wide - 48f, 28f, ShellColors.Gold, 16f);
            for (int i = 0; i < rows.Count; i++)
            {
                TerminalHost.OpenInfo info = rows[i];
                float y = 38f + i * Row, x = 54f;
                string power = Power(info.Power), player = TerminalHost.OpenPlayer(info.Realm);
                float right = Wide - 10f - Pane.TextWidth(power, 14f) - 4f;
                list.Text((i + 1).ToString(), 8f, y, 16f, Row, i < 3 ? ShellColors.Gold : ShellColors.Muted, 15f);
                if (info.Realm?.data != null && !info.Realm.isRekt()) list.Flag(info.Realm, 24f, y + (Row - 24f * FlagTall) / 2f, 24f);
                // 名称长了各让一截：国名先占，不超过一半
                float name = Mathf.Min(Pane.TextWidth(info.Name, 15f) + 4f, player == null ? right - x : (right - x) * 0.55f);
                list.Text(info.Name, x, y, name, Row, ShellColors.Text, 15f);
                if (player != null) list.Text(player, x + name + 2f, y, Mathf.Max(10f, right - x - name - 2f), Row, Player, 14f);
                list.Text(power, right, y, Wide - 10f - right, Row, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            }
        }
        _side.sizeDelta = new Vector2(Wide * Pane.K, tall * Pane.K);
    }

    // ───────── 横幅 ─────────
    private static void Banner()
    {
        List<TerminalHost.OpenEvent> events = TerminalHost.OpenEvents;
        for (int i = events.Count - 1; i >= 0 && events[i].Id > _seen; i--)
            if (i == 0 || events[i - 1].Id <= _seen)
            {
                for (int k = i; k < events.Count; k++)
                    // 有人领着的国卷进去才上横幅；攒多了丢旧的
                    if (Kinds.ContainsKey(events[k].Kind) && (events[k].PlayerA != null || events[k].PlayerB != null)) Waiting.Enqueue(events[k]);
                break;
            }
        if (events.Count > 0) _seen = events[events.Count - 1].Id;
        while (Waiting.Count > 4) Waiting.Dequeue();
        if (Time.unscaledTime < _bannerEnd) return;
        if (_bannerEnd > 0f)
        {
            Clear(_banner);
            _bannerEnd = 0f;
        }
        if (Waiting.Count == 0) return;
        DrawBanner(Waiting.Dequeue());
        _bannerEnd = Time.unscaledTime + OpenModeRules.Config.banner_seconds;
    }

    private static void DrawBanner(TerminalHost.OpenEvent made)
    {
        Clear(_banner);
        (string icon, Color32 color) = Kinds[made.Kind];
        // 亡国的写在前头：某国 亡于 某国；没有得主的只写灭亡
        bool fell = made.Kind == "fell", alone = fell && made.NameA.Length == 0;
        string verb = LM.Get(alone ? "open_event_gone" : "open_event_" + made.Kind);
        var first = fell ? (made.B, made.NameB, made.PlayerB) : (made.A, made.NameA, made.PlayerA);
        var second = fell ? (made.A, made.NameA, made.PlayerA) : (made.B, made.NameB, made.PlayerB);
        const float size = 20f, gap = 10f, flag = 40f;
        float Side((Kingdom realm, string name, string player) side) =>
            flag + 8f + Pane.TextWidth(side.name, size) + 4f + (side.player == null ? 0f : Pane.TextWidth(side.player, size) + 12f);
        float middle = 26f + 6f + Pane.TextWidth(verb, size) + 4f;
        float wide = 16f + Side(first) + gap + middle + (alone ? 0f : gap + Side(second)) + 16f, x = 16f;
        Pane card = Pane.Create(_banner, 0f, 0f, wide, BannerTall, "Event").Style(ShellStyle.Card);
        card.Outline(0f, 0f, wide, BannerTall, ShellColors.Brass);
        void Draw((Kingdom realm, string name, string player) side)
        {
            if (side.realm?.data != null) card.Flag(side.realm, x, (BannerTall - flag * FlagTall) / 2f, flag);
            x += flag + 8f;
            float name = Pane.TextWidth(side.name, size) + 4f;
            card.Text(side.name, x, 0f, name, BannerTall, ShellColors.Text, size);
            x += name;
            if (side.player == null) return;
            float player = Pane.TextWidth(side.player, size) + 12f;
            card.Text(side.player, x + 6f, 0f, player, BannerTall, Player, size);
            x += player;
        }
        Draw(first);
        x += gap;
        card.Icon(icon, x, (BannerTall - 26f) / 2f, 26f);
        card.Text(verb, x + 32f, 0f, middle - 32f, BannerTall, color, size);
        x += middle + gap;
        if (!alone) Draw(second);
        _banner.sizeDelta = new Vector2(wide * Pane.K, BannerTall * Pane.K);
    }
}
#endif
