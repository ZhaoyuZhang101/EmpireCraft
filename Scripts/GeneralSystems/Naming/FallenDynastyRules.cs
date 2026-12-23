using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 前朝之君与宗室的下场(用户 2026-12-22 "历史上有篡位抄家的""也有走禅让的"，问答选"受禅/篡弑/征服三路"、
// 受禅之后"看新君性情和前朝余威")。流程见 FallenDynastySystem；数值在根目录 FallenDynastyRules.json，算法只认数，不碰世界对象。
// 史实对照(只写在注释里)：
//   · 受禅后多不得善终：刘裕次年弑零陵王，萧道成、萧衍、陈霸先、宇文觉、杨坚都在一两年内弑了旧君，萧道成、杨坚连宗室一并诛尽；
//     曹丕待山阳公、司马炎待陈留王、北宋待柴氏终其天年。弑了旧君的多半另立疏属奉祀(杨坚立宇文洛为介国公)；
//   · 前朝宗室在外另立了朝廷、还有人拥戴，最容易招祸(刘裕弑晋恭帝，怕的是有人奉旧君复辟)。
public sealed class FallenDynastyRules
{
    // 受禅：封了旧君之后隔几个月定下场(至少、至多)
    public int fate_min_months = 6, fate_max_months = 30;
    // 受禅的新朝开局，王朝积弊至多多少(用户 2026-12-24 "压到40吧"，见 DynasticCycleSystem.OnDynastyChanged)
    public float abdication_strain_max = 40f;
    // 弑旧君的底数；弑了再连诛宗室的底数
    public float regicide_base = 0.45f, purge_base = 0.25f;
    // 新君资质：明君、暴君乘的倍数
    public float wise_factor = 0.4f, tyrant_factor = 1.5f;
    // 前朝余威：宗室在外另立了朝廷、宗室有人在别国为君，各加多少
    public float rival_court = 0.3f, kin_abroad = 0.1f;
    // 新君性情：特质加减(猜忌、残暴的多弑，恬淡、宽和的少弑)
    public Dictionary<string, float> traits = new()
    {
        ["paranoid"] = 0.25f, ["evil"] = 0.2f, ["psychopath"] = 0.2f, ["bloodlust"] = 0.15f, ["madness"] = 0.1f,
        ["savage"] = 0.1f, ["ambitious"] = 0.1f, ["deceitful"] = 0.1f,
        ["pacifist"] = -0.25f, ["content"] = -0.15f, ["honest"] = -0.1f
    };
    // 篡弑、民变入京诛宗室时，每人逃脱的机会
    public float escape = 0.15f;
    // 打下来的：同族、异族当场诛除宗室的机会；民变流寇入京，每个宗室男丁被杀的机会
    public float kin_purge = 0.1f, foreign_purge = 0.4f, bandit_kill = 0.85f;

    // 隔几个月定下场：roll 在 [0,1)
    public int FateMonths(float roll)
    {
        int low = Math.Max(1, fate_min_months), high = Math.Max(low, fate_max_months);
        return Math.Min(high, low + (int)Math.Floor(Math.Max(0f, roll) * (high - low + 1)));
    }

    // 受禅承接的王朝积弊：高过上限的压到上限，低的不动
    public float AbdicationStrain(float strain) => Math.Min(strain, Math.Max(0f, abdication_strain_max));

    // 新君性情：身上各项特质加起来
    public float Temper(IEnumerable<string> held)
    {
        float sum = 0f;
        if (held == null || traits == null) return sum;
        foreach (string trait in held)
            if (trait != null && traits.TryGetValue(trait, out float value)) sum += value;
        return sum;
    }

    private float Grade(bool wise, bool tyrant) => wise ? wise_factor : tyrant ? tyrant_factor : 1f;

    // 弑不弑旧君
    public float RegicideChance(bool wise, bool tyrant, float temper, bool rivalCourt, bool kinAbroad) =>
        Clamp01((regicide_base + temper + (rivalCourt ? rival_court : 0f) + (kinAbroad ? kin_abroad : 0f)) * Grade(wise, tyrant));

    // 弑了旧君，连不连诛宗室
    public float PurgeChance(bool wise, bool tyrant, float temper, bool rivalCourt) =>
        Clamp01((purge_base + temper + (rivalCourt ? rival_court : 0f)) * Grade(wise, tyrant));

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    public const string FileName = "FallenDynastyRules.json";
    private static FallenDynastyRules _config;

    public static FallenDynastyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<FallenDynastyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][前朝宗室] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new FallenDynastyRules();
        }
    }
}
