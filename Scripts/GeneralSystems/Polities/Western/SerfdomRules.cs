using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 农奴的算术(根目录 SerfdomRules.json)，只认数，不碰世界对象。用在 SerfdomSystem
public sealed class SerfdomRules
{
    public const int Wait = 0, Loosen = 1, Harden = 2;

    public bool enabled = true;
    // 农奴该占几成：底数 × 特许状几档的折扣，富城少、领主私兵多则多、国内市镇多则少，至多 most
    public float @base = 0.6f;
    public float[] charter_factor = { 1f, 0.5f, 0.15f, 0f };
    public float wealth_cut = 0.3f, private_add = 0.3f, town_cut = 0.4f, most = 0.85f;
    // 每年往应有之数靠多少；没了庄园、废了农奴制的城每年放多少
    public float step = 0.04f, free_step = 0.15f;
    // 领主每年从民间收的劳役代金；国王少收的商税；出生率少几成(都按农奴占比折)
    public float dues_share = 0.04f, king_loss = 0.25f, birth_loss = 0.15f;
    // 逃进特许市镇：每年的机会、走几成人、逃了以后怨气降多少、人手更缺多少
    public float flee_chance = 0.35f, flee_share = 0.03f, flee_calm = 5f, flee_short = 0.05f;
    // 大疫每月按疫势添的人手短缺，每年自己补回多少
    public float plague_short = 0.08f, short_fade = 0.08f;
    // 人手缺到这里，领主要拿主意：减租还是收紧；几年内只拿一回
    public float decide_at = 0.2f, decide_years = 8f;
    public float harden_base = 0.5f, harden_private = 0.7f, harden_towns = 1.5f;
    public float loosen_bond = 0.15f, harden_bond = 0.1f, bond_limit = 0.4f, loosen_calm = 20f, harden_anger = 30f;
    // 怨气该有多少：占比、缺人、苛政；每年往那儿走几点；到 rise_at 每年有机会起事
    public float anger_share = 55f, anger_short = 15f, anger_burden = 0.3f, anger_step = 4f;
    public float rise_at = 50f, rise_chance = 0.25f, rise_fervor = 0.3f, rise_left = 25f, rise_gap_years = 4f;

    // 城的安定度低于这里农奴才起得来(反的是领主，不必等到整城离心的那条线)
    public float rise_stability = 60f;
    // 怨气过了 unrest_from，每一点扣多少安定度
    public float unrest_from = 30f, unrest = 0.8f;

    private static float Clamp(float value, float low, float high) => Math.Max(low, Math.Min(high, value));

    private static float Step(float now, float to, float step) => now < to ? Math.Min(to, now + step) : Math.Max(to, now - step);

    // towns：受过特许的市镇占几成城；bond：历次减租、收紧攒下来的
    public float Target(int charter, float wealth, float lords, float towns, float bond)
    {
        float factor = charter_factor[Math.Max(0, Math.Min(charter_factor.Length - 1, charter))];
        return Clamp((@base - wealth_cut * Clamp(wealth, 0f, 1f) + private_add * lords - town_cut * towns + bond) * factor, 0f, most);
    }

    public float Next(float share, float target, bool bound) => bound ? Step(share, target, step) : Math.Max(0f, share - free_step);

    public float Dues(float share) => dues_share * share;
    public float KingFactor(float share) => 1f - king_loss * share;
    public float BirthFactor(float share) => 1f - birth_loss * share;
    public float FleeChance(float share) => flee_chance * share;
    public float FleeShare(float share) => flee_share * share;

    public float Shorter(float shortage, float plague) => Clamp(shortage + plague_short * plague, 0f, 1f);

    // 人手缺了以后领主怎么办。市镇多，农奴有处可去，只好减租；领主兵强、没有市镇，就锁得更紧
    public int Decide(float shortage, float years, float lords, float towns, float roll)
    {
        if (shortage < decide_at || years < decide_years) return Wait;
        return roll < Clamp(harden_base + harden_private * lords - harden_towns * towns, 0.1f, 0.9f) ? Harden : Loosen;
    }

    public float Bond(float bond, int choice) =>
        Clamp(bond + (choice == Loosen ? -loosen_bond : choice == Harden ? harden_bond : 0f), -bond_limit, bond_limit);

    public float Anger(float anger, float share, float shortage, float burden, bool settle = false) =>
        Clamp(Step(anger, share <= 0f ? 0f : anger_share * share + anger_short * shortage + anger_burden * burden, settle ? 100f : anger_step), 0f, 100f);

    // 今年起事几成机会；gap：本国上回农奴起事过了几年
    public float RiseChance(float anger, float gap) =>
        anger < rise_at || gap < rise_gap_years ? 0f : rise_chance * (1f + (anger - rise_at) / 25f);

    public float Unrest(float anger) => Math.Max(0f, anger - unrest_from) * unrest;

    public static int Grade(float anger) => anger >= 50f ? 2 : anger >= 35f ? 1 : 0;

    public const string FileName = "SerfdomRules.json";
    private static SerfdomRules _config;

    public static SerfdomRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<SerfdomRules>(File.ReadAllText(path), new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][农奴] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new SerfdomRules();
        }
    }
}
