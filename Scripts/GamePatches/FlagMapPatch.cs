#if !EC_SERVER
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 国旗图层(见 SmoothBorders.Flags)铺着时色块图层整体不透明：
// 原版每帧把色块图层的不透明度设成随缩放变的值(拉近最多 0.78，ZoneCalculator.getMapOpacity)，各格自己涂满了底下的地形还是透得出来；
// 这里在它设完之后顶到 1。
// 纯净地图的别的图层拉近了也至少留 PureLeast：原版越近越透，底下山、草、沙一格一个颜色透上来，国色斑斑驳驳
public class FlagMapPatch : GamePatch
{
    private const float PureLeast = 0.88f;
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(FlagMapPatch)).Patch(
            AccessTools.Method(typeof(ZoneCalculator), nameof(ZoneCalculator.updateAnimationsAndSelections)),
            postfix: new HarmonyMethod(typeof(FlagMapPatch), nameof(AfterZoneAnimations)));
    }

    private static void AfterZoneAnimations(ZoneCalculator __instance)
    {
        if (__instance?.sprRnd == null) return;
        float least = SmoothBorders.FlagFillVisible ? 1f : PureMapMode.Enabled ? PureLeast : 0f;
        Color color = __instance.sprRnd.color;
        if (color.a >= least) return;
        color.a = least;
        __instance.sprRnd.color = color;
    }
}
#endif
