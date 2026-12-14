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

// 封建附庸的离心与去留(宗主行封建制的才管；近代附庸国、朝贡、属地、傀儡照旧)。
// 以前附庸要独立，得自己一国强过宗主连同别的全部附庸，收了就几乎永远散不掉。现在：
//   · 算国力只算宗主本国，忠心的附庸按三成半折进去，离心的不算(LordPower)；
//   · 三条出路：宗主太弱，不再称臣，不开战就走；几家离心的联名起兵，大胜一起走、议和则宗主立约减贡降控制；
//     自己打不过，就改投接壤的强邻，旧主可能为此向新主开战；
//   · 哪一方换了君主都要重新行礼，心里不服又有底气的当场不行礼、就此离去，不受"新附十年内不闹独立"所限。
// 质子、神力强制的保护期、开国气象、世界法则照旧管着(Held、MayLeave)。每年由 FeudalVassalService.TryYearlyTribute 结算。
public static class VassalLoyalty
{
    // 正在起兵的联军：开战那一刻宗主方拉附庸参战时跳过他们
    private static readonly HashSet<long> Rising = new();

    public static void ResetWorldState() => Rising.Clear();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    public static bool Governs(Kingdom lord) => Alive(lord) && lord.GetRegime()?.type == RegimeType.Feudalism &&
                                                !AncientWarfareCompatibility.Owns(lord);

    private static Kingdom LordOf(Kingdom subject)
    {
        Kingdom lord = FeudalVassalService.GetOverlord(subject);
        return Governs(lord) && !AncientWarfareCompatibility.Owns(subject) ? lord : null;
    }

    public static float Grudge(Kingdom subject) => subject?.data == null ? 0f : subject.GetOrCreate().vassal_grudge;

    public static void Add(Kingdom subject, float amount)
    {
        if (subject?.data == null) return;
        var data = subject.GetOrCreate();
        data.vassal_grudge = Math.Max(0f, Math.Min(VassalLoyaltyRules.Max, data.vassal_grudge + amount));
    }

    private static void AddToVassals(Kingdom lord, float amount, Kingdom except = null)
    {
        if (!Governs(lord)) return;
        foreach (Kingdom vassal in FeudalVassalService.GetDirectVassals(lord).ToList())
            if (vassal != except) Add(vassal, amount);
    }

    // 新附时清账(FeudalVassalService.BindCore)
    public static void Reset(Kingdom subject)
    {
        if (subject?.data == null) return;
        var data = subject.GetOrCreate();
        data.vassal_grudge = 0f;
        data.vassal_charter_at = -1d;
        data.vassal_homage_lord = -1L;
        data.vassal_homage_self = -1L;
        data.vassal_switched_from = -1L;
    }

    #region 国力

    private static double OwnPower(Kingdom kingdom)
    {
        double power = 0d;
        var seen = new HashSet<long>();
        foreach (Kingdom realm in KingdomRulers.RealmsOf(kingdom.RulerPerson()).Append(kingdom))
            if (Alive(realm) && seen.Add(realm.id)) power += realm.GetNationalPower();
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.IsArchived() && empire.CoreKingdom == kingdom)
            foreach (Kingdom member in empire.kingdoms_list ?? new List<Kingdom>())
                if (Alive(member) && seen.Add(member.id)) power += member.GetNationalPower() * VassalLoyaltyRules.MemberShare;
        return power;
    }

    // 宗主眼下真调得动的：本国，加上忠心附庸的一部分
    public static double LordPower(Kingdom lord, Kingdom except = null) => OwnPower(lord) +
        FeudalVassalService.GetDirectVassals(lord).Where(vassal => vassal != except && Grudge(vassal) < VassalLoyaltyRules.JoinAt)
            .Sum(vassal => vassal.GetNationalPower()) * VassalLoyaltyRules.LoyalVassalShare;

    private static double Ratio(Kingdom subject, Kingdom lord) => OwnPower(subject) / Math.Max(1d, LordPower(lord, subject));

    #endregion

    #region 拦着的

    // 眼下动不得：质子、神力强制的保护期、开国气象、正在打仗、易帜归附不满年限
    private static bool Held(Kingdom subject, Kingdom lord)
    {
        if (!subject.HasRulerPerson() || HostageSystem.Binds(subject) || MembershipCooldown.ManualJoinActive(subject) ||
            UnificationSystem.InGrace(lord)) return true;
        double defected = subject.GetOrCreate().feudal_defected_at;
        if (defected >= 0d && Date.getYearsSince(defected) < FeudalVassalService.DefectorLoyaltyYears) return true;
        return AtWar(subject);
    }

    private static bool AtWar(Kingdom kingdom) => kingdom.getWars().Any(war => war != null && !war.hasEnded());

    private static bool Fresh(Kingdom subject)
    {
        double since = subject.GetOrCreate().feudal_vassal_since;
        return since >= 0d && Date.getYearsSince(since) < RebellionRules.LocalGraceYears;
    }

    // 脱离不久的不再和平归附旧主(FeudalVassalService.CanBind)
    public static bool Estranged(Kingdom lord, Kingdom subject)
    {
        if (lord?.data == null || subject?.data == null) return false;
        var data = subject.GetOrCreate();
        return data.vassal_left_lord == lord.id && data.vassal_left_at >= 0d &&
               Date.getYearsSince(data.vassal_left_at) < VassalLoyaltyRules.EstrangedYears;
    }

    private static bool MayLeave(Kingdom subject) => !SecessionGate.Forbids("附庸脱离", subject.GetKingdomName());

    #endregion

    #region 起兵

    // 同一宗主下肯一起起兵的(连牵头的)
    private static List<Kingdom> League(Kingdom leader, Kingdom lord)
    {
        var league = new List<Kingdom> { leader };
        league.AddRange(FeudalVassalService.GetDirectVassals(lord).Where(vassal => vassal != leader &&
            Grudge(vassal) >= VassalLoyaltyRules.JoinAt && !Held(vassal, lord) && !Fresh(vassal)));
        return league;
    }

    // 独立谋划与每年结算共用(FeudalVassalService.CanSeekIndependence)：牵头的够离心，联军压得过宗主
    public static bool RipeForWar(Kingdom subject, Kingdom lord)
    {
        if (Grudge(subject) < VassalLoyaltyRules.LeadAt || !Alive(lord)) return false;
        return League(subject, lord).Sum(OwnPower) >= LordPower(lord, subject) * VassalLoyaltyRules.WarRatio;
    }

    // 牵头的开战，联军随即入伙
    public static War Rise(Kingdom subject, Kingdom lord)
    {
        List<Kingdom> league = Governs(lord) ? League(subject, lord) : new List<Kingdom> { subject };
        War war;
        Rising.Clear();
        Rising.UnionWith(league.Select(kingdom => kingdom.id));
        try
        {
            war = World.world.diplomacy.startWar(subject, lord, WarTypeLibrary.normal);
            if (war?.data == null) return war;
            war.SetEmpireWarType(EmpireWarType.附庸独立);
            foreach (Kingdom ally in league)
                if (ally != subject && !war.hasKingdom(ally)) war.joinAttackers(ally);
        }
        finally
        {
            Rising.Clear();
        }
        if (league.Count > 1)
            Announce("vassal_league_history", lord, subject.GetKingdomName(), lord.GetKingdomName(), Names(league.Where(k => k != subject)));
        LogService.LogInfo($"[EmpireCraft][附庸离心] {Names(league)} 起兵反 {lord.GetKingdomName()}");
        return war;
    }

    // 拉人参战时不来的(FeudalVassalService.ExpandSide)：联军自己、离心的附庸；同主附庸相争，宗主不下场
    public static bool SitsOut(War war, Kingdom current, Kingdom follower, bool attackers)
    {
        if (Rising.Contains(follower.id)) return true;
        if (FeudalVassalService.GetOverlord(current) == follower) return FiefFeud.BetweenVassals(war, follower);
        if (LordOf(follower) != current) return false;
        float grudge = Grudge(follower);
        if (grudge < (attackers ? VassalLoyaltyRules.SkipAttack : VassalLoyaltyRules.SkipDefence)) return false;
        TranslateHelper.LogEventOnly(string.Format(LM.Get("vassal_ignored_call"), follower.GetKingdomName(), current.GetKingdomName()), current);
        LogService.LogInfo($"[EmpireCraft][附庸离心] {follower.GetKingdomName()}(离心 {grudge:0}) 不应 {current.GetKingdomName()} 征召");
        return true;
    }

    // 战争收场(WarPatch.end_war，结算前)：附庸起兵的结局；宗主打了败仗、没护住附庸记一笔
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null) return;
        Kingdom attacker = war.getMainAttacker(), defender = war.getMainDefender();
        if (attacker?.data == null || defender?.data == null) return;
        bool attackersWon = winner == WarWinner.Attackers, defendersWon = winner == WarWinner.Defenders;
        if (war.GetEmpireWarType() == EmpireWarType.附庸独立)
        {
            if (Governs(defender)) SettleRevolt(war, attacker, defender, winner);
            return;
        }
        if (!attackersWon && !defendersWon) return;
        AddToVassals(attackersWon ? defender : attacker, VassalLoyaltyRules.LordDefeated);
        AddToVassals(attackersWon ? attacker : defender, VassalLoyaltyRules.LordVictorious);
        if (!attackersWon) return;
        if (LordOf(defender) is Kingdom protector && !FiefFeud.BetweenVassals(war, protector))
            Add(defender, VassalLoyaltyRules.Unprotected);
        // 旧主为改投之臣打赢新主：人回旧主名下
        foreach (Kingdom vassal in FeudalVassalService.GetDirectVassals(defender).ToList())
            if (vassal.GetOrCreate().vassal_switched_from == attacker.id && FeudalVassalService.ForceBind(attacker, vassal))
                Announce("vassal_reclaimed_history", attacker, attacker.GetKingdomName(), vassal.GetKingdomName(), defender.GetKingdomName());
    }

    private static void SettleRevolt(War war, Kingdom leader, Kingdom lord, WarWinner winner)
    {
        List<Kingdom> league = (war._list_attackers ?? new List<Kingdom>()).Append(leader).Distinct()
            .Where(kingdom => Alive(kingdom) && FeudalVassalService.GetOverlord(kingdom) == lord).ToList();
        if (league.Count == 0) return;
        string names = Names(league);
        switch (winner)
        {
            case WarWinner.Attackers:
                foreach (Kingdom kingdom in league) Leave(kingdom, lord);
                AddToVassals(lord, VassalLoyaltyRules.LordDefeated);
                RoyalPower.Shift(lord, -RoyalPowerRules.Defeat);
                Announce("vassal_revolt_won", lord, names, lord.GetKingdomName());
                break;
            case WarWinner.Peace:
                foreach (Kingdom kingdom in league)
                {
                    var data = kingdom.GetOrCreate();
                    data.feudal_vassal_level = Math.Max(1, data.feudal_vassal_level - 1);
                    data.feudal_vassal_progress = 0;
                    data.vassal_charter_at = World.world.getCurWorldTime();
                    Add(kingdom, VassalLoyaltyRules.ChartersGranted);
                }
                RoyalPower.Shift(lord, -RoyalPowerRules.Defeat * 0.5f);
                Announce("vassal_revolt_charter", lord, lord.GetKingdomName(), names, VassalLoyaltyRules.CharterYears.ToString());
                break;
            case WarWinner.Defenders:
                foreach (Kingdom kingdom in league) Add(kingdom, VassalLoyaltyRules.RevoltCrushed);
                RoyalPower.Shift(lord, RoyalPowerRules.Victory);
                Announce("vassal_revolt_crushed", lord, lord.GetKingdomName(), names);
                break;
            default: return;
        }
        LogService.LogInfo($"[EmpireCraft][附庸离心] {names} 反 {lord.GetKingdomName()} 收场：{winner}");
    }

    #endregion

    #region 每年

    // 贡赋实收几成(FeudalVassalService.TryYearlyTribute)
    public static float TributeFactor(Kingdom subject) =>
        LordOf(subject) == null ? 1f : VassalLoyaltyRules.TributeFactor(Grudge(subject), Chartered(subject));

    public static bool Chartered(Kingdom subject)
    {
        double at = subject.GetOrCreate().vassal_charter_at;
        return at >= 0d && Date.getYearsSince(at) < VassalLoyaltyRules.CharterYears;
    }

    // 宗主吞并附庸：别的附庸人人自危(FeudalVassalService.Annex)
    public static void OnAnnexAttempt(Kingdom lord, Kingdom subject, bool done)
    {
        AddToVassals(lord, VassalLoyaltyRules.AnnexedSibling * (done ? 1f : 0.5f), subject);
        if (!done) Add(subject, VassalLoyaltyRules.AnnexTried);
    }

    private static long RulerKey(Kingdom kingdom)
    {
        PersonView ruler = kingdom.RulerPerson();
        return ruler.Alive && ruler.Identity != null ? ruler.Identity.id : -1L;
    }

    private static float Quality(Kingdom lord)
    {
        if (RoyalCaptivity.IsCaptive(lord)) return -4f;
        return RulerQualitySystem.Of(lord) switch
        {
            RulerQualitySystem.Grade.Wise => 3f,
            RulerQualitySystem.Grade.Average => 0f,
            _ => -2f
        };
    }

    public static void Yearly()
    {
        foreach (Kingdom subject in World.world.kingdoms.list.ToList())
        {
            if (!Alive(subject) || LordOf(subject) is not Kingdom lord) continue;
            try
            {
                Settle(subject, lord);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][附庸离心] {subject.GetKingdomName()} 结算失败: {exception}");
            }
        }
    }

    private static void Settle(Kingdom subject, Kingdom lord)
    {
        var data = subject.GetOrCreate();
        double ratio = Ratio(subject, lord);
        bool otherFaith = subject.hasReligion() && lord.hasReligion() && subject.religion != lord.religion;
        Add(subject, VassalLoyaltyRules.YearlyDrift(ratio, data.feudal_vassal_level,
            World.world.diplomacy?.getOpinion(subject, lord)?.total ?? 0, otherFaith, Quality(lord), RoyalPower.Of(lord)));

        // 换了君主：重新行礼
        long mine = RulerKey(subject), his = RulerKey(lord);
        bool lordChanged = his >= 0L && data.vassal_homage_lord >= 0L && his != data.vassal_homage_lord;
        bool selfChanged = mine >= 0L && data.vassal_homage_self >= 0L && mine != data.vassal_homage_self;
        // 眼下行不了礼的(在打仗、有质子)留到以后再算
        if (Held(subject, lord)) return;
        if (his >= 0L) data.vassal_homage_lord = his;
        if (mine >= 0L) data.vassal_homage_self = mine;
        if (lordChanged) Add(subject, VassalLoyaltyRules.LordChanged);
        if (selfChanged) Add(subject, VassalLoyaltyRules.SelfChanged);
        if (lordChanged || selfChanged)
        {
            if (Grudge(subject) < VassalLoyaltyRules.RefuseHomageAt || ratio < VassalLoyaltyRules.HomageRatio)
                Add(subject, VassalLoyaltyRules.HomageRenewed);
            else if (MayLeave(subject))
            {
                string ruler = lord.RulerPerson().Name;
                Leave(subject, lord);
                Announce("vassal_homage_refused", lord, subject.GetKingdomName(), ruler, lord.GetKingdomName());
                return;
            }
        }
        if (Fresh(subject)) return;

        float grudge = Grudge(subject);
        // 宗主太弱：不再称臣，宗主也拦不住
        if (grudge >= VassalLoyaltyRules.WalkAt && ratio >= VassalLoyaltyRules.WalkRatio && MayLeave(subject))
        {
            Leave(subject, lord);
            Announce("vassal_walked_out", lord, subject.GetKingdomName(), lord.GetKingdomName());
            return;
        }
        if (RipeForWar(subject, lord))
        {
            if (UnityEngine.Random.value < 0.4f && !DiplomacyLaws.WarBlocked && MayLeave(subject)) Rise(subject, lord);
            return;
        }
        if (grudge >= VassalLoyaltyRules.SwitchAt && UnityEngine.Random.value < 0.35f) TrySwitch(subject, lord);
    }

    private static void Leave(Kingdom subject, Kingdom lord)
    {
        FeudalVassalService.Break(subject);
        MarkLeft(subject, lord);
        subject.GetOrCreate().vassal_grudge = 0f;
        LogService.LogInfo($"[EmpireCraft][附庸离心] {subject.GetKingdomName()} 脱离 {lord.GetKingdomName()}");
    }

    private static void MarkLeft(Kingdom subject, Kingdom lord)
    {
        var data = subject.GetOrCreate();
        data.vassal_left_lord = lord.id;
        data.vassal_left_at = World.world.getCurWorldTime();
    }

    // 改投接壤的强邻
    private static void TrySwitch(Kingdom subject, Kingdom lord)
    {
        if (!MayLeave(subject)) return;
        double bar = LordPower(lord, subject) * VassalLoyaltyRules.SwitchRatio, bestPower = 0d;
        Kingdom best = null;
        foreach (Kingdom other in World.world.kingdoms.list)
        {
            if (other == subject || other == lord || !Governs(other) || !other.HasRulerPerson() ||
                FeudalVassalService.GetOverlord(other) != null || !subject.IsNeighbourWith(other) ||
                lord.IsInSameEmpire(other) || Estranged(other, subject) || SubjectChain.Under(lord, other) ||
                FeudalVassalService.IsInChain(other, subject)) continue;
            if ((World.world.diplomacy?.getOpinion(subject, other)?.total ?? 0) < 0) continue;
            double power = LordPower(other);
            if (power < bar || power <= bestPower || !FeudalVassalService.UsesFeudalVassals(other) ||
                FeudalVassalService.TooFar(other, subject)) continue;
            best = other;
            bestPower = power;
        }
        if (best == null || !FeudalVassalService.ForceBind(best, subject)) return;
        MarkLeft(subject, lord);
        subject.GetOrCreate().vassal_switched_from = lord.id;
        Announce("vassal_switched_lord", lord, subject.GetKingdomName(), lord.GetKingdomName(), best.GetKingdomName());
        LogService.LogInfo($"[EmpireCraft][附庸离心] {subject.GetKingdomName()} 弃 {lord.GetKingdomName()} 改投 {best.GetKingdomName()}");
        if (AtWar(lord) || DiplomacyLaws.WarBlocked || WarGate.Forbidden(lord, best) ||
            LordPower(lord) < bestPower * 0.7d || UnityEngine.Random.value >= 0.5f) return;
        War war = World.world.diplomacy.startWar(lord, best, WarTypeLibrary.normal);
        if (war?.data != null) WarGoalSystem.Preset(war, WarGoal.赔款);
    }

    private static string Names(IEnumerable<Kingdom> kingdoms) =>
        string.Join(LM.Get("list_separator"), kingdoms.Select(kingdom => kingdom.GetKingdomName()));

    private static void Announce(string key, Kingdom realm, params string[] args) =>
        TranslateHelper.LogEventMessage(string.Format(LM.Get(key), args), realm);

    #endregion

    // 界面用：离心的说法与颜色
    public static (string text, string hex) MoodText(Kingdom subject)
    {
        if (LordOf(subject) == null) return (null, null);
        float grudge = Grudge(subject);
        int mood = VassalLoyaltyRules.Mood(grudge);
        string text = $"{LM.Get("vassal_mood_" + mood)} {grudge:0}";
        if (Chartered(subject)) text += " · " + LM.Get("vassal_chartered");
        return (text, new[] { "#7DB86A", "#E7D36A", "#D9934A", "#D0604C" }[mood]);
    }
}
