using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 宗禄(用户 2026-12-22 "继续做后面几条末年设定"，选了"宗室吃垮财政"，对策走朝堂奏议)：皇族世代繁衍，人人有俸——
//   · 当朝皇族(本宗与各分支，连族谱里的虚拟族人，见 KinRoster.Lineage)每人按亲疏几份：亲王郡王、三代以内的近支、其余疏属；
//   · 一份每年吃朝廷岁入的几成，合计封顶；供养宗室办过多给几成，限宗禄每办一回减半(见 TempFac_限宗禄)；
//   · 先由宗室所在的城就地支：那座城每回收税先扣一份(至多几成，见 TreasurySystem.CollectResidentTax)，地方越养宗室越穷；
//     年底没扣完的由国库补，国库也补不上就欠着，贵族怨气跟着涨；
//   · 宗禄每占岁入一成，冗费积弊每年涨一截(见 MaladySystem)。
// 只管走传统君主之道的帝国(见 DynasticCycleSystem.Applies)；数在 LateDynastyRules.json 的 stipend 一节。年结(见 LateDynasty)，只在主线程
public static class RoyalStipend
{
    private static LateDynastyRules.StipendRules Rules => LateDynastyRules.Config.stipend;

    // 每座城这一年还该给就地宗室多少(记着是哪个帝国的宗室：城易了主就不再给)；每个帝国这一年该给的合计、摊到了哪些城
    private static readonly Dictionary<long, (long empire, int owed)> Owe = new();
    private static readonly Dictionary<long, (int owed, List<long> cities)> Books = new();
    private static object _world;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    public static bool Applies(Empire empire) =>
        Rules.enabled && empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom?.capital != null &&
        empire.EmpireSpecificClan != null && DynasticCycleSystem.Applies(empire);

    // 收税：就地的宗室先扣一份；返回扣了多少
    public static int Feed(City city, int tax)
    {
        if (tax <= 0 || !Alive(city)) return 0;
        EnsureWorld();
        if (!Owe.TryGetValue(city.data.id, out var due) || due.owed <= 0 || city.kingdom?.GetEmpire()?.id != due.empire) return 0;
        int take = Math.Min(due.owed, Mathf.FloorToInt(tax * Mathf.Clamp01(Rules.local_cap)));
        if (take <= 0) return 0;
        city.SubMoney(take, TreasuryCategory.Stipend);
        Owe[city.data.id] = (due.empire, due.owed - take);
        return take;
    }

    // 宗禄占岁入几成(上年算的，紧迫度、显示用)
    public static float Share(Empire empire) => Applies(empire) ? empire.data.stipend_share : 0f;

    // 限宗禄(见 TempFac_限宗禄)：宗禄减到几成，供养宗室的厚待一并撤了；返回减前、减后
    public static (float before, float after) Cut(Empire empire)
    {
        var data = empire.data;
        float before = data.stipend_factor * (data.feed_royal ? Rules.feed_bonus : 1f);
        data.stipend_factor = Rules.Cut(data.stipend_factor);
        data.feed_royal = false;
        return (before, data.stipend_factor);
    }

    // 年结：上一年就地没扣完的国库补、补不上欠着；再按眼下的宗室算这一年的
    public static void Yearly(Empire empire)
    {
        EnsureWorld();
        if (!Applies(empire))
        {
            Forget(empire);
            return;
        }
        Kingdom core = empire.CoreKingdom;
        float income = YearlyIncome(core);
        Settle(empire, core, income);
        Assess(empire, core, income);
    }

    public static void ResetWorldState()
    {
        Owe.Clear();
        Books.Clear();
        _world = null;
    }

    private static void EnsureWorld()
    {
        if (ReferenceEquals(_world, World.world)) return;
        _world = World.world;
        Owe.Clear();
        Books.Clear();
    }

    private static float YearlyIncome(Kingdom core)
    {
        TreasuryReport report = TreasurySystem.Report(core);
        return report.months <= 0 ? 0f : Math.Max(0f, report.income) * 12f / report.months;
    }

    private static void Forget(Empire empire)
    {
        if (empire == null || !Books.TryGetValue(empire.id, out var book)) return;
        foreach (long id in book.cities) Owe.Remove(id);
        Books.Remove(empire.id);
    }

    private static void Settle(Empire empire, Kingdom core, float income)
    {
        if (!Books.TryGetValue(empire.id, out var book)) return;
        int left = 0;
        foreach (long id in book.cities)
            if (Owe.TryGetValue(id, out var due))
            {
                left += Math.Max(0, due.owed);
                Owe.Remove(id);
            }
        Books.Remove(empire.id);
        if (left <= 0) return;
        int paid = Math.Min(left, Math.Max(0, core.GetMoney()));
        if (paid > 0) core.SubMoney(paid, TreasuryCategory.Stipend);
        int unpaid = left - paid;
        if (unpaid <= 0 || income <= 0f) return;
        // 欠着的宗禄：宗室、贵族不满
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Noble, Mathf.Min(20f, unpaid / income * 10f * Rules.noble_arrears));
        LogService.LogInfo($"[EmpireCraft][宗禄] {empire.data.name} 欠宗禄 {unpaid}(国库补了 {paid})");
    }

    private static void Assess(Empire empire, Kingdom core, float income)
    {
        var shares = new Dictionary<long, float>();
        float total = 0f;
        int heads = 0;
        long emperor = empire.EmperorPerson.Identity?.id ?? -1L;
        City capital = core.capital;
        foreach (var person in KinRoster.Lineage(empire.EmpireSpecificClan))
        {
            if (person == null || person.id == emperor) continue;
            float share = Rules.Shares(PrinceLineage.IsPrince(person), PrinceLineage.InLine(person));
            if (share <= 0f) continue;
            City city = KinRoster.CityOf(person);
            if (!Alive(city) || city.kingdom?.GetEmpire() != empire) city = capital;
            shares[city.data.id] = (shares.TryGetValue(city.data.id, out float had) ? had : 0f) + share;
            total += share;
            heads++;
        }
        var data = empire.data;
        float factor = data.stipend_factor * (data.feed_royal ? Rules.feed_bonus : 1f);
        float owed = total <= 0f ? 0f : Rules.Owed(total, income, factor);
        data.stipend_share = income > 0f ? owed / income : 0f;
        if (owed < 1f) return;
        var cities = new List<long>();
        foreach (KeyValuePair<long, float> pair in shares)
        {
            int part = Mathf.FloorToInt(owed * pair.Value / total);
            if (part <= 0) continue;
            Owe[pair.Key] = (empire.id, part);
            cities.Add(pair.Key);
        }
        Books[empire.id] = (Mathf.FloorToInt(owed), cities);
        // 宗室蕃衍，冗费日重
        if (data.stipend_share > 0f) MaladySystem.Aggravate(empire, MaladySystem.Bloat, data.stipend_share * 10f * Rules.bloat);
        LogService.LogInfo($"[EmpireCraft][宗禄] {empire.data.name} 宗室 {heads} 人 {total:0} 份，岁禄 {owed:0}，占岁入 {data.stipend_share:P0}");
    }
}
