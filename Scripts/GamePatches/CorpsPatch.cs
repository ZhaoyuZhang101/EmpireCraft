using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GamePatches;

// 军团模式(见 CorpsSystem)：
//   · 原版计兵数(City.countWarriors，Kingdom.countTotalWarriors 由它汇总)把驻在本城的军团折算进去，
//     战争 AI、投降、叛乱等按兵数判断的规则照常可用；
//   · 城市易手只由战线结算(FrontSystem)决定：实体单位走进城不再累积原版攻城点数；
//   · 鼠标悬停在兵牌或交战标记上时，原版地图提示(单位、城市、王国)让路，只显示兵牌详情；
//     这时点一下(原版"点一下查看"的同一时机与判定：没拿神力或拿着查看类神力、不是拖地图)打开军事页，不再选中脚下的单位或地块；
//   · 同一处也接纯净地图上点城市选中(见 CityPick)。
public class CorpsPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        var harmony = new Harmony(nameof(CorpsPatch));
        harmony.Patch(AccessTools.Method(typeof(City), nameof(City.countWarriors)),
            postfix: new HarmonyMethod(typeof(CorpsPatch), nameof(AfterCountWarriors)));
        harmony.Patch(AccessTools.Method(typeof(City), "updateConquest"),
            prefix: new HarmonyMethod(typeof(CorpsPatch), nameof(BeforeConquest)));
        harmony.Patch(AccessTools.Method(typeof(CursorTooltipHelper), nameof(CursorTooltipHelper.update)),
            prefix: new HarmonyMethod(typeof(CorpsPatch), nameof(BeforeCursorTooltip)));
        harmony.Patch(AccessTools.Method(typeof(PlayerControl), "checkClickTouchInspectSelect"),
            prefix: new HarmonyMethod(typeof(CorpsPatch), nameof(BeforeInspectClick)));
    }

    // 判定照抄原版 checkClickTouchInspectSelect 的前半段：任何一条不满足就交还原版(原版也会就此返回)
    private static bool BeforeInspectClick(PlayerControl __instance, ref bool __result)
    {
        // AI 执政的徽记、兵牌优先；没指着兵牌时，纯净地图上点城市是选中(见 CityPick)
        bool corps = UI.Components.CorpsMapRenderer.Hovering;
        bool badge = BadgeWants();
        if (!corps && !badge && !PickWants() || !__instance.canInspectWithMainTouch()) return true;
        if (!DebugConfig.isOn(DebugOption.InspectObjectsOnClick) || MoveCamera.camera_drag_activated ||
            __instance._over_ui_timeout > 0f || __instance.already_used_zoom || __instance.already_used_camera_drag ||
            __instance.isActionHappening() || __instance.inspect_timer_click > 0.15f || MoveCamera.inSpectatorMode() ||
            World.world.getCurSessionTime() - __instance._last_time_touched_ui < 0.2 ||
            Toolbox.DistVec2Float(__instance._origin_touch, __instance._current_touch) >= 20f)
            return true;
        if (!(badge ? BadgeClick() : corps ? UI.Components.CorpsMapRenderer.TryClick() : PickClick())) return true;
        __result = true;
        return false;
    }

#if EC_SERVER
    private static bool PickWants() => false;
    private static bool PickClick() => false;
    private static bool BadgeWants() => false;
    private static bool BadgeClick() => false;
#else
    private static bool PickWants() => UI.Components.CityPick.Wants();
    private static bool PickClick() => UI.Components.CityPick.TryClick();
    // AI 执政的徽记(见 AiRulerBadge)
    private static bool BadgeWants() => UI.Components.AiRulerBadge.Hovering || UI.Components.AiRulerMap.Hovering || UI.Components.CityMarkers.Hovering || UI.Components.NomadCampMarkers.Hovering;
    private static bool BadgeClick() => UI.Components.AiRulerBadge.TryClick() || UI.Components.AiRulerMap.TryClick() || UI.Components.NomadCampMarkers.TryClick();
#endif

    private static bool BeforeCursorTooltip() =>
        !UI.Components.CorpsMapRenderer.Hovering && !UI.Components.EmperorMarkerRenderer.Hovering && !BadgeWants();

    private static void AfterCountWarriors(City __instance, ref int __result)
    {
        if (!CorpsSystem.Enabled) return;
        __result += CorpsSystem.EquivalentAt(__instance);
    }

    private static bool BeforeConquest(City __instance, Actor pActor)
    {
        if (!CorpsSystem.Enabled) return true;
        return Compatibility.AncientWarfareCompatibility.OwnsObject(__instance) ||
               Compatibility.AncientWarfareCompatibility.OwnsObject(pActor);
    }
}
