using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 帝国设置(照参考稿 Tasks/ui-mockups/full/e08.png 的排法)：左边旗与地图色，右边国号前缀、纪年与谥号
public class EmpireSettingWindow : ShellWindow<EmpireSettingWindow>, IShellRealm
{
    // 国号前缀：自动、不加之外的方位词与"大"，还可以自己写
    private static readonly string[] Prefixes = { "Eastern", "Western", "Southern", "Northern", "Former", "Later", "great" };
    private static readonly string[] Palette =
    {
        "#8D3526", "#A0603A", "#B08A3E", "#8A8A4A", "#5B6B3A", "#4C7A55", "#3F7A70", "#4A7F86", "#3F5A86", "#5D5F86",
        "#6D4A7C", "#7C4658", "#C8BFA4", "#8D9690", "#4D5243", "#1D1F19", "#C8503A", "#E08A4A", "#E8BC55", "#7DB86A"
    };

    private static Empire Selected => EmpireCraftMetaTypeLibrary.selected_empire;

    public Kingdom ShellRealm => Selected?.CoreKingdom;

    private UnityAction Then(Action action) => () =>
    {
        if (Selected?.data == null) return;
        action();
        Refresh();
    };

    // 输入框的回车、失焦事件里不能当场拆掉它：放到下一帧重画
    private void Later()
    {
        if (gameObject.activeInHierarchy) StartCoroutine(NextFrame());
    }

    private IEnumerator NextFrame()
    {
        yield return null;
        Refresh();
    }

    protected override void DrawRail()
    {
        Empire empire = Selected;
        Kingdom core = empire?.CoreKingdom;
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Flag = KingdomFlagSystem.FlagPicture(core), Nation = ShellArt.Nation(core), Name = empire?.data?.name ?? "",
            Line = LM.Get("empire_setting"), Foot = empire?.data == null ? null : new List<(Sprite, string, UnityAction, string)>
            {
                (ShellArt.Icon("palace"), LM.Get("EmpireWindow Title"), () => EmpireWindow.Open(empire), null)
            }
        }, null, Array.Empty<RailNavItem>());
    }

    protected override void DrawPage(Pane page)
    {
        Empire empire = Selected;
        if (empire?.data == null || empire.isRekt())
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get("empire_setting"), "keys").Empty("keys", LM.Get("nation_wiki_gone"));
            return;
        }
        const float side = 440f, gap = 8f, calendar = 170f;
        float width = page.W - side - gap;
        DrawLook(page.Card(0f, 0f, width, page.H, LM.Get("empire_setting_look"), "banners", null, true), empire);
        DrawPrefix(page.Card(width + gap, 0f, side, page.H - calendar - gap, LM.Get("empire_setting_prefix"), "calligraphy"), empire);
        DrawCalendar(page.Card(width + gap, page.H - calendar, side, calendar, LM.Get("empire_setting_calendar"), "calendar"), empire);
    }

    // ───────── 外观 ─────────
    private void DrawLook(Pane card, Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        const float colors = 190f, button = 40f;
        float room = card.H - colors - button - 16f, flag = Mathf.Min(card.W - 60f, (room - 80f) * 120f / 86f), tall = flag * 86f / 120f;
        card.Fill(0f, 0f, card.W, room, ShellColors.Trough);
        card.Flag(core, (card.W - flag) / 2f, 14f, flag);
        Sprite badge = KingdomFlagSystem.BadgePicture(core);
        float row = 14f + tall + 8f;
        card.Picture(KingdomFlagSystem.FlagPicture(core), card.W / 2f - 120f, row, 70f, 50f);
        card.Picture(badge, card.W / 2f - 25f, row, 50f, 50f);
        card.Picture(badge, card.W / 2f + 60f, row + 11f, 28f, 28f);
        // 颜色与旗帜借原版"自定义王国"窗口编辑核心王国，见 EmpireColorPatch
        card.Button(LM.Get("empire_change_color"), 0f, room + 8f, card.W, button, () => EmpireColorPatch.Open(empire));

        // 自定义地图色(#RRGGBB，留空恢复原版颜色，见 CustomColorSystem)
        float top = card.H - colors;
        string hex = CustomColorSystem.Hex(empire);
        card.Fill(0f, top, card.W, 2f, ShellColors.Rule);
        card.Icon("title", 0f, top + 8f);
        card.Text(LM.Get("empire_setting_map_color"), 34f, top + 8f, 160f, 28f);
        card.Hit(0f, top + 8f, 190f, 28f, null, LM.Get("empire_setting_map_color"), LM.Get("custom_color_label"));
        InputField input = null;
        input = card.Input(card.W - 250f, top + 7f, 130f, 30f, hex, "#RRGGBB", text =>
        {
            if ((text ?? "").Trim() == hex) return;
            if (CustomColorSystem.Set(Selected, text)) Later();
            else input.SetTextWithoutNotify(CustomColorSystem.Hex(Selected));
        }, 7);
        card.Button(LM.Get("empire_setting_reset"), card.W - 112f, top + 7f, 112f, 30f, Then(() => CustomColorSystem.Set(Selected, "")), true, !string.IsNullOrEmpty(hex));
        const int columns = 10;
        const float gap = 6f;
        float width = (card.W - (columns - 1) * gap) / columns, height = (colors - 48f - gap) / 2f;
        for (int i = 0; i < Palette.Length; i++)
        {
            string color = Palette[i];
            bool on = string.Equals(color, hex, StringComparison.OrdinalIgnoreCase);
            float x = i % columns * (width + gap), y = top + 48f + i / columns * (height + gap);
            ColorUtility.TryParseHtmlString(color, out Color tone);
            card.Fill(x, y, width, height, tone);
            card.Outline(x, y, width, height, on ? ShellColors.Gold : ShellColors.Edge, on ? 4f : 2f);
            card.Hit(x, y, width, height, Then(() => CustomColorSystem.Set(Selected, color)), color);
        }
    }

    // ───────── 国号前缀 ─────────
    // 东汉、西汉、北魏、后唐之类：自动跟随迁都、复国，或手选、自己写
    private void DrawPrefix(Pane card, Empire empire)
    {
        EmpireData data = empire.data;
        string choice = data.prefix_choice ?? "";
        bool custom = data.prefix_manual && choice.Length > 0 && !Prefixes.Contains(choice);
        card.Hit(0f, -40f, card.W, 34f, null, LM.Get("empire_setting_prefix"), LM.Get("empire_prefix_label"));
        var cells = new List<(string text, bool on, UnityAction pick)>
        {
            (LM.Get("empire_prefix_auto"), !data.prefix_manual, Then(() => Choose(false, ""))),
            (LM.Get("empire_prefix_none"), data.prefix_manual && choice.Length == 0, Then(() => Choose(true, "")))
        };
        cells.AddRange(Prefixes.Select(key => (LM.Get(key), data.prefix_manual && choice == key, Then(() => Choose(true, key)))));
        const float gap = 6f, foot = 46f;
        float width = (card.W - 2f * gap) / 3f, height = (card.H - foot - 2f * gap) / 3f;
        for (int i = 0; i < cells.Count; i++)
        {
            (string text, bool on, UnityAction pick) = cells[i];
            Pane cell = card.Cell(i % 3 * (width + gap), i / 3 * (height + gap), width, height, on);
            cell.Text(text, 4f, 0f, width - 8f, height, on ? ShellColors.Gold : ShellColors.Text, Pane.TextWidth(text, 34f) > width - 16f ? 20f : 34f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, height, pick);
        }
        float top = card.H - foot + 12f;
        card.Icon("brush", 0f, top + 2f);
        card.Text(LM.Get("empire_setting_prefix_own"), 34f, top, 130f, 32f, custom ? ShellColors.Gold : ShellColors.Text);
        card.Input(170f, top, card.W - 170f, 32f, custom ? choice : "", LM.Get("empire_setting_prefix_hint"), text =>
        {
            string value = (text ?? "").Trim();
            // 空着离开不算改
            if (value.Length == 0 && !custom || custom && value == choice) return;
            Choose(true, value);
            Later();
        }, 4);
    }

    private static void Choose(bool manual, string key)
    {
        if (Selected?.data == null) return;
        Selected.data.prefix_manual = manual;
        Selected.data.prefix_choice = key;
    }

    // ───────── 纪年、谥号 ─────────
    // 君主制切年号，共和国切公元或共和纪年；长谥号关着显示"国号某帝"，打开后有庙号的先帝显示明式长谥(共和国没有谥号，不列)
    private void DrawCalendar(Pane card, Empire empire)
    {
        bool republic = RepublicSystem.IsRepublic(empire);
        bool on = republic ? RepublicSystem.GetCalendarMode(empire) == RepublicSystem.CommonEraCalendar : empire.data.has_year_name;
        Row(card, 0f, "calendar", LM.Get(!republic ? "open_year_name" : on ? "republic_common_era_label" : "republic_era_label"), on, ToggleYearName);
        if (!republic) Row(card, 58f, "temple", LM.Get("open_long_posthumous"), empire.data.show_long_posthumous, ToggleLongName);
    }

    private void Row(Pane card, float y, string icon, string label, bool on, Action flip)
    {
        Pane row = card.Cell(0f, y, card.W, 52f);
        row.Icon(icon, 12f, 12f);
        row.Text(label, 50f, 0f, card.W - 116f, 52f);
        row.Hit(0f, 0f, card.W, 52f, Then(flip));
        row.Toggle(card.W - 58f, 15f, on, Then(flip));
    }

    private static void ToggleYearName()
    {
        Empire empire = Selected;
        if (RepublicSystem.IsRepublic(empire))
        {
            RepublicSystem.SetCalendarMode(empire, RepublicSystem.GetCalendarMode(empire) == RepublicSystem.CommonEraCalendar
                ? RepublicSystem.RepublicEraCalendar : RepublicSystem.CommonEraCalendar);
            return;
        }
        empire.data.has_year_name = !empire.data.has_year_name;
        empire.data.year_name_off_by_player = !empire.data.has_year_name;
        empire.data.year_name_on_by_player = empire.data.has_year_name;
        // 打开时还没有年号的当场起一个
        if (empire.data.has_year_name && string.IsNullOrEmpty(empire.data.year_name) && empire.HasEmperorPerson()) empire.ChangeYearName();
    }

    private static void ToggleLongName()
    {
        Empire empire = Selected;
        empire.data.show_long_posthumous = !empire.data.show_long_posthumous;
        if (empire.data.show_long_posthumous) PosthumousNameGenerator.EnsureLong(empire);
    }
}
