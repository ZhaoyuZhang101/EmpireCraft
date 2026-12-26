using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General.UI.Prefabs;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 场景页的成套小件(坐标同 Pane：参考稿像素)：站着的小人、名牌、层名、圆环、大像卡。底图见 SceneCanvas
public static class SceneParts
{
    // 场景占左边一块，右边一栏卡片
    public const float StageWidth = 660f, SideLeft = StageWidth + 8f;

    // 一个身位 14 格(原版小人的格子)
    private const float BodyCells = 14f;

    // 不带框的小人：脚踩在 feet，居中 x，一格画 scale 像素；点了 action(空 = 看人)，悬停照旧出人物卡
    public static void Figure(this Pane pane, PersonView person, float x, float feet, float scale, FixedFaction faction = null, UnityAction action = null,
        Kingdom realm = null)
    {
        if (!person.Exists) return;
        float side = BodyCells * scale;
        Pane holder = pane.Sub(x - side / 2f, feet - side, side, side, "Figure");
        SimpleButton view = UIHelper.CreateAvatarView(person.Id, action, person.Alive, person.Identity);
        var loader = view.GetComponentInChildren<UnitAvatarLoader>(true);
        if (loader != null && loader._frame != null) loader._frame.gameObject.SetActive(false);
        // 场景里要的是站着的全身，不换真实人物的头
        RealFaces.Hide(loader);
        var fit = (RectTransform)new GameObject("Fit", typeof(RectTransform)).transform;
        fit.SetParent(holder.Rect, false);
        fit.anchorMin = fit.anchorMax = fit.pivot = new Vector2(0.5f, 0.5f);
        // 头像一律按 1.2 倍画(见 UIHelper.FitAvatar)
        const float units = BodyCells * 1.2f;
        fit.sizeDelta = new Vector2(units, units);
        fit.localScale = Vector3.one * (side * Pane.K / units);
        view.transform.SetParent(fit, false);
        var rect = (RectTransform)view.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.localPosition = Vector3.zero;
        if (faction != null) pane.Picture(ShellArt.Emblem(faction, realm), x + side * 0.32f, feet - 26f, 28f, 28f);
    }

    // 名牌：黑底一行名字，下面一行小字；x 是正中。on 的描金
    public static void Plate(this Pane pane, float x, float y, float width, string name, string line = null, bool on = false, Color32? lineColor = null,
        float size = 15f, UnityAction action = null, string tip = null)
    {
        float tall = size + 5f, wide = Mathf.Min(width, Pane.TextWidth(name, size) + 12f);
        Pane plate = pane.Sub(x - wide / 2f, y, wide, tall, "Plate");
        if (on) plate.Fill(-2f, -2f, wide + 4f, tall + 4f, SceneCanvas.Picked);
        plate.Fill(0f, 0f, wide, tall, on ? ShellColors.Trough : ShellColors.Alpha(ShellColors.Trough, 0.85f));
        plate.Text(name, 3f, 0f, wide - 6f, tall, on ? ShellColors.Cream : ShellColors.Text, size, TextAnchor.MiddleCenter);
        if (!string.IsNullOrEmpty(line))
        {
            float second = size - 2f, room = Mathf.Min(width, Pane.TextWidth(line, second) + 10f);
            Pane low = pane.Sub(x - room / 2f, y + tall + (on ? 2f : 0f), room, second + 4f, "Line");
            low.Fill(0f, 0f, room, second + 4f, ShellColors.Alpha(ShellColors.Trough, 0.7f));
            low.Text(line, 3f, 0f, room - 6f, second + 4f, lineColor ?? ShellColors.Gold, second, TextAnchor.MiddleCenter);
        }
        if (action != null || tip != null) pane.Hit(x - width / 2f, y, width, tall + (string.IsNullOrEmpty(line) ? 0f : size + 2f), action, tip == null ? null : name, tip);
    }

    // 层名、门类这样的金字小牌；返回占的宽
    public static float Label(this Pane pane, float x, float y, string text, string icon = null, float size = 15f)
    {
        float mark = icon == null ? 0f : 26f, width = Pane.TextWidth(text, size) + 14f + mark;
        Pane label = pane.Sub(x, y, width, 26f, "Label");
        label.Fill(0f, 0f, width, 26f, icon == null ? ShellColors.Alpha(ShellColors.Trough, 0.8f) : ShellColors.Hex(0xB08A3E));
        if (icon != null)
        {
            label.Fill(2f, 2f, width - 4f, 22f, ShellColors.Hex(0x2A1A12));
            label.Icon(icon, 3f, 1f, 24f);
        }
        label.Text(text, 7f + mark, 0f, width - 10f - mark, 26f, ShellColors.Gold, size);
        return width;
    }

    // 成算环：绿的那一段是 value(0 ~ 1)，当中一个图标
    public static float Ring(this Pane pane, float x, float y, int radius, float value, Sprite middle, Color32? color = null, float scale = 2f)
    {
        value = Mathf.Clamp01(value);
        return pane.Pie(new List<(float, Color32, Sprite)> { (Mathf.Max(0.001f, value), color ?? ShellColors.For, null), (Mathf.Max(0.001f, 1f - value), ShellColors.Blank, null) }, x, y, radius,
            Mathf.RoundToInt(radius * 0.62f), middle, scale);
    }

    public const float Banner = 144f;

    // 大像卡：方格底上站着本人(或摆一个图标、几面字)，下面名字与两行小字；返回整张卡与正文从哪里往下写
    public sealed class HeroHead
    {
        public Color32 Ground;
        public PersonView Person;
        public FixedFaction Faction;
        public Kingdom Realm;
        public Sprite Icon;
        public string Name, Note, Role, Line;
        public Color32? NameColor, RoleColor;
        public UnityAction Open;
    }

    public static (Pane card, float top) Hero(this Pane page, float x, float y, float width, float height, HeroHead head)
    {
        Pane card = page.Sub(x, y, width, height, "Hero").Style(ShellStyle.CardOn);
        float wide = width - 8f;
        Color32 square = ShellColors.Shade(head.Ground, 0.88f);
        card.Fill(4f, 4f, wide, Banner, head.Ground);
        for (int row = 0; row * 12f < Banner; row++)
            for (float at = row % 2 * 12f; at < wide; at += 24f) card.Fill(4f + at, 4f + row * 12f, Mathf.Min(12f, wide - at), 12f, square);
        card.Fade(4f, 4f, wide, Banner, new Color32(0, 0, 0, 0), new Color32(0, 0, 0, 160), false);
        if (head.Person.Exists) card.Figure(head.Person, width / 2f, 4f + Banner, 9f, null, head.Open, head.Realm);
        else if (head.Icon != null) card.Picture(head.Icon, width / 2f - 56f, 4f + (Banner - 112f) / 2f, 112f, 112f);
        if (head.Faction != null)
        {
            card.Picture(ShellArt.Emblem(head.Faction, head.Realm), 14f, 14f, 42f, 42f);
            card.Hit(14f, 14f, 42f, 42f, null, head.Faction.Name);
        }
        float top = Banner + 10f, inner = width - 26f, note = string.IsNullOrEmpty(head.Note) ? 0f : Mathf.Min(inner * 0.5f, Pane.TextWidth(head.Note, 14f) + 4f);
        card.Text(head.Name, 13f, top, inner - note - 6f, 28f, head.NameColor ?? ShellColors.Text, 21f);
        if (note > 0f) card.Text(head.Note, 13f + inner - note, top, note, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        top += 30f;
        if (!string.IsNullOrWhiteSpace(head.Role))
        {
            card.Text(head.Role, 13f, top, inner, 22f, head.RoleColor ?? ShellColors.Gold);
            top += 23f;
        }
        if (!string.IsNullOrWhiteSpace(head.Line))
        {
            card.Text(head.Line, 13f, top, inner, 20f, ShellColors.Muted, 14f);
            top += 21f;
        }
        return (card, top + 3f);
    }

    // 竖写的名字(一字一行)；太长的(西文名)不竖，返回假由页面另想办法
    public static bool Vertical(this Pane pane, string text, float x, float y, Color32 color, float size = 17f, int most = 5)
    {
        if (string.IsNullOrEmpty(text) || text.Length > most) return false;
        for (int i = 0; i < text.Length; i++) pane.Text(text[i].ToString(), x, y + i * (size + 2f), size + 8f, size + 4f, color, size, TextAnchor.MiddleCenter);
        return true;
    }

    // 品级与爵位合成一行
    public static string Standing(PersonView person)
    {
        string rank = ShellPeople.Rank(person), peerage = ShellPeople.Peerage(person);
        return string.IsNullOrEmpty(rank) ? peerage : string.IsNullOrEmpty(peerage) ? rank : rank + " · " + peerage;
    }

    // 一排等宽的钮
    public static void Buttons(this Pane pane, float x, float y, float width, float height, params (string text, UnityAction action, bool quiet, bool enabled, string tip)[] buttons)
    {
        float each = (width - 6f * (buttons.Length - 1)) / buttons.Length;
        for (int i = 0; i < buttons.Length; i++)
        {
            (string text, UnityAction action, bool quiet, bool enabled, string tip) = buttons[i];
            pane.Button(text, x + i * (each + 6f), y, each, height, action, quiet, enabled, tip == null ? null : text, tip);
        }
    }
}
