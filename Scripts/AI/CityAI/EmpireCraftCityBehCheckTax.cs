using System;
using ai.behaviours;
using EmpireCraft.Scripts.AI.ActorAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;

namespace EmpireCraft.Scripts.AI.CityAI;

public class EmpireCraftCityBehCheckTax : GameAICityBase
{
    public override Type OriginalBeh => GetType();

    public override BehResult execute(City pCity)
    {
        if (!pCity.IsNeedToSubmitTax()) return BehResult.Continue;
        if (pCity.getLoyalty() <= 0)
        {
            if (TreasurySystem.Enabled(pCity))
            {
                EmpireCraftActorCheckTax.SettleCity(pCity);
                pCity.RecordTaxTime();
            }
            return BehResult.Continue;
        }
        var pTaxRate = pCity.kingdom.GetTaxRate();
        Kingdom pKingdom = pCity.kingdom;
        int money = Math.Max(0, pCity.GetMoney());
        int num = (int)(money * Math.Max(0d, Math.Min(1d, pTaxRate)));
        int gold = (int)((float)num * 0.1f);
        num -= gold;
        int corruptedMoney = 0;
        // 城主按品行改城的腐败率、算克扣(纯净地图下城主是城官职上的纯数据人，原版 City.leader 空着，按人算，见 CityLeaderBonus)
        PersonView leader = pCity.LeaderPerson();
        if (leader.Alive)
        {
            var corruptionValue = CityLeaderBonus.CorruptionValue(leader);
            CorruptionSystem.SettleYear(pCity, CityLeaderBonus.AnnualOfficeChange(leader, pKingdom, corruptionValue));
            corruptedMoney = (int)(num * Math.Max(0d, Math.Min(1d, corruptionValue / 2d)));
        }
        if (TreasurySystem.Enabled(pCity))
        {
            EmpireCraftActorCheckTax.SettleCity(pCity);
            pCity.RecordTaxTime();
            return BehResult.Continue;
        }
        int collected = (int)(num * Math.Max(0d, Math.Min(1d, 1d - pCity.GetCorruptionRate())));
        corruptedMoney = Math.Min(collected, corruptedMoney);
        if (corruptedMoney > 0 && leader.Alive)
        {
            leader.AddMoney(corruptedMoney);
            EmpireLawSystem.RecordCrime(leader, LawType.贪污, corruptedMoney);
        }
        pCity.SubMoney(collected);
        pKingdom.AddMoney(collected - corruptedMoney);
        pCity.addResourcesToRandomStockpile("gold", gold);
        pCity.RecordTaxTime();
        return BehResult.Continue;
    }
}
