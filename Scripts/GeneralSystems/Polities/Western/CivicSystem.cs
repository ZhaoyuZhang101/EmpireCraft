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

// 罗马一系的公民权、凯旋式与竞技(施行「罗马法」以后，到封建化、近代化为止)。
//   · 本族的城生来是公民；外族城归附后先是同盟，再得拉丁权，再得公民权：越往上出兵越多、越安分；
//   · 给得慢，等不及的城攒怨气，攒够了几座盟城一起起兵(同盟战争)。打完城都收回来：盟城赢了当场得公民权，朝廷赢了也得让一等；
//   · 打了胜仗、战功最大的将军回京办凯旋式：名望大涨、所部归心、都城欢悦，十年里也更可能被拥立(见 MilitaryCoupSystem)；
//   · 君主花国库办竞技买民心，欢悦几年就散。
public static class CivicSystem
{
    public const string Culture = "Roma", Law = "western_roman_law";
    private static CivicRules Rules => CivicRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static float Roll => UnityEngine.Random.value;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    // 中央：帝国的核心国；保留外交权的自治成员自己算一国
    internal static Kingdom Root(Kingdom kingdom) => kingdom.GetEmpire() is { } empire && (kingdom == empire.CoreKingdom || kingdom.GetRegime()?.IsAllowDiplomacy() == false) &&
        Alive(empire.CoreKingdom) ? empire.CoreKingdom : kingdom;

    public static bool Applies(Kingdom kingdom) => Rules.enabled && Roman(kingdom);

    // 罗马一系：施行「罗马法」以后，到封建化、近代化为止(土地之争也照这个算，见 AgrarianSystem)
    internal static bool Roman(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return false;
        Kingdom root = Root(kingdom);
        RegimeType? type = root.GetRegime()?.type;
        return type != null && type != RegimeType.Feudalism && type != RegimeType.Modern && CultureService.GetRealmCulture(root) == Culture && InstitutionSystem.IsEnacted(Culture, Law) &&
               // 改信了一神教的城邦(中世纪的市镇共和国)不算；罗马帝国自己改信了照旧
               (root.IsEmpire() || !ReligionFaith.IsExclusive(root.religion));
    }

    public static CivicState Of(Kingdom kingdom) => Alive(kingdom) ? Root(kingdom).GetOrCreate().civic : null;

    private static List<Kingdom> Members(Kingdom root) => root.GetEmpire() is { } empire && empire.CoreKingdom == root
        ? empire.kingdoms_list.Where(member => Alive(member) && Root(member) == root).ToList() : new List<Kingdom> { root };

    internal static List<City> Cities(Kingdom root) => Members(root).SelectMany(member => member.cities).Where(Alive).ToList();

    // 几等；不归这一套管的为 -1
    public static int Rank(City city)
    {
        if (!Alive(city) || !Applies(city.kingdom)) return -1;
        return city.GetOrCreate().civic is { } town && town.realm == Root(city.kingdom).id ? town.rank : Native(city) ? CivicRules.Citizen : CivicRules.Ally;
    }

    private static bool Native(City city) => CultureService.GetMainCulture(city, false) == Culture || city == Root(city.kingdom).capital;

    // 归附时定等；换了主人重定
    private static CivicTown Town(City city, Kingdom root)
    {
        CityExtension.CityExtraData data = city.GetOrCreate();
        if (data.civic?.realm != root.id) data.civic = new CivicTown { realm = root.id, rank = Native(city) ? CivicRules.Citizen : CivicRules.Ally, since = Now };
        return data.civic;
    }

    // 征兵几成(见 CityPopulationSystem.LevyBackground)
    public static float LevyFactor(City city) => Rank(city) is var rank and >= 0 ? Rules.Levy(rank) : 1f;

    // 城里安定度加减几分(见 CityStabilitySystem.LocalPressures)
    public static float StabilityShift(City city)
    {
        int rank = Rank(city);
        if (rank < 0) return 0f;
        CivicState state = Of(city.kingdom);
        return Rules.Calm(rank, state?.anger ?? 0f) + Rules.Joy(state?.joy ?? 0f, city == Root(city.kingdom).capital);
    }

    #region 每年：给公民权、怨气、竞技

    public static void Yearly(Kingdom kingdom)
    {
        if (Root(kingdom) != kingdom) return;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (!Applies(kingdom))
        {
            if (data.civic is { war: < 0L }) data.civic = null;
            return;
        }
        CivicState state = data.civic ??= new CivicState();
        state.joy = Math.Max(0f, state.joy - Rules.joy_fade);
        if (state.war >= 0L || !kingdom.HasRulerPerson()) return;
        bool wise = RulerQualitySystem.Of(kingdom) == RulerQualitySystem.Grade.Wise;
        List<City> cities = Cities(kingdom);
        float waiting = 0f;
        var raised = new Dictionary<int, List<City>>();
        foreach (City city in cities)
        {
            CivicTown town = Town(city, kingdom);
            // 日久同化了的直接是公民
            if (town.rank < CivicRules.Citizen && Native(city)) Raise(town, CivicRules.Citizen);
            int years = Date.getYearsSince(town.since);
            if (Roll < Rules.Grant(town.rank, years, wise))
            {
                Raise(town, town.rank + 1);
                if (!raised.TryGetValue(town.rank, out List<City> list)) raised[town.rank] = list = new List<City>();
                list.Add(city);
            }
            else waiting += Rules.Impatience(town.rank, years);
        }
        foreach (KeyValuePair<int, List<City>> pair in raised)
            Tell(kingdom, default, pair.Key == CivicRules.Citizen ? "civic_citizen" : "civic_latin", kingdom.GetKingdomName(), pair.Value[0].GetCityName(), pair.Value.Count);
        state.anger = Rules.Anger(state.anger, cities.Count == 0 ? 0f : waiting / cities.Count);
        if (state.anger >= Rules.yield_at && Roll < Rules.yield * (wise ? 2f : 1f)) Enfranchise(kingdom, state);
        else if (state.anger >= Rules.rise_at && Roll < Rules.rise) Rise(kingdom, state);
        if (state.war < 0L && cities.Count >= Rules.games_cities && Roll < (Restless(kingdom) ? Rules.games_need : Rules.games)) Games(kingdom, state);
    }

    // 老兵落户的城升一等(见 AgrarianSystem)
    internal static void Advance(City city)
    {
        if (Rank(city) is >= 0 and < CivicRules.Citizen && Town(city, Root(city.kingdom)) is { } town) Raise(town, town.rank + 1);
    }

    private static void Raise(CivicTown town, int rank)
    {
        town.rank = Math.Min(CivicRules.Citizen, rank);
        town.since = Now;
    }

    // 朝廷让步：全国外族城一律升一等
    private static void Enfranchise(Kingdom kingdom, CivicState state)
    {
        foreach (City city in Cities(kingdom))
            if (Town(city, kingdom) is { rank: < CivicRules.Citizen } town) Raise(town, town.rank + 1);
        state.anger = Rules.after_war;
        Tell(kingdom, kingdom.RulerPerson(), "civic_edict", kingdom.RulerPerson().Name, kingdom.GetKingdomName());
    }

    private static bool Restless(Kingdom kingdom) => Alive(kingdom.capital) && kingdom.capital.GetOrCreate().stability is { stability: < 50f };

    private static void Games(Kingdom kingdom, CivicState state)
    {
        int cost = Rules.Cost(StateDebtSystem.AnnualStableIncome(kingdom), Rules.games_cost);
        if (!Alive(kingdom.capital) || kingdom.GetMoney() < cost * (double)Rules.games_reserve) return;
        kingdom.SubMoney(cost, TreasuryCategory.Rites);
        kingdom.capital.AddMoney(cost);
        state.joy = Math.Min(100f, state.joy + Rules.games_joy);
        Tell(kingdom, kingdom.RulerPerson(), "civic_games", kingdom.RulerPerson().Name, kingdom.capital.GetCityName());
    }

    #endregion

    #region 凯旋(见 WarHonors.Reward)

    public static bool Triumph(Kingdom core, PersonView general, float merit, string foe)
    {
        if (merit < Rules.triumph_merit || !general.Alive || !Applies(core) || Root(core) != core || !Alive(core.capital)) return false;
        CivicState state = core.GetOrCreate().civic ??= new CivicState();
        int cost = Math.Min(Rules.Cost(StateDebtSystem.AnnualStableIncome(core), Rules.triumph_cost), (int)Math.Max(0, Math.Min(int.MaxValue, core.GetMoney())));
        if (cost > 0)
        {
            core.SubMoney(cost, TreasuryCategory.Rites);
            core.capital.AddMoney(cost);
        }
        state.joy = Math.Min(100f, state.joy + Rules.triumph_joy);
        state.triumphator = general.Identity?.id ?? -1L;
        state.triumph_at = Now;
        general.AddRenown(Rules.triumph_renown);
        Endear(core, general, Rules.triumph_bond);
        Tell(core, general, "civic_triumph", general.Name, core.capital.GetCityName(), foe);
        return true;
    }

    // 他所部与他的情分加几分
    internal static void Endear(Kingdom core, PersonView general, float gain)
    {
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All().Where(pair => FrontSystem.Realm(pair.kingdom) == core).ToList())
            if (corps.bond_general >= 0L && (corps.bond_general == general.Identity?.id || corps.bond_general == general.Id)) corps.bond = Math.Min(100f, CorpsSystem.Bond(corps) + gain);
    }

    // 凯旋的余威还在：兵变机会乘几(见 MilitaryCoupSystem.Yearly)
    public static float CoupFactor(Kingdom core, PersonView general) => Of(core) is { triumph_at: >= 0d } state && general.Identity != null && state.triumphator == general.Identity.id &&
        Date.getYearsSince(state.triumph_at) < Rules.triumph_years ? Rules.triumph_coup : 1f;

    #endregion

    #region 同盟战争

    public static bool Fighting(Kingdom kingdom) => Of(kingdom) is { war: >= 0L };

    // 没有公民权的城最多的那一国(核心国或行省)，那几城一起自立
    private static bool Rise(Kingdom root, CivicState state)
    {
        if (DiplomacyLaws.WarBlocked || SecessionGate.Forbids()) return false;
        (Kingdom crown, List<City> allies) = Members(root).Where(member => Alive(member.capital)).Select(member => (member, member.cities.Where(city => Alive(city) && city != member.capital &&
            Town(city, root).rank < CivicRules.Citizen).ToList())).OrderByDescending(item => item.Item2.Count).ThenBy(item => item.member.id).FirstOrDefault();
        if (crown == null || allies.Count < Rules.least_cities) return false;
        foreach (City city in allies)
            if (!city.HasLeaderPerson()) CityPopulationSystem.EnsureLeader(city);
        City seat = allies.Where(city => city.LeaderPerson().Alive).OrderByDescending(CityPopulationSystem.GetBackgroundTotal).ThenBy(city => city.id).FirstOrDefault();
        if (seat == null) return false;
        PersonView leader = seat.LeaderPerson();
        string name = leader.Name, place = seat.GetCityName();
        if (!InnerWar.Rise(state, crown, seat, leader, allies, EmpireWarType.地方独立, string.Format(LM.Get("civic_war_name"), root.GetKingdomName()))) return false;
        state.crown = crown.id;
        state.wars++;
        // 起兵的是行省，中央来平
        if (crown != root && InnerWar.Of(state.war) is { } war && !war.isInWarWith(root, World.world.kingdoms.get(state.realm))) war.joinDefenders(root);
        Tell(root, leader, "civic_risen", place, allies.Count, name);
        return true;
    }

    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data != null && Of(war.getMainDefender()) is { } state && state.war == war.data.id) state.verdict = (int)winner;
    }

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom) || kingdom.GetOrCreate().civic is not { war: >= 0L } state) continue;
            try
            {
                if (InnerWar.Decided(state, out Kingdom realm, out WarWinner winner)) Settle(kingdom, state, realm, winner);
            }
            catch (Exception exception)
            {
                kingdom.GetOrCreate().civic = null;
                LogService.LogWarning($"[EmpireCraft][公民] {kingdom.data?.name} 结算失败: {exception}");
            }
        }
    }

    private static void Settle(Kingdom root, CivicState state, Kingdom realm, WarWinner winner)
    {
        Kingdom crown = World.world.kingdoms.get(state.crown);
        InnerWar.Return(state.cities, Alive(crown) ? crown : root, realm, World.world.wars.get(state.war), true);
        // 盟城赢了、讲和了当场得公民权；朝廷赢了也让一等
        foreach (City city in Cities(root))
            if (Town(city, root) is { rank: < CivicRules.Citizen } town) Raise(town, winner == WarWinner.Defenders ? town.rank + 1 : CivicRules.Citizen);
        state.war = state.realm = state.capital = state.crown = -1L;
        state.verdict = -1;
        state.cities = null;
        state.anger = Rules.after_war;
        Tell(root, root.RulerPerson(), winner == WarWinner.Defenders ? "civic_war_won" : "civic_war_yield", root.GetKingdomName());
    }

    #endregion

    #region 界面用

    public static string Text(Kingdom kingdom)
    {
        if (!Applies(kingdom) || Of(kingdom) is not { } state) return null;
        Kingdom root = Root(kingdom);
        List<City> cities = Cities(root);
        int Count(int rank) => cities.Count(city => Rank(city) == rank);
        string text = string.Format(LM.Get("civic_text"), Count(CivicRules.Citizen), Count(CivicRules.Latin), Count(CivicRules.Ally));
        if (state.war >= 0L) text += LM.Get("list_separator") + LM.Get("civic_text_war");
        else if (state.anger >= 10f) text += LM.Get("list_separator") + string.Format(LM.Get("civic_text_anger"), state.anger.ToString("0"));
        if (state.joy >= 10f) text += LM.Get("list_separator") + string.Format(LM.Get("civic_text_joy"), state.joy.ToString("0"));
        return text;
    }

    public static string RankText(City city) => Rank(city) is var rank and >= 0 ? LM.Get("civic_rank_" + rank) : null;

    #endregion

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][公民] {kingdom.GetKingdomName()}：{text}");
    }
}
