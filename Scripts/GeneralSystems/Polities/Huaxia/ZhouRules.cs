using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 分封制王室失都、诸侯勤王的数值(根目录 ZhouRules.json，见 ZhouAllegiance)
public sealed class ZhouRules
{
    // 献城迎王的诸侯至少有几座城；王室受过一次献城，几年内不再有第二回
    public int refuge_min_cities = 2;
    public int refuge_cooldown_years = 10;
    // 失都之后诸侯另推王室族人为王的概率(王位空缺、在位的是昏暴之君时必推)；失都扣的正统
    public float elect_chance = 0.35f;
    public int mandate_loss = 15;
    // 失都之后多少年内列国不攻王畿
    public int royal_respite_years = 30;
    // 勤王：至多几国出兵、合兵要到篡逆者国力的几成才起兵、隔几年再议、过了几年不再提
    public int rally_max = 5;
    public float rally_power = 0.8f;
    public int rally_retry_years = 5;
    public int rally_years = 20;

    // 春秋、战国诸侯各用哪一套官名(见 DynastyNaming.StateKey)：套名 → 国名(各语言写法)。没列的用当时通行的
    public global::System.Collections.Generic.Dictionary<string, string[]> state_offices = new();

    public string OfficeStyle(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || state_offices == null) return null;
        foreach (var style in state_offices)
            if (style.Value != null && Array.IndexOf(style.Value, name) >= 0) return style.Key;
        return null;
    }

    public const string FileName = "ZhouRules.json";
    private static ZhouRules _config;

    public static ZhouRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ZhouRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][春秋战国] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ZhouRules();
        }
    }
}
