using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 罗马一系的土地与奴隶(管得着的国同公民权，见 CivicSystem.Roman)。
//   · 连年打仗、奴隶又多，大地产就吞小农：出的兵少了，平民怨气涨；太平久了慢慢退；
//   · 有人提公地改革：成了分田、消怨，没成就搁置，平民闹得凶时提案的人可能当街送命；
//   · 兵源枯了又打着仗，改募无地者当兵：兵源不再吃紧；
//   · 大仗收场，老兵要授田：朝廷出钱安置到外族城，那座城随之升一等；拖久了由最有兵的将军来给，老兵从此认他；
//   · 都城的俘奴转卖到各地庄园，奴隶多又压不住的城会爆发起义(走农民起义的流程，见 LandEconomySystem.StartSlaveRebellion)。
public static class AgrarianSystem
{
    private static AgrarianRules Rules => AgrarianRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static float Roll => UnityEngine.Random.value;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static int Since(double time) => time < 0d ? 1000 : Date.getYearsSince(time);

    public static bool Applies(Kingdom kingdom) => Rules.enabled && CivicSystem.Roman(kingdom);

    public static AgrarianState Of(Kingdom kingdom) => kingdom?.data == null || kingdom.isRekt() || kingdom.wild ? null : CivicSystem.Root(kingdom).GetOrCreate().agrarian;

    // 征兵几成(见 CityPopulationSystem.LevyBackground)
    public static float LevyFactor(City city) => Of(city?.kingdom) is { } state ? Rules.Levy(state.estate, state.enlisted) : 1f;
    // 城里安定度加减几分(见 CityStabilitySystem.LocalPressures)
    public static float StabilityShift(City city) => Of(city?.kingdom) is { } state ? Rules.Calm(state.anger) : 0f;
    // 给老兵分过田的将军，兵变机会乘几(见 MilitaryCoupSystem.Yearly)
    public static float CoupFactor(Kingdom core, PersonView general) => Of(core) is { patron: >= 0L } state && general.Identity?.id == state.patron &&
        Since(state.patron_at) < Rules.patron_years ? Rules.patron_coup : 1f;

    private static float SlaveShare(City city) => SlaverySystem.Slaves(city) / Math.Max(1f, CityPopulationSystem.GetBackgroundTotal(city));

    public static void Yearly(Kingdom kingdom)
    {
        if (CivicSystem.Root(kingdom) != kingdom) return;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (!Applies(kingdom))
        {
            data.agrarian = null;
            return;
        }
        AgrarianState state = data.agrarian ??= new AgrarianState { estate = Rules.start_estate };
        if (!kingdom.HasRulerPerson()) return;
        List<City> cities = CivicSystem.Cities(kingdom);
        bool war = EstatesSystem.Fighting(kingdom), wise = RulerQualitySystem.Of(kingdom) == RulerQualitySystem.Grade.Wise;
        float people = Math.Max(1f, cities.Sum(CityPopulationSystem.GetBackgroundTotal));
        state.estate = Rules.Estate(state.estate, war, cities.Sum(SlaverySystem.Slaves) / people);
        state.anger = Rules.Anger(state.anger, state.estate);
        Market(kingdom, cities);
        if (Roll < Rules.Propose(state.estate, state.anger, Since(state.reform_at))) Reform(kingdom, state, cities, wise);
        if (!state.enlisted && Roll < Rules.Enlist(state.estate, war))
        {
            state.enlisted = true;
            Tell(kingdom, default, "agrarian_enlist", kingdom.GetKingdomName());
        }
        if (state.due >= 0d) Settle(kingdom, state, cities, wise);
        if (state.slave_war < 0L) Uprising(kingdom, state, cities);
    }

    // 都城多出来的俘奴转卖到各地庄园(人口最多的几座城)
    private static void Market(Kingdom kingdom, List<City> cities)
    {
        City capital = kingdom.capital;
        if (!CityPopulationSystem.AbstractPopulationEnabled || !Alive(capital)) return;
        float extra = (SlaverySystem.Slaves(capital) - CityPopulationSystem.GetBackgroundTotal(capital) * Rules.market_at) * Rules.market;
        List<City> farms = cities.Where(city => city != capital).OrderByDescending(CityPopulationSystem.GetBackgroundTotal).ThenBy(city => city.id).Take(4).ToList();
        if (extra < 1f || farms.Count == 0 || CityPopulationSystem.Get(capital)?.groups is not { } groups) return;
        float share = extra / SlaverySystem.Slaves(capital);
        foreach (PopGroup group in groups.Where(group => group.social_class == SocialClass.Slave && group.Background > 0f).ToList())
        {
            float sold = CityPopulationSystem.RemoveBackground(group, group.Background * share) / farms.Count;
            if (sold <= 0f) continue;
            foreach (City farm in farms) CityPopulationSystem.AddBackground(farm, SocialClass.Slave, group.culture, group.species, group.ideology, sold);
        }
    }

    #region 公地改革

    // 提案的人：有名望的城主里挑一个
    private static PersonView Tribune(IEnumerable<City> cities)
    {
        List<PersonView> able = cities.Select(city => city.LeaderPerson()).Where(person => person.Alive && person.Identity != null && !person.IsKing)
            .OrderByDescending(person => person.Renown).ThenBy(person => person.Id).Take(5).ToList();
        return able.Count == 0 ? default : able[UnityEngine.Random.Range(0, able.Count)];
    }

    private static void Reform(Kingdom kingdom, AgrarianState state, List<City> cities, bool wise)
    {
        PersonView tribune = Tribune(cities);
        if (!tribune.Exists) return;
        state.reform_at = Now;
        // 君主当政的(元首、皇帝)说了算，元老院拦不大住
        bool throne = !RepublicSystem.IsRepublic(kingdom.GetEmpire()) && kingdom.IsEmpire();
        if (Roll < Rules.Pass(state.estate, state.anger, throne, wise))
        {
            state.estate = Math.Max(0f, state.estate - Rules.reform_cut);
            state.anger = Math.Max(0f, state.anger - Rules.reform_calm);
            if (LandEconomySystem.IsLandMarketOpen(kingdom))
                foreach (City city in cities) LandEconomySystem.RedistributeLand(city);
            tribune.AddRenown(Rules.tribune_renown);
            Tell(kingdom, tribune, "agrarian_passed", tribune.Name, kingdom.GetKingdomName());
            return;
        }
        if (Roll >= Rules.Kill(state.anger, throne))
        {
            state.anger = Math.Min(100f, state.anger + Rules.shelve_anger);
            Tell(kingdom, tribune, "agrarian_shelved", tribune.Name);
            return;
        }
        state.martyrs++;
        state.anger = Math.Min(100f, state.anger + Rules.kill_anger);
        Tell(kingdom, tribune, "agrarian_killed", tribune.Name, kingdom.capital?.GetCityName() ?? kingdom.GetKingdomName());
        FactionPeople.Execute(tribune, LM.Get("death_cause_agrarian"), kingdom.RulerPerson());
    }

    #endregion

    #region 老兵授田

    // 仗打完了(WarPatch.end_war)：打满几年的大仗，回来的老兵要田；奴隶起义平定了，庄园也伤了元气
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null) return;
        foreach (Kingdom kingdom in war._list_attackers.Concat(war._list_defenders).ToList())
        {
            if (Of(kingdom) is not { } state || CivicSystem.Root(kingdom) != kingdom) continue;
            if (state.slave_war == war.data.id)
            {
                state.slave_war = -1L;
                state.estate = Math.Max(0f, state.estate - Rules.slave_cut);
                Tell(kingdom, default, winner == WarWinner.Defenders ? "agrarian_slaves_crushed" : "agrarian_slaves_free", kingdom.GetKingdomName());
            }
            else if (state.due < 0d && WarSituation.WarYears(war) >= Rules.war_years) state.due = Now;
        }
    }

    private static void Settle(Kingdom kingdom, AgrarianState state, List<City> cities, bool wise)
    {
        int cost = Rules.Cost(StateDebtSystem.AnnualStableIncome(kingdom));
        // 安置到还没得公民权的城；没有就安置到最小的城
        City colony = cities.Where(city => city != kingdom.capital).OrderBy(CivicSystem.Rank).ThenBy(CityPopulationSystem.GetBackgroundTotal).ThenBy(city => city.id).FirstOrDefault();
        if (colony != null && kingdom.GetMoney() >= cost * (double)Rules.grant_reserve && Roll < Rules.grant * (wise ? 1.6f : 1f))
        {
            kingdom.SubMoney(cost, TreasuryCategory.Rites);
            colony.AddMoney(cost);
            CivicSystem.Advance(colony);
            state.anger = Math.Max(0f, state.anger - Rules.grant_calm);
            state.due = -1d;
            Tell(kingdom, default, "agrarian_colony", kingdom.GetKingdomName(), colony.GetCityName());
            return;
        }
        if (Since(state.due) < Rules.grant_wait) return;
        PersonView general = Strongest(kingdom);
        if (!general.Alive || general.Identity == null || general.IsKing) return;
        state.due = -1d;
        state.patron = general.Identity.id;
        state.patron_at = Now;
        general.AddRenown(Rules.patron_renown);
        CivicSystem.Endear(kingdom, general, Rules.patron_bond);
        Tell(kingdom, general, "agrarian_patron", general.Name);
    }

    // 手里兵最多的将军
    private static PersonView Strongest(Kingdom kingdom) => CorpsSystem.All().Where(pair => FrontSystem.Realm(pair.kingdom) == kingdom)
        .Select(pair => pair.corps).Where(corps => CorpsSystem.GeneralKey(corps) >= 0L && !CorpsSystem.GeneralView(corps).IsKing)
        .GroupBy(CorpsSystem.GeneralKey).OrderByDescending(group => group.Sum(corps => corps.strength)).ThenBy(group => group.Key)
        .Select(group => CorpsSystem.GeneralView(group.First())).FirstOrDefault(person => person.Alive);

    #endregion

    // 奴隶最多、又压不住的那座城先起
    private static void Uprising(Kingdom kingdom, AgrarianState state, List<City> cities)
    {
        City city = cities.Where(item => item != item.kingdom.capital && SlaveShare(item) >= Rules.slaves_at && SerfdomSystem.Loose(item))
            .OrderByDescending(SlaveShare).ThenBy(item => item.id).FirstOrDefault();
        if (city == null || Roll >= Rules.SlaveRise(SlaveShare(city), Since(state.slave_at))) return;
        Kingdom rebel = LandEconomySystem.StartSlaveRebellion(city, Rules.slave_fervor + SlaveShare(city));
        if (rebel == null) return;
        // 跟着起事的都自由了
        if (CityPopulationSystem.Get(city) is { } people) SlaverySystem.Convert(city, people, SocialClass.Slave, SocialClass.Peasant, float.MaxValue);
        state.slave_at = Now;
        state.slave_wars++;
        state.slave_war = rebel.getWars().FirstOrDefault(war => war?.data != null && !war.hasEnded())?.data.id ?? -1L;
        // 起事的地方归行省管，中央也来平
        if (state.slave_war >= 0L && World.world.wars.get(state.slave_war) is { } started && !started.isInWarWith(kingdom, rebel)) started.joinDefenders(kingdom);
        LogService.LogInfo($"[EmpireCraft][公地] {city.data.name} 奴隶起义");
    }

    // 国家悬停
    public static string Text(Kingdom kingdom)
    {
        if (!Applies(kingdom) || Of(kingdom) is not { } state) return null;
        string text = string.Format(LM.Get("agrarian_text"), state.estate.ToString("0"), ((1f - Rules.Levy(state.estate, state.enlisted)) * 100f).ToString("0"));
        void Add(string part) => text += LM.Get("list_separator") + part;
        if (state.anger >= 10f) Add(string.Format(LM.Get("agrarian_text_anger"), state.anger.ToString("0")));
        if (state.enlisted) Add(LM.Get("agrarian_text_enlisted"));
        if (state.due >= 0d) Add(LM.Get("agrarian_text_due"));
        else if (state.patron >= 0L && Since(state.patron_at) < Rules.patron_years && PersonView.Of(SpecificClanManager.getPerson(state.patron)) is { Alive: true } patron)
            Add(string.Format(LM.Get("agrarian_text_patron"), patron.Name));
        if (state.slave_war >= 0L) Add(LM.Get("agrarian_text_slaves"));
        return text;
    }

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][公地] {kingdom.GetKingdomName()}：{text}");
    }
}
