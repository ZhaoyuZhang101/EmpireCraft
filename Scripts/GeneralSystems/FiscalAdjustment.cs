using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 度支按国库调税(群友 2026-12-01 "调整赋税应该适当的跟国库资金挂钩""国库资金常年入不敷出，税率 5% 看着太奇怪了")：
// 以前基础税率只靠朝议的「提高赋税」「降低赋税」两条诉求改，存档里几乎从没办成过，国库亏空也没人加赋。
// 现在每年年结看一回中央的账(见 ConstitutionalEconomySystem.Update)：
//   · 加赋：近一年(账上满 12 个月)经常收支亏空，库银又不到半年开支 → 基础税率加一档(5%)，至多加到 AutoCeiling；
//   · 减赋：经常收支有余，库银够两年开支，苛政又在 60 以上 → 减一档，至少留 Empire.MinimumTaxRate；
//   · 照旧走 Empire.AddTaxRate/SubTaxRate：加税扣正统、减税添正统；议会掌征税权而不同意的不动(CanChangeTax)。
// 朝议的两条诉求照常能提，这里只是每年兜底的一档。
public static class FiscalAdjustment
{
    public const float Step = 0.05f;
    // 自动加赋到此为止(基础税率；实征还要加政体税级)，再往上只能靠朝议或神力
    public const float AutoCeiling = 0.4f;
    public const int MinMonths = 12;
    public const float RaiseReserveMonths = 6f, CutReserveMonths = 24f, CutBurden = 60f;

    // 纯判定(回归测这一段)：+1 加一档，-1 减一档，0 不动
    public static int Decide(float baseRate, long operatingBalance, int months, long expense, long money, float burden)
    {
        if (months < MinMonths || expense <= 0) return 0;
        float monthly = expense / (float)months;
        if (operatingBalance < 0 && money < monthly * RaiseReserveMonths && baseRate < AutoCeiling - 0.001f) return 1;
        if (operatingBalance > 0 && money > monthly * CutReserveMonths && burden >= CutBurden &&
            baseRate > Empire.MinimumTaxRate + 0.001f) return -1;
        return 0;
    }

    // 近一年经常收支亏空(朝议加赋的紧迫度、减赋提不提得出都看它)
    public static bool InDeficit(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null || core.isRekt() || !TreasurySystem.Enabled(core)) return false;
        TreasuryReport report = TreasurySystem.Report(core);
        return report.months >= 6 && report.operating_balance < 0;
    }

    // 亏空占开支的比例(0~1)，没亏或账不够长为 0
    public static float DeficitRatio(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null || core.isRekt() || !TreasurySystem.Enabled(core)) return 0f;
        TreasuryReport report = TreasurySystem.Report(core);
        if (report.months < 6 || report.operating_balance >= 0 || report.expense <= 0) return 0f;
        return Math.Min(1f, -report.operating_balance / (float)report.expense);
    }

    // 税率标签：实征 = 基础税率 + 政体税级(两税法、一条鞭法这类改革会提到中、高)。苛政里的"重税"按实征算，
    // 以前只写基础税率，"苛政 85、税率才 5%"看着自相矛盾；两者不同时一起写
    public static string RateLabel(Empire empire)
    {
        double baseRate = Math.Round((empire?.data?.TaxRate ?? 0f) * 100f);
        Kingdom core = empire?.CoreKingdom;
        double actual = core == null || core.isRekt() ? baseRate : Math.Round(core.GetTaxRate() * 100d);
        return actual != baseRate
            ? string.Format(LM.Get("fiscal_tax_rate_actual"), baseRate, actual)
            : string.Format(LM.Get("fiscal_tax_rate"), baseRate);
    }

    // 年结调用
    public static void Yearly(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (empire?.data == null || core == null || core.isRekt() || !TreasurySystem.Enabled(core) ||
            !ConstitutionalEconomySystem.CanChangeTax(empire)) return;
        TreasuryReport report = TreasurySystem.Report(core);
        int step = Decide(empire.data.TaxRate, report.operating_balance, report.months, report.expense, empire.CurrentMoney,
            HarshRuleSystem.GetBurden(empire));
        if (step == 0) return;
        if (step > 0) empire.AddTaxRate(Math.Min(Step, AutoCeiling - empire.data.TaxRate));
        else empire.SubTaxRate(Step);
        int rate = (int)Math.Round(empire.data.TaxRate * 100f);
        EventRecorder.Record(empire, string.Format(LM.Get(step > 0 ? "fiscal_auto_raise_log" : "fiscal_auto_cut_log"),
            empire.GetEmpireFullName(), rate));
    }
}
