using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世家在朝(用户 2026-10-27 问答选"朝堂话语权")：
//   · 朝廷与世家(帝国的 gentry_favor，-100~100)：每年向选官之制定的底色靠一成——九品中正 30、察举 15、世卿世禄 5、科举 -20、
//     两班 20(朝鲜：科举只取士族子弟)；
//     世家子弟补官 +0.5、修氏族志(升的家数×2 − 降的家数×3)、抑豪强 -25、世家女入宫 +10、篡位者出自世家 +10 / 起于寒门 -15、
//     世家相争 -3。40 以上法统每年 +1，-40 以下 -1(世家势力合计每 500 再多 1，至多 3)；
//   · 各家立场：看每家与本朝的恩义(朝廷关系折半 + 在任的人 + 恩怨，见 GentrySystem.Bonds)，30 以上亲附、-30 以下离心，其余中立；
//   · 改革阻力：推改革的政权里世家的势力合计(门第 × 族众系数，每 150 算 1，至多 4，见 GentrySystem.Kin)——
//     触动世家利益的(科举、均田，或反对贵族、地主的)反对 +8×权重(至多 35)；
//     合世家心意的(九品中正、察举，或贵族、地主支持的)支持 +6×权重(至多 25)。
public static partial class GentrySystem
{
    public const float FavorHigh = 40f, FavorLow = -40f;
    private const float FavorDrift = 0.1f, FavorNineRank = 30f, FavorRecommendation = 15f, FavorHereditary = 5f, FavorExam = -20f,
        FavorYangban = 20f;
    private const string YangbanNode = "huaxia_yangban";
    public const float FavorAppoint = 0.5f, FavorCurb = -25f, FavorEmpress = 10f, FavorGentryUsurper = 10f, FavorUpstart = -15f,
        FavorFeud = -3f;
    private const float LeanOppose = 8f, LeanOpposeCap = 35f, LeanSupport = 6f, LeanSupportCap = 25f, LeanWeightCap = 4f,
        LeanPer = 150f, CourtSwayPer = 500f;
    private const int CourtSwayMax = 3;

    public static float Favor(Empire empire) => empire?.data?.gentry_favor ?? 0f;

    // 王国不记朝廷关系，只按选官之制的底色
    public static float Favor(CompanyRealm realm) => realm == null ? 0f : realm.IsEmpire ? Favor(realm.Empire) : FavorBase(realm.Core);

    public static void ShiftFavor(Empire empire, float delta)
    {
        if (empire?.data == null || delta == 0f) return;
        empire.data.gentry_favor = Mathf.Clamp(empire.data.gentry_favor + delta, -100f, 100f);
    }

    // 选官之制定的底色(照帝国核心的制度文化)
    private static float FavorBase(Kingdom core)
    {
        string culture = CultureService.GetInstitutionCulture(core);
        if (!CultureService.IsValidCulture(culture)) return 0f;
        // 两班(朝鲜，用户 2026-12-22)：科举照开，只取士族子弟，朝廷与世家亲睦
        if (InstitutionSystem.IsEnacted(culture, YangbanNode)) return FavorYangban;
        if (InstitutionSystem.IsEnacted(culture, ExamNode)) return FavorExam;
        if (InstitutionSystem.IsEnacted(culture, NineRankNode)) return FavorNineRank;
        return InstitutionSystem.IsEnacted(culture, RecommendationNode) ? FavorRecommendation : FavorHereditary;
    }

    // 每年(一轮门第结算开始时)：有世家的帝国，朝廷关系向底色靠、按关系增减法统；世家相争(见 GentrySystem.Events)
    private static void YearlyCourt()
    {
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.CoreKingdom == null) continue;
            List<SpecificClan> clans = Of(empire);
            if (clans.Count == 0) continue;
            float favor = empire.data.gentry_favor;
            empire.data.gentry_favor = Mathf.Clamp(favor + (FavorBase(empire.CoreKingdom) - favor) * FavorDrift, -100f, 100f);
            // 世家势力越大，亲睦时托举、猜忌时掣肘越重
            int sway = Mathf.Min(CourtSwayMax, 1 + Mathf.FloorToInt(Influence(clans) / CourtSwayPer));
            if (empire.data.gentry_favor >= FavorHigh) empire.AddMandate(sway);
            else if (empire.data.gentry_favor <= FavorLow) empire.AddMandate(-sway);
            TryFeud(empire, clans);
            TryConsort(empire, clans);
            // 门阀的势头：专权时皇权旁落，换了档记史(见 GentrySystem.Politics)
            YearlyGrip(empire);
        }
    }

    // 族中在任的(纯净地图下的纯数据官员、城主也算，见 Serving)
    public static int InOffice(SpecificClan clan) => clan.LivingPeople.Count(Serving);

    // 改革阻力(见 InstitutionSystem.CalculatePoliticalBalance)：返回要加的支持、反对
    public static (float support, float opposition) ReformLean(InstitutionRealm realm, InstitutionNodeConfig node)
    {
        if (realm == null || node?.politics == null) return (0f, 0f);
        float weight = LeanWeight(realm);
        if (weight <= 0f) return (0f, 0f);
        bool hurts = node.id == ExamNode || node.id == EqualFieldNode ||
                     node.politics.oppose_classes.TryGetValue(SocialClass.Noble, out float noble) && noble >= 0.3f ||
                     node.politics.oppose_classes.TryGetValue(SocialClass.Landlord, out float landlord) && landlord >= 0.3f;
        if (hurts) return (0f, Mathf.Min(LeanOpposeCap, weight * LeanOppose));
        bool pleases = node.id == NineRankNode || node.id == RecommendationNode ||
                       node.politics.support_classes.TryGetValue(SocialClass.Noble, out float nobleSupport) && nobleSupport >= 0.5f ||
                       node.politics.support_classes.TryGetValue(SocialClass.Landlord, out float landlordSupport) && landlordSupport >= 0.5f;
        return pleases ? (Mathf.Min(LeanSupportCap, weight * LeanSupport), 0f) : (0f, 0f);
    }

    // 世家的分量只看政权、不看是哪一项。AI 推改革一趟逐个节点问(一百多项)，帝国那一支每问一回都把全部宗族扫一遍再排序(后期四万族)，
    // 一趟一百多毫秒。同一帧、同一时刻、同一政权记一份，只在主线程记
    private static (object realm, int frame, double at, float weight) _leanWeight;

    private static float LeanWeight(InstitutionRealm realm)
    {
        object key = realm.IsEmpire ? realm.Empire : realm.Kingdom;
        double at = World.world != null ? World.world.getCurWorldTime() : -1d;
        int frame = EmpireCraft.Scripts.HelperFunc.FrameStamp.Current;
        bool main = EmpireCraft.Scripts.HelperFunc.FrameStamp.OnMainThread;
        if (main && key != null && ReferenceEquals(_leanWeight.realm, key) && _leanWeight.frame == frame && _leanWeight.at == at)
            return _leanWeight.weight;
        IEnumerable<SpecificClan> clans = realm.IsEmpire
            ? Of(realm.Empire)
            : GentryIds.Select(SpecificClanManager.Get).Where(clan => clan != null && clan.gentry && Seat(clan)?.kingdom == realm.Kingdom);
        float weight = Mathf.Min(LeanWeightCap, Influence(clans) / LeanPer);
        if (main) _leanWeight = (key, frame, at, weight);
        return weight;
    }
}
