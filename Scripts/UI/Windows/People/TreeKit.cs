using System.Collections.Generic;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 人物树的取景与工具(家族树、世家世系表共用)：开头摆到哪、缩放钮、右下缩影。尺寸一律按参考稿像素
internal static class TreeKit
{
    // 装得下就全放下，装不下缩到还看得清为止，对准 aim
    public static void Place(GraphView graph, Pane card, float width, float height, Vector2 aim, Vector2 node)
    {
        Vector2 view = new Vector2(card.W, card.H) * Pane.K, content = new Vector2(width, height) * Pane.K;
        float scale = Mathf.Clamp(Mathf.Min(view.x / content.x, view.y / content.y), 0.75f, 1f);
        float Aim(float at, float all, float room) =>
            all * scale <= room + 0.5f ? 0f : Mathf.Clamp((all / 2f - at) * scale, -(all * scale - room) / 2f, (all * scale - room) / 2f);
        float down = content.y * scale <= view.y + 0.5f ? (view.y - content.y * scale) / 2f : -Aim(aim.y * Pane.K, content.y, view.y);
        graph.SetClampMargin(node * Pane.K);
        graph.SetContent(content, scale, new Vector2(Aim(aim.x * Pane.K, content.x, view.x), down));
    }

    // 左下：＋ － 归位；右下：全图缩影，金框是眼下看到的那一块
    public static void Tools(Pane card, GraphView graph, float width, float height, IEnumerable<(float x, float y, float w, float h, Color32 color)> nodes)
    {
        void Zoom(float factor)
        {
            (float scale, Vector2 at) = graph.View;
            float next = Mathf.Clamp(scale * factor, 0.45f, 2.5f);
            graph.RestoreView(next, at * (next / scale));
        }
        float tools = card.H - 30f;
        card.Square(4f, tools, "+", () => Zoom(1.25f), LM.Get("clan_tree_hint"));
        card.Square(34f, tools, "−", () => Zoom(0.8f), LM.Get("clan_tree_hint"));
        card.Square(64f, tools, "◎", () => graph.ResetView(), LM.Get("clanw_tree_reset"));

        // 树比框大不了多少时不用缩影
        if (width <= card.W * 1.15f && height <= card.H * 1.15f) return;
        const float mapW = 170f, mapH = 104f;
        Pane map = card.Sub(card.W - mapW, card.H - mapH, mapW, mapH, "Lens").Style(ShellStyle.Slot);
        float ratio = Mathf.Min((mapW - 8f) / width, (mapH - 8f) / height);
        Vector2 origin = new((mapW - width * ratio) / 2f, (mapH - height * ratio) / 2f);
        foreach ((float x, float y, float w, float h, Color32 color) in nodes)
            map.Fill(origin.x + x * ratio, origin.y + y * ratio, Mathf.Max(2f, w * ratio), Mathf.Max(2f, h * ratio), color);
        Image catcher = map.Sub(0f, 0f, mapW, mapH, "Catch").Object.AddComponent<Image>();
        catcher.color = Color.clear;
        catcher.gameObject.AddComponent<RectMask2D>();
        catcher.gameObject.AddComponent<TreeLens>().Setup(graph, new Vector2(width, height), new Vector2(card.W, card.H), ratio, origin);
    }
}

// 家族树的缩影：金框跟着树的缩放与位置走，点缩影把那一处挪到正中
internal sealed class TreeLens : MonoBehaviour, IPointerDownHandler, IDragHandler
{
    private GraphView _graph;
    private Vector2 _content, _view, _origin, _last = new(float.NaN, 0f);
    private float _ratio, _lastScale;
    private RectTransform _frame;

    public void Setup(GraphView graph, Vector2 content, Vector2 view, float ratio, Vector2 origin)
    {
        (_graph, _content, _view, _ratio, _origin) = (graph, content, view, ratio, origin);
        _frame = new GameObject("Frame", typeof(RectTransform)).GetComponent<RectTransform>();
        _frame.SetParent(transform, false);
        _frame.anchorMin = _frame.anchorMax = _frame.pivot = new Vector2(0f, 1f);
        Edge(new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -1f), Vector2.zero);
        Edge(Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 1f));
        Edge(Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(1f, 0f));
        Edge(new Vector2(1f, 0f), Vector2.one, new Vector2(-1f, 0f), Vector2.zero);
        LateUpdate();
    }

    private void Edge(Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        var edge = new GameObject("Edge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = (RectTransform)edge.transform;
        rect.SetParent(_frame, false);
        (rect.anchorMin, rect.anchorMax, rect.offsetMin, rect.offsetMax) = (min, max, offsetMin, offsetMax);
        Image image = edge.GetComponent<Image>();
        image.color = ShellColors.Gold;
        image.raycastTarget = false;
    }

    private void LateUpdate()
    {
        if (_graph == null || _frame == null) return;
        (float scale, Vector2 at) = _graph.View;
        if (at == _last && Mathf.Approximately(scale, _lastScale)) return;
        (_last, _lastScale) = (at, scale);
        // 视口正中落在内容的哪一点(参考稿像素，从内容左上角量)
        Vector2 middle = new(_content.x / 2f - at.x / Pane.K / scale, _content.y / 2f + at.y / Pane.K / scale);
        Vector2 size = _view / scale;
        _frame.anchoredPosition = new Vector2(_origin.x + (middle.x - size.x / 2f) * _ratio, -(_origin.y + (middle.y - size.y / 2f) * _ratio)) * Pane.K;
        _frame.sizeDelta = size * (_ratio * Pane.K);
    }

    public void OnPointerDown(PointerEventData eventData) => Aim(eventData);
    public void OnDrag(PointerEventData eventData) => Aim(eventData);

    private void Aim(PointerEventData eventData)
    {
        var rect = (RectTransform)transform;
        if (_graph == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventData.pressEventCamera, out Vector2 local)) return;
        Vector2 spot = (new Vector2(local.x, -local.y) / Pane.K - _origin) / _ratio;
        float scale = _graph.View.scale;
        _graph.RestoreView(scale, new Vector2(_content.x / 2f - spot.x, spot.y - _content.y / 2f) * (Pane.K * scale));
    }
}
