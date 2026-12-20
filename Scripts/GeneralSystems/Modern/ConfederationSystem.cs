using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 邦联(用户 2026-12-20 选"只做宪法条款")：宪法「央地关系」第三档。
//   · 中央只分 confederal_tax 成税(联邦三成五、单一六成，见 TreasurySystem.TaxShares)；
//   · 成员自有军队(直辖成员也开兵，不再是邦联时收回)；
//   · 成员离心(ModernAutonomySystem 的打分)过 confederal_exit_score，每年按机会公决退出——和平离开，不开战、不投敌；
//   · 联邦制下在野党连着 confederal_streak 届控制多数省、合法性低于 confederal_legitimacy，修宪退成邦联(见 ProvincialPoliticsSystem)。
// 数值在 ModernRules.json government_form。
public static class ConfederationSystem
{
    private static GovernmentFormRules R => ModernRules.Config.government_form;

    public static int TaxPercent => R.confederal_tax;

    // 中央分走的税(余下归各成员)：单一制六成、联邦三成五、邦联见 confederal_tax
    public static int CentralPercent(ConstitutionTerritory? territory) => territory switch
    {
        ConstitutionTerritory.Federal => 35,
        ConstitutionTerritory.Confederal => R.confederal_tax,
        _ => 60
    };

    // 联邦退成邦联的门槛(在野党连着几届握多数省、合法性低于多少)
    public static int LoosenStreak => R.confederal_streak;
    public static int LoosenLegitimacy => R.confederal_legitimacy;

    public static bool IsConfederal(Empire empire) =>
        ConstitutionSystem.GetClauses(empire)?.territory == ConstitutionTerritory.Confederal;

    // 每年每个成员(ModernAutonomySystem.Step)：返回 true = 已公决退出，不再挪档
    public static bool StepMember(Empire empire, Kingdom core, Kingdom member, float score)
    {
        KingdomExtension.KingdomExtraData extra = member.GetOrCreate();
        bool confederal = IsConfederal(empire);
        Regimes.Regime regime = member.GetRegime();
        // 直辖成员开兵(整编收回过兵权的，邦联下再开)
        if (confederal && ModernAutonomySystem.Tier(member) == ModernAutonomySystem.Direct && regime != null &&
            (!extra.confederal_armed || !regime.IsAllowArmy()))
        {
            regime.SetAllowArmy(true);
            extra.confederal_armed = true;
        }
        else if (!confederal && extra.confederal_armed)
        {
            if (ModernAutonomySystem.Tier(member) == ModernAutonomySystem.Direct) regime?.SetAllowArmy(false);
            extra.confederal_armed = false;
        }
        if (!confederal || score < R.confederal_exit_score || UnityEngine.Random.value >= R.confederal_exit_chance) return false;
        if (UnificationSystem.InGrace(core) || SecessionGate.Forbids("邦联退出", empire.GetEmpireName())) return false;
        string name = member.GetKingdomFullName();
        empire.leave(member);
        extra.autonomy_tier = -1;
        extra.confederal_armed = false;
        EventRecorder.Record(empire, person: member.RulerPerson(), logKingdom: member,
            text: string.Format(LM.Get("confederation_exit_history"), name, empire.GetEmpireFullName()));
        return true;
    }

    // 联邦退成邦联：返回是否改了
    public static bool TryLoosen(Empire empire, int oppositionStreak)
    {
        if (oppositionStreak < R.confederal_streak || empire.Legitimacy >= R.confederal_legitimacy) return false;
        if (!ConstitutionSystem.AmendByGovernment(empire, ConstitutionSystem.ClauseTerritory,
                ConstitutionTerritory.Confederal.ToString(), "provinces")) return false;
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get("local_confederal_history"), empire.GetEmpireFullName()));
        return true;
    }
}
