using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 人物表(2026-12-01，朝堂人物纯数据化第 1 期；方案见 Docs/virtual-people-phase1-2026-12-01.md)：
// 模组自己的"人"(Data/Person)，字段对齐独立仓库的 Person，另加外貌与族谱身份；族谱(PersonalClanIdentity)只管宗族亲属与生平。
//   · 编号用原版人物的编号池：地图上有实体的人，人物编号 = 实体编号；凭空造的人从原版编号池取号(NewId)，永不重号——
//     模组里记着"单位编号"的数据(官职、名将名臣、帝王纪、内阁……)以后不用改就能按编号找回人；
//   · 谁进表：地图上的朝堂人物(有族谱身份的、君主、城主、在任官员、名将名臣)按实体每几秒同步一轮；
//     族谱里没有实体的人(虚拟族人、故人)也建条目，外貌随父母(没有就按种族、编号散列)定下来，以后不变；
//     虚拟族人落成新实体时，条目挪到新实体的编号下，长相套到实体上(长相不变)；
//   · 死者：留有身份的(族谱里的人、做过君主的、任过官的、名将名臣)，只留名字外貌等；普通人死了就删；
//   · 本期只立表、存档、画头像(见 UI/Components/People/PersonAvatar)，各系统还照旧读原版人物对象；改读人物表是第 2~6 期。
public static class People
{
    private static readonly Dictionary<long, Person> ById = new();
    // 族谱身份 → 人物编号
    private static readonly Dictionary<long, long> ByIdentity = new();
    // 地图上有实体的人(运行时)：一轮同步下来没再见到的，就是实体没了(并回人口成虚拟族人，或死了)
    private static readonly HashSet<long> OnMap = new();

    public static int Count => ById.Count;
    public static IEnumerable<Person> All => ById.Values;

    public static Person Get(long id) => id > 0 && ById.TryGetValue(id, out Person person) ? person : null;

    public static Person OfIdentity(long identityId) =>
        identityId > 0 && ByIdentity.TryGetValue(identityId, out long id) ? Get(id) : null;

    public static Person Of(Actor actor) => actor?.data == null ? null : Get(actor.data.id);

    // 这个人此刻在地图上的实体(没有为空)
    public static Actor Body(Person person)
    {
        if (person == null || World.world?.units == null) return null;
        Actor actor = World.world.units.get(person.id);
        return actor?.data != null && !actor.isRekt() && actor.isAlive() ? actor : null;
    }

    #region 存读档

    public static void ResetWorldState()
    {
        ById.Clear();
        ByIdentity.Clear();
        OnMap.Clear();
        ActorRound.Clear();
        IdentityRound.Clear();
        Seen.Clear();
        _actorCursor = _identityCursor = 0;
        _actorRoundAt = _identityRoundAt = 0f;
        _maxId = 0;
        ClanFace.Clear();
        // 没有实体的候补官员索引随人物表换世界、读档一起清(读档后头一回取用时按人物表重扫)
        EmpireCraft.Scripts.HelperFunc.OfficeCandidateRoster.ResetData();
    }

    public static List<Person> Save()
    {
        var people = new List<Person>(ById.Values);
        foreach (Person person in people) person.by_kin = SaveArchive.Compact && SameAsKin(person);
        return people;
    }

    private static bool SameAsKin(Person person)
    {
        PersonalClanIdentity kin = person.identity > 0 ? SpecificClanManager.getPerson(person.identity) : null;
        return kin != null && person.clan > 0 && person.clan == kin.specific_clan_id && person.sex == kin.sex && person.name == kin.name &&
               person.given == kin.given_name && person.species == kin.species &&
               // 族谱上确实有他(随族谱一起存出去)，不是只剩索引里的一条
               ReferenceEquals(kin._specificClan?.GetPerson(kin.id), kin);
    }

    // 族谱要先读好
    private static void FillFromKin(Person person)
    {
        if (!person.by_kin) return;
        person.by_kin = false;
        PersonalClanIdentity kin = SpecificClanManager.getPerson(person.identity);
        if (kin == null) return;
        person.name = kin.name ?? "";
        person.given = kin.given_name ?? "";
        person.sex = kin.sex;
        person.species = kin.species;
        person.clan = kin.specific_clan_id;
    }

    public static void Load(List<Person> people)
    {
        ResetWorldState();
        if (people == null) return;
        foreach (Person person in people)
        {
            if (person == null || person.id <= 0 || ById.ContainsKey(person.id)) continue;
            FillFromKin(person);
            // 存档里种子等于编号的不写：读回来补上，以后改了编号脸也不变
            if (person.seed <= 0) person.seed = person.id;
            Put(person);
        }
        LogService.LogInfo($"[EmpireCraft][人物表] 读入 {ById.Count} 人");
    }

    private static void Put(Person person)
    {
        ById[person.id] = person;
        if (person.identity > 0) ByIdentity[person.identity] = person.id;
        if (person.id > _maxId) _maxId = person.id;
    }

    private static void Remove(Person person)
    {
        ById.Remove(person.id);
        OnMap.Remove(person.id);
        if (person.identity > 0 && ByIdentity.TryGetValue(person.identity, out long id) && id == person.id)
            ByIdentity.Remove(person.identity);
    }

    private static long _maxId;

    // 表里最大的人物编号(交给独立核心时，核心发新人物编号要从它往后，见 CoreSaveExport)
    public static long MaxId => _maxId;

    // 新编号：原版人物的编号池(游戏里是 MapStats.getNextId，独立核心的替身层接到人物管理器的编号上)；
    // 给出的号被占了就再要一个(编号池也跟着往前走)，编号池取不到才接着表里最大的往后数
    public static long NewId()
    {
        long id = -1L;
        for (int guard = 0; guard < 64; guard++)
        {
            try { id = World.world?.map_stats?.getNextId("unit") ?? -1L; }
            catch { id = -1L; }
            if (id <= 0) break;
            if (!ById.ContainsKey(id) && World.world?.units?.get(id) == null) break;
        }
        for (int guard = 0; guard < 64 && (id <= 0 || ById.ContainsKey(id) || World.world?.units?.get(id) != null); guard++)
            id = Math.Max(id + 1, _maxId + 1);
        if (id > _maxId) _maxId = id;
        return id;
    }

    #endregion

    #region 同步

    // 地图上的人：每轮至少隔几秒(真实时间)，每帧至多几个；族谱：每轮至少隔几秒，每帧至多几个
    private const float ActorSeconds = 3f, IdentitySeconds = 20f;
    private const int ActorsPerFrame = 300, IdentitiesPerFrame = 600;
    private static readonly List<Actor> ActorRound = new();
    private static readonly List<PersonalClanIdentity> IdentityRound = new();
    private static readonly HashSet<long> Seen = new();
    private static readonly List<long> Missing = new();
    private static int _actorCursor, _identityCursor;
    private static float _actorRoundAt, _identityRoundAt, _warnAt;

    // 每帧(ModClass.Update)：读档、开局完了才走；暂停时也走(只是对账，不动世界)
    public static void Tick()
    {
        MapBox world = World.world;
        if (world?.units == null || !Config.game_loaded || SmoothLoader.isLoading()) return;
        using var timing = FrameProfiler.Measure("后台·人物表");
        try
        {
            StepActors(world);
            StepIdentities(world);
        }
        catch (Exception exception)
        {
            if (Time.unscaledTime < _warnAt) return;
            _warnAt = Time.unscaledTime + 30f;
            LogService.LogWarning($"[EmpireCraft][人物表] 同步出错: {exception}");
        }
    }

    private static void StepActors(MapBox world)
    {
        float clock = Time.unscaledTime;
        if (_actorCursor >= ActorRound.Count)
        {
            if (ActorRound.Count > 0) FinishActorRound(world);
            if (clock < _actorRoundAt && _actorRoundAt - clock <= ActorSeconds) return;
            _actorRoundAt = clock + ActorSeconds;
            ActorRound.Clear();
            ActorRound.AddRange(world.units.getSimpleList());
            Seen.Clear();
            _actorCursor = 0;
            if (ActorRound.Count == 0) return;
        }
        for (int done = 0; done < ActorsPerFrame && _actorCursor < ActorRound.Count; done++)
        {
            Actor actor = ActorRound[_actorCursor++];
            if (!Follows(actor)) continue;
            Sync(actor);
            Seen.Add(actor.data.id);
        }
    }

    // 一轮同步完：上轮在地图上、这轮没再见到的人，实体没了
    private static void FinishActorRound(MapBox world)
    {
        Missing.Clear();
        foreach (long id in OnMap)
            if (!Seen.Contains(id)) Missing.Add(id);
        foreach (long id in Missing)
        {
            Actor actor = world.units.get(id);
            bool alive = actor?.data != null && !actor.isRekt() && actor.isAlive();
            if (alive && Follows(actor)) continue;
            OnMap.Remove(id);
            Person person = Get(id);
            if (person == null) continue;
            // 人还在、只是不再是朝堂人物(卸了官、没有族谱身份，也没做过君主、官)：删掉——不当成死了
            if (alive)
            {
                Remove(person);
                continue;
            }
            Vanished(person, world.getCurWorldTime());
        }
        ActorRound.Clear();
        _actorCursor = 0;
    }

    // 要同步的：朝堂人物，连同表里做过君主、任过官、名将名臣的(离了朝堂也接着看，死了才记卒年)
    private static bool Follows(Actor actor) =>
        Tracked(actor) || Get(actor.data.id) is Person person && (person.ruled || person.served) && actor.isAlive() &&
        !actor.isRekt();

    // 朝堂人物：有族谱身份的、君主、城主、在任官员、名将名臣(纯净地图下地图上剩下的基本都是)
    private static bool Tracked(Actor actor) =>
        actor?.data != null && actor.asset != null && actor.asset.civ && !actor.asset.is_boat && !actor.isRekt() &&
        actor.isAlive() && !AncientWarfareCompatibility.OwnsObject(actor) &&
        (actor.GetPersonalIdentity() != null || actor.isKing() || actor.isCityLeader() || actor.IsOnOffice() ||
         FamousTalentSystem.IsFamous(actor));

    // 按实体同步一个人；族谱里这个人以前记在别的编号下(虚拟族人这回落成了新实体)的，条目挪到实体编号，长相套到实体上
    private static void Sync(Actor actor)
    {
        long id = actor.data.id;
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        Person person = Get(id);
        long identityId = identity?.id ?? -1L;
        if (person != null && person.identity > 0 && person.identity != identityId)
        {
            if (!OnMap.Contains(id))
            {
                // 撞号：这个编号上记着的是另一个不在地图上的人(虚拟族人、故人)——把他挪到新号上，不拿实体的覆盖他
                ById.Remove(id);
                person.id = NewId();
                Put(person);
                person = null;
            }
            else if (ByIdentity.TryGetValue(person.identity, out long mapped) && mapped == id)
                // 同一个实体换了族谱身份(或没了)：旧身份不再指着这个人
                ByIdentity.Remove(person.identity);
        }
        if (identity != null && ByIdentity.TryGetValue(identity.id, out long previous) && previous != id)
        {
            Person prior = Get(previous);
            if (prior != null && Body(prior) == null)
            {
                ById.Remove(previous);
                OnMap.Remove(previous);
                if (person == null)
                {
                    Wear(actor, prior);
                    prior.id = id;
                    prior.death = -1d;
                    person = prior;
                }
            }
        }
        person ??= new Person { id = id, seed = id };
        Fill(person, actor, identity);
        Put(person);
        OnMap.Add(id);
        if (person.clan > 0) ClanFace[person.clan] = id;
    }

    // 虚拟族人刚落成新实体(VirtualGenealogySystem.Realize 当场调)：人物表条目立刻挪到新实体的编号下、长相套上，不等按实体同步那一轮。
    // 以前只有 Sync 挪：落成后同一帧又并回人口的(复核不过、事没办成，见 PersonRef.Take/Release)实体轮不到同步，条目一直留在旧编号，
    // 而族谱 actor_id、扩展数据、官职表都已改记新编号——PersonView.Id 取条目编号，按人查在任、城主都查不到，一个人能再挂一个官位。
    // 只换号，不照实体重填(那是 Sync 的事；纯数据时记在条目上的特质，当场并回的照旧留着)
    public static void Rekey(PersonalClanIdentity identity, Actor actor)
    {
        if (identity == null || identity.id <= 0 || actor?.data == null) return;
        long id = actor.data.id;
        Person prior = OfIdentity(identity.id);
        if (prior == null || prior.id == id || Body(prior) != null) return;
        Person squatter = Get(id);
        if (squatter != null)
        {
            // 撞号：新实体的编号上记着别的不在地图上的人，把他挪到新号上(同 Sync)；记着的是地图上的人就留给同步去理
            if (OnMap.Contains(id)) return;
            ById.Remove(id);
            squatter.id = NewId();
            Put(squatter);
        }
        ById.Remove(prior.id);
        OnMap.Remove(prior.id);
        Wear(actor, prior);
        prior.id = id;
        prior.death = -1d;
        Put(prior);
    }

    // 旧档里已经分叉的(上面那个口子留下的：族谱 actor_id 与扩展数据在新编号，人物表条目还在旧编号)：族谱对账时挪回来。
    // 只在对得死的时候挪——在世的虚拟族人、族谱编号上有扩展数据而条目编号上没有、族谱编号上没有别的条目也没有实体
    private static void Realign(Person person, PersonalClanIdentity identity)
    {
        long want = identity.actor_id;
        if (!identity.is_alive || !identity.is_virtual || want <= 0 || want == person.id) return;
        if (ById.ContainsKey(want) || World.world?.units?.get(want) != null) return;
        if (PersonExtras.Get(want) == null || PersonExtras.Get(person.id) != null) return;
        ById.Remove(person.id);
        person.id = want;
        Put(person);
    }

    // 宗族 → 族里一个在地图上的人(按实体同步时记下)：没有父母可随的族人随他的长相
    private static readonly Dictionary<long, long> ClanFace = new();

    private static void Fill(Person person, Actor actor, PersonalClanIdentity identity)
    {
        ActorData data = actor.data;
        double now = World.world.getCurWorldTime();
        person.name = actor.getName() ?? person.name ?? "";
        if (!string.IsNullOrEmpty(identity?.given_name)) person.given = identity.given_name;
        person.sex = data.sex;
        // 生年按显示的岁数倒推(模组的真实年龄、开局给的岁数都在 getAge 里)；岁数整数跳动，差一年以上才改
        double birth = now - actor.getAge() * 60d;
        if (person.birth < 0d || Math.Abs(person.birth - birth) > 60d) person.birth = birth;
        person.death = -1d;
        person.identity = identity?.id ?? -1L;
        person.clan = identity?.specific_clan_id ?? -1L;
        person.father = Relative(identity?.father ?? -1L, data.parent_id_1);
        person.mother = Relative(identity?.mother ?? -1L, data.parent_id_2);
        person.spouse = Relative(identity?.lover.identity ?? -1L, data.lover);
        person.city = actor.city?.id ?? data.cityID;
        Kingdom kingdom = actor.kingdom;
        person.kingdom = kingdom != null && !kingdom.wild ? kingdom.id : -1L;
        // 做过君主(原版 king，或君主改纯数据的国里国官职任上者的实体，见 KingdomRulers)
        if (actor.IsRulerPerson()) person.ruled = true;
        if (actor.IsOnOffice()) person.served = true;
        person.renown = data.renown;
        person.money = data.money;
        person.loot = data.loot;
        if (actor.stats != null)
        {
            person.stewardship = (int)actor.stats["stewardship"];
            person.warfare = (int)actor.stats["warfare"];
            person.intelligence = (int)actor.stats["intelligence"];
            person.diplomacy = (int)actor.stats["diplomacy"];
        }
        person.traits ??= new List<string>();
        person.traits.Clear();
        // 没走构造的实体(特质集还是空引用)不读特质，以前在这里整条同步报错
        IReadOnlyCollection<ActorTrait> traits = actor.getTraits();
        if (traits != null)
            foreach (ActorTrait trait in traits)
                if (trait?.id != null) person.traits.Add(trait.id);
        person.religion = data.religion;
        person.culture = data.culture;
        person.subspecies = actor.subspecies?.id ?? data.subspecies;
        person.language = actor.language?.id ?? data.language;
        person.species = actor.asset.id;
        person.skin = actor.subspecies?.mutation_skin_asset?.id;
        person.head = data.head;
        person.phenotype = data.phenotype_index;
        person.shade = data.phenotype_shade;
        person.dressed = true;
        person.bodied = true;
        if (person.kingdom > 0 && kingdom?.getColor()?.id is string color) person.color = color;
    }

    // 亲属的人物编号：族谱身份对得上人物表的优先，其次原版记下的单位编号
    private static long Relative(long identityId, long actorId)
    {
        Person person = OfIdentity(identityId);
        if (person != null) return person.id;
        return actorId > 0 ? actorId : -1L;
    }

    // 落成的新实体套上人物表里记的长相(同一种族才套)，连同记下的亚种、语言：落成的实体随所在城生成，
    // 不设回去的话 Fill 会拿所在城的覆盖记下的(忠诚亚种项、城语言随城主都看人物表)
    private static void Wear(Actor actor, Person person)
    {
        if (actor?.data == null || person == null || actor.asset?.id != person.species) return;
        if (person.head >= 0) actor.data.head = person.head;
        actor.data.phenotype_index = person.phenotype;
        actor.data.phenotype_shade = person.shade;
        actor.dirty_sprite_head = true;
        Subspecies subspecies = person.subspecies > 0 ? World.world?.subspecies?.get(person.subspecies) : null;
        if (subspecies?.data != null && !subspecies.isRekt() && subspecies.data.species_id == actor.asset.id &&
            actor.subspecies != subspecies)
#if EC_SERVER
            actor.subspecies = subspecies;
#else
            actor.setSubspecies(subspecies);
#endif
        Language language = person.language > 0 ? World.world?.languages?.get(person.language) : null;
        if (language?.data != null && !language.isRekt() && actor.language != language) actor.joinLanguage(language);
    }

    // 实体没了：族谱里还在世的是并回人口成了虚拟族人，人照旧在；否则死了——有身份的留着，普通人删掉
    private static void Vanished(Person person, double now)
    {
        PersonalClanIdentity identity = person.identity > 0 ? SpecificClanManager.getPerson(person.identity) : null;
        if (identity != null && identity.is_alive) return;
        if (person.death < 0d) person.death = now;
        if (!Keeps(person, identity)) Remove(person);
    }

    // 有身份的死者：族谱里的人、做过君主的、任过官的、名将名臣
    private static bool Keeps(Person person, PersonalClanIdentity identity) =>
        identity != null || person.ruled || person.served || FamousTalentSystem.OfActorId(person.id) != null;

    // 族谱里没有实体的人(虚拟族人、故人)：建条目、对上生死与所在；外貌随父母
    private static void StepIdentities(MapBox world)
    {
        float clock = Time.unscaledTime;
        if (_identityCursor >= IdentityRound.Count)
        {
            if (IdentityRound.Count > 0) FinishIdentityRound();
            if (clock < _identityRoundAt && _identityRoundAt - clock <= IdentitySeconds) return;
            _identityRoundAt = clock + IdentitySeconds;
            IdentityRound.Clear();
            IdentityRound.AddRange(SpecificClanManager._globalPersonLookup.Values);
            _identityCursor = 0;
            CollectReigned();
            if (IdentityRound.Count == 0) return;
        }
        double now = world.getCurWorldTime();
        for (int done = 0; done < IdentitiesPerFrame && _identityCursor < IdentityRound.Count; done++)
        {
            PersonalClanIdentity identity = IdentityRound[_identityCursor++];
            if (identity == null || identity.id <= 0) continue;
            Person person = OfIdentity(identity.id);
            if (person != null && OnMap.Contains(person.id)) continue;
            if (person == null)
            {
                // 地图上有实体的交给按实体同步
                Actor body = identity.actor_id > 0 ? world.units.get(identity.actor_id) : null;
                if (body?.data != null && !body.isRekt() && body.isAlive()) continue;
                person = Create(identity, now);
                if (person == null) continue;
            }
            else Realign(person, identity);
            Refresh(person, identity, now);
        }
    }

    // 凭空入谱的人当场建条目(不等下一轮族谱对账，见 PersonRecruit)：要马上给他记特质、名望的地方用(如阉党首领的"宦官"特质，
    // 见 CliqueSystem)。已有条目的直接返回；地图上有实体的交给按实体同步(返回空)
    public static Person Track(PersonalClanIdentity identity)
    {
        MapBox world = World.world;
        if (identity == null || identity.id <= 0 || world?.units == null) return null;
        Person person = OfIdentity(identity.id);
        if (person != null) return person;
        Actor body = identity.actor_id > 0 ? world.units.get(identity.actor_id) : null;
        if (body?.data != null && !body.isRekt() && body.isAlive()) return null;
        double now = world.getCurWorldTime();
        person = Create(identity, now);
        if (person != null) Refresh(person, identity, now);
        return person;
    }

    // 一轮族谱对完：族谱瘦身(见 VirtualGenealogySystem)删掉的人，条目跟着删——做过君主、任过官、名将名臣的留着
    private static readonly List<Person> Pruned = new();

    private static void FinishIdentityRound()
    {
        IdentityRound.Clear();
        _identityCursor = 0;
        Pruned.Clear();
        foreach (Person person in ById.Values)
            if (person.identity > 0 && !OnMap.Contains(person.id) && !person.ruled && !person.served &&
                SpecificClanManager.getPerson(person.identity) == null && FamousTalentSystem.OfActorId(person.id) == null)
                Pruned.Add(person);
        foreach (Person person in Pruned) Remove(person);
        Pruned.Clear();
    }

    private static Person Create(PersonalClanIdentity identity, double now)
    {
        // 以前在地图上有过实体的(并回人口、死了)沿用那个编号；从没有过的从原版编号池取号
        long id = identity.actor_id > 0 && !ById.ContainsKey(identity.actor_id) &&
                  World.world.units.get(identity.actor_id) == null
            ? identity.actor_id
            : NewId();
        var person = new Person
        {
            id = id,
            seed = id,
            identity = identity.id,
            sex = identity.sex,
            species = string.IsNullOrEmpty(identity.species) ? null : identity.species
        };
        if (identity.is_alive)
        {
            int age = identity.age;
            if (age >= 0) person.birth = now - age * 60d;
        }
        else person.death = 0d;
        Roll(person, identity);
        // 性格随父母(见 TemperInheritance)
        if (identity.is_alive) TemperInheritance.Give(person, OfIdentity(identity.father), OfIdentity(identity.mother));
        Put(person);
        // 在世、还没有人物编号的族谱人(族谱里添的丁、剧本记的族人，actor_id 为 -1)：人物编号写回族谱、登记单位编号表——
        // 任官、入派、入阁记下的扩展数据按人物编号放，存档要族谱的 actor_id 对得上才留(PersonExtras.ForSave)，落成时也要按它接到新实体
        // (PersonExtras.Inherit)。同挂名统领卸任定品级的写法(OfficialRankSystem.OnCommandEnded)。故人不写(旧档按名字认故人的地方看 actor_id 为空)
        if (identity.is_alive && identity.actor_id <= 0)
        {
            identity.actor_id = id;
            SpecificClanManager._actorToPersonLookup[id] = identity;
        }
        return person;
    }

    // 从没有过实体的人的亚种、语言：随所在城——城的主亚种(同种族才随)、城的语言。城没了、城里也认不出的留着不记
    private static void FillOrigin(Person person, City city)
    {
        if (city?.data == null || city.isRekt()) return;
        if (person.subspecies <= 0)
        {
            Subspecies subspecies = city.getMainSubspecies();
            if (subspecies?.data != null && !subspecies.isRekt() &&
                (string.IsNullOrEmpty(person.species) || subspecies.data.species_id == person.species))
                person.subspecies = subspecies.id;
        }
        if (person.language <= 0 && city.language?.data != null && !city.language.isRekt()) person.language = city.language.id;
    }

    #region 才干

    // 从没有过实体的人(族谱添的丁、凭空入谱的人)的才干：建条目时只定长相，治事、武略、智谋、外交都是 0——
    // 当官、入阁、带兵都按 0 算(阁员才干远低、内阁效率为负)。在世、没有实体、四项都没记的按所在城补上：
    // 照城里同种族在世成年人(君主、城主除外，他们有在位加成)随便一位的上下浮一成五；城里没有这样的人按人物种子定一份 2~8
    // (原版各族底数多在 2~5，同 LateImperialSystem.InnateStat)，同一个人每回都一样
    public static void FillStats(Person person, City city)
    {
        if (person == null || person.bodied || !person.Alive) return;
        if (person.stewardship != 0 || person.warfare != 0 || person.intelligence != 0 || person.diplomacy != 0) return;
        Actor sample = Sample(city, person.species);
        float spread = UnityEngine.Random.Range(0.85f, 1.15f);
        person.stewardship = StatOf(person, sample, "stewardship", 1, spread);
        person.warfare = StatOf(person, sample, "warfare", 2, spread);
        person.intelligence = StatOf(person, sample, "intelligence", 3, spread);
        person.diplomacy = StatOf(person, sample, "diplomacy", 4, spread);
    }

    private static Actor Sample(City city, string species)
    {
        if (city?.units == null || city.isRekt()) return null;
        var pool = new List<Actor>();
        foreach (Actor actor in city.units)
        {
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || actor.stats == null) continue;
            if (actor.IsRulerPerson() || actor.isCityLeader() || species != null && actor.asset?.id != species) continue;
            pool.Add(actor);
        }
        return pool.Count == 0 ? null : pool[UnityEngine.Random.Range(0, pool.Count)];
    }

    private static int StatOf(Person person, Actor sample, string key, int salt, float spread)
    {
        if (sample != null) return Math.Max(1, (int)Math.Round(sample.stats[key] * spread));
        ulong seed = unchecked((ulong)person.Seed * 0x9E3779B97F4A7C15UL + (ulong)salt * 0xBF58476D1CE4E5B9UL);
        seed ^= seed >> 31;
        seed *= 0x94D049BB133111EBUL;
        seed ^= seed >> 29;
        return 2 + (int)(seed % 7UL);
    }

    #endregion

    // 不在地图上的人按族谱对上：名字、生死、宗族、亲属、虚拟族人的所在城与名望
    private static void Refresh(Person person, PersonalClanIdentity identity, double now)
    {
        if (!string.IsNullOrEmpty(identity.name)) person.name = identity.name;
        if (!string.IsNullOrEmpty(identity.given_name)) person.given = identity.given_name;
        person.clan = identity.specific_clan_id;
        if (person.Alive && !identity.is_alive) person.death = now;
        person.father = OfIdentity(identity.father)?.id ?? person.father;
        person.mother = OfIdentity(identity.mother)?.id ?? person.mother;
        person.spouse = OfIdentity(identity.lover.identity)?.id ?? person.spouse;
        if (identity.is_alive && identity.is_virtual)
        {
            if (identity.virtual_city_id > 0) person.city = identity.virtual_city_id;
            person.renown = VirtualGenealogySystem.VirtualRenown(identity);
            // 从没有过实体、才干没记的按所在城补上(见 FillStats)
            if (!person.bodied && person.stewardship == 0 && person.warfare == 0 && person.intelligence == 0 && person.diplomacy == 0)
                FillStats(person, identity.virtual_city_id > 0 ? World.world?.cities?.get(identity.virtual_city_id) : null);
            // 亚种、语言没记的(从没有过实体：族谱添的丁、凭空入谱的人)随所在城记下，以后不再跟着城变(同实体)
            if (!person.bodied && (person.subspecies <= 0 || person.language <= 0))
                FillOrigin(person, identity.virtual_city_id > 0 ? World.world?.cities?.get(identity.virtual_city_id) : null);
        }
        // 凭空的人：掷法换过版本、或建条目时父母还没进表随不上的，这回再掷(种子不变，掷出来的肤色深浅不变)
        // 过世的掷过一回就算(父母不在表里的老祖宗以前每轮都重掷)
        if (!person.bodied && (person.looks < LooksVersion || !person.dressed && person.Alive)) Roll(person, identity);
        if (!person.bodied && string.IsNullOrEmpty(person.color)) person.color = ClanColor(identity);
        if (!person.ruled && (!string.IsNullOrWhiteSpace(identity.posthumous_name) ||
                              identity.actor_id > 0 && Reigned.Contains(identity.actor_id)))
            person.ruled = true;
    }

    // 本族所在的国的国色(本族都城、郡望所在城现在的主人)：凭空的人衣服按它
    private static string ClanColor(PersonalClanIdentity identity)
    {
        SpecificClan clan = identity._specificClan;
        if (clan == null || World.world?.cities == null) return null;
        foreach (long cityId in new[] { clan.capital_city_id, clan.ancestral_city_id })
        {
            City city = cityId > 0 ? World.world.cities.get(cityId) : null;
            Kingdom kingdom = city?.data != null && !city.isRekt() ? city.kingdom : null;
            if (kingdom?.data != null && !kingdom.wild && kingdom.getColor()?.id is string color) return color;
        }
        return null;
    }

    // 帝王纪里记过的君主(在世帝国的历代与已亡帝国归档，按单位编号)：每轮族谱对账前收一遍
    private static readonly HashSet<long> Reigned = new();

    private static void CollectReigned()
    {
        Reigned.Clear();
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
                if (empire?.data?.history != null)
                    foreach (EmpireCraftHistory record in empire.data.history)
                        if (record != null && record.id > 0) Reigned.Add(record.id);
        if (ModClass.ALL_HISTORY_DATA != null)
            foreach (List<EmpireCraftHistory> list in ModClass.ALL_HISTORY_DATA.Values)
                if (list != null)
                    foreach (EmpireCraftHistory record in list)
                        if (record != null && record.id > 0) Reigned.Add(record.id);
    }

    // 凭空的人(族谱先祖、从没落成过的虚拟族人)的长相，按自己的种子掷，掷法见 LooksVersion：
    //   · 表型与变异皮随父或随母(同一种族的，先随哪边按种子)，其次随同族在世的人；
    //   · 肤色深浅一半随父母，一半按原版出生时的掷法(0~3，Actor.getRandomPhenotypeShade)；
    //   · 头型按种子散列(同原版按编号散列)。
    // 父母族人都还没进表时表型先按种族的样子，等进了表再掷(种子不变，肤色深浅不变)
    private const int LooksVersion = 1;

    private static void Roll(Person person, PersonalClanIdentity identity)
    {
        var dice = new global::System.Random(unchecked((int)(person.Seed ^ (person.Seed >> 32)) ^ 0x2C1B3C6D));
        bool fatherFirst = dice.Next(2) == 0;
        Person parent = fatherFirst
            ? Parent(identity.father, person.species) ?? Parent(identity.mother, person.species)
            : Parent(identity.mother, person.species) ?? Parent(identity.father, person.species);
        Person source = parent ?? Kinsman(identity, person.species);
        person.head = -1;
        int rolledShade = dice.Next(0, 4);
        person.shade = parent != null && dice.Next(2) == 0 ? parent.shade : rolledShade;
        person.looks = LooksVersion;
        if (source == null) return;
        person.species ??= source.species;
        person.phenotype = source.phenotype;
        person.skin = source.skin;
        person.dressed = true;
    }

    private static Person Kinsman(PersonalClanIdentity identity, string species)
    {
        if (!ClanFace.TryGetValue(identity.specific_clan_id, out long faceId)) return null;
        Person other = Get(faceId);
        if (other == null || !OnMap.Contains(other.id) || other.identity == identity.id || !other.dressed ||
            string.IsNullOrEmpty(other.species)) return null;
        return species == null || other.species == species ? other : null;
    }

    private static Person Parent(long identityId, string species)
    {
        Person parent = OfIdentity(identityId);
        if (parent == null || !parent.dressed || string.IsNullOrEmpty(parent.species)) return null;
        return species == null || parent.species == species ? parent : null;
    }

    #endregion
}
