using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 东罗马的军区与圣像之争的规则(根目录 ThemeRules.json)。只认数，不碰世界对象；用在哪里见 ThemeSystem
public sealed class ThemeRules
{
    public bool enabled = true;
    // 一年几成设军区；边城军区一年长几分、打着仗再加几分、明君再加几分；不在边上的退几分
    public float found = 0.25f, growth = 7f, war_growth = 4f, wise_growth = 3f, fade = 4f;
    // 大地主：太平一年涨几分、打仗一年、明君一年加减几分；过了几分开始吞军田，满了一年吞几分
    public float estate_gain = 1.6f, estate_war = -0.8f, estate_wise = -3f, swallow_from = 25f, swallow = 9f;
    // 军区满了：多征几成兵、省几成饷、守城多几成
    public float levy = 0.25f, pay = 0.35f, defence = 0.2f;
    // 各军区平均到几分算盛、跌到几分改雇外兵；雇来的饷贵几成
    public float strong = 55f, weak = 30f, hired_pay = 1.25f;
    // 军区将军起兵：到几分才敢、一年几成(满了)、幼主在位乘几、两回隔几年；平定后那几城减几分
    public float revolt_at = 50f, revolt = 0.03f, revolt_minor = 2f, rebel_cut = 35f;
    public int revolt_rest = 15;
    // 禁圣像：一年几成、缺钱乘几、打着仗乘几、两回下令隔几年；没收几成现钱；起初几分紧张、一年涨几分、明君再加减、解禁后一年消几分；满了安定减几分
    public float ban = 0.012f, ban_need = 3f, ban_war = 2f, seize = 0.06f, strain_start = 30f, strain_gain = 3f, strain_wise = -1f, strain_fade = 6f, calm_loss = 8f;
    public int ban_rest = 30;
    // 恢复圣像：一年几成(紧张越高越多)、换了皇帝乘几；恢复后紧张减几分。禁着时与西边教会各国的好感减几、教会分裂的机会乘几
    public float restore = 0.02f, restore_new = 4f, restore_calm = 10f, schism = 1.8f;
    public int opinion = 30;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(100f, value));
    private static float Unit(float value) => Math.Max(0f, Math.Min(1f, value));

    public float Estate(float now, bool war, bool wise) => Clamp(now + (war ? estate_war : estate_gain) + (wise ? estate_wise : 0f));
    // 大地主一年吞掉多少军田
    public float Swallowed(float estate) => estate <= swallow_from ? 0f : (estate - swallow_from) / (100f - swallow_from) * swallow;
    public float Grow(float now, bool border, bool war, bool wise, float estate) =>
        Clamp(now + (border ? growth * (1f - now / 120f) + (war ? war_growth : 0f) + (wise ? wise_growth : 0f) : -fade) - Swallowed(estate));
    public float Levy(float theme) => 1f + levy * Clamp(theme) / 100f;
    public float Pay(float theme, bool hired) => (1f - pay * Clamp(theme) / 100f) * (hired ? hired_pay : 1f);
    public float Defence(float theme) => 1f + defence * Clamp(theme) / 100f;
    // 眼下该不该算改雇外兵：盛过才谈得上衰
    public bool Hired(bool now, float average, bool peaked) => now ? average < strong : peaked && average < weak;
    public float Revolt(float theme, bool minor, int rested) => theme < revolt_at || rested < revolt_rest ? 0f : Unit(revolt * (theme - revolt_at + 10f) / (110f - revolt_at) * (minor ? revolt_minor : 1f));
    public float Ban(bool poor, bool war, int rested) => rested < ban_rest ? 0f : Unit(ban * (poor ? ban_need : 1f) * (war ? ban_war : 1f));
    public float Strain(float now, bool banned, bool wise) => Clamp(now + (banned ? strain_gain + (wise ? strain_wise : 0f) : -strain_fade));
    public float Restore(float strain, bool changed) => Unit(restore * (1f + Clamp(strain) / 25f) * (changed ? restore_new : 1f));
    public float Calm(float strain) => -calm_loss * Clamp(strain) / 100f;

    public const string FileName = "ThemeRules.json";
    private static ThemeRules _config;

    public static ThemeRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ThemeRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][军区] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ThemeRules();
        }
    }
}
