using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 招抚流寇(有流寇势穷才议，见 Pacification)：挑兵最多的一股，肯受抚的兵强安插一镇、兵弱打散编进官军；三年一次
public class TempFac_招抚流寇 : LateDynastyClaim<TempFac_招抚流寇>
{
    public override int CooldownYears => 3;

    public override void Execute() => Run();

    protected override string Carry(Empire empire) => Pacification.Offer(empire);
}
