using System;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 末年诸事的对策奏议(限宗禄、整顿钱法、治河、裁驿裁兵，见 LateDynasty)共用的写法：到了要议的地步才能提(紧迫度大于 0，见 LateDynasty.Urgency)，
// 办成了照各自的结果写一句。Execute 仍由各类自己声明(见 TemporaryFactionExecutePatch：按具体类挂补丁，写在基类会挂几回)
public abstract class LateDynastyClaim<T> : TemporaryFaction where T : LateDynastyClaim<T>, new()
{
    public override TemporaryFaction Clone(FixedFaction faction)
    {
        var res = new T();
        res.Init(faction);
        res.ShowAsPlot = ShowAsPlot;
        res.Hide = Hide;
        res.Active = Active;
        res.canBePushByLocal = canBePushByLocal;
        return res;
    }

    protected abstract string Carry(Empire empire);

    protected void Run()
    {
        LogService.LogInfo($"执行{this.type}");
        Empire empire = GetEmpire();
        if (empire?.CoreKingdom != null) CompletionOutcome = Carry(empire);
        End();
    }

    public override bool CheckCondition()
    {
        Empire empire = GetEmpire();
        return empire?.CoreKingdom != null && OffCooldown() && LateDynasty.Urgency(empire, type) > 0f;
    }
}
