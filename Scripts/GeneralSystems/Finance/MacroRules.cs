using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 近代金融、战后、国家预算的数值(根目录 ModernRules.json 的 economy 一段；没有这一段按下面的默认)。
// 下面的算法只认数，不碰世界对象，离线测试直接编译(见 tests/MacroEconomy)
public sealed class FinanceRules
{
    // 央行：掌握银行、进了这个时代才设
    public int central_bank_era = 7;
    // 中性利率、通胀目标；利率每年最多挪这么多；上下限
    public float neutral_rate = 0.04f;
    public float target_inflation = 0.02f;
    public float rate_step = 0.02f;
    public float rate_min = 0f, rate_max = 0.2f;
    // 金本位：利率不低于这个；这个时代以前的国家设央行时多半实行；这个时代起各国都改信用货币
    public float gold_rate_floor = 0.03f;
    public int gold_adopt_max_era = 8;
    public int gold_end_era = 10;
    public float gold_adopt_chance = 0.6f;
    // 萧条满两年每年脱离金本位的机会(世界大萧条时加倍)
    public float gold_leave_depression = 0.3f;
    // 景气热度：利率低于中性每低一个百分点加这么多热度
    public float heat_per_rate_point = 1.5f;
    // 萧条里利率压到这么低(信用货币)，每年有机会早一年复苏
    public float easy_money_rate = 0.02f;
    public float easy_money_recovery = 0.3f;
    // 通胀：信用货币的底数；景气各段；利率偏离；印钞(印一年经常收入的钞涨多少)；打仗
    public float base_inflation = 0.02f;
    public float boom_inflation = 0.01f, overheat_inflation = 0.03f, crisis_inflation = -0.03f;
    public float rate_inflation = 0.6f;
    public float print_inflation = 0.4f;
    public float war_inflation = 0.01f, total_war_inflation = 0.04f;
    public float postwar_inflate = 0.06f;
    public float gold_inflation_min = -0.05f, gold_inflation_max = 0.03f;
    // 印钞：一年最多印这么多年的经常收入
    public float print_cap_years = 0.5f;
    // 通胀超过这个，工人市民农民添怨；超过 hyper 为恶性通胀，民间积蓄一年蒸发 inflation × hyper_savings_loss(至多 hyper_savings_cap)
    public float grievance_inflation = 0.08f;
    public float hyperinflation = 0.5f;
    public float hyper_savings_loss = 0.3f, hyper_savings_cap = 0.6f;
    // 信用：每年回升；废债、拖欠利息各扣多少；金本位多算这么多；信用每比基准低一分国债年息加多少(高一分减多少)
    public float credit_baseline = 70f;
    public float credit_recovery = 5f;
    public float credit_restructure = 35f, credit_missed = 2f;
    public float credit_gold_bonus = 10f;
    public float credit_rate_premium = 0.0006f;
    // 欠债的负担：国债每超过一年经常收入，实际信用少这么多(国债年息、借外债、放外债都看实际信用)
    public float debt_burden_credit = 10f;
    // 央行利率传到国债：偏离中性的部分传这么多
    public float rate_pass_through = 0.8f;
    // 外债：信用够这个才借得到外国的钱；放债国信用要够 lender_credit、库里留够 lender_reserve 倍安全储备；
    // 一次最多拿出多余部分的 lend_share；外债年息比内债高这么多
    public float foreign_min_credit = 40f;
    public float lender_credit = 60f;
    public float lender_reserve = 2f;
    public float lend_share = 0.25f;
    public float foreign_rate_spread = 0.01f;
    // 记恨赖账的外国多少年、扣多少好感
    public int grudge_years = 20;
    public int grudge_opinion = -40;
    // 银行：健康度低于这个有挤兑的机会(低于 run_certain 必然)；央行救市花多少年的经常收入
    public float run_threshold = 30f, run_certain = 10f, run_chance = 0.6f;
    public float bailout_years = 0.3f;
    // 不救：民间存款没了几成、公司资本没了几成
    public float run_savings_loss = 0.2f, run_capital_loss = 0.2f;
}

public sealed class PostwarRules
{
    // 打仗每年的厌战底数；阵亡每占人口一个百分点加多少；丢城占比(满一倍)加多少；打满 long_war_years 以后每年再加
    public float weariness_base = 4f;
    public float weariness_per_casualty_percent = 25f;
    public float weariness_cities_lost = 20f;
    public float long_war_years = 3f, weariness_long_war = 3f;
    // 和平时每年消退；保家卫国(被侵略的守方)减半；言论自由的国家 ×free_press，威权压着 ×repressed
    public float weariness_decay = 15f;
    public float defensive_factor = 0.5f;
    public float free_press = 1.2f, repressed = 0.7f;
    // 厌战到这么高开始丢支持率、动摇革命形势、城里人心浮动
    public float approval_from = 40f, revolution_from = 60f, stability_from = 50f;
    // 到这么高、打满 sue_years 年就有机会求和
    public float sue_from = 80f, sue_years = 2f;
    // 多党国家厌战到这么高、别的国家到 war_block_all 不再开新仗
    public float war_block_democracy = 60f, war_block_all = 80f;
    // 复员：收场时现役兵力的几成回乡成为老兵；每年安顿下来的比例；
    // 抚恤：老兵占人口的比例 × pension_income 是一年抚恤占经常收入的比例(至多 pension_cap)
    public float demobilize_share = 0.6f;
    public float veterans_settle = 0.12f;
    public float pension_income = 3f, pension_cap = 0.15f;
    // 战债：债务超过年经常收入这么多倍，战后定一条还债的路子，走这么多年
    public float war_debt_years_income = 1.2f;
    public int war_debt_policy_years = 5;
    // 紧缩还债：每年拿经常收入的几成还本
    public float austerity_repay = 0.1f;
    // 重建：每打一年要重建的花费占年经常收入多少(败方 ×loser_rebuild)；每年最多拿出几成经常收入
    public float rebuild_per_year = 0.12f, loser_rebuild = 1.5f, rebuild_cap = 1.5f;
    public float rebuild_spend = 0.15f;
    // 打满这么多年或阵亡满人口这么多才算大仗(收场时才有正统、经济、民心的后果)
    public float major_war_years = 1f, major_war_losses = 0.005f;
}

public sealed class BudgetRules
{
    // 军备、民生、实业的基准比重；纲领偏一路，比重跟着挪(满偏挪 lean)
    public float base_arms = 0.35f, base_welfare = 0.35f, base_industry = 0.3f;
    public float lean = 0.2f;
    // 军备比重每高出基准一成，平时军费上限多拿经常收入的这么多
    public float arms_budget_per_tenth = 0.04f;
    // 实业投资：比重在基准时每年拿出经常收入的 industry_pool 投进去(国库有余钱才拿)；投进去的钱每占经常收入一成，建厂快这么多
    public float industry_pool = 0.08f;
    public float pace_per_tenth = 0.25f;
    // 民生加拨：比重在基准时每年拿出经常收入的 welfare_pool，工人农民市民的怨气少 welfare_relief(按比重比例放大缩小)
    public float welfare_pool = 0.05f;
    public float welfare_relief = 3f;
    // 打仗时军备多要的比重(总体战再加一倍)；计划经济实业多要的比重；每年往目标挪一半
    public float war_arms = 0.15f;
    public float planned_industry = 0.1f;
    // 五年计划：工业化指标(进度多涨这么多)；重工业建厂 ×heavy_pace、轻工业 ×light_pace、国防 ×defense_pace；
    // 重工业每年挤占民用的怨气(头一个五年计划集体化，农民更苦)
    public float plan_target = 0.12f;
    // 指标按离走满的差距定：补上差距的这么多(至多 plan_target)，工业化快走满的国家指标跟着小
    public float plan_gap_share = 0.3f;
    // 五年里打仗满这么多年，计划算被战事打断(厂区打仗时不添，见 FactorySystem.Tick)，不论成败
    public int plan_war_interrupt = 3;
    public float heavy_pace = 1.3f, light_pace = 1.1f, defense_pace = 1.1f;
    public float heavy_grievance = 3f, collectivize_grievance = 6f;
    public float defense_arms = 0.06f;
    // 军需优先：打总体战的市场经济挤占民用(怨气)；战时统制下黑市(怨气)
    public float priority_grievance = 2f;
    // 机械化部队缺油：电气时代火力少 oil_penalty_electric × 缺口，现代以后 oil_penalty_modern × 缺口；军需优先的缺口打对折
    public float oil_penalty_electric = 0.15f, oil_penalty_modern = 0.35f;
}

public sealed class EconomyRulesConfig
{
    public FinanceRules finance = new();
    public PostwarRules postwar = new();
    public BudgetRules budget = new();
}

public static class MacroRules
{
    private static EconomyRulesConfig _config;

    public static EconomyRulesConfig Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, ModernRules.FileName);
                if (File.Exists(path) && JObject.Parse(File.ReadAllText(path))["economy"] is JObject section)
                    _config = section.ToObject<EconomyRulesConfig>();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][金融] {ModernRules.FileName} economy 读取失败，按默认规则：{exception.Message}");
                _config = null;
            }
            _config ??= new EconomyRulesConfig();
            _config.finance ??= new FinanceRules();
            _config.postwar ??= new PostwarRules();
            _config.budget ??= new BudgetRules();
            return _config;
        }
    }

    public static void Reload() => _config = null;

    public static FinanceRules Finance => Config.finance;
    public static PostwarRules Postwar => Config.postwar;
    public static BudgetRules Budget => Config.budget;

    private static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;

    #region 金融

    // 央行定利率：中性利率 + 通胀偏离目标的一半 + 景气(过热加、萧条减)；打仗压低些；金本位不低于底线；
    // 每年最多挪 rate_step。phase：0 无 1 复苏 2 繁荣 3 过热 4 恐慌 5 萧条
    public static float PolicyRate(FinanceRules r, float current, float inflation, int phase, bool war, bool gold)
    {
        float target = r.neutral_rate + 0.5f * (inflation - r.target_inflation) + phase switch
        {
            2 => 0.01f,
            3 => 0.02f,
            4 or 5 => -0.03f,
            _ => 0f
        };
        if (war) target -= 0.01f;
        float floor = gold ? Math.Max(r.rate_min, r.gold_rate_floor) : r.rate_min;
        target = Clamp(target, floor, r.rate_max);
        if (current < 0f) return target;
        float step = Clamp(target - current, -r.rate_step, r.rate_step);
        return Clamp(current + step, floor, r.rate_max);
    }

    // 利率对景气热度的推动：低于中性加热，高于中性降温
    public static float HeatShift(FinanceRules r, float rate) => (r.neutral_rate - rate) * 100f * r.heat_per_rate_point;

    // 一年的通胀：金本位只在窄幅里起落，不能印钞；信用货币看景气、利率、印钞、打仗、战后通胀还债
    public static float Inflation(FinanceRules r, bool gold, int phase, float rate, float printedYears, float totalWar, bool war,
        bool postwarInflate, float noise)
    {
        float cycle = phase switch
        {
            2 => r.boom_inflation,
            3 => r.overheat_inflation,
            4 or 5 => r.crisis_inflation,
            _ => 0f
        };
        if (gold) return Clamp(cycle * 0.5f + noise * 0.5f, r.gold_inflation_min, r.gold_inflation_max);
        float value = r.base_inflation + cycle + (r.neutral_rate - Math.Max(0f, rate)) * r.rate_inflation +
                      Math.Max(0f, printedYears) * r.print_inflation + (war ? r.war_inflation : 0f) +
                      Clamp(totalWar, 0f, 1f) * r.total_war_inflation + (postwarInflate ? r.postwar_inflate : 0f) + noise;
        return Clamp(value, -0.1f, 10f);
    }

    // 恶性通胀一年蒸发民间积蓄的比例
    public static float SavingsLoss(FinanceRules r, float inflation) =>
        inflation < r.hyperinflation ? 0f : Clamp(inflation * r.hyper_savings_loss, 0f, r.hyper_savings_cap);

    // 通胀稀释债务：本金按物价折回去
    public static long Eroded(long principal, float inflation) =>
        inflation <= 0f || principal <= 0L ? principal : (long)Math.Floor(principal / (1d + inflation));

    // 信用加在国债年息上的部分(金本位当作信用高一截)；央行利率偏离中性传过来的部分
    // 实际信用：信用分扣掉欠债超过一年经常收入的那部分负担
    public static float EffectiveCredit(FinanceRules r, float credit, float debtYears) =>
        Clamp(credit - Math.Max(0f, debtYears - 1f) * r.debt_burden_credit, 0f, 100f);

    public static float RatePremium(FinanceRules r, float credit, bool gold, float policyRate)
    {
        float effective = Clamp(credit + (gold ? r.credit_gold_bonus : 0f), 0f, 100f);
        float premium = (r.credit_baseline - effective) * r.credit_rate_premium;
        if (policyRate >= 0f) premium += (policyRate - r.neutral_rate) * r.rate_pass_through;
        return premium;
    }

    // 挤兑的机会：健康度低于门槛起按比例，低于 run_certain 必然
    public static float RunChance(FinanceRules r, float health)
    {
        if (health <= r.run_certain) return 1f;
        if (health >= r.run_threshold) return 0f;
        return (r.run_threshold - health) / Math.Max(1f, r.run_threshold - r.run_certain) * r.run_chance;
    }

    // 银行健康度一年的变化：phase 同上；骤然加息、废债(按废掉的占年收入)、恶性通胀、战败都伤银行
    public static float BankDrift(int phase, float rateHike, float restructuredYears, bool hyper, bool warLost)
    {
        float drift = phase switch
        {
            1 or 2 => 4f,
            3 => -3f,
            4 => -15f,
            5 => -5f,
            _ => 2f
        };
        if (rateHike > 0.015f) drift -= 5f;
        drift -= Clamp(restructuredYears * 25f, 0f, 40f);
        if (hyper) drift -= 10f;
        if (warLost) drift -= 10f;
        return drift;
    }

    #endregion

    #region 战后

    // 打仗一年的厌战：底数 + 阵亡占人口 + 丢城占比 + 久战；守土减半；言论自由放大、威权压低
    public static float WearinessGain(PostwarRules r, float casualtyShare, float citiesLostShare, float warYears, bool defending,
        float pressFactor)
    {
        float gain = r.weariness_base + Math.Max(0f, casualtyShare) * 100f * r.weariness_per_casualty_percent +
                     Clamp(citiesLostShare, 0f, 1f) * r.weariness_cities_lost +
                     (warYears >= r.long_war_years ? r.weariness_long_war : 0f);
        if (defending) gain *= r.defensive_factor;
        return gain * Math.Max(0f, pressFactor);
    }

    // 求和的机会(每年)
    public static float SueChance(PostwarRules r, float weariness, float warYears) =>
        weariness < r.sue_from || warYears < r.sue_years ? 0f : Clamp((weariness - r.sue_from) / 40f, 0f, 1f);

    // 城里人心浮动(稳定度少多少)
    public static float StabilityLoss(PostwarRules r, float weariness) =>
        weariness <= r.stability_from ? 0f : Math.Min(10f, (weariness - r.stability_from) / 5f);

    // 要重建的花费：每打一年占年收入 rebuild_per_year(败方加倍半)，至多 rebuild_cap 年收入
    public static long Rebuild(PostwarRules r, long annualIncome, float warYears, bool lost) =>
        (long)(Math.Max(0L, annualIncome) * Math.Min(r.rebuild_cap, Math.Max(0f, warYears) * r.rebuild_per_year * (lost ? r.loser_rebuild : 1f)));

    // 战后还债的路子：债务不到 war_debt_years_income 倍年收入不用定；信用货币多走通胀，金本位只能紧缩
    public static string WarDebtPolicy(PostwarRules r, long debt, long annualIncome, bool fiat, bool leftLeaning)
    {
        if (annualIncome <= 0L || debt < annualIncome * r.war_debt_years_income) return "";
        return fiat && (leftLeaning || debt >= annualIncome * 2L) ? "inflate" : "austerity";
    }

    #endregion

    #region 预算

    // 三份比重：经济左(x<0)多给民生，威权(y<0)多给军备，经济右多给实业；合计 1
    public static (float arms, float welfare, float industry) Shares(BudgetRules r, float x, float y)
    {
        float lx = Clamp(x / 100f, -1f, 1f), ly = Clamp(y / 100f, -1f, 1f);
        float arms = Math.Max(0.05f, r.base_arms - ly * r.lean);
        float welfare = Math.Max(0.05f, r.base_welfare - lx * r.lean);
        float industry = Math.Max(0.05f, r.base_industry + lx * r.lean * 0.5f + Math.Max(0f, -ly) * r.lean * 0.5f);
        float total = arms + welfare + industry;
        return (arms / total, welfare / total, industry / total);
    }

    // 五年计划的指标：补上离走满的差距的 plan_gap_share，至多 plan_target；轻工业、国防打六折
    public static float PlanTarget(BudgetRules r, float level, bool heavy)
    {
        level = Clamp(level, 0f, 1f);
        float step = Math.Min(r.plan_target, (1f - level) * r.plan_gap_share) * (heavy ? 1f : 0.6f);
        return Math.Min(1f, level + step);
    }

    // 期满论成败：2 被战事打断、1 完成、0 没完成
    public static int PlanOutcome(BudgetRules r, float level, float target, int warYears) =>
        warYears >= r.plan_war_interrupt ? 2 : level >= target - 0.0001f ? 1 : 0;

    // 军备比重偏离基准对平时军费上限的影响
    public static float ArmsShift(BudgetRules r, float arms) => arms < 0f ? 0f : (arms - r.base_arms) * 10f * r.arms_budget_per_tenth;

    // 实业投资占经常收入的比例 → 建厂快多少
    public static float PaceFromInvestment(BudgetRules r, float investedShare) => 1f + Clamp(investedShare, 0f, 1f) * 10f * r.pace_per_tenth;

    // 缺油对火力：现代以后缺多少折多少的 oil_penalty_modern，电气时代轻些；军需优先缺口打对折
    public static float FuelFactor(BudgetRules r, int era, float oilShortage, bool priority)
    {
        float penalty = era >= 9 ? r.oil_penalty_modern : era >= 8 ? r.oil_penalty_electric : 0f;
        float shortage = Clamp(oilShortage, 0f, 1f) * (priority ? 0.5f : 1f);
        return 1f - penalty * shortage;
    }

    #endregion
}
