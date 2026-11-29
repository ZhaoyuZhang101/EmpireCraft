using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 国旗国徽的界面小件(国史条目信息框、旗帜沿革、国情左栏；图来自 KingdomFlagSystem，已裁掉透明边、最近邻显示)：
//   · 旗徽并排：整面国旗(3:2)、圆徽，各配一行灰字说明；
//   · 沿革一行：小旗 + 年份 + 因何而换、哪种旗。
public static class FlagPlate
{
    private const float CardPadding = 12f;   // 同 WideKit 卡片内边距

    // 一张图(保持比例)放进布局
    public static Image AddPicture(Transform parent, Sprite sprite, float width, float height)
    {
        var go = new GameObject("FlagPicture", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        // NML 的布局组不接管子物体尺寸，现建的物体必须自己设 sizeDelta
        rect.sizeDelta = new Vector2(width, height);
        Image image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
        if (sprite == null) image.color = Color.clear;
        LayoutElement layout = go.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = width;
        layout.minHeight = layout.preferredHeight = height;
        return image;
    }

    // 旗徽并排：左整旗、右圆徽，图下各一行说明；没有图的一边空着
    public static void AddFlagPair(this AutoVertLayoutGroup card, float cardWidth, Sprite flag, Sprite badge, string flagLabel, string badgeLabel,
        float flagH = 50f, float badgeSize = 44f, float gap = 18f, float padding = CardPadding)
    {
        if (flag == null && badge == null) return;
        float inner = cardWidth - padding;
        float flagW = flagH * 120f / 86f;
        float used = (flag != null ? flagW : 0f) + (badge != null ? badgeSize : 0f) + (flag != null && badge != null ? gap : 0f);
        float side = Mathf.Max(0f, (inner - used) / 2f);
        var row = card.BeginHoriGroup(new Vector2(inner, flagH + 12f), TextAnchor.MiddleCenter, 0, new RectOffset((int)side, 0, 2, 0));
        if (flag != null) Column(row, flag, flagW, flagH, flagLabel);
        if (flag != null && badge != null) AddPicture(row.transform, null, gap, 4f);
        if (badge != null) Column(row, badge, badgeSize, flagH, badgeLabel);
    }

    private static void Column(AutoHoriLayoutGroup row, Sprite sprite, float width, float height, string label)
    {
        var column = row.BeginVertGroup(new Vector2(width, height + 11f), pSpacing: 1, pAlignment: TextAnchor.MiddleCenter,
            pPadding: new RectOffset(0, 0, 0, 0));
        AddPicture(column.transform, sprite, width, height);
        column.AddTextIntoVertLayout((label ?? "").ColorString(WideKit.Muted), true, TextAnchor.MiddleCenter, new Vector2(width + 20f, 9f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
    }

    // 沿革一行：小旗、年份、说明，隔行垫底
    public static AutoHoriLayoutGroup AddFlagHistoryRow(this AutoVertLayoutGroup card, float cardWidth, int index, Sprite flag, string date,
        string text, bool current)
    {
        float inner = cardWidth - CardPadding;
        const float height = 20f, flagH = 16f, flagW = flagH * 120f / 86f, dateWidth = 50f;
        var row = card.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, 4, new RectOffset(3, 3, 1, 1));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, height));
        AddPicture(row.transform, flag, flagW, flagH);
        row.AddTextIntoHoriLayout((date ?? "").ColorString(WideKit.Cyan), true, TextAnchor.MiddleLeft, new Vector2(dateWidth, 10f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        var label = row.AddTextIntoHoriLayout((text ?? "").ColorString(current ? WideKit.Gold : WideKit.Soft), true, TextAnchor.MiddleLeft,
            new Vector2(inner - 6f - flagW - dateWidth - 12f, 12f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        return row;
    }
}
