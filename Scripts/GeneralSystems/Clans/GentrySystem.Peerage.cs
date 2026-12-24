using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世爵：世家代代相传的爵位(用户 2026-12-12 "这种爵位不像皇帝经常绝嗣怎么办"，定下爵位归家族、由宗子持有)。
// 按存档算：做过官的过世男子，只传直系而不算支脉的今天只剩两成二还有嗣，本宗里找得到男丁的九成九——断的是某一房，家族很少断。
//   · 等级、名称沿用通用的爵位(PeeragesLevel 的公、侯、伯)，与律令制的恩赏爵位、封国、法理头衔各是一套；
//   · 授爵：君主制帝国每年至多一家。开国气象里封在朝的世家为公侯，前三家世袭罔替；平时封中枢有人的世家为侯伯。名额随城数；
//     受封的是在中枢的那位族人，他这一房从此为宗子；
//   · 承袭随宗子走(见 GentrySystem.House)，降等见 GentryHouseRules.Inherit；降尽、全族无人，爵除，名额空出来另封；
//   · 绍封：因绝嗣除爵的旧家，百年之内朝廷偶尔访得远支续封，降一等；
//   · 夺爵：宗子犯重罪夺去世爵，轻罪降一等(见 OnSentenced)；
//   · 易代降封：授爵的那一朝亡了，郡望如今所在的新朝照用旧族，前朝之爵降一等改封(见 Regrant)；新朝封不了爵、异族入主、
//     本家就是新朝皇族、降过伯爵的，才随故国而废。
public static partial class GentrySystem
{
    private const float GrantChance = 0.35f, FoundingGrantChance = 0.8f, RestoreChance = 0.04f;
    private const int RestoreWithin = 100;

    public static bool HoldsPeerage(SpecificClan clan) => clan?.house?.peerage is { } peerage && peerage.ended_at < 0d;

    // "清河侯"
    public static string PeerageName(SpecificClan clan) => clan?.house?.peerage is { } peerage
        ? peerage.sage ? LM.Get("gentry_peerage_sage_title")
        : peerage.style is { Length: > 0 } style ? style
        : ActorExtension.JoinRealmRank(peerage.place, TranslateHelper.PeerageName(LineOf(clan) + "_" + LevelOf(peerage))) : "";

    // 界面上写的世爵：宗子本人另有更高名分的(晋王)写那一个，见 HeldPeerages.OverHouse；衍圣公不受影响
    public static string StandingPeerage(SpecificClan clan) => OverPeerage(clan) is { Length: > 0 } over ? over : PeerageName(clan);

    // 带代数的一行；写的是宗子本人之爵时不带代数
    public static string PeerageLine(SpecificClan clan) => OverPeerage(clan) is { Length: > 0 } over ? over
        : string.Format(LM.Get(clan.house.peerage.perpetual ? "clan_pedigree_peerage_perpetual" : "clan_pedigree_peerage_value"),
            PeerageName(clan), clan.house.peerage.generation);

    // 悬停：被压过的世爵是哪一个、传了几代；没有被压过为空
    public static string PeerageBelow(SpecificClan clan) => OverPeerage(clan).Length == 0 ? null
        : string.Format(LM.Get("clan_pedigree_peerage_below"), OverPeerage(clan), PeerageName(clan), clan.house.peerage.generation);

    public static string OverPeerage(SpecificClan clan) => !HoldsPeerage(clan) || clan.house.peerage.sage || HeadOf(clan) is not { } head
        ? "" : HeldPeerages.OverHouse(SpecificClanManager.getPerson(head.identity));

    // 这个人是不是衍圣公
    public static bool HoldsSage(PersonalClanIdentity person) => PeeredHouse(person)?.house.peerage.sage == true;

    // 本朝封着的世爵(官署「品爵」页)：衍圣公在前，其余按等第；宗子之位空着的持爵人为空
    public static List<(SpecificClan clan, PersonalClanIdentity holder)> PeeragesIn(Empire empire) =>
        empire?.data == null ? new List<(SpecificClan, PersonalClanIdentity)>() : SpecificClanManager._specificClans
            .Where(clan => HoldsPeerage(clan) && clan.house.peerage.empire_id == empire.data.id)
            .OrderByDescending(clan => clan.house.peerage.sage).ThenByDescending(clan => clan.house.peerage.king).ThenBy(clan => clan.house.peerage.step).ThenBy(clan => clan.id)
            .Select(clan => (clan, SpecificClanManager.getPerson(HeadOf(clan)?.identity ?? -1L) is { is_alive: true } head ? head : null)).ToList();

    // 这个人持的世爵；没有返回空
    public static string PeerageOf(PersonalClanIdentity person) => PeeredHouse(person) is { } clan ? PeerageName(clan) : "";

    // 同上；已故的宗子写谱上记的那一爵
    public static string RecordedPeerage(PersonalClanIdentity person) => person == null ? ""
        : person.is_alive ? PeerageOf(person)
        : person._specificClan?.house?.heads.LastOrDefault(head => head.identity == person.id)?.peerage ?? "";

    // 世家、豪族的人没有官爵时写出身：宗子、子弟、之女、娶进来的眷属(用户 2026-12-24 "世家也不要写白身")；没有门第的为空
    public static string BirthOf(PersonalClanIdentity person)
    {
        SpecificClan clan = person?._specificClan;
        SpecificClan house = GreatHouse(clan) ?? (IsLanded(clan) ? clan : null);
        if (house == null) return "";
        string key = clan.house?.heads.Any(head => head.identity == person.id) == true ? "head"
            : !person.is_main ? "spouse" : person.sex == ActorSex.Male ? "son" : "daughter";
        return string.Format(Term("gentry_birth_" + key, house), JunWang(house));
    }

    // 这个人以宗子持着世爵的那一家
    private static SpecificClan PeeredHouse(PersonalClanIdentity person)
    {
        if (person == null) return null;
        IndexHouses();
        SpecificClan clan = Heads.TryGetValue(person.id, out long id) ? SpecificClanManager.Get(id) : null;
        return HoldsPeerage(clan) && HeadOf(clan)?.identity == person.id ? clan : null;
    }

    // 这个人持的世爵的等级；没有为无爵
    public static PeeragesLevel PeerageLevelOf(PersonalClanIdentity person) =>
        PeeredHouse(person) is { } clan ? LevelOf(clan.house.peerage) : PeeragesLevel.peerages_6;

    private static Empire PeerageEmpire(SpecificClan clan) => ModClass.EMPIRE_MANAGER?.get(clan.house.peerage.empire_id);

    private static Kingdom PeerageKingdom(SpecificClan clan) =>
        clan.house.peerage.kingdom_id < 0 ? null : World.world.kingdoms?.get(clan.house.peerage.kingdom_id);

    // 授爵的那一朝：帝国或独立王国
    private static CompanyRealm PeerageRealm(SpecificClan clan) =>
        PeerageEmpire(clan) is { } empire ? CompanyRealm.Of(empire) : CompanyRealm.Of(PeerageKingdom(clan));

    // 这个世爵是不是这一朝封的
    private static bool GrantedBy(HousePeerage peerage, CompanyRealm realm) =>
        realm.IsEmpire ? peerage.empire_id == realm.Empire.data.id : peerage.empire_id < 0 && peerage.kingdom_id == realm.Kingdom.data.id;

    private static PeeragesLevel LevelOf(HousePeerage peerage) => peerage.king ? PeeragesLevel.peerages_2 : LevelOf(peerage.step);

    private static PeeragesLevel LevelOf(int step) =>
        step <= 2 ? PeeragesLevel.peerages_3 : step <= 4 ? PeeragesLevel.peerages_4 : PeeragesLevel.peerages_5;

    #region 承袭

    // 授爵的帝国还在不在、本家有没有做了皇帝。返回 false = 这一家今年不办承袭
    private static bool CheckPeerage(SpecificClan clan)
    {
        bool ruling = Ruling.Contains(clan);
        if (!HoldsPeerage(clan)) return !ruling;
        // 本家做了皇帝：并入皇室，不再另有世爵
        if (ruling)
        {
            clan.house.peerage = null;
            return false;
        }
        HousePeerage peerage = clan.house.peerage;
        // 以前封的国公冠的是地名，补成国名(见 FitPlace)
        if (FitPlace(clan, PeerageRealm(clan)))
        {
            if (HeadOf(clan) is { } styled) styled.peerage = PeerageName(clan);
            if (Mark(clan, PeerageRealm(clan), "peerage") is { } known) known.peerage = PeerageName(clan);
        }
        if (peerage.empire_id < 0 && peerage.kingdom_id >= 0)
        {
            Kingdom crown = PeerageKingdom(clan);
            if (crown?.data == null || crown.isRekt())
            {
                if (!Regrant(clan)) EndPeerage(clan, "dynasty");
            }
            // 授爵的王国称了帝：转记到帝国名下
            else if (crown.IsEmpire() && crown.GetEmpire() is { data: not null } risen) peerage.empire_id = risen.data.id;
            return true;
        }
        Empire empire = PeerageEmpire(clan);
        if ((empire?.data == null || empire.isRekt() || empire.IsArchived()) && !Regrant(clan)) EndPeerage(clan, "dynasty");
        return true;
    }

    // 易代降封(用户 2026-12-22 "改朝换代世家照用")：授爵的那一朝亡了，郡望如今所在的一朝改封，降一等(两个等次)，
    // 世袭罔替不再算。史上宋受晋禅，王导、谢安诸家之后降封县公、县侯，奉其宗祀。返回 false = 改封不成，随故国而废
    private static bool Regrant(SpecificClan clan)
    {
        HousePeerage peerage = clan.house.peerage;
        // 衍圣公不随故国而废，也不降封(见 GentrySystem.Sage)
        if (peerage.sage) return RebindSage(clan);
        City seat = Seat(clan);
        CompanyRealm realm = RealmOf(clan);
        if (realm == null || !GrantsPeerage(realm) || IsRoyal(clan, realm) || Foreign(realm, seat)) return false;
        // 王降为公，其余降一等
        int step = peerage.king ? 1 : GentryHouseRules.Regrant(peerage.step);
        if (step > GentryHouseRules.StepLow) return false;
        string before = PeerageName(clan);
        PeeragesLevel former = LevelOf(peerage);
        peerage.king = false;
        peerage.step = peerage.first_step = step;
        peerage.perpetual = false;
        peerage.empire_id = realm.Empire?.data.id ?? -1L;
        peerage.kingdom_id = realm.Kingdom?.data.id ?? -1L;
        peerage.granted_at = World.world.getCurWorldTime();
        FitPlace(clan, realm);
        if (HeadOf(clan) is { } head)
        {
            head.peerage = PeerageName(clan);
            if (SpecificClanManager.getPerson(head.identity) is { is_alive: true } person)
                SetLevel(person, LevelOf(step), level => level == former);
        }
        if (Mark(clan, realm, "peerage") is { } bond) bond.peerage = PeerageName(clan);
        Announce(clan, string.Format(LM.Get("gentry_peerage_regranted"), JunWang(clan), before, realm.ShortName, PeerageName(clan)));
        return true;
    }

    private static void PassPeerage(SpecificClan clan, HeirWay way)
    {
        HousePeerage peerage = clan.house.peerage;
        // 王爵承袭不降等
        if (peerage.king)
        {
            peerage.generation++;
            return;
        }
        int court = Picture(PeerageRealm(clan)).byClan.TryGetValue(clan.id, out var seats) ? seats.Count : 0;
        bool merit = court > 0 || clan.LivingPeople.Any(person => FamousTalentSystem.IsFamous(PersonView.Of(person)));
        int step = GentryHouseRules.Inherit(peerage.step, peerage.first_step, way, merit, court >= 2, peerage.perpetual);
        if (step > GentryHouseRules.StepLow)
        {
            EndPeerage(clan, "faded");
            return;
        }
        peerage.step = step;
        FitPlace(clan, PeerageRealm(clan));
        peerage.generation++;
    }

    private static void EndPeerage(SpecificClan clan, string reason)
    {
        HousePeerage peerage = clan.house.peerage;
        string text = string.Format(LM.Get("gentry_peerage_end_" + reason), JunWang(clan), PeerageName(clan));
        // 前朝之爵作废，宗子身上的等级一并收回
        if (reason == "dynasty" && SpecificClanManager.getPerson(HeadOf(clan)?.identity ?? -1L) is { is_alive: true } person)
            SetLevel(person, PeeragesLevel.peerages_6, level => level == LevelOf(peerage));
        peerage.ended_at = World.world.getCurWorldTime();
        peerage.ended_reason = reason;
        if (reason == "crime") Mark(clan, PeerageRealm(clan), "stripped");
        Announce(clan, text);
    }

    // 世爵的等级记到人身上：名望年入、身份判定照常认。已有更高爵位的不动
    private static void Ennoble(PersonalClanIdentity person, HousePeerage peerage) =>
        SetLevel(person, LevelOf(peerage), current => current < LevelOf(peerage));

    internal static void SetLevel(PersonalClanIdentity person, PeeragesLevel level, global::System.Func<PeeragesLevel, bool> when)
    {
        Actor body = PersonView.Of(person).Body;
        if (body != null)
        {
            if (when(body.GetPeeragesLevel())) body.SetPeeragesLevel(level);
            return;
        }
        if (person.actor_id > 0 && PersonExtras.Get(person.actor_id) is { } extra && when(extra.peeragesLevel)) extra.peeragesLevel = level;
        if (when(EmpireLawSystem.SnapshotPeerage(person.PeeragesLevel))) EmpireLawSystem.SetSnapshotPeerage(person, level);
    }

    private static void Announce(SpecificClan clan, string text, bool herald = false)
    {
        NoteClan(clan, "clan_history_gentry_peerage", text);
        if (herald) Herald(clan, PeerageRealm(clan)?.Core, text);
        else PeerageEmpire(clan)?.RecordHistory(directContent: text);
        LogService.LogInfo("[EmpireCraft][世家] " + text);
    }

    #endregion

    #region 授爵、绍封、夺爵

    // 封得了世爵的朝廷：君主制、有君主；王国要不受别人管(没有宗主、不是殖民地)
    private static bool GrantsPeerage(CompanyRealm realm)
    {
        if (realm?.Core == null || !realm.IsEmpire && !InstitutionRealm.IsSovereignKingdom(realm.Kingdom)) return false;
        RegimeType? type = realm.Core.GetRegime()?.type;
        return type is not (RegimeType.Modern or RegimeType.Transmigrant) && RegimeManager.IsMonarchy(type) && realm.Core.HasRulerPerson();
    }

    private static void GrantPeerage(Empire empire)
    {
        if (!GrantsPeerage(CompanyRealm.Of(empire))) return;
        // 衍圣公不占名额
        List<SpecificClan> held = SpecificClanManager._specificClans
            .Where(clan => HoldsPeerage(clan) && !clan.house.peerage.sage && clan.house.peerage.empire_id == empire.data.id).ToList();
        if (held.Count >= GentryHouseRules.Quota(empire.countCities())) return;
        if (UnityEngine.Random.value < RestoreChance && RestorePeerage(empire)) return;
        bool founding = empire.InFoundingGrace;
        if (UnityEngine.Random.value >= (founding ? FoundingGrantChance : GrantChance)) return;
        CourtPicture picture = Picture(empire);
        SpecificClan clan = Of(empire).Where(candidate => candidate.house != null && !HoldsPeerage(candidate) && picture.byClan.ContainsKey(candidate.id) &&
                                                          // 宗子已另有王爵、封国的不再封公侯
                                                          HeldPeerages.OverHouse(SpecificClanManager.getPerson(HeadOf(candidate)?.identity ?? -1L)).Length == 0 &&
                                                          // 犯罪夺爵的，一代人之内不再封
                                                          (candidate.house.peerage?.ended_reason != "crime" ||
                                                           Due(candidate.house.peerage.ended_at, GentryHouseRules.IdleGrace)))
            .OrderByDescending(candidate => picture.byClan[candidate.id].Count).ThenByDescending(candidate => candidate.gentry_pedigree).FirstOrDefault();
        if (clan == null) return;
        // 宗子自己在中枢就封宗子，不然封在中枢的那位族人
        List<PersonalClanIdentity> court = picture.byClan[clan.id].Select(seat => seat.person.Identity).ToList();
        PersonalClanIdentity holder = court.FirstOrDefault(person => person != null && person.id == HeadOf(clan)?.identity) ?? court.FirstOrDefault(CanLead);
        if (holder == null) return;
        bool perpetual = founding && held.Count(other => other.house.peerage.perpetual) < GentryHouseRules.PerpetualMax;
        Invest(CompanyRealm.Of(empire), clan, holder, GentryHouseRules.FirstStep(founding, clan.gentry_pedigree, court.Count), perpetual,
            perpetual ? "gentry_peerage_grant_perpetual" : "gentry_peerage_grant", Seat(clan)?.GetCityName() ?? "");
    }

    private static void Invest(CompanyRealm realm, SpecificClan clan, PersonalClanIdentity holder, int step, bool perpetual, string key, string place,
        bool herald = false)
    {
        clan.house.peerage = new HousePeerage
        {
            step = step, first_step = step, place = place, empire_id = realm.Empire?.data.id ?? -1L, kingdom_id = realm.Kingdom?.data.id ?? -1L,
            granted_at = World.world.getCurWorldTime(), perpetual = perpetual
        };
        FitPlace(clan, realm);
        if (HeadOf(clan) is { } head && head.identity == holder.id)
        {
            head.peerage = PeerageName(clan);
            Ennoble(holder, clan.house.peerage);
        }
        else AddHead(clan, holder, HeirWay.Ennobled);
        PersonView.Of(holder).Note(string.Format(LM.Get("personal_history_peerage_granted"), realm.Name, PeerageName(clan)),
            "personal_history_peerage_granted", major: true);
        if (Mark(clan, realm, "peerage") is { } bond) bond.peerage = PeerageName(clan);
        // 世袭罔替的、特旨加封的上屏；年年循例封的只进史书
        Announce(clan, string.Format(LM.Get(key), realm.Name, JunWang(clan), holder.name, PeerageName(clan)), herald || perpetual);
    }

    // 晋爵一等
    private static void PromotePeerage(CompanyRealm realm, SpecificClan clan, PersonalClanIdentity holder)
    {
        HousePeerage peerage = clan.house.peerage;
        string before = PeerageName(clan);
        peerage.step = UnityEngine.Mathf.Max(1, peerage.step - GentryHouseRules.StepsPerRank);
        peerage.first_step = UnityEngine.Mathf.Min(peerage.first_step, peerage.step);
        FitPlace(clan, realm);
        Ennoble(holder, peerage);
        if (HeadOf(clan) is { } head) head.peerage = PeerageName(clan);
        if (Mark(clan, realm, "peerage") is { } bond) bond.peerage = PeerageName(clan);
        Announce(clan, string.Format(LM.Get("gentry_peerage_promoted"), realm.Name, JunWang(clan), before, PeerageName(clan)), herald: true);
    }

    // 绍封：本朝因绝嗣除爵的旧家，百年之内访得远支续封(降一等)
    private static bool RestorePeerage(Empire empire)
    {
        bool Lapsed(SpecificClan candidate) =>
            candidate?.house?.peerage is { } peerage && peerage.ended_at >= 0d && peerage.ended_reason == "extinct" &&
            peerage.empire_id == empire.data.id && (peerage.king || peerage.step + GentryHouseRules.StepsPerRank <= GentryHouseRules.StepLow) &&
            !Ruling.Contains(candidate) && Date.getYearsSince(peerage.ended_at) <= RestoreWithin && EmpireOf(Seat(candidate)) == empire;

        SpecificClan clan = SpecificClanManager._specificClans.Where(Lapsed).OrderBy(candidate => candidate.house.peerage.step).FirstOrDefault();
        if (clan == null) return false;
        PersonalClanIdentity heir = clan.LivingPeople.FirstOrDefault(CanLead) ??
                                    (CityPopulationSystem.AbstractPopulationEnabled ? VirtualGenealogySystem.RecordKinsman(clan, Seat(clan)) : null);
        if (heir == null) return false;
        clan.extinct_since = -1d;
        Invest(CompanyRealm.Of(empire), clan, heir, clan.house.peerage.king ? 1 : clan.house.peerage.step + GentryHouseRules.StepsPerRank, false, "gentry_peerage_restore",
            string.IsNullOrEmpty(clan.house.peerage.county) ? clan.house.peerage.place : clan.house.peerage.county);
        return true;
    }

    // 宗子论罪削爵、降爵(见 EmpireLawSystem.FinishCase)：判到流放、死刑、夷三族的夺去世爵；轻罪削的是本人之爵，世爵降一等，降尽就除
    public static void OnSentenced(LawEnforcementContext context)
    {
        if (!context.AppliedPunishments.Contains(PunishmentLevel.剥夺爵位)) return;
        PersonalClanIdentity person = context.Identity;
        SpecificClan clan = PeeredHouse(person);
        // 衍圣公罪止其身，爵照传(见 GentrySystem.Sage)
        if (clan == null || clan.house.peerage.sage) return;
        bool grave = context.AppliedPunishments.Any(punishment =>
            punishment is PunishmentLevel.流放 or PunishmentLevel.死刑 or PunishmentLevel.夷三族);
        HousePeerage peerage = clan.house.peerage;
        // 获罪的不再世袭罔替
        peerage.perpetual = false;
        if (grave || !peerage.king && peerage.step + GentryHouseRules.StepsPerRank > GentryHouseRules.StepLow)
        {
            EndPeerage(clan, "crime");
            return;
        }
        // 王降为公
        if (peerage.king) peerage.king = false;
        else peerage.step += GentryHouseRules.StepsPerRank;
        FitPlace(clan, PeerageRealm(clan));
        NoteClan(clan, "clan_history_gentry_peerage",
            string.Format(LM.Get("gentry_peerage_demoted"), JunWang(clan), person.name, PeerageName(clan)));
    }

    #endregion
}
