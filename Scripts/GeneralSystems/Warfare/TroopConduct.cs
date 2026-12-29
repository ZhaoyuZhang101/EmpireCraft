using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 官军扰民(用户 2026-12-22 "先做前三条"，后果选"降安定、掠存粮""百姓投贼")：贼过如梳，兵过如篦——
//   · 每月(后勤结算之后，见 LogisticsSystem.MonthTick)：驻扎、路过本国(含同一帝国)城池的军扰得多凶(0~1)：
//     欠饷或克扣几成、王朝积弊过了五十以后、在打仗各占几分；主将残暴(邪恶、嗜血、贪婪)加重，正直、厌战、会治军(兵法到十八)的减轻；
//     不到一成五不算。一座城几支军取扰得最凶的一支；
//   · 扰到的城：几个月内安定度扣几分、每月存粮被掠走几成；记下扰得多凶，之后几年(逐年淡去)忠诚扣几分，更容易投向民变军
//     (见 EmpireCraftCityBehCheckJoinRebellion)，流寇打到这里裹挟的人多几成(见 RovingBands.Press)；
//   · 扰到六成以上的进史书，一个国一年至多一条。
// 起义军以战养战另有抄掠(见 RovingBands)，近代国家不算。数在 LateDynastyRules.json 的 conduct 一节。只在主线程
public static class TroopConduct
{
    private static LateDynastyRules.ConductRules Rules => LateDynastyRules.Config.conduct;

    private static readonly Dictionary<long, double> Chronicled = new();
    private static object _world;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    #region 对外

    // 扰过的城现在还记着几成(逐年淡去)
    public static float Level(City city)
    {
        if (!Alive(city) || World.world == null) return 0f;
        var data = city.GetOrCreate();
        if (data.troop_abuse <= 0f || data.troop_abuse_at < 0d) return 0f;
        double now = World.world.getCurWorldTime();
        float years = now < data.troop_abuse_at ? 0f : (float)Date.getYearsSince(data.troop_abuse_at);
        return Rules.Fade(data.troop_abuse, years);
    }

    // 流寇在这里裹挟的人乘几倍(见 RovingBands.Press)
    public static float PressFactor(City city) => Rules.enabled ? 1f + Level(city) * Rules.press_bonus : 1f;

    // 忠诚(城市忠诚的一项，见 EmpireCraftLoyaltyLibrary)
    public static int LoyaltyPenalty(City city) => Rules.enabled ? -Mathf.RoundToInt(Level(city) * Rules.loyalty) : 0;

    // 安定度另扣(见 LateDynasty.StabilityLoss)：扰过以后几个月内
    public static float StabilityLoss(City city)
    {
        if (!Rules.enabled || !Alive(city) || World.world == null) return 0f;
        var data = city.GetOrCreate();
        if (data.troop_abuse <= 0f || data.troop_abuse_at < 0d || World.world.getCurWorldTime() < data.troop_abuse_at ||
            Date.getMonthsSince(data.troop_abuse_at) >= Rules.stability_months) return 0f;
        return data.troop_abuse * Rules.stability;
    }

    #endregion

    #region 每月

    // 主将：残暴的加重，正直、厌战、会治军的减轻；没有主将的照常
    private static float General(CorpsData corps)
    {
        PersonView general = CorpsSystem.GeneralView(corps);
        if (!general.Exists) return 1f;
        bool cruel = general.HasTrait("evil") || general.HasTrait("bloodlust") || general.HasTrait("greedy");
        bool kind = general.HasTrait("honest") || general.HasTrait("pacifist");
        return Rules.General(cruel, kind, general.Stat("warfare"));
    }

    public static void Month(Kingdom kingdom, List<CorpsData> list, int months)
    {
        if (!Rules.enabled || list == null || list.Count == 0 || kingdom?.data == null || kingdom.isRekt() || World.world == null) return;
        if (CorpsSystem.Insurgent(kingdom) || ModernStability.IsModern(kingdom)) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            Chronicled.Clear();
        }
        var data = kingdom.GetOrCreate();
        float pay = Mathf.Max(data.corps_pay_shortfall, DynasticCycleSystem.PayArrears(kingdom));
        Empire empire = kingdom.GetEmpire();
        float pressure = empire != null ? DynasticCycleSystem.GetPressure(empire) : 0f;
        bool atWar = kingdom.hasEnemies();
        // 都不沾的(发足了饷、不在末世、不打仗)不用逐军看
        if (pay <= 0f && pressure <= Rules.late_from && !atWar) return;
        Kingdom realm = FrontSystem.Realm(kingdom);
        Dictionary<long, (City city, float level, CorpsData corps)> worst = null;
        foreach (CorpsData corps in list)
        {
            if (corps == null || corps.strength < 1f || corps.embarked) continue;
            City city = CorpsSystem.Zone(corps)?.city;
            if (!Alive(city) || city.kingdom == null || FrontSystem.Realm(city.kingdom) != realm) continue;
            float level = Rules.Level(pay, pressure, atWar, General(corps));
            if (level <= 0f) continue;
            worst ??= new Dictionary<long, (City, float, CorpsData)>();
            if (!worst.TryGetValue(city.data.id, out var had) || had.level < level) worst[city.data.id] = (city, level, corps);
        }
        if (worst == null) return;
        foreach ((City city, float level, CorpsData corps) in worst.Values) Abuse(kingdom, city, level, corps, Mathf.Max(1, months));
    }

    // 打散的兵在这座城周围抢掠(见 FrontSystem.Stragglers)：只记扰了多凶，忠诚、安定跟着掉
    internal static void Rout(City city, float level)
    {
        if (!Rules.enabled || level <= 0f || !Alive(city) || city.kingdom == null || ModernStability.IsModern(city.kingdom)) return;
        var data = city.GetOrCreate();
        data.troop_abuse = Mathf.Max(Level(city), level);
        data.troop_abuse_at = World.world.getCurWorldTime();
    }

    private static void Abuse(Kingdom kingdom, City city, float level, CorpsData corps, int months)
    {
        var data = city.GetOrCreate();
        data.troop_abuse = Mathf.Max(Level(city), level);
        data.troop_abuse_at = World.world.getCurWorldTime();
        float food = MarketSystem.Stock(city, MarketSystem.Good.Food) * Mathf.Clamp01(level * Rules.loot * months);
        if (food >= 1f) PopulationEconomySystem.TakeFood(city, Mathf.FloorToInt(food));
        if (level < Rules.history_level) return;
        double now = World.world.getCurWorldTime();
        if (Chronicled.TryGetValue(kingdom.id, out double last) && now >= last && Date.getYearsSince(last) < 1) return;
        Chronicled[kingdom.id] = now;
        string text = string.Format(LM.Get("troop_abuse_history"), CorpsSystem.Name(corps), city.GetCityName());
        Empire empire = kingdom.GetEmpire();
        if (empire != null) EventRecorder.Record(empire, text, CorpsSystem.GeneralView(corps), kingdom);
        else EventRecorder.Record(kingdom, text, CorpsSystem.GeneralView(corps));
        LogService.LogInfo($"[EmpireCraft][扰民] {kingdom.GetKingdomName()} {text}(扰民 {level:P0})");
    }

    #endregion
}
