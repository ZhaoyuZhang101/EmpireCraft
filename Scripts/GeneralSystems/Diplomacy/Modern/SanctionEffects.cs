using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 制裁的种类与实际损失(用户 2026-12-20 "经济制裁"，选"分种类并算实际损失")。以前制裁只断通商、扣好感。
//   · 种类：全面禁运(断通商，见 WorldOrderSystem.TradeCut)、武器禁运、战略资源禁运、冻结资产；
//   · 损失按对外贸易依存折算：执行这一种的国家占全世界(近代主权国，不含被制裁的)国力几成，就打几成折扣——
//     贸易对象越多、制裁的国家越少，伤得越轻；盟友、同阵营不跟着制裁的帮着破，按它们与制裁国的国力比抵掉一部分；
//     打在工厂产值(见 MarketRegimeSystem.OutputFactor)、国库(每年)、战线火力(见 FrontSystem.Firepower)上；
//   · 制裁满几年起民怨上涨，军政府更易被迫还政(见 JuntaSystem)；
//   · 民主国家对政变上台的政府按机会起制裁(先禁武器或冻结资产)。
// 数值在 ModernRules.json sanctions(数组下标即种类)。
public static class SanctionEffects
{
    public const int Full = 0, Arms = 1, Resources = 2, Assets = 3;
    private const int Kinds = 4;
    private const float MaxLoss = 0.6f;
    private const double CacheSeconds = 2d;
    private static SanctionRules R => ModernRules.Config.sanctions;
    private static readonly float[] None = new float[Kinds];
    private static readonly Dictionary<long, (double at, float[] share)> Cache = new();

    public static string KindName(int kind) => LM.Get("sanction_kind_" + Mathf.Clamp(kind, Full, Assets));

    public static void Invalidate(Empire empire)
    {
        if (empire?.data != null) Cache.Remove(empire.data.id);
    }

    // 每种制裁的分量(0~1)：执行这一种的国家占世界国力的成数，再扣掉盟友帮着破的部分
    public static float[] Shares(Empire target)
    {
        if (target?.data == null || !WorldOrderSystem.AnySanctions) return None;
        double now = World.world?.getCurWorldTime() ?? 0d;
        if (Cache.TryGetValue(target.data.id, out var hit) && now >= hit.at && now - hit.at < CacheSeconds) return hit.share;
        float[] share = None;
        List<SanctionData> sanctions = WorldOrderSystem.SanctionsOn(target);
        if (sanctions.Count > 0)
        {
            share = new float[Kinds];
            List<Empire> world = WorldOrderSystem.Sovereigns().Where(empire => empire != target).ToList();
            double total = Math.Max(1d, world.Sum(empire => Math.Max(0d, empire.GetNationalPower())));
            var all = new HashSet<long>();
            for (int kind = 0; kind < Kinds; kind++)
            {
                var by = new HashSet<Empire>();
                foreach (SanctionData sanction in sanctions)
                    if (Mathf.Clamp(sanction.kind, Full, Assets) == kind)
                        foreach (Empire empire in WorldOrderSystem.Sanctioners(sanction)) by.Add(empire);
                foreach (Empire empire in by) all.Add(empire.data.id);
                share[kind] = Mathf.Clamp01((float)(by.Sum(empire => Math.Max(0d, empire.GetNationalPower())) / total));
            }
            // 盟友破制裁：同阵营里没跟着制裁的
            BlocData bloc = WorldOrderSystem.BlocOf(target);
            if (bloc != null)
            {
                double friends = world.Where(empire => !all.Contains(empire.data.id) && bloc.members.Contains(empire.data.id))
                    .Sum(empire => Math.Max(0d, empire.GetNationalPower()));
                double foes = world.Where(empire => all.Contains(empire.data.id)).Sum(empire => Math.Max(0d, empire.GetNationalPower()));
                float bust = R.bust_share * Mathf.Clamp01((float)(friends / Math.Max(1d, foes)));
                for (int kind = 0; kind < Kinds; kind++) share[kind] *= 1f - bust;
            }
        }
        Cache[target.data.id] = (now, share);
        return share;
    }

    private static float Loss(float[] table, Empire target)
    {
        float[] share = Shares(target);
        if (ReferenceEquals(share, None) || table == null) return 0f;
        float loss = 0f;
        for (int kind = 0; kind < Kinds && kind < table.Length; kind++) loss += table[kind] * share[kind];
        return Mathf.Clamp(loss, 0f, MaxLoss);
    }

    public static float OutputFactor(Empire empire) => 1f - Loss(R.output_loss, empire);

    // 界面(市场页)：眼下三样损失；一国单独起某一种制裁的估算(它占世界国力的成数 × 这一种的损失)
    public static float OutputLoss(Empire empire) => Loss(R.output_loss, empire);
    public static float TreasuryLoss(Empire empire) => Loss(R.treasury_loss, empire);
    public static float FireLoss(Empire empire) => Loss(R.fire_loss, empire);
    public static float SanctionerShare(Empire target) => Shares(target).Max();

    public static (float output, float treasury, float fire, float share) Estimate(Empire from, Empire target, int kind)
    {
        if (from?.data == null || target?.data == null) return default;
        double total = Math.Max(1d, WorldOrderSystem.Sovereigns().Where(empire => empire != target).Sum(empire => Math.Max(0d, empire.GetNationalPower())));
        float share = Mathf.Clamp01((float)(Math.Max(0d, from.GetNationalPower()) / total));
        kind = Mathf.Clamp(kind, Full, Assets);
        float Pick(float[] table) => table != null && kind < table.Length ? Mathf.Min(MaxLoss, table[kind] * share) : 0f;
        return (Pick(R.output_loss), Pick(R.treasury_loss), Pick(R.fire_loss), share);
    }

    // 这一种制裁主要打哪一样(格子下面那行小字)：0 产值 1 国库 2 火力
    public static (int what, float loss) MainLoss(int kind)
    {
        kind = Mathf.Clamp(kind, Full, Assets);
        float[] values = { At(R.output_loss, kind), At(R.treasury_loss, kind), At(R.fire_loss, kind) };
        int best = 0;
        for (int i = 1; i < values.Length; i++)
            if (values[i] > values[best]) best = i;
        return (best, values[best]);
    }

    private static float At(float[] table, int kind) => table != null && kind < table.Length ? table[kind] : 0f;

    public static float FireFactor(Kingdom kingdom)
    {
        Empire empire = kingdom?.GetEmpire();
        return empire == null ? 1f : 1f - Loss(R.fire_loss, empire);
    }

    // 受制裁多少年了(最早一项还在的制裁算起)
    public static int YearsSanctioned(Empire empire)
    {
        if (empire?.data == null || !WorldOrderSystem.AnySanctions) return 0;
        double since = double.MaxValue;
        foreach (SanctionData sanction in WorldOrderSystem.SanctionsOn(empire))
            if (sanction.since >= 0d && sanction.since < since) since = sanction.since;
        return since == double.MaxValue ? 0 : Mathf.FloorToInt(Date.getYearsSince(since));
    }

    // 每年(ConstitutionalEconomySystem 年结)：资产冻结、资源断供的国库损失；制裁久了民怨
    public static void Yearly(Empire empire)
    {
        if (empire?.CoreKingdom == null || !WorldOrderSystem.AnySanctions) return;
        Invalidate(empire);
        float loss = Loss(R.treasury_loss, empire);
        if (loss > 0f)
        {
            int amount = Mathf.RoundToInt((float)(Math.Max(0d, StateDebtSystem.AnnualStableIncome(empire.CoreKingdom)) * loss));
            if (amount > 0) empire.CoreKingdom.SubMoney(Math.Min(amount, (int)Math.Max(0L, empire.CoreKingdom.GetMoney())), TreasuryCategory.Diplomacy);
        }
        if (YearsSanctioned(empire) < R.pressure_years || Loss(R.output_loss, empire) <= 0f) return;
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Merchant, R.grievance);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Citizen, R.grievance);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, R.grievance * 0.5f);
    }

    // 共和国兵变(见 JuntaSystem)：民主国家按机会制裁政变政府，先禁武器、冻结资产
    public static void OnCoup(Empire target)
    {
        if (target == null || !WorldOrderSystem.Sovereign(target)) return;
        foreach (Empire empire in WorldOrderSystem.Sovereigns())
        {
            if (empire == target || GovernmentForm.Of(empire).Power != GovPower.Democracy) continue;
            if (UnityEngine.Random.value >= R.coup_sanction_chance) continue;
            WorldOrderSystem.ImposeSanction(empire, target, UnityEngine.Random.value < 0.5f ? Arms : Assets, "coup");
        }
    }
}
