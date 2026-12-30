using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 异端与宗教裁判的规则(根目录 HeresyRules.json)。只认数，不碰世界对象；用在哪里见 HeresySystem
public sealed class HeresyRules
{
    public bool enabled = true;
    // 每年几成机会冒出一支、同一教会两支至少隔几年、同时至多几支、起头那城信众几成
    public float rise_chance = 0.08f, seed = 0.2f;
    public int rise_gap = 20, most = 2;
    // 冒在哪：有大学、有特许市镇、正闹大疫的城更容易；教会分裂时更容易
    public float school_appeal = 2.5f, town_appeal = 1.5f, plague_appeal = 1.6f, schism_rise = 1.6f;
    // 信众每年长多少，教会布道每年拉回多少(随教权)，至多几成
    public float grow = 0.07f, school_grow = 1.3f, shelter_grow = 1.4f, preach = 0.03f, strength_most = 0.9f;
    // 传到邻城：机会、上限、每支每年至多几城；设了宗教裁判的只剩几成
    public float spread = 0.18f, spread_most = 0.3f, trial_spread = 0.35f;
    public int cities_per_year = 3;
    // 宗教裁判每年压下几成；境内异端占到多少、每年几成机会设；绝迹几年后撤；占到多少、几成机会改而庇护；下旨定的几年内不改
    public float trial_cut = 0.05f, open_share = 0.06f, open_chance = 0.12f, shelter_share = 0.2f, shelter_chance = 0.04f;
    public int close_years = 10, decree_years = 30;
    // 安定度：异端多的、正在审的各扣多少；设了宗教裁判的国家大学出人只剩几成；每户罚没多少
    public float stability = 6f, trial_stability = 5f, scholar = 0.5f, seize_household = 2f;
    // 信众几成起有人外逃、逃走几成人口；几成起会举事、每年几成机会
    public float flee_from = 0.25f, flee_share = 0.03f, revolt_from = 0.45f, revolt_chance = 0.12f;
    // 庇护异端：每年损教权多少；几年后、教权多少时可能遭绝罚；几年后、境内占几成、教权多少时遭圣战；圣战打赢后信众只剩几成
    public float shelter_authority = 0.5f, ban_chance = 0.15f, ban_authority = 45f, crusade_share = 0.2f, crusade_authority = 50f, crusade_left = 0.35f;
    public int ban_years = 2, crusade_years = 3;
    // 宗教改革：传了几年、占了几城的能催它提早(单凭异端催出来的，机会只有别的缘由的几成)；改革者更可能出在异端多的城；改革一起，几成以上的城跟着改奉，至多几城
    public int ripe_years = 60, ripe_cities = 8, convert_most = 6;
    public float spark_weight = 3f, spark_boost = 1.5f, spark_early = 0.3f, convert_from = 0.4f;

    private static float Clamp(float value, float least, float most) => Math.Min(most, Math.Max(least, value));

    // 教权越低越压不住
    private static float Slack(float authority) => 1.4f - Clamp(authority, 0f, 100f) / 100f;

    public bool Rises(float authority, bool schism, int active, float yearsSince, float roll) =>
        active < most && yearsSince >= rise_gap && roll < rise_chance * Slack(authority) * (schism ? schism_rise : 1f);

    // far：离圣地多远(0 到 1)
    public float Appeal(int people, bool school, bool town, bool plague, float far) =>
        (float)Math.Sqrt(Math.Max(1, people)) * (school ? school_appeal : 1f) * (town ? town_appeal : 1f) * (plague ? plague_appeal : 1f) * (1f + Clamp(far, 0f, 1f));

    // reach：宗教裁判管不管得到(0 到 1，见 Reach)
    public float Next(float strength, float authority, bool school, int stance, float reach)
    {
        float next = strength + grow * (1f - strength) * Slack(authority) * (school ? school_grow : 1f) * (stance == 2 ? shelter_grow : 1f)
                     - preach * Clamp(authority, 0f, 100f) / 100f;
        if (stance == 1) next = strength - trial_cut * reach;
        return next < 0.02f ? 0f : Clamp(next, 0f, strength_most);
    }

    // 王权低的，领主挡着，宗教裁判使不上劲
    public float Reach(float power) => 0.4f + 0.6f * Clamp(power, 0f, 100f) / 100f;

    public bool Spreads(float around, int stance, float roll) =>
        roll < Math.Min(spread_most, spread * around) * (stance == 1 ? trial_spread : stance == 2 ? shelter_grow : 1f);

    public bool Opens(float share, float authority, bool pious, bool see, bool quarrel, float roll) =>
        share >= open_share && roll < open_chance * Clamp(authority, 0f, 100f) / 60f * (pious ? 1.6f : 1f) * (see ? 3f : 1f) * (quarrel ? 0.25f : 1f);

    // quarrel：正遭绝罚或与教廷争叙任权
    public bool Shelters(float share, bool pious, bool quarrel, float roll) =>
        !pious && share >= shelter_share * (quarrel ? 0.5f : 1f) && roll < shelter_chance * (quarrel ? 2f : 1f);

    public bool Closes(float quietYears) => quietYears >= close_years;
    public bool Bans(float years, float authority, float roll) => years >= ban_years && authority >= ban_authority && roll < ban_chance;
    public bool Crusades(float years, float share, float authority) => years >= crusade_years && share >= crusade_share && authority >= crusade_authority;
    public float Unrest(float strength, bool trial) => strength <= 0f ? 0f : strength * stability + (trial ? trial_stability : 0f);
    public bool Revolts(float strength, float roll) => strength >= revolt_from && roll < revolt_chance;
    public bool Ripe(float years, int cities) => years >= ripe_years && cities >= ripe_cities;
    public float SparkWeight(float strength) => 1f + spark_weight * strength;

    public const string FileName = "HeresyRules.json";
    private static HeresyRules _config;

    public static HeresyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<HeresyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][异端] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new HeresyRules();
        }
    }
}
