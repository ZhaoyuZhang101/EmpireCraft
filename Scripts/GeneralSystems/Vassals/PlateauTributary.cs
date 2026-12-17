using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 高寒高原之国的臣服(用户 2026-12-18 "考虑下历史上乌斯藏是如何臣服明朝的"，五条照办)：大军没有打进腹地，
// 靠接手前朝名分、就地册封、厚赐和边上的门户维系，本地首领自己管自己。
//   · 不打仗只称臣受封，做朝贡国，不举国并入、不自愿做成员国(见 UnificationSystem.Submissions、Empire.canJoin)；
//   · 来不来朝看宗主的正统，和守着几座高原边上的门户(Yearly)；正统低了、回赐断了逐年离心(Estrange，接在每年纳贡上)；
//   · 回赐同游牧朝贡国，一到两倍(见 TributaryRelations.AfterTribute)；
//   · 称臣期间宗主不打它，共主平定、统一天下也不打(Spared)；它叛离、投了别家才能出兵；
//   · 真打下来的设羁縻，本地首领世守(见 WarGoalSystem.QueueAnnex、WarObjective.CanJimi)；
//   · 外来的军队在高原上进攻另掉组织度、推进慢(Outsider；见 LogisticsSystem.Attrition、FrontSystem.Smooth)。
// 只管都城在高寒高原、与对方不是同一天下文化的国家；两边都在高原上的照一般的规矩。剧本定的、神力定的从属不动。
public static class PlateauTributary
{
    private static PlateauRules Rules => PlateauRules.Config;
    private static readonly Dictionary<int, (double at, float share)> Shares = new();
    private const int RefreshYears = 5;
    private static object _world;
    private static double _lastYear = -1d;

    public static void ResetWorldState()
    {
        Shares.Clear();
        _world = null;
        _lastYear = -1d;
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    // 这块地周边一片里高寒高原占陆地几成(地形少变，几年重算一次)
    public static float Share(TileZone zone)
    {
        if (zone == null || PlateauTerrain.Alpine == null) return 0f;
        double now = World.world.getCurWorldTime();
        if (Shares.TryGetValue(zone.id, out var hit) && now >= hit.at && Date.getYearsSince(hit.at) < RefreshYears) return hit.share;
        int land = 0, alpine = 0, reach = Math.Max(0, Rules.window);
        for (int dx = -reach; dx <= reach; dx++)
            for (int dy = -reach; dy <= reach; dy++)
            {
                (int l, int a) = TerrainSystem.AlpineCounts(World.world.zone_calculator.getZone(zone.x + dx, zone.y + dy));
                land += l;
                alpine += a;
            }
        float share = land == 0 ? 0f : alpine / (float)land;
        if (Shares.Count > 20_000) Shares.Clear();
        Shares[zone.id] = (now, share);
        return share;
    }

    public static bool Highland(TileZone zone) => zone != null && Rules.Highland(Share(zone));

    public static bool Highland(Kingdom kingdom) => Alive(kingdom) && Highland(kingdom.capital?.getTile()?.zone);

    // subject 是高原之国，lord 是外来的
    public static bool Applies(Kingdom lord, Kingdom subject) =>
        Alive(lord) && lord != subject && Highland(subject) && !Highland(lord) &&
        !CultureService.SameKin(CultureService.GetRealmCulture(lord), CultureService.GetRealmCulture(subject));

    // 已向本帝国称臣的高原之国：不打
    public static bool Spared(Kingdom lord, Kingdom subject)
    {
        Empire own = lord?.GetEmpire();
        return own != null && subject?.GetTakenAllianceEmpire() == own && Applies(lord, subject);
    }

    // 帝国守着几座高原边上的门户
    public static int Gates(Empire empire)
    {
        int count = 0;
        foreach (Kingdom member in empire?.kingdoms_list ?? new List<Kingdom>())
            foreach (City city in member?.cities ?? new List<City>())
                if (city?.data != null && !city.isRekt() && Rules.Gate(Share(city.getTile()?.zone)) && ++count >= Rules.gate_most) return count;
        return count;
    }

    // 每年纳贡之后添的离心(cut：这一年没有回赐)
    public static float Estrange(Kingdom tributary, Empire empire, bool cut) =>
        Applies(empire?.CoreKingdom, tributary) ? Rules.Estrange(empire.Legitimacy, Gates(empire), cut) : 0f;

    // 回赐几倍，不归这里管的为空
    public static float? GiftShare(Kingdom tributary, Empire empire) =>
        Applies(empire?.CoreKingdom, tributary) ? SteppeRules.GiftShare(empire.Legitimacy, DynasticCycleSystem.InCrisis(empire)) : null;

    // 不战而降的：称臣受封，不并入。不归这里管的返回假；收不成朝贡的也不并入
    public static bool SubmitsInstead(Kingdom lord, Kingdom subject)
    {
        if (!Applies(lord, subject)) return false;
        if (!Spared(lord, subject) && TributaryRelations.Submit(lord, subject)) Record(lord, subject);
        return true;
    }

    // 打下来的设羁縻：能不能设(帝国施行羁縻、对方还没在帝国里)
    public static bool KeepsChiefs(Kingdom lord, Kingdom subject) =>
        Applies(lord, subject) && JimiSystem.Enacted(lord.GetEmpire()) && !subject.IsEmpire() && !subject.IsInEmpire() &&
        (subject.cities?.Count ?? 0) <= Rules.jimi_cities;

    // 上高原吃亏的外来之国：都城不在高原，也不是游牧、青藏文化
    private static bool Outsider(Kingdom kingdom) =>
        Alive(kingdom) && !AnimalHusbandrySystem.IsNomadic(kingdom) && CultureService.GetRealmCulture(kingdom) != "Xizang" && !Highland(kingdom);

    // 难打的高原地块：外缘那一圈(山口)不算
    private static bool Thin(TileZone zone) => Highland(zone) && TerrainSystem.PlateauSide(zone) != TerrainSystem.EdgeSide;

    // 这一国的军在这块地上进攻，每月另掉多少组织度
    public static float OrgLoss(Kingdom kingdom, TileZone zone) =>
        !Thin(zone) || !Outsider(kingdom) ? 0f : Rules.OrgLoss(TechnologySystem.GetEraTier(CultureService.GetRealmCulture(kingdom)));

    // 推进快慢的倍数
    public static float Pace(Kingdom kingdom, TileZone zone) => Thin(zone) && Outsider(kingdom) ? Rules.outsider_pace : 1f;

    // 每年：没有宗主的高原之国看谁值得来朝，正统高、守着门户的机会大
    public static void Tick()
    {
        MapBox world = World.world;
        if (world?.kingdoms == null || ModClass.IS_CLEAR || ModClass.EMPIRE_MANAGER == null || PlateauTerrain.Alpine == null || DiplomacyLaws.TributeBlocked) return;
        double now = world.getCurWorldTime();
        if (!ReferenceEquals(_world, world) || now < _lastYear)
        {
            // 读档后头一年不判
            _world = world;
            _lastYear = now;
            return;
        }
        if (Date.getYearsSince(_lastYear) < 1) return;
        _lastYear = now;
        foreach (Kingdom kingdom in world.kingdoms.list.ToList())
        {
            try
            {
                Consider(kingdom);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][高原] 来朝结算失败: {exception.Message}");
            }
        }
    }

    private static void Consider(Kingdom kingdom)
    {
        if (!Alive(kingdom) || kingdom.wild || !kingdom.isCiv() || !Highland(kingdom) || !kingdom.HasRulerPerson() || kingdom.IsEmpire() ||
            kingdom.IsInEmpire() || kingdom.HasTakenAlliance() || kingdom.HasGivenAlliance() || kingdom.hasEnemies() ||
            TribalFissionService.IsTribal(kingdom) || FeudalVassalService.GetOverlord(kingdom) != null ||
            Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return;
        double own = Math.Max(1d, WarSituation.Power(kingdom));
        Empire best = null;
        float chance = 0f;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || !Applies(empire.CoreKingdom, kingdom) ||
                !FeudalConquestService.HasTributeInstitution(empire) || DynasticCycleSystem.InCrisis(empire)) continue;
            float value = Rules.SubmitChance(empire.Legitimacy, 0);
            if (value <= 0f || WarSituation.Power(empire) < own * Rules.power_lead || !TributaryRelations.InReach(kingdom, empire)) continue;
            value = Rules.SubmitChance(empire.Legitimacy, Gates(empire));
            if (value <= chance) continue;
            best = empire;
            chance = value;
        }
        if (best == null || UnityEngine.Random.value >= chance) return;
        kingdom.JoinTakenAlliance(best);
        if (kingdom.GetTakenAllianceEmpire() == best) Record(best.CoreKingdom, kingdom);
    }

    private static void Record(Kingdom lord, Kingdom subject)
    {
        Empire empire = lord.GetEmpire();
        string text = string.Format(LM.Get("plateau_submit_history"), subject.GetKingdomName(), empire?.GetEmpireName() ?? lord.GetKingdomName());
        EventRecorder.Record(subject, text);
        EventRecorder.Record(lord, text);
        TranslateHelper.LogEventMessage(text, lord);
        LogService.LogInfo($"[EmpireCraft][高原] {text}(正统{empire?.Legitimacy}，门户{Gates(empire)})");
    }
}
