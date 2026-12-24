using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一国的民心风向(总览「理念」页，参考稿 Tasks/ui-mockups/build_ideology_axes.py，用户 2026-12-21 认可)：
//   · Of：把全国的人(实体与背景人口)收成一堆坐标，交给 IdeologySurvey 数；
//   · Government：执政党的纲领站在哪；没有政党的看朝廷独尊哪一家，都没有就看君主本人；
//   · Record：每年记一笔全国重心与各理念几成，留十一年，「十年漂移」拿它比；
//   · Forces：眼下把民心往哪边拉的几股劲，用的是漂移、国民教育、藏书真在用的数。
public static class IdeologyClimate
{
    public const int Years = 10, LeastYears = 3;

    public static IdeologySurvey Of(Empire empire, bool sample = true)
    {
        string culture = empire == null ? null : InstitutionSystem.GetPrimaryCulture(empire);
        List<PartyIdeology> places = IdeologyPopulationSystem.GetAvailableIdeologies(culture, empire).Where(IdeologyAxes.HasAnchor).OrderBy(ideology => ideology).ToList();
        return IdeologySurvey.Of(Crowd(empire), places, IdeologyAxes.UnlockedMask(culture), sample);
    }

    private static List<IdeologyCrowd> Crowd(Empire empire)
    {
        var crowd = new List<IdeologyCrowd>();
        if (empire?.data == null) return crowd;
        foreach (Actor actor in empire.getUnits())
            if (actor != null && !actor.isRekt() && actor.isAlive())
                crowd.Add(new IdeologyCrowd(actor.GetOrCreate().socialClass, IdeologyPopulationSystem.Get(actor), IdeologyPopulationSystem.GetPoint(actor), 1f, false));
        if (!CityPopulationSystem.AbstractPopulationEnabled) return crowd;
        foreach (City city in CityPopulationSystem.CitiesOf(empire.kingdoms_list))
        {
            List<PopGroup> groups = CityPopulationSystem.Get(city)?.groups;
            if (groups == null) continue;
            foreach (PopGroup group in groups)
                if (group != null && group.Background > 0f)
                    crowd.Add(new IdeologyCrowd(group.social_class, group.ideology, CityPopulationSystem.GroupPoint(group), group.Background, true));
        }
        return crowd;
    }

    // ───────── 政府站在哪 ─────────
    public readonly struct Seat
    {
        // 执政党；朝廷没有政党时为空
        public readonly FixedFaction Party;
        public readonly PartyIdeology Creed;
        // 朝廷独尊这一家(见 AncientSchoolsSystem)
        public readonly bool Orthodox;
        public readonly IdeologyPoint Point;

        public Seat(FixedFaction party, PartyIdeology creed, bool orthodox, IdeologyPoint point)
        {
            Party = party;
            Creed = creed;
            Orthodox = orthodox;
            Point = point;
        }
    }

    public static Seat? Government(Empire empire)
    {
        if (empire?.data == null) return null;
        if (GovernmentProgramSystem.Position(empire) is { } program && PartySystem.GetGovernmentParty(empire) is { } party)
            return new Seat(party, PartySystem.LeaningOf(party), false, program);
        if (AncientSchoolsSystem.Orthodox(InstitutionSystem.GetPrimaryCulture(empire)) is { } school)
            return new Seat(null, school, true, IdeologyAxes.Anchor(school));
        PersonView ruler = empire.EmperorPerson;
        return ruler.Alive ? new Seat(null, FactionPeople.Ideology(ruler), false, FactionPeople.IdeologyPoint(ruler)) : null;
    }

    // ───────── 历年 ─────────
    // 每年(帝国年结)
    public static void Record(Empire empire, ConstitutionalEconomyState state)
    {
        if (empire?.data == null || state == null || World.world == null) return;
        IdeologySurvey survey = Of(empire, false);
        if (survey.Empty) return;
        state.ideology_years ??= new List<IdeologyYear>();
        state.ideology_years.Add(new IdeologyYear
        {
            at = World.world.getCurWorldTime(), axes = survey.Mean.Stored().ToArray(),
            shares = survey.Shares.Where(pair => pair.Value >= 0.002f).ToDictionary(pair => pair.Key.ToString(), pair => (float)Math.Round(pair.Value, 3))
        });
        while (state.ideology_years.Count > Years + 1) state.ideology_years.RemoveAt(0);
    }

    // 十年前那一笔；还没记满十年的用最早的一笔，不到三年的不算
    public static IdeologyYear Past(Empire empire)
    {
        List<IdeologyYear> years = empire?.data?.constitutional_economy?.ideology_years;
        if (years == null || World.world == null) return null;
        List<IdeologyYear> old = years.Where(year => year?.axes?.Length >= IdeologyAxes.Count && Date.getYearsSince(year.at) >= LeastYears).ToList();
        return old.Count == 0 ? null : old.OrderBy(year => Mathf.Abs(Date.getYearsSince(year.at) - Years)).First();
    }

    // ───────── 哪几股劲 ─────────
    // 各城今年的藏书各把多少人往哪种理念说(LandmarkBookSystem 每年一轮，新一轮盖掉旧的)；只供界面看，不进存档
    private static readonly Dictionary<long, (int round, Dictionary<PartyIdeology, float> pushes)> Books = new();
    private static int _round;

    public static void NewBookRound() => _round++;

    public static void NoteBook(City city, PartyIdeology ideology, float intensity)
    {
        if (city?.data == null || intensity <= 0f) return;
        if (!Books.TryGetValue(city.data.id, out var entry) || entry.round != _round) Books[city.data.id] = entry = (_round, new Dictionary<PartyIdeology, float>());
        entry.pushes[ideology] = (entry.pushes.TryGetValue(ideology, out float sum) ? sum : 0f) + intensity;
    }

    public static void ResetWorldState()
    {
        Books.Clear();
        _round = 0;
    }

    public static IdeologyForces Forces(Empire empire)
    {
        var forces = new IdeologyForces();
        if (empire?.data == null) return forces;
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        double since = string.IsNullOrEmpty(culture) ? -1d : InstitutionSystem.GetFeatureEnactedTime(culture, PartySystem.FeaturePartyPolitics);
        forces.Decay = since < 0d ? 0f : 0.6f * Mathf.Clamp01(Date.getYearsSince(since) / 60f);
        float people = 0f;
        foreach (City city in CityPopulationSystem.CitiesOf(empire.kingdoms_list))
        {
            float here = CityPopulationSystem.CivilianBackground(city) + (city.units?.Count ?? 0);
            if (here <= 0f) continue;
            IdeologyPopulationSystem.CityEconomyProfile economy = IdeologyPopulationSystem.CachedEconomy(city);
            people += here;
            forces.Prosperity += economy.Prosperity * here;
            forces.Industry += economy.Industry * here;
            forces.Landless += economy.Landless * here;
            forces.Settled += economy.Settled * here;
            if (!Books.TryGetValue(city.data.id, out var entry)) continue;
            foreach (KeyValuePair<PartyIdeology, float> push in entry.pushes)
                forces.Books[push.Key] = (forces.Books.TryGetValue(push.Key, out float sum) ? sum : 0f) + push.Value * here;
        }
        if (people > 0f)
        {
            forces.Prosperity /= people;
            forces.Industry /= people;
            forces.Landless /= people;
            forces.Settled /= people;
            foreach (PartyIdeology ideology in forces.Books.Keys.ToList()) forces.Books[ideology] /= people;
        }
        foreach (KeyValuePair<SocialClass, float> pair in InstitutionSystem.GetClassGrievances(empire)) forces.Grievances[pair.Key] = pair.Value / 100f;
        IdeologyPressureSource pressure = empire.data.constitutional_economy?.ideology_pressure?.OrderByDescending(source => source.amount).FirstOrDefault();
        if (pressure != null && pressure.amount > 0f)
        {
            forces.Foreign = pressure.ideology;
            forces.ForeignPressure = PublicOpinionSystem.GetPressure(empire, pressure.ideology);
            forces.External = PublicOpinionSystem.ExternalSusceptibility(empire);
        }
        if (IdeologyEducationSystem.TryPlan(empire, out PartyIdeology taught, out float taughtShare, out float until))
        {
            forces.School = taught;
            forces.SchoolPush = taughtShare;
            forces.SchoolUntil = until;
        }
        forces.Orthodox = AncientSchoolsSystem.Orthodox(culture);
        forces.Moods = IdeologyMoodSystem.Of(empire);
        return forces;
    }
}
