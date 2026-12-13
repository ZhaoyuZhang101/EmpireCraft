using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 近代的城市化与人口转型(用户 2026-12-13 选"人口与城市化")：以前人口只看住房，工业化、电气、化肥、抗生素都不改变什么，
// 1937 剧本六十年里总人口几乎不动。现在由科技给(见 TechTree.json 各科技的三个字段，同一套也能在节点编辑器里改)：
//   · housing_bonus  同样多的房子住得下更多人(楼房、自来水、电车)，逐项相加；
//   · mortality_cut  死亡率下降(卫生、化肥、医药)，逐项相加，至多减 MaxCut；
//   · birth_drop     生育意愿下降(进城、上学、晚婚)，逐项相加，至多减 MaxDrop——先是死得少、人口猛涨，后来生得也少，慢慢停住。
// 近代国家里乡县的人往有厂有店的城里走(见 CityPopulationSystem.Push/Pull)。
public static class UrbanizationSystem
{
    private const float MaxCut = 0.7f, MaxDrop = 0.75f;
    // 有了近代的住房，乡县的人就往城里走：城镇人口不到 RuralShare 的城算乡县，每月多这一份推力；城里的拉力按城镇人口的比例加
    private const float RuralShare = 0.3f, RuralPush = 0.15f, UrbanPull = 1.5f;

    public readonly struct Demography
    {
        public readonly float Housing, Death, Birth;
        public Demography(float housing, float death, float birth)
        {
            Housing = housing;
            Death = death;
            Birth = birth;
        }
    }

    private static readonly Demography Plain = new(0f, 1f, 1f);
    private static readonly Dictionary<string, (int count, HashSet<string> set, Demography value)> Cache = new(StringComparer.Ordinal);

    public static void Clear() => Cache.Clear();

    public static Demography Of(City city) => city?.kingdom == null ? Plain : Of(CultureService.GetRealmCulture(city.kingdom));

    public static Demography Of(string culture)
    {
        if (string.IsNullOrEmpty(culture) || !TechnologySystem.IsEnabled) return Plain;
        HashSet<string> researched = TechnologySystem.Researched(culture);
        if (researched.Count == 0) return Plain;
        if (Cache.TryGetValue(culture, out var hit) && hit.count == researched.Count && ReferenceEquals(hit.set, researched)) return hit.value;
        float housing = 0f, cut = 0f, drop = 0f;
        foreach (string id in researched)
        {
            if (!TechnologySystem.TryGetTech(id, out TechNodeConfig tech)) continue;
            housing += tech.housing_bonus;
            cut += tech.mortality_cut;
            drop += tech.birth_drop;
        }
        var value = new Demography(Mathf.Max(0f, housing), 1f - Mathf.Clamp(cut, 0f, MaxCut), 1f - Mathf.Clamp(drop, 0f, MaxDrop));
        Cache[culture] = (researched.Count, researched, value);
        return value;
    }

    // 另给的容量(剧本开局、神力)也随近代住房一起涨：从第一次用到它时的住房水平算起，不把开局就有的科技再算一遍
    public static float Scaled(City city, CityPopulationData data)
    {
        float extra = Mathf.Max(0f, data?.brush_capacity ?? 0f);
        if (extra <= 0f) return 0f;
        float density = 1f + Of(city).Housing;
        if (data.brush_density <= 0f) data.brush_density = density;
        return extra * Mathf.Max(1f, density / data.brush_density);
    }

    // 城镇人口(工人、市民、商人、官吏)占背景人口的比例
    public static float UrbanShare(CityPopulationData data)
    {
        if (data?.groups == null) return 0f;
        float total = 0f, urban = 0f;
        foreach (PopGroup group in data.groups)
        {
            float size = group?.Background ?? 0f;
            if (size <= 0f) continue;
            total += size;
            if (group.social_class is SocialClass.Labour or SocialClass.Citizen or SocialClass.Merchant or SocialClass.Officer) urban += size;
        }
        return total <= 0f ? 0f : urban / total;
    }

    // 一国的城市化率
    public static float UrbanShare(IEnumerable<City> cities)
    {
        float total = 0f, urban = 0f;
        foreach (City city in cities)
        {
            CityPopulationData data = CityPopulationSystem.Get(city);
            float people = data == null ? 0f : CityPopulationSystem.GetBackgroundTotal(city);
            if (people <= 0f) continue;
            total += people;
            urban += people * UrbanShare(data);
        }
        return total <= 0f ? 0f : urban / total;
    }

    public static float Push(City city, CityPopulationData data) =>
        Of(city).Housing <= 0f || city.isCapitalCity() || UrbanShare(data) >= RuralShare ? 0f : RuralPush;

    public static float Pull(City city, CityPopulationData data) =>
        Of(city).Housing <= 0f ? 1f : 1f + UrbanPull * UrbanShare(data);
}
