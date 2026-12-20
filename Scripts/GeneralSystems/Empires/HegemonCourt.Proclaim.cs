using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 区域霸主称帝(用户 2026-12-20 "一个是区域霸主称帝一个是篡位称帝""当然取决于皇帝在谁手上""称帝的门槛可以定高点"
// "称帝算法可以把法理亲疏考虑进去")：挟着天子的那一方走篡位(见 Throne)；别的强镇不去争天子，脱离朝廷就地称帝。
//   · 门槛：成局满几年、至少几城；国力压得住当权者(没人挟制时是朝廷)连同接壤各镇合计；
//   · 据有一方(法理亲疏)：起家那块法理与它的同系各块(见 TitleImportanceSystem.Rank)里占够几成城，自家的城又大多在这一片里——
//     东拼西凑、散在几处的不算一方之主；
//   · 越强、同系占得越全，这一年动手的机会越大(见 HegemonRules.ProclaimChance)。一年至多一家；
//   · 称了帝的照主法理所在算僭越(见 EmpireFormationService.Proclaim)，权臣照旧可以号召诸镇讨伐(见 Crusade)，
//     它也就是那一片的区域霸主(见 UnificationSystem.CrownHegemon)；
//   · 篡位后起兵不奉新朝、又没有前朝宗室可奉的各镇，据有一方的就地称帝(见 Rise)
public static partial class HegemonCourt
{
    private static bool Proclaim(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        if (SecessionGate.Forbids() || EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled()) return false;
        int years = YearsSince(empire.data.warlord_era_at);
        if (years < Rules.proclaim_years) return false;
        double keeper = holder != null ? Power(Bloc(empire, holder)) : Alive(empire.CoreKingdom) ? empire.CoreKingdom.GetNationalPower() : 0d;
        foreach (var entry in blocs.OrderByDescending(entry => entry.power).ToList())
        {
            if (holder != null && entry.bloc.Contains(holder)) continue;
            int cities = entry.bloc.Sum(member => member.cities?.Count ?? 0);
            PersonView ruler = entry.seat.RulerPerson();
            if (cities < Rules.proclaim_cities || !ruler.Alive || !ruler.Adult || entry.seat.IsCountingSelfPlot() ||
                !EmpireFormationService.HasImperialRule(entry.seat)) continue;
            double near = blocs.Where(other => other.seat != entry.seat && (holder == null || !other.bloc.Contains(holder)) &&
                                               other.bloc.Any(member => Borders(entry.bloc, member))).Sum(other => other.power);
            (float held, float within) = KinHold(entry.bloc);
            float chance = Rules.ProclaimChance(years, cities, entry.power, keeper + near, held, within);
            if (chance <= 0f || UnityEngine.Random.value >= chance) continue;
            string before = entry.seat.GetKingdomName();
            Kingdom lord = Found(empire, entry.bloc);
            if (lord == null) continue;
            Crown(empire, lord, before, held, $"国力是当权者连同邻镇的{entry.power / Math.Max(1d, keeper + near):0.0}倍");
            UpheavalGuard.Mark(empire, "区域霸主称帝", detail: before);
            return true;
        }
        return false;
    }

    // 已脱离朝廷的一镇自立为帝。没成的照旧是独立的镇
    private static bool Crown(Empire court, Kingdom lord, string before, float held, string why)
    {
        PersonView ruler = lord.RulerPerson();
        string rulerName = ruler.Name;
        Empire crowned = EmpireFormationService.Proclaim(lord, EmpireFormationRoute.Hegemony);
        if (crowned == null)
        {
            LogService.LogInfo($"{Tag} {before} {why}，脱离{court.GetEmpireName()}后称帝不成，仍自成一方");
            return false;
        }
        lord.GetOrCreate().hegemon_exile = false;
        UnificationSystem.CrownHegemon(crowned.CoreKingdom);
        Say(court, crowned.EmperorPerson, crowned.CoreKingdom, "hegemon_proclaim_history", true, rulerName, before, court.GetEmpireFullName(),
            crowned.GetEmpireFullName());
        LogService.LogInfo($"{Tag} {before} {why}，据起家那片同系法理 {held:P0}，称帝：{crowned.GetEmpireFullName()}");
        return true;
    }

    // 据有一方(法理亲疏)：起家那块法理与它的同系各块里，这一方占了几成城；这一方的城又有几成在这一片里。
    // 起家那块：主镇的主法理，没有就看都城所在(见 TitleImportanceSystem.Origin)
    private static (float held, float within) KinHold(List<Kingdom> bloc)
    {
        Kingdom seat = bloc.FirstOrDefault(Alive);
        KingdomTitle origin = TitleImportanceSystem.Origin(seat);
        if (origin == null) return (0f, 0f);
        var titles = new HashSet<KingdomTitle>(TitleImportanceSystem.Rank(origin));
        var ours = new HashSet<Kingdom>(bloc.Where(Alive));
        int total = 0, held = 0;
        foreach (KingdomTitle title in titles)
            foreach (City city in title.city_list)
            {
                if (city?.data == null || city.isRekt()) continue;
                total++;
                if (city.kingdom != null && ours.Contains(city.kingdom)) held++;
            }
        int own = 0, inside = 0;
        foreach (Kingdom member in ours)
            foreach (City city in member.cities ?? new List<City>())
            {
                if (city?.data == null || city.isRekt()) continue;
                own++;
                if (titles.Contains(city.GetTitle())) inside++;
            }
        return (total == 0 ? 0f : held / (float)total, own == 0 ? 0f : inside / (float)own);
    }
}
