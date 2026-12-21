using System.Collections.Generic;
using System.Linq;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 神力面板：竖屏时点模组的标签页就推上来，五类、带字的大格子；选好一个神力面板自己落下，顶上留一条写着正在用哪个，× 放下。
// 开关类的神力点了就地变，面板不落。原版那条栏照旧在底下，两边用的是同一批按钮
public static class PowerDrawer
{
    private const int Columns = 4;
    private const float Pad = 8f, Gap = 6f, TabHeight = 56f, CellHeight = 84f, NoteHeight = 50f;

    private static Pane _layer, _strip;
    private static Sheet _sheet;
    private static string _category;
    private static PowerButton _told, _using;

    public static bool Shown => _layer?.Rect != null && _sheet != null && !_sheet.Closing;

    public static void Toggle()
    {
        if (Shown) _sheet.Fold();
        else Open();
    }

    public static void Open()
    {
        if (!TallLayout.On || ScrollWindow.isWindowActive()) return;
        Close();
        NationPlate.Close();
        _category = PowerCategories.Current ?? MainTab.DrawerCategories.First();
        _layer = TallCanvas.Map("PowerDrawer");
        float floor = TallLayout.H - TallLayout.Top;
        _sheet = Sheet.Open(_layer, new[] { Mathf.Round(TallLayout.H * 0.6f), Mathf.Round(floor - 70f) }, 0f, Draw, Close);
    }

    public static void Close()
    {
        if (_layer?.Rect != null) Object.Destroy(_layer.Object);
        _layer = null;
        _sheet = null;
        _told = null;
    }

    public static void Tick()
    {
        if (_layer != null && ScrollWindow.isWindowActive()) Close();
        PowerButton selected = ScrollWindow.isWindowActive() ? null : PowerButtonSelector.instance?.selectedButton;
        if (selected != null && !MainTab.Owns(selected)) selected = null;
        if (selected == _using && (selected == null) == (_strip?.Rect == null)) return;
        _using = selected;
        DrawStrip();
        if (Shown) _sheet.Redraw();
    }

    // ───────── 顶上「正在用」 ─────────
    private static void DrawStrip()
    {
        if (_strip?.Rect != null) Object.Destroy(_strip.Object);
        _strip = null;
        if (_using == null) return;
        (string title, string body) = MainTab.TipOf(_using);
        _strip = TallCanvas.Map("PowerStrip");
        const float height = 48f, shut = 40f;
        Pane card = _strip.Sub(Pad, TallLayout.Top + Pad, TallLayout.W - 2f * Pad, height, "Strip").Style(ShellStyle.CellOn);
        card.Paint.raycastTarget = true;
        card.Picture(_using.icon.sprite, 8f, 8f, 32f, 32f);
        float name = Mathf.Min(Pane.TextWidth(title) + 2f, card.W * 0.5f), left = 48f + name + 10f;
        card.Text(title, 48f, 0f, name, height, ShellColors.Gold);
        card.Text(FirstLine(body), left, 0f, card.W - left - shut - 12f, height, ShellColors.Muted, 14f);
        card.Hit(0f, 0f, card.W - shut - 8f, height, null, title, body);
        Pane close = card.Sub(card.W - shut - 4f, 4f, shut, shut, "Shut").Style(ShellStyle.Slot);
        close.Text("×", 0f, 0f, shut, shut, ShellColors.Hex(0xE8D9AE), 24f, TextAnchor.MiddleCenter);
        close.Hit(0f, 0f, shut, shut, () => PowerButtonSelector.instance.unselectAll());
    }

    private static string FirstLine(string text) => string.IsNullOrEmpty(text) ? "" : text.Split('\n')[0];

    // ───────── 面板里 ─────────
    private static void Draw(Pane body)
    {
        string[] categories = MainTab.DrawerCategories.ToArray();
        float width = (body.W - 2f * Pad - 4f * (categories.Length - 1)) / categories.Length;
        for (int i = 0; i < categories.Length; i++)
        {
            string id = categories[i];
            bool on = id == _category;
            Pane tab = body.Sub(Pad + i * (width + 4f), 2f, width, TabHeight, "Category").Style(on ? ShellStyle.CellOn : ShellStyle.Chip);
            tab.Picture(PowerCategories.SwitchOf(id)?.icon.sprite, (width - 28f) / 2f, 5f, 28f, 28f);
            tab.Text(LM.Get(id + "_short"), 2f, 34f, width - 4f, 18f, on ? ShellColors.TabOn : ShellColors.Tab, 14f, TextAnchor.MiddleCenter);
            tab.Hit(0f, 0f, width, TabHeight, () =>
            {
                _category = id;
                _told = null;
                _sheet.Redraw();
            }, LM.Get(id), LM.Get(id + "_description"));
        }

        float top = TabHeight + 10f, low = body.H - TallLayout.Bottom - Pad - NoteHeight;
        List<PowerButton> buttons = MainTab.ButtonsOf(_category).ToList();
        int rows = (buttons.Count + Columns - 1) / Columns;
        Pane list = body.Scroll(Pad, top, body.W - 2f * Pad, low - top - Pad, rows * (CellHeight + Gap) - Gap, "power_drawer_" + _category);
        float cell = (list.W - Gap * (Columns - 1)) / Columns;
        for (int i = 0; i < buttons.Count; i++)
        {
            PowerButton button = buttons[i];
            (string title, string about) = MainTab.TipOf(button);
            bool on = On(button);
            Pane box = list.Cell(i % Columns * (cell + Gap), i / Columns * (CellHeight + Gap), cell, CellHeight, on);
            box.Picture(button.icon.sprite, (cell - 36f) / 2f, 7f, 36f, 36f);
            box.Text(title, 3f, 46f, cell - 6f, 34f, on ? ShellColors.Gold : ShellColors.Text, 13f, TextAnchor.MiddleCenter, true);
            box.Hit(0f, 0f, cell, CellHeight, () => Press(button), title, about);
        }

        // 底下一条：刚点的(没点过就是正用着的)那个说什么
        PowerButton shown = _told != null ? _told : _using;
        Pane note = body.Sub(Pad, low, body.W - 2f * Pad, NoteHeight, "About").Style(shown != null ? ShellStyle.CellOn : ShellStyle.Cell);
        if (shown == null)
        {
            note.Text(LM.Get("power_drawer_hint"), 12f, 0f, note.W - 24f, NoteHeight, ShellColors.Muted, 14f);
            return;
        }
        (string name, string text) = MainTab.TipOf(shown);
        note.Picture(shown.icon.sprite, 8f, 9f, 32f, 32f);
        note.Text(string.IsNullOrEmpty(text) ? name : FirstLine(text), 48f, 4f, note.W - 56f, NoteHeight - 8f, ShellColors.Text, 14f, TextAnchor.MiddleLeft, true);
        note.Hit(0f, 0f, note.W, NoteHeight, null, name, text);
    }

    // 亮着：开关开着，或正拿在手里
    private static bool On(PowerButton button)
    {
        if (PowerButtonSelector.instance?.selectedButton == button) return true;
        GodPower power = AssetManager.powers.get(button.name);
        return button.type == PowerButtonType.Special && !string.IsNullOrEmpty(power?.toggle_name) && power.option_asset?.isActive() == true;
    }

    private static void Press(PowerButton button)
    {
        _told = button;
        // 原版按钮头一回摆出来时才认自己的神力：先把底栏换到这一类
        PowerCategories.Select(_category);
        MainTab.Press(button);
        Tooltip.hideTooltipNow();
        if (ScrollWindow.isWindowActive() || FullScreen.IsOpen) Close();
        else if (PowerButtonSelector.instance.selectedButton == button) _sheet.Fold();
        else _sheet.Redraw();
    }
}
