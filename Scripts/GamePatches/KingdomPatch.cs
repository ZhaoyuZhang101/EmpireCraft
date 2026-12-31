using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.api.attributes;
using NeoModLoader.General;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.AI.KingdomAI;
using static EmpireCraft.Scripts.GameClassExtensions.KingdomExtension;

namespace EmpireCraft.Scripts.GamePatches;

public class KingdomPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(RefreshCapitalCityNames)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.setCapital), new[] { typeof(City) }),
            prefix: new HarmonyMethod(GetType(), nameof(RememberCapitalCity)),
            postfix: new HarmonyMethod(GetType(), nameof(RefreshCapitalCityNames))
        );
        new Harmony(nameof(RemovePatchData)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.Dispose)),
            prefix: new HarmonyMethod(GetType(), nameof(RemovePatchData))
        );         
        new Harmony(nameof(NewCivKingdom)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.newCivKingdom)),
            postfix: new HarmonyMethod(GetType(), nameof(NewCivKingdom))
        );
        // 王国资产不存档，读档时按建国者物种重算——非文明物种建的王国每次读档都会变回 null，
        // 随后加载单位时 City.isNeutral() 空引用，整个存档读不进来。读完王国数据立刻补上
        new Harmony(nameof(RepairAfterLoad)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.loadData), new[] { typeof(KingdomData) }),
            postfix: new HarmonyMethod(GetType(), nameof(RepairAfterLoad))
        );
        new Harmony(nameof(RepairBeforeRemoval)).Patch(
            AccessTools.Method(typeof(KingdomManager), nameof(KingdomManager.removeObject)),
            prefix: new HarmonyMethod(GetType(), nameof(RepairBeforeRemoval))
        );
        // 天子寄居诸镇的朝廷没有城、没有人口，也不当亡国撤掉(见 HegemonCourt.Lodged)
        new Harmony(nameof(KeepLodgedCourt)).Patch(
            AccessTools.DeclaredMethod(typeof(Kingdom), "isReadyForRemoval"),
            postfix: new HarmonyMethod(GetType(), nameof(KeepLodgedCourt))
        );
        new Harmony(nameof(new_emperor)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.setKing)),
            prefix: new HarmonyMethod(GetType(), nameof(before_new_emperor)),
            postfix: new HarmonyMethod(GetType(), nameof(new_emperor))
        );           
        new Harmony(nameof(emperor_left)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.removeKing)),
            prefix: new HarmonyMethod(GetType(), nameof(emperor_left))
        );             
        new Harmony(nameof(GetMaxCities)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.getMaxCities)),
            prefix: new HarmonyMethod(GetType(), nameof(GetMaxCities))
        );               
        new Harmony(nameof(removeData)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.Dispose)),
            prefix: new HarmonyMethod(GetType(), nameof(removeData))
        );
        new Harmony(nameof(countTotalWarriors)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.countTotalWarriors)),
            prefix: new HarmonyMethod(GetType(), nameof(countTotalWarriors)));
        new Harmony(nameof(getPopulationPeople)).Patch(
            AccessTools.Method(typeof(Kingdom), nameof(Kingdom.getPopulationPeople)),
            prefix: new HarmonyMethod(GetType(), nameof(getPopulationPeople)));
    }

    public static void RememberCapitalCity(Kingdom __instance, out City __state)
    {
        __state = __instance.capital;
        ReportRestoredCapitalTakeover(__instance);
    }

    // 还于旧都诊断：核心王国已坐镇记录旧都时还有人改它的首都——打出调用栈点名抢夺者。
    // (限频：每 10 秒最多一条，抓到元凶后随修复一起移除)
    private static float _capitalTakeoverLogAt;
    private static void ReportRestoredCapitalTakeover(Kingdom kingdom)
    {
        try
        {
            if (UnityEngine.Time.unscaledTime < _capitalTakeoverLogAt || kingdom?.capital == null) return;
            if (!EmpireCraft.Scripts.GeneralSystems.CoreCapitalRestorationSystem.IsAnchored(kingdom)) return;
            _capitalTakeoverLogAt = UnityEngine.Time.unscaledTime + 10f;
            NeoModLoader.services.LogService.LogWarning(
                $"[EmpireCraft][还于旧都诊断] {kingdom.name} 已坐镇记录旧都 {kingdom.capital.name}，仍被调用 setCapital。调用栈:\n" +
                new global::System.Diagnostics.StackTrace(2, false));
        }
        catch { }
    }

    public static void KeepLodgedCourt(Kingdom __instance, ref bool __result)
    {
        if (__result && EmpireCraft.Scripts.GeneralSystems.HegemonCourt.IsLodgedCourt(__instance)) __result = false;
    }

    public static void RefreshCapitalCityNames(Kingdom __instance, City __state)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance) ||
            __instance.GetRegime() == null) return;
        if (__state != null && !__state.isRekt()) __state.RefreshCityDisplayName();
        if (__instance.capital != null && __instance.capital != __state && !__instance.capital.isRekt())
            __instance.capital.RefreshCityDisplayName();
    }

    public static bool GetMaxCities(Kingdom __instance, ref int __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        int maxCities = __instance.getActorAsset().civ_base_cities;
        if (__instance.hasKing())
            maxCities += (int) __instance.king.stats["cities"];
        if (maxCities < 1)
            maxCities = 1;
        // A ruler's legal domain is administered through its title and does not consume
        // personal city capacity. Losing the title removes this allowance immediately.
        maxCities += __instance.CountDeJureCapacityExemptCities();
        __result = maxCities;
        return false;
    }

    public static void removeData(Kingdom __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (__instance == null)
        {
            return;
        }
        KingdomExtraData extraData = __instance.GetOrCreate();
        // 关押着的降兵放回原籍(见 CorpsSystem.Prisoners)
        EmpireCraft.Scripts.GeneralSystems.CorpsSystem.FreePrisoners(__instance);
        EmpireCraft.Scripts.GeneralSystems.ChivalrySystem.Disband(__instance);
        // 君主改纯数据的国：君位上的人先卸下来(见 KingdomRulers.OnRealmRemoved)
        KingdomRulers.OnRealmRemoved(__instance);
        foreach (Kingdom child in FeudalVassalService.GetDirectVassals(__instance).ToList())
            FeudalVassalService.Break(child);
        KingdomTitle mainTitle = ModClass.KINGDOM_TITLE_MANAGER.get(extraData.MainTitle);
        if (mainTitle != null)
        {
            mainTitle.EndJurisdiction(__instance, KingdomTitle.JurisdictionHolder);
            if (mainTitle.main_kingdom == __instance) mainTitle.main_kingdom = null;
        }
        KingdomTitle administrativeTitle = ModClass.KINGDOM_TITLE_MANAGER.get(extraData.AdministrativeTitle);
        administrativeTitle?.EndJurisdiction(__instance, KingdomTitle.JurisdictionAdministration);
        if (__instance.HasGivenAlliance())
        {
            __instance.RemoveGivenAlliance();
        }

        if (__instance.HasTakenAlliance())
        {
            __instance.RemoveTakenAlliance(recordHistory: false);
        }
        __instance.RemoveExtraData<Kingdom, KingdomExtraData>();
    }

    // 原版 setKing 的后缀：即位的后续都在模组自己的即位入口里(KingdomRulers.Enthroned，按人；君主改纯数据的国不经原版 setKing，
    // 由国官职就任时调同一个入口)，这里只是原版这条路的接头
    public static void new_emperor(Kingdom __instance, Actor pActor, bool pFromLoad, Actor __state)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (pActor == null || pActor.IsWarMachine()) return; // 被 before_new_emperor 拒绝的船只
        if (__instance.king != pActor) return; // 被宪制拒绝的即位不能继续转移宗族和法理头衔(君主改纯数据的国也走到这里返回：原版本体没跑)
        KingdomRulers.Enthroned(__instance, pActor, KingdomRulers.Predecessor.Of(__state), pFromLoad);
    }

    public static bool before_new_emperor(Kingdom __instance, Actor pActor, out Actor __state)
    {
        __state = __instance?.king;
        // 船只、战争机器不是人，不能当君主(不论哪条路径选出来的；读档时存档里已是船的也拒绝，由原版另选)
        if (pActor != null && pActor.IsWarMachine()) return false;
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (ModClass.IS_CLEAR || __instance == null) return true;
        // 君主改纯数据的国(见 KingdomRulers.DataMode)：不设原版 Kingdom.king，改成国官职任上这个人(KingdomRulers.Appoint，
        // 万世一系的血统门槛在那里判)。读档时原版照存档接回君主实体，读完再一并转成纯数据(见 KingdomRulers.TickConversion)
        if (KingdomRulers.DataMode(__instance) && Config.game_loaded && !SmoothLoader.isLoading())
        {
            if (pActor != null) KingdomRulers.Appoint(__instance, pActor);
            return false;
        }
        Empire empire = __instance.IsEmpire() ? __instance.GetEmpire() : null;
        if (ConstitutionalSuccessionSystem.ThroneBound(empire) &&
            !ConstitutionalSuccessionSystem.CanInherit(empire, pActor)) return false;
        __instance.SyncRealmTitlesFromRuler(__instance.king);
        return true;
    }

    // 原版 removeKing 的前缀：离位的事都在模组自己的离位入口里(KingdomRulers.LeavingVanilla → Left，防重入也在那边)
    public static bool emperor_left(Kingdom __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (ModClass.IS_CLEAR) return true;
        // 君主改纯数据的国：原版 king 本来就空着，"移走君主"就是国官职出缺(走离位入口、记空位，见 KingdomRulers.Vacate)；
        // 原版本体(改职业、记历任、置空、空位间隔)不用跑。读档还没转换的旧档(king 还在)照下面走
        if (KingdomRulers.DataMode(__instance) && __instance.king == null)
        {
            KingdomRulers.Vacate(__instance);
            return false;
        }
        // 同一国交接途中再进来：整个跳过(连原版本体)，hasKing() 照样返回 false，外层这次走完再移除先君
        return KingdomRulers.LeavingVanilla(__instance);
    }

    // 原版按建国者物种的 kingdom_id_civilization 取王国资产；非文明物种(动物、战争机器、别的模组单位)
    // 取到的是 null，这个王国之后每次被销毁都在 getColor 抛空引用、永远删不掉，日志每帧刷屏。
    // 建国时和销毁前都补一个文明资产
    private static KingdomAsset FallbackCivAsset(Kingdom kingdom)
    {
        string founder = kingdom?.data?.original_actor_asset;
        ActorAsset species = string.IsNullOrEmpty(founder) ? null : AssetManager.actor_library.get(founder);
        string id = species?.kingdom_id_civilization;
        if (!string.IsNullOrEmpty(id) && AssetManager.kingdoms.dict.TryGetValue(id, out KingdomAsset asset) &&
            asset.civ) return asset;
        return AssetManager.kingdoms.dict.TryGetValue("human", out asset) ? asset
            : AssetManager.kingdoms.list.FirstOrDefault(candidate => candidate.civ);
    }

    public static void RepairKingdomAsset(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.asset != null) return;
        kingdom.asset = FallbackCivAsset(kingdom);
        LogService.LogWarning($"[EmpireCraft] 王国 {kingdom.id} 缺少王国资产，已补为 {kingdom.asset?.id}");
    }

    public static void RepairBeforeRemoval(Kingdom pKingdom)
    {
        RepairKingdomAsset(pKingdom);
        // 分封制王室的城都丢光了：取而代之或同姓承统。要赶在政体、宗族清掉之前(见 ZhouAllegiance.Extinct)
        EmpireCraft.Scripts.GeneralSystems.ZhouAllegiance.Extinct(pKingdom);
    }

    public static void RepairAfterLoad(Kingdom __instance) => RepairKingdomAsset(__instance);

    public static void NewCivKingdom(Kingdom __instance, Actor pActor)
    {
        RepairKingdomAsset(__instance);
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        __instance.RememberInitialRandomKingdomName();
        __instance.SetLevel(4);
        __instance.SetEmpireID(-1L);
        CultureService.ApplyFounderCulture(__instance, pActor, preferDeJure: true);
        // 国号按立国者本人的原版文化起，文化定下后不合的按本国文化重起(见 NameCultureRepair)
        NameCultureRepair.RepairKingdom(__instance);
        Regime regime = __instance.GetRegime();
        if (regime == null)
        {
            __instance.SetRegimeType(RegimeType.Feudalism);
            __instance.LoadRegime();
            regime = __instance.GetRegime();
        }
        if (regime == null) return;
        regime.SetAllowDiplomacy(true);
        regime.SetAllowArmy(true);
        // 立国时文化没定下(或之前已有人取过政体)，政体会按默认值装成律令制(玩家 2026-10-22 反馈"全图律令制")：按文化改回
        CultureService.RepairDefaultRegime(__instance);
    }
    public static void RemovePatchData(Kingdom __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        Empire empire = __instance.GetEmpire();
        if (empire == null) return;
        if (__instance.IsEmpire())
        {
            empire.CheckDissolve(__instance);
        }
        else
        {
            empire.leave(__instance);
        }
    }
    public static bool countTotalWarriors(Kingdom __instance, ref int __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        var ed = __instance.GetOrCreate();
        if (ed is { last_cached_timestamp: > 0 })
        {
            __result = ed.cached_warriors;
            return false;
        }
        return true;
    }
    public static bool getPopulationPeople(Kingdom __instance, ref int __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (CityPopulationSystem.VanillaScale && CityPopulationSystem.AbstractPopulationEnabled)
        {
            // 原版判断要不要开战时按古代口径折户(见 NoCommonersPatch.WarNeedPopulation)
            __result = NoCommonersPatch.InWarNeedScope
                ? NoCommonersPatch.WarNeedScaled(__instance)
                : CityPopulationSystem.Households(__instance);
            return false;
        }
        var ed = __instance.GetOrCreate();
        if (ed is { last_cached_timestamp: > 0 })
        {
            __result = ed.cached_population;
            return false;
        }
        // 无小人模式：原版只数实体单位，补上各城的背景人口
        if (!CityPopulationSystem.AbstractPopulationEnabled) return true;
        int people = 0;
        if (__instance.units != null)
            foreach (Actor unit in __instance.units)
                if (unit != null && unit.isAlive() && unit.asset?.is_boat != true && unit.kingdom == __instance) people++;
        if (__instance.cities != null)
            foreach (City city in __instance.cities)
                people += CityPopulationSystem.BackgroundCount(city);
        __result = people;
        return false;
    }
}
