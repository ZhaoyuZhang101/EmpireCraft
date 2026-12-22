using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 裁驿裁兵(国库吃紧才议，见 GarrisonMutiny)：驿站裁并、几年里养路钱打折，常备军从弱的裁起；被裁的人流落民间，民间起事更旺；十五年一次
public class TempFac_裁驿裁兵 : LateDynastyClaim<TempFac_裁驿裁兵>
{
    public override int CooldownYears => 15;

    public override void Execute() => Run();

    protected override string Carry(Empire empire)
    {
        (int corps, int men) = GarrisonMutiny.Cut(empire);
        return string.Format(LM.Get("claim_outcome_裁驿裁兵_done"), corps, men);
    }
}
