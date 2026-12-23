using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 跨文明大国外交(用户 2026-10-19 选"跨文明大国外交"；以前同物种的两个帝国一律 -999 好感、帝国之间不能结好)：
//   · 两个皇帝：同一文明(同天下，见 CultureService.SameKin)的两个帝国是宿敌(-200)；不同文明的帝国按远近相忌——
//     都城相距远的几乎无碍(-5)，中等(-20)，近的(-50)；通达层算好后(用户 2026-11-06 同意，见 ConnectivitySystem)不量都城直线距离，
//     按两国人员往来的隔绝度(隔着高原大漠的算远)：≥0.8 −5、≥0.5 −20，否则 −50；
//   · 通好：不同文明的两个帝国不在打仗、两边好感都到亲善(25，有共同的敌人放宽到 0)时，每年有机会遣使通好，
//     好感越高越容易(用户 2026-12-14 "这不应该是好感度高之后的结果吗"；以前好感不低于 -60 就掷 8%。数值见 ConnectivityConfig.PactChance)——互认对方的称号
//     群友 2026-12-14 "能不能别通好了""世界和平了"(法蒂玛同拜占庭、神圣罗马都通好，约满就续，神圣罗马还依约助法蒂玛打拜占庭)：
//     信仰相斥的(各奉各的排他之教、不是同一本宗)没有共同的敌人不通好；一个帝国同时至多与 pact_max_partners(2)国通好；
//     约满后隔 pact_renew_gap_years(20)年才再议；来犯的与本国同教、通好之国却是异教的，不出兵
//     (皇帝、大可汗、哈里发、元首……)，三十年内互不侵犯(见 WarGate、WarTargetPatch)、好感 +40；
//     一方遭第三国攻打，另一方没在打仗、过得了开战闸门时，每月有机会依约出兵相助；
//   · 只与够得着的帝国通好、只援够得着的仗(用户 2026-11-04 "超远距离外交的bug"；以前任意两个不同文明的帝国都能通好、隔半个地图出兵)：
//     同宣战的远近(WarReach.Reachable：两个帝国连同成员接壤、同一块陆地上相距不远且不隔着过不去的无人区，或隔海在水师辐射内)；
//     通达层算好后通好改看使节往来：两边谁派使节过去的人员强度不低于 diplomacy_min_strength(0.25)就行(航海档，不要战舰)；
//     援助是出兵，另要够得着来犯的那一方(照旧同宣战)。
public static class GreatPowerDiplomacy
{
    private const int PactYears = 30, PactOpinion = 40;
    private const float AidChance = 0.15f;
    // 同一天下的两个皇帝：-999 → -200(用户 2026-10-21 选"同天下帝国不再死斗")。仍是宿敌、好感照样压到谈不拢，
    // 但不再是什么都抵不过的死仇；罗马天下有六个文化、最多并立六个帝国，以前彼此 -999，西欧内耗最重。华夏、乌玛一样
    private const int SameCivilizationRivalry = -200;
    private static double _lastScan = -1d;

    public static void ResetWorldState() => _lastScan = -1d;

    private static Dictionary<long, double> Pacts(Empire empire) => empire.data.diplomatic_pacts ??= new Dictionary<long, double>();

    private static bool Active(Empire a, Empire b) =>
        a?.data != null && b?.data != null && Pacts(a).TryGetValue(b.id, out double since) && since >= 0d &&
        Date.getYearsSince(since) < PactYears;

    // 两国(或所在的帝国)通好之中：互不侵犯
    public static bool Bound(Kingdom a, Kingdom b)
    {
        Empire ea = a?.GetEmpire(), eb = b?.GetEmpire();
        return ea != null && eb != null && ea != eb && Active(ea, eb);
    }

    private static bool SameCivilization(Kingdom a, Kingdom b) =>
        CultureService.SameKin(CultureService.GetRealmCulture(a), CultureService.GetRealmCulture(b));

    // 两个皇帝之间的好感(见 EmpireCraftOpinionAddition)
    public static int EmperorRivalry(Kingdom a, Kingdom b)
    {
        // 宗主与藩国不是两个皇帝(见 VassalCourt)
        if (Bound(a, b) || VassalCourt.Tied(a, b)) return 0;
        // 两个近代国家：没有"天下只容一个皇帝"这回事(以前同文明的英法、两德也互相 -200，压过理念与阵营)，只按远近略有相忌
        bool modern = BothModern(a, b);
        if (SameCivilization(a, b) && !modern) return SameCivilizationRivalry;
        int proximity = Proximity(a, b);
        return modern ? Mathf.RoundToInt(proximity * ConnectivitySystem.Config.modern_rivalry_scale) : proximity;
    }

    private static int Proximity(Kingdom a, Kingdom b)
    {
        if (a.capital == null || b.capital == null) return -20;
        float isolation = ConnectivitySystem.Isolation(a, b, ConnectivityMode.People);
        if (isolation >= 0f)
        {
            ConnectivityConfig config = ConnectivitySystem.Config;
            return isolation >= config.rivalry_far_isolation ? config.rivalry_far
                : isolation >= config.rivalry_mid_isolation ? config.rivalry_mid
                : config.rivalry_near;
        }
        float distance = Vector2.Distance(a.capital.city_center, b.capital.city_center);
        return distance > 300f ? -5 : distance > 150f ? -20 : -50;
    }

    private static bool BothModern(Kingdom a, Kingdom b) => StateModernization.IsModernPower(a) && StateModernization.IsModernPower(b);

    // 通好之国的好感
    public static int PactOpinionOf(Kingdom main, Kingdom target) =>
        main != null && target != null && main.IsEmpire() && target.IsEmpire() && Bound(main, target) ? PactOpinion : 0;

    public static void TryYearlyScan()
    {
        if (World.world == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR) return;
        // 世界法则「禁止AI通好」(见 DiplomacyLaws)
        if (DiplomacyLaws.PactBlocked) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getYearsSince(_lastScan) < 1) return;
        _lastScan = now;
        // 逐对分帧做，次序照旧
        Yearly.StartEach(Pairs, pair =>
        {
            (Empire a, Empire b) = pair;
            if (!Counts(a) || !Counts(b)) return;
            try
            {
                Consider(a, b);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][通好] {a.GetEmpireName()}、{b.GetEmpireName()} 结算失败: {exception.Message}");
            }
        }, batch: 12);
    }

    private static readonly YearlySlices Yearly = new("年度扫描·大国通好·分帧");

    private static bool Counts(Empire empire) => empire?.data != null && !empire.isRekt() && !empire.IsArchived() &&
                                                 empire.CoreKingdom?.data != null && !empire.CoreKingdom.isRekt();

    private static List<(Empire, Empire)> Pairs()
    {
        List<Empire> empires = ModClass.EMPIRE_MANAGER.Where(Counts).ToList();
        var pairs = new List<(Empire, Empire)>();
        for (int i = 0; i < empires.Count; i++)
        for (int j = i + 1; j < empires.Count; j++) pairs.Add((empires[i], empires[j]));
        return pairs;
    }

    private static void Consider(Empire a, Empire b)
    {
        Kingdom ca = a.CoreKingdom, cb = b.CoreKingdom;
        if (Active(a, b) || SameCivilization(ca, cb) || ca.isInWarWith(cb) || BarredByConquest(ca, cb)) return;
        // 两个近代国家改走近代条约(互不侵犯、同盟，见 Diplomacy/Modern)，不再结古式的通好；已结的约照旧到期
        if (BothModern(ca, cb)) return;
        ConnectivityConfig config = ConnectivitySystem.Config;
        // 约满不久的不续；手上的约已经够数的不再添
        if (Pacts(a).TryGetValue(b.id, out double last) && last >= 0d &&
            Date.getYearsSince(last) < PactYears + config.pact_renew_gap_years) return;
        if (ActiveCount(a) >= config.pact_max_partners || ActiveCount(b) >= config.pact_max_partners) return;
        // 交情到了才通好：两边好感都要够(取低的一边)，越好越容易
        int opinionA = World.world.diplomacy?.getOpinion(ca, cb)?.total ?? 0;
        int opinionB = World.world.diplomacy?.getOpinion(cb, ca)?.total ?? 0;
        if (Math.Min(opinionA, opinionB) < config.pact_min_opinion_common_enemy) return;
        bool common = ca.getEnemiesKingdoms().Intersect(cb.getEnemiesKingdoms()).Any();
        if (UnityEngine.Random.value >= config.PactChance(opinionA, opinionB, common, RivalFaith(ca, cb))) return;
        // 够不着的不通好(见类头)：先掷机会再量远近，省得每年两两都量
        if (!(ConnectivitySystem.CanContactEither(ca, cb) ?? WarReach.Reachable(ca, cb))) return;
        double now = World.world.getCurWorldTime();
        Pacts(a)[b.id] = now;
        Pacts(b)[a.id] = now;
        bool modern = StateModernization.IsModernPower(ca) && StateModernization.IsModernPower(cb);
        string text = string.Format(LM.Get(modern ? "great_power_pact_history_modern" : "great_power_pact_history"), a.GetEmpireName(), b.GetEmpireName(), Title(ca), Title(cb));
        a.RecordHistory(directContent: text, kingdomId: ca.id);
        b.RecordHistory(directContent: text, kingdomId: cb.id);
        TranslateHelper.LogEventMessage(text, ca);
    }

    private static int ActiveCount(Empire empire)
    {
        int count = 0;
        foreach (long id in Pacts(empire).Keys)
        {
            Empire other = ModClass.EMPIRE_MANAGER.get(id);
            if (other?.data != null && !other.isRekt() && Active(empire, other)) count++;
        }
        return count;
    }

    // 信仰相斥：两国国教不是同一本宗(教派随本宗，见 ReligionSphere.Root)，且至少一方奉排他之教
    private static bool RivalFaith(Kingdom a, Kingdom b)
    {
        Religion ra = ReligionSphere.Root(a?.religion), rb = ReligionSphere.Root(b?.religion);
        if (ra?.data == null || rb?.data == null || ra == rb) return false;
        return ReligionFaith.IsExclusive(ra) || ReligionFaith.IsExclusive(rb);
    }

    // 编旗的政权(入关前的后金也算)要入主中原：不与华夏各朝通好(一纸三十年互不侵犯，入关就打不下去了)
    private static bool BarredByConquest(Kingdom a, Kingdom b) =>
        BannerSystem.Organized(a) && IsHuaxia(b) || BannerSystem.Organized(b) && IsHuaxia(a);

    private static bool IsHuaxia(Kingdom kingdom) =>
        InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(kingdom)) == "Huaxia";

    private static string Title(Kingdom core)
    {
        Regimes.RegimeType? regime = core.GetRegime()?.type;
        // 共和国元首照元首称号(以前陕甘宁边区"互认总统、皇帝之号")；剧本定下的职位优先
        Empire empire = core.GetEmpire();
        if (empire != null && empire.CoreKingdom == core && RepublicSystem.IsRepublic(empire)) return RepublicSystem.GetHeadOfStateTitle(empire);
        if (empire != null && empire.CoreKingdom == core && RepublicSystem.CustomHeadTitle(empire) is string custom) return custom;
        return regime == null ? LM.Get("actor_emperor_B") : LM.Get(DynastyNaming.RankKey(regime.Value, 0, core));
    }

    // 依约相助(王国 AI 每月一查，帝国核心自己查)
    public static void Aid(Kingdom core)
    {
        Empire empire = core?.GetEmpire();
        if (empire?.data?.diplomatic_pacts == null || empire.CoreKingdom != core || core.hasEnemies() ||
            UnityEngine.Random.value >= AidChance) return;
        foreach (long partnerId in empire.data.diplomatic_pacts.Keys.ToList())
        {
            Empire partner = ModClass.EMPIRE_MANAGER.get(partnerId);
            Kingdom ally = partner?.CoreKingdom;
            if (ally?.data == null || ally.isRekt() || !Active(empire, partner)) continue;
            War war = ally.getWars().FirstOrDefault(candidate =>
                candidate?.data != null && candidate.isAlive() && !candidate.hasEnded() && candidate.isDefender(ally) &&
                !candidate.hasKingdom(core) && candidate.main_attacker?.GetEmpire() != empire);
            Kingdom attacker = war?.main_attacker;
            if (attacker?.data == null || attacker.isRekt() || EmpirePeacePatch.HasLeft(core, war, joiningAttackers: false) ||
                WarSituation.TooBusyForWar(core) || CorpsSystem.CannotFundWar(core) || !WarGate.CanDeclare(core, attacker) ||
                !WarReach.Reachable(core, attacker)) continue;
            // 不帮异教打同教
            if (RivalFaith(core, ally) && !RivalFaith(core, attacker)) continue;
            war.joinDefenders(core);
            if (!war._list_defenders.Contains(core)) continue;
            TranslateHelper.LogEventMessage(string.Format(LM.Get("great_power_aid"), empire.GetEmpireName(),
                partner.GetEmpireName(), attacker.GetKingdomName()), core);
            return;
        }
    }
}
