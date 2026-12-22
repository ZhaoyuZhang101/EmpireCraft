using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 海禁(有海寇据着本朝的城才议，见 PirateSystem)：若干年里海寇难起难长，沿海贸易也少、商人怨望；与开放互市、通商减税相对
public class TempFac_海禁 : LateDynastyClaim<TempFac_海禁>
{
    public override int CooldownYears => 5;

    public override void Execute() => Run();

    protected override string Carry(Empire empire) => PirateSystem.Ban(empire);
}
