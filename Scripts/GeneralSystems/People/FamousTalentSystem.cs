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

// 名将名臣：功业成名的少数人物，保留时代的活力(第 1 期：成名判定、特质、称号、数量上限、名册)。
//   · 候选：名将靠战功(战线上统领、战争统帅打赢战役：守城、克城、以弱胜强)，名臣靠政绩(中央官员每年按官位、
//     治事智力、政绩增量攒)。功业攒在名册的候选条目里(rank = None)，不立功的候选逐年衰减，攒到门槛才可能成名；
//   · 成名：功业到良才/名/国柱三档(300 / 900 / 1800)才可能，另有门槛(兵略/治事)、数量上限(每个势力同时在世
//     名将名臣各 2 人)、同势力两次成名至少隔 12 年，再按时势掷一次——战时、开国、中兴期名将名臣易出，
//     治世的名将、末世昏君手下的名臣难出；成名是一次性事件，记入史册与世界日志，给档位特质；
//   · 特质：talentGeneral/Minister + Fine/Famous/Pillar，一人只带一条，晋档时换掉旧的(数值见 EmpireCraftActorTraitLibrary)；
//   · 称号：按成名前最近一次的功业与地点拼(守某城名将、克某城名将、理政名臣……)，只存本地化键与参数；
//   · 名册：全世界一份，在世与已故都在里面，已故的留作青史；势力信息在世时每年刷新，去世时定格成快照；
//   · 效果：本期只有特质自带的属性(含兵略/治事，战时统帅按兵略给全军加成，见 WarCommandSystem)；
//     军团火力、积弊、腐败、政令、内阁、功高震主等留给后续各期。
public static class FamousTalentSystem
{
    #region 常量(调平衡改这里)

    public const string GeneralFine = "talentGeneralFine", GeneralFamous = "talentGeneralFamous",
        GeneralPillar = "talentGeneralPillar", MinisterFine = "talentMinisterFine",
        MinisterFamous = "talentMinisterFamous", MinisterPillar = "talentMinisterPillar";

    private static readonly string[] AllTraits =
        { GeneralFine, GeneralFamous, GeneralPillar, MinisterFine, MinisterFamous, MinisterPillar };

    // 三档所需功业
    private static readonly float[] RankFame = { 300f, 900f, 1800f };
    private const int MaxPerRealmKind = 2;
    private const int FoundingCooldownYears = 12;
    private const float FoundChance = 0.5f;
    // 成名的人本事得跟得上：名将兵略、名臣治事
    private const int GeneralGate = 5, MinisterGate = 5;
    // 候选不立功每年留这么多
    private const float CandidateDecay = 0.9f;
    private const float CandidateFloor = 5f;
    // 候选功业超过这个数就不再因为另一行的功改行
    private const float SwitchKindFame = 20f;

    // 战功：打赢一场(按月)、克城、守城；以弱胜强按兵力比加成，最多 2.5 倍
    private const float WinFame = 8f, CaptureFame = 30f, DefendFame = 6f, UnderdogMax = 2.5f;
    // 战争统帅(不是军团统领)分到的比例
    private const float CommanderShare = 0.5f;
    // 名臣每年：内阁 / 其他中央官位，治事、智力超过 8 的部分，政绩增量
    private const float CabinetFame = 12f, OfficeFame = 6f, StewardFame = 1.5f, ScholarFame = 0.5f,
        PerformanceFame = 0.5f, PerformanceCap = 80f;

    #endregion

    #region 名册

    private static readonly List<TalentRecord> Records = new();
    private static readonly Dictionary<long, TalentRecord> ByActor = new();
    private static readonly Dictionary<string, double> LastFounded = new();
    private static double _lastScan = -1d;

    public static void ResetWorldState()
    {
        Records.Clear();
        ByActor.Clear();
        LastFounded.Clear();
        _lastScan = -1d;
    }

    public static void Import(TalentSaveData data)
    {
        ResetWorldState();
        if (data == null) return;
        foreach (TalentRecord record in data.records ?? new List<TalentRecord>())
        {
            if (record == null || record.actor_id < 0 || ByActor.ContainsKey(record.actor_id)) continue;
            Records.Add(record);
            ByActor[record.actor_id] = record;
        }
        if (data.last_founded != null)
            foreach (var pair in data.last_founded) LastFounded[pair.Key] = pair.Value;
    }

    public static TalentSaveData Export() => new()
    {
        records = Records.ToList(),
        last_founded = new Dictionary<string, double>(LastFounded)
    };

    // 名册里存的人名坏了(stale 判定，见 TemplateNameRepair)而人还在世的，跟着人物现在的名字改
    public static int RefreshNames(Func<string, bool> stale)
    {
        int count = 0;
        foreach (TalentRecord record in Records)
        {
            if (record == null || !stale(record.name)) continue;
            Actor actor = World.world?.units?.get(record.actor_id);
            if (actor?.data == null || actor.isRekt() || stale(actor.getName())) continue;
            record.name = actor.getName();
            count++;
        }
        return count;
    }

    public static IEnumerable<TalentRecord> Alive() =>
        Records.Where(record => record.alive && record.rank >= TalentRank.Fine);

    public static IEnumerable<TalentRecord> Fallen() =>
        Records.Where(record => !record.alive && record.rank >= TalentRank.Fine);

    public static TalentRecord Of(Actor actor) =>
        actor?.data != null && ByActor.TryGetValue(actor.id, out TalentRecord record) && record.rank >= TalentRank.Fine
            ? record : null;

    public static bool IsFamous(Actor actor) => Of(actor)?.alive == true;

    // 按人(地图上有没有实体都行)：在世的名将名臣
    public static bool IsFamous(PersonView person) =>
        person.Body != null ? IsFamous(person.Body) : person.Alive && RecordOf(person) is { alive: true, rank: >= TalentRank.Fine };

    // 这个人在名册里的条目(含候选)：按人物编号，编号换过的按族谱身份
    private static TalentRecord RecordOf(PersonView person)
    {
        if (!person.Exists) return null;
        if (person.Id > 0 && ByActor.TryGetValue(person.Id, out TalentRecord record)) return record;
        long identity = person.Identity?.id ?? -1L;
        return identity > 0 ? Records.FirstOrDefault(entry => entry.identity_id == identity) : null;
    }

    // 按人取(在世或已故)，列传用
    public static TalentRecord OfActorId(long actorId) =>
        actorId >= 0 && ByActor.TryGetValue(actorId, out TalentRecord record) && record.rank >= TalentRank.Fine ? record : null;

    // 在地图上的实体(不落成：转成了虚拟族人的读人物视图，见 ViewOf)
    public static Actor ActorOf(TalentRecord record)
    {
        if (record == null || !record.alive || World.world == null) return null;
        return Rebind(record, false);
    }

    // 这个人(在世的；地图上有没有实体都行，见 PersonView)
    public static PersonView ViewOf(TalentRecord record)
    {
        if (record == null || World.world == null) return default;
        Rebind(record, false);
        return PersonView.Of(record.actor_id, record.identity_id);
    }

    // 按族谱找回记着的人(见 PersonRef)，改记新编号；realize 为真时转成了虚拟族人的落成一次(现在都不落成，见 ActorOf、Assess)
    private static Actor Rebind(TalentRecord record, bool realize)
    {
        long actorId = record.actor_id, identityId = record.identity_id;
        Actor actor = PersonRef.Resolve(ref actorId, ref identityId, realize);
        record.identity_id = identityId;
        if (actor != null && actorId != record.actor_id && !ByActor.ContainsKey(actorId))
        {
            ByActor.Remove(record.actor_id);
            record.actor_id = actorId;
            ByActor[actorId] = record;
        }
        return actor;
    }

    #endregion

    #region 特质

    public static string TraitOf(TalentKind kind, TalentRank rank)
    {
        int tier = Mathf.Clamp((int)rank, 0, 2);
        return AllTraits[(kind == TalentKind.General ? 0 : 3) + tier];
    }

    public static IReadOnlyList<string> Traits => AllTraits;

    // 按人：地图上的照实体；没有实体的记在人物表上(落成后年评时再套到实体上)
    private static void ApplyTrait(PersonView person, TalentRecord record)
    {
        if (person.Body != null)
        {
            ApplyTrait(person.Body, record);
            return;
        }
        string wanted = TraitOf(record.kind, record.rank);
        foreach (string trait in AllTraits)
            if (trait != wanted) person.RemoveTrait(trait);
        person.AddTrait(wanted);
    }

    private static void ApplyTrait(Actor actor, TalentRecord record)
    {
        string wanted = TraitOf(record.kind, record.rank);
        foreach (string trait in AllTraits)
        {
            if (trait != wanted && actor.hasTrait(trait)) actor.removeTrait(trait);
        }
        if (!actor.hasTrait(wanted)) actor.addTrait(wanted);
    }

    #endregion

    #region 立功

    private static bool IsRealActor(Actor actor) =>
        actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult();

    private static TalentRecord Track(Actor actor, TalentKind kind)
    {
        if (!ByActor.TryGetValue(actor.id, out TalentRecord record))
        {
            record = new TalentRecord { actor_id = actor.id, identity_id = actor.GetPersonalIdentity()?.id ?? -1L, kind = kind, name = actor.getName() };
            Records.Add(record);
            ByActor[actor.id] = record;
        }
        else if (record.kind != kind)
        {
            // 已经成名的、或功业已有些积累的不改行(带兵的人兼着中央官职，不能每年来回清零)；
            // 刚冒头的候选才改行，跟着新立的功走
            if (record.rank >= TalentRank.Fine || record.fame >= SwitchKindFame) return null;
            record.kind = kind;
            record.fame = 0f;
            record.performance_seen = -1d;
        }
        return record;
    }

    // 没有实体的人(挂名的统领)记功：同 Track，按人物编号记；编号换过的按族谱身份找回
    private static TalentRecord Track(PersonView person, TalentKind kind)
    {
        TalentRecord record = RecordOf(person);
        if (record == null)
        {
            if (person.Id <= 0 || ByActor.ContainsKey(person.Id)) return null;
            record = new TalentRecord { actor_id = person.Id, identity_id = person.Identity?.id ?? -1L, kind = kind, name = person.Name };
            Records.Add(record);
            ByActor[person.Id] = record;
        }
        else if (record.kind != kind)
        {
            if (record.rank >= TalentRank.Fine || record.fame >= SwitchKindFame) return null;
            record.kind = kind;
            record.fame = 0f;
            record.performance_seen = -1d;
        }
        return record;
    }

    // 按人记功：地图上的照实体；没有实体的(挂名的统领)按人物视图记，世家子弟同样成名快一半
    private static void Credit(PersonView person, TalentKind kind, float amount, string deed, string deedArg)
    {
        if (person.Body != null)
        {
            Credit(person.Body, kind, amount, deed, deedArg);
            return;
        }
        if (amount <= 0f || !person.Alive || !person.Adult || person.Identity == null) return;
        amount *= GentrySystem.FameFactor(person.Identity._specificClan);
        TalentRecord record = Track(person, kind);
        if (record == null || !record.alive) return;
        record.fame += amount;
        record.credited_at = World.world.getCurWorldTime();
        if (!string.IsNullOrEmpty(deed))
        {
            record.deed = deed;
            record.deed_arg = deedArg ?? "";
        }
        RefreshRealm(record, person.Kingdom, person.Name, null);
        if (CorpsSystem.CorpsOf(person) is CorpsData corps) record.post = string.Format(LM.Get("talent_post_general"), CorpsSystem.Name(corps));
    }

    private static void Credit(Actor actor, TalentKind kind, float amount, string deed, string deedArg)
    {
        if (amount <= 0f || !IsRealActor(actor)) return;
        // 家学渊源：世家子弟成名快一半(见 GentrySystem.Events)
        amount *= GentrySystem.FameFactor(actor);
        TalentRecord record = Track(actor, kind);
        if (record == null || !record.alive) return;
        record.fame += amount;
        record.credited_at = World.world.getCurWorldTime();
        if (!string.IsNullOrEmpty(deed))
        {
            record.deed = deed;
            record.deed_arg = deedArg ?? "";
        }
        RefreshRealm(record, actor);
    }

    // 战线上一场仗打完(FrontSystem.ResolveCity 调用)：赢的一方的军团统领、战争统帅记战功
    public static void OnBattle(IEnumerable<(Kingdom kingdom, CorpsData corps)> winners, string cityName,
        float winnerStrength, float loserStrength, bool captured, bool defended)
    {
        if (winners == null) return;
        float underdog = Mathf.Clamp(loserStrength / Mathf.Max(1f, winnerStrength), 1f, UnderdogMax);
        float fame = (defended ? DefendFame : WinFame) * underdog + (captured ? CaptureFame : 0f);
        string deed = captured ? "capture" : defended ? "defend" : underdog > 1.3f ? "underdog" : "campaign";
        var commanders = new HashSet<long>();
        foreach ((Kingdom kingdom, CorpsData corps) in winners)
        {
            if (corps == null || corps.militia) continue;
            // 统领实体，或挂名的统领(没有实体的按人物视图记，见 CorpsSystem.Generals)
            PersonView general = CorpsSystem.GeneralView(corps);
            if (general.Alive)
            {
                Credit(general, TalentKind.General, fame, deed, cityName);
                if (deed != "campaign") LifeEvents.Battle(general, cityName, deed, winnerStrength, loserStrength);
                // 战功也是名望(见 RenownSystem)
                if (general.Body != null) RenownSystem.OnBattle(general.Body, fame);
                else general.AddRenown(Mathf.RoundToInt(fame));
            }
            // 战争统帅：有实体的照旧；纯净地图下挂帅的多是纯数据人(见 WarCommandSystem.CommanderPerson)，按人记功与名望
            PersonView commander = WarCommandSystem.CommanderPerson(kingdom);
            if (commander.Alive && commanders.Add(commander.Id))
            {
                Credit(commander, TalentKind.General, fame * CommanderShare, deed, cityName);
                if (commander.Body != null) RenownSystem.OnBattle(commander.Body, fame * CommanderShare);
                else commander.AddRenown(Mathf.RoundToInt(fame * CommanderShare));
            }
        }
    }

    #endregion

    #region 势力

    private static void RefreshRealm(TalentRecord record, Actor actor) =>
        RefreshRealm(record, actor?.kingdom, actor?.getName(), actor);

    // 势力与官职快照；actor 为空(虚拟族人)时官职快照不动
    private static void RefreshRealm(TalentRecord record, Kingdom kingdom, string name, Actor actor)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return;
        Empire empire = kingdom.IsInEmpire() ? kingdom.GetEmpire() : null;
        if (!string.IsNullOrEmpty(name)) record.name = name;
        record.kingdom_id = kingdom.id;
        record.empire_id = empire?.id ?? -1L;
        record.realm_name = empire != null ? empire.GetEmpireFullName() : kingdom.GetKingdomFullName();
        ColorAsset color = empire?.getColor() ?? kingdom.getColor();
        if (color != null)
        {
            record.realm_color = "#" + ColorUtility.ToHtmlStringRGB(color.getColorMain());
            record.realm_text_color = "#" + ColorUtility.ToHtmlStringRGB(color._color_text);
        }
        if (actor != null) record.post = PostOf(actor, kingdom);
    }

    // 官职/职务：统领写军名，战争统帅写统帅官名，名臣取在任官职
    private static string PostOf(Actor actor, Kingdom kingdom)
    {
        // 统领实体，或挂名的统领本人在地图上
        if (CorpsSystem.CorpsOf(actor) is CorpsData corps) return string.Format(LM.Get("talent_post_general"), CorpsSystem.Name(corps));
        if (actor != null && WarCommandSystem.CommanderPerson(kingdom).Id == actor.getID())
        {
            string title = WarCommandSystem.TitleOf(kingdom);
            if (!string.IsNullOrEmpty(title)) return title;
        }
        string office = actor.GetPersonalIdentity()?.officeName;
        return string.IsNullOrWhiteSpace(office) ? "" : office;
    }

    private static string RealmKey(TalentRecord record, TalentKind kind) =>
        (record.empire_id >= 0 ? "e" + record.empire_id : "k" + record.kingdom_id) + "/" + (int)kind;

    #endregion

    #region 每年

    // 每年一次(全世界的年度扫描挂着，见 WorldYearlyScans)：名臣记政绩、候选衰减、成名与晋档、清理
    public static void TryYearlyScan()
    {
        if (World.world == null || ModClass.EMPIRE_MANAGER == null) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getYearsSince(_lastScan) < 1) return;
        _lastScan = now;
        try
        {
            ScanMinisters();
            Assess();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][名将名臣] 年度结算失败: {exception.Message}");
        }
    }

    // 名臣候选：各帝国中央官员(中枢、各部；不含后宫、地方官)
    private static void ScanMinisters()
    {
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived()) continue;
            CenterOffice center = empire.data.centerOffice;
            if (center == null) continue;
            foreach (long officeId in center.CoreOffices.Concat(center.Divisions).ToList())
            {
                if (!OfficeManager.Offices.TryGetValue(officeId, out OfficeObject office) || office == null) continue;
                Actor actor = office.GetActor();
                if (!IsRealActor(actor) || actor.IsRulerPerson()) continue;
                CreditMinister(actor);
            }
        }
    }

    private static void CreditMinister(Actor actor)
    {
        bool tracked = ByActor.ContainsKey(actor.id);
        if (!tracked && actor.stewardship < MinisterGate) return;
        OfficeIdentity identity = actor.GetIdentity();
        bool cabinet = identity?.IsCabinet() == true;
        float gain = (cabinet ? CabinetFame : OfficeFame) + Mathf.Max(0f, actor.stewardship - 8f) * StewardFame +
                     Mathf.Max(0f, actor.intelligence - 8f) * ScholarFame;
        string deed = cabinet ? "cabinet"
            : actor.diplomacy > actor.stewardship && actor.diplomacy >= actor.intelligence ? "envoy"
            : actor.intelligence > actor.stewardship ? "scholar" : "steward";
        Credit(actor, TalentKind.Minister, gain, deed, "");
        if (!ByActor.TryGetValue(actor.id, out TalentRecord record) || record.kind != TalentKind.Minister) return;
        double performance = identity?.TotalPerformance ?? 0d;
        if (record.performance_seen >= 0d)
            record.fame += Mathf.Clamp((float)(performance - record.performance_seen), 0f, PerformanceCap) * PerformanceFame;
        record.performance_seen = performance;
    }

    private static void Assess()
    {
        foreach (TalentRecord record in Records.ToList())
        {
            if (!record.alive) continue;
            // 不落成：转成了虚拟族人的名将名臣不参加年评(年结只管地图上的人，见 PersonView)
            Actor actor = Rebind(record, false);
            if (actor == null && CorpsSystem.NamedGenerals)
            {
                // 挂名的军团统领(没有实体，见 CorpsSystem.Generals)：照地图上的人年评——候选衰减、成名晋档、功高震主
                PersonView general = PersonView.Of(record.actor_id, record.identity_id);
                if (general.Alive && CorpsSystem.CorpsOf(general) is CorpsData command)
                {
                    RefreshRealm(record, general.Kingdom, general.Name, null);
                    record.post = string.Format(LM.Get("talent_post_general"), CorpsSystem.Name(command));
                    if (Decayed(record)) continue;
                    Advance(record, general);
                    if (record.alive) ThroneSuspicion.Yearly(record, general);
                    continue;
                }
            }
            if (actor == null)
            {
                // 实体没了：候选直接清掉；已成名的按族谱看——真死了才落局，人还在世(并回了人口又落成不了)
                // 这一年先不判(以前人一并回人口就记成亡故，名册上的名将名臣成批"陨落")。
                // 身故时身故入口已按死因落局(见 PersonDeath)，走到这里的是那时没对上名册的人：死因按身故入口记下的，享年按族谱
                if (record.rank < TalentRank.Fine) Remove(record);
                else if (PersonRef.Person(record.actor_id, record.identity_id) is var gone && gone?.is_alive != true)
                {
                    Fall(record, null, PersonDeath.FallOf(gone));
                    if (gone != null && gone.recordedAge >= 0) record.died_age = gone.recordedAge;
                }
                else
                {
                    // 转成了虚拟族人：不记功(年结只管地图上的人)，势力按所在城现在的国记，免得一直占着旧势力的名额
                    PersonView view = PersonView.Of(record.actor_id, record.identity_id);
                    if (view.Alive) RefreshRealm(record, view.Kingdom, view.Name, null);
                }
                continue;
            }
            RefreshRealm(record, actor);
            if (Decayed(record)) continue;
            Advance(record, PersonView.Of(actor));
            // 功高震主：成名的，君主的猜忌逐年累积(见 ThroneSuspicion)
            if (record.alive && actor.isAlive()) ThroneSuspicion.Yearly(record, actor);
        }
    }

    // 候选一年没立功，功业衰减；减到底就除名(返回 true)
    private static bool Decayed(TalentRecord record)
    {
        if (record.rank >= TalentRank.Fine || record.credited_at >= 0d && Date.getYearsSince(record.credited_at) < 1) return false;
        record.fame *= CandidateDecay;
        if (record.fame >= CandidateFloor) return false;
        Remove(record);
        return true;
    }

    private static TalentRank RankFor(float fame)
    {
        TalentRank rank = TalentRank.None;
        for (int i = 0; i < RankFame.Length; i++)
            if (fame >= RankFame[i]) rank = (TalentRank)i;
        return rank;
    }

    // 成名与晋档(按人：地图上的看实体，没有实体的挂名统领看人物表记的才干)
    private static void Advance(TalentRecord record, PersonView person)
    {
        TalentRank target = RankFor(record.fame);
        if (target == TalentRank.None) return;
        if (record.rank >= TalentRank.Fine)
        {
            if (target > record.rank) Promote(record, person, target);
            else ApplyTrait(person, record);
            return;
        }
        if (!PassesGate(person, record.kind)) return;
        string key = RealmKey(record, record.kind);
        if (Alive().Count(other => other != record && other.kind == record.kind && RealmKey(other, other.kind) == key) >=
            MaxPerRealmKind) return;
        if (LastFounded.TryGetValue(key, out double last) && Date.getYearsSince(last) < FoundingCooldownYears) return;
        if (UnityEngine.Random.value > FoundChance * Season(person.Kingdom, record.kind)) return;
        Found(record, person, target, key);
    }

    // 本事跟得上(名将兵略、名臣治事)：地图上的看实体；没有实体的看人物表记下的(有过实体时同步的)；
    // 从没有过实体的(挂名统领里新入谱的兵)才干不详，按够了门槛算
    private static bool PassesGate(PersonView person, TalentKind kind)
    {
        if (person.Body == null && person.Record?.bodied != true) return true;
        return kind == TalentKind.General ? person.Stat("warfare") >= GeneralGate : person.Stat("stewardship") >= MinisterGate;
    }

    // 时势：战时名将易出、治世少；开国、中兴期都旺；末世(积弊重)逼出贤臣，昏君手下的贤臣被埋没
    private static float Season(Kingdom kingdom, TalentKind kind)
    {
        Empire empire = kingdom != null && kingdom.IsInEmpire() ? kingdom.GetEmpire() : null;
        float season = 1f;
        if (kind == TalentKind.General) season *= kingdom != null && kingdom.hasEnemies() ? 1.6f : 0.6f;
        if (empire != null && !empire.isRekt() && !empire.IsArchived())
        {
            if (empire.InFoundingGrace) season *= 1.3f;
            if (kind == TalentKind.Minister)
            {
                if (DynasticCycleSystem.GetPressure(empire) >= 60f) season *= 1.5f;
                if (RulerQualitySystem.Of(empire) is RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Tyrant)
                    season *= 0.7f;
            }
        }
        return season;
    }

    #endregion

    #region 成名与晋档

    private static void Found(TalentRecord record, PersonView person, TalentRank rank, string realmKey)
    {
        record.rank = rank;
        record.founded_at = World.world.getCurWorldTime();
        LastFounded[realmKey] = record.founded_at;
        SetTitle(record);
        ApplyTrait(person, record);
        Announce(record, person.Kingdom, "talent_founded_history");
    }

    private static void Promote(TalentRecord record, PersonView person, TalentRank rank)
    {
        record.rank = rank;
        ApplyTrait(person, record);
        Announce(record, person.Kingdom, "talent_promoted_history");
    }

    // 神力册封：不看功业门槛、数量上限、冷却与时势，直接成名；已成名的再封一次晋一档(国柱封顶)
    public static bool Bestow(Actor actor, TalentKind kind)
    {
        if (!IsRealActor(actor)) return false;
        TalentRecord record = Track(actor, kind);
        if (record == null || !record.alive) return false;
        TalentRank next = record.rank >= TalentRank.Fine ? (TalentRank)Math.Min((int)record.rank + 1, 2) : TalentRank.Fine;
        if (next == record.rank) return false;
        record.fame = Mathf.Max(record.fame, RankFame[(int)next]);
        RefreshRealm(record, actor);
        if (record.rank < TalentRank.Fine) Found(record, PersonView.Of(actor), next, RealmKey(record, record.kind));
        else Promote(record, PersonView.Of(actor), next);
        return true;
    }

    // 按人册封(2026-12-01 第 6 期，剧本开局记成族谱人的名将名臣，见 WorldMapScenario.SeatFamous)：地图上的照实体；
    // 没有实体的按人物编号、族谱身份记进名册(同挂名统领记功，见 Track(PersonView))，不落成
    public static bool Bestow(PersonView person, TalentKind kind)
    {
        if (person.Body != null) return Bestow(person.Body, kind);
        if (!person.Alive || person.Identity == null || World.world == null) return false;
        TalentRecord record = Track(person, kind);
        if (record == null || !record.alive) return false;
        TalentRank next = record.rank >= TalentRank.Fine ? (TalentRank)Math.Min((int)record.rank + 1, 2) : TalentRank.Fine;
        if (next == record.rank) return false;
        record.fame = Mathf.Max(record.fame, RankFame[(int)next]);
        RefreshRealm(record, person.Kingdom, person.Name, null);
        if (record.rank < TalentRank.Fine) Found(record, person, next, RealmKey(record, record.kind));
        else Promote(record, person, next);
        return true;
    }

    private static void SetTitle(TalentRecord record)
    {
        string deed = string.IsNullOrEmpty(record.deed)
            ? record.kind == TalentKind.General ? "campaign" : "steward"
            : record.deed;
        record.title_key = (record.kind == TalentKind.General ? "talent_title_general_" : "talent_title_minister_") + deed;
        record.title_arg = record.deed_arg ?? "";
    }

    // 剧本开局成批册封时不逐个播报(见 WorldMapScenario.SeatFamous)
    public static bool Quiet { get; set; }

    private static void Announce(TalentRecord record, Kingdom kingdom, string key)
    {
        if (Quiet) return;
        string content = string.Format(LM.Get(key), record.name, TitleText(record), RankName(record.rank), record.realm_name);
        TranslateHelper.LogEventMessage(content, kingdom);
    }

    #endregion

    #region 陨落

    // 并回人口(族谱先转成虚拟族人，实体再照原版"死"一下移除，见 PersonDeath.OnFolded)：人还在世，名册照记，只改按族谱身份认
    // (以前记成病逝，剧本名人就位后并回人口就成批进了青史)
    public static void OnFolded(Actor actor)
    {
        if (actor?.data == null || !ByActor.TryGetValue(actor.id, out TalentRecord record) || !record.alive) return;
        if (EmpireCraft.Scripts.System.SpecificClanManager.PersonByActorId(actor.id) is { is_alive: true, is_virtual: true } folded)
            record.identity_id = folded.id;
    }

    // 人物身故(统一入口 PersonDeath 调，地图上有没有实体都一样)：候选清掉，已成名的按死因落局(战死、老死、病逝、伏诛……)转入青史，
    // 享年按死时的年纪(age，地图上的人取实体的)
    public static void OnDied(PersonView person, TalentFall fall, int age)
    {
        if (World.world == null || !person.Exists) return;
        TalentRecord record = person.Body != null && ByActor.TryGetValue(person.Body.id, out TalentRecord own) ? own : RecordOf(person);
        if (record == null || !record.alive) return;
        if (record.rank < TalentRank.Fine)
        {
            Remove(record);
            return;
        }
        if (person.Body != null) RefreshRealm(record, person.Body);
        else if (person.Alive) RefreshRealm(record, person.Kingdom, person.Name, null);
        Fall(record, person.Body, fall);
        if (person.Body == null) record.died_age = Mathf.Max(0, age);
    }

    private static void Fall(TalentRecord record, Actor actor, TalentFall fall)
    {
        record.alive = false;
        record.fall = fall;
        record.died_at = World.world.getCurWorldTime();
        record.died_age = actor?.data != null ? Mathf.Max(0, (int)Math.Round((double)actor.getAge())) : record.died_age;
    }

    private static void Remove(TalentRecord record)
    {
        Records.Remove(record);
        ByActor.Remove(record.actor_id);
    }

    #endregion

    #region 显示

    public static string KindName(TalentKind kind) =>
        LM.Get(kind == TalentKind.General ? "talent_kind_general" : "talent_kind_minister");

    public static string RankName(TalentRank rank) => LM.Get(rank switch
    {
        TalentRank.Pillar => "talent_rank_pillar",
        TalentRank.Famous => "talent_rank_famous",
        _ => "talent_rank_fine"
    });

    public static string FallName(TalentFall fall) => LM.Get(fall switch
    {
        TalentFall.Battle => "talent_fall_battle",
        TalentFall.Age => "talent_fall_age",
        TalentFall.Executed => "talent_fall_executed",
        TalentFall.Illness => "talent_fall_illness",
        _ => "talent_fall_other"
    });

    public static string TitleText(TalentRecord record) =>
        string.IsNullOrEmpty(record?.title_key) ? "" : string.Format(LM.Get(record.title_key), record.title_arg);

    public static string RankHex(TalentRank rank) => rank switch
    {
        TalentRank.Pillar => "#E8BC55",
        TalentRank.Famous => "#8FB8BC",
        _ => "#8D9690"
    };

    public static string KindHex(TalentKind kind) => kind == TalentKind.General ? "#D9934A" : "#8FB8BC";

    // 在世者现取官职(统领、统帅、官位都会变)，没取到用快照
    public static string PostText(TalentRecord record)
    {
        Actor actor = ActorOf(record);
        if (actor?.kingdom != null)
        {
            string live = PostOf(actor, actor.kingdom);
            if (!string.IsNullOrEmpty(live)) return live;
        }
        return record.post ?? "";
    }

    // 特质本身带的属性，一行说清(数值见 EmpireCraftActorTraitLibrary 里的登记)
    public static string EffectLine(TalentRecord record)
    {
        ActorTrait trait = AssetManager.traits?.get(TraitOf(record.kind, record.rank));
        if (trait?.base_stats == null || !trait.base_stats.hasStats()) return "";
        var parts = new List<string>();
        foreach (string stat in record.kind == TalentKind.General
                     ? new[] { "warfare", "damage", "health", "armor" }
                     : new[] { "stewardship", "intelligence", "diplomacy" })
        {
            if (trait.base_stats.hasStat(stat))
                parts.Add($"{LM.Get("talent_stat_" + stat)} +{trait.base_stats.get(stat):0.#}");
        }
        return string.Join(" · ", parts);
    }

    #endregion
}
