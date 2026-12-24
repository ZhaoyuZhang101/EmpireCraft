using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 体制老化的数值(ModernRules.json regime_ageing，缺哪项按这里的默认值)与纯计算，不碰世界对象(见 RegimeAgeingSystem)
public sealed class RegimeAgeingRules
{
    // 每年自然老化；腐败满额、合法性低于 low_legitimacy、国库亏空、市面恐慌萧条、街头抗争每一级另加
    public float base_growth = 0.35f, corruption = 1.2f, illegitimate = 0.5f, bankrupt = 0.6f, depression = 0.5f, unrest = 0.2f;
    public int low_legitimacy = 40;
    // 太平(合法性过 calm_legitimacy、无战事、无危机)时打几折
    public int calm_legitimacy = 65;
    public float calm_factor = 0.7f;
    // 立国 young_years 年内按 young_pace，之后逐年加快，到 mature_years 年足额；过了 old_years 年按 old_pace
    public int young_years = 30, mature_years = 80, old_years = 150;
    public float young_pace = 0.3f, old_pace = 1.5f;
    // 一次倒阁、一场败仗各加多少
    public float cabinet_fall = 0.8f, war_lost = 4f;
    // 修宪、向民意让步各减多少，两次之间隔几年；减不到底线以下：每满一年 floor_per_year，至多 floor_max
    public float reform_relief = 4f, floor_per_year = 0.3f, floor_max = 100f;
    public int reform_gap_years = 10;
    // 旧档里早就立了国的共和国，接上时至多老化到多少
    public float legacy_cap = 80f;
    // 到多少算积重难返(界面标红、史书记一笔)
    public float warn_at = 75f;
    // 满额后每年出事的机会；三条路的分量：革命、军队夺权、各省自立
    public float crisis_chance = 0.5f, weight_revolution = 0.4f, weight_junta = 0.3f, weight_provinces = 0.3f;
    // 军队夺权：头号将领至少掌兵几成；各省自立：至少有几个省肯起事
    public float junta_power = 0.12f;
    public int provinces_min = 3;
    // 平定了一场：老化退到 survive_keep，每多平定一场少退 survive_step；平定过 survive_max 场仍满额，或满额几年没人起事，召开制宪会议另立共和
    public float survive_keep = 72f, survive_step = 8f;
    public int survive_max = 3, convention_years = 12;
    // 另立共和后的合法性
    public int refound_mandate = 12;
}

public enum RegimeFall { None, Revolution, Junta, Provinces, Convention }

public static class RegimeAgeingLogic
{
    public struct Year
    {
        public int Age, Legitimacy, Street;
        public double Corruption;
        public bool Bankrupt, Depression, AtWar;
    }

    public static float Pace(RegimeAgeingRules r, int age)
    {
        if (age >= r.old_years) return r.old_pace;
        if (age >= r.mature_years) return 1f;
        if (age <= r.young_years) return r.young_pace;
        return r.young_pace + (1f - r.young_pace) * (age - r.young_years) / Math.Max(1, r.mature_years - r.young_years);
    }

    public static float Growth(RegimeAgeingRules r, Year year)
    {
        float growth = r.base_growth + r.corruption * (float)Math.Max(0d, Math.Min(1d, year.Corruption)) +
                       (year.Legitimacy < r.low_legitimacy ? r.illegitimate : 0f) + (year.Bankrupt ? r.bankrupt : 0f) +
                       (year.Depression ? r.depression : 0f) + r.unrest * Math.Max(0, Math.Min(3, year.Street));
        if (year.Legitimacy >= r.calm_legitimacy && !year.AtWar && !year.Bankrupt && !year.Depression && year.Street == 0) growth *= r.calm_factor;
        return growth * Pace(r, year.Age);
    }

    // 改革减不到的底线
    public static float Floor(RegimeAgeingRules r, int age) => Math.Min(r.floor_max, Math.Max(0, age) * r.floor_per_year);

    public static float Relieve(RegimeAgeingRules r, float ageing, int age, float amount) =>
        Math.Min(ageing, Math.Max(Floor(r, age), ageing - amount));

    // 旧档接上：按寻常年景从立国推到今年
    public static float Legacy(RegimeAgeingRules r, int age)
    {
        float ageing = 0f;
        for (int year = 0; year < age && ageing < r.legacy_cap; year++)
            ageing += Growth(r, new Year { Age = year, Legitimacy = 55, Corruption = 0.2d });
        return Math.Min(r.legacy_cap, ageing);
    }

    public static float Survive(RegimeAgeingRules r, float ageing, int survivals) =>
        Math.Min(ageing, Math.Min(95f, r.survive_keep + r.survive_step * Math.Max(0, survivals - 1)));

    // 满额后走哪条路：roll 0~1。走不通的由调用方关掉再问；三条都关了返回 None
    public static RegimeFall Pick(RegimeAgeingRules r, float roll, bool revolution, bool junta, bool provinces)
    {
        float a = revolution ? r.weight_revolution : 0f, b = junta ? r.weight_junta : 0f, c = provinces ? r.weight_provinces : 0f;
        float total = a + b + c;
        if (total <= 0f) return RegimeFall.None;
        float at = roll * total;
        if (a > 0f && at < a) return RegimeFall.Revolution;
        if (b > 0f && at < a + b) return RegimeFall.Junta;
        return c > 0f ? RegimeFall.Provinces : b > 0f ? RegimeFall.Junta : RegimeFall.Revolution;
    }

    public static bool ConventionDue(RegimeAgeingRules r, float fullYears, int survivals) =>
        survivals >= r.survive_max || fullYears >= r.convention_years;
}
