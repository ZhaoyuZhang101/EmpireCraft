using System.Collections.Generic;
using System.Linq;
using System;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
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
    // 发起、上奏、议决都按族谱认人，真施行才落成(2026-12-01)：以前发起诉求(判条件挑目标)就把虚拟兄弟落成，
    // 议上几个月、最后没施行的也一直留在地图上
    public override bool DefersUnitTarget => true;

    public override void Execute()
    {
        LogService.LogInfo($"执行{this.type}");
        Empire empire = GetEmpire();
        // 这就封：目标还没落成的这时落成，落成后照实体复核(IsEligibleSibling)，不合格的当场并回人口；封不成的也并回
        PersonView target = UnitTargetPerson();
        Actor actor = target.Body;
        bool realized = false;
        // 君主改纯数据的帝国里按人受封、立国，不落成(见 EnfeoffmentHelper.TryEnfeoffPerson)
        if (actor == null && empire != null && KingdomRulers.DataMode(empire.CoreKingdom))
        {
            EnfeoffmentHelper.TryEnfeoffPerson(empire, target, 10);
            End();
            return;
        }
        if (actor == null && KinRoster.Virtual(target.Identity) && EnfeoffmentHelper.IsEligibleSibling(target, empire))

        {
            actor = KinRoster.RealizeFirst(new[] { target.Identity }, candidate => EnfeoffmentHelper.IsEligibleSibling(candidate, empire), 1);
            realized = actor != null;
            // 落成换了编号：目标改记实体(施行日志按它取名)
            if (realized) SetActorTarget(actor);
        }
        if (!EnfeoffmentHelper.TryEnfeoffActor(empire, actor, 10) && realized) VirtualGenealogySystem.Unrealize(actor);
        End();
    }

    public override bool CheckContinue()
    {
        Empire empire = GetEmpire();
        Kingdom coreKingdom = empire?.CoreKingdom;
        Regime regime = coreKingdom?.GetRegime();
        if (empire == null || coreKingdom == null || coreKingdom.isRekt() || regime == null ||
            regime.enfeoff_virtual_only) return false;
        if (ShowAsPlot && !empire.HasEmperorPerson()) return false;
        if (!base.CheckContinue()) return false;
        // 目标还没落成的按族谱判(见 DefersUnitTarget)
        return EnfeoffmentHelper.IsEligibleSibling(UnitTargetPerson(), empire) &&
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

    // 朝廷自己挑：皇帝的兄弟里按长幼取一位够资格的；族谱里的虚拟兄弟不落成，记他的编号，施行时才落成(见 Execute)
    protected override bool PickBuiltinTarget()
    {
        // 选目标窗口里只是看看(标朝廷会挑谁、判能不能递上去)：照目标名单取头一位能选的——地图上的兄弟与下面挑的是同一位
        if (GeneralSystems.ClaimTargetRules.Previewing)
        {
            GeneralSystems.ClaimTargetOption first = GeneralSystems.ClaimTargetRules.Options(this).FirstOrDefault(option => option.Selectable);
            if (first == null || first.Unrealized && !GeneralSystems.CityPopulationSystem.AbstractPopulationEnabled) return false;
            SwapTarget(first);
            return true;
        }
        PersonView candidate = EnfeoffmentHelper.EnfeoffmentCandidatePerson(GetEmpire());
        if (!candidate.Alive) return false;
        if (candidate.Body != null) SetActorTarget(candidate.Body);
        else
        {
            TargetType = MetaType.Unit;
            TargetID = candidate.Id;
        }
        return TargetID > 0;
    }
}
