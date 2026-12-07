using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 国旗：原版旗帜(铭牌、提示框、各窗口里的 KingdomBanner)按国家颜色给底、纹两层染色；有国旗的国家换成国旗的圆形徽章(见 KingdomFlagSystem)。
// 城旗(CityBanner)、军旗(ArmyBanner)底纹两层也是本国原版旗，一并换成本国圆徽(用户 2026-11-30"原版的旗帜全部去除""除非是原始部落")；
// 城旗下面的城/都城小标照旧
public class KingdomFlagPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(KingdomFlagPatch)).Patch(
            AccessTools.Method(typeof(KingdomBanner), "setupBanner"),
            postfix: new HarmonyMethod(GetType(), nameof(AfterSetup)));
        new Harmony(nameof(KingdomFlagPatch)).Patch(
            AccessTools.Method(typeof(CityBanner), "setupBanner"),
            postfix: new HarmonyMethod(GetType(), nameof(AfterCitySetup)));
        new Harmony(nameof(KingdomFlagPatch)).Patch(
            AccessTools.Method(typeof(ArmyBanner), "setupBanner"),
            postfix: new HarmonyMethod(GetType(), nameof(AfterArmySetup)));
    }

    public static void AfterSetup(KingdomBanner __instance)
    {
        if (__instance == null) return;
        KingdomFlagSystem.Dress(__instance.part_background, __instance.part_icon, KingdomFlagSystem.RecentBadge(__instance.meta_object));
    }

    public static void AfterCitySetup(CityBanner __instance)
    {
        if (__instance == null) return;
        KingdomFlagSystem.Dress(__instance.part_background, __instance.part_icon, KingdomFlagSystem.RecentBadge(__instance.meta_object?.kingdom));
    }

    public static void AfterArmySetup(ArmyBanner __instance)
    {
        if (__instance?.meta_object == null) return;
        KingdomFlagSystem.Dress(__instance.part_background, __instance.part_icon, KingdomFlagSystem.RecentBadge(__instance.meta_object.getKingdom()));
    }
}
