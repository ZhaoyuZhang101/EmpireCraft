using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 从底下推上来的面板：顶上一道金线、一根短拖条；拖着走，松手停到最近一档(见 TallRules.Settle)，拉到底收起。
// 停稳换了档才按新的高重画里面，拖的时候只挪不画。手指落在面板上时原版认作点在界面，地图不会跟着动
public sealed class Sheet : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public const float Grip = 18f;
    private const float Speed = 16f, RaiseBy = 44f;

    private Pane _clip, _sheet, _body;
    private float[] _stops;
    private float _shown, _target, _drawn, _lastMove;
    private Action<Pane> _draw;
    private Action _closed, _raised;
    private bool _dragging;

    public bool Dragging => _dragging;
    public bool Closing => _target <= 0f;

    // stops：从矮到高的几档(连拖条)；low：面板底边离屏底多高。raised：拖到顶还往上拉时叫它(国牌拉开整页)，没有就只停在最高一档
    public static Sheet Open(Pane host, float[] stops, float low, Action<Pane> draw, Action closed, Action raised = null)
    {
        float floor = TallLayout.H - low, most = stops[stops.Length - 1];
        Pane clip = host.Sub(0f, floor - most, TallLayout.W, most, "SheetClip");
        clip.Object.AddComponent<RectMask2D>();
        Pane pane = clip.Sub(0f, most, TallLayout.W, most, "Sheet");
        pane.Fill(0f, 0f, TallLayout.W, most, ShellColors.Body);
        pane.Fill(0f, 0f, TallLayout.W, 2f, ShellColors.Brass);
        pane.Fill((TallLayout.W - 52f) / 2f, 8f, 52f, 4f, ShellColors.Trim);
        pane.Paint.raycastTarget = true;
        var sheet = pane.Object.AddComponent<Sheet>();
        sheet._clip = clip;
        sheet._sheet = pane;
        sheet._stops = stops;
        sheet._draw = draw;
        sheet._closed = closed;
        sheet._raised = raised;
        sheet._target = stops[0];
        sheet.Redraw();
        return sheet;
    }

    public void Redraw()
    {
        if (_body?.Rect != null)
        {
            _body.Object.SetActive(false);
            Destroy(_body.Object);
        }
        _drawn = _target > 0f ? _target : _stops[0];
        _body = _sheet.Sub(0f, Grip, TallLayout.W, _drawn - Grip, "SheetBody");
        _draw(_body);
    }

    public void Fold() => _target = 0f;

    // 屏幕上这一点落在面板上
    public bool Holds(Vector2 point) => _sheet?.Rect != null && RectTransformUtility.RectangleContainsScreenPoint(_sheet.Rect, point, null);

    public void Drop()
    {
        if (_clip?.Rect != null) Destroy(_clip.Object);
    }

    private void Place()
    {
        float most = _stops[_stops.Length - 1];
        _sheet.Rect.anchoredPosition = new Vector2(0f, -(most - _shown) * Pane.K);
    }

    private void Update()
    {
        if (_dragging || Mathf.Approximately(_shown, _target)) return;
        _shown = Mathf.Lerp(_shown, _target, 1f - Mathf.Exp(-Speed * Time.unscaledDeltaTime));
        if (Mathf.Abs(_shown - _target) < 0.6f) _shown = _target;
        Place();
        if (!Mathf.Approximately(_shown, _target)) return;
        if (_target <= 0f) _closed?.Invoke();
        else if (!Mathf.Approximately(_drawn, _target)) Redraw();
    }

    private static float Px(float screen) => screen * TallLayout.W / Mathf.Max(1f, TallLayout.ColumnPx);

    public void OnBeginDrag(PointerEventData data)
    {
        _dragging = true;
        _lastMove = 0f;
    }

    public void OnDrag(PointerEventData data)
    {
        float by = Px(data.delta.y);
        _lastMove = Mathf.Lerp(_lastMove, by / Mathf.Max(0.001f, Time.unscaledDeltaTime), 0.5f);
        _shown = Mathf.Clamp(_shown + by, 0f, _stops[_stops.Length - 1]);
        Place();
    }

    public void OnEndDrag(PointerEventData data)
    {
        _dragging = false;
        float up = Px(data.position.y - data.pressPosition.y);
        if (_raised != null && up > RaiseBy)
        {
            _raised();
            return;
        }
        _target = TallRules.Settle(_shown, _lastMove, _stops);
    }
}
