#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// AI 势力图层开着时右边的侧栏(参考稿 ai_map04)：所看之国的各档城数、几国都交 AI 时点选看哪一国、历次议政时的城数走势
public static class AiRealmPanel
{
    private const float RefWidth = 1600f, RefHeight = 900f, Wide = 300f, Zoom = 1.35f, Gap = 8f, RefreshSeconds = 1f;
    private const int MostPoints = 16;

    private static GameObject _root;
    private static RectTransform _host;
    private static string _drawn = "";
    private static float _checkAt;

    // 每帧(AiRuler.Tick 调)
    public static void Tick()
    {
        bool show = AiRealmMap.Active && AiRealmMap.Focus != null && !ScrollWindow.isWindowActive() && !FullScreen.IsOpen;
        if (!show)
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            return;
        }
        Ensure();
        if (!_root.activeSelf)
        {
            _root.SetActive(true);
            _drawn = "";
        }
        if (Time.unscaledTime < _checkAt && _drawn.Length > 0) return;
        _checkAt = Time.unscaledTime + RefreshSeconds;
        string key = Key();
        if (key != _drawn) Draw(key);
    }

    // 牌上的数变没变(变了才重画)
    private static string Key()
    {
        Kingdom focus = AiRealmMap.Focus;
        string counts = string.Join(",", Enumerable.Range(0, AiRealmMap.Kinds.Length).Select(AiRealmMap.Count));
        AiRulerSeat seat = Seat(focus);
        return focus.id + "|" + focus.GetKingdomName() + "|" + counts + "|" + AiRealmMap.Realms().Count + "|" + (seat?.decisions.Count ?? 0) + "|" + LM.Get("ai_realm_panel");
    }

    private static AiRulerSeat Seat(Kingdom realm) => AiRulerBook.Seats.FirstOrDefault(seat => seat.kingdom == realm?.id);

    private static void Ensure()
    {
        if (_root != null) return;
        _root = new GameObject("EmpireCraftAiRealmPanel", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Object.DontDestroyOnLoad(_root);
        Canvas canvas = _root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1;
        CanvasScaler scaler = _root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        _host = (RectTransform)new GameObject("Panel", typeof(RectTransform)).transform;
        _host.SetParent(_root.transform, false);
        // 右上，让开顶上的按钮
        _host.anchorMin = _host.anchorMax = _host.pivot = new Vector2(1f, 1f);
        _host.anchoredPosition = new Vector2(-14f, -96f);
        _host.localScale = Vector3.one * (Zoom / Pane.K / 2f);
    }

    private static void Draw(string key)
    {
        _drawn = key;
        for (int i = _host.childCount - 1; i >= 0; i--) Object.Destroy(_host.GetChild(i).gameObject);
        Kingdom focus = AiRealmMap.Focus;
        float y = 0f;
        y += Legend(focus, y) + Gap;
        List<Kingdom> realms = AiRealmMap.Realms();
        if (realms.Count > 1) y += Chooser(focus, realms, y) + Gap;
        y += Trend(focus, y);
        _host.sizeDelta = new Vector2(Wide * Pane.K, y * Pane.K);
    }

    private static Pane Card(float y, float tall, string title, string icon, string right = null)
    {
        Pane card = Pane.Create(_host, 0f, y, Wide, tall, "Card").Style(ShellStyle.Card);
        card.Paint.raycastTarget = true;
        card.Outline(0f, 0f, Wide, tall, ShellColors.Brass);
        Pane head = card.Sub(2f, 2f, Wide - 4f, 34f, "Head").Style(ShellStyle.Header);
        head.Icon(icon, 6f, 4f, 26f);
        head.Text(title, 38f, 0f, Wide - 120f, 34f, ShellColors.Cream, 16f);
        if (right != null) head.Text(right, Wide - 120f, 0f, 108f, 34f, ShellColors.Gold, 14f, TextAnchor.MiddleRight);
        return card;
    }

    // 图例：一档一行，色块、名目、几座城；没有的档不列
    private static float Legend(Kingdom focus, float y)
    {
        var rows = Enumerable.Range(0, AiRealmMap.Kinds.Length).Where(kind => kind == 0 || kind < AiRealmMap.Kinds.Length - 1 && AiRealmMap.Count(kind) > 0).ToList();
        float tall = 44f + rows.Count * 26f + 8f;
        Pane card = Card(y, tall, string.Format(LM.Get("ai_realm_panel"), focus.GetKingdomName()), "ai_mark", string.Format(LM.Get("ai_realm_sway"), AiRealmMap.Sway()));
        card.Flag(focus, Wide - 34f, 44f, 26f, () => KingdomOverviewWindow.Open(focus, KingdomOverviewWindow.AiRule));
        float at = 44f;
        foreach (int kind in rows)
        {
            Color32 color = AiRealmMap.ColorOf(focus, kind).getColor().getColorMain();
            color.a = 255;
            card.Fill(12f, at + 5f, 26f, 16f, color);
            card.Outline(12f, at + 5f, 26f, 16f, ShellColors.Hex(0x1C140C), 1f);
            card.Text(LM.Get("ai_realm_kind_" + AiRealmMap.Kinds[kind]), 46f, at, 150f, 26f, ShellColors.Text, 15f);
            card.Text(AiRealmMap.Count(kind).ToString(), 190f, at, 64f, 26f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            at += 26f;
        }
        return tall;
    }

    // 看哪一国：一国一行，点了换着看
    private static float Chooser(Kingdom focus, List<Kingdom> realms, float y)
    {
        float tall = 44f + realms.Count * 34f + 6f;
        Pane card = Card(y, tall, LM.Get("ai_realm_choose"), "eye");
        float at = 44f;
        foreach (Kingdom realm in realms)
        {
            bool on = realm == focus;
            Pane row = card.Sub(8f, at, Wide - 16f, 30f, "Realm").Style(on ? ShellStyle.CellOn : ShellStyle.Cell);
            row.Flag(realm, 4f, 3f, 24f);
            row.Text(realm.GetKingdomName(), 36f, 0f, Wide - 110f, 30f, on ? ShellColors.Cream : ShellColors.Text, 15f);
            row.Text(realm.cities.Count.ToString(), Wide - 80f, 0f, 56f, 30f, ShellColors.Gold, 14f, TextAnchor.MiddleRight);
            Kingdom pick = realm;
            row.Hit(0f, 0f, Wide - 16f, 30f, () =>
            {
                AiRealmMap.SetFocus(pick);
                _drawn = "";
                _checkAt = 0f;
            });
            at += 34f;
        }
        return tall;
    }

    // 势力消长：历次议政时的城数
    private static float Trend(Kingdom focus, float y)
    {
        List<float> values = Seat(focus)?.decisions.Select(made => (float)made.cities).Where(cities => cities > 0f).ToList() ?? new List<float>();
        if (values.Count > MostPoints) values = values.Skip(values.Count - MostPoints).ToList();
        const float tall = 44f + 92f;
        string right = values.Count >= 2 ? values[0] + " › " + values[values.Count - 1] : null;
        Pane card = Card(y, tall, LM.Get("ai_realm_trend"), "list_rows", right);
        if (values.Count < 2)
        {
            card.Text(LM.Get("ai_realm_trend_none"), 12f, 44f, Wide - 24f, 80f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return tall;
        }
        card.Curve(12f, 50f, Wide - 24f, 74f, values, values[values.Count - 1] >= values[0] ? ShellColors.Green : ShellColors.Red);
        return tall;
    }
}
#endif
