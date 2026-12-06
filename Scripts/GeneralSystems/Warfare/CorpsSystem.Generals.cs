using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 挂名的统领(2026-12-01，朝堂人物纯数据化第 5 期；方案见 Docs/virtual-people-phase5-2026-12-01.md)：
// 关了「军团统领实体」(纯净地图强制关)时，统领不再从驻地人口生成实体，改由族谱里的一个人挂名，按族谱身份认
// (CorpsData.general_identity_id；旧档只有 general_id 的照读)。开关开着时一切照旧(EnsureGeneral 生成一名兵当统领)。
//   · 人选：先名将(武将、在世、本国或本帝国、没统别的军)；再本国武官、宗室、世家子弟(成年，按武略排；族里的人不挑妃嫔，
//     男子为主的宗族只挑男子)；
//     本国卸了任的旧统领(族谱生平里记着"受命统领")也在这一档，带过兵的优先；
//     都没有就在驻地记一位兵出身的新人入谱(驻地已有兵出身的人家、人还不多的就记进那一家，不然自立一家；不生成实体，
//     出仕前不添丁)。资格同统领实体：不是君主、城主，不同时统两军，另外储君、在押、被禁锢、在别国为质、
//     功高震主被罢官告老还在冷却中的不挑，等着起事的剧本人物不挑。都按族谱与人物视图判，不落成；
//   · 挑中的人本来就在地图上(名将实体等)就用他，不另造；卸任时不并回人口(那是统领实体的规矩)；
//     没有实体的随军住进驻地(同统领实体是驻地的人，驻地失陷、军改投别国时卸任)；
//   · 在世按族谱：族谱身故(虚拟族人寿终、遇刺、伏诛……)同阵亡一样收尾——组织度大挫、下个月另择统领；
//     被俘归降(BattleDrama)、当了君主城主、换了国、下狱都卸任。卸任、阵亡、被俘都按统过的兵力给品级(OfficialRankSystem)；
//   · 义军、先锋营、渡海先遣军(仗打完就并回、解散)不另挂名。
public static partial class CorpsSystem
{
    // 族谱身份 → (国, 军)
    private static readonly Dictionary<long, (long kingdom, long corps)> NamedIndex = new();
    // 军 → 什么时候再挑统领(世界时间)：阵亡、被俘的下个月补任；挑不出人的过一个月再挑
    private static readonly Dictionary<long, double> NamedRetryAt = new();
    private static bool _namedIndexReady;
    private static int _namedPicks;
    // 一个世界秒至多补任几位(旧档读进来几百支军一齐空着，分几秒补完)
    private const int NamedPicksPerSecond = 6;
    // 一个月(世界秒)
    private const double NamedRetrySeconds = 5d;
    // 统领阵亡、被俘时组织度大挫(同统领实体)
    private const float GeneralLossOrg = 20f;
    // 记一位新人入谱：从军的年纪
    private const int RecruitMinAge = 24, RecruitMaxAge = 40;

    // 战场上斩杀统领(BattleDrama 经 KillGeneral)：这时死的统领记"阵亡"，别的死因记"身故"
    private static bool _fallingInBattle;

    // 生平里的记号：受命统领(带过兵的旧统领按它认)、起于行伍(兵出身的人家按它认)
    private const string CommandKey = "corps_command", RecruitKey = "corps_recruit";
    // 本世界在世的旧统领(族谱身份)与各城兵出身的人家(城 → 宗族)：读档后头一回挑人时从族谱生平里扫一遍，之后随任命补记
    private static readonly HashSet<long> FormerGenerals = new();
    private static readonly Dictionary<long, long> RecruitClans = new();
    private static bool _formerScanned;
    // 兵出身的人家记到几个在世的人就另立一家
    private const int RecruitClanMax = 4;

    // 统领挂名(军团开着、统领实体关着)
    public static bool NamedGenerals => Enabled && !GeneralUnits;

    private static void ResetNamed()
    {
        NamedIndex.Clear();
        NamedRetryAt.Clear();
        _namedIndexReady = false;
        _namedPicks = 0;
        _fallingInBattle = false;
        FormerGenerals.Clear();
        RecruitClans.Clear();
        // 补官、补宦官的新人入谱(见 PersonRecruit)：换世界时一并忘掉各城的人家
        PersonRecruit.ResetWorldState();
        _formerScanned = false;
    }

    #region 读

    // 这支军的统领(人物视图)：统领实体，或挂名的人；没有、已故为 default
    public static PersonView GeneralView(CorpsData corps)
    {
        if (corps == null || World.world == null) return default;
        if (corps.general_id >= 0)
        {
            Actor actor = World.world.units?.get(corps.general_id);
            if (actor?.data != null && !actor.isRekt() && actor.isAlive()) return PersonView.Of(actor);
        }
        if (corps.general_identity_id <= 0) return default;
        PersonalClanIdentity person = SpecificClanManager.getPerson(corps.general_identity_id);
        return person != null && person.is_alive ? PersonView.Of(person) : default;
    }

    // 有统领(统领实体或挂名的人)
    public static bool HasGeneral(CorpsData corps) => corps != null && (corps.general_id >= 0 || corps.general_identity_id > 0);

    // 界面上的统领名字(没有为空)
    public static string GeneralName(CorpsData corps)
    {
        PersonView general = GeneralView(corps);
        return general.Alive ? general.Name : null;
    }

    // 统领是谁的记号(禁军记上任时间用，见 PalaceArmySystem)：统领实体记单位编号，挂名的记族谱身份；没有为 -1
    public static long GeneralKey(CorpsData corps) =>
        corps == null ? -1L : corps.general_id >= 0 ? corps.general_id : corps.general_identity_id > 0 ? corps.general_identity_id : -1L;

    public static bool IsGeneral(PersonView person) =>
        person.Body != null && IsGeneral(person.Body) || person.Identity != null && NamedCorps(person.Identity.id) != null;

    // 这人统领的军(不是统领返回空)
    public static CorpsData CorpsOf(PersonView person)
    {
        if (person.Body != null && CorpsOf(person.Body) is CorpsData corps) return corps;
        return person.Identity != null ? NamedCorps(person.Identity.id) : null;
    }

    // 地图上这个人是哪位挂名统领(族谱身份)；不是返回 -1。按族谱的单位编号表认，不给普通人建扩展数据；
    // 并回人口的人族谱先改成虚拟族人再移除实体，这时不算(见 VirtualGenealogySystem.TryVirtualize)
    private static long NamedOf(Actor actor)
    {
        if (NamedIndex.Count == 0 || actor?.data == null) return -1L;
        if (!SpecificClanManager._actorToPersonLookup.TryGetValue(actor.id, out PersonalClanIdentity person) || person == null ||
            person.actor_id != actor.id || person.is_virtual || !NamedIndex.ContainsKey(person.id)) return -1L;
        // 索引按军核对(军转让、解散后索引没来得及重建的不算)
        return NamedCorps(person.id) != null ? person.id : -1L;
    }

    // 统领实体(地图上那张表；DormantActorAI 只看这个)
    public static bool IsEntityGeneral(Actor actor) => actor?.data != null && GeneralIndex.ContainsKey(actor.id);

    // 族谱里这个人眼下挂名统着军(族谱整理用，见 VirtualGenealogySystem.CheckClanHead)
    public static bool IsNamedGeneral(long identityId) => NamedCorps(identityId) != null;

    private static CorpsData NamedCorps(long identityId)
    {
        if (identityId <= 0 || !NamedIndex.TryGetValue(identityId, out var key) || World.world?.kingdoms == null) return null;
        Kingdom kingdom = World.world.kingdoms.get(key.kingdom);
        CorpsData corps = kingdom == null ? null : Find(kingdom, key.corps);
        return corps != null && corps.general_identity_id == identityId ? corps : null;
    }

    #endregion

    #region 每秒：在任与补任

    // 义军、先锋营、渡海先遣军不另挂名(仗打完就散、就并回)
    private static bool NeedsNamed(CorpsData corps) => !corps.militia && !corps.vanguard && corps.parent_id < 0;

    // 每秒每支军(关了统领实体时，见 SecondTick)：旧档的统领实体改挂名、卸下别的统领实体、补任挂名统领。
    // 一支军出错只跳过这支(过一个月再挑)，不打断整趟行军
    private static void TendNamed(Kingdom kingdom, CorpsData corps)
    {
        try
        {
            AdoptEntityGeneral(kingdom, corps);
            RemoveGeneral(corps);
            EnsureNamed(kingdom, corps);
        }
        catch (Exception exception)
        {
            if (World.world != null) NamedRetryAt[corps.id] = World.world.getCurWorldTime() + NamedRetrySeconds;
            // 日志限频(真实时间三十秒一条)
            if (Time.unscaledTime < _namedWarnAt) return;
            _namedWarnAt = Time.unscaledTime + 30f;
            LogService.LogWarning($"[EmpireCraft][军团] 挂名统领出错(军 {corps.id}): {exception}");
        }
    }

    private static float _namedWarnAt;

    private static void EnsureNamed(Kingdom kingdom, CorpsData corps)
    {
        if (corps.general_identity_id > 0)
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(corps.general_identity_id);
            if (person == null)
            {
                // 族谱里没了这个人(读档对不上)：只清掉记号
                NamedIndex.Remove(corps.general_identity_id);
                corps.general_identity_id = -1L;
            }
            else if (!person.is_alive)
            {
                // 族谱身故(虚拟族人寿终、遇刺、伏诛……)：同阵亡收尾，下个月另择
                NamedDied(corps, person.id, person.name);
                return;
            }
            else if (NamedIndex.TryGetValue(person.id, out var held) && held.corps != corps.id && NamedCorps(person.id) != null)
            {
                // 一人记在两支军上(不该有)：这支让出来
                corps.general_identity_id = -1L;
            }
            else
            {
                PersonView general = PersonView.Of(person);
                if (KeepsCommand(kingdom, general))
                {
                    NamedIndex[person.id] = (kingdom.id, corps.id);
                    // 驻地变了(改驻、并给本国别的军镇)：没有实体的随军搬过去
                    City home = Home(corps);
                    if (general.Body == null && home != null && home.kingdom == kingdom && general.City != home) general.MoveTo(home);
                    return;
                }
                ReleaseNamed(corps);
            }
        }
        if (!NeedsNamed(corps) || World.world == null) return;
        double now = World.world.getCurWorldTime();
        if (NamedRetryAt.TryGetValue(corps.id, out double at) && now < at && at - now <= NamedRetrySeconds * 2d) return;
        if (_namedPicks >= NamedPicksPerSecond) return;
        _namedPicks++;
        PersonView pick = PickGeneral(kingdom, corps);
        if (pick.Exists && AssignNamed(kingdom, corps, pick)) return;
        NamedRetryAt[corps.id] = now + NamedRetrySeconds;
    }

    // 还统着这支军：在世；不是君主、城主；没下狱；人在本国或本帝国(没有实体的看所在城现在的主人)
    private static bool KeepsCommand(Kingdom kingdom, PersonView person)
    {
        if (!person.Alive || person.Identity == null || person.IsKing || person.IsCityLeader) return false;
        if (EmpireLawSystem.IsImprisoned(person.Identity)) return false;
        Kingdom realm = person.Kingdom;
        return realm != null && (realm == kingdom || realm.IsInSameEmpire(kingdom));
    }

    // 卸任(不是阵亡、被俘)：按统过的兵力留品级；人不动(在地图上的也不并回人口)
    private static void ReleaseNamed(CorpsData corps)
    {
        if (corps == null) return;
        // 军解散、合并、转让、换了统领：补任的等待一并清掉
        NamedRetryAt.Remove(corps.id);
        if (corps.general_identity_id <= 0) return;
        long id = corps.general_identity_id;
        corps.general_identity_id = -1L;
        if (NamedIndex.TryGetValue(id, out var key) && key.corps == corps.id) NamedIndex.Remove(id);
        PersonalClanIdentity person = SpecificClanManager.getPerson(id);
        if (person != null && person.is_alive) OfficialRankSystem.OnCommandEnded(PersonView.Of(person), corps);
    }

    // 旧档(统领实体时存的，或刚关了开关)记着统领实体的：族谱里有这个人的改为挂名，人不换——只把实体并回人口
    // (转成虚拟族人接着统领)，不算卸任(不定品级、不清禁军的上任时间)；没有族谱身份的普通兵照旧卸下，另挑统领
    // (不为每个兵另立一家)
    private static void AdoptEntityGeneral(Kingdom kingdom, CorpsData corps)
    {
        if (corps.general_id < 0 || corps.general_identity_id > 0 || !NeedsNamed(corps)) return;
        Actor actor = World.world?.units?.get(corps.general_id);
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || actor.kingdom != kingdom || actor.IsRulerPerson() ||
            actor.isCityLeader() || actor.GetPersonalIdentity() == null) return;
        long entityKey = actor.id;
        GeneralIndex.Remove(actor.id);
        if (!AssignNamed(kingdom, corps, PersonView.Of(actor), note: false))
        {
            GeneralIndex[actor.id] = (kingdom.id, corps.id);
            return;
        }
        // 禁军记着的统领从单位编号换成族谱身份，上任时间照旧(私兵化不归零，见 PalaceArmySystem)
        if (corps.commander_seen == entityKey) corps.commander_seen = corps.general_identity_id;
        corps.general_id = -1L;
        if (actor.isFavorite()) return;
        City home = Home(corps) ?? actor.city;
        if (home != null) CityPopulationSystem.DisbandIntoPopulation(actor, home);
    }

    // 地图上现成的人改统这支军(宦官掌兵、剧本起事的部将等，见 AssignGeneral)：按族谱身份挂名，没有族谱身份的先入谱
    // 改由某人统领这支军(按人认，宦官掌兵等)：地图上的照 AssignGeneral(Actor)；没有实体的关了统领实体时挂名、不落成，
    // 开着统领实体时这时落成(真要他本人带兵)
    public static bool AssignGeneral(Kingdom kingdom, CorpsData corps, PersonView general)
    {
        if (general.Body != null) return AssignGeneral(kingdom, corps, general.Body);
        if (kingdom == null || corps == null || !KinRoster.Virtual(general.Identity) || IsGeneral(general) ||
            EmpireCraft.Scripts.Regimes.FactionPeople.KingdomOf(general) != kingdom) return false;
        if (!GeneralUnits) return AssignNamed(kingdom, corps, general);
        Actor body = PersonRef.Take(general.Identity, actor => actor.kingdom == kingdom, out bool fresh);
        if (body != null && AssignGeneral(kingdom, corps, body)) return true;
        PersonRef.Release(body, fresh);
        return false;
    }

    private static bool AssignNamed(Kingdom kingdom, CorpsData corps, Actor actor)
    {
        if (actor.GetPersonalIdentity() == null) actor.CheckSpecificClan(false);
        PersonView person = PersonView.Of(actor);
        return person.Identity != null && AssignNamed(kingdom, corps, person);
    }

    private static bool AssignNamed(Kingdom kingdom, CorpsData corps, PersonView person, bool note = true)
    {
        PersonalClanIdentity identity = person.Identity;
        if (kingdom == null || corps == null || identity == null || !person.Alive || NamedCorps(identity.id) != null ||
            person.Body != null && GeneralIndex.ContainsKey(person.Body.id)) return false;
        ReleaseNamed(corps);
        City home = Home(corps);
        // 没有实体的随军住进驻地(统领实体也是驻地的人)
        if (person.Body == null && home != null) person.MoveTo(home);
        corps.general_identity_id = identity.id;
        NamedIndex[identity.id] = (kingdom.id, corps.id);
        NamedRetryAt.Remove(corps.id);
        FormerGenerals.Add(identity.id);
        // 记作大事：生平瘦身时留着，带过兵的旧统领按它认
        if (note) person.Note(string.Format(LM.Get("bio_corps_command"), Name(corps)), CommandKey, major: true);
        return true;
    }

    // 读档后头一回挑人：从族谱生平里认出在世的旧统领、各城兵出身的人家(族谱还没载入时不算扫过)
    private static void EnsureFormerScan()
    {
        if (_formerScanned || SpecificClanManager._globalPersonLookup.Count == 0) return;
        _formerScanned = true;
        foreach (PersonalClanIdentity person in SpecificClanManager._globalPersonLookup.Values.ToList())
        {
            if (person?.personal_history == null || person.personal_history.Count == 0) continue;
            bool commanded = false, recruit = false;
            foreach (PersonalHistoryRecord record in person.personal_history)
            {
                if (record?.event_key == CommandKey) commanded = true;
                else if (record?.event_key == RecruitKey) recruit = true;
            }
            if (commanded && person.is_alive) FormerGenerals.Add(person.id);
            if (recruit && person._specificClan is SpecificClan clan && clan.ancestral_city_id > 0)
                RecruitClans[clan.ancestral_city_id] = clan.id;
        }
    }

    #endregion

    #region 挑人

    // 先名将，再本国武官、宗室、世家子弟(按武略)，都没有就在驻地记一位新人入谱
    private static PersonView PickGeneral(Kingdom kingdom, CorpsData corps)
    {
        City home = Home(corps);
        if (home == null || home.kingdom != kingdom) return default;
        Empire empire = kingdom.GetEmpire();
        long heir = kingdom.GetHeirPerson().Identity?.id ?? -1L;
        HostageCache.Clear();
        EnsureFormerScan();
        PersonView pick = PickFamous(kingdom, empire, heir);
        if (pick.Exists) return pick;
        pick = PickKin(kingdom, empire, home, heir);
        if (pick.Exists) return pick;
        PersonalClanIdentity recruit = RecordRecruit(home);
        return recruit != null ? PersonView.Of(recruit) : default;
    }

    // 名将：武将、在世、本国或本帝国、没统别的军；档位高、功业多的在先
    private static PersonView PickFamous(Kingdom kingdom, Empire empire, long heir)
    {
        PersonView best = default;
        float bestScore = float.MinValue;
        foreach (TalentRecord record in FamousTalentSystem.Alive().ToList())
        {
            if (record.kind != TalentKind.General) continue;
            // 名册记着的势力先粗筛(年结刷新)，再按人物视图细判
            if (record.kingdom_id != kingdom.id && (empire == null || record.empire_id != empire.id)) continue;
            // 功高震主被罢官、告老的，冷却里不再起用(见 ThroneSuspicion)
            if (Barred(record)) continue;
            PersonView person = FamousTalentSystem.ViewOf(record);
            if (!Eligible(kingdom, person, empireWide: true, heir)) continue;
            float score = (int)record.rank * 10000f + record.fame;
            if (score <= bestScore || Banned(kingdom, person)) continue;
            best = person;
            bestScore = score;
        }
        return best;
    }

    // 本国武官(地图上的在任武职)、宗室、驻地与都城的世家子弟：成年、在本国，武略高的在先(同等的男子在先、名望高的在先)
    private static PersonView PickKin(Kingdom kingdom, Empire empire, City home, long heir)
    {
        var pool = new Dictionary<long, PersonView>();
        void Consider(PersonView person)
        {
            if (person.Identity == null || pool.ContainsKey(person.Identity.id)) return;
            if (Eligible(kingdom, person, empireWide: false, heir)) pool[person.Identity.id] = person;
        }
        // 族里的人：妃嫔不挑；男子为主的宗族(华夏宗法等)只挑男子
        void ConsiderKin(PersonalClanIdentity person)
        {
            if (person == null || person.is_concubine) return;
            if (person.sex != ActorSex.Male && person._specificClan?.isMalePriority() != false) return;
            Consider(PersonView.Of(person));
        }
        // 武职官署里在任的本国人(不整国遍历人)
        foreach (OfficeObject office in OfficeManager.Offices.Values.ToList())
        {
            if (office == null || office.peerageType != PeerageType.Military || office.actor_id < 0) continue;
            // 任上的人按人认(纯净地图下的数据官员没有实体)
            PersonView holder = office.GetHolder();
            if (holder.Alive && holder.Kingdom == kingdom) Consider(holder);
        }
        // 卸了任的旧统领(带过兵的优先，见排序)
        var veterans = new HashSet<long>();
        foreach (long id in FormerGenerals.ToList())
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(id);
            if (person == null || !person.is_alive)
            {
                FormerGenerals.Remove(id);
                continue;
            }
            veterans.Add(id);
            Consider(PersonView.Of(person));
        }
        var clans = new List<SpecificClan>();
        SpecificClan royal = kingdom.RulerPerson().Identity?._specificClan;
        if (royal != null) clans.Add(royal);
        if (empire?.CoreKingdom == kingdom && empire.EmpireSpecificClan is SpecificClan imperial && !clans.Contains(imperial))
            clans.Add(imperial);
        foreach (SpecificClan clan in clans)
            foreach (PersonalClanIdentity person in KinRoster.Lineage(clan).ToList())
                ConsiderKin(person);
        foreach (City city in new[] { home, kingdom.capital }.Where(city => city?.data != null).Distinct())
            foreach (SpecificClan clan in VirtualGenealogySystem.MagnatesOf(city))
                foreach (PersonalClanIdentity person in clan.LivingPeople)
                    ConsiderKin(person);
        if (pool.Count == 0) return default;
        // 禁锢要沿族谱往上查几代，排好序再逐个查
        return pool.Values.OrderByDescending(person => person.Stat("warfare") + (MilitaryOfficer(person) ? 3 : 0) +
                                                       (veterans.Contains(person.Identity.id) ? 3 : 0))
            .ThenByDescending(person => person.Male).ThenByDescending(person => person.Renown)
            .ThenBy(person => person.Identity.id).FirstOrDefault(person => !Banned(kingdom, person));
    }

    // 做过武官(地图上的看现任武职，没有实体的看留着的官身)
    private static bool MilitaryOfficer(PersonView person)
    {
        if (person.Body != null) return person.Body.IsOnOffice() && person.Body.GetOffice()?.peerageType == PeerageType.Military;
        if (person.CurrentOffice?.peerageType == PeerageType.Military) return true;
        long id = person.Identity?.actor_id ?? -1L;
        return id > 0 && PersonExtras.Get(id)?.officeIdentity?.peerageType == PeerageType.Military;
    }

    // 统领资格(同统领实体)：在世、成年；不是君主、城主、储君；没统别的军；没下狱；
    // 地图上的不是等着起事的剧本人物、不是文官；人在本国(名将可以是本帝国别国的)。禁锢另查(见 Banned)
    private static bool Eligible(Kingdom kingdom, PersonView person, bool empireWide, long heir)
    {
        PersonalClanIdentity identity = person.Identity;
        if (!person.Alive || identity == null || !person.Adult || person.IsKing || person.IsCityLeader || identity.id == heir) return false;
        if (NamedCorps(identity.id) != null) return false;
        if (person.Body != null)
        {
            if (GeneralIndex.ContainsKey(person.Body.id) ||
                EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsReserved(person.Body)) return false;
            if (person.Body.IsOnOffice() && person.Body.GetOffice()?.peerageType != PeerageType.Military) return false;
        }
        // 没有实体的在任文官(纯净地图的数据官员)同样不挑；等着起事的剧本人物按族谱身份认
        else if (person.CurrentOffice is OfficeObject office && office.peerageType != PeerageType.Military ||
                 EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsReserved(person)) return false;
        Kingdom realm = person.Kingdom;
        if (realm == null || realm != kingdom && !(empireWide && realm.IsInSameEmpire(kingdom))) return false;
        if (EmpireLawSystem.IsImprisoned(identity) || Barred(person)) return false;
        // 在别国为质的(质子不搬家，族谱上还在本国)
        return !Hostage(realm, identity) && (realm == kingdom || !Hostage(kingdom, identity));
    }

    // 这一国在别国为质的人(族谱身份)：一次挑人里按国记下(查宗主要绕好几层)
    private static readonly Dictionary<long, long> HostageCache = new();

    private static bool Hostage(Kingdom kingdom, PersonalClanIdentity identity)
    {
        if (!HostageCache.TryGetValue(kingdom.id, out long hostage))
            HostageCache[kingdom.id] = hostage = HostageSystem.Binds(kingdom) ? HostageSystem.HostageOf(kingdom).Identity?.id ?? -1L : -1L;
        return hostage > 0 && hostage == identity.id;
    }

    // 功高震主被罢官、告老的冷却(记在名册条目上，随名册存档，见 ThroneSuspicion)
    private static bool Barred(TalentRecord record) =>
        record != null && record.command_barred_until >= 0d && World.world != null &&
        World.world.getCurWorldTime() < record.command_barred_until;

    private static bool Barred(PersonView person) => person.Id > 0 && Barred(FamousTalentSystem.OfActorId(person.Id));

    // 本人或祖上在本国、本帝国被禁锢(不得出仕，见 OfficeBans)
    private static bool Banned(Kingdom kingdom, PersonView person)
    {
        PersonalClanIdentity identity = person.Identity;
        if (identity == null || OfficeBans.Banned(identity, kingdom.id, true)) return true;
        Empire empire = kingdom.GetEmpire();
        return empire != null && OfficeBans.Banned(identity, empire.id, false);
    }

    // 驻地记一位兵出身的新人入谱：从驻地背景人口里定种族文化(同统领实体从人口里抽兵)，不生成实体，
    // 也不从人口里扣(他本来就算在这座城的人口里，同虚拟族人)。驻地已有兵出身的人家、在世的还不到 RecruitClanMax 人的，
    // 记进那一家(同姓同辈)；不然自立一家。出仕前不添丁(is_main 为假，见 VirtualGenealogySystem.TryBirth)，免得族谱越滚越大。
    // 人物编号从原版编号池取(见 People.NewId)，官身、名册都按它认
    private static PersonalClanIdentity RecordRecruit(City home)
    {
        if (home?.data == null || home.isRekt() || World.world == null) return null;
        PopGroup group = CityPopulationSystem.DrawBackground(home, candidate => SlaverySystem.CanRecruit(candidate) &&
                                                                               !string.IsNullOrEmpty(candidate.species));
        if (group == null) return null;
        string culture = group.culture ?? "";
        long id = OverallHelperFunc.IdGenerator.NextId();
        SpecificClan house = RecruitClans.TryGetValue(home.data.id, out long houseId) ? SpecificClanManager.Get(houseId) : null;
        PersonalClanIdentity elder = house?.SnapshotPeople().Where(member => member != null && member.culture == culture)
            .OrderBy(member => member.generation).FirstOrDefault();
        if (house == null || elder == null || house.LivingPeople.Count >= RecruitClanMax) house = null;
        long clanId = house?.id ?? OverallHelperFunc.IdGenerator.NextId();
        if (!RecruitName(home, culture, id, clanId, out string given, out string surname)) return null;
        if (house != null)
        {
            string kinName = SurnameInheritanceSystem.SurnameOf(elder);
            surname = !string.IsNullOrWhiteSpace(kinName) ? kinName : house.name;
        }
        double now = World.world.getCurWorldTime();
        int years = UnityEngine.Random.Range(RecruitMinAge, RecruitMaxAge + 1);
        // 出生时刻(族谱年纪按它算，见 PersonalClanIdentity.birth_time)
        double born = VirtualGenealogySystem.BornAgo(now, years, UnityEngine.Random.Range(0, 12) * 5d);
        bool invert = OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out var rule) && rule?.Unit?.is_invert == true;
        var person = new PersonalClanIdentity
        {
            id = id,
            specific_clan_id = clanId,
            actor_id = People.NewId(),
            is_alive = true,
            is_virtual = true,
            virtual_since = now,
            virtual_city_id = home.data.id,
            recordedAge = years,
            birthday = Date.getDate(born),
            birth_time = born,
            sex = ActorSex.Male,
            species = group.species,
            culture = culture,
            generation = house != null ? elder.generation : 1,
            is_main = false,
            given_name = given,
            surname = surname ?? "",
            birthplace = home.GetCityName() ?? ""
        };
        person.name = string.IsNullOrWhiteSpace(surname) ? given
            : invert ? OverallHelperFunc.JoinNameParts(given, surname) : OverallHelperFunc.JoinNameParts(surname, given);
        SpecificClan clan = house;
        if (clan == null)
        {
            clan = new SpecificClan
            {
                _cache = new Dictionary<long, PersonalClanIdentity>(),
                id = clanId,
                name = string.IsNullOrWhiteSpace(surname) ? given : surname,
                established_timestamp = now,
                clan_sex_priority = SpecificClanType.MalePriority,
                color = ColorSelector.NextColor(),
                founder = person.id
            };
            clan.RecordAncestralCity(home);
            SpecificClanManager.AddClan(clan);
            RecruitClans[home.data.id] = clan.id;
        }
        clan.Upsert(person);
        SpecificClanManager._globalPersonLookup[person.id] = person;
        SpecificClanManager._actorToPersonLookup[person.actor_id] = person;
        PersonView.Of(person).Note(string.Format(LM.Get("bio_corps_recruit"), home.GetCityName()), RecruitKey);
        return person;
    }

    // 新人的名与姓：名照族谱添丁的起法(按文化字表起，取末段)，姓照本文化新立氏族的起法(取氏族名里姓的那段)
    private static bool RecruitName(City home, string culture, long id, long clanId, out string given, out string surname)
    {
        given = "";
        surname = "";
        for (int attempt = 0; attempt < 5 && string.IsNullOrWhiteSpace(given); attempt++)
        {
            string generated = CultureService.GenerateCulturalName(MetaType.Unit, id + attempt, culture, ActorSex.Male) ??
                               Borrowed(home, MetaType.Unit, id + attempt, ActorSex.Male);
            string[] parts = (generated ?? "").SplitNameParts();
            given = parts.Length > 0 ? parts[parts.Length - 1] : "";
        }
        if (string.IsNullOrWhiteSpace(given)) return false;
        string clanName = CultureService.GenerateCulturalName(MetaType.Clan, clanId, culture) ??
                          Borrowed(home, MetaType.Clan, clanId, ActorSex.None);
        string[] clanParts = (clanName ?? "").SplitNameParts();
        if (clanParts.Length > 0)
        {
            int pos = OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out var rule) && rule?.Clan != null &&
                      rule.Clan.name_pos >= 0 && rule.Clan.name_pos < clanParts.Length ? rule.Clan.name_pos : 0;
            surname = clanParts[pos];
        }
        return true;
    }

    // 本文化一个人都不在地图上时借城主、君主的文化起名(城主要有实体：纯净地图下城主多是纯数据人，见 CityLeaders，就借君主的)
    private static string Borrowed(City home, MetaType type, long id, ActorSex sex)
    {
        Actor template = home.LeaderBody() ?? home.kingdom.RulerBody();
        // 城主、君主也没有实体(纯数据人)：借这座城、这个国的原版文化对象的字表起
        if (template?.data == null || template.isRekt())
            return CultureService.GenerateNativeName(home.culture, type, id, sex) ??
                   CultureService.GenerateNativeName(home.kingdom?.culture, type, id, sex);
        try
        {
            string generated = template.generateName(type, id, sex);
            return string.IsNullOrWhiteSpace(generated) ? null : generated;
        }
        catch (Exception)
        {
            return null;
        }
    }

    #endregion

    #region 阵亡、被俘

    // 统领战死、殉城、被俘遇害(BattleDrama)：地图上的照原样让他死(死时经 ActorPatch 回到 OnGeneralDied)；
    // 没有实体的按族谱处死(下手的人记在死因上)，当场收尾。这时死的统领军报记"阵亡"
    public static void KillGeneral(PersonView general, string cause, PersonView killer, bool executed = false)
    {
        if (!general.Alive) return;
        // 挂名的统领阵亡也按统过的兵力定品级(生前最后一任；统领实体照旧不管)
        if (NamedCorps(general.Identity?.id ?? -1L) is CorpsData command) OfficialRankSystem.OnCommandEnded(general, command);
        _fallingInBattle = true;
        try
        {
            // 身后事(名将落局记战死或伏诛、挂名统领同阵亡收尾……)都在身故入口办(见 PersonDeath)
            DeathKind kind = executed ? DeathKind.Executed : DeathKind.Battle;
            if (general.Body != null)
            {
                BiographySystem.Kill(general.Body, cause, killer, executed: executed, kind: kind);
                return;
            }
            PersonalClanIdentity person = general.Identity;
            if (person == null) return;
            VirtualGenealogySystem.Kill(person, cause, violent: true, killer: killer, executed: executed, kind: kind);
        }
        finally
        {
            _fallingInBattle = false;
        }
    }

    // 挂名的统领死了(战死，或族谱身故)：同统领实体阵亡——组织度大挫，下个月补任
    private static void NamedDied(long identityId, string name) => NamedDied(NamedCorps(identityId), identityId, name);

    // 人物身故(统一入口 PersonDeath 调)：地图上的照 OnGeneralDied(统领实体阵亡、挂名统领本人在地图上)；
    // 没有实体的挂名统领同阵亡收尾。战场上斩杀的(KillGeneral)军报记"阵亡"，别的记"身故"
    public static void OnPersonDied(Actor body, long identityId, string name)
    {
        if (body?.data != null)
        {
            OnGeneralDied(body);
            return;
        }
        if (identityId > 0 && NamedIndex.Count > 0) NamedDied(identityId, name);
    }

    // 并回人口(不是身故，见 PersonDeath.OnFolded)：统领实体卸下，下回另挑——不记阵亡、不挫组织度。
    // 挂名统领本人在地图上的，转成虚拟族人照旧挂名统领(按族谱身份认)
    public static void OnFolded(Actor actor)
    {
        if (actor?.data == null || !GeneralIndex.TryGetValue(actor.id, out var key)) return;
        GeneralIndex.Remove(actor.id);
        Kingdom kingdom = World.world?.kingdoms?.get(key.kingdom);
        CorpsData corps = kingdom == null ? null : Find(kingdom, key.corps);
        if (corps != null && corps.general_id == actor.id) corps.general_id = -1L;
    }

    private static void NamedDied(CorpsData corps, long identityId, string name)
    {
        if (NamedIndex.TryGetValue(identityId, out var key) && (corps == null || key.corps == corps.id)) NamedIndex.Remove(identityId);
        if (corps == null || corps.general_identity_id != identityId) return;
        corps.general_identity_id = -1L;
        corps.org = Mathf.Max(0f, corps.org - GeneralLossOrg);
        if (World.world != null) NamedRetryAt[corps.id] = World.world.getCurWorldTime() + NamedRetrySeconds;
        Kingdom kingdom = World.world?.kingdoms?.get(corps.kingdom_id);
        if (kingdom == null) return;
        FrontSystem.Log(kingdom, string.Format(LM.Get(_fallingInBattle ? "corps_log_general_killed" : "corps_log_general_died"),
            Name(corps), name ?? ""));
    }

    // 统领被俘归降(按人)：统领实体照旧(LoseGeneral(Actor))；挂名的不再统领这支军，按统过的兵力留品级，组织度大挫，下个月补任
    public static void LoseGeneral(PersonView person)
    {
        if (person.Body != null && GeneralIndex.ContainsKey(person.Body.id))
        {
            LoseGeneral(person.Body);
            return;
        }
        long id = person.Identity?.id ?? -1L;
        CorpsData corps = NamedCorps(id);
        if (corps == null) return;
        NamedIndex.Remove(id);
        corps.general_identity_id = -1L;
        corps.org = Mathf.Max(0f, corps.org - GeneralLossOrg);
        if (World.world != null) NamedRetryAt[corps.id] = World.world.getCurWorldTime() + NamedRetrySeconds;
        if (person.Alive) OfficialRankSystem.OnCommandEnded(person, corps);
    }

    #endregion
}
