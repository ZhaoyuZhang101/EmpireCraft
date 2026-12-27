using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 穿越政权的扩张(用户 2026-10-28 试玩：临高三十年只有一城两千人、兵剩个位数，第三十二年被邻近部落灭了，要"加扩张与流民"；
// 又要"给元老加保护，永远无法被杀死或者说被杀死的几率几乎不可能"、"他们初期就有枪支和现代的部分科技")，每年一次：
//   · 流民投奔：RefugeeReach 地块内的外国城每年有 RefugeeShare 的平民投奔最近的本国城(或殖民地的城)，饥荒、战乱、民心低的城
//     成倍地走；阶段越往后越多。投奔来的进检疫营(住房另给容量，不按住房回落)，之后按检疫营归化(见 Naturalize)；
//   · 开拓：本国人口最多的城平民够 SettleMinPeople、国库够 SettleCost 时，每年 SettleChance 在离本国城 SettleReach 步以内的
//     空地建一座新城，从那座城迁 SettlePeople 人过去(原著的博铺、马袅……)；
//   · 伏波军保编：本国至少有一支线膛枪兵的手动军，满编 ArmyBase + 每城 ArmyPerCity(至多 ArmyMax)，缺了从人口里补；
//   · 用兵：不在打仗、伏波军够 CampaignMinArmy 时，每隔 CampaignYears 年有 CampaignChance 向 CampaignReach 地块以内
//     兵力不及本国 CampaignOdds 倍的邻国开战，目标夺城(原著先取临高县城，再取海南、广东)；
//   · 元老几乎杀不死：落成实体的元老遇到寿终以外的死(兵刃、处决、刺杀、瘟疫、饥饿、火……)只有 KillChance 的机会真死，
//     挡下的当场满血(见 ActorPatch.Die、BiographySystem.Kill)；化回人口(不计死亡)与寿终照常；
//   · 元老不投别国(用户"元老不可能加入其他国家")：约每月查一次，成了别国的人的元老(城被占、被拉去当别国君主城主)带回本国都城。
//
// 10-29 试玩又改(用户"临高政权死得太快了，有这么大的时代差都没打过大明""一开始是大明的属国，一直在伪装""占领两广后才撕破的脸"
// "收拢流民、吸纳归化民、暴兵这套也没有""临高现代体制能拉的军队更多、战斗力更强")。那一局前十年连下明的九座城，
// 之后流民涌进来没粮吃、连年大饥荒，伏波军按城数涨到三千多却没钱养，军费系数跌到 0.01，好几座城守军为零：
//   · 伪装：降临时对外以所在天下的共主(没有就是最近的华夏帝国)的属国自居。伪装期间朝廷与各省不来开战，
//     临高打朝廷下面的省，朝廷本部和别的省也不援(地方上的事，朝廷蒙在鼓里)；临高也不碰朝廷本部。
//     据有两处省会(王国法理的首府，原著是两广)或宣布大宋国号以后撕破脸，朝廷这才来剿(见 Reveal)；
//   · 收拢流民 → 检疫营归化 → 暴兵：流民只往不闹饥荒的城去(一年至多本国人口一成)；检疫营收容教育后编为归化民(见 NaturalizationSystem)；
//     伏波军按归化民扩编(ArmyBase + 归化民 NationalArmyShare，打仗时再扩一半)，钱不够时不扩；
//   · 养得起：每月给缺粮的城补粮(高产田、本国余粮、花钱买外国的粮，见 Supply)；钱从工业来(用户"主要是工业产量更高，之前的市场系统可以用上")：
//     厂区产量 ×IndustryBonus，归化民每千人每年另出 IndustryGoods 的布匹、工具、军械、钢材、糖(阶段越往后越多)，
//     记进商品市场(见 CommodityMarketSystem.Book)——自家不缺军械钢材，多的卖给邻国市场换钱；
//   · 能打：兵制按现代动员(征兵比例 LevyShare)，交战时战力 ×combat_bonus(见 AosongRules，新式操典与组织，见 FrontSystem)。
//
// 10-29 再改(用户"在市场系统下，临高政体应当靠着技术差赚着比这个世界任何国家的钱都要多，不可能缺钱，而且也不可能缺军队，
// 因为可以给足军饷，直接吸收其他国家的人作为自己的兵员地")：
//   · 赚钱：商品市场按技术差加价、挤占(见 CommodityMarketSystem.Trade)；船队海路通到 SeaTradeReach 以内各国的市场；
//   · 足饷：扩编不再看国库(只在真欠饷时停)；
//   · 募兵：伏波军不满编，花钱从 RefugeeReach 以内不交战的外国城招丁壮(每城至多 RecruitCityShare)，整训一年后补入。
// 2026-12-27：元老分派、外派站、围剿瞒报、粮食军舰真消耗，数见 AosongRules。
public static partial class TransmigrantSystem
{
    private const int RefugeeReach = 48;
    private const float RefugeeShare = 0.012f, RefugeeYearShare = 0.1f, RefugeeYearMin = 200f, RefugeeLogMin = 50f;
    private const int SettleReach = 6;
    private const float SettleChance = 0.35f, SettleMinPeople = 2500f, SettlePeople = 400f;
    private const int SettleCost = 300;
    private const float ArmyBase = 500f, NationalArmyShare = 0.1f, WarSurge = 1.5f, ArmyMax = 8000f, ArmyLogStep = 300f;
    private const int CampaignReach = 40;
    // 比兵力只看战场：离目标城 TheatreReach 地块以内的敌军全算，远处的只算 RemoteShare(赶不过来)
    private const int TheatreReach = 30, RevealAge = 5;
    private const float RemoteShare = 0.2f;
    private const float CampaignMinArmy = 300f, CampaignOdds = 1.5f;
    private const float KillChance = 0.01f;
    // 现代动员的征兵比例(本土户数的几成能征)
    public const float LevyShare = 0.2f;
    // 每月补粮：存粮不到每户 SupplyFloor 的城补到每户 SupplyGrain(至多 SupplyMax)
    private const float SupplyFloor = 1f, SupplyGrain = 0.3f;
    private const int SupplyMax = 300;
    // 工业：厂区产量倍数；归化民每千人每年的工业品(商品市场的物资编号)
    private const float IndustryBonus = 2f;
    private static readonly (string good, float perThousand)[] IndustryGoods =
        { ("cloth", 3f), ("tools", 2f), ("arms", 1.5f), ("steel", 1.5f), ("sugar", 1f) };
    // 募兵：每人 RecruitFee 安家银；每座外国城一年至多招它平民的 RecruitCityShare
    private const float RecruitFee = 0.5f, RecruitCityShare = 0.05f, RecruitLogMin = 50f;
    // 船队海路通到多远以内各国的市场(地块)
    private const int SeaTradeReach = 90;
    // 撕破脸：据有几处省会
    private const int RevealSeats = 2;

    // 降临时随身带来的现代技术：线膛枪、炸药、发电、蒸汽印刷与蒸汽铁甲(连同前置的工业化)；其余工业、电气时代的各项先有一半进度
    private static readonly string[] BroughtTechs =
        { "industrialization", "rifling", "explosives", "electricity", "steam_press", "steam_ironclads", NavalBases };

    private static void Grow(Kingdom kingdom, TransmigrantState state, float naturalized)
    {
        if (state.western) Charter(kingdom, state);
        else Disguise(kingdom, state);
        RunStations(kingdom, state, Date.getCurrentYear());
        StateTrade(kingdom);
        if (state.western) SellArms(kingdom, state);
        TrainSecretaries(kingdom, state);
        PostSenators(kingdom, state);
        LeakSecrets(kingdom, state);
        Suspicion(kingdom, state);
        if (state.western) Proclaim(kingdom, state);
        else Reveal(kingdom, state);
        float refugees = Refugees(kingdom, state);
        Settle(kingdom, state);
        Drill(kingdom, state);
        KeepArmy(kingdom, state);
        Recruit(kingdom, state);
        KeepLocalForces(kingdom);
        if (state.western)
        {
            Coalition(kingdom, state, Date.getCurrentYear());
            WelcomeStates(kingdom, state);
        }
        else Besiege(kingdom, state, Date.getCurrentYear());
        Campaign(kingdom, state);
        List<CorpsData> fubo = FuboAll(kingdom);
        // 收支各项(只记录)：查国库为什么见底
        TreasuryReport ledger = TreasurySystem.Report(kingdom);
        string Top(Dictionary<string, long> items) => items == null ? "" : string.Join(" ", items.Where(item => item.Value > 0)
            .OrderByDescending(item => item.Value).Take(6).Select(item => $"{item.Key}{item.Value}"));
        NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][穿越] 年账 收：{Top(ledger.income_sources)}｜支：{Top(ledger.expense_sources)}{(CorpsSystem.Unpaid(kingdom) ? "｜欠饷" : "")}");
        NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][穿越] {kingdom.GetKingdomFullName()} 第{Date.getCurrentYear() - state.landed_year}年 阶段{state.stage} 城{kingdom.cities.Count}/全境{NavalRealm(kingdom).Sum(realm => realm.cities.Count)} " +
            $"流民{Mathf.RoundToInt(refugees)} 归化{Mathf.RoundToInt(naturalized)} 归化民共{Mathf.RoundToInt(NaturalizedPopulation(kingdom))} " +
            $"伏波军{fubo.Count}支{Mathf.RoundToInt(fubo.Sum(corps => corps.strength))}/{Mathf.RoundToInt(fubo.Sum(corps => corps.full))} 国库{kingdom.GetMoney()} 流通券累计{state.scrip_issued} " +
            $"海军{NavalRealm(kingdom).Sum(member => NavySystem.Of(member).Sum(fleet => fleet.warships))}/{AosongNavyRules.FloorWarships(state.stage)} " +
            $"外贸{Mathf.RoundToInt(CommodityMarketSystem.MarketOf(kingdom)?.trade_value ?? 0f)} " +
            $"秘书{Mathf.RoundToInt(state.secretaries)} 站{state.stations.Count} 派够:城{state.district_cover:0.##}工场{state.workshop_cover:0.##} 泄密{state.leaks} " +
            $"{(state.western ? $"西方线 疑心{state.suspicion:0} 特许{Patron(kingdom)?.GetKingdomName() ?? "无"} 军火{state.arms_clients?.Count ?? 0}家 " + (state.revealed ? "共和" : "未共和") : DisguiseLord(kingdom) is Empire lord ? $"疑心{state.suspicion:0} " + "伪装为" + lord.GetEmpireFullName() + "属国" : "已公开")}");
    }

    #region 流民投奔

    private static float Refugees(Kingdom kingdom, TransmigrantState state)
    {
        var homes = new List<City>(kingdom.cities);
        foreach (Kingdom colony in ColonySystem.ColoniesOf(kingdom)) homes.AddRange(colony.cities);
        homes.RemoveAll(city => city?.data == null || city.isRekt());
        // 闹饥荒的城不收(以前流民涌进来没粮吃，连年大饥荒)
        homes.RemoveAll(Starving);
        if (homes.Count == 0) return 0f;
        float own = homes.Sum(CityPopulationSystem.GetTotal);
        float budget = Mathf.Max(RefugeeYearMin, own * RefugeeYearShare);
        float stage = 1f + 0.25f * Mathf.Max(0, state.stage - 1);
        float moved = 0f;
        var sources = new List<string>();
        foreach (City from in World.world.cities.list.ToList())
        {
            if (budget - moved < 1f) break;
            if (from?.data == null || from.isRekt() || from.kingdom == null || from.kingdom == kingdom ||
                homes.Contains(from)) continue;
            City to = Nearest(homes, from, out int distance);
            if (to == null || distance > RefugeeReach) continue;
            float people = CityPopulationSystem.CivilianBackground(from);
            if (people < 50f) continue;
            float amount = people * RefugeeShare * stage * Distress(from) * Haven(state, from) * (HasStation(state, from) ? AosongRules.Config.station_refugee : 1f) * (1f - distance / (float)(RefugeeReach + 1));
            amount = Mathf.Min(amount, budget - moved);
            if (amount < 1f) continue;
            float arrived = CityPopulationSystem.TransferCivilianBackground(from, to, amount);
            if (arrived <= 0f) continue;
            Shelter(to, arrived);
            moved += arrived;
            if (arrived >= 10f && sources.Count < 3) sources.Add(from.GetCityName());
        }
        if (moved < 1f) return 0f;
        CityPopulationSystem.InvalidateHouseholdCaches();
        if (moved >= RefugeeLogMin)
            TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_refugees_history"), Mathf.RoundToInt(moved),
                string.Join(LM.Get("list_separator"), sources), kingdom.GetKingdomFullName()), kingdom);
        return moved;
    }

    // 缺粮数按月平滑，饿过一次要很多年才归零：闹没闹饥荒看人口系统的判定
    private static bool Starving(City city) =>
        CityPopulationSystem.Get(city) is CityPopulationData data && CityPopulationSystem.GetGrowthFactors(city, data).Famine;

    // 饥荒 ×3、战乱 ×2、民心低于四十 ×1.5
    private static float Distress(City city)
    {
        float factor = 1f;
        if (Starving(city)) factor *= 3f;
        if (city.kingdom != null && city.kingdom.hasEnemies()) factor *= 2f;
        if (CityStabilitySystem.Effective(city) < 40f) factor *= 1.5f;
        return factor;
    }

    // 检疫营：投奔来的人另给住房容量(同人口笔刷)，不按住房回落
    private static void Shelter(City city, float people)
    {
        CityPopulationData data = CityPopulationSystem.Get(city);
        if (data != null) data.brush_capacity = Mathf.Max(0f, data.brush_capacity) + people;
        LayerCityCache.Invalidate(city);
    }

    private static City Nearest(List<City> cities, City from, out int distance)
    {
        distance = int.MaxValue;
        City best = null;
        foreach (City city in cities)
        {
            int d = ZoneDistance(city, from);
            if (d >= distance) continue;
            distance = d;
            best = city;
        }
        return best;
    }

    private static int ZoneDistance(City a, City b)
    {
        TileZone za = a?.getTile()?.zone, zb = b?.getTile()?.zone;
        return za == null || zb == null ? int.MaxValue : Mathf.Abs(za.x - zb.x) + Mathf.Abs(za.y - zb.y);
    }

    #endregion

    #region 开拓

    private static void Settle(Kingdom kingdom, TransmigrantState state)
    {
        if (kingdom.GetMoney() < SettleCost || Random.value >= SettleChance) return;
        // 关了原版「王国扩张」不自动开拓建城(用户 2026-12-08 "世界法则不生效")
        if (!WorldLawLibrary.world_law_kingdom_expansion.isEnabled()) return;
        City from = kingdom.cities.Where(city => city?.data != null && !city.isRekt())
            .OrderByDescending(CityPopulationSystem.CivilianBackground).FirstOrDefault();
        if (from == null || CityPopulationSystem.CivilianBackground(from) < SettleMinPeople) return;
        TileZone zone = FrontierZone(kingdom);
        if (zone == null) return;
        // 建城人只给原版建城提供物种、文化的底子：源城城主的实体(纯净地图下城主多是纯数据人，见 CityLeaders，不为这个落成)，没有就主席的实体。
        // 主席也是纯数据人的(见 KingdomRulers；登陆后头一轮王位检查就并回了)两样都空，以前到这里直接返回，从此不再开拓：
        // 这时从源城人口里落成一位官员去建城(同神力建城 CityPlacementSystem.Found、殖民 ColonySystem.Arrive，随国家文化，建完并回源城)，
        // 实在落成不了才请主席出面(落成在都城，建完回都城并回)
        int how = 0;
        Actor founder = from.LeaderBody() ?? kingdom.RulerBody();
        if (founder == null && KingdomRulers.DataMode(kingdom) && CityPopulationSystem.AbstractPopulationEnabled)
        {
            founder = CityPopulationSystem.SpawnOfficial(from, kingdom);
            if (founder != null && (founder.isRekt() || !founder.isAlive() || founder.kingdom != kingdom))
            {
                if (founder.data != null && !founder.isRekt()) CityPopulationSystem.DisbandIntoPopulation(founder, from);
                founder = null;
            }
            if (founder != null)
            {
                how = 1;
                if (CultureService.GetNativeCultureObject(CultureService.GetRealmCulture(kingdom)) is global::Culture native &&
                    founder.culture != native)
                    founder.setCulture(native);
            }
        }
        if (founder == null && KingdomRulers.DataMode(kingdom))
        {
            founder = KingdomRulerSummon.Take(kingdom, null, out bool fresh);
            if (fresh) how = 2;
        }
        if (founder == null) return;
        City city;
        Landing = true;
        try
        {
            city = World.world.cities.buildNewCity(founder, zone);
        }
        finally
        {
            Landing = false;
            if (how != 0 && founder.data != null && !founder.isRekt() && founder.isAlive())
            {
                if (how == 1) CityPopulationSystem.DisbandIntoPopulation(founder, from);
                else
                {
                    City capital = kingdom.capital;
                    if (capital?.data != null && !capital.isRekt() && founder.city != capital) founder.joinCity(capital);
                    KingdomRulerSummon.Release(founder, true);
                }
            }
        }
        if (city == null) return;
        kingdom.SubMoney(SettleCost, TreasuryCategory.Construction);
        float arrived = CityPopulationSystem.TransferCivilianBackground(from, city, SettlePeople);
        Shelter(city, arrived);
        CultureService.SetCityMainCulture(city, Culture);
        if (state.western && city.getTile()?.zone is TileZone at && LocalCity(at, kingdom) is City local &&
            LocalName(city, at, local) is { Length: > 0 } name) RenameCity(city, name);
        CityPopulationData population = CityPopulationSystem.Get(city);
        if (population != null) CityPopulationSystem.Census(city, population, keepBackground: true, preserveSmallGroups: true);
        CityPopulationSystem.EnsureLeader(city);
        CityConstructionSystem.StartSettlement(city);
        state.towns_founded++;
        TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_settled_history"), kingdom.GetKingdomFullName(),
            city.GetCityName(), from.GetCityName()), kingdom);
    }

    // 离本国城 SettleReach 步以内、没有城、能建城的空地，挑最近的
    private static TileZone FrontierZone(Kingdom kingdom)
    {
        var seen = new HashSet<TileZone>();
        var frontier = new List<TileZone>();
        foreach (City city in kingdom.cities)
            foreach (TileZone zone in city.zones)
                if (seen.Add(zone)) frontier.Add(zone);
        for (int step = 0; step < SettleReach && frontier.Count > 0; step++)
        {
            var next = new List<TileZone>();
            foreach (TileZone zone in frontier)
                foreach (TileZone neighbour in zone.neighbours_all)
                {
                    if (neighbour == null || !seen.Add(neighbour)) continue;
                    if (neighbour.city == null && neighbour.tiles_with_ground >= 32 && neighbour.canStartCityHere()) return neighbour;
                    if (neighbour.tiles_with_ground > 0 && (neighbour.city == null || neighbour.city.kingdom == kingdom)) next.Add(neighbour);
                }
            frontier = next;
        }
        return null;
    }

    #endregion

    #region 伏波军与用兵

    private static float ArmyOf(Kingdom kingdom) => CorpsSystem.Of(kingdom).Sum(corps => corps.strength);

    // 伏波军按建制标记认(见 FormationSystem)，不看手动不手动、兵种大小；分遣队不算
    private static CorpsData Fubo(Kingdom kingdom) => CorpsSystem.Of(kingdom).FirstOrDefault(corps =>
        corps.formation == FormationSystem.Fubo && !corps.militia && corps.parent_id < 0);

    private static List<CorpsData> FuboAll(Kingdom kingdom) => CorpsSystem.Of(kingdom).Where(corps =>
        corps.formation == FormationSystem.Fubo && !corps.militia && corps.parent_id < 0).ToList();

    // 伏波军按归化民扩编(暴兵)：各阶段的底数(见 AosongRules.army_stage，缺额靠募兵整训) + 归化民的 NationalArmyShare，打仗时再扩 WarSurge；军饷给足，只在真欠饷时不扩编。
    // 总额大了分成几支(见 AosongRules.ArmyCount)，几路并进；新的一支先编在还没有伏波军、兵源多的城
    private static void KeepArmy(Kingdom kingdom, TransmigrantState state)
    {
        if (!CorpsSystem.Enabled || kingdom.capital == null) return;
        float wanted = Mathf.Min(ArmyMax, (AosongRules.Config.ArmyFloor(state.stage) + NaturalizedPopulation(kingdom) * NationalArmyShare) *
                                          (kingdom.hasEnemies() ? WarSurge : 1f));
        List<CorpsData> armies = FuboAll(kingdom);
        if (armies.Count == 0)
        {
            if (CityPopulationSystem.LevyBackground(kingdom.capital) >= Mathf.Min(wanted, ArmyBase) * 0.5f)
            {
                // 打光了重建：先编得出多少算多少，员额照当年该有的，缺的募兵整训补
                CorpsData rebuilt = CorpsSystem.RaiseLanding(kingdom, kingdom.capital, Mathf.Min(wanted, ArmyBase), CorpsArmSystem.Arm.Rifle);
                if (rebuilt != null) rebuilt.full = Mathf.Max(rebuilt.full, wanted);
            }
            return;
        }
        float before = armies.Sum(corps => corps.full);
        bool split = armies.Count < AosongRules.Config.ArmyCount(wanted), raised = false;
        if (wanted <= before && !split || CorpsSystem.Unpaid(kingdom)) return;
        if (split)
        {
            // 设了大区以后元老院直辖的可能只剩一座城：没有别的城就编在同一座
            City home = kingdom.cities.Where(city => city?.data != null && !city.isRekt() && CityPopulationSystem.LevyBackground(city) >= ArmyBase * 0.5f)
                .OrderBy(city => armies.Count(corps => corps.home_city_id == city.id)).ThenByDescending(CityPopulationSystem.LevyBackground).FirstOrDefault();
            // 新的一支先编个底子，缺额照常拿合格军人补
            if (home != null &&
                CorpsSystem.RaiseLanding(kingdom, home, ArmyBase * 0.5f, CorpsArmSystem.Arm.Rifle) is CorpsData fresh)
            {
                armies.Add(fresh);
                raised = true;
                TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_army_raised_history"), kingdom.GetKingdomFullName(),
                    home.GetCityName(), CorpsSystem.Name(fresh)), kingdom);
            }
        }
        // 总员额只扩不裁；刚分出一支的那年重新均摊，已有的兵不裁
        float share = Mathf.Max(wanted, before) / armies.Count;
        foreach (CorpsData corps in armies)
            corps.full = Mathf.Max(raised ? Mathf.Min(corps.full, corps.strength) : corps.full, share);
        float after = armies.Sum(corps => corps.full);
        if (after - before >= ArmyLogStep)
            TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_army_expanded_history"), kingdom.GetKingdomFullName(),
                Mathf.RoundToInt(after)), kingdom);
    }

    // 地方驻防：没有驻军的城按威胁、人口挑一座，每年至多编一支地方军(早期治安军，后来国民军，见 FormationSystem.Resolve)。
    // 缺钱、欠饷、编满了就不编；有敌人的边城先于腹地，新占的城没人守时也排在前面
    private const float LocalForceReserve = 2f;

    private static void KeepLocalForces(Kingdom kingdom)
    {
        if (!CorpsSystem.Enabled || CorpsSystem.Unpaid(kingdom) || kingdom.cities == null) return;
        List<CorpsData> corps = CorpsSystem.Of(kingdom);
        City pick = kingdom.cities.Where(city => city?.data != null && !city.isRekt() && city != kingdom.capital &&
                                                 corps.All(entry => entry.home_city_id != city.id) &&
                                                 CorpsSystem.ManualBlocker(kingdom, city) == null &&
                                                 kingdom.GetMoney() >= CorpsSystem.ManualCost(kingdom, city) * LocalForceReserve)
            .OrderByDescending(city => city.neighbours_cities?.Any(next => next?.kingdom != null && next.kingdom.isEnemy(kingdom)) == true)
            .ThenByDescending(CityPopulationSystem.LevyBackground).FirstOrDefault();
        if (pick != null) CorpsSystem.RaiseManual(kingdom, pick);
    }

    // 募兵：伏波军不满编时，从 RefugeeReach 以内(有外派站的城不论远近)不交战的外国城招丁壮，近的先招，每人付 RecruitFee。
    // 人先迁到最近的本国城整训一年，编为合格军人(见 Drill)，再由伏波军照常补员：不再花钱就直接进伏波军
    private static float Recruit(Kingdom kingdom, TransmigrantState state)
    {
        List<CorpsData> armies = FuboAll(kingdom);
        if (armies.Count == 0 || CorpsSystem.Unpaid(kingdom)) return 0f;
        // 在训的、城里已有的合格军人都算上，不多招
        float deficit = armies.Sum(corps => CorpsSystem.Deficit(kingdom, corps)) - (state.trainees?.Values.Sum() ?? 0f) -
                        kingdom.cities.Sum(NaturalizationSystem.Available);
        if (deficit < 1f) return 0f;
        List<City> homes = kingdom.cities.Where(city => city?.data != null && !city.isRekt() && !Starving(city)).ToList();
        if (homes.Count == 0) return 0f;
        List<City> own = EngineHomes(kingdom);
        var sources = new List<(City from, City to, int distance)>();
        foreach (City from in World.world.cities.list)
        {
            if (from?.data == null || from.isRekt() || from.kingdom == null || own.Contains(from) ||
                from.kingdom.isEnemy(kingdom)) continue;
            City to = Nearest(homes, from, out int distance);
            if (to == null || distance > RefugeeReach && !HasStation(state, from)) continue;
            sources.Add((from, to, distance));
        }
        float hired = 0f;
        var names = new List<string>();
        foreach ((City from, City to, int _) in sources.OrderBy(source => source.distance))
        {
            float want = Mathf.Min(deficit - hired, CityPopulationSystem.CivilianBackground(from) * RecruitCityShare);
            if (want < 1f) continue;
            if (kingdom.GetMoney() < Mathf.CeilToInt(want * RecruitFee)) break;
            float got = CityPopulationSystem.TransferCivilianBackground(from, to, want);
            if (got <= 0f) continue;
            Shelter(to, got);
            state.trainees ??= new Dictionary<long, float>();
            state.trainees[to.id] = (state.trainees.TryGetValue(to.id, out float had) ? had : 0f) + got;
            kingdom.SubMoney(Mathf.CeilToInt(got * RecruitFee), TreasuryCategory.Military);
            hired += got;
            if (got >= 10f && names.Count < 3) names.Add(from.GetCityName());
            if (deficit - hired < 1f) break;
        }
        if (hired > 0f) CityPopulationSystem.InvalidateHouseholdCaches();
        if (hired >= RecruitLogMin)
            TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_recruit_history"), kingdom.GetKingdomFullName(),
                Mathf.RoundToInt(hired), string.Join(LM.Get("list_separator"), names)), kingdom);
        return hired;
    }

    // 去年募来的整训期满；城丢了的就算散了
    private static void Drill(Kingdom kingdom, TransmigrantState state)
    {
        if (state.trainees == null || state.trainees.Count == 0) return;
        foreach (KeyValuePair<long, float> batch in state.trainees)
            if (World.world.cities.get(batch.Key) is City city && city.data != null && !city.isRekt() && city.kingdom == kingdom)
                NaturalizationSystem.Enroll(city, batch.Value);
        state.trainees.Clear();
    }

    // 船队海路(见 CommodityMarketSystem.Trade)：本国与殖民地任一城 SeaTradeReach 地块以内有城的外国
    public static IEnumerable<Kingdom> SeaTradePartners(Kingdom kingdom)
    {
        if (kingdom?.cities == null) yield break;
        var homes = new List<City>(kingdom.cities);
        foreach (Kingdom colony in ColonySystem.ColoniesOf(kingdom)) homes.AddRange(colony.cities);
        homes.RemoveAll(city => city?.data == null || city.isRekt());
        if (homes.Count == 0) yield break;
        var seen = new HashSet<long>();
        foreach (City city in World.world.cities.list)
        {
            Kingdom other = city?.kingdom;
            if (other?.data == null || other.isRekt() || other == kingdom || seen.Contains(other.id) || homes.Contains(city)) continue;
            // 霸王行动打赢以后这片海上没有对手，航路更远
            if (Nearest(homes, city, out int distance) == null || distance > (Of(kingdom)?.sea_hegemony == true ? SeaTradeReach * 3 / 2 : SeaTradeReach)) continue;
            seen.Add(other.id);
            yield return other;
        }
    }

    // 归化民：走完流程的人(见 NaturalizationSystem)，不看文化；元老不算
    public static float NaturalizedPopulation(Kingdom kingdom) => NaturalizationSystem.CompletedPopulation(kingdom);

    // 还要多少合格军人：伏波军的缺额，加一点预备；还没有伏波军时按成军的底数
    public static float SoldierDemand(Kingdom kingdom)
    {
        List<CorpsData> armies = FuboAll(kingdom);
        return armies.Count == 0 ? ArmyBase
            : armies.Sum(corps => CorpsSystem.Deficit(kingdom, corps) + corps.full * NaturalizationSystem.Config.soldier_reserve);
    }

    // 交战战力(见 FrontSystem)：穿越政权与它的殖民地
    public static float CombatFactor(Kingdom kingdom) =>
        kingdom != null && (IsTransmigrant(kingdom) || IsTransmigrant(ColonySystem.MetropoleOf(kingdom))) ? AosongRules.Config.combat_bonus
        : BoughtArms(kingdom) ? AosongRules.Config.arms_bonus : 1f;

    // 兵制(见 CityPopulationSystem.DoctrineOf)：穿越政权与它的殖民地按现代动员
    public static bool Mobilizes(Kingdom kingdom) =>
        kingdom != null && (IsTransmigrant(kingdom) || IsTransmigrant(ColonySystem.MetropoleOf(kingdom)));

    // 战力：人数 × 兵种火力 × 操典加成。以前只比人头，几千线膛枪兵在几万明军面前永远挑不到对手，出不了两广。
    // at 是要打的城，空则全算
    private static float TheatreMight(Kingdom kingdom, City at)
    {
        TileZone front = at?.getTile()?.zone;
        float total = 0f;
        foreach (CorpsData corps in CorpsSystem.Of(kingdom))
        {
            float power = Mathf.Max(0f, corps.strength) * CorpsArmSystem.Power(CorpsArmSystem.Of(corps));
            TileZone zone = front == null ? null : CorpsSystem.Zone(corps);
            if (zone != null && Mathf.Abs(zone.x - front.x) + Mathf.Abs(zone.y - front.y) > TheatreReach) power *= RemoteShare;
            total += power;
        }
        return total * CombatFactor(kingdom);
    }

    // 它背后的帝国、宗主国合起来的战力(不算它自己)：打一处殖民地，来的是整个母国
    private static float Backing(Kingdom kingdom)
    {
        Kingdom metropole = ColonySystem.MetropoleOf(kingdom);
        Empire empire = kingdom.GetEmpire() ?? metropole?.GetEmpire();
        var realm = new HashSet<Kingdom>();
        if (empire?.kingdoms_list != null) realm.UnionWith(empire.kingdoms_list);
        if (metropole != null) realm.Add(metropole);
        realm.Remove(kingdom);
        return realm.Where(other => other?.data != null && !other.isRekt()).Sum(other => TheatreMight(other, null));
    }

    // 伪装的死结：最近的外国城由朝廷直辖，伪装期不能打，也就凑不齐两处省会。站稳 RevealAge 年、压得住当地官军，就不再装下去
    private static bool HemmedIn(Kingdom kingdom, TransmigrantState state, Empire lord)
    {
        if (Date.getCurrentYear() - state.landed_year < RevealAge || kingdom.hasEnemies() || CorpsSystem.CannotFundWar(kingdom)) return false;
        List<City> homes = kingdom.cities.Where(city => city?.data != null && !city.isRekt()).ToList();
        City nearest = null;
        int best = CampaignReach + 1;
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt() || city.kingdom?.data == null || city.kingdom == kingdom ||
                city.kingdom != lord.CoreKingdom && WarGate.Forbidden(kingdom, city.kingdom)) continue;
            if (Nearest(homes, city, out int distance) == null || distance >= best) continue;
            best = distance;
            nearest = city;
        }
        return nearest != null && nearest.kingdom == lord.CoreKingdom &&
               TheatreMight(lord.CoreKingdom, nearest) * CampaignOdds <= TheatreMight(kingdom, null);
    }

    // 老家那座岛：岛上不过 home_island_max 座城才算。在大陆上登陆，整块大陆不能都当老家
    private static object HomeIsland(City seat)
    {
        object island = seat?.getTile()?.region?.island;
        if (island == null) return null;
        int cities = World.world.cities.list.Count(city => city?.data != null && !city.isRekt() && ReferenceEquals(city.getTile()?.region?.island, island));
        return cities <= AosongRules.Config.home_island_max ? island : null;
    }

    private static void Campaign(Kingdom kingdom, TransmigrantState state)
    {
        double now = World.world.getCurWorldTime();
        if (kingdom.hasEnemies())
        {
            CampaignLog("正与 " + string.Join(" ", World.world.kingdoms.Where(other => other?.data != null && other.isEnemy(kingdom)).Select(other => other.GetKingdomName())) + " 交战");
            return;
        }
        if (now < state.next_campaign_at) return;
        float army = ArmyOf(kingdom);
        // 没练到本阶段底数的 campaign_ready 就出兵，一仗打光，几年缓不过来
        if (army < Mathf.Max(CampaignMinArmy, AosongRules.Config.ArmyFloor(state.stage) * AosongRules.Config.campaign_ready) || CorpsSystem.CannotFundWar(kingdom))
        {
            CampaignLog($"兵{army:0} 或军费不足");
            // 一季以后再看
            state.next_campaign_at = now + 15d;
            return;
        }
        // 手上的城还派不够人管，不打下一处
        if (state.district_cover < AosongRules.Config.campaign_cover) return;
        float might = TheatreMight(kingdom, null);
        Kingdom target = null;
        int best = int.MaxValue;
        float targetMight = 0f;
        // 先收拾完落脚的那座岛、那块法理，再出去
        City seat = Settled(state, "homeland_secured") ? null : BaseCity(kingdom, state);
        object island = HomeIsland(seat), title = seat?.GetTitle();
        // 大区、殖民地的城也是出发地：设大区以后直辖的往往只剩老家
        List<City> homes = NavalRealm(kingdom).SelectMany(realm => realm.cities).Where(city => city?.data != null && !city.isRekt()).ToList();
        bool settled = state.stage >= 3;
        Empire lord = DisguiseLord(kingdom);
        // 门户在先(见 TransmigrantSystem.Gateway)
        List<KingdomTitle> gateways = OpenGateways(kingdom, state);
        bool hold = HoldForGateways(state, gateways.Count);
        KingdomTitle gateway = null;
        City aim = null;
        var seen = new Dictionary<Kingdom, (int distance, string line)>();
        void Note(Kingdom other, int distance, string line)
        {
            if (!seen.TryGetValue(other, out var had) || distance < had.distance) seen[other] = (distance, $"{other.GetKingdomName()} 距{distance} {line}");
        }
        foreach (City city in World.world.cities.list)
        {
            Kingdom other = city?.kingdom;
            if (other?.data == null || city.isRekt() || other == kingdom || other.isRekt() || other.IsInSameEmpire(kingdom) ||
                ColonySystem.Bound(kingdom, other)) continue;
            City home = Nearest(homes, city, out int distance);
            if (home == null || distance > (state.mainland ? CampaignReach * 3 / 2 : CampaignReach)) continue;
            if (WarGate.Forbidden(kingdom, other))
            {
                Note(other, distance, "不许开战");
                continue;
            }
            bool near = island != null && ReferenceEquals(city.getTile()?.region?.island, island) || title != null && ReferenceEquals(city.GetTitle(), title);
            // 共同纲领以前人少兵少，只打本岛、本土和名义上宗主的各省，不去招惹海外的大国
            bool lordSide = lord != null && LordSide(lord, other);
            if (!near && !settled && !lordSide && !(state.western && gateways.Contains(city.GetTitle())))
            {
                Note(other, distance, "还不去招惹");
                continue;
            }
            KingdomTitle gate = near ? null : gateways.FirstOrDefault(entry => ReferenceEquals(entry, city.GetTitle()));
            if (!near && gate == null && hold)
            {
                Note(other, distance, "先取门户");
                continue;
            }
            if (!near && gate == null && gateways.Count > 0) distance += CampaignReach * 4;
            if (!near && seat != null) distance += CampaignReach * 2;
            if (distance >= best) continue;
            // 伪装期宗主那边不来帮忙；别国背后还有整个帝国，算上赶得来的那一份
            float theirs = TheatreMight(other, city) + (lordSide ? 0f : Backing(other) * AosongRules.Config.backing_share);
            // 那边有外派站，摸得清虚实
            if (theirs * CampaignOdds * (Stationed(state, other) ? AosongRules.Config.station_odds : 1f) > might)
            {
                Note(other, distance, $"敌{theirs:0}");
                continue;
            }
            if (!WarReach.MayDeclare(kingdom, other, WarTypeLibrary.normal))
            {
                Note(other, distance, "够不着");
                continue;
            }
            best = distance;
            target = other;
            targetMight = theirs;
            gateway = gate;
            aim = city;
        }
        // 仗一打完，隔 campaign_gap 年就能再打；没有合适的对象明年再看
        state.next_campaign_at = now + (target == null ? 1f : AosongRules.Config.campaign_gap) * 60d;
        if (target == null)
        {
            CampaignLog($"没有合适的对象，我{might:0}；" + string.Join("，", seen.Values.OrderBy(entry => entry.distance).Take(4).Select(entry => entry.line)));
            return;
        }
        // 兵力压得住就一仗打下整块法理(原著一路推进、不是一城一仗)，否则一两座
        WarGoal goal = settled && targetMight * AosongRules.Config.contest_odds <= might && (gateway == null || MainlyHolds(target, gateway)) ? WarGoal.争法理 : WarGoal.夺城;
        if (gateway != null) state.gateway_year = Date.getCurrentYear();
        CampaignLog($"打 {target.GetKingdomName()}，我{might:0} 敌{targetMight:0}，{goal}{(gateway == null ? "" : "，门户")}");
        // 先集结再开战(见 WarMuster)：下面的善后留到真开战那一刻
        void Begun(War war)
        {
            // 打门户的夺城仗点名要门户里的城
            WarGoalSystem.Preset(war, goal, gateway != null && goal == WarGoal.夺城 && aim?.kingdom == target ? aim : null);
            if (DisguiseLord(kingdom) is Empire suzerain && LordSide(suzerain, target)) ShiftSuspicion(state, AosongRules.Config.suspicion_campaign);
            // 在西方打信教的国家，各国都看着
            if (state.western && Watchful(target)) ShiftSuspicion(state, AosongRules.Config.suspicion_campaign);
            TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_campaign_history"), kingdom.GetKingdomFullName(),
                target.GetKingdomFullName()), kingdom);
        }
        if (!WarMuster.Declare(kingdom, target, EmpireWarType.None, goal, after: Begun, gate: WarMuster.Gate.Law, deter: false)) return;
    }

    // 每月看一眼(见 Tick)：仗打完、歇够了就接着打，不等到年初
    private static void PressOn()
    {
        Kingdom kingdom = Active();
        TransmigrantState state = Of(kingdom);
        if (state == null || Date.getCurrentYear() <= state.landed_year || WarMuster.Mustering(kingdom)) return;
        if (!kingdom.hasEnemies() && World.world.getCurWorldTime() >= state.next_campaign_at) Campaign(kingdom, state);
    }

    // 今年为什么没出兵(只进日志)
    private static void CampaignLog(string why) => NeoModLoader.services.LogService.LogInfo("[EmpireCraft][穿越] 用兵：" + why);

    #endregion

    #region 伪装与撕破脸

    // 伪装期的宗主：lord_reach 地块以内有城的帝国里，所在天下的共主在先，其次华夏帝国，再其次最近的那一家。
    // 以前只认华夏帝国、不管多远，落在西方也自称大明的属国。附近没有帝国就不必伪装，以后有了再认
    private static void Disguise(Kingdom kingdom, TransmigrantState state)
    {
        if (state.revealed || DisguiseLord(kingdom) != null) return;
        Empire lord = PickLord(kingdom);
        if (lord == null) return;
        state.disguise_lord_id = lord.id;
        TranslateHelper.LogEventOnly(string.Format(LM.Get(RealmNamingSystem.IsHuaxia(lord) ? "transmigrant_disguise_history" : "transmigrant_disguise_foreign_history"), kingdom.GetKingdomFullName(),
            lord.GetEmpireFullName()), kingdom);
    }

    private static Empire PickLord(Kingdom kingdom)
    {
        City capital = kingdom.capital;
        if (capital == null || ModClass.EMPIRE_MANAGER == null) return null;
        bool Valid(Empire empire) => empire?.data != null && !empire.isRekt() && !empire.IsArchived() &&
                                     empire.CoreKingdom != null && empire.CoreKingdom != kingdom && !IsTransmigrant(empire.CoreKingdom);
        int Away(Empire empire) => empire.kingdoms_list.Where(realm => realm?.data != null && !realm.isRekt()).SelectMany(realm => realm.cities)
            .Where(city => city?.data != null && !city.isRekt()).Select(city => ZoneDistance(city, capital)).DefaultIfEmpty(int.MaxValue).Min();
        int reach = AosongRules.Config.lord_reach;
        EmpireCore lead = TianxiaSystem.LeadOf(capital);
        Empire holder = lead == null ? null : TianxiaSystem.Holder(lead)?.GetEmpire();
        if (Valid(holder) && Away(holder) <= reach) return holder;
        return ModClass.EMPIRE_MANAGER.Where(Valid).Select(empire => (empire, away: Away(empire))).Where(entry => entry.away <= reach)
            .OrderByDescending(entry => RealmNamingSystem.IsHuaxia(entry.empire)).ThenBy(entry => entry.away).ThenBy(entry => entry.empire.id)
            .Select(entry => entry.empire).FirstOrDefault();
    }

    // 还在伪装：返回名义上的宗主(撕破脸了、宗主没了返回 null)
    public static Empire DisguiseLord(Kingdom kingdom)
    {
        TransmigrantState state = Of(kingdom);
        if (state == null || state.revealed || state.disguise_lord_id < 0 || ModClass.EMPIRE_MANAGER == null) return null;
        Empire lord = ModClass.EMPIRE_MANAGER.get(state.disguise_lord_id);
        return lord?.data != null && !lord.isRekt() && !lord.IsArchived() && lord.CoreKingdom != null ? lord : null;
    }

    private static bool LordSide(Empire lord, Kingdom kingdom) =>
        kingdom != null && (kingdom == lord.CoreKingdom || kingdom.GetEmpire() == lord);

    // 开战闸门(见 WarGate.Forbidden)：伪装期间朝廷与各省不来开战，临高也不碰朝廷本部
    public static bool DisguiseForbids(Kingdom attacker, Kingdom target)
    {
        Kingdom lingao = Active();
        // 有特许状在身，两国互不开战(见 TransmigrantSystem.West)
        if (Patron(lingao) is Kingdom patron) return attacker == lingao && target == patron || attacker == patron && target == lingao;
        Empire lord = DisguiseLord(lingao);
        if (lord == null) return false;
        // 地方官私自来剿的那一回放行(见 Besiege)
        if (target == lingao && LordSide(lord, attacker)) return attacker != _besieger;
        return attacker == lingao && target == lord.CoreKingdom;
    }

    // 参战闸门(见 WarPatch.CanJoinWarSide)：伪装期间临高与某省的仗，朝廷本部和别的省都不掺和
    public static bool DisguiseStaysOut(War war, Kingdom kingdom)
    {
        if (war == null || kingdom == null) return false;
        Kingdom lingao = Active();
        Empire lord = DisguiseLord(lingao);
        if (lord == null) return false;
        Kingdom attacker = war.getMainAttacker(), defender = war.getMainDefender();
        if (attacker != lingao && defender != lingao || kingdom == attacker || kingdom == defender) return false;
        return LordSide(lord, kingdom);
    }

    // 朝廷本部的官军全来，各省再来 backing_share，也压得住
    private static bool Withstands(Kingdom kingdom, Empire lord) =>
        TheatreMight(lord.CoreKingdom, null) + Backing(lord.CoreKingdom) * AosongRules.Config.backing_share <= TheatreMight(kingdom, null);

    // 撕破脸：据有 RevealSeats 处省会(王国法理的首府)而且压得住朝廷的官军，或宣布了大宋国号，或朝廷察觉(见 TransmigrantSystem.Siege)，或宗主没了
    private static void Reveal(Kingdom kingdom, TransmigrantState state)
    {
        if (state.revealed || state.disguise_lord_id < 0) return;
        Empire lord = DisguiseLord(kingdom);
        List<string> seats = kingdom.cities.Select(city => city.GetTitle())
            .Where(title => title?.title_capital != null && title.title_capital.kingdom == kingdom)
            .Distinct().Select(title => title.title_capital.GetCityName()).ToList();
        if (lord != null && !(seats.Count >= RevealSeats && Withstands(kingdom, lord)) && state.stage < 4 && !Exposed(state) && !HemmedIn(kingdom, state, lord)) return;
        if (seats.Count == 0 && BaseCity(kingdom, state) is City seat) seats.Add(seat.GetCityName());
        state.revealed = true;
        // 打出大宋旗号当年就设大宋澳洲行在、对外情报局(见 Milestones)
        Milestones(kingdom, state, Date.getCurrentYear());
        if (lord == null) return;
        TranslateHelper.LogMajor(string.Format(LM.Get(RealmNamingSystem.IsHuaxia(lord) ? "transmigrant_revealed_history" : "transmigrant_revealed_foreign_history"), kingdom.GetKingdomFullName(),
            string.Join(LM.Get("list_separator"), seats.Take(3)), lord.GetEmpireFullName()), kingdom);
    }

    #endregion

    #region 补粮(每月，见 Tick)与工业

    // 缺粮的城：高产田自己多收 grain_homegrown，其余先从本国余粮的城调，再花钱向船到得了、余粮多的外国城买。
    // 买的是人家的真粮，钱付给那一国；没钱、没粮可买、港口被封，就真的缺着
    private static void Supply()
    {
        Kingdom kingdom = Active();
        if (kingdom == null) return;
        AosongRules rules = AosongRules.Config;
        List<City> homes = EngineHomes(kingdom);
        List<(City city, float spare)> own = null, foreign = null;
        foreach (City city in homes)
        {
            int households = CityPopulationSystem.Households(city);
            if (households <= 0 || !Stock(city, out float food) || food >= households * SupplyFloor) continue;
            int grain = Mathf.Clamp(Mathf.CeilToInt(households * SupplyGrain), 5, SupplyMax);
            int arrived = Mathf.CeilToInt(grain * rules.grain_homegrown);
            own ??= Granaries(homes, rules.grain_reserve);
            arrived += Haul(own, grain - arrived);
            if (arrived < grain && !NavySystem.IsBlockaded(city) && city.kingdom.GetMoney() > 0)
            {
                foreign ??= Granaries(SeaTradePartners(kingdom).Where(other => !other.isEnemy(kingdom)).SelectMany(other => other.cities).ToList(),
                    rules.grain_reserve);
                arrived += Haul(foreign, grain - arrived, city.kingdom, rules.grain_price);
            }
            if (arrived > 0) city.addResourcesToRandomStockpile("bread", arrived);
        }
    }

    private static bool Stock(City city, out float food)
    {
        food = 0f;
        try
        {
            food = city.getTotalFood();
            return true;
        }
        catch
        {
            return false;
        }
    }

    // 存粮超过每户 reserve 份的城，多的在前
    private static List<(City city, float spare)> Granaries(List<City> cities, float reserve)
    {
        var result = new List<(City, float)>();
        foreach (City city in cities)
        {
            if (city?.data == null || city.isRekt() || !Stock(city, out float food)) continue;
            float spare = food - CityPopulationSystem.Households(city) * reserve;
            if (spare >= 5f) result.Add((city, spare));
        }
        result.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        return result;
    }

    // 从这些城运 want 份；buyer 不空就按价付给对方国库
    private static int Haul(List<(City city, float spare)> granaries, int want, Kingdom buyer = null, float price = 0f)
    {
        int got = 0;
        for (int i = 0; i < granaries.Count && got < want; i++)
        {
            (City city, float spare) = granaries[i];
            int take = Mathf.Min(want - got, Mathf.FloorToInt(spare));
            if (buyer != null) take = Mathf.Min(take, Mathf.FloorToInt(Mathf.Max(0, buyer.GetMoney()) / Mathf.Max(0.01f, price)));
            if (take <= 0) continue;
            int taken = PopulationEconomySystem.TakeFood(city, take);
            if (taken <= 0) continue;
            granaries[i] = (city, spare - taken);
            got += taken;
            if (buyer == null) continue;
            int cost = Mathf.CeilToInt(taken * price);
            buyer.SubMoney(cost, TreasuryCategory.Welfare);
            city.kingdom.AddMoney(cost, TreasuryCategory.PublicTrade);
        }
        return got;
    }

    // 厂区产量与工厂收益的倍数(见 CommodityMarketSystem.Book、FactorySystem.Produce)：穿越政权与它的殖民地的城
    public static float IndustryFactor(City city)
    {
        if (city?.kingdom == null || !Mobilizes(city.kingdom)) return 1f;
        // 工厂配不满熟练工，加成跟着打折(见 NaturalizationSystem)；没算过的按配满
        float staffing = CityPopulationSystem.Get(city)?.naturalization_staffing ?? -1f;
        TransmigrantState state = NavalState(city.kingdom);
        return 1f + (IndustryBonus - 1f) * (staffing < 0f ? 1f : staffing) * AosongRules.Config.WorkshopFactor(state?.workshop_cover ?? 1f);
    }

    // 这座城的工人按人头出的工业品(每年)：阶段越往后越多。学生、军人、干部不算，一个人不重复产出
    public static IEnumerable<(string good, float amount)> IndustryOutput(City city)
    {
        CityPopulationData data = CityPopulationSystem.Get(city);
        if (data?.groups == null) yield break;
        float people = 0f;
        if (data.naturalization != null) people = NaturalizationSystem.Count(city, NaturalizationState.Worker);
        else
            // 旧档头一年台账还没建起来：照旧按澳洲人算
            foreach (PopGroup group in data.groups)
                if (group != null && group.culture == Culture) people += group.Background;
        if (people <= 0f) yield break;
        Kingdom realm = IsTransmigrant(city.kingdom) ? city.kingdom : ColonySystem.MetropoleOf(city.kingdom);
        float stage = 1f + 0.25f * Mathf.Max(0, StageOf(realm) - 1);
        foreach ((string good, float perThousand) in IndustryGoods)
            yield return (good, people / 1000f * perThousand * stage);
    }

    #endregion

    #region 元老几乎杀不死、不投别国

    // 落成实体的元老成了别国的人(所在的城被别国占了、被拉去当了别国的君主或城主)：带回本国都城(殖民地的总督不算)
    // 落成实体的元老(读档后、每次查时重记；落成时记上，见 Bind)：每死一个人都要问是不是元老，先查这张表
    private static readonly HashSet<long> SenatorIds = new();

    private static void KeepSenatorsHome()
    {
        SenatorIds.Clear();
        Kingdom kingdom = Active();
        TransmigrantState state = Of(kingdom);
        if (state == null) return;
        foreach (SenatorSeat seat in state.seats)
        {
            if (seat.actor_id < 0) continue;
            // 落成、并回换了编号的先照族谱身份跟上(见 PersonOf)
            PersonOf(seat);
            SenatorIds.Add(seat.actor_id);
        }
        City home = kingdom.capital;
        if (home?.data == null || home.isRekt()) return;
        foreach (SenatorSeat seat in state.seats)
        {
            if (seat.actor_id < 0) continue;
            Actor actor = World.world.units.get(seat.actor_id);
            if (actor?.data == null || !actor.isAlive()) continue;
            Kingdom at = actor.kingdom;
            if (at == kingdom || at != null && ColonySystem.MetropoleOf(at) == kingdom) continue;
            if (at != null && actor.IsRulerPerson()) KingdomRulers.Vacate(at);
            // 在外任城主的卸任(纯净地图下按城官职认，见 CityLeaderSummon.StepDown)
            CityLeaderSummon.StepDown(actor);
            actor.joinCity(home);
        }
    }

    // 刚掷到"真死"的元老：接下来那一次死不再掷第二回(处决、刺杀先在 BiographySystem.Kill 掷过)
    private static long _doomed = -1L;

    // 按人(主席是没有实体的纯数据君主时)：先看落成过的编号，再照族谱身份认席位(落成、并回换了编号的，见 PersonOf)
    public static bool IsSenator(PersonView person)
    {
        if (!person.Alive) return false;
        if (person.Body != null && IsSenator(person.Body)) return true;
        TransmigrantState state = Of(Active());
        if (state == null) return false;
        long id = person.Id, identity = person.Identity?.id ?? -1L;
        foreach (SenatorSeat seat in state.seats)
        {
            if (seat.actor_id < 0) continue;
            if (id > 0 && seat.actor_id == id || identity > 0 && seat.identity_id == identity) return true;
        }
        return false;
    }

    public static bool IsSenator(Actor actor)
    {
        if (actor?.data == null || !SenatorIds.Contains(actor.id)) return false;
        TransmigrantState state = Of(Active());
        return state != null && SeatOf(state, actor) != null;
    }

    // 原班元老在名册上的名字；继承席位的子孙和别的人都是空
    public static string RosterNameOf(Actor actor)
    {
        if (actor?.data == null || !SenatorIds.Contains(actor.id)) return "";
        TransmigrantState state = Of(Active());
        SenatorSeat seat = state == null ? null : SeatOf(state, actor);
        return seat != null && seat.generation <= 1 && seat.roster >= 0 && seat.roster < Roster.Count ? Roster[seat.roster].name : "";
    }

    // 挡下这次死亡：寿终、化回人口(不计死亡)不挡；其余只有 KillChance 的机会真死
    public static bool Shield(Actor actor, AttackType type, bool countDeath)
    {
        if (!countDeath || type == AttackType.Age || PersonDeath.Condemned(actor) || !IsSenator(actor)) return false;
        if (_doomed == actor.id)
        {
            _doomed = -1L;
            return false;
        }
        if (Random.value < KillChance)
        {
            _doomed = actor.id;
            return false;
        }
        actor.data.health = actor.getMaxHealth();
        return true;
    }

    #endregion
}
