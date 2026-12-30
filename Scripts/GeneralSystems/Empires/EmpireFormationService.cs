using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 称帝路线。数值越小优先级越高，同时满足多条时只取最好的一条。
public enum EmpireFormationRoute
{
    None = 0,
    Legitimacy = 1,  // 承续法统：控制前朝帝国核心的法理
    Restoration = 2, // 宗室复国：前朝皇族血脉，前朝灭亡未满百年
    Acclamation = 3, // 诸侯推戴：同一帝国法理内至少四个独立法理国家拥戴，且国力最强
    Hegemony = 4,    // 武力霸权：国力达到同文化第二强的两倍
    Fallback = 5,    // 兜底：本文化五十年无帝国，由最强者称帝
    SelfProclamation = 6, // 自立为帝：本文化最强的独立国家自行称帝
    Seal = 7,            // 怀玺受命：华夏王国怀着传国玉玺(见 ImperialSealSystem)，排在宗室复国之后
    Dominion = 8         // 据有法理：华夏王国据有某帝国法理三分之二(见 RealmNamingSystem)，排在最前；追加在末尾，旧档枚举值不变
}

// 称帝逻辑：
//   · 资格 = 基础条件(独立、有君、有主法理、国库不负、共主领地人口≥200、至少三城、不在冷却期；同文化已有帝国也可称帝，
//     但国力要超过那个帝国的总国力——中央连同各成员国，不是只比中央)
//     主法理在别国帝国核心里的称帝为"僭越"：天命在路线初始值上扣 10(不低于 50)，与该帝国并立并互为正统对手，之后任一方都可发起正统之争
//            + 至少满足一条称帝路线；
//   · 筹备期(称帝剧情进行中)打了败仗、国库转负、被同文化别国超过、或不再满足路线，称帝即失败，
//     十年内不能再称帝，国王威望下降；
//   · 称帝后按路线定初始天命与国号(国号见 Empire.SelectFoundingEmpireName)；原同盟成员按好感
//     归附/朝贡/退出，同文化不服者记仇，彼此接壤的不服者结成反帝同盟。
public static class EmpireFormationService
{
    public const int MinimumPopulation = 200;
    public const int MinimumCities = 3;
    private const int FallbackYears = 50;
    private const int RestorationYears = 100;
    // 亡国后至少这么多年才能复国(乱世最短时长，见 MeetsRestoration)
    private const int RestorationMinYears = 20;
    private const float HegemonyRatio = 2f;
    // 筹备失败后几年内不再图帝业、大败与被超越的门槛(见 EmpireFormationRules)
    private const int FailureCooldownYears = EmpireFormationRules.FailureCooldownYears;
    private const int FailureRenownPenalty = 30;
    private const int AllyJoinOpinion = 50;
    private const int GrudgeYears = 20;
    private const int GrudgeStrength = 150;
    private const int HegemonyGrudgeStrength = 250;

    public static int GetInitialMandate(EmpireFormationRoute route) => route switch
    {
        EmpireFormationRoute.Legitimacy => 80,
        EmpireFormationRoute.Dominion => 80,
        // 都在叛乱滚雪球(40)之上留出余量：开国之君再弱也不至于一登基就崩
        EmpireFormationRoute.Restoration => 75,
        EmpireFormationRoute.Seal => 75,
        EmpireFormationRoute.Acclamation => 70,
        EmpireFormationRoute.Hegemony => 55,
        EmpireFormationRoute.Fallback => 50,
        EmpireFormationRoute.SelfProclamation => 50,
        _ => 100
    };

    public static string GetRouteName(EmpireFormationRoute route) => LM.Get($"empire_formation_route_{route}");

    #region 资格

    // 独立行省/旧王国可能实际占领了都城法理，却仍记在前任君主名下。
    // ReconcileMainTitle 只选择已持有的头衔，不能完成承接，因此再大也过不了称帝门槛。
    // 有君主、且本国是他的主位(共主兼领过来的国不算)。按人认：纯数据君主(国官职任上者)原版 king 是空的，见 KingdomRulers
    private static bool RulesAtHome(Kingdom kingdom)
    {
        // 原版 king 实体直接看(称帝检查逐国扫、调得多，不绕人物视图)
        Actor king = kingdom?.king;
        if (king?.data != null && !king.isRekt() && king.isAlive()) return king.kingdom == kingdom;
        return KingdomRulers.Active && KingdomRulers.RealmOf(kingdom.RulerPerson()) == kingdom;
    }

    internal static bool RepairFoundingTitle(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !RulesAtHome(kingdom) || !kingdom.hasCapital() ||
            kingdom.IsEmpire() || kingdom.IsInEmpire() ||
            FeudalVassalService.GetOverlord(kingdom) != null || TribalFissionService.OverlordOf(kingdom) != null ||
            kingdom.HasTakenAlliance() || Compatibility.AncientWarfareCompatibility.BlocksEmpireFormation(kingdom)) return false;
        if (kingdom.HasMainTitle()) return true;
        // 没受封的旧镇还得向朝廷请封，不自立法理
        if (HegemonCourt.TitleNeedsGrant(kingdom)) return false;
        // 同现代省州独立后的处理：已经没有宗主的国家恢复外交权，不能继续按旧直辖行省锁住法理谋划。
        kingdom.GetRegime()?.SetAllowDiplomacy(true);
        // 此方法的法理承接规则不限定现代政体：须控制法理首府且可以合法不战而得，不抢现存国家的主法理。
        if (ModernStateFormationSystem.TryClaimSeatTitle(kingdom)) return true;
        // 自动补主法理(用户 2026-11-30 选：核心里两城以上的独立国卡在"没有主法理"的最多——都城挂在别国法理下、承袭不来，
        // 以前到此为止，一辈子称不了帝)：先认本国握着首府、能不战而得的别的法理(不抢现存国家的主法理)
        if (ClaimHeldSeat(kingdom)) return true;
        // 达到通常称帝规模的国家另立头衔：首府没立过法理就立在首府，否则立在本国最大的一座还没立法理的城；不覆盖既有法理
        if (Population(kingdom) < MinimumPopulation || kingdom.cities.Count < MinimumCities ||
            ModClass.KINGDOM_TITLE_MANAGER == null || EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled()) return false;
        City seat = !kingdom.capital.hasTitle() ? kingdom.capital
            : kingdom.cities.Where(city => city?.data != null && !city.isRekt() && !city.hasTitle() &&
                                           !Compatibility.AncientWarfareCompatibility.OwnsObject(city))
                .OrderByDescending(CityPopulationSystem.GetBackgroundTotal).FirstOrDefault();
        if (seat == null) return false;
        KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.newKingdomTitle(seat);
        if (title == null) return false;
        // 头衔按人记(见 TitleHolders)：君主没有实体也记到他名下
        TitleHolders.Grant(kingdom.RulerPerson(), title);
        kingdom.SetMainTitle(title);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogCreateTitle(kingdom, title);
        // 同"立法理"谋划：本国其余无法理的城一并收进来，否则称帝后帝国法理只有都城一座
        KingdomTitleManager.AddUntitledCities(title, kingdom);
        return kingdom.HasMainTitle();
    }

    // 本国握着首府、能不战而得的法理(都城所在那片之外的)，认来作主法理
    private static bool ClaimHeldSeat(Kingdom kingdom)
    {
        foreach (City city in kingdom.cities.ToList())
        {
            KingdomTitle title = city?.data == null || city.isRekt() || !city.hasTitle() ? null : city.GetTitle();
            if (title?.title_capital != city || !kingdom.CanAcquireDeJureTitleWithoutWar(title)) continue;
            kingdom.InheritRealmTitles(title.FindRealmTitleHolder(), new[] { title.id });
            if (kingdom.HasMainTitle()) return true;
        }
        return false;
    }

    public static bool IsInFailureCooldown(Kingdom kingdom)
    {
        double failed = kingdom.GetOrCreate().empire_formation_failed_timestamp;
        return failed >= 0 && Date.getYearsSince(failed) < FailureCooldownYears;
    }

    public static EmpireFormationRoute GetBestRoute(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt() || !kingdom.HasRulerPerson()) return EmpireFormationRoute.None;
        string culture = CultureService.GetRealmCulture(kingdom);
        if (!CultureService.IsValidCulture(culture)) return EmpireFormationRoute.None;
        if (!IsAllianceRepresentative(kingdom, culture)) return EmpireFormationRoute.None;
        // 据有法理(华夏)：握着某帝国法理的首府(用户 2026-11-08)或据三分之二即可称帝，不必国力胜过同文化各帝国(用户 2026-10-20 拍板)
        if (RealmNamingSystem.DominionRoute(kingdom)) return EmpireFormationRoute.Dominion;
        if (OutmatchedByEmpire(kingdom, culture)) return EmpireFormationRoute.None;
        if (MeetsLegitimacy(kingdom)) return EmpireFormationRoute.Legitimacy;
        if (MeetsRestoration(kingdom)) return EmpireFormationRoute.Restoration;
        if (ImperialSealSystem.HeldByKingdom(kingdom)) return EmpireFormationRoute.Seal;
        List<Kingdom> rivals = GetSameCultureIndependents(kingdom, culture);
        if (MeetsAcclamation(kingdom)) return EmpireFormationRoute.Acclamation;
        if (MeetsHegemony(kingdom, rivals)) return EmpireFormationRoute.Hegemony;
        if (GetYearsWithoutEmpire(culture) >= FallbackYears && kingdom.IsStrongestEmpireCandidateOfCulture())
            return EmpireFormationRoute.Fallback;
        if (kingdom.IsStrongestEmpireCandidateOfCulture()) return EmpireFormationRoute.SelfProclamation;
        return EmpireFormationRoute.None;
    }

    // 同文化已有帝国：要比整个帝国(中央连同各成员国)都强才能称帝。以前只和同文化的独立国家比，帝国不算在内，
    // 天下已有大帝国，只占两三省的国家也能自立为帝
    private static bool OutmatchedByEmpire(Kingdom kingdom, string culture)
    {
        if (ModClass.EMPIRE_MANAGER == null) return false;
        double power = GetBlocPower(kingdom);
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            if (empire == null || empire.isRekt() || empire.IsArchived() || empire.CoreKingdom == null ||
                empire.CoreKingdom == kingdom || kingdom.GetEmpire() == empire) continue;
            if (!string.Equals(CultureService.GetRealmCulture(empire.CoreKingdom), culture, StringComparison.Ordinal)) continue;
            // 西方只称王的封建国不算帝国，不挡同文化的别国立国
            if (WesternTitles.StyledAsKingdom(empire)) continue;
            // 只称王的诸侯朝堂也不算帝国(子天下本就以称王的朝堂为首，照旧算)
            if (VassalCourt.IsCourt(empire) && !SubTianxia.Is(empire.CoreKingdom)) continue;
            // 古典罗马：已有皇帝在，地方主将只是僭称，打下他的都城才算数(见 WesternThrones.Settle)
            if (empire.IsPrincipate() && kingdom.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.ClassicalRepublic) return true;
            // 哈里发国只算本国与行省：世袭的埃米尔各行其是，不替哈里发挡着(用户 2026-10-21 选"空壳可取代"：
            // 强埃米尔可另立哈里发，布韦希、法蒂玛式)
            double total = empire.kingdoms_list?.Where(member => member != null && !member.isRekt() &&
                                                                  !EmirateSystem.IsHereditaryEmir(empire, member))
                .Sum(member => member.GetNationalPower()) ?? 0d;
            if (power <= total) return true;
        }
        return false;
    }

    // 承续法统：沿用帝国核心已有的"崛起所需头衔数"，并且都城要在核心法理之内
    private static bool MeetsLegitimacy(Kingdom kingdom)
    {
        EmpireCore core = EmpireCoreManager.GetRiseCandidateCore(kingdom);
        // 该核心仍属于某个现存帝国时谈不上承续法统
        if (core == null || EmpireCoreManager.GetEmpires(core).Any(empire => !empire.IsArchived())) return false;
        HashSet<Kingdom> bloc = GetBlocMembers(kingdom).ToHashSet();
        HashSet<KingdomTitle> controlledTitles = bloc.SelectMany(member => member.GetControlledTitle())
            .Where(title => title != null && !title.isRekt()).ToHashSet();
        if (EmpireCoreManager.GetTitles(core).Count(controlledTitles.Contains) <
            EmpireCoreManager.GetRequiredRiseTitleCount(core)) return false;
        KingdomTitle capitalTitle = kingdom.capital?.GetTitle();
        if (capitalTitle == null || !EmpireCoreManager.ContainsTitle(core, capitalTitle)) return false;
        List<City> coreCities = EmpireCoreManager.GetCities(core).Where(city => city != null && !city.isRekt()).ToList();
        if (coreCities.Count == 0) return false;
        int controlled = coreCities.Count(city => bloc.Contains(city.kingdom));
        return controlled >= (int)Math.Ceiling(coreCities.Count / 2f);
    }

    // 宗室复国：国王所在宗族曾是某个帝国的皇族，该帝国灭亡不满百年，且宗族眼下没有在统治任何帝国
    private static bool MeetsRestoration(Kingdom kingdom)
    {
        SpecificClan clan = EmpireCraft.Scripts.Regimes.FactionPeople.ClanOf(kingdom.RulerPerson());
        if (clan == null || !clan.HasHistoryEmpire()) return false;
        if (clan.empire_fall_timestamp < 0 || Date.getYearsSince(clan.empire_fall_timestamp) > RestorationYears)
            return false;
        // 亡国不满 RestorationMinYears 年不能复国(用户 2026-10-21 选"乱世最短时长"：以前旧家一到五年就借复国再称帝，乱世一转眼就过去)
        if (Date.getYearsSince(clan.empire_fall_timestamp) < RestorationMinYears) return false;
        return ModClass.EMPIRE_MANAGER == null ||
               !ModClass.EMPIRE_MANAGER.Any(empire => empire != null && !empire.isRekt() &&
                                                      SpecificClanManager.SameLineage(empire.EmpireSpecificClan, clan));
    }

    // 每个法理只计一个独立国家；拥戴者至少四国，候选者须强于核心内所有其他独立国家。
    private static bool MeetsAcclamation(Kingdom kingdom)
    {
        KingdomTitle mainTitle = kingdom.GetMainTitle();
        EmpireCore core = EmpireCoreManager.GetRiseCandidateCore(kingdom);
        if (mainTitle == null || core == null || !EmpireCoreManager.ContainsTitle(core, mainTitle))
            return false;
        HashSet<Kingdom> bloc = GetBlocMembers(kingdom).ToHashSet();
        List<Kingdom> deJurePeers = World.world.kingdoms.Where(other =>
                other != null && other != kingdom && !other.isRekt() &&
                RulesAtHome(other) && !KingdomRulers.IsRulerOf(other.RulerPerson(), kingdom) &&
                !other.IsEmpire() && !other.IsInEmpire() && FeudalVassalService.GetOverlord(other) == null &&
                EmpireCoreManager.ContainsTitle(core, other.GetMainTitle()))
            .GroupBy(other => other.GetMainTitle().id).Select(group => group.First()).ToList();
        if (deJurePeers.Count < 4) return false;
        double power = GetBlocPower(kingdom);
        return deJurePeers.Count(other => GetOpinion(other, kingdom) > 0) >= 4 &&
               deJurePeers.All(other => bloc.Contains(other) || power > GetBlocPower(other));
    }

    // 武力霸权：综合国力达到同文化第二强(其他独立国家中最强者)的两倍
    private static bool MeetsHegemony(Kingdom kingdom, List<Kingdom> rivals)
    {
        if (rivals.Count == 0) return false;
        double second = rivals.Max(GetBlocPower);
        return GetBlocPower(kingdom) >= second * HegemonyRatio;
    }

    // 共主国与联盟成员都参与称帝实力计算，同一国家只计一次。
    public static IEnumerable<Kingdom> GetBlocMembers(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return Enumerable.Empty<Kingdom>();
        IEnumerable<Kingdom> allies = kingdom.hasAlliance()
            ? kingdom.getAlliance().kingdoms_hashset
            : Enumerable.Empty<Kingdom>();
        IEnumerable<Kingdom> coRuled = KingdomRulers.RealmsOf(kingdom.RulerPerson());
        // 直属的附庸、傀儡、属地也算宗主一份(见 SubjectRules)：以前不算，宗主收了附庸反而凑不够称帝
        return new[] { kingdom }.Concat(allies).Concat(coRuled).Concat(SubjectRules.DirectSubjects(kingdom))
            .Where(member => member != null && !member.isRekt() &&
                             (member == kingdom || !member.IsEmpire() && !member.IsInEmpire()))
            .Distinct();
    }

    public static double GetBlocPower(Kingdom kingdom) =>
        kingdom == null ? 0d : GetBlocMembers(kingdom).Sum(member => member.GetNationalPower());

    private static bool IsAllianceRepresentative(Kingdom kingdom, string culture)
    {
        if (kingdom?.hasAlliance() != true) return true;
        return !kingdom.getAlliance().kingdoms_hashset.Any(member =>
            member != null && member != kingdom && RulesAtHome(member) &&
            string.Equals(CultureService.GetRealmCulture(member), culture, StringComparison.Ordinal) &&
            MeetsBaseRequirements(member) && !IsInFailureCooldown(member) &&
            KingdomExtension.IsStrongerEmpireCandidate(member, kingdom));
    }

    // 称帝不服的"外人"怎么挑(用户 2026-11-08 选"真不服 + 同一天下 + 数量上限")。以前是：全世界同文化的独立国里，
    // 凡好感不为正(<= 0)的一律记恨二十年——而 0 正是"从没打过交道"的默认好感，于是隔着半个地球、素昧平生的
    // 同文化小国也成了不服者，一称帝当场全图翻脸，玩家看着就是"到处都是叛乱"
    // (玩家 2026-11-07"每次有人称帝就会有个别国家叛乱和直接吞并别国领土"、2026-11-08"我这图没发展到处都是叛乱")。
    // 现在三道闸：
    //   · 真不服：好感要真的为负(< 0)，陌生人不算；
    //   · 够得着：与开国者接壤，或同属一个天下(算不出天下的——游牧、无主之地——退回同一块陆地)；
    //   · 数量上限：按国力从强到弱取前几家，不是人人有份。
    // 开国同盟里当场离心的那几家(ResolveAllianceMembers 加进来的)是自家人，不受这三条限制，照旧全算。
    // 反帝同盟本来就按陆地接壤聚类(见 FormAntiEmpireAlliances)，不受影响。
    private const int MaxOutsideDissenters = 5, MinOutsideDissenters = 3, OutsideDissenterShare = 4;

    private static List<Kingdom> PickOutsideDissenters(Kingdom founder, string culture, List<Kingdom> already)
    {
        List<Kingdom> pool = GetSameCultureIndependents(founder, culture);
        if (pool.Count == 0) return new List<Kingdom>();
        EmpireCore realm = founder.capital == null ? null : TianxiaSystem.LeadOf(founder.capital);
        HashSet<Kingdom> neighbours = GetLandNeighbours(founder).ToHashSet();
        List<Kingdom> picked = pool
            .Where(other => !other.HasTakenAlliance() && !already.Contains(other) &&
                            GetOpinion(other, founder) < 0 &&
                            WithinProclamationReach(other, founder, realm, neighbours))
            .OrderByDescending(GetBlocPower).ToList();
        int cap = Math.Min(MaxOutsideDissenters, Math.Max(MinOutsideDissenters, pool.Count / OutsideDissenterShare));
        return picked.Count > cap ? picked.Take(cap).ToList() : picked;
    }

    // 够得着：与开国者接壤，或同属一个天下；天下算不出来时退回"都城在同一块陆地"
    private static bool WithinProclamationReach(Kingdom other, Kingdom founder, EmpireCore realm,
        HashSet<Kingdom> neighbours)
    {
        if (neighbours.Contains(other)) return true;
        if (realm != null) return other.capital != null && TianxiaSystem.LeadOf(other.capital) == realm;
        return founder.capital?.getTile() is WorldTile seat && other.capital?.getTile() is WorldTile theirs &&
               theirs.isSameIsland(seat);
    }

    private static List<Kingdom> GetSameCultureIndependents(Kingdom kingdom, string culture)
    {
        HashSet<Kingdom> bloc = GetBlocMembers(kingdom).ToHashSet();
        return World.world.kingdoms.Where(other =>
                other != null && other != kingdom && !bloc.Contains(other) && !other.isRekt() &&
                RulesAtHome(other) &&
                !other.IsEmpire() && !other.IsInEmpire() && FeudalVassalService.GetOverlord(other) == null &&
                string.Equals(CultureService.GetRealmCulture(other), culture, StringComparison.Ordinal))
            .ToList();
    }

    private static int GetOpinion(Kingdom from, Kingdom to) =>
        World.world?.diplomacy?.getOpinion(from, to)?.total ?? 0;

    // 本文化连续多少年没有帝国。旧档缺少计时记录时，从现存最早的同文化王国追溯。
    public static float GetYearsWithoutEmpire(string culture)
    {
        if (!CultureService.IsValidCulture(culture) || World.world == null) return 0f;
        if (CultureService.HasActiveEmpireForCulture(culture))
        {
            ModClass.CULTURE_NO_EMPIRE_SINCE.Remove(culture);
            return 0f;
        }
        if (!ModClass.CULTURE_NO_EMPIRE_SINCE.TryGetValue(culture, out double since))
        {
            since = World.world.kingdoms.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() &&
                         string.Equals(CultureService.GetRealmCulture(kingdom), culture, StringComparison.Ordinal))
                .Select(kingdom => kingdom.data.created_time)
                .DefaultIfEmpty(World.world.getCurWorldTime()).Min();
            ModClass.CULTURE_NO_EMPIRE_SINCE[culture] = since;
        }
        return Date.getYearsSince(since);
    }

    #endregion

    #region 帝国兴亡记录

    public static void OnEmpireCreated(Empire empire)
    {
        string culture = empire == null ? "" : CultureService.GetEmpireDefaultCulture(empire);
        if (CultureService.IsValidCulture(culture)) ModClass.CULTURE_NO_EMPIRE_SINCE.Remove(culture);
    }

    // 帝国解散时调用：记下皇族的亡国时间；如果该文化已没有别的帝国，开始"无帝国"计时。
    public static void OnEmpireDissolving(Empire empire)
    {
        if (empire?.data == null || World.world == null) return;
        double now = World.world.getCurWorldTime();
        SpecificClan clan = empire.EmpireSpecificClan;
        if (clan != null) clan.empire_fall_timestamp = now;
        // 忠臣殉国、前朝故地不仕新朝(见 LoyalistSystem)
        if (clan != null) LoyalistSystem.OnFall(empire, clan);
        string culture = CultureService.GetEmpireDefaultCulture(empire);
        if (CultureService.IsValidCulture(culture) && !CultureService.HasActiveEmpireForCulture(culture, empire))
            ModClass.CULTURE_NO_EMPIRE_SINCE[culture] = now;
    }

    #endregion

    #region 筹备期

    // 称帝剧情开始前调用：记下路线、开始时间，以及此时同文化比自己强的国家数
    public static void BeginPreparation(Kingdom kingdom, EmpireFormationRoute route)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        data.empire_formation_route = route;
        data.empire_formation_started_timestamp = World.world.getCurWorldTime();
        data.empire_formation_stronger_rivals = CountStrongerRivals(kingdom);
        data.empire_formation_start_cities = kingdom.cities?.Count ?? 0;
        data.empire_formation_start_capital = kingdom.capital?.data?.id ?? -1L;
    }

    // 同文化独立国里国力超过本国 margin 倍的有几家
    private static int CountStrongerRivals(Kingdom kingdom, float margin = 1f)
    {
        string culture = CultureService.GetRealmCulture(kingdom);
        double power = GetBlocPower(kingdom) * margin;
        return GetSameCultureIndependents(kingdom, culture).Count(other => GetBlocPower(other) > power);
    }

    // 称帝剧情的 check_should_continue。返回 false 即剧情中止；只有"筹备失败"才会进入冷却。
    public static bool ShouldContinuePreparation(Actor actor)
    {
        Kingdom kingdom = KingdomRulers.RealmOf(actor) ?? actor?.kingdom;
        if (kingdom == null || kingdom.isRekt() || !KingdomRulers.IsRulerOf(PersonView.Of(actor), kingdom)) return false;
        return ShouldContinuePreparation(kingdom);
    }

    // 按国判(君主改纯数据后筹备的那位君主多半没有实体，见 KingdomRulers)：君位空了即中止
    public static bool ShouldContinuePreparation(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return false;
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Alive) return false;
        // 国库转负属于筹备失败，其余基础资格变化仍直接取消。
        if (!MeetsBaseRequirements(kingdom, requireNonNegativeTreasury: false)) return false;

        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        string reason = null;
        if (data.empire_formation_lost_war_timestamp >= 0 &&
            data.empire_formation_lost_war_timestamp >= data.empire_formation_started_timestamp)
            reason = "empire_formation_fail_war";
        else if (kingdom.GetMoney() < 0)
            reason = "empire_formation_fail_money";
        // 被超越：开筹时比本国强的不算，新冒出来、强出两成的才算(以前强一点点就算，打仗时国力来回起落，屡屡判败)
        else if (CountStrongerRivals(kingdom, EmpireFormationRules.SurpassMargin) > data.empire_formation_stronger_rivals)
            reason = "empire_formation_fail_surpassed";
        else if (GetBestRoute(kingdom) == EmpireFormationRoute.None)
            reason = "empire_formation_fail_route";
        if (reason == null) return true;

        FailPreparation(kingdom, ruler, reason);
        return false;
    }

    private static void FailPreparation(Kingdom kingdom, PersonView king, string reasonKey)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        data.empire_formation_failed_timestamp = World.world.getCurWorldTime();
        data.empire_formation_route = EmpireFormationRoute.None;
        data.empire_formation_started_timestamp = -1d;
        king.AddRenown(-FailureRenownPenalty);
        string content = string.Format(LM.Get("empire_formation_failed_history"), king.Name,
            kingdom.GetKingdomName(), LM.Get(reasonKey));
        king.Note(content);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, kingdom);
        LogService.LogInfo(content);
    }

    // 战争结束时对战败方调用：正在筹备称帝的国家大败(丢了都城，或比开筹时少了三成以上的城)才因此失败。
    // 以前输一场仗就算兵败失威，边境小仗、被拖进盟友的仗输了也算(用户 2026-11-30 选"筹备放宽")
    public static void OnWarLost(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (data.empire_formation_started_timestamp < 0) return;
        bool lostCapital = data.empire_formation_start_capital >= 0 && kingdom.capital?.data?.id != data.empire_formation_start_capital;
        if (lostCapital || EmpireFormationRules.MajorDefeat(data.empire_formation_start_cities, kingdom.cities?.Count ?? 0))
            data.empire_formation_lost_war_timestamp = World.world.getCurWorldTime();
    }

    // 僭越称帝的天命：在称帝路线的初始天命上扣 UsurpationPenalty，但不会因此跌进叛乱滚雪球区
    // (压到 50 以下)，也不高于路线本身——以前一律压到 20，开国即低于
    // 权臣篡位(30)、诸侯离心(20)的门槛，一建国就四分五裂
    public const int UsurpationPenalty = 10;
    public const int UsurpationFloor = 50;

    public static int GetUsurpationMandate(int routeMandate) =>
        Math.Max(routeMandate - UsurpationPenalty, Math.Min(routeMandate, UsurpationFloor));

    // 主法理所在核心目前属于哪个现存帝国；没有主法理的城邦才按都城查询。
    public static Empire GetSeatCoreEmpire(Kingdom kingdom)
    {
        KingdomTitle title = kingdom?.GetMainTitle();
        EmpireCore core = title == null
            ? CityStateService.IsCityState(kingdom) ? kingdom?.capital?.GetEmpireCore() : null
            : EmpireCoreManager.GetRiseCandidateCore(kingdom);
        if (title != null)
        {
            EmpireCore legitimateCore = EmpireCoreManager.Get(EmpireCoreManager.GetLegitimateEmpire(core));
            if (EmpireCoreManager.ContainsTitle(legitimateCore, title)) core = legitimateCore;
            if (!EmpireCoreManager.ContainsTitle(core, title) ||
                !EmpireCoreManager.GetEmpires(core).Any(empire => !empire.IsArchived()))
                core = EmpireCoreManager.EmpireCores.Values.FirstOrDefault(candidate =>
                    candidate.false_core_against_empire_id <= 0 &&
                    EmpireCoreManager.ContainsTitle(candidate, title) &&
                    EmpireCoreManager.GetEmpires(candidate).Any(empire => !empire.IsArchived()));
        }
        return core == null
            ? null
            : EmpireCoreManager.GetEmpires(core).FirstOrDefault(empire => empire != null && !empire.IsArchived());
    }

    // 压着这一国不能称帝的共主朝廷(华夏)：都城所在的天下有受天命的王朝，还没进藩镇割据、没瓦解、没南渡(见 EmpireFormationRules.CourtStands)。
    // 没有为空：乱世无主、朝廷已亡、已进割据的，或自己已据有天下三分之一城的，可以称帝，几朝并立
    public static Empire StandingCourt(Kingdom kingdom)
    {
        if (kingdom?.capital == null || kingdom.isRekt() || !RealmNamingSystem.IsHuaxia(kingdom)) return null;
        EmpireCore lead = TianxiaSystem.LeadOf(kingdom.capital);
        if (lead == null || lead.mandate_kingdom_id < 0 || lead.mandate_kingdom_id == kingdom.id) return null;
        Kingdom core = World.world?.kingdoms?.get(lead.mandate_kingdom_id);
        Empire court = core?.data == null || core.isRekt() ? null : core.GetEmpire();
        bool reigning = court?.data != null && !court.isRekt() && !court.IsArchived() && court != kingdom.GetEmpire() && !SubTianxia.Is(kingdom);
        if (!reigning) return null;
        List<City> realm = TianxiaSystem.Cities(lead);
        // 立了朝堂的连同各道、附庸一起算
        Kingdom own = EmpireCoreControl.Sovereign(kingdom) ?? kingdom;
        return EmpireFormationRules.CourtStands(true, HegemonCourt.Figurehead(court),
            ProvincialCollapseSystem.Active(court) || SouthernGarrisonSystem.Active(court), HegemonCourt.CanSplit(court),
            TianxiaSystem.Phase(lead) == TianxiaSystem.Peace, realm.Count(city => city.kingdom != null && EmpireCoreControl.Sovereign(city.kingdom) == own), realm.Count,
            HegemonRules.Config.proclaim_share) ? court : null;
    }

    public static bool MeetsBaseRequirements(Kingdom kingdom) =>
        MeetsBaseRequirements(kingdom, requireNonNegativeTreasury: true);

    // 称帝要先有「帝制」(用户 2026-10-27："把称帝这个决议放到文明科技树里面吧，要研究且满足条件才可以解锁"
    // "每个文化都有自己的称帝条件")：文明分支第四层一个节点，名字与前置按本文化的制度线换(见 TechTree.json 的 by_line)——
    // 华夏「皇帝制度」律令法典+官僚文书+礼制，罗马「元首制」律令法典+兵籍军制，阿拉伯「哈里发制」律令法典+礼制，
    // 游牧「可汗制」兵籍军制，日本「天皇制」律令法典+礼制+官僚文书，其余文化「帝制」同华夏。
    // 本文化研究出来、本国(帝国按帝国)也采纳了才可称帝——AI 筹备称帝、称帝剧情(含上帝强制)都按它。没开科技树的照旧不拦
    // 称帝要本文化(制度文化)已推行各文明的称帝制度(制度树里带 imperial_rule 特性的节点：华夏皇帝制度、罗马皇帝尊号、
    // 阿拉伯哈里发制、游牧可汗制、日本天皇制；用户 2026-10-27 问答选"搬进制度树"，以前是科技树里的"帝制")。
    // 推制度的总开关关了(王国不推制度)时退回看这个节点要的科技都有没有，免得没人推得动、谁也称不了帝
    public const string ImperialFeature = "imperial_rule";

    public static InstitutionNodeConfig ImperialNode(string culture) =>
        InstitutionDefinitionRegistry.GetForLine(InstitutionSystem.GetCultureLine(culture))
            .FirstOrDefault(node => node.features != null && node.features.TryGetValue(ImperialFeature, out float value) && value > 0f);

    public static bool HasImperialRule(Kingdom kingdom)
    {
        if (kingdom == null) return false;
        string culture = CultureService.GetInstitutionCulture(kingdom);
        if (!CultureService.IsValidCulture(culture) || InstitutionSystem.HasFeature(culture, ImperialFeature)) return true;
        InstitutionNodeConfig node = ImperialNode(culture);
        if (node == null) return true;
        return !InstitutionSystem.KingdomReformsEnabledFor(kingdom) && node.requires_techs.All(tech => TechnologySystem.RealmHasTech(kingdom, tech));
    }


    // 诊断(见 FormationDiagnostics)：这个国家卡在称帝的哪一关，按称帝检查的先后逐条说
    public static string Diagnose(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return LM.Get("empire_why_gone");
        if (!kingdom.HasRulerPerson()) return LM.Get("empire_why_no_ruler");
        if (kingdom.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Modern) return LM.Get("empire_why_modern");
        if (ZhouEraSystem.BlocksRivalEmpire(kingdom)) return LM.Get("empire_why_zhou");
        if (ConstitutionalSuccessionSystem.BlocksRivalThrone(kingdom)) return LM.Get("empire_why_unbroken_line");
        if (PapacySystem.ScenarioSeeBarred(kingdom)) return LM.Get("empire_why_papal_scenario");
        if (!RulesAtHome(kingdom)) return LM.Get("empire_why_ruler_abroad");
        if (Compatibility.AncientWarfareCompatibility.BlocksEmpireFormation(kingdom)) return LM.Get("empire_why_ancient_warfare");
        if (ZhouEraSystem.IsDetachedVassal(kingdom)) return LM.Get("empire_why_warring_vassal");
        if (RighteousEmperor.Nameless(kingdom)) return LM.Get("empire_why_nameless");
        if (TribalFissionService.IsTribal(kingdom)) return LM.Get("empire_why_tribal");
        if (EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled()) return LM.Get("empire_why_law_ban");
        if (!HasImperialRule(kingdom))
            return string.Format(LM.Get("empire_need_imperial_institution"),
                InstitutionSystem.GetNodeName(ImperialNode(CultureService.GetInstitutionCulture(kingdom))));
        if (kingdom.GetMoney() < 0) return string.Format(LM.Get("empire_why_debt"), kingdom.GetMoney());
        if (FeudalVassalService.GetOverlord(kingdom) != null) return LM.Get("empire_why_vassal");
        if (kingdom.HasTakenAlliance()) return LM.Get("empire_why_tributary");
        if (WarlordEraSystem.Dependent(kingdom)) return LM.Get("empire_why_dependent");
        if (StandingCourt(kingdom) is Empire court) return string.Format(LM.Get("empire_why_court_stands"), court.GetEmpireName(), HegemonRules.Config.proclaim_share);
        if (ThroneClaims.Short(kingdom, out float weight, out float need)) return string.Format(LM.Get("empire_why_throne_weak"), weight, need);
        string culture = CultureService.GetRealmCulture(kingdom);
        if (!kingdom.HasMainTitle() && !CityStateService.IsCityState(kingdom)) return LM.Get("empire_why_no_title");
        List<Kingdom> bloc = GetBlocMembers(kingdom).ToList();
        int population = bloc.Sum(Population), cities = bloc.Sum(member => member.cities?.Count ?? 0);
        float years = GetYearsWithoutEmpire(culture);
        if (!MeetsBaseRequirements(kingdom))
            return string.Format(LM.Get("empire_why_too_small"), population, cities, MinimumPopulation, MinimumCities, FallbackYears, FallbackYears * 2);
        if (IsInFailureCooldown(kingdom)) return LM.Get("empire_why_cooldown");
        if (!IsAllianceRepresentative(kingdom, culture)) return LM.Get("empire_why_not_bloc_lead");
        if (OutmatchedByEmpire(kingdom, culture)) return LM.Get("empire_why_outmatched");
        if (HegemonCourt.DetersThrone(kingdom)) return LM.Get("empire_why_hegemon");
        EmpireFormationRoute route = GetBestRoute(kingdom);
        if (route == EmpireFormationRoute.None) return LM.Get("empire_why_no_route");
        if (Decisions.Schemes.Busy(kingdom.RulerPerson())) return string.Format(LM.Get("empire_why_ruler_busy"), Decisions.Schemes.Doing(kingdom.RulerPerson()), route);
        return string.Format(LM.Get("empire_why_ready"), route, RealmNamingSystem.DominionNote(kingdom));
    }

    // 别国的从属不称帝(用户 2026-11-13 转群友"现在好多附庸国都能称帝")：封建附庸、向帝国称臣纳贡的、傀儡、
    // 属地(连同宗主国不在图上的剧本属地)、流亡政府，先脱离了再说。以前只有 AI 筹备称帝这一条路拦了(见
    // EmpireCraftKingdomBehCheckEmpire.CanStartEmpireFormation)，僭越争正统、袭掠成雄主称汗、结部落联盟、推戴都不拦，
    // 朝贡国、保护国照样另立朝廷
    // 称帝门槛的人口：开着"无小人"(抽象人口)时实体人物只剩要人，一个三十来城的汗国也只有三十几个，
    // 按户数算(实体 + 背景人口折户，同朝贡、岁赐的口径，见 CityPopulationSystem.Households)；以前一直数实体，
    // 无小人、纯净地图(独立服务器也是)下谁都够不上人口 200，天下几十年没人称帝
    public static int Population(Kingdom kingdom) =>
        kingdom?.data == null ? 0 : CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Households(kingdom) : kingdom.countUnits();

    public static bool IsSubject(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() &&
        (FeudalVassalService.GetOverlord(kingdom) != null || kingdom.HasTakenAlliance() || WarlordEraSystem.Dependent(kingdom) ||
         // 奉着别的朝廷的藩国(霸府国公、战国诸侯，见 VassalCourt)
         kingdom.IsEmpire() && VassalCourt.LordOf(kingdom) != null);

    // 从属之国的帝国不用帝号(群友 2026-11-16 "依旧有x属xx称帝"，用户选"只改称呼")：先称了帝、后来才成了属地、保护国、
    // 朝贡国或封建附庸的，帝国层照旧(朝廷、成员国都在)，从属期间全称不带帝国字样(见 Empire.GetBaseEmpireFullName)、
    // 君主不称皇帝(见 RepublicSystem.CustomHeadTitle)、类别不显示帝国(见 GetKingdomTypeDisplayKey)，脱离宗主后恢复。
    // 傀儡照立国时定的(伪满称帝国，另有"傀儡政权"的类别)，流亡政府、宗主不在图上的剧本属地也不改
    public static bool StyledAsSubject(Kingdom core) =>
        core?.data != null && !core.isRekt() && core.IsEmpire() && !PuppetStateSystem.IsPuppet(core) &&
        // 日本本就不称帝国，受册封、朝贡照旧奉天皇(见 JapanCourt)
        !JapanCourt.IsCourt(core) &&
        // 子天下的朝廷本就称王；改称了帝国的从属于外国也照称帝国(见 SubTianxia)
        !SubTianxia.Is(core) && !VassalCourt.StyledAsKing(core) &&
        (FeudalVassalService.GetOverlord(core) != null || core.HasTakenAlliance() || ColonySystem.MetropoleOf(core) != null);

    private static bool MeetsBaseRequirements(Kingdom kingdom, bool requireNonNegativeTreasury)
    {
        if (kingdom == null || kingdom.isRekt()) return false;
        if (Compatibility.AncientWarfareCompatibility.BlocksEmpireFormation(kingdom)) return false;
        // 战国的周诸侯只称王，不另行称帝(统一后才各自独立)
        if (ZhouEraSystem.IsDetachedVassal(kingdom)) return false;
        // 异族王朝解体出来的各国没有名分，先不称帝(见 RighteousEmperor.Nameless)
        if (RighteousEmperor.Nameless(kingdom)) return false;
        // 原始政体的部落不走称帝的路(用户 2026-10-26 选"部落不再是帝国")：只能打赢、收了共事的部落结成部落联盟
        // (见 TribalFissionService.Incorporate)。以前每个部落本来就是帝国，碰不到这里；如今是一城的国，
        // 本文化百年无帝国时(见下 overdue)一城的部落也够得上称帝
        if (TribalFissionService.IsTribal(kingdom)) return false;
        if (EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled()) return false;
        // 称帝要先推行本文明的称帝制度(见 HasImperialRule)
        if (!HasImperialRule(kingdom)) return false;
        if (requireNonNegativeTreasury && kingdom.GetMoney() < 0) return false;
        if (!kingdom.HasRulerPerson()) return false;
        if (kingdom.IsEmpire() || kingdom.IsInEmpire() || IsSubject(kingdom))
            return false;
        string culture = CultureService.GetRealmCulture(kingdom);
        if (!CultureService.IsValidCulture(culture)) return false;
        float yearsWithoutEmpire = GetYearsWithoutEmpire(culture);
        // 城邦没有法理，不以主法理作为称帝门槛
        if (!kingdom.HasMainTitle() && !CityStateService.IsCityState(kingdom)) return false;
        List<Kingdom> bloc = GetBlocMembers(kingdom).ToList();
        int population = bloc.Sum(Population);
        int cities = bloc.Sum(member => member.cities?.Count ?? 0);
        bool established = population >= MinimumPopulation && cities >= MinimumCities;
        bool longUnrepresented = yearsWithoutEmpire >= FallbackYears && population >= 160 && cities >= 2;
        bool overdue = yearsWithoutEmpire >= FallbackYears * 2 && population >= 250 && cities >= 1;
        // 孤立城邦通常先结盟；百年仍无同盟且实力足够时，允许自行开创帝国。
        if (CityStateService.IsCityState(kingdom) && bloc.Count < 2 && !overdue) return false;
        if (!established && !longUnrepresented && !overdue) return false;
        // 本天下的共主还镇得住四方，先只称王
        if (StandingCourt(kingdom) != null) return false;
        // 天下无主的乱世：国势离最强的一家太远，先只称王(见 ThroneClaims)
        if (ThroneClaims.Short(kingdom)) return false;
        // 同天下还有一朝霸府：压不住各家节度使合起来的兵力就不敢称帝
        if (HegemonCourt.DetersThrone(kingdom)) return false;
        // 同文化已有帝国也可以称帝，能否称帝由正统路线决定。
        // 主法理(城邦为都城)已属于某个现存帝国的核心时，称帝即为"僭越"：与该帝国并立并互为正统对手
        return true;
    }

    #endregion

    // 称帝落地(AI 筹备称帝、霸府里区域霸主称帝共用，见 HegemonCourt.Crown)：资格由调用方查过。没成为空。
    // 路线在称帝这一刻最终确定：定国号(SelectFoundingEmpireName 读取)、初始天命与诸国表态都按它来；一条都不合的用 fallback，
    // 再没有就用筹备时定的
    public static Empire Proclaim(Kingdom kingdom, EmpireFormationRoute fallback = EmpireFormationRoute.None)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return null;
        EmpireFormationRoute route = GetBestRoute(kingdom);
        if (route == EmpireFormationRoute.None) route = fallback != EmpireFormationRoute.None ? fallback : kingdom.GetOrCreate().empire_formation_route;
        kingdom.GetOrCreate().empire_formation_route = route;
        Alliance foundingAlliance = kingdom.hasAlliance() ? kingdom.getAlliance() : null;
        List<Kingdom> allianceMembers = foundingAlliance?.kingdoms_hashset?.ToList() ?? new List<Kingdom>();
        List<Kingdom> coRuledRealms = KingdomRulers.RealmsOf(kingdom.RulerPerson())
            .Where(realm => realm != kingdom && !realm.IsEmpire() && !realm.IsInEmpire()).ToList();
        // 同文化可以有多个帝国并立；主法理在别国核心里的是僭越称帝，先用临时核心，正统之争胜出后再接管原核心
        Empire contested = GetSeatCoreEmpire(kingdom);
        // 据有法理(华夏)：主法理所在帝国法理空闲先绑它，否则绑据三分之二的那个；那个还被旧朝占着就对它僭越(见 RealmNamingSystem)
        EmpireCore bindCore = null;
        bool forceNewCore = contested != null;
        if (route == EmpireFormationRoute.Dominion)
            contested = RealmNamingSystem.PlanDominionBinding(kingdom, contested, out bindCore, out forceNewCore);
        Empire empire = ModClass.EMPIRE_MANAGER?.NewEmpire(kingdom, allowCultureRival: true, forceNewCore: forceNewCore, bindCore: bindCore);
        if (empire == null)
        {
            kingdom.GetOrCreate().empire_formation_route = EmpireFormationRoute.None;
            return null;
        }
        CompleteFormation(empire, kingdom, route, foundingAlliance, allianceMembers, coRuledRealms);
        if (contested != null) ImperialLegitimacyChallengeService.DeclareUsurpation(empire, contested);
        RealmNamingSystem.AfterProclaimed(empire);
        return empire;
    }

    #region 称帝之后

    // 新帝国建立后调用(剧情路线)：定初始天命、处理原同盟成员、同文化不服者记仇与结盟。
    public static void CompleteFormation(Empire empire, Kingdom founder, EmpireFormationRoute route)
    {
        Alliance alliance = founder?.hasAlliance() == true ? founder.getAlliance() : null;
        CompleteFormation(empire, founder, route, alliance, alliance?.kingdoms_hashset?.ToList(),
            KingdomRulers.RealmsOf(founder.RulerPerson()));
    }

    public static void CompleteFormation(Empire empire, Kingdom founder, EmpireFormationRoute route,
        Alliance foundingAlliance, IReadOnlyCollection<Kingdom> allianceMembers,
        IReadOnlyCollection<Kingdom> coRuledRealms)
    {
        KingdomExtension.KingdomExtraData data = founder.GetOrCreate();
        data.empire_formation_route = EmpireFormationRoute.None;
        data.empire_formation_started_timestamp = -1d;
        if (empire == null) return;

        // 华夏有别家怀着传国玉玺时称帝，开国天命 -10(见 ImperialSealSystem)
        empire.data.Mandate = Math.Max(40, GetInitialMandate(route) + ImperialSealSystem.FoundingMandateAdjustment(founder));
        string content = string.Format(LM.Get(JapanCourt.StyleKey("empire_formation_route_history", empire)), founder.RulerPerson().Name,
            LM.Get(JapanCourt.StyleKey($"empire_formation_route_{route}", empire)), empire.GetEmpireName());
        empire.RecordHistory(directContent: content, actorId: founder.RulerPerson().Id, kingdomId: founder.id);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, founder);
        // 阿拉伯帝国称帝就是哈里发国：国教不是伊斯兰的当场定教(见 CaliphateFaith)
        CaliphateFaith.TrySettle(empire);

        var dissenters = new List<Kingdom>();
        ResolveAllianceMembers(empire, founder, foundingAlliance, allianceMembers, coRuledRealms, dissenters);
        // 法理在本帝国里的附庸、傀儡改为成员国(见 SubjectRules.AbsorbSubjects)
        SubjectRules.AbsorbSubjects(empire, founder);
        // 帝国与同盟不兼容：成员表态完毕后，开国者原来的同盟立即解散
        if (foundingAlliance?.isAlive() == true && foundingAlliance.kingdoms_hashset.Contains(founder))
            World.world.alliances.dissolveAlliance(foundingAlliance);

        string culture = CultureService.GetRealmCulture(founder);
        dissenters.AddRange(PickOutsideDissenters(founder, culture, dissenters));
        int strength = route == EmpireFormationRoute.Hegemony ? HegemonyGrudgeStrength : GrudgeStrength;
        foreach (Kingdom dissenter in dissenters)
        {
            KingdomExtension.KingdomExtraData grudge = dissenter.GetOrCreate();
            grudge.proclamation_grudge_empire_id = empire.id;
            grudge.proclamation_grudge_timestamp = World.world.getCurWorldTime();
            grudge.proclamation_grudge_strength = strength;
        }
        if (dissenters.Count > 0)
            LogService.LogInfo($"[EmpireCraft][称帝不服] {empire.GetEmpireName()} 称帝，{dissenters.Count} 家不服(怨恨 {strength}，{GrudgeYears} 年)：" +
                               string.Join(LM.Get("list_separator"), dissenters.Select(kingdom => kingdom.GetKingdomName())));
        FormAntiEmpireAlliances(empire, dissenters.Where(kingdom =>
            string.Equals(CultureService.GetRealmCulture(kingdom), culture, StringComparison.Ordinal)).ToList());
    }

    // 原同盟成员按对新帝国的好感表态：高则归附为诸侯，中等改为朝贡，负则退出同盟(并算作不服者)
    private static void ResolveAllianceMembers(Empire empire, Kingdom founder, Alliance alliance,
        IReadOnlyCollection<Kingdom> allianceMembers, IReadOnlyCollection<Kingdom> coRuledRealms,
        List<Kingdom> dissenters)
    {
        HashSet<Kingdom> sharedRuler = coRuledRealms?.ToHashSet() ?? new HashSet<Kingdom>();
        IEnumerable<Kingdom> members = (allianceMembers ?? Array.Empty<Kingdom>()).Concat(sharedRuler).Distinct();
        foreach (Kingdom member in members)
        {
            if (member == null || member == founder || !member.isAlive()) continue;
            if (member.IsEmpire() || member.IsInEmpire()) continue;
            int opinion = GetOpinion(member, founder);
            string key;
            // 与开国者同一位君主的(共主联盟、城邦同盟)直接归附
            if (opinion >= AllyJoinOpinion || sharedRuler.Contains(member))
            {
                member.SetIndependentValue(50);
                empire.join(member, pForce: true);
                if (!empire.hasKingdom(member) || member.GetEmpire() != empire)
                {
                    LogService.LogWarning($"[EmpireFormation] Failed to join founding ally {member.name} to {empire.GetEmpireName()}");
                    continue;
                }
                key = "empire_formation_ally_joined";
            }
            else if (opinion >= 0 && FeudalConquestService.HasTributeInstitution(empire) && !TributaryRelations.IsWestern(empire))
            {
                LeaveFoundingAlliance(alliance, member);
                member.JoinTakenAlliance(empire, pForce: true);
                // 称臣没成(法则禁止朝贡等)：只记退盟
                key = member.GetTakenAllianceEmpire() == empire ? "empire_formation_ally_tributary" : "empire_formation_ally_parted";
            }
            else if (opinion >= 0)
            {
                // 没有朝贡体系：不称臣也不结怨，只是退出同盟
                LeaveFoundingAlliance(alliance, member);
                key = "empire_formation_ally_parted";
            }
            else
            {
                LeaveFoundingAlliance(alliance, member);
                dissenters.Add(member);
                key = "empire_formation_ally_left";
            }
            empire.RecordHistory(directContent: string.Format(LM.Get(JapanCourt.StyleKey(key, empire)),
                member.GetKingdomName(), empire.GetEmpireName()), kingdomId: member.id);
        }
    }

    private static void LeaveFoundingAlliance(Alliance alliance, Kingdom member)
    {
        if (alliance?.isAlive() == true && alliance.kingdoms_hashset.Contains(member))
            alliance.leave(member);
    }

    // 不服者中彼此陆地接壤的连成一片，每一片(至少两国)结成一个反帝同盟；已在别的同盟里的不拉入
    private static void FormAntiEmpireAlliances(Empire empire, List<Kingdom> dissenters)
    {
        var pool = dissenters.Where(kingdom => kingdom != null && kingdom.isAlive() && !kingdom.hasAlliance())
            .ToHashSet();
        while (pool.Count > 0)
        {
            Kingdom seed = pool.First();
            var group = new List<Kingdom>();
            var frontier = new Queue<Kingdom>();
            frontier.Enqueue(seed);
            pool.Remove(seed);
            while (frontier.Count > 0)
            {
                Kingdom current = frontier.Dequeue();
                group.Add(current);
                foreach (Kingdom neighbour in GetLandNeighbours(current).Where(pool.Contains).ToList())
                {
                    pool.Remove(neighbour);
                    frontier.Enqueue(neighbour);
                }
            }
            // 世界法则「禁止AI结盟」(见 DiplomacyLaws)
            if (group.Count < 2 || DiplomacyLaws.AllianceBlocked) continue;
            Alliance alliance = World.world.alliances.newAlliance(group[0], group[1]);
            if (alliance == null) continue;
            ModAllianceService.Mark(alliance);
            alliance.setName(string.Format(LM.Get("empire_formation_anti_alliance_name"), empire.GetEmpireName()));
            foreach (Kingdom member in group.Skip(2)) alliance.join(member, true, true);
            empire.RecordHistory(directContent: string.Format(LM.Get(JapanCourt.StyleKey("empire_formation_anti_alliance", empire)),
                string.Join(LM.Get("list_separator"), group.Select(kingdom => kingdom.GetKingdomName())), empire.GetEmpireName()));
        }
    }

    private static IEnumerable<Kingdom> GetLandNeighbours(Kingdom kingdom)
    {
        if (kingdom?.cities == null) yield break;
        var seen = new HashSet<Kingdom>();
        foreach (City city in kingdom.cities)
        {
            if (city?.neighbours_kingdoms == null) continue;
            foreach (Kingdom neighbour in city.neighbours_kingdoms)
                if (neighbour != null && neighbour != kingdom && seen.Add(neighbour)) yield return neighbour;
        }
    }

    // 好感修正 opinion_empire_proclamation_grudge：对称帝不服的国家，对那个帝国的核心王国好感下降，
    // 二十年内线性恢复
    public static int GetGrudgeOpinion(Kingdom from, Kingdom to)
    {
        if (from == null || to == null) return 0;
        KingdomExtension.KingdomExtraData data = from.GetOrCreate();
        if (data.proclamation_grudge_empire_id < 0 || data.proclamation_grudge_timestamp < 0) return 0;
        Empire empire = to.GetEmpire();
        if (empire == null || empire.id != data.proclamation_grudge_empire_id || empire.CoreKingdom != to) return 0;
        float years = Date.getYearsSince(data.proclamation_grudge_timestamp);
        if (years >= GrudgeYears) return 0;
        return -(int)(data.proclamation_grudge_strength * (1f - years / GrudgeYears));
    }

    #endregion
}
