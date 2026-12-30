using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 共主联盟(西方古典共和城邦 + 西方封建制)：一个人可以同时是好几个王国的君主。
//   · 同一君主名下、都不在帝国里的王国自动结成原版联盟，以盟主国的名字命名(帝国和联盟不兼容，
//     帝国里的王国只共用君主、不结盟)；
//   · 城邦：分割继承法解锁前，只有影响力达到200的子嗣能续任共主，否则各城邦另立本地君主；
//     解锁后，其余入盟城邦跟随盟主城邦选出的新君主；
//   · 封建：共主去世后按长幼每人一国(不分男女)，长子女得最主要的王国，王国比子女多时多出的归长子女；
//     先君在世时凭血缘(联姻、继承之战)新得的国头一回传位不拆，随长子女，下一代起才分(用户 2026-12-27)；
//   · 封建王国的继承人本就是别国君主时，不再把两国合并，而是由他兼领(共主)；
//   · 这两种政体下都不能用"统合治下王国"决议把几个王国并成一个。
public static class PersonalUnionService
{
    public static bool IsUnionRegime(Kingdom kingdom) =>
        kingdom != null && !kingdom.isRekt() &&
        kingdom.GetRegime()?.type is RegimeType.Feudalism or RegimeType.ClassicalRepublic;

    private static bool IsFeudal(Kingdom kingdom) => kingdom?.GetRegime()?.type == RegimeType.Feudalism;

    public static bool AllowsFemaleSuccession(Kingdom kingdom) => IsFeudal(kingdom);

    public static List<Kingdom> GetRealms(Actor ruler)
    {
        if (ruler == null) return new List<Kingdom>();
        List<Kingdom> realms = World.world.kingdoms.Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom.king == ruler)
            .ToList();
        // 君主改纯数据的国(原版 king 留空，见 KingdomRulers)：按人认，他落成的实体君临的各国也算
        if (KingdomRulers.Active)
            foreach (Kingdom realm in KingdomRulers.RealmsOf(ruler))
                if (!realms.Contains(realm)) realms.Add(realm);
        return realms;
    }

    // 按人(没有实体的君主君临的各国)
    public static List<Kingdom> GetRealms(PersonView ruler) =>
        ruler.Body != null ? GetRealms(ruler.Body) : KingdomRulers.RealmsOf(ruler);

    public static bool IsAtFeudalRealmLimit(PersonView ruler)
    {
        if (ruler.Body != null) return IsAtFeudalRealmLimit(ruler.Body);
        Kingdom home = KingdomRulers.RealmOf(ruler);
        return home != null && IsFeudal(home) &&
               InstitutionSystem.IsEnacted(CultureService.GetInstitutionCulture(home), "western_feudalization") &&
               GetRealms(ruler).Count(IsFeudal) >= ModClass.FEUDAL_UNION_REALM_LIMIT;
    }

    public static bool IsAtFeudalRealmLimit(Actor ruler) => ruler != null &&
        IsFeudal(ruler.kingdom) &&
        InstitutionSystem.IsEnacted(CultureService.GetInstitutionCulture(ruler.kingdom), "western_feudalization") &&
        GetRealms(ruler).Count(IsFeudal) >= ModClass.FEUDAL_UNION_REALM_LIMIT;

    public static bool CrownLocalVassal(Kingdom realm, Kingdom overlord)
    {
        Actor local = (realm?.units ?? new List<Actor>()).ToList()
            .Where(actor => actor != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
                            !actor.IsRulerPerson() && actor.isUnitFitToRule())
            .OrderByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault();
        if (local == null && realm?.capital != null && KingdomRulers.DataMode(realm))
        {
            // 纯净地图(君主改纯数据的国)：藩国里没有合适的实体，从其都城人口记一位新人入谱，按人立为藩君(不从人口生成实体，见 RoleRecruit)
            if (!FeudalVassalService.CanBind(overlord, realm)) return false;
            PersonView recruit = RoleRecruit.Record(realm.capital);
            if (!recruit.Exists || !KingdomRulers.Appoint(realm, recruit)) return false;
            return KingdomRulers.IsRulerOf(PersonView.Of(recruit.Identity), realm) && FeudalVassalService.Bind(overlord, realm);
        }
        // 无小人模式：藩国里没有合适的实体，从其都城人口中生成一人
        if (local == null && realm?.capital != null) local = CityPopulationSystem.SpawnOfficial(realm.capital, realm);
        if (local == null || !FeudalVassalService.CanBind(overlord, realm)) return false;
        GraceEdictService.Crown(realm, local);
        return KingdomRulers.IsRulerOf(PersonView.Of(local), realm) && FeudalVassalService.Bind(overlord, realm);
    }

    // 共主兼领：直接 setKing，不走官职任命(任命会把他迁到对方都城，离开自己的国家)
    public static void CrownInUnion(Kingdom kingdom, Actor ruler)
    {
        if (kingdom == null || kingdom.isRekt() || ruler == null || ruler.isRekt()) return;
        if (KingdomRulers.IsRulerOf(PersonView.Of(ruler), kingdom)) return;
        if (kingdom.HasRulerPerson()) KingdomRulers.Vacate(kingdom);
        KingdomRulers.Appoint(kingdom, ruler);
        NoteBloodGain(kingdom, PersonView.Of(ruler));
    }

    // 按人兼领(盟主之君是没有实体的纯数据君主时：只在这国的君位上挂名，见 KingdomRulers.Appoint)
    public static void CrownInUnion(Kingdom kingdom, PersonView ruler)
    {
        if (ruler.Body != null)
        {
            CrownInUnion(kingdom, ruler.Body);
            return;
        }
        if (kingdom == null || kingdom.isRekt() || !ruler.Alive) return;
        if (KingdomRulers.IsRulerOf(ruler, kingdom)) return;
        if (kingdom.HasRulerPerson()) KingdomRulers.Vacate(kingdom);
        KingdomRulers.Appoint(kingdom, ruler);
        NoteBloodGain(kingdom, ruler);
    }

    // 新得的一国记下是谁得的(见 OnRulerDying：头一回传位不拆)。随先君一并传下来的不算新得
    private static void NoteBloodGain(Kingdom kingdom, PersonView ruler)
    {
        if (!IsFeudal(kingdom) || !KingdomRulers.IsRulerOf(ruler, kingdom)) return;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        PersonalClanIdentity identity = ruler.Identity ?? ruler.Body?.GetPersonalIdentity();
        bool passed = data.union_passed_from > 0 && data.union_passed_from == data.last_ruler_identity_id;
        data.union_blood_ruler = passed || identity == null ? -1L : identity.id;
    }

    // 某人名下有两个以上不在帝国里的共主政体王国时，保证它们同盟
    public static void OnKingCrowned(Kingdom kingdom, Actor king)
        => OnKingCrowned(kingdom, PersonView.Of(king));

    public static void OnKingCrowned(Kingdom kingdom, PersonView king)
    {
        if (!IsUnionRegime(kingdom) || !king.Alive) return;
        if (kingdom.hasAlliance())
        {
            Alliance existing = kingdom.getAlliance();
            if (kingdom.GetOrCreate().union_alliance_leader_kingdom_id < 0)
            {
                foreach (Kingdom member in existing.kingdoms_hashset.ToList())
                {
                    if (member == null || member == kingdom ||
                        member.GetOrCreate().union_alliance_leader_kingdom_id != kingdom.id || KingdomRulers.IsRulerOf(king, member) ||
                        member.GetOrCreate().union_leader_kingdom_id == kingdom.id)
                        continue;
                    member.GetOrCreate().union_alliance_leader_kingdom_id = -1L;
                    existing.leave(member);
                }
            }
            else
            {
                Kingdom leader = World.world.kingdoms.get(kingdom.GetOrCreate().union_alliance_leader_kingdom_id);
                if (!KingdomRulers.IsRulerOf(king, leader))
                {
                    kingdom.GetOrCreate().union_alliance_leader_kingdom_id = -1L;
                    existing.leave(kingdom);
                }
            }
        }
        List<Kingdom> realms = GetRealms(king)
            .Where(realm => IsUnionRegime(realm) && !realm.IsEmpire() && !realm.IsInEmpire()).ToList();
        if (realms.Count < 2) return;
        Kingdom home = king.Body?.kingdom ?? KingdomRulers.RealmOf(king);
        Kingdom primary = realms.Contains(home) ? home : realms[0];
        foreach (Kingdom realm in realms.Where(realm => realm != primary)) JoinAlliance(primary, realm);
        NameAllianceAfterLeader(primary);
    }

    // 由 ActorPatch.Die 前缀在君主去世时调用(此时还能查到他名下的王国)
    public static void OnRulerDying(Actor ruler)
    {
        if (ruler != null) OnRulerDying(PersonView.Of(ruler));
    }

    // 按人(没有实体的共主身故也分国、也记续任的人，由 KingdomRulers.Dying 调)：他所在的国，有实体看实体，没有的看主位
    public static void OnRulerDying(PersonView ruler)
    {
        if (!ruler.Exists) return;
        Kingdom seat = ruler.Body != null ? ruler.Body.kingdom : KingdomRulers.RealmOf(ruler);
        PersonalClanIdentity self = ruler.Identity ?? ruler.Body?.GetPersonalIdentity();
        List<Kingdom> realms = GetRealms(ruler);
        if (realms.Count < 2) return;
        Kingdom home = realms.Contains(seat) ? seat : null;

        List<Kingdom> cityRealms = realms.Where(CityStateService.IsCityState).ToList();
        Kingdom cityHome = CityStateService.IsCityState(home) ? home : cityRealms.OrderBy(realm => realm.id).FirstOrDefault();
        if (cityHome != null && cityRealms.Count >= 2)
        {
            bool partitionUnlocked = SuccessionLawSystem.IsSuccessionLawUnlocked(cityHome,
                SuccessionLawType.分割继承法);
            PersonalClanIdentity qualifiedChild = null;
            // 续任共主的影响力门槛 500 → 200：以前子嗣多半够不着，城邦共主一代就散(用户 2026-10-21 选"减少碎片")
            // 按族谱挑、不落成(2026-12-01 第 5 期)：地图上的照实体判，虚拟族人按族谱的名望；即位那一刻才落成复核(见 TryHandleVacancy)
            if (!partitionUnlocked && self is PersonalClanIdentity cityIdentity)
                qualifiedChild = SpecificClanManager.getChildren(cityIdentity)
                    .Select(item => item.Item2)
                    .Where(person => person != null && person.is_alive && KinRoster.Counts(person,
                        virtualPerson => PersonView.Of(virtualPerson).Renown >= 200,
                        child => !child.isRekt() && child.isAlive() && child.isUnitFitToRule() && (child.data?.renown ?? 0) >= 200))
                    .OrderBy(person => person.rank).FirstOrDefault();

            if (!partitionUnlocked && qualifiedChild == null)
                DissolveCityStateUnion(cityRealms);
            else
            {
                if (qualifiedChild != null)
                {
                    KingdomExtension.KingdomExtraData homeData = cityHome.GetOrCreate();
                    homeData.union_city_state_heir_identity = qualifiedChild.id;
                    homeData.union_city_state_heir_id = KinRoster.OnMap(qualifiedChild) ? qualifiedChild._actor.id : -1L;
                    homeData.union_heir_parent_identity = self?.id ?? -1L;
                }
                foreach (Kingdom realm in cityRealms.Where(realm => realm != cityHome))
                    realm.GetOrCreate().union_leader_kingdom_id = cityHome.id;
            }
        }

        // 封建：施行分割继承法的，按长幼每人一国，不分男女；主要王国(本国，其次城多的)排在前面。
        // 其余继承法由继承人一并继承，各国按各自的继承顺序选出同一人，共主联盟延续(见 TryHandleVacancy、CrownInUnion)
        List<Kingdom> feudalRealms = FeudalOrder(realms, home);
        foreach (Kingdom realm in feudalRealms) realm.GetOrCreate().union_passed_from = self?.id ?? -1L;
        List<(Kingdom realm, PersonalClanIdentity heir, bool kept)> shares = Shares(feudalRealms, self);
        if (shares.Any(share => share.kept))
            LogService.LogInfo($"[EmpireCraft][共主] {ruler.Name} 身后 {feudalRealms.Count} 国，新得的 {shares.Count(share => share.kept)} 国不拆，随 {shares[0].heir.name}");
        foreach ((Kingdom realm, PersonalClanIdentity heir, bool _) in shares)
        {
            KingdomExtension.KingdomExtraData realmData = realm.GetOrCreate();
            realmData.union_partition_heir_identity = heir.id;
            realmData.union_partition_heir_id = KinRoster.OnMap(heir) ? heir._actor.id : -1L;
            realmData.union_heir_parent_identity = self.id;
        }
    }

    // 主要王国(本国，其次城多的)在前
    private static List<Kingdom> FeudalOrder(IEnumerable<Kingdom> realms, Kingdom home) => realms.Where(IsFeudal)
        .OrderByDescending(realm => realm == home)
        .ThenByDescending(realm => realm.cities?.Count ?? 0).ThenBy(realm => realm.id)
        .ToList();

    // 分割继承下各国归谁(kept：凭血缘新得、这一回不拆的)；不分国的为空。
    // 各国的继承人按族谱记、不落成(2026-12-01 第 5 期)：地图上的照实体判，虚拟族人看族谱；
    // 即位那一刻才落成复核，没即位的当场并回人口(见 TryHandleVacancy)。以前子女全部落成、只用前几位，余下的都留在地图上
    private static List<(Kingdom realm, PersonalClanIdentity heir, bool kept)> Shares(List<Kingdom> feudalRealms, PersonalClanIdentity identity)
    {
        var shares = new List<(Kingdom, PersonalClanIdentity, bool)>();
        if (identity == null || feudalRealms.Count < 2 || feudalRealms[0].GetSuccessionLaw() != SuccessionLawType.分割继承法) return shares;
        List<PersonalClanIdentity> children = SpecificClanManager.getChildren(identity)
            .Select(item => item.Item2)
            .Where(person => person != null && person.is_alive && !person.disinherited &&
                             KinRoster.Counts(person, null, actor => !actor.isRekt() && actor.isAlive() && actor.isUnitFitToRule()))
            .Distinct().OrderBy(person => person.rank).Take(feudalRealms.Count).ToList();
        if (children.Count == 0) return shares;
        // 先君凭血缘新得的国头一回传位不拆，随长子女；下一代起照分(见 WesternRules.Allot)
        bool[] whole = feudalRealms.Select(realm => realm.GetOrCreate().union_blood_ruler == identity.id).ToArray();
        int[] allotted = WesternRules.Allot(whole, children.Count);
        for (int i = 0; i < feudalRealms.Count; i++) shares.Add((feudalRealms[i], children[allotted[i]], whole[i]));
        return shares;
    }

    // 他今日去世，名下各国照分割继承归谁(只看，见 HeirLine)
    public static List<(Kingdom realm, PersonalClanIdentity heir, bool kept)> Forecast(PersonView ruler) =>
        !ruler.Exists ? new List<(Kingdom, PersonalClanIdentity, bool)>()
            : Shares(FeudalOrder(GetRealms(ruler), ruler.Body != null ? ruler.Body.kingdom : KingdomRulers.RealmOf(ruler)),
                ruler.Identity ?? ruler.Body?.GetPersonalIdentity());

    // 记下的继承人即位不成(落成复核不过、已不在世)：按先君(union_heir_parent_identity)的子女长幼顺延——
    // 地图上的照 fit 判，虚拟族人按族谱名望先筛、落成复核，至多再试 SuccessorTries 位虚拟族人。
    // minRenown：城邦续任共主要名望 200(同君主去世时挑人)，分割继承不看
    private const int SuccessorTries = 3;

    private static Actor TakeUnionSuccessor(KingdomExtension.KingdomExtraData data, ref long actorId, ref long identityId,
        Func<Actor, bool> fit, int minRenown, out bool fresh)
    {
        PersonalClanIdentity tried = identityId > 0 ? SpecificClanManager.getPerson(identityId)
            : actorId >= 0 ? SpecificClanManager.PersonByActorId(actorId) : null;
        Actor heir = TakeUnionHeir(ref actorId, ref identityId, fit, out fresh);
        if (heir != null)
        {
            data.union_heir_parent_identity = -1L;
            return heir;
        }
        PersonalClanIdentity parent = data.union_heir_parent_identity > 0 ? SpecificClanManager.getPerson(data.union_heir_parent_identity) : null;
        // 用过即清(免得日后即位检查另记的继承人落成不成时，按早年哪位先君的子女顺延)
        data.union_heir_parent_identity = -1L;
        if (parent == null) return null;
        bool FitNext(Actor actor) => fit(actor) && (actor.data?.renown ?? 0) >= minRenown;
        int tries = 0;
        foreach (PersonalClanIdentity child in SpecificClanManager.getChildren(parent).Select(item => item.Item2)
                     .Where(person => person != null && person.is_alive && person.id != tried?.id &&
                                      KinRoster.Counts(person, virtualPerson => PersonView.Of(virtualPerson).Renown >= minRenown, FitNext))
                     .Distinct().OrderBy(person => person.rank).ToList())
        {
            if (!KinRoster.OnMap(child) && tries++ >= SuccessorTries) continue;
            heir = PersonRef.Take(child, FitNext, out fresh);
            if (heir != null) return heir;
        }
        return null;
    }

    // 记下的共主继承人(取出即清空)：族谱身份优先，旧档与即位检查只记了单位编号的按编号认回族谱身份。
    // 地图上的照 fit 判；虚拟族人即位这一刻才落成复核，不合格的当场并回人口。fresh 为真是刚落成的(没即位要并回，见 PersonRef.Release)
    private static Actor TakeUnionHeir(ref long actorId, ref long identityId, Func<Actor, bool> fit, out bool fresh)
    {
        fresh = false;
        long storedActor = actorId, storedIdentity = identityId;
        actorId = -1L;
        identityId = -1L;
        PersonalClanIdentity person = storedIdentity > 0 ? SpecificClanManager.getPerson(storedIdentity)
            : storedActor >= 0 ? SpecificClanManager.PersonByActorId(storedActor) : null;
        if (person != null) return PersonRef.Take(person, fit, out fresh);
        Actor actor = storedActor >= 0 ? World.world.units.get(storedActor) : null;
        return actor?.data != null && !actor.isRekt() && fit(actor) ? actor : null;
    }

    // 由 EmpireCraftKingdomBehCheckKing 在王国没有在世国王时调用；返回 true 表示已处理(或需等待)。
    // 注意原版君主死亡时只清空他本国的国王，他兼领的其他王国里仍挂着这位已故君主，所以按"在世"判断。
    public static bool TryHandleVacancy(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return false;
        if (kingdom.RulerPerson().Alive) return false;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();

        if (data.union_city_state_local_succession)
        {
            if (CityStateService.TryCrownLocalRuler(kingdom))
                data.union_city_state_local_succession = false;
            return true;
        }

        if (data.union_city_state_heir_id >= 0 || data.union_city_state_heir_identity > 0)
        {
            Actor heir = TakeUnionSuccessor(data, ref data.union_city_state_heir_id, ref data.union_city_state_heir_identity,
                actor => !actor.isRekt() && actor.isAlive() && actor.isUnitFitToRule(), 200, out bool fresh);
            if (heir != null)
            {
                if (heir.IsRulerPerson()) CrownInUnion(kingdom, heir);
                else GraceEdictService.Crown(kingdom, heir);
                if (KingdomRulers.IsRulerOf(PersonView.Of(heir), kingdom)) return true;
                PersonRef.Release(heir, fresh);
            }
            DissolveCityStateUnion(World.world.kingdoms.Where(realm => realm == kingdom ||
                realm != null && !realm.isRekt() && realm.GetOrCreate().union_leader_kingdom_id == kingdom.id));
            if (CityStateService.TryCrownLocalRuler(kingdom))
                data.union_city_state_local_succession = false;
            return true;
        }

        if (data.union_partition_heir_id >= 0 || data.union_partition_heir_identity > 0)
        {
            long parentId = data.union_heir_parent_identity;
            Actor heir = TakeUnionSuccessor(data, ref data.union_partition_heir_id, ref data.union_partition_heir_identity,
                actor => !actor.isRekt() && actor.isAlive() && actor.isUnitFitToRule(), 0, out bool fresh);
            if (heir != null)
            {
                if (IsFeudal(kingdom) && heir.IsRulerPerson() && IsAtFeudalRealmLimit(heir))
                {
                    if (CrownLocalVassal(kingdom, heir.kingdom)) return true;
                    data.union_partition_heir_id = heir.id;
                    data.union_partition_heir_identity = heir.GetPersonalIdentity()?.id ?? -1L;
                    data.union_heir_parent_identity = parentId;
                    return true;
                }
                if (heir.IsRulerPerson()) CrownInUnion(kingdom, heir);
                else GraceEdictService.Crown(kingdom, heir);
                if (KingdomRulers.IsRulerOf(PersonView.Of(heir), kingdom)) return true;
                PersonRef.Release(heir, fresh);
                return false;
            }
        }

        if (data.union_leader_kingdom_id >= 0)
        {
            Kingdom leader = World.world.kingdoms.get(data.union_leader_kingdom_id);
            if (leader == null || leader.isRekt() || !CityStateService.IsCityState(leader) ||
                !CityStateService.IsCityState(kingdom))
            {
                data.union_leader_kingdom_id = -1L;
                return false;
            }
            // 盟主城邦还没选出新君主：先等着，不自行选举
            if (!leader.RulerPerson().Alive) return true;
            data.union_leader_kingdom_id = -1L;
            CrownInUnion(kingdom, leader.RulerPerson());
            kingdom.updateColor(leader.getColor());
            return true;
        }
        return false;
    }

    private static void DissolveCityStateUnion(IEnumerable<Kingdom> realms)
    {
        List<Kingdom> members = realms.Where(CityStateService.IsCityState).Distinct().ToList();
        foreach (Kingdom realm in members)
        {
            KingdomExtension.KingdomExtraData data = realm.GetOrCreate();
            data.union_leader_kingdom_id = -1L;
            data.union_city_state_heir_id = -1L;
            data.union_city_state_heir_identity = -1L;
            data.union_city_state_local_succession = true;
            data.union_alliance_leader_kingdom_id = -1L;
        }
        foreach (Kingdom realm in members)
        {
            if (realm.hasAlliance()) realm.getAlliance().leave(realm);
            realm.generateColor();
        }
    }

    // 西方封建制"一法理一国"：索取到的法理不并进获胜国，而是在法理首府另立一国(该法理原属战败国的城市
    // 一并划入)，由获胜国君主兼领。首府已在获胜国手里的法理无法另立，返回在 remaining 里交给原逻辑处理。
    public static List<KingdomTitle> InheritTitlesAsUnion(Kingdom successor, Kingdom defeated,
        IEnumerable<long> titleIds, out List<long> remaining)
    {
        var inherited = new List<KingdomTitle>();
        remaining = new List<long>();
        PersonView ruler = successor.RulerPerson();
        // 施行中央集权(直辖治理)后能容纳多个法理与城市：索取的法理照常并入获胜国
        if (!IsFeudal(successor) || FeudalVassalService.HasDirectAdministration(successor) || !ruler.Alive ||
            titleIds == null)
        {
            remaining.AddRange(titleIds ?? Enumerable.Empty<long>());
            return inherited;
        }
        foreach (long titleId in titleIds.Distinct().ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
            City seat = title?.title_capital;
            if (title == null || title.isRekt() || seat == null || seat.isRekt() || seat.kingdom == null ||
                seat.kingdom == successor)
            {
                remaining.Add(titleId);
                continue;
            }
            Kingdom holder = seat.kingdom;
            bool atLimit = IsAtFeudalRealmLimit(ruler);
            // 纯数据君主的世界里不在上限内：胜者之君本人出面立国、直接兼领，不先立一位过渡之君再撤下(见 KingdomFounding.FoundInUnion)
            if (!atLimit && KingdomFounding.Available(seat))
            {
                if (!KingdomRulers.DataMode(holder) && holder.RulerBody()?.city == seat) holder.kingFledCity();
                Kingdom union = SecessionGate.Sanctioned(() => KingdomFounding.FoundInUnion(seat, ruler));
                if (union == null)
                {
                    remaining.Add(titleId);
                    continue;
                }
                foreach (City city in title.getCities().ToList())
                    if (city != null && !city.isRekt() && city != seat && city.kingdom == holder)
                        city.joinAnotherKingdom(union);
                union.SetRegimeType(RegimeType.Feudalism);
                union.LoadRegime();
                union.InheritRealmTitles(holder, new[] { titleId });
                // 兜底：没挂上(任官门槛……)的照旧补一次兼领
                CrownInUnion(union, ruler);
                inherited.Add(title);
                continue;
            }
            Actor founder = (seat.units ?? new List<Actor>()).ToList()
                .Where(actor => actor != null && !actor.isRekt() && actor.isAlive() &&
                                actor.isAdult() && !actor.IsRulerPerson() && actor.isUnitFitToRule())
                .OrderByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault();
            // 城里没有合用的实体(纯净地图的常态)：到了上限要立本地藩君的，纯数据君主的世界里由城主这个人或记一位新人出面立国，
            // 不落成(见 KingdomFounding.Found)；没启用的照旧交原逻辑并入
            if (founder == null && !KingdomFounding.Available(seat))
            {
                remaining.Add(titleId);
                continue;
            }
            // (原版 kingFledCity 只认原版 king；纯数据君主不在城里，不用逃)
            if (!KingdomRulers.DataMode(holder) && holder.RulerBody()?.city == seat) holder.kingFledCity();
            // 索取的法理另立一国由胜者兼领(战果)：不许自立的闸放行(见 SecessionGate)
            Kingdom realm = SecessionGate.Sanctioned(() =>
                KingdomFounding.Found(seat, founder != null ? PersonView.Of(founder) : default));

            if (realm == null)
            {
                remaining.Add(titleId);
                continue;
            }
            foreach (City city in title.getCities().ToList())
                if (city != null && !city.isRekt() && city != seat && city.kingdom == holder)
                    city.joinAnotherKingdom(realm);
            realm.SetRegimeType(RegimeType.Feudalism);
            realm.LoadRegime();
            realm.InheritRealmTitles(holder, new[] { titleId });
            if (atLimit)
            {
                FeudalVassalService.Bind(successor, realm);
                inherited.Add(title);
                continue;
            }
            CrownInUnion(realm, ruler);
            inherited.Add(title);
        }
        return inherited;
    }

    public static void JoinAlliance(Kingdom leader, Kingdom member)
    {
        if (leader == null || member == null || leader == member ||
            leader.IsInEmpire() || member.IsInEmpire() ||
            FeudalVassalService.GetOverlord(member) == leader ||
            !FeudalVassalService.CanJoinAlliance(member, leader.hasAlliance() ? leader.getAlliance() : null)) return;
        Alliance leaderAlliance = leader.hasAlliance() ? leader.getAlliance() : null;
        if (member.hasAlliance())
        {
            if (member.getAlliance() == leaderAlliance)
            {
                if (leader.HasRulerPerson() && leader.RulerPerson().Id == member.RulerPerson().Id)
                    member.GetOrCreate().union_alliance_leader_kingdom_id = leader.id;
                return;
            }
            // 世界法则「禁止AI结盟」：不退旧盟也不入共主之盟
            if (DiplomacyLaws.AllianceBlocked) return;
            member.getAlliance().leave(member);
        }
        if (DiplomacyLaws.AllianceBlocked) return;
        if (leaderAlliance != null) leaderAlliance.join(member, true, true);
        else leaderAlliance = World.world.alliances.newAlliance(leader, member);
        ModAllianceService.Mark(leaderAlliance);
        if (leader.HasRulerPerson() && leader.RulerPerson().Id == member.RulerPerson().Id)
            member.GetOrCreate().union_alliance_leader_kingdom_id = leader.id;
    }

    // 同盟直接以盟主国的名字命名(城邦即主城名)，不带"城邦"等后缀
    public static void NameAllianceAfterLeader(Kingdom leader)
    {
        Alliance alliance = leader != null && leader.hasAlliance() ? leader.getAlliance() : null;
        if (alliance == null) return;
        string name = CityStateService.IsCityState(leader) && leader.capital != null && !leader.capital.isRekt()
            ? leader.capital.GetCityName()
            : leader.data?.name;
        if (!string.IsNullOrWhiteSpace(name)) alliance.setName(name);
    }
}
