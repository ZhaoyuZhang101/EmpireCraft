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

// AI 势力图层开着时右边的一张图例卡(参考稿 ai_clean01，用户 2026-12-21 "减少文字尽量用图例"，原先是三张)：
// 顶上点国徽换看哪一国、势力内几座城；议过两回政以上的画城数走势；下面图例，色块同地图上的地色与界线，后面列是哪几国。
// 没有的档不列；别国就是压暗的那些，也不列
public static class AiRealmPanel
{
    private const float RefWidth = 1600f, RefHeight = 900f, Wide = 240f, Zoom = 1.35f, RefreshSeconds = 1f, Row = 36f, Edge = 10f;
    // 国旗高是宽的几成(见 Pane.Flag)
    private const float FlagTall = 86f / 120f;
    private const int MostPoints = 16, MostFlags = 4, RowFlags = 4;
    // 图例从上到下的次序，各档色块里的图标(本国与附庸这些靠颜色，不加)
    private static readonly int[] Order =
        { AiRealmMap.Self, AiRealmMap.Vassal, AiRealmMap.Tribute, AiRealmMap.Ally, AiRealmMap.First, AiRealmMap.Guard, AiRealmMap.Spare };

    private static GameObject _root;
    private static RectTransform _host;
    private static string _drawn = "";
    private static float _checkAt;

    // 每帧(AiRuler.Tick 调)
    public static void Tick()
    {
        bool show = AiRealmMap.Active;
        if (show) AiRealmMap.Settle();
        show = show && AiRealmMap.Focus != null && !ScrollWindow.isWindowActive() && !FullScreen.IsOpen;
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

    // 卡上的东西变没变(变了才重画)
    private static string Key()
    {
        Kingdom focus = AiRealmMap.Focus;
        string kinds = string.Join(",", Order.Select(kind => AiRealmMap.Count(kind) + ":" + string.Join("+", AiRealmMap.RealmsOf(kind).Take(RowFlags + 1).Select(realm => realm.id))));
        return focus.id + "|" + focus.GetKingdomName() + "|" + kinds + "|" + string.Join(",", AiRealmMap.Realms().Select(realm => realm.id)) + "|" +
               (Seat(focus)?.decisions.LastOrDefault()?.at ?? 0d) + "|" + (Assault(focus)?.id ?? -1L) + "|" + LM.Get("ai_realm_kind_self");
    }

    private static AiRulerSeat Seat(Kingdom realm) => AiRulerBook.Seats.FirstOrDefault(seat => seat.kingdom == realm?.id);

    // 主攻的是哪一国(地图上不画军令箭头时图例也不列)
    private static Kingdom Assault(Kingdom focus) =>
        ScribeSettings.Current.ai_map_orders && focus.hasEnemies() && CorpsCommandSystem.AttackCity(focus) is { } target && target.data != null && !target.isRekt() ? target.kingdom : null;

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
        Kingdom assault = Assault(focus);
        List<int> rows = Order.Where(kind => kind == AiRealmMap.Self || AiRealmMap.Count(kind) > 0).ToList();
        List<float> trend = Seat(focus)?.decisions.Select(made => (float)made.cities).Where(cities => cities > 0f).ToList() ?? new List<float>();
        if (trend.Count > MostPoints) trend = trend.Skip(trend.Count - MostPoints).ToList();
        float curve = trend.Count >= 2 ? 44f : 0f, legend = 50f + curve + 10f;
        float tall = legend + (rows.Count + (assault != null ? 1 : 0)) * Row + 6f;

        Pane card = Pane.Create(_host, 0f, 0f, Wide, tall, "Card").Style(ShellStyle.Card);
        card.Paint.raycastTarget = true;
        card.Outline(0f, 0f, Wide, tall, ShellColors.Brass);
        Head(card, focus);
        if (curve > 0f)
        {
            card.Curve(Edge, 50f, Wide - Edge * 2f, curve, trend, trend[trend.Count - 1] >= trend[0] ? ShellColors.Green : ShellColors.Red);
            card.Hit(Edge, 50f, Wide - Edge * 2f, curve, null, LM.Get("ai_realm_trend"), trend[0] + " › " + trend[trend.Count - 1]);
        }
        card.Fill(Edge, legend - 6f, Wide - Edge * 2f, 2f, ShellColors.Rule);
        float at = legend;
        foreach (int kind in rows)
        {
            Swatch(card, focus, kind, at);
            float named = Name(card, LM.Get("ai_realm_kind_" + AiRealmMap.Kinds[kind]), at);
            if (kind != AiRealmMap.Self) Flags(card, AiRealmMap.RealmsOf(kind), at, named);
            at += Row;
        }
        if (assault != null)
        {
            Arrow(card, AiRealmMap.ColorOf(focus, AiRealmMap.Self).getColor().getColorMain(), at);
            Flags(card, new List<Kingdom> { assault }, at, Name(card, LM.Get("ai_realm_assault"), at));
        }
        _host.sizeDelta = new Vector2(Wide * Pane.K, tall * Pane.K);
    }

    // 色块后的名目；答字写到哪里为止
    private static float Name(Pane card, string text, float y)
    {
        float wide = Pane.TextWidth(text, 15f) + 4f;
        card.Text(text, 56f, y, wide, Row, ShellColors.Cream, 15f);
        return 56f + wide;
    }

    // 顶上：各 AI 执政之国的国徽，眼下看的那国带名字；右边势力内(本国连附庸、朝贡)几座城
    private static void Head(Pane card, Kingdom focus)
    {
        List<Kingdom> realms = AiRealmMap.Realms();
        string cities = AiRealmMap.Sway().ToString();
        float right = Pane.TextWidth(cities, 20f) + 14f, x = 8f, limit = Wide - right;
        // 多了只列得下的几枚，眼下看的总在
        List<Kingdom> shown = realms.Take(MostFlags).ToList();
        if (!shown.Contains(focus)) shown[shown.Count - 1] = focus;
        float name = Mathf.Min(Pane.TextWidth(focus.GetKingdomName(), 16f) + 8f, Mathf.Max(30f, limit - x - shown.Count * 38f - 6f));
        foreach (Kingdom realm in shown)
        {
            bool on = realm == focus;
            float wide = on ? 34f + name : 34f;
            Pane tab = card.Sub(x, 8f, wide, 34f, "Realm").Style(on ? ShellStyle.CellOn : ShellStyle.Cell);
            tab.Flag(realm, 4f, (34f - 26f * FlagTall) / 2f, 26f);
            if (on) tab.Text(realm.GetKingdomName(), 33f, 0f, name, 34f, ShellColors.Gold, 16f);
            Kingdom pick = realm;
            tab.Hit(0f, 0f, wide, 34f, () =>
            {
                if (on) KingdomOverviewWindow.Open(pick, KingdomOverviewWindow.AiRule);
                else AiRealmMap.SetFocus(pick);
                _drawn = "";
                _checkAt = 0f;
            }, realm.GetKingdomName(), LM.Get(on ? "ai_realm_click_open" : "ai_realm_click_focus"));
            x += wide + 4f;
        }
        card.Text(cities, Wide - right - 2f, 8f, right - 8f, 34f, ShellColors.Gold, 20f, TextAnchor.MiddleRight);
        card.Hit(Wide - right, 8f, right, 34f, null, LM.Get("ai_realm_cities"), string.Format(LM.Get("ai_realm_sway"), cities));
    }

    // 色块：地色与界线同地图上一样，不犯的是虚线框
    private static void Swatch(Pane card, Kingdom focus, int kind, float y)
    {
        const float x = Edge, wide = 36f, tall = 22f;
        float top = y + (Row - tall) / 2f;
        Color32 fill = AiRealmMap.ColorOf(focus, kind).getColor().getColorMain(), line = AiRealmMap.LineOf(kind);
        fill.a = 255;
        card.Fill(x, top, wide, tall, fill);
        if (!AiRealmMap.Dashed(kind)) card.Outline(x, top, wide, tall, line);
        else
        {
            for (float at = 0f; at < wide; at += 8f)
            {
                card.Fill(x + at, top, 5f, 2f, line);
                card.Fill(x + at, top + tall - 2f, 5f, 2f, line);
            }
            for (float at = 0f; at < tall; at += 8f)
            {
                card.Fill(x, top + at, 2f, 5f, line);
                card.Fill(x + wide - 2f, top + at, 2f, 5f, line);
            }
        }
        string icon = kind switch { AiRealmMap.Ally => "hands", AiRealmMap.First => "swords", AiRealmMap.Guard => "shield", _ => "" };
        if (icon.Length > 0) card.Icon(icon, x + (wide - 18f) / 2f, top + 2f, 18f);
    }

    // 主攻箭头的样子：本国色、金边
    private static void Arrow(Pane card, Color32 ink, float y)
    {
        float middle = y + Row / 2f;
        Color32 gold = AiRealmMap.LineOf(AiRealmMap.Self);
        ink.a = 255;
        card.Fill(Edge, middle - 5f, 24f, 10f, gold);
        for (int i = 0; i < 7; i++) card.Fill(Edge + 22f + i * 2f, middle - 12f + i * 2f, 2f, 24f - i * 4f <= 0f ? 2f : 24f - i * 4f, gold);
        card.Fill(Edge + 2f, middle - 3f, 22f, 6f, ink);
        for (int i = 0; i < 4; i++) card.Fill(Edge + 24f + i * 2f, middle - 8f + i * 2f, 2f, 16f - i * 4f <= 0f ? 2f : 16f - i * 4f, ink);
    }

    // 一行后面的国徽，多了写还有几国；点国徽镜头过去
    private static void Flags(Pane card, List<Kingdom> realms, float y, float from)
    {
        float x = Wide - Edge;
        int room = Mathf.Clamp(Mathf.FloorToInt((x - from) / 26f), 1, RowFlags), shown = realms.Count > room ? Mathf.Max(1, room - 1) : realms.Count;
        if (realms.Count > shown)
        {
            string more = "+" + (realms.Count - shown);
            float wide = Pane.TextWidth(more, 14f) + 4f;
            x -= wide;
            card.Text(more, x, y, wide, Row, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            card.Hit(x, y, wide, Row, null, LM.Get("ai_realm_kind_" + AiRealmMap.Kinds[AiRealmMap.KindOf(realms[0])]),
                string.Join(LM.Get("list_separator"), realms.Skip(shown).Select(realm => realm.GetKingdomName())));
        }
        for (int i = shown - 1; i >= 0; i--)
        {
            Kingdom realm = realms[i];
            x -= 26f;
            card.Flag(realm, x, y + (Row - 24f * FlagTall) / 2f, 24f, () =>
            {
                if (realm?.data != null && !realm.isRekt() && realm.hasCapital()) World.world.locatePosition(realm.capital.city_center);
            });
        }
    }
}
#endif
