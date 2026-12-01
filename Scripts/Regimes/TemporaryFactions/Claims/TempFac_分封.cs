using System.Collections.Generic;
using System.Linq;
using System;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

public class TempFac_分封 : TemporaryFaction
{
    public override TemporaryFaction Clone(FixedFaction faction)
    {
        var res = new TempFac_分封();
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
        Actor actor = GetActorTarget();
        Empire empire = GetEmpire();
        EnfeoffmentHelper.TryEnfeoffActor(empire, actor, 10);
        End();
    }

    public override bool CheckContinue()
    {
        Empire empire = GetEmpire();
        Kingdom coreKingdom = empire?.CoreKingdom;
        Regime regime = coreKingdom?.GetRegime();
        if (empire == null || coreKingdom == null || coreKingdom.isRekt() || regime == null ||
            regime.enfeoff_virtual_only) return false;
        if (ShowAsPlot && (empire.Emperor == null || empire.Emperor.isRekt())) return false;
        if (!base.CheckContinue()) return false;
        return EnfeoffmentHelper.IsEligibleSibling(GetActorTarget(), empire) &&
            EnfeoffmentHelper.FindEnfeoffableCity(empire, EmpireCoreManager.Get(empire)) != null;
    }

    public override bool CheckCondition() => TargetReady() && PickRuleTarget();

    // 谁能当目标、朝廷自己怎么挑写在 ClaimRules.json 的 target(见 ClaimTargetRules，政体编辑器的决议页可改)；这里只留决议自己的前提
    protected override bool TargetReady()
    {
        Empire empire = GetEmpire();
        if (empire == null || empire.CoreKingdom == null) return false;
        Regime regime = empire.CoreKingdom.GetRegime();
        if (regime == null || regime.enfeoff_virtual_only) return false;
        return EnfeoffmentHelper.FindEnfeoffableCity(empire, EmpireCoreManager.Get(empire)) != null;
    }

    // 朝廷自己挑：皇帝的兄弟里按长幼取一位够资格的(族谱里的虚拟兄弟会落成实体，见 EnfeoffmentHelper)
    protected override bool PickBuiltinTarget()
    {
        // 选目标窗口里只是看看(标朝廷会挑谁、判能不能递上去)：不落成，照目标名单取头一位能选的——地图上的兄弟与下面挑的是同一位；
        // 虚拟兄弟记名单上的编号(没有实体，递不上去)，真交付时走下面再落成(见 ClaimTargetRules.Previewing)
        if (GeneralSystems.ClaimTargetRules.Previewing)
        {
            GeneralSystems.ClaimTargetOption first = GeneralSystems.ClaimTargetRules.Options(this).FirstOrDefault(option => option.Selectable);
            if (first == null || first.Unrealized && !GeneralSystems.CityPopulationSystem.AbstractPopulationEnabled) return false;
            SwapTarget(first);
            return true;
        }
        Actor candidate = EnfeoffmentHelper.FindEnfeoffmentCandidate(GetEmpire());
        if (candidate == null) return false;
        SetActorTarget(candidate);
        return true;
    }
}
