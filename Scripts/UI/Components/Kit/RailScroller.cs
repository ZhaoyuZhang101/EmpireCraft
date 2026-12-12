using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 宽窗口左栏的视口(用户 2026-11-28 截图帝国窗口"这个界面超了"：左栏的国势画出了窗口底边)：
// 左栏放进一个裁边的视口(见 UIHelper.CreateWideWindowRail)，比视口高时滚轮滚动，右缘一条细条标出看到哪儿；
// 不超时照旧贴顶不动。左栏重画后变短了，滚过的位置跟着收回来
public class RailScroller : MonoBehaviour, IScrollHandler
{
    private const float Step = 24f, BarWidth = 2f, MinBar = 12f;
    public RectTransform Rail;
    private RectTransform _view, _bar;
    private float _offset;

    private void Awake()
    {
        _view = (RectTransform)transform;
        var bar = new GameObject("RailScrollBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _bar = bar.GetComponent<RectTransform>();
        _bar.SetParent(_view, false);
        _bar.anchorMin = _bar.anchorMax = _bar.pivot = new Vector2(1f, 1f);
        Image image = bar.GetComponent<Image>();
        image.color = new Color(0.95f, 0.76f, 0.29f, 0.6f);
        image.raycastTarget = false;
        bar.SetActive(false);
    }

    public void OnScroll(PointerEventData eventData)
    {
        _offset -= eventData.scrollDelta.y * Step;
        Apply();
    }

    private void LateUpdate() => Apply();

    private void Apply()
    {
        if (Rail == null || _view == null) return;
        float view = _view.rect.height, content = Rail.rect.height;
        float overflow = Mathf.Max(0f, content - view);
        _offset = Mathf.Round(Mathf.Clamp(_offset, 0f, overflow));
        Vector2 at = Rail.anchoredPosition;
        if (!Mathf.Approximately(at.y, _offset) || !Mathf.Approximately(at.x, 0f)) Rail.anchoredPosition = new Vector2(0f, _offset);
        bool show = overflow > 0.5f;
        if (_bar.gameObject.activeSelf != show) _bar.gameObject.SetActive(show);
        if (!show) return;
        // 细条压在卡片上面
        if (_bar.GetSiblingIndex() != _view.childCount - 1) _bar.SetAsLastSibling();
        float length = Mathf.Max(MinBar, view * view / content);
        _bar.sizeDelta = new Vector2(BarWidth, length);
        _bar.anchoredPosition = new Vector2(0f, -Mathf.Round((view - length) * (_offset / overflow)));
    }
}
