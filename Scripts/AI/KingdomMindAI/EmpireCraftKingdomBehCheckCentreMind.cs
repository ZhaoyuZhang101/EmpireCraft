using System;
using ai.behaviours;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.AI.KingdomMindAI;

public class EmpireCraftKingdomBehCheckCentreMind: GameAIKingdomMindBase
{
    public override Type OriginalBeh => GetType();

    public override BehResult execute(Kingdom pKingdom)
    {
        if (!EmpireCraft.Scripts.GeneralSystems.KingdomRulers.HasRulerPerson(pKingdom)) return BehResult.Continue;
        var regime = pKingdom.GetRegime();
        var centreMind = regime?.CentreMind;
        if (centreMind == null) return BehResult.Continue;
        CorruptionSystem.TryYearlyCampaign(pKingdom);
        return BehResult.Continue;
    }

}
