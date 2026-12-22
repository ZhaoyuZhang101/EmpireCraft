using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 治河(河堤坏到六成以下才议，见 DikeSystem)：河堤修复如新，沿河各城记大兴土木的工役；末世治河，民夫或就地起事；十年一次
public class TempFac_治河 : LateDynastyClaim<TempFac_治河>
{
    public override int CooldownYears => 10;

    public override void Execute() => Run();

    protected override string Carry(Empire empire)
    {
        (int cities, City rose) = DikeSystem.Works(empire);
        return rose == null
            ? string.Format(LM.Get("claim_outcome_治河_done"), cities)
            : string.Format(LM.Get("claim_outcome_治河_rose"), cities, rose.GetCityName());
    }
}
