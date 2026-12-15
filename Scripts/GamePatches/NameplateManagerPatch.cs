using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GamePatches;

public class NameplateManagerPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(UpdateOverlappingPosition)).Patch(
            AccessTools.Method(typeof(NameplateManager), nameof(NameplateManager.updateOverlappingPosition)),
            prefix: new HarmonyMethod(GetType(), nameof(UpdateOverlappingPosition))
        );
#if !EC_SERVER
        // 原版拖图、缩放时在一帧开头挪镜头，顺手把铭牌整套算一遍(拖动带惯性时两遍)，同一帧末尾又照常算，
        // 前面算的全被盖掉(见 MapBox.Update、MoveCamera.cameraToBounds)。挪镜头途中的跳过，只留帧末那一遍
        var update = AccessTools.DeclaredMethod(typeof(NameplateManager), "update");
        var camera = AccessTools.DeclaredMethod(typeof(MoveCamera), "update");
        if (update == null || camera == null) return;
        var harmony = new Harmony(nameof(SkipWhileMoving));
        harmony.Patch(camera, prefix: new HarmonyMethod(GetType(), nameof(BeforeCamera)),
            finalizer: new HarmonyMethod(GetType(), nameof(AfterCamera)));
        harmony.Patch(update, prefix: new HarmonyMethod(GetType(), nameof(SkipWhileMoving)));
#endif
    }

#if !EC_SERVER
    private static bool _movingCamera;

    public static void BeforeCamera() => _movingCamera = true;

    public static void AfterCamera() => _movingCamera = false;

    public static bool SkipWhileMoving() => !_movingCamera;
#endif

    public static bool UpdateOverlappingPosition(NameplateManager __instance)
    {
        return !ModClass.PERFORMANCE_SKIP_NAMEPLATE_OVERLAP;
    }
}
