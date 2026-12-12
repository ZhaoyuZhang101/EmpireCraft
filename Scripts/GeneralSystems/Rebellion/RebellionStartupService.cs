using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.CityAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

public static class RebellionStartupService
{
    private const float MinMilitiaShare = 0.12f;
    private const float MaxMilitiaShare = 0.35f;
    private const int MinMilitia = 3;

    // 起事城市原先多是郡县，政体不许养兵、兵早被裁撤，起义时城里一个兵都没有；
    // 原版规则下没有守军的城市，任何一个敌兵进城十来秒就被收复，起义等于一冒头就被扑灭。
    // 起事时按民怨烈度(0~1)就地武装一部分成年居民为义军，并立刻组建军队。
    // 规模是守住本城、跟小股官军周旋的量级，真正的正规军压境仍然打不过。
    // cities：只在这些城征(叛军新得的城)；不给就是叛军的全部城
    public static int RaiseUprisingMilitia(Kingdom rebel, float fervor, IEnumerable<City> cities = null)
    {
        if (rebel == null || rebel.isRekt() || rebel.cities == null) return 0;
        float share = MinMilitiaShare + (MaxMilitiaShare - MinMilitiaShare) * Math.Max(0f, Math.Min(1f, fervor));
        // 分封制下的小乱：义军减半(见 PettyRebellion)
        if (PettyRebellion.IsPetty(rebel)) share *= 0.5f;
        int raised = 0;
        foreach (City city in (cities ?? rebel.cities).ToList())
        {
            if (city == null || city.isRekt() || city.units == null || city.kingdom != rebel) continue;
            // 无小人模式：城里几乎没有平民实体，从背景人口里武装义军(每个兵代表一支义军)
            if (CityPopulationSystem.AbstractPopulationEnabled)
            {
                int militia = Math.Max(MinMilitia, Math.Min(15,
                    (int)Math.Ceiling(CityPopulationSystem.Households(city) * share * 0.3f)));
                raised += CityPopulationSystem.RaiseMilitia(city, militia, share);
            }
            var candidates = city.units.Where(actor => actor != null && actor.isAlive() && actor.isAdult() &&
                                                       actor.kingdom == rebel && !actor.isWarrior() &&
                                                       !actor.IsRulerPerson() && !actor.IsCityLeaderPerson() &&
                                                       actor.equipment != null && actor.CanFoundCivKingdom())
                .OrderByDescending(actor => actor.stats["health"]).ToList();
            int adults = city.units.Count(actor => actor != null && actor.isAlive() && actor.isAdult());
            // 只补足到目标人数：已有守军的封国起兵时不会再额外叠加
            int garrison = city.units.Count(actor => actor != null && actor.isAlive() && actor.isWarrior());
            int target = Math.Min(candidates.Count,
                Math.Max(0, Math.Max(MinMilitia, (int)Math.Ceiling(adults * share)) - garrison));
            for (int i = 0; i < target; i++)
            {
                city.makeWarrior(candidates[i]);
                raised++;
            }
            city.checkArmyExistence();
            if (!city.hasArmy()) EmpireCraftCityBehCheckArmy.CreateNewArmy(city);
            // 立刻重新评估军队(不等下一个月)，并清掉起事前官军留下的占领进度
            CityExtension.CityExtraData cityData = city.GetOrCreate();
            if (cityData != null) cityData.last_army_check_ts = -1d;
            city.clearCapture();
        }
        return raised;
    }

    // 原版城市起事(DiplomacyHelpersRebellion.startRebellion)开的仗原国是攻方、起事的城是守方；模组的叛乱类战争都按叛军是攻方算
    // (战争名"某某自立之战"、集结期、律法论处叛军首领、停战时撤叛军名号)，以前平叛的一方反被叫成"某某自立之战"。
    // 开战当场对调两边：起事的一方攻、被叛的一方守，原版拉来随原国参战的盟友一起换到守方；发起人也改记叛军
    public static void PutRebelsOnAttack(War war, Kingdom rebel)
    {
        WarData data = war?.data;
        if (data == null || rebel?.data == null || !war.isDefender(rebel)) return;
        (data.list_attackers, data.list_defenders) = (data.list_defenders, data.list_attackers);
        (data.past_attackers, data.past_defenders) = (data.past_defenders, data.past_attackers);
        (data.died_attackers, data.died_defenders) = (data.died_defenders, data.died_attackers);
        (data.dead_attackers, data.dead_defenders) = (data.dead_defenders, data.dead_attackers);
        (data.main_attacker, data.main_defender) = (data.main_defender, data.main_attacker);
        war.prepare();
        Kingdom leader = war.main_attacker ?? rebel;
        PersonView ruler = leader.RulerPerson();
        data.started_by_kingdom_id = leader.id;
        data.started_by_kingdom_name = leader.data.name;
        data.started_by_actor_id = ruler.Id;
        data.started_by_actor_name = ruler.Name;
    }

    // 旧档里已经打反了的地方独立之仗(原版起事开的、守方是起事的叛军而攻方不是)：对调两边、按叛军重起名，
    // 把记错在平叛一方君主身上的自立之罪撤掉(见 LawEvents.NoteRebels)，叛军首领下次更新时重记
    public static void RepairReversed(War war)
    {
        if (war?.data == null || war.hasEnded() || war.getAsset() != WarTypeLibrary.rebellion ||
            war.GetEmpireWarType() != EmpireWarType.地方独立) return;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return;
        if (!defender.IsLocalRebelling() || attacker.IsLocalRebelling() || attacker.IsFactionRebelling()) return;
        string before = war.data.name;
        PutRebelsOnAttack(war, defender);
        if (!war.isMainAttacker(defender)) return;
        WarExtension.WarExtraData extra = war.GetOrCreate();
        if (extra.defiance_noted != null)
            foreach (Kingdom loyal in war.getDefenders().ToList())
            {
                PersonView ruler = loyal.RulerPerson();
                if (!ruler.Alive || !extra.defiance_noted.Remove(ruler.Id)) continue;
                var identity = ruler.Identity;
                if (identity != null) identity.law_secessions = Math.Max(0, identity.law_secessions - 1);
            }
        extra.rebel_leader_id = -1L;
        WarCatalog.ApplyName(war, force: extra.goal_named);
        NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][叛乱] {before}：攻守打反了(平叛的 {attacker.GetKingdomName()} 是攻方)，" +
                                                 $"改为 {defender.GetKingdomName()} 攻、{attacker.GetKingdomName()} 守，今称 {war.data.name}");
    }

    public static void RollbackCitySplit(City seat, Kingdom origin, Kingdom rebel)
    {
        if (seat == null || origin == null || rebel == null || origin.isRekt() || seat.kingdom != rebel) return;
        rebel.EndLocalRebelling();
        seat.joinAnotherKingdom(origin);
        if (seat.kingdom != origin) return;
        World.world.game_stats.data.citiesRebelled = Math.Max(0, World.world.game_stats.data.citiesRebelled - 1);
        World.world.map_stats.citiesRebelled = Math.Max(0, World.world.map_stats.citiesRebelled - 1);
    }
}
