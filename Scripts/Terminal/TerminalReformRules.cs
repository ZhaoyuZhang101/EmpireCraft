using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Terminal;

// 手机制度与科技的规矩与数值(配置见 Scripts/Regimes/Configs/TerminalReform.json，用在 TerminalHost.Reform、TerminalHost.ReformTech)：
//   · 变法：反对者闹起来时的几样应对；同时只推一项，别的可以排队；
//   · 民情：安抚一个阶层的几样办法(有的要得罪别的阶层)；
//   · 外制：延请客卿、遣使观摩、严守祖制；
//   · 科技：拨内帑募匠、重金挖别国匠师、遣人求学。
// 制度、科技本身的规则仍在各自的系统里，这里只管手机上多出来的这几样。文字都在三语文件里，键以 tref_ 开头
public sealed class ReformTactic
{
    // halve 许旧户减半、demote 贬为首者、pause 缓一年、rush 限期办完
    public string id, icon = "edict";
    // 每城花多少
    public float cost;
    // 压住多少反对、压几年
    public float opposition;
    public int years;
    // 当场加减的激进与推行；停几个月；隔几个月才能再用
    public float radicalism, progress;
    public int pause_months, wait_months = 12;
}

public sealed class SootheAct
{
    public string id, icon = "hands";
    // 对哪几个阶层用得上；空着是都行
    public string[] classes = Array.Empty<string>();
    public float cost, grievance, mobilization;
    // 连带加到别的阶层头上的怨气
    public Dictionary<string, float> others = new();
    public int wait_months = 12;
}

public sealed class TerminalReformConfig
{
    // 至多排几项；激进到起事线的几成算告急；让步至多压住多少反对
    public int queue_max = 3;
    public float alarm_share = 0.8f, concession_max = 30f;
    public List<ReformTactic> tactics = new();
    public List<SootheAct> soothe = new();

    // 客卿：每城花多少、接触添多少、隔几个月。观摩：每年每城花多少、每年添多少、去几年、至多同时几处。严守祖制：贵族消多少怨
    public float invite_cost = 12f, invite_gain = 12f, observe_cost = 5f, observe_gain = 6f, shun_relief = 6f;
    public int invite_wait = 24, observe_years = 5, observe_max = 2;

    // 募匠：一回推进几成、价钱是这几成科技点的几倍。挖匠师：每城花多少、成了推进几成、落下多少恶感、成算的底数与加减
    public float fund_share = 0.04f, fund_cost = 20f, poach_cost = 16f, poach_gain = 0.15f, poach_odds = 0.5f, poach_opinion = 0.003f, poach_wealth = 0.15f;
    public int fund_wait = 12, poach_goodwill = 10, poach_wait = 24;

    // 求学：同时在外几人；列几国、几人、几项；每城每年花多少；底数几年、时代每差一档加几年、封顶
    public int study_max = 4, study_hosts = 6, study_people = 3, study_techs = 6, study_years = 2, study_gap_years = 1, study_years_max = 6, study_age_min = 16, study_age_max = 36;
    public float study_cost = 6f;
    // 学成的底数、才智每一分添多少、时代每差一档减多少；不归的底数、每差一档添多少、对方好感每一分添多少、皇亲国戚打几折
    public float study_odds = 0.3f, study_intellect = 0.005f, study_gap_odds = 0.05f, study_stay = 0.04f, study_stay_gap = 0.05f, study_stay_opinion = 0.0008f, study_kin = 0.5f;
    // 学成推进几成、没学成也带回几成；带回那一国的想法(外来理念的接触度)；对方厌恶到多少就不收
    public float study_gain = 0.45f, study_half = 0.15f, study_ideology = 30f;
    public int study_hate = -60;
}

public static class TerminalReformRules
{
    private static TerminalReformConfig _config;

    public static TerminalReformConfig Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "TerminalReform.json");
                _config = JsonConvert.DeserializeObject<TerminalReformConfig>(File.ReadAllText(path)) ?? new TerminalReformConfig();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][手机制度] TerminalReform.json 读取失败，应对、安抚的办法空着：{exception.Message}");
                _config = new TerminalReformConfig();
            }
            _config.tactics ??= new List<ReformTactic>();
            _config.soothe ??= new List<SootheAct>();
            return _config;
        }
    }

    private static float Clamp(float value, float low, float high) => Math.Max(low, Math.Min(high, value));

    // 按城数算的花销：至少一两
    public static int Price(float perCity, int cities) => perCity <= 0f ? 0 : Math.Max(1, (int)Math.Round(perCity * Math.Max(1, cities)));

    // 再添一回让步：旧的过了期就从头算，没过期的往上加，封顶
    public static float Concede(TerminalReformConfig c, float standing, float add) => Clamp(Math.Max(0f, standing) + add, 0f, c.concession_max);

    // 推行只加到差一点：最后一步留给年终(那时才看够不够最短年限)
    public static float Push(float progress, float add) => Math.Max(progress, Math.Min(99f, progress + add));

    // 还要几年：照一年推得动多少算，不会少于最短年限；推不动的返回 -1
    public static int YearsLeft(float progress, float perYear, int elapsed, int minimum)
    {
        if (perYear <= 0.01f) return -1;
        return Math.Max(Math.Max(0, minimum - elapsed), (int)Math.Ceiling((100f - Clamp(progress, 0f, 100f)) / perYear - 0.0001f));
    }

    public static bool Alarming(TerminalReformConfig c, float radicalism, float threshold) => threshold > 0f && radicalism >= threshold * c.alarm_share;

    // 排队：添进去、已在就拿出来；满了返回 false
    public static bool Queue(List<string> queue, string id, int max)
    {
        if (queue.Remove(id)) return true;
        if (queue.Count >= max) return false;
        queue.Add(id);
        return true;
    }

    // 队里轮到谁：过时的(已施行、被取代)先销掉，取头一个开得了的；开不了的留着等
    public static string Next(List<string> queue, Func<string, bool> dead, Func<string, bool> ready)
    {
        queue.RemoveAll(id => string.IsNullOrEmpty(id) || dead(id));
        return queue.FirstOrDefault(ready);
    }

    public static bool Suits(SootheAct act, string social) => act.classes == null || act.classes.Length == 0 || act.classes.Contains(social);

    // 外制还要几年：接触度与年数都要够；perYear 为零(没来往)返回 -1
    public static int ContactYearsLeft(float exposure, int years, float needExposure, int needYears, float perYear)
    {
        int byYears = Math.Max(0, needYears - years);
        if (exposure >= needExposure) return byYears;
        if (perYear <= 0.01f) return -1;
        return Math.Max(byYears, (int)Math.Ceiling((needExposure - exposure) / perYear - 0.0001f));
    }

    // 挖匠师的成算：对方好感、两国府库(wealth 是本国府库是对方几倍)
    public static float PoachOdds(TerminalReformConfig c, float opinion, float wealth) =>
        Clamp(c.poach_odds + opinion * c.poach_opinion + Clamp(wealth - 1f, -1f, 1f) * c.poach_wealth, 0.05f, 0.9f);

    // 求学。gap：对方时代比本国高几档
    public static int StudyYears(TerminalReformConfig c, int gap) => Math.Min(c.study_years_max, c.study_years + Math.Max(0, gap) * c.study_gap_years);

    public static float StudyOdds(TerminalReformConfig c, int intellect, int gap) =>
        Clamp(c.study_odds + intellect * c.study_intellect - Math.Max(0, gap) * c.study_gap_odds, 0.1f, 0.92f);

    public static float StayOdds(TerminalReformConfig c, int gap, float opinion, bool kin) =>
        Clamp((c.study_stay + Math.Max(0, gap) * c.study_stay_gap + Math.Max(0f, opinion) * c.study_stay_opinion) * (kin ? c.study_kin : 1f), 0.01f, 0.6f);

    // 一趟的结局：先看归不归，再看学没学成；roll 都是 0~1
    public static string StudyEnd(float odds, float stay, float rollStay, float rollOdds) => rollStay < stay ? "stay" : rollOdds < odds ? "done" : "half";
}
