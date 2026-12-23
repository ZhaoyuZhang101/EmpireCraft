using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 附编(用户 2026-12-16 选"帝国合营"，并进都督区)：成员国的小军随近处的大军行止，画成一块兵牌、一起攻守。
//   · 只记附在哪支军里(corps.attached_to)，军不过户：军籍、征兵、军饷、兵额都还在本国，本国自立、脱离时解除附编，兵自然跟着走；
//   · 谁附编：听调遣的成员国不足 attach_men 人的正规军，附到同一帝国里近处的大军；同一都督区的先归都督的大营，
//     太平时不论大小都去，打起仗来大军各守一段，只有小军还随营；
//   · 解除：本国有城受攻(回去守)、大军没了或出海、隔了海、两边一战一和、不再听调遣、奉了手令。
// 月初分派之前定好谁附谁(Plan)，附编的不再单独分派；各国分派完，照大军的任务、目标走(Follow)
public static class CorpsAttachment
{
    private static readonly Dictionary<long, (Kingdom kingdom, CorpsData corps)> ById = new();

    public static bool Attached(CorpsData corps) => corps != null && corps.attached_to >= 0;

    // 附在哪支军里(画兵牌、界面用)；没附编、大军没了为空
    public static (Kingdom kingdom, CorpsData corps) HostOf(CorpsData corps) =>
        Attached(corps) && ById.TryGetValue(corps.attached_to, out var host) && host.kingdom?.data != null && !host.kingdom.isRekt() &&
        host.corps.strength >= 1f ? host : default;

    public static void Reset() => ById.Clear();

    private static void Index()
    {
        ById.Clear();
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All()) ById[corps.id] = (kingdom, corps);
    }

    private static bool Movable(Kingdom kingdom, CorpsData corps) =>
        !corps.militia && !corps.manual && !corps.vanguard && corps.order_id < 0 && corps.parent_id < 0 && !corps.embarked &&
        !BorderPostSystem.Posted(corps) && !SuppressionSystem.InArmy(corps) && !ExpeditionSystem.InArmy(corps) && corps.pocket_months <= 0 && corps.strength >= 1f && !CorpsDirectOrders.Has(corps) && !PalaceArmySystem.Refuses(corps);

    private static bool Follows(Kingdom kingdom, Kingdom host) =>
        CommandAreaSystem.SameArea(kingdom, host) ||
        kingdom.GetEmpire() is Layer.Empire empire && empire == host.GetEmpire() && EmpirePeacePatch.Obeys(empire, kingdom) &&
        !CommandAreaSystem.Refuses(kingdom) && !CommandAreaSystem.Refuses(host);

    // threatened：有城正受敌军攻打的国
    public static void Plan(HashSet<Kingdom> threatened)
    {
        try
        {
            Index();
            CommandAreaSystem.Refresh();
            var byRealm = new Dictionary<Kingdom, List<(Kingdom kingdom, CorpsData corps)>>();
            foreach (var entry in ById.Values)
            {
                Kingdom realm = FrontSystem.Realm(entry.kingdom);
                if (entry.kingdom.GetEmpire() == null || realm == null) { entry.corps.attached_to = -1L; continue; }
                if (!byRealm.TryGetValue(realm, out var list)) byRealm[realm] = list = new();
                list.Add(entry);
            }
            foreach (var pair in byRealm) PlanRealm(pair.Value, threatened);
            // 平叛的大军并成一股，同一国的也并(见 SuppressionSystem)
            SuppressionSystem.Bind(id => ById.TryGetValue(id, out var entry) ? entry.corps : null);
            ExpeditionSystem.Bind(id => ById.TryGetValue(id, out var entry) ? entry.corps : null);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][附编] 分派失败: {exception}");
        }
    }

    // 并成一股：都附编到领头的一支，由它寻路、分派。lead 上月领头的；返回这个月领头的(没有为 -1)
    public static long Merge(List<CorpsData> group, long lead)
    {
        bool Leads(CorpsData corps) => corps.task != "retreat" && corps.org > FrontSystem.RetreatOrg && !corps.embarked && corps.pocket_months <= 0 && corps.parent_id < 0;
        CorpsData head = group.FirstOrDefault(corps => corps.id == lead && Leads(corps)) ??
                         group.Where(Leads).OrderByDescending(corps => corps.strength).ThenBy(corps => corps.id).FirstOrDefault();
        foreach (CorpsData corps in group)
            corps.attached_to = head != null && corps != head && !corps.embarked && corps.pocket_months <= 0 && !FrontSystem.InEngagement(corps) &&
                                CorpsSystem.SameLand(CorpsSystem.Zone(corps), CorpsSystem.Zone(head)) ? head.id : -1L;
        return head?.id ?? -1L;
    }

    private static void PlanRealm(List<(Kingdom kingdom, CorpsData corps)> list, HashSet<Kingdom> threatened)
    {
        if (list.Count < 2)
        {
            foreach (var entry in list) entry.corps.attached_to = -1L;
            return;
        }
        CommandRules rules = CommandRules.Config;
        // 大军从强到弱定：被附着的大军自己不再附到别处，免得连环
        var hosting = new HashSet<long>();
        foreach (var (kingdom, corps) in list.OrderBy(entry => entry.corps.attached_to >= 0 ? 1 : 0)
                     .ThenByDescending(entry => entry.corps.strength).ToList())
        {
            long before = corps.attached_to;
            // 大军正在会战里(见 FrontSystem.Engagements)：随营的不拆，跟着打完
            if (before >= 0 && corps.strength >= 1f && !CorpsDirectOrders.Has(corps) && HostOf(corps) is { corps: not null } kept &&
                FrontSystem.InEngagement(kept.corps) && Follows(kingdom, kept.kingdom))
            {
                hosting.Add(before);
                continue;
            }
            corps.attached_to = -1L;
            if (FrontSystem.InEngagement(corps)) continue;
            if (hosting.Contains(corps.id) || threatened.Contains(kingdom) || !Movable(kingdom, corps)) continue;
            CommandAreaData area = CommandAreaSystem.AreaOf(kingdom);
            bool war = FrontSystem.AtWar(kingdom), small = corps.strength < rules.attach_men;
            if (!small && (area == null || war)) continue;
            TileZone at = CorpsSystem.Zone(corps);
            if (at == null) continue;
            (Kingdom kingdom, CorpsData corps) best = default;
            float bestRank = float.MaxValue;
            foreach (var host in list)
            {
                if (host.kingdom == kingdom || host.corps == corps || host.corps.attached_to >= 0 || host.corps.strength <= corps.strength ||
                    host.corps.task == "retreat" || !Movable(host.kingdom, host.corps) || SuppressionSystem.Apart(corps, host.corps) || FrontSystem.AtWar(host.kingdom) != war) continue;
                TileZone there = CorpsSystem.Zone(host.corps);
                if (there == null) continue;
                float distance = CorpsSystem.ZoneDistance(at, there);
                bool camp = area != null && CommandAreaSystem.SameArea(kingdom, host.kingdom);
                // 大营认都督本国的军
                if (camp ? !war && area.seat_kingdom_id != host.kingdom.id : !rules.Attaches(corps.strength, host.corps.strength, distance))
                    continue;
                // 地方军不出远门
                if (!camp && FormationSystem.LocalCommand(corps) && distance > rules.attach_reach * 0.5f) continue;
                float rank = distance - (camp ? 1000f : 0f) - (host.corps.id == before ? 4f : 0f);
                if (rank >= bestRank || !Follows(kingdom, host.kingdom) || !CorpsSystem.SameLand(at, there)) continue;
                best = host;
                bestRank = rank;
            }
            if (best.corps == null) continue;
            corps.attached_to = best.corps.id;
            hosting.Add(best.corps.id);
        }
    }

    // 各国分派完：附编的照大军走。大军这个月要出海的不跟，回驻地
    public static void Follow()
    {
        foreach (var (kingdom, corps) in ById.Values)
        {
            if (!Attached(corps)) continue;
            CorpsData host = HostOf(corps).corps;
            TileZone at = CorpsSystem.Zone(corps), goal = host == null ? null : CorpsSystem.ZoneById(host.target_zone_id) ?? CorpsSystem.Zone(host);
            City sector = host == null || host.sector_city_id < 0 ? null : World.world.cities.get(host.sector_city_id);
            if (host == null || host.embarked || sector != null && !FormationSystem.WithinReach(corps, sector) || at == null || goal == null || !CorpsSystem.SameLand(at, goal))
            {
                corps.attached_to = -1L;
                corps.task = "reserve";
                corps.sector_city_id = -1L;
                corps.target_zone_id = CorpsSystem.Home(corps)?.getTile()?.zone?.id ?? corps.zone_id;
                continue;
            }
            // 打残了的随营休整，不上阵
            bool fit = corps.org > FrontSystem.RetreatOrg;
            corps.task = host.task == "retreat" || !fit ? "reserve" : host.task;
            if (corps.sector_city_id != host.sector_city_id) corps.entrench = 0f;
            corps.sector_city_id = corps.task == "reserve" ? -1L : host.sector_city_id;
            corps.target_zone_id = goal.id;
        }
    }
}
