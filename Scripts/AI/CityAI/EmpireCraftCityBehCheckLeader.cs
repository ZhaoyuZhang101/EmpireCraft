using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ai;
using ai.behaviours;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NCMS.Extensions;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.AI.CityAI;

public class EmpireCraftCityBehCheckLeader : GameAICityBase
{
    public override Type OriginalBeh => typeof(CityBehCheckLeader);
    public override BehResult execute(City pCity)
    {
        if (pCity.isNeutral()) return BehResult.Continue;
        // 纯净地图：城主是城官职上的纯数据人(见 CityLeaders)，城里一个实体都没有也照常补；成年、在押这些由官职复核管
        // (OfficeManager.ReviewVirtualHolders)，这里只记城主的族谱身份
        if (CityLeaders.DataMode(pCity))
        {
            PersonView leader = pCity.LeaderPerson();
            // 统着军的、等着起事的(以前按人选城主挑到的，见 OfficeSelector.SpokenFor)：卸去城主放回去，下面另补。
            // 带自己旗号出征的伯爵不卸(见 CorpsSystem.Banners)。
            // 剧本点名、名将而不统军的不卸——剧本让一部分名将坐镇本城(祖大寿守锦州)，旧档里分不出是剧本安排还是选官挑中的
            if (leader.Exists && !leader.IsKing &&
                (EmpireCraft.Scripts.GeneralSystems.CorpsSystem.IsGeneral(leader) && !EmpireCraft.Scripts.GeneralSystems.CorpsSystem.LeadsOwnBanner(leader) ||
                 EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsReserved(leader)))
            {
                CityLeaders.Vacate(pCity);
                leader = pCity.LeaderPerson();
            }
            if (leader.Exists) pCity.SetPersonalIdentity(leader.Identity);
            else CityPopulationSystem.EnsureLeader(pCity, spread: true);
            return BehResult.Continue;
        }
        if (!pCity.units.Any()) return BehResult.Continue;
        CheckLeaderClan(pCity);
        CheckFindLeader(pCity);
        return BehResult.Continue;
    }

    private void CheckLeaderClan(City pCity)
    {
        // 城主不能是小孩：已经在任的卸任，下面另选成年人(君主可以是幼主，但君主不兼城主)
        if (pCity.hasLeader() && !pCity.leader.isAdult() && !pCity.leader.IsRulerPerson()) pCity.removeLeader();
        if (pCity.hasLeader())
        {
            pCity.EndChoosingHeir();
            Actor leader = pCity.leader;
            leader.CheckSpecificClan();
            pCity.SetPersonalIdentity(leader?.GetPersonalIdentity());
        }
    }

    private async void CheckFindLeader(City pCity)
    {
        if (pCity.hasLeader()) return;
        OfficeObject office = pCity.GetOffice();
        if (office == null) return;
        office.meta_object = pCity;
        office.Select(pCity.kingdom, "城市");
    }

}