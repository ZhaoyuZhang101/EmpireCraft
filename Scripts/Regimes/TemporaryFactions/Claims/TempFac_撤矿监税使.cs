using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 撤矿监税使(外朝的议题，派着矿监税使时才议，见 MiningCommissioners)：撤回各城税监，商人怨望稍平；两年一次
public class TempFac_撤矿监税使 : LateDynastyClaim<TempFac_撤矿监税使>
{
    public override int CooldownYears => 2;

    public override void Execute() => Run();

    protected override string Carry(Empire empire) => MiningCommissioners.Recall(empire);
}
