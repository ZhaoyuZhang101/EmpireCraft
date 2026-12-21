using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.UI.Windows;
using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GamePatches;

// 帝国图层上点国家铭牌：不属于帝国、也没被帝国覆盖的国家打开国情窗口(同点它的地块，见 EmpireCraftMetaTypeLibrary.inspectEmpire)，
// 世家图层上点城上的牌子打开那一家；别处的王国链接也都改到国情窗口(见 KingdomWindowRedirectPatch)
public class KingdomOverviewPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        var harmony = new Harmony(nameof(KingdomOverviewPatch));
        harmony.Patch(AccessTools.Method(typeof(MetaTypeAsset), nameof(MetaTypeAsset.selectAndInspect)),
            prefix: new HarmonyMethod(typeof(KingdomOverviewPatch), nameof(BeforeSelectAndInspect)),
            postfix: new HarmonyMethod(typeof(KingdomOverviewPatch), nameof(AfterSelectAndInspect)));
    }

    // 竖屏：王国图层上点一国，原版照旧选中它，另推出国牌；再点一次原版开窗口(见 NationPlate)
    private static void AfterSelectAndInspect(MetaTypeAsset __instance, NanoObject pNewNanoObject, bool pFromNameplate, bool pCheckNameplate, bool pClearAction)
    {
#if !EC_SERVER
        if (pClearAction || !TapsMap(pFromNameplate, pCheckNameplate) || __instance.map_mode != MetaType.Kingdom || pNewNanoObject is not Kingdom kingdom) return;
        if (World.world?.getCachedMapMetaAsset()?.map_mode != MetaType.Kingdom || __instance.get_selected() != pNewNanoObject ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return;
        EmpireCraft.Scripts.UI.Shell.NationPlate.Take(kingdom);
#endif
    }

#if !EC_SERVER
    // 点在铭牌上，或点在地块上而手指下没有铭牌(原版同一条件)
    private static bool TapsMap(bool fromNameplate, bool checkNameplate) =>
        fromNameplate || checkNameplate && World.world?.nameplate_manager?.isOverNameplate() != true;
#endif

    private static bool BeforeSelectAndInspect(MetaTypeAsset __instance, NanoObject pNewNanoObject, bool pFromNameplate, bool pCheckNameplate, bool pClearAction)
    {
        if (pFromNameplate && pNewNanoObject is City city && World.world?.getCachedMapMetaAsset()?.map_mode == MetaTypeExtension.Gentry)
            return !EmpireCraft.Scripts.Layer.GentryMap.Open(city);
        // 阶级图层的铭牌：打开这一国的民情页(见 ClassMap.Open)
        if (pFromNameplate && pNewNanoObject is City seat && World.world?.getCachedMapMetaAsset()?.map_mode == MetaTypeExtension.Class)
            return !EmpireCraft.Scripts.Layer.ClassMap.Open(seat.kingdom);
        // 邦交图层的铭牌：换视角或打开这一家(见 RelationMap.ClickPlate)
        if (pFromNameplate && pNewNanoObject is Kingdom plate && EmpireCraft.Scripts.Layer.RelationMap.Active)
            return !EmpireCraft.Scripts.Layer.RelationMap.ClickPlate(plate);
        // AI 势力图层的铭牌：点别的 AI 执政之国换着看，点所看之国打开执政页(见 AiRealmMap.Click)
        if (pFromNameplate && pNewNanoObject is Kingdom realm && EmpireCraft.Scripts.Layer.AiRealmMap.Active)
            return !EmpireCraft.Scripts.Layer.AiRealmMap.ClickPlate(realm);
#if !EC_SERVER
        // 竖屏：帝国的铭牌先出国牌
        if (pFromNameplate && __instance.map_mode == MetaTypeExtension.Empire && pNewNanoObject is EmpireCraft.Scripts.Layer.Empire empire &&
            EmpireCraft.Scripts.UI.Shell.NationPlate.Take(empire)) return false;
        // 竖屏：还选着的那一国、国牌已经收起，再点先把牌推出来(牌正开着才开窗口)
        if (!pClearAction && TapsMap(pFromNameplate, pCheckNameplate) && __instance.map_mode == MetaType.Kingdom && pNewNanoObject is Kingdom again &&
            World.world?.getCachedMapMetaAsset()?.map_mode == MetaType.Kingdom && __instance.get_selected() == pNewNanoObject &&
            !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(again) && EmpireCraft.Scripts.UI.Shell.NationPlate.Take(again)) return false;
#endif
        if (!pFromNameplate || __instance.map_mode != MetaType.Kingdom || pNewNanoObject is not Kingdom kingdom) return true;
        if (World.world?.getCachedMapMetaAsset()?.map_mode != MetaTypeExtension.Empire) return true;
        if (!EmpireCraftMetaTypeLibrary.ShowsAsKingdom(kingdom)) return true;
#if !EC_SERVER
        if (EmpireCraft.Scripts.UI.Shell.NationPlate.Take(kingdom)) return false;
#endif
        KingdomOverviewWindow.Open(kingdom);
        return false;
    }
}
