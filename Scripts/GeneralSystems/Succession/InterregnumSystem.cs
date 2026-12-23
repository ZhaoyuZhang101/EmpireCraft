using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 绝嗣裂土(用户 2026-10-16："皇帝绝嗣直接裂开算了，然后可能会有人自称是后代然后多方称帝，都说自己是正统。
// 或者说自己有传国玉玺……然后再次统一这样")：皇帝崩、皇族已无可立之人(议立开列不出宗室，见 SuccessionCouncilSystem.Open)，
// 不再劝进外姓，天下无主、各地散伙(用户："皇族绝嗣也弄一下，别搞外姓了，直接各地散伙得了")——
//   · 京城：权臣、重臣(没有就京城官员)据京城即皇帝位(直接即位，朝廷易代)；
//   · 强藩：成员国全部离开帝国；最强的至多三家(至少三城、有成年君主)各据其地称帝(称帝不成的就地自立)，其余各自自立：
//       华夏帝国原来佩着传国玉玺的(见 ImperialSealSystem)，玉玺一半留在京城、一半流落到一家强藩手里，那一家法统 +15；
//       一家自称先帝之后，法统 +10；其余拥兵称帝；
//   · 此后各方互争正统，天下大势按乱世→统一战争走(见 UnificationSystem)，同文化帝国上限不拦这一回。
// 两朝分治、可以迎立另一朝兼承大统的不裂土；周制天下、原始部落联盟也不裂土，照旧议立。
public static class InterregnumSystem
{
    private const int MinClaimantCities = 3, MaxClaimants = 3, SealMandate = 15, DescentMandate = 10;

    private static bool Applies(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        // 义帝绝嗣由盟主另迎宗室，迎不到各自散去(见 RighteousEmperor.Succeed)
        if (RighteousEmperor.Active(empire)) return false;
        if (core == null || core.isRekt() || RepublicSystem.IsRepublic(empire) || ShanrangSystem.Elective(empire)) return false;
        RegimeType? type = core.GetRegime()?.type;
        if (type == null || type == RegimeType.ZhouFeudalism || RegimeManager.IsPrimitive(type) || !RegimeManager.IsMonarchy(type))
            return false;
        return !EmpirePartitionSystem.CanUnite(empire, out _);
    }

    private static double Might(Kingdom kingdom)
    {
        try
        {
            return kingdom.GetNationalPower();
        }
        catch
        {
            return kingdom.cities?.Count ?? 0;
        }
    }

    // 据地称帝的新帝国承接旧朝廷的积弊与王朝积弊，开国之君不得开国气象(见 Empire.FounderGrace)；
    // 王朝年岁也接着算(改朝换代三档之"保留"，用户 2026-10-26：以前称帝时归零，按新朝慢速滋生)
    private static void InheritDecline(Empire from, Empire to)
    {
        if (from?.data == null || to?.data == null) return;
        to.data.inherited_decline = true;
        DynasticCycleSystem.Inherit(to, DynasticCycleSystem.Capture(from), DynasticCycleSystem.Transition.Keep);
    }

    // 议立开列不出宗室时调用(SuccessionCouncilSystem.Open)，或权臣废帝而宗室无人可立(EmpirePartitionSystem)：
    // 裂土成了返回真(京城已立新君，议立作罢)；opening 为空时史册开头写"某崩，皇族绝嗣"
    public static bool TryFracture(Empire empire, PersonalClanIdentity predecessor, Actor court, string opening = null)
    {
        if (!Applies(empire) || court?.data == null || court.isRekt() || !court.isAlive()) return false;
        // 不许自立(见 SecessionGate)：不裂土，照旧议立
        if (SecessionGate.Forbids("绝嗣裂土", empire.GetEmpireFullName())) return false;
        Kingdom core = empire.CoreKingdom;
        List<Kingdom> regions = empire.kingdoms_list
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != core && kingdom.capital != null &&
                              (kingdom.cities?.Count ?? 0) >= MinClaimantCities && kingdom.RulerPerson().Alive &&
                              kingdom.RulerPerson().Adult && !KingdomRulers.IsRulerOf(PersonView.Of(court), kingdom))
            .OrderByDescending(Might).Take(MaxClaimants).ToList();
        string fallen = predecessor?.name ?? LM.Get("label_none");
        City capital = core.capital;
        bool hasSeal = ImperialSealSystem.HeldBy(empire);
        // 皇族绝嗣、京城另立：前朝宗室(远支、女眷)封公奉祀，不清除(见 FallenDynastySystem)
        if (!FallenDynastySystem.Expect(empire, FallenDynastySystem.Mode.Acclaimed, () => empire.InstallHeadOfState(court)))
        {
            LogService.LogWarning($"[EmpireCraft][绝嗣裂土] {empire.GetEmpireFullName()} 京城立 {court.getName()} 不成，照旧议立");
            return false;
        }
        // 玉玺(只有华夏有)一半留在京城，一半流落到某家强藩手里；没有玉玺的不分
        int sealAt = !hasSeal ? -2 : regions.Count == 0 || UnityEngine.Random.value < 0.5f ? -1 : UnityEngine.Random.Range(0, regions.Count);
        int descentAt = regions.Count > 1 || sealAt < 0 ? Enumerable.Range(0, regions.Count).FirstOrDefault(i => i != sealAt) : -1;
        var texts = new List<string> { opening ?? string.Format(LM.Get("interregnum_fracture_history"), fallen) };
        texts.Add(string.Format(LM.Get(sealAt == -1 ? "interregnum_court_seal_history" : "interregnum_court_history"),
            court.getName(), capital?.GetCityName() ?? ""));
        if (sealAt == -1) ImperialSealSystem.Give(empire, announce: false);
        var claimants = new List<(Kingdom seat, Empire realm)> { (core, empire) };
        for (int i = 0; i < regions.Count; i++)
        {
            Kingdom region = regions[i];
            string ruler = region.RulerPerson().Name, seatName = region.capital.GetCityName();
            // 行政区名(离开帝国前认，离开后就不算行政区了)：称帝时不拿它当国号(见 RealmNamingSystem.BeginFractureFounding)
            string regionName = region.EnsureKingdomCoreName();
            empire.leave(region, isLeave: false);
            Empire rival = null;
            // 禁止帝国：强藩不据地称帝，只自立(下面按称帝不成走，用户 2026-12-08 "世界法则不生效")
            try
            {
                if (!EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled())
                {
                    RealmNamingSystem.BeginFractureFounding(regionName);
                    try { rival = ModClass.EMPIRE_MANAGER.NewEmpire(region, allowCultureRival: true, forceNewCore: true); }
                    finally { RealmNamingSystem.EndFractureFounding(); }
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][绝嗣裂土] {region.name} 称帝失败: {exception.Message}");
            }
            // 争位的各方承接的是同一个衰败的朝廷：积弊、王朝积弊照旧(用户 2026-10-21 选"收窄开国气象")
            InheritDecline(empire, rival);
            // 一片地一个帝国法理(用户 2026-10-20 定)：据地称帝者另立的法理只是与京城朝廷并立时的伪法理，
            // 不把旧法理的王国法理挖走；朝廷亡了、自己据有旧法理过半时并回旧法理(见 ImperialLegitimacyChallengeService.TryLegitimizeFalseCore)
            // 据的是一片地方自己的帝国法理(按它起了国号、绑了它)的不算伪法理；按帝国法理起了号、那个法理却还归朝廷没绑上的照算
            if (rival?.data == null || rival.data.name_source != RealmNamingSystem.SourceEmpireTitle ||
                EmpireCoreManager.Get(rival)?.id != rival.data.named_core_id)
                RealmNamingSystem.MarkProvisionalCore(rival, empire);
            if (rival?.data == null)
            {
                texts.Add(string.Format(LM.Get("interregnum_claim_independent_history"), ruler, seatName));
                claimants.Add((region, null));
                continue;
            }
            string key = i == sealAt ? "interregnum_claim_seal_history"
                : i == descentAt ? "interregnum_claim_descent_history" : "interregnum_claim_army_history";
            if (i == sealAt)
            {
                rival.AddMandate(SealMandate);
                ImperialSealSystem.Give(rival, announce: false);
            }
            else if (i == descentAt) rival.AddMandate(DescentMandate);
            texts.Add(string.Format(LM.Get(key), ruler, seatName, rival.GetEmpireFullName()));
            claimants.Add((region, rival));
        }
        // 其余成员国各自散伙自立
        int scattered = 0;
        foreach (Kingdom kingdom in empire.kingdoms_list.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom == core) continue;
            empire.leave(kingdom, isLeave: false);
            scattered++;
        }
        if (scattered > 0) texts.Add(string.Format(LM.Get("interregnum_scatter_history"), scattered));
        // 京畿的甲等世家据城自守，其余世家各附郡望所在的一方(见 GentrySystem)
        GentrySystem.OnFracture(empire);
        GentrySystem.ChooseSides(claimants.Select(claimant => claimant.realm));
        foreach ((Kingdom _, Empire realm) in claimants)
            realm?.recalculate();
        World.world.zone_calculator?.dirtyAndClear();
        string content = string.Join("", texts);
        LogService.LogInfo("[EmpireCraft][绝嗣裂土] " + content);
        foreach ((Kingdom seat, Empire realm) in claimants)
            realm?.RecordHistory(directContent: content, kingdomId: seat?.id ?? -1L);
        TranslateHelper.LogEventMessage(content, core);
        return true;
    }
}
