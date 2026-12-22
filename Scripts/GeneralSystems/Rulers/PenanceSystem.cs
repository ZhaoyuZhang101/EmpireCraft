using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 罪己诏与策免(用户 2026-12-22 "继续做剩下几条末年设定")：大灾、大败、京师失陷之后朝廷的应对，帝国年结时看一回：
//   · 灾异攒分量：疫城、饥荒之城、河决之城各占几成；京师失陷(去年的京城如今不在本朝手里)或被围；一年里丢了几成城。逐年淡去；
//   · 攒够了、又隔了几年，照君主的品第应对(见 RulerQualitySystem)：
//     明君下罪己诏——各城安定回升、民怨稍平，帝国威望少几成；
//     中主、庸弱、幼主拿宰相顶罪——策免宰相，他那一派怨望大涨，民怨稍平(没有宰相的，中主也下诏罪己，庸弱幼主不了了之)；
//     昏聩、荒淫、暴虐置若罔闻——民怨更深。
// 算法的数在 LateDynastyRules.json 的 penance 一节
public static class PenanceSystem
{
    private const string Tag = "[EmpireCraft][罪己]";
    private static LateDynastyRules.PenanceRules Rules => LateDynastyRules.Config.penance;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    private static List<City> Cities(Empire empire) =>
        (empire.kingdoms_list ?? new List<Kingdom>()).Where(kingdom => kingdom?.cities != null)
        .SelectMany(kingdom => kingdom.cities).Where(Alive).ToList();

    public static void Yearly(Empire empire)
    {
        if (!Rules.enabled || empire?.data == null || World.world == null || !DynasticCycleSystem.Applies(empire)) return;
        Kingdom core = empire.CoreKingdom;
        if (core?.data == null) return;
        var data = empire.data;
        List<City> cities = Cities(empire);
        int count = cities.Count;
        if (count == 0) return;
        int sick = 0, hungry = 0, flooded = 0;
        foreach (City city in cities)
        {
            if (EpidemicSystem.Level(city) > 0f) sick++;
            if (CityPopulationSystem.Get(city) is { last_food_shortage: > 0f }) hungry++;
            if (DikeSystem.StabilityLoss(city) > 0f) flooded++;
        }
        City capital = core.capital;
        City former = data.calamity_capital >= 0L ? World.world.cities.get(data.calamity_capital) : null;
        bool lost = former != null && former != capital && (!Alive(former) || former.kingdom?.GetEmpire() != empire);
        bool besieged = Alive(capital) && FrontSystem.Besieged(CityPopulationSystem.Get(capital));
        float lostShare = data.calamity_cities > 0 && count < data.calamity_cities
            ? (data.calamity_cities - count) / (float)data.calamity_cities : 0f;
        float epidemic = sick / (float)count, famine = hungry / (float)count, flood = flooded / (float)count;
        float weight = Rules.Weight(epidemic, famine, flood, lost, besieged, lostShare);
        data.calamity = Rules.Carry(data.calamity, weight);
        data.calamity_capital = Alive(capital) ? capital.data.id : -1L;
        data.calamity_cities = count;
        if (data.calamity < Rules.line) return;
        if (data.penance_at >= 0d && Date.getYearsSince(data.penance_at) < Rules.gap_years) return;
        PersonView emperor = empire.EmperorPerson;
        if (!emperor.Alive) return;
        data.penance_at = World.world.getCurWorldTime();
        data.calamity = 0f;
        string cause = LM.Get(Cause(epidemic * Rules.epidemic, famine * Rules.famine, flood * Rules.flood,
            lost ? Rules.capital_lost : besieged ? Rules.capital_besieged : 0f, lostShare * Rules.land_lost, lost));
        try
        {
            Respond(empire, emperor, cities, cause);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} {empire.GetEmpireName()} 应对灾异失败: {exception.Message}");
        }
    }

    // 灾异里分量最大的那一样
    private static string Cause(float epidemic, float famine, float flood, float capital, float land, bool lost)
    {
        var parts = new (string key, float value)[]
        {
            ("penance_cause_epidemic", epidemic), ("penance_cause_famine", famine), ("penance_cause_flood", flood),
            (lost ? "penance_cause_capital" : "penance_cause_siege", capital), ("penance_cause_land", land)
        };
        (string key, float value) top = parts.OrderByDescending(part => part.value).First();
        return top.value > 0f ? top.key : "penance_cause_disaster";
    }

    private static void Respond(Empire empire, PersonView emperor, List<City> cities, string cause)
    {
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(empire);
        switch (grade)
        {
            case RulerQualitySystem.Grade.Wise:
                Edict(empire, emperor, cities, cause);
                return;
            case RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute or RulerQualitySystem.Grade.Tyrant:
                Ignore(empire, emperor, cause);
                return;
        }
        PersonView minister = CourtSystem.MinisterPerson(empire);
        if (minister.Alive && minister.Id != emperor.Id)
        {
            Dismiss(empire, emperor, minister, cause);
            return;
        }
        if (grade == RulerQualitySystem.Grade.Average) Edict(empire, emperor, cities, cause);
    }

    // 下诏罪己
    private static void Edict(Empire empire, PersonView emperor, List<City> cities, string cause)
    {
        foreach (City city in cities)
            if (CityStabilitySystem.State(city) is CityStabilityData state)
                state.stability = CityStabilityRules.Clamp(state.stability + Rules.edict_stability);
        empire.AddRenown(-(int)(empire.CoreKingdom.getRenown() * Rules.edict_renown));
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, -Rules.edict_grievance);
        string text = string.Format(CourtCustoms.Text("penance_edict_history", empire), emperor.Name, cause);
        emperor.Note(text, major: true);
        Note(empire, text, emperor);
    }

    // 策免宰相顶罪
    private static void Dismiss(Empire empire, PersonView emperor, PersonView minister, string cause)
    {
        FixedFaction faction = FactionPeople.FactionOf(minister, empire);
        FactionPeople.Dismiss(minister);
        if (faction != null) CourtSystem.AdjustFaction(empire, faction, "grievance", Rules.dismiss_grievance);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, -Rules.dismiss_relief);
        string text = string.Format(CourtCustoms.Text("penance_dismiss_history", empire), emperor.Name, cause, minister.Name);
        FactionPeople.Bio(minister, text, emperor);
        Note(empire, text, emperor);
    }

    // 置若罔闻
    private static void Ignore(Empire empire, PersonView emperor, string cause)
    {
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, Rules.ignore_grievance);
        Note(empire, string.Format(CourtCustoms.Text("penance_ignore_history", empire), emperor.Name, cause), emperor);
    }

    private static void Note(Empire empire, string text, PersonView person)
    {
        EventRecorder.Record(empire, text, person, empire.CoreKingdom);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
        LogService.LogInfo($"{Tag} {text}");
    }
}
