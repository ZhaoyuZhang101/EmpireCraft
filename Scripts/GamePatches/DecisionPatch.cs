using EmpireCraft.Scripts.GeneralSystems.Decisions;
using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GamePatches;

// 模组决议(谋划)由 DecisionSystem 按人记、按月推进，原版的谋划对象只当牌子(发起人有实体时挂一块显示用)：
//   · 立项(newPlot 之后)：旧代码直接立的牌子收进 DecisionSystem(DecisionSystem 自己挂的牌子不收，见 OnPlotCreated)；
//   · 原版人物 AI 推进谋划(updateProgressTarget、updateProgress)：模组决议的一概跳过，进度由 DecisionSystem 每月写上去；
//     照样记"有人在推进"，免得原版当作被遗忘取消掉。原版自己的谋划(开战、结盟、创教……)不受影响。
public class DecisionPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        var harmony = new Harmony(nameof(DecisionPatch));
        harmony.Patch(AccessTools.Method(typeof(PlotManager), nameof(PlotManager.newPlot)),
            postfix: new HarmonyMethod(typeof(DecisionPatch), nameof(AfterNewPlot)));
        harmony.Patch(AccessTools.Method(typeof(Plot), nameof(Plot.updateProgressTarget)),
            prefix: new HarmonyMethod(typeof(DecisionPatch), nameof(BeforeProgressTarget)) { priority = Priority.First });
        var progress = AccessTools.Method(typeof(Plot), "updateProgress");
        if (progress != null)
            harmony.Patch(progress, prefix: new HarmonyMethod(typeof(DecisionPatch), nameof(BeforeProgress)) { priority = Priority.First });
    }

    private static void AfterNewPlot(Plot __result, Actor pAuthor, PlotAsset pAsset) => DecisionSystem.OnPlotCreated(__result, pAuthor, pAsset);

    private static bool BeforeProgressTarget(Plot __instance, ref bool __result)
    {
        if (!DecisionSystem.Manages(__instance?.getAsset())) return true;
        // 托管牌子的推进时刻一直留 0：原版遗忘检查只看不为 0 的，牌子去留由 DecisionSystem 定(见 DecisionSystem.Show)
        __instance.last_update_progress = 0d;
        __result = false;
        return false;
    }

    private static bool BeforeProgress(Plot __instance) => !DecisionSystem.Manages(__instance?.getAsset());
}
