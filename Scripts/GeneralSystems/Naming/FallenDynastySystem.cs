using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 前朝之君与宗室的下场(用户 2026-12-11 亡国皇族要保留、"由现在的帝国决定怎么做"；2026-12-22 嫌"没有完全的按照历史来"，
// "历史上有篡位抄家的""也有走禅让的"，问答选"受禅/篡弑/征服三路"、受禅之后"看新君性情和前朝余威")。按易姓的名分分路：
//   · 受禅(权臣加九锡受禅、霸府受禅、兵变黄袍加身禅位；调用方用 Expect 声明，没声明的也按受禅)：旧君本人以新朝境内一座小城为号
//     封王(山阳公、陈留王那样以郡为号)，食其一份税(见 CityPeerageSystem)，奉前朝宗祀；旧君不在了封宗室为公。
//     受禅当时不杀，隔几个月(FallenDynastyRules.fate_*)由当今看性情、看前朝余威定弑不弑(刘裕次年弑零陵王、杨坚当年弑介国公；
//     曹丕待山阳公终其天年)，弑了可能连诛宗室；做过共主的，旧君后嗣接不上食邑就另立宗室疏属奉祀(杨坚立宇文洛为介国公)；
//   · 篡弑(霸府没加九锡就称帝、争位之战强夺；见 Expect)：当场弑旧君，在京的宗室籍没家产入新朝国库、男丁见诛(每人有机会逃脱)，
//     不封不祀(侯景篡梁、宇文化及弑隋炀帝)；在外为君的、流落别国的不受牵连，复国、拥立前朝宗室照旧有人；
//   · 劝进(宗室无人、群臣劝进外姓，见 SuccessionCouncilSystem、InterregnumSystem)：封宗室为公奉祀，不清除；
//   · 打下来的(帝国解散时旧都已在别国手里，见 EmpireManager.dissolveEmpire)：
//     同族——亡国之君本人受封(蜀汉后主安乐公、孙皓归命侯)，宗室少有清除；
//     异族——掳去，封号带羞辱(金封宋徽宗昏德公、钦宗重昏侯)，宗室清除得多(蒙古灭金尽诛完颜)；
//     民变流寇入京(还在起事、流窜的叛军)——屠戮宗室、追赃抄家，不封不祀(黄巢、李自成入京)。
// 封爵奉祀只给做过天下共主的(受过天命，见 MandateLedger；用户 2026-12-20 "凭什么封安乐公""就是个割据叛乱的""都没有成为天下共主过")：
// 割据称帝、叛乱自立的亡了、被篡了都不封爵奉祀，也不记作安乐公人选；篡弑、民变入京的杀戮与籍没不看这一条。
// 留下来的前朝宗室不整族销户(见 SpecificClan.royal_lineage)。数值在根目录 FallenDynastyRules.json(见 FallenDynastyRules)。
// 打下来的封爵复用现成的：有恩赏爵位的帝国真封安乐公(ForceGrantAnlePeerage)，没有的照美号、恶号记名，异族按 CultureService.SameKin 判
public static class FallenDynastySystem
{
    // 易姓的名分：受禅、篡弑、劝进
    public enum Mode { Abdication, Seizure, Acclaimed }

    private enum Fate { ConqueredKin, ConqueredForeign }

    private const string AnlePeerageKey = "tang_honorary_anle_gong";
    private const string Tag = "[EmpireCraft][前朝宗室]";

    private static FallenDynastyRules Rules => FallenDynastyRules.Config;

    #region 名分声明

    // 调用方在扶新君上位前声明这一次易姓的名分(同 DynasticCycleSystem.Expect)；即位登记(Empire.NewEmperor → OnUsurped)据此处置。
    // 不存档，只在 install 执行期间有效；没声明的按受禅
    private static long _expectedEmpire = -1L;
    private static Mode _expected = Mode.Abdication;

    public static void Expect(Empire empire, Mode mode, Action install) =>
        Expect(empire, mode, () =>
        {
            install?.Invoke();
            return true;
        });

    public static T Expect<T>(Empire empire, Mode mode, Func<T> install)
    {
        long previousEmpire = _expectedEmpire;
        Mode previous = _expected;
        _expectedEmpire = empire?.id ?? -1L;
        _expected = mode;
        try
        {
            return install == null ? default : install();
        }
        finally
        {
            _expectedEmpire = previousEmpire;
            _expected = previous;
        }
    }

    private static Mode Declared(Empire empire) =>
        empire != null && _expectedEmpire >= 0L && _expectedEmpire == empire.id ? _expected : Mode.Abdication;

    // 调用方明说了是受禅(没声明的不算：废立、外戚代立、打进京城也走即位登记)
    public static bool AcceptingThrone(Empire empire) =>
        empire != null && _expectedEmpire >= 0L && _expectedEmpire == empire.id && _expected == Mode.Abdication;

    #endregion

    #region 入口

    // 同一帝国换了姓(见 Empire.NewEmperor，改国号之前办，史书写的是旧号)：fallen 前朝皇族，usurper 新君
    public static void OnUsurped(Empire empire, SpecificClan fallen, Actor usurper)
    {
        if (empire?.data == null || fallen == null || World.world == null || usurper?.data == null) return;
        SpecificClan usurperClan = usurper.GetSpecificClan();
        if (SpecificClanManager.SameLineage(fallen, usurperClan)) return;
        Mode mode = Declared(empire);
        PersonView victor = PersonView.Of(usurper);
        string dynasty = empire.GetEmpireName();
        PersonView found = FormerSovereign(empire, fallen, usurper.data.id);
        PersonView former = Deposed(empire, found) ? found : default;
        LogService.LogInfo($"{Tag} {dynasty}易姓({mode})：新君 {victor.Name}，旧君 {(former.Alive ? former.Name : "不在")}");
        if (mode == Mode.Seizure)
        {
            Seize(empire, fallen, victor, former, dynasty);
            return;
        }
        bool sovereign = Sovereign(empire, fallen);
        PersonView head = sovereign ? Enfeoff(empire, fallen, victor, former, dynasty, mode) : default;
        if (mode != Mode.Abdication) return;
        // 受禅的旧君(没做过共主、没受封的也算)：隔几个月看新君会不会弑之
        PersonView target = head.Alive ? head : former;
        if (target.Alive) Remember(empire, fallen, usurperClan, target, dynasty, sovereign);
    }

    // 帝国解散：旧都落在别国手里的算打下来的，由那一国(在帝国里的看帝国核心)处置；自己散了的不处置
    public static void OnDissolving(Empire empire)
    {
        // 义帝怎么收场由那边管(见 RighteousEmperor)
        if (RighteousEmperor.Active(empire)) return;
        SpecificClan fallen = empire?.EmpireSpecificClan;
        if (fallen == null || World.world == null) return;
        Kingdom conqueror = Conqueror(empire, fallen);
        if (conqueror?.data == null) return;
        string dynasty = empire.GetEmpireName();
        PersonView former = FormerSovereign(empire, fallen, -1L);
        // 民变流寇打进京城：屠宗室、追赃，不封不祀(做没做过共主都一样)
        if (Bandit(conqueror))
        {
            if (!SpecificClanManager.SameLineage(fallen, FactionPeople.ClanOf(conqueror.RulerPerson())))
                Sack(fallen, conqueror, dynasty);
            return;
        }
        Empire victorEmpire = conqueror.IsInEmpire() ? conqueror.GetEmpire() : null;
        Kingdom victor = victorEmpire?.CoreKingdom ?? conqueror;
        PersonView ruler = victor.RulerPerson();
        if (SpecificClanManager.SameLineage(fallen, ruler.Identity?._specificClan)) return;
        if (!Sovereign(empire, fallen)) return;
        string fallenCulture = CultureOf(empire);
        Fate fate = Foreign(fallenCulture, victor, victorEmpire) ? Fate.ConqueredForeign : Fate.ConqueredKin;
        // 记下灭掉的皇族：宗子日后落成、或封爵没当场落下的，年结时照旧按安乐公人选排上(见 Empire.GetAnlePeeragePriority)
        victorEmpire?.RememberDefeatedEmpireHouse(new DefeatedEmpireHouse
        {
            empire_id = empire.id, emperor_id = empire.EmperorPerson.Id, royal_clan_id = fallen.id
        });
        Settle(fallen, victor, victorEmpire, ruler, former, dynasty, fate, fallenCulture);
    }

    // 每月(见 RoyalHouseSystem)：受禅满了期限的旧君，由当今定下场
    public static void Monthly()
    {
        if (World.world == null || ModClass.EMPIRE_MANAGER == null) return;
        double now = World.world.getCurWorldTime();
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            List<DeposedSovereign> list = empire?.data?.deposed_sovereigns;
            if (list == null || list.Count == 0) continue;
            try
            {
                if (empire.isRekt() || empire.IsArchived())
                {
                    list.Clear();
                    continue;
                }
                foreach (DeposedSovereign entry in list.ToList())
                {
                    if (entry != null && entry.at >= 0d && now >= entry.at && Date.getMonthsSince(entry.at) < entry.months) continue;
                    list.Remove(entry);
                    if (entry != null) Decide(empire, entry);
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} {empire?.data?.name} 定旧君下场失败: {exception.Message}\n{exception.StackTrace}");
            }
        }
    }

    #endregion

    #region 受禅、劝进：封爵奉祀

    private static PersonView Enfeoff(Empire empire, SpecificClan fallen, PersonView victor, PersonView former, string dynasty, Mode mode)
    {
        List<PersonalClanIdentity> people = Living(fallen);
        // 旧君本人(调用方已认过是刚离位的，见 Deposed)；不在了的封宗子
        bool himself = former.Alive && former.Identity != null;
        if (!himself && people.Count == 0) return default;
        PersonView head = himself ? former : PersonView.Of(Chief(fallen, people));
        if (!head.Alive) return default;
        // 以新朝境内一座小城为号，食其一份税(见 CityPeerageSystem)：旧君本人封王，宗室封公；没有可封的城只记封号
        City seat = head.Identity != null ? FiefCity(empire) : null;
        string victorName = VictorName(victor, empire.CoreKingdom);
        string title = seat != null
            ? CityPeerageSystem.Grant(empire, seat, head, himself ? PeeragesLevel.peerages_2 : PeeragesLevel.peerages_3, seat.GetCityName(),
                victorName)
            : GenericTitle(dynasty);
        string key = mode == Mode.Acclaimed ? "fallen_dynasty_enfeoffed_acclaimed"
            : himself ? "fallen_dynasty_enfeoffed_abdicated" : "fallen_dynasty_enfeoffed_usurp";
        string text = string.Format(LM.Get(key), victorName, dynasty, head.Name, title);
        if (seat == null) head.Note(text);
        Record(empire.CoreKingdom, empire, text, head);
        return head;
    }

    // 食邑之城：朝廷设的郡县里的城，或王畿(与中央同一法理)里的城，不取都城、治所和已封了人的；挑户口最少的
    // (王畿以外直辖的城有了食邑，年结会改设郡县，见 CityPeerageSystem.Tend)
    private static City FiefCity(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null || core.isRekt()) return null;
        KingdomTitle domain = core.GetMainTitle();
        IEnumerable<City> commanderies = empire.kingdoms_list
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != core && kingdom.IsAdministrativeKingdomType())
            .SelectMany(kingdom => kingdom.cities ?? new List<City>());
        IEnumerable<City> royal = domain == null ? Enumerable.Empty<City>()
            : (core.cities ?? new List<City>()).Where(city => city?.data != null && city.GetTitle() == domain);
        return commanderies.Concat(royal)
            .Where(city => city?.data != null && !city.isRekt() && city != core.capital && !city.isCapitalCity() &&
                           CityPeerageSystem.Of(city) == null)
            .OrderBy(city => city.getPopulationPeople()).ThenBy(city => city.data.id).FirstOrDefault();
    }

    private static void Remember(Empire empire, SpecificClan fallen, SpecificClan usurperClan, PersonView target, string dynasty, bool sovereign)
    {
        int months = Rules.FateMonths(UnityEngine.Random.value);
        (empire.data.deposed_sovereigns ??= new List<DeposedSovereign>()).Add(new DeposedSovereign
        {
            actor_id = target.Id, identity_id = target.Identity?.id ?? -1L, clan_id = fallen.id,
            usurper_clan_id = usurperClan?.id ?? -1L, dynasty = dynasty ?? "", at = World.world.getCurWorldTime(),
            months = months, sovereign = sovereign
        });
        LogService.LogInfo($"{Tag} {dynasty}旧君 {target.Name} 受禅后 {months} 个月定下场");
    }

    // 定下场：当今还是受禅那一姓、旧君还在世又没到别处为君，才看弑不弑
    private static void Decide(Empire empire, DeposedSovereign entry)
    {
        Kingdom core = empire.CoreKingdom;
        PersonView ruler = empire.EmperorPerson;
        SpecificClan clan = SpecificClanManager.Get(entry.clan_id);
        PersonView target = PersonView.Of(entry.actor_id, entry.identity_id);
        if (core?.data == null || clan == null || !ruler.Alive || !target.Alive || KingdomRulers.IsRuler(target) ||
            !SpecificClanManager.SameLineage(FactionPeople.ClanOf(ruler), SpecificClanManager.Get(entry.usurper_clan_id)))
        {
            LogService.LogInfo($"{Tag} {entry.dynasty}旧君 {(target.Exists ? target.Name : "-")} 不再定下场(已故、复位或新朝已易姓)");
            return;
        }
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(ruler);
        bool wise = grade == RulerQualitySystem.Grade.Wise, tyrant = grade == RulerQualitySystem.Grade.Tyrant;
        float temper = Rules.Temper(Rules.traits?.Keys.Where(ruler.HasTrait));
        bool rival = RivalCourt(empire, clan), abroad = KinAbroad(empire, clan);
        float chance = Rules.RegicideChance(wise, tyrant, temper, rival, abroad);
        bool slay = UnityEngine.Random.value < chance;
        string name = target.Name;
        LogService.LogInfo($"{Tag} {empire.GetEmpireName()} {ruler.Name} 定{entry.dynasty}旧君 {name} 的下场：弑之机会 {chance:0.00}" +
                           $"(资质 {grade}、性情 {temper:0.00}、另立朝廷 {rival}、宗室在外为君 {abroad}) → {(slay ? "弑之" : "善终")}");
        if (!slay) return;
        City seat = CityPeerageSystem.SeatOf(target.Identity);
        FactionPeople.Execute(target, string.Format(LM.Get("fallen_dynasty_cause_regicide"), ruler.Name), ruler);
        Record(core, empire, string.Format(LM.Get("fallen_dynasty_regicide"), ruler.Name, entry.dynasty, name), ruler);
        if (UnityEngine.Random.value < Rules.PurgeChance(wise, tyrant, temper, rival))
        {
            int killed = Purge(Living(clan), person => Within(person, core, empire), string.Format(LM.Get("fallen_dynasty_cause_usurp"), ruler.Name),
                ruler);
            if (killed > 0)
                Record(core, empire, string.Format(LM.Get("fallen_dynasty_purged_usurp"), ruler.Name, entry.dynasty, House(clan), killed), default);
        }
        if (entry.sovereign && seat != null) Succeed(empire, seat, clan, entry.dynasty, ruler);
    }

    // 二王后：旧君之后接得上食邑的(子孙在本朝)，年结照常承袭；接不上的另立本朝境内的宗室疏属奉祀
    private static void Succeed(Empire empire, City seat, SpecificClan clan, string dynasty, PersonView ruler)
    {
        CityPeerage peerage = CityPeerageSystem.Of(seat);
        if (peerage == null) return;
        PersonalClanIdentity holder = SpecificClanManager.getPerson(peerage.holder);
        if (holder?._specificClan != null && new FiefLine(empire, holder).FindHeir(holder, out _) != null) return;
        PersonalClanIdentity cadet = Living(clan)
            .Where(person => person.IsHeirPriority() && !CityPeerageSystem.Holds(person) && Within(person, empire.CoreKingdom, empire))
            .OrderBy(person => person.generation).ThenByDescending(person => person.age).ThenBy(person => person.id).FirstOrDefault();
        if (cadet == null) return;
        PersonView heir = PersonView.Of(cadet);
        string title = CityPeerageSystem.Grant(empire, seat, heir, PeeragesLevel.peerages_3, peerage.place);
        Record(empire.CoreKingdom, empire, string.Format(LM.Get("fallen_dynasty_successor_line"), ruler.Name, dynasty, heir.Name, title), heir);
    }

    // 前朝宗室在外另立了朝廷(另一帝国的皇族是这一姓)
    private static bool RivalCourt(Empire empire, SpecificClan clan) =>
        ModClass.EMPIRE_MANAGER.ToList().Any(other => other != empire && other?.data != null && !other.isRekt() && !other.IsArchived() &&
                                                      SpecificClanManager.SameLineage(other.EmpireSpecificClan, clan));

    // 宗室有人在本朝以外为君
    private static bool KinAbroad(Empire empire, SpecificClan clan) =>
        World.world.kingdoms.list.Any(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom.GetEmpire() != empire &&
                                                 SpecificClanManager.SameLineage(FactionPeople.ClanOf(kingdom.RulerPerson()), clan));

    #endregion

    #region 篡弑、民变入京：诛宗室、籍没

    private static void Seize(Empire empire, SpecificClan fallen, PersonView victor, PersonView former, string dynasty)
    {
        Kingdom core = empire.CoreKingdom;
        if (core?.data == null) return;
        string victorName = VictorName(victor, core);
        long seized = 0;
        // 京城：新君坐着的本国，加上旧君离位时所在的那一国(霸府受禅、争位之后旧京畿这时还没并进新君的镇)
        var capital = new HashSet<Kingdom> { core };
        if (former.Alive && former.Kingdom is { } court && empire.kingdoms_list.Contains(court)) capital.Add(court);
        bool InCapital(PersonalClanIdentity person) => PersonView.Of(person).Kingdom is { } realm && capital.Contains(realm);
        // 旧君刚在京城离位：籍没，当场弑之
        if (former.Alive)
        {
            string formerName = former.Name;
            seized += FactionPeople.Confiscate(former);
            FactionPeople.Execute(former, string.Format(LM.Get("fallen_dynasty_cause_seized_regicide"), victorName), victor);
            Record(core, empire, string.Format(LM.Get("fallen_dynasty_seized_regicide"), victorName, dynasty, formerName), victor);
        }
        // 在京的宗室：家产籍没入新朝国库，男丁见诛；在外为君的、流落别处的不受牵连
        List<PersonalClanIdentity> people = Living(fallen).Where(InCapital).ToList();
        foreach (PersonalClanIdentity person in people) seized += FactionPeople.Confiscate(PersonView.Of(person));
        int killed = Purge(people, InCapital, string.Format(LM.Get("fallen_dynasty_cause_seized"), victorName), victor);
        int money = (int)Math.Min(int.MaxValue, seized);
        if (money > 0) core.AddMoney(money, TreasuryCategory.RecoveredFunds);
        string house = House(fallen);
        if (killed > 0)
            Record(core, empire, string.Format(LM.Get("fallen_dynasty_seized_purge"), victorName, house, killed, money), default);
        else if (money > 0)
            Record(core, empire, string.Format(LM.Get("fallen_dynasty_seized_confiscate"), victorName, house, money), default);
    }

    // 民变流寇打进京城：在它手里的城里的宗室，男丁多半被杀，家财追赃入它的府库
    private static void Sack(SpecificClan fallen, Kingdom rebel, string dynasty)
    {
        PersonView chief = rebel.RulerPerson();
        string rebelName = chief.Alive ? chief.Name : rebel.GetKingdomName();
        List<PersonalClanIdentity> people = Living(fallen).Where(person => Within(person, rebel, null)).ToList();
        if (people.Count == 0) return;
        long seized = 0;
        foreach (PersonalClanIdentity person in people) seized += FactionPeople.Confiscate(PersonView.Of(person));
        string cause = string.Format(LM.Get("fallen_dynasty_cause_sacked"), rebelName);
        int killed = 0;
        foreach (PersonalClanIdentity person in people.Where(person => person.IsHeirPriority()))
        {
            if (UnityEngine.Random.value >= Rules.bandit_kill) continue;
            PersonView view = PersonView.Of(person);
            if (!view.Alive) continue;
            FactionPeople.Execute(view, cause, chief);
            killed++;
        }
        // 活下来的按支避祸改姓(见 LineageBook)
        LineageBook.OnPurgeSurvivors(people, person => Within(person, rebel, null), rebel);
        int money = (int)Math.Min(int.MaxValue, seized);
        if (money > 0) rebel.AddMoney(money, TreasuryCategory.RecoveredFunds);
        string house = House(fallen);
        if (killed > 0) Record(rebel, null, string.Format(LM.Get("fallen_dynasty_sacked"), rebelName, dynasty, house, killed, money), default);
        else if (money > 0) Record(rebel, null, string.Format(LM.Get("fallen_dynasty_sacked_loot"), rebelName, dynasty, house, money), default);
    }

    // 民变流寇：正在流窜的，或民间起事、哗变立的叛军还没收场的(见 RovingBands、LateDynasty.Commoner)
    private static bool Bandit(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        if (RovingBands.Roving(kingdom)) return true;
        if (!kingdom.IsLocalRebelling()) return false;
        string reason = kingdom.GetOrCreate().last_rebellion_cause?.reason_key;
        return !string.IsNullOrEmpty(reason) && (LateDynasty.Commoner(reason) || reason == "rebellion_reason_mutiny");
    }

    #endregion

    #region 打下来的(同族、异族)

    private static void Settle(SpecificClan fallen, Kingdom realm, Empire empire, PersonView victor, PersonView former, string dynasty, Fate fate,
        string fallenCulture)
    {
        if (realm?.data == null) return;
        List<PersonalClanIdentity> people = Living(fallen);
        if (people.Count == 0) return;
        string victorName = VictorName(victor, realm);
        // 亡国之君本人(被俘、不在别处为君)受封；不在了的封宗子
        bool himself = former.Alive && former.Identity != null && people.Contains(former.Identity);
        PersonalClanIdentity head = himself ? former.Identity : Chief(fallen, people);
        PersonView headView = PersonView.Of(head);
        string key = fate == Fate.ConqueredForeign
            ? himself ? "fallen_dynasty_enfeoffed_foreign_lord" : "fallen_dynasty_enfeoffed_foreign"
            : himself ? "fallen_dynasty_enfeoffed_conquest_lord" : "fallen_dynasty_enfeoffed_conquest";
        // 有恩赏爵位的帝国真封安乐公(同废帝受封，见 ImperialLegitimacyChallengeService.ForceGrantAnlePeerage，爵位挂在人身上、可承袭)；
        // 没有的(王国、不施行恩赏爵位的政体)只记封号
        bool granted = empire != null && ImperialLegitimacyChallengeService.ForceGrantAnlePeerage(headView, empire);
        string title = granted ? LM.Get(AnlePeerageKey) : ConquestTitle(realm, dynasty, fate, fallenCulture);
        string text = string.Format(LM.Get(key), victorName, dynasty, headView.Name, title);
        if (!granted) headView.Note(text);
        Record(realm, empire, text, headView);
        // 再看会不会清除
        float chance = fate == Fate.ConqueredForeign ? Rules.foreign_purge : Rules.kin_purge;
        if (UnityEngine.Random.value >= chance) return;
        int killed = Purge(people, person => Within(person, realm, empire), string.Format(LM.Get("fallen_dynasty_cause_conquest"), victorName),
            victor, head);
        if (killed == 0) return;
        Record(realm, empire, string.Format(LM.Get("fallen_dynasty_purged_conquest"), victorName, dynasty, House(fallen), killed), default);
    }

    // 封号：征服者或前朝有一方是华夏就照华夏的美号、恶号(同族安乐公、归命侯之类，异族昏德公、重昏侯之类)；别的文化称"某某公"
    private static string ConquestTitle(Kingdom realm, string dynasty, Fate fate, string fallenCulture)
    {
        string line = InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(realm));
        string fallenLine = CultureService.IsValidCulture(fallenCulture) ? InstitutionSystem.GetCultureLine(fallenCulture) : "";
        if (line == "Huaxia" || fallenLine == "Huaxia")
        {
            string[] titles = LM.Get(fate == Fate.ConqueredForeign ? "fallen_dynasty_titles_foreign" : "fallen_dynasty_titles_conquest")
                .Split(',').Select(title => title.Trim()).Where(title => title.Length > 0).ToArray();
            if (titles.Length > 0) return titles[UnityEngine.Random.Range(0, titles.Length)];
        }
        return GenericTitle(dynasty);
    }

    // "某某公"：单字国名补"国"(宋国公)，同爵称显示的规矩(见 ActorExtension.JoinRealmRank)
    private static string GenericTitle(string dynasty) =>
        LM.Has("fallen_dynasty_title_generic_rank")
            ? ActorExtension.JoinRealmRank(dynasty, LM.Get("fallen_dynasty_title_generic_rank"))
            : string.Format(LM.Get("fallen_dynasty_title_generic"), dynasty);

    // 前朝的文化：帝国解散时核心国多已残破，取不到的看帝国法理记的文化(核心实测"完颜亮灭宋"被当成同族、封号成了"宋公")
    private static string CultureOf(Empire empire)
    {
        string culture = empire?.CoreKingdom?.data == null || empire.CoreKingdom.isRekt() ? empire?.data?.ruling_culture : CompositeEmpireService.GetRulingCulture(empire);
        return CultureService.IsValidCulture(culture) ? culture : CultureService.GetEmpireDefaultCulture(empire) ?? "";
    }

    // 异族：与"受异族统治""夷狄"同一个判法(CultureService.SameKin，同天下的文化算同族)
    private static bool Foreign(string fallenCulture, Kingdom victor, Empire victorEmpire)
    {
        string culture = victorEmpire != null ? CompositeEmpireService.GetRulingCulture(victorEmpire) : CultureService.GetRealmCulture(victor);
        return CultureService.IsValidCulture(fallenCulture) && CultureService.IsValidCulture(culture) &&
               !CultureService.SameKin(fallenCulture, culture);
    }

    private static Kingdom Conqueror(Empire empire, SpecificClan fallen)
    {
        City capital = empire.CoreKingdom?.capital;
        if (capital?.data == null && fallen.capital_city_id > 0) capital = World.world.cities.get(fallen.capital_city_id);
        Kingdom holder = capital?.data == null || capital.isRekt() ? null : capital.kingdom;
        if (holder?.data == null || holder.isRekt() || holder.wild || holder == empire.CoreKingdom ||
            empire.kingdoms_list.Contains(holder)) return null;
        return holder;
    }

    #endregion

    #region 共用

    // 做过天下共主才封爵奉祀；没做过的记一笔日志(查"凭什么封"、"怎么没封")
    private static bool Sovereign(Empire empire, SpecificClan fallen)
    {
        if (TianxiaSystem.WasSovereign(empire, fallen)) return true;
        LogService.LogInfo($"{Tag} {empire.GetEmpireName()}({House(fallen)})未曾为天下共主，宗室不封爵奉祀");
        return false;
    }

    // 前朝之君：受禅、篡弑时是刚离位的那一位(本朝记录最后一页；新君已坐上，跳过他)，打下来的是帝国眼下的皇帝；要是前朝那一姓的
    private static PersonView FormerSovereign(Empire empire, SpecificClan fallen, long except)
    {
        PersonView emperor = empire.EmperorPerson;
        if (emperor.Alive && emperor.Id != except && OfHouse(fallen, emperor)) return emperor;
        List<EmpireCraftHistory> history = empire.data?.history;
        if (history == null) return default;
        for (int i = history.Count - 1; i >= 0; i--)
        {
            EmpireCraftHistory page = history[i];
            if (page == null || page.id <= 0 || page.id == except) continue;
            PersonView person = PersonView.Of(page.id, page.identity_id);
            return person.Alive && OfHouse(fallen, person) ? person : default;
        }
        return default;
    }

    // 刚离位的旧君：已不在位；或还挂着帝国里旧京畿那一国(霸府受禅、争位之战后旧京畿这时还没并进新君的镇，见 HegemonCourt.Usurp)
    private static bool Deposed(Empire empire, PersonView former)
    {
        if (!former.Alive) return false;
        Kingdom realm = KingdomRulers.RealmOf(former);
        return realm == null || realm != empire.CoreKingdom && empire.kingdoms_list.Contains(realm);
    }

    private static bool OfHouse(SpecificClan fallen, PersonView person) =>
        SpecificClanManager.SameLineage(FactionPeople.ClanOf(person), fallen);

    // 前朝宗室在世的(不算妾室、不算在位的君主)
    // 避祸改了姓还没复的支脉不在名单上(见 LineageBook.Hidden)
    private static List<PersonalClanIdentity> Living(SpecificClan fallen) => SpecificClanManager.LineageClans(fallen)
        .Where(clan => !LineageBook.Hidden(clan)).SelectMany(clan => clan.LivingPeople)
        .Where(person => person != null && person.is_alive && !person.is_concubine && !KingdomRulers.IsRuler(PersonView.Of(person)))
        .Distinct().ToList();

    // 宗子(同宗族分支认的宗子，见 ClanBranchSystem.GetChief)；宗子在别国为君或已不在的，取余下辈分最高、最年长的
    private static PersonalClanIdentity Chief(SpecificClan fallen, List<PersonalClanIdentity> people)
    {
        SpecificClan root = fallen.GetRootClan() ?? fallen;
        PersonalClanIdentity head = ClanBranchSystem.GetChief(root, ClanBranchSystem.LivingMembers(root));
        if (head != null && people.Contains(head)) return head;
        return people.Where(person => person.IsHeirPriority()).OrderBy(person => person.generation)
            .ThenByDescending(person => person.age).FirstOrDefault() ?? people.OrderByDescending(person => person.age).First();
    }

    // 诛宗室男丁：在处置者手里的(inside)，每人有机会逃脱(sure 不逃)
    private static int Purge(IEnumerable<PersonalClanIdentity> people, Func<PersonalClanIdentity, bool> inside, string cause, PersonView killer,
        PersonalClanIdentity sure = null)
    {
        int killed = 0;
        foreach (PersonalClanIdentity person in people.Where(person => person is { is_alive: true } && person.IsHeirPriority() && inside(person))
                     .ToList())
        {
            if (person != sure && UnityEngine.Random.value < Rules.escape) continue;
            PersonView view = PersonView.Of(person);
            if (!view.Alive) continue;
            FactionPeople.Execute(view, cause, killer);
            killed++;
        }
        // 活下来留在境内的，按支避祸改姓(见 LineageBook)
        LineageBook.OnPurgeSurvivors(people, inside, killer.Kingdom);
        return killed;
    }

    // 在处置者境内(本国或它帝国里的国)：流落境外的不受牵连
    private static bool Within(PersonalClanIdentity person, Kingdom realm, Empire empire)
    {
        Kingdom kingdom = PersonView.Of(person).Kingdom;
        return kingdom != null && (kingdom == realm || empire != null && empire.kingdoms_list.Contains(kingdom));
    }

    private static string House(SpecificClan clan) => clan?.GetRootClan()?.name ?? clan?.name ?? "";

    private static string VictorName(PersonView victor, Kingdom realm) =>
        !string.IsNullOrEmpty(victor.Name) ? victor.Name : realm?.GetKingdomName() ?? "";

    private static void Record(Kingdom realm, Empire empire, string text, PersonView person)
    {
        if (empire != null) EventRecorder.Record(empire, text, person);
        else if (realm != null) EventRecorder.Record(realm, text, person);
        LogService.LogInfo($"{Tag} {text}");
    }

    #endregion
}
