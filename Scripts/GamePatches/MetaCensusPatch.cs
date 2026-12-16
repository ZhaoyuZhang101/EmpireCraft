#if !EC_SERVER
using System;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GamePatches;

// 原版点名的口子。每遍模拟开头：把新来的人并进名单 → 销毁上一遍没了的国、城 → 按名单数各亚种、文化、语言还剩几人 → 没人的删掉。
// 销毁亡国时模组会当场造人(朝廷易主、立新君)，这时名单已经并过、新来的人不在里头：他的亚种数出来是 0，当场被删。
// 以后一点到他所在的城就是空引用，每遍都断在同一处，世界停住、画面照动(12-17 日本幕府换家)
public class MetaCensusPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        var harmony = new Harmony("EmpireCraft.MetaCensus");
        try
        {
            harmony.Patch(AccessTools.Method(typeof(ActorManager), nameof(ActorManager.prepareForMetaChecks)),
                prefix: new HarmonyMethod(typeof(MetaCensusPatch), nameof(BeforeRoll)));
            harmony.Patch(AccessTools.Method(typeof(MapBox), nameof(MapBox.checkDirtyUnits)),
                finalizer: new HarmonyMethod(typeof(MetaCensusPatch), nameof(AfterCount)));
            foreach (Type type in new[] { typeof(Culture), typeof(Religion), typeof(Language), typeof(Subspecies) })
                harmony.Patch(AccessTools.DeclaredMethod(AccessTools.Method(type, "isReadyForRemoval").DeclaringType, "isReadyForRemoval"),
                    postfix: new HarmonyMethod(typeof(MetaCensusPatch), nameof(AfterReadyForRemoval)));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 原版点名补丁未生效: {exception.Message}");
        }
    }

    // 点名之前再并一回：销毁时造的人也算数。没有新来的、走掉的就什么都不做
    public static void BeforeRoll(ActorManager __instance) => __instance.checkContainer();

    // 点过名之后又有人进出、还没重点的：手上的人数不作数，这一遍先不删，下一遍点完再说
    public static void AfterReadyForRemoval(object __instance, ref bool __result)
    {
        if (__result && __instance switch
            {
                Culture one => one.isDirtyUnits(), Religion one => one.isDirtyUnits(),
                Language one => one.isDirtyUnits(), Subspecies one => one.isDirtyUnits(), _ => false
            }) __result = false;
    }

    // 兜底：点名时还是撞上记着已删亚种的人。只在出错时查一遍全部单位，换成同种族还在的亚种(没有就另起一支)，
    // 再把断掉的那半截点完——点到一半就往下走，清空了名单还没数的会被当成没人删掉
    public static Exception AfterCount(MapBox __instance, Exception __exception)
    {
        if (__exception == null) return null;
        int mended = 0;
        foreach (Actor actor in __instance.units.getSimpleList())
        {
            if (actor?.data == null || !actor.isAlive() || actor.asset == null || actor.subspecies == null ||
                actor.subspecies.data != null && !actor.subspecies.isRekt()) continue;
            actor.subspecies = null;
            __instance.units.checkNewSpecies(actor.asset, actor.current_tile, actor, out _, true);
            mended++;
        }
        // 不是这个缘故就照旧报出来
        if (mended == 0) return __exception;
        LogService.LogWarning($"[EmpireCraft][点名] {mended} 人的亚种已经没了，换成还在的");
        __instance.checkDirtyUnits();
        return null;
    }
}
#endif
