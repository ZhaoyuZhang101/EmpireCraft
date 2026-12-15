using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 朋党各文化谱系的差别(配置见 Scripts/Regimes/Configs/CliqueRules.json，见 CliqueSystem)
public sealed class CliqueSetRules
{
    public Dictionary<string, string> template_ideology = new();
    public Dictionary<string, string> faction_types = new();
    public List<string> permanent = new();
    // 随时代换的叫法(见 CliqueSystem.EraNames)：理念 → 时代档次 → 几种叫法(语言键 clique_era_<后缀>，按朝代挑一个)
    public Dictionary<string, Dictionary<string, List<string>>> era_labels = new();
}

public sealed class CourtSchoolRules
{
    public Dictionary<string, float> @base = new();
    public Dictionary<string, Dictionary<string, float>> traits = new();
    public Dictionary<string, float> military_office = new();
}

public sealed class CliqueRulesConfig
{
    public Dictionary<string, CliqueSetRules> sets = new();
    public CourtSchoolRules court_school = new();
}

public static class CliqueRules
{
    private static CliqueRulesConfig _config;

    public static CliqueRulesConfig Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "CliqueRules.json");
                _config = JsonConvert.DeserializeObject<CliqueRulesConfig>(File.ReadAllText(path)) ?? new CliqueRulesConfig();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][朋党] CliqueRules.json 读取失败，各文化一律按华夏：{exception.Message}");
                _config = new CliqueRulesConfig();
            }
            _config.sets ??= new Dictionary<string, CliqueSetRules>();
            _config.court_school ??= new CourtSchoolRules();
            return _config;
        }
    }

    private static CliqueSetRules Set(string set) =>
        set != null && Config.sets.TryGetValue(set, out CliqueSetRules rules) && rules != null ? rules : null;

    // 政体模板派系改作朋党时的理念：本谱系另有规定的照规定，否则空(按华夏)
    public static PartyIdeology? TemplateIdeology(string set, FactionType type) =>
        Set(set)?.template_ideology != null && Set(set).template_ideology.TryGetValue(type.ToString(), out string name) &&
        Enum.TryParse(name, out PartyIdeology ideology) ? ideology : null;

    // 新立朋党的派系类型(决定诉求清单)
    public static FactionType FactionTypeOf(string set, PartyIdeology ideology) =>
        Set(set)?.faction_types != null && Set(set).faction_types.TryGetValue(ideology.ToString(), out string name) &&
        Enum.TryParse(name, out FactionType type) ? type : PartySystem.FactionTypeOf(ideology);

    // 这一理念各时代的叫法(时代档次 → 语言键后缀)；没配的为空
    public static Dictionary<string, List<string>> EraLabels(string set, PartyIdeology ideology) =>
        Set(set)?.era_labels != null && Set(set).era_labels.TryGetValue(ideology.ToString(), out var byEra) ? byEra : null;

    public static bool Permanent(string set, PartyIdeology ideology) =>
        Set(set)?.permanent?.Contains(ideology.ToString()) == true;

    // 官员在朝中站哪一家学说(华夏以外)：底数 + 特质 + 武职，按人物编号定下签；本谱系没有的学说不算
    public static PartyIdeology? CourtSchool(string set, long personId, Func<string, bool> hasTrait, bool militaryOffice)
    {
        CourtSchoolRules rules = Config.court_school;
        var weights = new Dictionary<PartyIdeology, float>();
        void Add(Dictionary<string, float> table, float scale = 1f)
        {
            if (table == null) return;
            foreach (KeyValuePair<string, float> pair in table)
            {
                if (!Enum.TryParse(pair.Key, out PartyIdeology ideology) || !IdeologyFamilies.IsSchool(ideology) ||
                    !CultureDoctrines.Has(set, ideology)) continue;
                weights[ideology] = (weights.TryGetValue(ideology, out float current) ? current : 0f) + pair.Value * scale;
            }
        }
        Add(rules.@base);
        if (rules.traits != null)
            foreach (KeyValuePair<string, Dictionary<string, float>> trait in rules.traits)
                if (hasTrait(trait.Key)) Add(trait.Value);
        if (militaryOffice) Add(rules.military_office);
        List<KeyValuePair<PartyIdeology, float>> pool = weights.Where(pair => pair.Value > 0f).OrderBy(pair => pair.Key).ToList();
        float total = pool.Sum(pair => pair.Value);
        if (total <= 0f) return null;
        // 下签按编号定(不随每年重算变来变去)
        ulong hash = (ulong)personId * 0x9E3779B97F4A7C15UL;
        hash ^= hash >> 29;
        float roll = (float)(hash % 100000UL) / 100000f * total;
        foreach (KeyValuePair<PartyIdeology, float> pair in pool)
        {
            if (roll < pair.Value) return pair.Key;
            roll -= pair.Value;
        }
        return pool[pool.Count - 1].Key;
    }
}
