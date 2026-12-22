using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.General.UI.Prefabs;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 面板上的成套小件(坐标同 Pane：参考稿像素)：搜索框、翻页、开关、加减、滑条、走势图、数字格、读数行、图标格、人物行
public static class PaneParts
{
    // 搜索框 / 输入框：回车或离开时交给 commit；没填时显示 hint
    public static InputField Input(this Pane pane, float x, float y, float width, float height, string value, string hint, UnityAction<string> commit, int limit = 24)
    {
        Pane box = pane.Sub(x, y, width, height, "Input").Style(ShellStyle.Slot);
        TextInput input = UnityEngine.Object.Instantiate(TextInput.Prefab, box.Rect);
        input.Setup(value ?? "", commit);
        input.SetSize(new Vector2(width * Pane.K, height * Pane.K));
        var rect = (RectTransform)input.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.localScale = Vector3.one;
        input.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.004f);
        input.input.characterLimit = limit;
        Text text = input.input.textComponent;
        if (text != null)
        {
            text.resizeTextMinSize = 6;
            text.resizeTextMaxSize = 9;
            text.color = ShellColors.Text;
        }
        if (string.IsNullOrEmpty(hint)) return input.input;
        PixelLabel ghost = box.Text(hint, 10f, 0f, width - 40f, height, ShellColors.Locked, 14f);
        ghost.raycastTarget = false;
        ghost.gameObject.SetActive(string.IsNullOrEmpty(value));
        input.input.onValueChanged.AddListener(typed => ghost.gameObject.SetActive(string.IsNullOrEmpty(typed)));
        return input.input;
    }

    // 就地改名的输入框最多几个字：国号、战争名比搜索框长
    public const int NameLimit = 40;

    // 名字就地换成输入框：回车或点开别处时收起，打的和 current 不同、不是空的才叫 rename。
    // 输入框在自己的回调里不能当场拆：下一帧收起再叫 rename，叫的那头可以当场整页重画。label 可为空(输入框直接盖在字上)
    public static UnityAction NameEditor(this Pane pane, PixelLabel label, string current, UnityAction<string> rename, float x, float y, float width, float height)
    {
        bool open = false;
        return () =>
        {
            if (open || rename == null) return;
            open = true;
            if (label != null) label.gameObject.SetActive(false);
            InputField field = null;
            bool ended = false;
            field = pane.Input(x, y, width, height, current, null, typed =>
            {
                // 回车收起时输入框失焦会再报一回
                if (ended) return;
                ended = true;
                typed = typed?.Trim();
                bool changed = !string.IsNullOrEmpty(typed) && typed != current?.Trim();
                void Close()
                {
                    open = false;
                    if (field != null) UnityEngine.Object.Destroy(field.transform.parent.gameObject);
                    if (label != null) label.gameObject.SetActive(true);
                    if (changed) rename(typed);
                }
                if (field.gameObject.activeInHierarchy) Windows.PeopleKit.Later(field, Close);
                else Close();
            }, NameLimit);
            field.ActivateInputField();
        };
    }

    // 一行能改的名字：字后面跟一支笔，点字或笔就地改(见 NameEditor)；rename 为空只画字。返回那行字
    public static PixelLabel NameText(this Pane pane, string name, float x, float y, float width, float height, Color32 color, float size,
        UnityAction<string> rename, TextAnchor anchor = TextAnchor.MiddleLeft)
    {
        if (rename == null) return pane.Text(name, x, y, width, height, color, size, anchor);
        const float pen = 22f;
        float room = width - pen - 6f, shown = Mathf.Min(Pane.TextWidth(name ?? "", size), room);
        PixelLabel label = pane.Text(name, x, y, room, height, color, size, anchor);
        float from = anchor is TextAnchor.UpperCenter or TextAnchor.MiddleCenter or TextAnchor.LowerCenter ? x + (room - shown) / 2f
            : anchor is TextAnchor.UpperRight or TextAnchor.MiddleRight or TextAnchor.LowerRight ? x + room - shown : x;
        pane.Icon("brush", from + shown + 4f, y + (height - pen) / 2f, pen);
        float box = Mathf.Max(30f, height);
        UnityAction edit = pane.NameEditor(label, name, rename, x - 4f, y + (height - box) / 2f, width + 4f, box);
        pane.Hit(from, y, shown + pen + 8f, height, edit, name, LM.Get("company_rename"));
        return label;
    }

    public static void Search(this Pane pane, float x, float y, float width, string value, string hint, Action<string> commit) =>
        pane.Input(x, y, width, 30f, value, hint, text =>
        {
            text = text?.Trim() ?? "";
            if (text != (value ?? "")) commit(text);
        });

    // 翻页「‹ 1 / 3 ›」，右缘对齐 right；返回占的宽。只有一页不画
    public static float Pager(this Pane pane, float right, float y, int page, int pages, Action<int> turn)
    {
        if (pages <= 1) return 0f;
        string text = $"{page + 1} / {pages}";
        float middle = Pane.TextWidth(text, 14f) + 12f, width = 26f + middle + 26f;
        pane.Square(right - width, y, "‹", page > 0 ? () => turn(page - 1) : null);
        pane.Text(text, right - width + 26f, y, middle, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        pane.Square(right - 26f, y, "›", page < pages - 1 ? () => turn(page + 1) : null);
        return width;
    }

    // 26 见方的小钮：− ＋ ‹ › ×；action 为空是灰的
    public static void Square(this Pane pane, float x, float y, string mark, UnityAction action, string tip = null)
    {
        Pane button = pane.Sub(x, y, 26f, 26f, "Square").Style(action != null ? ShellStyle.ChipOn : ShellStyle.Chip);
        button.Text(mark, 0f, 0f, 26f, 26f, action != null ? ShellColors.TabOn : ShellColors.Locked, 16f, TextAnchor.MiddleCenter);
        if (action != null || tip != null) button.Hit(0f, 0f, 26f, 26f, action, tip);
    }

    public static void Toggle(this Pane pane, float x, float y, bool on, UnityAction action, string title = null, string body = null)
    {
        Pane box = pane.Sub(x, y, 44f, 22f, "Toggle").Style(ShellStyle.Cell);
        box.Fill(2f, 2f, 40f, 18f, on ? ShellColors.Hex(0x3F6335) : ShellColors.Trough);
        box.Fill(on ? 24f : 2f, 2f, 18f, 18f, on ? ShellColors.Hex(0xB9D9A6) : ShellColors.Hex(0x6B7068));
        box.Hit(0f, 0f, 44f, 22f, action, title, body);
    }

    // 「− 12% ＋」，宽 width
    public static void Stepper(this Pane pane, float x, float y, float width, string value, UnityAction less, UnityAction more, string tip = null)
    {
        pane.Square(x, y, "−", less, tip);
        pane.Text(value, x + 28f, y, width - 56f, 26f, ShellColors.Text, 15f, TextAnchor.MiddleCenter);
        pane.Square(x + width - 26f, y, "+", more, tip);
    }

    // 滑条：点在哪就定到哪(共 steps 档)
    public static void Slider(this Pane pane, float x, float y, float width, float value, int steps, Action<float> set, Color32? color = null)
    {
        pane.Bar(x, y + 6f, width, 10f, (Mathf.Clamp01(value), color ?? ShellColors.Gold));
        pane.Fill(x + Mathf.Clamp01(value) * (width - 8f), y, 8f, 22f, ShellColors.Cream);
        float part = width / (steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            float at = i / (float)steps;
            pane.Hit(x + i * part, y - 2f, part, 26f, () => set(at));
        }
    }

    // 几选一的小签，右缘对齐 right
    public static float Choice(this Pane pane, float right, float y, params (string text, bool on, UnityAction action)[] chips)
    {
        float width = -5f;
        foreach ((string text, bool _, UnityAction _) in chips) width += Pane.TextWidth(text, 15f) + 31f;
        pane.Chips(right - width, y, chips);
        return width;
    }

    // 走势图：竖条拼成的面，值越高越高；至少两个点。floor 为真从 0 起，否则从最低处起
    public static void Curve(this Pane pane, float x, float y, float width, float height, IReadOnlyList<float> values, Color32 color, bool floor = true)
    {
        Pane area = pane.Sub(x, y, width, height, "Curve");
        for (float line = 0f; line < height; line += Mathf.Max(16f, height / 4f))
            for (float at = 0f; at < width; at += 16f) area.Fill(at, line, 8f, 2f, ShellColors.Alpha(ShellColors.Rule, 0.6f));
        area.Fill(0f, height - 2f, width, 2f, ShellColors.Rule);
        if (values == null || values.Count < 2) return;
        float low = float.MaxValue, high = float.MinValue;
        foreach (float value in values)
        {
            low = Mathf.Min(low, value);
            high = Mathf.Max(high, value);
        }
        if (floor) low = Mathf.Min(0f, low);
        float span = Mathf.Max(0.0001f, high - low), step = Mathf.Max(4f, Mathf.Round(width / 220f) * 2f);
        for (float at = 0f; at < width; at += step)
        {
            float spot = Mathf.Clamp01((at + step / 2f) / width) * (values.Count - 1);
            int left = Mathf.Min((int)spot, values.Count - 2);
            float value = Mathf.Lerp(values[left], values[left + 1], spot - left);
            float tall = Mathf.Max(2f, Mathf.Round((value - low) / span * (height - 6f) / 2f) * 2f);
            float wide = Mathf.Min(step, width - at);
            area.Fade(at, height - tall, wide, tall, color, ShellColors.Shade(color, 0.4f), false);
            area.Fill(at, height - tall, wide, 2f, ShellColors.Shade(color, 1.5f));
        }
    }

    // 数字格：图标、小字名目、大字数
    public static void Stat(this Pane pane, float x, float y, float width, float height, string icon, string label, string value, Color32? color = null,
        string tip = null, UnityAction action = null)
    {
        Pane cell = pane.Cell(x, y, width, height);
        cell.Icon(icon, 8f, (height - 28f) / 2f);
        bool tall = height >= 42f;
        float top = (height - 40f) / 2f;
        if (tall)
        {
            cell.Text(label, 42f, top, width - 48f, 18f, ShellColors.Muted, 13f);
            cell.Text(value, 42f, top + 17f, width - 48f, 24f, color ?? ShellColors.Text, 18f);
        }
        else
        {
            float wide = Mathf.Min(width * 0.6f, Pane.TextWidth(value) + 4f);
            cell.Text(label, 42f, 0f, width - 52f - wide, height, ShellColors.Muted, 14f);
            cell.Text(value, width - wide - 8f, 0f, wide, height, color ?? ShellColors.Text, 16f, TextAnchor.MiddleRight);
        }
        if (tip != null || action != null) cell.Hit(0f, 0f, width, height, action, label, tip);
    }

    // 读数行(高 28)：图标、名目、条、数；label 占 labelWidth，数占 valueWidth
    public static void Meter(this Pane pane, float x, float y, float width, Sprite icon, string label, float share, Color32 color, string value,
        float labelWidth = 60f, float valueWidth = 44f, string tip = null, UnityAction action = null)
    {
        float at = x;
        if (icon != null)
        {
            pane.Picture(icon, at, y, 28f, 28f);
            at += 33f;
        }
        pane.Text(label, at, y, labelWidth, 28f, ShellColors.Text, 15f);
        at += labelWidth + 6f;
        pane.Bar(at, y + 9f, x + width - valueWidth - 6f - at, 10f, (share, color));
        pane.Text(value, x + width - valueWidth, y, valueWidth, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        if (tip != null || action != null) pane.Hit(x, y, width, 28f, action, label, tip);
    }

    public static void Meter(this Pane pane, float x, float y, float width, string icon, string label, float share, Color32 color, string value,
        float labelWidth = 60f, float valueWidth = 44f, string tip = null, UnityAction action = null) =>
        pane.Meter(x, y, width, ShellArt.Icon(icon), label, share, color, value, labelWidth, valueWidth, tip, action);

    // 一行「图标 名目 …… 数」(高 28)
    public static void Line(this Pane pane, float x, float y, float width, Sprite icon, string label, string value, Color32? color = null, string tip = null,
        UnityAction action = null)
    {
        float at = x;
        if (icon != null)
        {
            pane.Picture(icon, at, y, 28f, 28f);
            at += 33f;
        }
        float wide = string.IsNullOrEmpty(value) ? 0f : Mathf.Min(width * 0.62f, Pane.TextWidth(value, 15f) + 4f);
        pane.Text(label, at, y, x + width - at - wide - 6f, 28f, ShellColors.Text, 15f);
        if (wide > 0f) pane.Text(value, x + width - wide, y, wide, 28f, color ?? ShellColors.Text, 15f, TextAnchor.MiddleRight);
        if (tip != null || action != null) pane.Hit(x, y, width, 28f, action, label, tip);
    }

    public static void Line(this Pane pane, float x, float y, float width, string icon, string label, string value, Color32? color = null, string tip = null,
        UnityAction action = null) => pane.Line(x, y, width, ShellArt.Icon(icon), label, value, color, tip, action);

    // 图标格：图标居中、名字、一行小字；灰掉的照样能悬停看缘由
    public static void Tile(this Pane pane, float x, float y, float width, float height, Sprite icon, string title, string line = null, Color32? lineColor = null,
        bool on = false, bool enabled = true, UnityAction action = null, string body = null, float iconSize = 0f)
    {
        Pane cell = pane.Cell(x, y, width, height, on);
        bool second = !string.IsNullOrEmpty(line);
        float size = iconSize > 0f ? iconSize : height >= 96f ? 56f : 28f, text = second ? 40f : 22f;
        float top = Mathf.Max(4f, (height - size - text - 2f) / 2f);
        cell.Picture(icon, (width - size) / 2f, top, size, size, !enabled);
        cell.Text(title, 4f, top + size + 2f, width - 8f, 20f, !enabled ? ShellColors.Locked : on ? ShellColors.Gold : ShellColors.Text, 15f, TextAnchor.MiddleCenter);
        if (second) cell.Text(line, 4f, top + size + 22f, width - 8f, 18f, lineColor ?? ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        cell.Hit(0f, 0f, width, height, enabled ? action : null, title, body);
    }

    public static void Tile(this Pane pane, float x, float y, float width, float height, string icon, string title, string line = null, Color32? lineColor = null,
        bool on = false, bool enabled = true, UnityAction action = null, string body = null, float iconSize = 0f) =>
        pane.Tile(x, y, width, height, ShellArt.Icon(icon), title, line, lineColor, on, enabled, action, body, iconSize);

    // 人物行：头像、名字、一两行小字(官职金、其余灰)；右边留给页面自己画。返回那一格，点哪都是 action(空 = 看人)
    public static Pane Person(this Pane pane, float x, float y, float width, float height, PersonView person, string name, string post, string note = null,
        bool on = false, FixedFaction faction = null, Kingdom realm = null, UnityAction action = null, string tip = null, float textWidth = 0f)
    {
        Pane cell = pane.Cell(x, y, width, height, on);
        float size = Mathf.Min(64f, height - 12f);
        cell.Avatar(person, 7f, (height - size) / 2f, size, faction, null, realm);
        float left = size + 18f, wide = (textWidth > 0f ? textWidth : width - left - 8f);
        int lines = 1 + (string.IsNullOrEmpty(post) ? 0 : 1) + (string.IsNullOrEmpty(note) ? 0 : 1);
        float top = (height - lines * 19f) / 2f;
        cell.Text(name, left, top, wide, 19f, person.Exists && !person.Alive ? ShellColors.Muted : ShellColors.Text);
        if (!string.IsNullOrEmpty(post)) cell.Text(post, left, top += 19f, wide, 19f, ShellColors.Gold, 14f);
        if (!string.IsNullOrEmpty(note)) cell.Text(note, left, top + 19f, wide, 19f, ShellColors.Muted, 13f);
        cell.Hit(0f, 0f, width, height, action ?? (person.Exists ? () => ShellPeople.Open(person) : null), tip == null ? null : name, tip);
        return cell;
    }

    // 空页：正中一个灰图标一行字
    public static void Empty(this Pane pane, string icon, string text)
    {
        pane.Icon(icon, pane.W / 2f - 28f, pane.H / 2f - 46f, 56f, true);
        pane.Text(text, 0f, pane.H / 2f + 16f, pane.W, 28f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
    }
}
