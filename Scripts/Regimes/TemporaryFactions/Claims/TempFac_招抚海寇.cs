using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 招抚海寇(有海寇据着本朝的城才议，见 PirateSystem)：挑人最多的一股，肯受抚的人多带着据点安插一镇、船成本镇水师，
// 人少的船并进官军水师；三年一次
public class TempFac_招抚海寇 : LateDynastyClaim<TempFac_招抚海寇>
{
    public override int CooldownYears => 3;

    public override void Execute() => Run();

    protected override string Carry(Empire empire) => PirateSystem.Pacify(empire);
}
