using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 一块图上指着哪一处、点了哪一处：find 按图上的位置(左上角起，0 ~ 1)找出那一处，没有给空；
// 指着的换了叫 point(离开给空)，点了叫 pick。会场图(SenateChart)、理念坐标图(IdeologyBoard)都用它
public sealed class PlotInput : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    private Func<float, float, object> _find;
    private Action<object> _point, _pick;
    private Camera _camera;
    private bool _inside;
    private object _over;

    public static void Attach(Pane pane, Func<float, float, object> find, Action<object> point, Action<object> pick)
    {
        pane.Object.AddComponent<Image>().color = Color.clear;
        var input = pane.Object.AddComponent<PlotInput>();
        input._find = find;
        input._point = point;
        input._pick = pick;
    }

    private object At(Vector2 screen)
    {
        var rect = (RectTransform)transform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, _camera, out Vector2 local)) return null;
        Rect area = rect.rect;
        return _find((local.x - area.xMin) / area.width, (area.yMax - local.y) / area.height);
    }

    public void OnPointerClick(PointerEventData data)
    {
        _camera = data.pressEventCamera;
        object spot = At(data.position);
        if (spot != null) _pick(spot);
    }

    public void OnPointerEnter(PointerEventData data)
    {
        _camera = data.enterEventCamera;
        _inside = true;
    }

    public void OnPointerExit(PointerEventData data)
    {
        _inside = false;
        if (_over != null) _point(_over = null);
    }

    private void Update()
    {
        if (!_inside) return;
        object spot = At(Input.mousePosition);
        if (!Equals(spot, _over)) _point(_over = spot);
    }
}
