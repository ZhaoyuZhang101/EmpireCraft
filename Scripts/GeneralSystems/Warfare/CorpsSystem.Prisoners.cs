using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 俘虏处置(用户 2026-12-30)：被围投降的军以前三成整支编入敌军、七成死六成散四成，敌国拿它没有别的办法。现在除了战死、逃散的，
// 剩下的一半落在敌手，照敌国君主的性情与文化处置——
//   · 收编：编成敌国的一支军(见 CaptureCorps)，同文化的才多；
//   · 遣返：当场放回乡，待降兵的名声大好；
//   · 赎回：关着等本国出钱，国库拿得出就赎回去，一年没赎的改充劳役；叛军、没钱的不等；
//   · 充劳役：在都城做工，每月给国库挣一点，也死一点；行奴隶制的国家直接没为奴。
// 打完仗(两边不再交战)关着的一律换回；本国亡了、关太久的就地落户；关押的国亡了，人回原籍。
// 名声好的，被围的敌军更肯降；名声坏的，宁死不降(见 EncirclementSystem.TrySurrender)。数值在 TroopRules.json
public static partial class CorpsSystem
{
    public static float CaptiveFame(Kingdom kingdom) => kingdom?.data == null ? 0f : kingdom.GetOrCreate().captive_fame;

    // 处置投降的一支军，返回怎么处置的；null = 照旧法(佣兵、骑士团，或关了这条规则)
    internal static string TakePrisoners(Kingdom from, CorpsData corps, Kingdom captor)
    {
        TroopRules rules = TroopRules.Config;
        if (!rules.use_prisoners || corps == null || corps.order_id >= 0 || corps.militia || captor?.data == null || captor.isRekt() ||
            captor.capital?.data == null || captor.capital.isRekt()) return null;
        float men = corps.strength, keep = Mathf.Clamp01(1f - rules.captive_fallen - rules.captive_scatter);
        string fate = Fate(from, captor, men * keep);
        // 来源账比兵力多的按兵力算
        float total = LegionPopulationRules.Total(corps.population), real = total > men && total > 0f ? men / total : 1f;
        List<LegionPopulationContribution> origins = corps.population.Where(origin => origin != null && origin.size > 0f).ToList();
        foreach (LegionPopulationContribution origin in origins) ReturnHome(from, corps, origin, origin.size * real * rules.captive_scatter);
        ClearFeats(corps);
        if (fate == "enlist")
        {
            Casualties(corps, men * (1f - keep));
            CaptureCorps(from, corps, captor);
        }
        else
        {
            if (fate == "release")
                foreach (LegionPopulationContribution origin in origins) ReturnHome(from, corps, origin, origin.size * real * keep);
            else
            {
                var lot = new PrisonerLot { owner = from.id, owner_name = from.GetKingdomName(), men = men * keep, since = World.world.getCurWorldTime(), fate = fate };
                foreach (LegionPopulationContribution origin in origins) Pool(lot.origins, origin, origin.size * real * keep);
                if (fate == "labour" && SlaverySystem.Practices(captor))
                {
                    Settle(lot, captor.capital, SocialClass.Slave);
                    fate = "slave";
                }
                else (captor.GetOrCreate().prisoners ??= new List<PrisonerLot>()).Add(lot);
            }
            corps.population.Clear();
            corps.strength = 0f;
            Disband(from, corps);
        }
        CityPopulationSystem.InvalidateHouseholdCaches();
        var data = captor.GetOrCreate();
        data.captive_fame = rules.Fame(data.captive_fame, fate == "slave" ? "labour" : fate);
        if (fate != "enlist") Tell(from, captor, "prisoner_log_" + fate, captor.GetKingdomName(), from.GetKingdomName(), ShortStrength(men * keep));
        return fate;
    }

    private static string Fate(Kingdom from, Kingdom captor, float men)
    {
        TroopRules rules = TroopRules.Config;
        PersonView ruler = captor.RulerPerson();
        string culture = CultureService.GetRealmCulture(captor);
        Dictionary<string, float> fates = rules.Fates(ruler.Alive ? RulerTemper.GradeOf(captor, ruler) : "Average", CultureDoctrines.SetOf(culture),
            culture == CultureService.GetRealmCulture(from), ModernStability.IsModern(captor), true, !Insurgent(from) && Affords(from, men));
        return TroopRules.Pick(fates, Random.value);
    }

    private static bool Affords(Kingdom kingdom, float men) => TreasurySystem.Enabled(kingdom) &&
        kingdom.GetTreasuryBalance() >= men * TroopRules.Config.ransom_price * TroopRules.Config.ransom_afford;

    private static void Tell(Kingdom one, Kingdom two, string key, params object[] with)
    {
        string text = string.Format(LM.Get(key), with);
        FrontSystem.Log(one, text);
        if (two != one) FrontSystem.Log(two, text);
    }

    // 落户在一座城里
    private static void Settle(PrisonerLot lot, City city, SocialClass kind)
    {
        foreach (LegionPopulationContribution origin in lot.origins)
            CityPopulationSystem.AddBackground(city, kind, origin.culture, origin.species, origin.ideology, origin.size);
        lot.origins.Clear();
        lot.men = 0f;
    }

    // 回原籍；老家的城没了的，还给原属国都城，国也没了的留在 fallback
    private static void SendHome(PrisonerLot lot, City fallback)
    {
        Kingdom owner = World.world.kingdoms.get(lot.owner);
        City seat = owner?.data != null && !owner.isRekt() && owner.capital?.data != null && !owner.capital.isRekt() ? owner.capital : fallback;
        foreach (LegionPopulationContribution origin in lot.origins)
        {
            City city = World.world.cities.get(origin.city_id) is City source && source.data != null && !source.isRekt() ? source : seat;
            if (city?.data == null || city.isRekt()) continue;
            CityPopulationSystem.AddBackground(city, origin.social_class == SocialClass.Army ? SocialClass.Peasant : origin.social_class,
                origin.culture, origin.species, origin.ideology, origin.size);
        }
        lot.origins.Clear();
        lot.men = 0f;
    }

    // 每月：放人、收赎、做工
    private static void TendPrisoners(Kingdom captor, int months)
    {
        var data = captor.GetOrCreate();
        TroopRules rules = TroopRules.Config;
        if (data.captive_fame != 0f)
        {
            data.captive_fame *= Mathf.Pow(1f - Mathf.Clamp01(rules.fame_fade), months);
            if (Mathf.Abs(data.captive_fame) < 0.5f) data.captive_fame = 0f;
        }
        if (data.prisoners is not { Count: > 0 } lots || captor.capital?.data == null || captor.capital.isRekt()) return;
        bool moved = false;
        double now = World.world.getCurWorldTime();
        foreach (PrisonerLot lot in lots)
        {
            Kingdom owner = World.world.kingdoms.get(lot.owner);
            int held = now >= lot.since ? Date.getMonthsSince(lot.since) : 0;
            string count = ShortStrength(lot.men);
            if (owner?.data == null || owner.isRekt() || owner == captor || held >= rules.labour_years * 12)
            {
                Settle(lot, captor.capital, SocialClass.Peasant);
                Tell(captor, captor, "prisoner_log_settled", captor.GetKingdomName(), lot.owner_name, count);
                moved = true;
                continue;
            }
            if (!FrontSystem.Hostile(captor, owner))
            {
                SendHome(lot, captor.capital);
                Tell(captor, owner, "prisoner_log_exchanged", captor.GetKingdomName(), owner.GetKingdomName(), count);
                moved = true;
                continue;
            }
            if (lot.fate == "ransom")
            {
                if (Affords(owner, lot.men))
                {
                    int price = Mathf.Max(1, Mathf.RoundToInt(lot.men * rules.ransom_price));
                    owner.SubMoney(price, TreasuryCategory.Diplomacy);
                    captor.AddMoney(price, TreasuryCategory.Diplomacy);
                    SendHome(lot, captor.capital);
                    Tell(captor, owner, "prisoner_log_ransomed", owner.GetKingdomName(), captor.GetKingdomName(), count, MoneyDisplay.Format(price));
                    moved = true;
                }
                else if (held >= rules.ransom_months)
                {
                    lot.fate = "labour";
                    Tell(captor, owner, "prisoner_log_labour", captor.GetKingdomName(), owner.GetKingdomName(), count);
                }
                continue;
            }
            int earned = Mathf.FloorToInt(lot.men * rules.labour_yield * months);
            if (earned > 0 && TreasurySystem.Enabled(captor)) captor.AddMoney(earned, TreasuryCategory.PublicEnterprise);
            float left = Mathf.Pow(1f - Mathf.Clamp01(rules.labour_die), months);
            lot.men *= left;
            foreach (LegionPopulationContribution origin in lot.origins) origin.size *= left;
        }
        lots.RemoveAll(lot => lot.men < 1f);
        if (lots.Count == 0) data.prisoners = null;
        if (moved) CityPopulationSystem.InvalidateHouseholdCaches();
    }

    // 关押的国亡了(KingdomPatch)：人回原籍
    public static void FreePrisoners(Kingdom captor)
    {
        if (captor?.data == null || captor.GetOrCreate().prisoners is not { Count: > 0 } lots) return;
        foreach (PrisonerLot lot in lots) SendHome(lot, null);
        captor.GetOrCreate().prisoners = null;
        CityPopulationSystem.InvalidateHouseholdCaches();
    }

    // 军事页：关着谁家的、怎么处置
    public static float Prisoners(Kingdom kingdom) => kingdom?.data == null ? 0f : kingdom.GetOrCreate().prisoners?.Sum(lot => lot.men) ?? 0f;

    public static IEnumerable<string> PrisonerLines(Kingdom kingdom) => kingdom?.data == null || kingdom.GetOrCreate().prisoners is not { } lots
        ? Enumerable.Empty<string>()
        : lots.GroupBy(lot => (lot.owner, lot.owner_name, lot.fate)).OrderByDescending(group => group.Sum(lot => lot.men))
            .Select(group => string.Format(LM.Get("mil_prisoners_" + group.Key.fate), group.Key.owner_name, ShortStrength(group.Sum(lot => lot.men))));
}
