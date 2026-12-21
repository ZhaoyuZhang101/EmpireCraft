using EmpireCraft.Scripts.HelperFunc;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 点开的说明：贴着屏底的一条，点别处就收(那一下照样算数，不用先关它)
public static class TallNote
{
    private const float Pad = 12f, Head = 28f;
    private static Pane _card;
    private static int _shownAt;

    public static void Show(string title, string body)
    {
        Hide();
        TallCanvas.Ensure();
        string text = string.IsNullOrWhiteSpace(body) ? null : body.Trim('\n');
        float width = TallLayout.W - 16f, inner = width - 2f * Pad, most = TallLayout.H * 0.45f;
        float head = ShellText.HeightOf(title, inner, 17f), tall = text == null ? 0f : ShellText.HeightOf(text, inner, 15f), room = Mathf.Min(tall, most);
        head = Mathf.Max(Head, head);
        float height = Pad + head + (text == null ? 0f : 6f + room) + Pad;
        // 窗口开着让出底栏，地图上让出神力栏
        float low = ScrollWindow.isWindowActive() ? TallLayout.Bottom + 74f : TallCanvas.BarHeight() + 8f;
        _card = TallCanvas.Over("Note").Sub(8f, Mathf.Max(TallLayout.Top + 8f, TallLayout.H - low - height), width, height, "NoteCard").Style(ShellStyle.CardOn);
        _card.Paint.raycastTarget = true;
        _card.Text(title, Pad, Pad, inner, head, ShellColors.Gold, 17f, TextAnchor.MiddleLeft, true);
        if (text != null)
        {
            // 说明长过小半屏就在条里滚
            Pane list = _card.Scroll(Pad, Pad + head + 6f, inner + (tall > room ? 8f : 0f), room, tall);
            list.Paragraph(0f, 0f, tall > room ? inner - 8f : inner, text, ShellColors.Text, 15f);
        }
        _shownAt = Time.frameCount;
    }

    public static void Hide()
    {
        if (_card?.Rect != null) Object.Destroy(_card.Rect.parent.gameObject);
        _card = null;
    }

    public static void Tick()
    {
        if (_card?.Rect == null || Time.frameCount == _shownAt || !Input.GetMouseButtonDown(0)) return;
        if (!RectTransformUtility.RectangleContainsScreenPoint(_card.Rect, Input.mousePosition, null)) Hide();
    }
}

// 竖屏没有悬停：只有说明的(连灰按钮)点一下看，能办事的按住看
public sealed class TapTip : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    private const float HoldSeconds = 0.45f;

    private string _title, _body;
    private bool _acts;
    private PointerEventData _press;
    private float _pressedAt;

    public static void Attach(GameObject target, string title, string body)
    {
        TapTip tip = target.GetComponent<TapTip>() ?? target.AddComponent<TapTip>();
        tip._title = title;
        tip._body = body;
        tip._acts = target.GetComponent<Button>() != null;
        if (target.GetComponent<Graphic>() is { } graphic) graphic.raycastTarget = true;
    }

    public void OnPointerDown(PointerEventData data)
    {
        _press = data;
        _pressedAt = Time.unscaledTime;
    }

    public void OnPointerUp(PointerEventData data) => _press = null;

    public void OnPointerClick(PointerEventData data)
    {
        if (!_acts) TallNote.Show(_title, _body);
    }

    private void Update()
    {
        if (_press == null) return;
        if (_press.dragging || !_press.eligibleForClick) _press = null;
        else if (Time.unscaledTime - _pressedAt >= HoldSeconds)
        {
            // 看了说明，松手就不再照办
            _press.eligibleForClick = false;
            _press = null;
            TallNote.Show(_title, _body);
        }
    }

    private void OnDisable() => _press = null;
}
