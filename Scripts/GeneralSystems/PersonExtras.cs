using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using static EmpireCraft.Scripts.GameClassExtensions.ActorExtension;

namespace EmpireCraft.Scripts.GeneralSystems;

// 人物的扩展数据(ActorExtraData：官身、爵位、派系、名字……)按人物编号放(2026-12-01，朝堂人物纯数据化第 3 期)：
// 以前挂在原版人物对象上(ConditionalWeakTable)，实体一没就跟着丢；现在跟人走——
//   · 取法不变(actor.GetOrCreate())，只是按编号取，人物编号 = 实体编号(见 People)；
//   · 人并回人口成虚拟族人：照旧卸任、离派、交出封爵，只留一份精简的官身(品级、功勋政绩、科举等级，见 Slim)，落成回来接上(Inherit)；
//     没有官身的不留；
//   · 人死了删掉(族谱里另有快照；虚拟族人身故见 VirtualGenealogySystem.Bury)；
//   · 存档：地图上在世的实体 + 族谱里在世的虚拟族人(见 DataManager)，只筛不删(刚死、还没销毁的人销毁时还要取)。
// 原版 Dispose 先把 data 置空：销毁前记下编号(BeginDispose)，销毁过程中按它取(DisposingId)，交完官身就忘掉(OnRemoved)。
// 并发：并行的结算线程也会取(新建)，用并发字典
public static class PersonExtras
{
    private static readonly ConcurrentDictionary<long, ActorExtraData> ById = new();
    // 正在销毁的实体 → 人物编号(只在 Dispose 前后缀之间有)
    private static readonly ConditionalWeakTable<Actor, StrongBox<long>> Disposing = new();

    public static int Count => ById.Count;

    public static ActorExtraData GetOrCreate(long id) => ById.GetOrAdd(id, key => new ActorExtraData { id = key });

    public static ActorExtraData Get(long id) => id > 0 && ById.TryGetValue(id, out ActorExtraData data) ? data : null;

    public static void Set(long id, ActorExtraData data)
    {
        if (id <= 0 || data == null) return;
        data.id = id;
        ById[id] = data;
    }

    public static bool Remove(long id) => ById.TryRemove(id, out _);

    public static void Clear() => ById.Clear();

    // 存档要存的：地图上在世的实体，族谱里在世的虚拟族人。只筛不删：刚死(或已移出单位表)、还没销毁的人，销毁时还要按编号取
    // (判宗族、记死)，删了就成了"族谱说在世、地图上没人"；死者的条目销毁时删(OnRemoved)
    public static List<ActorExtraData> ForSave()
    {
        var result = new List<ActorExtraData>(ById.Count);
        foreach (KeyValuePair<long, ActorExtraData> pair in ById)
        {
            if (pair.Value == null) continue;
            Actor actor = World.world?.units?.get(pair.Key);
            bool onMap = actor?.data != null && !actor.isRekt() && actor.isAlive();
            if (!onMap && VirtualPerson(pair.Key, fast: false) == null) continue;
            pair.Value.id = pair.Key;
            result.Add(pair.Value);
        }
        return result;
    }

    // 族谱里在世、地图上没有实体的人(虚拟族人)：族谱记着的单位编号就是这里的编号。
    // fast：只查族谱的单位编号表(并回人口时这条映射不删)，不走全族谱重建索引——每个单位销毁都要判，动物也一样
    private static PersonalClanIdentity VirtualPerson(long id, bool fast)
    {
        PersonalClanIdentity person;
        if (fast) SpecificClanManager._actorToPersonLookup.TryGetValue(id, out person);
        else person = SpecificClanManager.PersonByActorId(id);
        return person != null && person.is_alive && person.is_virtual && person.actor_id == id ? person : null;
    }

    // 实体销毁前(ActorPatch.beforeDispose)：记下人物编号，Dispose 把 data 置空后还按它取
    public static void BeginDispose(Actor actor)
    {
        if (actor?.data == null) return;
        Disposing.Remove(actor);
        Disposing.Add(actor, new StrongBox<long>(actor.data.id));
    }

    // 正在销毁的实体的人物编号(不在销毁中的返回 -1)
    public static long DisposingId(Actor actor) =>
        actor != null && Disposing.TryGetValue(actor, out StrongBox<long> box) ? box.Value : -1L;

    // 实体销毁完(ActorPatch.removeData，原版 Dispose 之后)：并回人口成了虚拟族人的、有官身的留一份精简官身，别的删掉
    public static void OnRemoved(Actor actor)
    {
        if (actor == null) return;
        long id = DisposingId(actor);
        Disposing.Remove(actor);
        if (id <= 0 || !ById.TryGetValue(id, out ActorExtraData data)) return;
        // 转虚拟时已断开扩展数据里的族谱编号(RemovePersonalIdentity)：按族谱认人
        PersonalClanIdentity person = data == null ? null : VirtualPerson(id, fast: true);
        ActorExtraData kept = person != null ? Slim(data, person.id) : null;
        if (kept != null) ById[id] = kept;
        else ById.TryRemove(id, out _);
    }

    // 并回人口：卸任、离派、交出封爵、不再是阁员(都不带)；只留一份精简的官身——品级、功勋、荣衔、政绩、违纪、科举等级。
    // 没有官身的(多数人)不留：族人几乎人人都并回过人口，整份扩展数据(名字、军团人口、经商纳税……)全留会撑大存档
    private static ActorExtraData Slim(ActorExtraData data, long personId)
    {
        if (data.officeIdentity == null) return null;
        return new ActorExtraData
        {
            id = data.id,
            personal_identity = personId,
            officeIdentity = Kept(data.officeIdentity)
        };
    }

    // 官身里跟人走的几项(新建一份：在任的官职、阁员标记是私有字段，新建的就是不在任)
    private static OfficeIdentity Kept(OfficeIdentity old) => new()
    {
        officialLevel = old.officialLevel,
        meritLevel = old.meritLevel,
        honoraryOfficial = old.honoraryOfficial,
        peerageType = old.peerageType,
        TotalPerformance = old.TotalPerformance,
        ViolateLevel = old.ViolateLevel,
        empireExamLevels = old.empireExamLevels ?? new List<EmpireExamLevel>(),
        actor_id = old.actor_id
    };

    // 虚拟族人落成新实体(见 VirtualGenealogySystem.Realize)：旧编号下留着的官身接到新实体上，科名特质加回
    public static void Inherit(long previousId, Actor actor)
    {
        if (actor?.data == null || previousId <= 0 || previousId == actor.data.id) return;
        if (ById.TryRemove(previousId, out ActorExtraData kept) && kept?.officeIdentity != null)
        {
            OfficeIdentity identity = Kept(kept.officeIdentity);
            identity.actor_id = actor.data.id;
            actor.GetOrCreate().officeIdentity = identity;
        }
        EmpireCraft.Scripts.Data.Person person = People.Get(previousId);
        if (person?.traits == null) return;
        foreach (string trait in person.traits)
        {
            if (string.IsNullOrEmpty(trait) || actor.hasTrait(trait)) continue;
            ActorTrait asset = AssetManager.traits?.get(trait);
            if (asset?.group_id == "EmpireExam") actor.addTrait(trait);
        }
    }
}
