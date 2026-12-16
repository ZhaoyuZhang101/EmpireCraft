using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 君主与教廷(哈里发座)当面打交道的几样(界面见 TerminalHost.FaithSee，数值在 FaithAffairs.json)：
//   · 让出或争回主教叙任；截留什一税(天课)，教廷按年有机会绝罚；
//   · 另立教宗(对立哈里发)：成算看教宗正统、有没有由头、国有多大；
//   · 请教廷号召圣战、答应怎么出力(亲征、遣将、出钱代役)。集结期间先记着，开战后每月结算时加入。
// 回缘由(null 是办成了)，加冕、悔罪、绝罚、骑士团照旧在 PapacySystem.Seat
public static partial class PapacySystem
{
    private static FaithAffairsConfig Affairs => FaithAffairsRules.Config;

    #region 叙任、什一税

    // 一年该交多少(天课不看叙任)
    public static int TitheDue(Empire empire)
    {
        if (empire?.CoreKingdom == null) return 0;
        bool caliphal = !Applies(empire) && AppliesCaliphal(empire);
        float share = caliphal ? 1f : Investiture(empire) switch { InvestitureChurch => 1f, InvestitureConcordat => 0.5f, _ => 0f };
        return (int)(StateDebtSystem.AnnualStableIncome(empire.CoreKingdom) * TitheRate * share);
    }

    // 截留着：这一年不交，教廷记恨，有机会绝罚(哈里发座不绝罚，只记恨)
    private static bool Withheld(Empire empire, PapalRelationState state, Kingdom core, Kingdom see)
    {
        if (!FaithAffairs.WithholdsTithe(core)) return false;
        EnvoyBook.Shift(core, see, -Affairs.tithe_goodwill);
        if (Applies(empire) && !IsExcommunicated(empire) && UnityEngine.Random.value < Affairs.tithe_ban) Excommunicate(empire, state, "papal_ban_reason_tithe");
        return true;
    }

    private static string SeeBlocker(Empire empire)
    {
        if (empire?.data == null || !Applies(empire) && !AppliesCaliphal(empire)) return "regime";
        Religion religion = ReligionOf(empire);
        Kingdom see = ObeyedSee(empire, religion);
        return see == null ? "nosee" : Realm(see) == empire.CoreKingdom || see.GetEmpire() == empire ? "own" : null;
    }

    public static string SeatTitheBlocker(Empire empire) => SeeBlocker(empire) ?? (Applies(empire) && Investiture(empire) == InvestitureCrown ? "crown" : null);

    public static string SeatTithe(Empire empire)
    {
        if (SeatTitheBlocker(empire) is { } off) return off;
        FaithRealm book = FaithAffairs.Of(empire.CoreKingdom);
        book.tithe_off = !book.tithe_off;
        return null;
    }

    // 让出叙任之权：争赢了的还给教会，正争着的作罢
    public static string SeatYieldBlocker(Empire empire)
    {
        if (SeeBlocker(empire) is { } off) return off;
        if (!Applies(empire)) return "regime";
        if (BrokeWithRome(empire)) return "broke";
        return State(empire).investiture_won || InContest(empire) ? null : "church";
    }

    public static string SeatYield(Empire empire)
    {
        if (SeatYieldBlocker(empire) is { } off) return off;
        PapalRelationState state = State(empire);
        bool won = state.investiture_won;
        Religion religion = ReligionOf(empire);
        state.investiture_won = false;
        state.investiture_contest_at = -1d;
        AddAuthority(religion, 5f);
        EnvoyBook.Shift(empire.CoreKingdom, ObeyedSee(empire, religion), won ? Affairs.yield_goodwill : Affairs.yield_goodwill / 2);
        if (won) FaithAffairs.Mandate(empire.CoreKingdom, Affairs.yield_mandate);
        Record(empire, string.Format(LM.Get("papal_yield_history"), empire.GetEmpireFullName(), ObeyedPopeName(empire, religion)));
        return null;
    }

    // 争叙任之权：照叙任权之争的规矩逐年见分晓(见 PapacySystem.Conflict)
    public static string SeatContestBlocker(Empire empire)
    {
        if (SeeBlocker(empire) is { } off) return off;
        if (!Applies(empire)) return "regime";
        if (Investiture(empire) == InvestitureCrown) return "crown";
        return InContest(empire) ? "contest" : IsExcommunicated(empire) ? "banned" : null;
    }

    public static string SeatContest(Empire empire)
    {
        if (SeatContestBlocker(empire) is { } off) return off;
        PapalRelationState state = State(empire);
        Religion religion = ReligionOf(empire);
        state.investiture_contest_at = World.world.getCurWorldTime();
        NoteClash(state);
        EnvoyBook.Shift(empire.CoreKingdom, ObeyedSee(empire, religion), -Affairs.seize_goodwill);
        Record(empire, string.Format(LM.Get("papal_contest_started_history"), empire.GetEmpireFullName(), ObeyedPopeName(empire, religion)));
        return null;
    }

    #endregion

    #region 另立

    public static float SeatRivalOdds(Kingdom realm)
    {
        Religion religion = realm.religion;
        int legitimacy = PopeLegitimacy.Applies(religion) ? PopeLegitimacy.Get(religion) : (int)Authority(religion);
        return FaithAffairsRules.AntipopeOdds(Affairs, legitimacy, realm.GetEmpire() is { } empire && IsExcommunicated(empire), FaithAffairs.Towns(realm).Count);
    }

    public static string SeatRivalBlocker(Kingdom realm)
    {
        Religion religion = realm?.religion;
        if (religion?.data == null || !HasSee(religion)) return "nosee";
        Kingdom see = Papacy(religion);
        if (see == null) return "nosee";
        if (Realm(see) == realm || HoldsHolyCity(realm)) return "own";
        if (realm.capital == null || !realm.RulerPerson().Alive) return "regime";
        if (FaithAffairs.Waiting(realm, "rival") > 0) return "wait";
        if (ReligionFaith.IsCaliphal(religion))
        {
            if (IslamicSchismSystem.ActiveRivals(religion).Count >= IslamicSchismSystem.MaxRivals) return "rivals";
            return FaithAffairs.Towns(realm).Count < IslamicSchismSystem.RivalMinCities ? "small" : null;
        }
        if (!ReligionSphere.IsNative(religion) || religion.GetOrCreate().Caesaropapist) return "nosee";
        if (ActiveSchism(religion) != null) return "rivals";
        PapalSchismData last = religion.GetOrCreate().PapalSchism;
        if (last != null && last.ended_at >= 0d && World.world.getCurWorldTime() >= last.ended_at && Date.getYearsSince(last.ended_at) < SchismCooldownYears) return "recent";
        return SchismCities(realm) < RivalMinCities ? "small" : null;
    }

    // 另立教宗(对立哈里发)。返回 (缘由, 成没成)
    public static (string off, bool won) SeatRival(Kingdom realm)
    {
        if (SeatRivalBlocker(realm) is { } off) return (off, false);
        Religion religion = realm.religion;
        Kingdom see = Papacy(religion);
        bool won = UnityEngine.Random.value < SeatRivalOdds(realm) &&
                   (ReligionFaith.IsCaliphal(religion)
                       ? IslamicSchismSystem.ProclaimRival(religion, realm, "rival_caliph_proclaimed_log") != null
                       : StartSchism(religion, SchismByPatron, realm));
        FaithAffairs.Wait(realm, "rival", Affairs.antipope_wait);
        EnvoyBook.Shift(realm, see, -Affairs.antipope_goodwill);
        if (!won && realm.GetEmpire() is { } empire && empire.CoreKingdom == realm && Applies(empire)) Excommunicate(empire, State(empire), "papal_ban_reason_rival");
        return (null, won);
    }

    #endregion

    #region 圣战

    // 正在集结的圣战：领兵的、要打的
    public static (Kingdom leader, Kingdom target) CrusadeMuster(Religion religion)
    {
        if (religion?.data == null) return (null, null);
        foreach ((Kingdom author, Kingdom target, List<Kingdom> _) in WarMuster.Entries())
            if (author.religion == religion && author.GetOrCreate().muster_war_type == (int)EmpireWarType.神圣) return (author, target);
        return (null, null);
    }

    // 圣战由谁号召：教廷(没受挟)，没有教廷的归本教最强的一国
    public static Kingdom CrusadeCaller(Religion religion) =>
        religion?.data == null ? null : Papacy(religion) is { } see && !IsCaptive(religion) ? see : Papacy(religion) == null ? Strongest(religion) : null;

    // 眼下该讨伐谁(只看不动)
    public static (Kingdom target, int kind) CrusadeAim(Religion religion)
    {
        Kingdom caller = CrusadeCaller(religion);
        if (caller == null) return (null, 0);
        (Kingdom target, int kind) = FindTarget(religion, caller, Authority(religion));
        return target == null || target == caller ? (null, 0) : (target, kind);
    }

    public static string SeatCallBlocker(Kingdom realm)
    {
        Religion religion = realm?.religion;
        if (religion?.data == null || !CallsHolyWar(religion)) return "no_holy_war";
        Kingdom caller = CrusadeCaller(religion);
        if (caller == null) return "captive";
        if (ActiveCrusade(religion) != null || CrusadeMuster(religion).target != null) return "crusade_on";
        if (World.world.getCurWorldTime() < religion.GetOrCreate().CrusadeCooldownUntil) return "cooldown";
        if (Barred(realm)) return "banned";
        (Kingdom target, int _) = CrusadeAim(religion);
        if (target == null || target == realm) return "no_target";
        if (CrusadeLeader(religion, caller, target, out War _) == null) return "far";
        if (FaithAffairs.Waiting(realm, "call") > 0) return "wait";
        return Realm(caller) == realm ? null : realm.GetMoney() < CallCost(realm) ? "poor" : null;
    }

    public static int CallCost(Kingdom realm) =>
        Realm(CrusadeCaller(realm.religion)) == realm ? 0 : FaithAffairs.Cost(realm, Affairs.call_cost);

    public static float CallOdds(Kingdom realm)
    {
        Kingdom caller = CrusadeCaller(realm.religion);
        return caller == null ? 0f : Realm(caller) == realm ? 1f : FaithAffairsRules.CallOdds(Affairs, Authority(realm.religion), DiplomacyLedger.Opinion(caller, realm));
    }

    // 请教廷号召(自己就是号召的那一国的直接号召)。返回 (缘由, 应没应)
    public static (string off, bool won) SeatCall(Kingdom realm)
    {
        if (SeatCallBlocker(realm) is { } off) return (off, false);
        Religion religion = realm.religion;
        Kingdom caller = CrusadeCaller(religion);
        float odds = CallOdds(realm);
        int cost = CallCost(realm);
        if (cost > 0)
        {
            FaithAffairs.Pay(realm, cost, TreasuryCategory.Tithe);
            caller.AddMoney(cost, TreasuryCategory.Tithe);
        }
        FaithAffairs.Wait(realm, "call", Affairs.call_wait);
        if (UnityEngine.Random.value >= odds) return (null, false);
        (Kingdom target, int kind) = CrusadeAim(religion);
        return Declare(religion, caller, target, kind) ? (null, true) : ("no_war", false);
    }

    // 各国肯不肯来：几率(骑士团国必来)，绝罚、奉对立教宗的不来
    public static List<(Kingdom kingdom, float chance)> CrusadeRoll(Religion religion, Kingdom leader, Kingdom target)
    {
        var list = new List<(Kingdom, float)>();
        if (leader == null || target == null) return list;
        float bonus = PopeBonus(religion);
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom == leader || kingdom.religion != religion || Realm(kingdom) != kingdom ||
                kingdom == Realm(target) || kingdom.isInWarWith(leader)) continue;
            list.Add((kingdom, Barred(kingdom) ? 0f : IsOrderState(kingdom) ? 1f : UnityEngine.Mathf.Clamp01(RallyChance(religion, kingdom, leader, leader.capital, bonus))));
        }
        return list;
    }

    // 答应怎么出力：lead 亲征、general 遣将、none 不去了。集结期间先记着
    public static string SeatPledge(Kingdom realm, string how)
    {
        Religion religion = realm.religion;
        War war = ActiveCrusade(religion);
        (Kingdom leader, Kingdom target) = war != null ? (war.main_attacker, war.main_defender) : CrusadeMuster(religion);
        if (leader == null || target == null) return "no_war";
        if (leader == realm) return "leading";
        if (Realm(target) == realm) return "no_target";
        if (Barred(realm)) return "banned";
        if (war != null && war.hasKingdom(realm)) return "joined";
        if (realm.isInWarWith(leader)) return "at_war";
        if (how == "pay")
        {
            if (FaithAffairs.Waiting(realm, "pay") > 0) return "wait";
            int cost = PayCost(realm);
            if (!FaithAffairs.Pay(realm, cost, TreasuryCategory.War)) return "poor";
            leader.AddMoney(cost, TreasuryCategory.Gift);
            EnvoyBook.Shift(realm, leader, Affairs.pay_goodwill);
            if (Papacy(religion) is { } see && Realm(see) != leader && Realm(see) != realm) EnvoyBook.Shift(realm, Realm(see), Affairs.pay_goodwill);
            FaithAffairs.Wait(realm, "pay", Affairs.pay_wait);
            return null;
        }
        FaithRealm book = FaithAffairs.Of(realm);
        book.pledge = how is "lead" or "general" && book.pledge != how ? how : "";
        return null;
    }

    public static int PayCost(Kingdom realm) => FaithAffairs.Cost(realm, Affairs.pay_cost);

    // 每月看答应过的圣战开打没有：开打了就加入。返回 lead、general，没有事返回 null
    public static string KeepPledge(Kingdom realm)
    {
        FaithRealm book = FaithAffairs.Peek(realm);
        if (string.IsNullOrEmpty(book?.pledge)) return null;
        War war = ActiveCrusade(realm.religion);
        if (war == null)
        {
            if (CrusadeMuster(realm.religion).target == null) book.pledge = "";
            return null;
        }
        string how = book.pledge;
        book.pledge = "";
        if (war.hasKingdom(realm) || Barred(realm) || Realm(war.main_defender) == realm || realm.isInWarWith(war.main_attacker)) return null;
        war.joinAttackers(realm);
        FaithAffairs.Mandate(realm, how == "lead" ? Affairs.lead_mandate : Affairs.general_mandate);
        TranslateHelper.LogEventMessage(string.Format(LM.Get("crusade_join_log"), realm.GetKingdomName(), war.main_defender.GetKingdomName()), realm);
        return how;
    }

    #endregion
}
