using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 死因的种类：名将名臣的落局、藩王谥法的"死于非命"、凶手的恩怨律法都按它分
public enum DeathKind
{
    // 寿终
    Natural,
    // 病故(原版的病、饿、溺、火等也算这一档，同以前名将名臣记"病逝")
    Illness,
    // 战死
    Battle,
    // 死于人手(遇刺、仇杀、宫闱之祸)
    Killed,
    // 伏诛(赐死、处决、革命处刑)
    Executed,
    // 销户(宗族离散、久无人出仕编入民籍：人还在人口里，族谱上到此为止)
    Dispersed,
    Other
}

// 人物身故的统一入口(2026-12-02 朝堂人物纯数据化 7.3，见 Docs/virtual-people-phase7-2026-12-01.md「7.3 人物身故统一」)：
// 地图上的人死(ActorPatch.Die)、族谱里的人寿终病故遇刺(VirtualGenealogySystem.Die)、处死(Kill)、销户(Disperse)都调 Settle，所有模式一样。
// 以"在世变身故"那一刻为准、只办一次：族谱里的人看族谱的身故记录(death_history_recorded，随族谱存档)；
// 没有族谱身份的实体只在 ActorPatch.Die 头一回进来时(还活着)调到这里。
//   · 一次的事：藩王谥号、生平死因、名将名臣按死因落局、储君身故入史、族谱记身故(享年、卒日)、
//     凶手生平与杀亲之仇与命案律法(伏诛是依律处死，不算命案)、分遗产；
//   · 收尾(按编号做，做几遍都一样，读档补扫也走这里)：挂名统领、卸任(官位出缺、记历任)、出阁、法定爵位重议、权臣宠臣置空、离派、
//     储位作废另立、他发起的谋划作罢、清扩展数据(没有实体的；实体的销毁时清，见 PersonExtras.OnRemoved)、候选索引失效。
// 实体专有的(护身、旗舰、征兵人口、族长、元老席位、君主继承与交头衔、封国国君谥、共主、战时兼并)留在 ActorPatch.Die。
// 并回人口(实体转成虚拟族人，原版也走 die)不是身故：Die 先认出来，只走"并回"一支(OnFolded)
public static class PersonDeath
{
    // 正在并回人口的实体(CityPopulationSystem.FoldIntoPopulation 调 actor.die 的那一段)
    private static readonly HashSet<long> FoldingIds = new();
    // 君主身故、ActorPatch.Die 里已排过储君的(单位编号)：原版随后调的 removeKing(KingdomPatch.KingLeft)不再排第二遍
    private static readonly HashSet<long> SuccessionPrepared = new();
    // 正在 ActorPatch.Die 里办身后事的实体：办的途中又被弄死一回(连锁的事件)的那一回整个跳过，外层办完照常死
    private static readonly HashSet<long> Dying = new();
    // 本局身故的人按什么落局(族谱身份 → 名将名臣的落局)：名将年评补落局时按它(见 FamousTalentSystem.Assess)
    private static readonly Dictionary<long, TalentFall> Falls = new();
    private const int MaxFalls = 8192;

    public static void ResetWorldState()
    {
        FoldingIds.Clear();
        SuccessionPrepared.Clear();
        Dying.Clear();
        Falls.Clear();
        Cached.Identities.Clear();
        Cached.Ids.Clear();
        _heldFrame = -1;
        _heldWorld = null;
    }

    #region 赐死

    private static long _condemned = -1L;

    // 正被赐死的人：元老、剧本人物的保命规矩不挡(见 TransmigrantSystem.Shield、ScenarioEventSystem.Shield)
    public static bool Condemned(Actor actor) => _condemned > 0 && actor?.data?.id == _condemned;

    // 赐死(人物档案)：谁都死得了，当场生效。返回死了没有
    public static bool OrderDeath(PersonView person)
    {
        if (!person.Alive) return false;
        PersonalClanIdentity self = person.Identity;
        Actor body = person.Body;
        _condemned = body?.data?.id ?? -1L;
        try
        {
            FactionPeople.Execute(person, LM.Get("death_cause_ordered"));
        }
        finally
        {
            _condemned = -1L;
        }
        return body != null ? body.data == null || body.isRekt() || !body.isAlive() : self?.is_alive == false;
    }

    #endregion

    #region 并回人口

    // 并回人口(CityPopulationSystem 调 actor.die 移除实体)前后：Die 认这个记号只走"并回"一支。返回记下的编号(EndFold 用)
    public static long BeginFold(Actor actor)
    {
        if (actor?.data == null) return -1L;
        long id = actor.data.id;
        FoldingIds.Add(id);
        return id;
    }

    public static void EndFold(long id)
    {
        if (id > 0) FoldingIds.Remove(id);
    }

    public static bool IsFolding(Actor actor) => FoldingIds.Count > 0 && actor?.data != null && FoldingIds.Contains(actor.data.id);

    // 并回人口(不是身故)：名册改按族谱身份认，统领实体卸下(下回另挑，不记阵亡、不挫组织度)。
    // 不出阁、不离派、不交储君、不记死亡：扩展数据照 PersonExtras.OnRemoved 的规矩留官身(纯净地图下在朝的整份留着)。
    // 非君主身上的头衔照旧放掉(扩展数据并回时不带头衔，不放的话头衔的主人还指着销毁了的实体)；君主的交原版 removeKing
    public static void OnFolded(Actor actor)
    {
        if (actor?.data == null) return;
        Guard("并回·名册", actor.getName(), () => FamousTalentSystem.OnFolded(actor));
        Guard("并回·统领", actor.getName(), () => CorpsSystem.OnFolded(actor));
        // 君主的头衔不放：原版 king 交原版 removeKing；纯数据君主的实体并回后还是君主，头衔照旧是他的，只放开实体(见 KingdomRulers.ParkTitles)
        Guard("并回·头衔", actor.getName(), () =>
        {
            if (!KingdomRulers.ParkTitles(actor)) ReleaseTitles(actor);
        });
    }

    private static void ReleaseTitles(Actor actor)
    {
        List<long> owned = actor.GetOwnedTitle();
        if (owned == null || owned.Count == 0 || ModClass.KINGDOM_TITLE_MANAGER == null) return;
        foreach (long titleId in owned.ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
            // 头衔记着的主人是他才放(别人名下的不动)；放的时候顺手从他的名单上删掉
            if (title?.owner == actor) title.SetOwner(null);
            else owned.Remove(titleId);
        }
    }

    #endregion

    #region 地图上的人

    // ActorPatch.Die 办身后事的那一段：同一个实体办的途中又被弄死(连锁事件)时返回 false，那一回跳过
    public static bool EnterDying(Actor actor) => actor?.data != null && Dying.Add(actor.data.id);

    public static void LeaveDying(Actor actor)
    {
        if (actor?.data != null) Dying.Remove(actor.data.id);
    }

    // 君主身故：Die 里已按先君排过储君(只排人选、不落成)，原版随后的 removeKing 不再排一遍(见 KingdomPatch.KingLeft)
    public static void NoteSuccessionPrepared(Actor king)
    {
        if (king?.data != null) SuccessionPrepared.Add(king.data.id);
    }

    // 原版 die 里移走君主那一刻(KingdomPatch.KingLeft)取记号：只认已经死了的(原版先标死、再 removeKing)；
    // 人还活着(Die 的身后事半途抛异常、die 没走下去，记号留着；之后废立篡位又移走他)的撤掉记号、照常排储君
    public static bool TakeSuccessionPrepared(Actor king)
    {
        if (king?.data == null || SuccessionPrepared.Count == 0 || !SuccessionPrepared.Remove(king.data.id)) return false;
        return !king.isAlive();
    }

    // Die 的身后事半途抛异常(die 没走下去，君主还活着)：撤掉记号
    public static void DropSuccessionPrepared(Actor king)
    {
        if (king?.data != null && SuccessionPrepared.Count > 0) SuccessionPrepared.Remove(king.data.id);
    }

    // 地图上的人身故(ActorPatch.Die，并回人口已先分出去)：死因、凶手先看登记的(BiographySystem.Kill / NoteDeath)，
    // 没登记的按原版死因与最后的攻击者。没有族谱身份的人不写生平(只取凶手与死因种类)
    public static void OnActorDied(Actor actor, AttackType type)
    {
        if (actor?.data == null || ModClass.IS_CLEAR) return;
        bool withText = actor.GetPersonalIdentity() != null;
        string text = BiographySystem.DeathCause(actor, type, withText, out PersonView killer, out DeathKind kind, out bool executed);
        Settle(PersonView.Of(actor), kind, text, killer, executed);
    }

    #endregion

    #region 身故

    // 人物身故的统一入口。text：写进生平的一句(已带享年；为空不写)；killer：下手的人(没有为 default)；executed：伏诛
    public static void Settle(PersonView dead, DeathKind kind, string text, PersonView killer = default, bool executed = false)
    {
        if (World.world == null || ModClass.IS_CLEAR || !dead.Exists) return;
        Actor body = dead.Body;
        PersonalClanIdentity identity = dead.Identity ?? body?.GetPersonalIdentity();
        long id = dead.Id;
        string name = dead.Name;
        int age = Math.Max(0, dead.Age);
        if (executed) kind = DeathKind.Executed;
        // 君位：没有实体的君主(君主改纯数据的国，国官职的任上者)在世变身故的这一刻走君主的身故入口——前半在这里(人还在位：
        // 记先君、排储君人选)，后半在收尾之后(离位、君位出缺、记空位，王位检查随后照常即位)。
        // 地图上的君主由 ActorPatch.Die 调同一个入口(它还要在中间交头衔)，这里不重复
        KingdomRulers.Demise reign = null;
        if (body == null && dead.Alive) Guard("君位", name, () => reign = KingdomRulers.Dying(dead));
        // 城主：没有实体的城主(纯净地图，城官职的任上者)做城主的城，收尾卸任前先记下，留给末尾的战时兼并
        // (城七成被占时城主身故即失城，同地图上的城主，见 ActorPatch.DieOnce)
        City ledCity = body == null && dead.Alive ? CityLeaders.CityOf(dead) : null;
        // 只办一次：族谱里的人看族谱的身故记录(随族谱存档)；没有族谱身份的实体只在 Die 头一回进来时调到这里
        if (identity == null || !identity.death_history_recorded) Once(dead, body, identity, id, name, age, kind, text, killer, executed);
        // 在世变身故(族谱)：享年、卒日。不看上面办没办——族谱标了身故记录却还记着在世的(数据对不上)也翻过来。
        // 地图上的人的实体随后由原版移除(移除时不再重记，见 ActorPatch.removeData)
        if (identity != null && identity.is_alive)
        {
            identity.recordedAge = age;
            identity.is_alive = false;
            identity.is_virtual = false;
            identity.deathday = Date.getDate(World.world.getCurWorldTime());
        }
        Cleanup(body, identity, id, name);
        // 没有实体的君主名下的头衔：本国的留在国里，别的交储君(按人，见 KingdomRulers.HandTitles)；次序同地图上的人(ActorPatch.Die)
        if (reign != null) Guard("君位·头衔", name, () => KingdomRulers.HandTitles(dead, reign));
        if (reign != null) Guard("君位出缺", name, () => KingdomRulers.Died(reign));
        if (ledCity != null) Guard("城主身故兼并", name, () => ledCity.TryResolveLeaderDeathAnnexation(name));
    }

    private static void Once(PersonView dead, Actor body, PersonalClanIdentity identity, long id, string name, int age, DeathKind kind,
        string text, PersonView killer, bool executed)
    {
        bool violent = kind is DeathKind.Battle or DeathKind.Killed or DeathKind.Executed;
        bool dispersed = kind == DeathKind.Dispersed;
        TalentFall fall = FallOf(kind);
        // 死前的身份(下面收尾要卸任出阁，先记下)：要人才记凶手；死者是不是本国之主(杀君记谋反)
        bool notable = false;
        Kingdom realm = null;
        bool ruler = false;
        Kingdom ruling = null;
        Guard("身份", name, () =>
        {
            notable = Notable(dead);
            realm = body != null ? body.kingdom : dead.Kingdom;
            // 本国之主、在位的国：按人认(原版 king 实体，或君主改纯数据的国里国官职的任上者，见 KingdomRulers)
            ruler = realm != null && (body != null
                ? EmpireLawSystem.RealmRuler(realm) == body || body.IsRulerPerson() && EmpireLawSystem.RealmRulerPerson(realm).Id == id
                : id > 0 && EmpireLawSystem.RealmRulerPerson(realm).Id == id);
            ruling = KingdomRulers.RealmOf(dead);
        });
        // 在朝为官的子女丁忧(见 QingyiSystem)；销户不是身故
        if (identity != null && !dispersed) Guard("丁忧", name, () => QingyiSystem.OnDeath(dead, identity));
        if (identity != null)
        {
            // 地图上的人：死前把官职、爵位、派系、享年记进族谱(销毁时不再重记，见 ActorPatch.beforeDispose)
            if (body != null) Snapshot(identity);
            // 不在位的藩王身后定谥(战死、遇刺、被诛算死于非命)；在位的帝王、封国国君另有谥法(见 FeudalPosthumousSystem)
            if (!dispersed && (ruling == null || !ruling.IsEmpire() && ruling.IsInEmpire()))
                Guard("藩王谥", name, () => PrinceLineage.OnPrinceDied(identity, violent));
            identity.death_history_recorded = true;
            if (!string.IsNullOrEmpty(text))
            {
                long killerActor = killer.Exists ? ActorIdOf(killer) : -1L, killerIdentity = killer.Identity?.id ?? -1L;
                if (notable && !violent && !dispersed) Guard("遗言", name, () => LifeEvents.LastWords(dead, age));
                Guard("生平", name, () => dead.Note(text, BiographySystem.DeathKey, killerActor, killerIdentity, major: true));
            }
            if (Falls.Count >= MaxFalls) Falls.Clear();
            Falls[identity.id] = fall;
        }
        if (!dispersed)
        {
            // 名将名臣按死因落局(候选清掉)
            Guard("名将名臣", name, () => FamousTalentSystem.OnDied(dead, fall, age));
            // 储君身故记入帝国史书
            Guard("储君入史", name, () => RoyalHouseSystem.OnHeirDied(identity?.id ?? -1L, id, name, age));
        }
        // 死于人手：要人死了(同实体的 BiographySystem.Notable：君主、在任、有封号头衔、名将、城主，没有实体的按人物视图判)，
        // 下手的人记一笔，死者的子与兄弟与他结下杀亲之仇，同朝相杀记一桩未发之罪(伏诛不记罪)
        if (violent && notable && killer.Exists && killer.Id != id)
            Guard("凶手", name, () => RecordKiller(identity, name, ActorIdOf(dead), realm, ruler, killer, executed));
        // 遗产(族谱钱包；实体身上的钱照原版)：销户的人钱包已归所在城的百姓(见 VirtualGenealogySystem.Disperse)
        if (identity != null && !dispersed) Guard("遗产", name, () => VirtualGenealogySystem.SettleStoredEstate(identity));
    }

    // 收尾(按编号；做几遍都一样)
    private static void Cleanup(Actor body, PersonalClanIdentity identity, long id, string name)
    {
        long identityId = identity?.id ?? -1L;
        bool holders = false;
        // 挂名统领身故同阵亡(组织度大挫，下个月补任)；统领实体照旧
        Guard("统领", name, () => CorpsSystem.OnPersonDied(body, identityId, name));
        // 卸任：官位出缺、记入历任(君主、城主之位要实体，交原版与继承)
        Guard("卸任", name, () => holders |= Vacate(body, id));
        // 出阁、法定爵位重议、权臣宠臣置空
        Guard("朝堂", name, () => Empire.OnPersonGone(id, identityId));
        // 离派
        Guard("离派", name, () => holders |= LeaveFaction(body, id));
        // 储位作废、另立
        Guard("储位", name, () => DropHeir(body, identity, id));
        // 他发起的谋划作罢
        if (id > 0) Guard("谋划", name, () => DecisionSystem.OnPersonGone(id));
        // 没有实体的人：扩展数据删掉。实体的销毁时删(销毁过程中还要按编号取，见 PersonExtras.OnRemoved)
        if (body == null)
        {
            if (id > 0) PersonExtras.Remove(id);
            if (identity != null && identity.actor_id > 0 && identity.actor_id != id) PersonExtras.Remove(identity.actor_id);
        }
        OfficeCandidateRoster.Invalidate();
        if (holders) FactionPeople.InvalidateHolders();
    }

    // 卸任：有实体的看实体的官职；没有实体的看扩展数据记的在任(官职上挂的还是他才动)
    private static bool Vacate(Actor body, long id)
    {
        if (id <= 0) return false;
        OfficeObject office;
        if (body != null)
        {
            office = body.GetOffice();
            if (office == null || office.actor_id != id || office.RequiresBody) return false;
        }
        else
        {
            ActorExtension.ActorExtraData data = PersonExtras.Get(id);
            if (data == null || !data.is_on_office || !OfficeManager.Offices.TryGetValue(data.OfficeId, out office) || office == null ||
                office.actor_id != id) return false;
        }
        // 记入历任；实体照旧加"officerLeave"、没有实体的清扩展数据里的在任(生平里不记离任：已身故)。
        // 不动配偶(后宫官职卸任会断配偶；人还没死透，原版 die 随后照常算丧偶)
        office.RemoveDeceased();
        return true;
    }

    // 离派：只把人从名单里剔掉(扩展数据里记的派系是生平快照，人没了跟着删)
    private static bool LeaveFaction(Actor body, long id)
    {
        if (body != null)
        {
            FixedFaction own = body.GetFaction();
            if (own == null) return false;
            own.RemoveMember(body);
            return true;
        }
        if (id <= 0 || string.IsNullOrEmpty(PersonExtras.Get(id)?.factionID)) return false;
        FixedFaction faction = FactionPeople.FactionOf(PersonView.Of(id, -1L));
        if (faction == null) return false;
        faction.RemoveMember(id);
        return true;
    }

    // 储君身故：储位作废(钦定的名分一并撤掉)，由继承检查另立。没有族谱身份的(官员入继)只看本国
    private static void DropHeir(Actor body, PersonalClanIdentity identity, long id)
    {
        if (World.world?.kingdoms == null) return;
        // 没有族谱身份的(官员入继、旧档只记了单位编号)：只看本国按单位编号记的
        if (identity == null)
        {
            Kingdom own = body?.kingdom;
            if (own?.data == null || own.isRekt() || id <= 0) return;
            var mine = own.GetOrCreate();
            if (mine.heir_identity <= 0 && mine.HeirID == id) Release(own);
            return;
        }
        // 族谱里的人：逐国核对(不用一帧的缓存——同一帧里刚排出的储君当帧就死，缓存里还没有他)
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            var data = kingdom.GetOrCreate();
            if (data.heir_identity == identity.id || data.heir_identity <= 0 && id > 0 && data.HeirID == id) Release(kingdom);
            if ((data.designated_heir_identity > 0 || data.designated_heir_id >= 0) && kingdom.IsDesignatedHeir(identity))
                kingdom.ClearDesignatedHeir();
        }

        static void Release(Kingdom kingdom)
        {
            kingdom.RemoveHeir();
            kingdom.StartToChooseHeir();
        }
    }

    // 同 ActorPatch.beforeDispose：生平里的官职、爵位记不全不碍事(没有国的人取国名会抛异常)
    private static void Snapshot(PersonalClanIdentity identity)
    {
        try
        {
            identity.recordAllInfo();
        }
        catch (Exception)
        {
            // 记不全不碍事，享年另记
        }
    }

    // 要人：在位的君主、城主、在任官员、有封地、名将名臣(地图上的照 BiographySystem.Notable)
    private static bool Notable(PersonView person)
    {
        if (person.Body != null) return BiographySystem.Notable(person.Body);
        return person.Alive && (person.InOffice || FamousTalentSystem.IsFamous(person) || FactionPeople.HasFief(person));
    }

    // 死于人手(同以前实体的 BiographySystem.RecordKiller，按人)：下手的人生平记一笔；死者在世的子与兄弟与他结下杀亲之仇；
    // 同朝、两边又不在交战的记一桩未发之罪(杀君记谋反，别的记杀人，见 EmpireLawSystem.OnNotableKilled)——伏诛是依律处死，不记
    private static void RecordKiller(PersonalClanIdentity victim, string victimName, long victimId, Kingdom realm, bool ruler,
        PersonView killer, bool executed)
    {
        if (killer.Identity == null) return;
        killer.Note(string.Format(LM.Get("death_killer_record"), victimName), relatedActorId: victimId,
            relatedIdentityId: victim?.id ?? -1L, major: true);
        if (victim != null) PersonalTieSystem.OnKinKilled(victim, victimName, killer.Identity, killer.Name, ActorIdOf(killer));
        if (!executed) EmpireLawSystem.OnNotableKilled(killer, realm, ruler, victimName);
    }

    // 记在生平上的人物编号(related_actor_id)：地图上的取实体编号；没有实体的取族谱记着的单位编号(同以前 Kill 的写法，
    // 血债宗室按它回查族谱，见 EmpireLawSystem.RoyalBloodDebt)，没有再取人物表的编号
    private static long ActorIdOf(PersonView person) =>
        person.Body?.data != null ? person.Body.data.id
        : person.Identity != null && person.Identity.actor_id > 0 ? person.Identity.actor_id : person.Id;

    #endregion

    #region 在任上

    // 族谱里这个人眼下还在任上(族谱整理销户时不动他，见 VirtualGenealogySystem.CheckClanHead)：挂名统领、在世的名将名臣、
    // 在任官员(纯净地图下的数据官员；PersonRecruit 招来的多是自成一户，以前沉寂满年整户销掉)、派系成员、阁员、
    // 剧本里还有戏的人，以及各国、各朝记着的人——储君(含钦定)、质子、权臣(不在任的太后、外戚也算)、宠臣、恩赏爵位的持爵人(并回的废帝安乐公)。
    // 各国各朝记着的人按一帧一收的名单查；真要销户的那一刻先 RefreshHeld 重收一遍(同一帧里刚记上的名单里还没有)
    public static bool Serving(PersonalClanIdentity person)
    {
        if (person == null) return false;
        if (CorpsSystem.IsNamedGeneral(person.id)) return true;
        long id = person.actor_id;
        if (id > 0 && FamousTalentSystem.OfActorId(id)?.alive == true) return true;
        ActorExtension.ActorExtraData data = id > 0 ? PersonExtras.Get(id) : null;
        if (data != null)
        {
            if (data.is_on_office && OfficeManager.Offices.TryGetValue(data.OfficeId, out OfficeObject office) && office != null &&
                office.actor_id == id) return true;
            if (!string.IsNullOrEmpty(data.factionID) || data.officeIdentity?.IsCabinet() == true) return true;
        }
        if (WorldMap.ScenarioEventSystem.IsReserved(PersonView.Of(person))) return true;
        Held held = Holds();
        return held.Identities.Contains(person.id) || id > 0 && held.Ids.Contains(id);
    }

    // 各国各朝记着的人当场重收一遍(销户前调，免得漏了同一帧里刚记上的储君、权臣……)
    public static void RefreshHeld()
    {
        _heldFrame = FrameStamp.Current;
        _heldWorld = World.world;
        Collect(Cached.Identities, Cached.Ids);
    }

    // 各国、各朝记着的人：族谱身份与人物编号两张表(储君、钦定储君、质子、权臣、宠臣、恩赏爵位持爵人)
    private sealed class Held
    {
        public readonly HashSet<long> Identities = new();
        public readonly HashSet<long> Ids = new();
    }

    private static readonly Held Cached = new();
    private static int _heldFrame = -1;
    private static object _heldWorld;

    // 一帧至多收一遍(族谱整理一帧查好些宗族)
    private static Held Holds()
    {
        if (_heldFrame == FrameStamp.Current && ReferenceEquals(_heldWorld, World.world)) return Cached;
        _heldFrame = FrameStamp.Current;
        _heldWorld = World.world;
        Collect(Cached.Identities, Cached.Ids);
        return Cached;
    }

    private static void Collect(HashSet<long> identities, HashSet<long> ids)
    {
        identities.Clear();
        ids.Clear();
        if (World.world?.kingdoms != null)
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                if (kingdom?.data == null || kingdom.isRekt()) continue;
                var data = kingdom.GetOrCreate();
                Add(identities, data.heir_identity);
                Add(identities, data.designated_heir_identity);
                Add(identities, data.hostage_identity);
                Add(ids, data.HeirID);
                Add(ids, data.designated_heir_id);
                Add(ids, data.hostage_actor_id);
                // 纯净地图(7.6 收尾以后这些人不再靠 PersonRef.Keeps 留实体，宗族里常常一个实体都没有)：在位君主与储君的配偶、妃嫔、
                // 生父母，先君遗孀(太后)。从人口里落成的后妃多自立一户，不收进来就会"沉寂销户"、在世按身故结案
                if (!PureMapMode.Enabled) continue;
                PersonalClanIdentity ruler = kingdom.RulerPerson().Identity;
                AddHousehold(identities, ruler);
                AddHousehold(identities, data.heir_identity > 0 ? SpecificClanManager.getPerson(data.heir_identity) : null);
                PersonalClanIdentity late = data.last_ruler_identity_id > 0 ? SpecificClanManager.getPerson(data.last_ruler_identity_id) : null;
                if (late != null && !ReferenceEquals(late, ruler)) Add(identities, late.lover.identity);
            }
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            EmpireData state = empire?.data;
            if (state == null || empire.IsArchived()) continue;
            Add(ids, state.powerful_minister_id);
            Add(identities, state.powerful_minister_identity_id);
            Add(ids, state.favourite_id);
            if (state.east_palace?.staff != null)
                foreach (long holder in state.east_palace.staff.Values) Add(ids, holder);
            if (state.honorary_peerage_holders != null)
                foreach (long holder in state.honorary_peerage_holders.Values) Add(ids, holder);
            if (state.honorary_peerage_holder_identities != null)
                foreach (long holder in state.honorary_peerage_holder_identities.Values) Add(identities, holder);
        }

        static void Add(HashSet<long> set, long value)
        {
            if (value > 0) set.Add(value);
        }

        // 这个人的配偶、妃嫔、生父母
        static void AddHousehold(HashSet<long> set, PersonalClanIdentity person)
        {
            if (person == null) return;
            Add(set, person.lover.identity);
            Add(set, person.father);
            Add(set, person.mother);
            if (person.concubines != null)
                foreach (var concubine in person.concubines) Add(set, concubine.Item2);
        }
    }

    #endregion

    #region 落局

    public static TalentFall FallOf(DeathKind kind) => kind switch
    {
        DeathKind.Natural => TalentFall.Age,
        DeathKind.Illness => TalentFall.Illness,
        DeathKind.Battle => TalentFall.Battle,
        DeathKind.Executed => TalentFall.Executed,
        _ => TalentFall.Other
    };

    // 本局记下的落局(名将年评补落局用)；没记的(旧档里早已故去的)为"亡故"
    public static TalentFall FallOf(PersonalClanIdentity identity) =>
        identity != null && Falls.TryGetValue(identity.id, out TalentFall fall) ? fall : TalentFall.Other;

    #endregion

    #region 读档补扫

    // 读档后补扫一遍(DataManager 读完官职、帝国、族谱之后)：族谱已故、实体也不在了，却还挂在官位、派系、内阁、
    // 法定爵位、权臣宠臣上的人(旧版族谱身故不收尾留下的)，补办收尾。生平、凶手这些一次的事不补；
    // 挂名统领每秒自己核对(见 CorpsSystem.EnsureNamed)，存档里的谋划接回时发起人已故的作罢(见 DecisionSystem.Restore)，储位由继承检查作废
    public static void SweepAfterLoad()
    {
        if (World.world?.units == null) return;
        var memo = new Dictionary<long, bool>();
        bool Gone(long id)
        {
            if (id <= 0) return false;
            if (memo.TryGetValue(id, out bool known)) return known;
            Actor body = World.world.units.get(id);
            bool gone = body?.data == null || body.isRekt() || !body.isAlive()
                ? !PersonView.Of(id, -1L).Alive
                : false;
            memo[id] = gone;
            return gone;
        }
        int offices = 0, members = 0, courts = 0;
        foreach (OfficeObject office in OfficeManager.Offices.Values.ToList())
        {
            if (office == null || office.actor_id <= 0 || office.RequiresBody || !Gone(office.actor_id)) continue;
            try
            {
                // 纯数据君主已故没收尾的：走离位入口(记先君、排储君、记空位，见 KingdomRulers.Vacate)
                if (office.ThroneRealm is Kingdom vacated && KingdomRulers.DataMode(vacated)) KingdomRulers.Vacate(vacated);
                else office.RemoveActor();
                offices++;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][身故补扫] 官职 {office.OfficeID} 出缺失败: {exception.Message}");
            }
        }
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
            {
                EmpireData data = empire?.data;
                if (data == null || empire.IsArchived()) continue;
                try
                {
                    var dead = new HashSet<long>();
                    foreach (long id in data.CabinetMembers ?? new List<long>())
                        if (Gone(id)) dead.Add(id);
                    foreach (long id in data.legal_peerage_holders?.Values ?? Enumerable.Empty<long>())
                        if (Gone(id)) dead.Add(id);
                    if (Gone(data.favourite_id)) dead.Add(data.favourite_id);
                    if (data.powerful_minister_id > 0 && !Alive(data.powerful_minister_id, data.powerful_minister_identity_id))
                        Empire.OnPersonGone(data.powerful_minister_id, data.powerful_minister_identity_id);
                    foreach (long id in dead) Empire.OnPersonGone(id, -1L);
                    courts += dead.Count;
                    Regime regime = empire.CoreKingdom?.GetRegime();
                    if (regime == null) continue;
                    foreach (FixedFaction faction in regime.GetPlayerFactions().ToList())
                    {
                        if (faction?.Members == null) continue;
                        foreach (long id in faction.Members.ToList())
                        {
                            if (!Gone(id)) continue;
                            faction.RemoveMember(id);
                            members++;
                        }
                        if (faction.Leader > 0 && Gone(faction.Leader)) faction.RemoveLeader();
                    }
                }
                catch (Exception exception)
                {
                    LogService.LogWarning($"[EmpireCraft][身故补扫] {empire.GetEmpireName()} 失败: {exception.Message}");
                }
            }
        OfficeCandidateRoster.Invalidate();
        FactionPeople.InvalidateHolders();
        if (offices + members + courts > 0)
            LogService.LogInfo($"[EmpireCraft][身故补扫] 已故未收尾：官位出缺 {offices}、离派 {members}、朝堂(阁员、爵位、宠臣) {courts}");
    }

    // 权臣这类按单位编号与族谱身份记着的人还在世(地图上活着，或族谱里在世)
    private static bool Alive(long actorId, long identityId)
    {
        Actor body = actorId > 0 ? World.world.units?.get(actorId) : null;
        if (body?.data != null && !body.isRekt() && body.isAlive()) return true;
        return PersonRef.Person(actorId, identityId)?.is_alive == true;
    }

    #endregion

    // 每样身后事各自兜底：一样出错只记日志，后面的照办(办到一半停下，人就成了"死了却还在任"的样子)
    private static void Guard(string what, string who, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][身故] {who} 的{what}出错: {exception.Message}");
        }
    }
}
