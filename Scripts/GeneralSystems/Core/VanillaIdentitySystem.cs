using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Compatibility;

namespace EmpireCraft.Scripts.GeneralSystems;

// 模组不需要反复派生原版语言与亚种；现有存档对象不合并、不删除。
// 保留每物种第一门语言(原版宗教创建依赖它)，后来的单位直接复用。
// 关掉的原版谋划(谋划资产的判定与结果在载入时换成空的，读档时正在办的直接取消，见 ApplyPlotPolicy、PlotAssetPatch、VanillaIdentityPatch)：
//   · 语言分化、氏族飞升：模组不需要反复派生语言与亚种；
//   · 写书、新文化、文化分裂、宗教分裂、新语言、新宗教、各项宗教仪式：全靠君主城主实体的 AI 推进，君主城主改纯数据后会停，
//     所有模式一律关掉，改由 KingdomIdentityEvents 按国家年结触发(用户 2026-12-02)；古战模组的人照原版走
//     (它的国家不进年结，同模组别处"古战模组的国家照原版")
public static class VanillaIdentitySystem
{
    // 关掉不补的(所有人)
    private static readonly HashSet<string> DroppedPlots = new(StringComparer.Ordinal) { "language_divergence", "clan_ascension" };
    // 改由年结触发的(古战模组的人除外)
    private static readonly HashSet<string> ReplacedPlots = BuildReplaced();

    private static HashSet<string> BuildReplaced()
    {
        var replaced = new HashSet<string>(StringComparer.Ordinal)
        {
            "new_book", "new_culture", "culture_divide", "religion_schism", "new_language", "new_religion"
        };
        replaced.UnionWith(KingdomIdentityEvents.Rites);
        return replaced;
    }

    // 这项原版谋划对这人关着(actor 为空时只看谋划)
    public static bool BlocksPlot(string id, Actor actor = null) =>
        id != null && (DroppedPlots.Contains(id) || ReplacedPlots.Contains(id) && !Ancient(actor));

    private static bool Ancient(Actor actor) => actor != null && AncientWarfareCompatibility.Owns(actor);

    public static bool TryReuseLanguage(Actor actor)
    {
        if (actor?.asset?.civ != true || actor.hasLanguage() ||
            actor.subspecies?.has_advanced_communication != true) return false;
        Language language = ReusableLanguage(actor.asset.id);
        if (language == null) return false;
        actor.joinLanguage(language);
        return true;
    }

    // 本物种已有的(最早的)一门语言，没有为 null
    public static Language ReusableLanguage(string speciesId)
    {
        if (string.IsNullOrEmpty(speciesId) || World.world?.languages == null) return null;
        foreach (Language language in World.world.languages)
        {
            if (language?.data == null || language.isRekt() ||
                !string.Equals(language.species_id, speciesId, StringComparison.Ordinal)) continue;
            return language;
        }
        return null;
    }

    public static void ApplyPlotPolicy(PlotAsset plot)
    {
        if (plot == null) return;
        if (DroppedPlots.Contains(plot.id))
        {
            plot.check_is_possible = _ => false;
            plot.check_should_continue = _ => false;
            plot.check_can_be_forced = _ => false;
            plot.try_to_start_advanced = (_, _, _) => false;
            plot.action = _ => false;
            plot.post_action = null;
            return;
        }
        if (!ReplacedPlots.Contains(plot.id)) return;
        // 改由年结触发的：只有古战模组的人还照原版走，别人一律办不成
        PlotCheckerDelegate possible = plot.check_is_possible, proceed = plot.check_should_continue, forced = plot.check_can_be_forced;
        plot.check_is_possible = actor => Ancient(actor) && possible?.Invoke(actor) == true;
        plot.check_should_continue = actor => Ancient(actor) && proceed?.Invoke(actor) == true;
        plot.check_can_be_forced = actor => Ancient(actor) && forced?.Invoke(actor) == true;
        PlotTryToStart start = plot.try_to_start_advanced;
        if (start != null) plot.try_to_start_advanced = (actor, asset, force) => Ancient(actor) && start(actor, asset, force);
        PlotAction action = plot.action;
        // 新语言：多支同时起步时，后完成的也复用先完成的语言，不再额外创建
        if (plot.id == "new_language")
        {
            PlotAction create = action;
            action = actor => actor?.hasLanguage() == true || TryReuseLanguage(actor) || create?.Invoke(actor) == true;
        }
        plot.action = actor => Ancient(actor) && action?.Invoke(actor) == true;
        PlotAction post = plot.post_action;
        if (post != null) plot.post_action = actor => Ancient(actor) && post(actor);
    }
}
