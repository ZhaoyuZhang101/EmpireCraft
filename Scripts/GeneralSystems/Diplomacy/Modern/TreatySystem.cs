using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 条约(近代外交之二)：一方提，另一方按砝码掂量，分量满五十便签；可以出钱加价。到期自行终止，好感还在的续签
//   · 互不侵犯：互不开战；  · 共同防御：互不开战，一方挨打另一方来援(见 Aid)；
//   · 贸易：两国国库每年都有进账，期内不打关税战；断绝通商期间停付，过后不补；
//   · 驻军：a 驻军 b，许借道、每年付钱，b 挨打 a 来援；b 的民情每年添一分不满；
//   · 军控：两国军备国策签约当场压到至多一档(见 NationalProgramSystem.Curb)，盟主之间紧张年年下降。
// 撕毁条约，对方记恨多年，别国再同它签约也多一层戒心。公会维和立的互不侵犯谁也撕不得。数值在 ModernRules.json 的 treaties 一节
public static class TreatySystem
{
    public const int NonAggression = 0, Defence = 1, Trade = 2, Base = 3, ArmsControl = 4, Kinds = 5;

    private static TreatyRules R => ModernRules.Config.treaties;
    private static ModernDiplomacyData Data => ModernDiplomacySystem.Data;
    private static int At(int[] values, int kind) => values != null && kind >= 0 && kind < values.Length ? values[kind] : 0;

    public static string KindName(int kind) => LM.Get("treaty_" + kind);
    internal static int OpinionAt(int kind) => At(R.opinion, kind);

    #region 查询

    // 两国之间的这种条约；驻军认方向(a 驻在 b)
    public static TreatyData Find(Empire a, Empire b, int kind)
    {
        foreach (TreatyData treaty in ModernDiplomacySystem.Treaties(a, b))
            if (treaty.kind == kind && (kind != Base || treaty.a == a.id)) return treaty;
        return null;
    }

    public static IEnumerable<TreatyData> Of(Empire empire) => empire == null ? Enumerable.Empty<TreatyData>()
        : Data.treaties.Where(treaty => treaty.a == empire.id || treaty.b == empire.id);

    public static int YearsLeft(TreatyData treaty) => Mathf.Max(0, treaty.years - Date.getYearsSince(treaty.since));

    internal static bool ForbidsWar(Empire a, Empire b)
    {
        if (a == null || b == null || a == b) return false;
        foreach (TreatyData treaty in ModernDiplomacySystem.Treaties(a, b))
            if (treaty.kind is NonAggression or Defence or Base) return true;
        return false;
    }

    // 军控约束着军备国策(见 NationalProgramSystem)
    public static bool ArmsLimited(Empire empire) => empire != null && WorldOrderSystem.Data.diplomacy != null && Of(empire).Any(treaty => treaty.kind == ArmsControl);
    public static int ArmsCap => R.arms_cap;

    #endregion

    #region 掂量与签订

    // 对方(to)对这份约的砝码：满 AgreeAt 便签。界面照着列
    public static int AgreeAt => R.agree_at;

    public static List<(string key, int value)> Weigh(int kind, Empire from, Empire to, int price = 0)
    {
        Kingdom us = from.CoreKingdom, them = to.CoreKingdom;
        var parts = new List<(string, int)> { ("treaty_" + kind, At(R.base_will, kind)) };
        void Add(string key, float value)
        {
            int rounded = Mathf.RoundToInt(value);
            if (rounded != 0) parts.Add((key, rounded));
        }
        Add("treaty_will_opinion", Mathf.Clamp(DiplomacyLedger.Opinion(them, us) * 0.3f, -40f, 35f));
        Add("treaty_will_envoy", (EnvoySystem.Level(from, to) - EnvoySystem.Charge) * 6);
        double mine = Mathf.Max(1f, (float)to.GetNationalPower()), yours = Mathf.Max(1f, (float)from.GetNationalPower());
        float strength = Mathf.Clamp((float)(yours / mine), 0.1f, 4f);
        bool bloc = WorldOrderSystem.SameBloc(us, them);
        switch (kind)
        {
            case NonAggression:
                // 越怕对方越想要
                Add("treaty_will_power", Mathf.Clamp((strength - 1f) * 12f, -12f, 24f));
                if (bloc) Add("treaty_will_needless", -40);
                break;
            case Defence:
                Add("treaty_will_power", Mathf.Clamp((strength - 0.6f) * 14f, -10f, 26f));
                if (Foes(to).Any(foe => Hostile(from, foe))) Add("treaty_will_common_foe", 20);
                if (us.hasEnemies() && !them.hasEnemies()) Add("treaty_will_dragged", -30);
                if (bloc) Add("treaty_will_bloc", 10);
                break;
            case Trade:
                Add("treaty_will_market", Mathf.Clamp(strength * 8f, 2f, 20f));
                break;
            case Base:
                if (them.hasEnemies() || Foes(to).Any(foe => foe.GetNationalPower() > to.GetNationalPower())) Add("treaty_will_threatened", 22);
                if (bloc) Add("treaty_will_bloc", 14);
                Add("treaty_will_power", Mathf.Clamp((strength - 1f) * 8f, -20f, 18f));
                if (strength < 1f) Add("treaty_will_pride", -20);
                break;
            case ArmsControl:
                bool nuclear = NuclearDoctrineSystem.IsNuclearPower(us) && NuclearDoctrineSystem.IsNuclearPower(them);
                if (nuclear) Add("treaty_will_nuclear", 20);
                if (WorldOrderSystem.ColdWarBetween(us, them) is { } war) Add("treaty_will_tension", (war.tension - 40f) * 0.5f);
                if (EconomicCycleSystem.InCrisis(to)) Add("treaty_will_poor", 12);
                break;
        }
        // 它撕过约
        int breaches = Data.grudges.Count(item => item.to == from.id && item.kind == "breach");
        if (breaches > 0) Add("treaty_will_breach", Mathf.Max(3 * R.breach_distrust, breaches * R.breach_distrust));
        if (price > 0) Add("treaty_will_price", Mathf.Min(price, R.price_max) * R.price_will);
        return parts;
    }

    public static int Will(int kind, Empire from, Empire to, int price = 0) => Weigh(kind, from, to, price).Sum(part => part.value);
    public static int PriceOf(Empire from, int price) => ModernRules.Cost(from, Mathf.Min(price, R.price_max) * R.price_cost);
    public static int PriceMax => R.price_max;
    public static int RentOf(Empire guest) => ModernRules.Cost(guest, R.base_rent);

    private static IEnumerable<Empire> Foes(Empire empire) => WorldOrderSystem.Sovereigns().Where(other => other != empire && Hostile(empire, other));

    private static bool Hostile(Empire a, Empire b) => a != b &&
        (a.CoreKingdom.isInWarWith(b.CoreKingdom) || WorldOrderSystem.ColdWarBetween(a.CoreKingdom, b.CoreKingdom) != null);

    // 谈不谈得了；愿不愿意另看 Will
    public static string CanPropose(int kind, Empire from, Empire to, int price = 0)
    {
        if (from == null || to == null || from == to || kind < 0 || kind >= Kinds) return "diplomacy_reason_invalid";
        if (!WorldOrderSystem.Sovereign(from) || !WorldOrderSystem.Sovereign(to)) return "statecraft_reason_not_modern";
        if (from.CoreKingdom.isInWarWith(to.CoreKingdom)) return "diplomacy_reason_at_war";
        if (Find(from, to, kind) != null) return "diplomacy_reason_already";
        if (EnvoySystem.Level(from, to) < At(R.level, kind)) return "treaty_reason_envoy";
        if (ModernDiplomacySystem.Crisis(from, to) != null && kind != ArmsControl) return "treaty_reason_crisis";
        if (kind is NonAggression && Find(from, to, Defence) != null) return "treaty_reason_stronger";
        if (kind is Trade && (WorldOrderSystem.TradeCut(from.CoreKingdom, to.CoreKingdom) || WorldOrderSystem.SanctionBy(to, from) != null)) return "treaty_reason_embargo";
        if (kind is ArmsControl && WorldOrderSystem.SameBloc(from.CoreKingdom, to.CoreKingdom)) return "statecraft_reason_same_bloc";
        if (kind is ArmsControl && (!WorldOrderSystem.IsGreatPower(from) || !WorldOrderSystem.IsGreatPower(to))) return "treaty_reason_great";
        if (price > 0 && from.CoreKingdom.GetMoney() < PriceOf(from, price)) return "statecraft_reason_no_money";
        return null;
    }

    public static string Propose(int kind, Empire from, Empire to, int price = 0)
    {
        string reason = CanPropose(kind, from, to, price);
        if (reason != null) return reason;
        if (Will(kind, from, to, price) < R.agree_at) return "treaty_reason_unwilling";
        if (price > 0)
        {
            int amount = PriceOf(from, price);
            from.CoreKingdom.SubMoney(amount, TreasuryCategory.Diplomacy);
            to.CoreKingdom.AddMoney(amount, TreasuryCategory.Diplomacy);
        }
        Sign(kind, from, to);
        return null;
    }

    private static TreatyData Sign(int kind, Empire from, Empire to)
    {
        // 共同防御顶替互不侵犯
        if (kind == Defence) Data.treaties.RemoveAll(item => item.kind == NonAggression && !item.imposed && Between(item, from, to));
        var treaty = new TreatyData { kind = kind, a = from.id, b = to.id, since = ModernDiplomacySystem.Now, years = At(R.years, kind), rent = kind == Base ? RentOf(from) : 0 };
        Data.treaties.Add(treaty);
        ModernDiplomacySystem.Touch();
        if (kind == Base) MilitaryAccessSystem.Sign(to.CoreKingdom, from.CoreKingdom, true, true);
        if (kind == ArmsControl)
        {
            NationalProgramSystem.Curb(from);
            NationalProgramSystem.Curb(to);
        }
        if (kind == Trade && TradeWarSystem.Between(from, to) != null) TradeWarSystem.Settle(from, to);
        ModernDiplomacySystem.Record("treaty_signed_" + (kind == Base ? "base_" : "") + "history", from, to, ModernDiplomacySystem.Name(from), ModernDiplomacySystem.Name(to), KindName(kind));
        return treaty;
    }

    // 公会维和：两国互不侵犯，谁也撕不得
    internal static void Impose(Empire a, Empire b, int years)
    {
        Data.treaties.RemoveAll(item => item.kind == NonAggression && Between(item, a, b));
        Data.treaties.Add(new TreatyData { kind = NonAggression, a = a.id, b = b.id, since = ModernDiplomacySystem.Now, years = years, imposed = true });
        ModernDiplomacySystem.Touch();
    }

    private static bool Between(TreatyData item, Empire a, Empire b) => item.a == a.id && item.b == b.id || item.a == b.id && item.b == a.id;

    // 撕毁
    public static string CanDenounce(int kind, Empire by, Empire other) =>
        (Find(by, other, kind) ?? (kind == Base ? Find(other, by, kind) : null)) is not { } treaty ? "treaty_reason_none" : treaty.imposed ? "treaty_reason_imposed" : null;

    public static string Denounce(int kind, Empire by, Empire other)
    {
        string reason = CanDenounce(kind, by, other);
        if (reason != null) return reason;
        End(Find(by, other, kind) ?? Find(other, by, kind));
        ModernDiplomacySystem.Grudge(other, by, R.breach_grudge, R.breach_years, "breach");
        ModernDiplomacySystem.Record("treaty_broken_history", by, other, ModernDiplomacySystem.Name(by), ModernDiplomacySystem.Name(other), KindName(kind));
        return null;
    }

    private static void End(TreatyData treaty)
    {
        if (treaty == null || !Data.treaties.Remove(treaty)) return;
        ModernDiplomacySystem.Touch();
        if (treaty.kind == Base && ModernDiplomacySystem.Living(treaty.a) is { } guest && ModernDiplomacySystem.Living(treaty.b) is { } host)
            MilitaryAccessSystem.Revoke(host.CoreKingdom, guest.CoreKingdom, "military_access_ended", false);
    }

    // 断交、开战：两国的约一并作废
    internal static void Void(Empire a, Empire b)
    {
        foreach (TreatyData treaty in ModernDiplomacySystem.Treaties(a, b).ToList())
            if (!treaty.imposed) End(treaty);
    }

    #endregion

    #region 结算

    // 每年：到期、进账、驻军、军控
    internal static void Settle(double now)
    {
        foreach (TreatyData treaty in Data.treaties.ToList())
        {
            Empire a = ModernDiplomacySystem.Living(treaty.a), b = ModernDiplomacySystem.Living(treaty.b);
            if (a == null || b == null || a.CoreKingdom.isInWarWith(b.CoreKingdom) || now < treaty.since)
            {
                End(treaty);
                continue;
            }
            if (Date.getYearsSince(treaty.since) >= treaty.years)
            {
                // 还情愿的续签，不情愿的期满
                if (!treaty.imposed && EnvoySystem.Level(a, b) >= At(R.level, treaty.kind) && Will(treaty.kind, a, b) >= R.agree_at - 10 &&
                    Will(treaty.kind, b, a) >= R.agree_at - 10)
                {
                    treaty.since = now;
                    if (treaty.kind == Base) MilitaryAccessSystem.Sign(b.CoreKingdom, a.CoreKingdom, true, true);
                }
                else
                {
                    End(treaty);
                    EventRecorder.RecordRoutine(a, string.Format(LM.Get("treaty_expired_history"), ModernDiplomacySystem.Name(a), ModernDiplomacySystem.Name(b), KindName(treaty.kind)));
                    continue;
                }
            }
            switch (treaty.kind)
            {
                case Trade:
                    if (MarketSystem.Severed(a.CoreKingdom, b.CoreKingdom)) break;
                    int gain = Mathf.Min(ModernRules.Cost(a, R.trade_gain), ModernRules.Cost(b, R.trade_gain));
                    a.CoreKingdom.AddMoney(gain, TreasuryCategory.Customs);
                    b.CoreKingdom.AddMoney(gain, TreasuryCategory.Customs);
                    break;
                case Base:
                    if (a.CoreKingdom.GetMoney() < treaty.rent)
                    {
                        End(treaty);
                        ModernDiplomacySystem.Record("treaty_base_left_history", a, b, ModernDiplomacySystem.Name(a), ModernDiplomacySystem.Name(b));
                        break;
                    }
                    a.CoreKingdom.SubMoney(treaty.rent, TreasuryCategory.Diplomacy);
                    b.CoreKingdom.AddMoney(treaty.rent, TreasuryCategory.Diplomacy);
                    RevolutionSystem.Shock(b, R.base_unrest);
                    break;
                case ArmsControl:
                    if (WorldOrderSystem.ColdWarBetween(a.CoreKingdom, b.CoreKingdom) is { } war) war.tension = Mathf.Max(10f, war.tension - R.arms_cooling);
                    break;
            }
        }
    }

    // 当局：提约、撕约(见 ModernDiplomacySystem.Yearly)
    internal static void Deliberate(Empire a, Empire b, int ours, int theirs)
    {
        if (a.CoreKingdom.isInWarWith(b.CoreKingdom)) return;
        if (Mathf.Min(ours, theirs) <= R.ai_denounce_below)
        {
            Empire by = ours <= theirs ? a : b, other = by == a ? b : a;
            TreatyData bad = ModernDiplomacySystem.Treaties(a, b).FirstOrDefault(treaty => !treaty.imposed);
            if (bad != null && Random.value < 0.3f) Denounce(bad.kind, by, other);
            return;
        }
        if (DiplomacyLaws.PactBlocked || Random.value >= R.ai_chance * (WorldOrderSystem.IsGreatPower(a) || WorldOrderSystem.IsGreatPower(b) ? 2f : 1f)) return;
        // 强的一方开口，从最要紧的谈起：两头都情愿才签
        Empire from = a.GetNationalPower() >= b.GetNationalPower() ? a : b, to = from == a ? b : a;
        foreach (int kind in new[] { ArmsControl, Defence, Base, Trade, NonAggression })
        {
            if (kind is Defence or Base && DiplomacyLaws.AllianceBlocked || kind == Base && !WorldOrderSystem.IsGreatPower(from)) continue;
            if (kind is Base && (from.CoreKingdom.GetMoney() < RentOf(from) * 10 || Of(from).Count(item => item.kind == Base && item.a == from.id) >= R.ai_bases)) continue;
            if (CanPropose(kind, from, to) != null || Will(kind, from, to) < R.agree_at || kind != Base && Will(kind, to, from) < R.agree_at) continue;
            Sign(kind, from, to);
            return;
        }
    }

    // 盟友来援(王国 AI 每月，帝国核心自己查)：有共同防御、或驻军在那里的，对方挨了打就参战
    public static void Aid(Kingdom core)
    {
        if (WorldOrderSystem.Data.diplomacy == null || Data.treaties.Count == 0) return;
        Empire empire = core?.GetEmpire();
        if (empire == null || empire.CoreKingdom != core || core.hasEnemies()) return;
        foreach (TreatyData treaty in Of(empire))
        {
            if (treaty.kind != Defence && !(treaty.kind == Base && treaty.a == empire.id)) continue;
            Empire ally = ModernDiplomacySystem.Living(treaty.a == empire.id ? treaty.b : treaty.a);
            if (ally == null || Random.value >= 0.5f || WorldOrderSystem.JoinDefence(core, ally.CoreKingdom) is not { } attacker) continue;
            TranslateHelper.LogEventMessage(string.Format(LM.Get("treaty_aid_history"), ModernDiplomacySystem.Name(empire), ModernDiplomacySystem.Name(ally),
                KindName(treaty.kind), attacker.GetKingdomName()), core);
            return;
        }
    }

    #endregion
}
