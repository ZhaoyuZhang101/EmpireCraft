using System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Guide;

// 首次引导(画法同外壳，坐标是参考稿像素)：地图右上角一张「初识帝国」描金卡，列出几步，眼下这步可直接办；
// 这一步要按神力按钮的，按钮描金框、上方一个带尖角的说明(按钮所在的标签页、分类没开时先指它们)。
// 开着窗口、在读档、藏了界面时不显示；"不再显示"记在本机，入门窗口里可以重来
public static class GuideCard
{
    private const float Width = 300f, TipPixels = 340f, TipWidth = TipPixels * Pane.K, PollSeconds = 0.3f;

    private static GameObject _card, _tip, _ring, _arrow;
    private static float _pollAt;
    private static string _drawn;
    private static bool _broken;

    // 教程里点了"带我去"：临时指一个按钮，点中它、开了窗口或过了时候就收起
    private const float PointSeconds = 20f;
    private static string _pointed;
    private static float _pointUntil;

    public static void Point(string power)
    {
        Show(false);
        Drop();
        _pointed = power;
        _pointUntil = Time.unscaledTime + PointSeconds;
    }

    private static void EndPoint()
    {
        _pointed = null;
        Drop();
    }

    private static void TickPoint()
    {
        if (!Ready || ScrollWindow.isWindowActive() || Time.unscaledTime > _pointUntil ||
            PowerButtonSelector.instance?.selectedButton?.name == _pointed)
        {
            // 刚关教程那一下窗口还没收完，等它
            if (ScrollWindow.isWindowActive() && Time.unscaledTime < _pointUntil - PointSeconds + 1.5f) return;
            EndPoint();
            return;
        }
        if (_tip == null) DrawPointer(CanvasMain.instance.canvas_ui.transform, LM.Get(_pointed), LM.Get(_pointed + "_description"), null);
        FollowButton();
    }

    // 拆掉卡与指引，下一回重画
    private static void Drop()
    {
        foreach (GameObject old in new[] { _card, _tip, _ring })
            if (old != null) UnityEngine.Object.Destroy(old);
        _card = _tip = _ring = _arrow = null;
        _drawn = null;
    }

    public static void Tick()
    {
        if (_broken || GuideSteps.Hidden && _pointed == null)
        {
            Show(false);
            return;
        }
        try
        {
            if (_pointed != null)
            {
                TickPoint();
                return;
            }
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
            _pointed = null;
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
        Drop();
        Transform canvas = CanvasMain.instance.canvas_ui.transform;
        GuideStep[] steps = GuideSteps.All;
        float finished = current == null ? ShellText.HeightOf(LM.Get("guide_card_finished"), Width - 2f * Pane.CardPadX) + 6f : 0f;
        float height = 45f + steps.Length * 40f + finished + 36f + 11f;
        Pane card = Panel(canvas, "EmpireCraftGuideCard", Width, height, LM.Get("guide_card_title"), "compass",
            $"{GuideSteps.DoneCount} / {steps.Length}", out _card);
        var rect = (RectTransform)_card.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(-6f, -6f);

        for (int i = 0; i < steps.Length; i++)
        {
            GuideStep step = steps[i];
            bool now = step == current;
            Pane row = card.Cell(0f, i * 40f, card.W, 36f, now);
            row.Picture(step.Icon, 6f, 4f, 28f, 28f, !step.Done && !now);
            row.Text(step.Line, 41f, 0f, card.W - 70f, 36f, step.Done ? ShellColors.Green : now ? ShellColors.Gold : ShellColors.Muted, 15f);
            if (step.Done) row.Text("✓", card.W - 26f, 0f, 20f, 36f, ShellColors.Green, 16f, TextAnchor.MiddleCenter);
        }
        float top = steps.Length * 40f, half = (card.W - 6f) / 2f;
        if (current == null) top += card.Paragraph(0f, top, card.W, LM.Get("guide_card_finished")) + 6f;
        if (current != null)
        {
            card.Button(current.DoLabel, 0f, top, half, 34f, () => current.Do());
            card.Button(LM.Get("guide_card_never"), half + 6f, top, half, 34f, () => GuideSteps.Hidden = true, true);
        }
        else
        {
            card.Button(LM.Get("guide_card_open_window"), 0f, top, half, 34f, () =>
            {
                GuideSteps.Hidden = true;
                ScrollWindow.showWindow(nameof(GuideWindow));
            });
            card.Button(LM.Get("guide_card_close"), half + 6f, top, half, 34f, () => GuideSteps.Hidden = true, true);
        }
        if (current?.PowerButton != null) DrawPointer(canvas, current.Title, current.Text, current.Tip);
    }

    // 描金卡：底挡住点到后面地图上的点击
    private static Pane Panel(Transform parent, string name, float width, float height, string title, string icon, string right, out GameObject root)
    {
        Pane holder = Pane.Create(parent, 0f, 0f, width, height, name);
        holder.Style(ShellStyle.Window).Paint.raycastTarget = true;
        root = holder.Object;
        return holder.Card(0f, 0f, width, height, title, icon, right, true);
    }

    private static void DrawPointer(Transform canvas, string title, string body, string note)
    {
        _ring = WideKit.CreateRing(canvas, "EmpireCraftGuideRing");
        const float inner = TipPixels - 2f * Pane.CardPadX;
        float text = ShellText.HeightOf(body, inner), more = note == null ? 0f : ShellText.HeightOf(note, inner, 14f);
        Pane tip = Panel(canvas, "EmpireCraftGuideTip", TipPixels, 45f + text + 4f + more + 9f, title, null, null, out _tip);
        ((RectTransform)_tip.transform).pivot = new Vector2(0.5f, 0f);
        tip.Paragraph(0f, 0f, inner, body);
        if (note != null) tip.Paragraph(0f, text + 4f, inner, note, ShellColors.Muted, 14f);
        _arrow = WideKit.CreateArrow(_tip.transform, "Arrow");
        _tip.SetActive(false);
        _ring.SetActive(false);
    }

    // 每帧：框和说明跟着按钮走(标签页滚动、换页)
    private static void FollowButton()
    {
        if (_tip == null) return;
        RectTransform target = _pointed != null || _card != null && _card.activeSelf ? Target() : null;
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

    // 指哪儿：按钮看得见就指按钮，标签页开着就指它那一类的开关，没开就指标签页
    private static RectTransform Target()
    {
        string name = _pointed ?? GuideSteps.Current?.PowerButton;
        if (name == null || !MainTab.TryFindButton(name, out PowerButton button, out PowerButton category)) return null;
        if (button.gameObject.activeInHierarchy) return (RectTransform)button.transform;
        if (category != null && category.gameObject.activeInHierarchy) return (RectTransform)category.transform;
        Button tabButton = MainTab.tab?.powerButton;
        return tabButton != null && tabButton.gameObject.activeInHierarchy ? (RectTransform)tabButton.transform : null;
    }
}
