using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 度支按国库调税(群友 2026-12-01 "调整赋税应该适当的跟国库资金挂钩""国库资金常年入不敷出，税率 5% 看着太奇怪了")：
// 以前基础税率只靠朝议的「提高赋税」「降低赋税」两条诉求改，存档里几乎从没办成过，国库亏空也没人加赋。
// 现在每年年结看一回中央的账(见 ConstitutionalEconomySystem.Update)：
//   · 加赋：近一年(账上满 12 个月)经常收支亏空，库银又不到半年开支 → 加基础税率，至多加到 AutoCeiling；
//   · 减赋：经常收支有余，库银够两年开支，苛政又在 60 以上 → 减基础税率，至少留 Empire.AutoMinimumTaxRate；
//   · 照旧走 Empire.AddTaxRate/SubTaxRate：加税扣正统、减税添正统；议会掌征税权而不同意的不动(CanChangeTax)。
// 朝议的两条诉求照常能提，这里只是每年兜底的一回。
// 一回调几档看缺口、盈余有多大(用户 2026-12-07 "税率可以多改几个档"，问答四项全选；一档 1%，见 Empire.TaxStep)：
//   · 加赋：亏空不到开支一成 2 档，一成到三成 5 档，三成以上 10 档(以前不论亏多少一年只加 5%，亏三成的要好几年才补上)；
//   · 减赋：2 档；库银够四年开支、苛政又在 80 以上 5 档。
public static class FiscalAdjustment
{
    public const int RaiseSmall = 2, RaiseMiddle = 5, RaiseLarge = 10, CutSmall = 2, CutLarge = 5;
    public const float MiddleDeficit = 0.1f, LargeDeficit = 0.3f, CutLargeReserveMonths = 48f, CutLargeBurden = 80f;
    // 自动加赋到此为止(基础税率；实征还要加政体税级)，再往上只能靠朝议或神力
    public const float AutoCeiling = 0.4f;
    public const int MinMonths = 12;
    public const float RaiseReserveMonths = 6f, CutReserveMonths = 24f, CutBurden = 60f;

    // 执政党的税赋取向(见 GovernmentProgramSystem.TaxLean)：左翼加赋的上限高一成、减赋要苛政 80；右翼库银够一年半、苛政四成就减
    public const float LeftCeilingBonus = 0.1f, LeftCutBurden = 80f, RightCutReserveMonths = 18f, RightCutBurden = 40f;

    // 纯判定(回归测这一段)：正数加几档，负数减几档，0 不动；不越过 AutoCeiling、Empire.AutoMinimumTaxRate
    public static int Decide(float baseRate, long operatingBalance, int months, long expense, long money, float burden, int lean = 0)
    {
        if (months < MinMonths || expense <= 0) return 0;
        float monthly = expense / (float)months;
        float ceiling = AutoCeiling + (lean > 0 ? LeftCeilingBonus : 0f);
        float cutReserve = lean < 0 ? RightCutReserveMonths : CutReserveMonths;
        float cutBurden = lean > 0 ? LeftCutBurden : lean < 0 ? RightCutBurden : CutBurden;
        if (operatingBalance < 0 && money < monthly * RaiseReserveMonths && baseRate < ceiling - 0.001f)
        {
            float deficit = -operatingBalance / (float)expense;
            int steps = deficit >= LargeDeficit ? RaiseLarge : deficit >= MiddleDeficit ? RaiseMiddle : RaiseSmall;
            return Math.Max(1, Math.Min(steps, (int)Math.Round((ceiling - baseRate) / Empire.TaxStep)));
        }
        if (operatingBalance > 0 && money > monthly * cutReserve && burden >= cutBurden &&
            baseRate > Empire.AutoMinimumTaxRate + 0.001f)
        {
            int steps = money > monthly * CutLargeReserveMonths && burden >= CutLargeBurden ? CutLarge : CutSmall;
            return -Math.Max(1, Math.Min(steps, (int)Math.Round((baseRate - Empire.AutoMinimumTaxRate) / Empire.TaxStep)));
        }
        return 0;
    }

    // 朝议「提高赋税」「降低赋税」办成时改多少(以前一律一成)：加赋看亏空，三成以上一成，否则半成；减赋半成
    public static float ClaimRaise(Empire empire) => (DeficitRatio(empire) >= LargeDeficit ? 10 : 5) * Empire.TaxStep;

    public const float ClaimCut = 5 * Empire.TaxStep;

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
    public static string RateLabel(Empire empire) => Label(empire?.data?.TaxRate ?? 0f, empire?.CoreKingdom);

    // 王国自定的也这么写(见 KingdomTax)
    public static string RateLabel(Kingdom kingdom) => Label(KingdomTax.BaseRate(kingdom), kingdom);

    private static string Label(float rate, Kingdom core)
    {
        double baseRate = Math.Round(rate * 100f);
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
            !ConstitutionalEconomySystem.CanChangeTax(empire) || AiRulerBook.Settled(core, "tax")) return;
        TreasuryReport report = TreasurySystem.Report(core);
        int step = Decide(empire.data.TaxRate, report.operating_balance, report.months, report.expense, empire.CurrentMoney,
            HarshRuleSystem.GetBurden(empire), GovernmentProgramSystem.TaxLean(empire));
        if (step == 0) return;
        if (step > 0) empire.AddTaxRate(step * Empire.TaxStep);
        else empire.SubTaxRate(-step * Empire.TaxStep, Empire.AutoMinimumTaxRate);
        int rate = (int)Math.Round(empire.data.TaxRate * 100f);
        EventRecorder.Record(empire, string.Format(LM.Get(step > 0 ? "fiscal_auto_raise_log" : "fiscal_auto_cut_log"),
            empire.GetEmpireFullName(), rate));
    }
}
