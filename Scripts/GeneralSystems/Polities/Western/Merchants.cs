using System;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方的商业城市与雇佣兵(用户 2026-12-23 "接着做商业城市与雇佣兵"；原型市镇特许状、自由市、商人同盟、佣兵团长)，
// 三套系统共用的底子：存档、管得着哪些国、民间的钱怎么进出、消息。
//   市镇 TownCharterSystem、商盟 TradeLeagueSystem、佣兵 MercenarySystem；数值在根目录 MerchantRules.json。只在主线程调用
public static class Merchants
{
    public static MerchantWorld Book { get; private set; } = new();

    public static MerchantRules Rules => MerchantRules.Config;
    public static double Now => World.world.getCurWorldTime();

    public static void Load(MerchantWorld saved) => Book = saved ?? new MerchantWorld();
    public static MerchantWorld Save() => Book;

    public static void ResetWorldState()
    {
        Book = new MerchantWorld();
        _months = 0;
    }

    public static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    public static bool Alive(City city) => city?.data != null && !city.isRekt() && city.kingdom != null;
    public static Kingdom Realm(long id) => id < 0L ? null : World.world.kingdoms.get(id) is { } kingdom && Alive(kingdom) ? kingdom : null;
    public static City CityOf(long id) => id < 0L ? null : World.world.cities.get(id) is { } city && Alive(city) ? city : null;

    // 管得着的国：有国库的西方封建国家(帝国成员、附庸、自由市都算)；教会之国、古战接管的不算
    public static bool Western(Kingdom kingdom) => Alive(kingdom) && kingdom.capital != null && kingdom.GetRegime()?.type == RegimeType.Feudalism &&
        WesternRealm.Applies(kingdom) && TreasurySystem.Enabled(kingdom) && CityPopulationSystem.AbstractPopulationEnabled &&
        !PapacySystem.IsOrderState(kingdom) && !HolyRomanSystem.IsEcclesiastical(kingdom) && !AncientWarfareCompatibility.Owns(kingdom);

    public static bool Fighting(Kingdom kingdom) => kingdom.getWars().Any(war => war?.data != null && !war.hasEnded());

    // 国王的脾性(见 EstatesSystem.Stance)；自由市没有国王，按平常算
    public static int Stance(Kingdom kingdom) => HolyRomanSystem.IsFreeCity(kingdom) || !kingdom.HasRulerPerson() ? 0 : EstatesSystem.Stance(kingdom);

    // 一座城的民间存款：现钱，加上家底估值(见 PopulationEconomySystem.Savings)
    public static long Cash(City city) => CityPopulationSystem.Get(city) is { } data ? EnterpriseSystem.Cash(data) + (long)PopulationEconomySystem.Savings(city, data) : 0L;

    // 从一座城的民间拿走；返回实际拿到的
    // 与收税同一口径：先出现钱，不够的从家底里折出来
    public static long Take(City city, long amount)
    {
        if (amount <= 0L || CityPopulationSystem.Get(city) is not { } data) return 0L;
        long cash = EnterpriseSystem.TakeCash(data, amount), rest = Math.Min(amount - cash, (long)PopulationEconomySystem.Savings(city, data));
        if (rest > 0L) PopulationEconomySystem.AddSavings(city, data, -rest);
        return cash + Math.Max(0L, rest);
    }

    // 还给一座城的民间(不抽税)
    public static void Give(City city, long amount)
    {
        if (Alive(city) && amount > 0L && CityPopulationSystem.Get(city) is { } data) EnterpriseSystem.CashIn(data, amount);
    }

    public static int Int(long value) => (int)Math.Min(int.MaxValue, Math.Max(0L, value));

    public static float Distance(City a, City b) => Vector2.Distance(a.city_center, b.city_center);

    public static void Tell(Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"[EmpireCraft][市镇] {text}");
    }

    private static int _months;

    // 每月一次(RoyalHouseSystem.Tick)；一套出错不拖累另外两套
    public static void Monthly()
    {
        _months++;
        Run("市镇", () => TownCharterSystem.Monthly(_months));
        Run("商盟", () => TradeLeagueSystem.Monthly(_months));
        Run("佣兵", () => MercenarySystem.Monthly(_months));
    }

    private static void Run(string name, Action step)
    {
        try
        {
            step();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][市镇] {name}推进失败: {exception}");
        }
    }
}
