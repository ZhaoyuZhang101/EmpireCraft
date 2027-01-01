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

// 宗教改革以后，一国之内新旧两派长年对立(自己做主的西方封建王国；神罗诸侯另有同盟，见 HolyRomanSystem.Leagues)。
//   · 国教之外的那一派占到几城就成对立，国家不容它就一年年升，宽容就慢慢落；
//   · 升到半途街头斗殴、宫廷可能清洗对方首领，再高就由最有兵的那位领主领着同教各城起兵，同教的邻国可能来帮；
//   · 打完城都还给国王：国王赢了，那一派的城有的改奉国教；议和或国王输了，就得下宽容令；
//   · 宽容与否就是国家待异教的宽严(ReligiousTension.PolicyOf)，在信仰页上也能改；撤了宽容令，那一派的人带着钱外逃。
public static class ConfessionSystem
{
    private static ConfessionRules Rules => ConfessionRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static float Roll => UnityEngine.Random.value;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    public static bool Applies(Kingdom kingdom) => Rules.enabled && ThroneWarSystem.Applies(kingdom) && kingdom.capital != null && kingdom.hasReligion() && ReligionFaith.IsPapal(kingdom.religion);

    public static ConfessionState Of(Kingdom kingdom) => kingdom?.data == null ? null : kingdom.GetOrCreate().confession;
    public static bool Fighting(Kingdom kingdom) => Of(kingdom) is { war: >= 0L };

    // 改革分出来的两派：母教与新教，或同出一母的两支新教
    public static bool Rival(Religion one, Religion other)
    {
        if (one?.data == null || other?.data == null || one == other || one.isRekt() || other.isRekt()) return false;
        long mine = one.GetOrCreate().ParentReligionId, theirs = other.GetOrCreate().ParentReligionId;
        return mine == other.data.id && PapacySystem.IsProtestant(one) || theirs == one.data.id && PapacySystem.IsProtestant(other) ||
               mine >= 0L && mine == theirs && PapacySystem.IsProtestant(one) && PapacySystem.IsProtestant(other);
    }

    private static List<City> Flock(Kingdom kingdom, Religion faith) => kingdom.cities.Where(city => Alive(city) && city != kingdom.capital && city.religion == faith).ToList();

    // 两派都成势的国家：平常的国教迫害不再一把抹掉那一派，压与容、战与和都归这里(见 ReligiousPersecution)
    public static bool Stands(Kingdom kingdom, Religion faith) => Applies(kingdom) && Rival(faith, kingdom.religion) && Rules.Split(Flock(kingdom, faith).Count, kingdom.cities.Count);

    // 有大贵族领头的一派，平时传教更难动它(见 BackgroundReligionSystem)
    public static float HoldFactor(City city) => Rules.enabled && city?.religion?.data != null && city.kingdom?.data != null && city.kingdom.GetOrCreate().confession is { } state &&
        state.faith == city.religion.data.id ? Rules.hold : 1f;

    // 国教之外最大的那一派
    private static Religion Other(Kingdom kingdom) => kingdom.cities.Where(city => Alive(city) && city != kingdom.capital && Rival(city.religion, kingdom.religion))
        .GroupBy(city => city.religion).OrderByDescending(group => group.Count()).ThenBy(group => group.Key.data.id).Select(group => group.Key).FirstOrDefault();

    // 那一派里兵最多的领主
    private static City Seat(IEnumerable<City> cities) => cities.Where(city => RoyalPower.SeatOf(city) == city && city.LeaderPerson().Alive)
        .OrderByDescending(RoyalPower.HoldingTroops).ThenBy(city => city.id).FirstOrDefault();

    private static bool Tolerant(Kingdom kingdom) => ReligiousTension.PolicyOf(kingdom) == ReligiousTension.Policy.Tolerant;

    // 城里安定度减几分(见 LateDynasty.StabilityLoss)
    public static float StabilityLoss(City city) => city?.kingdom?.data != null && city.kingdom.GetOrCreate().confession is { } state && !state.tolerant ? Rules.calm_loss * state.heat / 100f : 0f;

    #region 每年

    public static void Yearly(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        ConfessionState state = data.confession;
        if (state is { war: >= 0L }) return;
        Religion faith = Applies(kingdom) ? Other(kingdom) : null;
        List<City> flock = faith == null ? null : Flock(kingdom, faith);
        if (faith == null || !Rules.Split(flock.Count, kingdom.cities.Count))
        {
            // 一时不合条件(少了一城、国家暂时称臣入朝)：另一派还在，这笔账就慢慢淡，不当场抹掉
            if (state != null && ((state.heat -= Rules.lenient) <= 0f || !kingdom.cities.Any(city => Alive(city) && Rival(city.religion, kingdom.religion)))) data.confession = null;
            return;
        }
        bool tolerant = Tolerant(kingdom), wise = RulerQualitySystem.Of(kingdom) == RulerQualitySystem.Grade.Wise;
        if (state == null || state.faith != faith.data.id)
        {
            data.confession = state = new ConfessionState { faith = faith.data.id, heat = Rules.start_heat, tolerant = tolerant, wars = state?.wars ?? 0, ended = state?.ended ?? -1d };
            Tell(kingdom, default, "confession_begun", kingdom.GetKingdomName(), kingdom.religion.name, faith.name, flock.Count);
        }
        else if (tolerant != state.tolerant)
        {
            // 信仰页上改了宽严，或制度变了
            state.tolerant = tolerant;
            if (tolerant) Tell(kingdom, kingdom.RulerPerson(), "confession_edict", kingdom.GetKingdomName(), faith.name);
            else Exile(kingdom, state, faith, flock);
        }
        state.leader = Seat(flock)?.LeaderPerson().Identity?.id ?? -1L;
        float power = RoyalPower.Of(kingdom);
        state.heat = Rules.Heat(state.heat, tolerant ? 2 : ReligiousTension.PolicyOf(kingdom) == ReligiousTension.Policy.PollTax ? 1 : 0, power, wise);
        if (tolerant)
        {
            if (!Terminal.TerminalHost.Governs(kingdom) && Roll < Rules.Revoke(power, wise)) Decree(kingdom, state, faith, false);
            return;
        }
        if (state.heat >= Rules.brawl_at && Roll < Rules.brawl) Brawl(kingdom, state, faith, flock);
        if (!Terminal.TerminalHost.Governs(kingdom))
        {
            if (Roll < Rules.Edict(state.heat, wise))
            {
                Decree(kingdom, state, faith, true);
                return;
            }
            if (state.heat >= Rules.purge_at && !wise && Roll < Rules.purge && Purge(kingdom, state, faith))
            {
                if (Roll < Rules.purge_rise) Rise(kingdom, state, faith);
                return;
            }
        }
        if (state.heat >= Rules.rise_at && Rested(state) && Roll < Rules.rise) Rise(kingdom, state, faith);
    }

    private static bool Rested(ConfessionState state) => state.ended < 0d || Date.getYearsSince(state.ended) >= Rules.rest_years;

    private static void Brawl(Kingdom kingdom, ConfessionState state, Religion faith, List<City> flock)
    {
        City city = flock[UnityEngine.Random.Range(0, flock.Count)];
        state.heat = Math.Min(100f, state.heat + Rules.brawl_heat);
        ReligiousPersecution.Flee(city, faith, kingdom, Rules.brawl_loss);
        Tell(kingdom, default, "confession_brawl", city.GetCityName());
    }

    // 宫廷趁人不备，杀了对方领头的
    private static bool Purge(Kingdom kingdom, ConfessionState state, Religion faith)
    {
        PersonView leader = PersonView.Of(SpecificClanManager.getPerson(state.leader));
        if (!leader.Alive || !kingdom.HasRulerPerson() || leader.IsKing) return false;
        state.heat = Math.Min(100f, state.heat + Rules.purge_heat);
        Tell(kingdom, leader, "confession_purge", kingdom.GetKingdomName(), leader.Name, faith.name);
        FactionPeople.Execute(leader, LM.Get("death_cause_confession"), kingdom.RulerPerson());
        state.leader = Seat(Flock(kingdom, faith))?.LeaderPerson().Identity?.id ?? -1L;
        return true;
    }

    // 下宽容令、撤宽容令
    private static void Decree(Kingdom kingdom, ConfessionState state, Religion faith, bool tolerant)
    {
        FaithAffairs.Impose(kingdom, tolerant ? ReligiousTension.Policy.Tolerant : ReligiousTension.Policy.Intolerant);
        // 制度本来就宽容、近代信仰自由的国改不动
        if (Tolerant(kingdom) != tolerant) return;
        state.tolerant = tolerant;
        if (tolerant) Tell(kingdom, kingdom.RulerPerson(), "confession_edict", kingdom.GetKingdomName(), faith.name);
        else Exile(kingdom, state, faith, Flock(kingdom, faith));
    }

    // 撤了宽容令：那一派的人带着钱逃去邻国
    private static void Exile(Kingdom kingdom, ConfessionState state, Religion faith, List<City> flock)
    {
        state.heat = Math.Min(100f, state.heat + Rules.revoke_heat);
        var gains = new Dictionary<Kingdom, long>();
        foreach (City city in flock)
        {
            City refuge = ReligiousPersecution.Refuge(city, faith, kingdom);
            if (!ReligiousPersecution.Flee(city, faith, kingdom, Rules.exile) || refuge == null) continue;
            long wealth = Merchants.Take(city, (long)(Merchants.Cash(city) * (double)Rules.exile_wealth));
            Merchants.Give(refuge, wealth);
            gains.TryGetValue(refuge.kingdom, out long got);
            gains[refuge.kingdom] = got + wealth;
        }
        Kingdom haven = gains.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.id).Select(pair => pair.Key).FirstOrDefault();
        Tell(kingdom, kingdom.RulerPerson(), haven == null ? "confession_revoked" : "confession_revoked_haven", kingdom.GetKingdomName(), faith.name, haven?.GetKingdomName());
    }

    #endregion

    #region 起兵

    private static bool Rise(Kingdom kingdom, ConfessionState state, Religion faith)
    {
        if (DiplomacyLaws.WarBlocked || SecessionGate.Forbids() || !kingdom.HasRulerPerson() || ThroneWarSystem.Of(kingdom) != null || RegencySystem.Fighting(kingdom) ||
            EstatesSystem.Of(kingdom) is { war: >= 0L }) return false;
        List<City> flock = Flock(kingdom, faith);
        City seat = Seat(flock);
        if (seat == null) return false;
        PersonView leader = seat.LeaderPerson();
        string name = leader.Name;
        if (!InnerWar.Rise(state, kingdom, seat, leader, flock, EmpireWarType.贵族起兵, string.Format(LM.Get("confession_war_name"), kingdom.GetKingdomName()))) return false;
        state.wars++;
        state.leader = leader.Identity?.id ?? -1L;
        Kingdom realm = World.world.kingdoms.get(state.realm);
        // 起兵的一方奉自己那一派
        if (Alive(realm)) realm.setReligion(faith);
        Tell(kingdom, leader, "confession_risen", name, flock.Count, faith.name, state.wars);
        Aid(kingdom, realm, InnerWar.Of(state.war), faith);
        return true;
    }

    // 奉那一派的邻国来帮起兵的，奉国教的邻国来帮国王：各至多一国
    private static void Aid(Kingdom kingdom, Kingdom realm, War war, Religion faith)
    {
        if (war == null) return;
        void Join(Religion creed, bool attack)
        {
            if (Roll >= Rules.ally) return;
            Kingdom friend = World.world.kingdoms.list.Where(other => Alive(other) && other != kingdom && other != realm && ThroneWarSystem.Applies(other) && other.religion == creed &&
                other.HasRulerPerson() && !EstatesSystem.Fighting(other) && RoyalMarriageSystem.Nearby(kingdom, other) &&
                (attack ? !WarGate.Forbidden(other, kingdom) : !kingdom.isEnemy(other))).OrderByDescending(other => other.cities.Count).ThenBy(other => other.id).FirstOrDefault();
            if (friend == null) return;
            if (attack) war.joinAttackers(friend);
            else war.joinDefenders(friend);
            Tell(kingdom, default, attack ? "confession_aid_rebels" : "confession_aid_crown", friend.GetKingdomName(), creed.name);
        }
        Join(faith, true);
        Join(kingdom.religion, false);
    }

    // 战争收场(WarPatch.end_war)：城的归属这时不好动，记下胜负，由每月推进收场
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (Of(war?.getMainDefender()) is { } state && war.data != null && state.war == war.data.id) state.verdict = (int)winner;
    }

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom) || Of(kingdom) is not { war: >= 0L } state) continue;
            try
            {
                if (InnerWar.Decided(state, out Kingdom realm, out WarWinner winner)) Settle(kingdom, state, realm, winner);
            }
            catch (Exception exception)
            {
                kingdom.GetOrCreate().confession = null;
                LogService.LogWarning($"[EmpireCraft][教派] {kingdom.data?.name} 结算失败: {exception}");
            }
        }
    }

    private static void Settle(Kingdom kingdom, ConfessionState state, Kingdom realm, WarWinner winner)
    {
        InnerWar.Return(state.cities, kingdom, realm, World.world.wars.get(state.war), true);
        state.war = state.realm = state.capital = -1L;
        state.verdict = -1;
        state.cities = null;
        state.ended = Now;
        Religion faith = World.world.religions.get(state.faith);
        string name = faith?.name ?? "";
        if (winner == WarWinner.Defenders)
        {
            state.heat = Rules.won_heat;
            RoyalPower.Shift(kingdom, Rules.won_power);
            int converted = 0;
            if (faith != null)
                foreach (City city in Flock(kingdom, faith))
                {
                    if (Roll >= Rules.convert) continue;
                    BackgroundReligionSystem.Convert(city, kingdom.religion, faith);
                    converted++;
                }
            Tell(kingdom, kingdom.RulerPerson(), "confession_won", kingdom.GetKingdomName(), name, converted);
            return;
        }
        state.heat = Rules.peace_heat;
        if (winner == WarWinner.Attackers) RoyalPower.Shift(kingdom, -Rules.lost_power);
        FaithAffairs.Impose(kingdom, ReligiousTension.Policy.Tolerant);
        state.tolerant = Tolerant(kingdom);
        Tell(kingdom, kingdom.RulerPerson(), winner == WarWinner.Attackers ? "confession_lost" : "confession_peace", kingdom.GetKingdomName(), name);
    }

    #endregion

    // 国家悬停
    public static string Text(Kingdom kingdom)
    {
        if (Of(kingdom) is not { } state || World.world.religions.get(state.faith) is not { data: not null } faith || !kingdom.hasReligion()) return null;
        string text = string.Format(LM.Get("confession_text"), kingdom.religion.name, faith.name, Flock(kingdom, faith).Count, state.heat.ToString("0"));
        if (state.war >= 0L) text += LM.Get("list_separator") + string.Format(LM.Get("confession_text_war"), state.wars);
        else if (state.tolerant) text += LM.Get("list_separator") + LM.Get("confession_text_edict");
        PersonView leader = PersonView.Of(SpecificClanManager.getPerson(state.leader));
        if (leader.Alive) text += LM.Get("list_separator") + string.Format(LM.Get("confession_text_leader"), leader.Name);
        return text;
    }

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][教派] {kingdom.GetKingdomName()}：{text}");
    }
}
