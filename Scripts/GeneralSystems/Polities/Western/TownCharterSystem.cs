using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 市镇：港口、市集里的富城向国王买特许状。三档一档一档来：
//   市集之权(商税少两成)、市政自理(每年缴定额，王权降)、自由之城(自成一国，奉国王为主；在帝国里的照帝国自由城市)。
// 钱从本城民间存款里出。屡次被拒、国王不经会议强征过的，自立之势上涨，满了雇兵闭城自立，打几年分胜负
public static class TownCharterSystem
{
    public const string TechCharter = "charter_towns";

    private static MerchantRules Rules => Merchants.Rules;
    private static double Now => Merchants.Now;

    public static TownState Of(City city) => city?.data == null ? null : city.GetOrCreate().town;
    private static TownState Ensure(City city) => city.GetOrCreate().town ??= new TownState();
    public static int Charter(City city) => Of(city)?.charter ?? MerchantRules.None;

    // 国王管得着的市镇：港口或市集，不是都城
    public static bool IsTown(City city)
    {
        if (!Merchants.Alive(city) || city == city.kingdom.capital) return false;
        if (Charter(city) > MerchantRules.None) return true;
        float wealth = CityConstructionSystem.Wealth(city);
        return wealth >= Rules.market_wealth || wealth >= Rules.min_wealth && NavySystem.IsPort(city);
    }

    // 有市镇可管的国：三城以上，自由市本身不算
    public static bool Applies(Kingdom kingdom) => Merchants.Western(kingdom) && kingdom.cities.Count >= Rules.min_cities &&
        HolyRomanSystem.Estate(kingdom) == HolyRomanSystem.EstateNone;

    public static List<City> Towns(Kingdom kingdom) => kingdom.cities.Where(IsTown).ToList();

    // 收税几成(TreasurySystem.CollectResidentTax)：受过特许的市商税少收
    public static float TaxFactor(City city, TreasuryCategory category) =>
        category == TreasuryCategory.CommercialTax && Charter(city) is MerchantRules.Market or MerchantRules.Commune ? Rules.market_tax : 1f;

    #region 求特许状

    public static TownRevolt RevoltOf(City city) => Merchants.Book.revolts.FirstOrDefault(revolt => revolt.city == city.id);

    // 这一档收多少
    public static long Fee(City city, int level) => Rules.Fee(level, Merchants.Cash(city), Of(city)?.raised == true);

    // 自由之城要拿出一座城：本国至少还剩三座，且不许自立的闸没关
    private static bool CanFree(City city) => city.kingdom.cities.Count > Rules.min_cities && !EnfeoffmentHelper.IsRealmCapital(city);

    private static int Next(City city, TownState town) => Rules.Want(town.charter, town.since < 0d ? 0f : Date.getYearsSince(town.since),
        TechnologySystem.RealmHasTech(city.kingdom, TechCharter), CanFree(city));

    public static void Monthly(int month)
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Applies(kingdom)) continue;
            foreach (City city in kingdom.cities.ToList())
            {
                if (city.kingdom != kingdom) continue;
                TownState town = Of(city);
                if (town?.want > 0) Decide(kingdom, city, town);
                // 各城错开，一年轮一回
                if ((city.id + month) % 12 == 0 && IsTown(city)) Yearly(kingdom, city, Ensure(city));
            }
        }
        foreach (TownRevolt revolt in Merchants.Book.revolts.ToList()) StepRevolt(revolt);
    }

    private static void Yearly(Kingdom kingdom, City city, TownState town)
    {
        if (town.charter == MerchantRules.Commune && town.due > 0L)
        {
            long paid = Merchants.Take(city, town.due);
            if (paid > 0L) kingdom.AddMoney(Merchants.Int(paid), TreasuryCategory.TownCharter);
        }
        town.autonomy = Mathf.Clamp(town.autonomy + Rules.Drift(town.refused, town.forced, RoyalPower.Of(kingdom)), 0f, 100f);
        GuildSystem.Yearly(city, town);
        if (Rules.Rises(town.autonomy) && Rise(city)) return;
        if (town.want > 0 || town.answered_at >= 0d && Date.getYearsSince(town.answered_at) < Rules.petition_gap_years) return;
        int next = Next(city, town);
        if (next == MerchantRules.None || Merchants.Cash(city) < Rules.min_cash || UnityEngine.Random.value >= Rules.petition_chance) return;
        Petition(city, town, next);
    }

    private static void Petition(City city, TownState town, int want)
    {
        town.want = want;
        town.asked_at = Now;
        town.raised = false;
        Merchants.Tell(city.kingdom, "town_petition_log", city.GetCityName(), city.kingdom.GetKingdomName(), LM.Get("town_charter_" + want));
    }

    // 神力：让这座市现在就开口
    public static bool Ask(City city)
    {
        if (!Askable(city)) return false;
        TownState town = Ensure(city);
        Petition(city, town, Next(city, town));
        return true;
    }

    public static bool Askable(City city) => Applies(city?.kingdom) && IsTown(city) && Of(city) is not { want: > 0 } && Next(city, Of(city) ?? new TownState()) != MerchantRules.None;

    // 国王自己拿主意：拖上几个月才答复
    private static void Decide(Kingdom kingdom, City city, TownState town)
    {
        if (!IsTown(city))
        {
            town.want = 0;
            return;
        }
        if (Date.getMonthsSince(town.asked_at) < Rules.answer_months) return;
        int stance = Merchants.Stance(kingdom);
        bool needy = kingdom.GetTreasuryBalance() < TreasurySystem.SafetyReserve(kingdom) * 2L;
        if (UnityEngine.Random.value >= MerchantRules.GrantChance(stance, needy, town.want, RoyalPower.Of(kingdom))) Refuse(city);
        else if (!town.raised && stance <= 0 && UnityEngine.Random.value < 0.4f) Raise(city);
        else Grant(city, town.want);
    }

    // 准许某一档(可以比它求的低)
    public static bool Grant(City city, int level)
    {
        if (Of(city) is not { want: > 0 } town || level <= town.charter || level > town.want) return false;
        Kingdom kingdom = city.kingdom;
        if (level == MerchantRules.Free && !CanFree(city)) return false;
        long fee = Merchants.Take(city, Fee(city, level));
        bool less = level < town.want;
        if (level == MerchantRules.Free && Part(city) == null)
        {
            Merchants.Give(city, fee);
            Close(town);
            return false;
        }
        if (fee > 0L) kingdom.AddMoney(Merchants.Int(fee), TreasuryCategory.TownCharter);
        Close(town);
        town.charter = level;
        town.since = Now;
        town.due = level == MerchantRules.Commune ? Rules.Due(fee) : 0L;
        town.refused = town.forced = 0;
        town.autonomy = Mathf.Max(0f, town.autonomy - Rules.grant_calm * (less ? 0.5f : 1f));
        if (level >= MerchantRules.Commune) RoyalPower.Shift(kingdom, -(level == MerchantRules.Free ? Rules.free_power : Rules.commune_power));
        Merchants.Tell(kingdom, "town_granted_log", kingdom.GetKingdomName(), city.GetCityName(), LM.Get("town_charter_" + level), MoneyDisplay.Format(fee));
        return true;
    }

    private static void Close(TownState town)
    {
        town.want = 0;
        town.raised = false;
        town.answered_at = Now;
    }

    // 加价：市里认了就照新价等着，不认的当是回绝
    public static bool Raise(City city)
    {
        if (Of(city) is not { want: > 0, raised: false } town) return false;
        if (UnityEngine.Random.value >= Rules.raise_accept)
        {
            Refuse(city);
            return true;
        }
        town.raised = true;
        return true;
    }

    public static bool Refuse(City city)
    {
        if (Of(city) is not { want: > 0 } town) return false;
        int want = town.want;
        Close(town);
        town.refused++;
        town.autonomy = Mathf.Min(100f, town.autonomy + Rules.refuse_anger);
        Merchants.Tell(city.kingdom, "town_refused_log", city.kingdom.GetKingdomName(), city.GetCityName(), LM.Get("town_charter_" + want));
        return true;
    }

    // 国王不经会议强征(EstatesSystem.Levy)：各市都记着
    public static void OnForced(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return;
        foreach (City city in Towns(kingdom))
        {
            TownState town = Ensure(city);
            town.forced++;
            town.autonomy = Mathf.Min(100f, town.autonomy + Rules.forced_anger);
        }
    }

    #endregion

    #region 自立

    // 自成一国，奉国王为主；本国在帝国里的照帝国自由城市
    private static Kingdom Part(City city)
    {
        Kingdom kingdom = city.kingdom;
        string culture = CultureService.GetRealmCulture(kingdom);
        Kingdom free = HolyRomanSystem.FoundFreeCity(city);
        if (free == null) return null;
        CultureService.SetRealmCulture(free, culture, allowLegacyInstitutions: false);
        if (free.GetEmpire() == null) FeudalVassalService.ForceBind(kingdom, free);
        return free;
    }

    // 雇兵闭城自立
    private static bool Rise(City city)
    {
        Kingdom kingdom = city.kingdom;
        TownState town = Ensure(city);
        if (RevoltOf(city) != null || EnfeoffmentHelper.IsRealmCapital(city) || DiplomacyLaws.WarBlocked || SecessionGate.Forbids("闭城自立", city.data.name)) return false;
        string culture = CultureService.GetRealmCulture(kingdom);
        Kingdom free = HolyRomanSystem.FoundFreeCity(city);
        if (free == null) return false;
        CultureService.SetRealmCulture(free, culture, allowLegacyInstitutions: false);
        Close(town);
        town.charter = MerchantRules.Free;
        town.since = Now;
        town.due = 0L;
        town.refused = town.forced = 0;
        town.autonomy = 0f;
        // 市里凑的守城钱
        free.AddMoney(Merchants.Int(Merchants.Take(city, Merchants.Cash(city) / 2L)), TreasuryCategory.TownCharter);
        Merchants.Tell(free, "town_risen_log", city.GetCityName(), kingdom.GetKingdomName());
        // 帝国里的市投到皇帝名下，领主动不得它
        if (free.GetEmpire() != null) return true;
        War war = InnerWar.Start(free, kingdom, EmpireWarType.市镇自立, string.Format(LM.Get("town_war_name"), city.GetCityName()));
        if (war == null) return true;
        Merchants.Book.revolts.Add(new TownRevolt { city = city.id, crown = kingdom.id, realm = free.id, war = war.data.id, since = Now });
        MercenarySystem.HireBest(free);
        return true;
    }

    // 战争收场(WarPatch.end_war)：城的归属这时不好动，记下胜负，由每月推进收场
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || war.GetEmpireWarType() != EmpireWarType.市镇自立) return;
        if (Merchants.Book.revolts.FirstOrDefault(revolt => revolt.war == war.data.id) is { } found) found.verdict = (int)winner;
    }

    private static void StepRevolt(TownRevolt revolt)
    {
        City city = Merchants.CityOf(revolt.city);
        Kingdom crown = Merchants.Realm(revolt.crown), realm = Merchants.Realm(revolt.realm);
        War war = InnerWar.Of(revolt.war);
        bool taken = city == null || realm == null || city.kingdom != realm;
        bool lost = taken || revolt.verdict == (int)WarWinner.Defenders;
        // 国王先亡了、打完了、拖满几年：城守住了
        if (!lost && crown != null && war != null && revolt.verdict < 0 && Date.getYearsSince(revolt.since) < Rules.revolt_years) return;
        Merchants.Book.revolts.Remove(revolt);
        if (war != null) World.world.wars.endWar(war, lost ? WarWinner.Defenders : WarWinner.Attackers);
        if (city == null || crown == null) return;
        if (!lost)
        {
            RoyalPower.Shift(crown, -Rules.free_power);
            Merchants.Tell(realm, "town_kept_log", city.GetCityName(), crown.GetKingdomName());
            return;
        }
        if (realm != null && city.kingdom == realm) city.joinAnotherKingdom(crown);
        TownState town = Ensure(city);
        if (city.kingdom != crown) return;
        town.charter = MerchantRules.None;
        town.answered_at = Now;
        town.autonomy = 20f;
        RoyalPower.Shift(crown, Rules.commune_power);
        Merchants.Tell(crown, "town_broken_log", crown.GetKingdomName(), city.GetCityName());
    }

    #endregion
}
