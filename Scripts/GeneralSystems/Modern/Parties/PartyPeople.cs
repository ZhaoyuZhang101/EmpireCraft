using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 政党与议会按人认(2026-12-01 朝堂人物纯数据化第 7 期 7.1，见 Docs/virtual-people-phase7-2026-12-01.md)：
// 纯净地图下数据官员(没有实体的人)也能入党、当党魁、当议员、当部长与首相——
//   · 党员、党魁按派系的人物视图读(FixedFaction.MemberViews / GetLeaderPerson)，入党出党走 FactionPeople(只记扩展数据与族谱生平)；
//   · 议席、首相记人物编号(有实体的 = 单位编号)，按 Person 认人；
//   · 新推举的人(组党发起人、议员、部长)从城的背景人口记一位新人入谱(OfficePeople.Recruit)，不生成实体；
//   · 有小人的模式只认地图上的实体，同以前。
// 要实体才能办的事(总统制首相出任元首)调用处自己落成
public static class PartyPeople
{
    // 按人物编号认人：有小人的模式只认地图上的实体(同以前 units.get)；纯净地图下族谱里在世、没有实体的人也算
    public static PersonView Person(long id)
    {
        if (id <= 0 || World.world == null) return default;
        if (!PureMapMode.Enabled)
        {
            Actor actor = World.world.units?.get(id);
            return actor?.data != null && !actor.isRekt() ? PersonView.Of(actor) : default;
        }
        PersonView person = FactionPeople.Of(id);
        return person.Exists && FactionPeople.Living(person) ? person : default;
    }

    // 在世的党员：有小人的模式同 AllMembers 里活着的；纯净地图下连没有实体的(MemberViews)
    public static List<PersonView> LivingMembers(FixedFaction party)
    {
        if (party == null) return new List<PersonView>();
        if (PureMapMode.Enabled) return party.MemberViews;
        return party.AllMembers.Where(actor => actor != null && !actor.isRekt() && actor.isAlive())
            .Select(PersonView.Of).ToList();
    }

    // 是不是这一派的首领(没有实体的首领也算)
    public static bool IsLeader(FixedFaction party, PersonView person) =>
        party != null && person.Id > 0 && party.GetLeaderPerson().Id == person.Id;

    // 是不是哪一派的首领
    public static bool LeadsFaction(PersonView person) => IsLeader(FactionPeople.FactionOf(person), person);

    // 政治上的人(组党发起人、拉人入党、党员流动)：帝国里成年在世的实体(除皇帝，同以前)；
    // 纯净地图下另加本帝国官职表上没有实体的任上者、各派系里没有实体的成员
    public static List<PersonView> Politicals(Empire empire, List<Actor> citizens)
    {
        var result = new List<PersonView>();
        var seen = new HashSet<long>();
        foreach (Actor actor in citizens)
        {
            PersonView person = PersonView.Of(actor);
            if (person.Exists && seen.Add(person.Id)) result.Add(person);
        }
        if (!PureMapMode.Enabled || empire?.data == null) return result;
        long emperor = empire.EmperorPerson.Id;
        IEnumerable<PersonView> virtuals = FactionPeople.VirtualHolders(empire);
        Regime regime = empire.CoreKingdom?.GetRegime();
        if (regime != null)
            virtuals = virtuals.Concat(regime.GetPlayerFactions().Where(faction => faction != null && !faction.Ban)
                .SelectMany(faction => faction.MemberViews).Where(member => member.Body == null));
        foreach (PersonView person in virtuals)
        {
            if (person.Body != null || !FactionPeople.Living(person) || !person.Adult || person.Id == emperor) continue;
            if (FactionPeople.EmpireOf(person) != empire || !seen.Add(person.Id)) continue;
            result.Add(person);
        }
        return result;
    }

    // 要实体才能办的事(出任元首、出任省长、起兵、登基)：有实体的照 fit 判；纯净地图下没有实体的这时落成——
    // moveTo 给了的先挪到那座城再落成(落成在族谱记的城，元首、首相落在京师才算本帝国的人)，落成复核用 fit。
    // 落成换了编号(落成时扩展数据只接官身)：所在派系的名单、首领、党魁跟到新编号；落成没成(复核不过并回了人口)的照旧留在本派。
    // fresh 为真表示实体是为这件事刚落成的——事没办成交给 Release
    public static Actor Embody(PersonView person, global::System.Func<Actor, bool> fit, out bool fresh, City moveTo = null)
    {
        fresh = false;
        if (person.Body != null) return fit == null || fit(person.Body) ? person.Body : null;
        PersonalClanIdentity identity = person.Identity;
        if (!PureMapMode.Enabled || identity == null || !KinRoster.Virtual(identity)) return null;
        FixedFaction faction = FactionPeople.FactionOf(person);
        long oldId = person.Id;
        if (moveTo?.data != null && !moveTo.isRekt()) person.MoveTo(moveTo);
        Actor actor = PersonRef.Take(identity, fit, out fresh);
        PersonView now = actor?.data != null ? PersonView.Of(actor) : PersonView.Of(identity);
        if (faction != null && now.Exists && FactionPeople.Living(now)) faction.Remap(oldId, now);
        return actor?.data != null ? actor : null;
    }

    // 为某件事刚落成、事又没办成的人并回人口(PersonRef.Release)；并回时扩展数据只留官身，所在派系的名单跟到他并回后的编号
    public static void Release(Actor actor, bool fresh)
    {
        if (!fresh || actor?.data == null) return;
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        FixedFaction faction = actor.GetFaction();
        long oldId = actor.data.id;
        PersonRef.Release(actor, true);
        PersonView back = identity != null ? PersonView.Of(identity) : default;
        if (faction != null && back.Exists && FactionPeople.Living(back)) faction.Remap(oldId, back);
    }

    // 立场(没有实体的记在扩展数据里，见 FactionPeople.Ideology)
    public static PartyIdeology IdeologyOf(PersonView person) => FactionPeople.Ideology(person);

    // 理念坐标(见 IdeologyAxes)
    public static IdeologyPoint PointOf(PersonView person) => FactionPeople.IdeologyPoint(person);

    // 阶层：有实体的照扩展数据；没有实体的有官身算官僚，不然照扩展数据(没有记的算农民，同实体默认)
    public static SocialClass ClassOf(PersonView person)
    {
        if (person.Body != null) return person.Body.GetOrCreate().socialClass;
        if (person.HasOfficeIdentity()) return SocialClass.Officer;
        return FactionPeople.Extras(person)?.socialClass ?? SocialClass.Peasant;
    }

    // 从城的背景人口记一位读书人入谱(不生成实体)；给了立场的记成给定的，没给的按所在城抽(见 FactionPeople.Ideology)
    public static PersonView RecruitScholar(City city, PartyIdeology? ideology)
    {
        if (city?.data == null || city.isRekt()) return default;
        PersonView person = OfficePeople.Recruit(city, PersonRecruit.Kind.Scholar);
        if (!person.Exists) return default;
        if (ideology.HasValue) FactionPeople.SetIdeology(person, ideology.Value);
        return person;
    }

    // 可了结的罪名(倒阁的丑闻)：有实体的照 GetResolvableCrimeName；没有实体的按族谱上记的、所在国管得着的未了之罪
    public static string CrimeName(PersonView person, Kingdom kingdom)
    {
        if (person.Body != null) return EmpireLawSystem.GetResolvableCrimeName(person.Body, kingdom);
        if (!person.Alive) return null;
        CrimeRecord record = EmpireLawSystem.PendingCrimes(person).FirstOrDefault();
        return record == null ? null : EmpireLawSystem.GetLawName((LawType)record.law_type);
    }

    // 大事记进史书、上事件日志(同 EventRecorder.Record)：没有实体的人按人物编号记
    public static void Record(Empire empire, string text, PersonView person)
    {
        if (person.Body != null || person.Id <= 0)
        {
            EventRecorder.Record(empire, text, person.Body);
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;
        Kingdom kingdom = empire?.CoreKingdom;
        if (empire != null && !empire.isRekt())
            empire.RecordHistory(directContent: text, actorId: person.Id, kingdomId: kingdom?.id ?? -1L);
        if (kingdom != null) TranslateHelper.LogEventMessage(text, kingdom);
    }

    // 例行政事记进史书(同 EventRecorder.RecordRoutine)：没有实体的人按人物编号记
    public static void RecordRoutine(Empire empire, string text, PersonView person)
    {
        if (person.Body != null || person.Id <= 0)
        {
            EventRecorder.RecordRoutine(empire, text, person.Body);
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;
        Kingdom kingdom = empire?.CoreKingdom;
        if (empire != null && !empire.isRekt())
            empire.RecordHistory(directContent: text, actorId: person.Id, kingdomId: kingdom?.id ?? -1L);
        if (kingdom != null && EventRecorder.ShowRoutine(empire)) TranslateHelper.LogEventMessage(text, kingdom);
    }
}
