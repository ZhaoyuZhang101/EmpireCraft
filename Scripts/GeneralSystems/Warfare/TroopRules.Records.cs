using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战功履历(CorpsSystem.Feats)与俘虏处置(CorpsSystem.Prisoners)的规则，用户 2026-12-30 "接着做战功履历和俘虏处置"。同在根目录 TroopRules.json
public sealed partial class TroopRules
{
    // —— 战功履历 ——
    public bool use_feats = true;
    // 对面到场不到 feat_foes 人、或自己不到本方兵力 feat_share 的，不算这支军的战功
    public int feat_foes = 400;
    public float feat_share = 0.15f;
    // 各类战功的底分；对面 feat_scale 人算一份，人越多分越高；以寡击众另加，至多 feat_odds 倍
    public Dictionary<string, float> feat_worth = new() { ["took"] = 1.5f, ["held"] = 1.2f, ["won"] = 1f, ["broke"] = 1.2f };
    public float feat_scale = 1000f, feat_odds = 2f;
    // 至多记几场(留分量重的)；攒够 honor_from 分得号，号取分量最重的那场
    public int feat_most = 6;
    public float honor_from = 4f;
    // 有号的军：太平时老兵回落、补新兵冲淡都打折
    public float honor_decay = 0.5f, honor_dilute = 0.75f;
    // 有号的军被裁，同国各军掉多少组织度；被并进别的军，那支军掉多少
    public float honor_disband = 5f, honor_merge = 10f;

    public bool Notable(int foes, float share) => use_feats && foes >= feat_foes && share >= feat_share;

    public float FeatScore(string kind, int men, int foes)
    {
        float worth = feat_worth != null && kind != null && feat_worth.TryGetValue(kind, out float known) ? known : 1f;
        float odds = Clamp(foes / (float)Math.Max(1, men), 1f, Math.Max(1f, feat_odds));
        return worth * (float)Math.Sqrt(Clamp(foes / Math.Max(1f, feat_scale), 0.25f, 9f)) * odds;
    }

    public bool Honored(float total) => use_feats && total >= honor_from;

    // —— 俘虏处置 ——
    public bool use_prisoners = true;
    // 投降的军：战死几成、逃散回乡几成，余下的落在敌手
    public float captive_fallen = 0.35f, captive_scatter = 0.15f;
    // 四种处置的底子：enlist 收编、release 遣返、ransom 赎回、labour 充劳役；再乘君主性情、文化各几倍(没写的按 1)
    public Dictionary<string, float> captive_fate = new() { ["enlist"] = 1f, ["release"] = 0.6f, ["ransom"] = 0.6f, ["labour"] = 1f };
    public Dictionary<string, Dictionary<string, float>> captive_ruler = new()
    {
        ["Hero"] = new() { ["enlist"] = 1.8f, ["release"] = 1.3f },
        ["Wise"] = new() { ["release"] = 2.5f, ["labour"] = 0.5f },
        ["Weak"] = new() { ["release"] = 1.4f, ["ransom"] = 1.3f },
        ["Fatuous"] = new() { ["ransom"] = 1.6f, ["release"] = 0.6f },
        ["Dissolute"] = new() { ["ransom"] = 2f, ["labour"] = 1.4f, ["release"] = 0.5f },
        ["Tyrant"] = new() { ["labour"] = 2.5f, ["release"] = 0.1f }
    };
    public Dictionary<string, Dictionary<string, float>> captive_culture = new()
    {
        ["huaxia"] = new() { ["enlist"] = 1.4f, ["ransom"] = 0.3f },
        ["roma"] = new() { ["ransom"] = 3f, ["enlist"] = 0.5f },
        ["arabic"] = new() { ["ransom"] = 1.8f },
        ["youmu"] = new() { ["enlist"] = 1.6f, ["labour"] = 1.4f, ["release"] = 0.5f },
        ["japan"] = new() { ["enlist"] = 1.5f, ["ransom"] = 0.4f }
    };
    // 同文化的愿意归附：收编再乘几倍；外族的打折。近代国家不收编、不索赎，照战俘关押，打完换回
    public float captive_kin = 1.5f, captive_alien = 0.5f;
    // 赎金每人多少；对方库银够赎金的几倍才拿得出来；关了几个月还没赎的改充劳役
    public float ransom_price = 0.3f, ransom_afford = 2f;
    public int ransom_months = 12;
    // 充劳役的每人每月给国库挣多少、每月死几成；关满几年还没打完的就地落户
    public float labour_yield = 0.01f, labour_die = 0.005f;
    public int labour_years = 8;
    // 待降兵的名声(-100~100)：每回处置涨落多少、每月淡几成；名声好的对手更肯降，至多差 fame_yield 成
    public Dictionary<string, float> captive_fame = new() { ["enlist"] = 2f, ["release"] = 20f, ["ransom"] = 4f, ["labour"] = -10f };
    public float fame_fade = 0.02f, fame_yield = 0.5f;

    private static float Of(Dictionary<string, Dictionary<string, float>> table, string who, string fate) =>
        table != null && who != null && table.TryGetValue(who, out Dictionary<string, float> row) && row != null && row.TryGetValue(fate, out float factor) ? factor : 1f;

    // 四种处置各几分；enlist、ransom 做不到的(没有都城、对方是叛军或没钱)不在里头
    public Dictionary<string, float> Fates(string ruler, string culture, bool kin, bool modern, bool canEnlist, bool canRansom)
    {
        var result = new Dictionary<string, float>();
        foreach (KeyValuePair<string, float> fate in captive_fate)
        {
            if (fate.Key == "enlist" && (!canEnlist || modern) || fate.Key == "ransom" && (!canRansom || modern)) continue;
            float weight = fate.Value * Of(captive_ruler, ruler, fate.Key) * Of(captive_culture, culture, fate.Key);
            if (fate.Key == "enlist") weight *= kin ? captive_kin : captive_alien;
            if (weight > 0f) result[fate.Key] = weight;
        }
        return result;
    }

    // roll 0~1
    public static string Pick(Dictionary<string, float> fates, float roll)
    {
        float left = Clamp(roll, 0f, 0.999999f) * fates.Values.Sum();
        string last = "labour";
        foreach (KeyValuePair<string, float> fate in fates)
        {
            last = fate.Key;
            if (left < fate.Value) break;
            left -= fate.Value;
        }
        return last;
    }

    public float Fame(float fame, string fate) => Clamp(fame + (captive_fame != null && captive_fame.TryGetValue(fate, out float step) ? step : 0f), -100f, 100f);

    // 肯不肯降：乘在投降的机会上
    public float Yields(float fame) => use_prisoners ? 1f + fame_yield * Clamp(fame, -100f, 100f) / 100f : 1f;
}
