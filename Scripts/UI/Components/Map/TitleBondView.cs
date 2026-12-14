using System;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Components;

// 法理亲疏的三档与同系排位怎么画：法理图层(TitleAffinityOverlay)、法理窗口的亲疏页、法理台共用，图标、颜色、说法只在这里定
public static class TitleBondView
{
    // 亲的在前
    public static readonly TitleBond[] All = { TitleBond.Kin, TitleBond.Province, TitleBond.Apart };

    public static string Icon(TitleBond bond) => bond == TitleBond.Kin ? "flag" : bond == TitleBond.Province ? "governance" : "broken_chain";

    public static Color32 Tint(TitleBond bond) =>
        ShellColors.Hex(bond == TitleBond.Kin ? 0xF29E38 : bond == TitleBond.Province ? 0x70B296 : 0x80847A);

    private static string Key(TitleBond bond) => bond == TitleBond.Kin ? "kin" : bond == TitleBond.Province ? "province" : "apart";

    public static string Label(TitleBond bond) => LM.Get("title_bond_" + Key(bond));

    public static string Score(TitleAffinitySystem.Parts parts) => LM.Get("title_affinity_short") + " " + Number(parts.total);

    public static string Detail(TitleAffinitySystem.Parts parts) => string.Format(LM.Get("title_affinity_parts"), Number(parts.geography),
        Number(parts.culture), Number(parts.core), Number(parts.history));

    public static string Detail(TitleImportanceSystem.Parts parts) => LM.Get("title_importance") + " " + Number(parts.total) + "\n" +
        string.Format(LM.Get("title_importance_parts"), Number(parts.size), Number(parts.seat), Number(parts.centre), Number(parts.prestige));

    private static string Number(float value) => value.ToString("0");

    // 三格图标：亮着的是现在这档，点哪格就固定成哪档，固定着的再点一次恢复自动。
    // 不接壤的拼不进一个省，「可同省」那格点不了。tap 由各处给：全屏界面的说明写状态栏，窗口里是悬停框
    public static void Choice(Pane pane, float x, float y, float width, float height, TitleAffinitySystem.Parts parts, Action<float?> pin,
        Action<Pane, UnityAction, string, string> tap)
    {
        TitleBond now = TitleAffinitySystem.Bond(parts);
        for (int i = 0; i < All.Length; i++)
        {
            TitleBond bond = All[i];
            bool on = bond == now, open = bond != TitleBond.Province || parts.adjacent;
            Pane cell = pane.Sub(x + i * (width + 4f), y, width, height, "Bond");
            cell.Fill(0f, 0f, width, height, on ? Tint(bond) : ShellColors.Blank);
            cell.Fill(2f, 2f, width - 4f, height - 4f, on ? ShellColors.Shade(Tint(bond), 0.2f) : ShellColors.Cell);
            cell.Icon(Icon(bond), (width - 28f) / 2f, (height - 28f) / 2f).color = new Color(1f, 1f, 1f, on ? 1f : open ? 0.45f : 0.15f);
            bool release = on && parts.pinned;
            if (open)
                tap(cell, () => pin(release ? null : TitleAffinitySystem.PinOf(bond)), LM.Get(release ? "title_affinity_restore" : "title_bond_set_" + Key(bond)),
                    release ? null : LM.Get("title_bond_note_" + Key(bond)));
        }
    }

    public const float LegendHeight = 40f;

    // 图例：三档的颜色、图标、名字；返回那块
    public static Pane Legend(Transform parent, float x, float y)
    {
        float[] widths = All.Select(bond => 56f + Pane.TextWidth(Label(bond), 15f)).ToArray();
        Pane box = Pane.Create(parent, x, y, widths.Sum() + 10f, LegendHeight, "BondLegend").Style(ShellStyle.Cell);
        float at = 12f;
        for (int i = 0; i < All.Length; i++)
        {
            box.Fill(at, 12f, 6f, 16f, Tint(All[i]));
            box.Icon(Icon(All[i]), at + 9f, 6f);
            box.Text(Label(All[i]), at + 39f, 0f, widths[i] - 40f, LegendHeight, null, 15f);
            at += widths[i];
        }
        return box;
    }
}
