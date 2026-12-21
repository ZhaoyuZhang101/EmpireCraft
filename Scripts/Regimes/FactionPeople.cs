using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Regimes;

// 朝堂人物按人认(2026-12-01 朝堂人物纯数据化第 7 期 7.1，见 Docs/virtual-people-phase7)：派系、朋党、宠臣、野心的成员与人选
// 按人物编号记、按人物视图(PersonView)读，地图上有没有实体都一样——
//   · 人物编号：有实体的 = 单位编号；凭空入谱的 = 族谱身份的 actor_id(见 People、PersonRecruit)；
//   · 派系(factionID)、在任(is_on_office、OfficeId)、官身(officeIdentity)、学说(personal_ideology)都记在按人物编号放的扩展数据里
//     (PersonExtras)，有实体的照旧走 actor.GetOrCreate()(同一份)；
//   · 在世：有实体，或族谱里在世的虚拟族人(KinRoster.Virtual)；族谱说在世、实体却没了的不算；
//   · 纯净地图下官员多半没有实体：任上的人按官职表认(OfficeObject.GetHolder)。有小人的模式只认地图上的人，同以前。
// 君主、城主仍是实体；要实体才能办的事(原版谋划、城主君主)调用处自己落成
public static class FactionPeople
{
    public static PersonView Of(long id) => id > 0 && World.world != null ? PersonView.Of(id, -1L) : default;

    public static bool Living(PersonView person) => person.Body != null || KinRoster.Virtual(person.Identity);

    // 扩展数据：有实体的取实体的(同一份)；没有实体的只查不建(create 为真才新建，写的时候用)
    public static ActorExtension.ActorExtraData Extras(PersonView person, bool create = false)
    {
        if (person.Body != null) return person.Body.GetOrCreate();
        long id = person.Id;
        if (id <= 0) return null;
        return create ? PersonExtras.GetOrCreate(id) : PersonExtras.Get(id);
    }

    #region 派系

    // 所在的派系：有实体的照 GetFaction；没有的按扩展数据记的派系编号，先查给的帝国(hint，朝议传本朝)，再查本帝国、逐个帝国找
    public static FixedFaction FactionOf(PersonView person, Empire hint = null)
    {
        if (person.Body != null) return person.Body.GetFaction();
        string id = Extras(person)?.factionID;
        if (string.IsNullOrEmpty(id) || ModClass.EMPIRE_MANAGER == null) return null;
        if (hint != null && !hint.IsArchived() && FactionIn(hint, id) is FixedFaction hinted) return hinted;
        Empire own = EmpireOf(person);
        if (own != null && !own.IsArchived() && FactionIn(own, id) is FixedFaction mine) return mine;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            if (empire == null || empire == own || empire == hint || empire.IsArchived()) continue;
            if (FactionIn(empire, id) is FixedFaction faction) return faction;
        }
        return null;
    }

    private static FixedFaction FactionIn(Empire empire, string id)
    {
        Regime regime = empire.CoreKingdom?.GetRegime();
        if (regime == null) return null;
        foreach (FixedFaction faction in regime.GetPlayerFactions())
            if (faction?.GetID() == id) return faction;
        return null;
    }

    // 入派(同 SetFaction：先出旧派、记一笔生平)
    public static void Join(PersonView person, FixedFaction faction)
    {
        if (person.Body != null)
        {
            person.Body.SetFaction(faction);
            return;
        }
        // 族谱里出生、人物表还没建条目的人先建条目(写回人物编号，见 People.Create)：派系名单与扩展数据都按这个编号记
        if (person.Id <= 0 && person.Identity != null && People.Track(person.Identity) != null) person = PersonView.Of(person.Identity);
        if (!Living(person)) return;
        FixedFaction last = FactionOf(person);
        if (last == faction) return;
        last?.RemoveMember(person.Id);
        if (faction == null) return;
        LifeEvents.JoinedFaction(person, faction.Name);
        faction.AddMember(person);
    }

    // 出派(同 RemoveFaction：只清扩展数据，名单由派系自己剔)
    public static void Leave(PersonView person)
    {
        if (person.Body != null)
        {
            person.Body.RemoveFaction();
            return;
        }
        ActorExtension.ActorExtraData data = Extras(person);
        if (data != null) data.factionID = "";
    }

    #endregion

    #region 官职

    // 在任、任上的官职、官身按人读用 ActorExtension 里 PersonView 的扩展(IsOnOffice、GetOffice、GetIdentity)，这里不另写一套。
    // 扩展数据里记的官职(不管还在不在任，罢官用)
    private static OfficeObject RecordedOffice(PersonView person)
    {
        if (person.Body != null) return person.Body.GetOffice();
        ActorExtension.ActorExtraData data = Extras(person);
        return data != null && OfficeManager.Offices.TryGetValue(data.OfficeId, out OfficeObject office) ? office : null;
    }

    // 政绩(官身的累计政绩，没有官身为 0)
    public static double Performance(PersonView person) => person.GetIdentity()?.TotalPerformance ?? 0d;

    // 罢官：有实体的照官职 RemoveActor；没有的把官职表上的人摘掉、扩展数据记不在任(官身留着)
    public static void Dismiss(PersonView person)
    {
        // 在位的君主(君主改纯数据的国)记着的"官职"是君位：罢官不动它(废立走 KingdomRulers.Vacate)
        if (KingdomRulers.OnDataThrone(person)) return;
        OfficeObject office = RecordedOffice(person);
        if (person.Body != null)
        {
            office?.RemoveActor();
            return;
        }
        if (office != null && office.actor_id == person.Id) office.RemoveActor();
        ActorExtension.ActorExtraData data = Extras(person);
        if (data == null) return;
        data.is_on_office = false;
        data.OfficeId = -1L;
    }

    // 任官的性别讲究(同 OfficeSelector.IsPreferredOfficeCandidate，没有实体的按人物视图的性别)
    public static bool Preferred(PersonView person, Kingdom kingdom)
    {
        if (person.Body != null) return OfficeSelector.IsPreferredOfficeCandidate(person.Body, kingdom);
        if (!person.Exists) return false;
        if (kingdom == null) return true;
        if (kingdom.GetRegime()?.type is RegimeType.Modern or RegimeType.Republic) return true;
        string culture = CultureService.GetRealmCulture(kingdom);
        if (string.IsNullOrEmpty(culture)) return true;
        if (!OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out Setting setting) || setting?.traits == null) return true;
        if (setting.traits.Contains("patriarchy")) return person.Male;
        if (setting.traits.Contains("matriarchy")) return person.Sex == ActorSex.Female;
        return true;
    }

    #endregion

    #region 所属

    // 这人算哪个帝国的：有实体的看所在国；没有实体的在任官员看官职所属(中枢官看所在朝廷、本地官看城国)，其余看所在城
    public static Empire EmpireOf(PersonView person)
    {
        if (person.Body != null) return person.Body.kingdom?.GetEmpire();
        if (!person.Exists) return null;
        OfficeObject office = person.GetOffice();
        Empire empire = office != null ? EmpireOfOffice(office) : null;
        return empire ?? person.Kingdom?.GetEmpire();
    }

    public static Kingdom KingdomOf(PersonView person)
    {
        if (person.Body != null) return person.Body.kingdom;
        if (!person.Exists) return null;
        OfficeObject office = person.GetOffice();
        Kingdom kingdom = office != null ? KingdomOfOffice(office) : null;
        return kingdom ?? person.Kingdom;
    }

    // 官职所属的帝国：中枢官(中央官署、后宫)看所在朝廷，本地官看城国
    public static Empire EmpireOfOffice(OfficeObject office)
    {
        if (office == null) return null;
        BuildCenter();
        if (CenterEmpire.TryGetValue(office.OfficeID, out Empire empire) && empire?.data != null) return empire;
        return KingdomOfOffice(office)?.GetEmpire();
    }

    private static Kingdom KingdomOfOffice(OfficeObject office)
    {
        BuildCenter();
        if (CenterEmpire.TryGetValue(office.OfficeID, out Empire empire) && empire?.CoreKingdom?.data != null)
            return empire.CoreKingdom;
        Kingdom kingdom = office.meta_object switch
        {
            Kingdom seat => seat,
            City city => city.kingdom,
            Army army => army._city?.kingdom,
            _ => null
        };
        return kingdom?.data != null && !kingdom.isRekt() ? kingdom : null;
    }

    #endregion

    #region 任上的人

    // 中枢官职 → 帝国(每帧至多建一次)；没有实体的任上者按帝国分组(每帧至多建一次，年结里各帝国、界面列候选共用；
    // 只在要列任上者时建，判人归属只用前一张表)
    private static readonly Dictionary<long, Empire> CenterEmpire = new();
    private static readonly Dictionary<long, List<PersonView>> VirtualByEmpire = new();
    private static int _centerFrame = -1, _holdersFrame = -1;
    private static object _centerWorld, _holdersWorld;

    private static void BuildCenter()
    {
        if (World.world == null) return;
        if (_centerFrame == Time.frameCount && ReferenceEquals(_centerWorld, World.world)) return;
        _centerFrame = Time.frameCount;
        _centerWorld = World.world;
        CenterEmpire.Clear();
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            CenterOffice center = empire?.data?.centerOffice;
            if (center == null || empire.isRekt() || empire.IsArchived()) continue;
            foreach (List<long> ids in new[] { center.CoreOffices, center.Divisions, center.Harems })
                if (ids != null)
                    foreach (long id in ids)
                        CenterEmpire[id] = empire;
        }
    }

    // 官职表上任上的人变了(任官、卸任、落成换编号、并回人口留任)：作废本帧缓存，下次取时重建
    // (见 OfficeObject.SetPerson、RemoveActor、ReleaseVirtualHolder，PersonExtras.Inherit、OnRemoved)
    public static void InvalidateHolders()
    {
        _holdersFrame = -1;
        _centerFrame = -1;
    }

    // 有实体的任上者照旧从帝国的人里来(getUnits)，这里只收没有实体的(只纯净地图)
    private static void BuildHolders()
    {
        if (World.world == null) return;
        if (_holdersFrame == Time.frameCount && ReferenceEquals(_holdersWorld, World.world)) return;
        _holdersFrame = Time.frameCount;
        _holdersWorld = World.world;
        VirtualByEmpire.Clear();
        if (!PureMapMode.Enabled) return;
        BuildCenter();
        foreach (OfficeObject office in OfficeManager.Offices.Values.ToList())
        {
            if (office == null || office.actor_id <= 0) continue;
            Actor body = World.world.units?.get(office.actor_id);
            if (body?.data != null && !body.isRekt() && body.isAlive()) continue;
            PersonView holder = office.GetHolder();
            if (!holder.Exists || holder.Body != null || !Living(holder)) continue;
            Empire empire = (CenterEmpire.TryGetValue(office.OfficeID, out Empire center) ? center : null) ??
                            KingdomOfOffice(office)?.GetEmpire() ?? holder.Kingdom?.GetEmpire();
            if (empire?.data == null) continue;
            if (!VirtualByEmpire.TryGetValue(empire.data.id, out List<PersonView> list))
                VirtualByEmpire[empire.data.id] = list = new List<PersonView>();
            list.Add(holder);
        }
    }

    // 纯净地图下某帝国官职表上没有实体的任上者(有小人的模式为空)。给的是一份新表，调用处可以改
    public static List<PersonView> VirtualHolders(Empire empire)
    {
        if (empire?.data == null || !PureMapMode.Enabled) return new List<PersonView>();
        BuildHolders();
        return VirtualByEmpire.TryGetValue(empire.data.id, out List<PersonView> list) ? new List<PersonView>(list) : new List<PersonView>();
    }

    // 各帝国没有实体的任上者(野心年结用)
    public static IEnumerable<PersonView> AllVirtualHolders()
    {
        if (!PureMapMode.Enabled) yield break;
        BuildHolders();
        foreach (List<PersonView> list in VirtualByEmpire.Values.ToList())
            foreach (PersonView person in list)
                yield return person;
    }

    // 某帝国在任的人：地图上的(帝国的人里在任的，同以前)，纯净地图下另加官职表上没有实体的任上者
    public static List<PersonView> OfficeHolders(Empire empire)
    {
        var result = new List<PersonView>();
        if (empire == null || empire.isRekt() || World.world == null) return result;
        foreach (Actor actor in empire.getUnits())
            if (actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.IsOnOffice())
                result.Add(PersonView.Of(actor));
        result.AddRange(VirtualHolders(empire));
        return result;
    }

    // 各帝国派系里没有实体的成员(野心年结用)
    public static IEnumerable<PersonView> AllVirtualMembers()
    {
        if (!PureMapMode.Enabled || ModClass.EMPIRE_MANAGER == null) yield break;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire == null || empire.isRekt() || empire.IsArchived()) continue;
            Regime regime = empire.CoreKingdom?.GetRegime();
            if (regime == null) continue;
            foreach (FixedFaction faction in regime.GetPlayerFactions().ToList())
            {
                if (faction == null || faction.Ban) continue;
                foreach (PersonView member in faction.MemberViews)
                    if (member.Body == null)
                        yield return member;
            }
        }
    }

    #endregion

    #region 处置(处死、生平、抄家)

    // 处死：地图上的照 BiographySystem.Kill；没有实体的按族谱处死(不落成，见 VirtualGenealogySystem.Kill)
    public static void Execute(PersonView victim, string cause, PersonView killer = default, bool destroy = false,
        bool countDeath = true)
    {
        if (victim.Body != null)
            BiographySystem.Kill(victim.Body, cause, killer.Body, executed: true, destroy: destroy, countDeath: countDeath);
        else if (KinRoster.Virtual(victim.Identity))
            VirtualGenealogySystem.Kill(victim.Identity, cause, true, killer, executed: true);
    }

    // 一句生平(大事)：地图上的照 BiographySystem.Note；没有实体的记进族谱
    public static void Bio(PersonView who, string text, PersonView related = default)
    {
        if (who.Body != null)
        {
            BiographySystem.Note(who.Body, text, related.Body);
            return;
        }
        if (who.Identity == null || string.IsNullOrEmpty(text)) return;
        who.Note(text, relatedActorId: related.Exists ? related.Id : -1L, relatedIdentityId: related.Identity?.id ?? -1L, major: true);
    }

    // 抄没家产：返回抄得的钱(地图上的清空钱袋，没有实体的清空族谱钱包)
    public static int Confiscate(PersonView person)
    {
        if (!person.Alive) return 0;
        if (person.Body != null)
        {
            int cash = Math.Max(0, person.Body.money);
            person.Body.data.money = 0;
            return cash;
        }
        int fortune = (int)Math.Min(int.MaxValue, Math.Max(0L, person.Money));
        person.AddMoney(-fortune);
        return fortune;
    }

    // 名望减半(诛外戚等)
    public static void HalveRenown(PersonView person)
    {
        if (person.Body != null)
        {
            person.Body.data.renown = person.Body.renown / 2;
            return;
        }
        int renown = person.Renown;
        person.AddRenown(renown / 2 - renown);
    }

    #endregion

    #region 身份

    public static SpecificClan ClanOf(PersonView person) =>
        person.Body != null ? person.Body.GetSpecificClan() : person.Identity?._specificClan;

    // 姓(按魁首之姓起名、朋党称"某党")
    public static string Surname(PersonView person) =>
        person.Body != null ? SurnameInheritanceSystem.FamilyNameOf(person.Body) : SurnameInheritanceSystem.SurnameOf(person.Identity);

    // 籍贯(族谱记的出生地，没有就看所在的城)
    public static string Birthplace(PersonView person)
    {
        string place = person.Identity?.birthplace;
        if (string.IsNullOrWhiteSpace(place)) place = person.City?.GetCityName();
        return string.IsNullOrWhiteSpace(place) ? "" : place;
    }

    // 学说：有实体的照 IdeologyPopulationSystem；没有实体的记在扩展数据里，没记过的按所在城各学说的人数抽一个记下
    public static PartyIdeology Ideology(PersonView person)
    {
        if (person.Body != null) return IdeologyPopulationSystem.Get(person.Body);
        ActorExtension.ActorExtraData data = Extras(person);
        if (!string.IsNullOrEmpty(data?.personal_ideology) && Enum.TryParse(data.personal_ideology, out PartyIdeology stored))
            return stored;
        PartyIdeology picked = Draw(person.City);
        if (person.Id > 0 && Living(person)) PersonExtras.GetOrCreate(person.Id).personal_ideology = picked.ToString();
        return picked;
    }

    public static void SetIdeology(PersonView person, PartyIdeology ideology)
    {
        if (person.Body != null)
        {
            IdeologyPopulationSystem.Set(person.Body, ideology);
            return;
        }
        if (person.Id <= 0 || !Living(person)) return;
        ActorExtension.ActorExtraData data = PersonExtras.GetOrCreate(person.Id);
        string label = ideology.ToString();
        if (data.personal_ideology == label) return;
        data.personal_ideology = label;
        data.ideology_axes = null;
    }

    // 理念坐标(见 IdeologyAxes)：有实体的照本人的；没有实体的带着并回人口前的坐标，没带的按学说的锚点、
    // 照编号散开一点(每次算出来都一样，不必另存)
    public static IdeologyPoint IdeologyPoint(PersonView person)
    {
        if (person.Body != null) return IdeologyPopulationSystem.GetPoint(person.Body);
        PartyIdeology ideology = Ideology(person);
        float[] stored = Extras(person)?.ideology_axes;
        return stored?.Length >= IdeologyAxes.Count ? GeneralSystems.IdeologyPoint.From(stored)
            : IdeologyAxes.Steady(ideology, person.Id);
    }

    private static PartyIdeology Draw(City city)
    {
        if (city?.data == null) return PartyIdeology.Conservatism;
        Dictionary<PartyIdeology, int> counts = IdeologyPopulationSystem.GetCityCounts(city);
        int total = counts.Values.Where(count => count > 0).Sum();
        if (total <= 0) return IdeologyPopulationSystem.GetDominant(city);
        int roll = UnityEngine.Random.Range(0, total);
        foreach (KeyValuePair<PartyIdeology, int> pair in counts.OrderBy(pair => pair.Key))
        {
            if (pair.Value <= 0) continue;
            if (roll < pair.Value) return pair.Key;
            roll -= pair.Value;
        }
        return IdeologyPopulationSystem.GetDominant(city);
    }

    // 一国之君(诸侯)；省、道的长官是朝廷派的流官，不算
    public static bool IsLord(PersonView person) =>
        EmpireCraft.Scripts.GeneralSystems.KingdomRulers.RealmOf(person) is { } realm && !realm.IsOfficialSeat();

    // 真有爵位、封地(志向"封侯"算不算达成、归不归诸侯派)：流官代管的法理不算，族谱快照记着"无爵"的也不算
    public static bool HoldsPeerage(PersonView person) =>
        person.GetPeeragesLevel() != EmpireCraft.Scripts.Enums.PeeragesLevel.peerages_6 ||
        EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.LevelOf(person.Identity) != EmpireCraft.Scripts.Enums.PeeragesLevel.peerages_6 ||
        HasFief(person) && !EmpireCraft.Scripts.GeneralSystems.KingdomRulers.RealmOf(person).IsOfficialSeat();

    public static bool HasFief(PersonView person) =>
        person.Body != null ? (person.Body.GetOwnedTitle()?.Count ?? 0) > 0
            : (Extras(person)?.owned_title?.Count ?? 0) > 0 || EmpireCraft.Scripts.GeneralSystems.TitleHolders.HasAny(person);

    // 当朝首辅(内阁首位，按人认；纯净地图下可以没有实体)
    public static PersonView CabinetLeader(Empire empire) => empire?.data == null ? default : empire.GetCabinetLeaderPerson();

    #endregion
}
