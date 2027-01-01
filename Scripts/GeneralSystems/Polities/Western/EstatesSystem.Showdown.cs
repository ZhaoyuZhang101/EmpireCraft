using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 等级会议·王权与议会的决战：
//   · 强征过几回、市民也有席位的国家，起兵的是议会，市民的城也跟着；
//   · 议会打赢了审国王：处死或流亡，改成共和，领兵的当护国公；护国公一死，多半迎回旧王室；
//   · 绝对王权一边，国王把贵族养在宫廷里，贵族越来越不敢造反，只是年年花大钱，没钱养就散。
public static partial class EstatesSystem
{
    #region 议会起兵

    // 起兵的算不算议会：市民入了席，国王又强征过几回
    private static bool Parliamentary(Kingdom kingdom, EstatesState state) => state.defied >= Rules.parliament_defied && TownsSit(kingdom);

    // 议会得胜后审国王：真审了返回 true
    private static bool Judge(Kingdom kingdom, EstatesState state, Kingdom realm)
    {
        PersonalClanIdentity victor = SpecificClanManager.getPerson(state.leader_id);
        PersonView king = kingdom.RulerPerson();
        if (!state.parliament || victor is not { is_alive: true } || !king.Alive || king.Identity == null || king.Identity == victor ||
            UnityEngine.Random.value >= Rules.Trial(Stance(kingdom), state.defied)) return false;
        string name = king.Name, country = kingdom.GetKingdomName();
        // 旧王室：国王自己(流亡时)和排在前头的几个继承人
        List<long> royals = HeirLine.Of(kingdom, 5).Select(entry => entry.Identity?.id ?? -1L).Where(id => id >= 0L && id != victor.id).ToList();
        bool death = UnityEngine.Random.value < Rules.execute;
        if (realm != null && KingdomRulers.IsRulerOf(PersonView.Of(victor), realm)) KingdomRulers.Vacate(realm);
        KingdomRulers.Vacate(kingdom);
        if (!RegencySystem.Enthrone(kingdom, victor))
        {
            RegencySystem.Enthrone(kingdom, king.Identity);
            return false;
        }
        if (!death) royals.Insert(0, king.Identity.id);
        state.commonwealth = true;
        state.commonwealth_at = Now;
        state.royals = royals;
        City refuge = death ? null : Refuge(kingdom);
        if (refuge != null) PersonView.Of(king.Identity).MoveTo(refuge);
        Record(kingdom, state, death ? "estates_king_executed" : refuge == null ? "estates_king_deposed" : "estates_king_exiled", country, name, victor.name, refuge?.kingdom.GetKingdomName());
        if (death) FactionPeople.Execute(PersonView.Of(king.Identity), LM.Get("death_cause_parliament"), PersonView.Of(victor));
        return true;
    }

    // 流亡去哪国的都城：附近最大的西方王国
    private static City Refuge(Kingdom kingdom) => World.world.kingdoms.list.Where(other => Alive(other) && other != kingdom && other.capital != null && WesternRealm.Applies(other) &&
        !other.isEnemy(kingdom) && RoyalMarriageSystem.Nearby(kingdom, other)).OrderByDescending(other => other.cities.Count).ThenBy(other => other.id).FirstOrDefault()?.capital;

    #endregion

    #region 共和与复辟

    // 国王被废、护国公当政的共和国
    public static bool Commonwealth(Kingdom kingdom) => kingdom?.data != null && Of(kingdom) is { commonwealth: true };

    private static PersonalClanIdentity Royal(EstatesState state) => state.royals.Select(SpecificClanManager.getPerson).FirstOrDefault(person => person is { is_alive: true } &&
        !KingdomRulers.IsRuler(PersonView.Of(person)));

    // 君位空着(EmpireCraftKingdomBehCheckKing)：护国公死了，多半迎回旧王室；迎回了返回 true
    public static bool TryHandleVacancy(Kingdom kingdom)
    {
        if (Of(kingdom) is not { commonwealth: true } state) return false;
        PersonalClanIdentity royal = Royal(state);
        if (royal == null)
        {
            // 旧王室绝了，护国公一家就此坐稳
            End(state);
            return false;
        }
        if (UnityEngine.Random.value >= Rules.restore) return false;
        if (!RegencySystem.Enthrone(kingdom, royal)) return false;
        End(state);
        state.league = 0f;
        state.sway = Math.Max(-30f, state.sway - Rules.sway_step);
        Record(kingdom, state, "estates_restored", kingdom.GetKingdomName(), royal.name);
        return true;
    }

    private static void End(EstatesState state)
    {
        state.commonwealth = false;
        state.royals = new List<long>();
    }

    // 弑君的共和国，别的西方君主都看不惯(见 EmpireCraftOpinionAddition)
    public static int Opinion(Kingdom main, Kingdom target) => Shuns(main, target) || Shuns(target, main) ? -Rules.regicide_opinion : 0;
    private static bool Shuns(Kingdom king, Kingdom commonwealth) => Commonwealth(commonwealth) && !Commonwealth(king) && ThroneWarSystem.Applies(king);

    #endregion

    #region 宫廷

    // 绝对王权的国一年一回：拿得出钱就把贵族养在宫里
    public static void Yearly(Kingdom kingdom)
    {
        if (!Applies(kingdom) || Of(kingdom) is not { } state) return;
        if (state.commonwealth && Date.getYearsSince(state.commonwealth_at) >= Rules.commonwealth_years) End(state);
        float before = state.court;
        bool kept = false;
        if (state.road == EstatesRules.Absolute && !state.commonwealth && kingdom.HasRulerPerson())
        {
            long cost = Rules.CourtCost(MonthlyIncome(kingdom) * 12L);
            kept = kingdom.GetTreasuryBalance() - cost > TreasurySystem.SafetyReserve(kingdom);
            if (kept) kingdom.SubMoney((int)Math.Min(int.MaxValue, cost), TreasuryCategory.Palace);
        }
        state.court = Rules.Court(before, kept);
        // 养成过的散了才播报，刚起头就没钱的不算
        if (!state.courtly && state.court >= Rules.court_full)
        {
            state.courtly = true;
            Record(kingdom, state, "estates_court_full", kingdom.GetKingdomName());
        }
        else if (state.courtly && state.court <= 0f)
        {
            state.courtly = false;
            Record(kingdom, state, "estates_court_gone", kingdom.GetKingdomName());
        }
    }

    #endregion

    // 国家悬停：共和与宫廷，平常不占一行
    public static string Text(Kingdom kingdom)
    {
        if (Of(kingdom) is not { active: true } state) return null;
        if (state.commonwealth)
            return string.Format(LM.Get(Royal(state) is { } royal ? "estates_text_commonwealth" : "estates_text_commonwealth_alone"), kingdom.RulerPerson().Name, Royal(state)?.name);
        return state.court >= 10f ? string.Format(LM.Get("estates_text_court"), state.court.ToString("0")) : null;
    }
}
