using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 义帝：异族王朝解体(见 ForeignCollapse)以后，打前朝旗号的几国共立一位前朝宗室。
//   · 没有名分的不称帝：解体出来的各国只称国、称王，先投打旗号的义军(结盟，同讨旧朝)；期限过了、旗号没了、义帝散了才放开(见 Nameless)；
//   · 立：同打一朝旗号的有 min_banners 国以上、另有别国肯奉，最强的一国(盟主)寻访前朝宗室，奉为天子，复前朝国号；找不到真宗室的或立一位冒名的。
//     打旗号的、投了义军的都奉，别国各看与盟主的交情，日后也还可以来奉。一个异族王朝之后至多立一回；
//   · 朝廷是一个真正的帝国，却没有城：天子寄居盟主都城(见 HegemonCourt.Lodged)。帝国图层上奉他的各国连成一片，写前朝国号；
//     王国图层各画各的，国名上方小字写所奉的国号。各国仍是自己打下来的国，自掌兵财外交，不纳贡、不改军府；
//   · 收场：盟主弑君或受禅，以自己的国号另立新朝，不服的脱离，弑君的还要为义帝发丧、起兵讨之；冒名的败露、宗室无人可继的，各自散去；
//   · 第一位死后谥"义"(宋义帝)，后继的照常定谥，败露的冒名者没有谥号。
// 朝廷没有实事可管，各种年结、积弊、权臣都不走(见 Empire.update)。
// 状态存 EmpireData.righteous_*，数在 LateDynastyRules.json 的 righteous 一节。每月一回，只在主线程
public static class RighteousEmperor
{
    private const string Tag = "[EmpireCraft][义帝]";
    public const string ShiKey = "rule_shihao_yi2";
    private static double _lastMonth = -1d;

    private static LateDynastyRules.RighteousRules Rules => LateDynastyRules.Config.righteous;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Usable(City city) => city?.data != null && !city.isRekt();

    #region 读

    public static bool Active(Empire empire) =>
        empire?.data != null && empire.data.righteous_at >= 0d && !empire.isRekt() && !empire.IsArchived();

    // 奉义帝的一国
    public static bool IsLord(Kingdom kingdom) =>
        Alive(kingdom) && kingdom.IsInEmpire() && kingdom.GetEmpire() is Empire empire && Active(empire) && kingdom != empire.CoreKingdom;

    private static List<Kingdom> Lords(Empire empire) =>
        empire.kingdoms_list.Where(member => IsLord(member) && member.cities?.Count > 0).ToList();

    // 异族王朝解体出来的一国，眼下没有名分称帝(见 EmpireFormationService、ImperialLegitimacyChallengeService)
    public static bool Nameless(Kingdom kingdom) => Rules.enabled && kingdom?.data != null && kingdom.GetOrCreate().shattered_at >= 0d;

    // 有城可寄居
    public static bool Hosted(Empire empire) => Active(empire) && Lords(empire).Count > 0;

    // 天子住的城：盟主的都城；盟主没了的，城最多的一国
    public static City SeatOf(Empire empire)
    {
        Kingdom patron = World.world?.kingdoms?.get(empire.data.righteous_patron_id);
        if (IsLord(patron) && patron.GetEmpire() == empire && Usable(patron.capital)) return patron.capital;
        return Lords(empire).Where(member => Usable(member.capital)).OrderByDescending(member => member.cities.Count).FirstOrDefault()?.capital;
    }

    // 第一位义帝的那一页
    public static bool IsFirst(Empire empire, EmpireCraftHistory reign) =>
        empire?.data != null && reign != null && empire.data.righteous_at >= 0d && !empire.data.righteous_exposed &&
        Same(reign, empire.data.righteous_first_identity, empire.data.righteous_first_actor);

    private static bool Same(EmpireCraftHistory reign, long identity, long actor) =>
        identity > 0 && reign.identity_id > 0 ? reign.identity_id == identity : actor > 0 && reign.id == actor;

    #endregion

    #region 每月

    public static void Tick()
    {
        if (World.world == null || ModClass.EMPIRE_MANAGER == null) return;
        double now = World.world.getCurWorldTime();
        if (_lastMonth >= 0d && now >= _lastMonth && Date.getMonthsSince(_lastMonth) < 1) return;
        _lastMonth = now;
        try
        {
            foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
                if (Active(empire)) Month(empire, now);
            if (Rules.enabled) Seek(now);
            Mourn();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} 结算失败: {exception.Message}\n{exception.StackTrace}");
        }
    }

    private static void Month(Empire empire, double now)
    {
        EmpireData data = empire.data;
        List<Kingdom> lords = Lords(empire);
        if (lords.Count == 0)
        {
            End(empire, "righteous_end_history", empire.GetEmpireName());
            return;
        }
        Kingdom patron = lords.FirstOrDefault(lord => lord.id == data.righteous_patron_id);
        if (patron == null)
        {
            patron = lords.OrderByDescending(lord => lord.GetNationalPower()).First();
            data.righteous_patron_id = patron.id;
        }
        if (!empire.HasEmperorPerson())
        {
            if (data.righteous_vacant_at < 0d || now < data.righteous_vacant_at) data.righteous_vacant_at = now;
            if (Date.getMonthsSince(data.righteous_vacant_at) >= Rules.vacancy_months) Succeed(empire, patron);
            return;
        }
        data.righteous_vacant_at = -1d;
        // 第一位已死的在这里定谥：朝廷没有城，不等今上年结时追谥
        Name(empire, data.history, data.righteous_first_identity, data.righteous_first_actor, data.righteous_exposed);
        // 各国替他打下、交来的城归盟主，朝廷不占地(占了地，各国就成了它的飞地)
        Vacate(empire, patron);
        Attend(empire);
        if (data.righteous_year_at >= 0d && now >= data.righteous_year_at && Date.getYearsSince(data.righteous_year_at) < 1) return;
        data.righteous_year_at = now;
        // 冒名的只看第一位：败露了就散
        if (data.righteous_fake && UnityEngine.Random.value < Rules.expose)
        {
            data.righteous_exposed = true;
            PersonView claimant = empire.EmperorPerson;
            End(empire, "righteous_exposed_history", PatronName(patron), claimant.Name, empire.GetEmpireName());
            return;
        }
        Gather(empire, patron);
        if (!patron.HasRulerPerson()) return;
        double total = lords.Sum(lord => (double)lord.GetNationalPower());
        float share = total <= 0d ? 1f : (float)(patron.GetNationalPower() / total);
        if (UnityEngine.Random.value < Rules.SeizeChance(Date.getYearsSince(data.righteous_at), share)) Seize(empire, patron, lords, share);
    }

    // 天子在盟主都城。君位检查也问(见 KingdomRulers.FoldIdle)
    public static void Attend(Empire empire)
    {
        if (!Active(empire) || !empire.HasEmperorPerson() || SeatOf(empire) is not City seat) return;
        PersonView emperor = empire.EmperorPerson;
        if (emperor.Alive && emperor.City != seat) emperor.MoveTo(seat);
    }

    private static string PatronName(Kingdom patron) => patron.HasRulerPerson() ? patron.RulerPerson().Name : patron.GetKingdomName();

    #endregion

    #region 立

    // 解体出来的各国：打旗号的招义军，凑够了就立；期限过了、没有旗号了、义帝散了的，各凭本事
    private static void Seek(double now)
    {
        var groups = new Dictionary<long, List<Kingdom>>();
        foreach (Kingdom kingdom in World.world.kingdoms.ToList())
        {
            if (!Alive(kingdom) || kingdom.GetOrCreate().shattered_at < 0d) continue;
            long court = kingdom.GetOrCreate().shattered_realm;
            if (!groups.TryGetValue(court, out var list)) groups[court] = list = new List<Kingdom>();
            list.Add(kingdom);
        }
        foreach (var group in groups)
        {
            var first = group.Value[0].GetOrCreate();
            long raised = group.Value.Max(state => state.GetOrCreate().shattered_righteous);
            if (raised >= 0)
            {
                if (!Active(ModClass.EMPIRE_MANAGER.get(raised))) Release(group.Value);
                continue;
            }
            Kingdom leader = group.Value.Where(state => Free(state) && Banner(state)).OrderByDescending(state => state.GetNationalPower()).FirstOrDefault();
            if (leader == null || now < first.shattered_at || Date.getYearsSince(first.shattered_at) >= Rules.window_years)
            {
                Release(group.Value);
                continue;
            }
            Enlist(leader, group.Value, group.Key);
            if (Date.getMonthsSince(first.shattered_at) >= Rules.delay_months && UnityEngine.Random.value < Rules.chance) TryRaise(group.Key, group.Value);
        }
    }

    private static void Release(IEnumerable<Kingdom> states)
    {
        foreach (Kingdom state in states)
        {
            var data = state.GetOrCreate();
            data.shattered_at = -1d;
            data.shattered_righteous = -1L;
        }
    }

    private static bool Banner(Kingdom state) =>
        !string.IsNullOrWhiteSpace(state.GetOrCreate().rebel_banner_name) && state.GetOrCreate().rebel_banner_clan_id >= 0;

    // 投义军：没有名分的各国与打旗号的结盟，同讨旧朝
    private static void Enlist(Kingdom leader, List<Kingdom> states, long courtId)
    {
        Kingdom court = World.world.kingdoms.get(courtId);
        foreach (Kingdom state in states)
        {
            if (state == leader || !Free(state) || state.hasAlliance() || state.isInWarWith(leader) || !RealmNamingSystem.IsHuaxia(state) ||
                UnityEngine.Random.value >= Rules.enlist * Rules.FollowChance(state.isOpinionTowardsKingdomGood(leader))) continue;
            Alliance army = leader.getAlliance();
            if (leader.hasAlliance()) army.join(state, true, true);
            else
            {
                army = World.world.alliances.newAlliance(leader, state);
                if (army == null) return;
                ModAllianceService.Mark(army);
                army.setName(string.Format(LM.Get("righteous_army_name"), leader.GetOrCreate().rebel_banner_name));
            }
            if (state.getAlliance() != army) continue;
            if (Alive(court))
                foreach (War war in leader.getWars().ToList())
                    if (!war.hasEnded() && war.isInWarWith(leader, court)) ZhouEraSystem.JoinSide(war, state, war.isAttacker(leader));
            string text = string.Format(LM.Get("righteous_enlist_history"), state.GetKingdomName(), leader.GetKingdomName(), leader.GetOrCreate().rebel_banner_name);
            EventRecorder.Record(state, text);
            TranslateHelper.LogEventMessage(text, state);
            LogService.LogInfo($"{Tag} {text}");
        }
    }

    // 立了以后，没奉他的各国还可以来奉
    private static void Gather(Empire empire, Kingdom patron)
    {
        foreach (Kingdom state in World.world.kingdoms.ToList())
        {
            if (!Alive(state) || state.GetOrCreate().shattered_righteous != empire.data.id || !Free(state) || state.isInWarWith(patron) ||
                !RealmNamingSystem.IsHuaxia(state) || UnityEngine.Random.value >= Rules.FollowChance(state.isOpinionTowardsKingdomGood(patron))) continue;
            Enter(empire, state);
            if (state.GetEmpire() != empire) continue;
            Say(empire, state.RulerPerson(), state, string.Format(LM.Get("righteous_follow_history"), state.GetKingdomName(), empire.GetEmpireName()));
        }
    }

    // 奉义帝：前朝国号归了天子，改用自己的封国名、地名
    private static void Enter(Empire empire, Kingdom lord)
    {
        ClearBanner(lord);
        lord.FinishedSelfPlot();
        empire.join(lord, pRecalc: false, pForce: true, pLegitimacyTransfer: true);
        if (lord.GetEmpire() == empire) ForeignCollapse.Independent(lord);
    }

    // 朝廷名下的城交给盟主，天子仍寄居
    private static void Vacate(Empire empire, Kingdom patron)
    {
        Kingdom court = empire.CoreKingdom;
        if (!(court.cities?.Count > 0)) return;
        KingdomTitle borrowed = court.GetMainTitle();
        foreach (City city in court.cities.ToList())
            if (Usable(city)) city.joinAnotherKingdom(patron);
        if (court.cities.Count > 0) return;
        court.setCapital(null);
        // 随城带来的王国法理也不留
        if (borrowed != null && court.GetMainTitle() == borrowed) court.RemoveMainTitle();
        World.world.zone_calculator?.dirtyAndClear();
    }

    private static bool Free(Kingdom kingdom) =>
        !kingdom.IsInEmpire() && kingdom.HasRulerPerson() && Usable(kingdom.capital) && kingdom.cities?.Count > 0 &&
        FeudalVassalService.GetOverlord(kingdom) == null && !Compatibility.AncientWarfareCompatibility.Owns(kingdom);

    private static void TryRaise(long courtId, List<Kingdom> states)
    {
        if (EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled() || SecessionGate.Forbids()) return;
        List<Kingdom> free = states.Where(Free).ToList();
        var banners = free.Where(Banner).GroupBy(state => state.GetOrCreate().rebel_banner_clan_id).Where(group => group.Count() >= Rules.min_banners)
            .OrderByDescending(group => group.Sum(state => (double)state.GetNationalPower())).FirstOrDefault();
        if (banners == null) return;
        SpecificClan house = SpecificClanManager.Get(banners.Key);
        string dynasty = banners.First().GetOrCreate().rebel_banner_name;
        if (house == null || RealmNamingSystem.NameInUse(dynasty, null)) return;
        // 盟主：最强的一国，得有都城以外的城(立国要借一座)；自己就是前朝之后的用不着另立
        Kingdom patron = banners.Where(state => state.cities.Count >= 2 &&
                !SpecificClanManager.SameLineage(FactionPeople.ClanOf(state.RulerPerson()), house))
            .OrderByDescending(state => state.GetNationalPower()).FirstOrDefault();
        if (patron == null) return;
        List<Kingdom> lords = free.Where(state => state != patron && !state.isInWarWith(patron) && RealmNamingSystem.IsHuaxia(state) &&
            (banners.Contains(state) || patron.hasAlliance() && state.getAlliance() == patron.getAlliance() || UnityEngine.Random.value < Rules.FollowChance(state.isOpinionTowardsKingdomGood(patron)))).ToList();
        foreach (Kingdom other in banners)
            if (other != patron && !lords.Contains(other)) lords.Add(other);
        // 没有别国肯奉，立了也不成局
        if (lords.Count == 0) return;
        PersonView heir = Heir(house);
        bool fake = !heir.Exists;
        if (fake)
        {
            if (UnityEngine.Random.value >= Rules.fake) return;
            heir = RoleRecruit.Rebel(patron.capital);
            if (!heir.Alive) return;
            // 冒前朝宗室的姓；记作手定的，不随本族改回去
            if (!string.IsNullOrWhiteSpace(house.name)) heir.SetSurname(house.name);
            if (heir.Identity != null) heir.Identity.custom_surname = true;
        }
        long coreId = patron.GetOrCreate().rebel_banner_core_id;
        Empire empire = Found(patron, lords, heir, dynasty, coreId, house, fake);
        if (empire == null) return;
        // 至多一回；奉不奉他，他在一天各国都没有名分称帝
        foreach (Kingdom state in states) state.GetOrCreate().shattered_righteous = empire.data.id;
        string names = string.Join(LM.Get("list_separator"), lords.Where(lord => lord.GetEmpire() == empire).Select(lord => lord.GetKingdomName()));
        Say(empire, empire.EmperorPerson, patron, string.Format(LM.Get("righteous_raise_history"), PatronName(patron), dynasty, empire.EmperorPerson.Name,
            patron.capital.GetCityName(), names));
        LogService.LogInfo($"{Tag} {PatronName(patron)} 立 {empire.EmperorPerson.Name}({(fake ? "冒名" : "真宗室")})，号 {dynasty}，奉者 {names}");
        Kingdom court = World.world.kingdoms.get(courtId);
        if (Alive(court) && !court.IsInSameEmpire(patron)) ForeignCollapse.March(Lords(empire), court);
    }

    // 前朝在世的宗室：男丁、成年的在先；在位、在官的不算
    internal static PersonView Heir(SpecificClan house)
    {
        PersonView best = default;
        foreach (PersonalClanIdentity person in KinRoster.Lineage(house))
        {
            if (person == null || !person.is_alive || !KinRoster.Male(person)) continue;
            PersonView view = PersonView.Of(person);
            if (!view.Alive || KingdomRulers.IsRuler(view) || view.InOffice) continue;
            if (view.Adult) return view;
            if (!best.Exists) best = view;
        }
        return best;
    }

    // 立国要有一座城：借盟主一座，立好当场还回去，天子住盟主都城(同 EmpirePartitionSystem.RaiseRoyal)
    private static Empire Found(Kingdom patron, List<Kingdom> lords, PersonView heir, string dynasty, long coreId, SpecificClan house, bool fake)
    {
        City throne = patron.capital;
        City seat = patron.cities.Where(city => Usable(city) && city != throne).OrderBy(city => city.getPopulationPeople()).FirstOrDefault();
        if (seat == null) return null;
        // 避祸改了姓的真宗室，复本姓
        if (!fake) LineageBook.Reclaim(heir.Identity?._specificClan);
        Kingdom court = KingdomFounding.Found(seat, heir);
        if (!Alive(court)) return null;
        if (court.capital != seat) court.setCapital(seat);
        CultureService.SetRealmCulture(court, CultureService.GetRealmCulture(patron));
        court.SetRegimeType(patron.GetOrCreate().regimeType);
        court.LoadRegime();
        court.SetSuccessionLaw(patron.GetSuccessionLaw());
        Empire empire = null;
        EmpireCore core = EmpireCoreManager.Get(coreId);
        bool vacant = core != null && !EmpireCoreManager.GetEmpires(core).Any(other => other != null && !other.IsArchived());
        Empire.ScriptedFoundingName = dynasty;
        try
        {
            if (court.HasRulerPerson() && SpecificClanManager.SameLineage(FactionPeople.ClanOf(court.RulerPerson()), house) != fake)
                empire = ModClass.EMPIRE_MANAGER.NewEmpire(court, allowCultureRival: true, forceNewCore: !vacant, suppressFoundingLog: true,
                    bindCore: vacant ? core : null);
        }
        finally { Empire.ScriptedFoundingName = null; }
        if (empire?.data == null)
        {
            LogService.LogWarning($"{Tag} {dynasty} 没立成");
            Return(patron, seat, throne);
            return null;
        }
        EmpireData data = empire.data;
        data.directPre = data.founding_prefix = "";
        data.name_source = RealmNamingSystem.SourceRebelBanner;
        empire.SetEmpireName(dynasty);
        PersonView emperor = empire.EmperorPerson;
        data.righteous_at = data.righteous_year_at = World.world.getCurWorldTime();
        data.righteous_patron_id = patron.id;
        data.righteous_fake = fake;
        data.righteous_first_actor = emperor.Id;
        data.righteous_first_identity = emperor.Identity?.id ?? -1L;
        lords.Insert(0, patron);
        foreach (Kingdom lord in lords)
            foreach (Kingdom other in lords)
                if (lord.id < other.id && lord.isInWarWith(other)) DiplomacyActions.EndWars(lord, other);
        foreach (Kingdom lord in lords) Enter(empire, lord);
        // 盟主没入成的，朝廷无处可寄：作罢，城还给盟主
        bool settled = patron.GetEmpire() == empire;
        if (settled) Vacate(empire, patron);
        Return(patron, seat, throne);
        if (!settled)
        {
            data.righteous_at = -1d;
            ModClass.EMPIRE_MANAGER.dissolveEmpire(empire, silent: true);
            return null;
        }
        Attend(empire);
        empire.recalculate();
        World.world.zone_calculator?.dirtyAndClear();
        return empire;
    }

    private static void Return(Kingdom patron, City seat, City throne)
    {
        if (!Alive(patron)) return;
        if (Usable(seat) && seat.kingdom != patron) seat.joinAnotherKingdom(patron);
        if (Usable(throne) && throne.kingdom == patron && patron.capital != throne) patron.setCapital(throne);
    }

    private static void ClearBanner(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        data.rebel_banner_name = "";
        data.rebel_banner_core_id = data.rebel_banner_clan_id = data.pretender_clan_id = -1L;
    }

    #endregion

    #region 继位、收场

    // 皇位空着没人接(朝廷没有城，王国那边的继位检查轮不到它)：盟主奉立储君，没有的再迎一位宗室；宗室没人了就散
    private static void Succeed(Empire empire, Kingdom patron)
    {
        SpecificClan house = empire.EmpireSpecificClan;
        PersonView heir = empire.CoreKingdom.GetHeirPerson();
        if (!heir.Exists || !heir.Alive || KingdomRulers.IsRuler(heir)) heir = house == null || empire.data.righteous_fake ? default : Heir(house);
        if (!heir.Exists || !KingdomRulers.Appoint(empire.CoreKingdom, heir) || !empire.HasEmperorPerson())
        {
            End(empire, "righteous_end_history", empire.GetEmpireName());
            return;
        }
        empire.data.righteous_vacant_at = -1d;
        Attend(empire);
        Say(empire, empire.EmperorPerson, patron, string.Format(LM.Get("righteous_successor_history"), PatronName(patron), empire.GetEmpireName(),
            empire.EmperorPerson.Name));
    }

    // 盟主自立：弑君或受禅
    private static void Seize(Empire empire, Kingdom patron, List<Kingdom> lords, float share)
    {
        PersonView emperor = empire.EmperorPerson, ruler = patron.RulerPerson();
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(ruler);
        bool slay = UnityEngine.Random.value < Rules.SlayChance(grade == RulerQualitySystem.Grade.Wise, grade == RulerQualitySystem.Grade.Tyrant);
        string dynasty = empire.GetEmpireName(), name = emperor.Name;
        bool first = !empire.data.righteous_exposed && (emperor.Identity != null && emperor.Identity.id == empire.data.righteous_first_identity ||
                                                       emperor.Id > 0 && emperor.Id == empire.data.righteous_first_actor);
        List<Kingdom> defiant = lords.Where(lord => lord != patron &&
            UnityEngine.Random.value < Rules.DefyChance(slay, lord.isOpinionTowardsKingdomGood(patron))).ToList();
        List<Kingdom> loyal = lords.Where(lord => lord != patron && !defiant.Contains(lord)).ToList();
        LogService.LogInfo($"{Tag} {ruler.Name}(国力占 {share:P0}) {(slay ? "弑" : "受禅")} {dynasty} {name}，不服 {defiant.Count} 国");
        string text = string.Format(LM.Get(slay ? "righteous_slay_history" : "righteous_abdicate_history"), ruler.Name, dynasty, name);
        if (slay) FactionPeople.Execute(emperor, string.Format(LM.Get("fallen_dynasty_cause_regicide"), ruler.Name), ruler);
        else if (first && emperor.Identity?._specificClan is { } clan)
        {
            // 逊位的还活着：日后死了再定谥(见 Mourn)
            clan.righteous_identity = emperor.Identity.id;
            clan.righteous_empire = empire.data.id;
        }
        Say(empire, ruler, patron, text);
        Dissolve(empire);
        if (!Alive(patron)) return;
        // 前朝的国号归了义帝，盟主用自己的
        Empire crowned;
        RealmNamingSystem.BarredName = dynasty;
        try { crowned = EmpireFormationService.Proclaim(patron, EmpireFormationRoute.Hegemony); }
        finally { RealmNamingSystem.BarredName = null; }
        // 称帝不成的仍是独立一国，各国也各自为政
        if (crowned != null)
            foreach (Kingdom lord in loyal)
                if (Alive(lord) && !lord.IsInEmpire()) crowned.join(lord, pForce: true);
        if (!slay) return;
        List<Kingdom> avengers = defiant.Where(lord => Alive(lord) && lord.HasRulerPerson()).OrderByDescending(lord => lord.GetNationalPower()).ToList();
        if (avengers.Count == 0) return;
        War war = DiplomacyHelpers.wars.newWar(avengers[0], patron, WarTypeLibrary.normal);
        if (war == null) return;
        foreach (Kingdom lord in avengers.Skip(1)) ZhouEraSystem.JoinSide(war, lord, attackerSide: true);
        string mourned = first ? dynasty + LM.Get(ShiKey) + LM.Get("emperor_suffix") : name;
        string call = string.Format(LM.Get("righteous_mourn_history"), string.Join(LM.Get("list_separator"), avengers.Select(lord => lord.GetKingdomName())),
            mourned, ruler.Name);
        EventRecorder.Record(avengers[0], call);
        TranslateHelper.LogMajor(call, avengers[0]);
    }

    // 散伙：各国照旧各自为政
    private static void End(Empire empire, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        Kingdom patron = World.world.kingdoms.get(empire.data.righteous_patron_id);
        Say(empire, empire.EmperorPerson, Alive(patron) ? patron : empire.CoreKingdom, text);
        LogService.LogInfo($"{Tag} {text}");
        Dissolve(empire);
    }

    private static void Dissolve(Empire empire)
    {
        Kingdom court = empire.CoreKingdom;
        List<Kingdom> lords = Lords(empire);
        empire.CloseCurrentReignRecord(fallen: true);
        Name(empire, empire.data.history, empire.data.righteous_first_identity, empire.data.righteous_first_actor, empire.data.righteous_exposed);
        long id = empire.data.id;
        ModClass.EMPIRE_MANAGER.dissolveEmpire(empire);
        Release(World.world.kingdoms.Where(state => Alive(state) && state.GetOrCreate().shattered_righteous == id).ToList());
        // 朝廷没有城：卸了君位，原版随后撤掉这一国
        if (Alive(court) && !(court.cities?.Count > 0) && court.HasRulerPerson()) KingdomRulers.Vacate(court);
        foreach (Kingdom lord in lords)
            if (Alive(lord) && !lord.IsInEmpire()) EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(lord, afterIndependence: true);
        World.world.zone_calculator?.dirtyAndClear();
    }

    // 第一位已死、还没定谥的，谥"义"
    private static bool Name(Empire empire, List<EmpireCraftHistory> history, long identity, long actor, bool exposed)
    {
        EmpireCraftHistory reign = exposed ? null : history?.LastOrDefault(page => page != null && Same(page, identity, actor));
        if (reign == null || !string.IsNullOrEmpty(reign.shihao_name) || PersonView.Of(actor, identity).Alive) return false;
        PosthumousNameGenerator.Assign(empire, reign, Verdict());
        string text = string.Format(LM.Get("righteous_name_history"), reign.emperor, PosthumousNameGenerator.ShiTitle(reign, empire));
        if (empire != null) empire.RecordHistory(directContent: text);
        TranslateHelper.LogEventMessage(text);
        return true;
    }

    public static PosthumousNameGenerator.Result Verdict() =>
        new() { shi = ShiKey, reason = "posthumous_reason_righteous", tone = PosthumousRules.ToneOf("义") };

    // 逊位以后才死的第一位义帝：朝廷早没了，谥号补进归档的史书
    private static void Mourn()
    {
        foreach (SpecificClan clan in SpecificClanManager._specificClans.ToArray())
        {
            if (clan == null || clan.righteous_identity <= 0) continue;
            if (SpecificClanManager.getPerson(clan.righteous_identity)?.is_alive == true) continue;
            if (ModClass.ALL_HISTORY_DATA.TryGetValue(clan.righteous_empire, out var history))
                Name(null, history, clan.righteous_identity, -1L, false);
            clan.righteous_identity = clan.righteous_empire = -1L;
        }
    }

    private static void Say(Empire empire, PersonView person, Kingdom realm, string text)
    {
        EventRecorder.Record(empire, text, person, realm);
        TranslateHelper.LogMajor(text, realm);
    }

    #endregion
}
