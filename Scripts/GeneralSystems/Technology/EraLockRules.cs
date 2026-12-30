using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 时代锁定的纯规则(见 TechnologySystem.EraLock)
public static class EraLockRules
{
    // 锁在工业时代以前：近代的东西不再新有
    public static bool BlocksModern(int tier, int industrial) => tier > 0 && tier < industrial;

    // 读档：以前开着世界法则「禁止近代化」的，换成锁在工业时代的前一个时代；另有更早的锁定照旧
    public static int FromSave(int tier, bool premodern, int industrial)
    {
        tier = Math.Max(0, tier);
        if (!premodern) return tier;
        int before = Math.Max(1, industrial - 1);
        return tier == 0 ? before : Math.Min(tier, before);
    }

    // 超出锁定的科技还能不能用：本文化研究过的照旧能用，没研究过的不能，不管科技树开没开。
    // pending：科技树开着、这个文化还没按现有的东西补齐科技，先不拦
    public static bool LockedOut(int tier, int techTier, bool known, bool pending) => tier > 0 && techTier > tier && !known && !pending;
}
