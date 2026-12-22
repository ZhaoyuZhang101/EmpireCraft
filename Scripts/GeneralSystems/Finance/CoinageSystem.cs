using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 古代钱法崩坏(用户 2026-12-22 "继续做后面几条末年设定"，选了"古代钱法崩坏"，对策走朝堂奏议)：近代的央行、通胀另有一套(见 MonetarySystem)，
// 这里管还没有央行的传统王朝——
//   · 国库余钱补不上几个月的亏空，度支就铸劣钱、滥发钞：当年多进一笔(钱越烂进得越少，另记一项，不算经常收入，亏空照旧在)，钱法败坏一截；
//   · 不再铸劣钱的年头钱法自己慢慢回来；
//   · 败坏几成：苛政加一截(见 HarshRuleSystem)，互市商税打折(见 ClaimPolicySystem.TradeIncomeFactor)，各城安定度降，
//     商人、农民怨气每年涨，王朝积弊每年涨；
//   · 整顿钱法(见 TempFac_整顿钱法)：花一笔钱收兑劣钱，败坏去掉大半。
// 数在 LateDynastyRules.json 的 coinage 一节。年结(见 LateDynasty)，只在主线程
public static class CoinageSystem
{
    private static LateDynastyRules.CoinageRules Rules => LateDynastyRules.Config.coinage;

    public static bool Applies(Empire empire) =>
        Rules.enabled && empire?.data != null && !empire.isRekt() && empire.CoreKingdom != null &&
        DynasticCycleSystem.Applies(empire) && !ModernStability.IsModern(empire.CoreKingdom) && !MonetarySystem.HasCentralBank(empire);

    // 钱法败坏几成(没有就是 0)
    // (先看有没有败坏，各城安定度、互市逐笔都要问，省得每回都判政体)
    public static float Debase(Empire empire) =>
        empire?.data == null || empire.data.coin_debase <= 0f || !Applies(empire) ? 0f : Mathf.Clamp01(empire.data.coin_debase);

    public static float Debase(Kingdom kingdom) => kingdom?.GetEmpire() is Empire empire ? Debase(empire) : 0f;

    public static float HarshBurden(Kingdom core) => Debase(core) * Rules.harsh;

    public static float TradeFactor(Kingdom kingdom) => Rules.TradeFactor(Debase(kingdom));

    public static float StabilityLoss(City city) => Debase(city?.kingdom) * Rules.stability;

    public static float StrainDelta(Empire empire) => Debase(empire) * Rules.strain;

    public static float YearlyIncome(Kingdom core)
    {
        TreasuryReport report = TreasurySystem.Report(core);
        return report.months <= 0 ? 0f : Math.Max(0f, report.income) * 12f / report.months;
    }

    // 年结：亏空补不上就铸劣钱，不然钱法慢慢回来；败坏着的年头商人、农民怨
    public static void Yearly(Empire empire)
    {
        if (!Applies(empire)) return;
        var data = empire.data;
        Kingdom core = empire.CoreKingdom;
        TreasuryReport report = TreasurySystem.Report(core);
        float deficit = report.months <= 0 ? 0f : -report.operating_balance / (float)report.months;
        float before = Mathf.Clamp01(data.coin_debase);
        if (Rules.Short(core.GetMoney(), deficit))
        {
            // 行了交子会子的滥发纸币：多进的钱多，钱法也败坏得快(见 SongStatecraft)
            int gain = Mathf.FloorToInt(Rules.Gain(YearlyIncome(core), before) * SongStatecraft.PaperDebaseGain(empire));
            data.coin_debase = SongStatecraft.PaperDebase(empire, before, Rules.Debase(before));
            data.coin_debased_at = World.world.getCurWorldTime();
            if (gain > 0) core.AddMoney(gain, TreasuryCategory.Debasement);
            // 头一回败坏到有人要整顿的地步，记一笔
            if (before < Rules.reform_line && data.coin_debase >= Rules.reform_line)
                EventRecorder.Record(empire, string.Format(LM.Get("coinage_debase_history"), empire.GetEmpireName()), empire.EmperorPerson, core);
            LogService.LogInfo($"[EmpireCraft][钱法] {empire.data.name} 亏空 {deficit:0}/月，铸劣钱得 {gain}，败坏 {before:P0}→{data.coin_debase:P0}");
        }
        else data.coin_debase = Rules.Recover(before);
        float level = Mathf.Clamp01(data.coin_debase);
        if (level <= 0f) return;
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Merchant, level * Rules.merchant);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, level * Rules.peasant);
    }

    // 整顿钱法：花岁入的几成收兑劣钱(国库只出得起多少就收兑多少)；返回 败坏 前、后，花了多少
    public static (float before, float after, int cost) Reform(Empire empire)
    {
        var data = empire.data;
        Kingdom core = empire.CoreKingdom;
        float before = Mathf.Clamp01(data.coin_debase);
        int want = Mathf.CeilToInt(YearlyIncome(core) * Rules.reform_cost);
        int cost = Math.Min(want, Math.Max(0, core.GetMoney()));
        if (cost > 0) core.SubMoney(cost, TreasuryCategory.Policy);
        float done = want <= 0 ? 1f : cost / (float)want;
        data.coin_debase = Mathf.Lerp(before, Rules.Reform(before), done);
        return (before, data.coin_debase, cost);
    }
}
