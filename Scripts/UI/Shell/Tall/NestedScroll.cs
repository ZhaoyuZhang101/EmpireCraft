using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 滚动区套滚动区：手指走的方向自己不滚，就把这一拖交给外层(竖着翻的名单里横着拖，整页跟着走)
public sealed class NestedScroll : ScrollRect
{
    private bool _passing;

    private GameObject Outer => transform.parent != null ? transform.parent.gameObject : null;

    public override void OnInitializePotentialDrag(PointerEventData data)
    {
        base.OnInitializePotentialDrag(data);
        if (Outer != null) ExecuteEvents.ExecuteHierarchy(Outer, data, ExecuteEvents.initializePotentialDrag);
    }

    public override void OnBeginDrag(PointerEventData data)
    {
        Vector2 moved = data.position - data.pressPosition;
        bool across = Mathf.Abs(moved.x) > Mathf.Abs(moved.y);
        _passing = across ? !horizontal : !vertical;
        if (!_passing) base.OnBeginDrag(data);
        else if (Outer != null) ExecuteEvents.ExecuteHierarchy(Outer, data, ExecuteEvents.beginDragHandler);
    }

    public override void OnDrag(PointerEventData data)
    {
        if (!_passing) base.OnDrag(data);
        else if (Outer != null) ExecuteEvents.ExecuteHierarchy(Outer, data, ExecuteEvents.dragHandler);
    }

    public override void OnEndDrag(PointerEventData data)
    {
        if (!_passing) base.OnEndDrag(data);
        else if (Outer != null) ExecuteEvents.ExecuteHierarchy(Outer, data, ExecuteEvents.endDragHandler);
        _passing = false;
    }
}

// 整页上左右一划换页签(已按竖屏重排、自己不横滚的页)
public sealed class PageSwipe : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    private const float Least = 60f;

    public global::System.Action<int> Turned;

    public void OnBeginDrag(PointerEventData data) { }
    public void OnDrag(PointerEventData data) { }

    public void OnEndDrag(PointerEventData data)
    {
        Vector2 moved = (data.position - data.pressPosition) * (TallLayout.W / Mathf.Max(1f, TallLayout.ColumnPx));
        if (Mathf.Abs(moved.x) < Least || Mathf.Abs(moved.x) < 2f * Mathf.Abs(moved.y)) return;
        Turned?.Invoke(moved.x < 0f ? 1 : -1);
    }
}
