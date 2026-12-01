using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 朝议按人认(2026-12-01 朝堂人物纯数据化第 7 期第 1 步，见 Docs/virtual-people-phase7-2026-12-01.md)：
// 纯净地图下阁员、议程官(首辅/丞相/中书令)、门下侍中、权臣、派系首领多半没有实体——
//   · 议事会、议程官、批红者、阁员候选都给人物视图(PersonView)：有实体的读实体，没有的读族谱、人物表与扩展数据(PersonExtras：官身、派系)；
//   · 有小人的模式照旧只认地图上的人(Present)，行为不变；
//   · 原来返回实体的查询(Council、AgendaSetter、DepartmentHead、Decider、CabinetCandidates)留给别处用，只给有实体的人(没有实体的给空)；
//   · 按人读官身、在任、能否任官用 ActorExtension 里 PersonView 的扩展(GetIdentity、GetOffice、IsOnOffice、CanServeOffice)，
//     派系、任官讲究、宗族用 FactionPeople(FactionOf、Preferred、ClanOf、Performance)，首领用 FixedFaction.GetLeaderPerson——这里不另写一套
public static partial class CourtSystem
{
    // 在朝的人：地图上的；纯净地图下族谱里在世、没有实体的也算
    public static bool Present(PersonView person) => person.Body != null || PureMapMode.Enabled && person.Virtual;

    // 所属派系(转调 FactionPeople.FactionOf，先在给的帝国找)
    public static FixedFaction FactionOf(Empire empire, PersonView person) => FactionPeople.FactionOf(person, empire);

    // 官位上的人：在朝的才算(有小人的模式只认实体)
    public static PersonView HolderOf(OfficeObject office)
    {
        if (office == null) return default;
        PersonView holder = office.GetHolder();
        return holder.Alive && Present(holder) ? holder : default;
    }

    // 外戚子弟(同 ConsortKinSystem.IsConsortKin，按族谱上的宗族认)
    public static bool IsConsortKin(Empire empire, PersonView person)
    {
        if (person.Body != null) return ConsortKinSystem.IsConsortKin(empire, person.Body);
        SpecificClan clan = ConsortKinSystem.ConsortClan(empire);
        SpecificClan own = FactionPeople.ClanOf(person);
        return clan != null && own != null && SpecificClanManager.SameLineage(own, clan);
    }

    // 门阀专权压下奏议的概率(同 GentrySystem.DraftBlockChance，议程官按族谱上的宗族认)
    private static float GentryDraftBlock(Empire empire, PersonView setter, TemporaryFactionType issue)
    {
        if (setter.Body != null) return GentrySystem.DraftBlockChance(empire, setter.Body, issue);
        if (!setter.Alive) return 0f;
        return GentryRules.DraftBlock(GentrySystem.Grip(empire), CourtDoctrine.GreatClansInterest(issue),
            GentrySystem.IsGentry(FactionPeople.ClanOf(setter)));
    }

    // 贪腐(弹劾的罪证，同 ActorExtension.CalcCorruptionValue)：有实体的照实体算；没有实体的按人物视图的特质算个人操守
    private static float Corruption(PersonView person)
    {
        if (person.Body != null) return (float)person.Body.CalcCorruptionValue();
        if (!person.Alive) return 0f;
        double value = 0.5d - PerformanceEvents.GetPersonalPerformance(person);
        return value > 0d ? (float)(value / 0.5d) : 0f;
    }

    // 宿敌(按族谱身份)
    private static bool AreRivals(PersonView a, PersonView b) =>
        a.Identity != null && b.Identity != null &&
        PersonalTieSystem.TieOf(a.Identity, b.Identity.id)?.kind == PersonalTieSystem.Rival;

    // 议事会里属于这一派的席位
    public static int Seats(Empire empire, FixedFaction faction) =>
        faction == null ? 0 : CouncilPeople(empire).Count(person => FactionOf(empire, person) == faction);

    private static List<PersonView> DistinctPeople(IEnumerable<PersonView> people)
    {
        var seen = new HashSet<long>();
        var result = new List<PersonView>();
        foreach (PersonView person in people)
            if (person.Alive && person.Id > 0 && seen.Add(person.Id)) result.Add(person);
        return result;
    }

    private static List<Actor> Bodies(IEnumerable<PersonView> people) =>
        people.Where(person => person.Body != null).Select(person => person.Body).ToList();
}
