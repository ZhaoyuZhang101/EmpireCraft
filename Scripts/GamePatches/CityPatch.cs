using ai.behaviours;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.api.attributes;
using NeoModLoader.General;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Ports;
using System.Linq;
using System.Security.Policy;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General.Game.extensions;
using UnityEngine;
using static EmpireCraft.Scripts.GameClassExtensions.CityExtension;
using EmpireCraft.Scripts.GeneralSystems;

namespace EmpireCraft.Scripts.GamePatches;

public class CityPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    // ============================================================
    // 低兵力城市：帝国军入城即降
    // ============================================================

    // 整个守方 Kingdom 只剩 3 名及以下存活 Warrior 时触发。
    private const int ImperialArrivalSurrenderWarriorThreshold = 3;

    // 每帧只扫描一次 World.world.units，避免每座城市都全量扫描单位。
    private static int _imperialPresenceCacheFrame = -1;

    // 同一帧内缓存“整个 Kingdom 的存活 Warrior 总数”。
    // 统计包含在外征战、驻扎其他城市、正在移动的所有本国 Warrior，
    // 而不是只统计当前城市里的守军。
    private static int _kingdomWarriorCountCacheFrame = -1;
    private static readonly Dictionary<Kingdom, int> _kingdomLivingWarriorCounts = new();

    // key = 当前帝国士兵实际所在的城市
    // value = 第一个检测到的、与该城市所属国家交战的帝国士兵所属 Kingdom
    private static readonly Dictionary<City, Kingdom> _imperialAttackerByCity = new();

    // 境内有外国士兵的城(不管是不是交战、是不是帝国的兵，都比上面那张表宽)：这一帧里不在这张表上的城，归降一概不用查
    private static readonly HashSet<City> _citiesWithForeignTroops = new();
    private static int _foreignTroopsFrame = -1;

    // 防止 finishCapture -> 城市状态变化 -> update 重入导致重复归降。
    private static readonly HashSet<City> _imperialArrivalSurrenderGuard = new();
    // 入城即降没能让城市易主时（接收国解析失败等），该城在冷却期内不再重试，
    // 否则每帧都会重新触发一次投降结算并刷屏日志。键为城市，值为失败时的世界时间。
    private static readonly Dictionary<City, double> _imperialArrivalSurrenderCooldown = new();
    private const int ImperialArrivalSurrenderRetryMonths = 6;

    public void Initialize()
    {

        new Harmony(nameof(destroy_city)).Patch(
            AccessTools.Method(typeof(City), nameof(City.destroyCity)),
            prefix: new HarmonyMethod(GetType(), nameof(destroy_city))
        );

        new Harmony(nameof(HasReachedWorldLawLimit)).Patch(
            AccessTools.Method(typeof(City), nameof(City.hasReachedWorldLawLimit)),
            prefix: new HarmonyMethod(GetType(), nameof(HasReachedWorldLawLimit))
        );
        
        new Harmony(nameof(getPopulationMaximum)).Patch(
            AccessTools.Method(typeof(City), nameof(City.getPopulationMaximum)),
            prefix: new HarmonyMethod(GetType(), nameof(getPopulationMaximum))
        );
        
        new Harmony(nameof(isArmyOverLimit)).Patch(
            AccessTools.Method(typeof(City), nameof(City.isArmyOverLimit)),
            prefix: new HarmonyMethod(GetType(), nameof(isArmyOverLimit))
        );

        // 国库亏空时只有京师养得起兵(见 EmpireBankruptcySystem)。原版招兵看 status.warrior_slots，不看 getMaxWarriors，两处都要改
        new Harmony(nameof(unpaid_max_warriors)).Patch(
            AccessTools.Method(typeof(City), nameof(City.getMaxWarriors)),
            postfix: new HarmonyMethod(GetType(), nameof(unpaid_max_warriors)) { priority = Priority.Last }
        );
        new Harmony(nameof(unpaid_warrior_slots)).Patch(
            AccessTools.Method(typeof(City), "updateCityStatus"),
            postfix: new HarmonyMethod(GetType(), nameof(unpaid_warrior_slots)) { priority = Priority.Last }
        );

        new Harmony(nameof(removeData)).Patch(
            AccessTools.Method(typeof(City), nameof(City.Dispose)),
            prefix: new HarmonyMethod(GetType(), nameof(removeData))
        );

        new Harmony(nameof(setKingdom)).Patch(
            AccessTools.Method(typeof(City), nameof(City.setKingdom)),
            prefix: new HarmonyMethod(GetType(), nameof(setKingdom)),
            postfix: new HarmonyMethod(GetType(), nameof(setKingdom_Postfix))
        );

        new Harmony(nameof(zone_steal)).Patch(
            AccessTools.Method(typeof(CityBehBorderSteal), nameof(CityBehBorderSteal.tryStealZone)),
            prefix: new HarmonyMethod(GetType(), nameof(zone_steal))
        );

        new Harmony(nameof(removeObject)).Patch(
            AccessTools.Method(typeof(CityManager), nameof(CityManager.removeObject)),
            prefix: new HarmonyMethod(GetType(), nameof(removeObject))
        );

        new Harmony(nameof(city_update)).Patch(
            AccessTools.Method(typeof(City), nameof(City.update)),
            prefix: new HarmonyMethod(GetType(), nameof(city_update))
        );

        new Harmony(nameof(joinAnotherKingdom)).Patch(
            AccessTools.Method(typeof(City), nameof(City.joinAnotherKingdom)),
            prefix: new HarmonyMethod(GetType(), nameof(joinAnotherKingdom))
        );

        new Harmony(nameof(makeOwnKingdom)).Patch(
            AccessTools.Method(typeof(City), nameof(City.makeOwnKingdom)),
            prefix: new HarmonyMethod(GetType(), nameof(makeOwnKingdom))
        );

        // 原版激励掉落(神力)让城当场自立再开战：算神力，不许自立的闸放行(见 SecessionGate)
        new Harmony(nameof(BeforeInspire)).Patch(
            AccessTools.Method(typeof(City), nameof(City.useInspire)),
            prefix: new HarmonyMethod(GetType(), nameof(BeforeInspire)),
            finalizer: new HarmonyMethod(GetType(), nameof(AfterInspire))
        );
#if !EC_SERVER
        // 「独立」神力落地：原版要城有实体城主，纯净地图下城主是纯数据人，按人认(见 LandInspiration)
        new Harmony(nameof(LandInspiration)).Patch(
            AccessTools.Method(typeof(DropsLibrary), nameof(DropsLibrary.action_inspiration)),
            prefix: new HarmonyMethod(GetType(), nameof(LandInspiration))
        );
#endif

        new Harmony(nameof(addZone)).Patch(
            AccessTools.Method(typeof(City), nameof(City.addZone)),
            prefix: new HarmonyMethod(GetType(), nameof(addZone))
        );

        new Harmony(nameof(removeZone)).Patch(
            AccessTools.Method(typeof(City), nameof(City.removeZone)),
            prefix: new HarmonyMethod(GetType(), nameof(removeZone))
        );

        new Harmony(nameof(setLeader)).Patch(
            AccessTools.Method(typeof(City), nameof(City.setLeader)),
            prefix: new HarmonyMethod(GetType(), nameof(setLeader))
        );

        new Harmony(nameof(GetHouseLimit)).Patch(
            AccessTools.Method(typeof(City), nameof(City.getHouseLimit)),
            prefix: new HarmonyMethod(GetType(), nameof(GetHouseLimit))
        );

        new Harmony(nameof(removeLeader)).Patch(
            AccessTools.Method(typeof(City), nameof(City.removeLeader)),
            prefix: new HarmonyMethod(GetType(), nameof(removeLeader))
        );

        new Harmony(nameof(TryToMakeWarrior)).Patch(
            AccessTools.Method(typeof(City), nameof(City.tryToMakeWarrior)),
            prefix: new HarmonyMethod(GetType(), nameof(TryToMakeWarrior))
        );

        new Harmony(nameof(newCity)).Patch(
            AccessTools.Method(typeof(City), nameof(City.newCityEvent)),
            prefix: new HarmonyMethod(GetType(), nameof(newCity))
        );

        new Harmony(nameof(CityBuilt)).Patch(
            AccessTools.Method(typeof(CityManager), nameof(CityManager.buildNewCity)),
            postfix: new HarmonyMethod(GetType(), nameof(CityBuilt))
        );

        new Harmony(nameof(FinishedCapture)).Patch(
            AccessTools.Method(typeof(City), nameof(City.finishCapture)),
            prefix: new HarmonyMethod(GetType(), nameof(FinishedCapture))
        );

        new Harmony(nameof(RecalculateMaxHouses)).Patch(
            AccessTools.Method(typeof(City), nameof(City.recalculateMaxHouses)),
            prefix: new HarmonyMethod(GetType(), nameof(RecalculateMaxHouses))
        );

        new Harmony(nameof(AddCapturePoints)).Patch(
            original: AccessTools.Method(
                typeof(City),
                nameof(City.addCapturePoints),
                new Type[] { typeof(Kingdom), typeof(int) }
            ),
            prefix: new HarmonyMethod(GetType(), nameof(AddCapturePoints))
        );
        
        new Harmony(nameof(countWarriors)).Patch(
            AccessTools.Method(typeof(City), nameof(City.countWarriors)),
            prefix: new HarmonyMethod(GetType(), nameof(countWarriors))
        );
        new Harmony(nameof(getPopulationPeople)).Patch(
            AccessTools.Method(typeof(City), nameof(City.getPopulationPeople)),
            prefix: new HarmonyMethod(GetType(), nameof(getPopulationPeople))
        );
        new Harmony(nameof(getMainSubspecies)).Patch(
            AccessTools.Method(typeof(City), nameof(City.getMainSubspecies)),
            prefix: new HarmonyMethod(GetType(), nameof(getMainSubspecies))
        );
        new Harmony(nameof(CanUseBuildAsset)).Patch(
            AccessTools.Method(typeof(CityBehBuild), nameof(CityBehBuild.canUseBuildAsset)),
            prefix: new HarmonyMethod(GetType(), nameof(CanUseBuildAsset))
        );
    }
    // 游牧扩张攻下都城整国并入的上限(城数)，再大的改为称臣纳贡(用户 2026-10-20 选"游牧来得快去得快"：三城改两城)
    private const int NomadAnnexMaxCities = 2;

    public static bool CanUseBuildAsset(CityBehBuild __instance, BuildOrder pBuildAsset, City pCity, ref bool __result)
    {
        using var timing = FrameProfiler.Measure("建造钩子·能否建造");
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pCity)) return true;
        BuildingAsset buildingAsset = CityBuildSafetyPatch.ResolveOrderBuilding(pCity, pBuildAsset?.id);
        // 没有资源定义的订单直接略过；其余仍按本文化的科技解锁建造或升级。
        if (buildingAsset?.cost == null || pCity?.status == null || !TechnologyPatch.CanUseBuildOrder(pBuildAsset, pCity))
        {
            __result = false;
            return false;
        }
        // 纯净地图：矿场、伐木场、牧场、屠宰场改为城外村镇的生计(见 LivelihoodSystem)，不再建、不再升
        if (EmpireCraft.Scripts.GeneralSystems.LivelihoodSystem.Replaces(buildingAsset))
        {
            __result = false;
            return false;
        }
        if (pBuildAsset.min_zones != 0 && pCity.zones.Count < pBuildAsset.min_zones)
        {
            __result = false;
            return false;
        }
        int num = pCity.countBuildingsType(buildingAsset.type, false);
        if (pBuildAsset.check_house_limit)
        {
            if (pCity.status.housing_free > 10)
            {
                __result = false;
                return false;
            }
            int houseLimit = pCity.getHouseLimit();
            if (num >= houseLimit)
            {
                __result = false;
                return false;
            }
        }
        int limitOfBuildingsType = pCity.getLimitOfBuildingsType(pBuildAsset);
        if (!pCity.HasBeenCombined())
        {
            if (pCity.status.population < pBuildAsset.required_pop ||
                CityLedger.Buildings(pCity) < pBuildAsset.required_buildings)
            {
                __result = false;
                return false;
            }
        }
        if (limitOfBuildingsType != 0 && num >= limitOfBuildingsType ||
            pBuildAsset.check_full_village && pCity.status.housing_free != 0 ||
            !HasRequiredBuildings(pBuildAsset, pCity) ||
            !CityBehBuild.haveRequiredBuildingTypes(pBuildAsset.requirements_types, pCity))
        {
            __result = false;
            return false;
        }
        if (pBuildAsset.upgrade)
        {
            // 记在建筑台账里的也算(见 CityLedger；countBuildingsOfID 已把台账的数加上)
            if (pCity.countBuildingsOfID(buildingAsset.id) == 0)
            {
                __result = false;
                return false;
            }
        }
        else if (buildingAsset.docks && CityBehBuild.getDockTile(pCity) == null)
        {
            __result = false;
            return false;
        }
        __result = true;
        return false;
    }

    // 原版允许用升级后的建筑满足前置条件，逐级检查时也可能碰到缺失的模组建筑。
    private static bool HasRequiredBuildings(BuildOrder order, City city)
    {
        if (order.requirements_orders == null) return true;
        foreach (string id in order.requirements_orders)
        {
            BuildingAsset asset = CityBuildSafetyPatch.ResolveOrderBuilding(city, string.IsNullOrEmpty(id) ? order.id : id);
            if (asset == null) return false;
            if (asset.id == asset.upgrade_to) continue;
            int remaining = AssetManager.buildings.dict.Count;
            while (city.countBuildingsOfID(asset.id) == 0)
            {
                if (!asset.can_be_upgraded || remaining-- == 0) return false;
                asset = CityLedger.Asset(asset.upgrade_to);
                if (asset == null) return false;
            }
        }
        return true;
    }

    public static bool GetHouseLimit(City __instance, ref int __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (__instance.buildings.Any(b => b.asset.id.Contains("city_")))
        {
            __result = 1;
            return false;
        }
        return true;
    } 
    private static bool RecalculateMaxHouses(City __instance)
    {
        using var timing = FrameProfiler.Measure("建造钩子·房屋上限");
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (__instance.buildings.Any(b => b.asset.id.Contains("city_")))
        {
            __instance.status.houses_max = 0;
            return false;
        }
        return true;
    }
    public static bool AddCapturePoints(City __instance, Kingdom pKingdom, int pValue)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (EmpireCraftWorldLawLibrary.empirecraft_law_switch_occupy_mode.isEnabled()) return false;
        if (__instance.TryTriggerOccupationCaptureEvent(pKingdom))
        {
            return false;
        }
        int num;
        __instance._capturing_units.TryGetValue(pKingdom, out num);
        //正统值加成
        var mandateAddition = 0;
        //原帝国
        var originEmpirePoint = (__instance.kingdom?.GetEmpire()?.Mandate??0);
        //新帝国
        var captureEmpirePoint = (pKingdom.GetEmpire()?.Mandate??0);
        mandateAddition += Mathf.Clamp(captureEmpirePoint-originEmpirePoint, 0, 30);
        //同文化加成
        var sameCultureFactor = (__instance.kingdom?.GetEmpireCraftCulture()==pKingdom.GetEmpireCraftCulture())?2:0;
        mandateAddition *= sameCultureFactor;
        var kingDeathAddition = 0;
        // 无君之国的城好占：君主按人认(君主改纯数据的国原版 king 留空，不认的话各城常年多这 20，见 KingdomRulers)
        if (__instance.kingdom == null || !EmpireCraft.Scripts.GeneralSystems.KingdomRulers.HasRulerPerson(__instance.kingdom))
        {
            kingDeathAddition = 20;
        }
        __instance._capturing_units[pKingdom] = num + pValue + mandateAddition + kingDeathAddition;
        return false;
    }
    public static bool getMainSubspecies(City __instance, ref Subspecies __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        // 无小人模式下人口计入虚拟人口，城里可能一个实体都没有：原版会去取 units[0] 越界
        if (__instance.CountLivingPopulation() == 0 ||
            !__instance.hasLeader() && (__instance.units == null || __instance.units.Count == 0))
        {
            __result = null;
            return false;
        }
        return true;
    }

    public static bool TryToMakeWarrior(City __instance, Actor pActor)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        return false;
    }
    public static bool FinishedCapture(City __instance, ref Kingdom pNewKingdom)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (__instance == null || __instance.kingdom == null || pNewKingdom == null || pNewKingdom.isRekt())
            return false;
        pNewKingdom = CaptureHolder(__instance, pNewKingdom);
        return FinishedCaptureCore(__instance, pNewKingdom);
    }

    private static Kingdom CaptureHolder(City __instance, Kingdom pNewKingdom)
    {
        // 附庸、傀儡随宗主打仗攻下的城归宗主(用户 2026-12-08 选"附庸占地归宗主"，见 SubjectRules.OccupierFor)
        Kingdom captor = pNewKingdom, holder = __instance.kingdom;
        foreach (War war in captor.getWars())
        {
            if (war == null || war.hasEnded() || !war.hasKingdom(holder)) continue;
            bool opposing = war._list_attackers.Contains(captor) && war._list_defenders.Contains(holder) ||
                            war._list_defenders.Contains(captor) && war._list_attackers.Contains(holder);
            if (!opposing) continue;
            Kingdom lord = EmpireCraft.Scripts.GeneralSystems.SubjectRules.OccupierFor(captor, war);
            if (lord != captor && lord != holder && lord?.data != null && !lord.isRekt()) return lord;
            break;
        }
        return pNewKingdom;
    }

    private static bool FinishedCaptureCore(City __instance, Kingdom pNewKingdom)
    {

        Kingdom oldKingdom = __instance.kingdom;
        bool isEmpireCapital = oldKingdom.IsEmpire() && oldKingdom.capital == __instance;
        Empire targetEmpire = oldKingdom.GetEmpire();
        if (World.world.cities.isLocked())
            return false;
        // 分封制下的小乱攻不下原主都城、至多两座城(见 PettyRebellion)
        if (EmpireCraft.Scripts.GeneralSystems.PettyRebellion.Blocks(pNewKingdom, __instance))
        {
            __instance.clearCapture();
            return false;
        }
        // 诸侯私战只争清单里的边城，都城与别的城打不下(见 HolyRomanSystem.Feuds)
        if (EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.BlocksFeudCity(pNewKingdom, __instance))
        {
            __instance.clearCapture();
            return false;
        }
        // 游牧争草场只争清单里的边城(见 SteppeOrderSystem)
        if (EmpireCraft.Scripts.GeneralSystems.SteppeOrderSystem.BlocksPastureCity(pNewKingdom, __instance))
        {
            __instance.clearCapture();
            return false;
        }
        // 部落之间破城不易主：部落联合以前赔款求和，以后奉胜者为共主，占的地全数退还(见 TribalWarSystem)
        if (EmpireCraft.Scripts.GeneralSystems.TribalWarSystem.TrySubmit(__instance, pNewKingdom))
        {
            __instance.clearCapture();
            return false;
        }

        using (ListPool<War> pWars = new ListPool<War>(pNewKingdom.getWars()))
        {
            Kingdom joinAfterCapture = __instance.findKingdomToJoinAfterCapture(pNewKingdom, pWars);
            if (joinAfterCapture == null || joinAfterCapture.isRekt())
            {
                LogService.LogWarning(
                    $"城市占领结算找不到有效接收国：城市={__instance.name}, 进攻方={pNewKingdom.name}");
                return false;
            }

            // 原版的接收国解析在帝国战争里可能返回守城国自己（进攻方并非战争的直接参与者时），
            // 这样"占领"不会让城市易主，只会每次重复结算。此时改由实际进攻方接收；
            // 同一帝国的成员之间(藩王之乱、地方叛乱、军阀混战)只要确实在交战，同样由进攻方接收——
            // 以前同帝国一律放弃结算，内战里城市占满进度就被清零、永远打不下来。
            // 进攻方就是守城国、或双方并未交战时才放弃本次结算并清空占领进度。
            if (joinAfterCapture == oldKingdom)
            {
                if (pNewKingdom != oldKingdom &&
                    (!pNewKingdom.IsInSameEmpire(oldKingdom) || pNewKingdom.isInWarWith(oldKingdom)))
                {
                    joinAfterCapture = pNewKingdom;
                }
                else
                {
                    LogService.LogWarning(
                        $"城市占领结算的接收国就是守城国自身，放弃本次结算：城市={__instance.name}, 进攻方={pNewKingdom.name}");
                    ClearResolvedCaptureProgress(__instance);
                    return false;
                }
            }

            // 帝国成员在中央也参战的对外战争里打下的城：战时交中央暂管，战后再分配(见 WartimeCustodySystem)
            Kingdom actualCapturer = joinAfterCapture;
            Kingdom custodian = WartimeCustodySystem.CustodianFor(joinAfterCapture, oldKingdom);
            if (custodian != null) joinAfterCapture = custodian;

            LogService.LogInfo($"{__instance.kingdom}的城市{__instance.name}即将被{joinAfterCapture.name}捕获");
            War war = null;
            War expendWar = null;
            War chaoGongWar = null;
            War coronationWar = null;
            War religionWar = null;
            War empireRoyalAcquireEmpireWar = null;
            bool attackerInEmpire = joinAfterCapture.isAttacker() && joinAfterCapture.IsInEmpire();
            foreach (War w in pWars)
            {
                // pNewKingdom 可能同时参加多场战争。这里只能读取与当前守城国
                // 真正处于敌对阵营的那一场，否则别处的劫掠/朝贡战争会让本城
                // 提前结束占领结算，造成进度清空但城市不易主。
                if (!IsWarRelevantToCapture(w, pNewKingdom, joinAfterCapture, oldKingdom))
                    continue;

                LogService.LogInfo($"战争名称{w.name}类型：{w.GetEmpireWarType().ToString()}");
                EmpireWarType warType = w.GetEmpireWarType();
                bool capturingSideIsAttacker =
                    IsKingdomRepresentedOnWarSide(w, pNewKingdom, true) ||
                    IsKingdomRepresentedOnWarSide(w, joinAfterCapture, true);
                bool eligibleImperialAttacker = attackerInEmpire && capturingSideIsAttacker;

                // 劫掠之战：攻方一边(联盟各部、独立的国都算，不必是帝国)破城即洗劫(见 NomadRaidSystem)
                if (war == null && capturingSideIsAttacker && warType == EmpireWarType.劫掠)
                    war = w;
                if (expendWar == null && eligibleImperialAttacker && warType == EmpireWarType.游牧扩张)
                    expendWar = w;
                if (chaoGongWar == null && eligibleImperialAttacker && warType == EmpireWarType.迫使朝贡)
                    chaoGongWar = w;
                if (coronationWar == null && capturingSideIsAttacker && warType == EmpireWarType.逼冕)
                    coronationWar = w;
                if (religionWar == null && capturingSideIsAttacker && warType == EmpireWarType.神圣)
                    religionWar = w;
                if (empireRoyalAcquireEmpireWar == null && eligibleImperialAttacker && warType == EmpireWarType.藩王索取皇位)
                    empireRoyalAcquireEmpireWar = w;
            }
            //检测城市是否被劫掠如果是则不执行占领城市逻辑但是相应的城市金库会被劫走
            if (war!= null)
            {
                // 劫掠只抢不占：洗劫这座城(金帛、粮、人口按出兵分给各部)，遭劫的国五年内不再遭劫；
                // 抢够了(单国一城，联盟每部一城)立即判攻方胜、整场罢兵，而不是只让当前守城国退出(见 NomadRaidSystem)
                bool enough = NomadRaidSystem.OnSack(war, __instance, pNewKingdom);
                ClearResolvedCaptureProgress(__instance);
                if (enough && war.isAlive() && !war.hasEnded())
                    World.world.wars.endWar(war, WarWinner.Attackers);
                return false;
            }
            //检测是否为游牧扩张战争，如果是则返还法理土地，保留制度但是加入帝国
            // 只吞小国(用户 2026-10-17 选"攻下都城只吞小国")：两城以内整国并入(见 NomadAnnexMaxCities)，大国改为称臣纳贡(同迫使朝贡)
            // 南下打的是别的帝国的成员(或来救援的那个帝国)：城照常易手，不整国并入、不改称臣
            if (expendWar != null && __instance.kingdom.GetEmpire() is Empire otherEmpire &&
                otherEmpire != joinAfterCapture.GetEmpire())
            {
                LogService.LogInfo($"游牧扩张战争：南下攻取{otherEmpire.GetEmpireName()}的城{__instance.name}");
                expendWar = null;
            }
            if (expendWar != null)
            {
                LogService.LogInfo("游牧扩张战争");
                Empire empire = joinAfterCapture.GetEmpire();
                if (__instance.isCapitalCity() && __instance.kingdom.countCities() > NomadAnnexMaxCities && empire != null)
                {
                    // 收不了朝贡(还没施行驿传网络之类的朝贡制度)就改为赔款三成，不至于打下都城一无所得
                    if (EmpireCraft.Scripts.GeneralSystems.FeudalConquestService.HasTributeInstitution(empire))
                        __instance.kingdom.JoinTakenAlliance(empire, pForce: true);
                    else EmpireCraft.Scripts.GeneralSystems.TreasurySystem.TransferWarSpoils(__instance, pNewKingdom, 0.3f);
                    ClearResolvedCaptureProgress(__instance);
                    expendWar.lostWar(__instance.kingdom);
                    return false;
                }
                if (__instance.isCapitalCity()&&__instance.GetTitle()?.title_capital==__instance)
                {
                    __instance.GetTitle().city_list.ForEach(c =>
                    {
                        if (c.kingdom.IsInSameEmpire(joinAfterCapture) && !c.isCapitalCity())
                        {
                            c.joinAnotherKingdom(__instance.kingdom);
                        }
                    });
                    empire.join(__instance.kingdom, pForce:true);
                    ClearResolvedCaptureProgress(__instance);
                    expendWar.lostWar(__instance.kingdom);
                    return false;
                }
            }
            // 逼冕之战(见 RealmNamingSystem.Universal)：教廷都城或圣城到手即算得手，城不易主，教宗加冕、教廷认输
            if (coronationWar != null && joinAfterCapture.GetEmpire() is Empire coronationEmpire &&
                RealmNamingSystem.IsCoercionPrize(__instance, coronationEmpire))
            {
                RealmNamingSystem.CoerceVictory(coronationEmpire);
                ClearResolvedCaptureProgress(__instance);
                coronationWar.lostWar(__instance.kingdom);
                return false;
            }
            //检测是否为迫使朝贡战争，如果是则迫使该国家加入朝贡体系
            if (chaoGongWar != null)
            {
                LogService.LogInfo("迫使朝贡战争");
                Empire empire = joinAfterCapture.GetEmpire();
                if (__instance.isCapitalCity())
                {
                    __instance.kingdom.JoinTakenAlliance(empire, pForce: true);
                    ClearResolvedCaptureProgress(__instance);
                    chaoGongWar.lostWar(__instance.kingdom);
                    return false;
                }
            }
            //检测是否为迫使朝贡战争，如果是则迫使该国家加入朝贡体系
            if (religionWar != null)
            {
                LogService.LogInfo("宗教圣战");
                // 圣战攻下的城：只当场改与攻方之教同天下的(或无教的)，外天下的城留给国教推行；奉犹太教这类有"会堂"教义的城不改
                // (用户 2026-11-06 "古典时代全世界都信基督"，见 ReligionTenets)
                Religion conqueror = joinAfterCapture.religion;
                Religion held = __instance.hasReligion() ? __instance.religion : null;
                if (conqueror != null && held != conqueror &&
                    (held == null || ReligionTenets.AtHome(conqueror, ReligionSphere.SphereOfCity(__instance)) && !ReligionTenets.CaptureImmune(held)))
                {
                    BackgroundReligionSystem.Convert(__instance, conqueror, held);
                    ReligionDiagnostics.Add(ReligionDiagnostics.HolyWar);
                    TranslateHelper.LogReligionWarTransfer(__instance, conqueror);
                }
                else if (conqueror != null && held != conqueror) ReligionDiagnostics.Add(ReligionDiagnostics.HolyWarSpared);
            }
            if (empireRoyalAcquireEmpireWar != null)
            {
                LogService.LogInfo("藩王之乱");
                if (__instance.isCapitalCity())
                {
                    var empire = joinAfterCapture.GetEmpire();
                    // 同宗藩王入继大统：藩王按人认(君主改纯数据的国原版 king 恒为空，见 KingdomRulers——以前读 king，
                    // 打下京城的藩王永远落到下面削藩那一支)。宗族看实体的，没有实体看族谱；要他登基时才落成，
                    // 落成不了的按人把主位挪到中央(Relocate：不是兼领，藩国的城随后并入中央、藩国就没了)
                    PersonView claimant = EmpireCraft.Scripts.GeneralSystems.KingdomRulers.RulerPerson(joinAfterCapture);
                    SpecificClan claimantClan = claimant.Body != null ? claimant.Body.GetSpecificClan() : claimant.Identity?._specificClan;
                    if (claimant.Exists && claimant.Alive && SpecificClanManager.SameLineage(claimantClan, empire.EmpireSpecificClan))
                    {
                        Actor newEmperor = KingdomRulerSummon.Take(joinAfterCapture, null, out bool freshEmperor);
                        if (newEmperor != null)
                        {
                            TranslateHelper.LogRoyalKingBecomeEmperor(empire, joinAfterCapture.GetMainTitle()??joinAfterCapture.capital.GetTitle(), newEmperor);
                            EmpireCraft.Scripts.GeneralSystems.KingdomRulers.Seat(empire.CoreKingdom)?.SetActor(newEmperor);
                            // 没坐上的(过不了任官门槛)并回；坐上了的留给王位检查见他闲着再并(KingdomRulers.FoldIdle)
                            if (!EmpireCraft.Scripts.GeneralSystems.KingdomRulers.IsRulerOf(PersonView.Of(newEmperor), empire.CoreKingdom))
                                KingdomRulerSummon.Release(newEmperor, freshEmperor);
                        }
                        else EmpireCraft.Scripts.GeneralSystems.KingdomRulers.Relocate(empire.CoreKingdom, claimant);
                        // 选帝制下当选者带着自家领国成为中央(见 HolyRomanSystem)，此时不用再并城
                        if (joinAfterCapture != empire.CoreKingdom)
                            joinAfterCapture.cities.ToList().ForEach(c=>c.joinAnotherKingdom(empire.CoreKingdom));
                        ClearResolvedCaptureProgress(__instance);
                        return false;
                    }
                    empireRoyalAcquireEmpireWar.leaveWar(joinAfterCapture);
                    joinAfterCapture.EndLocalRebelling();
                    joinAfterCapture.GetRegime().SetAllowArmy(false);
                    joinAfterCapture.GetRegime().SetAllowSupportCenterArmy(false);
                    joinAfterCapture.GetRegime().SetLeaderSelectMethod(LeaderSelectMethod.Exam);
                    ClearResolvedCaptureProgress(__instance);
                    return false;
                }
            }
            // 正统之争以实际占领计算胜负，不能让城邦并国或封建归附拦截占城。
            bool legitimacyWar = pWars.Any(w => IsWarRelevantToCapture(w, pNewKingdom, joinAfterCapture, oldKingdom) &&
                                                 w.GetEmpireWarType() == EmpireWarType.去帝号);
            // 城邦一城一国：攻下的城由本地贵族立为新城邦入盟，对方只剩一城则整国入盟
            if (!legitimacyWar && CityStateService.TryResolveCapture(__instance, joinAfterCapture, oldKingdom))
            {
                ClearResolvedCaptureProgress(__instance);
                return false;
            }
            // 分封制帝国攻下别国都城：对方称臣归附，已占的该国法理之地归还(西欧封建只还都城那一片)，城市不易主
            if (!legitimacyWar &&
                FeudalConquestService.TryResolveCapitalConquest(__instance, joinAfterCapture, oldKingdom))
            {
                ClearResolvedCaptureProgress(__instance);
                return false;
            }
            PrepareCompletedCityTransfer(__instance, pNewKingdom, oldKingdom, targetEmpire, isEmpireCapital);
            if (TryTriggerEmpirePressureSurrender(__instance, joinAfterCapture, oldKingdom))
            {
                return false;
            }
            if (isEmpireCapital) CapitalRetreat.Move(targetEmpire, __instance, joinAfterCapture);
            if (!__instance.checkRebelWar(joinAfterCapture, pWars))
                joinAfterCapture.data.timestamp_new_conquest = World.world.getCurWorldTime();
            if (custodian != null && joinAfterCapture == custodian)
                WartimeCustodySystem.Record(__instance, actualCapturer, oldKingdom,
                    pWars.FirstOrDefault(w => IsWarRelevantToCapture(w, pNewKingdom, joinAfterCapture, oldKingdom)));
            else WartimeCustodySystem.Clear(__instance);
            __instance.removeSoldiers();
            AdministrativeControlSystem.MarkConquered(__instance, joinAfterCapture);
            WarChronicle.CityTaken(__instance, oldKingdom, joinAfterCapture);
            __instance.joinAnotherKingdom(joinAfterCapture, true);
        }

        return false;
    }

    private static void ClearResolvedCaptureProgress(City city)
    {
        if (city == null)
            return;

        city.clearCapture();
        city.ClearOccupiedStatus();
        city.recalculateNeighbourCities();
    }

    private static void PrepareCompletedCityTransfer(
        City city,
        Kingdom capturingKingdom,
        Kingdom oldKingdom,
        Empire targetEmpire,
        bool isEmpireCapital)
    {
        if (city == null || capturingKingdom == null || oldKingdom == null)
            return;

        if (oldKingdom.hasKing() && oldKingdom.king?.city == city)
            oldKingdom.kingFledCity();

        ClearResolvedCaptureProgress(city);
        capturingKingdom.increaseHappinessFromNewCityCapture();
        oldKingdom.decreaseHappinessFromLostCityCapture(city);

        if (targetEmpire != null)
        {
            if (!oldKingdom.IsInSameEmpire(capturingKingdom))
            {
                Empire newEmpire = capturingKingdom.GetEmpire();
                if (targetEmpire.CoreKingdom?.HasSameEmpireCraftCulture(newEmpire?.CoreKingdom) ?? false)
                    targetEmpire.AddMandate(-20);
                else
                    targetEmpire.AddMandate(-10);
            }
            else if (oldKingdom.IsEmpire())
            {
                // 选帝制双重选举的争位之战、分裂进程的争位之战(同用对立国王这一类，见 SchismSystem)：
                // 打下中央都城只扣 10(见 HolyRomanSystem.Election)
                targetEmpire.AddMandate(EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.InContest(oldKingdom, capturingKingdom)
                    ? EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.ContestCapitalLegitimacy
                    : -40);
            }
        }

        // 以前这里还有一段：现代政体的国家打下任何帝国的都城，就算"革命胜利"，当场取缔本国主导派系以外的所有派系。
        // 那是没有政党、革命战争之前的旧写法——两个现代国家打一仗，赢的那国莫名其妙成了一党制。
        // 革命的胜负另有结算(见 RepublicSystem.ResolveRevolutionWar)，这段撤掉
    }

    private static bool IsWarRelevantToCapture(
        War war,
        Kingdom capturingKingdom,
        Kingdom resolvedCaptureKingdom,
        Kingdom defendingKingdom)
    {
        if (war == null ||
            !war.isAlive() ||
            war.hasEnded() ||
            defendingKingdom == null)
        {
            return false;
        }

        return AreKingdomsOpposingInWar(war, capturingKingdom, defendingKingdom) ||
               AreKingdomsOpposingInWar(war, resolvedCaptureKingdom, defendingKingdom);
    }

    private static bool AreKingdomsOpposingInWar(War war, Kingdom first, Kingdom second)
    {
        if (war == null || first == null || second == null || first == second)
            return false;

        bool firstAttacker = IsKingdomRepresentedOnWarSide(war, first, true);
        bool firstDefender = IsKingdomRepresentedOnWarSide(war, first, false);
        bool secondAttacker = IsKingdomRepresentedOnWarSide(war, second, true);
        bool secondDefender = IsKingdomRepresentedOnWarSide(war, second, false);

        return (firstAttacker && secondDefender) ||
               (firstDefender && secondAttacker);
    }

    private static bool IsKingdomRepresentedOnWarSide(War war, Kingdom kingdom, bool attackers)
    {
        if (war == null || kingdom == null)
            return false;

        if (attackers ? war.isAttacker(kingdom) : war.isDefender(kingdom))
            return true;

        Empire empire = kingdom.GetEmpire();
        Kingdom coreKingdom = empire?.CoreKingdom;
        if (coreKingdom == null && kingdom.IsEmpire())
            coreKingdom = kingdom;

        return coreKingdom != null && coreKingdom != kingdom &&
               (attackers ? war.isAttacker(coreKingdom) : war.isDefender(coreKingdom));
    }

    private static bool TryTriggerEmpirePressureSurrender(City capturedCity, Kingdom attackerKingdom, Kingdom defenderKingdom)
    {
        if (capturedCity == null || attackerKingdom == null || defenderKingdom == null) return false;
        if (capturedCity.isRekt() || attackerKingdom.isRekt() || defenderKingdom.isRekt()) return false;

        Empire attackerEmpire = attackerKingdom.GetEmpire();
        Empire defenderEmpire = defenderKingdom.GetEmpire();
        if (attackerEmpire == null || defenderEmpire == null || attackerEmpire == defenderEmpire) return false;
        if (defenderEmpire.CoreKingdom == null || defenderEmpire.CoreKingdom.isRekt()) return false;
        if (defenderEmpire.cities_list == null) return false;
        if (!attackerKingdom.isInWarWith(defenderEmpire.CoreKingdom) && !defenderEmpire.CoreKingdom.isInWarWith(attackerKingdom)) return false;

        bool hitEmpireCapital = defenderEmpire.CoreKingdom.capital == capturedCity;
        bool hitKingdomCapital = defenderKingdom.capital == capturedCity;
        int totalCities = defenderEmpire.cities_list?.Count(c => c != null && !c.isRekt()) ?? 0;
        if (totalCities <= 0) return false;

        int occupiedCities = 0;
        for (int i = 0; i < defenderEmpire.cities_list.Count; i++)
        {
            City city = defenderEmpire.cities_list[i];
            if (city == null || city.isRekt()) continue;
            if (city == capturedCity)
            {
                occupiedCities++;
                continue;
            }

            Kingdom cityKingdom = city.kingdom;
            if (cityKingdom != null && !cityKingdom.isRekt() && cityKingdom.IsInSameEmpire(attackerKingdom))
            {
                occupiedCities++;
            }
        }

        bool reachedThird = occupiedCities * 3 >= totalCities;
        if (!hitEmpireCapital && !reachedThird) return false;
        // 迫降要攻城一方在两国的仗里真占上风。以前不看战况：国库一时见底(+35)、都城一失(+25)就近乎必降，
        // 打着胜仗的帝国也会把核心国连同各行省整个交出去
        if (!CapturerAhead(attackerKingdom, defenderEmpire.CoreKingdom, defenderKingdom)) return false;
        // 开战时的城还握着过半就不降，丢了都城也只是迁都再战(见 CapitalRetreat)
        if (HoldsMajority(attackerKingdom, defenderEmpire.CoreKingdom, defenderKingdom, totalCities, totalCities - occupiedCities)) return false;

        // 立誓死战的，逼降不从
        if (SurrenderSystem.Standing(defenderEmpire.CoreKingdom)) return false;

        int surrenderChance = CalculateEmpirePressureSurrenderChance(defenderEmpire, hitEmpireCapital, reachedThird);
        if (surrenderChance <= 0) return false;
        if (surrenderChance < 70 && UnityEngine.Random.Range(0, 100) >= surrenderChance) return false;

        string targetName;
        bool cityOnly = false;
        if (hitEmpireCapital)
        {
            ForceEmpirePressureSurrenderTo(defenderEmpire, attackerKingdom, capturedCity);
            targetName = defenderEmpire.CoreKingdom.GetKingdomName();
        }
        else if (hitKingdomCapital)
        {
            ForceSurrenderKingdomTo(defenderKingdom, attackerKingdom, capturedCity);
            targetName = defenderKingdom.GetKingdomName();
        }
        else
        {
            capturedCity.joinAnotherKingdom(attackerKingdom, true);
            targetName = capturedCity.GetCityName();
            cityOnly = true;
        }

        // 投降的一方认输。以前写成 defender.EndWarWith(attacker)：EndWarWith 判的是后一国输，
        // 迫降以后整场仗反倒记成攻城一方战败、由它向投降的一方求和赔款
        SurrenderWars(defenderEmpire.CoreKingdom, attackerEmpire.CoreKingdom);
        SurrenderWars(defenderKingdom, attackerEmpire.CoreKingdom);
        TranslateHelper.LogEmpirePressureSurrender(attackerEmpire, defenderEmpire, targetName, cityOnly);
        return true;
    }

    // 攻城一方在与守方(帝国核心或丢城那国)交战的各场仗里合计所得多于所失。所得、所失同战争窗口(见 WarGoalSystem.Gains)：
    // 对方少了的城加己方占了大半的对方城。这座城刚清掉占领进度、还没易主，另算一座
    internal static bool CapturerAhead(Kingdom capturer, Kingdom core, Kingdom owner)
    {
        if (capturer == null) return false;
        int gained = 1, lost = 0;
        bool any = false;
        foreach (War war in capturer.getWars().ToList())
        {
            if (!IsWarRelevantToCapture(war, capturer, capturer, core) && !IsWarRelevantToCapture(war, capturer, capturer, owner))
                continue;
            (int attackerGain, int defenderGain) = WarGoalSystem.Gains(war);
            bool attacking = IsKingdomRepresentedOnWarSide(war, capturer, true);
            gained += attacking ? attackerGain : defenderGain;
            lost += attacking ? defenderGain : attackerGain;
            any = true;
        }
        return any && gained > lost;
    }

    // 守方(帝国连同各成员)除开落入敌手的，还剩的城过没过开战时的一半。几场仗一起打，照开战时城最多的那场算；
    // 没记开战城数的(旧存档)照眼下的城数算
    internal static bool HoldsMajority(Kingdom capturer, Kingdom core, Kingdom owner, int cities, int held)
    {
        int before = cities;
        foreach (War war in capturer.getWars().ToList())
            if (IsWarRelevantToCapture(war, capturer, capturer, core) || IsWarRelevantToCapture(war, capturer, capturer, owner))
                before = Mathf.Max(before, cities + WarSituation.CitiesLost(war, core));
        return held * 2 > before;
    }

    // loser 在与 victor(连同各自帝国)交战的各场仗里认输：主攻、主守认输即整场以对方胜收场，盟国认输只退出
    internal static void SurrenderWars(Kingdom loser, Kingdom victor)
    {
        if (loser?.data == null || victor == null || loser == victor) return;
        foreach (War war in loser.getWars().ToList())
            if (war != null && war.isAlive() && !war.hasEnded() && AreKingdomsOpposingInWar(war, loser, victor))
                war.lostWar(loser);
    }

    private static int CalculateEmpirePressureSurrenderChance(Empire defenderEmpire, bool hitEmpireCapital, bool reachedThird)
    {
        if (defenderEmpire == null || defenderEmpire.CoreKingdom == null) return 0;
        int mandate = Mathf.Clamp(defenderEmpire.Mandate, 0, 100);
        if (mandate > 70) return 0;

        int chance = Mathf.Clamp(70 - mandate, 0, 100);
        if (reachedThird) chance += 15;
        if (hitEmpireCapital) chance += 25;
        if (defenderEmpire.CoreKingdom.GetMoney() <= 0) chance += 35;
        chance = Mathf.Clamp(chance, 0, 100);
        return chance;
    }

    private static void ForceSurrenderKingdomTo(Kingdom defeated, Kingdom occupier, City capturedCity)
    {
        if (defeated == null || occupier == null || defeated.isRekt() || occupier.isRekt() || defeated == occupier)
        {
            return;
        }

        List<City> citySnapshot = new List<City>(defeated.cities);
        if (capturedCity != null && !capturedCity.isRekt() && capturedCity.kingdom == defeated)
        {
            capturedCity.joinAnotherKingdom(occupier, true);
        }

        for (int i = 0; i < citySnapshot.Count; i++)
        {
            City targetCity = citySnapshot[i];
            if (targetCity == null || targetCity.isRekt() || targetCity == capturedCity || targetCity.kingdom != defeated)
            {
                continue;
            }

            targetCity.joinAnotherKingdom(occupier, true);
        }
    }

    // 帝国举国归附(见 SurrenderSystem)：中央连同没有外交自主的各州一并交出
    internal static bool SurrenderEmpire(Empire empire, Kingdom lord)
    {
        Kingdom core = empire?.CoreKingdom;
        ForceEmpirePressureSurrenderTo(empire, lord, null);
        return core == null || core.isRekt() || core.cities.Count == 0;
    }

    private static void ForceEmpirePressureSurrenderTo(Empire defenderEmpire, Kingdom occupier, City capturedCity)
    {
        if (defenderEmpire == null || occupier == null || occupier.isRekt()) return;

        HashSet<Kingdom> surrenderedKingdoms = new HashSet<Kingdom>();
        if (defenderEmpire.CoreKingdom != null && !defenderEmpire.CoreKingdom.isRekt())
        {
            surrenderedKingdoms.Add(defenderEmpire.CoreKingdom);
        }

        for (int i = 0; i < defenderEmpire.kingdoms_list.Count; i++)
        {
            Kingdom kingdom = defenderEmpire.kingdoms_list[i];
            if (kingdom == null || kingdom.isRekt() || kingdom == defenderEmpire.CoreKingdom) continue;
            Regime regime = kingdom.GetRegime();
            if (regime != null && !regime.IsAllowDiplomacy())
            {
                surrenderedKingdoms.Add(kingdom);
            }
        }

        foreach (var kingdom in surrenderedKingdoms)
        {
            ForceSurrenderKingdomTo(kingdom, occupier, capturedCity);
            SurrenderWars(kingdom, occupier);
        }
    }
    public static bool countWarriors(City __instance, ref int __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        __result = __instance.CountLivingWarriors();
        return false;
    }
    public static bool getPopulationPeople(City __instance, ref int __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        // 原版逻辑读人口时按户计(见 CityPopulationSystem.VanillaScale)，界面与统计读真实人数
        __result = CityPopulationSystem.VanillaScale && CityPopulationSystem.AbstractPopulationEnabled
            ? CityPopulationSystem.Households(__instance)
            : __instance.CountLivingPopulation();
        return false;
    }
    public static bool isArmyOverLimit(City __instance, ref bool __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (__instance.kingdom.IsEmpire())
        {
            __result = false;
            return true;
        }
        if (__instance.status.warriors_current > __instance.status.warrior_slots)
        {
            __result = true;
            return false;
        }
        __result = false;
        return false; 
    }
    public static void unpaid_max_warriors(City __instance, ref int __result)
    {
        __result = Math.Max(__result, CityStabilitySystem.FundedSlots(__instance));
        if (__result > 0 && EmpireBankruptcySystem.IsUnpaidGarrison(__instance)) __result = 0;
    }
    public static void unpaid_warrior_slots(City __instance)
    {
        if (__instance?.status != null)
            __instance.status.warrior_slots = Math.Max(__instance.status.warrior_slots, CityStabilitySystem.FundedSlots(__instance));
        if (__instance?.status != null && EmpireBankruptcySystem.IsUnpaidGarrison(__instance))
            __instance.status.warrior_slots = 0;
    }
    public static bool getPopulationMaximum(City __instance, ref int __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (__instance.GetMaxPopulationLimitStats())
        {
            // 玩家设的人口上限按"户"(和单位个数同一量级，见 CityExtension.HasReachedPlayerPopLimit)；无小人模式下换成人数，
            // 以前直接当人数返回，开了上限的城被锁在一百来人
            __result = __instance.GetMaxPopulation() *
                       (CityPopulationSystem.AbstractPopulationEnabled && !CityPopulationSystem.VanillaScale
                           ? CityPopulationSystem.PeoplePerSlot(__instance) : 1);
            return false;
        }
        // 先按住房量给一个基础上限
        int cap = __instance.status.housing_total;

        // 依次套用 20/50/100 三个世界法令的限制（哪个开了就取 min）
        if (EmpireCraftWorldLawLibrary.world_law_civ_limit_population_20?.isEnabled() == true)
            cap = Math.Min(cap, 20);

        if (EmpireCraftWorldLawLibrary.world_law_civ_limit_population_50?.isEnabled() == true)
            cap = Math.Min(cap, 50);

        if (WorldLawLibrary.world_law_civ_limit_population_100?.isEnabled() == true)
            cap = Math.Min(cap, 100);

        // 无小人模式：一个住房位住一户(古代 100 人、现代 1000 人)；原版逻辑读上限时仍按住房位数。
        // 游牧营地只算四成(见 CityStyleSystem.CapacityFactor)；原版按住房位数读的不打折，免得原版以为住满了一直盖房
        if (CityPopulationSystem.VanillaScale) __result = cap;
        else if (!CityPopulationSystem.AbstractPopulationEnabled) __result = cap * CityPopulationSystem.PeoplePerSlot(__instance);
        else __result = Mathf.CeilToInt(cap * CityPopulationSystem.PeoplePerSlot(__instance) * CityStyleSystem.CapacityFactor(__instance) *
                                        (1f + UrbanizationSystem.Of(__instance).Housing) + CityPopulationSystem.BrushCapacity(__instance));
        return false;
    }
    public static bool HasReachedWorldLawLimit(City __instance, ref bool __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (WorldLawLibrary.world_law_civ_limit_population_100.isEnabled() && __instance.getPopulationPeople() >= 100)
        {
            __result = true;
            return false;
        }
        if (EmpireCraftWorldLawLibrary.world_law_civ_limit_population_50.isEnabled() && __instance.getPopulationPeople() >= 50)
        {
            __result = true;
            return false;
        }
        if (EmpireCraftWorldLawLibrary.world_law_civ_limit_population_20.isEnabled() && __instance.getPopulationPeople() >= 20)
        {
            __result = true;
            return false;
        }
        __result = false;
        return false;
    }
    public static bool removeLeader(City __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        // 纯净地图：城主是城官职上的纯数据人(见 CityLeaders)，卸任就是官职出缺；原版字段本来就空着，原版本体(清字段、记历任城主离任)不用跑
        // (读档还没转换的旧档照下面卸)
        if (CityLeaders.DataMode(__instance) && __instance.leader == null)
        {
            CityLeaders.Vacate(__instance);
            return false;
        }
        if (__instance.leader!=null)
        {
            if (__instance.leader.HasOfficeIdentity())
            {
                OfficeIdentity office = __instance.leader.GetIdentity();
                office.RemoveOffice();
            }
        }
        return true;
    }

    public static bool setLeader(City __instance, Actor pActor, bool pNew)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        // 纯净地图：不设原版 City.leader，改成城官职任上这个人(见 CityLeaders.Appoint)。读档时原版照存档接回城主实体，
        // 读完再一并转成纯数据(见 CityLeaders.TickConversion)
        if (CityLeaders.DataMode(__instance) && Config.game_loaded && !SmoothLoader.isLoading())
        {
            if (pActor != null && __instance.kingdom?.king != pActor) CityLeaders.Appoint(__instance, pActor);
            return false;
        }
        if (pActor != null && __instance.kingdom.king != pActor)
        {
            __instance.leader = pActor;
            __instance.leader.setProfession(UnitProfession.Leader);
            CityData cityData = __instance.data;
            long leaderID = (__instance.data.last_leader_id = pActor.data.id);
            cityData.leaderID = leaderID;
            if (pNew)
            {
                __instance.data.total_leaders++;
                __instance.leader.changeHappiness("become_leader");
                __instance.addRuler(pActor);
            }
        }
        pActor.CheckSpecificClan();
        return false;
    }
    public static bool joinAnotherKingdom(City __instance, Kingdom pNewSetKingdom, bool pCaptured = false, bool pRebellion = false)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        // 参数检查
        if (__instance == null || pNewSetKingdom == null)
        {
            return false;
        }
        // 分封制下的小乱：割让、倒戈投靠同样至多两座城、拿不到原主都城(见 PettyRebellion)
        if (EmpireCraft.Scripts.GeneralSystems.PettyRebellion.Blocks(pNewSetKingdom, __instance)) return false;
        // 诸侯私战进行中：两家之间只有争的城能易手(见 HolyRomanSystem.Feuds)
        if (EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.BlocksFeudCity(pNewSetKingdom, __instance)) return false;
        
        __instance.SetCorruptionRate(0.0f);
        string pHappinessEvent = null;
        if (pCaptured)
        {
            World.world.game_stats.data.citiesConquered++;
            World.world.map_stats.citiesConquered++;
            pHappinessEvent = "was_conquered";
        }

        if (pRebellion)
        {
            World.world.game_stats.data.citiesRebelled++;
            World.world.map_stats.citiesRebelled++;
            pHappinessEvent = "just_rebelled";
        }
        Kingdom pKingdom = __instance.kingdom;
        // 近代国家丢最后一座城：先把元首与要员带出城去东道国，免得随城归了占领者(见 ExileGovernmentSystem)
        EmpireCraft.Scripts.GeneralSystems.ExileGovernmentSystem.BeforeCityLeaves(__instance, pKingdom, pNewSetKingdom, pCaptured);
        pKingdom?.InvalidateCityValueContext();
        pNewSetKingdom.InvalidateCityValueContext();
        __instance.InvalidateCityStrategicValue();
        __instance.removeFromCurrentKingdom();
        if (pNewSetKingdom.IsInEmpire())
        {
            var empire = pNewSetKingdom.GetEmpire();
            if (empire != null)
            {
                if (!empire.cities_list.Contains(__instance))
                {
                    empire.cities_list.Add(__instance);
                }
            }
        }
        if (pCaptured) EmpireCraft.Scripts.GeneralSystems.HegemonCourt.OnCityTaken(pKingdom, pNewSetKingdom);
        if (pNewSetKingdom.IsInEmpire()&&pCaptured&&!pKingdom.IsEmpire()&&
            !EmpireCraft.Scripts.GeneralSystems.HegemonCourt.KeepsConquest(pNewSetKingdom))
        {
            Empire empire = pNewSetKingdom.GetEmpire();
            if (!empire.CoreKingdom.isInWarWith(pKingdom))
            {
                var dominate = empire.CoreKingdom.GetRegime().GetDominateFaction();
                if (dominate != null)
                {
                    if (dominate.Type != FactionType.自治 && dominate.Type != FactionType.诸侯)
                    {
                        // 如果新加入的王国是帝国的一部分，并且城市被占领，则将城市加入帝国
                        pNewSetKingdom = empire.CoreKingdom;
                    } 
                }
            }
        }
        
        if (pKingdom != null)
        {
            var empire = pKingdom.GetEmpire();
            empire?.cities_list.Remove(__instance);
        }
        __instance.setKingdom(pNewSetKingdom);
        if (pCaptured)
            CultureService.ApplyForeignOccupationCulture(__instance, pNewSetKingdom);
        __instance.newForceKingdomEvent(__instance.units, __instance._boats, pNewSetKingdom, pHappinessEvent);
        __instance.switchedKingdom();
        pNewSetKingdom.capturedFrom(pKingdom);
        __instance.ClearOccupiedStatus();
        __instance.InvalidateCityStrategicValue();
        pNewSetKingdom.InvalidateCityValueContext();
        return false;
    }
    public static bool removeZone(City __instance, TileZone pZone)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (!CityTerritoryProtection.CanRemoveZone(__instance, pZone)) return false;
        OccupationReadIndex.Invalidate(__instance, pZone);
        TouchPausedBorder();
        return true;
    }

    // 暂停时城界只会是手动改的，法理交界跟着重算；世界走着时城自己天天扩，照旧一年算一次
    private static void TouchPausedBorder()
    {
        if (Config.paused) TitleAffinitySystem.Touch();
    }

    public static bool addZone(City __instance, TileZone pZone)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (!__instance.zones.Contains(pZone))
        {
            if (!CityExpansionPatch.CanAddZone(__instance, pZone)) return false;
            OccupationReadIndex.Invalidate(__instance, pZone);
            if (pZone.city != null)
            {
                if (!CityTerritoryProtection.CanRemoveZone(pZone.city, pZone)) return false;
                pZone.city.removeZone(pZone);
                // Another mod may veto removal. Never add a still-owned zone to a second city.
                if (pZone.city != null) return false;
            }
            __instance.zones.Add(pZone);
            pZone.setCity(__instance);
            TouchPausedBorder();
            __instance.updateCityCenter();
            if (World.world.city_zone_helper.city_place_finder.hasPossibleZones())
            {
                World.world.city_zone_helper.city_place_finder.setDirty();
            }
            __instance.setStatusDirty();
        }
        return false;
    }
    // 存档里在世城市指向的王国不存在时(王国已被删除)，城市没有王国，随后加载单位时 City.isNeutral() 空引用、
    // 整个存档读不进来。加载单位之前(SaveManagerPatch 的 loadActors 前置)把这些城市归到上一个王国，找不到就划为中立。
    // 只修在世城市：统计库里已灭亡城市的历史记录本来就没有王国，不能碰。
    public static void RepairLiveCityKingdoms()
    {
        if (World.world?.cities == null) return;
        foreach (City city in World.world.cities.ToList())
        {
            if (city?.data == null || city.kingdom != null) continue;
            Kingdom previous = city.data.last_kingdom_id > 0 ? World.world.kingdoms.get(city.data.last_kingdom_id) : null;
            Kingdom fallback = previous != null && !previous.isRekt() && previous.asset != null
                ? previous
                : WildKingdomsManager.neutral;
            city.setKingdom(fallback, pFromLoad: true);
            LogService.LogWarning($"[EmpireCraft] 城市 {city.data.name}({city.id}) 指向的王国不存在，已归入 {fallback?.name}");
        }
    }

#if !EC_SERVER
    // 原版掉落「独立」要 City.hasLeader()，纯净地图下城主不设 City.leader，撒下去一直没反应：这样的城改走 KingdomFounding.SecedeByGod。
    // 有小人的模式、古战接管的城照原版
    public static bool LandInspiration(WorldTile pTile)
    {
        City city = pTile?.zone_city;
        if (!EmpireCraft.Scripts.GeneralSystems.CityLeaders.DataMode(city)) return true;
        if (!World.world.cities.isLocked()) EmpireCraft.Scripts.GeneralSystems.KingdomFounding.SecedeByGod(city);
        return false;
    }
#endif

    public static void BeforeInspire() => EmpireCraft.Scripts.GeneralSystems.SecessionGate.EnterGod();

    public static Exception AfterInspire(Exception __exception)
    {
        EmpireCraft.Scripts.GeneralSystems.SecessionGate.ExitGod();
        return __exception;
    }

    public static bool makeOwnKingdom(City __instance, Actor pActor, bool pRebellion, bool pFellApart, ref Kingdom __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        // 不传立国者：只有君主改纯数据的世界里成立(不要实体的建国，见 KingdomFounding)，别的照旧不建
        if (__instance == null || pActor == null && !EmpireCraft.Scripts.GeneralSystems.KingdomFounding.Available(__instance))
        {
            return false;
        }
        // 不许自立(见 SecessionGate)：开关开着时城不自立成新国，调用方本来就判空；受命立国、神力、剧本照常
        if (EmpireCraft.Scripts.GeneralSystems.SecessionGate.Forbids("立国",
                $"{__instance.data?.name}(属 {__instance.kingdom?.data?.name})"))
        {
            __result = null;
            return false;
        }
        // 非文明单位不能当建国者：换城里一个文明居民，找不到就不建
        if (pActor == null || !pActor.CanFoundCivKingdom())
        {
            pActor = pActor == null ? null : __instance.units?.FirstOrDefault(actor => actor.CanFoundCivKingdom() && actor.isAdult());
            if (pActor == null)
            {
                // 城里没有合用的实体(纯净地图下的常态)：君主改纯数据的世界里由城主这个人出面立国，不落成(见 KingdomFounding)；
                // 没启用的照旧不建
                __result = EmpireCraft.Scripts.GeneralSystems.KingdomFounding.Raise(__instance, default, pRebellion, pFellApart);
                return false;
            }
        }

        string pHappinessEvent = null;
        if (pRebellion)
        {
            World.world.game_stats.data.citiesRebelled++;
            World.world.map_stats.citiesRebelled++;
            pHappinessEvent = "just_rebelled";
        }
        if (pFellApart)
        {
            pHappinessEvent = "kingdom_fell_apart";
        }
        Kingdom pKingdom = __instance.kingdom;
        CityValueSnapshot rebellionOriginValue = pRebellion ? __instance.GetCityStrategicValue() : default;
        pKingdom?.InvalidateCityValueContext();
        __instance.InvalidateCityStrategicValue();
        Empire rebellionOrigin = pRebellion ? pKingdom?.GetEmpire() : null;
        __instance.removeFromCurrentKingdom();
        __instance.removeLeader();
        pActor.ClearDisposedKingdom();
        // 立国者的就任推迟到城挂上、立国出身记好之后(见 KingdomRulers.NewCivRealm；没翻开关的照旧在原版里当场 setKing)。
        // 从这里到城挂上新国之间城已离了旧国：半路抛错的把城还回去，不留没挂上新国的城(见 KingdomFounding.Restore)
        Kingdom kingdom = null;
        try
        {
            kingdom = EmpireCraft.Scripts.GeneralSystems.KingdomRulers.NewCivRealm(pActor);
            kingdom.copyMetasFromOtherKingdom(pKingdom);
            kingdom.generateColor();
            __instance.newForceKingdomEvent(__instance.units, __instance._boats, kingdom, pHappinessEvent);
            __instance.setKingdom(kingdom);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 立国：{__instance.data?.name} 自立半路出错，城还给 {pKingdom?.data?.name}：{exception}");
            EmpireCraft.Scripts.GeneralSystems.KingdomFounding.Restore(__instance, pKingdom, kingdom, pActor);
            if (pRebellion)
            {
                World.world.game_stats.data.citiesRebelled--;
                World.world.map_stats.citiesRebelled--;
            }
            __result = null;
            return false;
        }
        __instance.switchedKingdom();
        kingdom.setCityMetas(__instance);
        // 叛乱自立的取当地之俗(见 CultureService.ApplyLocalCulture)
        if (pRebellion) EmpireCraft.Scripts.GeneralSystems.CultureService.ApplyLocalCulture(kingdom, __instance);
        kingdom.RememberRebellionOrigin(rebellionOrigin);
        // 立国出身：从共和国分出、共和派起事的一立国就是现代政体，从君主国割据的照旧君主(见 StateModernization)
        EmpireCraft.Scripts.GeneralSystems.StateModernization.MarkFounding(kingdom, pKingdom, pActor, pRebellion);
        // 城挂上了、出身记好了：这时才定都、就任(国官职与政体这一刻才建，读得到立国出身；新君搬到立国之城)
        EmpireCraft.Scripts.GeneralSystems.KingdomRulers.CompleteFounding(kingdom, __instance);
        EmpireCraft.Scripts.GeneralSystems.RealmLedger.OnFounded(kingdom, pKingdom, pRebellion, pFellApart);
        if (pRebellion) kingdom.SetRebellionOriginCityValue(rebellionOriginValue);
        // 分封制的诸侯国里起事：一城一邑的小乱(见 PettyRebellion)
        if (pRebellion) EmpireCraft.Scripts.GeneralSystems.PettyRebellion.Mark(kingdom, pKingdom);
        // 起事按法理成片：同一法理里挨着的、人心也散了的城一并跟着走(见 SecessionSpread)
        if (pRebellion) EmpireCraft.Scripts.GeneralSystems.SecessionSpread.Spread(kingdom, __instance, pKingdom);
        kingdom.InvalidateCityValueContext();
        __instance.InvalidateCityStrategicValue();
        __result = kingdom;
        return false;
    }


    // 全世界的年度扫描：以前挂在每座城的更新里，第一座城一到期就七个一起跑，叠成大顿挫。
    // 现在每帧只轮到其中一个(各扫描自己仍按"一年一次"判断是否到期)，到期的扫描最多晚几帧执行
    // 名字与扫描写在一起(以前分两张表，加扫描漏加名字就错位越界)
    private static readonly (string label, Action scan)[] WorldYearlyScans =
    {
        ("年度扫描·宗族分支", ClanBranchSystem.TryYearlyScan),
        ("年度扫描·兼属", DeJureShareSystem.TryYearlyScan),
        ("年度扫描·荒漠冻土", BarrenLandSystem.TryMonthlyScan),
        ("年度扫描·理念传播", IdeologySpreadSystem.TryYearlyScan),
        ("年度扫描·科技", TechnologySystem.TryYearlyScan),
        ("年度扫描·制度漂移", InstitutionSystem.TryYearlyCultureDrift),
        ("年度扫描·苛政", HarshRuleSystem.TryYearlyKingdomScan),
        ("年度扫描·核威慑", EmpireCraft.Scripts.Compatibility.NuclearDoctrineSystem.TryYearlyScan),
        ("年度扫描·文化近代化", CultureModernizationSystem.TryYearlyRealmTransitionScan),
        ("年度扫描·失都改称", CapitalLossNamingSystem.TryYearlyScan),
        ("年度扫描·战后分配", WartimeCustodySystem.TryMonthlyScan),
        ("年度扫描·羁縻边防", JimiSystem.TryMonthlyScan),
        ("年度扫描·行政区划界", InternalBoundarySystem.TryYearlyScan),
        ("年度扫描·法理亲疏", TitleAffinitySystem.TryYearlyScan),
        ("年度扫描·国债", StateDebtSystem.TryMonthlyScan),
        ("年度扫描·还于旧都", CoreCapitalRestorationSystem.TryMonthlyScan),
        ("年度扫描·战争赔款", WarReparationsSystem.TryMonthlyScan),
        ("年度扫描·海上商路", TradeRouteSystem.TryMonthlyScan),
        ("年度扫描·附庸描边", VassalColorService.TickReassert),
        ("年度扫描·封建贡赋", FeudalVassalService.TryYearlyTribute),
        ("年度扫描·名将名臣", FamousTalentSystem.TryYearlyScan),
        ("年度扫描·和亲互市", FrontierRelations.TryYearlyScan),
        ("年度扫描·兼领称号", CoTitleSystem.TryYearlyScan),
        ("年度扫描·都督", CommandAreaSystem.TryYearlyScan),
        ("年度扫描·边镇", BorderPostSystem.TryYearlyScan),
        ("年度扫描·宗教", ReligiousTension.TryYearlyScan),
        // 原版写书、新文化、文化分裂、宗教分裂、新语言、新宗教、宗教仪式这几项谋划改按国家年结触发(见 KingdomIdentityEvents)
        ("年度扫描·国家文教", KingdomIdentityEvents.TryYearlyScan),
        ("年度扫描·大国通好", GreatPowerDiplomacy.TryYearlyScan),
        ("年度扫描·世界格局", WorldOrderSystem.TryYearlyScan),
        ("年度扫描·近代外交", ModernDiplomacySystem.TryMonthlyScan),
        ("年度扫描·制度接触", InstitutionSystem.TryYearlyWorldPass),
        ("年度扫描·制度·王国", InstitutionSystem.TryYearlyKingdomScan),
        ("年度扫描·教廷诊断", PapacySystem.TryYearlyDiagnose),
        ("年度扫描·旧制", LegacyInstitutionSystem.TryYearlyScan),
        ("年度扫描·游牧劫掠", NomadRaidSystem.TryMonthlyScan),
        ("年度扫描·远战清理", WarReach.TryMonthlyScan),
        ("年度扫描·国号文化", NameCultureRepair.TryYearlyScan),
        ("年度扫描·历年城数", NationAnnals.YearlyMarks),
        ("年度扫描·人生事件", LifeEvents.TryYearlyScan)
    };
    private static int _worldScanFrame = -1;
    private const int SurrenderCheckEvery = 10;
    private const int SlowHookCitiesPerFrame = 3;

    // 一帧轮一项(按虚拟帧号，见 SimTicks)：原版模拟几帧并一遍时，这几帧轮到的几项依次都做，一项一个世界年里查的次数不变
    private static void RunWorldYearlyScans()
    {
        int frame = EmpireCraft.Scripts.HelperFunc.SimTicks.Frame;
        if (frame == _worldScanFrame) return;
#if EC_SERVER
        // 独立核心隔几十帧才更新一遍城，只做当帧那一项的话，间隔与项数有公约数时一半的项永远轮不到：隔过去的帧都补上
        int span = Math.Min(_worldScanFrame < 0 ? 1 : Math.Max(1, frame - _worldScanFrame), WorldYearlyScans.Length);
#else
        int span = Math.Min(EmpireCraft.Scripts.HelperFunc.SimTicks.Span, WorldYearlyScans.Length);
#endif
        int from = _worldScanFrame < 0 || frame < _worldScanFrame ? frame - span + 1 : Math.Max(_worldScanFrame + 1, frame - span + 1);
        _worldScanFrame = frame;
        for (int at = from; at <= frame; at++)
        {
            int index = ((at % WorldYearlyScans.Length) + WorldYearlyScans.Length) % WorldYearlyScans.Length;
            using (FrameProfiler.Measure(WorldYearlyScans[index].label)) WorldYearlyScans[index].scan();
        }
        // 名册上没有实体的人的名望年入：开轮后每帧推进(同族谱年度身故队列)，不跟上面轮流——轮一圈三十多帧，一轮常跨年少记(见 RenownSystem)
        using (FrameProfiler.Measure("年度扫描·名册名望")) RenownSystem.TryYearlyScan();
        // 到期后分帧推进的年度扫描(宗教、科技、制度漂移)：每帧在共用预算内接着做(见 YearlySlices)
        EmpireCraft.Scripts.HelperFunc.YearlySlices.PumpAll();
    }

    // 按帧号轮转的钩子这一遍轮不轮到这座城：原版模拟几帧并一遍(span 帧)时，这几帧里只要有一帧轮到就做
    // (span 为 1 时就是 (key + frame) % every == 0)
    private static bool Due(long key, int frame, int span, int every)
    {
        if (every <= 1 || span >= every) return true;
        long slot = (key + frame) % every;
        if (slot < 0) slot += every;
        return slot < span;
    }

    public static void city_update(City __instance, float pElapsed)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
#if !EC_SERVER
        // 暂停(含开着窗口)时世界停着：原版照样逐城更新，这几个钩子跑了也白跑(用户 2026-11-29 嫌暂停时帧率低)
        if (World.world != null && World.world.isPaused()) return;
#endif

        // 守城军已经被打到 3 人及以下时：
        // 只要敌对帝国的 Warrior 实际进入本城市任意 Zone，
        // 该城立即归降。
        // 每座城每帧都跑：分段累计计时，每 10 秒在日志里报一次平均每帧耗时(见 FrameProfiler)
        // 这几项按年、按月更新就够，不用每座城每帧都查：
        //   入城归降每座城每 10 帧查一次，境内没有外国士兵的直接略过；土地经济、占领扩散、城市就业每帧只轮到约 3 座城
        //   (100 多座城大约两秒轮一遍；游戏开得再快，这几项的总开销也不会跟着翻倍)
        // 帧号按虚拟帧号算(见 SimTicks)：原版模拟几帧并一遍时把这几帧轮到的城一并查掉
        int frame = EmpireCraft.Scripts.HelperFunc.SimTicks.Frame, span = EmpireCraft.Scripts.HelperFunc.SimTicks.Span;
        long cityKey = __instance.data?.id ?? 0L;
        if (Due(cityKey, frame, span, SurrenderCheckEvery) && ForeignTroopsIn(__instance))
            using (FrameProfiler.Measure("城市钩子·入城归降")) TryImmediateSurrenderOnImperialArmyArrival(__instance);
        int cycle = Math.Max(1, (World.world?.cities?.Count ?? 1) / SlowHookCitiesPerFrame);
        if (Due(cityKey, frame, span, cycle))
        {
            using (FrameProfiler.Measure("城市钩子·土地经济")) LandEconomySystem.UpdateCity(__instance);
            using (FrameProfiler.Measure("城市钩子·占领扩散")) __instance.TryYearlyOccupationSpread();
            using (FrameProfiler.Measure("城市钩子·城市就业")) UrbanEmploymentSystem.UpdateCity(__instance);
        }
        // 无小人模式：城主一空缺立即从人口里补位
        // 这两项几乎每遍都是空跑：真轮到才开计时段(诊断日志开着时，几百座城逐遍空记比活本身还贵)
        if (CityPopulationSystem.LeaderCheckDue(__instance))
            using (FrameProfiler.Measure("城市钩子·城主补位")) CityPopulationSystem.EnsureLeader(__instance, spread: true);
        if (_worldScanFrame != frame)
        {
            using (FrameProfiler.Measure("城市钩子·兵力峰值")) SamplePeakWarriors();
            using (FrameProfiler.Measure("城市钩子·年度扫描")) RunWorldYearlyScans();
        }

        /*
        if (__instance.hasTitle())
        {
            if (__instance.GetTitle() != null)
            {
                __instance.GetTitle().isBeenControlled();
            }
        }
        */
    }

    /// <summary>
    /// 城市低兵力时，检测敌对帝国 Warrior 是否已经实际进入该城市。
    /// 满足条件后直接调用 finishCapture，而不是 setKingdom：
    /// 这样仍然会进入本 CityPatch 已有的 FinishedCapture 逻辑，
    /// 包括可占领战争、帝国压力投降、占领清理、日志等。
    /// 劫掠战争不转移城市，因此不能由这里触发自动归降。
    /// </summary>
    private const int ImperialArrivalSurrenderPeakWarriors = 10;

    // 境内有没有外国士兵：每帧头一回问时把士兵过一遍，只看脚下是谁家的城，不问战争
    private static bool ForeignTroopsIn(City city)
    {
        int frame = Time.frameCount;
        if (_foreignTroopsFrame != frame)
        {
            _foreignTroopsFrame = frame;
            _citiesWithForeignTroops.Clear();
            if (World.world?.units != null)
                using (FrameProfiler.Measure("城市钩子·找入境外军"))
                    foreach (Actor actor in World.world.units)
                    {
                        if (actor == null || !actor.isWarrior() || !actor.isAlive() || actor.isRekt()) continue;
                        City entered = actor.current_tile?.zone?.city;
                        if (entered != null && entered.kingdom != actor.kingdom) _citiesWithForeignTroops.Add(entered);
                    }
        }
        return _citiesWithForeignTroops.Contains(city);
    }

    // 各国兵力的历来最高(判"曾经有过军队后崩溃"，另供战线崩溃、收拾残局比对)：有仗打的国每月记一回，各国错开。
    // 以前跟着入城归降逐城查，每国每个世界秒把全国的兵额重算一遍；兵额按月才变。
    // 军团开着时只有归降看它、过了那道门槛就够用，过了的半年记一回(不开军团时战线崩溃拿它当满编，照旧每月)
    private const double PeakSampleSeconds = 5d;
    private const double PeakSettledSeconds = 30d;
    private static readonly Dictionary<Kingdom, double> _peakSampleAt = new();

    private static void SamplePeakWarriors()
    {
        if (World.world?.kingdoms == null) return;
        double now = World.world.getCurWorldTime();
        if (_peakSampleAt.Count > 1024) _peakSampleAt.Clear();
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            bool known = _peakSampleAt.TryGetValue(kingdom, out double at);
            if (known && now < at && at - now <= PeakSettledSeconds) continue;
            if (kingdom.cities.Count == 0 || EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(kingdom)) continue;
            KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
            bool seasoned = data.peak_warriors >= ImperialArrivalSurrenderPeakWarriors;
            double every = seasoned && CorpsSystem.Enabled ? PeakSettledSeconds : PeakSampleSeconds;
            _peakSampleAt[kingdom] = now + (known ? every : every * ((kingdom.data.id & 15) + 1) / 16d);
            // 读档后头一回：记过的只排期，不挤在一帧里全算
            if (!known && seasoned) continue;
            Kingdom core = FrontSystem.Realm(kingdom);
            if (!HasEnemies(kingdom) && (core == null || !HasEnemies(core))) continue;
            int strength = SurrenderStrength(kingdom, kingdom.GetEmpire());
            if (strength > data.peak_warriors) data.peak_warriors = strength;
        }
    }

    // 存档后清理：去掉已消亡城市的重试冷却记录
    public static void PruneDeadCityCaches()
    {
        foreach (City city in _imperialArrivalSurrenderCooldown.Keys.Where(city => city == null || city.isRekt()).ToList())
            _imperialArrivalSurrenderCooldown.Remove(city);
    }

    private static void TryImmediateSurrenderOnImperialArmyArrival(City city)
    {
        if (city == null || city.isRekt())
            return;

        if (city.kingdom == null || city.kingdom.isRekt())
            return;

        // 避免重入。
        if (_imperialArrivalSurrenderGuard.Contains(city))
            return;
        if (_imperialArrivalSurrenderCooldown.TryGetValue(city, out double failedAt))
        {
            if (Date.getMonthsSince(failedAt) < ImperialArrivalSurrenderRetryMonths) return;
            _imperialArrivalSurrenderCooldown.Remove(city);
        }

        // 不再只看 city.kingdom.hasEnemies()：帝国战争可能只登记在帝国核心国上，地方王国本身未必 hasEnemies()。
        // 本国与所在帝国的中央都没有敌国的城不查(以前每座城每十帧都把全国兵力、动员余量算一遍，性能日志里每帧 7 毫秒)
        Kingdom defenderKingdom = city.kingdom;
        Kingdom realmCore = FrontSystem.Realm(defenderKingdom);
        if (!HasEnemies(defenderKingdom) && (realmCore == null || !HasEnemies(realmCore))) return;

        // 独立国按全国兵力；帝国成员按全帝国兵力，避免弱小诸侯在两支帝国军之间反复归附。
        Empire defendingEmpire = defenderKingdom.GetEmpire();
        // 无小人模式：太平时只留少数将领，还能按战时兵额动员的不算"兵败"
        int kingdomWarriors = SurrenderStrength(defenderKingdom, defendingEmpire);
        KingdomExtension.KingdomExtraData defenderData = defenderKingdom.GetOrCreate();
        if (kingdomWarriors > defenderData.peak_warriors) defenderData.peak_warriors = kingdomWarriors;

        // 守方整体只剩 0 / 1 / 2 / 3 个 Warrior 时，
        // 才允许帝国军入城触发该城立即归降。
        if (kingdomWarriors > ImperialArrivalSurrenderWarriorThreshold)
            return;
        // 而且必须是"曾经有过军队后崩溃"：新立国(比如刚起事的叛军)还没来得及征兵，不算崩溃
        if (defenderData.peak_warriors < ImperialArrivalSurrenderPeakWarriors)
            return;

        EnsureImperialPresenceCache();

        if (!_imperialAttackerByCity.TryGetValue(city, out Kingdom attackerKingdom))
            return;

        if (!IsValidImperialSurrenderAttacker(city, attackerKingdom))
            return;

        // 同帧各城共用动员统计；真正转移城市前再核对，避免本帧刚征兵或切换军制时误降。
        if (CityPopulationSystem.AbstractPopulationEnabled)
        {
            int fresh = (defendingEmpire != null && !defendingEmpire.IsArchived() && !defendingEmpire.isRekt()
                ? GetEmpireLivingWarriorCount(defendingEmpire) : GetKingdomLivingWarriorCount(defenderKingdom)) +
                CityPopulationSystem.MobilizableReserve(defenderKingdom, true);
            if (fresh > defenderData.peak_warriors) defenderData.peak_warriors = fresh;
            if (fresh > ImperialArrivalSurrenderWarriorThreshold) return;
            kingdomWarriors = fresh;
        }

        try
        {
            _imperialArrivalSurrenderGuard.Add(city);

            // 直接走原版/本模组“完成占领”的入口。
            //
            // 不直接 city.joinAnotherKingdom()，
            // 因为 finishCapture 已被本 CityPatch Patch，
            // 会继续执行游牧扩张、迫使朝贡、圣战、
            // 藩王索取皇位、帝国压力投降等现有规则。
            LogService.LogInfo(
                $"国家兵力崩溃，城市立即归降：{city.name}，{defenderKingdom.name}全国剩余士兵={kingdomWarriors}，归降于={attackerKingdom.name}");

            city.finishCapture(attackerKingdom);
            if (!city.isRekt() && city.kingdom == defenderKingdom)
            {
                _imperialArrivalSurrenderCooldown[city] = World.world.getCurWorldTime();
                LogService.LogWarning(
                    $"入城即降未能让城市易主，{ImperialArrivalSurrenderRetryMonths}个月内不再重试：城市={city.name}, 攻方={attackerKingdom.name}");
            }
        }
        catch (Exception e)
        {
            _imperialArrivalSurrenderCooldown[city] = World.world.getCurWorldTime();
            LogService.LogWarning(
                $"帝国军入城即降失败：城市={city?.name}, 攻方={attackerKingdom?.name}, {e.Message}");
        }
        finally
        {
            _imperialArrivalSurrenderGuard.Remove(city);
        }
    }

    /// <summary>
    /// 返回整个 Kingdom 当前所有存活 Warrior 的总数。
    ///
    /// 注意：
    /// - 不按 City 统计；
    /// - 士兵人在国外、前线、船上或其他城市，只要 actor.kingdom == kingdom，
    ///   且仍然存活并且 isWarrior()，都算作这个国家的兵力。
    /// </summary>
    // 全帝国兵力：同一帧内各城共用(随王国兵力缓存一起按帧清空)
    private static readonly Dictionary<long, int> _empireLivingWarriorCounts = new();

    // 守方兵力(活着的兵连同还能动员的余量)：同一国一个世界秒内各城共用。以前按帧缓存，交战各国的城错开着查，
    // 几乎每帧都把全国各城的兵额重算一遍(12-15 日志入城归降每帧 1.6 毫秒)；真要归降前另按当场的核对(见调用处)
    private const double SurrenderStrengthSeconds = 1d;
    private static readonly Dictionary<Kingdom, (double at, int strength)> _surrenderStrength = new();

    // 有没有敌国，同一遍(虚拟帧)里每国只问一次(用户 2026-12-18 大图后期入城归降每帧近两毫秒：原版 hasEnemies 每问一次
    // 都把全世界的战争过一遍，太平的城也每十帧问两回)
    private static readonly Dictionary<Kingdom, bool> EnemiesThisTick = new();
    private static int _enemiesTick = -1;

    private static bool HasEnemies(Kingdom kingdom)
    {
        int tick = EmpireCraft.Scripts.HelperFunc.SimTicks.Frame;
        if (tick != _enemiesTick)
        {
            _enemiesTick = tick;
            EnemiesThisTick.Clear();
        }
        if (EnemiesThisTick.TryGetValue(kingdom, out bool cached)) return cached;
        bool enemies = kingdom.hasEnemies();
        EnemiesThisTick[kingdom] = enemies;
        return enemies;
    }

    private static int SurrenderStrength(Kingdom kingdom, Empire empire)
    {
        double now = World.world?.getCurWorldTime() ?? 0d;
        if (_surrenderStrength.TryGetValue(kingdom, out var cached) && now >= cached.at && now - cached.at < SurrenderStrengthSeconds)
            return cached.strength;
        int strength = (empire != null && !empire.IsArchived() && !empire.isRekt()
            ? GetEmpireLivingWarriorCount(empire) : GetKingdomLivingWarriorCount(kingdom)) + CityPopulationSystem.MobilizableReserve(kingdom);
        if (_surrenderStrength.Count > 1024) _surrenderStrength.Clear();
        _surrenderStrength[kingdom] = (now, strength);
        return strength;
    }

    private static int GetEmpireLivingWarriorCount(Empire empire)
    {
        EnsureKingdomWarriorCountCache();
        if (_empireLivingWarriorCounts.TryGetValue(empire.id, out int cached)) return cached;
        int total = 0;
        List<Kingdom> members = empire.kingdoms_list;
        if (members != null)
            for (int i = 0; i < members.Count; i++)
            {
                Kingdom member = members[i];
                if (member != null && !member.isRekt() && _kingdomLivingWarriorCounts.TryGetValue(member, out int count))
                    total += count;
            }
        _empireLivingWarriorCounts[empire.id] = total;
        return total;
    }

    private static int GetKingdomLivingWarriorCount(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt())
            return 0;

        EnsureKingdomWarriorCountCache();

        return _kingdomLivingWarriorCounts.TryGetValue(kingdom, out int count)
            ? count
            : 0;
    }

    private static void EnsureKingdomWarriorCountCache()
    {
        int frame = Time.frameCount;

        if (_kingdomWarriorCountCacheFrame == frame)
            return;

        _kingdomWarriorCountCacheFrame = frame;
        _kingdomLivingWarriorCounts.Clear();
        _empireLivingWarriorCounts.Clear();

        if (World.world == null || World.world.units == null)
            return;

        foreach (Actor actor in World.world.units)
        {
            if (actor == null ||
                !actor.isAlive() ||
                actor.isRekt() ||
                !actor.isWarrior())
            {
                continue;
            }

            Kingdom kingdom = actor.kingdom;

            if (kingdom == null || kingdom.isRekt())
                continue;

            _kingdomLivingWarriorCounts.TryGetValue(kingdom, out int count);
            _kingdomLivingWarriorCounts[kingdom] = count + 1;
        }
    }

    /// <summary>
    /// 每帧最多扫描一次所有 Actor。
    ///
    /// 判断“到达该地”的标准：
    /// Warrior.current_tile.zone.city == city
    ///
    /// 即只要士兵脚下的 Zone 属于该城市，就算已经真正进入城市领土，
    /// 不要求必须抵达中心格。
    /// </summary>
    private static void EnsureImperialPresenceCache()
    {
        int frame = Time.frameCount;

        if (_imperialPresenceCacheFrame == frame)
            return;

        _imperialPresenceCacheFrame = frame;
        _imperialAttackerByCity.Clear();

        if (World.world == null || World.world.units == null)
            return;

        foreach (Actor actor in World.world.units)
        {
            if (actor == null || !actor.isAlive() || actor.isRekt())
                continue;

            if (!actor.isWarrior())
                continue;

            Kingdom troopKingdom = actor.kingdom;

            if (troopKingdom == null || troopKingdom.isRekt())
                continue;

            // 必须是真正的帝国体系军队：
            // 帝国核心国或帝国成员国均可。
            Empire attackerEmpire = troopKingdom.GetEmpire();
            if (attackerEmpire == null && !troopKingdom.IsEmpire())
                continue;

            WorldTile tile = actor.current_tile;
            TileZone zone = tile?.zone;
            City enteredCity = zone?.city;

            if (enteredCity == null || enteredCity.isRekt())
                continue;

            Kingdom defenderKingdom = enteredCity.kingdom;

            if (defenderKingdom == null ||
                defenderKingdom == troopKingdom ||
                defenderKingdom.isRekt())
            {
                continue;
            }

            // 同一帝国内部不触发投降。
            if (defenderKingdom.IsInSameEmpire(troopKingdom))
                continue;

            // 关键修正：
            // 不再要求 troopKingdom 自己必须直接和 defenderKingdom 开战。
            //
            // 帝国战争中常见情况：
            //   CoreKingdom A <-> CoreKingdom B 正在战争
            //   但实际进入城市的是 A 帝国下属 Kingdom C 的士兵。
            //
            // ResolveImperialCaptureKingdom 会把这种情况解析到真正的参战方。
            Kingdom captureKingdom =
                ResolveImperialCaptureKingdom(
                    troopKingdom,
                    defenderKingdom);

            if (captureKingdom == null)
                continue;

            // 如果多个帝国同时进入同一城市，
            // 当前帧保留第一个有效敌对帝国。
            if (!_imperialAttackerByCity.ContainsKey(enteredCity))
            {
                _imperialAttackerByCity[enteredCity] = captureKingdom;
            }
        }
    }

    private static bool IsValidImperialSurrenderAttacker(
        City city,
        Kingdom attackerKingdom)
    {
        if (city == null ||
            attackerKingdom == null ||
            attackerKingdom.isRekt())
        {
            return false;
        }

        Kingdom defenderKingdom = city.kingdom;

        if (defenderKingdom == null ||
            defenderKingdom.isRekt() ||
            defenderKingdom == attackerKingdom)
        {
            return false;
        }

        if (!attackerKingdom.IsInEmpire() &&
            !attackerKingdom.IsEmpire())
        {
            return false;
        }

        if (defenderKingdom.IsInSameEmpire(attackerKingdom))
            return false;

        // attackerKingdom 已经由 ResolveImperialCaptureKingdom
        // 解析成真正可代表此次战争的一方。
        return AreEligibleImmediateSurrenderWarSides(
            attackerKingdom,
            defenderKingdom);
    }

    /// <summary>
    /// 从“实际进入城市的士兵所属 Kingdom”
    /// 解析出应该用于 finishCapture 的真正参战 Kingdom。
    ///
    /// 支持：
    /// 1. 成员国直接参战；
    /// 2. 帝国核心国参战、成员国士兵作战；
    /// 3. 双方都是帝国，战争登记在两个 CoreKingdom 上。
    /// </summary>
    private static Kingdom ResolveImperialCaptureKingdom(
        Kingdom troopKingdom,
        Kingdom defenderKingdom)
    {
        if (troopKingdom == null ||
            defenderKingdom == null)
        {
            return null;
        }

        Empire attackerEmpire =
            troopKingdom.GetEmpire();

        Kingdom attackerCore =
            attackerEmpire?.CoreKingdom;

        // 某些实现中核心国的 GetEmpire() 可能为空，
        // 但 IsEmpire() 为 true，此时本身就是战争核心。
        if (attackerCore == null &&
            troopKingdom.IsEmpire())
        {
            attackerCore = troopKingdom;
        }

        Empire defenderEmpire =
            defenderKingdom.GetEmpire();

        Kingdom defenderCore =
            defenderEmpire?.CoreKingdom;

        if (defenderCore == null &&
            defenderKingdom.IsEmpire())
        {
            defenderCore = defenderKingdom;
        }

        // 1. 实际部队所属国家自己就是直接参战方。
        if (AreDirectlyAtWarForImmediateSurrender(
                troopKingdom,
                defenderKingdom))
        {
            return troopKingdom;
        }

        // 2. 攻方核心国 vs 当前守城国。
        if (attackerCore != null &&
            AreDirectlyAtWarForImmediateSurrender(
                attackerCore,
                defenderKingdom))
        {
            return attackerCore;
        }

        // 3. 实际部队所属国 vs 守方帝国核心。
        if (defenderCore != null &&
            AreDirectlyAtWarForImmediateSurrender(
                troopKingdom,
                defenderCore))
        {
            return troopKingdom;
        }

        // 4. 最常见的帝国战争：
        //    攻方 CoreKingdom vs 守方 CoreKingdom。
        if (attackerCore != null &&
            defenderCore != null &&
            AreDirectlyAtWarForImmediateSurrender(
                attackerCore,
                defenderCore))
        {
            return attackerCore;
        }

        return null;
    }

    private static bool AreEligibleImmediateSurrenderWarSides(
        Kingdom attackerKingdom,
        Kingdom defenderKingdom)
    {
        if (attackerKingdom == null ||
            defenderKingdom == null)
        {
            return false;
        }

        if (AreDirectlyAtWarForImmediateSurrender(
                attackerKingdom,
                defenderKingdom))
        {
            return true;
        }

        Empire attackerEmpire =
            attackerKingdom.GetEmpire();

        Kingdom attackerCore =
            attackerEmpire?.CoreKingdom;

        if (attackerCore == null &&
            attackerKingdom.IsEmpire())
        {
            attackerCore = attackerKingdom;
        }

        Empire defenderEmpire =
            defenderKingdom.GetEmpire();

        Kingdom defenderCore =
            defenderEmpire?.CoreKingdom;

        if (defenderCore == null &&
            defenderKingdom.IsEmpire())
        {
            defenderCore = defenderKingdom;
        }

        if (attackerCore != null &&
            AreDirectlyAtWarForImmediateSurrender(
                attackerCore,
                defenderKingdom))
        {
            return true;
        }

        if (defenderCore != null &&
            AreDirectlyAtWarForImmediateSurrender(
                attackerKingdom,
                defenderCore))
        {
            return true;
        }

        if (attackerCore != null &&
            defenderCore != null &&
            AreDirectlyAtWarForImmediateSurrender(
                attackerCore,
                defenderCore))
        {
            return true;
        }

        return false;
    }

    private static bool AreDirectlyAtWarForImmediateSurrender(
        Kingdom a,
        Kingdom b)
    {
        if (a == null ||
            b == null ||
            a == b ||
            a.isRekt() ||
            b.isRekt())
        {
            return false;
        }

        try
        {
            foreach (War war in a.getWars())
            {
                if (war == null ||
                    !war.isAlive() ||
                    war.hasEnded() ||
                    war.GetEmpireWarType() == EmpireWarType.劫掠)
                {
                    continue;
                }

                bool oppositeSides =
                    (war.isAttacker(a) && war.isDefender(b)) ||
                    (war.isDefender(a) && war.isAttacker(b));

                if (oppositeSides)
                    return true;
            }
        }
        catch
        {
            // 战争正在结束时，列表可能被原版同时修改；本帧不触发归降即可。
        }

        return false;
    }
    public static bool removeObject(CityManager __instance, City pObject)
    {
        if (CityTerritoryProtection.ShouldPreventDestruction(pObject))
        {
            FiscalDiagnostics.Count("保城拦截");
            return false;
        }
        // 保城开关开着、活城却仍被移除时记下原因(领土被蚕食光等)，便于追查"开关没生效"的路径；
        // 换地图时旧城先被标记死亡，不会触发这条
        if (EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_prevent_city_destroy?.isEnabled() == true &&
            pObject?.data != null && pObject.isAlive() && !ModClass.IS_CLEAR &&
            !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pObject))
            NeoModLoader.services.LogService.LogWarning(
                $"[EmpireCraft][保城] 城市 {pObject.data.name} 仍被移除：领土 {pObject.zones?.Count ?? -1} 块，" +
                $"背景人口 {EmpireCraft.Scripts.GeneralSystems.CityPopulationSystem.GetBackgroundTotal(pObject):0}");
        return true;
    }

    public static void setKingdom(City __instance, Kingdom pKingdom)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        Regime regime = pKingdom.GetRegime();
        if (regime != null)
        {
            CityType cityType = EmpireCraftKingdomBehCheckKingdomType.CalcCityType(pKingdom);
            __instance.SetCityType(cityType);
            if (regime.bureau_config?.cities != null &&
                regime.bureau_config.cities.TryGetValue(cityType, out BureauSetting citySetting) && citySetting != null)
            {
                OfficeObject officeObject = __instance.GetOffice();
                if (officeObject != null) officeObject.InitialOffice(citySetting, isNew: false);
                else
                {
                    officeObject = new OfficeObject();
                    officeObject.InitialOffice(citySetting);
                    __instance.SetOffice(officeObject);
                }
                officeObject.regimeType = regime.type;
            }
        }

        if (pKingdom.IsInEmpire())
        {
            var empire = pKingdom.GetEmpire();
            if (empire != null)
            {
                empire.cities_list.Add(__instance);
                empire.cities_list = empire.cities_list.Distinct().ToList();
            }
        }
    }

    public static void setKingdom_Postfix(City __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (__instance.kingdom?.GetRegime() != null) __instance.RefreshCityDisplayName();
        OccupationReadIndex.Invalidate(__instance);
        if (__instance.hasTitle())
        {
            __instance.GetTitle().isBeenControlled();
        }
    }
    
    //创建新城市时触发
    // 城邦：开国之城定国名，之后新建的城独立为殖民城邦
    public static void CityBuilt(City __result, Actor pActor)
    {
        // 预划县址：哪条路建的城落在没设县的县址里，就是这一县的县城(见 WildernessPlotSystem.OnCityBuilt)，所以放在各条路的提前返回之前
        WildernessPlotSystem.OnCityBuilt(__result);
        // 独立核心里建城不起名(只留"City N")：照本城文化起一个(见 TemplateNameRepair.NameCity)；县址定好的名字不动
        TemplateNameRepair.NameCity(__result, pActor);
        if (StateSettlementSystem.CreatingCity) return; // 国家移民安置完毕后再处理城邦独立。
        if (CityPlacementSystem.Placing) return; // 营建页「建城」：新城归所点地方的国家，不独立、不分部落
        if (TransmigrantSystem.Landing) return; // 穿越降临：落脚的城就是新国家的都城(见 TransmigrantSystem.Land)
        if (ColonySystem.Founding) return; // 殖民船建的城：编进殖民地(见 ColonySystem.Arrive)
        if (EmpireCraft.Scripts.GeneralSystems.WorldMap.WorldMapScenario.Building) return; // 世界地图开局摆城：按时代格局归国，不分部落、不分殖民城邦
        if (__result == null || EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__result)) return;
        CityStateService.OnCityBuilt(__result, pActor);
        // 部落、方国的族人新建的城分出去成为新部落(见 TribalFissionService)
        TribalFissionService.OnCityBuilt(__result, pActor);
    }

    public static void newCity(City __instance, Actor pActor)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        CultureService.InitializeCityCulture(__instance);
        if (pActor != null && !pActor.hasCulture())
            CultureService.SyncActorToCityMainCulture(pActor, __instance);
    }

    public static bool zone_steal(CityBehBorderSteal __instance, City pCity)
    {
        // 原版侵蚀先移除邻城地块，再加给本城：即使尚未满额也会永久改变城市边界。
        // 模组战争使用临时占领与整城划归，在入口拦下，不能等 addZone 时才拒绝。
        return EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pCity);
    }

    public static bool destroy_city(City __instance)
    {
        // 拦截必须发生在法理、宗教及帝国列表清理之前。
        if (CityTerritoryProtection.ShouldPreventDestruction(__instance))
        {
            FiscalDiagnostics.Count("保城拦截");
            return false;
        }
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        foreach (var religion in World.world.religions)
        {
            // 圣地毁了，迁到信众最多的城(以前取列表头一个)
            if (religion.GetCity() == __instance) ReligionSphere.RelocateHolyCity(religion, __instance);
        }

        if (__instance.hasKingdom())
        {
            var kingdom = __instance.kingdom;
            if (kingdom != null)
            {
                var empire = kingdom.GetEmpire();
                if (empire != null)
                {
                    empire.cities_list.Remove(__instance);
                }
            }
        }
        if (__instance.hasTitle())
        {
            __instance.GetTitle().removeCity(__instance);
        }
        EmpireCraft.Scripts.GeneralSystems.CityAssetSettlement.OnCityDestroyed(__instance);
        return true;
    }
    public static void removeData(City __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        OccupationReadIndex.Invalidate(__instance);
        __instance.RemoveExtraData<City, CityExtraData>();
        _imperialArrivalSurrenderCooldown.Remove(__instance);
    }
}
