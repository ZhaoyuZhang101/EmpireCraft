using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一种打法：攻、守的战力，己方、敌方的伤亡各乘多少；haste 令早到几个月；rout 战况过了这条线，敌军组织度另扣 rout_org
public sealed class TacticRule
{
    public float attack = 1f, defend = 1f, own_loss = 1f, foe_loss = 1f, rout, rout_org;
    public int haste;
}

public sealed class RecallRule
{
    public float @base = 0.06f, control = 0.4f, loyalty = 0.35f, tenure = 0.012f, troops = 0.25f, authority = 0.3f;
    public float corruption_cut = 0.25f, stability = 5f, refuse_stability = -8f;
    public int refuse_authority = -2, wait_months = 24, months = 2;
}

public sealed class SplitRule
{
    public int min_cities = 4, cost = 45, wait_months = 60, months = 3;
}

public sealed class RefitRule
{
    public float cost = 0.06f;
    public int wait_months = 6;
}

public sealed class PurseRule
{
    public float[] shares = { 0.5f, 1f };
    public int renown = 4;
}

public sealed class VerdictRule
{
    public float graft, grievance, renown_cut;
}

public sealed class IllRule
{
    public float war_share = 0.45f, control = 0.55f, faction = 55f, people = 50f, corruption = 0.3f;
    public int vacant = 2;
}

public sealed class StateAffairsConfig
{
    public Dictionary<string, TacticRule> tactics = new();
    public RecallRule recall = new();
    public SplitRule split = new();
    public RefitRule refit = new();
    public PurseRule purse = new();
    public Dictionary<string, VerdictRule> verdicts = new();
    public IllRule ills = new();
}

// 手机上料理国事的数值(Scripts/Regimes/Configs/StateAffairs.json)：临阵三种打法、调地方官回京、析道、整军补员、
// 内帑补国库、断案几种判法的得失、国势病根的判据。只有数，不碰世界，好单独试算
public static class StateAffairsRules
{
    private static StateAffairsConfig _config;

    public static StateAffairsConfig Config
    {
        get
        {
            if (_config != null) return _config;
            StateAffairsConfig loaded = null;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "StateAffairs.json");
                loaded = JsonConvert.DeserializeObject<StateAffairsConfig>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][国事] StateAffairs.json 读取失败，照默认数值：{exception.Message}");
            }
            return _config = Complete(loaded);
        }
    }

    public static StateAffairsConfig Complete(StateAffairsConfig loaded)
    {
        loaded ??= new StateAffairsConfig();
        loaded.tactics ??= new Dictionary<string, TacticRule>();
        loaded.recall ??= new RecallRule();
        loaded.split ??= new SplitRule();
        loaded.refit ??= new RefitRule();
        loaded.purse ??= new PurseRule();
        loaded.verdicts ??= new Dictionary<string, VerdictRule>();
        loaded.ills ??= new IllRule();
        return loaded;
    }

    private static float Clamp(float value, float low, float high) => Math.Max(low, Math.Min(high, value));

    public static TacticRule Tactic(StateAffairsConfig config, string id) =>
        id != null && config.tactics.TryGetValue(id, out TacticRule rule) && rule != null ? rule : null;

    // 战况：己方战力占两边之和的多少
    public static float Odds(float own, float foe) => own + foe <= 0f ? 0.5f : Math.Max(0f, own) / (Math.Max(0f, own) + Math.Max(0f, foe));

    // 一边各军的打法合起来，让对面的伤亡乘多少(按兵数分摊)
    public static float Spread(IEnumerable<(float strength, float factor)> side)
    {
        float total = 0f, sum = 0f;
        foreach ((float strength, float factor) in side)
        {
            float weight = Math.Max(0f, strength);
            total += weight;
            sum += weight * factor;
        }
        return total <= 0f ? 1f : sum / total;
    }

    // 调任不奉诏的机会：政令到不了、人心不附、在任久、手里有兵的难调；朝廷权威高的好调。
    // control、authority、troops 都是 0~1，loyalty 0~100(五十为中)，years 在任几年
    public static float RefuseChance(RecallRule rule, float control, float loyalty, int years, float troops, float authority) =>
        Clamp(rule.@base + rule.control * (1f - Clamp(control, 0f, 1f)) + rule.loyalty * (50f - Clamp(loyalty, 0f, 100f)) / 50f +
              rule.tenure * Math.Max(0, Math.Min(30, years)) + rule.troops * Clamp(troops, 0f, 1f) - rule.authority * (Clamp(authority, 0f, 1f) - 0.5f),
            0.02f, 0.95f);

    // 还要等几个月(没办过的是 0)
    public static int Waiting(int lastMonth, int wait, int now) => lastMonth == int.MinValue ? 0 : Math.Max(0, lastMonth + wait - now);

    // 补员的花费：缺多少兵算多少，至少一两
    public static int RefitPrice(RefitRule rule, float missing) => missing < 1f ? 0 : Math.Max(1, (int)Math.Ceiling(missing * rule.cost));

    // 考课九等(0 上上 … 8 下下)：四项均分(0~1)
    public static int Grade(float average) => (int)Clamp((float)Math.Floor((1f - Clamp(average, 0f, 1f)) * 9f), 0f, 8f);

    // 照现在的亏空，库银还撑几年；不亏的给 -1
    public static float YearsLeft(long treasury, long halfBalance) => halfBalance >= 0 ? -1f : treasury <= 0 ? 0f : treasury / (-halfBalance * 2f);

    // 刑等滑条的位置(0 赦 1 罚俸 2 贬官 3 流放 4 死罪)：律文的本刑，再按天平加减半等
    public static float Severity(int lawGrade, int shift) => lawGrade <= 0 ? 0f : Clamp(lawGrade + shift * 0.5f, 0.2f, 4f);
}
