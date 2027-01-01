using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战争赔款(和约)：由开战目标结算决定谁赔给谁(见 WarGoalSystem.Settle)——
//   立即赔付国库现款的四分之一，另按月经常收入的两成分 36 个月支付(挂在败方 KingdomExtraData.war_reparations)。
//   付不起的月份顺延(不滚息、不另记违约)，付了一部分的下个月只补差额；收款方灭亡或双方再度开战(撕毁和约)时终止。
//   输了几场仗、几份和约叠在一起：每月合计最多付月经常收入的 MaxIncomeShare，超出的那几份这个月顺延，不至于赔到国库见底。
public static class WarReparationsSystem
{
    private const double ImmediateShare = 0.25d;
    private const double MonthlyIncomeShare = 0.2d;
    private const int Months = 36;
    private const double MaxIncomeShare = 0.3d;
    private static double _lastScan = -1d;

    // 赔得出来：两边国库都开着，败方有现款或经常收入
    public static bool CanPay(Kingdom loser, Kingdom victor) =>
        loser?.data != null && !loser.isRekt() && victor?.data != null && !victor.isRekt() && loser != victor &&
        TreasurySystem.Enabled(loser) && TreasurySystem.Enabled(victor) &&
        ((long)(Math.Max(0L, loser.GetTreasuryBalance()) * ImmediateShare) > 0L || Monthly(loser) > 0L);

    // 败方(loser)向胜方(victor)赔款
    public static void Impose(Kingdom loser, Kingdom victor) => Impose(loser, victor, ImmediateShare, true);

    // 议和台上的赔款档(见 PeaceTermRules.IndemnityTiers)：当场付国库的 immediateShare，installments 另按月分付三年
    public static void Impose(Kingdom loser, Kingdom victor, double immediateShare, bool installments)
    {
        try
        {
            if (loser?.data == null || loser.isRekt() || victor?.data == null || victor.isRekt() || loser == victor) return;
            if (!TreasurySystem.Enabled(loser) || !TreasurySystem.Enabled(victor)) return;
            // 立即赔付：败方国库现款的几成(默认四分之一)
            long immediate = (long)(Math.Max(0L, loser.GetTreasuryBalance()) * immediateShare);
            MoveMoney(loser, victor, immediate);
            if (!installments)
            {
                FiscalDiagnostics.Count("战争赔款");
                TranslateHelper.LogEventMessage(string.Format(LM.Get("war_reparations_signed_once"),
                    loser.GetKingdomName(), victor.GetKingdomName(), MoneyDisplay.Format(immediate)), victor);
                return;
            }
            // 月付：败方月经常收入的两成，36 个月
            long monthly = Monthly(loser);
            var reparations = loser.GetOrCreate().war_reparations ??= new List<WarReparation>();
            reparations.Add(new WarReparation
            {
                creditor_kingdom_id = victor.id, monthly = monthly, months_left = Months
            });
            FiscalDiagnostics.Count("战争赔款");
            TranslateHelper.LogEventMessage(string.Format(LM.Get("war_reparations_signed"),
                loser.GetKingdomName(), victor.GetKingdomName(), MoneyDisplay.Format(immediate),
                MoneyDisplay.Format(monthly), Months), victor);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][赔款] 和约结算失败: {exception.Message}");
        }
    }

    // 每月一次(挂 CityPatch 的世界扫描轮转)
    public static void TryMonthlyScan()
    {
        if (World.world?.kingdoms == null || ModClass.IS_CLEAR) return;
        ResourceTributeSystem.TryMonthlyScan();
        AudiencePacts.TryMonthlyScan();
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getMonthsSince(_lastScan) < 1) return;
        _lastScan = now;
        foreach (Kingdom debtor in World.world.kingdoms)
        {
            List<WarReparation> reparations = debtor?.data == null ? null : debtor.GetOrCreate().war_reparations;
            if (reparations == null || reparations.Count == 0 || debtor.isRekt()) continue;
            try
            {
                Service(debtor, reparations);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][赔款] {debtor.name} 支付失败: {exception.Message}");
            }
        }
    }

    private static void Service(Kingdom debtor, List<WarReparation> reparations)
    {
        long room = Math.Max(1L, (long)(StateDebtSystem.AnnualStableIncome(debtor) / 12d * MaxIncomeShare));
        // 先签的先付(列表按签约先后排)
        for (int i = 0; i < reparations.Count; i++)
        {
            WarReparation item = reparations[i];
            Kingdom creditor = World.world.kingdoms.get(item.creditor_kingdom_id);
            // 收款方灭亡或双方再度开战：和约作废
            if (item.months_left <= 0 || creditor == null || creditor.isRekt() ||
                debtor.isInWarWith(creditor))
            {
                reparations.RemoveAt(i--);
                continue;
            }
            // 上个月只付了一部分的，先把差额补上
            long due = Math.Min(item.owing >= 0L ? item.owing : item.monthly, room);
            long paid = Math.Min(due, Math.Max(0L, debtor.GetTreasuryBalance()));
            room -= paid;
            if (paid > 0L) MoveMoney(debtor, creditor, paid);
            // 这个月该付的(额度内)付足了才消一期(超出额度的部分免了)；付不起、额度被先签的用完了就顺延
            if (due > 0L && paid >= due)
            {
                item.months_left--;
                item.owing = -1L;
            }
            else if (paid > 0L) item.owing = due - paid;
            if (item.months_left <= 0) reparations.RemoveAt(i--);
        }
    }

    public static (long monthly, int monthsLeft) Owed(Kingdom debtor)
    {
        long monthly = 0L;
        int months = 0;
        List<WarReparation> reparations = debtor?.data == null ? null : debtor.GetOrCreate().war_reparations;
        if (reparations != null)
            foreach (WarReparation item in reparations)
            {
                monthly += item.monthly;
                months = Math.Max(months, item.months_left);
            }
        return (monthly, months);
    }

    private static long Monthly(Kingdom loser) =>
        Math.Max(1L, (long)(StateDebtSystem.AnnualStableIncome(loser) / 12d * MonthlyIncomeShare));

    // 三年分付合计多少(议和台给赔款折价用)
    public static long InstallmentTotal(Kingdom loser) =>
        loser?.data == null || loser.isRekt() ? 0L : Monthly(loser) * Months;

    private static void MoveMoney(Kingdom from, Kingdom to, long amount)
    {
        while (amount > 0L)
        {
            int chunk = (int)Math.Min(int.MaxValue, amount);
            from.SubMoney(chunk, TreasuryCategory.Reparations);
            to.AddMoney(chunk, TreasuryCategory.Reparations);
            amount -= chunk;
        }
    }
}
