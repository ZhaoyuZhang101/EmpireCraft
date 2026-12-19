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
            prefix: new HarmonyMethod(typeof(KingdomOverviewPatch), nameof(BeforeSelectAndInspect)));
    }

    private static bool BeforeSelectAndInspect(MetaTypeAsset __instance, NanoObject pNewNanoObject, bool pFromNameplate)
    {
        if (pFromNameplate && pNewNanoObject is City city && World.world?.getCachedMapMetaAsset()?.map_mode == MetaTypeExtension.Gentry)
            return !EmpireCraft.Scripts.Layer.GentryMap.Open(city);
        // 邦交图层的铭牌：换视角或打开这一家(见 RelationMap.ClickPlate)
        if (pFromNameplate && pNewNanoObject is Kingdom plate && EmpireCraft.Scripts.Layer.RelationMap.Active)
            return !EmpireCraft.Scripts.Layer.RelationMap.ClickPlate(plate);
        // AI 势力图层的铭牌：点别的 AI 执政之国换着看，点所看之国打开执政页(见 AiRealmMap.Click)
        if (pFromNameplate && pNewNanoObject is Kingdom realm && EmpireCraft.Scripts.Layer.AiRealmMap.Active)
            return !EmpireCraft.Scripts.Layer.AiRealmMap.ClickPlate(realm);
        if (!pFromNameplate || __instance.map_mode != MetaType.Kingdom || pNewNanoObject is not Kingdom kingdom) return true;
        if (World.world?.getCachedMapMetaAsset()?.map_mode != MetaTypeExtension.Empire) return true;
        if (!EmpireCraftMetaTypeLibrary.ShowsAsKingdom(kingdom)) return true;
        KingdomOverviewWindow.Open(kingdom);
        return false;
    }
}
