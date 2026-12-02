using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 禅让推举(用户 2026-10-16 选"共主禅让推举")：华夏原始政体的部落联盟，施行世袭王权以前共主不传子——
//   · 共主崩，或年过七十(每月约百分之二的机会让位)：诸部议事，在共主之部的城主与共事它的各部首领里推一位为共主——
//     威望最高、所在之部最大，正当壮年的加分、年过七十的减分；比原定继位的强出两成以上才换人；
//   · 推出的是别部首领：那一部入部落联盟为共主之部(帝国核心移过去)，原来的共主之部改为共事新共主(见 TribalFissionService)；
//     推出的是本部的城主：本部改立他为首领；
//   · 换了氏族也不算篡位(见 Empire.NewEmperor)，不改国号、不扣篡位的正统；施行世袭王权以后父子相传(家天下)。
//   · 设了诸部议事会(施行「诸部议事」以后，见 TribalCouncilSystem)：改由议事会投票推举，不再按分数比——共主崩时原定继位的也在候选之列，
//     议事会认了他就不换；年老让位的不在候选之列；
//   · 共主崩后原版先按世袭立的那位(原定继位的)，当月就被推举换下的，只是待推举的人，不算一代共主，世系图里不列他
//     (用户 2026-10-17 "为什么这么多在位0年的"：以前他也记了一任，在位 0 年；旧存档读档后清一次，见 DropInterimReigns)。
public static class ShanrangSystem
{
    private const int AbdicateAge = 70, OldAge = 70, PrimeMin = 30, PrimeMax = 60;
    private const float AbdicateChance = 0.02f, Margin = 1.2f, MarginFlat = 10f, PerCity = 15f;
    // 各部落联盟上次见到的共主(人、名字；崩了以后人可能已经不在，史册要写他的名字)
    private static readonly Dictionary<long, (long id, string name)> LastRuler = new();

    public static void ResetWorldState()
    {
        LastRuler.Clear();
    }

    // 共主推举而不是父子相传(华夏原始政体，还没施行世袭王权)
    public static bool Elective(Empire empire) =>
        DynastyNaming.HuaxiaOriginEmpire(empire) &&
        !InstitutionSystem.IsEnacted(CultureService.GetInstitutionCulture(empire.CoreKingdom), "huaxia_hereditary_kingship");

    // 每月(TribalFissionService.EnforceOneCity)
    public static void Monthly()
    {
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || !Elective(empire)) continue;
            if (!empire.data.shanrang_cleaned)
            {
                empire.data.shanrang_cleaned = true;
                DropInterimReigns(empire);
            }
            // 共主按人认(君主改纯数据后多没有实体，见 KingdomRulers)：换没换人照族谱身份比(落成、并回会换单位编号)；
            // 要推举、禅让了才请他本人出面(纯数据的这时落成，事后由王位检查并回)
            PersonView rulerPerson = empire.EmperorPerson;
            if (!rulerPerson.Alive) continue;
            bool known = LastRuler.TryGetValue(empire.id, out var last);
            LastRuler[empire.id] = (RulerKey(rulerPerson), rulerPerson.Name);
            bool succeeded = known && last.id != RulerKey(rulerPerson);
            bool abdicate = !succeeded && rulerPerson.Age >= AbdicateAge && Random.value < AbdicateChance;
            if (!succeeded && !abdicate) continue;
            Actor ruler = KingdomRulerSummon.Take(empire, null, out _);
            if (ruler == null) continue;
            Actor best;
            Kingdom tribe;
            int votes = -1;
            // 推出来的是为这次推举刚落成的纯数据城主(见下)：没立成并回人口
            bool fresh = false;
            if (TribalCouncilSystem.Active(empire) && TribalCouncilSystem.MemberPeople(empire).Count > 0)
            {
                // 议事、候选都按人(各部首领、城主多半没有实体)，推出来的那一刻才落成
                List<(PersonView person, Kingdom tribe)> candidates = CandidatePeople(empire, ruler);
                if (succeeded) candidates.Insert(0, (PersonView.Of(ruler), empire.CoreKingdom));
                var tally = TribalCouncilSystem.TallyPeople(empire, candidates);
                if (tally.Count == 0) continue;
                PersonView elected = tally[0].person;
                tribe = tally[0].tribe;
                votes = tally[0].votes;
                // 议事会认了原定继位的：不换
                if (!elected.Alive || elected.Id == ruler.data.id || tribe == null) continue;
                best = elected.Body ?? PartyPeople.Embody(elected, Fit, out fresh);
                if (best == null) continue;
            }
            else
            {
                // 按人比(纯净地图下城主多是纯数据人，见 CityLeaders)，推出来的那一刻才落成
                (PersonView worthiest, Kingdom worthiestTribe) = Worthiest(empire, ruler);
                tribe = worthiestTribe;
                if (!worthiest.Alive || worthiest.Id == ruler.data.id || tribe == null) continue;
                if (Score(worthiest, tribe) < Score(ruler, empire.CoreKingdom) * Margin + MarginFlat) continue;
                best = PartyPeople.Embody(worthiest, Fit, out fresh);
                if (best == null) continue;
            }
            string previous = abdicate ? ruler.getName() : last.name;
            string chosen = tribe == empire.CoreKingdom ? best.getName() : tribe.GetKingdomName() + best.getName();
            try
            {
                if (!Install(empire, best, tribe))
                {
                    CityLeaderSummon.Release(best, fresh);
                    continue;
                }
            }
            catch (global::System.Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][禅让] {empire.GetEmpireName()} 推举共主失败: {exception.Message}");
                CityLeaderSummon.Release(best, fresh);
                continue;
            }
            // 推出的是本部的城主：城主之位空出来(共主不兼城主，见 CityLeaderSummon.StepDown)
            CityLeaderSummon.StepDown(best);
            Actor installed = empire.EmperorBody ?? best;
            if (succeeded && installed != ruler) DropInterimReign(empire, ruler.data.id, ruler.name);
            LastRuler[empire.id] = (RulerKey(PersonView.Of(installed)), installed.getName());
            string content = votes >= 0
                ? string.Format(LM.Get(abdicate ? "tribal_council_abdicate_history" : "tribal_council_elect_history"), previous, chosen, votes)
                : string.Format(LM.Get(abdicate ? "shanrang_abdicate_history" : "shanrang_elect_history"), previous, chosen);
            LogService.LogInfo("[EmpireCraft][禅让] " + content);
            empire.RecordHistory(directContent: content, actorId: best.data.id, kingdomId: tribe.id);
        }
    }

    // 待推举的那一任不入世系：在位不满一年、换下时还活着的那条记录去掉
    private static void DropInterimReign(Empire empire, long id, string name)
    {
        List<EmpireCraftHistory> history = empire.data.history;
        int index = history?.FindLastIndex(reign => reign != null && reign.id == id) ?? -1;
        if (index < 0 || history[index].total_time > 0 || history[index].is_republic) return;
        history.RemoveAt(index);
        int named = empire.data.history_emperrors?.LastIndexOf(name) ?? -1;
        if (named >= 0) empire.data.history_emperrors.RemoveAt(named);
    }

    // 旧存档：推举共主的部落联盟里，在位 0 年、换下时还活着、没有谥号的几任都是待推举的(推举出来的人年过七十要减分，
    // 不会刚推上去不满一年又让位)
    private static void DropInterimReigns(Empire empire)
    {
        List<EmpireCraftHistory> history = empire.data.history;
        if (history == null) return;
        List<EmpireCraftHistory> interim = history.Where(reign => reign != null && !reign.is_republic && reign.total_time <= 0 &&
                                                                  reign.ended_alive && reign.age_at_end >= 0 && reign.age_at_end < 70 &&
                                                                  string.IsNullOrEmpty(reign.shihao_name) && !reign.is_first).ToList();
        foreach (EmpireCraftHistory reign in interim)
        {
            history.Remove(reign);
            int named = empire.data.history_emperrors?.LastIndexOf(reign.emperor) ?? -1;
            if (named >= 0) empire.data.history_emperrors.RemoveAt(named);
        }
        int removed = interim.Count;
        if (removed > 0) LogService.LogInfo($"[EmpireCraft][禅让] {empire.GetEmpireName()} 世系去掉 {removed} 位待推举的");
    }

    // 推举的分数：威望、所在之部的城数，正当壮年加分、年过七十减分
    internal static float Score(Actor actor, Kingdom tribe)
    {
        if (actor?.data == null) return 0f;
        return Score(actor.data.renown, actor.getAge(), tribe);
    }

    // 同上，按人(纯数据城主看人物视图记的名望、岁数)
    internal static float Score(PersonView person, Kingdom tribe)
    {
        if (person.Body != null) return Score(person.Body, tribe);
        return person.Alive ? Score(person.Renown, person.Age, tribe) : 0f;
    }

    private static float Score(int renown, int age, Kingdom tribe) =>
        renown + PerCity * (tribe?.cities?.Count ?? 0) + (age >= PrimeMin && age <= PrimeMax ? 10f : 0f) - (age >= OldAge ? 25f : 0f);

    private static bool Fit(Actor actor) =>
        actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() && actor.isUnitFitToRule();

    // 候选：共主之部各城的城主、共事它的各部首领(不含 ruler)。城主按人认(纯净地图下多是纯数据人，见 CityLeaders)：
    // 有实体的照 Fit 判，没有的看在世、成年，推出来的那一刻才落成(见 Monthly)
    internal static List<(PersonView person, Kingdom tribe)> CandidatePeople(Empire empire, Actor ruler)
    {
        Kingdom core = empire.CoreKingdom;
        long rulerId = ruler?.data?.id ?? -1L;
        var candidates = new List<(PersonView person, Kingdom tribe)>();
        foreach (City city in core?.cities ?? new List<City>())
        {
            PersonView leader = city.LeaderPerson();
            if (!(leader.Body != null ? Fit(leader.Body) : leader.Alive && leader.Adult) || leader.Id == rulerId || leader.IsKing) continue;
            candidates.Add((leader, core));
        }
        foreach (Kingdom tribe in TribalFissionService.VassalsOf(empire))
        {
            // 各部首领同城主按人认
            PersonView chief = tribe.RulerPerson();
            if ((chief.Body != null ? Fit(chief.Body) : chief.Alive && chief.Adult) && tribe.hasCapital() && chief.Id != rulerId)
                candidates.Add((chief, tribe));
        }
        return candidates;
    }

    // 记"上一位共主"用的键：有族谱身份的按身份(负数，与单位编号分开)，没有的按单位编号
    private static long RulerKey(PersonView person) =>
        person.Identity != null && person.Identity.id > 0 ? -person.Identity.id : person.Id;

    // 有实体的候选(议事会界面的旧接口；计票已按人，见 TribalCouncilSystem.TallyPeople)：纯数据城主不在其列
    internal static List<(Actor actor, Kingdom tribe)> Candidates(Empire empire, Actor ruler) =>
        CandidatePeople(empire, ruler).Where(entry => entry.person.Body != null)
            .Select(entry => (entry.person.Body, entry.tribe)).ToList();

    private static (PersonView person, Kingdom tribe) Worthiest(Empire empire, Actor ruler) =>
        CandidatePeople(empire, ruler).OrderByDescending(entry => Score(entry.person, entry.tribe)).FirstOrDefault();

    private static bool Install(Empire empire, Actor best, Kingdom tribe)
    {
        if (tribe == empire.CoreKingdom) return empire.InstallHeadOfState(best);
        // 别部首领为共主：那一部入部落联盟、成为共主之部；原来的共主之部之后离开帝国、共事新共主
        tribe.GetOrCreate().tribal_overlord_id = -1L;
        if (tribe.hasAlliance()) tribe.getAlliance().leave(tribe);
        if (tribe.GetEmpire() != empire) empire.join(tribe, pForce: true);
        return empire.TransferCoreTo(tribe);
    }
}
