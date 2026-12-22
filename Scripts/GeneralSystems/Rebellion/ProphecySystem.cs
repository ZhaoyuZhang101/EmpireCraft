using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 谶语与猜忌(用户 2026-12-22 "继续做后面几条末年设定"，选了"谶语和猜忌")：
//   · 王朝积弊到了末世(或正统崩坏)，每年有机会流传一句谶语：点名朝中某个大姓(不是皇族，名望越高越容易被点到)和境内某座城，
//     说法从几种里挑，姓、城、国号都用游戏里实有的；一句谶语流传几十年；
//   · 应谶的姓起事声势更大(见 LateDynasty.OnRebellion)；朝中这个姓的名臣名将，君上猜忌涨得快(见 ThroneSuspicion.Yearly)；
//   · 昏君、暴君疑心重，每年有机会先下手诛杀这个姓里名望最高的一位，百官寒心；明君不信谶；
//   · 这个姓的人做了天子(别处建了帝国，或在本朝篡了位)，谶语就算应了，记一笔，谶语就此作罢。
// 数在 LateDynastyRules.json 的 prophecy 一节。年结(见 LateDynasty)，只在主线程
public static class ProphecySystem
{
    private static LateDynastyRules.ProphecyRules Rules => LateDynastyRules.Config.prophecy;
    private const int Variants = 4;
    private const float PurgeGapYears = 3f;

    // 眼下流传着的谶语点名的姓(没有为空)
    public static string Surname(Empire empire)
    {
        var data = empire?.data;
        if (!Rules.enabled || data == null || string.IsNullOrEmpty(data.prophecy_surname) || data.prophecy_at < 0d) return "";
        if (Date.getYearsSince(data.prophecy_at) > Rules.years) return "";
        return data.prophecy_surname;
    }

    public static string Text(Empire empire) => Surname(empire).Length > 0 ? empire.data.prophecy_text : "";

    private static bool Answers(Empire empire, PersonView person)
    {
        string surname = Surname(empire);
        return surname.Length > 0 && person.Exists && string.Equals(FactionPeople.Surname(person), surname, StringComparison.Ordinal);
    }

    // 应谶的姓起事：多几成声势
    public static float RebelBonus(Empire origin, Kingdom rebel)
    {
        if (rebel?.data == null || !Answers(origin, rebel.RulerPerson())) return 0f;
        EventRecorder.Record(origin, string.Format(LM.Get("prophecy_answer_history"), rebel.RulerPerson().Name, Surname(origin)),
            rebel.RulerPerson(), rebel);
        return Rules.rebel_bonus;
    }

    // 君上猜忌这个人涨几倍
    public static float SuspicionFactor(Empire empire, PersonView person) => Answers(empire, person) ? Rules.suspicion : 1f;

    public static void Yearly(Empire empire)
    {
        if (!Rules.enabled || empire?.data == null || !DynasticCycleSystem.Applies(empire)) return;
        var data = empire.data;
        if (Surname(empire).Length > 0)
        {
            if (Fulfilled(empire)) return;
            Purge(empire);
            return;
        }
        if (!string.IsNullOrEmpty(data.prophecy_surname)) Clear(empire);
        if (DynasticCycleSystem.GetPressure(empire) < Rules.pressure && !DynasticCycleSystem.LegitimacyCollapsed(empire)) return;
        if (UnityEngine.Random.value >= Rules.chance) return;
        Spread(empire);
    }

    private static void Clear(Empire empire)
    {
        empire.data.prophecy_surname = "";
        empire.data.prophecy_text = "";
        empire.data.prophecy_at = -1d;
    }

    // 流传一句谶语：朝中大姓按名望抽一个，城按户数抽一座
    private static void Spread(Empire empire)
    {
        SpecificClan royal = empire.EmpireSpecificClan;
        var weights = new Dictionary<string, float>();
        foreach (PersonView person in CliqueSystem.Courtiers(empire))
        {
            string surname = FactionPeople.Surname(person);
            if (string.IsNullOrWhiteSpace(surname)) continue;
            if (royal != null && SpecificClanManager.SameLineage(FactionPeople.ClanOf(person), royal)) continue;
            weights[surname] = (weights.TryGetValue(surname, out float had) ? had : 0f) + Mathf.Max(1f, person.Renown);
        }
        string picked = Draw(weights);
        if (picked == null) return;
        List<City> cities = empire.AllCities().Where(city => city?.data != null && !city.isRekt()).ToList();
        if (cities.Count == 0) return;
        City place = Draw(cities.ToDictionary(city => city, city => Mathf.Max(1f, CityPopulationSystem.Households(city))));
        string text = string.Format(LM.Get("prophecy_text_" + UnityEngine.Random.Range(0, Variants)), picked, place.GetCityName(),
            empire.GetEmpireName());
        var data = empire.data;
        data.prophecy_surname = picked;
        data.prophecy_text = text;
        data.prophecy_at = World.world.getCurWorldTime();
        EventRecorder.Record(empire, string.Format(LM.Get("prophecy_history"), empire.GetEmpireName(), text), empire.EmperorPerson,
            empire.CoreKingdom);
        LogService.LogInfo($"[EmpireCraft][谶语] {empire.data.name} {text}");
    }

    private static T Draw<T>(Dictionary<T, float> weights) where T : class
    {
        float total = weights.Values.Sum();
        if (total <= 0f) return null;
        float roll = UnityEngine.Random.value * total;
        foreach (KeyValuePair<T, float> pair in weights)
        {
            roll -= pair.Value;
            if (roll <= 0f) return pair.Key;
        }
        return weights.Keys.Last();
    }

    // 应谶：这个姓的人做了天子
    private static bool Fulfilled(Empire empire)
    {
        string surname = Surname(empire);
        Empire winner = null;
        if (Answers(empire, empire.EmperorPerson)) winner = empire;
        else
            foreach (Empire other in ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
                if (other?.data != null && other != empire && !other.isRekt() && !other.IsArchived() && other.HasEmperorPerson() &&
                    Answers(empire, other.EmperorPerson))
                {
                    winner = other;
                    break;
                }
        if (winner == null) return false;
        EventRecorder.Record(empire, string.Format(LM.Get("prophecy_fulfilled_history"), empire.data.prophecy_text,
            winner.EmperorPerson.Name, winner.GetEmpireName()), winner.EmperorPerson, empire.CoreKingdom);
        LogService.LogInfo($"[EmpireCraft][谶语] {empire.data.name} 谶语应在 {winner.EmperorPerson.Name}({surname})");
        Clear(empire);
        return true;
    }

    // 君上疑心重：诛杀朝中这个姓里名望最高的一位
    private static void Purge(Empire empire)
    {
        var data = empire.data;
        if (data.prophecy_purge_at >= 0d && Date.getYearsSince(data.prophecy_purge_at) < PurgeGapYears) return;
        PersonView emperor = empire.EmperorPerson;
        if (!emperor.Alive) return;
        int temper = RulerQualitySystem.Of(emperor) switch
        {
            RulerQualitySystem.Grade.Wise => 0,
            RulerQualitySystem.Grade.Tyrant => 2,
            RulerQualitySystem.Grade.Average or RulerQualitySystem.Grade.Minor => 0,
            _ => 1
        };
        if (UnityEngine.Random.value >= Rules.PurgeChance(temper, emperor.HasTrait("paranoid"))) return;
        PersonView victim = CliqueSystem.Courtiers(empire).Where(person => Answers(empire, person) && !KingdomRulers.IsRuler(person))
            .OrderByDescending(person => person.Renown).FirstOrDefault();
        if (!victim.Exists) return;
        data.prophecy_purge_at = World.world.getCurWorldTime();
        string name = victim.Name;
        FactionPeople.Execute(victim, string.Format(LM.Get("death_cause_prophecy"), emperor.Name), emperor);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Officer, Rules.officer);
        EventRecorder.Record(empire, string.Format(LM.Get("prophecy_purge_history"), emperor.Name, name, Surname(empire)), emperor,
            empire.CoreKingdom);
        LogService.LogInfo($"[EmpireCraft][谶语] {empire.data.name} 疑谶诛 {name}");
    }
}
