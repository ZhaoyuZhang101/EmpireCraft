using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 末年诸事(用户 2026-12-22 "继续做后面几条末年设定"，七条全做，对策走朝堂奏议)：
//   大疫(EpidemicSystem，每月)、宗禄(RoyalStipend)、钱法(CoinageSystem)、河工(DikeSystem)、戍卒哗变与裁驿裁兵(GarrisonMutiny)、
//   谶语(ProphecySystem)、冒名宗室与遗民复国(PretenderSystem)，后六样各占帝国年结的一步(见 ConstitutionalEconomySystem.YearSteps)。
// 这里收各处共用的：王朝积弊、城的安定度、朝堂议题的紧迫度、起事。数在根目录 LateDynastyRules.json
public static class LateDynasty
{
    private static LateDynastyRules Rules => LateDynastyRules.Config;

    // 推高王朝积弊(见 DynasticCycleSystem.Update)：钱法败坏、疫城占比
    public static float StrainDelta(Empire empire) =>
        CoinageSystem.StrainDelta(empire) + EpidemicSystem.Share(empire) * Rules.epidemic.strain;

    // 城的税收不上来的(见 TreasurySystem)：矿监激起罢市、私盐、海寇据点
    public static float TaxFactor(City city, TreasuryCategory category) =>
        MiningCommissioners.TaxFactor(city, category) * SaltSmuggling.TaxFactor(city, category) * PirateSystem.TaxFactor(city, category);

    // 城的安定度另扣(见 CityStabilitySystem.LocalPressures)：大疫、河决、钱法、官军扰民、矿监、海寇
    public static float StabilityLoss(City city, out string detail)
    {
        detail = "";
        if (city?.data == null || city.isRekt()) return 0f;
        float total = 0f;
        string text = "";
        void Add(float loss, string key)
        {
            if (loss < 0.5f) return;
            total += loss;
            text = text.Length == 0 ? LM.Get(key) : text + " / " + LM.Get(key);
        }
        Add(EpidemicSystem.StabilityLoss(city), "epidemic_stability_detail");
        Add(DikeSystem.StabilityLoss(city), "dike_stability_detail");
        Add(CoinageSystem.StabilityLoss(city), "coinage_stability_detail");
        Add(TroopConduct.StabilityLoss(city), "troop_abuse_stability_detail");
        Add(MiningCommissioners.StabilityLoss(city), "mine_envoy_stability_detail");
        Add(PirateSystem.StabilityLoss(city), "pirate_stability_detail");
        Add(SerfdomSystem.StabilityLoss(city), "serf_stability_detail");
        Add(HeresySystem.StabilityLoss(city), "heresy_stability_detail");
        Add(GuildSystem.StabilityLoss(city), "guild_stability_detail");
        Add(ConfessionSystem.StabilityLoss(city), "confession_stability_detail");
        Add(VikingSystem.StabilityLoss(city), "viking_stability_detail");
        Add(NomadCampSystem.FarLoss(city), "nomad_far_stability_detail");
        Add(NomadCampSystem.StruckLoss(city), "nomad_struck_stability_detail");
        detail = text;
        return total;
    }

    // 朝堂议题的紧迫度(见 ClaimAgendaSystem.GetUrgency)
    public static float Urgency(Empire empire, TemporaryFactionType type) => type switch
    {
        TemporaryFactionType.限宗禄 => RoyalStipend.Share(empire) is float share && share >= Rules.stipend.reform_line ? 8f + share * 40f : 0f,
        TemporaryFactionType.整顿钱法 => CoinageSystem.Debase(empire) is float level && level >= Rules.coinage.reform_line ? 8f + level * 20f : 0f,
        TemporaryFactionType.治河 => DikeSystem.Dike(empire) is float dike && dike < Rules.dike.works_line ? 6f + (1f - dike) * 20f : 0f,
        TemporaryFactionType.裁驿裁兵 => GarrisonMutiny.Tight(empire) ? EmpireBankruptcySystem.IsBankrupt(empire) ? 18f : 10f : 0f,
        TemporaryFactionType.招抚流寇 => Pacification.Urgency(empire),
        TemporaryFactionType.派矿监税使 => MiningCommissioners.DispatchUrgency(empire),
        TemporaryFactionType.撤矿监税使 => MiningCommissioners.RecallUrgency(empire),
        TemporaryFactionType.海禁 => PirateSystem.BanUrgency(empire),
        TemporaryFactionType.招抚海寇 => PirateSystem.PacifyUrgency(empire),
        _ => 0f
    };

    // 起事(照苛政民变的路数，见 HarshRuleSystem.StartUprising)：立国、开战、记起因、武装义军、记史书。
    // leader 不给就从城里百姓里出一个。history 的 {0} 城名、{1} 为首的人
    internal static Kingdom Raise(City city, PersonView leader, string reasonKey, string detail, float fervor, string historyKey, bool defiant = false)
    {
        if (city?.data == null || city.isRekt() || city.kingdom == null || city == city.kingdom.capital) return null;
        Kingdom origin = city.kingdom;
        // defiant：不认当朝的开国气象(见 RebellionSystem.CanDefy)，正统高起事照样难
        if (defiant ? !RebellionSystem.CanDefy(origin) || UnityEngine.Random.value >= RebellionSystem.ChanceFactor(origin)
                : !RisenRealms.CanRise(origin) || !ModernStability.PassRebellionGate(origin)) return null;
        if (!leader.Exists && CityPopulationSystem.AbstractPopulationEnabled) leader = RoleRecruit.Rebel(city);
        if (!leader.Exists)
            leader = PersonView.Of(city.units?.Where(actor => actor != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
                                                              !actor.IsRulerPerson() && actor.CanFoundCivKingdom())
                .OrderByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault());
        if (!leader.Exists) return null;
        RebellionCauseData cause = RebellionSystem.Capture(origin, city, reasonKey, detail);
        Kingdom rebel = KingdomFounding.Found(city, leader, rebellion: true);
        if (rebel == null) return null;
        if (!rebel.StartLocalRebelling(EmpireWarType.地方叛乱))
        {
            RebellionStartupService.RollbackCitySplit(city, origin, rebel);
            return null;
        }
        string cityName = city.GetCityName();
        if (string.IsNullOrWhiteSpace(rebel.GetOrCreate().rebel_banner_name)) rebel.data.name = FactionRebelNaming.CommonerName(cityName);
        War war = World.world.diplomacy.startWar(rebel, origin, WarTypeLibrary.rebellion);
        if (war == null)
        {
            RebellionStartupService.RollbackCitySplit(city, origin, rebel);
            return null;
        }
        war.SetEmpireWarType(EmpireWarType.地方叛乱);
        RebellionSystem.Record(rebel, war, cause);
        war.data.name = string.Format(LM.Get("harsh_uprising_war_name"), cityName);
        RebellionStartupService.RaiseUprisingMilitia(rebel, fervor);
        city.GetOrCreate().last_harsh_uprising = World.world.getCurWorldTime();
        string history = string.Format(LM.Get(historyKey), cityName, rebel.RulerPerson() is { Exists: true } king ? king.Name : leader.Name);
        Empire empire = origin.GetEmpire();
        if (empire != null && !empire.isRekt()) EventRecorder.Record(empire, history, rebel.RulerPerson(), origin);
        else EventRecorder.Record(origin, history, rebel.RulerPerson());
        LogService.LogInfo($"[EmpireCraft][末年] {origin.data.name} {history}");
        return rebel;
    }

    // 起事记下起因以后(见 RebellionSystem.Record)：应谶的姓、被裁的驿卒营兵添声势
    public static void OnRebellion(Kingdom rebel, RebellionCauseData cause)
    {
        if (rebel?.data == null || rebel.isRekt() || cause == null) return;
        try
        {
            Empire origin = cause.origin_empire_id >= 0 ? ModClass.EMPIRE_MANAGER?.get(cause.origin_empire_id) : null;
            float bonus = ProphecySystem.RebelBonus(origin, rebel) + GarrisonMutiny.LaidOffBonus(origin, cause.reason_key);
            if (bonus > 0f) RebellionStartupService.RaiseUprisingMilitia(rebel, bonus);
            // 产盐之城的民变由盐枭领头(见 SaltSmuggling)
            SaltSmuggling.OnRebellion(rebel, cause, origin);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][末年] {rebel.data.name} 起事加成失败: {exception.Message}");
        }
    }

    // 民间起事(流寇、被裁之人投奔的那几类)
    public static bool Commoner(string reasonKey) => reasonKey is "rebellion_reason_harsh_rule" or "rebellion_reason_land" or
        "rebellion_reason_famine" or "rebellion_reason_sect" or "rebellion_reason_corvee";
}
