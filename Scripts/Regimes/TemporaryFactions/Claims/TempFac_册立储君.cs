using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 册立储君(公共议题)：皇帝有两个以上可继位的子嗣时，派系请立本派属意的皇子为储君；一个都没有时从宗室诸王里请立。
// 属意的皇子：本派的皇子；没有本派皇子而现储君属于别派时，改立没有派系的年长皇子。
// 廷议时皇子所属派系支持、现储君所属派系反对(见 TargetStance)。立下后越过继承法次序(见 EmpireCraftKingdomBehCheckHeir)。
public class TempFac_册立储君 : TemporaryFaction
{
    public override TemporaryFaction Clone(FixedFaction faction)
    {
        var res = new TempFac_册立储君();
        res.Init(faction);
        res.ShowAsPlot = ShowAsPlot;
        res.Hide = Hide;
        res.Active = Active;
        res.canBePushByLocal = canBePushByLocal;
        return res;
    }

    // 发起、上奏、议决、施行都按人认，不落成(2026-12-01 立储不落成，即位才落成)：以前选定目标就把虚拟皇子落成，
    // 议上几个月、最后没施行的也一直留在地图上
    public override bool DefersUnitTarget => true;

    public override void Execute()
    {
        LogService.LogInfo($"执行{this.type}");
        Empire empire = GetEmpire();
        PersonView heir = UnitTargetPerson();
        Kingdom core = empire?.CoreKingdom;
        // 还在储君人选里(地图上的照实体判，虚拟皇子按族谱判)：钦定并立为储君，没有实体的只记族谱身份
        if (core != null && heir.Alive && IsCandidate(core, heir))
        {
            core.DesignateHeir(heir);
            core.SetHeir(heir);
            CompletionOutcome = string.Format(LM.Get("claim_outcome_册立储君_named"), heir.Name);
        }
        End();
    }

    private static bool IsCandidate(Kingdom core, PersonView person) =>
        EmpireCraftKingdomBehCheckHeir.DesignationPool(core).Any(candidate =>
            person.Body != null ? candidate.Body == person.Body : candidate.Identity != null && candidate.Identity.id == person.Identity?.id);

    public override bool CheckCondition() => TargetReady() && PickRuleTarget();

    // 谁能当目标、朝廷自己怎么挑写在 ClaimRules.json 的 target(见 ClaimTargetRules，政体编辑器的决议页可改)；这里只留决议自己的前提
    protected override bool TargetReady()
    {
        Empire empire = GetEmpire();
        Kingdom core = empire?.CoreKingdom;
        Regime regime = core?.GetRegime();
        if (core == null || regime == null || GetFaction() == null || !empire.HasEmperorPerson() ||
            regime.GetLeaderSelectMethod() != LeaderSelectMethod.Succession ||
            regime.GetSuccessionLaw() == SuccessionLawType.强者继承法) return false;
        // 秘密立储：储君由皇帝暗定，朝臣无从议立(见 LateImperialSystem)
        if (LateImperialSystem.SecretSuccession(core)) return false;
        // 连虚拟皇子一起数(纯净地图下皇子多不在地图上)；挑目标时才落成(见 ClaimTargetRules heir_candidates)
        // 没有可继位的子嗣：从宗室诸王里议立，有人选就议(见 DesignationPool)；已经钦定了人的不重议
        int children = EmpireCraftKingdomBehCheckHeir.HeirCandidateCount(core);
        return children >= 2 || children == 0 && !core.HasDesignatedHeir() && EmpireCraftKingdomBehCheckHeir.DesignationPool(core).Count > 0;
    }

    // 立的是哪一派的皇子：皇子所属派系 +15，被换下的储君所属派系 -12。按人物视图认人：没有实体的皇子、储君不在派系里
    // (并回人口时离了派系)，照没有派系的算
    public override float TargetStance(FixedFaction faction)
    {
        PersonView heir = UnitTargetPerson();
        if (!heir.Alive || faction == null) return 0f;
        float stance = heir.Body?.GetFaction() == faction ? 15f : 0f;
        Kingdom core = GetEmpire()?.CoreKingdom;
        PersonView current = core != null ? core.GetHeirPerson() : default;
        bool same = heir.Identity != null ? current.Identity?.id == heir.Identity.id : current.Body == heir.Body;
        if (current.Body != null && !same && current.Body.GetFaction() == faction) stance -= 12f;
        return stance;
    }
}
