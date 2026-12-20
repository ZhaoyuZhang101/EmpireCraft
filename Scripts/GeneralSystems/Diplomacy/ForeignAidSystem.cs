using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 对外援助(用户 2026-12-13 "援助与谍报")：近代的主权国家之间
//   · 经济援助：每年从国库拨一笔到对方国库，连给几年，对方感念；
//   · 军事援助：每年拨军火，对方国库不进钱，火力多几分，感念更深；
//   · 贷款：一次给一大笔，分年还本付息；还不出的赖账，债主记恨。
// 当局每年拿主意：大国接济本阵营里手头紧的、正挨打的。数值在 ModernRules.json 的 statecraft 一节
public static class ForeignAidSystem
{
    public const int Economic = 0, Military = 1, Loan = 2;

    private static StatecraftRules R => ModernRules.Statecraft;
    private static List<ForeignAidData> Book => WorldOrderSystem.Data.foreign_aid ??= new List<ForeignAidData>();

    public static IReadOnlyList<ForeignAidData> All => Book;

    public static ForeignAidData Find(Empire from, Empire to, int kind) => from == null || to == null ? null
        : Book.FirstOrDefault(aid => aid.from == from.id && aid.to == to.id && aid.kind == kind);

    public static int AmountOf(Empire from, int kind) =>
        ModernRules.Cost(from, kind switch { Economic => R.aid_economic, Military => R.aid_military, _ => R.loan_amount });

    public static string CanGive(Empire from, Empire to, int kind)
    {
        if (from == null || to == null || from == to) return "diplomacy_reason_invalid";
        if (!WorldOrderSystem.Sovereign(from) || !WorldOrderSystem.Sovereign(to)) return "statecraft_reason_not_modern";
        if (Find(from, to, kind) != null) return "diplomacy_reason_already";
        if (from.CoreKingdom.isInWarWith(to.CoreKingdom)) return "diplomacy_reason_at_war";
        if (WorldOrderSystem.SanctionBy(from, to) != null) return "statecraft_reason_sanctioned";
        return from.CoreKingdom.GetMoney() < AmountOf(from, kind) ? "statecraft_reason_no_money" : null;
    }

    public static string Give(Empire from, Empire to, int kind)
    {
        string reason = CanGive(from, to, kind);
        if (reason != null) return reason;
        int amount = AmountOf(from, kind);
        double now = World.world.getCurWorldTime();
        var aid = new ForeignAidData { from = from.id, to = to.id, kind = kind, since = now, amount = amount, years = kind == Loan ? R.loan_years : R.aid_years };
        if (kind == Loan)
        {
            from.CoreKingdom.SubMoney(amount, TreasuryCategory.Diplomacy);
            to.CoreKingdom.AddMoney(amount, TreasuryCategory.Diplomacy);
            aid.owed = Mathf.CeilToInt(amount * (1f + R.loan_interest));
        }
        else Pay(aid, from, to);
        Book.Add(aid);
        WorldOrderSystem.Record(string.Format(LM.Get("foreign_aid_" + kind + "_history"), from.GetEmpireFullName(), to.GetEmpireFullName(), MoneyDisplay.Format(amount)), from, new[] { to });
        return null;
    }

    public static string Stop(Empire from, Empire to, int kind)
    {
        ForeignAidData aid = Find(from, to, kind);
        if (aid == null || kind == Loan) return "statecraft_reason_no_aid";
        Book.Remove(aid);
        EventRecorder.RecordRoutine(from, string.Format(LM.Get("foreign_aid_stopped_history"), from.GetEmpireFullName(), to.GetEmpireFullName()));
        return null;
    }

    private static bool Pay(ForeignAidData aid, Empire from, Empire to)
    {
        if (from.CoreKingdom.GetMoney() < aid.amount) return false;
        from.CoreKingdom.SubMoney(aid.amount, TreasuryCategory.Diplomacy);
        if (aid.kind == Economic) to.CoreKingdom.AddMoney(aid.amount, TreasuryCategory.Diplomacy);
        return true;
    }

    // 每年(WorldOrderSystem.Deliberate)
    internal static void Yearly(List<Empire> states, double now)
    {
        Dictionary<long, Empire> alive = states.ToDictionary(empire => empire.id);
        foreach (ForeignAidData aid in Book.ToList())
        {
            if (!alive.TryGetValue(aid.from, out Empire from) || !alive.TryGetValue(aid.to, out Empire to) || now < aid.since)
            {
                Book.Remove(aid);
                continue;
            }
            int years = Date.getYearsSince(aid.since);
            // 刚给的那一年不再收付
            if (years < 1) continue;
            if (aid.kind != Loan)
            {
                if (years >= aid.years || from.CoreKingdom.isInWarWith(to.CoreKingdom) || !Pay(aid, from, to)) Book.Remove(aid);
                continue;
            }
            Repay(aid, from, to);
        }
        foreach (Empire giver in states)
            if (WorldOrderSystem.IsGreatPower(giver) && UnityEngine.Random.value < R.ai_aid_chance) Consider(giver, states);
    }

    // 一年还一期；还不出记一笔赖账，债务一笔勾销，债主记恨
    private static void Repay(ForeignAidData aid, Empire from, Empire to)
    {
        if (aid.defaulted_at >= 0d)
        {
            if (Date.getYearsSince(aid.defaulted_at) >= aid.years) Book.Remove(aid);
            return;
        }
        int due = Mathf.Min(aid.owed, Mathf.CeilToInt(aid.amount * (1f + R.loan_interest) / Mathf.Max(1, aid.years)));
        if (to.CoreKingdom.GetMoney() >= due && !to.CoreKingdom.isInWarWith(from.CoreKingdom))
        {
            to.CoreKingdom.SubMoney(due, TreasuryCategory.Diplomacy);
            from.CoreKingdom.AddMoney(due, TreasuryCategory.Diplomacy);
            aid.owed -= due;
            if (aid.owed <= 0) Book.Remove(aid);
            return;
        }
        aid.missed++;
        if (aid.missed < 3) return;
        aid.defaulted_at = World.world.getCurWorldTime();
        aid.owed = 0;
        WorldOrderSystem.Record(string.Format(LM.Get("foreign_aid_default_history"), to.GetEmpireFullName(), from.GetEmpireFullName()), to, new[] { from });
    }

    // 当局：本阵营里正挨打的给军援，手头最紧的给经援；库里留够三年的才给
    private static void Consider(Empire giver, List<Empire> states)
    {
        List<Empire> friends = states.Where(other => other != giver && !WorldOrderSystem.IsGreatPower(other) &&
                                                     WorldOrderSystem.SameBloc(giver.CoreKingdom, other.CoreKingdom)).ToList();
        if (friends.Count == 0 || Book.Count(aid => aid.from == giver.id && aid.kind != Loan) >= 3) return;
        Empire fighting = friends.FirstOrDefault(other => other.CoreKingdom.hasEnemies() && CanGive(giver, other, Military) == null);
        Empire poor = friends.Where(other => CanGive(giver, other, Economic) == null).OrderBy(other => other.CoreKingdom.GetMoney()).FirstOrDefault();
        int kind = fighting != null ? Military : Economic;
        Empire target = fighting ?? poor;
        if (target != null && giver.CoreKingdom.GetMoney() >= AmountOf(giver, kind) * 5) Give(giver, target, kind);
    }

    // 受援国(main)对援助国(target)的好感；债主(main)对赖账的(target)
    public static int OpinionOf(Empire main, Empire target)
    {
        if (main == null || target == null) return 0;
        // 赖过本国国债的外国(见 MonetarySystem.CreditorGrudge)
        int value = MonetarySystem.CreditorGrudge(main, target);
        if (Book.Count == 0) return value;
        foreach (ForeignAidData aid in Book)
        {
            if (aid.to == main.id && aid.from == target.id && aid.defaulted_at < 0d)
                value += aid.kind switch { Economic => R.aid_economic_opinion, Military => R.aid_military_opinion, _ => R.loan_opinion };
            else if (aid.from == main.id && aid.to == target.id && aid.defaulted_at >= 0d) value += R.default_opinion;
        }
        return value;
    }

    // 受军事援助的火力(见 FrontSystem.Firepower)：多家援助只算最多两家
    public static float FireFactor(Kingdom kingdom)
    {
        if (Book.Count == 0 || kingdom?.GetEmpire() is not { } empire) return 1f;
        return 1f + Mathf.Min(2, Book.Count(aid => aid.kind == Military && aid.to == empire.id)) * R.aid_fire;
    }
}
