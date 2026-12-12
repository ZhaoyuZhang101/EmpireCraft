using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Guide;

// 首次引导(参考稿 Tasks/ui-mockups/friendly-ui-1.png)：地图右上角一张「初识帝国」金框卡，列出几步，眼下这步可直接办；
// 这一步要按神力按钮的，按钮描金框、上方一个带尖角的说明(按钮所在的标签页没开时先指标签页)。
// 开着窗口、在读档、藏了界面时不显示；"不再显示"记在本机，入门窗口里可以重来
public static class GuideCard
{
    private const float Width = 150f, TipWidth = 170f, PollSeconds = 0.3f;

    private static GameObject _card, _tip, _ring, _arrow;
    private static float _pollAt;
    private static string _drawn;
    private static bool _broken;

    public static void Tick()
    {
        if (_broken || GuideSteps.Hidden)
        {
            Show(false);
            return;
        }
        try
        {
            if (Time.unscaledTime >= _pollAt)
            {
                _pollAt = Time.unscaledTime + PollSeconds;
                Refresh();
            }
            FollowButton();
        }
        catch (Exception exception)
        {
            // 引导出错就收起，不连累游戏
            _broken = true;
            Show(false);
            LogService.LogError($"首次引导出错，已收起: {exception}");
        }
    }

    private static bool Ready => World.world != null && Config.game_loaded && !SmoothLoader.isLoading() && CanvasMain.instance != null &&
                                 CanvasMain.instance.canvas_ui.enabled && !EmpireCraft.Scripts.Terminal.LightweightHostMode.SkipDrawing;

    private static void Refresh()
    {
        if (!Ready)
        {
            Show(false);
            return;
        }
        GuideSteps.Poll();
        GuideStep current = GuideSteps.Current;
        // 开着窗口时让开；世界里还没有国家、下一步做不了时也先不出来
        if (ScrollWindow.isWindowActive() || (current == null && !GuideSteps.AllDone))
        {
            Show(false);
            return;
        }
        string state = $"{GuideSteps.DoneCount}|{current?.Id}|{LM.Get("guide_card_title")}";
        if (_card == null || _drawn != state)
        {
            Draw(current);
            _drawn = state;
        }
        Show(true);
    }

    private static void Show(bool visible)
    {
        if (_card != null && _card.activeSelf != visible) _card.SetActive(visible);
        if (visible) return;
        if (_tip != null && _tip.activeSelf) _tip.SetActive(false);
        if (_ring != null && _ring.activeSelf) _ring.SetActive(false);
    }

    private static void Draw(GuideStep current)
    {
        foreach (GameObject old in new[] { _card, _tip, _ring })
            if (old != null) UnityEngine.Object.Destroy(old);
        _tip = _ring = _arrow = null;
        Transform canvas = CanvasMain.instance.canvas_ui.transform;
        AutoVertLayoutGroup card = Panel(canvas, "EmpireCraftGuideCard", Width, out _card);
        var rect = (RectTransform)_card.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(-6f, -6f);

        const float inner = Width - 12f;
        card.AddCardHead(Width, null, "guide_card_title", note: $"{GuideSteps.DoneCount} / {GuideSteps.All.Length}");
        foreach (GuideStep step in GuideSteps.All)
        {
            bool now = step == current;
            var row = card.BeginHoriGroup(new Vector2(inner, 15f), TextAnchor.MiddleLeft, 4, new RectOffset(5, 3, 0, 0));
            UIHelper.AddInsetBackground(row, new Vector2(inner, 15f));
            if (now) WideKit.AddLeadBar(row.transform);
            UIHelper.AddLayoutIcon(row.transform, step.Icon, 11f);
            string hex = step.Done ? WideKit.Green : now ? WideKit.Gold : WideKit.Muted;
            var text = row.AddTextIntoHoriLayout(step.Line.ColorString(hex), true, TextAnchor.MiddleLeft, new Vector2(inner - 23f, 13f));
            text.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(text);
        }
        if (current == null) card.AddParagraph(Width, LM.Get("guide_card_finished"));
        var buttons = card.BeginButtonStrip(Width);
        if (current != null)
        {
            buttons.AddPixelButton(current.DoLabel, WideKit.ButtonTone.Gold, () => current.Do());
            buttons.AddPixelButton(LM.Get("guide_card_never"), WideKit.ButtonTone.Plain, () => GuideSteps.Hidden = true);
        }
        else
        {
            buttons.AddPixelButton(LM.Get("guide_card_open_window"), WideKit.ButtonTone.Gold, () =>
            {
                GuideSteps.Hidden = true;
                ScrollWindow.showWindow(nameof(GuideWindow));
            });
            buttons.AddPixelButton(LM.Get("guide_card_close"), WideKit.ButtonTone.Plain, () => GuideSteps.Hidden = true);
        }
        if (current?.PowerButton != null) DrawPointer(canvas, current);
    }

    // 金框卡：垫一层深底(地图上不透出来)，也挡住点到后面地图上的点击
    private static AutoVertLayoutGroup Panel(Transform parent, string name, float width, out GameObject root)
    {
        AutoVertLayoutGroup column = UIHelper.CreateColumn(parent, name, width);
        root = column.gameObject;
        Image back = root.AddComponent<Image>();
        back.color = new Color(0.09f, 0.1f, 0.08f, 0.95f);
        back.raycastTarget = true;
        return column.BeginPanel(width, gold: true);
    }

    private static void DrawPointer(Transform canvas, GuideStep step)
    {
        _ring = WideKit.CreateRing(canvas, "EmpireCraftGuideRing");
        AutoVertLayoutGroup tip = Panel(canvas, "EmpireCraftGuideTip", TipWidth, out _tip);
        ((RectTransform)_tip.transform).pivot = new Vector2(0.5f, 0f);
        tip.AddCardHead(TipWidth, null, step.Title);
        tip.AddParagraph(TipWidth, step.Text);
        tip.AddParagraph(TipWidth, step.Tip, 6, WideKit.Muted);
        _arrow = WideKit.CreateArrow(_tip.transform, "Arrow");
        _tip.SetActive(false);
        _ring.SetActive(false);
    }

    // 每帧：框和说明跟着按钮走(标签页滚动、换页)
    private static void FollowButton()
    {
        if (_tip == null) return;
        RectTransform target = _card != null && _card.activeSelf ? Target() : null;
        bool visible = target != null;
        if (_tip.activeSelf != visible) _tip.SetActive(visible);
        if (_ring.activeSelf != visible) _ring.SetActive(visible);
        if (!visible) return;
        var canvas = (RectTransform)CanvasMain.instance.canvas_ui.transform;
        Rect box = target.rect;
        Vector3 low = canvas.InverseTransformPoint(target.TransformPoint(box.min));
        Vector3 high = canvas.InverseTransformPoint(target.TransformPoint(box.max));
        Rect screen = canvas.rect;
        float center = (low.x + high.x) / 2f;
        float middle = Mathf.Clamp(center, screen.xMin + 8f, screen.xMax - 8f);
        var ring = (RectTransform)_ring.transform;
        ring.localPosition = new Vector3(center, (low.y + high.y) / 2f);
        ring.sizeDelta = new Vector2(high.x - low.x + 4f, high.y - low.y + 4f);
        _ring.GetComponent<CanvasGroup>().alpha = Mathf.Lerp(0.45f, 1f, Mathf.PingPong(Time.unscaledTime * 1.4f, 1f));
        float half = TipWidth / 2f + 4f;
        float x = Mathf.Clamp(middle, screen.xMin + half, screen.xMax - half);
        _tip.transform.localPosition = new Vector3(x, high.y + 10f);
        // 尖角的原点在说明框下沿正中(框的轴心就在那里)
        _arrow.transform.localPosition = new Vector3(Mathf.Clamp(middle - x, -TipWidth / 2f + 8f, TipWidth / 2f - 8f), 0f);
    }

    // 指哪儿：按钮看得见就指按钮，所在标签页没开就指标签页
    private static RectTransform Target()
    {
        string name = GuideSteps.Current?.PowerButton;
        if (name == null || !MainTab.TryFindButton(name, out PowerButton button, out PowersTab tab)) return null;
        if (button.gameObject.activeInHierarchy) return (RectTransform)button.transform;
        Button tabButton = tab?.powerButton;
        return tabButton != null && tabButton.gameObject.activeInHierarchy ? (RectTransform)tabButton.transform : null;
    }
}
