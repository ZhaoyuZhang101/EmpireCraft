using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 太后临朝(后党诉求，见 CliqueSystem)：幼主或庸弱、昏聩之君在位，太后在世时，后党请太后临朝称制——
// 太后声望大涨(幼主在位时由她辅政，见 Empire.UpdatePowerfulMinister)，外戚首领随之得势。
public class TempFac_太后临朝 : TemporaryFaction
{
    private const int DowagerRenown = 200, ChiefRenown = 80;

    public override TemporaryFaction Clone(FixedFaction faction)
    {
        var res = new TempFac_太后临朝();
        res.Init(faction);
        res.ShowAsPlot = ShowAsPlot;
        res.Hide = Hide;
        res.Active = Active;
        res.canBePushByLocal = canBePushByLocal;
        return res;
    }

    public override void Execute()
    {
        LogService.LogInfo($"执行{this.type}");
        Empire empire = GetEmpire();
        // 太后、外戚首领按人物视图认(没有实体的名望记进族谱)，不落成
        PersonView dowager = empire != null ? empire.EmpressDowagerPerson() : default;
        if (dowager.Alive)
        {
            dowager.AddRenown(DowagerRenown);
            ConsortKinSystem.ChiefPerson(empire).AddRenown(ChiefRenown);
            CompletionOutcome = string.Format(GeneralSystems.CultureDoctrines.Text("claim_outcome_太后临朝_regent", GetEmpire()), dowager.Name);
        }
        End();
    }

    public override bool CheckCondition()
    {
        Empire empire = GetEmpire();
        // 皇帝按人读(没有实体的幼主、庸主一样会有太后临朝，见 KingdomRulers)
        PersonView emperor = empire != null ? empire.EmperorPerson : default;
        PersonView dowager = empire != null ? empire.EmpressDowagerPerson() : default;
        if (!emperor.Alive || !dowager.Alive) return false;
        if (empire.data.powerful_minister_is_empress_dowager && dowager.Body != null &&
            empire.data.powerful_minister_id == dowager.Body.id) return false;
        return !emperor.Adult || RulerQualitySystem.Of(emperor) is RulerQualitySystem.Grade.Weak or RulerQualitySystem.Grade.Fatuous;
    }
}
