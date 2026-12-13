using System.Collections.Generic;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 近代各页(国情、近代外交)共用的小件：带图标的钮、场景里的环牌、描边的小旗、一国的大像卡
public static class ModernParts
{
    // 带图标的钮；why 是办不了的缘由(语言键)，不为空就按不动，悬停写明
    public static void Deed(this Pane pane, float x, float y, float width, float height, string icon, string text, string tip, string why, UnityAction action,
        bool quiet = true)
    {
        string body = why == null ? tip ?? "" : string.IsNullOrEmpty(tip) ? LM.Get(why) : tip + "\n" + LM.Get(why).ColorString("#D98C8C");
        Pane button = pane.Sub(x, y, width, height, "Deed").Style(why != null ? ShellStyle.ButtonOff : quiet ? ShellStyle.ButtonQuiet : ShellStyle.Button);
        float wide = Mathf.Min(width - 42f, Pane.TextWidth(text, 15f) + 4f), from = (width - wide - 29f) / 2f;
        button.Icon(icon, from, (height - 26f) / 2f, 26f, why != null);
        button.Text(text, from + 29f, 0f, wide, height, why != null ? ShellColors.Locked : ShellColors.Cream, 15f);
        button.Hit(0f, 0f, width, height, why == null ? action : null, text, body);
    }

    // 场景里的一块环牌：环里一个图标，右边两行字；x 是正中
    public static void RingPlate(this Pane stage, float x, float y, string icon, string name, string value, float share, Color32 color, bool on, UnityAction action,
        string tip = null)
    {
        float width = Mathf.Max(Pane.TextWidth(name), Pane.TextWidth(value, 14f)) + 70f, left = Mathf.Clamp(x - width / 2f, 6f, stage.W - width - 6f);
        Pane plate = stage.Sub(left, y, width, 50f, "Plate");
        plate.Fill(0f, 0f, width, 50f, on ? ShellColors.RingOn : ShellColors.Edge);
        plate.Fill(2f, 2f, width - 4f, 46f, on ? ShellColors.Hex(0x2A2516) : ShellColors.Hex(0x161813));
        float side = plate.Ring(4f, 3f, 19, share, null, color, 1f);
        plate.Icon(icon, 4f + side / 2f - 12f, 3f + side / 2f - 12f, 24f);
        plate.Text(name, 56f, 4f, width - 60f, 22f, on ? ShellColors.Gold : ShellColors.Text);
        plate.Text(value, 56f, 26f, width - 60f, 20f, color, 14f);
        plate.Hit(0f, 0f, width, 50f, action, name, tip ?? value);
    }

    // 描边的小旗；返回占的高
    public static float Ensign(this Pane pane, Kingdom realm, float x, float y, float width, Color32 edge, UnityAction action, string title, string note = null)
    {
        float height = width * 86f / 120f;
        Pane holder = pane.Sub(x, y, width + 4f, height + 4f, "Ensign");
        holder.Fill(0f, 0f, width + 4f, height + 4f, edge);
        holder.Flag(realm, 2f, 2f, width);
        holder.Hit(0f, 0f, width + 4f, height + 4f, action, title, note);
        return height + 4f;
    }

    // 一国的大像卡：国色方格底上一面大旗，下面国名与一个数；返回正文那一块
    public static Pane NationHero(this Pane page, float x, float y, float width, float height, Kingdom realm, string name, string value, Color32 valueColor, UnityAction open,
        float banner = 148f)
    {
        Pane card = page.Sub(x, y, width, height, "Nation").Style(ShellStyle.CardOn);
        Color32 ground = ShellArt.Nation(realm), square = ShellColors.Shade(ground, 0.88f);
        float wide = width - 8f;
        card.Fill(4f, 4f, wide, banner, ground);
        for (int row = 0; row * 12f < banner; row++)
            for (float at = row % 2 * 12f; at < wide; at += 24f) card.Fill(4f + at, 4f + row * 12f, Mathf.Min(12f, wide - at), Mathf.Min(12f, banner - row * 12f), square);
        float flag = Mathf.Min(164f, (banner - 24f) * 120f / 86f);
        card.Ensign(realm, width / 2f - flag / 2f - 2f, 4f + (banner - flag * 86f / 120f - 4f) / 2f, flag, ShellColors.Edge, open, name);
        float note = Mathf.Min(width * 0.4f, Pane.TextWidth(value) + 4f);
        card.Text(name, 16f, banner + 10f, width - note - 38f, 30f, ShellColors.Gold, 21f);
        card.Text(value, width - 16f - note, banner + 10f, note, 30f, valueColor, 16f, TextAnchor.MiddleRight);
        return card.Sub(14f, banner + 48f, width - 28f, height - banner - 60f, "Body");
    }
}
