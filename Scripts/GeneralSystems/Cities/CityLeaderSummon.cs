using System;
using System.Collections.Generic;
using System.Reflection;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国家层要城主本人出面的事(立国、即位、篡位、受封、分出城邦、创教……，2026-12-02 朝堂人物纯数据化第 7 期第 4 步)：
// 纯净地图下城主多是没有实体的纯数据人(城官职的任上者，见 CityLeaders)，列候选、判身份按人认，真要他办事那一刻才落成，
// 没办成并回人口；有小人的模式、古战接管的城照旧是原版城主实体(Take 直接返回那个实体，fresh 为假)
public static class CityLeaderSummon
{
    // 城主出面：有实体的照 fit 判；纯数据的这时落成(照 fit 复核，不合格的当场并回)。落成换了编号，城官职、派系名单跟到新编号
    // (见 PersonExtras.Inherit、PartyPeople.Embody)。fresh 为真表示实体是为这件事刚落成的，事没办成交给 Release 并回
    public static Actor Take(City city, Func<Actor, bool> fit, out bool fresh)
    {
        fresh = false;
        PersonView leader = city.LeaderPerson();
        if (!leader.Alive) return null;
        // 有实体的照 fit 判一下就完，不涉及落成
        if (leader.Body != null) return PartyPeople.Embody(leader, fit, out fresh);
        // 请出来多是立国、受封、篡位：早该寿终、族谱还没结到的不请(见 RealisticAgeSystem.Overdue)
        if (RealisticAgeSystem.Overdue(leader.Identity)) return null;
        long identityId = leader.Identity?.id ?? -1L;
        if (identityId > 0 && Rejected(identityId, fit)) return null;
        Actor actor = PartyPeople.Embody(leader, fit, out fresh);
        if (actor == null && identityId > 0) Reject(identityId, fit);
        return actor;
    }

    // 落成复核不过的短冷却：城主人在、成年，落成后却过不了 fit(疯了、被附身、不宜为君之类，这些只有实体上才看得出)，
    // 而要他出面的那件事的前提多是持续状态(部落分迁、城邦只留一城、受封收尾……每月每轮都来问)，不记的话同一个人
    // 月月落成一次、并回一次(换编号、改官职表与派系名单、动人物表)。按族谱身份记，RejectMonths 个月内同一件事不再为他落成。
    // 键里带上 fit 是哪段判断(同一处调用点是同一个方法)：各件事的合格条件不一样，这件事不合格不耽误别的事请他。
    // 不存档：读档后头一回照常试一次
    private const int RejectMonths = 6;
    private static readonly Dictionary<(long identity, MethodInfo fit), double> _rejected =
        new Dictionary<(long identity, MethodInfo fit), double>();

    internal static bool Rejected(long identityId, Func<Actor, bool> fit)
    {
        if (_rejected.Count == 0) return false;
        var key = (identityId, fit?.Method);
        if (!_rejected.TryGetValue(key, out double at)) return false;
        // 记下的时刻比现在还晚：换了世界或读了更早的档，作废
        if (at <= World.world.getCurWorldTime() && Date.getMonthsSince(at) < RejectMonths) return true;
        _rejected.Remove(key);
        return false;
    }

    internal static void Reject(long identityId, Func<Actor, bool> fit)
    {
        // 攒多了(换过世界、人早死了)整张清掉，至多让各人再多试一次
        if (_rejected.Count >= 512) _rejected.Clear();
        _rejected[(identityId, fit?.Method)] = World.world.getCurWorldTime();
    }

    // 为办事刚落成、事又没办成的城主并回人口(地图上本来就有的不动)。并回时城官职照旧留着(纯净地图下城主之位不要实体，见 PersonExtras)
    public static void Release(Actor actor, bool fresh) => PartyPeople.Release(actor, fresh);

    // 这人原是城主的(当上君主、受封立国、调走、远嫁、改投别国……)，城主之位空出来：原版城主实体照原版卸；
    // 纯净地图下按城官职认他是哪城的城主，城官职出缺(removeLeader 已改成官职出缺，见 CityPatch.removeLeader)。
    // 以前写 actor.isCityLeader() 再 actor.city.removeLeader()：纯数据城主落成后原版 City.leader 是空的，认不出，
    // 当上君主还挂着城主之位，那座城就一直以君主为城主、不再补人
    public static void StepDown(Actor actor) => CityLeaders.CityOf(actor)?.removeLeader();
}
