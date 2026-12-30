using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 时代锁定(世界法则窗口、科技窗口和终端管理员都能调；用户 2026-11-13 "管理员可以锁定时代, 比如锁定在古典, 那么最多只能到律令制科技只能发展到火绳枪, 没发立宪")：
// 挑一个科技时代。问答定——
//   · 按科技的十一个时代逐个选；锁了就不再研究这个时代以后的科技(正在研的停在那里)；
//     制度跟着科技走：要锁定时代以后科技的制度不再新行；
//   · 立宪、政党、理念、废君主这类近代的东西要锁在工业时代或以上才有新的(锁在火药时代：火绳枪研得出，立宪立不了，
//     律令制这类古代政体照常)；
//   · 已经超过的只冻住、不倒退：研成的科技、已行的制度、宪政与政党都留着，照旧能用；
//   · 跟着存档走(SaveData.era_lock_tier)；0 是不锁。上帝模式直接研成、直接立宪不受它限；
//   · 世界法则「禁止近代化」已并进来(用户 2026-12-31)：开过它的旧档换成锁在工业时代的前一个时代；
//     科技树关着也管用，没研究过的枪械、载具、工厂造不出来(其他模组的也算)
public static partial class TechnologySystem
{
    private static int _eraLock;

    public static int EraLockTier => _eraLock;
    public static bool EraLocked => _eraLock > 0;

    public static void SetEraLock(int tier) => _eraLock = Math.Max(0, Math.Min(MaxEraTier, tier));

    // 读档：premodern 是存档里旧的「禁止近代化」开着没有
    public static void ImportEraLock(int tier, bool premodern) => _eraLock = EraLockRules.FromSave(tier, premodern, premodern ? IndustrialTier : 0);

    public static int MaxEraTier => Config.eras.Count == 0 ? 0 : Config.eras.Max(era => era.tier);

    // 近代从哪个时代起：工业化那一档(配置里没有就按第 7 档)
    public static int IndustrialTier => TryGetTech("industrialization", out TechNodeConfig tech) ? tech.tier : 7;

    // 锁在工业时代以前：近代制度、立宪、废君、开党禁都不再新有
    public static bool EraLockBlocksModern => _eraLock > 0 && EraLockRules.BlocksModern(_eraLock, IndustrialTier);

    public static bool BeyondEraLock(TechNodeConfig tech) => _eraLock > 0 && tech != null && tech.tier > _eraLock;

    // 超出锁定、本文化又没研究过的：不能造、不能用。没有模组文化的(野外、原版文化)一律算没研究过
    public static bool LockedOut(string culture, string techId)
    {
        if (_eraLock <= 0 || !TryGetTech(techId, out TechNodeConfig tech) || tech.tier <= _eraLock) return false;
        bool valid = CultureService.IsValidCulture(culture);
        return EraLockRules.LockedOut(_eraLock, tech.tier, valid && HasTech(culture, techId), valid && IsEnabled && !IsActiveFor(culture));
    }

    // 这项制度时代锁定下不能新行：要锁定时代以后的科技，或锁在工业时代以前而它是近代制度
    public static bool InstitutionBeyondEraLock(InstitutionNodeConfig node) =>
        _eraLock > 0 && node != null &&
        (EraLockBlocksModern && IsModernInstitution(node) ||
         node.requires_techs != null && node.requires_techs.Any(id => TryGetTech(id, out TechNodeConfig tech) && tech.tier > _eraLock));

    // 某一档时代的名字(0 = 原始)
    public static string EraNameOfTier(int tier)
    {
        TechEraConfig era = Config.eras.Where(e => e.tier <= tier).OrderByDescending(e => e.tier).FirstOrDefault();
        return era == null ? LM.Get("tech_era_primitive") : LM.Get(era.key);
    }

    // 可锁的各档(从低到高)
    public static List<(int tier, string name)> EraChoices() =>
        Config.eras.OrderBy(era => era.tier).Select(era => (era.tier, LM.Get(era.key))).ToList();

    // 眼下最先进的文化到了哪个时代(调锁定时看锁不锁得住)
    public static int TopEraTier()
    {
        int top = 0;
        foreach (string culture in CultureService.GetActiveCultureKeys())
            top = Math.Max(top, GetEraTier(culture));
        return top;
    }
}
