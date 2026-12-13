using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 外壳窗口里还用 Unity Text 写的字也换成像素字：贴图换成字形包的，网格自己排。
// 输入框除外——光标与选区按 Unity 自己的排版算位置
[HarmonyPatch(typeof(Text), "OnPopulateMesh")]
public static class ShellTextPatch
{
    private static readonly AccessTools.FieldRef<Text, FontData> DataOf = AccessTools.FieldRefAccess<Text, FontData>("m_FontData");

    [HarmonyPrefix]
    public static bool Prefix(Text __instance, VertexHelper toFill)
    {
        if (ShellFrame.Open <= 0 || PixelFont.Font?.Font == null) return true;
        Font pixel = PixelFont.Font.Font;
        if (__instance.font != pixel)
        {
            if (__instance.GetComponentInParent<ShellFrame>() == null || __instance.GetComponentInParent<InputField>() != null) return true;
            // 正在重画途中，不能走 font 的设置器(它会再登记一次重画)：先按旧字体注销，换完再登记
            FontUpdateTracker.UntrackText(__instance);
            DataOf(__instance).font = pixel;
            FontUpdateTracker.TrackText(__instance);
            __instance.canvasRenderer.SetTexture(__instance.mainTexture);
        }
        toFill.Clear();
        Rect rect = __instance.rectTransform.rect;
        bool wrap = __instance.horizontalOverflow == HorizontalWrapMode.Wrap;
        float size = __instance.fontSize;
        if (__instance.resizeTextForBestFit)
        {
            size = __instance.resizeTextMaxSize;
            float floor = Mathf.Max(5f, __instance.resizeTextMinSize);
            while (size > floor && (wrap ? PixelLabel.HeightOf(__instance.text, size, rect.width) > rect.height
                       : PixelFont.Measure(__instance.text, size) > rect.width)) size -= 1f;
        }
        PixelLabel.Draw(toFill, __instance.text, size, rect, __instance.alignment, wrap, false, __instance.color);
        return false;
    }
}
