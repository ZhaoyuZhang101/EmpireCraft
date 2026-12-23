using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 直接改正统(总览的国势卡，用户 2026-12-23 定)：正统、宪政合法性都是各项来源加出来的，改的那一截单列一项"天意"存着，
// 改完仍随国势涨跌，不锁死。不走来源模型的(军阀时期的临时政府、共和过渡期)直接改事件法统
public static class LegitimacyEdit
{
    public static void AddItem(Empire empire, List<(string key, int value)> items)
    {
        int edit = empire?.data?.mandate_edit ?? 0;
        if (edit != 0) items.Add(("mandate_heaven_will", edit));
    }

    public static void Set(Empire empire, int target)
    {
        if (empire?.data == null || empire.CoreKingdom == null) return;
        target = Math.Max(0, Math.Min(100, target));
        List<(string key, int value)> items = ModernLegitimacy.Applies(empire) ? ModernLegitimacy.Breakdown(empire)
            : MonarchyLegitimacy.Applies(empire) ? MonarchyLegitimacy.Breakdown(empire) : null;
        if (items == null) empire.data.Mandate = target;
        else empire.data.mandate_edit = Offset(items.Sum(item => item.value), empire.data.mandate_edit, target);
        ModernLegitimacy.Invalidate(empire);
        MonarchyLegitimacy.Invalidate(empire);
    }

    // 各项合计(连旧偏移)是 total 时，新偏移取多少才正好是 target
    public static int Offset(int total, int edit, int target) => target - (total - edit);
}
