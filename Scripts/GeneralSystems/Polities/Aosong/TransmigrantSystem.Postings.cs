using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 元老分派、生活秘书、技术泄密(数见 AosongRules)，每年一次：
//   · 五百来名元老要管军队、各城、外派站、工场，按这个先后派；归化民干部能顶一部分。各城派不够不再打新地盘，
//     工场派不够产量加成打折；
//   · 女仆革命后设的委员会培养生活秘书，一位元老一名，花钱；配齐了元老腾得出手，办事的人多两成；
//   · 锁在大图书馆的技术会漏出去：外派站越多、身边人越多越容易漏，设了政治保卫总局少一半。漏给常来往的文化一截进度，不算刊行。
public static partial class TransmigrantSystem
{
    public sealed class PostingReport
    {
        public int senators, corps, cities, stations, factories;
        public float able;
        public float[] needs = new float[AosongRules.DutyCount], given = new float[AosongRules.DutyCount];

        public float Cover(AosongRules.Duty duty) => AosongRules.Cover(given[(int)duty], needs[(int)duty]);
    }

    private static int AbleSenators(TransmigrantState state)
    {
        int year = Date.getCurrentYear();
        return state.seats.Count(seat => year - seat.birth_year is int age && age >= ChairmanMinAge && age <= AosongRules.Config.senator_max_age);
    }

    // 现在的分派(窗口也用)
    public static PostingReport Postings(Kingdom kingdom)
    {
        var report = new PostingReport();
        TransmigrantState state = Of(kingdom);
        if (state == null) return report;
        AosongRules rules = AosongRules.Config;
        int cities = 0, factories = 0, corps = 0;
        float cadres = 0f;
        foreach (Kingdom realm in NavalRealm(kingdom))
        {
            corps += CorpsSystem.Of(realm).Count(entry => !entry.militia && entry.parent_id < 0);
            foreach (City city in realm.cities ?? new List<City>())
            {
                if (city?.data == null || city.isRekt()) continue;
                cities++;
                factories += FactorySystem.InCity(city).Count();
                cadres += NaturalizationSystem.Count(city, NaturalizationState.Cadre);
            }
        }
        (report.corps, report.cities, report.stations, report.factories) = (corps, cities, state.stations?.Count ?? 0, factories);
        report.senators = AbleSenators(state);
        report.able = rules.Able(report.senators, state.secretaries);
        report.needs = rules.Needs(corps, cities, report.stations, factories, cadres);
        report.given = rules.Assign(report.able, report.needs);
        return report;
    }

    private static void PostSenators(Kingdom kingdom, TransmigrantState state)
    {
        PostingReport report = Postings(kingdom);
        state.district_cover = report.Cover(AosongRules.Duty.District);
        state.workshop_cover = report.Cover(AosongRules.Duty.Workshop);
    }

    // 女仆状态委员会：培养生活秘书。养不起就流失
    private static void TrainSecretaries(Kingdom kingdom, TransmigrantState state)
    {
        if (!state.maid_committee) return;
        AosongRules rules = AosongRules.Config;
        int senators = AbleSenators(state);
        state.secretaries = Mathf.Min(state.secretaries, senators);
        int upkeep = Mathf.CeilToInt(state.secretaries * rules.secretary_upkeep);
        int money = Mathf.Max(0, kingdom.GetMoney());
        if (upkeep > money)
        {
            state.secretaries *= 0.8f;
            return;
        }
        // 只动国库一成，军饷在先
        float intake = CorpsSystem.Unpaid(kingdom) ? 0f : Mathf.Floor(rules.SecretaryIntake(state.secretaries, senators, (money - upkeep) * 0.1f));
        bool first = state.secretaries <= 0f && intake > 0f;
        state.secretaries += intake;
        int cost = upkeep + Mathf.CeilToInt(intake * rules.secretary_cost);
        if (cost > 0) kingdom.SubMoney(cost, TreasuryCategory.Welfare);
        if (first)
            TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_secretary_history"), kingdom.GetKingdomFullName(), Mathf.RoundToInt(intake)), kingdom);
    }

    public static bool LeakGuarded => InstitutionSystem.IsEnacted(Culture, "aosong_political_security");

    public static float FuboStrength(Kingdom kingdom) => FuboAll(kingdom).Sum(corps => corps.strength);

    public static float LeakRisk(TransmigrantState state) => AosongRules.Config.LeakChance(state.stations?.Count ?? 0,
        AosongRules.Config.Secretarial(state.secretaries, AbleSenators(state)), LeakGuarded, state.arms_clients?.Count ?? 0);

    private static void LeakSecrets(Kingdom kingdom, TransmigrantState state)
    {
        if (UnityEngine.Random.value >= LeakRisk(state)) return;
        // 外派站所在的文化在先，其次是有来往的
        List<string> takers = (state.stations ?? new List<AosongStation>()).Select(StationCity).Where(city => city != null)
            .Select(city => CultureService.GetMainCulture(city)).Concat(TechnologySystem.GetContacts(Culture)).Distinct()
            .Where(culture => culture != Culture && CultureService.IsValidCulture(culture) && TechnologySystem.IsActiveFor(culture)).ToList();
        foreach (string culture in takers)
        {
            int reach = TechnologySystem.GetEraTier(culture) + 1;
            // 学得懂的才漏得出去：比它高一个时代以内
            TechNodeConfig tech = TechnologySystem.Techs.Where(node => node.tier <= reach && TechnologySystem.HasTech(Culture, node.id) &&
                                                                       !state.released_techs.Contains(node.id) && !TechnologySystem.HasTech(culture, node.id))
                .OrderByDescending(node => node.tier).ThenBy(node => node.id).FirstOrDefault();
            if (tech == null) continue;
            TechnologySystem.AddTechProgressFraction(culture, tech.id, AosongRules.Config.leak_progress);
            state.leaks++;
            TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_leak_history"), kingdom.GetKingdomFullName(),
                TechnologySystem.GetTechName(tech.id), culture.GetCultureTranslate()), kingdom);
            return;
        }
    }
}
