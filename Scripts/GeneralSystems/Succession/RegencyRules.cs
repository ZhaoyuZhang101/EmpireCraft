using System;
using System.IO;
using EmpireCraft.Scripts.Data;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方王国幼主与摄政的规则(根目录 RegencyRules.json)。只认数，不碰世界对象；用在哪里见 RegencySystem
public sealed class RegencyRules
{
    public bool enabled = true;
    // 争摄政的分量：太后、宗亲、大贵族的底子；自己有城的加几分；每一点名望加几分、至多几分；私兵占全国私兵几成乘几分
    public float mother_base = 45f, kin_base = 35f, lord_base = 18f, landed = 10f, renown_weight = 0.02f, renown_cap = 20f, troops_weight = 30f;
    // 势力：起头几分，每年长几分(太后、宗亲、大贵族)；有野心的、安分的、有等级会议看着的各乘几倍；
    // 每一分势力压低几分王权；势力满时每年支走国库几成
    public float grip_start = 15f, ambition = 1.5f, modest = 0.5f, council = 0.5f, power_weight = 0.12f, skim = 0.08f;
    public float[] growth = { 3f, 5f, 7f };
    // 宗亲摄政势力到了几分，每年几成机会自己戴上王冠
    public float usurp_grip = 55f, usurp_chance = 0.04f;
    // 幼主成年时摄政不还政的机会：底子(太后、宗亲、大贵族)、势力过半后每一分加几成、有野心加几成；至多赖几年
    public float[] refuse_base = { 0.05f, 0.25f, 0.3f };
    public float refuse_grip = 0.006f, refuse_ambition = 0.2f;
    public int overdue_years = 6;
    // 国王夺回大权几成能成：底子、王权过半后每一分、摄政势力过半后每一分、明君与庸主加减；没人催时每年几成机会动手
    public float strike_base = 0.35f, strike_power = 0.006f, strike_grip = 0.004f, strike_able = 0.15f, strike_weak = 0.15f, strike_yearly = 0.5f;
    // 成了涨几分王权，败了跌几分、摄政再涨几分势力；失势的摄政有城有兵，几成机会起兵
    public float strike_won_power = 8f, strike_lost_power = 4f, strike_lost_grip = 8f, rise_chance = 0.6f;
    // 摄政起兵：国王赢了涨几分王权，输了跌几分
    public float war_won_power = 10f, war_lost_power = 20f;

    private static float At(float[] values, int kind) => values == null || values.Length == 0 ? 0f : values[Math.Max(0, Math.Min(values.Length - 1, kind))];
    private static float Clamp(float value, float low, float high) => Math.Max(low, Math.Min(high, value));

    public float Weight(int kind, int renown, bool land, float troops) =>
        (kind == RegencyState.Mother ? mother_base : kind == RegencyState.Kin ? kin_base : lord_base) + (land ? landed : 0f) +
        Math.Min(renown_cap, Math.Max(0, renown) * renown_weight) + Clamp(troops, 0f, 1f) * troops_weight;

    public float Grow(float grip, int kind, bool ambitious, bool meek, bool watched) => Clamp(grip + At(growth, kind) *
        (ambitious ? ambition : meek ? modest : 1f) * (watched ? council : 1f), 0f, 100f);

    // 本年支走多少
    public long Skim(float grip, long treasury) => treasury <= 0L ? 0L : (long)Math.Round(treasury * (double)skim * Clamp(grip, 0f, 100f) / 100d);

    public float Usurp(int kind, float grip, bool ambitious) => kind != RegencyState.Kin || grip < usurp_grip ? 0f : usurp_chance * (ambitious ? 2f : 1f);

    public float Refuse(int kind, float grip, bool ambitious) =>
        Clamp(At(refuse_base, kind) + (grip - 50f) * refuse_grip + (ambitious ? refuse_ambition : 0f), 0f, 0.85f);

    // quality：1 明君，-1 庸弱昏聩之君，0 其余
    public float Strike(float power, float grip, int quality) => Clamp(strike_base + (power - 50f) * strike_power - (grip - 50f) * strike_grip +
        (quality > 0 ? strike_able : quality < 0 ? -strike_weak : 0f), 0.05f, 0.9f);

    public const string FileName = "RegencyRules.json";
    private static RegencyRules _config;

    public static RegencyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<RegencyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][摄政] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new RegencyRules();
        }
    }
}
