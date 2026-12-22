using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General.UI.Prefabs;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 按参考稿的像素坐标直接摆的面板：坐标从面板左上角量起、y 向下，单位是参考稿像素(1180×800 的窗口)，
// 换成界面单位乘 K。不用布局组，参考稿里是多少就写多少。
//   var card = pane.Card(0, 0, 418, 260, "朝堂", "diet", "6 派");   // 返回卡片里面那块(已让出边距与标题)
//   card.Icon("wheat", 0, 0); card.Text("轻徭薄赋", 34, 0, 120, 28);
// 常用件：Card 卡片、Cell 小格、Text 字、Icon 图标、Avatar 头像框、Flag 国旗、Pie 饼图、Bar 分段条、Chip 小签、Button 按钮、Hit 点击与悬停、Scroll 滚动区
public sealed class Pane
{
    public const float K = 0.5f;
    public const float CardPadX = 11f, CardPadY = 9f, CardHead = 34f;

    public readonly RectTransform Rect;
    public readonly float W, H;
    private ShellPaint _paint;

    private Pane(RectTransform rect, float width, float height)
    {
        Rect = rect;
        W = width;
        H = height;
    }

    public GameObject Object => Rect.gameObject;

    public static Pane Create(Transform parent, float x, float y, float width, float height, string name = "Pane")
    {
        var holder = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        var rect = (RectTransform)holder.transform;
        rect.SetParent(parent, false);
        Place(rect, x, y, width, height);
        return new Pane(rect, width, height);
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x * K, -y * K);
        rect.sizeDelta = new Vector2(width * K, height * K);
        rect.localScale = Vector3.one;
    }

    public Pane Sub(float x, float y, float width, float height, string name = "Pane") => Create(Rect, x, y, width, height, name);

    public ShellPaint Paint => _paint != null ? _paint : _paint = ShellPaint.Attach(Object);

    // ───────── 底 ─────────
    public Pane Style(ShellStyle style, Color32? nation = null)
    {
        Paint.Style = style;
        if (nation.HasValue) Paint.Nation = nation.Value;
        return this;
    }

    public void Fill(float x, float y, float width, float height, Color32 color) =>
        Paint.Add(new Rect(x * K, y * K, width * K, height * K), color);

    public void Fade(float x, float y, float width, float height, Color32 from, Color32 to, bool across = true) =>
        Paint.Add(new Rect(x * K, y * K, width * K, height * K), from, to, across);

    // 空心框
    public void Outline(float x, float y, float width, float height, Color32 color, float thick = 2f)
    {
        Fill(x, y, width, thick, color);
        Fill(x, y + height - thick, width, thick, color);
        Fill(x, y + thick, thick, height - 2f * thick, color);
        Fill(x + width - thick, y + thick, thick, height - 2f * thick, color);
    }

    // 虚线框
    public void Dashed(float x, float y, float width, float height, Color32 color)
    {
        for (float at = 0f; at < width; at += 12f)
        {
            Fill(x + at, y, Mathf.Min(7f, width - at), 2f, color);
            Fill(x + at, y + height - 2f, Mathf.Min(7f, width - at), 2f, color);
        }
        for (float at = 0f; at < height; at += 12f)
        {
            Fill(x, y + at, 2f, Mathf.Min(7f, height - at), color);
            Fill(x + width - 2f, y + at, 2f, Mathf.Min(7f, height - at), color);
        }
    }

    // 卡片：框、标题(图标 + 名字 + 右侧灰字)、分隔线；返回里面能用的那块。给了 rename 的标题后面跟一支笔，点了就地改名(见 PaneParts.NameText)
    public Pane Card(float x, float y, float width, float height, string title = null, string icon = null, string right = null, bool on = false,
        UnityAction<string> rename = null) =>
        Card(x, y, width, height, title, string.IsNullOrEmpty(icon) ? null : ShellArt.Icon(icon), right, on, rename);

    public Pane Card(float x, float y, float width, float height, string title, Sprite icon, string right, bool on = false, UnityAction<string> rename = null)
    {
        bool headed = !string.IsNullOrEmpty(title) || icon != null;
        float top = CardPadY + (headed ? CardHead + 2f : 0f);
        return WholeCard(x, y, width, height, title, icon, right, on, rename).Sub(CardPadX, top, width - 2f * CardPadX, height - top - CardPadY, "CardBody");
    }

    // 同上，但返回整张卡：坐标从卡的左上角量起，标题行也能摆东西；内容自己让开边距与标题(左右 11、有标题的从 45 起)。
    // 已经按 11、45 写的用它，用 Card 会多让一遍，整片往右下错出框外
    public Pane WholeCard(float x, float y, float width, float height, string title = null, string icon = null, string right = null, bool on = false,
        UnityAction<string> rename = null) =>
        WholeCard(x, y, width, height, title, string.IsNullOrEmpty(icon) ? null : ShellArt.Icon(icon), right, on, rename);

    public Pane WholeCard(float x, float y, float width, float height, string title, Sprite icon, string right, bool on = false, UnityAction<string> rename = null)
    {
        Pane card = Sub(x, y, width, height, "Card").Style(on ? ShellStyle.CardOn : ShellStyle.Card);
        float inner = width - 2f * CardPadX, top = CardPadY;
        if (!string.IsNullOrEmpty(title) || icon != null)
        {
            float at = CardPadX;
            if (icon != null)
            {
                card.Picture(icon, at, top - 3f, 28f, 28f);
                at += 36f;
            }
            float rightWidth = string.IsNullOrEmpty(right) ? 0f : Mathf.Min(inner * 0.5f, TextWidth(right, 14f) + 2f);
            card.NameText(title, at, top - 2f, CardPadX + inner - at - rightWidth - (rightWidth > 0f ? 8f : 0f), 26f, ShellColors.Gold, 16f, rename);
            if (rightWidth > 0f) card.Text(right, CardPadX + inner - rightWidth, top - 2f, rightWidth, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            card.Fill(CardPadX, top + 28f, inner, 2f, ShellColors.Rule);
        }
        return card;
    }

    public Pane Cell(float x, float y, float width, float height, bool on = false) =>
        Sub(x, y, width, height, "Cell").Style(on ? ShellStyle.CellOn : ShellStyle.Cell);

    // ───────── 字与图 ─────────
    public static float TextWidth(string text, float size = 16f) => PixelFont.Measure(text, size);

    public PixelLabel Text(string text, float x, float y, float width, float height, Color32? color = null, float size = 16f,
        TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = false)
    {
        Pane holder = Sub(x, y, width, height, "Text");
        var label = holder.Object.AddComponent<PixelLabel>();
        label.Setup(text, size * K, color ?? ShellColors.Text, anchor, wrap);
        // 放不下截断了的：悬停看全文
        if (label.Clipped) Tip(holder.Object, RichChar.Plain(text), null);
        return label;
    }

    public Image Picture(Sprite sprite, float x, float y, float width, float height, bool dim = false, bool keepAspect = true)
    {
        Pane holder = Sub(x, y, width, height, "Picture");
        var image = holder.Object.AddComponent<Image>();
        Sprite grey = dim ? ShellArt.Dim(sprite) : null;
        image.sprite = grey != null ? grey : sprite;
        image.color = sprite == null ? Color.clear : dim && grey == null ? new Color(0.42f, 0.42f, 0.42f, 1f) : Color.white;
        image.preserveAspect = keepAspect;
        image.raycastTarget = false;
        if (!dim) IconReel.Attach(image);
        return image;
    }

    public Image Icon(string name, float x, float y, float size = 28f, bool dim = false) => Picture(ShellArt.Icon(name), x, y, size, size, dim);

    // 图标 + 字，返回占的宽
    public float IconText(Sprite icon, string text, float x, float y, Color32? color = null, float size = 16f, float maxWidth = 400f)
    {
        Picture(icon, x, y, 28f, 28f);
        float width = Mathf.Min(maxWidth, TextWidth(text, size) + 2f);
        Text(text, x + 31f, y, width, 28f, color, size);
        return 31f + width;
    }

    public float IconText(string icon, string text, float x, float y, Color32? color = null, float size = 16f, float maxWidth = 400f) =>
        IconText(ShellArt.Icon(icon), text, x, y, color, size, maxWidth);

    // 饼图：一格两像素；够宽的扇区中间摆徽章
    public float Pie(IReadOnlyList<(float share, Color32 color, Sprite emblem)> parts, float x, float y, int radius, int hole = 0, Sprite middle = null,
        float scale = 2f)
    {
        float side = (2 * radius + 6) * scale, total = 0f, seen = 0f;
        var plain = new List<(float, Color32)>();
        foreach ((float share, Color32 color, Sprite _) in parts)
        {
            plain.Add((share, color));
            total += Mathf.Max(0f, share);
        }
        Sprite disc = ShellArt.Pie(plain, radius, hole);
        if (disc == null) return side;
        Picture(disc, x, y, side, side);
        foreach ((float share, Color32 _, Sprite emblem) in parts)
        {
            float part = Mathf.Max(0f, share) / total, turn = (seen + part / 2f) * 2f * Mathf.PI;
            seen += part;
            if (emblem == null || part < 0.115f || radius * part * 3.77f < 19f) continue;
            float reach = radius * 0.6f * scale, half = 14f * scale;
            Picture(emblem, x + side / 2f + Mathf.Sin(turn) * reach - half, y + side / 2f - Mathf.Cos(turn) * reach - half, 2f * half, 2f * half);
        }
        if (middle != null) Picture(middle, x + side / 2f - 14f * scale, y + side / 2f - 14f * scale, 28f * scale, 28f * scale);
        return side;
    }

    // 分段条：各段占整条的几成
    public void Bar(float x, float y, float width, float height, params (float share, Color32 color)[] parts)
    {
        Fill(x, y, width, height, ShellColors.Trough);
        float at = 0f;
        foreach ((float share, Color32 color) in parts)
        {
            float part = Mathf.Clamp(share, 0f, 1f - at);
            if (part <= 0f) continue;
            Fill(x + at * width, y, part * width, height, color);
            at += part;
        }
    }

    // 从正中往两边走的条：正数向右(红)、负数向左(绿)，value 为 -1 ~ 1
    public void Balance(float x, float y, float width, float height, float value, Color32 plus, Color32 minus)
    {
        Fill(x, y, width, height, ShellColors.Trough);
        float part = Mathf.Min(1f, Mathf.Abs(value)) * width / 2f;
        Fill(value > 0f ? x + width / 2f : x + width / 2f - part, y, part, height, value > 0f ? plus : minus);
        Fill(x + width / 2f - 1f, y, 2f, height, ShellColors.Muted);
    }

    public Image Flag(Kingdom kingdom, float x, float y, float width, UnityAction action = null)
    {
        float height = width * 86f / 120f;
        Image image = Picture(KingdomFlagSystem.FlagPicture(kingdom) ?? KingdomFlagSystem.BadgePicture(kingdom), x, y, width, height);
        if (action != null && kingdom != null) Hit(x, y, width, height, action, kingdom.GetKingdomFullName());
        return image;
    }

    // ───────── 人 ─────────
    // 原版头像框画本人；faction 在右下角挂派系圆徽。没有人的画空框
    private const float FrameUnits = 19.2f * 1.2f;

    public void Avatar(PersonView person, float x, float y, float size, FixedFaction faction = null, UnityAction action = null, Kingdom realm = null)
    {
        Pane holder = Sub(x, y, size, size, "Avatar");
        SimpleButton view = UIHelper.CreateAvatarView(person.Exists ? person.Id : -1L, action, !person.Exists || person.Alive, person.Identity);
        var inner = new GameObject("Fit", typeof(RectTransform)).GetComponent<RectTransform>();
        inner.SetParent(holder.Rect, false);
        inner.anchorMin = inner.anchorMax = inner.pivot = new Vector2(0.5f, 0.5f);
        inner.sizeDelta = new Vector2(FrameUnits, FrameUnits);
        inner.localScale = Vector3.one * (size * K / FrameUnits);
        view.transform.SetParent(inner, false);
        var rect = (RectTransform)view.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.localPosition = Vector3.zero;
        if (faction != null) holder.Picture(ShellArt.Emblem(faction, realm), size - 21f, size - 21f, 28f, 28f);
    }

    // ───────── 点与悬停 ─────────
    private static int _tips;

    public static void Tip(GameObject target, string title, string body)
    {
        if (target == null || string.IsNullOrEmpty(title)) return;
        // 手机没有悬停：竖屏时点开(能办事的按住)看
        if (TallLayout.On)
        {
            TapTip.Attach(target, title, body);
            return;
        }
        // 键轮着用：同时在屏上的提示远不到这个数
        _tips = (_tips + 1) % 3000;
        UIHelper.AttachTextTooltip(target, "shell_" + _tips, title, body ?? "");
    }

    // 一块透明的可点区；action 为空时只管悬停
    public void Hit(float x, float y, float width, float height, UnityAction action, string title = null, string body = null)
    {
        Pane holder = Sub(x, y, width, height, "Hit");
        Image area = holder.Object.AddComponent<Image>();
        area.color = Color.clear;
        if (action != null) UIHelper.MakeClickable(holder.Object, action);
        Tip(holder.Object, title, body);
    }

    public void Button(string text, float x, float y, float width, float height, UnityAction action, bool quiet = false, bool enabled = true,
        string title = null, string body = null, float size = 16f)
    {
        Pane holder = Sub(x, y, width, height, "Button").Style(!enabled ? ShellStyle.ButtonOff : quiet ? ShellStyle.ButtonQuiet : ShellStyle.Button);
        holder.Text(text, 4f, 0f, width - 8f, height, !enabled ? ShellColors.Locked : quiet ? ShellColors.Hex(0xDDD6C4) : ShellColors.Hex(0xFFE9B8), size,
            TextAnchor.MiddleCenter);
        if (enabled && action != null || !string.IsNullOrEmpty(title)) holder.Hit(0f, 0f, width, height, enabled ? action : null, title, body);
    }

    // 小签一排，返回占的宽；没有小签(页首只有右边几个数，见 RealmShell.Head)时传 null
    public float Chips(float x, float y, params (string text, bool on, UnityAction action)[] chips)
    {
        if (chips == null || chips.Length == 0) return 0f;
        float at = x;
        foreach ((string text, bool on, UnityAction action) in chips)
        {
            float width = TextWidth(text, 15f) + 26f;
            Pane chip = Sub(at, y, width, 30f, "Chip").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
            chip.Text(text, 2f, 0f, width - 4f, 30f, on ? ShellColors.TabOn : ShellColors.Tab, 15f, TextAnchor.MiddleCenter);
            if (action != null) chip.Hit(0f, 0f, width, 30f, action);
            at += width + 5f;
        }
        return at - x - (chips.Length > 0 ? 5f : 0f);
    }

    // 只有图标的小签，返回占的宽
    public float IconChip(string icon, float x, float y, bool on, UnityAction action, string tip)
    {
        const float width = 44f;
        Pane chip = Sub(x, y, width, 30f, "Chip").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
        chip.Icon(icon, 8f, 1f, 28f);
        chip.Hit(0f, 0f, width, 30f, action, tip);
        return width;
    }

    // 各滚动区上回滚到哪(像素)：点一下整页重画时停在原处
    private static readonly Dictionary<string, float> Scrolled = new();

    public static void ForgetScroll(string keep) => Scrolled.Remove(keep);

    // 滚动区：里面高 content(像素)，比框高才滚；返回放内容的那块。keep：记住滚动位置用的名字
    public Pane Scroll(float x, float y, float width, float height, float content, string keep = null)
    {
        Pane view = Sub(x, y, width, height, "Scroll");
        view.Object.AddComponent<RectMask2D>();
        Image catcher = view.Object.AddComponent<Image>();
        catcher.color = Color.clear;
        bool overflow = content > height + 1f;
        Pane body = view.Sub(0f, 0f, overflow ? width - 14f : width, Mathf.Max(content, height), "ScrollBody");
        if (!overflow) return body;
        // 竖屏时旧版面整页横拖，里面的滚动区只管竖着滚
        ScrollRect scroll = TallLayout.On ? view.Object.AddComponent<NestedScroll>() : view.Object.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.viewport = view.Rect;
        scroll.content = body.Rect;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 24f;
        Pane track = view.Sub(width - 8f, 0f, 8f, height, "Track").Style(ShellStyle.Cell);
        Pane handle = track.Sub(0f, 0f, 8f, height, "Handle").Style(ShellStyle.Slot);
        handle.Paint.raycastTarget = true;
        var bar = track.Object.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        bar.handleRect = handle.Rect;
        bar.targetGraphic = handle.Paint;
        handle.Rect.offsetMin = handle.Rect.offsetMax = Vector2.zero;
        scroll.verticalScrollbar = bar;
        if (keep != null && Scrolled.TryGetValue(keep, out float at))
            body.Rect.anchoredPosition = new Vector2(0f, Mathf.Clamp(at, 0f, content - height) * K);
        else scroll.verticalNormalizedPosition = 1f;
        if (keep != null) scroll.onValueChanged.AddListener(_ => Scrolled[keep] = body.Rect.anchoredPosition.y / K);
        return body;
    }
}
