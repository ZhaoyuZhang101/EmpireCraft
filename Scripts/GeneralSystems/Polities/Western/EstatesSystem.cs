using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国王与等级会议(西方封建王国；用户 2026-12-23 "接着做国王与等级会议"。原型大宪章、英国议会、法国三级会议、投石党)。
// 国王缺钱就得开会：贵族、教士、市民各自开价，应了就给钱，让出去的权记成约章；
//   ① 会议：打仗缺饷、国库亏空、新王即位、约定之期到了就召集；议上几个月付诸表决，三级过两级即成(市民要有"等级会议"科技才入席)；
//   ② 强征：不经会议把钱拿走，违约记一笔，贵族联盟的声势上涨；满了起兵，胜负决定约章存废(见 EstatesSystem.League)；
//   ③ 两条路：约章多、王权低走向议会王权(税收稳，国库见底时不准对外开战)；王权高、打赢了联盟走向绝对王权(不再开会，缺钱就征，遇上昏君怨气涨得快)。
// 只管自己做主的王国(同王位之争)，帝国有帝国议会。数值在根目录 EstatesRules.json。只在主线程调用
public static partial class EstatesSystem
{
    public const string TechEstates = "estates_assembly", NodeCharter = "western_great_charter", NodeEstates = "western_secular_estates",
        NodeCentral = "western_centralized_monarchy";

    private const int MaxRecords = 14;

    private static EstatesRules Rules => EstatesRules.Config;
    private static double Now => World.world.getCurWorldTime();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static Kingdom Realm(long id) => id < 0L ? null : World.world.kingdoms.get(id) is { } kingdom && Alive(kingdom) ? kingdom : null;
    private static City CityOf(long id) => id < 0L ? null : World.world.cities.get(id) is { } city && Alive(city) ? city : null;

    public static EstatesState Of(Kingdom kingdom) => kingdom?.data == null ? null : kingdom.GetOrCreate().estates;

    // 教会之国：教宗国、教区、主教领、骑士团国。君位靠推举委派，没有国王与三级讨价还价这回事，不开会
    private static bool Clerical(Kingdom kingdom) => PapacySystem.IsOrderState(kingdom) || HolyRomanSystem.IsEcclesiastical(kingdom);

    // 管得着的国：自己做主、有国库的西方封建王国；教会之国、贵族起兵时自立的那一国不算
    public static bool Applies(Kingdom kingdom) => ThroneWarSystem.Applies(kingdom) && RoyalPower.Applies(kingdom) && TreasurySystem.Enabled(kingdom) &&
        kingdom.cities.Count >= Rules.min_cities && kingdom.capital != null && kingdom.GetOrCreate().estates_bid == null && !Clerical(kingdom);

    private static bool Has(Kingdom kingdom, string node) => InstitutionSystem.IsEnacted(CultureService.GetRealmCulture(kingdom), node);

    #region 约章的效力

    public static EstatesClause Clause(EstatesState state, string key) => state?.clauses.FirstOrDefault(clause => clause.key == key);

    // 立着这条约、管得着的国才受它约束
    public static bool Bound(Kingdom kingdom, string key) => Of(kingdom) is { active: true } state && Clause(state, key) != null;

    private static float Ceded(EstatesState state) => state.clauses.Sum(clause => EstatesRules.Cost(clause.key));

    // 王权的底子(RoyalPower.Target)：让出去的权往下拉，绝对王权往上抬
    public static float PowerShift(Kingdom kingdom) => Of(kingdom) is { active: true } state
        ? (state.road == EstatesRules.Absolute ? 15f : state.road == EstatesRules.Parliament ? -5f : 0f) - Ceded(state) * Rules.clause_drag : 0f;

    // 收税几成(TreasurySystem.CollectResidentTax)
    public static float TaxFactor(City city)
    {
        if (Of(city?.kingdom) is not { active: true } state) return 1f;
        float factor = state.road == EstatesRules.Parliament ? Rules.parliament_tax : 1f;
        int estate = city.GetOrCreate().estate;
        if (estate == EstatesRules.Clergy && Clause(state, EstatesRules.Church) != null) factor *= Rules.church_tax;
        if (estate == EstatesRules.Burghers && Clause(state, EstatesRules.Towns) != null) factor *= Rules.towns_tax;
        return factor;
    }

    // 征兵几成(RoyalPower.LevyFactor)：国王出兵在外，贵族的城少出
    public static float LevyFactor(City city) => Of(city?.kingdom) is { active: true, abroad: true } state &&
        city.GetOrCreate().estate == EstatesRules.Nobles && Clause(state, EstatesRules.Abroad) != null ? Rules.abroad_levy : 1f;

    // 议会王权的国，国库见底时不准对外开战(FeudalVassalService.CanDeclareExternalWar)
    public static bool RefusesWar(Kingdom kingdom) => Of(kingdom) is { active: true, road: EstatesRules.Parliament } && TreasurySystem.Enabled(kingdom) &&
        kingdom.GetTreasuryBalance() <= TreasurySystem.SafetyReserve(kingdom);

    public static float Position(Kingdom kingdom) => Of(kingdom) is { } state ? Position(kingdom, state) : EstatesRules.Position(RoyalPower.Of(kingdom), 0f, 0f, NodeLean(kingdom));

    private static float Position(Kingdom kingdom, EstatesState state) => EstatesRules.Position(RoyalPower.Of(kingdom), Ceded(state), state.sway, NodeLean(kingdom));

    private static float NodeLean(Kingdom kingdom) => (Has(kingdom, NodeCentral) ? 15f : 0f) - (Has(kingdom, NodeCharter) ? 12f : 0f) - (Has(kingdom, NodeEstates) ? 5f : 0f);

    #endregion

    #region 三级

    // 市民入没入席
    public static bool TownsSit(Kingdom kingdom) => TechnologySystem.RealmHasTech(kingdom, TechEstates);

    public static List<City> Cities(Kingdom kingdom, int estate) =>
        kingdom.cities.Where(city => Alive(city) && city.GetOrCreate().estate == estate).ToList();

    // 各城主算哪一级：私兵最多的是贵族之首，余下户数最多的是市民之首，再余下一位是教士；其余照各人的底细，定死不每月变。都城归国王，不算
    private static void Classify(Kingdom kingdom)
    {
        List<City> fiefs = kingdom.cities.Where(city => Alive(city) && city != kingdom.capital).OrderByDescending(RoyalPower.HoldingTroops).ThenBy(city => city.id).ToList();
        kingdom.capital.GetOrCreate().estate = -1;
        if (fiefs.Count == 0) return;
        City noble = fiefs[0];
        City church = fiefs.Skip(1).OrderByDescending(city => ThroneWarRules.Want(false, city.id) == ThroneWarRules.Church).ThenBy(CityPopulationSystem.Households).FirstOrDefault();
        City town = fiefs.Skip(1).Where(city => city != church).OrderByDescending(CityPopulationSystem.Households).FirstOrDefault();
        foreach (City city in fiefs)
            city.GetOrCreate().estate = city == noble ? EstatesRules.Nobles : city == church ? EstatesRules.Clergy : city == town ? EstatesRules.Burghers
                : ThroneWarRules.Want(false, city.id) switch { ThroneWarRules.Church => EstatesRules.Clergy, ThroneWarRules.Tax => EstatesRules.Burghers, _ => EstatesRules.Nobles };
    }

    // 这一级由谁出面：贵族看私兵，其余看户数；一座城也没有的(小国没有教士、市民之城)由都城的人出面
    public static City Speaker(Kingdom kingdom, int estate) => (estate == EstatesRules.Nobles
        ? Cities(kingdom, estate).OrderByDescending(RoyalPower.HoldingTroops) : Cities(kingdom, estate).OrderByDescending(CityPopulationSystem.Households)).FirstOrDefault() ?? kingdom.capital;

    #endregion

    #region 召集

    private static long MonthlyIncome(Kingdom kingdom)
    {
        TreasuryReport report = TreasurySystem.Report(kingdom);
        return report.months <= 0 ? 0L : Math.Max(0L, report.income - Extra(report)) / report.months;
    }

    // 国王开口要多少：几个月的岁入，至少够把国库垫到安全线(岁入刚断的国不至于只要几个钱)
    private static long Asking(Kingdom kingdom) => Math.Max(MonthlyIncome(kingdom) * Rules.ask_months, TreasurySystem.SafetyReserve(kingdom));

    // 批款、强征、卖特许状、借来的钱不算岁入，免得越要越多
    private static long Extra(TreasuryReport report)
    {
        report.income_sources.TryGetValue(nameof(TreasuryCategory.EstatesGrant), out long granted);
        report.income_sources.TryGetValue(nameof(TreasuryCategory.ForcedLevy), out long forced);
        report.income_sources.TryGetValue(nameof(TreasuryCategory.TownCharter), out long towns);
        report.income_sources.TryGetValue(nameof(TreasuryCategory.CityLoan), out long loans);
        return granted + forced + towns + loans;
    }

    public static bool Fighting(Kingdom kingdom) => kingdom.getWars().Any(war => war?.data != null && !war.hasEnded());

    // 该不该开会、为什么：空 = 不用
    private static string Cause(Kingdom kingdom, EstatesState state, bool newKing)
    {
        double years = state.last_at < 0d ? 99d : Date.getYearsSince(state.last_at);
        if (Clause(state, EstatesRules.Regular) != null && years >= Rules.regular_years) return "regular";
        long balance = kingdom.GetTreasuryBalance();
        bool empty = balance <= TreasurySystem.SafetyReserve(kingdom);
        if (Fighting(kingdom) && empty && years >= Rules.war_gap_years) return "war";
        if (newKing && balance < MonthlyIncome(kingdom) * 6L && years >= Rules.crown_gap_years) return "crown";
        return balance <= 0L && years >= Rules.debt_gap_years ? "debt" : "";
    }

    private static EstatesState Ensure(Kingdom kingdom) => kingdom.GetOrCreate().estates ??= new EstatesState();

    // 召开会议。cause 留空 = 不论缘由(神力)，照眼下的情形算
    public static bool Summon(Kingdom kingdom, string cause = "")
    {
        if (!Applies(kingdom) || !kingdom.HasRulerPerson()) return false;
        EstatesState state = Ensure(kingdom);
        if (state.session != null || state.war >= 0L) return false;
        long ask = Asking(kingdom);
        if (ask <= 0L) return false;
        if (cause.Length == 0) cause = Fighting(kingdom) ? "war" : "debt";
        Classify(kingdom);
        state.active = true;
        var held = new HashSet<string>(state.clauses.Select(clause => clause.key));
        var session = new EstatesSession { cause = cause, since = Now, ask = ask, base_ask = ask };
        var weights = new float[EstatesRules.Count];
        float capital = CityPopulationSystem.Households(kingdom.capital);
        for (int estate = 0; estate < EstatesRules.Count; estate++)
        {
            if (estate == EstatesRules.Burghers && !TownsSit(kingdom)) continue;
            // 都城的市民、教士也来开会
            weights[estate] = 1f + Cities(kingdom, estate).Sum(city => (float)CityPopulationSystem.Households(city)) +
                              (estate == EstatesRules.Nobles ? 0f : capital * (estate == EstatesRules.Burghers ? 0.5f : 0.2f));
        }
        if (weights[EstatesRules.Burghers] > 0f && Has(kingdom, NodeEstates)) weights[EstatesRules.Burghers] *= 1.3f;
        int[] seats = EstatesRules.Seats(weights);
        for (int estate = 0; estate < EstatesRules.Count; estate++)
            if (seats[estate] > 0)
                session.stands.Add(new EstatesStand { estate = estate, seats = seats[estate], weight = weights[estate], wants = EstatesRules.Wants(estate, held) });
        state.session = session;
        state.last_at = Now;
        Tell(kingdom, "estates_summoned", kingdom.GetKingdomName(), LM.Get("estates_cause_" + cause), MoneyDisplay.Format(ask));
        LogService.LogInfo($"[EmpireCraft][等级会议] {kingdom.GetKingdomName()} 召集({cause})，要 {ask}，席位 {string.Join("/", seats)}");
        return true;
    }

    #endregion

    #region 每月推进(RoyalHouseSystem.Tick)

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom)) continue;
            KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
            try
            {
                if (data.estates_bid != null) CheckBid(kingdom, data);
                if (Applies(kingdom)) Step(kingdom, Ensure(kingdom));
                else if (data.estates is { active: true } state) Suspend(kingdom, state);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][等级会议] {kingdom.GetKingdomName()} 推进失败: {exception}");
                if (data.estates != null) data.estates.session = null;
            }
        }
    }

    // 入了帝国、改了政体、只剩一两座城：会散了，仗照旧收场，约章留着
    private static void Suspend(Kingdom kingdom, EstatesState state)
    {
        state.session = null;
        if (state.war >= 0L)
        {
            StepWar(kingdom, state);
            return;
        }
        state.active = false;
    }

    private static void Step(Kingdom kingdom, EstatesState state)
    {
        state.active = true;
        if (state.war >= 0L)
        {
            StepWar(kingdom, state);
            return;
        }
        // 王位空着、几家在争：什么都先放下
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Alive || ThroneWarSystem.Of(kingdom) != null)
        {
            state.session = null;
            return;
        }
        long seated = ruler.Identity?.id ?? ruler.Id;
        bool newKing = state.ruler >= 0L && state.ruler != seated;
        if (state.ruler != seated)
        {
            state.ruler = seated;
            // 新王未必认旧怨，旧怨也未必认新王
            if (newKing) state.league *= 0.7f;
        }
        state.abroad = kingdom.getWars().Any(war => war?.data != null && !war.hasEnded() && war.getMainAttacker() == kingdom);
        if (state.session == null) Classify(kingdom);
        foreach (EstatesClause clause in state.clauses.Where(clause => clause.until >= 0d && Now >= clause.until).ToList())
        {
            state.clauses.Remove(clause);
            Tell(kingdom, "estates_lapsed", kingdom.GetKingdomName(), LM.Get("estates_clause_" + clause.key));
        }
        if (state.session != null)
        {
            StepSession(kingdom, state);
            if (state.session != null) return;
        }
        else
        {
            string cause = Cause(kingdom, state, newKing);
            if (cause.Length > 0) Need(kingdom, state, cause);
        }
        // 护国公当政时各家都收着
        if (!state.commonwealth) StepLeague(kingdom, state);
        StepRoad(kingdom, state);
    }

    // 缺钱了：绝对王权直接征，别的开会；约定之期到了，专横的国王索性不开
    private static void Need(Kingdom kingdom, EstatesState state, string cause)
    {
        if (cause == "regular")
        {
            if (state.road != EstatesRules.Absolute && Stance(kingdom) >= 0 && Summon(kingdom, cause)) return;
            state.last_at = Now;
            Clause(state, EstatesRules.Regular).broken++;
            state.league = Math.Min(100f, state.league + Rules.overdue_anger);
            Record(kingdom, state, "estates_overdue", kingdom.GetKingdomName());
            return;
        }
        if (state.road != EstatesRules.Absolute)
        {
            Summon(kingdom, cause);
            return;
        }
        long ask = Asking(kingdom);
        state.last_at = Now;
        if (ask > 0L) Levy(kingdom, state, ask);
    }

    private static void StepRoad(Kingdom kingdom, EstatesState state)
    {
        // 内战的余威慢慢淡去
        state.sway *= 0.998f;
        int road = state.commonwealth ? EstatesRules.Parliament : EstatesRules.Road(Position(kingdom, state), state.road);
        if (road == state.road) return;
        int before = state.road;
        state.road = road;
        Record(kingdom, state, road == EstatesRules.Parliament ? "estates_road_parliament_log" : road == EstatesRules.Absolute ? "estates_road_absolute_log"
            : before == EstatesRules.Parliament ? "estates_road_left_parliament" : "estates_road_left_absolute", kingdom.GetKingdomName());
    }

    // 国王的脾性：1 明君、0 中主与幼主、-1 昏暴
    public static int Temper(Kingdom kingdom) => RulerQualitySystem.Of(kingdom) switch
    {
        RulerQualitySystem.Grade.Wise => 1,
        RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute or RulerQualitySystem.Grade.Tyrant => -1,
        _ => 0
    };

    // 国王肯不肯让步：昏暴之君不肯，平常的国王里也有刚愎的
    public static int Stance(Kingdom kingdom)
    {
        PersonView ruler = kingdom.RulerPerson();
        return Rules.Stance(Temper(kingdom), RulerQualitySystem.Of(kingdom) == RulerQualitySystem.Grade.Average, ruler.Identity?.id ?? ruler.Id);
    }

    #endregion

    #region 会上

    public static int Month(EstatesSession session) => Date.getMonthsSince(session.since);

    // 0 召集、1 议价(表决、兑现当场就完)
    public static int Stage(EstatesSession session) => Month(session) <= 0 ? 0 : 1;

    private static int Breaches(EstatesState state) => state.clauses.Sum(clause => clause.broken);

    public static float Support(Kingdom kingdom, EstatesState state, EstatesStand stand)
    {
        EstatesSession session = state.session;
        bool defending = session.cause == "war" && !state.abroad;
        return Rules.Support(stand.estate, RoyalPower.Of(kingdom), stand.granted, stand.haggled, session.ask / (float)Math.Max(1L, session.base_ask), defending,
            Temper(kingdom), Breaches(state), state.league);
    }

    public static int Ayes(Kingdom kingdom, EstatesState state, EstatesStand stand) => (int)Math.Round(stand.seats * Support(kingdom, state, stand));

    public static float Chance(Kingdom kingdom, EstatesState state) =>
        EstatesRules.Chance(state.session.stands.Select(stand => EstatesRules.Pass(Support(kingdom, state, stand))).ToList());

    public static long Offer(EstatesSession session, EstatesStand stand) =>
        (long)(session.ask * Rules.Offer(stand.weight, session.stands.Sum(item => item.weight), stand.haggled));

    // 应下这一级的要价，王权共少几点；还过价的只剩一条时少让一半
    public static float Price(EstatesStand stand) => stand.wants.Sum(EstatesRules.Cost) * (stand.haggled && stand.wants.Count == 1 ? 0.5f : 1f);

    private static bool CanForce(EstatesState state) => state.road != EstatesRules.Parliament;

    private static void StepSession(Kingdom kingdom, EstatesState state)
    {
        EstatesSession session = state.session;
        if (session.hold > 0)
        {
            session.hold--;
            return;
        }
        List<EstatesStand> open = session.stands.Where(stand => !stand.granted && stand.wants.Count > 0).ToList();
        switch (Rules.Decide(Stance(kingdom), Chance(kingdom, state), Month(session), state.league, CanForce(state), open.Count > 0, open.Any(stand => !stand.haggled)))
        {
            // 先应让得最少的
            case EstatesRules.Grant: open.OrderBy(Price).First().granted = true; break;
            case EstatesRules.Haggle: Bargain(open.Where(stand => !stand.haggled).OrderByDescending(Price).First()); break;
            case EstatesRules.Vote: Vote(kingdom); break;
            case EstatesRules.Force: Force(kingdom); break;
            case EstatesRules.Dissolve: Dissolve(kingdom); break;
        }
    }

    // 还价：两条要价去一条；只有一条的，少给些钱，王权也少让一半
    private static void Bargain(EstatesStand stand)
    {
        stand.haggled = true;
        if (stand.wants.Count > 1) stand.wants.RemoveAt(stand.wants.Count - 1);
    }

    // 表决：各级分别点票，过两级就成；过的几级出钱，应下的要价立为约章
    public static bool Vote(Kingdom kingdom)
    {
        if (Of(kingdom) is not { session: { } session } state) return false;
        List<EstatesStand> passed = session.stands.Where(stand => UnityEngine.Random.value < EstatesRules.Pass(Support(kingdom, state, stand))).ToList();
        state.last_at = Now;
        string cause = LM.Get("estates_cause_" + session.cause);
        if (passed.Count < EstatesRules.Needed(session.stands.Count))
        {
            state.session = null;
            Record(kingdom, state, "estates_refused", kingdom.GetKingdomName(), cause);
            // 等着用钱的国王未必肯罢休
            if (state.road != EstatesRules.Parliament && UnityEngine.Random.value < Rules.DefyChance(Stance(kingdom), session.cause is "war" or "debt", state.league))
                Levy(kingdom, state, session.ask);
            return true;
        }
        long sum = Math.Min(session.ask, passed.Sum(stand => Offer(session, stand)));
        kingdom.AddMoney((int)Math.Min(int.MaxValue, sum), TreasuryCategory.EstatesGrant);
        var made = new List<string>();
        foreach (EstatesStand stand in session.stands.Where(stand => stand.granted && stand.wants.Count > 0))
        {
            RoyalPower.Shift(kingdom, -Price(stand));
            foreach (string want in stand.wants)
            {
                Seal(state, want);
                made.Add(LM.Get("estates_clause_" + want));
            }
        }
        state.league = Math.Max(0f, state.league - 5f - made.Count * 3f);
        state.session = null;
        if (made.Count == 0) Record(kingdom, state, "estates_voted_plain", kingdom.GetKingdomName(), cause, MoneyDisplay.Format(sum));
        else Record(kingdom, state, "estates_voted", kingdom.GetKingdomName(), cause, MoneyDisplay.Format(sum), string.Join(LM.Get("list_separator"), made));
        return true;
    }

    // 立约；已有的重新起算
    private static void Seal(EstatesState state, string key)
    {
        EstatesClause clause = Clause(state, key);
        if (clause == null) state.clauses.Add(clause = new EstatesClause { key = key, estate = EstatesRules.EstateOf(key) });
        clause.since = Now;
        clause.broken = 0;
        clause.until = key == EstatesRules.Church ? Now + Rules.church_years * 60d : -1d;
    }

    // 强征会涨多少声势(界面也看它)
    public static float ForceAnger(Kingdom kingdom, EstatesState state) => Rules.ForceAnger(Clause(state, EstatesRules.Consent) != null, Temper(kingdom),
        (Has(kingdom, NodeCharter) ? 1.3f : 1f) * (Has(kingdom, NodeCentral) ? 0.7f : 1f) * (state.road == EstatesRules.Absolute ? 0.6f : 1f));

    // 强征：会散了，钱照数拿走
    public static bool Force(Kingdom kingdom)
    {
        if (Of(kingdom) is not { session: { } session } state || !CanForce(state)) return false;
        state.session = null;
        state.last_at = Now;
        Levy(kingdom, state, session.ask);
        return true;
    }

    private static void Levy(Kingdom kingdom, EstatesState state, long sum)
    {
        float anger = ForceAnger(kingdom, state);
        kingdom.AddMoney((int)Math.Min(int.MaxValue, sum), TreasuryCategory.ForcedLevy);
        state.forced++;
        state.defied++;
        state.owed += sum;
        if (Clause(state, EstatesRules.Consent) is { } consent) consent.broken++;
        state.league = Math.Min(100f, state.league + anger);
        Record(kingdom, state, "estates_forced", kingdom.GetKingdomName(), MoneyDisplay.Format(sum));
        TownCharterSystem.OnForced(kingdom);
    }

    public static bool Dissolve(Kingdom kingdom)
    {
        if (Of(kingdom) is not { session: not null } state) return false;
        state.session = null;
        state.last_at = Now;
        state.league = Math.Min(100f, state.league + Rules.dissolve_anger);
        state.defied++;
        RoyalPower.Shift(kingdom, 3f);
        Record(kingdom, state, "estates_dissolved", kingdom.GetKingdomName());
        return true;
    }

    // 会上的几样吩咐(界面)：所求加减、应下、收回、还价、再议一月。吩咐过的这个月国王不再自己拿主意
    public static void SetAsk(Kingdom kingdom, float factor) => Order(kingdom, session =>
        session.ask = Math.Max(session.base_ask / 4L, Math.Min(session.base_ask * 4L, (long)(session.ask * factor))));

    public static void SetGranted(Kingdom kingdom, int estate, bool granted) => Order(kingdom, session =>
    {
        if (session.stands.FirstOrDefault(stand => stand.estate == estate) is { } found) found.granted = granted;
    });

    public static void Haggle(Kingdom kingdom, int estate) => Order(kingdom, session =>
    {
        if (session.stands.FirstOrDefault(stand => stand.estate == estate) is { haggled: false } found && found.wants.Count > 0) Bargain(found);
    });

    public static void Hold(Kingdom kingdom) => Order(kingdom, _ => { });

    private static void Order(Kingdom kingdom, Action<EstatesSession> act)
    {
        if (Of(kingdom)?.session is not { } session) return;
        act(session);
        session.hold = Math.Max(session.hold, 1);
    }

    #endregion

    private static void Tell(Kingdom realm, string key, params object[] args) => TranslateHelper.LogEventMessage(string.Format(LM.Get(key), args), realm);

    private static void Record(Kingdom kingdom, EstatesState state, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        state.records.Insert(0, new ThroneWarRecord { at = Now, text = text });
        if (state.records.Count > MaxRecords) state.records.RemoveRange(MaxRecords, state.records.Count - MaxRecords);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"[EmpireCraft][等级会议] {text}");
    }
}
