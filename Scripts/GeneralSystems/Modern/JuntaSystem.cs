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
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 军政府与军人集团(用户 2026-12-20 政制第二期)：共和国的兵变。君主国的兵变改朝换代(见 MilitaryCoupSystem)，
// 共和国的兵变不改国号、不废共和，只中止宪法、解散议会，由将领主政：
//   · 兵变：合法性低于 coup_legitimacy、头号将领兵权过 coup_power，按缺口、街头抗争、市面萧条折算每年的机会；
//     党指挥枪(社会主义一党制)的国家不兵变；两次之间隔 coup_cooldown_years 年；
//   · 一员掌兵过 strongman_share 即一人主政(军政府)，否则兵权前 council_size 名(各过 member_share)共治(军人集团)，
//     集团几年轮一次主席；集团里一人坐大并掉其余的、头两名势均力敌时互相清洗，集团外的将领兵权更重时再起政变；
//   · 还政于民：军管满年数、合法性回升、街头平静时按机会交还，或街头大乱、受制裁太久时被迫交还——宪法恢复、重新大选；
//   · 一人独揽：军政府坐满年数、合法性稳住，主政将领出任拥戴他的党的党魁、一党执政(独裁)；
//   · 军管期间宪法中止(合法性扣分见 ModernLegitimacy)，议会解散(见 ParliamentSystem.HasReachedStage)，主席即元首，
//     平时军费、兵源多拨多征(见 CorpsSystem)。
// 数值在 ModernRules.json junta。
public static class JuntaSystem
{
    private static JuntaRules R => ModernRules.Config.junta;

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    public static bool Active(Empire empire) => State(empire)?.junta_member_ids?.Count > 0;

    public static bool Active(Kingdom kingdom) => kingdom != null && kingdom.GetEmpire() is { } empire &&
                                                  empire.CoreKingdom == kingdom && Active(empire);

    private static bool Applies(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        return state != null && state.is_republic && empire.CoreKingdom != null && !empire.isRekt() && !empire.IsArchived() &&
               !empire.CoreKingdom.isRekt() && state.republic_transition_stage == 0 && !TransmigrantSystem.Governs(empire) &&
               !WarlordEraSystem.IsProvisionalGovernment(empire) && ConstitutionSystem.Get(empire) is { provisional: false };
    }

    public static List<PersonView> Members(Empire empire) =>
        State(empire)?.junta_member_ids?.Select(PartyPeople.Person).Where(person => person.Exists).ToList() ?? new List<PersonView>();

    public static PersonView Chair(Empire empire)
    {
        List<long> ids = State(empire)?.junta_member_ids;
        return ids == null || ids.Count == 0 ? default : PartyPeople.Person(ids[0]);
    }

    // 军管时平时多拨的军费(经常收入的几成)、多征的兵源成数(见 CorpsSystem)
    public static float ArmsBudget(Kingdom kingdom) => Active(kingdom) ? R.army_budget : 0f;
    public static float ArmsPool(Kingdom kingdom) => Active(kingdom) ? R.army_pool : 0f;

    // 政制页：出路要看的规则数、军管了几年
    public static JuntaRules Rules => R;
    public static float Years(Empire empire) => State(empire) is { junta_since: >= 0d } state ? Date.getYearsSince(state.junta_since) : 0f;

    // 每年(ConstitutionalEconomySystem 年结)
    public static void Yearly(Empire empire)
    {
        try
        {
            ConstitutionalEconomyState state = State(empire);
            if (state == null || World.world == null) return;
            if (!Applies(empire))
            {
                // 共和废了、又进了过渡期：军管随之作罢(不记史，新制度另有记载)
                if (Active(empire)) End(empire, state);
                return;
            }
            if (Active(empire)) Rule(empire, state);
            else TryCoup(empire, state);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][军管] 失败: {exception.Message}");
        }
    }

    #region 兵变

    private static void TryCoup(Empire empire, ConstitutionalEconomyState state)
    {
        double now = World.world.getCurWorldTime();
        if (state.last_coup_at >= 0d && now >= state.last_coup_at && Date.getYearsSince(state.last_coup_at) < R.coup_cooldown_years)
            return;
        // 党指挥枪
        if (RepublicSystem.IsOneParty(empire) && IdeologyFamilies.IsSocialist(WarlordEraSystem.GovernmentIdeology(empire))) return;
        int legitimacy = empire.Legitimacy;
        if (legitimacy >= R.coup_legitimacy || !RebellionSystem.CanAttempt(empire.CoreKingdom)) return;
        List<(PersonView general, float share, City seat)> generals = MilitaryCoupSystem.Generals(empire);
        if (generals.Count == 0 || generals[0].share < R.coup_power) return;
        float chance = R.coup_chance * (R.coup_legitimacy - legitimacy) / (float)R.coup_legitimacy *
                       (1f + 0.5f * HarshRuleSystem.GetStreetStage(empire)) * (EconomicCycleSystem.InCrisis(empire) ? 1.5f : 1f);
        if (generals[0].general.HasTrait("ambitious")) chance *= 1.5f;
        if (UnityEngine.Random.value >= chance) return;
        Begin(empire, state, generals, "junta_coup");
    }

    // 体制老化到头，军队出面收拾残局(见 RegimeAgeingSystem)：不看合法性与寻常兵变的冷却，只要有掌兵的将领
    public static bool Seize(Empire empire, float power)
    {
        ConstitutionalEconomyState state = State(empire);
        if (!Applies(empire) || Active(empire) || !RebellionSystem.CanAttempt(empire.CoreKingdom) ||
            RepublicSystem.IsOneParty(empire) && IdeologyFamilies.IsSocialist(WarlordEraSystem.GovernmentIdeology(empire))) return false;
        List<(PersonView general, float share, City seat)> generals = MilitaryCoupSystem.Generals(empire);
        if (generals.Count == 0 || generals[0].share < power) return false;
        Begin(empire, state, generals, "junta_coup");
        return true;
    }

    // 军管开始：定集团成员、中止宪法、主席就任元首、记史；民主国家可能起制裁(见 SanctionEffects)
    private static void Begin(Empire empire, ConstitutionalEconomyState state, List<(PersonView general, float share, City seat)> generals,
        string historyKey)
    {
        List<PersonView> members = generals[0].share >= R.strongman_share
            ? new List<PersonView> { generals[0].general }
            : generals.Where(entry => entry.share >= R.member_share).Take(Math.Max(1, R.council_size)).Select(entry => entry.general).ToList();
        if (members.Count == 0) members.Add(generals[0].general);
        double now = World.world.getCurWorldTime();
        state.junta_member_ids = members.Select(person => person.Id).ToList();
        state.junta_since = now;
        state.junta_chair_since = now;
        state.last_coup_at = now;
        FixedFaction backer = FactionPeople.FactionOf(members[0]);
        state.junta_backer_id = backer != null && backer.IsParty && !backer.Ban ? backer.GetID() : "";
        ConstitutionData constitution = ConstitutionSystem.Get(empire);
        if (constitution != null)
        {
            constitution.suspended = true;
            constitution.suspended_since = now;
        }
        state.last_parliament_election = -1d;
        GovernmentForm.Invalidate(empire);
        ModernLegitimacy.Invalidate(empire);
        RepublicSystem.InstallHead(empire, members[0]);
        string names = string.Join(LM.Get("list_separator"), members.Select(person => person.Name));
        string form = members.Count == 1 ? "_government" : "_council";
        PartyPeople.Record(empire, string.Format(LM.Get(historyKey + form + "_history"), empire.GetEmpireFullName(), names,
            Charter(constitution)), members[0]);
        SanctionEffects.OnCoup(empire);
    }

    #endregion

    #region 军管年结

    private static void Rule(Empire empire, ConstitutionalEconomyState state)
    {
        // 死了、出了中央的除名；一个不剩就从将领里补，补不上还政
        List<long> ids = state.junta_member_ids;
        ids.RemoveAll(id =>
        {
            PersonView person = PartyPeople.Person(id);
            return !person.Alive || person.Kingdom != null && person.Kingdom != empire.CoreKingdom;
        });
        List<(PersonView general, float share, City seat)> generals = MilitaryCoupSystem.Generals(empire);
        if (ids.Count == 0)
        {
            (PersonView general, float share, City seat) next = generals.FirstOrDefault(entry => entry.share >= R.member_share);
            if (!next.general.Exists)
            {
                Restore(empire, state, "junta_restore_vacant_history");
                return;
            }
            ids.Add(next.general.Id);
            state.junta_chair_since = World.world.getCurWorldTime();
            PartyPeople.Record(empire, string.Format(LM.Get("junta_successor_history"), empire.GetEmpireFullName(), next.general.Name),
                next.general);
        }
        float ShareOf(long id) => generals.FirstOrDefault(entry => entry.general.Id == id).share;
        float years = Date.getYearsSince(state.junta_since);
        int legitimacy = empire.Legitimacy;
        int street = HarshRuleSystem.GetStreetStage(empire);
        // 被迫还政：街头大乱，或受制裁太久
        if ((street >= R.forced_unrest || SanctionEffects.YearsSanctioned(empire) >= R.forced_sanction_years) &&
            UnityEngine.Random.value < R.forced_chance)
        {
            Restore(empire, state, "junta_restore_forced_history");
            return;
        }
        // 集团外的将领兵权压过集团：再起政变
        (PersonView general, float share, City seat) outsider = generals.FirstOrDefault(entry => !ids.Contains(entry.general.Id));
        float strongest = ids.Max(ShareOf);
        if (outsider.general.Exists && outsider.share >= strongest + R.rival_gap && UnityEngine.Random.value < R.countercoup_chance)
        {
            Begin(empire, state, generals, "junta_countercoup");
            return;
        }
        if (ids.Count > 1) Council(empire, state, ShareOf);
        else if (years >= R.dictator_years && legitimacy >= R.dictator_legitimacy && UnityEngine.Random.value < R.dictator_chance &&
                 ToDictatorship(empire, state))
            return;
        // 还政于民
        if (years >= R.restore_years && legitimacy >= R.restore_legitimacy && street <= R.restore_unrest &&
            UnityEngine.Random.value < R.restore_chance)
        {
            Restore(empire, state, "junta_restore_history");
            return;
        }
        // 主席即元首(元首被别处换掉了就装回来)
        PersonView chair = Chair(empire);
        if (chair.Exists && (!empire.HasEmperorPerson() || empire.EmperorPerson.Id != chair.Id))
            RepublicSystem.InstallHead(empire, chair);
    }

    // 军人集团：一人坐大并掉其余，头两名势均力敌时互相清洗，到年数轮换主席
    private static void Council(Empire empire, ConstitutionalEconomyState state, Func<long, float> shareOf)
    {
        List<long> ids = state.junta_member_ids;
        List<long> ranked = ids.OrderByDescending(shareOf).ToList();
        float top = shareOf(ranked[0]), second = shareOf(ranked[1]);
        string kind = top >= R.strongman_share ? "junta_consolidate_history"
            : top - second < R.rival_gap && UnityEngine.Random.value < R.countercoup_chance ? "junta_purge_history"
            : null;
        if (kind != null)
        {
            // 清洗谁胜：兵权高的占先，差不多时看运气
            long winner = kind == "junta_purge_history" && UnityEngine.Random.value < 0.4f ? ranked[1] : ranked[0];
            List<string> losers = ids.Where(id => id != winner).Select(id => PartyPeople.Person(id).Name).ToList();
            ids.Clear();
            ids.Add(winner);
            state.junta_chair_since = World.world.getCurWorldTime();
            GovernmentForm.Invalidate(empire);
            PersonView person = PartyPeople.Person(winner);
            PartyPeople.Record(empire, string.Format(LM.Get(kind), empire.GetEmpireFullName(), person.Name,
                string.Join(LM.Get("list_separator"), losers)), person);
            return;
        }
        if (Date.getYearsSince(state.junta_chair_since) < R.rotate_years) return;
        long chair = ids[0];
        ids.RemoveAt(0);
        ids.Add(chair);
        state.junta_chair_since = World.world.getCurWorldTime();
        PersonView next = PartyPeople.Person(ids[0]);
        PartyPeople.Record(empire, string.Format(LM.Get("junta_rotate_history"), empire.GetEmpireFullName(), next.Name,
            PartyPeople.Person(chair).Name), next);
    }

    // 一人独揽：主政将领出任拥戴他的党(没有就执政党)的党魁，关闭党禁、一党执政，宪法恢复
    private static bool ToDictatorship(Empire empire, ConstitutionalEconomyState state)
    {
        PersonView strongman = Chair(empire);
        FixedFaction party = PartySystem.GetParties(empire).FirstOrDefault(item => item.GetID() == state.junta_backer_id) ??
                             PartySystem.GetGovernmentParty(empire);
        if (!strongman.Alive || party == null || !party.IsParty || party.Ban) return false;
        party.SetLeader(strongman);
        if (party.GetLeaderPerson().Id != strongman.Id) return false;
        End(empire, state);
        PartyBanSystem.Close(empire, party, null, "junta_dictator_history");
        RepublicSystem.UpdateHeadOfState(empire);
        RegimeAgeingSystem.OnJuntaEnded(empire);
        return true;
    }

    // 还政于民：恢复宪法、重新大选
    private static void Restore(Empire empire, ConstitutionalEconomyState state, string historyKey)
    {
        PersonView chair = Chair(empire);
        End(empire, state);
        state.last_parliament_election = -1d;
        PartyPeople.Record(empire, string.Format(LM.Get(historyKey), empire.GetEmpireFullName(), chair.Exists ? chair.Name : "",
            Charter(ConstitutionSystem.Get(empire))), chair);
        RegimeAgeingSystem.OnJuntaEnded(empire);
    }

    // 史书里的宪法称呼：有名字写《某某》，还没定名的写"宪法"
    private static string Charter(ConstitutionData constitution) => string.IsNullOrWhiteSpace(constitution?.name)
        ? LM.Get("junta_charter")
        : string.Format(LM.Get("junta_charter_named"), constitution.name);

    private static void End(Empire empire, ConstitutionalEconomyState state)
    {
        state.junta_member_ids.Clear();
        state.junta_since = -1d;
        state.junta_chair_since = -1d;
        state.junta_backer_id = "";
        ConstitutionData constitution = ConstitutionSystem.Get(empire);
        if (constitution != null)
        {
            constitution.suspended = false;
            constitution.suspended_since = -1d;
        }
        GovernmentForm.Invalidate(empire);
        ModernLegitimacy.Invalidate(empire);
    }

    #endregion
}
