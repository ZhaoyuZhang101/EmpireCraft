#if !EC_SERVER
using System.Linq;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// AI 势力图层上国名的样子(参考稿 ai_clean01)：本国乳白、先打淡红、提防黄、不犯米白，别国暗灰、撞上别的名字就让。
// 有来往的小国地盘装不下字，也保证看得清(见 TerritoryLabelStyle.least_pixels)
public static class AiRealmNames
{
    private static readonly TerritoryLabelStyle[] Styles = Enumerable.Range(0, AiRealmMap.Kinds.Length).Select(kind => new TerritoryLabelStyle
    {
        text_color = InkOf(kind),
        outline_color = new Color32(18, 14, 9, (byte)(kind == AiRealmMap.Other ? 150 : 235)),
        size_multiplier = kind == AiRealmMap.Other ? 0.6f : 0.9f,
        min_font_size = kind == AiRealmMap.Other ? 8 : 3,
        max_font_size = kind == AiRealmMap.Self ? 160 : kind == AiRealmMap.Other ? 30 : 64,
        least_pixels = kind == AiRealmMap.Other ? 0f : kind == AiRealmMap.Self ? 22f : 15f,
        arc_curvature = 0.05f,
        yields = kind == AiRealmMap.Other,
        rich_text = true
    }).ToArray();

    private static Color InkOf(int kind) => kind switch
    {
        AiRealmMap.Self => new Color32(255, 243, 200, 255),
        AiRealmMap.Vassal => new Color32(236, 222, 184, 240),
        AiRealmMap.Tribute => new Color32(214, 204, 176, 230),
        AiRealmMap.Ally => new Color32(176, 226, 184, 245),
        AiRealmMap.First => new Color32(255, 176, 152, 255),
        AiRealmMap.Guard => new Color32(255, 206, 112, 255),
        AiRealmMap.Spare => new Color32(226, 217, 192, 240),
        _ => new Color32(150, 155, 138, 150)
    };

    public static TerritoryLabelStyle StyleOf(int kind) => Styles[kind];
}
#endif
