using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 近代的钱、仗打完以后、国家预算(见 MonetarySystem、PostwarSystem、NationalBudgetSystem)：挂在帝国的立宪与经济状态上。
// 旧档没有这一段，读进来按下面的初值
public sealed class MacroEconomyState
{
    // —— 央行与币制 ——
    public double central_bank_since = -1d;
    // 央行利率(年息)；没有央行为 -1
    public float policy_rate = -1f;
    // 去年的利率，看今年是不是骤然加息
    public float policy_rate_last = -1f;
    public bool gold_standard;
    public double gold_standard_since = -1d;
    public double gold_left_at = -1d;
    // 物价：开立央行以来的倍数；去年的通胀率(负的是通缩)
    public float price_level = 1f;
    public float inflation;
    // 恶性通胀开始的时候(没在恶性通胀为 -1)
    public double hyperinflation_since = -1d;
    // 今年、累计印的钞(国库不够又借不到时央行垫的钱)
    public long printed_this_year;
    public long printed_total;
    // 近年的央行利率与通胀(国库·币制页的走势，至多留 HistoryYears 年)
    public List<float> rate_history = new();
    public List<float> inflation_history = new();
    public const int HistoryYears = 20;

    // —— 信用与违约 ——
    // 国债信用 0~100：违约、废债扣，按时付息慢慢回来
    public float credit = 70f;
    public double default_at = -1d;
    public int defaults;
    // 今年废掉的本金(银行跟着受损，年结清零)
    public long restructured_this_year;
    // 赖过本国债的外国(债主这边记，见 MonetarySystem.CreditorGrudge)
    public List<ForeignDefault> foreign_defaults = new();

    // —— 银行 ——
    public float bank_health = 70f;
    public double bank_run_at = -1d;
    public int bank_runs;

    // —— 战后 ——
    public float war_weariness;
    // 今年各场仗的阵亡(见 WarChronicle.Casualties)
    public float casualties_year;
    public double war_ended_at = -1d;
    public bool war_lost;
    // 退伍老兵(人)，每年有一部分安顿下来
    public float veterans;
    // 老兵占人口的比例(年结算一次)；今年抚恤发不出
    public float veteran_share;
    public bool pension_unpaid;
    // 战后还债的路子：inflate 通胀稀释、austerity 紧缩还债；剩几年
    public string war_debt_policy = "";
    public int war_debt_years;
    // 战后要重建的花费(还剩多少)
    public long reconstruction;
    public long reconstruction_total;

    // —— 国家预算 ——
    // 军备、民生、实业三份的比重(合计 1；没定为 -1)
    public float budget_arms = -1f;
    public float budget_welfare = -1f;
    public float budget_industry = -1f;
    // 去年的三份比重(国库·预算页对照)
    public float budget_last_arms = -1f;
    public float budget_last_welfare = -1f;
    public float budget_last_industry = -1f;
    // 今年实业投资、民生加拨花掉的钱，实业投资占经常收入的比例；民生加拨减掉的怨气；打仗军需挤占民用
    public long industry_spent;
    public long welfare_spent;
    public float industry_share;
    public float welfare_relief;
    public bool war_priority;
    // 五年计划：重工业 heavy、轻工业 light、国防 defense；开始时的工业化进度与指标
    public string plan_kind = "";
    public double plan_since = -1d;
    public float plan_start_level;
    public float plan_target;
    public int plans_done;
    // 本期打仗的年数(一半以上在打仗，计划算被战事打断)
    public int plan_war_years;
    // 历期计划完成没有：一期一个字，1 完成、0 没完成、2 被战事打断
    public string plan_record = "";
}

public sealed class ForeignDefault
{
    public long empire_id = -1L;
    public double at = -1d;
    public long amount;
}
