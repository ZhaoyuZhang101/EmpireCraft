using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 高寒高原之国怎么臣服、外来的军队上高原吃多大亏(用户 2026-12-18 以乌斯藏臣服明朝为例定)。
// 数值在根目录 PlateauRules.json；算法只认数，不碰世界对象(见 PlateauTributary)
public sealed class PlateauRules
{
    // 以城心那块地为中心、往外几块地的一片里，高寒高原占陆地几成算高原上的城(河谷里的城脚下不是高原格，按周边一片认)；
    // 不到这么多、但有几成的，是高原边上的门户
    public int window = 3;
    public float highland_share = 0.28f, gate_share = 0.06f;

    // 每年自愿来朝的机会：底数，加正统(从 legitimacy_floor 到 100 逐步加满)，加门户(每座一份，至多 gate_most 座)
    public float base_chance = 0.02f, legitimacy_chance = 0.16f, gate_chance = 0.08f;
    public int gate_most = 2, legitimacy_floor = 40;
    // 宗主国力至少是它的几倍
    public float power_lead = 2f;

    // 每年纳贡时的离心：正统低于 legitimacy_floor 的越低越多，回赐断了另加；守着门户的少些。满 1 就不再来朝
    public float estrange_low = 0.15f, estrange_cut = 0.25f, gate_hold = 0.05f;

    // 打下来的设羁縻，至多几座城的国；再大的照一般的仗割地、称臣
    public int jimi_cities = 12;

    // 外来的军队：进攻时每月另掉的组织度、推进快慢的倍数；到了这个科技时代减轻
    public float outsider_org = 3f, outsider_pace = 0.5f;
    public int modern_tier = 8;
    public float modern_factor = 0.5f;

    public bool Highland(float share) => share >= highland_share;
    public bool Gate(float share) => share >= gate_share && share < highland_share;

    public float SubmitChance(int legitimacy, int gates)
    {
        if (legitimacy < legitimacy_floor) return 0f;
        float merit = Math.Min(1f, (legitimacy - legitimacy_floor) / Math.Max(1f, 100f - legitimacy_floor));
        return base_chance + legitimacy_chance * merit + gate_chance * Math.Min(gate_most, Math.Max(0, gates));
    }

    public float Estrange(int legitimacy, int gates, bool cut)
    {
        float value = cut ? estrange_cut : 0f;
        if (legitimacy < legitimacy_floor) value += estrange_low * (legitimacy_floor - legitimacy) / Math.Max(1f, legitimacy_floor);
        return value <= 0f ? 0f : Math.Max(0f, value - (gates > 0 ? gate_hold : 0f));
    }

    public float OrgLoss(int tier) => outsider_org * (tier >= modern_tier ? modern_factor : 1f);

    public const string FileName = "PlateauRules.json";
    private static PlateauRules _config;

    public static PlateauRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<PlateauRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][高原] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new PlateauRules();
        }
    }
}
