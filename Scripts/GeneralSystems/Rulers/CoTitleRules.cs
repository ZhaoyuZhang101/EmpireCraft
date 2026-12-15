using System;
using System.Collections.Generic;
using System.IO;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 兼领称号的规则(CoTitleRules.json，模组根目录)：一位君主在本号之外兼领另一圈政权的共主之号。一条规则一个称号
public sealed class CoTitleRule
{
    public string id = "";
    // 称号、那一圈政权的叫法(语言键)
    public string name_key = "";
    public string sphere_key = "";
    // 谁能兼领：帝国的风俗文化要有/不能有的政治特性(空 = 不限)
    public string holder_trait = "";
    public string holder_not_trait = "";
    // 只有这些文化一族的帝国能兼领(空 = 不限)：称号的叫法是照这一族的说法起的
    public List<string> holder_kin = new();
    // 被兼领的那一圈：本国文化带这个政治特性的政权
    public string sphere_trait = "";
    // 共上尊号：够得着的那一圈政权里臣服的至少几家、占几成；要不要没有别的共主(那一圈里自立的帝国)；正统门槛
    public int min_subjects = 2;
    public float min_share = 0.5f;
    public int min_legitimacy = 60;
    public bool no_rival_paramount = true;
    // 臣服的不到这个占比，称号失去
    public float lose_share = 0.34f;
    // 效果：离心(朝贡退出倾向、羁縻叛去机会)乘几；那一圈的劫掠联盟不以它为目标；打仗时臣服诸部从征；那一圈文化的地不算异族之地
    public float leave_factor = 0.4f;
    public bool raid_immunity = true;
    public bool levy = true;
    // 号在时新成的军里几成是从臣服诸部征来的骑兵(0 = 不征)
    public float levy_cavalry = 0.25f;
    public bool foreign_exempt = true;
    // 换代：新君正统到这个数、臣服的还够数就重新获认；满几年没获认就失去，臣服诸部的退出倾向各加多少
    public int confirm_legitimacy = 60;
    public int grace_years = 3;
    public float lapse_disaffection = 0.5f;
}

public sealed class CoTitleRulesConfig
{
    public List<CoTitleRule> titles = new();
}

public static class CoTitleRules
{
    public const string FileName = "CoTitleRules.json";
    private static CoTitleRulesConfig _config;

    public static List<CoTitleRule> Titles
    {
        get
        {
            if (_config != null) return _config.titles;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                _config = File.Exists(path) ? JsonConvert.DeserializeObject<CoTitleRulesConfig>(File.ReadAllText(path)) : null;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][兼领] {FileName} 读取失败，按默认规则：{exception.Message}");
                _config = null;
            }
            _config ??= Default();
            _config.titles ??= new List<CoTitleRule>();
            _config.titles.RemoveAll(rule => rule == null || string.IsNullOrWhiteSpace(rule.id) || string.IsNullOrWhiteSpace(rule.sphere_trait));
            return _config.titles;
        }
    }

    public static CoTitleRule Get(string id)
    {
        foreach (CoTitleRule rule in Titles)
            if (rule.id == id) return rule;
        return null;
    }

    public static void Reload() => _config = null;

    // 规则文件缺失时的默认：定居帝国的君主受草原诸部共上尊号
    private static CoTitleRulesConfig Default() => new()
    {
        titles = new List<CoTitleRule>
        {
            new()
            {
                id = "heavenly_khagan", name_key = "co_title_heavenly_khagan", sphere_key = "co_title_sphere_steppe",
                holder_not_trait = "nomad", holder_kin = new List<string> { "Huaxia" }, sphere_trait = "nomad"
            }
        }
    };
}
