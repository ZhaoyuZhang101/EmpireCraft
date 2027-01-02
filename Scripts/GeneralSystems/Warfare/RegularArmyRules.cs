using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 正规军与一般军队的数(用户 2027-01-02 "要做出职业军队与一般军队的区别")：根目录 RegularArmyRules.json。算法只认数，不碰世界对象。
//   · 操练 0~100：正规军练满战力是没练过的三倍；镇军、诸侯军这类一般军队只练个大概，征召的不练；
//   · 正规军领双饷，钱不够时先发正规军，缺口先落在别的军上；
//   · 欠正规军的饷，怨气一月月攒，过了线就可能兵变(见 RegularArmy.Unrest)。
public sealed class RegularArmyRules
{
    public enum Grade { Levy, Line, Hired, Regular }

    public bool enabled = true;
    // 练满多几倍战力(2 = 三倍)；一般军队、佣兵与骑士团最多练到多少
    public float power_full = 2f, line_cap = 12f, hired_cap = 40f;
    // 每月涨多少(太平、打仗)、养兵之制废了每月落多少、全欠饷每月落多少
    public float drill_peace = 2.5f, drill_war = 1f, drill_decay = 0.2f, drill_unpaid = 3f;
    // 开局已编成的、旧存档的、新编的正规军从多少起；补一个新兵抵几个人冲淡；废了常备之制、散到这以下就不算正规军了
    public float drill_open = 70f, drill_old_save = 60f, drill_new = 10f, recruit_weight = 0.7f, disband_drill = 15f;
    // 练满的交战少掉几成组织度；军饷倍数
    public float org_saving = 0.2f, regular_pay = 2f;
    // 征召营至少多少人才成营；打满几个月还没有正规军的，择一营精壮编成正规军
    public float levy_least = 100f;
    public int promote_months = 24;
    // 思归：离家多远算在外；征召的、一般的各几个月后起，每月压多少组织度上限、至多压多少
    public float sick_zones = 6f, sick_step = 3f, sick_most = 25f;
    public int sick_levy = 8, sick_line = 18;
    // 怨气：全欠一月涨、发足一月消；过了线每月的兵变机会(怨气满时)；多少人以上才闹得起来
    public float grudge_unpaid = 12f, grudge_paid = 8f, grudge_line = 50f, grudge_chance = 0.15f, mutiny_men = 500f;
    // 别家争取：成数、每人犒赏、敌国与不听调的军阀多几倍机会；自立的成数
    public float court_chance = 0.6f, court_bounty = 0.5f, court_foe = 3f, court_warlord = 2f, court_zones = 40f, secede_chance = 0.6f;
    // 就地哗变：抢走国库几成、扰民多凶、逃散几成；闹过以后别的军消多少气
    public float loot_treasury = 0.25f, loot_abuse = 1f, loot_desert = 0.2f, calm_after = 40f;

    public float Cap(Grade grade) => grade switch
    {
        Grade.Regular => 100f,
        Grade.Hired => hired_cap,
        Grade.Line => line_cap,
        _ => 0f
    };

    public float Power(float drill) => enabled ? 1f + power_full * Clamp(drill, 0f, 100f) / 100f : 1f;

    public float OrgLoss(float drill) => enabled ? 1f - org_saving * Clamp(drill, 0f, 100f) / 100f : 1f;

    // 过一个月：short 欠了几成饷，sustained 还有常备之制撑着(别处投来的正规军没有，只慢慢生疏)
    public float NextDrill(float drill, float cap, bool war, float shorted, bool sustained)
    {
        if (shorted > 0.05f) return Math.Max(0f, drill - drill_unpaid * Clamp(shorted, 0f, 1f));
        if (!sustained) return Math.Max(0f, Math.Min(drill, cap) - drill_decay);
        if (drill >= cap) return Math.Max(cap, drill - drill_decay * 5f);
        return Math.Min(cap, drill + (war ? drill_war : drill_peace));
    }

    public float Dilute(float drill, float before, float added) =>
        added <= 0f || before < 1f ? drill : drill * before / (before + added * recruit_weight);

    public float Blend(float a, float menA, float b, float menB) =>
        menA + menB <= 0f ? Math.Max(a, b) : (Math.Max(0f, a) * menA + Math.Max(0f, b) * menB) / (menA + menB);

    // 缺口先落在一般军队上，还补不齐才欠正规军的。share 正规军的饷占几成；返回两边各欠几成
    public (float regular, float rest) Split(float shortfall, float share)
    {
        shortfall = Clamp(shortfall, 0f, 1f);
        share = Clamp(share, 0f, 1f);
        if (!enabled || share <= 0f || share >= 1f) return (shortfall, shortfall);
        float rest = Math.Min(1f, shortfall / (1f - share));
        return (Clamp((shortfall - rest * (1f - share)) / share, 0f, 1f), rest);
    }

    // 战时正规军不扩编：超出员额的归征召营。quota 员额，full 照兵额算出来的满编
    public (float kept, float spill) Hold(float full, float quota) =>
        quota <= 0f || full <= quota ? (full, 0f) : (quota, full - quota);

    public float Homesick(Grade grade, int months)
    {
        int from = grade == Grade.Levy ? sick_levy : grade == Grade.Line ? sick_line : int.MaxValue;
        return !enabled || months <= from ? 0f : Math.Min(sick_most, (months - from) * sick_step);
    }

    public float NextGrudge(float grudge, float shorted) =>
        Clamp(shorted > 0.05f ? grudge + grudge_unpaid * shorted : grudge - grudge_paid, 0f, 100f);

    public float MutinyChance(float grudge) =>
        !enabled || grudge < grudge_line ? 0f : grudge_chance * (0.2f + 0.8f * (grudge - grudge_line) / Math.Max(1f, 100f - grudge_line));

    private static float Clamp(float value, float least, float most) => value < least ? least : value > most ? most : value;

    public const string FileName = "RegularArmyRules.json";
    private static RegularArmyRules _config;

    public static RegularArmyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<RegularArmyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][正规军] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new RegularArmyRules();
        }
    }
}
