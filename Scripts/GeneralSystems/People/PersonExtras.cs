using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using static EmpireCraft.Scripts.GameClassExtensions.ActorExtension;

namespace EmpireCraft.Scripts.GeneralSystems;

// 人物的扩展数据(ActorExtraData：官身、爵位、派系、名字……)按人物编号放(2026-12-01，朝堂人物纯数据化第 3 期)：
// 以前挂在原版人物对象上(ConditionalWeakTable)，实体一没就跟着丢；现在跟人走——
//   · 取法不变(actor.GetOrCreate())，只是按编号取，人物编号 = 实体编号(见 People)；
//   · 人并回人口成虚拟族人：照旧卸任、离派、交出封爵，只留一份精简的官身(品级、功勋政绩、科举等级，见 Slim)，落成回来接上(Inherit)；
//     没有官身的不留(天年锚定记在族谱身份上，不在这里，见 RealisticAgeSystem)；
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
        bool court = person != null && StaysAtCourt(data, id);
        ActorExtraData kept = person == null ? null : court ? AtCourt(data, person.id) : Slim(data, person.id);
        if (kept != null) ById[id] = kept;
        else ById.TryRemove(id, out _);
        // 留着官身的成了没有实体的候补官员(纯净地图下选官从这里挑，见 OfficeCandidateRoster)
        if (kept?.officeIdentity != null) EmpireCraft.Scripts.HelperFunc.OfficeCandidateRoster.RememberId(id);
        if (court) FactionPeople.InvalidateHolders();
    }

    // 纯净地图下在朝的人并回人口(为办事落成、办完或租约到期并回的，见 CourtBodies、PersonRef.Release)：
    // 不卸任——任着不要实体的官位(中枢、后宫、军职；纯净地图下的君位、城主之位也不要)或在阁的，照旧是纯数据的官员(2026-12-01 第 7 期)，
    // 扩展数据里在朝的几项整份留着。派系成员也照旧在派(2026-12-03 7.6：派系成员不再为入派留实体，并回不该就此离派)。
    // 有小人的模式照旧卸任
    private static bool StaysAtCourt(ActorExtraData data, long id) =>
        PureMapMode.Enabled && data != null && (InCabinet(id) || ServesWithoutBody(data, id) || !string.IsNullOrEmpty(data.factionID));

    // 任着不要实体的官位(官职表上挂的就是他)
    private static bool ServesWithoutBody(ActorExtraData data, long id) =>
        data.is_on_office && OfficeManager.Offices.TryGetValue(data.OfficeId, out OfficeObject office) && office != null &&
        office.actor_id == id && !office.RequiresBody;

    // 在朝的几项：官身整份(任上的官职、阁员标记是私有字段)、在任(只留不要实体的官位)、派系、学说、阶层、禁锢、贪墨案底
    private static ActorExtraData AtCourt(ActorExtraData data, long personId) => new()
    {
        id = data.id,
        personal_identity = personId,
        officeIdentity = data.officeIdentity,
        OfficeId = ServesWithoutBody(data, data.id) ? data.OfficeId : -1L,
        is_on_office = ServesWithoutBody(data, data.id),
        factionID = data.factionID,
        personal_ideology = data.personal_ideology,
        ideology_axes = data.ideology_axes,
        socialClass = data.socialClass,
        banned_office_empire_ids = data.banned_office_empire_ids,
        banned_office_kingdom_ids = data.banned_office_kingdom_ids,
        last_fiscal_corruption_crime_timestamp = data.last_fiscal_corruption_crime_timestamp
    };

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

    // 扩展数据里还记着天年锚定的人物编号。2026-12-02 起有族谱身份的人锚定记在族谱身份上(见 RealisticAgeSystem)，
    // 旧档记在这里的读档后搬过去；没有族谱身份的实体仍记在这里
    public static List<long> AnchoredIds()
    {
        var result = new List<long>();
        foreach (KeyValuePair<long, ActorExtraData> pair in ById)
            if (pair.Value != null && pair.Value.royal_anchor_age >= 0) result.Add(pair.Key);
        return result;
    }

    // 只剩编号、别的都是初始值的条目删掉(旧档为记天年锚定给没有实体的储君建的扩展数据，锚定搬走以后就空了)：留着的话，
    // 按"有没有扩展数据"判的地方(EmpireLawSystem.VirtualPeerage 不再读族谱快照的爵位、PersonView.OnOffice 不看官名)会当它有数据。
    // 跟新建的空条目序列化后比对，一样才删
    public static bool RemoveIfBlank(long id)
    {
        if (!ById.TryGetValue(id, out ActorExtraData data) || data == null) return false;
        try
        {
            var blank = new ActorExtraData { id = data.id, personal_identity = data.personal_identity };
            if (JsonConvert.SerializeObject(data) != JsonConvert.SerializeObject(blank)) return false;
        }
        catch
        {
            // 比对不了的留着
            return false;
        }
        return ById.TryRemove(id, out _);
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

    // 虚拟族人落成新实体(见 VirtualGenealogySystem.Realize)：旧编号下留着的官身接到新实体上，科名、宦官特质加回。
    // 纯净地图下的数据官员(2026-12-01 第 7 期：任官、入派、入阁都不落成，扩展数据是整份的)落成时官职、派系、学说、禁锢一起跟过去，
    // 官职表、派系名单与首领、内阁、宠臣、权臣、议会这些记着旧编号的地方改记新编号(见 Remap)
    public static void Inherit(long previousId, Actor actor)
    {
        if (actor?.data == null || previousId <= 0 || previousId == actor.data.id) return;
        long now = actor.data.id;
        bool serving = false;
        if (ById.TryRemove(previousId, out ActorExtraData kept) && kept != null)
        {
            ActorExtraData data = actor.GetOrCreate();
            // 在任：扩展数据记着在任、官职表上挂的还是旧编号
            OfficeObject office = kept.is_on_office && OfficeManager.Offices.TryGetValue(kept.OfficeId, out OfficeObject found) &&
                                  found != null && found.actor_id == previousId ? found : null;
            serving = office != null;
            if (kept.officeIdentity != null)
            {
                // 在任、在阁的官身整份接过去(任上的官职、阁员标记是私有字段)；别的只接跟人走的几项
                OfficeIdentity identity = serving || InCabinet(previousId) ? kept.officeIdentity : Kept(kept.officeIdentity);
                identity.actor_id = now;
                data.officeIdentity = identity;
            }
            if (serving)
            {
                data.OfficeId = office.OfficeID;
                data.is_on_office = true;
                office.actor_id = now;
            }
            if (!string.IsNullOrEmpty(kept.factionID)) data.factionID = kept.factionID;
            if (!string.IsNullOrEmpty(kept.personal_ideology))
            {
                data.personal_ideology = kept.personal_ideology;
                data.ideology_axes = kept.ideology_axes;
            }
            if (kept.last_fiscal_corruption_crime_timestamp > data.last_fiscal_corruption_crime_timestamp)
                data.last_fiscal_corruption_crime_timestamp = kept.last_fiscal_corruption_crime_timestamp;
            Merge(ref data.banned_office_empire_ids, kept.banned_office_empire_ids);
            Merge(ref data.banned_office_kingdom_ids, kept.banned_office_kingdom_ids);
            // 想要的法理(求而未得，见 TitleHolders.Wanted)跟人走：落成换号后宣称、诉求照旧认得
            Merge(ref data.want_acuired_title, kept.want_acuired_title);
        }
        Remap(previousId, actor);
        // 共主兼领的君位上只挂着编号(不在扩展数据的"在任"里)：一并改记(见 KingdomRulers.OnRekeyed)
        KingdomRulers.OnRekeyed(previousId, now);
        // 任上者换了编号：派系那边按帧缓存的没有实体的任上者作废(见 FactionPeople.VirtualHolders)
        if (serving) FactionPeople.InvalidateHolders();
        EmpireCraft.Scripts.Data.Person person = People.Get(previousId);
        if (person?.traits == null) return;
        foreach (string trait in person.traits)
        {
            if (string.IsNullOrEmpty(trait) || actor.hasTrait(trait)) continue;
            ActorTrait asset = AssetManager.traits?.get(trait);
            if (asset == null) continue;
            // 性格跟人走，落成时随机带上的相克的让开(见 TemperInheritance)
            if (TemperInheritance.IsTemper(trait)) actor.addTrait(trait, true);
            // 科名、宦官跟人走；任上的人带着"officer"(同实体任官)
            else if (asset.group_id == "EmpireExam" || trait == CliqueSystem.EunuchTrait || serving && trait == "officer")
                actor.addTrait(trait);
        }
    }

    private static void Merge(ref List<long> into, List<long> from)
    {
        if (from == null || from.Count == 0) return;
        into ??= new List<long>();
        foreach (long id in from)
            if (!into.Contains(id)) into.Add(id);
    }

    private static bool InCabinet(long id)
    {
        if (ModClass.EMPIRE_MANAGER == null) return false;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data?.CabinetMembers?.Contains(id) == true) return true;
        return false;
    }

    // 落成换了编号：记着旧编号的地方改记新编号——派系名单与首领(党代会选出的党魁)、各朝内阁、宠臣、权臣、议席、首相、元首任期、
    // 谋划的发起人与目标人(见 DecisionSystem.Remap)
    private static void Remap(long previousId, Actor actor)
    {
        long now = actor.data.id;
        EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Remap(previousId, now);
        // 公司攀亲记的靠山(见 CompanySystem.Protected)
        CompanySystem.RemapPatron(previousId, now);
        // 在任城主这一任记的编号(见 CityLeaders.NoteAccession)
        CityLeaders.RemapTenure(previousId, actor);
        FixedFaction faction = actor.GetFaction();
        if (faction?.Members != null)
        {
            int index = faction.Members.IndexOf(previousId);
            if (index >= 0)
            {
                if (faction.Members.Contains(now)) faction.Members.RemoveAt(index);
                else faction.Members[index] = now;
            }
            if (faction.Leader == previousId) faction.Leader = now;
            if (faction.ElectedLeaderId == previousId) faction.ElectedLeaderId = now;
        }
        if (ModClass.EMPIRE_MANAGER == null) return;
        SubTianxia.Rekeyed(previousId, now);
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            EmpireData data = empire?.data;
            if (data == null) continue;
            if (data.CabinetMembers != null)
            {
                int index = data.CabinetMembers.IndexOf(previousId);
                if (index >= 0)
                {
                    if (data.CabinetMembers.Contains(now)) data.CabinetMembers.RemoveAt(index);
                    else data.CabinetMembers[index] = now;
                }
            }
            if (data.favourite_id == previousId) data.favourite_id = now;
            EasternPalace.Rekeyed(data, previousId, now);
            if (data.powerful_minister_id == previousId) data.powerful_minister_id = now;
            EmpireCraft.Scripts.Data.ConstitutionalEconomyState state = data.constitutional_economy;
            if (state == null) continue;
            if (state.parliament_seats != null)
                foreach (EmpireCraft.Scripts.Data.ParliamentSeat seat in state.parliament_seats)
                    if (seat != null && seat.actor_id == previousId) seat.actor_id = now;
            if (state.prime_minister_id == previousId) state.prime_minister_id = now;
            if (state.head_terms != null && state.head_terms.TryGetValue(previousId, out int terms))
            {
                state.head_terms.Remove(previousId);
                state.head_terms[now] = (state.head_terms.TryGetValue(now, out int served) ? served : 0) + terms;
            }
        }
    }
}
