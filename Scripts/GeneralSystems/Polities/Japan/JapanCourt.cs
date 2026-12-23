using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 日本的朝廷(用户 2026-12-16)：
//   · 国号就用天下名，不带后缀；有将军时后面括号写某某幕府——日本(德川幕府)。幕府只用来分清是哪家政权；
//   · 日本没有帝国，不称帝：内部照旧是一个 Empire(朝廷、诸藩都在)，文字写"立朝廷、奉天皇"。君主立宪以后脱离华夏那一套，才称帝国；
//   · 天皇不是国王，主祭祀，是神道之首；政事归将军，没有幕府时归关白(见 MilitaryRegency)。办成"天皇亲政"的大政、倒幕成功、
//     大政奉还之后才亲政(EmpireData.imperial_rule、ShogunateDramaSystem.StageCourt)；亲政之后换了天皇而正统低落，政事又归了臣下；
//   · 万世一系：天皇家没有姓氏，不绝嗣(族中人少就从远支补)；
//   · 朝廷被打下来只是换一家幕府：天皇迁到胜者那里，胜者为将军(见 Rehouse)。天下没有日本之国能接的，天皇家留着，
//     日后日本再立朝廷仍奉这一家(见 SeatHouse)；
//   · 可以受华夏的册封、朝贡(见 MaySubmit)，国内照旧奉天皇；立宪以后自然脱离。
public static class JapanCourt
{
    private const string Tag = "[EmpireCraft][朝廷]";
    private const string Line = "Japan", Sphere = "Tenka", Meiji = "japan_meiji_restoration";

    // 天皇家在世的成年男子少于这个数就从远支补
    public const int MinimumHeirs = 2;
    // 亲政以后换了天皇，正统低于它，政事归还臣下
    public const int LapseLegitimacy = 40;

    private static bool _rehousing;

    // ───────── 判断 ─────────
    public static bool IsJapanese(Kingdom kingdom) => RealmNamingSystem.LineOf(kingdom) == Line;

    // 奉天皇的国：日本一系的君主国(立宪的也算)，不含原始部落与近代政体
    public static bool HasTenno(Empire empire)
    {
        if (empire?.data == null || empire.data.constitutional_economy?.is_republic == true) return false;
        Kingdom core = empire.CoreKingdom;
        RegimeType? regime = core?.data == null || core.isRekt() ? null : core.GetRegime()?.type;
        return regime.HasValue && RegimeManager.IsMonarchy(regime) && !RegimeManager.IsPrimitive(regime.Value) &&
               !PuppetStateSystem.IsPuppet(core) && IsJapanese(core);
    }

    // 立宪以前的朝廷：不算帝国，不称帝
    public static bool IsCourt(Empire empire) => HasTenno(empire) && !ConstitutionalSuccessionSystem.IsProtected(empire);

    public static bool IsCourt(Kingdom core) =>
        core?.data != null && !core.isRekt() && core.IsEmpire() && core.GetEmpire() is Empire empire && empire.CoreKingdom == core && IsCourt(empire);

    // 这一国立朝廷时写"立朝廷"而不写"称帝"
    public static bool FoundsCourt(Kingdom kingdom)
    {
        if (!IsJapanese(kingdom)) return false;
        RegimeType? regime = kingdom.GetRegime()?.type;
        return regime.HasValue && RegimeManager.IsMonarchy(regime) && !RegimeManager.IsPrimitive(regime.Value);
    }

    // 天皇亲政：奉诏亲政、大政奉还之后，或倒幕成功还没再开幕府
    public static bool DirectRule(Empire empire) =>
        empire?.data != null && (empire.data.imperial_rule || empire.data.shogunate_stage == ShogunateDramaSystem.StageCourt || Restored(empire));

    // 明治维新以后不再有幕府、关白
    private static bool Restored(Empire empire) => InstitutionSystem.IsEnacted(CultureService.GetRealmCulture(empire.CoreKingdom), Meiji);

    // 没有幕府时由关白执政(律令之制)
    public static bool WantsKampaku(Empire empire) =>
        IsCourt(empire) && empire.CoreKingdom.GetRegime()?.type == RegimeType.LvLing && !DirectRule(empire);

    // 可以受华夏册封朝贡；子天下(朝鲜、越南)的朝廷向主天下称藩也走这里(见 SubTianxia)
    public static bool MaySubmit(Kingdom court, Empire suzerain) =>
        suzerain?.data != null && suzerain.CoreKingdom != court && IsCourt(court) && RealmNamingSystem.IsHuaxia(suzerain) ||
        SubTianxia.MaySubmit(court, suzerain) || VassalCourt.MaySubmit(court, suzerain);

    // 自愿来朝：连诸藩在内国力远不如宗主
    public static bool WillingToSubmit(Kingdom court, Empire suzerain) =>
        MaySubmit(court, suzerain) && NationalPowerRules.IsWithinShare(court.GetEmpire().GetNationalPower(), suzerain.GetNationalPower(),
            NationalPowerRules.TributaryMaximumShare);

    // 受了册封：记一笔(见 KingdomExtension.JoinTakenAlliance)
    public static void OnInvested(Kingdom court, Empire suzerain)
    {
        if (!IsCourt(court) || !MaySubmit(court, suzerain)) return;
        Empire empire = court.GetEmpire();
        // 有将军的，受封为国王的是将军，天皇照旧在位
        PersonView shogun = MilitaryRegency.LeadingShogun(court);
        if (shogun.Alive)
        {
            Record(empire, string.Format(LM.Get("shogun_invested_history"), empire.GetEmpireFullName(), suzerain.GetEmpireFullName(),
                LM.Get("bakufu_shogun_title"), shogun.Name, empire.GetEmpireName()));
            shogun.Note(string.Format(LM.Get("personal_history_shogun_invested"), suzerain.GetEmpireFullName(), empire.GetEmpireName()),
                relatedActorId: suzerain.EmperorPerson.Id);
            return;
        }
        Record(empire, string.Format(LM.Get("tenno_invested_history"), empire.GetEmpireFullName(), suzerain.GetEmpireFullName(), empire.GetEmpireName()));
    }

    // ───────── 称呼 ─────────
    // 文字键：朝廷有专门说法(key_tenno)的先用，其余照西方称王的那一套
    public static string StyleKey(string key, Empire empire) =>
        IsCourt(empire) && LM.Has(key + "_tenno") ? key + "_tenno" : WesternTitles.KingKey(key, WesternTitles.StyledAsKingdom(empire));

    // 国号：天下名。剧本定下的、自定的不动；天下不是日本那一个的照旧规则(返回空)
    public static string RealmName(EmpireCore anyCore, Kingdom kingdom)
    {
        EmpireCore lead = TianxiaSystem.Lead(anyCore);
        if (TianxiaSystem.TianxiaId(lead) != Sphere) lead = TianxiaSystem.LeadOf(kingdom?.capital);
        if (TianxiaSystem.TianxiaId(lead) != Sphere) return "";
        return RealmNamingSystem.TianxiaBaseName(lead) ?? "";
    }

    public static string RealmName(Empire empire) =>
        !RealmNamingSystem.Enabled || !HasTenno(empire) || empire.data.name_source == RealmNamingSystem.SourceScenario
            ? "" : RealmName(EmpireCoreManager.Get(empire), empire.CoreKingdom);

    // 国号后面的"(某某幕府)"：只在有将军时写，取将军家的苗字，没有苗字取姓
    public static string ShogunateSuffix(EmpireData data)
    {
        if (data == null || data.military_regency != MilitaryRegency.Shogun || data.regent_clan_id < 0) return "";
        string house = PrehistoricClanSystem.HouseName(SpecificClanManager.Get(data.regent_clan_id));
        return string.IsNullOrWhiteSpace(house) ? "" : string.Format(LM.Get("shogunate_bracket"), house);
    }

    // 每月核对国号(见 EmpireCraftKingdomBehCheckKingdomType)。返回 false 照旧规则
    public static bool SyncName(Empire empire)
    {
        string name = RealmName(empire);
        if (name.Length == 0) return false;
        // 方位只在两朝并立时冠
        if (!empire.data.prefix_manual && EmpirePartitionSystem.Twin(empire) == null) empire.data.directPre = "";
        empire.SetEmpireName(name);
        return true;
    }

    // 皇室一栏：天皇家没有姓氏，写"万世一系"；别的国返回 null
    public static string HouseText(Empire empire) => HasTenno(empire) ? LM.Get("tenno_unbroken") : null;

    // 将军换了一家、没了将军：国号跟着改
    public static void RefreshName(Empire empire)
    {
        if (!HasTenno(empire) || string.IsNullOrWhiteSpace(empire.data.core_name)) return;
        string name = RealmName(empire);
        empire.SetEmpireName(name.Length > 0 ? name : empire.data.core_name, preserveEmpireType: true);
    }

    // ───────── 天皇家 ─────────
    // 天皇家的人只称名：记着天皇家的宗族，连同没有另立苗字的支脉(赐了姓、另有苗字的是臣下)
    public static bool IsHouse(SpecificClan clan)
    {
        for (int guard = 0; clan != null && guard < 8; guard++)
        {
            if (clan.tenno_house) return true;
            if (!string.IsNullOrEmpty(clan.shi)) return false;
            clan = clan.parent_clan_id > 0 ? SpecificClanManager.Get(clan.parent_clan_id) : null;
        }
        return false;
    }

    // 记作天皇家，在世的人改只称名
    private static void Mark(SpecificClan house)
    {
        if (house == null || house.tenno_house) return;
        house.tenno_house = true;
        house.royal_lineage = true;
        foreach (PersonalClanIdentity person in house.SnapshotPeople())
            if (person is { is_alive: true, is_main: true }) DropSurname(person);
        LogService.LogInfo($"{Tag} {house.name} 一族记作天皇家，只称名");
    }

    // 皇室与在位天皇自己的一支：另有苗字的支脉入承大统，也成了天皇家
    private static void MarkReigning(Empire empire)
    {
        SpecificClan house = empire.EmpireSpecificClan, own = RulerPersonText.ClanOf(empire.EmperorPerson);
        Mark(house);
        if (own != null && own != house && SpecificClanManager.SameLineage(own, house)) Mark(own);
    }

    private static void DropSurname(PersonalClanIdentity person)
    {
        if (KinRoster.OnMap(person))
        {
            person._actor.GetModName()?.SetName(person._actor);
            return;
        }
        if (!string.IsNullOrWhiteSpace(person.given_name)) person.name = person.given_name;
    }

    private static int Heirs(SpecificClan house) => SpecificClanManager._specificClans
        .Where(clan => clan != null && SpecificClanManager.SameLineage(clan, house))
        .SelectMany(clan => clan.SnapshotPeople())
        .Count(person => person != null && !person.is_concubine && person.is_main && person.sex == ActorSex.Male &&
                         person.age >= KinRoster.AdultAge && (KinRoster.Available(person) || KinRoster.OnMap(person)));

    // 不绝嗣：成年男子少了，族谱补记远支(早该寿终的老人不算数，见 KinRoster.Available)。返回补了没有
    public static bool EnsureLine(SpecificClan house, City seat)
    {
        if (house == null || seat?.data == null || seat.isRekt()) return false;
        bool added = false;
        for (int count = Heirs(house); count < MinimumHeirs; count++)
        {
            PersonalClanIdentity kinsman = VirtualGenealogySystem.RecordKinsman(house, seat, ActorSex.Male);
            if (kinsman == null) break;
            added = true;
        }
        if (added) house.extinct_since = -1d;
        return added;
    }

    public static void EnsureLine(Empire empire)
    {
        if (!HasTenno(empire)) return;
        if (EnsureLine(empire.EmpireSpecificClan, empire.CoreKingdom?.capital)) ConstitutionalSuccessionSystem.ForgetAlive(empire);
    }

    // 帝国每次更新调用，每月办一回
    private static readonly Dictionary<long, double> LastTend = new();
    private static object _world;

    public static void Tend(Empire empire)
    {
        if (empire?.data == null || World.world == null) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            LastTend.Clear();
        }
        double now = World.world.getCurWorldTime();
        if (LastTend.TryGetValue(empire.id, out double last) && now >= last && Date.getMonthsSince(last) < 1) return;
        LastTend[empire.id] = now;
        if (!HasTenno(empire)) return;
        MarkReigning(empire);
        EnsureLine(empire);
        Lapse(empire);
    }

    public static PersonView HighPriest(Religion religion) => HighPriest(religion, out _);

    // 神道之首：奉这一教的天皇(几个朝廷并立时取城多的)；朝廷亡于外族的，天皇家的家主仍主祭祀
    public static PersonView HighPriest(Religion religion, out Empire court)
    {
        court = null;
        if (religion?.data == null || ReligionFaith.Of(religion) != FaithType.Shinto || ModClass.EMPIRE_MANAGER == null) return default;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom?.religion == religion && HasTenno(empire) &&
                (court == null || empire.countCities() > court.countCities())) court = empire;
        if (court != null) return court.EmperorPerson;
        PersonalClanIdentity elder = WaitingHouse()?.LivingPeople.Where(person => person is { is_main: true, is_concubine: false, sex: ActorSex.Male })
            .OrderBy(person => RealisticAgeSystem.Overdue(person)).ThenBy(person => person.generation).ThenByDescending(person => person.age).FirstOrDefault();
        return elder == null ? default : PersonView.Of(elder);
    }

    // ───────── 亲政 ─────────
    public static bool CanProclaimRule(Empire empire) => IsCourt(empire) && !DirectRule(empire) && empire.EmperorPerson is { Alive: true, Adult: true };

    public static bool ProclaimRule(Empire empire)
    {
        if (!CanProclaimRule(empire)) return false;
        PersonView emperor = empire.EmperorPerson;
        string regent = empire.GetPowerfulMinisterPerson() is { Exists: true } minister ? minister.Name : "";
        StartRule(empire);
        MilitaryRegency.Dissolve(empire, null);
        empire.ResetPowerfulMinister();
        RefreshName(empire);
        Record(empire, regent.Length > 0
            ? string.Format(LM.Get("tenno_rule_history"), empire.GetEmpireName(), emperor.Name, regent)
            : string.Format(LM.Get("tenno_rule_plain_history"), empire.GetEmpireName(), emperor.Name));
        return true;
    }

    // 记作亲政(大政奉还也走这里，见 BakufuSystem)
    public static void StartRule(Empire empire)
    {
        if (empire?.data == null) return;
        empire.data.imperial_rule = true;
        empire.data.imperial_rule_emperor_id = IdentityOf(empire.EmperorPerson);
        empire.data.shogunate_stage = ShogunateDramaSystem.StageNormal;
        empire.data.shogunate_opened_clan_id = -1L;
    }

    private static void EndRule(Empire empire)
    {
        empire.data.imperial_rule = false;
        empire.data.imperial_rule_emperor_id = -1L;
    }

    private static long IdentityOf(PersonView person) => person.Identity?.id ?? person.Id;

    // 亲政的天皇身后，正统低落就守不住(明治维新以后不会)
    private static void Lapse(Empire empire)
    {
        if (!empire.data.imperial_rule || !IsCourt(empire) || !empire.HasEmperorPerson() || empire.Legitimacy >= LapseLegitimacy ||
            IdentityOf(empire.EmperorPerson) == empire.data.imperial_rule_emperor_id ||
            Restored(empire)) return;
        EndRule(empire);
        Record(empire, string.Format(LM.Get("tenno_rule_lapsed_history"), empire.GetEmpireName(), empire.EmperorPerson.Name));
        empire.TendMilitaryRegency(refresh: true);
    }

    // ───────── 打下来只换幕府 ─────────
    private static bool CanHost(Empire empire, Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom == empire.CoreKingdom || !kingdom.hasCapital() ||
            kingdom.cities.Count <= 0 || !kingdom.HasRulerPerson() || !FoundsCourt(kingdom)) return false;
        Empire own = kingdom.GetEmpire();
        return own == null || own == empire || own.isRekt() || own.IsArchived();
    }

    // 朝廷的城丢光了：先归占了京城的日本之国，没有就归日本最强的一国(成员国在先)
    private static Kingdom FindHost(Empire empire)
    {
        Kingdom victor = empire.OriginalCapital?.data != null && !empire.OriginalCapital.isRekt() ? empire.OriginalCapital.kingdom : null;
        if (CanHost(empire, victor)) return victor;
        return World.world.kingdoms.list.Where(kingdom => CanHost(empire, kingdom))
            .OrderByDescending(kingdom => kingdom.GetEmpire() == empire).ThenByDescending(kingdom => kingdom.cities.Count)
            .ThenByDescending(kingdom => kingdom.countTotalWarriors()).FirstOrDefault();
    }

    // 中央没了城、或整个没了：天皇迁到接手的那一国，朝廷接着在。返回 false 照旧处置(另选中央或解散)
    public static bool TryRehouse(Empire empire)
    {
        if (_rehousing || ModClass.IS_CLEAR || World.world == null || empire?.data == null || empire.IsArchived()) return false;
        Kingdom core = empire.CoreKingdom;
        if (core == null || !core.isRekt() && core.cities.Count > 0) return false;
        // 中央已经没了的取不到文化，按天皇家认
        if (empire.EmpireSpecificClan?.tenno_house != true || empire.data.constitutional_economy?.is_republic == true) return false;
        Kingdom host = FindHost(empire);
        if (host == null || !Rehouse(empire, host)) return false;
        // 同朝之后，接手者与诸藩之间的仗了结
        foreach (War war in host.getWars().ToList())
            if (war != null && !war.hasEnded() && war.getMainAttacker() is Kingdom attacker && war.getMainDefender() is Kingdom defender &&
                attacker.GetEmpire() == empire && defender.GetEmpire() == empire)
                World.world.wars.endWar(war, WarWinner.Peace);
        return true;
    }

    // 打赢了朝廷的：接手朝廷、开新幕府。胜者本是皇族的照旧即位
    public static bool TakesOver(Empire empire, Kingdom winner)
    {
        if (_rehousing || empire?.data == null || winner?.data == null) return false;
        // 城破时已经迁过去了(见 TryRehouse)，战胜结算不再换一回
        if (empire.CoreKingdom == winner) return HasTenno(empire);
        Empire own = winner.GetEmpire();
        if (own != null && own != empire && !own.isRekt() && !own.IsArchived()) return false;
        if (!FoundsCourt(winner) || !winner.hasCapital() || !IsCourt(empire) && empire.EmpireSpecificClan?.tenno_house != true || empire.data.constitutional_economy?.is_republic == true) return false;
        if (SpecificClanManager.SameLineage(RulerPersonText.ClanOf(winner.RulerPerson()), empire.EmpireSpecificClan)) return false;
        return Rehouse(empire, winner);
    }

    private static bool Rehouse(Empire empire, Kingdom host)
    {
        _rehousing = true;
        Actor lord = null;
        bool fresh = false;
        try
        {
            string before = empire.GetEmpireFullName();
            SpecificClan house = empire.EmpireSpecificClan;
            Mark(house);
            bool ownKin = SpecificClanManager.SameLineage(RulerPersonText.ClanOf(host.RulerPerson()), house);
            lord = KingdomRulerSummon.Take(host, null, out fresh);
            if (lord == null) return false;
            // 将军家自己接过去的：幕府没换，只是朝廷搬了地方
            bool sameHouse = !ownKin && MilitaryRegency.KindOf(empire) == MilitaryRegency.Shogun &&
                             SpecificClanManager.SameLineage(lord.GetSpecificClan(), SpecificClanManager.Get(empire.data.regent_clan_id));
            EnsureLine(house, host.capital);
            ConstitutionalSuccessionSystem.ForgetAlive(empire);
            if (!empire.MoveCourtTo(host, ownKin)) return false;
            if (!ownKin)
            {
                EndRule(empire);
                empire.data.shogunate_stage = ShogunateDramaSystem.StageNormal;
                empire.data.shogunate_opened_clan_id = -1L;
                bool installed = MilitaryRegency.InstallVictor(empire, lord, MilitaryRegency.Shogun);
                if (host.GetRegime()?.type != RegimeType.Bakufu)
                {
                    InstitutionSystem.ChangeRegimeForTransition(empire, RegimeType.Bakufu);
                    InstitutionSystem.SyncEnactedNodeForRegime(empire, RegimeType.Bakufu);
                }
                if (installed && !sameHouse) DynasticCycleSystem.OnDynastyChanged(empire, false);
            }
            RefreshName(empire);
            string tenno = empire.EmperorPerson.Exists ? empire.EmperorPerson.Name : LM.Get("bakufu_emperor");
            Record(empire, sameHouse
                ? string.Format(LM.Get("tenno_moved_history"), before, tenno, host.capital.GetCityName())
                : ownKin
                ? string.Format(LM.Get("tenno_rehoused_kin_history"), before, tenno, host.capital.GetCityName())
                : string.Format(LM.Get("tenno_rehoused_history"), before, lord.getName(), tenno, empire.GetEmpireFullName()));
            return true;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} 朝廷易主失败: {exception}");
            return empire.CoreKingdom == host;
        }
        finally
        {
            _rehousing = false;
            // 立为将军的留着(不再是君主)，没立成的并回人口
            if (lord != null && empire.data.powerful_minister_id != lord.getID()) KingdomRulerSummon.Release(lord, fresh);
        }
    }

    // ───────── 再立朝廷仍奉旧主 ─────────
    // 眼下没有朝廷、却还在的天皇家
    private static SpecificClan WaitingHouse()
    {
        SpecificClan house = SpecificClanManager._specificClans.Where(clan => clan != null && clan.tenno_house)
            .OrderByDescending(clan => clan.empire_fall_timestamp).FirstOrDefault();
        if (house == null) return null;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && !empire.isRekt() && !empire.IsArchived() && SpecificClanManager.SameLineage(empire.EmpireSpecificClan, house)) return null;
        return house;
    }

    // 立朝廷以前(EmpireManager.NewEmpire)：天皇家还在，请天皇坐这一国的君位，原来的君主退下来等着执政。返回让位的那位，没换人返回 null
    public static Actor SeatHouse(Kingdom kingdom, out bool fresh)
    {
        fresh = false;
        if (!FoundsCourt(kingdom) || kingdom.capital == null || kingdom.GetOrCreate().scenario_monarchy ||
            kingdom.GetRegime()?.type is not (RegimeType.LvLing or RegimeType.Bakufu)) return null;
        SpecificClan house = WaitingHouse();
        if (house == null || SpecificClanManager.SameLineage(RulerPersonText.ClanOf(kingdom.RulerPerson()), house)) return null;
        EnsureLine(house, kingdom.capital);
        Actor tenno = ConstitutionalSuccessionSystem.SelectHeir(house, null);
        if (tenno == null) return null;
        Actor lord = KingdomRulerSummon.Take(kingdom, null, out fresh);
        if (lord == null || lord == tenno || !lord.isAdult())
        {
            KingdomRulerSummon.Release(lord, fresh);
            return null;
        }
        Kingdom former = KingdomRulers.RealmOf(tenno);
        if (former != null && former != kingdom) KingdomRulers.Vacate(former);
        KingdomRulers.Vacate(kingdom);
        tenno.joinCity(kingdom.capital);
        tenno.setKingdom(kingdom);
        if (KingdomRulers.Appoint(kingdom, tenno)) return lord;
        LogService.LogWarning($"{Tag} {kingdom.GetKingdomName()} 奉天皇不成，{lord.getName()} 仍为君主");
        KingdomRulers.Appoint(kingdom, lord);
        return null;
    }

    // 朝廷立好了：让位的君主执政
    public static void OnFounded(Empire empire, Actor lord, bool fresh)
    {
        try
        {
            if (HasTenno(empire)) MarkReigning(empire);
            if (lord == null) return;
            if (MilitaryRegency.InstallVictor(empire, lord))
            {
                RefreshName(empire);
                Record(empire, string.Format(LM.Get("tenno_seated_history"), lord.getName(), empire.EmperorPerson.Name, empire.GetEmpireFullName()));
            }
            else KingdomRulerSummon.Release(lord, fresh);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} 立朝廷善后失败: {exception.Message}");
        }
    }

    private static void Record(Empire empire, string content)
    {
        LogService.LogInfo($"{Tag} {content}");
        empire.RecordHistory(directContent: content, kingdomId: empire.CoreKingdom?.id ?? -1L);
        TranslateHelper.LogEventMessage(content, empire.CoreKingdom);
    }
}
