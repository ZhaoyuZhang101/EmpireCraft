#if !EC_SERVER
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GamePatches;

// 稳定帧率开着、镜头在动时帧率放到每秒 60 帧：每帧的世界步长跟着折短，拖地图时世界不会忽然变快(见 StableFrameRate.ElapsedScale)
public class StableFrameRatePatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize() =>
        new Harmony(nameof(StableFrameRatePatch)).Patch(AccessTools.Method(typeof(MapBox), nameof(MapBox.calculateCurElapsed)),
            postfix: new HarmonyMethod(typeof(StableFrameRatePatch), nameof(AfterElapsed)));

    public static void AfterElapsed(ref float __result) => __result *= StableFrameRate.ElapsedScale;
}
#endif
