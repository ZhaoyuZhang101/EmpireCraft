using HarmonyLib;
using NeoModLoader.api;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 入夜时地图图层(国家等色块)不变透明：
//   · 原版黑暗纪元(夜、绝望、月之纪元)把色块图层的不透明度乘到 0.6(ZoneCalculator._night_multiplier)，
//     这里每帧开算前复位为 1，图层保持白天的不透明度；
//   · 夜色、月色、暗雨三层纪元暗化遮罩原本铺在所有图层之上(MapOverlay 排序层)，色块被压暗、发虚；
//     改到地形之上、色块之下(MapLayer 排序层序号 1：地形 WorldBox 是 0，色块图层是 2)，地形照样入夜，色块不受影响。
//     建筑、树木的夜色由原版夜间材质(LibraryMaterials.updateNight)着色，不靠这层遮罩；雨、雪、灰等天气遮罩不动。
//   · 设置里的「夜晚效果」关着(默认)时整个不入夜：地形、建筑、海面不变暗，不点灯，三层暗化遮罩不显示；
//     只管画面，黑暗纪元对作物、作息、特质的影响照原版。
public class NightMapLayerPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    private static readonly string[] DarknessOverlays = { "night", "moon", "rain_darkness" };
    private const int OverlayOrder = 1;
    private static WorldAgeEffects _sorted;

    // 设置里的「夜晚效果」
    public static bool Shown { get; set; }

    public void Initialize()
    {
        var harmony = new Harmony(nameof(NightMapLayerPatch));
        harmony.Patch(AccessTools.Method(typeof(ZoneCalculator), nameof(ZoneCalculator.updateAnimationsAndSelections)),
            prefix: new HarmonyMethod(typeof(NightMapLayerPatch), nameof(BeforeZoneAnimations)));
        harmony.Patch(AccessTools.Method(typeof(WorldAgeEffects), nameof(WorldAgeEffects.update)),
            postfix: new HarmonyMethod(typeof(NightMapLayerPatch), nameof(AfterAgeEffects)));
#if !EC_SERVER
        harmony.Patch(AccessTools.Method(typeof(WorldAgeManager), nameof(WorldAgeManager.updateEffects)),
            postfix: new HarmonyMethod(typeof(NightMapLayerPatch), nameof(AfterNight)));
#endif
    }

    private static void BeforeZoneAnimations(ZoneCalculator __instance) => __instance._night_multiplier = 1f;

#if !EC_SERVER
    // 夜色有多深，地形、建筑、灯火、海面都照这个数画；归零就是白天
    private static void AfterNight(WorldAgeManager __instance)
    {
        if (!Shown) __instance._night_multiplier = 0f;
    }
#endif

    private static void AfterAgeEffects(WorldAgeEffects __instance)
    {
        Sort(__instance);
        if (Shown || __instance?.dict_effects == null) return;
        // 原版每帧照纪元重新打开，这里接着关上；再打开开关时从零慢慢暗下来
        foreach (string id in DarknessOverlays)
        {
            if (!__instance.dict_effects.TryGetValue(id, out SpriteRenderer renderer) || renderer == null || !renderer.enabled) continue;
            renderer.enabled = false;
            Color color = renderer.color;
            color.a = 0f;
            renderer.color = color;
        }
    }

    // 遮罩是场景里常驻的对象，排一次就够(换场景、重建了再排)
    private static void Sort(WorldAgeEffects __instance)
    {
        if (_sorted == __instance || __instance?.dict_effects == null) return;
        string layer = World.world?.GetComponent<SpriteRenderer>()?.sortingLayerName;
        if (string.IsNullOrEmpty(layer)) layer = "MapLayer";
        foreach (string id in DarknessOverlays)
        {
            if (!__instance.dict_effects.TryGetValue(id, out SpriteRenderer renderer) || renderer == null) continue;
            renderer.sortingLayerName = layer;
            renderer.sortingOrder = OverlayOrder;
        }
        _sorted = __instance;
    }
}
