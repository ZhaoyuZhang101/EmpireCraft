using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using NeoModLoader.General.UI.Prefabs;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 「卷册」组件库：宽窗口(WideScrollWindow)常用部件，一行调用。约定：
//   · 左栏部件宽度固定为 UIHelper.RailWidth；
//   · 右栏页面级部件(AddKpiRow、AddCardGrid、AddEmptyCard)传页宽(PageWidth / UIHelper.PageMainWidth)；
//   · 卡片内部件(AddColorStrip、AddPersonRow、AddMetricRow、AddListRow)传卡片外宽，内部自动扣掉卡片左右内边距 12，
//     与 UIHelper.AddCardTitle / AddHeroStat 一致；
//   · 颜色用 WideKit 里的常量(金、青、灰、绿、红、橙、值)，数值好坏用 Grade 取色。
// 典型页面：
//   rail.AddRailTitle("天下帝国", "现存 5 · 已亡 0");
//   var menu = rail.BeginRailMenu("按文化");  menu.AddRailOption(icon, "华夏", "3", selected, () => {...}, 0);
//   page.AddPageHeader(PageWidth, "现存帝国", "5 国");
//   page.AddKpiRow(PageWidth, ("辖城", "197", WideKit.Green), ("人口", "40万", WideKit.Cyan), ("最久", "633年", WideKit.Gold));
//   page.AddCardGrid(PageWidth, empires, 2, (row, width, empire) =>
//   {
//       var card = row.BeginColumnCard(width);
//       card.AddColorStrip(width, color);
//       UIHelper.AddCardTitle(card, width, name, WideKit.Hex(textColor), "帝制", 0f);
//       card.AddPersonRow(width, emperor, "皇帝", emperor.getName(), "年号 崇恒 · 在位 26 年");
//       card.AddMetricRow(width, ("城", "31", WideKit.Green), ("正统", "71", WideKit.Grade(71, 70, 40)));
//       UIHelper.MakeClickable(card.gameObject, () => Open(empire));
//   });
//   var list = page.BeginCard(PageWidth, "已亡帝国", WideKit.Muted, "3");
//   list.AddListRow(PageWidth, 0, icon, "某朝", "延续 120 年 · 末代 某某", () => OpenHistory());
//   card.AddButtonRow(PageWidth, ("act_a", "加冕", () => {...}), ("act_b", "绝罚", () => {...}));
//   card.AddTableRow(PageWidth, -1, null, "物资", 80f, ("年产", null), ("年需", null));          // 表头
//   card.AddTableRow(PageWidth, 0, icon, "粮食", 80f, ("1.2万", WideKit.Value), ("1.5万", WideKit.Red));
//   card.AddToggleRow(PageWidth, 0, "平滑国界", "国界逐像素判定……", on, "开启", () => {...}, "重启生效");   // 设置页开关
//   card.AddStepperRow(PageWidth, 1, "战争强制结束", "打满这么多年……", "10", "年", text => {...}, () => {...}, () => {...});
public static class WideKit
{
    public const string Gold = "#E8BC55", Cyan = "#8FB8BC", Muted = "#8D9690", Green = "#7DB86A",
        Red = "#D0604C", Orange = "#D9934A", Value = "#E6E0D0", Soft = "#C8C2B4";

    private const float CardPadding = 12f;

    public static string Hex(Color color) => "#" + ColorUtility.ToHtmlStringRGB(color);

    // 数值好坏取色：不低于 good 绿，不低于 fair 金，否则红(反过来"越低越好"的传 higherIsBetter: false)
    public static string Grade(float value, float good, float fair, bool higherIsBetter = true) => higherIsBetter
        ? value >= good ? Green : value >= fair ? Gold : Red
        : value <= good ? Green : value <= fair ? Gold : Red;

    #region 左栏

    // 左栏首卡：金色标题 + 灰色副标题
    public static AutoVertLayoutGroup AddRailTitle(this AutoVertLayoutGroup rail, string title, string subtitle = null,
        string frame = "FactionFrame_dominate")
    {
        var card = rail.BeginRailCard(frame);
        card.AddRailText(title.ColorString(Gold), 10, 14f);
        if (!string.IsNullOrEmpty(subtitle)) card.AddRailText(subtitle.ColorString(Muted), 6, 9f);
        return card;
    }

    // 左栏菜单卡(放 AddRailOption)：可带青色小标题
    public static AutoVertLayoutGroup BeginRailMenu(this AutoVertLayoutGroup rail, string heading = null)
    {
        var card = rail.BeginRailCard();
        if (!string.IsNullOrEmpty(heading)) card.AddRailText(heading.ColorString(Cyan), 7, 10f);
        return card;
    }

    // 左栏可选一行：图标 + 名称 + 右侧数量，选中的金字垫深色底，整行可点(筛选、翻页、主从列表)
    public static AutoHoriLayoutGroup AddRailOption(this AutoVertLayoutGroup menu, Sprite icon, string label, string count,
        bool selected, UnityAction action, int index, float height = 15f)
    {
        float inner = UIHelper.RailWidth - 8f;
        var row = menu.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
        if (selected || index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, height));
        UIHelper.AddLayoutIcon(row.transform, icon, 10f);
        float countWidth = string.IsNullOrEmpty(count) ? 0f : 21f;
        float labelWidth = inner - 6f - (icon != null ? 13f : 0f) - countWidth - (countWidth > 0f ? 3f : 0f);
        var text = row.AddTextIntoHoriLayout(label.ColorString(selected ? Gold : Value), true, TextAnchor.MiddleLeft,
            new Vector2(labelWidth, height - 2f));
        text.UseFixedFontSize(selected ? 8 : 7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(text);
        if (countWidth > 0f)
            row.AddTextIntoHoriLayout(count.ColorString(selected ? Gold : Muted), true, TextAnchor.MiddleRight,
                new Vector2(countWidth, height - 2f)).UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        UIHelper.MakeClickable(row.gameObject, action);
        bool backed = selected || index % 2 == 0;
        if (selected) AddLeadBar(row.transform);
        if (action != null) AddHoverTintAt(row.gameObject, backed ? 1 : 0);
        return row;
    }

    // 行左缘一条金边(选中、眼下这一步)：压在垫底上面、文字下面，行里须先垫了底
    public static void AddLeadBar(Transform row) =>
        Layer(row, Rgb(Gold), Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(1.5f, 0f)).transform.SetSiblingIndex(1);

    // 描在别的控件外面的金框(引导指着的按钮)：不挡点击，带 CanvasGroup 好做闪动
    public static GameObject CreateRing(Transform parent, string name, float thick = 2f)
    {
        var ring = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
        ring.transform.SetParent(parent, false);
        CanvasGroup group = ring.GetComponent<CanvasGroup>();
        group.interactable = group.blocksRaycasts = false;
        Color gold = Rgb(Gold);
        Layer(ring.transform, gold, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, thick));
        Layer(ring.transform, gold, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -thick), Vector2.zero);
        Layer(ring.transform, gold, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(thick, 0f));
        Layer(ring.transform, gold, new Vector2(1f, 0f), Vector2.one, new Vector2(-thick, 0f), Vector2.zero);
        return ring;
    }

    // 说明框下沿朝下的尖角：一级一级收窄的金条
    public static GameObject CreateArrow(Transform parent, string name)
    {
        var arrow = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
        arrow.transform.SetParent(parent, false);
        ((RectTransform)arrow.transform).sizeDelta = Vector2.zero;
        arrow.GetComponent<LayoutElement>().ignoreLayout = true;
        for (int i = 0; i < 5; i++)
            Layer(arrow.transform, Rgb(Gold), Vector2.zero, Vector2.zero, new Vector2(i - 5f, -i - 1f), new Vector2(5f - i, -i));
        return arrow;
    }

    // 左栏去处一行(打开别的窗口、做一件事)：小图标 + 名称 + 右侧"›"，等宽，悬停整行垫金(见 AddHoverTint)。
    // 放在 BeginRailMenu 开的卡里，一张卡列几行
    public static AutoHoriLayoutGroup AddRailLink(this AutoVertLayoutGroup menu, Sprite icon, string label, UnityAction action,
        string hex = null, float height = 15f)
    {
        float inner = UIHelper.RailWidth - 8f;
        var row = menu.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
        row.gameObject.name = "RailLink";
        UIHelper.AddLayoutIcon(row.transform, icon, 10f);
        float labelWidth = inner - 6f - (icon != null ? 13f : 0f) - 9f;
        var text = row.AddTextIntoHoriLayout(label.ColorString(hex ?? Value), true, TextAnchor.MiddleLeft, new Vector2(labelWidth, height - 2f));
        text.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(text);
        row.AddTextIntoHoriLayout("›".ColorString(Muted), true, TextAnchor.MiddleRight, new Vector2(6f, height - 2f))
            .UseFixedFontSize(8, HorizontalWrapMode.Overflow);
        UIHelper.MakeClickable(row.gameObject, action);
        AddHoverTint(row.gameObject);
        return row;
    }

    // 悬停垫金、按下更深：铺满的一层白图(不挡点击、不占布局)作按钮的着色目标，平时全透明
    private static void AddHoverTint(GameObject target)
    {
        Button button = target.GetComponent<Button>();
        if (button == null) return;
        var tint = new GameObject("HoverTint", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
        var rect = (RectTransform)tint.transform;
        rect.SetParent(target.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.SetAsFirstSibling();
        tint.GetComponent<LayoutElement>().ignoreLayout = true;
        Image image = tint.GetComponent<Image>();
        image.color = Color.white;
        image.raycastTarget = false;
        ColorBlock colors = ColorBlock.defaultColorBlock;
        colors.normalColor = colors.selectedColor = colors.disabledColor = new Color(1f, 1f, 1f, 0f);
        colors.highlightedColor = new Color(0.95f, 0.76f, 0.29f, 0.22f);
        colors.pressedColor = new Color(0.95f, 0.76f, 0.29f, 0.4f);
        colors.fadeDuration = 0.05f;
        button.targetGraphic = image;
        button.colors = colors;
        button.transition = Selectable.Transition.ColorTint;
    }

    private static AutoVertLayoutGroup _linkCard;

    // 左栏整宽按钮：画成去处一行(AddRailLink)，接连几个并进同一张卡(以前一个按钮一张卡、原版大红按钮，叠起来很杂，
    // 群友 10-30 "王国界面要美化一下，这个太丑了")
    public static void AddRailButton(this AutoVertLayoutGroup rail, string id, string label, UnityAction action, Sprite icon = null)
    {
        Transform parent = rail.transform;
        bool follows = _linkCard != null && _linkCard.transform.parent == parent && parent.childCount > 0 &&
                       parent.GetChild(parent.childCount - 1) == _linkCard.transform;
        if (!follows) _linkCard = rail.BeginRailCard();
        _linkCard.AddRailLink(icon, label, action).gameObject.name = id;
    }

    #endregion

    #region 右栏(页面级)

    // 一排主指标格(等宽平分页宽)
    public static AutoHoriLayoutGroup AddKpiRow(this AutoVertLayoutGroup page, float width,
        params (string label, string value, string hex)[] tiles)
    {
        var row = page.BeginColumns(width);
        if (tiles.Length == 0) return row;
        float tile = (width - (tiles.Length - 1) * UIHelper.CardGap) / tiles.Length;
        foreach ((string label, string value, string hex) in tiles) UIHelper.AddKpiTile(row, tile, label, value, hex);
        return row;
    }

    // 一排带图标的主指标格：左图标，右边上小灰标签、下大字数值，数值后可跟一小段补充(增减)
    public static AutoHoriLayoutGroup AddIconKpiRow(this AutoVertLayoutGroup page, float width,
        params (Sprite icon, string label, string value, string hex, string extra, string extraHex)[] tiles)
    {
        var row = page.BeginColumns(width);
        if (tiles.Length == 0) return row;
        const float height = 28f, icon = 14f;
        float tile = (width - (tiles.Length - 1) * UIHelper.CardGap) / tiles.Length, text = tile - icon - 11f;
        foreach (var item in tiles)
        {
            var cell = row.BeginHoriGroup(new Vector2(tile, height), TextAnchor.MiddleLeft, 3, new RectOffset(4, 4, 0, 0));
            UIHelper.AddInsetBackground(cell, new Vector2(tile, height));
            UIHelper.AddLayoutIcon(cell.transform, item.icon, icon);
            var lines = cell.BeginVertGroup(new Vector2(text, height - 2f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
                pPadding: new RectOffset(0, 0, 0, 0));
            string head = (item.label ?? "").ColorString(Muted);
            if (!string.IsNullOrEmpty(item.extra)) head += " " + item.extra.ColorString(item.extraHex ?? Muted);
            var top = lines.AddTextIntoVertLayout(head, true, TextAnchor.MiddleLeft, new Vector2(text, 9f));
            top.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(top);
            var value = lines.AddTextIntoVertLayout((item.value ?? "").ColorString(item.hex ?? Value), true, TextAnchor.MiddleLeft,
                new Vector2(text, 14f));
            value.UseFixedFontSize(10, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(value);
        }
        return row;
    }

    // 卡片网格：每行 columns 张、等宽，逐个调用 drawCard(行, 卡宽, 数据)；卡片在回调里用 row.BeginColumnCard(卡宽) 开
    public static void AddCardGrid<TItem>(this AutoVertLayoutGroup page, float width, IList<TItem> items, int columns,
        Action<AutoHoriLayoutGroup, float, TItem> drawCard)
    {
        if (items == null || items.Count == 0 || drawCard == null) return;
        columns = Mathf.Max(1, columns);
        float cardWidth = (width - (columns - 1) * UIHelper.CardGap) / columns;
        for (int start = 0; start < items.Count; start += columns)
        {
            var row = page.BeginColumns(width);
            for (int i = start; i < Mathf.Min(items.Count, start + columns); i++) drawCard(row, cardWidth, items[i]);
        }
    }

    // 空状态：一张卡，标题 + 可选的说明
    public static AutoVertLayoutGroup AddEmptyCard(this AutoVertLayoutGroup page, float width, string title, string hint = null)
    {
        var card = page.BeginCard(width, title);
        if (!string.IsNullOrEmpty(hint))
            card.AddTextIntoVertLayout(hint.ColorString(Muted), true, TextAnchor.UpperLeft,
                    new Vector2(width - CardPadding, 30f), mode: HorizontalWrapMode.Wrap)
                .UseFixedFontSize(7, HorizontalWrapMode.Wrap);
        return card;
    }

    #endregion

    #region 卡片内

    // 色条(国色、派系色)：卡片顶端一条定高色块
    public static void AddColorStrip(this AutoVertLayoutGroup card, float cardWidth, Color color, float height = 3f)
    {
        float width = cardWidth - CardPadding;
        var strip = new GameObject("ColorStrip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(LayoutElement));
        var rect = strip.GetComponent<RectTransform>();
        rect.SetParent(card.transform, false);
        // NML 的布局组不接管子物体尺寸，现建的物体必须自己设 sizeDelta(默认 100×100 会撑满卡片)
        rect.sizeDelta = new Vector2(width, height);
        Image image = strip.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        LayoutElement layout = strip.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = width;
        layout.minHeight = layout.preferredHeight = height;
    }

    // 人物行：头像 + 小灰称谓 / 金色姓名 / 一行说明(年号、在位、官职……)
    public static AutoHoriLayoutGroup AddPersonRow(this AutoVertLayoutGroup card, float cardWidth, Actor actor,
        string caption, string name, string detail = null) =>
        card.AddPersonRow(cardWidth, EmpireCraft.Scripts.GeneralSystems.PersonView.Of(actor), caption, name, detail);

    // 同上，按人物视图(君主、城主改纯数据后多半没有实体)：有实体的头像同上，没有实体的按人物表画、点开本人概览
    public static AutoHoriLayoutGroup AddPersonRow(this AutoVertLayoutGroup card, float cardWidth,
        EmpireCraft.Scripts.GeneralSystems.PersonView person, string caption, string name, string detail = null)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 32f), TextAnchor.MiddleLeft, 4, new RectOffset(0, 0, 0, 0));
        row.AddPersonViewIntoHoriLayout(person);
        float textWidth = inner - 36f;
        var lines = row.BeginVertGroup(new Vector2(textWidth, 30f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        if (!string.IsNullOrEmpty(caption))
            lines.AddTextIntoVertLayout(caption.ColorString(Muted), true, TextAnchor.MiddleLeft, new Vector2(textWidth, 9f))
                .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        var nameText = lines.AddTextIntoVertLayout((name ?? "").ColorString(Gold), true, TextAnchor.MiddleLeft,
            new Vector2(textWidth, 12f));
        nameText.UseFixedFontSize(9, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(nameText);
        if (!string.IsNullOrEmpty(detail))
        {
            var detailText = lines.AddTextIntoVertLayout(detail.ColorString(Soft), true, TextAnchor.MiddleLeft,
                new Vector2(textWidth, 9f));
            detailText.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(detailText);
        }
        return row;
    }

    // 指标行：深色内嵌底，等宽几格(上小灰标签、下亮色数值)
    public static AutoHoriLayoutGroup AddMetricRow(this AutoVertLayoutGroup card, float cardWidth,
        params (string label, string value, string hex)[] cells)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 22f), TextAnchor.MiddleLeft, 0, new RectOffset(0, 0, 0, 0));
        UIHelper.AddInsetBackground(row, new Vector2(inner, 22f));
        if (cells.Length == 0) return row;
        float cell = inner / cells.Length;
        foreach ((string label, string value, string hex) in cells)
            UIHelper.AddMetricCell(row, cell, label, value, string.IsNullOrEmpty(hex) ? Value : hex);
        return row;
    }

    // 按钮行：几个按钮等宽平分卡片内宽
    public static AutoHoriLayoutGroup AddButtonRow(this AutoVertLayoutGroup card, float cardWidth,
        params (string id, string label, UnityAction action)[] buttons)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 16f), TextAnchor.MiddleCenter, 3, new RectOffset(0, 0, 0, 0));
        if (buttons.Length == 0) return row;
        float width = (inner - 3f * (buttons.Length - 1)) / buttons.Length;
        foreach ((string id, string label, UnityAction action) in buttons)
            row.AddButtonIntoHoriLayout(id, label, action, size: new Vector2(width, 15f));
        return row;
    }

    // 列表行：隔行垫底，图标 + 标题(定宽) + 说明(其余宽度，过长悬停滚动)，可点
    public static AutoHoriLayoutGroup AddListRow(this AutoVertLayoutGroup card, float cardWidth, int index, Sprite icon,
        string title, string detail, UnityAction action = null, string titleHex = Soft, float titleWidth = 100f,
        IReadOnlyList<string> traits = null)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 15f), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, 15f));
        UIHelper.AddLayoutIcon(row.transform, icon, 10f);
        // 行尾的特质格(科名、名将名臣等，见 AddTraitTile)：先给它们留出宽度
        float used = 6f + (icon != null ? 13f : 0f) + (traits?.Count ?? 0) * (InlineTraitTile + 3f);
        var name = row.AddTextIntoHoriLayout((title ?? "").ColorString(titleHex), true, TextAnchor.MiddleLeft,
            new Vector2(titleWidth, 13f));
        name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        if (!string.IsNullOrEmpty(detail))
        {
            var text = row.AddTextIntoHoriLayout(detail.ColorString(Muted), true, TextAnchor.MiddleLeft,
                new Vector2(Mathf.Max(10f, inner - used - titleWidth - 3f), 13f));
            text.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(text);
        }
        if (traits != null)
            foreach (string trait in traits) row.AddTraitTile(trait, InlineTraitTile);
        if (action != null) UIHelper.MakeClickable(row.gameObject, action);
        return row;
    }

    // 开关行(设置页)：名称(可带橙色小标，如"重启生效") + 灰色说明 | 右侧开关块(色点 + 状态字)；整行可点
    public static AutoHoriLayoutGroup AddToggleRow(this AutoVertLayoutGroup card, float cardWidth, int index, string title,
        string detail, bool on, string state, UnityAction toggle, string badge = null)
    {
        var row = BeginSettingRow(card, cardWidth, index, title, detail, badge, out AutoHoriLayoutGroup control);
        const float width = 46f;
        var pill = control.BeginHoriGroup(new Vector2(width, 14f), TextAnchor.MiddleLeft, 3, new RectOffset(5, 3, 0, 0));
        UIHelper.AddInsetBackground(pill, new Vector2(width, 14f));
        AddDot(pill.transform, on ? Green : Muted, 5f);
        pill.AddTextIntoHoriLayout((state ?? "").ColorString(on ? Green : Muted), true, TextAnchor.MiddleLeft,
            new Vector2(width - 16f, 13f)).UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        UIHelper.MakeClickable(row.gameObject, toggle);
        return row;
    }

    // 数值行(设置页)：名称 + 灰色说明 | 右侧 [-] 输入框 [+] 单位；输入框只收整数，回车或离开时交给 commit
    public static TextInput AddStepperRow(this AutoVertLayoutGroup card, float cardWidth, int index, string title,
        string detail, string value, string unit, UnityAction<string> commit, UnityAction minus, UnityAction plus,
        string badge = null)
    {
        BeginSettingRow(card, cardWidth, index, title, detail, badge, out AutoHoriLayoutGroup control);
        control.AddButtonIntoHoriLayout("wide_step_minus", "-", minus, size: new Vector2(13f, 14f));
        TextInput input = UnityEngine.Object.Instantiate(TextInput.Prefab, null);
        input.Setup(value ?? "", commit);
        const float inputWidth = 30f, inputHeight = 16f;
        input.SetSize(new Vector2(inputWidth, inputHeight));
        // 窄框里不要右侧的笔形图标，文字铺满居中
        input.icon.gameObject.SetActive(false);
        Text text = input.input.textComponent;
        if (text != null)
        {
            text.resizeTextMinSize = 6;
            text.resizeTextMaxSize = 9;
            text.alignment = TextAnchor.MiddleCenter;
            text.rectTransform.sizeDelta = new Vector2(inputWidth - 4f, inputHeight - 2f);
            text.transform.localPosition = new Vector3(-inputWidth / 2f + 2f, 0f);
        }
        input.input.contentType = InputField.ContentType.IntegerNumber;
        input.input.characterLimit = 6;
        control.AddChild(input.gameObject);
        control.AddButtonIntoHoriLayout("wide_step_plus", "+", plus, size: new Vector2(13f, 14f));
        control.AddTextIntoHoriLayout((unit ?? "").ColorString(Muted), true, TextAnchor.MiddleLeft,
            new Vector2(SettingControlWidth - 13f * 2f - inputWidth - 2f * 3f, 13f)).UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        return input;
    }

    private const float SettingControlWidth = 80f;

    // 设置行骨架：隔行垫底；左边名称与说明(说明按字数估行数定高，不会压到下一行)，右边留出控件区
    private static AutoHoriLayoutGroup BeginSettingRow(AutoVertLayoutGroup card, float cardWidth, int index, string title,
        string detail, string badge, out AutoHoriLayoutGroup control)
    {
        float inner = cardWidth - CardPadding;
        float textWidth = inner - 6f - 4f - SettingControlWidth;
        float detailHeight = UIHelper.EstimateWrappedLines(detail, 6, textWidth) * 8f;
        float height = Mathf.Max(18f, 12f + detailHeight + 5f);
        var row = card.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, 4, new RectOffset(3, 3, 2, 3));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, height));
        var lines = row.BeginVertGroup(new Vector2(textWidth, height - 5f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        string name = (title ?? "").ColorString(Value);
        if (!string.IsNullOrEmpty(badge)) name += "  " + badge.ColorString(Orange);
        var nameText = lines.AddTextIntoVertLayout(name, true, TextAnchor.MiddleLeft, new Vector2(textWidth, 12f));
        nameText.UseFixedFontSize(8, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(nameText);
        if (detailHeight > 0f)
            lines.AddTextIntoVertLayout(detail.ColorString(Muted), true, TextAnchor.UpperLeft, new Vector2(textWidth, detailHeight))
                .UseFixedFontSize(6, HorizontalWrapMode.Wrap);
        control = row.BeginHoriGroup(new Vector2(SettingControlWidth, 16f), TextAnchor.MiddleRight, 2, new RectOffset(0, 0, 0, 0));
        return row;
    }

    // 族谱头像(在世、已故、虚拟族人都行)：外面包一层定宽竖排组，直接塞进横排会错位
    public static void AddIdentityAvatar(this AutoHoriLayoutGroup row, PersonalClanIdentity person, UnityAction click,
        float size = 30f)
    {
        var holder = row.BeginVertGroup(new Vector2(size, size), pSpacing: 0, pAlignment: TextAnchor.MiddleCenter,
            pPadding: new RectOffset(0, 0, 0, 0));
        if (person == null) return;
        SimpleButton frame = UIHelper.CreateAvatarView(person.actor_id, click, person.is_alive, person);
        holder.AddChild(frame.gameObject);
        if (size != 30f) frame.transform.localScale = Vector3.one * (size / 30f);
        holder.transform.localPosition = Vector3.zero;
    }

    // 族谱人物行(在世、已故、虚拟族人都行)：头像 + 小灰称谓 / 姓名(在世金、已故灰) / 一行说明
    public static AutoHoriLayoutGroup AddIdentityRow(this AutoVertLayoutGroup card, float cardWidth, PersonalClanIdentity person,
        string caption, string detail, UnityAction click = null)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 32f), TextAnchor.MiddleLeft, 4, new RectOffset(0, 0, 0, 0));
        row.AddIdentityAvatar(person, click);
        float textWidth = inner - 34f;
        var lines = row.BeginVertGroup(new Vector2(textWidth, 30f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        if (!string.IsNullOrEmpty(caption))
        {
            var captionText = lines.AddTextIntoVertLayout(caption.ColorString(Muted), true, TextAnchor.MiddleLeft,
                new Vector2(textWidth, 9f));
            captionText.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(captionText);
        }
        var nameText = lines.AddTextIntoVertLayout((person?.name ?? "?").ColorString(person?.is_alive == true ? Gold : Soft), true,
            TextAnchor.MiddleLeft, new Vector2(textWidth, 12f));
        nameText.UseFixedFontSize(9, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(nameText);
        if (!string.IsNullOrEmpty(detail))
        {
            var detailText = lines.AddTextIntoVertLayout(detail.ColorString(Soft), true, TextAnchor.MiddleLeft,
                new Vector2(textWidth, 9f));
            detailText.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(detailText);
        }
        return row;
    }

    // 人物格(网格里一格)：像素框 + 头像 + 三行(称谓·姓名 / 生卒 / 官职)；highlighted 用金框标"当前这个人"
    public static AutoVertLayoutGroup AddPersonTile(this AutoHoriLayoutGroup row, float width, PersonalClanIdentity person,
        string tag, string tagHex, string life, string post, string postHex, bool highlighted, UnityAction click)
    {
        var tile = row.BeginVertGroup(pSpacing: 0, pAlignment: TextAnchor.MiddleLeft, pPadding: new RectOffset(4, 4, 4, 4));
        UIHelper.FixPanelWidth(tile.transform, width);
        UIHelper.AddCardFrame(tile.transform, highlighted ? "FactionFrame_dominate" : "FactionFrame");
        float inner = width - 8f;
        var line = tile.BeginHoriGroup(new Vector2(inner, 28f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        line.AddIdentityAvatar(person, click, 26f);
        float textWidth = inner - 29f;
        var lines = line.BeginVertGroup(new Vector2(textWidth, 28f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        string head = (string.IsNullOrEmpty(tag) ? "" : tag.ColorString(tagHex) + " ") +
                      (person?.name ?? "?").ColorString(person?.is_alive == true ? Value : Soft);
        var name = lines.AddTextIntoVertLayout(head, true, TextAnchor.MiddleLeft, new Vector2(textWidth, 10f));
        name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        lines.AddTextIntoVertLayout((life ?? "").ColorString(Muted), true, TextAnchor.MiddleLeft, new Vector2(textWidth, 8f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        var postText = lines.AddTextIntoVertLayout((post ?? "").ColorString(postHex ?? Muted), true, TextAnchor.MiddleLeft,
            new Vector2(textWidth, 8f));
        postText.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(postText);
        UIHelper.MakeClickable(tile.gameObject, click);
        return tile;
    }

    // 一排小切换块(筛选、排序、本家/父系/母系)：选中的金字描边；返回这一排，调用方可在尾部再加东西
    public static AutoHoriLayoutGroup AddChipRow(this AutoVertLayoutGroup parent, float width,
        params (string label, bool on, UnityAction action)[] chips)
    {
        var row = parent.BeginHoriGroup(new Vector2(width, 15f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        foreach ((string label, bool on, UnityAction action) in chips) AddChip(row, label, on, action);
        return row;
    }

    // 一串小切换块，排不下自动折行(派系名、名单类的筛选，长短不一、个数不定)
    public static void AddChipFlow(this AutoVertLayoutGroup parent, float width, params (string label, bool on, UnityAction action)[] chips)
    {
        const float gap = 3f;
        AutoHoriLayoutGroup row = null;
        float used = 0f;
        foreach ((string label, bool on, UnityAction action) in chips)
        {
            float chip = ChipWidth(label);
            if (row == null || used + chip > width)
            {
                row = parent.BeginHoriGroup(new Vector2(width, 15f), TextAnchor.MiddleLeft, gap, new RectOffset(0, 0, 0, 0));
                used = 0f;
            }
            used += chip + gap;
            AddChip(row, label, on, action);
        }
    }

    // 左边标题、右边一排小切换块，占一行(页头带分页、图名带上色方式)
    public static AutoHoriLayoutGroup AddTitleChips(this AutoVertLayoutGroup parent, float width, string title, int fontSize,
        params (string label, bool on, UnityAction action)[] chips)
    {
        const float gap = 3f;
        var row = parent.BeginHoriGroup(new Vector2(width, 15f), TextAnchor.MiddleLeft, gap, new RectOffset(0, 0, 0, 0));
        float room = width - chips.Sum(chip => ChipWidth(chip.label) + gap);
        var name = row.AddTextIntoHoriLayout((UIHelper.LocalizeOrRaw(title) ?? "").ColorString(Gold), true, TextAnchor.MiddleLeft,
            new Vector2(Mathf.Max(20f, room), 14f));
        name.UseFixedFontSize(fontSize, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        foreach ((string label, bool on, UnityAction action) in chips) AddChip(row, label, on, action);
        return row;
    }

    private static float ChipWidth(string label) => Mathf.Max(26f, UIHelper.EstimateTextWidth(label, 7) + 12f);

    // 返回这一块，调用方可以再挂提示框(UIHelper.AttachTextTooltip)
    public static AutoHoriLayoutGroup AddChip(this AutoHoriLayoutGroup row, string label, bool on, UnityAction action)
    {
        float width = ChipWidth(label);
        var chip = row.BeginHoriGroup(new Vector2(width, 14f), TextAnchor.MiddleCenter, 0, new RectOffset(0, 0, 0, 0));
        UIHelper.AddInsetBackground(chip, new Vector2(width, 14f));
        chip.AddTextIntoHoriLayout((label ?? "").ColorString(on ? Gold : Soft), true, TextAnchor.MiddleCenter,
            new Vector2(width, 13f)).UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        UIHelper.MakeClickable(chip.gameObject, action);
        return chip;
    }

    // 一排动作按钮(议和台的照目标开价、撮合、签约……)：按字数分宽、铺满一行；深色底，字色即按钮色，enabled 为假的灰字、点不动
    public static AutoHoriLayoutGroup AddActionRow(this AutoVertLayoutGroup parent, float width,
        params (string label, string hex, bool enabled, UnityAction action)[] buttons)
    {
        var row = parent.BeginHoriGroup(new Vector2(width, 17f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        if (buttons.Length == 0) return row;
        float[] natural = new float[buttons.Length];
        float total = 0f;
        for (int i = 0; i < buttons.Length; i++) total += natural[i] = UIHelper.EstimateTextWidth(buttons[i].label ?? "", 7) + 10f;
        float room = width - 3f * (buttons.Length - 1);
        for (int i = 0; i < buttons.Length; i++)
        {
            (string label, string hex, bool enabled, UnityAction action) = buttons[i];
            float w = total > 0f ? natural[i] / total * room : room / buttons.Length;
            var box = row.BeginHoriGroup(new Vector2(w, 16f), TextAnchor.MiddleCenter, 0, new RectOffset(0, 0, 0, 0));
            EmpireCraft.Scripts.UI.Shell.ShellPaint.Underlay(box.transform, enabled
                ? EmpireCraft.Scripts.UI.Shell.ShellStyle.ButtonQuiet : EmpireCraft.Scripts.UI.Shell.ShellStyle.ButtonOff);
            box.AddTextIntoHoriLayout((label ?? "").ColorString(enabled ? hex ?? Value : Muted), true, TextAnchor.MiddleCenter,
                new Vector2(w, 14f)).UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            if (enabled && action != null)
            {
                UIHelper.MakeClickable(box.gameObject, action);
                AddHoverTint(box.gameObject);
            }
        }
        return row;
    }

    // 条款一行(议和台)：图标 + 条款名 + 彩色小标 + 右侧折价 + 撤销"×"，隔行垫底
    public static AutoHoriLayoutGroup AddTermRow(this AutoVertLayoutGroup card, float cardWidth, int index, Sprite icon,
        string label, string tag, string tagHex, string value, UnityAction remove, string valueHex = Soft)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 14f), TextAnchor.MiddleLeft, 2, new RectOffset(3, 2, 0, 0));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, 14f));
        UIHelper.AddLayoutIcon(row.transform, icon, 9f);
        const float valueWidth = 28f;
        float removeWidth = remove != null ? 9f : 0f;
        float textWidth = Mathf.Max(10f, inner - 5f - (icon != null ? 11f : 0f) - valueWidth - removeWidth - 2f * 3);
        string text = (label ?? "").ColorString(Value) + (string.IsNullOrEmpty(tag) ? "" : " " + tag.ColorString(tagHex ?? Muted));
        var name = row.AddTextIntoHoriLayout(text, true, TextAnchor.MiddleLeft, new Vector2(textWidth, 12f));
        name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        row.AddTextIntoHoriLayout((value ?? "").ColorString(valueHex), true, TextAnchor.MiddleRight, new Vector2(valueWidth, 12f))
            .UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        if (remove != null)
        {
            var x = row.AddTextIntoHoriLayout("×".ColorString(Red), true, TextAnchor.MiddleCenter, new Vector2(removeWidth, 12f));
            x.UseFixedFontSize(8, HorizontalWrapMode.Overflow);
            UIHelper.MakeClickable(x.gameObject, remove);
        }
        return row;
    }

    // 意愿条(议和台)：左边名字，中间以 0 为中线的条(正绿负红)，右边数值；scale = 半条对应的数
    public static AutoHoriLayoutGroup AddMeterRow(this AutoVertLayoutGroup card, float cardWidth, int index, string name,
        string nameHex, float value, float scale, string text, string textHex, float nameWidth = 52f, float textWidth = 78f)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 14f), TextAnchor.MiddleLeft, 4, new RectOffset(3, 3, 0, 0));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, 14f));
        var label = row.AddTextIntoHoriLayout((name ?? "").ColorString(nameHex ?? Gold), true, TextAnchor.MiddleLeft,
            new Vector2(nameWidth, 12f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        float barWidth = Mathf.Max(20f, inner - 6f - nameWidth - textWidth - 8f);
        var box = new GameObject("Meter", typeof(RectTransform), typeof(LayoutElement));
        var rect = box.GetComponent<RectTransform>();
        rect.SetParent(row.transform, false);
        rect.sizeDelta = new Vector2(barWidth, 7f);
        LayoutElement layout = box.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = barWidth;
        layout.minHeight = layout.preferredHeight = 7f;
        Plain(rect, Vector2.zero, new Vector2(barWidth, 7f), new Color(0.106f, 0.118f, 0.09f, 1f));
        float half = barWidth / 2f;
        float fill = scale > 0f ? Mathf.Clamp01(Mathf.Abs(value) / scale) * half : 0f;
        ColorUtility.TryParseHtmlString(value >= 0f ? Green : Red, out Color color);
        if (fill >= 1f) Plain(rect, new Vector2(value >= 0f ? half : half - fill, 0f), new Vector2(fill, 7f), color);
        Plain(rect, new Vector2(half - 0.5f, -1f), new Vector2(1f, 9f), new Color(0.56f, 0.63f, 0.66f, 1f));
        row.AddTextIntoHoriLayout((text ?? "").ColorString(textHex ?? Value), true, TextAnchor.MiddleRight, new Vector2(textWidth, 12f))
            .UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        return row;
    }

    // 门槛格(战争目标为什么是它)：一排几格，每格上行灰标签 + 右侧规则(达到绿、没到橙、null 灰)、中行数值、下行进度条
    public static AutoHoriLayoutGroup AddGateRow(this AutoVertLayoutGroup card, float cardWidth,
        params (string label, string rule, bool? ok, string value, string hex, float share)[] cells)
    {
        float inner = cardWidth - CardPadding;
        const float gap = 3f, height = 30f;
        var row = card.BeginHoriGroup(new Vector2(inner, height), TextAnchor.UpperLeft, (int)gap, new RectOffset(0, 0, 0, 0));
        if (cells.Length == 0) return row;
        float width = (inner - gap * (cells.Length - 1)) / cells.Length;
        foreach ((string label, string rule, bool? ok, string value, string hex, float share) in cells)
        {
            var cell = row.BeginVertGroup(new Vector2(width, height), pSpacing: 0, pAlignment: TextAnchor.UpperLeft,
                pPadding: new RectOffset(3, 3, 2, 2));
            UIHelper.AddInsetBackground(cell, new Vector2(width, height));
            float content = width - 6f;
            string ruleHex = ok == null ? Muted : ok.Value ? Green : Orange;
            string head = (label ?? "").ColorString(Muted) + (string.IsNullOrEmpty(rule) ? "" : " " + rule.ColorString(ruleHex));
            var top = cell.AddTextIntoVertLayout(head, true, TextAnchor.MiddleLeft, new Vector2(content, 9f));
            top.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(top);
            var mid = cell.AddTextIntoVertLayout((value ?? "").ColorString(hex ?? Value), true, TextAnchor.MiddleLeft,
                new Vector2(content, 12f));
            mid.UseFixedFontSize(8, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(mid);
            var box = new GameObject("Gate", typeof(RectTransform), typeof(LayoutElement));
            var rect = box.GetComponent<RectTransform>();
            rect.SetParent(cell.transform, false);
            rect.sizeDelta = new Vector2(content, 3f);
            LayoutElement layout = box.GetComponent<LayoutElement>();
            layout.minWidth = layout.preferredWidth = content;
            layout.minHeight = layout.preferredHeight = 3f;
            Plain(rect, Vector2.zero, new Vector2(content, 3f), new Color(0.106f, 0.118f, 0.09f, 1f));
            ColorUtility.TryParseHtmlString(hex ?? Value, out Color fill);
            float filled = Mathf.Clamp01(share) * content;
            if (filled >= 1f) Plain(rect, Vector2.zero, new Vector2(filled, 3f), fill);
        }
        return row;
    }

    // 翻页：‹ 第 2 / 5 页 ›，只有一页时不画
    public static void AddPager(this AutoVertLayoutGroup parent, float width, int page, int pages, string format,
        UnityAction<int> go)
    {
        if (pages <= 1) return;
        var row = parent.BeginHoriGroup(new Vector2(width, 16f), TextAnchor.MiddleCenter, 6, new RectOffset(0, 0, 0, 0));
        row.AddButtonIntoHoriLayout("wide_page_prev", "<", () => go(Mathf.Max(0, page - 1)), size: new Vector2(18f, 14f));
        row.AddTextIntoHoriLayout(string.Format(format, page + 1, pages).ColorString(Soft), true, TextAnchor.MiddleCenter,
            new Vector2(70f, 13f)).UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        row.AddButtonIntoHoriLayout("wide_page_next", ">", () => go(Mathf.Min(pages - 1, page + 1)), size: new Vector2(18f, 14f));
    }

    // 成段文字(列传、说明)：按字数估行数定高，自动折行
    public static SimpleText AddParagraph(this AutoVertLayoutGroup card, float cardWidth, string text, int fontSize = 7,
        string hex = Soft)
    {
        float width = cardWidth - CardPadding;
        float lineHeight = fontSize + 2.5f;
        float height = Mathf.Ceil((UIHelper.EstimateTextWidth(text ?? "", fontSize) * 1.08f + fontSize) / width) * lineHeight + 2f;
        var label = card.AddTextIntoVertLayout((text ?? "").ColorString(hex), true, TextAnchor.UpperLeft,
            new Vector2(width, Mathf.Max(lineHeight, height)));
        label.UseFixedFontSize(fontSize, HorizontalWrapMode.Wrap);
        return label;
    }

    // 计分行：图标、缘由(过长悬停滚动)、右侧分数，隔行垫底
    public static AutoHoriLayoutGroup AddScoreRow(this AutoVertLayoutGroup card, float cardWidth, int index, Sprite icon, string label,
        string value, string hex)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 13f), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, 13f));
        UIHelper.AddLayoutIcon(row.transform, icon, 9f);
        float valueWidth = Mathf.Min(inner * 0.5f, Mathf.Ceil(UIHelper.EstimateTextWidth(value ?? "", 7)) + 4f);
        float labelWidth = inner - 6f - (icon != null ? 12f : 0f) - valueWidth - 3f;
        var text = row.AddTextIntoHoriLayout((label ?? "").ColorString(Soft), true, TextAnchor.MiddleLeft, new Vector2(labelWidth, 12f));
        text.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(text);
        var score = row.AddTextIntoHoriLayout((value ?? "").ColorString(hex ?? Value), true, TextAnchor.MiddleRight, new Vector2(valueWidth, 12f));
        score.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(score);
        return row;
    }

    // 去处行：图标 + 一句话 + 右侧金字"去哪儿 ›"，整行可点(眼下最要紧、入门步骤这类"看到了就去办"的列表)
    public static AutoHoriLayoutGroup AddGoRow(this AutoVertLayoutGroup card, float cardWidth, int index, Sprite icon, string text,
        string go, UnityAction action, string hex = Value)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 15f), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
        bool backed = index % 2 == 0;
        if (backed) UIHelper.AddInsetBackground(row, new Vector2(inner, 15f));
        UIHelper.AddLayoutIcon(row.transform, icon, 10f);
        string right = string.IsNullOrEmpty(go) ? "" : go + " ›";
        float goWidth = right.Length == 0 ? 0f : UIHelper.EstimateTextWidth(right, 7) + 4f;
        var label = row.AddTextIntoHoriLayout((text ?? "").ColorString(hex), true, TextAnchor.MiddleLeft,
            new Vector2(inner - 9f - (icon != null ? 13f : 0f) - goWidth, 13f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        if (goWidth > 0f)
            row.AddTextIntoHoriLayout(right.ColorString(Gold), true, TextAnchor.MiddleRight, new Vector2(goWidth, 13f))
                .UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        if (action == null) return row;
        UIHelper.MakeClickable(row.gameObject, action);
        AddHoverTintAt(row.gameObject, backed ? 1 : 0);
        return row;
    }

    // 两列点选格：每格 图标 + 名字 + 右侧灰字，选中的左缘描金；长名单配翻页用，比一行一项省一半高
    public static void AddPickGrid(this AutoVertLayoutGroup card, float cardWidth,
        IList<(Sprite icon, string name, string hex, string detail, bool selected, UnityAction action)> items)
    {
        const float gap = 4f, height = 15f;
        float cell = (cardWidth - CardPadding - gap) / 2f;
        for (int start = 0; start < items.Count; start += 2)
        {
            var line = card.BeginHoriGroup(new Vector2(cardWidth - CardPadding, height), TextAnchor.MiddleLeft, gap, new RectOffset(0, 0, 0, 0));
            for (int i = start; i < Mathf.Min(items.Count, start + 2); i++)
            {
                (Sprite icon, string name, string hex, string detail, bool selected, UnityAction action) = items[i];
                var row = line.BeginHoriGroup(new Vector2(cell, height), TextAnchor.MiddleLeft, 3, new RectOffset(4, 3, 0, 0));
                UIHelper.AddInsetBackground(row, new Vector2(cell, height));
                if (selected) AddLeadBar(row.transform);
                UIHelper.AddLayoutIcon(row.transform, icon, 9f);
                float room = cell - 10f - (icon != null ? 12f : 0f);
                float right = Mathf.Min(room * 0.65f, UIHelper.EstimateTextWidth(detail ?? "", 6) + 3f);
                var label = row.AddTextIntoHoriLayout((name ?? "").ColorString(selected ? Gold : hex ?? Value), true, TextAnchor.MiddleLeft,
                    new Vector2(room - right, 13f));
                label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
                HoverMarqueeText.Attach(label);
                var note = row.AddTextIntoHoriLayout((detail ?? "").ColorString(Muted), true, TextAnchor.MiddleRight, new Vector2(right, 13f));
                note.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
                HoverMarqueeText.Attach(note);
                if (action == null) continue;
                UIHelper.MakeClickable(row.gameObject, action);
                AddHoverTintAt(row.gameObject, selected ? 2 : 1);
            }
        }
    }

    // 选中条：眼下选中的是谁、几句情况，右侧一个按钮去看它
    public static AutoHoriLayoutGroup AddPickedRow(this AutoVertLayoutGroup card, float cardWidth, Sprite icon, string name, string hex,
        string detail, string button, UnityAction action)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 17f), TextAnchor.MiddleLeft, 4, new RectOffset(5, 3, 0, 0));
        UIHelper.AddInsetBackground(row, new Vector2(inner, 17f));
        AddLeadBar(row.transform);
        UIHelper.AddLayoutIcon(row.transform, icon, 12f);
        float buttonWidth = Mathf.Ceil(UIHelper.EstimateTextWidth(button ?? "", 6)) + 10f;
        float room = inner - 8f - (icon != null ? 16f : 0f) - buttonWidth - 8f;
        float nameWidth = Mathf.Min(room * 0.45f, UIHelper.EstimateTextWidth(name ?? "", 8) + 3f);
        var label = row.AddTextIntoHoriLayout((name ?? "").ColorString(hex ?? Gold), true, TextAnchor.MiddleLeft, new Vector2(nameWidth, 15f));
        label.UseFixedFontSize(8, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        var text = row.AddTextIntoHoriLayout((detail ?? "").ColorString(Soft), true, TextAnchor.MiddleLeft, new Vector2(room - nameWidth, 13f));
        text.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(text);
        row.AddPixelButton(button, ButtonTone.Gold, action);
        return row;
    }

    // 键值行：左灰标签、右彩色数值，隔行垫底，可点
    public static AutoHoriLayoutGroup AddValueRow(this AutoVertLayoutGroup card, float cardWidth, int index, string label,
        string value, string hex = Value, UnityAction action = null, float labelWidth = 0f)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 13f), TextAnchor.MiddleLeft, 2, new RectOffset(3, 3, 0, 0));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, 13f));
        if (labelWidth <= 0f) labelWidth = (inner - 8f) * 0.42f;
        var left = row.AddTextIntoHoriLayout((label ?? "").ColorString(Muted), true, TextAnchor.MiddleLeft,
            new Vector2(labelWidth, 12f));
        left.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(left);
        var right = row.AddTextIntoHoriLayout((value ?? "").ColorString(hex), true, TextAnchor.MiddleRight,
            new Vector2(inner - 8f - labelWidth, 12f));
        right.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(right);
        if (action != null) UIHelper.MakeClickable(row.gameObject, action);
        return row;
    }

    // 对比行(两军对比)：左边一方的值(靠右)、中间灰色项目名、右边另一方的值(靠左)，隔行垫底
    public static AutoHoriLayoutGroup AddVersusRow(this AutoVertLayoutGroup card, float cardWidth, int index, string left,
        string label, string right, string leftHex = Value, string rightHex = Value, float labelWidth = 52f)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 13f), TextAnchor.MiddleLeft, 2, new RectOffset(3, 3, 0, 0));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, 13f));
        float side = (inner - 6f - labelWidth - 4f) / 2f;
        var a = row.AddTextIntoHoriLayout((left ?? "").ColorString(leftHex), true, TextAnchor.MiddleRight, new Vector2(side, 12f));
        a.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(a);
        row.AddTextIntoHoriLayout((label ?? "").ColorString(Muted), true, TextAnchor.MiddleCenter, new Vector2(labelWidth, 12f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        var b = row.AddTextIntoHoriLayout((right ?? "").ColorString(rightHex), true, TextAnchor.MiddleLeft, new Vector2(side, 12f));
        b.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(b);
        return row;
    }

    // 进度条行：左边名称(定宽) + 双色条(share 一段用 fillHex，其余 restHex) + 右边说明；隔行垫底，可点
    public static AutoHoriLayoutGroup AddBarRow(this AutoVertLayoutGroup card, float cardWidth, int index, string label,
        float share, string value, string valueHex, string fillHex, string restHex, UnityAction action = null,
        float labelWidth = 56f, float barWidth = 90f)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 13f), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, 13f));
        var name = row.AddTextIntoHoriLayout((label ?? "").ColorString(Soft), true, TextAnchor.MiddleLeft, new Vector2(labelWidth, 12f));
        name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        var box = new GameObject("Bar", typeof(RectTransform), typeof(LayoutElement));
        var rect = box.GetComponent<RectTransform>();
        rect.SetParent(row.transform, false);
        rect.sizeDelta = new Vector2(barWidth, 5f);
        LayoutElement layout = box.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = barWidth;
        layout.minHeight = layout.preferredHeight = 5f;
        ColorUtility.TryParseHtmlString(restHex, out Color rest);
        ColorUtility.TryParseHtmlString(fillHex, out Color fill);
        Plain(rect, Vector2.zero, new Vector2(barWidth, 5f), rest);
        float filled = Mathf.Clamp01(share) * barWidth;
        if (filled >= 1f) Plain(rect, Vector2.zero, new Vector2(filled, 5f), fill);
        var text = row.AddTextIntoHoriLayout((value ?? "").ColorString(valueHex), true, TextAnchor.MiddleRight,
            new Vector2(Mathf.Max(10f, inner - 6f - 6f - labelWidth - barWidth), 12f));
        text.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(text);
        if (action != null) UIHelper.MakeClickable(row.gameObject, action);
        return row;
    }

    // 柱状走势(门第、人口这类逐年的数)：深色底上一排细柱，柱高按 max 折算；guides 画几条淡横线(等第分界)
    public static void AddColumnChart(this AutoVertLayoutGroup card, float cardWidth, IList<float> values, float max,
        string hex, float height = 34f, IList<float> guides = null)
    {
        float inner = cardWidth - CardPadding;
        var box = new GameObject("ColumnChart", typeof(RectTransform), typeof(LayoutElement));
        var rect = box.GetComponent<RectTransform>();
        rect.SetParent(card.transform, false);
        rect.sizeDelta = new Vector2(inner, height);
        LayoutElement layout = box.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = inner;
        layout.minHeight = layout.preferredHeight = height;
        Plain(rect, Vector2.zero, new Vector2(inner, height), new Color(0.137f, 0.153f, 0.122f, 1f));
        if (guides != null && max > 0f)
            foreach (float guide in guides)
                Plain(rect, new Vector2(0f, Mathf.Clamp01(guide / max) * (height - 2f) + 1f), new Vector2(inner, 1f),
                    new Color(0.56f, 0.63f, 0.66f, 0.25f));
        if (values == null || values.Count == 0 || max <= 0f) return;
        ColorUtility.TryParseHtmlString(hex, out Color color);
        float step = inner / values.Count;
        float bar = Mathf.Max(1f, step - (step >= 3f ? 1f : 0f));
        for (int i = 0; i < values.Count; i++)
        {
            float h = Mathf.Max(1f, Mathf.Clamp01(values[i] / max) * (height - 2f));
            Plain(rect, new Vector2(i * step, 1f), new Vector2(bar, h), color);
        }
    }

    // 叠色占比条(行业里各家公司、股东各占几成)：一条横条按 parts 依次分段上色，没分完的留深色底
    public static void AddStackBar(this AutoVertLayoutGroup card, float cardWidth, IList<(float share, string hex)> parts, float height = 7f)
    {
        float inner = cardWidth - CardPadding;
        var box = new GameObject("StackBar", typeof(RectTransform), typeof(LayoutElement));
        var rect = box.GetComponent<RectTransform>();
        rect.SetParent(card.transform, false);
        rect.sizeDelta = new Vector2(inner, height);
        LayoutElement layout = box.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = inner;
        layout.minHeight = layout.preferredHeight = height;
        Plain(rect, Vector2.zero, new Vector2(inner, height), new Color(0.137f, 0.153f, 0.122f, 1f));
        if (parts == null) return;
        float x = 0f;
        foreach ((float share, string hex) in parts)
        {
            float w = Mathf.Min(inner - x, Mathf.Clamp01(share) * inner);
            if (w < 1f) continue;
            ColorUtility.TryParseHtmlString(hex, out Color color);
            // 段与段之间留一像素缝
            Plain(rect, new Vector2(x, 0f), new Vector2(Mathf.Max(1f, w - (x + w < inner - 0.5f ? 1f : 0f)), height), color);
            x += w;
            if (x >= inner) break;
        }
    }

    // 左下角定位的纯色块(图表用)
    private static void Plain(RectTransform parent, Vector2 position, Vector2 size, Color color)
    {
        var block = new GameObject("Block", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = block.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = Vector2.zero;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        Image image = block.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
    }

    // 编年一行：左边日期(青)，右边事件(按字数折行定高)，隔行垫底，可点
    // extra：行尾再放一个小图标按钮(比如"打开史书")，跟整行的 action 各管各的；icon：行首图标；tag：行尾贴一枚结果标签
    public static AutoHoriLayoutGroup AddTimelineRow(this AutoVertLayoutGroup card, float cardWidth, int index, string date,
        string text, string hex = Soft, UnityAction action = null, float dateWidth = 44f, UnityAction extra = null,
        Sprite extraIcon = null, Sprite icon = null, string tag = null, string tagHex = null)
    {
        float inner = cardWidth - CardPadding;
        float textWidth = inner - 6f - 3f - dateWidth - (extra != null ? 15f : 0f) - (icon != null ? 12f : 0f) -
                          (string.IsNullOrEmpty(tag) ? 0f : TagWidth(tag) + 3f);
        float height = Mathf.Max(12f,
            Mathf.Ceil((UIHelper.EstimateTextWidth(text ?? "", 7) * 1.08f + 7f) / textWidth) * 9.5f + 2f);
        var row = card.BeginHoriGroup(new Vector2(inner, height), TextAnchor.UpperLeft, 3, new RectOffset(3, 3, 1, 1));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, height));
        UIHelper.AddLayoutIcon(row.transform, icon, 9f);
        row.AddTextIntoHoriLayout((date ?? "").ColorString(Cyan), true, TextAnchor.UpperLeft, new Vector2(dateWidth, 10f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        row.AddTextIntoHoriLayout((text ?? "").ColorString(hex), true, TextAnchor.UpperLeft, new Vector2(textWidth, height - 2f))
            .UseFixedFontSize(7, HorizontalWrapMode.Wrap);
        if (!string.IsNullOrEmpty(tag)) row.AddTag(tag, tagHex ?? Muted);
        if (extra != null)
            row.AddButtonIntoHoriLayout("wide_timeline_extra", "", extra, extraIcon, size: new Vector2(12f, 12f), showTip: false);
        if (action != null) UIHelper.MakeClickable(row.gameObject, action);
        return row;
    }

    // 页面里的搜索框：整宽，回车或离开时交给 commit
    public static TextInput AddSearchInput(this AutoVertLayoutGroup parent, float width, string value, UnityAction<string> commit)
    {
        TextInput input = UnityEngine.Object.Instantiate(TextInput.Prefab, null);
        input.Setup(value ?? "", commit);
        input.SetSize(new Vector2(width, 16f));
        Text text = input.input.textComponent;
        if (text != null)
        {
            text.resizeTextMinSize = 6;
            text.resizeTextMaxSize = 9;
        }
        input.input.characterLimit = 24;
        parent.AddChild(input.gameObject);
        return input;
    }

    // 小色点(开关状态灯)
    private static void AddDot(Transform parent, string hex, float size)
    {
        var dot = new GameObject("Dot", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
        var rect = dot.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(size, size);
        Image image = dot.GetComponent<Image>();
        image.color = ColorUtility.TryParseHtmlString(hex, out Color color) ? color : Color.white;
        image.raycastTarget = false;
        LayoutElement layout = dot.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = size;
        layout.minHeight = layout.preferredHeight = size;
    }

    // 表格行：图标 + 名称(定宽) + 其余各列等分、右对齐；index 为 -1 是表头(灰色小字、不垫底)，否则隔行垫底
    public static AutoHoriLayoutGroup AddTableRow(this AutoVertLayoutGroup card, float cardWidth, int index, Sprite icon,
        string name, float nameWidth, params (string text, string hex)[] cells)
    {
        bool header = index < 0;
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, header ? 11f : 14f), TextAnchor.MiddleLeft, 2, new RectOffset(3, 3, 0, 0));
        if (!header && index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, 14f));
        float iconSpace = 0f;
        if (icon != null)
        {
            UIHelper.AddLayoutIcon(row.transform, icon, 9f);
            iconSpace = 11f;
        }
        var label = row.AddTextIntoHoriLayout((name ?? "").ColorString(header ? Muted : Soft), true, TextAnchor.MiddleLeft,
            new Vector2(Mathf.Max(10f, nameWidth - iconSpace), 12f));
        label.UseFixedFontSize(header ? 6 : 7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        if (cells.Length == 0) return row;
        float cell = Mathf.Max(10f, (inner - 6f - nameWidth - 2f * cells.Length) / cells.Length);
        foreach ((string text, string hex) in cells)
        {
            var value = row.AddTextIntoHoriLayout((text ?? "").ColorString(header ? Muted : string.IsNullOrEmpty(hex) ? Value : hex),
                true, TextAnchor.MiddleRight, new Vector2(cell, 12f));
            value.UseFixedFontSize(header ? 6 : 7, HorizontalWrapMode.Overflow);
        }
        return row;
    }

    #endregion

    #region 像素数据页(参考稿 Tasks/ui-mockups/company-landscape：描边小标、色点、图例、内嵌表、刻度条、凸起按钮)

    // 用法(公司窗口是样板)：
    //   rail.AddRailIdentity(icon, "本国", "大昭帝国", "君主立宪 · 第 312 年") 返回卡，再 card.BeginInset(UIHelper.RailWidth, 8f).AddLedgerPair(0, "公司", "46 家")；
    //   var tabs = rail.BeginRailTabs();  tabs.AddRailTab(icon, "产业格局", "6 业", selected, () => {...});
    //   page.AddPageTitle(PageWidth, "产业格局", "各行业谁占多少");
    //   page.AddKpiCards(PageWidth, 0, ("工业产值/年", "41 万", WideKit.Gold), ("头五家占", "57%", WideKit.Orange));
    //   var card = row.BeginPanel(width, gold: false);  card.AddCardHead(width, icon, "钢铁", WideKit.Gold, null, ("寡头", WideKit.Orange));
    //   card.AddSegmentBar(width, parts);  card.AddLegend(width, items);
    //   var table = card.BeginInset(width);  table.AddLedgerHeader("城", WideKit.Cell.Text("厂区", null, 16f));
    //   table.AddLedgerRow(0, dotHex, null, "临江钢铁", WideKit.Value, false, () => {...}, WideKit.Cell.Tag("财阀", WideKit.Gold, 22f), WideKit.Cell.Text("38%", WideKit.Value, 22f));
    //   card.AddGaugeRow(width, "经济份额", 0.23f, WideKit.Gold, "23%", WideKit.Gold, 34f, 24f, 0.5f);
    //   var buttons = card.BeginButtonStrip(width);  buttons.AddTag("大而不倒", WideKit.Red);  buttons.AddPixelButton("拆分", WideKit.ButtonTone.Red, () => {...});
    // 宽度约定：卡片级部件(AddCardHead、AddSegmentBar、AddLegend、BeginInset、AddGaugeRow、BeginButtonStrip、AddBlockChart)传卡片外宽，内部扣 12；
    //   放在卡里分出的栏(BeginColumns/BeginColumn，栏没有内边距)里时传 栏宽 + 12；
    //   内嵌框里的行(AddLedgerRow、AddLedgerHeader、AddLedgerPair)宽度跟框走，不用传。

    public const string Edge = "#14160F";
    private const string InsetBack = "#1D2019", InsetDark = "#0B0C08", InsetLight = "#4A5040", StripeRow = "#262A21",
        TrackBack = "#11130D", TagBack = "#22261F", DashHex = "#6C745C";

    public enum ButtonTone { Plain, Gold, Red }

    public enum CellKind { Text, Tag, Bar, IconText }

    // 内嵌表的一格：定宽的文字、描边小标、刻度条或"小图标 + 文字"
    public readonly struct Cell
    {
        public readonly CellKind kind;
        public readonly string text, hex;
        public readonly float width, share;
        public readonly Sprite icon;
        public readonly TextAnchor anchor;
        public readonly float[] marks;

        private Cell(CellKind kind, string text, string hex, float width, float share, Sprite icon, TextAnchor anchor, float[] marks)
        {
            this.kind = kind;
            this.text = text;
            this.hex = hex;
            this.width = width;
            this.share = share;
            this.icon = icon;
            this.anchor = anchor;
            this.marks = marks;
        }

        public static Cell Text(string text, string hex, float width, TextAnchor anchor = TextAnchor.MiddleRight) =>
            new(CellKind.Text, text, hex, width, 0f, null, anchor, null);

        public static Cell Tag(string text, string hex, float width) => new(CellKind.Tag, text, hex, width, 0f, null, TextAnchor.MiddleLeft, null);

        public static Cell Bar(float share, string hex, float width, params float[] marks) =>
            new(CellKind.Bar, null, hex, width, share, null, TextAnchor.MiddleLeft, marks);

        public static Cell IconText(Sprite icon, string text, string hex, float width) =>
            new(CellKind.IconText, text, hex, width, 0f, icon, TextAnchor.MiddleLeft, null);
    }

    private static Color Rgb(string hex, float alpha = 1f)
    {
        if (!ColorUtility.TryParseHtmlString(string.IsNullOrEmpty(hex) ? Value : hex, out Color color)) color = Color.white;
        color.a = alpha;
        return color;
    }

    // 铺满父级(按锚点和边距)的纯色层，不参与布局、不挡点击
    private static Image Layer(Transform parent, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin,
        Vector2 offsetMax)
    {
        var layer = new GameObject("Layer", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
        var rect = (RectTransform)layer.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
        layer.GetComponent<LayoutElement>().ignoreLayout = true;
        Image image = layer.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    // 整块铺满、四边各缩 inset
    private static Image Fill(Transform parent, Color color, float inset = 0f) =>
        Layer(parent, color, Vector2.zero, Vector2.one, new Vector2(inset, inset), new Vector2(-inset, -inset));

    // 把刚加的几层底挪到最前(画在内容后面)
    private static void SendBack(Image layer, ref int order) => layer.transform.SetSiblingIndex(order++);

    // 凸起的像素底(按钮、左栏页签)：黑边缺角 + 底色 + 上沿一条、下沿一条
    private static int AddBevel(Transform target, string fill, string top, float topHeight, string bottom, float bottomHeight)
    {
        int order = 0;
        Color edge = Rgb(Edge);
        SendBack(Layer(target, edge, Vector2.zero, Vector2.one, new Vector2(1f, 0f), new Vector2(-1f, 0f)), ref order);
        SendBack(Layer(target, edge, Vector2.zero, Vector2.one, new Vector2(0f, 1f), new Vector2(0f, -1f)), ref order);
        SendBack(Fill(target, Rgb(fill), 1f), ref order);
        SendBack(Layer(target, Rgb(top), new Vector2(0f, 1f), Vector2.one, new Vector2(1f, -1f - topHeight), new Vector2(-1f, -1f)), ref order);
        SendBack(Layer(target, Rgb(bottom), Vector2.zero, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-1f, 1f + bottomHeight)),
            ref order);
        return order;
    }

    // 悬停垫金(同 AddHoverTint)，但这层插在底层之上、内容之下(凸起底是不透明的，垫在最底下会被盖住)
    private static void AddHoverTintAt(GameObject target, int siblingIndex)
    {
        Button button = target.GetComponent<Button>();
        if (button == null) return;
        Image tint = Fill(target.transform, Color.white);
        tint.gameObject.name = "HoverTint";
        // 先就透明：开着渐变时从白色淡出会闪一下
        tint.canvasRenderer.SetColor(new Color(1f, 1f, 1f, 0f));
        tint.transform.SetSiblingIndex(Mathf.Clamp(siblingIndex, 0, target.transform.childCount - 1));
        ColorBlock colors = ColorBlock.defaultColorBlock;
        colors.normalColor = colors.selectedColor = colors.disabledColor = new Color(1f, 1f, 1f, 0f);
        colors.highlightedColor = new Color(0.95f, 0.76f, 0.29f, 0.22f);
        colors.pressedColor = new Color(0.95f, 0.76f, 0.29f, 0.4f);
        colors.fadeDuration = 0.05f;
        button.targetGraphic = tint;
        button.colors = colors;
        button.transition = Selectable.Transition.ColorTint;
    }

    #region 平铺花纹(条子的分格、虚线、柱子的横纹)

    private static readonly Dictionary<string, Sprite> Patterns = new();

    private static Sprite Pattern(string key, int width, int height, Func<int, int, Color> pixel)
    {
        if (Patterns.TryGetValue(key, out Sprite cached) && cached != null) return cached;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.DontUnloadUnusedAsset
        };
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                texture.SetPixel(x, y, pixel(x, y));
        texture.Apply();
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        Patterns[key] = sprite;
        return sprite;
    }

    // 竖缝：每 4 个单位一条暗缝(进度条、叠色条分格)
    private static Sprite Slots => Pattern("slots", 4, 1, (x, _) => x == 3 ? new Color(0f, 0f, 0f, 0.35f) : Color.clear);

    // 虚线：2 实 1 空
    private static Sprite Dashes => Pattern("dash", 3, 1, (x, _) => x < 2 ? Rgb(DashHex) : Color.clear);

    // 横纹：每 3 个单位一条暗纹(柱状图)
    private static Sprite Rungs => Pattern("rungs", 1, 3, (_, y) => y == 0 ? new Color(0f, 0f, 0f, 0.3f) : Color.clear);

    // 左下角定位的平铺花纹层(一个花纹像素对一个单位)
    private static void Tiled(RectTransform parent, Sprite sprite, Vector2 position, Vector2 size)
    {
        if (sprite == null || size.x < 1f || size.y < 1f) return;
        var layer = new GameObject("Pattern", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = layer.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = Vector2.zero;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        Image image = layer.GetComponent<Image>();
        image.sprite = sprite;
        image.type = Image.Type.Tiled;
        image.raycastTarget = false;
        Canvas canvas = image.canvas;
        float reference = canvas != null ? canvas.referencePixelsPerUnit : 100f;
        image.pixelsPerUnitMultiplier = sprite.pixelsPerUnit <= 0f ? 1f : reference / sprite.pixelsPerUnit;
    }

    // 横排里的一段虚线(卡头、页头标题后面)
    private static void AddDash(Transform parent, float width)
    {
        var dash = new GameObject("Dash", typeof(RectTransform), typeof(LayoutElement));
        var rect = dash.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(width, 1f);
        LayoutElement layout = dash.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = width;
        layout.minHeight = layout.preferredHeight = 1f;
        Tiled(rect, Dashes, Vector2.zero, new Vector2(width, 1f));
    }

    #endregion

    // 定宽布局块(图表、条子的容器)
    private static RectTransform AddBox(Transform parent, string name, float width, float height)
    {
        var box = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
        var rect = box.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(width, height);
        LayoutElement layout = box.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = width;
        layout.minHeight = layout.preferredHeight = height;
        return rect;
    }

    // 内嵌框、卡片里一行能用的宽度(父级定的宽减去它的左右内边距)
    private static float InnerWidth(AutoVertLayoutGroup group)
    {
        LayoutElement element = group.GetComponent<LayoutElement>();
        float width = element != null && element.preferredWidth > 0f ? element.preferredWidth : ((RectTransform)group.transform).rect.width;
        RectOffset padding = group.layout != null ? group.layout.padding : null;
        return width - (padding?.horizontal ?? 0);
    }

    #region 左栏

    // 左栏身份卡(金框)：小图标 + 灰金小字说明 + 虚线 / 金色大字名 / 一行软色副题；返回卡，可再接 BeginInset(UIHelper.RailWidth, 8f)
    public static AutoVertLayoutGroup AddRailIdentity(this AutoVertLayoutGroup rail, Sprite icon, string caption, string name,
        string subtitle = null, string nameHex = Gold)
    {
        var card = rail.BeginRailCard("FactionFrame_dominate");
        float inner = UIHelper.RailWidth - 8f;
        var head = card.BeginHoriGroup(new Vector2(inner, 11f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        UIHelper.AddLayoutIcon(head.transform, icon, 9f);
        float captionWidth = Mathf.Min(inner * 0.6f, UIHelper.EstimateTextWidth(caption, 7) + 2f);
        head.AddTextIntoHoriLayout((caption ?? "").ColorString(Gold), true, TextAnchor.MiddleLeft, new Vector2(captionWidth, 10f))
            .UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        float dash = inner - captionWidth - (icon != null ? 12f : 0f) - 3f;
        if (dash >= 6f) AddDash(head.transform, dash);
        var title = card.AddTextIntoVertLayout((name ?? "").ColorString(nameHex), true, TextAnchor.MiddleLeft, new Vector2(inner, 16f));
        title.UseFixedFontSize(12, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(title);
        if (!string.IsNullOrEmpty(subtitle))
        {
            var sub = card.AddTextIntoVertLayout(subtitle.ColorString(Soft), true, TextAnchor.MiddleLeft, new Vector2(inner, 10f));
            sub.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(sub);
        }
        return card;
    }

    // 左栏页签卡(放 AddRailTab)
    public static AutoVertLayoutGroup BeginRailTabs(this AutoVertLayoutGroup rail)
    {
        var card = rail.BeginVertGroup(pSpacing: 2, pAlignment: TextAnchor.UpperLeft, pPadding: new RectOffset(4, 4, 5, 5));
        UIHelper.FixPanelWidth(card.transform, UIHelper.RailWidth);
        UIHelper.AddCardFrame(card.transform);
        return card;
    }

    // 左栏页签：凸起的像素按钮，图标 + 名称 + 右侧计数；选中的金色下陷
    public static AutoHoriLayoutGroup AddRailTab(this AutoVertLayoutGroup menu, Sprite icon, string label, string count,
        bool selected, UnityAction action)
    {
        float inner = UIHelper.RailWidth - 8f;
        const float height = 15f;
        var row = menu.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, 3, new RectOffset(4, 4, 0, 0));
        int layers = selected
            ? AddBevel(row.transform, "#8A6A22", "#4E3A10", 2f, "#E8C060", 1f)
            : AddBevel(row.transform, "#4A5140", "#7A8468", 1f, "#2A2E22", 2f);
        UIHelper.AddLayoutIcon(row.transform, icon, 10f);
        float countWidth = string.IsNullOrEmpty(count) ? 0f : Mathf.Max(14f, UIHelper.EstimateTextWidth(count, 6) + 2f);
        float labelWidth = inner - 8f - (icon != null ? 13f : 0f) - (countWidth > 0f ? countWidth + 3f : 0f);
        var text = row.AddTextIntoHoriLayout((label ?? "").ColorString(selected ? "#FFF3C8" : "#E8E2CF"), true, TextAnchor.MiddleLeft,
            new Vector2(labelWidth, 13f));
        text.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(text);
        if (countWidth > 0f)
            row.AddTextIntoHoriLayout(count.ColorString(selected ? "#FFF3C8" : Soft), true, TextAnchor.MiddleRight, new Vector2(countWidth, 13f))
                .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        if (action != null)
        {
            UIHelper.MakeClickable(row.gameObject, action);
            if (!selected) AddHoverTintAt(row.gameObject, layers);
        }
        return row;
    }

    #endregion

    #region 右栏(页面级)

    // 页头：金色页名 + 虚线 + 右侧灰字副题
    public static AutoHoriLayoutGroup AddPageTitle(this AutoVertLayoutGroup page, float width, string title, string subtitle = null)
    {
        var row = page.BeginHoriGroup(new Vector2(width, 16f), TextAnchor.MiddleLeft, 4, new RectOffset(2, 2, 0, 0));
        float room = width - 4f;
        string name = UIHelper.LocalizeOrRaw(title) ?? "";
        float subWidth = string.IsNullOrEmpty(subtitle) ? 0f : Mathf.Min(room * 0.62f, UIHelper.EstimateTextWidth(subtitle, 7) + 4f);
        int gaps = string.IsNullOrEmpty(subtitle) ? 1 : 2;
        float titleWidth = Mathf.Min(UIHelper.EstimateTextWidth(name, 10) + 4f, room - subWidth - 4f * gaps - 8f);
        var label = row.AddTextIntoHoriLayout(name.ColorString(Gold), true, TextAnchor.MiddleLeft, new Vector2(Mathf.Max(20f, titleWidth), 15f));
        label.UseFixedFontSize(10, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        float dash = room - Mathf.Max(20f, titleWidth) - subWidth - 4f * gaps;
        if (dash >= 6f) AddDash(row.transform, dash);
        if (subWidth > 0f)
        {
            var sub = row.AddTextIntoHoriLayout(subtitle.ColorString(Soft), true, TextAnchor.MiddleRight, new Vector2(subWidth, 15f));
            sub.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(sub);
        }
        return row;
    }

    // 一排带像素框的主指标格(等宽平分 width)：小灰标签 + 大字数值；goldIndex 那一格金框(-1 都不金)
    public static AutoHoriLayoutGroup AddKpiCards(this AutoVertLayoutGroup parent, float width, int goldIndex,
        params (string label, string value, string hex)[] tiles)
    {
        var row = parent.BeginColumns(width);
        if (tiles.Length == 0) return row;
        float tile = (width - (tiles.Length - 1) * UIHelper.CardGap) / tiles.Length;
        for (int i = 0; i < tiles.Length; i++)
        {
            (string label, string value, string hex) = tiles[i];
            var cell = row.BeginVertGroup(pSpacing: 0, pAlignment: TextAnchor.MiddleLeft, pPadding: new RectOffset(6, 4, 5, 5));
            UIHelper.FixPanelWidth(cell.transform, tile);
            UIHelper.AddCardFrame(cell.transform, i == goldIndex ? "FactionFrame_dominate" : "FactionFrame");
            var top = cell.AddTextIntoVertLayout((label ?? "").ColorString(Muted), true, TextAnchor.MiddleLeft, new Vector2(tile - 10f, 9f));
            top.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(top);
            var number = cell.AddTextIntoVertLayout((value ?? "").ColorString(string.IsNullOrEmpty(hex) ? Value : hex), true,
                TextAnchor.MiddleLeft, new Vector2(tile - 10f, 14f));
            number.UseFixedFontSize(11, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(number);
        }
        return row;
    }

    // 卡片(卡头另用 AddCardHead 画)：像素框，gold = 金框(重点卡)
    public static AutoVertLayoutGroup BeginPanel(this AutoVertLayoutGroup parent, float width, bool gold = false)
    {
        var card = parent.BeginVertGroup(pSpacing: 2, pAlignment: TextAnchor.UpperLeft, pPadding: new RectOffset(6, 6, 5, 6));
        UIHelper.FixPanelWidth(card.transform, width);
        UIHelper.AddCardFrame(card.transform, gold ? "FactionFrame_dominate" : "FactionFrame");
        return card;
    }

    // 卡片(多栏中的一栏)
    public static AutoVertLayoutGroup BeginPanel(this AutoHoriLayoutGroup columns, float width, bool gold = false)
    {
        var card = columns.BeginVertGroup(pSpacing: 2, pAlignment: TextAnchor.UpperLeft, pPadding: new RectOffset(6, 6, 5, 6));
        UIHelper.FixPanelWidth(card.transform, width);
        UIHelper.AddCardFrame(card.transform, gold ? "FactionFrame_dominate" : "FactionFrame");
        return card;
    }

    #endregion

    #region 卡片内

    // 描边小标(性质、行情)：色字 + 同色细框 + 深底；返回小标，可再挂提示框(UIHelper.AttachTextTooltip)
    public static AutoHoriLayoutGroup AddTag(this AutoHoriLayoutGroup row, string text, string hex, float height = 10f)
    {
        float width = TagWidth(text);
        var tag = row.BeginHoriGroup(new Vector2(width, height), TextAnchor.MiddleCenter, 0, new RectOffset(0, 0, 0, 0));
        int order = 0;
        SendBack(Fill(tag.transform, Rgb(hex)), ref order);
        SendBack(Fill(tag.transform, Rgb(TagBack), 1f), ref order);
        tag.AddTextIntoHoriLayout((text ?? "").ColorString(hex), true, TextAnchor.MiddleCenter, new Vector2(width, height))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        return tag;
    }

    // 原版特质格(用户 2026-12-11 定，示意图 Tasks/ui-mockups/person-trait-icons.png)：内凹小格里放原版人物窗口的特质按钮
    // (ActorTraitButton，28×28 缩到格子大小)，图标、悬停说明、加成数值都是原版那套。按钮不参与排版，格子定大小
    private const float TraitButtonSize = 28f;
    // 文字行里(列表行、名字旁)的特质格边长
    public const float InlineTraitTile = 12f;

    public static void AddTraitTile(this AutoHoriLayoutGroup row, string traitId, float size = 16f)
    {
        ActorTrait asset = string.IsNullOrEmpty(traitId) ? null : AssetManager.traits?.get(traitId);
        ActorTraitButton prefab = asset == null ? null : Resources.Load<ActorTraitButton>("ui/unit_window_elements/ActorTraitButton");
        if (prefab == null) return;
        var tile = row.BeginHoriGroup(new Vector2(size, size), TextAnchor.MiddleCenter, 0, new RectOffset(0, 0, 0, 0));
        int order = 0;
        SendBack(Fill(tile.transform, Rgb(Edge)), ref order);
        SendBack(Fill(tile.transform, Rgb("#1B1E17"), 1f), ref order);
        GameObject go = UnityEngine.Object.Instantiate(prefab.gameObject, tile.transform, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(TraitButtonSize, TraitButtonSize);
        rect.localScale = Vector3.one * ((size - 2f) / TraitButtonSize);
        LayoutElement layout = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
        layout.ignoreLayout = true;
        if (go.TryGetComponent(out DraggableLayoutElement drag)) drag.enabled = false;
        var button = go.GetComponent<ActorTraitButton>();
        button.load(traitId);
        EmpireCraft.Scripts.UI.Shell.IconReel.Follow(button.image, rect);
        button.unlockElement();
        button.fillTooltipData(asset);
    }

    // 小标按字数的宽度
    public static float TagWidth(string text) => Mathf.Ceil(UIHelper.EstimateTextWidth(text ?? "", 6)) + 6f;

    // 小色点(图例、表格行首)：带深色描边的方块
    public static void AddSwatch(Transform parent, string hex, float size = 6f)
    {
        var dot = new GameObject("Swatch", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
        var rect = dot.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(size, size);
        Image image = dot.GetComponent<Image>();
        image.color = Rgb(Edge);
        image.raycastTarget = false;
        LayoutElement layout = dot.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = size;
        layout.minHeight = layout.preferredHeight = size;
        Fill(dot.transform, Rgb(hex), 1f);
    }

    // 卡头：图标 + 标题 + 虚线 + 右侧几枚描边小标 + 灰字说明
    public static AutoHoriLayoutGroup AddCardHead(this AutoVertLayoutGroup card, float cardWidth, Sprite icon, string title,
        string titleHex = Gold, string note = null, params (string text, string hex)[] tags)
    {
        float inner = cardWidth - CardPadding;
        const float gap = 3f;
        var row = card.BeginHoriGroup(new Vector2(inner, 13f), TextAnchor.MiddleLeft, gap, new RectOffset(0, 0, 0, 0));
        string name = UIHelper.LocalizeOrRaw(title) ?? "";
        float iconWidth = icon != null ? 10f : 0f;
        float tagsWidth = 0f;
        int parts = 1 + (icon != null ? 1 : 0) + (string.IsNullOrEmpty(note) ? 0 : 1);
        foreach ((string text, string _) in tags)
        {
            if (string.IsNullOrEmpty(text)) continue;
            tagsWidth += TagWidth(text);
            parts++;
        }
        float noteWidth = string.IsNullOrEmpty(note) ? 0f : Mathf.Min(inner * 0.5f, UIHelper.EstimateTextWidth(note, 6) + 2f);
        float fixedWidth = iconWidth + tagsWidth + noteWidth;
        float natural = UIHelper.EstimateTextWidth(name, 8) + 2f;
        float titleWidth = Mathf.Min(natural, inner - fixedWidth - gap * parts - 6f);
        float dash = inner - fixedWidth - titleWidth - gap * parts;
        if (dash < 6f)
        {
            dash = 0f;
            titleWidth = Mathf.Max(16f, inner - fixedWidth - gap * (parts - 1));
        }
        UIHelper.AddLayoutIcon(row.transform, icon, 10f);
        var label = row.AddTextIntoHoriLayout(name.ColorString(titleHex ?? Gold), true, TextAnchor.MiddleLeft, new Vector2(titleWidth, 12f));
        label.UseFixedFontSize(8, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        if (dash > 0f) AddDash(row.transform, dash);
        foreach ((string text, string hex) in tags)
            if (!string.IsNullOrEmpty(text)) row.AddTag(text, hex);
        if (noteWidth > 0f)
        {
            var value = row.AddTextIntoHoriLayout(note.ColorString(Soft), true, TextAnchor.MiddleRight, new Vector2(noteWidth, 12f));
            value.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(value);
        }
        return row;
    }

    // 叠色占比条(粗)：每段一家，段间留缝，上亮下暗，像素分格；没分完的留深色底
    public static void AddSegmentBar(this AutoVertLayoutGroup card, float cardWidth, IList<(float share, string hex)> parts,
        float height = 10f)
    {
        float inner = cardWidth - CardPadding;
        RectTransform rect = AddBox(card.transform, "SegmentBar", inner, height);
        Plain(rect, Vector2.zero, new Vector2(inner, height), Rgb(Edge));
        float width = inner - 2f, depth = height - 2f;
        Plain(rect, Vector2.one, new Vector2(width, depth), Rgb(TrackBack));
        if (parts != null)
        {
            float total = 0f;
            foreach ((float share, string _) in parts) total += Mathf.Max(0f, share);
            float scale = total > 1f ? 1f / total : 1f;
            float x = 0f;
            foreach ((float share, string hex) in parts)
            {
                float w = Mathf.Min(width - x, Mathf.Max(0f, share) * scale * width);
                if (w < 1f) continue;
                bool last = x + w >= width - 0.5f;
                float drawn = Mathf.Max(1f, w - (last ? 0f : 1f));
                Plain(rect, new Vector2(1f + x, 1f), new Vector2(drawn, depth), Rgb(hex));
                Plain(rect, new Vector2(1f + x, depth), new Vector2(drawn, 1f), new Color(1f, 1f, 1f, 0.28f));
                Plain(rect, new Vector2(1f + x, 1f), new Vector2(drawn, 1f), new Color(0f, 0f, 0f, 0.35f));
                x += w;
                if (x >= width) break;
            }
        }
        Tiled(rect, Slots, Vector2.one, new Vector2(width, depth));
    }

    // 刻度条(进度、份额)：黑边深槽，填色一段，像素分格；marks 在这些比例处画白色刻度线(高出条子上下各 2)
    private static void AddGauge(Transform parent, float width, float height, float share, string fillHex, IList<float> marks)
    {
        RectTransform rect = AddBox(parent, "Gauge", width, height + 4f);
        Plain(rect, new Vector2(0f, 2f), new Vector2(width, height), Rgb(Edge));
        float inner = width - 2f, depth = height - 2f;
        Plain(rect, new Vector2(1f, 3f), new Vector2(inner, depth), Rgb(TrackBack));
        Plain(rect, new Vector2(1f, 2f + depth), new Vector2(inner, 1f), new Color(0.024f, 0.027f, 0.02f, 1f));
        float filled = Mathf.Clamp01(share) * inner;
        if (filled >= 1f)
        {
            Plain(rect, new Vector2(1f, 3f), new Vector2(filled, depth), Rgb(fillHex));
            Plain(rect, new Vector2(1f, 2f + depth), new Vector2(filled, 1f), new Color(1f, 1f, 1f, 0.22f));
        }
        Tiled(rect, Slots, new Vector2(1f, 3f), new Vector2(inner, depth));
        if (marks == null) return;
        foreach (float mark in marks)
            if (mark > 0f && mark < 1f)
                Plain(rect, new Vector2(1f + Mathf.Round(mark * inner) - 0.5f, 0f), new Vector2(1f, height + 4f), Rgb(Value));
    }

    // 刻度条一行：灰标签(定宽，0 = 不要) + 条 + 右侧数值
    public static AutoHoriLayoutGroup AddGaugeRow(this AutoVertLayoutGroup card, float cardWidth, string label, float share,
        string fillHex, string value, string valueHex = Value, float labelWidth = 34f, float valueWidth = 26f, params float[] marks)
    {
        float inner = cardWidth - CardPadding;
        var row = card.BeginHoriGroup(new Vector2(inner, 12f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        int parts = 1;
        if (labelWidth > 0f)
        {
            var name = row.AddTextIntoHoriLayout((label ?? "").ColorString(Muted), true, TextAnchor.MiddleLeft, new Vector2(labelWidth, 11f));
            name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(name);
            parts++;
        }
        if (valueWidth > 0f) parts++;
        float barWidth = Mathf.Max(20f, inner - labelWidth - valueWidth - 3f * (parts - 1));
        AddGauge(row.transform, barWidth, 7f, share, fillHex, marks);
        if (valueWidth > 0f)
            row.AddTextIntoHoriLayout((value ?? "").ColorString(valueHex ?? Value), true, TextAnchor.MiddleRight, new Vector2(valueWidth, 11f))
                .UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        return row;
    }

    // 图例：色点 + 文字，一行排不下自动折到下一行(hex 为空的只写字)
    public static void AddLegend(this AutoVertLayoutGroup card, float cardWidth, IList<(string hex, string text)> items)
    {
        if (items == null || items.Count == 0) return;
        float inner = cardWidth - CardPadding;
        const float gap = 6f, height = 9f;
        AutoHoriLayoutGroup line = null;
        float used = 0f;
        foreach ((string hex, string text) in items)
        {
            float textWidth = UIHelper.EstimateTextWidth(text, 6) + 2f;
            float width = Mathf.Min(inner, textWidth + (string.IsNullOrEmpty(hex) ? 0f : 7f));
            if (line == null || used + gap + width > inner)
            {
                line = card.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, gap, new RectOffset(0, 0, 0, 0));
                used = -gap;
            }
            used += gap + width;
            var item = line.BeginHoriGroup(new Vector2(width, height), TextAnchor.MiddleLeft, 2, new RectOffset(0, 0, 0, 0));
            if (!string.IsNullOrEmpty(hex)) AddSwatch(item.transform, hex, 5f);
            var label = item.AddTextIntoHoriLayout((text ?? "").ColorString(Soft), true, TextAnchor.MiddleLeft,
                new Vector2(width - (string.IsNullOrEmpty(hex) ? 0f : 7f), height));
            label.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(label);
        }
    }

    // 内嵌框(表格、键值的底)：深色、左上暗边右下亮边；里面放 AddLedgerRow / AddLedgerHeader / AddLedgerPair。
    // 左栏卡片内边距是 4：传 (UIHelper.RailWidth, 8f)
    public static AutoVertLayoutGroup BeginInset(this AutoVertLayoutGroup card, float cardWidth, float cardPadding = CardPadding)
    {
        float width = cardWidth - cardPadding;
        var inset = card.BeginVertGroup(pSpacing: 0, pAlignment: TextAnchor.UpperLeft, pPadding: new RectOffset(1, 1, 2, 1));
        UIHelper.FixPanelWidth(inset.transform, width);
        int order = 0;
        SendBack(Fill(inset.transform, Rgb(InsetBack)), ref order);
        SendBack(Layer(inset.transform, Rgb(InsetDark), new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -2f), Vector2.zero), ref order);
        SendBack(Layer(inset.transform, Rgb(InsetDark), Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(1f, 0f)), ref order);
        SendBack(Layer(inset.transform, Rgb(InsetLight), Vector2.zero, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f)), ref order);
        SendBack(Layer(inset.transform, Rgb(InsetLight), new Vector2(1f, 0f), Vector2.one, new Vector2(-1f, 0f), new Vector2(0f, -2f)), ref order);
        return inset;
    }

    // 内嵌表一行的格子
    private static void AddCells(AutoHoriLayoutGroup row, Cell[] cells, bool header)
    {
        foreach (Cell cell in cells)
        {
            switch (cell.kind)
            {
                case CellKind.Tag when !header:
                {
                    var holder = row.BeginHoriGroup(new Vector2(cell.width, 12f), TextAnchor.MiddleLeft, 0, new RectOffset(0, 0, 0, 0));
                    if (!string.IsNullOrEmpty(cell.text)) holder.AddTag(cell.text, cell.hex ?? Soft);
                    break;
                }
                case CellKind.Bar when !header:
                    AddGauge(row.transform, cell.width, 6f, cell.share, cell.hex ?? Orange, cell.marks);
                    break;
                case CellKind.IconText when !header:
                {
                    var holder = row.BeginHoriGroup(new Vector2(cell.width, 12f), TextAnchor.MiddleLeft, 2, new RectOffset(0, 0, 0, 0));
                    UIHelper.AddLayoutIcon(holder.transform, cell.icon, 8f);
                    var text = holder.AddTextIntoHoriLayout((cell.text ?? "").ColorString(cell.hex ?? Soft), true, TextAnchor.MiddleLeft,
                        new Vector2(Mathf.Max(8f, cell.width - (cell.icon != null ? 10f : 0f)), 12f));
                    text.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
                    HoverMarqueeText.Attach(text);
                    break;
                }
                default:
                {
                    string hex = header ? Muted : string.IsNullOrEmpty(cell.hex) ? Value : cell.hex;
                    var text = row.AddTextIntoHoriLayout((cell.text ?? "").ColorString(hex), true, cell.anchor,
                        new Vector2(cell.width, 12f));
                    text.UseFixedFontSize(header ? 6 : 7, HorizontalWrapMode.Overflow);
                    HoverMarqueeText.Attach(text);
                    break;
                }
            }
        }
    }

    private static float CellsWidth(Cell[] cells, float gap)
    {
        float total = 0f;
        foreach (Cell cell in cells) total += cell.width + gap;
        return total;
    }

    // 内嵌表表头：灰色小字(名称一栏从行首算起，各格与 AddLedgerRow 同宽对齐)
    public static AutoHoriLayoutGroup AddLedgerHeader(this AutoVertLayoutGroup inset, string name, params Cell[] cells)
    {
        float inner = InnerWidth(inset);
        var row = inset.BeginHoriGroup(new Vector2(inner, 11f), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
        float nameWidth = Mathf.Max(10f, inner - 6f - CellsWidth(cells, 3f));
        var label = row.AddTextIntoHoriLayout((name ?? "").ColorString(Muted), true, TextAnchor.MiddleLeft, new Vector2(nameWidth, 10f));
        label.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        AddCells(row, cells, true);
        return row;
    }

    // 内嵌表一行：色点(可空) + 图标(可空) + 名称(余宽，过长悬停滚动) + 各定宽格；隔行垫浅、选中的金边高亮；整行可点
    public static AutoHoriLayoutGroup AddLedgerRow(this AutoVertLayoutGroup inset, int index, string dotHex, Sprite icon, string name,
        string nameHex = Value, bool selected = false, UnityAction action = null, params Cell[] cells)
    {
        float inner = InnerWidth(inset);
        const float height = 13f, gap = 3f;
        var row = inset.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, gap, new RectOffset(3, 3, 0, 0));
        int order = 0;
        if (selected)
        {
            SendBack(Fill(row.transform, Rgb("#B8913A")), ref order);
            SendBack(Fill(row.transform, Rgb("#4A3C18"), 1f), ref order);
        }
        else if (index % 2 == 1) SendBack(Fill(row.transform, Rgb(StripeRow)), ref order);
        float used = 6f;
        if (!string.IsNullOrEmpty(dotHex))
        {
            AddSwatch(row.transform, dotHex, 5f);
            used += 5f + gap;
        }
        if (icon != null)
        {
            UIHelper.AddLayoutIcon(row.transform, icon, 9f);
            used += 9f + gap;
        }
        float nameWidth = Mathf.Max(10f, inner - used - CellsWidth(cells, gap));
        var label = row.AddTextIntoHoriLayout((name ?? "").ColorString(nameHex ?? Value), true, TextAnchor.MiddleLeft, new Vector2(nameWidth, 12f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        AddCells(row, cells, false);
        if (action != null)
        {
            UIHelper.MakeClickable(row.gameObject, action);
            AddHoverTintAt(row.gameObject, order);
        }
        return row;
    }

    // 内嵌键值行：labelWidth 为 0 时标签靠左、值靠右(本国卡)；否则标签定宽、值紧跟其后靠左(财阀卡的"旗下、捐助、在朝")
    public static AutoHoriLayoutGroup AddLedgerPair(this AutoVertLayoutGroup inset, int index, string label, string value,
        string hex = Value, float labelWidth = 0f, UnityAction action = null)
    {
        float inner = InnerWidth(inset);
        const float height = 12f;
        var row = inset.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
        int order = 0;
        if (index % 2 == 1) SendBack(Fill(row.transform, Rgb(StripeRow)), ref order);
        bool right = labelWidth <= 0f;
        float nameWidth = right ? Mathf.Min((inner - 9f) * 0.6f, UIHelper.EstimateTextWidth(label, 7) + 2f) : labelWidth;
        var name = row.AddTextIntoHoriLayout((label ?? "").ColorString(Muted), true, TextAnchor.MiddleLeft, new Vector2(nameWidth, 11f));
        name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        var text = row.AddTextIntoHoriLayout((value ?? "").ColorString(hex ?? Value), true, right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft,
            new Vector2(Mathf.Max(10f, inner - 9f - nameWidth), 11f));
        text.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(text);
        if (action != null)
        {
            UIHelper.MakeClickable(row.gameObject, action);
            AddHoverTintAt(row.gameObject, order);
        }
        return row;
    }

    // 一排凸起的小按钮(放 AddPixelButton，也可先放 AddTag)：靠左排、按字宽
    public static AutoHoriLayoutGroup BeginButtonStrip(this AutoVertLayoutGroup card, float cardWidth)
    {
        float inner = cardWidth - CardPadding;
        return card.BeginHoriGroup(new Vector2(inner, 13f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 1, 0));
    }

    // 凸起的像素小按钮：普通灰绿、金(主操作)、红(拆分、撤销这类)；enabled 为假的灰字、点不动
    public static AutoHoriLayoutGroup AddPixelButton(this AutoHoriLayoutGroup row, string label, ButtonTone tone, UnityAction action,
        bool enabled = true)
    {
        float width = Mathf.Ceil(UIHelper.EstimateTextWidth(label ?? "", 6)) + 10f;
        const float height = 12f;
        var button = row.BeginHoriGroup(new Vector2(width, height), TextAnchor.MiddleCenter, 0, new RectOffset(0, 0, 0, 0));
        (string fill, string top, string bottom, string text) = !enabled ? ("#3A3F33", "#4E5444", "#262A1F", Muted)
            : tone switch
            {
                ButtonTone.Gold => ("#8A6A22", "#E8C060", "#4E3A10", "#FFF3C8"),
                ButtonTone.Red => ("#7A2C24", "#C45A48", "#44160F", "#FFE2DC"),
                _ => ("#4A5140", "#7A8468", "#2A2E22", "#E8E2CF")
            };
        int layers = AddBevel(button.transform, fill, top, 1f, bottom, 2f);
        button.AddTextIntoHoriLayout((label ?? "").ColorString(text), true, TextAnchor.MiddleCenter, new Vector2(width, height))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        if (enabled && action != null)
        {
            UIHelper.MakeClickable(button.gameObject, action);
            AddHoverTintAt(button.gameObject, layers);
        }
        return button;
    }

    // 像素柱状图(股价、股指)：内凹深底上一排带横纹的方柱，柱顶一线高光
    public static void AddBlockChart(this AutoVertLayoutGroup card, float cardWidth, IList<float> values, float max, string hex,
        float height = 30f)
    {
        float inner = cardWidth - CardPadding;
        RectTransform rect = AddBox(card.transform, "BlockChart", inner, height);
        Plain(rect, Vector2.zero, new Vector2(inner, height), Rgb(InsetBack));
        Plain(rect, new Vector2(0f, height - 1f), new Vector2(inner, 1f), Rgb(InsetDark));
        Plain(rect, Vector2.zero, new Vector2(inner, 1f), Rgb(InsetLight));
        if (values == null || values.Count == 0 || max <= 0f) return;
        Color color = Rgb(hex);
        float step = (inner - 4f) / values.Count;
        float bar = Mathf.Max(1f, step - (step >= 4f ? 1.5f : step >= 2f ? 1f : 0f));
        for (int i = 0; i < values.Count; i++)
        {
            float h = Mathf.Max(1f, Mathf.Round(Mathf.Clamp01(values[i] / max) * (height - 5f)));
            var position = new Vector2(2f + i * step, 2f);
            Plain(rect, position, new Vector2(bar, h), color);
            Tiled(rect, Rungs, position, new Vector2(bar, h));
            Plain(rect, new Vector2(position.x, position.y + h - 1f), new Vector2(bar, 1f), new Color(1f, 1f, 1f, 0.3f));
        }
    }

    #endregion

    #endregion
}
