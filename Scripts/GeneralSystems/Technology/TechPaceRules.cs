using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems;

// 科技推进的节奏(TechTree.json 的 pace)。只认数，不碰世界对象；用在哪里见 TechPaceSystem。
// 以前快慢只看点数：点数少的几百年一项，进度攒满的一批又接连白送，封建之后几十年就到了工业时代
public sealed class TechPaceConfig
{
    public bool enabled = true;
    // 各档科技：领头的文化平均几年一项、一项最短几年；每个时代至少待几年(没写的档照前一档)
    public Dictionary<int, float> years_per_tech = new();
    public Dictionary<int, float> min_years_per_tech = new();
    public Dictionary<int, float> era_stay = new();
    // 落后的按产出比例慢，不低于 share_floor；城少的慢些，到 full_cities 座城为止
    public float share_floor = 0.4f, small_factor = 0.7f;
    public int full_cities = 8;
    // 学风：每城的学府、著书、读书合多少点算兴盛；学风全无时的快慢、兴盛时再快多少
    public float learning_norm = 1f, learning_floor = 0.85f, learning_gain = 0.4f;
    // 并行几项各拿全额，每项的费用按条数的这个次方涨(1 = 并行等于没有)
    public float slot_power = 0.75f;
    // 接触的文化已经进了下一时代：停留年数打几折
    public float follow_factor = 0.35f;
    // 国势弱的文化每个时代多待几成(产出份额为零时)
    public float weak_stay = 0.6f;
    // 国库没钱时民间自己也在琢磨：每年产出的几成不花钱；这个时代档以前全不花钱
    public float folk_share = 0.5f;
    public int folk_free_tier = 3;
    // 储备最多留几年的产出；进度已满的每年至多了结几项；缺资源的材料，前置齐了多少年后也能勘得
    public float bank_years = 3f;
    public int settle_per_year = 2;
    public int prospect_years = 40;
    // 点数平滑：每年向当年的产出靠几成，免得一打仗费用就跟着跳
    public float smooth = 0.15f;
    // 文风盛的文化，五到七档的学术、典章、营造科技快几成；工厂铺开以后，工业时代起的科技快几成
    public float humanism_speed = 0.35f, industry_speed = 0.35f;
    // 历史关口：这项科技的进度跟着哪一种积累走(接触的文化已掌握的可以直接学)
    public Dictionary<string, string> gates = new();
    // 学问的积累(科学革命之前)：自然增长、学风、文艺复兴、印刷、名著(每部，至多 books_most)、远洋
    public float science_base = 0.002f, science_learning = 0.002f, science_humanism = 0.01f, science_print = 0.0015f,
        science_book = 0.0003f, science_books_most = 0.0015f, science_sea = 0.0005f;
    // 工场的积累(有了科学方法才开始，工业革命之前)：自然增长、工场生产、煤、钱庄、远洋贸易
    public float industry_base = 0.002f, industry_workshops = 0.004f, industry_coal = 0.0015f, industry_banking = 0.0015f, industry_sea = 0.001f;
    // 工厂的积累(电气之前)：自然增长、各城工业化进度
    public float machinery_base = 0.008f, machinery_factories = 0.04f;
    // 剧本世界里年代已经到了，积累快几倍
    public float calendar_rush = 3f;
    // 科学发现：每年几成机会、一次推进几成
    public float discovery_chance = 0.04f, discovery_gain = 0.2f;
}

public static class TechPaceRules
{
    public const string Science = "science", Industry = "industry", Machinery = "machinery";

    private static float Clamp(float value) => Math.Min(1f, Math.Max(0f, value));

    // 没写的档照不高于它的最近一档
    public static float At(Dictionary<int, float> table, int tier, float fallback)
    {
        int best = int.MinValue;
        float value = fallback;
        if (table == null) return value;
        foreach (KeyValuePair<int, float> pair in table)
            if (pair.Key <= tier && pair.Key > best)
            {
                best = pair.Key;
                value = pair.Value;
            }
        return value;
    }

    public static float Smooth(TechPaceConfig rules, float before, float points) =>
        before <= 0f ? points : before + (points - before) * Clamp(rules.smooth);

    public static float Learning(TechPaceConfig rules, float studied, int cities) =>
        cities <= 0 ? 0f : Clamp(studied / cities / Math.Max(0.01f, rules.learning_norm));

    public static float Share(TechPaceConfig rules, float points, float leader) =>
        points <= 0f ? rules.share_floor : Math.Max(rules.share_floor, (float)Math.Sqrt(points / Math.Max(points, leader)));

    // 一个文化研究"一年份"要多少点；乘上该档几年一项就是费用的上限
    public static float YearUnit(TechPaceConfig rules, float points, float leader, int slots, int cities, float learning)
    {
        float share = Share(rules, points, leader);
        float size = rules.small_factor + (1f - rules.small_factor) * Clamp(cities / (float)Math.Max(1, rules.full_cities));
        return points * (float)Math.Pow(Math.Max(1, slots), rules.slot_power) / (share * size * (rules.learning_floor + rules.learning_gain * Clamp(learning)));
    }

    // 文艺复兴与工业革命各自带快哪些科技
    public static float Speed(TechPaceConfig rules, string branch, int tier, float humanism, float factories) =>
        1f + (tier is >= 5 and <= 7 && branch is "science" or "civics" or "construction" ? rules.humanism_speed * Clamp(humanism) : 0f) +
        (tier >= 7 ? rules.industry_speed * Clamp(factories) : 0f);

    // 一项科技一年至多推进多少
    public static float YearLimit(TechPaceConfig rules, int tier, float cost) =>
        cost / Math.Max(1f, At(rules.min_years_per_tech, tier, 1f));

    // 本时代还要待几年才能研究下一时代的节点科技
    public static int StayLeft(TechPaceConfig rules, int era, float elapsed, bool follows, float share = 1f) =>
        Math.Max(0, (int)Math.Ceiling(At(rules.era_stay, era, 0f) * (follows ? rules.follow_factor : 1f + rules.weak_stay * (1f - Clamp(share))) - elapsed));

    // 关键科技的进度至多走到几成：停留了几成年数、积累了几成，取慢的那个；1 = 不受限
    public static float Ceiling(TechPaceConfig rules, int era, float elapsed, bool follows, float share, float lore)
    {
        int left = StayLeft(rules, era, elapsed, follows, share);
        float stay = left <= 0 ? 1f : Math.Min(0.99f, Clamp(elapsed / Math.Max(1f, elapsed + left)));
        return Math.Min(stay, lore >= 1f ? 1f : Math.Min(0.99f, Clamp(lore)));
    }

    // 储备：到了上限就不再往上攒，早先攒多的不没收
    public static float Bank(TechPaceConfig rules, float before, float after, float points) =>
        Math.Max(Math.Min(after, points * rules.bank_years), Math.Min(after, before));

    public static float ScienceStep(TechPaceConfig rules, float learning, float humanism, bool print, int books, bool sea) =>
        rules.science_base + rules.science_learning * Clamp(learning) + rules.science_humanism * Clamp(humanism) + (print ? rules.science_print : 0f) +
        Math.Min(rules.science_books_most, rules.science_book * Math.Max(0, books)) + (sea ? rules.science_sea : 0f);

    public static float IndustryStep(TechPaceConfig rules, bool workshops, bool coal, bool banking, bool sea) =>
        rules.industry_base + (workshops ? rules.industry_workshops : 0f) + (coal ? rules.industry_coal : 0f) + (banking ? rules.industry_banking : 0f) +
        (sea ? rules.industry_sea : 0f);

    public static float MachineryStep(TechPaceConfig rules, float factories) => rules.machinery_base + rules.machinery_factories * Clamp(factories);

    // 旧档：以前按百倍费用发的进度收回来。前置齐的至多算研满，没齐的至多留三成半
    public static float Trim(float progress, float cost, bool ready) => Math.Min(progress, ready ? cost : cost * 0.35f);
}
