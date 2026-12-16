using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 近代国策与近代外交的数值(用户 2026-12-13 "现代的部分有没有要补充和优化的""国家外交也要现代化")，都在模组根目录 ModernRules.json。
// 缺哪项按下面的默认值。花费一律是"一档福利一年的开支"的倍数(见 ConstitutionalEconomySystem.GetWelfareAnnualCost)，大国小国同一把尺子

// 三项国策各 0~3 档(见 NationalProgramSystem)：数组下标就是档数
public sealed class ProgramRules
{
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] arms_cost = { 0f, 0.5f, 1f, 1.8f };
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] space_cost = { 0f, 1f, 1.8f, 2.8f };
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] air_cost = { 0f, 0.5f, 1f, 1.8f };
    // 军备每档：平时兵源多征几成、军费多拨几成、火力多几成
    public float arms_pool = 0.04f, arms_budget = 0.04f, arms_fire = 0.03f;
    // 航天每档一年走多少(满百走完一步)
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] space_progress = { 0f, 20f, 32f, 42f };
    // 走哪一步(下标 = 卫星、载人、登月，第 0 项不用)要难几倍；国力照大国的平均比，小国按比例慢下来
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] space_effort = { 1f, 1f, 1.8f, 3f };
    // 空军每档：制空的力量多几成
    public float air_power = 0.2f;
    // 亲自定过的档，当局几年内不改
    public int hold_years = 10;
    // 库里至少留够几年的花费才敢加一档
    public float reserve_years = 3f;
}

// 制裁、入盟、峰会、援助(见 WorldOrderSystem.Statecraft、ForeignAidSystem)
public sealed class StatecraftRules
{
    // 一国单方面的制裁：几年、对方的好感
    public int sanction_years = 8, sanction_opinion = -35;
    // 自己退出阵营后几年内不再入盟
    public int aloof_years = 15;
    // 峰会：紧张降多少、两次之间隔几年、对方肯来的紧张下限
    public float summit_relief = 18f, summit_relief_hot = 26f;
    public int summit_gap_years = 4;
    public float summit_min_tension = 35f;
    // 援助：经济、军事每年送多少(倍数)与几年；贷款一次给多少、几年还清、利息
    public float aid_economic = 0.6f, aid_military = 0.8f, loan_amount = 4f, loan_interest = 0.25f;
    public int aid_years = 5, loan_years = 10;
    // 受援国对援助国的好感；军事援助加的火力；赖账后的好感
    public int aid_economic_opinion = 20, aid_military_opinion = 25, loan_opinion = 10, default_opinion = -30;
    public float aid_fire = 0.08f;
    // 当局每年拿主意的机会：制裁死对头、援助盟友、开峰会
    public float ai_sanction_chance = 0.05f, ai_aid_chance = 0.15f, ai_summit_chance = 0.2f;
    public int ai_sanction_opinion = -80;
}

// 邦交与承认(见 EnvoySystem)
public sealed class EnvoyRules
{
    // 断交、未建交、代办、大使、盟好各自给双方的好感
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public int[] opinion = { -30, -8, 0, 8, 18 };
    // 对方好感到多少才肯升到这一级(下标同上)
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public int[] accept = { -999, -80, -50, 0, 60 };
    // 当局：好感低于这些就把大使召回、断交
    public int recall_below = -70, sever_below = -150;
    public float sever_chance = 0.4f;
    public int hold_years = 10;
    // 承认：几年后各国自然认下；过了几成国家承认就算立足；每年承认的机会(理念相近、寻常、相左)
    public int recognition_years = 15;
    public float recognition_share = 0.6f, recognise_close = 0.6f, recognise_normal = 0.3f, recognise_far = 0.06f;
    public int recognised_mandate = 5, unrecognised_opinion = -12;
}

// 条约(见 TreatySystem)：数组下标 = 互不侵犯、共同防御、贸易、驻军、军控
public sealed class TreatyRules
{
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public int[] years = { 10, 10, 15, 10, 8 };
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public int[] opinion = { 8, 20, 10, 6, 12 };
    // 最低要几级邦交才谈得了
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public int[] level = { 2, 3, 2, 3, 2 };
    // 对方本来有几分愿意(满 agree_at 便签)
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public int[] base_will = { 30, 4, 30, -2, 10 };
    public int agree_at = 50;
    // 加价：每加一档添几分愿意、花多少(倍数)
    public int price_will = 8, price_max = 5;
    public float price_cost = 0.5f;
    // 贸易：每年各得多少(倍数，照小的一方算)；驻军：每年付东道国多少，东道国民情每年添多少
    public float trade_gain = 0.35f, base_rent = 0.4f, base_unrest = 1.5f;
    // 军控：每年紧张降多少，军备至多几档
    public float arms_cooling = 3f;
    public int arms_cap = 1;
    // 当局至多在几国驻军
    public int ai_bases = 6;
    // 撕毁：对方记恨多少、几年；别国的戒心
    public int breach_grudge = -40, breach_years = 20, breach_distrust = -12;
    // 当局每年提约的机会；好感低于多少便撕
    public float ai_chance = 0.1f;
    public int ai_denounce_below = -90;
}

// 危机(见 CrisisSystem)
public sealed class CrisisRules
{
    // 每一步给几个月
    public int step_months = 4;
    // 退让的机会：底数、每一阶、国力悬殊、对方有核而己方没有、己方正有别的仗、公会制裁中
    public float yield_base = 0.06f, yield_stage = 0.04f, yield_power = 0.5f, yield_nuclear = 0.25f, yield_busy = 0.2f, yield_sanctioned = 0.1f;
    // 有核的对有核的：到了对峙这一阶，各让一步的机会
    public float mutual_compromise = 0.6f;
    // 调停谈成的机会；有热线时每一步自行和缓的机会
    public float mediate_chance = 0.5f, hotline_chance = 0.15f;
    // 自己出钱拉热线(倍数，同援助、条约加价的算法)
    public float hotline_cost = 0.5f;
    // 得遂、退让的正统；退让的民情；记恨；赔款(倍数)
    public int win_mandate = 4, lose_mandate = -6, grudge = -20, grudge_years = 15;
    public float lose_unrest = 6f, indemnity = 1.5f;
    // 冷战双方：升一阶、有人退让紧张变多少
    public float stage_tension = 3f, settle_tension = -8f;
    // 没有冷战的近代国家每年起危机的机会与好感门槛；同一对国家几年内不再起
    public float ai_chance = 0.03f;
    public int ai_opinion = -60, gap_years = 8, max_active = 3;
}

// 公会表决(见 WorldOrderSystem.Motions)
public sealed class LeagueRules
{
    public int seats = 5, vote_months = 4;
    public float majority = 0.666f;
    // 倾向过了多少才投赞成、反对
    public int lean = 10;
    // 拉一票：添几分、花多少(倍数)
    public int canvass = 30;
    public float canvass_cost = 0.25f;
    public int condemn_mandate = -5, condemn_opinion = -12, sanction_years = 10, peace_years = 10;
    // 停火案通过后打仗的一方肯听的机会
    public float comply = 0.6f;
    public float ai_chance = 0.5f;
    public int history = 24;
}

// 谍报(见 IntelSystem)：数组下标 = 窃密、扶植、策反、舆论、破坏、接应
public sealed class IntelRules
{
    public float station_cost = 0.3f;
    // 每年根底长多少；大使馆在添多少；满多少
    public float growth = 14f, embassy_growth = 8f;
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] need = { 20f, 30f, 45f, 15f, 40f, 25f };
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] chance = { 0.4f, 0.35f, 0.25f, 0.45f, 0.3f, 0.35f };
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] expose = { 0.25f, 0.3f, 0.35f, 0.15f, 0.4f, 0.2f };
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public float[] cost = { 0.4f, 0.8f, 1f, 0.3f, 0.6f, 0.4f };
    public int op_months = 8;
    // 成效
    public float steal_progress = 0.3f, fund_organisation = 14f, turn_autonomy = 18f, propaganda = 8f, sabotage_space = 18f, sabotage_money = 0.8f, defect_progress = 14f;
    // 败露：对方记恨、根底剩几成、两边盟主之间紧张
    public int grudge = -18, grudge_years = 10;
    public float blown_keep = 0.4f, tension = 5f;
    public int ai_opinion = -30, ai_stations = 3;
    public float ai_chance = 0.45f;
}

public sealed class ModernRulesConfig
{
    public ProgramRules programs = new();
    public StatecraftRules statecraft = new();
    public EnvoyRules envoys = new();
    public TreatyRules treaties = new();
    public CrisisRules crises = new();
    public LeagueRules league = new();
    public IntelRules intel = new();
}

public static class ModernRules
{
    public const string FileName = "ModernRules.json";
    private static ModernRulesConfig _config;

    public static ModernRulesConfig Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                _config = File.Exists(path) ? JsonConvert.DeserializeObject<ModernRulesConfig>(File.ReadAllText(path)) : null;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][近代] {FileName} 读取失败，按默认规则：{exception.Message}");
                _config = null;
            }
            _config ??= new ModernRulesConfig();
            _config.programs ??= new ProgramRules();
            _config.statecraft ??= new StatecraftRules();
            _config.envoys ??= new EnvoyRules();
            _config.treaties ??= new TreatyRules();
            _config.crises ??= new CrisisRules();
            _config.league ??= new LeagueRules();
            _config.intel ??= new IntelRules();
            return _config;
        }
    }

    public static void Reload() => _config = null;

    public static ProgramRules Programs => Config.programs;
    public static StatecraftRules Statecraft => Config.statecraft;

    // 按档取值：档数越过数组的取最后一项
    public static float At(float[] steps, int level) => steps == null || steps.Length == 0 ? 0f : steps[Math.Max(0, Math.Min(steps.Length - 1, level))];

    // 一档福利一年的开支：各项花费都照它的倍数算
    public static int Cost(Layer.Empire empire, float times) =>
        times <= 0f ? 0 : Math.Max(3, (int)Math.Round(Math.Max(10, ConstitutionalEconomySystem.GetWelfareAnnualCost(empire, 1)) * times));
}
