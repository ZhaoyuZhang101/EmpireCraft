using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 整顿钱法(钱法败坏到三成以上才议，见 CoinageSystem)：花岁入的几成收兑劣钱，败坏去掉大半；十年一次
public class TempFac_整顿钱法 : LateDynastyClaim<TempFac_整顿钱法>
{
    public override int CooldownYears => 10;

    public override void Execute() => Run();

    protected override string Carry(Empire empire)
    {
        (float before, float after, int cost) = CoinageSystem.Reform(empire);
        return string.Format(LM.Get("claim_outcome_整顿钱法_done"), Mathf.RoundToInt(before * 100f), Mathf.RoundToInt(after * 100f), cost);
    }
}
