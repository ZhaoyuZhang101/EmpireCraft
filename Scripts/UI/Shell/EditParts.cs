using System;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 直接改数、当场办事用的小件：只有图标的按钮、数字旁的笔、加减输入框
public static class EditParts
{
    // 补满的记号：往上的箭头，画出来的(字库里不一定有)
    public const string Up = "^";

    // 只有图标的按钮：名目、效果都在悬停里。mark 右下角的小字(Up 画箭头)；red 当场见效的大事；lit 正开着的
    public static void IconButton(this Pane pane, string icon, float x, float y, float width, float height, UnityAction action, string title, string body = null,
        string mark = null, bool enabled = true, bool red = false, bool lit = false)
    {
        Pane button = pane.Sub(x, y, width, height, "IconButton")
            .Style(!enabled ? ShellStyle.ButtonOff : lit ? ShellStyle.CellOn : red ? ShellStyle.Button : ShellStyle.ButtonQuiet);
        float size = Mathf.Min(28f, height - 4f);
        button.Icon(icon, (width - size) / 2f, (height - size) / 2f, size, !enabled);
        Color32 tone = enabled ? ShellColors.Green : ShellColors.Locked;
        if (mark == Up)
        {
            float middle = width - 11f, top = height - 17f;
            button.Fill(middle - 1f, top, 2f, 12f, tone);
            button.Fill(middle - 3f, top + 2f, 6f, 2f, tone);
            button.Fill(middle - 5f, top + 4f, 10f, 2f, tone);
        }
        else if (!string.IsNullOrEmpty(mark))
        {
            float wide = Pane.TextWidth(mark, 14f) + 2f;
            button.Text(mark, width - wide - 4f, height - 19f, wide, 18f, tone, 14f, TextAnchor.MiddleRight);
        }
        button.Hit(0f, 0f, width, height, enabled ? action : null, title, body);
    }

    // 数字旁的笔：点这一片，就地换成输入框；填的数认单位(见 AmountInput)，填得不对的不动
    public static void NumberPen(this Pane pane, float x, float y, float width, float height, string current, Action<double> commit, string title, string body = null)
    {
        const float pen = 20f;
        pane.Icon("brush", x + width - pen, y + (height - pen) / 2f, pen);
        UnityAction edit = pane.NameEditor(null, current, typed =>
        {
            if (AmountInput.TryParse(typed, out double value)) commit(value);
            else WorldTip.showNow(LM.Get("amount_invalid"), false, "top", 3f);
        }, x, y - 1f, width, height + 2f);
        pane.Hit(x, y, width, height, edit, title, body);
    }

    // 「− 输入框 ＋」，返回占的宽。commit 之后可以当场整页重画
    public static float NumberField(this Pane pane, float x, float y, float width, string shown, UnityAction less, UnityAction more, Action<double> commit)
    {
        pane.Square(x, y + 4f, "−", less);
        InputField field = null;
        bool ended = false;
        field = pane.Input(x + 34f, y, width - 68f, 34f, shown, null, typed =>
        {
            // 回车收起时失焦会再报一回；没改的不动
            if (ended || typed?.Trim() == shown || !AmountInput.TryParse(typed, out double value)) return;
            ended = true;
            if (field.gameObject.activeInHierarchy) field.Later(() => commit(value));
            else commit(value);
        });
        pane.Square(x + width - 26f, y + 4f, "+", more);
        return width;
    }

    public static string Signed(double percent) => (percent >= 0d ? "+" : "") + percent.ToString("0") + "%";
}
