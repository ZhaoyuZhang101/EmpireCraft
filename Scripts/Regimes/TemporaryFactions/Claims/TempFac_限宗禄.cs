using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 限宗禄(宗禄吃到岁入的一成半以上才议，见 RoyalStipend)：宗禄减半(有个底)，供养宗室的厚待一并撤了；十五年一次
public class TempFac_限宗禄 : LateDynastyClaim<TempFac_限宗禄>
{
    public override int CooldownYears => 15;

    public override void Execute() => Run();

    protected override string Carry(Empire empire)
    {
        (float before, float after) = RoyalStipend.Cut(empire);
        return string.Format(LM.Get("claim_outcome_限宗禄_done"), Mathf.RoundToInt(after / Mathf.Max(0.01f, before) * 100f));
    }
}
