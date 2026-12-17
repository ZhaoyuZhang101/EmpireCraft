using System;
using System.Linq;
using ai.behaviours;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.GeneralSystems;

namespace EmpireCraft.Scripts.AI.CityAI;

public class EmpireCraftCityBehCheckReligion: GameAICityBase
{
    public override Type OriginalBeh => GetType();

    public override BehResult execute(City pCity)
    {
        if (!pCity.hasKingdom()) return BehResult.Continue;
        if (pCity.kingdom.IsInEmpire())  return BehResult.Continue;
        var culture = CultureService.GetMainCulture(pCity);
        if (!CultureService.IsValidCulture(culture)) culture = "Western";
        // 圣城神权自立：罗马一线(教会与王权分立的传统)；以前查文化配置的政体是不是封建，西方(古典城邦起步)漏了
        if (InstitutionSystem.GetCultureLine(culture) != "Roma") return BehResult.Continue;
        if (pCity.hasReligion())
        {
            Religion pReligion = pCity.getReligion();
            // 没有教阶的宗教、地方教会(同天下的本土小教)、分出去的教派没有教廷，圣城(中心)不神权自立(见 PapacySystem.HasSee)；
            // 教派占着圣地的，圣地照样(见 PapacySystem.Seats)
            if (PapacySystem.HolyCity(pReligion) == pCity && PapacySystem.HasSee(pReligion))
            {
                if (pCity.kingdom?.getReligion() != pReligion) return BehResult.Continue;
                // 圣城本就是一城之国的都城(创教之城多是城邦都城)：这国就是教廷所在，整国政教合一，封建化后即为教宗国。
                // 以前都城一律不管，圣城之国一直是世俗的城邦、公国，教宗国从来出不来；多城之国的都城不动，等本文化施行教权至上
                if (pCity.isCapitalCity())
                {
                    Regime seat = pCity.kingdom.GetRegime();
                    if (pCity.kingdom.cities.Count == 1 && seat?.options != null &&
                        seat.options.ContainsKey("option_religion_type") && seat.GetReligionLevel() < ReligionLevel.High)
                        seat.SetReligionLevel(ReligionLevel.High);
                    return BehResult.Continue;
                }
                // 圣城人心不稳(稳定低于起事线)才由神职自立，免得世俗国家无端丢城
                if (CityStabilitySystem.Effective(pCity) >= CityStabilityRules.RebellionThreshold) return BehResult.Continue;
                // 由城主出面自立。以前取城里第一个实体：无小人模式下可能是船或路过的要人，城里没有实体时直接抛异常。
                // 纯净地图下城主多是纯数据人(见 CityLeaders)：按人立国，不落成(见 KingdomFounding.Found)
                // 先问许不许自立(见 SecessionGate)：闸开着时立国开头就返回空，而上面几条都是持续状态，不必每轮都去挑人
                if (SecessionGate.Forbids()) return BehResult.Continue;
                PersonView theocrat = Theocrat(pCity);
                if (!theocrat.Exists) return BehResult.Continue;
                var kingdom = KingdomFounding.Found(pCity, theocrat, fit: TheocratFit);
                if (kingdom == null) return BehResult.Continue;
                Regime regime = kingdom.GetRegime();
                regime.SetReligionLevel(ReligionLevel.High);
                if (pCity.hasTitle())
                {
                    var cTitle = pCity.GetTitle();
                    // 冻结法理：城留在原法理。新立法理会把它搬出原法理、也就搬出了帝国法理，它若是法理首都，原法理连首都都换了
                    if (ModClass.KINGDOM_TITLE_FREEZE || cTitle.getCities().Count() == 1)
                    {
                        return BehResult.Continue;
                    }
                }
                KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.newKingdomTitle(pCity);
                if (title == null) return BehResult.Continue;
                pCity.kingdom?.SetMainTitle(title);
                // 头衔按人记(见 TitleHolders)：新君没有实体也记到他名下
                if (pCity.kingdom != null) TitleHolders.Grant(pCity.kingdom.RulerPerson(), title);
            }
        }
        return BehResult.Continue;
    }

    // 城主这个人(纯数据的不落成，按人筛，见 KingdomFounding.Leader)；城主不合用取城里一位合用的实体
    private static PersonView Theocrat(City city)
    {
        PersonView leader = KingdomFounding.Leader(city);
        if (leader.Exists && (leader.Body == null || TheocratFit(leader.Body))) return leader;
        Actor local = city.units?.FirstOrDefault(TheocratFit);
        return local == null ? default : PersonView.Of(local);
    }

    private static bool TheocratFit(Actor actor) => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
                                                    !actor.IsRulerPerson() && !CityPopulationSystem.IsVehicle(actor);
}
