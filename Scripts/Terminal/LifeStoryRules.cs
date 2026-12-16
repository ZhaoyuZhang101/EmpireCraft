using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Terminal;

// 身份玩法的规矩与数值(配置见 Scripts/Regimes/Configs/LifeStories.json，用在 TerminalHost.Life 一组文件)：
// 故事(谁会碰上、几时碰上、来的是谁、每一步有哪几样抉择、各要什么、成败各添减什么)、经营、进身、家业传承的数值。
// 条件写成 "favor<45"、"war=1" 这样；效果写成 { "favor": 8 }。条件与效果用的是同一套读数，见 TerminalHost.LifeStories 的 LifeGauge。
// 文字不在这里：life_s_<故事>(题目)、life_s_<故事>_<步>(来人说的话)、…_<选项>(按钮)、…_<选项>_w / _l(成、败)
public sealed class LifeOption
{
    public string id;
    public string[] need = Array.Empty<string>();
    // 花费：money、ap、retinue
    public Dictionary<string, float> cost = new();
    // 成算：不写就是必成；stat 是看哪一项本事(wen、wu、mou、de)，by 是看哪一项读数
    public float odds = 1f;
    public string stat, by;
    public Dictionary<string, float> win = new(), lose = new();
    // 成、败各接哪一步；空着就到此为止
    public string next, fail;
}

public sealed class LifeStage
{
    // 这一步换来人、换布景、换神情；空着照故事的
    public string who, bg, face;
    // 上一步定了以后隔几个月才到这一步
    public int wait = 2;
    public List<LifeOption> opts = new();
}

public sealed class LifeStory
{
    public string id;
    public string[] roles = Array.Empty<string>();
    public string[] when = Array.Empty<string>();
    public float weight = 1f;
    // 了结以后几年内不再碰上
    public int cool = 8;
    public string who, bg = "study", face = "calm";
    public Dictionary<string, LifeStage> stages = new();
}

public sealed class LifeGrow
{
    public int money, ap = 1, min_age = 14;
    public Dictionary<string, float> gain = new();
}

public sealed class LifeStoryConfig
{
    public int ap = 3, gap_months = 4, expire_months = 24, memory_max = 24, log_max = 14;
    public float chance = 0.4f, stat_weight = 0.005f, by_weight = 0.004f;
    public Dictionary<string, LifeGrow> grow = new();
    // 没有专门席位的几种身份每月的进项(后宫月例、城主俸禄、闲居的营生)
    public Dictionary<string, int> income = new();
    // 人情：谈心、送礼、结盟、设局
    public int talk_gain = 6, gift_money = 200, gift_gain = 12, ally_need = 40, ally_gain = 10, foe_line = -50;
    public float scheme_odds = 0.4f;
    // 进身：割据(部曲、人望、钱)、入朝(人望、钱)、领军(部曲、人望)、受禅(党羽、人望)
    public int secede_retinue = 300, secede_fame = 40, secede_money = 2000;
    public float secede_base = 0.25f;
    public int court_fame = 45, court_money = 1200, corps_retinue = 150, corps_fame = 30;
    // 排挤现任城主：底数、旧人记恨多少、败了折多少人望
    public float oust_base = 0.35f, oust_fame = 8f;
    public int oust_grudge = -35;
    public int usurp_allies = 80, usurp_fame = 70;
    public float usurp_base = 0.2f;
    public int lord_cities = 3;
    // 家业：没交割的家财身后留几成、部曲党羽人望各留几成、仇怨人情留几成；教养一回涨多少
    public float estate_keep = 0.8f, retinue_keep = 0.6f, allies_keep = 0.5f, fame_keep = 0.4f, feeling_keep = 0.5f;
    public int teach_money = 150, teach_gain = 2, estate_price = 800, estate_income = 12, wait_heir_months = 6;
    public List<LifeStory> stories = new();
}

public static class LifeStoryRules
{
    private static LifeStoryConfig _config;

    public static LifeStoryConfig Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "LifeStories.json");
                _config = JsonConvert.DeserializeObject<LifeStoryConfig>(File.ReadAllText(path)) ?? new LifeStoryConfig();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][身份玩法] LifeStories.json 读取失败，没有故事可演：{exception.Message}");
                _config = new LifeStoryConfig();
            }
            _config.stories ??= new List<LifeStory>();
            _config.grow ??= new Dictionary<string, LifeGrow>();
            return _config;
        }
    }

    // "favor<45" → (favor, <, 45)；写错的给空键(当作不成立)
    public static (string key, string op, float value) Parse(string term)
    {
        string text = (term ?? "").Trim();
        foreach (string op in new[] { "<=", ">=", "<", ">", "=" })
        {
            int at = text.IndexOf(op, StringComparison.Ordinal);
            if (at <= 0) continue;
            return float.TryParse(text.Substring(at + op.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                ? (text.Substring(0, at).Trim(), op, value) : ("", "", 0f);
        }
        return ("", "", 0f);
    }

    public static bool Met(string term, Func<string, float> gauge)
    {
        (string key, string op, float value) = Parse(term);
        if (key.Length == 0) return false;
        float now = gauge(key);
        // 这人没有这项读数(比如没有主君)：条件一概不成立
        if (float.IsNaN(now)) return false;
        return op switch
        {
            "<" => now < value, "<=" => now <= value, ">" => now > value, ">=" => now >= value, _ => Math.Abs(now - value) < 0.001f
        };
    }

    public static bool MetAll(IEnumerable<string> terms, Func<string, float> gauge) => terms == null || terms.All(term => Met(term, gauge));

    // 成算：底数，加本事(50 为平)、加看的那项读数(50 为平)；必成的照旧必成
    public static float Odds(LifeStoryConfig c, float odds, int stat, float by)
    {
        if (odds >= 1f) return 1f;
        float value = odds + (stat - 50) * c.stat_weight + (float.IsNaN(by) ? 0f : (by - 50f) * c.by_weight);
        return Math.Max(0.05f, Math.Min(0.95f, value));
    }

    // 排挤现任城主的成算：权谋(50 为平)、人望、党羽
    public static float OustOdds(LifeStoryConfig c, int mou, float fame, float allies) =>
        Math.Max(0.05f, Math.Min(0.9f, c.oust_base + (mou - 50) / 200f + fame / 400f + allies / 300f));

    // 眼下碰得上的故事里按分量挑一件；roll 是 0~1
    public static LifeStory Pick(IEnumerable<LifeStory> stories, string role, int month, IReadOnlyDictionary<string, int> done, Func<string, float> gauge, float roll)
    {
        List<LifeStory> open = stories.Where(story => story != null && story.weight > 0f && story.stages != null && story.stages.ContainsKey("a") &&
                story.roles.Contains(role) && (!done.TryGetValue(story.id, out int at) || month - at >= story.cool * 12) && MetAll(story.when, gauge)).ToList();
        float total = open.Sum(story => story.weight);
        if (total <= 0f) return null;
        float mark = Math.Max(0f, Math.Min(0.9999f, roll)) * total;
        foreach (LifeStory story in open)
        {
            mark -= story.weight;
            if (mark < 0f) return story;
        }
        return open[open.Count - 1];
    }

    // 身后留给子嗣多少(生前交割的不在内)
    public static int Keep(float amount, float share) => (int)Math.Floor(Math.Max(0f, amount) * Math.Max(0f, Math.Min(1f, share)));
}
