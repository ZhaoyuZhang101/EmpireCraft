using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 兴教的一样办法：每城花多少、传教加减几成、抽几成税、管几年、正统加减、隔几个月
public sealed class FaithWork
{
    public float cost, mission, tax, years_income;
    public int years, mandate, wait_months;
}

// 宗教施政的数值(见 Scripts/Regimes/Configs/FaithAffairs.json，用在 FaithAffairs、手机宗教各屏)：
//   待异教宽严、兴教、劝化一城、译经融教、民间教门的声势、殿前辩经、与教廷往来、圣战出力、改奉国教。
// 传教、融合、迫害、教廷、圣战本身的规则仍在各自的系统里，这里只管多出来的这几样
public sealed class FaithAffairsConfig
{
    public int switch_months = 60;
    public FaithWork temple = new() { cost = 60f, mission = 0.2f, years = 10, wait_months = 60 };
    public FaithWork ordain = new() { mission = 0.15f, tax = 0.06f };
    public FaithWork audit = new() { years_income = 0.35f, mission = -0.2f, years = 5, mandate = -3, wait_months = 120 };

    // 劝化一城：讲经每年花多少、归化添多少；建寺一次花多少、每年添多少；免税几年、当场添多少
    public float preach_cost = 30f, preach_gain = 4f, shrine_cost = 140f, shrine_gain = 6f, exempt_gain = 12f, exempt_floor = 60f;
    public int exempt_years = 3;
    // 勒令改宗的成算：底数、归化每一分、国中同教占比；不成时起事的机会
    public float force_odds = 0.3f, force_progress = 0.005f, force_share = 0.3f, force_revolt = 0.25f, expel_share = 0.3f;
    public int force_wait = 24, expel_goodwill = 12;
    public Dictionary<string, float> policy_pace = new();
    public float dual_pace = 0.5f;

    public float translate_cost = 10f, translate_gain = 3f;
    public int absorb_mandate = -3, denounce_mandate = 2, denounce_goodwill = 14, denounce_wait = 60;

    // 教门：每月每样起因冒头的机会、初起的声势、起事线、四步的分界；各样起因一年添多少，没起因一年消多少
    public float sect_spawn = 0.02f, sect_start = 12f, sect_rise = 80f;
    public float[] sect_stages;
    public float sect_famine = 9f, sect_tax = 6f, sect_unrest = 5f, sect_intolerant = 3f, sect_decay = 6f, sect_burden = 40f, sect_failed = 55f;
    public int sect_rise_min = 6, sect_rise_max = 18;
    public float relief_cost = 40f, relief = 18f, seal_mission = -0.1f, spy_cost = 12f, spy_odds = 0.58f, arrest = 30f, arrest_revolt = 0.4f, arrest_revolt_known = 0.15f;
    public int relief_wait = 12, seal_years = 10, seal_mandate = -2, seal_quiet = 240, spy_wait = 6, arrest_wait = 12;

    // 辩经：几场、各教各场的长处；帮一家添多少、百官设问的起伏
    public float debate_cost = 20f, debate_help = 0.15f, debate_swing = 0.25f, debate_mission = 0.2f, debate_town_gain = 25f;
    public int debate_wait = 60, debate_goodwill = 8, debate_mandate = 1, debate_years = 10, debate_towns = 3;
    public List<string> debate_rounds = new();
    public Dictionary<string, Dictionary<string, float>> debate_edge = new();

    public int yield_goodwill = 30, yield_mandate = -6, seize_goodwill = 20, tithe_goodwill = 6, antipope_goodwill = 30, antipope_wait = 120;
    public float tithe_ban = 0.3f, antipope_odds = 0.2f, antipope_weak = 0.006f, antipope_banned = 0.15f, antipope_size = 0.01f;

    public float call_cost = 40f, call_odds = 0.2f, call_authority = 0.005f, call_goodwill = 0.002f, pay_cost = 60f;
    public int call_wait = 36, lead_mandate = 5, general_mandate = 2, pay_goodwill = 8, pay_wait = 24;

    public int convert_years = 10, convert_mandate = 20, convert_goodwill = 15, prince_months = 60, dual_mandate = -3, found_mandate = -5;
    public float convert_revolt = 0.3f, prince_ease = 0.5f;
}

public static class FaithAffairsRules
{
    private static FaithAffairsConfig _config;

    public static FaithAffairsConfig Config
    {
        get
        {
            if (_config != null) return _config;
            FaithAffairsConfig loaded;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "FaithAffairs.json");
                loaded = JsonConvert.DeserializeObject<FaithAffairsConfig>(File.ReadAllText(path)) ?? new FaithAffairsConfig();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][宗教施政] FaithAffairs.json 读取失败，照默认数值：{exception.Message}");
                loaded = new FaithAffairsConfig();
            }
            return _config = Complete(loaded);
        }
    }

    // 缺的补上默认
    public static FaithAffairsConfig Complete(FaithAffairsConfig loaded)
    {
        loaded.temple ??= new FaithWork();
        loaded.ordain ??= new FaithWork();
        loaded.audit ??= new FaithWork();
        loaded.policy_pace ??= new Dictionary<string, float>();
        loaded.debate_edge ??= new Dictionary<string, Dictionary<string, float>>();
        if (loaded.sect_stages == null || loaded.sect_stages.Length == 0) loaded.sect_stages = new[] { 30f, 55f, 80f };
        if (loaded.debate_rounds == null || loaded.debate_rounds.Count == 0) loaded.debate_rounds = new List<string> { "way", "rule", "folk" };
        return loaded;
    }

    private static float Clamp(float value, float low, float high) => Math.Max(low, Math.Min(high, value));

    // 按城数算的花销：至少一两
    public static int Price(float perCity, int cities) => perCity <= 0f ? 0 : Math.Max(1, (int)Math.Round(perCity * Math.Max(1, cities)));

    // 一城一年归化多少：讲经、建寺合计，按宽严快慢、本城旧教的惰性、传教加成
    public static float Pace(FaithAffairsConfig c, bool preach, bool shrine, string policy, float inertia, float mission)
    {
        float gain = (preach ? c.preach_gain : 0f) + (shrine ? c.shrine_gain : 0f);
        if (gain <= 0f) return 0f;
        float pace = c.policy_pace.TryGetValue(policy ?? "", out float found) ? found : 1f;
        return gain * pace * Clamp(1f / Math.Max(0.1f, inertia), 0.4f, 1.5f) * Math.Max(0.1f, mission);
    }

    // 还要几年：一年不动的返回 -1
    public static int YearsLeft(float progress, float perYear) =>
        perYear <= 0.01f ? -1 : Math.Max(1, (int)Math.Ceiling((100f - Clamp(progress, 0f, 100f)) / perYear - 0.0001f));

    public static float ForceOdds(FaithAffairsConfig c, float progress, float stateShare, float inertia) =>
        Clamp((c.force_odds + progress * c.force_progress + stateShare * c.force_share) * Clamp(1f / Math.Max(0.1f, inertia), 0.5f, 1.3f), 0.05f, 0.95f);

    // 教门一年的声势：有起因就涨，一样也没有才消
    public static float SectYear(FaithAffairsConfig c, bool famine, bool tax, bool unrest, bool intolerant)
    {
        float gain = (famine ? c.sect_famine : 0f) + (tax ? c.sect_tax : 0f) + (unrest ? c.sect_unrest : 0f);
        return gain <= 0f ? -c.sect_decay : gain + (intolerant ? c.sect_intolerant : 0f);
    }

    // 走到第几步：传道、结社、聚众、起事
    public static int SectStage(FaithAffairsConfig c, float momentum)
    {
        int stage = 0;
        foreach (float line in c.sect_stages)
            if (momentum >= line) stage++;
        return stage;
    }

    // 甲胜这一场的机会：才辩相差、各教在这一题上的长处、有没有人帮腔
    public static float DebateOdds(FaithAffairsConfig c, string round, string faithA, string faithB, int witA, int witB, float help)
    {
        float Edge(string faith) => c.debate_edge.TryGetValue(round ?? "", out Dictionary<string, float> row) && row != null &&
                                    row.TryGetValue(faith ?? "", out float value) ? value : 0f;
        return Clamp(0.5f + (witA - witB) * 0.01f + Edge(faithA) - Edge(faithB) + help, 0.05f, 0.95f);
    }

    // 辩经打完没有：剩下几场都归落后的也追不上，就算定了。0 没定、1 甲胜、-1 乙胜
    public static int DebateWinner(IList<int> results, int rounds)
    {
        int a = 0, b = 0;
        foreach (int result in results)
            if (result > 0) a++;
            else b++;
        int left = Math.Max(0, rounds - results.Count);
        return a > b + left ? 1 : b > a + left ? -1 : 0;
    }

    // 另立教宗的成算：教宗越弱越成，遭绝罚的有由头，国大的有人听
    public static float AntipopeOdds(FaithAffairsConfig c, int popeLegitimacy, bool banned, int cities) =>
        Clamp(c.antipope_odds + Math.Max(0, 60 - popeLegitimacy) * c.antipope_weak + (banned ? c.antipope_banned : 0f) + Math.Min(25, cities) * c.antipope_size, 0.05f, 0.9f);

    public static float CallOdds(FaithAffairsConfig c, float authority, int goodwill) =>
        Clamp(c.call_odds + authority * c.call_authority + goodwill * c.call_goodwill, 0.05f, 0.95f);

    // 改奉折多少正统：国中信的人越多折得越少；王子先受了戒再打折
    public static int ConvertLoss(FaithAffairsConfig c, float share, bool prince) =>
        (int)Math.Round(c.convert_mandate * (1f - Clamp(share, 0f, 1f)) * (prince ? c.prince_ease : 1f));

    // 改奉后旧教各城起事的机会：信新教的过半就没人闹
    public static float ConvertRevolt(FaithAffairsConfig c, float share, bool prince) =>
        Clamp((0.5f - Clamp(share, 0f, 1f)) * 2f, 0f, 1f) * c.convert_revolt * (prince ? c.prince_ease : 1f);

    // 传教加成合计：几样叠着算，最低打三折
    public static float Mission(IEnumerable<float> boosts)
    {
        float sum = 1f;
        foreach (float value in boosts) sum += value;
        return Math.Max(0.3f, sum);
    }
}
