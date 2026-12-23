using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 骑士团在圣战打下的地上立国(用户 2026-12-23 "我怎么从来没看到过骑士领""按这两条改")：
//   · 以前战争一结束就要立：那时头一个骑士团还没成立，圣地若是真打下来的又早归了占领者，两头都错过，自然局里从没立成过；
//   · 现在告捷时先记一笔，等战后分配、割地都交割完(见 WarSettlement)再立：
//       圣地归了本教而不归教廷的，立在圣地；立不成的，或打的是异教边地的，立在打下的城里挨着异教最多的那座(原型条顿骑士团)；
//   · 驻地之外再分几座打下的邻城，都与驻地相连，免得成了飞地又被重分(见 RealmContinuity)；
//   · 占领者的都城、别的骑士团国的城、手机上亲自理政的君主的城都不动。
public static partial class PapacySystem
{
    private static List<long> RealmCities(Kingdom realm)
    {
        IEnumerable<Kingdom> members = realm.GetEmpire() is { } empire ? empire.kingdoms_hashset : new[] { realm };
        return members.Where(member => member?.data != null && !member.isRekt()).SelectMany(member => member.cities)
            .Where(city => city?.data != null).Select(city => city.data.id).ToList();
    }

    // 告捷：记下许给骑士团的地。holy：收复的圣地(归教廷的为空)
    private static void GrantCharter(Religion religion, War war, WarExtension.WarExtraData snapshot, City holy)
    {
        // 救援、讨伐异端打下的是同教或原主的地，不分
        if (snapshot.crusade_kind is not (CrusadeHolyLand or CrusadeInfidel) || IdleOrder(religion) == null) return;
        religion.GetOrCreate().OrderCharter = new KnightOrderCharter
        {
            war_id = war.data.id,
            at = World.world.getCurWorldTime(),
            holy_city = holy?.data?.id ?? -1L,
            infidel = ReligionSphere.Root(war.main_defender?.religion) != ReligionSphere.Root(religion),
            cities = snapshot.crusade_cities?.ToList() ?? new List<long>()
        };
    }

    public static void StepCharters()
    {
        foreach (Religion religion in World.world.religions.ToList())
        {
            if (religion?.data == null || religion.isRekt() || religion.GetOrCreate().OrderCharter is not { } charter) continue;
            try
            {
                if (Date.getYearsSince(charter.at) >= ReligionTenets.KnightOrders.charter_years) religion.GetOrCreate().OrderCharter = null;
                // 土地还没分完
                else if (!WarGoalSystem.Ceding && WarSettlement.All().All(item => item.war_id != charter.war_id) && Settle(religion, charter))
                    religion.GetOrCreate().OrderCharter = null;
            }
            catch (Exception exception)
            {
                religion.GetOrCreate().OrderCharter = null;
                LogService.LogWarning($"[EmpireCraft][骑士团] 分地立国失败: {exception.Message}");
            }
        }
    }

    // 能分给骑士团的：本教之国手里、不是都城的；教廷自己打下的也封得出去，别的骑士团国的不动
    private static bool Grantable(Religion religion, City city)
    {
        Kingdom holder = city?.kingdom;
        return city?.data != null && !city.isRekt() && holder?.data != null && !holder.isRekt() && !holder.wild && holder.religion == religion &&
               holder.capital != city && !IsOrderState(holder) && !Compatibility.AncientWarfareCompatibility.OwnsObject(city) &&
               !EmpireCraft.Scripts.Terminal.TerminalHost.Governs(holder);
    }

    private static int Heathens(Religion religion, City city) => city.neighbours_cities.Count(other => other?.kingdom?.data != null &&
        !other.kingdom.wild && other.kingdom.hasReligion() && ReligionSphere.Root(other.kingdom.religion) != ReligionSphere.Root(religion));

    // 了结了(立成或不必再等)返回 true
    private static bool Settle(Religion religion, KnightOrderCharter charter)
    {
        KnightOrderConfig rules = ReligionTenets.KnightOrders;
        if (IdleOrder(religion) == null) return true;
        List<City> taken = charter.cities.Select(id => World.world.cities.get(id))
            .Where(city => city?.kingdom?.data != null && !city.isRekt() && city.kingdom.religion == religion).ToList();
        City holy = charter.holy_city < 0L ? null : World.world.cities.get(charter.holy_city);
        City seat = Grantable(religion, holy) ? holy : null;
        if (seat == null)
        {
            List<City> marches = taken.Where(city => Grantable(religion, city) && rules.March(charter.infidel, taken.Count, Heathens(religion, city))).ToList();
            seat = marches.OrderByDescending(city => Heathens(religion, city)).ThenByDescending(CityPopulationSystem.Households).FirstOrDefault();
            if (seat == null || UnityEngine.Random.value >= rules.march_chance)
            {
                LogService.LogInfo($"[EmpireCraft][骑士团] {religion.name} 此战没有分地立国：对方原有 {charter.cities.Count} 城，打下 {taken.Count} 城，够格的边地 {marches.Count} 座");
                return true;
            }
        }
        if (!TryFoundOrderState(religion, seat, seat == holy ? "knight_order_state_history" : "knight_order_march_history")) return false;
        Kingdom state = seat.kingdom;
        if (OrderOf(state) == null) return true;
        // 一座一座往外接，保证与驻地相连
        for (int left = rules.Grant(taken.Count) - 1; left > 0; left--)
        {
            City next = taken.Where(city => city.kingdom != state && Grantable(religion, city) && city.neighbours_cities.Any(other => other?.kingdom == state))
                .OrderByDescending(city => Heathens(religion, city)).FirstOrDefault();
            if (next == null) break;
            next.joinAnotherKingdom(state);
        }
        LogService.LogInfo($"[EmpireCraft][骑士团] {state.GetKingdomName()} 立国，得 {state.cities.Count} 城，此战打下 {taken.Count} 城");
        return true;
    }
}
