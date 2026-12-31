using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 幼主与摄政(用户 2027-01-01 选定)，只在西方行封建制的王国；帝国另有权臣、辅政一套(见 Empire)：
//   · 国王未成年，太后、成年宗亲、私兵最多的城主争摄政，按分量掷一位；摄政死了、走了、当了别国之君，另推一位；
//   · 摄政的势力逐年长，王权跟着低(RoyalPower.Target)，每年从国库支走一笔；有等级会议看着的长得慢；
//     宗亲摄政坐大了，可能自己戴上王冠；
//   · 国王成年：还政，或赖着不还。不还的，国王寻机夺权：成了摄政下台，手里有城有兵的可能起兵；败了摄政更横；至多赖几年；
//   · 起兵按王国自家人的仗打(InnerWar)：国王赢，王权回升；宗亲赢了戴王冠，大贵族赢了逼国王让权。
// 数值在 RegencyRules.json。推摄政、还政、战事按月看(RoyalHouseSystem.Tick)，势力按年长(YearStages)，只在主线程
public static class RegencySystem
{
    private static RegencyRules Rules => RegencyRules.Config;
    private static double Now => World.world.getCurWorldTime();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    #region 查询

    public static bool Applies(Kingdom kingdom) => Rules.enabled && RoyalPower.Applies(kingdom) && !kingdom.IsEmpire() && WesternRealm.Applies(kingdom) &&
        !PapacySystem.ElectsRuler(kingdom);

    // 有摄政的才返回；没有为空
    public static RegencyState Of(Kingdom kingdom) => kingdom?.data == null ? null : kingdom.GetOrCreate().regency is { regent: >= 0L } state ? state : null;

    public static PersonView Regent(Kingdom kingdom) => Of(kingdom) is { } state ? PersonView.Of(SpecificClanManager.getPerson(state.regent)) : default;

    public static bool Overdue(Kingdom kingdom) => Of(kingdom) is { overdue: >= 0d };

    public static bool Fighting(Kingdom kingdom) => Of(kingdom) is { war: >= 0L };

    // 王权的底子让摄政压低几分(RoyalPower.Target)
    public static float PowerShift(Kingdom kingdom) => Of(kingdom) is { } state ? -state.grip * Rules.power_weight : 0f;

    // 界面用
    public static string Text(Kingdom kingdom) => Of(kingdom) is not { } state ? null :
        string.Format(LM.Get(state.war >= 0L ? "regency_status_war" : state.overdue >= 0d ? "regency_status_overdue" : "regency_status"),
            Regent(kingdom).Name, LM.Get("regency_kind_" + state.kind), $"{state.grip:0}");

    private static bool Ambitious(PersonView person) => person.HasTrait("ambitious") || person.HasTrait("greedy") || person.HasTrait("evil") || person.HasTrait("deceitful");
    private static bool Modest(PersonView person) => person.HasTrait("content") || person.HasTrait("honest");

    private static int Quality(Kingdom kingdom) => RulerQualitySystem.Of(kingdom) switch
    {
        RulerQualitySystem.Grade.Wise => 1,
        RulerQualitySystem.Grade.Average => 0,
        _ => -1
    };

    // 国王本人住在这一国(兼领几国的只算主国)
    private static bool Seat(Kingdom kingdom, PersonView ruler) => ruler.Alive && ruler.Identity != null && KingdomRulers.RealmOf(ruler) == kingdom;

    #endregion

    #region 推摄政

    private static bool Fit(Kingdom kingdom, PersonalClanIdentity person, PersonalClanIdentity ward) => person is { is_alive: true, cloistered: false } && person.id != ward.id &&
        person.age >= KinRoster.AdultAge && !RealisticAgeSystem.Overdue(person) && !EmpireCraftKingdomBehCheckHeir.InJail(person) && !KingdomRulers.IsRuler(PersonView.Of(person));

    // 争摄政的几位和各自的分量
    public static List<(PersonalClanIdentity person, int kind, float weight)> Candidates(Kingdom kingdom, PersonalClanIdentity ward)
    {
        var found = new List<(PersonalClanIdentity person, int kind, float weight)>();
        int total = Math.Max(1, kingdom.cities.Where(Alive).Sum(RoyalPower.PrivateTroops));
        void Add(PersonalClanIdentity person, int kind)
        {
            if (!Fit(kingdom, person, ward) || found.Any(item => item.person.id == person.id)) return;
            PersonView view = PersonView.Of(person);
            City land = CityLeaders.CityOf(view);
            if (land?.kingdom != kingdom) land = null;
            found.Add((person, kind, Rules.Weight(kind, view.Renown, land != null, land == null ? 0f : RoyalPower.HoldingTroops(land) / (float)total)));
        }
        if (ward.mother > 0) Add(SpecificClanManager.getPerson(ward.mother), RegencyState.Mother);
        foreach (PersonalClanIdentity kin in EmpireCraftKingdomBehCheckHeir.CollateralPool(kingdom, ward)
                     .Where(item => item.kinship < 99 && item.person.sex == ActorSex.Male && !item.person.disinherited && Fit(kingdom, item.person, ward))
                     .OrderBy(item => item.kinship).ThenByDescending(item => item.person.age).ThenBy(item => item.person.id).Take(2).Select(item => item.person).ToList())
            Add(kin, RegencyState.Kin);
        foreach (City city in kingdom.cities.Where(city => Alive(city) && city != kingdom.capital && RoyalPower.SeatOf(city) == city)
                     .OrderByDescending(RoyalPower.HoldingTroops).ThenBy(city => city.id).Take(2).ToList())
            Add(city.LeaderPerson().Identity, RegencyState.Lord);
        return found;
    }

    private static void Appoint(Kingdom kingdom, PersonView ruler, RegencyState old)
    {
        List<(PersonalClanIdentity person, int kind, float weight)> field = Candidates(kingdom, ruler.Identity);
        if (field.Count == 0)
        {
            kingdom.GetOrCreate().regency = null;
            return;
        }
        float roll = UnityEngine.Random.value * field.Sum(item => item.weight);
        (PersonalClanIdentity person, int kind, float weight) pick = field[field.Count - 1];
        foreach ((PersonalClanIdentity person, int kind, float weight) item in field)
        {
            roll -= item.weight;
            if (roll >= 0f) continue;
            pick = item;
            break;
        }
        kingdom.GetOrCreate().regency = new RegencyState
        {
            ruler = ruler.Identity.id, regent = pick.person.id, kind = pick.kind, since = Now, grip = Rules.grip_start
        };
        Tell(kingdom, PersonView.Of(pick.person), old == null ? "regency_begun" : "regency_replaced", pick.person.name, LM.Get("regency_kind_" + pick.kind),
            ruler.Name, kingdom.GetKingdomName());
    }

    #endregion

    #region 每月：推摄政、还政、战事

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom)) continue;
            try
            {
                Step(kingdom);
            }
            catch (Exception exception)
            {
                kingdom.GetOrCreate().regency = null;
                LogService.LogWarning($"[EmpireCraft][摄政] {kingdom.data?.name} 结算失败: {exception}");
            }
        }
    }

    private static void Step(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        RegencyState state = data.regency;
        if (state is { war: >= 0L })
        {
            StepWar(kingdom, state);
            return;
        }
        // 王位空着、正争着：等有了国王再说
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Exists || ThroneWarSystem.Of(kingdom) != null) return;
        if (!Applies(kingdom) || !Seat(kingdom, ruler) || state != null && state.ruler != ruler.Identity.id) data.regency = state = null;
        if (state == null)
        {
            if (Applies(kingdom) && Seat(kingdom, ruler) && RulerQualitySystem.IsMinor(ruler)) Appoint(kingdom, ruler, null);
            return;
        }
        bool minor = RulerQualitySystem.IsMinor(ruler);
        if (!Fit(kingdom, SpecificClanManager.getPerson(state.regent), ruler.Identity))
        {
            if (minor) Appoint(kingdom, ruler, state);
            else data.regency = null;
            return;
        }
        if (minor || state.overdue >= 0d) return;
        PersonView regent = Regent(kingdom);
        if (UnityEngine.Random.value < Rules.Refuse(state.kind, state.grip, Ambitious(regent)))
        {
            state.overdue = Now;
            Tell(kingdom, regent, "regency_refused", ruler.Name, regent.Name, kingdom.GetKingdomName());
        }
        else
        {
            data.regency = null;
            Tell(kingdom, regent, "regency_ended", ruler.Name, regent.Name, kingdom.GetKingdomName());
        }
    }

    #endregion

    #region 每年：势力、支取、篡位、夺权

    public static void Yearly(Kingdom kingdom)
    {
        if (Of(kingdom) is not { war: < 0L } state || !Applies(kingdom)) return;
        PersonView regent = Regent(kingdom), ruler = kingdom.RulerPerson();
        if (!regent.Alive || !Seat(kingdom, ruler) || ruler.Identity.id != state.ruler) return;
        bool ambitious = Ambitious(regent);
        state.grip = Rules.Grow(state.grip, state.kind, ambitious, !ambitious && Modest(regent), EstatesSystem.Of(kingdom) is { active: true });
        long taken = TreasurySystem.Enabled(kingdom) ? Rules.Skim(state.grip, kingdom.GetTreasuryBalance()) : 0L;
        if (taken > 0L)
        {
            int amount = (int)Math.Min(int.MaxValue, taken);
            kingdom.SubMoney(amount, TreasuryCategory.Administration);
            regent.AddMoney(amount);
        }
        if (UnityEngine.Random.value < Rules.Usurp(state.kind, state.grip, ambitious) && Crown(kingdom, regent))
        {
            Tell(kingdom, kingdom.RulerPerson(), "regency_usurped", regent.Name, ruler.Name, kingdom.GetKingdomName());
            RoyalPower.Shift(kingdom, -Rules.strike_lost_power);
            return;
        }
        if (state.overdue < 0d) return;
        if (Date.getYearsSince(state.overdue) >= Rules.overdue_years)
        {
            kingdom.GetOrCreate().regency = null;
            Tell(kingdom, regent, "regency_yielded", regent.Name, ruler.Name, kingdom.GetKingdomName());
        }
        else if (!Terminal.TerminalHost.Governs(kingdom) && UnityEngine.Random.value < Rules.strike_yearly) Strike(kingdom);
    }

    // 摄政自己戴上王冠：幼主退位，名分还在，日后可以来争
    private static bool Crown(Kingdom kingdom, PersonView regent)
    {
        PersonalClanIdentity taker = regent.Identity, ward = kingdom.RulerPerson().Identity;
        if (taker == null || !regent.Alive) return false;
        KingdomRulers.Vacate(kingdom);
        if (Enthrone(kingdom, taker))
        {
            kingdom.GetOrCreate().regency = null;
            return true;
        }
        // 没坐上：王冠还给原来的国王
        if (ward is { is_alive: true }) Enthrone(kingdom, ward);
        return false;
    }

    // 按继承人即位：不然过任官那道闸，年幼的、被禁锢过的会被拒
    private static bool Enthrone(Kingdom kingdom, PersonalClanIdentity person)
    {
        kingdom.SetHeir(person);
        return KingdomFounding.Crown(kingdom, PersonView.Of(person), kingdom.capital) && KingdomRulers.IsRulerOf(PersonView.Of(person), kingdom);
    }

    // 夺回大权几成能成(按钮悬停与结算同一个数)
    public static float Odds(Kingdom kingdom) => Of(kingdom) is { } state ? Rules.Strike(RoyalPower.Of(kingdom), state.grip, Quality(kingdom)) : 0f;

    // 不能夺权的缘由(文案键)，能为空
    public static string Blocker(Kingdom kingdom) => Of(kingdom) is not { } state ? "regency_blocked_none" : state.war >= 0L ? "regency_blocked_war" :
        state.overdue < 0d ? "regency_blocked_minor" : null;

    public static bool Strike(Kingdom kingdom)
    {
        if (Blocker(kingdom) != null) return false;
        RegencyState state = Of(kingdom);
        PersonView regent = Regent(kingdom), ruler = kingdom.RulerPerson();
        if (!regent.Alive || !ruler.Alive) return false;
        if (UnityEngine.Random.value >= Odds(kingdom))
        {
            state.grip = Math.Min(100f, state.grip + Rules.strike_lost_grip);
            RoyalPower.Shift(kingdom, -Rules.strike_lost_power);
            Tell(kingdom, ruler, "regency_strike_failed", ruler.Name, regent.Name, kingdom.GetKingdomName());
            return true;
        }
        if (UnityEngine.Random.value < Rules.rise_chance && Rise(kingdom, state, regent)) return true;
        kingdom.GetOrCreate().regency = null;
        RoyalPower.Shift(kingdom, Rules.strike_won_power);
        Tell(kingdom, ruler, "regency_struck", ruler.Name, regent.Name, kingdom.GetKingdomName());
        return true;
    }

    #endregion

    #region 起兵

    private static bool Rise(Kingdom kingdom, RegencyState state, PersonView regent)
    {
        City seat = CityLeaders.CityOf(regent);
        if (!ThroneWarSystem.Applies(kingdom) || DiplomacyLaws.WarBlocked || SecessionGate.Forbids() || !Alive(seat) || seat.kingdom != kingdom || seat == kingdom.capital ||
            EstatesSystem.Of(kingdom) is { war: >= 0L } || RoyalPower.HoldingTroops(seat) <= 0) return false;
        List<City> cities = RoyalPower.Holdings(seat).Where(city => city != kingdom.capital).ToList();
        List<long> before = kingdom.cities.Where(Alive).Select(city => city.id).ToList();
        long capital = kingdom.capital.id;
        string name = regent.Name, king = kingdom.RulerPerson().Name;
        Kingdom realm = KingdomFounding.Found(seat, regent);
        if (!Alive(realm) || realm == kingdom) return false;
        foreach (City city in cities)
            if (city.kingdom == kingdom) city.joinAnotherKingdom(realm);
        War war = InnerWar.Start(realm, kingdom, EmpireWarType.贵族起兵, string.Format(LM.Get("regency_war_name"), kingdom.GetKingdomName()));
        if (war == null)
        {
            InnerWar.Return(before, kingdom, realm, null, true);
            return false;
        }
        state.cities = before;
        state.capital = capital;
        state.realm = realm.id;
        state.war = war.data.id;
        state.verdict = -1;
        state.start_held = InnerWar.Held(before, realm, war);
        Tell(kingdom, kingdom.RulerPerson(), "regency_risen", king, name, cities.Count);
        return true;
    }

    // 战争收场(WarPatch.end_war)：城的归属这时不好动，记下胜负，由每月推进收场
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data != null && war.getMainDefender()?.data != null && war.getMainDefender().GetOrCreate().regency is { } state && state.war == war.data.id)
            state.verdict = (int)winner;
    }

    private static void StepWar(Kingdom kingdom, RegencyState state)
    {
        Kingdom realm = World.world.kingdoms.get(state.realm);
        if (!Alive(realm)) realm = null;
        War war = InnerWar.Of(state.war);
        if (state.verdict < 0)
        {
            City capital = World.world.cities.get(state.capital);
            int progress = war == null ? ThroneWarRules.Lost : ThroneWarRules.Config.Progress(InnerWar.Held(state.cities, realm, war), state.start_held,
                Alive(capital) && war._list_attackers.Contains(capital.kingdom), realm != null && realm.cities.Count > 0, false, WarSituation.WarYears(war));
            if (progress == ThroneWarRules.Undecided) return;
            state.verdict = (int)(progress == ThroneWarRules.Won ? WarWinner.Attackers : progress == ThroneWarRules.Lost ? WarWinner.Defenders : WarWinner.Peace);
            if (war != null) World.world.wars.endWar(war, (WarWinner)state.verdict);
        }
        else if (war != null) World.world.wars.endWar(war, (WarWinner)state.verdict);
        Settle(kingdom, state, realm, World.world.wars.get(state.war), (WarWinner)state.verdict);
    }

    private static void Settle(Kingdom kingdom, RegencyState state, Kingdom realm, War war, WarWinner winner)
    {
        PersonalClanIdentity person = SpecificClanManager.getPerson(state.regent);
        string regent = person?.name ?? "", king = kingdom.RulerPerson().Name;
        kingdom.GetOrCreate().regency = null;
        InnerWar.Return(state.cities, kingdom, realm, war, true);
        if (winner == WarWinner.Attackers)
        {
            if (state.kind == RegencyState.Kin && person is { is_alive: true } && Crown(kingdom, PersonView.Of(person)))
            {
                RoyalPower.Shift(kingdom, -Rules.strike_lost_power);
                Tell(kingdom, kingdom.RulerPerson(), "regency_usurped", regent, king, kingdom.GetKingdomName());
                return;
            }
            RoyalPower.Shift(kingdom, -Rules.war_lost_power);
            Tell(kingdom, default, "regency_war_lost", regent, king, kingdom.GetKingdomName());
        }
        else if (winner == WarWinner.Defenders)
        {
            RoyalPower.Shift(kingdom, Rules.war_won_power);
            Tell(kingdom, default, "regency_war_won", king, regent, kingdom.GetKingdomName());
        }
        else
        {
            RoyalPower.Shift(kingdom, -Rules.strike_lost_power);
            Tell(kingdom, default, "regency_war_peace", king, regent, kingdom.GetKingdomName());
        }
    }

    #endregion

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][摄政] {kingdom.GetKingdomName()}：{text}");
    }
}
