using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.System;
public class PerformanceEvent
{
    internal static readonly Random s_random = new Random();
    public PerformanceEventType eventType { get; set; }
    public bool is_good { get; set; }
    public double trigger_rate { get; set; }
    public double performance_add_on { get; set; }
    public List<int> official_levels {  get; set; }

    public double trigger(Actor actor)
    {
        double minDouble = 0;
        double maxDouble = performance_add_on;
        double randomDouble = s_random.NextDouble() * (maxDouble - minDouble) + minDouble;
        var identity = actor.GetIdentity();
        identity.OfficePerformance += randomDouble;
        return identity.OfficePerformance;
    }

    // 没有实体的官员(纯净地图下的数据官员)：记在他的官身上
    public double trigger(OfficeIdentity identity)
    {
        double randomDouble = s_random.NextDouble() * performance_add_on;
        identity.OfficePerformance += randomDouble;
        return identity.OfficePerformance;
    }
}
public class PerformanceEvents
{
    public Dictionary<string, PerformanceEvent> events = null;

    // 绩效事件表只读一次盘、解析一次，之后每次任官照它复制一份(各人的触发概率另算，不能共用)。
    // 以前每任一次官都读盘加解析 JSON 两回(SetOfficeId 与 ChangeOfficialLevel 各一回)，
    // 核心里纯数据城主上任一次约 0.6 毫秒，大半花在这里(12-15)
    private static Dictionary<string, PerformanceEvent> _template;
    private static bool _templateLoaded;

    private static Dictionary<string, PerformanceEvent> FreshEvents()
    {
        if (!_templateLoaded)
        {
            _templateLoaded = true;
            string filePath = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Data", "PerformanceData.json");
            if (File.Exists(filePath))
                _template = JsonConvert.DeserializeObject<Dictionary<string, PerformanceEvent>>(File.ReadAllText(filePath));
            else
                LogService.LogInfo($"未发现绩效事件文件{filePath}");
        }
        if (_template == null) return null;
        var copy = new Dictionary<string, PerformanceEvent>(_template.Count);
        foreach (KeyValuePair<string, PerformanceEvent> pair in _template)
        {
            PerformanceEvent source = pair.Value;
            copy[pair.Key] = source == null ? null : new PerformanceEvent
            {
                eventType = source.eventType,
                is_good = source.is_good,
                trigger_rate = source.trigger_rate,
                performance_add_on = source.performance_add_on,
                official_levels = source.official_levels == null ? null : new List<int>(source.official_levels)
            };
        }
        return copy;
    }

    public void init(Actor actor)
    {
        events ??= FreshEvents();
        if (events == null) return;
        CalculateRate(actor);


    }
    public static double GetPersonalPerformance(Actor actor)
    {
        //触发基数
        double score = 0;               // 证据分数，>0 越偏好，<0 越不偏好
        const double k = 0.6;           // 斜率系数，越大曲线越“陡”，可调

        foreach (var trait in actor.traits)
        {
            if (trait.type == TraitType.Positive) score += 1;
            if (trait.type == TraitType.Negative) score -= 1;
        }

        // 收束到 (0,1)，当 score = 0 时结果=0.5
        double performance_base = 1.0 / (1.0 + Math.Exp(-k * score));
        
        return performance_base;
    }
    public void CalculateRate(Actor actor)
    {
        //初始化绩效事件触发概率
        
        //个人绩效基数
        double personal_performance_base = GetPersonalPerformance(actor)-0.5f;
        foreach (KeyValuePair<string, PerformanceEvent> pairs in events)
        {
            if (pairs.Value.eventType == PerformanceEventType.None) { continue; }
            if (pairs.Value.is_good)
            {
                pairs.Value.trigger_rate += personal_performance_base;
            }
            else
            {
                pairs.Value.trigger_rate -= personal_performance_base;
            }
        }
    }
    public (PerformanceEvent, double performance) TriggerEvent(Actor actor, string pEventName = "None")
    {
        if (pEventName != "None")
        {
            PerformanceEvent performanceEvent = events[pEventName];
            return (performanceEvent, performanceEvent.trigger(actor));
        }
        List<(PerformanceEvent e, double weight)> weightedList = new List<(PerformanceEvent, double)>();
        double performance = 0;
        if (events == null) return (null, 0);
        var identity = actor?.GetIdentity();
        bool hasIdentity = identity != null;
        int officialLevel = hasIdentity ? identity.officialLevel : -1;
        double totalWeight = 0;
        foreach (var pair in events)
        {
            double weight = pair.Value.trigger_rate;
            bool flag = false;
            if (pair.Value.official_levels == null)
            {
                flag = true;
            } else if (pair.Value.official_levels.Count == 0)
            {
                flag = true;
            } else if (!hasIdentity) 
            {
                flag = false;
            }
            else if (pair.Value.official_levels.Contains(officialLevel))
            {
                flag = true;
            }
            if (weight > 0.001 && flag)
            {
                weightedList.Add((pair.Value, weight));
                totalWeight += weight;
            }
        }
        if (weightedList.Count == 0) return (null, 0);
        double rand = PerformanceEvent.s_random.NextDouble() * totalWeight;
        double cumulative = 0.0;
        foreach (var item in weightedList)
        {
            cumulative += item.weight;
            if (rand < cumulative)
            {
                performance = item.e.trigger(actor);
                return (item.e,performance);
            }
        }
        performance = weightedList.Last().e.trigger(actor);
        return (weightedList.Last().e, performance);
    }

    #region 没有实体的官员(2026-12-01 朝堂人物纯数据化第 7 期)
    // 纯净地图下官员是纯数据：特质按人物视图读(人物表记的特质)，绩效记在官身上；规矩同上

    public void init(GeneralSystems.PersonView person)
    {
        events ??= FreshEvents();
        if (events == null) return;
        double personal = GetPersonalPerformance(person) - 0.5f;
        foreach (KeyValuePair<string, PerformanceEvent> pairs in events)
        {
            if (pairs.Value.eventType == PerformanceEventType.None) continue;
            pairs.Value.trigger_rate += pairs.Value.is_good ? personal : -personal;
        }
    }

    public static double GetPersonalPerformance(GeneralSystems.PersonView person)
    {
        double score = 0;
        const double k = 0.6;
        foreach (string id in person.Traits())
        {
            ActorTrait trait = AssetManager.traits?.get(id);
            if (trait == null) continue;
            if (trait.type == TraitType.Positive) score += 1;
            if (trait.type == TraitType.Negative) score -= 1;
        }
        return 1.0 / (1.0 + Math.Exp(-k * score));
    }

    public (PerformanceEvent, double performance) TriggerEvent(GeneralSystems.PersonView person)
    {
        if (events == null) return (null, 0);
        OfficeIdentity identity = GameClassExtensions.ActorExtension.GetIdentity(person);
        if (identity == null) return (null, 0);
        int officialLevel = identity.officialLevel;
        var weightedList = new List<(PerformanceEvent e, double weight)>();
        double totalWeight = 0;
        foreach (var pair in events)
        {
            double weight = pair.Value.trigger_rate;
            bool flag = pair.Value.official_levels == null || pair.Value.official_levels.Count == 0 ||
                        pair.Value.official_levels.Contains(officialLevel);
            if (weight > 0.001 && flag)
            {
                weightedList.Add((pair.Value, weight));
                totalWeight += weight;
            }
        }
        if (weightedList.Count == 0) return (null, 0);
        double rand = PerformanceEvent.s_random.NextDouble() * totalWeight;
        double cumulative = 0.0;
        foreach (var item in weightedList)
        {
            cumulative += item.weight;
            if (rand < cumulative) return (item.e, item.e.trigger(identity));
        }
        PerformanceEvent last = weightedList.Last().e;
        return (last, last.trigger(identity));
    }
    #endregion
}
