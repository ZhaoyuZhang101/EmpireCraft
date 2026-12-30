using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 设置·贡献(用户 2026-12-30)：案上一卷青绿山水手卷，只题名字，不写各人做了什么，也不画人像。
// 底图 GameResources/ui/CreditsScroll.png 由 Tasks/ui-mockups/build_credits_hall.py 画出，字在这里写
public partial class ModSettingsWindow
{
    private const string CreditsCategory = "mod_settings_cat_credits";
    // 名字照本人的写法，各种语言一样
    private static readonly string[] Contributors = { "华章", "北极熊", "急了", "batoosai2nd" };
    private static readonly Color32 ScrollInk = new(58, 36, 22, 255);

    private static void DrawCredits(Pane body)
    {
        // 底图按 998 × 676 画，页面大小有出入时一起缩放
        float x = body.W / 998f, y = body.H / 676f;
        Pane scene = body.Sub(0f, 0f, body.W, body.H, "Credits");
        scene.Picture(SpriteTextureLoader.getSprite("ui/CreditsScroll"), 0f, 0f, body.W, body.H, keepAspect: false);
        Pane over = scene.Sub(0f, 0f, body.W, body.H, "Over");
        over.Outline(0f, 0f, body.W, body.H, ShellColors.Trim);

        string title = LM.Get("mod_settings_credits_title");
        // 汉字竖题；别的文字横写，长了折行
        if (!VerticalLayout.Suits(title) || !over.Vertical(title, 103f * x, 285f * y, ScrollInk, 34f, 6))
            over.Text(title, 76f * x, 250f * y, 94f * x, 230f * y, ScrollInk, 20f, TextAnchor.MiddleCenter, true);
        for (int i = 0; i < Contributors.Length; i++)
            over.Text(Contributors[i], (204f + i % 2 * 214f) * x, (262f + i / 2 * 62f) * y, 206f * x, 44f, ScrollInk, 32f, TextAnchor.MiddleCenter);
        string thanks = LM.Get("mod_settings_thanks");
        float wide = 240f * x, room = 214f * y, tall = ShellText.HeightOf(thanks, wide - 14f, 16f);
        // 别的语言长一些，放不下就能滚
        over.Scroll(677f * x, 254f * y + Mathf.Max(0f, (room - tall) / 2f), wide, Mathf.Min(room, tall), tall).Paragraph(0f, 0f, wide - 14f, thanks, ScrollInk, 16f);
    }
}
