using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 等级会议·贵族联盟：强征、违约攒声势，满了起兵；国王输了被迫立约，赢了可以废约，打不出结果就重申旧约
public static partial class EstatesSystem
{
    #region 声势

    private static float CityMind(Kingdom kingdom, EstatesState state, City city)
    {
        CityExtension.CityExtraData data = city.GetOrCreate();
        bool breached = state.clauses.Any(clause => clause.broken > 0 && clause.estate == data.estate);
        float mind = EstatesRules.Mind(state.league, RoyalPower.PrivateShare(city), data.estate, breached, data.estate_courted > Now, city.id);
        // 议会领头时市民也跟；贵族养在宫里就不想反了
        if (data.estate == EstatesRules.Burghers && Parliamentary(kingdom, state)) mind += Rules.parliament_towns;
        if (data.estate == EstatesRules.Nobles) mind -= Rules.court_mind * state.court / 100f;
        return Math.Max(0f, Math.Min(100f, mind));
    }

    // 各城主的心思：入盟、动摇、忠于国王。被夺了邑的城听夺它那一家的
    public static (List<City> joined, List<City> wavering, List<City> loyal) Sides(Kingdom kingdom, EstatesState state)
    {
        var joined = new List<City>();
        var wavering = new List<City>();
        var loyal = new List<City>();
        foreach (City city in kingdom.cities)
        {
            if (!Alive(city)) continue;
            float mind = city == kingdom.capital || state.league <= 0f ? 0f : CityMind(kingdom, state, RoyalPower.SeatOf(city));
            (mind >= Rules.join_at ? joined : mind >= Rules.waver_at ? wavering : loyal).Add(city);
        }
        return (joined, wavering, loyal);
    }

    // 盟主：入盟的城主里兵最多的；没人入盟 = 空
    public static City Leader(IEnumerable<City> joined) => joined.Where(city => RoyalPower.SeatOf(city) == city && city.LeaderPerson().Alive)
        .OrderByDescending(RoyalPower.HoldingTroops).ThenByDescending(CityPopulationSystem.Households).FirstOrDefault();

    // 联盟与国王各拿得出多少兵：本国的兵按户数分，联盟另加自家的私兵
    public static (float league, float crown) Forces(Kingdom kingdom, EstatesState state, List<City> joined)
    {
        if (state.war >= 0L) return (Realm(state.realm) is { } realm ? WarSituation.SideWarriors(realm) : 0f, WarSituation.SideWarriors(kingdom));
        float total = Math.Max(1, kingdom.cities.Where(Alive).Sum(CityPopulationSystem.Households)), army = Math.Max(WarSituation.SideWarriors(kingdom), total * 0.02f);
        float share = joined.Sum(CityPopulationSystem.Households) / total;
        return (army * share + joined.Sum(RoyalPower.PrivateTroops), army * (1f - share));
    }

    private static void StepLeague(Kingdom kingdom, EstatesState state)
    {
        int temper = Temper(kingdom);
        float drift = state.owed > 0L || Breaches(state) > 0 ? -Rules.grudge_yearly : -Rules.calm_yearly;
        if (state.road == EstatesRules.Absolute && temper < 0) drift = Rules.tyranny_yearly;
        drift -= Rules.CourtCalm(state.court);
        state.league = Math.Max(0f, Math.Min(100f, state.league + drift / 12f));
        // 欠得久了也就算了
        if (state.league <= 0f) state.owed = 0L;
        if (state.league < Rules.rise_at * 0.6f) return;
        if (state.league >= Rules.rise_at && Rise(kingdom, state, false)) return;
        if (UnityEngine.Random.value >= 0.1f) return;
        // 国王自己的对策：明君、中主认账，昏暴、刚愎之君觉得打得过就先动手
        if (Stance(kingdom) >= 0)
        {
            if (!Refund(kingdom)) Reaffirm(kingdom);
            return;
        }
        (List<City> joined, _, _) = Sides(kingdom, state);
        (float league, float crown) = Forces(kingdom, state, joined);
        if (joined.Count > 0 && crown > league * 2f) Rise(kingdom, state, true);
    }

    // 重申约章：违过的一笔勾销，王权让一步
    public static bool Reaffirm(Kingdom kingdom)
    {
        if (Of(kingdom) is not { } state || state.war >= 0L || state.league <= 0f) return false;
        foreach (EstatesClause clause in state.clauses) clause.broken = 0;
        state.league = Math.Max(0f, state.league - 25f);
        RoyalPower.Shift(kingdom, -4f);
        Record(kingdom, state, "estates_reaffirmed", kingdom.GetKingdomName());
        return true;
    }

    public static bool CanRefund(Kingdom kingdom) => Of(kingdom) is { owed: > 0L } state && state.war < 0L && kingdom.GetTreasuryBalance() >= state.owed;

    // 退还强征之款
    public static bool Refund(Kingdom kingdom)
    {
        if (!CanRefund(kingdom)) return false;
        EstatesState state = Of(kingdom);
        long sum = state.owed;
        kingdom.SubMoney((int)Math.Min(int.MaxValue, sum), TreasuryCategory.ForcedLevy);
        state.owed = 0L;
        state.league = Math.Max(0f, state.league - 20f);
        Record(kingdom, state, "estates_refunded", kingdom.GetKingdomName(), MoneyDisplay.Format(sum));
        return true;
    }

    // 拉拢动摇者要花多少：一家一个月的岁入
    public static long CourtPrice(Kingdom kingdom, int wavering) => Math.Max(1L, MonthlyIncome(kingdom)) * wavering;

    public static bool Court(Kingdom kingdom)
    {
        if (Of(kingdom) is not { } state || state.war >= 0L) return false;
        List<City> wavering = Sides(kingdom, state).wavering;
        long price = CourtPrice(kingdom, wavering.Count);
        if (wavering.Count == 0 || kingdom.GetTreasuryBalance() < price) return false;
        kingdom.SubMoney((int)Math.Min(int.MaxValue, price), TreasuryCategory.Administration);
        foreach (City city in wavering) RoyalPower.SeatOf(city).GetOrCreate().estate_courted = Now + Rules.court_years * 60d;
        Tell(kingdom, "estates_courted", kingdom.GetKingdomName(), wavering.Count);
        return true;
    }

    // 先发制人：趁联盟没聚齐就打，只有盟主自己的城跟着起兵
    public static bool Strike(Kingdom kingdom) => Of(kingdom) is { } state && state.war < 0L && Rise(kingdom, state, true);

    #endregion

    #region 起兵

    // surprise：国王先动手，联盟只来得及聚起盟主的几城
    private static bool Rise(Kingdom kingdom, EstatesState state, bool surprise)
    {
        if (DiplomacyLaws.WarBlocked || !kingdom.HasRulerPerson() || ThroneWarSystem.Of(kingdom) != null || RegencySystem.Fighting(kingdom) || ConfessionSystem.Fighting(kingdom)) return false;
        List<City> joined = Sides(kingdom, state).joined;
        City seat = Leader(joined);
        if (seat == null) return false;
        List<City> cities = (surprise ? RoyalPower.Holdings(seat) : joined).Where(city => Alive(city) && city.kingdom == kingdom && city != kingdom.capital).ToList();
        // 都城以外的城全反了也得给国王留一座都城，这里天然成立；一座城也凑不出就算了
        if (cities.Count == 0) return false;
        List<long> before = kingdom.cities.Where(Alive).Select(city => city.id).ToList();
        long capital = kingdom.capital.id;
        PersonView leader = seat.LeaderPerson();
        string name = leader.Name;
        bool parliament = Parliamentary(kingdom, state);
        Kingdom realm = KingdomFounding.Found(seat, leader);
        if (!Alive(realm) || realm == kingdom) return false;
        foreach (City city in cities)
            if (city.kingdom == kingdom) city.joinAnotherKingdom(realm);
        War war = InnerWar.Start(realm, kingdom, EmpireWarType.贵族起兵, string.Format(LM.Get(parliament ? "estates_parliament_war_name" : "estates_war_name"), kingdom.GetKingdomName()));
        if (war == null)
        {
            InnerWar.Return(before, kingdom, realm, null, true);
            return false;
        }
        state.session = null;
        state.cities = before;
        state.capital = capital;
        state.realm = realm.id;
        state.war = war.data.id;
        state.verdict = -1;
        state.leader = name;
        state.parliament = parliament;
        state.leader_id = leader.Identity?.id ?? -1L;
        state.start_held = InnerWar.Held(before, realm, war);
        realm.GetOrCreate().estates_bid = new ThroneBid { target = kingdom.id, capital = capital, name = kingdom.data.name, cities = before.ToList() };
        Record(kingdom, state, surprise ? "estates_struck" : parliament ? "estates_parliament_risen" : "estates_risen_log", name, cities.Count, kingdom.GetKingdomName());
        return true;
    }

    // 战争收场(WarPatch.end_war)：城的归属这时不好动，记下胜负，由每月推进收场
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || war.GetEmpireWarType() != EmpireWarType.贵族起兵) return;
        if (Of(war.getMainDefender()) is { } state && state.war == war.data.id) state.verdict = (int)winner;
    }

    private static void StepWar(Kingdom kingdom, EstatesState state)
    {
        Kingdom realm = Realm(state.realm);
        War war = InnerWar.Of(state.war);
        if (state.verdict < 0)
        {
            int progress = war == null ? ThroneWarRules.Lost : ThroneWarRules.Config.Progress(InnerWar.Held(state.cities, realm, war), state.start_held,
                CityOf(state.capital) is { } capital && war._list_attackers.Contains(capital.kingdom), realm != null && realm.cities.Count > 0, false, WarSituation.WarYears(war));
            if (progress == ThroneWarRules.Undecided) return;
            WarWinner winner = progress == ThroneWarRules.Won ? WarWinner.Attackers : progress == ThroneWarRules.Lost ? WarWinner.Defenders : WarWinner.Peace;
            if (war != null) World.world.wars.endWar(war, winner);
            state.verdict = (int)winner;
        }
        else if (war != null) World.world.wars.endWar(war, (WarWinner)state.verdict);
        Settle(kingdom, state, realm, World.world.wars.get(state.war), (WarWinner)state.verdict);
    }

    private static void Settle(Kingdom kingdom, EstatesState state, Kingdom realm, War war, WarWinner winner)
    {
        InnerWar.Return(state.cities, kingdom, realm, war, true);
        if (realm?.data != null) realm.GetOrCreate().estates_bid = null;
        state.war = state.realm = -1L;
        state.verdict = -1;
        state.cities = new List<long>();
        state.last_at = Now;
        string name = kingdom.GetKingdomName();
        if (winner == WarWinner.Attackers)
        {
            // 国王被迫立约：贵族要的全给，加税也得经会议
            foreach (string key in EstatesRules.Demands(EstatesRules.Nobles).Append(EstatesRules.Consent)) Seal(state, key);
            foreach (EstatesClause clause in state.clauses) clause.broken = 0;
            state.sway = Math.Max(-30f, state.sway - Rules.sway_step);
            state.league = 10f;
            RoyalPower.Shift(kingdom, -Rules.lose_power);
            if (!Judge(kingdom, state, realm)) Record(kingdom, state, "estates_charter", state.leader, name);
            else state.league = 0f;
        }
        else if (winner == WarWinner.Defenders)
        {
            // 国王赢了：贵族的约、限制加税的约作废
            state.clauses.RemoveAll(clause => clause.estate == EstatesRules.Nobles || clause.key == EstatesRules.Consent);
            foreach (EstatesClause clause in state.clauses) clause.broken = 0;
            state.sway = Math.Min(30f, state.sway + Rules.sway_step);
            state.league = 0f;
            RoyalPower.Shift(kingdom, Rules.win_power);
            Record(kingdom, state, "estates_crushed", name, state.leader);
        }
        else
        {
            string want = EstatesRules.Wants(EstatesRules.Nobles, state.clauses.Select(clause => clause.key).ToList()).FirstOrDefault();
            if (want != null) Seal(state, want);
            foreach (EstatesClause clause in state.clauses) clause.broken = 0;
            state.league = 25f;
            RoyalPower.Shift(kingdom, -5f);
            Record(kingdom, state, "estates_truce", name, state.leader);
        }
        state.owed = 0L;
        state.defied = 0;
        state.parliament = false;
        state.leader_id = -1L;
    }

    // 逼的那一国先亡了(城一下子全丢了)：他接着用它的国号
    private static void CheckBid(Kingdom realm, KingdomExtension.KingdomExtraData data)
    {
        ThroneBid bid = data.estates_bid;
        if (Realm(bid.target) is { } target)
        {
            if (Of(target)?.realm != realm.id) data.estates_bid = null;
            return;
        }
        data.estates_bid = null;
        if (CityOf(bid.capital)?.kingdom != realm) return;
        realm.setName(bid.name);
        Tell(realm, "estates_replaced", realm.RulerPerson().Name, bid.name);
        LogService.LogInfo($"[EmpireCraft][等级会议] {bid.name} 亡于贵族起兵，{realm.RulerPerson().Name} 接着用它的国号");
    }

    #endregion
}
