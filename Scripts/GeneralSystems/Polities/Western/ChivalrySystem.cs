using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 赎金与比武(用户 2027-01-01 选定)，只在西方行封建制的国：
//   · 有城有爵、王室近亲的统领阵前被擒，不当场了结，关在对方城里按身价议赎(BattleDrama.Captured)；国王被擒照俘君办(RoyalCaptivity)；
//     关着的不能再领兵；他的城和国库逐月凑钱，付清放归；几年赎不回，家里另立当家人；再久，病死或放归；
//   · 太平年间国王办比武，本国贵族与邻国骑士下场(见 ChivalrySystem.Tourney)。
// 数值在 ChivalryRules.json。赎金按月(RoyalHouseSystem.Tick)，比武按年(YearStages)，只在主线程
public static partial class ChivalrySystem
{
    private static ChivalryRules Rules => ChivalryRules.Config;
    private static double Now => World.world.getCurWorldTime();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static Kingdom Realm(long id) => id < 0L ? null : World.world.kingdoms.get(id) is { } kingdom && Alive(kingdom) ? kingdom : null;
    private static City CityOf(long id) => id < 0L ? null : World.world.cities.get(id) is { } city && Alive(city) ? city : null;

    public static bool Applies(Kingdom kingdom) => Rules.enabled && Alive(kingdom) && kingdom.GetRegime()?.type == RegimeType.Feudalism && WesternRealm.Applies(kingdom);

    #region 赎金

    // 关在敌国等着赎的(CorpsSystem 挑统领、留任时问)
    public static bool Held(PersonalClanIdentity person) => person is { captive_of: >= 0L };

    public static List<NobleCaptive> Captives(Kingdom kingdom) => kingdom?.data == null ? null : kingdom.GetOrCreate().noble_captives;

    public static NobleCaptive Of(PersonalClanIdentity person) => !Held(person) ? null : World.world.kingdoms.list
        .Select(Captives).Where(list => list != null).SelectMany(list => list).FirstOrDefault(captive => captive.person == person.id);

    private static bool Kin(Kingdom kingdom, PersonalClanIdentity person) =>
        kingdom.IsHeir(person) || KingdomRulers.HouseOf(kingdom) is { } house && person._specificClan != null && SpecificClanManager.SameLineage(person._specificClan, house);

    // 阵前被擒：收下了返回 true，BattleDrama 不再当场了结
    public static bool Capture(Kingdom kingdom, PersonView person, Kingdom captor, City field, PersonView victor)
    {
        if (!Applies(kingdom) || !Applies(captor) || kingdom == captor || !person.Alive || person.Identity == null) return false;
        if (person.IsKing) return KingdomRulers.RealmOf(person) is { } realm && UnityEngine.Random.value < Rules.king_seized && RoyalCaptivity.Seize(realm, captor);
        City home = CityLeaders.CityOf(person);
        if (home != null && home.kingdom != kingdom) home = null;
        bool kin = Kin(kingdom, person.Identity);
        if (home == null && !kin || Held(person.Identity)) return false;
        long income = 0L;
        if (home != null)
            income = (long)(StateDebtSystem.AnnualStableIncome(kingdom) * (double)CityPopulationSystem.Households(home) / Math.Max(1, CityPopulationSystem.Households(kingdom)));
        City jail = captor.capital ?? field;
        var captive = new NobleCaptive
        {
            person = person.Identity.id, name = person.Name, holder = captor.id, held_at = jail?.id ?? -1L, victor = victor.Identity?.id ?? -1L,
            home = home?.id ?? -1L, since = Now, due = Rules.Price(person.Renown, income, kingdom.IsHeir(person.Identity))
        };
        (kingdom.GetOrCreate().noble_captives ??= new List<NobleCaptive>()).Add(captive);
        person.Identity.captive_of = captor.id;
        CorpsSystem.LoseGeneral(person);
        if (victor.Alive) PersonalTieSystem.MakeRivals(person, victor, PersonalTieSystem.CauseCaptured);
        Tell(kingdom, person, "ransom_taken", field?.GetCityName() ?? "", person.Name, captor.GetKingdomName(), MoneyDisplay.Format(captive.due));
        return true;
    }

    // 本该阵前斩杀的，几成手下留情，生擒了索赎
    public static bool Spare(Kingdom kingdom, PersonView person, Kingdom captor, City field, PersonView victor) =>
        Applies(kingdom) && UnityEngine.Random.value < Rules.spare && Capture(kingdom, person, captor, field, victor);

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom) || Captives(kingdom) is not { Count: > 0 } list) continue;
            foreach (NobleCaptive captive in list.ToList())
                try
                {
                    if (Step(kingdom, captive)) Release(list, captive);
                }
                catch (Exception exception)
                {
                    Release(list, captive);
                    LogService.LogWarning($"[EmpireCraft][骑士] {captive.name} 的赎金结算失败: {exception}");
                }
            if (list.Count == 0) kingdom.GetOrCreate().noble_captives = null;
        }
    }

    // 国灭(KingdomPatch.removeData)：没人来赎的，各自脱身
    public static void Disband(Kingdom kingdom)
    {
        if (Captives(kingdom) is not { Count: > 0 } list) return;
        foreach (NobleCaptive captive in list.ToList()) Release(list, captive);
        kingdom.GetOrCreate().noble_captives = null;
    }

    private static void Release(List<NobleCaptive> list, NobleCaptive captive)
    {
        list.Remove(captive);
        if (SpecificClanManager.getPerson(captive.person) is { } person) person.captive_of = -1L;
    }

    // 返回 true：这一位了结了
    private static bool Step(Kingdom kingdom, NobleCaptive captive)
    {
        PersonalClanIdentity identity = SpecificClanManager.getPerson(captive.person);
        PersonView person = PersonView.Of(identity);
        Kingdom holder = Realm(captive.holder);
        // 人没了、关他的国亡了、做了君主：不用赎了
        if (identity == null || !person.Alive || holder == null || person.IsKing) return true;
        City home = CityOf(captive.home);
        if (home?.kingdom != kingdom) home = null;
        (long city, long realm) = Rules.Pay(captive.due - captive.paid, home?.GetMoney() ?? 0L, TreasurySystem.Enabled(kingdom) ? kingdom.GetTreasuryBalance() : 0L, Kin(kingdom, identity));
        if (city > 0L) home.SubMoney((int)city, TreasuryCategory.Reparations);
        if (realm > 0L) kingdom.SubMoney((int)Math.Min(int.MaxValue, realm), TreasuryCategory.Reparations);
        long paid = city + realm;
        if (paid > 0L)
        {
            PersonView victor = PersonView.Of(SpecificClanManager.getPerson(captive.victor));
            long state = victor.Alive ? (long)(paid * (double)Rules.captor_share) : paid;
            holder.AddMoney((int)Math.Min(int.MaxValue, state), TreasuryCategory.Reparations);
            if (paid > state) victor.AddMoney((int)Math.Min(int.MaxValue, paid - state));
            captive.paid += paid;
        }
        string name = kingdom.GetKingdomName();
        if (captive.paid >= captive.due)
        {
            Tell(kingdom, person, "ransom_paid", person.Name, holder.GetKingdomName(), MoneyDisplay.Format(captive.paid));
            return true;
        }
        int months = Date.getMonthsSince(captive.since);
        if (months <= 0 || months % 12 != 0) return false;
        if (UnityEngine.Random.value < Rules.escape)
        {
            Tell(kingdom, person, "ransom_escaped", person.Name, holder.GetKingdomName());
            return true;
        }
        int years = months / 12;
        if (years >= Rules.most_years)
        {
            if (UnityEngine.Random.value < Rules.die_unpaid)
            {
                Tell(kingdom, person, "ransom_died", person.Name, holder.GetKingdomName());
                FactionPeople.Execute(person, string.Format(LM.Get("death_cause_captivity"), holder.GetKingdomName()), default(PersonView));
            }
            else Tell(kingdom, person, "ransom_let_go", person.Name, holder.GetKingdomName());
            return true;
        }
        if (years >= Rules.replace_years && !captive.replaced && home != null && CityLeaders.CityOf(person) == home) captive.replaced = Replace(home, person);
        return false;
    }

    // 久赎不回：城里另立当家人，先儿子后兄弟
    private static bool Replace(City home, PersonView person)
    {
        PersonalClanIdentity self = person.Identity;
        PersonalClanIdentity next = SpecificClanManager.getChildren(self).Select(pair => pair.Item2).Concat(SpecificClanManager.GetSiblingsWithRelation(self).Select(pair => pair.Item2))
            .FirstOrDefault(kin => kin is { is_alive: true, disinherited: false, sex: ActorSex.Male } && kin.id != self.id && kin.age >= KinRoster.AdultAge && !Held(kin) &&
                                   !EmpireCraftKingdomBehCheckHeir.InJail(kin) && !KingdomRulers.IsRuler(PersonView.Of(kin)) && CityLeaders.CityOf(PersonView.Of(kin)) == null);
        if (next == null || CityLeaders.Seat(home) is not { } office || !office.Accepts(PersonView.Of(next))) return false;
        CityLeaders.Vacate(home);
        office.SetPerson(PersonView.Of(next));
        if (home.LeaderPerson().Identity?.id != next.id) return false;
        Tell(home.kingdom, PersonView.Of(next), "ransom_replaced", person.Name, home.GetCityName(), next.name);
        return true;
    }

    // 界面用：几人待赎、付了多少
    public static string Text(Kingdom kingdom) => Captives(kingdom) is not { Count: > 0 } list ? null :
        string.Format(LM.Get("ransom_status"), list.Count, MoneyDisplay.Format(list.Sum(captive => captive.paid)), MoneyDisplay.Format(list.Sum(captive => captive.due)));

    #endregion

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][骑士] {kingdom.GetKingdomName()}：{text}");
    }
}
