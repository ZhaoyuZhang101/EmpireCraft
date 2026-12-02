using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.services;
using EmpireCraft.Scripts.Layer;
namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

public class TempFac_设置行政区 : TemporaryFaction
{
    // 设治经费：每座城两份(见 ClaimTuning)
    public override int Budget => EmpireCraft.Scripts.GeneralSystems.ClaimTuning.Cost(GetEmpire(), type) *
                                  global::System.Math.Max(1, GetTitleTarget()?.city_list?.Count() ?? 1);

    public override TemporaryFaction Clone(FixedFaction faction)
    {
        var res = new TempFac_设置行政区();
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
        KingdomTitle title = GetTitleTarget();
        if (title != null&&title.title_capital!=empire.CoreKingdom.capital)
        {
            Kingdom k = null;
            try
            {
                // 纯净地图下帝国里多半没有合用的实体(以前 First() 抛异常，设不成)：君主改纯数据的世界里不传人，
                // 由法理首府的城主这个人或记一位新人主政，不落成(见 KingdomFounding)
                var king = empire.getUnits().ToList().FindAll(a => !a.IsRulerPerson() && a.isAdult() && a.isUnitFitToRule())
                    .FirstOrDefault();
                if (king != null || KingdomFounding.Available(title.title_capital))
                {
                    // 设行政区：受命立国，不许自立的闸放行(见 SecessionGate)
                    k = SecessionGate.Sanctioned(() => title.title_capital.makeOwnKingdom(king));
                    empire.AddMandate(10);
                }
            }
            catch
            {
                LogService.LogInfo("设置行政区失败");
                End();
                return;
            }

            if (k != null)
            {
                k.SetRegimeType(empire.CoreKingdom?.GetRegime()?.type??RegimeType.LvLing);
                k.LoadRegime();
                Regime regime = k.GetRegime();
                regime.SetAllowDiplomacy(false);
                regime.SetLeaderSelectMethod(LeaderSelectMethod.Exam);
                foreach (var c in title.city_list)
                {
                    if (c==title.title_capital) continue;
                    c.joinAnotherKingdom(k);
                }
                empire.join(k, pForce:true);
                k.RemoveMainTitle();
                k.SetAdministrativeTitle(title);
                EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(k);
            }
        }
        CountDown = 2;
        End();
    }

    public override bool CheckCondition()
    {
        if (!TargetReady() || !PickRuleTarget()) return false;
        Acc = 30;
        return true;
    }

    protected override bool TargetReady()
    {
        Empire empire = GetEmpire();
        // 候选是皇帝名下的法理头衔(按人认，皇帝没有实体也有，见 TitleHolders)
        return empire?.CoreKingdom != null && empire.HasEmperorPerson();
    }

    // 候选：皇帝名下、朝廷自己管着、首府不是京师的法理头衔
    public override List<ClaimTargetOption> BuiltinCandidates()
    {
        var result = new List<ClaimTargetOption>();
        Empire empire = GetEmpire();
        if (empire?.CoreKingdom == null || !empire.HasEmperorPerson()) return result;
        foreach (long id in TitleHolders.Titles(empire.EmperorPerson).ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(id);
            if (title?.data == null || title.isRekt() || title.title_capital == null || title.title_capital.isRekt() ||
                title.control_kingdom != empire.CoreKingdom || title.title_capital == empire.CoreKingdom.capital) continue;
            ClaimTargetOption option = ClaimTargetOption.Of(title);
            option.Figure = string.Format(LM.Get("claim_target_cities"), title.city_list?.Count ?? 0);
            result.Add(option);
        }
        return result;
    }
}
