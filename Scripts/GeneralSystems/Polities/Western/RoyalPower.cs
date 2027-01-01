using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 封建王国内部的王权与城主私兵(行封建制、两城以上的国)。
//   · 王权每年向应有之数靠拢(算法见 RoyalPowerRules)；
//   · 城主私兵：王权不够，伯爵领的城主截留兵和税——国王从那城征不到那一份兵(LevyFactor)、少收税(TaxFactor)。都城归国王自己，没有私兵；
//   · 王权低，伯爵领之间私战，赢家夺邑(见 FiefFeud)；兼了几座城的大领主索性自成一国，只在名义上奉王为主(TrySplit)；
//   · 王权回升，私兵逐年交还、私战勒令罢兵、被夺的邑逐座收回(Recover)。
public static class RoyalPower
{
    // 同一国几年内至多走一家
    private const int SplitYears = 6;
    private const float SplitPrivate = 0.4f, SplitChance = 0.25f, RuinedBelow = 20f;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    public static bool Applies(Kingdom kingdom) => Alive(kingdom) && kingdom.cities?.Count >= 2 &&
                                                   kingdom.GetRegime()?.type == RegimeType.Feudalism &&
                                                   !AncientWarfareCompatibility.Owns(kingdom);

    // 不适用的按中平；没算过的按应有之数
    public static float Of(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return 50f;
        float power = kingdom.GetOrCreate().royal_power;
        return power < 0f ? Target(kingdom) : power;
    }

    public static void Shift(Kingdom kingdom, float amount)
    {
        if (!Applies(kingdom)) return;
        kingdom.GetOrCreate().royal_power = Math.Max(0f, Math.Min(100f, Of(kingdom) + amount));
    }

    private static float Target(Kingdom kingdom)
    {
        int total = Math.Max(1, CityPopulationSystem.Households(kingdom));
        float share = kingdom.capital?.data == null ? 0f : CityPopulationSystem.Households(kingdom.capital) / (float)total;
        float quality = RoyalCaptivity.IsCaptive(kingdom) ? -30f : !kingdom.HasRulerPerson() ? -15f : RulerQualitySystem.Of(kingdom) switch
        {
            RulerQualitySystem.Grade.Wise => 15f,
            RulerQualitySystem.Grade.Average => 0f,
            _ => -15f
        };
        return RoyalPowerRules.Target(share, kingdom.cities.Count, quality, FeudalVassalService.HasDirectAdministration(kingdom),
            TreasurySystem.Enabled(kingdom) && kingdom.GetTreasuryBalance() <= 0L, EstatesSystem.PowerShift(kingdom) + RegencySystem.PowerShift(kingdom) + RelicSystem.PowerShift(kingdom) + JusticeSystem.PowerShift(kingdom));
    }

    #region 城主私兵

    private static bool IsFief(City city) => city?.data != null && !city.isRekt() && city.kingdom != null &&
                                             city != city.kingdom.capital && Applies(city.kingdom);

    public static float PrivateShare(City city) => city?.data == null ? 0f : city.GetOrCreate().fief_private;

    public static int PrivateTroops(City city) => IsFief(city)
        ? (int)(CityPopulationSystem.GetBackgroundTotal(city) * RoyalPowerRules.PrivatePerHead * PrivateShare(city)) : 0;

    // 国王在这城能征到的、能收到的(CityPopulationSystem.LevyBackground、TreasurySystem.CollectResidentTax)
    // 立过"不出国境作战"之约、国王又出兵在外的，贵族那份再少(见 EstatesSystem)
    public static float LevyFactor(City city) => (1f - PrivateShare(city)) * EstatesSystem.LevyFactor(city);
    public static float TaxFactor(City city) => 1f - PrivateShare(city) * RoyalPowerRules.TaxShare;

    // 这位领主手里的城：自己的，加上夺来的
    public static List<City> Holdings(City seat) => seat?.kingdom?.cities == null ? new List<City>() : seat.kingdom.cities
        .Where(city => city?.data != null && !city.isRekt() && (city == seat || city.GetOrCreate().fief_over == seat.id)).ToList();

    public static int HoldingTroops(City seat) => Holdings(seat).Sum(PrivateTroops);

    // 这座城听谁的：被夺了的听夺它的那一家(同一国里、还在)，没有就是它自己
    public static City SeatOf(City city)
    {
        if (city?.data == null) return null;
        long id = city.GetOrCreate().fief_over;
        City seat = id < 0L ? null : World.world.cities.get(id);
        return IsFief(seat) && seat.kingdom == city.kingdom ? seat : city;
    }

    #endregion

    public static void Yearly()
    {
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            var data = city.GetOrCreate();
            if (!IsFief(city))
            {
                // 升了都城、改了政体、换到一城小国：私兵散去
                data.fief_private = 0f;
                data.fief_over = -1L;
                data.fief_feud = -1L;
                data.fief_feud_lead = false;
            }
            else if (data.fief_over >= 0L && SeatOf(city) == city) data.fief_over = -1L;
        }
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Applies(kingdom)) continue;
            try
            {
                Settle(kingdom);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][王权] {kingdom.GetKingdomName()} 结算失败: {exception}");
            }
        }
    }

    private static void Settle(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        float before = Of(kingdom);
        data.royal_power = RoyalPowerRules.Step(before, Target(kingdom), RoyalPowerRules.YearlyStep);
        float power = data.royal_power;
        foreach (City city in kingdom.cities)
        {
            if (!IsFief(city)) continue;
            var fief = city.GetOrCreate();
            fief.fief_private = RoyalPowerRules.Step(fief.fief_private,
                RoyalPowerRules.PrivateShare(power, AdministrativeControlSystem.Yield(city)), RoyalPowerRules.PrivateStep);
        }
        int grade = RoyalPowerRules.Grade(power), old = RoyalPowerRules.Grade(before);
        if (grade == 2 && old < 2) Tell("royal_power_fallen", kingdom, kingdom.GetKingdomName());
        else if (grade == 0 && old > 0) Tell("royal_power_restored", kingdom, kingdom.GetKingdomName());

        if (power >= RoyalPowerRules.RecoverAt) Recover(kingdom);
        FiefFeud.Yearly(kingdom, power);
        if (power < RoyalPowerRules.SplitBelow) TrySplit(kingdom);
    }

    // 王权回升：每年收回一座被夺的邑
    private static void Recover(Kingdom kingdom)
    {
        City taken = kingdom.cities.FirstOrDefault(city => city?.data != null && city.GetOrCreate().fief_over >= 0L);
        // 立过"同侪审判"之约：不经同侪不能收回领主的邑
        if (taken == null || EstatesSystem.Bound(kingdom, EstatesRules.Peers)) return;
        City seat = SeatOf(taken);
        taken.GetOrCreate().fief_over = -1L;
        if (seat != taken) Tell("royal_power_recovered", kingdom, kingdom.GetKingdomName(), seat.GetCityName(), taken.GetCityName());
    }

    // 大领主自成一国，名义上奉王：王国在帝国里的编为成员，独立王国的立为附庸
    private static void TrySplit(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        if (data.royal_split_at >= 0d && Date.getYearsSince(data.royal_split_at) < SplitYears) return;
        if (UnificationSystem.InGrace(kingdom) || SecessionGate.Forbids() || DiplomacyLaws.VassalBlocked ||
            kingdom.getWars().Any(war => war != null && !war.hasEnded())) return;
        City seat = kingdom.cities.Where(city => IsFief(city) && SeatOf(city) == city && city.LeaderPerson().Alive &&
                                                 PrivateShare(city) >= SplitPrivate)
            .OrderByDescending(HoldingTroops).FirstOrDefault();
        if (seat == null) return;
        List<City> holdings = Holdings(seat);
        // 至少兼着两城，或王权扫地；王国得留两城
        if (kingdom.cities.Count - holdings.Count < 2 || holdings.Count < 2 && Of(kingdom) >= RuinedBelow ||
            UnityEngine.Random.value >= SplitChance) return;
        string count = seat.LeaderPerson().Name, seatName = seat.GetCityName();
        float power = Of(kingdom);
        Kingdom realm = KingdomFounding.Found(seat, seat.LeaderPerson());
        if (!Alive(realm) || realm == kingdom) return;
        data.royal_split_at = World.world.getCurWorldTime();
        foreach (City city in holdings)
        {
            var fief = city.GetOrCreate();
            fief.fief_over = -1L;
            fief.fief_feud = -1L;
            fief.fief_feud_lead = false;
            if (city != seat && city.kingdom == kingdom) city.joinAnotherKingdom(realm);
        }
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.isRekt() && !empire.IsArchived()) empire.join(realm, pForce: true);
        else if (FeudalVassalService.ForceBind(kingdom, realm)) VassalLoyalty.Add(realm, 30f);
        Tell("royal_power_split", kingdom, seatName, count, kingdom.GetKingdomName());
        LogService.LogInfo($"[EmpireCraft][王权] {kingdom.GetKingdomName()} 王权 {power:0}，{seatName} {count} 携 {holdings.Count} 城自成一国，名义奉王");
    }

    private static void Tell(string key, Kingdom realm, params string[] args) =>
        TranslateHelper.LogEventMessage(string.Format(LM.Get(key), args), realm);

    // 战争收场：国王赢了涨、输了跌(WarPatch.end_war)；附庸起兵的另算(见 VassalLoyalty.SettleRevolt)
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || war.GetEmpireWarType() == EmpireWarType.附庸独立 ||
            winner != WarWinner.Attackers && winner != WarWinner.Defenders) return;
        bool attackers = winner == WarWinner.Attackers;
        Shift(attackers ? war.getMainAttacker() : war.getMainDefender(), RoyalPowerRules.Victory);
        Shift(attackers ? war.getMainDefender() : war.getMainAttacker(), -RoyalPowerRules.Defeat);
    }

    // 界面用
    public static (string text, string hex) Text(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return (null, null);
        float power = Of(kingdom);
        int grade = RoyalPowerRules.Grade(power);
        return ($"{power:0} · {LM.Get("royal_power_grade_" + grade)}", new[] { "#7DB86A", "#D9934A", "#D0604C" }[grade]);
    }
}
