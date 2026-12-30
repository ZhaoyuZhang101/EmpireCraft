using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

public static class ImperialLegitimacyChallengeService
{
    private const string AnlePeerageKey = "tang_honorary_anle_gong";

    public static bool TryFindTarget(Kingdom kingdom, out Empire target)
    {
        target = null;
        if (kingdom == null || kingdom.isRekt() || !kingdom.HasRulerPerson() ||
            kingdom.IsInEmpire() || kingdom.IsEmpire() || kingdom.hasEnemies() ||
            kingdom.GetMoney() < 0 || AncientWarfareCompatibility.BlocksEmpireFormation(kingdom) ||
            EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled()) return false;
        // 现代政体没有僭越称帝：政权只能组建政府(见 ModernStateFormationSystem)
        if (kingdom.GetRegime()?.type == RegimeType.Modern || StateModernization.IsModernPower(kingdom)) return false;
        // 别国的从属(附庸、朝贡国、属地、傀儡)不僭越称帝(见 EmpireFormationService.IsSubject)
        if (EmpireFormationService.IsSubject(kingdom)) return false;
        // 战国的周诸侯仍奉王室，只称王不称帝；王畿只剩几城，按国力比较人人都能压倒它(王室亡了才各自独立)
        if (ZhouEraSystem.IsDetachedVassal(kingdom)) return false;
        // 异族王朝解体出来的各国没有名分(见 RighteousEmperor.Nameless)
        if (RighteousEmperor.Nameless(kingdom)) return false;
        // 共主朝廷还没进藩镇割据，国力再强也先只称王(见 EmpireFormationService.StandingCourt)
        if (EmpireFormationService.StandingCourt(kingdom) != null) return false;
        // 乱世里国势撑不起帝号的也不争(见 ThroneClaims)
        if (ThroneClaims.Short(kingdom)) return false;
        // 原始政体的部落不僭越称帝(用户 2026-10-26 选"部落不再是帝国")：只能打赢收部结成部落联盟(见 TribalFissionService.Incorporate)。
        // 以前每个部落本来就是帝国(上面 IsEmpire 挡下)，如今是国，同文化出了部落联盟就会来争正统
        if (TribalFissionService.IsTribal(kingdom)) return false;
        // 周制下一个文化只有一个正统核心：同文化之国不能另立帝国与周室争正统，只能受封为诸侯
        if (ZhouEraSystem.BlocksRivalEmpire(kingdom)) return false;
        // 万世一系：已有天皇在位，别家不另立天皇争正统
        if (ConstitutionalSuccessionSystem.BlocksRivalThrone(kingdom)) return false;
        // 剧本世界里教宗国不僭越称帝(见 PapacySystem.ScenarioSeeBarred)
        if (PapacySystem.ScenarioSeeBarred(kingdom)) return false;
        if (!kingdom.HasMainTitle() && !kingdom.GetControlledTitle().Any()) return false;

        string culture = CultureService.GetRealmCulture(kingdom);
        if (!CultureService.IsValidCulture(culture) || ModClass.EMPIRE_MANAGER == null) return false;
        List<Empire> sameCultureEmpires = ModClass.EMPIRE_MANAGER
            // 只称王的藩国朝堂没有帝号可争，也不占同文化帝国的名额
            .Where(empire => IsActiveEmpire(empire) && !VassalCourt.IsCourt(empire) &&
                             string.Equals(CultureService.GetEmpireDefaultCulture(empire), culture,
                                 StringComparison.Ordinal))
            .ToList();
        // 本文化已有的帝国到了上限(模组设置，默认两个)就不能再僭越称帝
        if (sameCultureEmpires.Count < 1 || sameCultureEmpires.Count >= Math.Max(1, ModClass.SAME_CULTURE_EMPIRE_LIMIT)) return false;

        // 几个帝国并立时，挑接壤、国力不如自己、没在别的正统之争里的那个里最强的(帝国正在打仗也可以趁机发起)
        double power = kingdom.GetNationalPower();
        foreach (Empire incumbent in sameCultureEmpires.OrderByDescending(empire => empire.GetNationalPower()))
        {
            if (incumbent.data.legitimacy_rivalry_recognized) continue;
            // 近代国家没有帝号可去、天命可争
            if (StateModernization.IsModernPower(incumbent.CoreKingdom)) continue;
            // 够不着的不挑(见 WarReach)：先立了帝国再开不成战，又得把它解散
            if (!WarReach.Reachable(kingdom, incumbent.CoreKingdom)) continue;
            if (!ImperialLegitimacyRules.CanChallenge(power, incumbent.GetNationalPower(), sameCultureEmpires.Count,
                    !kingdom.IsInEmpire(), SharesLandBorder(kingdom, incumbent))) continue;
            target = incumbent;
            return true;
        }
        return false;
    }

    private static bool SharesLandBorder(Kingdom challenger, Empire incumbent)
    {
        if (challenger == null || challenger.isRekt() || challenger.cities == null || incumbent == null) return false;
        foreach (City city in challenger.cities)
        {
            if (city != null && city.kingdom == challenger && SharesLandBorder(city, incumbent)) return true;
        }
        return false;
    }

    private static bool SharesLandBorder(Empire challenger, Empire incumbent)
    {
        if (challenger == null || incumbent == null || challenger == incumbent) return false;
        foreach (City city in EmpireMembershipService.EnumerateCities(challenger))
            if (SharesLandBorder(city, incumbent)) return true;
        return false;
    }

    private static bool SharesLandBorder(City city, Empire incumbent)
    {
        if (city == null || city.isRekt() || city.zones == null) return false;
        // 读取当前区域归属，避免城市易主后旧邻国缓存仍判定接壤；四向相邻才有共同边界。
        foreach (TileZone zone in city.zones)
        {
            if (zone == null || zone.city != city || zone.neighbours == null) continue;
            foreach (TileZone neighbour in zone.neighbours)
            {
                City neighbouringCity = neighbour?.city;
                if (neighbouringCity != null && neighbouringCity != city && !neighbouringCity.isRekt() &&
                    EmpireMembershipService.BelongsTo(incumbent, neighbouringCity.kingdom))
                    return true;
            }
        }
        return false;
    }

    public static bool CanChallenge(Actor actor)
    {
        return actor != null && !actor.isRekt() && KingdomRulers.IsRulerOf(PersonView.Of(actor), actor.kingdom) &&
               !Decisions.Schemes.Busy(actor) && TryFindTarget(actor.kingdom, out _);
    }

    public static bool CanContinueChallenge(Actor actor)
    {
        return actor != null && !actor.isRekt() && KingdomRulers.IsRulerOf(PersonView.Of(actor), actor.kingdom) &&
               TryFindTarget(actor.kingdom, out _);
    }

    public static bool StartChallenge(Actor actor)
    {
        Kingdom kingdom = actor?.kingdom;
        if (kingdom == null || !KingdomRulers.IsRulerOf(PersonView.Of(actor), kingdom) || !TryFindTarget(kingdom, out Empire incumbent))
            return false;

        bool contestsIncumbentCore = EmpireFormationService.GetSeatCoreEmpire(kingdom) == incumbent;
        // 挑战称帝不走复国、攀附同姓；握着哪个帝国法理的首府或过半城、名字又没人在用的，以它为号(见 RealmNamingSystem.Founding)
        Empire challenger;
        RealmNamingSystem.BeginChallengeFounding();
        try
        {
            // 冻结法理：不是和对手争同一个帝国法理的，按常规绑(空着的接手，占着才另立)，不把别的帝国法理里的法理另记一份
            challenger = ModClass.EMPIRE_MANAGER.NewEmpire(kingdom, allowCultureRival: true,
                forceNewCore: contestsIncumbentCore || !ModClass.KINGDOM_TITLE_FREEZE);
        }
        finally
        {
            RealmNamingSystem.EndChallengeFounding();
        }
        if (challenger == null) return false;
        MarkRivalry(challenger, incumbent, challengerIsClaimant: true);
        if (contestsIncumbentCore)
        {
            EmpireCore falseCore = EmpireCoreManager.Get(challenger);
            if (falseCore != null) falseCore.false_core_against_empire_id = incumbent.id;
        }

        War war = DiplomacyHelpers.wars.newWar(challenger.CoreKingdom, incumbent.CoreKingdom,
            WarTypeLibrary.normal);
        if (war == null)
        {
            ClearRivalry(challenger);
            ClearRivalry(incumbent);
            ModClass.EMPIRE_MANAGER.dissolveEmpire(challenger);
            return false;
        }

        war.SetEmpireWarType(EmpireWarType.去帝号, nanoObject: incumbent);
        war.InitializeLegitimacyChallenge(challenger, incumbent);
        foreach (Kingdom member in challenger.kingdoms_list.ToList())
            if (member != null && member != challenger.CoreKingdom && !member.isRekt()) war.joinAttackers(member);
        foreach (Kingdom member in incumbent.kingdoms_list.ToList())
            if (member != null && member != incumbent.CoreKingdom && !member.isRekt()) war.joinDefenders(member);

        RecordDeclaration(challenger, incumbent, PersonView.Of(actor), incumbent.EmperorPerson);
        return true;
    }

    // 僭越称帝：与主法理所在核心的现存帝国并立，互为正统对手(先不开战)；
    // 天命在称帝路线的初始值(CompleteFormation 刚定下)上打折扣，见 EmpireFormationService.GetUsurpationMandate
    public static void DeclareUsurpation(Empire usurper, Empire incumbent)
    {
        if (!IsActiveEmpire(usurper) || !IsActiveEmpire(incumbent) || usurper == incumbent || VassalCourt.IsCourt(incumbent)) return;
        MarkRivalry(usurper, incumbent, challengerIsClaimant: true);
        EmpireCore falseCore = EmpireCoreManager.Get(usurper);
        if (falseCore != null) falseCore.false_core_against_empire_id = incumbent.id;
        usurper.data.Mandate = EmpireFormationService.GetUsurpationMandate(usurper.data.Mandate);
        string content = string.Format(LM.Get(JapanCourt.StyleKey("history_usurpation_declared", usurper)),
            RulerPersonText.NameOr(usurper.EmperorPerson, usurper.GetEmpireFullName()), usurper.GetEmpireFullName(),
            incumbent.GetEmpireFullName());
        usurper.RecordHistory(directContent: content, actorId: usurper.EmperorPerson.Id,
            kingdomId: usurper.CoreKingdom?.id ?? -1L);
        incumbent.RecordHistory(directContent: content, actorId: usurper.EmperorPerson.Id,
            kingdomId: usurper.CoreKingdom?.id ?? -1L);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, usurper.CoreKingdom);
    }

    // 互为正统对手且领土接壤的两个帝国：较强的一方(双方之间没有战争时)可以发起正统之争。
    public static bool TryStartRivalryWar(Empire empire)
    {
        if (!IsActiveEmpire(empire) || !empire.data.legitimacy_rivalry_recognized) return false;
        Empire rival = ModClass.EMPIRE_MANAGER?.get(empire.data.legitimacy_rival_empire_id);
        if (!AreRecognizedRivals(empire, rival)) return false;
        Kingdom core = empire.CoreKingdom;
        Kingdom rivalCore = rival.CoreKingdom;
        if (core == null || rivalCore == null || core.isRekt() || rivalCore.isRekt()) return false;
        if (core.isInWarWith(rivalCore) || core.GetMoney() < 0) return false;
        // 近代国家之间不再为帝号开战(要统一走统一战争，见 NationalUnification)
        if (StateModernization.IsModernPower(core) || StateModernization.IsModernPower(rivalCore)) return false;
        if (empire.GetNationalPower() <= rival.GetNationalPower()) return false;
        if (!SharesLandBorder(empire, rival)) return false;
        if (UnityEngine.Random.value > RivalryWarChance) return false;

        // 先集结再开战(见 WarMuster)：下面的善后留到真开战那一刻
        void Begun(War war)
        {
            war.SetEmpireWarType(EmpireWarType.去帝号, nanoObject: rival);
            war.InitializeLegitimacyChallenge(empire, rival);
            foreach (Kingdom member in empire.kingdoms_list.ToList())
                if (member != null && member != core && !member.isRekt()) war.joinAttackers(member);
            foreach (Kingdom member in rival.kingdoms_list.ToList())
                if (member != null && member != rivalCore && !member.isRekt()) war.joinDefenders(member);
            RecordDeclaration(empire, rival, empire.EmperorPerson, rival.EmperorPerson);
        }
        if (!WarMuster.Declare(core, rivalCore, EmpireWarType.去帝号, announce: false, after: Begun, gate: WarMuster.Gate.Law)) return false;
        return true;
    }

    private const float RivalryWarChance = 0.1f;

    // 分立的两朝互为正统对手(见 EmpirePartitionSystem)：claimant 是分出来的一朝；war 为真时当即开战
    public static void DeclareDynasticRivals(Empire claimant, Empire incumbent, bool war)
    {
        if (!IsActiveEmpire(claimant) || !IsActiveEmpire(incumbent) || claimant == incumbent) return;
        MarkRivalry(claimant, incumbent, challengerIsClaimant: true);
        // 没有城的朝廷打不了头阵，由供着天子的那一镇出面(见 HegemonCourt.Frontman)
        Kingdom core = HegemonCourt.Frontman(claimant);
        Kingdom rivalCore = HegemonCourt.Frontman(incumbent);
        if (!war || core.isInWarWith(rivalCore)) return;
        War started = DiplomacyHelpers.wars.newWar(core, rivalCore, WarTypeLibrary.normal);
        if (started == null) return;
        started.SetEmpireWarType(EmpireWarType.去帝号, nanoObject: incumbent);
        started.InitializeLegitimacyChallenge(claimant, incumbent);
        foreach (Kingdom member in claimant.kingdoms_list.ToList())
            if (member != null && member != core && !member.isRekt() && !HegemonCourt.IsLodgedCourt(member)) started.joinAttackers(member);
        foreach (Kingdom member in incumbent.kingdoms_list.ToList())
            if (member != null && member != rivalCore && !member.isRekt() && !HegemonCourt.IsLodgedCourt(member)) started.joinDefenders(member);
    }

    public static bool AreRecognizedRivals(Empire first, Empire second)
    {
        if (!IsActiveEmpire(first) || !IsActiveEmpire(second) || first == second) return false;
        return first.data.legitimacy_rivalry_recognized && second.data.legitimacy_rivalry_recognized &&
               first.data.legitimacy_rival_empire_id == second.id &&
               second.data.legitimacy_rival_empire_id == first.id;
    }

    // 得天下者得正统：伪核心针对的正统帝国已经不在(被别的方式灭掉、解散)，正规核心也没有别的帝国据有，
    // 而僭越者占据了正规核心过半城池时，伪核心销毁、由它接管正规核心(同打赢正统之战)。
    // 以前只能靠打赢"去帝号"之战转正，正统帝国另外亡了就永远是伪法理，占满全图也一样。
    // 每年(ConstitutionalEconomySystem 年度结算)查一次
    public static bool TryLegitimizeFalseCore(Empire empire)
    {
        if (!IsActiveEmpire(empire)) return false;
        EmpireCore falseCore = EmpireCoreManager.Get(empire);
        if (falseCore == null || falseCore.false_core_against_empire_id <= 0 ||
            EmpireCoreManager.GetLegitimateEmpire(falseCore) != null) return false;
        EmpireCore lawful = FindLawfulCore(empire, falseCore);
        if (lawful == null || EmpireCoreManager.GetEmpires(lawful)
                .Any(other => other != null && other != empire && !other.IsArchived() && !other.isRekt()))
            return TryEstablishFalseCore(empire, falseCore, lawful);
        List<City> cities = EmpireCoreManager.GetCities(lawful);
        if (cities.Count == 0 || cities.Count(city => Holds(empire, city)) * 2 <= cities.Count)
            return TryEstablishFalseCore(empire, falseCore, lawful);
        EmpireCoreManager.DestroyEmpireCore(falseCore);
        EmpireCoreManager.RebindEmpire(empire, lawful);
        ClearRivalry(empire);
        empire.recalculate();
        string text = string.Format(LM.Get("history_false_core_legitimized"), empire.GetEmpireFullName(),
            EmpireCoreManager.GetDisplayName(lawful));
        empire.RecordHistory(directContent: text, actorId: empire.EmperorPerson.Id, kingdomId: empire.CoreKingdom?.id ?? -1L);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
        return true;
    }

    // 伪法理自立为正(用户 2026-12-12 "伪法理也不能就一直是伪法理呀")：割据一方的(南唐、后蜀、吴越)
    // 与旧朝并立满一世(三十年)、或所针对的旧朝已亡，天下渐以一国视之——伪法理转为正式法理，
    // 只留本国眼下实据的王国法理，并从旧法理里分出来；旧法理首府所在的那块不分(旧朝的根本)。一块实据的都没有的照旧
    private const int EstablishYears = 30;

    private static bool TryEstablishFalseCore(Empire empire, EmpireCore falseCore, EmpireCore lawful)
    {
        Empire rival = ModClass.EMPIRE_MANAGER?.get(falseCore.false_core_against_empire_id);
        bool rivalGone = rival?.data == null || rival.isRekt() || rival.IsArchived();
        int years = falseCore.create_timestamp > 0d ? (int)Date.getYearsSince(falseCore.create_timestamp) : 0;
        if (!rivalGone && years < EstablishYears) return false;
        // 固定法理(模组设置)：法理不自动挪动，同 EmpireCoreManager.TryAbsorbTitle
        if (ModClass.KINGDOM_TITLE_FREEZE) return false;
        City lawfulSeat = lawful?.GetSeatedCapital() ?? EmpireCoreManager.GetHomeCity(lawful);
        List<KingdomTitle> titles = EmpireCoreManager.GetTitles(falseCore).ToList();
        List<KingdomTitle> keep = titles.Where(title => title?.title_capital != null && !title.title_capital.isRekt() &&
                                                        Holds(empire, title.title_capital) &&
                                                        (lawfulSeat == null || !title.getCities().Contains(lawfulSeat))).ToList();
        if (keep.Count == 0) return false;
        falseCore.false_core_against_empire_id = -1L;
        foreach (KingdomTitle title in titles.Where(title => title != null && !keep.Contains(title)))
            EmpireCoreManager.RemoveTitleFromCore(falseCore, title);
        foreach (KingdomTitle title in keep)
            foreach (EmpireCore other in EmpireCoreManager.EmpireCores.Values.ToList())
                if (other != null && other != falseCore && EmpireCoreManager.ContainsTitle(other, title))
                    EmpireCoreManager.RemoveTitleFromCore(other, title);
        // 法理名是城名、州名的(以前裂土称帝照国号起名)，改成国号
        string coreName = EmpireCoreManager.NormalizeCoreName(empire.GetEmpireName());
        if (RealmNamingSystem.IsPlaceName(falseCore.name) && !RealmNamingSystem.CoreNameTaken(coreName))
            falseCore.name = coreName;
        ClearRivalry(empire);
        empire.recalculate();
        string text = string.Format(LM.Get(rivalGone ? "history_false_core_established_fallen" : "history_false_core_established"),
            empire.GetEmpireFullName(), years, EmpireCoreManager.GetDisplayName(falseCore), keep.Count);
        empire.RecordHistory(directContent: text, actorId: empire.EmperorPerson.Id, kingdomId: empire.CoreKingdom?.id ?? -1L);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
        NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][伪法理转正] {text}");
        return true;
    }

    // 这座城归本帝国：周制战国时诸侯离开帝国、只记着所属周室，也算(见 ZhouEraSystem.SphereOf)
    private static bool Holds(Empire empire, City city)
    {
        Kingdom kingdom = city?.kingdom;
        return kingdom != null && (ZhouEraSystem.SphereOf(kingdom) ?? kingdom.GetEmpire()) == empire;
    }

    // 伪核心对应的正规核心：原正统帝国据有过的那个；其次含本国主法理的；都找不到就取本帝国据有城池最多的正规核心
    private static EmpireCore FindLawfulCore(Empire empire, EmpireCore falseCore)
    {
        long rivalId = falseCore.false_core_against_empire_id;
        KingdomTitle mainTitle = empire.CoreKingdom?.GetMainTitle();
        List<EmpireCore> lawful = EmpireCoreManager.EmpireCores.Values
            .Where(core => core != null && core != falseCore && core.false_core_against_empire_id <= 0 &&
                           core.warlord_parent_core_id <= 0 && core.titlesRecord is { Count: > 0 }).ToList();
        EmpireCore byRival = lawful.FirstOrDefault(core => core.empire_id == rivalId ||
                                                           core.empire_history_ids?.Contains(rivalId) == true);
        if (byRival != null) return byRival;
        EmpireCore byTitle = mainTitle == null ? null : lawful.FirstOrDefault(core => EmpireCoreManager.ContainsTitle(core, mainTitle));
        return byTitle ?? lawful.OrderByDescending(core => EmpireCoreManager.GetCities(core)
            .Count(city => Holds(empire, city))).FirstOrDefault();
    }

    public static void ClearRivalry(Empire empire)
    {
        if (empire?.data == null) return;
        // 正统对手关系可以结束，但伪核心的法理性质不因此自动转正：要么打赢正统之战，
        // 要么正统帝国已亡而自己据有正规核心过半(见 TryLegitimizeFalseCore)，或随政权败亡而消失。
        empire.data.legitimacy_rival_empire_id = -1L;
        empire.data.legitimacy_rivalry_recognized = false;
        empire.data.legitimacy_challenger = false;
    }

    // 一方不再争正统(去了帝号，见 VassalCourt.Humble)：两边的对手关系都了结
    public static void EndRivalry(Empire empire)
    {
        Empire rival = empire?.data == null ? null : ModClass.EMPIRE_MANAGER?.get(empire.data.legitimacy_rival_empire_id);
        if (AreRecognizedRivals(empire, rival)) ClearRivalry(rival);
        ClearRivalry(empire);
    }

    public static void ResolveWar(War war, WarWinner winner)
    {
        if (war == null) return;
        WarExtension.WarExtraData data = war.GetOrCreate();
        Empire challenger = ModClass.EMPIRE_MANAGER?.get(data.legitimacy_challenger_empire_id);
        Empire incumbent = ModClass.EMPIRE_MANAGER?.get(data.legitimacy_defender_empire_id);
        if (winner == WarWinner.Attackers && challenger != null && !challenger.IsArchived() &&
            (war.IsMainDefenderEliminated() || war.HasLegitimacyOccupationThreshold()))
        {
            ResolveVictory(war, challenger, incumbent);
            return;
        }
        RecordFailure(war, challenger, incumbent);
    }

    private static void MarkRivalry(Empire challenger, Empire incumbent, bool challengerIsClaimant)
    {
        challenger.data.legitimacy_rival_empire_id = incumbent.id;
        challenger.data.legitimacy_rivalry_recognized = true;
        challenger.data.legitimacy_challenger = challengerIsClaimant;
        incumbent.data.legitimacy_rival_empire_id = challenger.id;
        incumbent.data.legitimacy_rivalry_recognized = true;
        incumbent.data.legitimacy_challenger = !challengerIsClaimant;
    }

    private static void ResolveVictory(War war, Empire challenger, Empire incumbent)
    {
        if (challenger == null || challenger.IsArchived()) return;
        bool challengerWasClaimant = challenger.data.legitimacy_challenger;
        WarExtension.WarExtraData warData = war.GetOrCreate();
        PersonView challengerEmperor = challenger.EmperorPerson;
        // 失位之君按人认(2026-12-01 第 6 期)：帝国已亡、他并回人口成了虚拟族人的，按族谱找回——以前实体一没就当没这个人，
        // 不记前朝遗老、不封安乐公。只读不落成，要他退守一城立国时才落成
        PersonView former = FormerEmperor(incumbent, warData.legitimacy_defender_emperor_id);
        Actor formerEmperor = former.Body;
        long formerId = former.Exists ? former.Id : -1L;
        Kingdom formerCore = incumbent?.CoreKingdom ??
                             World.world?.kingdoms?.get(warData.legitimacy_defender_core_kingdom_id);
        Kingdom newCore = challenger.CoreKingdom;
        string oldEmpireName = incumbent?.GetEmpireFullName() ?? warData.legitimacy_defender_empire_name ?? "";
        string newEmpireName = challenger.GetEmpireFullName();

        string success = string.Format(LM.Get("history_legitimacy_challenge_victory"),
            RulerPersonText.NameOr(challengerEmperor, newEmpireName), oldEmpireName, newEmpireName);
        challenger.RecordHistory(directContent: success, actorId: challengerEmperor.Id,
            kingdomId: newCore?.id ?? -1L);
        if (incumbent != null)
            incumbent.RecordHistory(directContent: success, actorId: challengerEmperor.Id,
                kingdomId: newCore?.id ?? -1L);
        else
            RecordArchivedEmpireHistory(warData.legitimacy_defender_empire_id, success,
                challengerEmperor.Id, newCore?.id ?? -1L);
        if (challengerEmperor.Exists)
            challengerEmperor.Note(success, "legitimacy_challenge_victory", formerId, former.Identity?.id ?? -1L);
        if (former.Exists) former.Note(success, "legitimacy_challenge_defeat", challengerEmperor.Id);

        IEnumerable<Kingdom> formerMembers = incumbent != null && !incumbent.IsArchived()
            ? incumbent.kingdoms_list
            : (warData.legitimacy_defender_kingdom_ids ?? new List<long>())
                .Select(id => World.world?.kingdoms?.get(id));
        foreach (Kingdom administration in formerMembers
                     .Where(member => member != null && member != formerCore && !member.isRekt()).ToList())
        {
            challenger.join(administration, pRecalc: false, pForce: true, pLegitimacyTransfer: true);
        }

        City retirementCity = null;
        Kingdom retirementKingdom = formerCore;
        if (formerCore != null && !formerCore.isRekt() && formerCore.cities?.Count > 0)
        {
            retirementCity = formerCore.capital != null && !formerCore.capital.isRekt()
                ? formerCore.capital
                : formerCore.cities.FirstOrDefault(city => city != null && !city.isRekt());
            foreach (City city in formerCore.cities.ToList())
                if (city != null && city != retirementCity && !city.isRekt() && newCore != null)
                    city.joinAnotherKingdom(newCore);
            if (retirementCity != null) formerCore.setCapital(retirementCity);
        }
        // 寄居诸镇的天子本就没有城，失位后不从别镇手里割一座给他
        else if (former.Exists && !HegemonCourt.Lodged(incumbent))
        {
            retirementCity = (warData.legitimacy_defender_city_ids ?? new List<long>())
                .Select(id => World.world?.cities?.get(id))
                .FirstOrDefault(city => city != null && !city.isRekt());
            // 退守一城立国：纯数据君主的世界里按人立国不落成；别的照旧要他立国了才落成(虚拟族人)，立国不成的当场并回人口
            // (见 KingdomFounding.Found)
            PersonView ruler = retirementCity == null ? default : formerEmperor != null ? PersonView.Of(formerEmperor) : former;
            if (ruler.Exists && ruler.Alive)
            {
                // 失位之君退守一城(帝号之争收场)：不许自立的闸放行(见 SecessionGate)
                retirementKingdom = SecessionGate.Sanctioned(() =>
                    KingdomFounding.Found(retirementCity, ruler, fit: actor => actor.isAlive() && !actor.isRekt()));
                retirementKingdom?.setCapital(retirementCity);
                // 为立国刚落成的(落成换了编号)：后面按新实体、新编号认他
                Actor seated = retirementKingdom?.RulerBody();
                if (formerEmperor == null && seated != null && KingdomRulers.IsRulerOf(PersonView.Of(seated), retirementKingdom) &&
                    seated.GetPersonalIdentity() == former.Identity && former.Identity != null)
                {
                    formerEmperor = seated;
                    former = PersonView.Of(seated);
                    formerId = seated.id;
                }
            }
        }

        EmpireCore inheritedCore = EmpireCoreManager.Get(incumbent) ??
                                   EmpireCoreManager.Get(warData.legitimacy_defender_core_id);
        EmpireCore provisionalCore = EmpireCoreManager.Get(challenger);
        if (challengerWasClaimant)
        {
            // 僭越者胜出时伪核心本身不会转正：销毁伪核心，再让胜利政权接管
            // 已经存在的正规核心。冻结法理不阻止这种所有者更替。
            if (provisionalCore != null && provisionalCore != inheritedCore)
                EmpireCoreManager.DestroyEmpireCore(provisionalCore);
            if (inheritedCore != null) EmpireCoreManager.RebindEmpire(challenger, inheritedCore);
        }
        else if (inheritedCore != null && inheritedCore != provisionalCore)
        {
            // 原帝国平定僭越者：保留自己的核心，僭越者的临时核心随之销毁
            EmpireCoreManager.DestroyEmpireCore(inheritedCore);
        }

        // 失位之君那一朝做没做过天下共主：没做过的(割据称帝)不封安乐公、不记作安乐公人选(见 MandateLedger)；趁帝国解散前看
        bool sovereign = former.Exists && TianxiaSystem.WasSovereign(new[]
        {
            incumbent?.CoreKingdom?.id ?? -1L, incumbent?.data?.last_core_kingdom_id ?? -1L, warData.legitimacy_defender_core_kingdom_id
        }, formerEmperor?.GetSpecificClan() ?? former.Identity?._specificClan);
        if (incumbent != null && !incumbent.IsArchived()) ModClass.EMPIRE_MANAGER.dissolveEmpire(incumbent);
        if (retirementKingdom != null && !retirementKingdom.isRekt())
            challenger.join(retirementKingdom, pRecalc: false, pForce: true, pLegitimacyTransfer: true);
        challenger.recalculate();
        ClearRivalry(challenger);

        if (sovereign)
        {
            challenger.RememberDefeatedEmpireHouse(new DefeatedEmpireHouse
            {
                empire_id = warData.legitimacy_defender_empire_id,
                emperor_id = formerId,
                emperor_identity_id = former.Identity?.id ?? -1L,
                royal_clan_id = (formerEmperor?.GetSpecificClan() ?? former.Identity?._specificClan)?.id ?? -1L
            });
            if (ForceGrantAnlePeerage(former, challenger))
            {
                string enfeoffed = string.Format(LM.Get("history_deposed_emperor_enfeoffed_anle"),
                    former.Name, retirementCity?.GetCityName() ?? "");
                challenger.RecordHistory(directContent: enfeoffed, actorId: formerId,
                    kingdomId: retirementKingdom?.id ?? -1L);
                former.Note(enfeoffed, "deposed_emperor_enfeoffed_anle", challengerEmperor.Id);
            }
        }
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(success, challenger.CoreKingdom);
    }

    // 失位之君：在位的帝国还在就是它的皇帝；帝国已亡的按战时记下的编号找(并回人口的虚拟族人按族谱认，不落成)。
    // 故去的、"悬空"的(族谱记在世、实体没了又不是虚拟族人)不算
    private static PersonView FormerEmperor(Empire incumbent, long recordedId)
    {
        if (incumbent != null && incumbent.HasEmperorPerson()) return incumbent.EmperorPerson;
        PersonView person = recordedId > 0 ? PersonView.Of(recordedId, -1L) : default;
        return person.Body != null || KinRoster.Virtual(person.Identity) ? person : default;
    }

    // 封安乐公：地图上的照旧；并回人口的虚拟族人只记在他名下，落成时爵位接回他身上(见 Empire.ReattachHonoraryPeerages)。
    // 本朝恩赏爵位里没有安乐公、没人管承袭的不给没实体的人记名(记了名额一直空占着)
    // 前朝宗室受封也走这里(见 FallenDynastySystem)
    internal static bool ForceGrantAnlePeerage(PersonView person, Empire empire)
    {
        if (person.Body != null) return ForceGrantAnlePeerage(person.Body, empire);
        if (!KinRoster.Virtual(person.Identity) || empire?.data == null || !empire.KeepsHonoraryPeerage(AnlePeerageKey))
            return false;
        empire.RememberHonoraryPeerageHolder(AnlePeerageKey, person);
        person.Note(string.Format(LM.Get("personal_history_peerage_granted"), empire.GetEmpireFullName(), LM.Get(AnlePeerageKey)),
            relatedActorId: empire.EmperorPerson.Id);
        return true;
    }

    private static bool ForceGrantAnlePeerage(Actor actor, Empire empire)
    {
        if (actor == null || actor.isRekt() || empire == null ||
            empire.CoreKingdom?.GetRegime()?.type == RegimeType.Modern)
            return false;
        actor.CheckSpecificClan(false);
        var actorData = actor.GetOrCreate();
        actorData.honorary_peerage_key = AnlePeerageKey;
        actorData.honorary_peerage_empire_id = empire.id;
        actor.RemoveEmpire();
        empire.RememberHonoraryPeerageHolder(AnlePeerageKey, actor);
        TranslateHelper.LogHonoraryPeerageGranted(actor, empire, AnlePeerageKey);
        return true;
    }

    // 两边的皇帝按人认(纯数据皇帝没有实体，生平记进族谱)
    private static void RecordDeclaration(Empire challenger, Empire incumbent, PersonView challengerEmperor,
        PersonView incumbentEmperor)
    {
        string content = string.Format(LM.Get("history_legitimacy_challenge_declared"),
            RulerPersonText.NameOr(challengerEmperor, challenger.GetEmpireFullName()), incumbent.GetEmpireFullName());
        challenger.RecordHistory(directContent: content, actorId: challengerEmperor.Id,
            kingdomId: challenger.CoreKingdom?.id ?? -1L);
        incumbent.RecordHistory(directContent: content, actorId: challengerEmperor.Id,
            kingdomId: challenger.CoreKingdom?.id ?? -1L);
        if (challengerEmperor.Exists)
            challengerEmperor.Note(content, "legitimacy_challenge_declared", incumbentEmperor.Id);
        if (incumbentEmperor.Exists)
            incumbentEmperor.Note(content, "legitimacy_challenge_defended", challengerEmperor.Id);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, challenger.CoreKingdom);
    }

    private static void RecordFailure(War war, Empire challenger, Empire incumbent)
    {
        if (war == null) return;
        WarExtension.WarExtraData data = war.GetOrCreate();
        // 两边的皇帝按人认(帝国已亡、人并回人口的按族谱找回，只记生平不落成)
        PersonView challengerPerson = challenger != null && challenger.HasEmperorPerson() ? challenger.EmperorPerson
            : PersonView.Of(data.legitimacy_challenger_emperor_id, -1L);
        PersonView incumbentPerson = FormerEmperor(incumbent, data.legitimacy_defender_emperor_id);
        if (challengerPerson.Body == null && !KinRoster.Virtual(challengerPerson.Identity)) challengerPerson = default;
        long challengerId = challengerPerson.Exists ? challengerPerson.Id : -1L;
        long incumbentId = incumbentPerson.Exists ? incumbentPerson.Id : -1L;
        string content = string.Format(LM.Get("history_legitimacy_challenge_failed"),
            challenger?.GetEmpireFullName() ?? data.legitimacy_challenger_empire_name ?? "",
            incumbent?.GetEmpireFullName() ?? data.legitimacy_defender_empire_name ?? "");
        if (challenger != null)
            challenger.RecordHistory(directContent: content, actorId: incumbentId,
                kingdomId: incumbent?.CoreKingdom?.id ?? data.legitimacy_defender_core_kingdom_id);
        else
            RecordArchivedEmpireHistory(data.legitimacy_challenger_empire_id, content,
                incumbentId, data.legitimacy_defender_core_kingdom_id);
        if (incumbent != null)
            incumbent.RecordHistory(directContent: content, actorId: challengerId,
                kingdomId: challenger?.CoreKingdom?.id ?? data.legitimacy_challenger_core_kingdom_id);
        else
            RecordArchivedEmpireHistory(data.legitimacy_defender_empire_id, content,
                challengerId, data.legitimacy_challenger_core_kingdom_id);
        if (challengerPerson.Exists)
            challengerPerson.Note(content, "legitimacy_challenge_failed", incumbentId, incumbentPerson.Identity?.id ?? -1L);
        if (incumbentPerson.Exists)
            incumbentPerson.Note(content, "legitimacy_challenge_survived", challengerId, challengerPerson.Identity?.id ?? -1L);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, challenger?.CoreKingdom);
    }

    private static void RecordArchivedEmpireHistory(long empireId, string content, long actorId, long kingdomId)
    {
        if (empireId <= 0 || string.IsNullOrWhiteSpace(content) ||
            !ModClass.ALL_HISTORY_DATA.TryGetValue(empireId, out List<EmpireCraftHistory> histories) ||
            histories == null || histories.Count == 0) return;
        EmpireCraftHistory history = histories.LastOrDefault(item => item != null);
        if (history == null) return;
        history.descriptions ??= new List<HistoryDescription>();
        if (history.descriptions.Any(item => item?.description == content)) return;
        history.descriptions.Add(new HistoryDescription
        {
            time = Date.getDate(World.world.getCurWorldTime()),
            timestamp = World.world.getCurWorldTime(),
            description = content,
            actor_id = actorId,
            kingdom_id = kingdomId
        });
    }

    private static bool IsActiveEmpire(Empire empire)
    {
        return empire != null && !empire.IsArchived() && !empire.isRekt() &&
               empire.CoreKingdom != null && !empire.CoreKingdom.isRekt() &&
               !AncientWarfareCompatibility.Owns(empire.CoreKingdom);
    }
}
