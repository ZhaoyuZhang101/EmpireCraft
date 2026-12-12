using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EpPathFinding.cs;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using ai.behaviours;
using EmpireCraft.Scripts.AI.ActorAI;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using static EmpireCraft.Scripts.GameClassExtensions.ActorExtension;

namespace EmpireCraft.Scripts.GamePatches;
public class ActorPatch : GamePatch
{
    public static readonly string[] BlockDecisions =
    {
        // 社交
        "socialize_initial_check",

        // 恋爱/生育
        "find_lover",
        "check_lover_city",
        "sexual_reproduction_try",
        "asexual_reproduction_divine",
        "asexual_reproduction_fission",
        "asexual_reproduction_budding",
        "asexual_reproduction_parthenogenesis",
        "asexual_reproduction_spores",
        "asexual_reproduction_vegetative",
        "status_soul_harvested",

        // 空闲闲逛/娱乐移动
        "random_move",
        "random_fun_move",
        "random_move_near_house",
        "random_move_towards_civ_building",
        "city_idle_walking"
    };
    public ModDeclare declare { get; set; }
    public static int startSessionMonth { get; set; }
    public static bool isReadyToSet = false;
    public void Initialize()
    {
        ActorPatch.startSessionMonth = Date.getMonthsSince(World.world.getCurSessionTime());
        ActorPatch.isReadyToSet = true;
        // Actor类的补丁

        new Harmony(nameof(set_actor_family_name)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setFamily)),
            postfix: new HarmonyMethod(GetType(), nameof(set_actor_family_name)));
        new Harmony(nameof(set_actor_clan_name)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setClan)),
            postfix: new HarmonyMethod(GetType(), nameof(set_actor_clan_name)));
        new Harmony(nameof(set_actor_culture)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setCulture)),
            postfix: new HarmonyMethod(GetType(), nameof(set_actor_culture)));
        new Harmony(nameof(set_actor_peerages)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setDefaultValues)),
            postfix: new HarmonyMethod(GetType(), nameof(set_actor_peerages)));
        new Harmony(nameof(removeData)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.Dispose)),
            postfix: new HarmonyMethod(GetType(), nameof(removeData)));
        new Harmony(nameof(beforeDispose)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.Dispose)),
            prefix: new HarmonyMethod(GetType(), nameof(beforeDispose)));
        new Harmony(nameof(Die)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.die)),
            prefix: new HarmonyMethod(GetType(), nameof(Die)));
        new Harmony(nameof(setArmy)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setArmy)),
            prefix: new HarmonyMethod(GetType(), nameof(setArmy)));
        new Harmony(nameof(removeFromArmy)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.removeFromArmy)),
            prefix: new HarmonyMethod(GetType(), nameof(removeFromArmy)));
        new Harmony(nameof(setKingdom)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setKingdom)),
            prefix: new HarmonyMethod(GetType(), nameof(setKingdom)));
        new Harmony(nameof(showTooltip)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.showTooltip)),
            prefix: new HarmonyMethod(GetType(), nameof(showTooltip)));
        new Harmony(nameof(setLover)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setLover)),
            postfix: new HarmonyMethod(GetType(), nameof(setLover)));
        new Harmony(nameof(setParent)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setParent1)),
            postfix: new HarmonyMethod(GetType(), nameof(setParent)));
        new Harmony(nameof(setParent2)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setParent2)),
            postfix: new HarmonyMethod(GetType(), nameof(setParent2)));
        new Harmony(nameof(setCity)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setCity)),
            postfix: new HarmonyMethod(GetType(), nameof(setCity)));
        new Harmony(nameof(actionLanded)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.actionLanded)),
            postfix: new HarmonyMethod(GetType(), nameof(actionLanded)));
        new Harmony(nameof(goTo)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.goTo), new[]
            {
                typeof(WorldTile), typeof(bool), typeof(bool), typeof(bool), typeof(int)
            }), prefix: new HarmonyMethod(GetType(), nameof(goTo)));
        new Harmony(nameof(UpdateAge)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.updateAge)),
            postfix: new HarmonyMethod(GetType(), nameof(UpdateAge)));
        new Harmony(nameof(CheckNaturalDeath)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.checkNaturalDeath)),
            prefix: new HarmonyMethod(GetType(), nameof(CheckNaturalDeath)));
        new Harmony(nameof(UpdateReligion)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setReligion)),
            postfix: new HarmonyMethod(GetType(), nameof(UpdateReligion)));
        new Harmony(nameof(UpdateStats)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.updateStats)),
            postfix: new HarmonyMethod(GetType(), nameof(UpdateStats)));
        new Harmony(nameof(GetHit)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.getHit)),
            prefix: new HarmonyMethod(GetType(), nameof(GetHit)));
        new Harmony(nameof(SetArmy)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.setArmy)),
            postfix: new HarmonyMethod(GetType(), nameof(SetArmy)));
        new Harmony(nameof(UpdateMovement)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.updateMovement)),
            postfix: new HarmonyMethod(GetType(), nameof(UpdateMovement)));
        new Harmony(nameof(IncreaseKills)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.increaseKills)),
            postfix: new HarmonyMethod(GetType(), nameof(IncreaseKills)));
        new Harmony(nameof(AddMoney)).Patch(
            AccessTools.Method(typeof(Actor), nameof(Actor.addMoney), new[] { typeof(int) }),
            prefix: new HarmonyMethod(GetType(), nameof(BeforeAddMoney)),
            postfix: new HarmonyMethod(GetType(), nameof(AddMoney)));
        new Harmony(nameof(RecordBoatTradeArrival)).Patch(
            AccessTools.Method(typeof(BehBoatMakeTrade), nameof(BehBoatMakeTrade.execute)),
            postfix: new HarmonyMethod(GetType(), nameof(RecordBoatTradeArrival)));
        new Harmony(nameof(BeforeTradeUnload)).Patch(
            AccessTools.Method(typeof(Actor), nameof(Actor.giveInventoryResourcesToCity)),
            prefix: new HarmonyMethod(GetType(), nameof(BeforeTradeUnload)),
            postfix: new HarmonyMethod(GetType(), nameof(AfterTradeUnload)));
        // 有小人的世界：小人砍树挖矿交进仓库记进物资账(见 GoodsLedger.Gathered)
        new Harmony(nameof(BeforeGatherUnload)).Patch(
            AccessTools.Method(typeof(Actor), nameof(Actor.giveInventoryResourcesToCity)),
            prefix: new HarmonyMethod(GetType(), nameof(BeforeGatherUnload)),
            postfix: new HarmonyMethod(GetType(), nameof(AfterGatherUnload)));
        new Harmony(nameof(CheckInside)).Patch(AccessTools.Method(typeof(Actor), nameof(Actor.u1_checkInside)),
            prefix: new HarmonyMethod(GetType(), nameof(CheckInside)));
        new Harmony(nameof(ShowWhisperTip)).Patch(AccessTools.Method(typeof(ActionLibrary), nameof(ActionLibrary.showWhisperTip)),
            prefix: new HarmonyMethod(GetType(), nameof(ShowWhisperTip)));
        new Harmony(nameof(SpawnSkeleton)).Patch(AccessTools.Method(typeof(ActionLibrary), nameof(ActionLibrary.spawnSkeleton)),
            prefix: new HarmonyMethod(GetType(), nameof(SpawnSkeleton)));
        // 骷髅法则关着：诅咒尸变、亡灵法师灾害也不出骷髅(2026-12-08 用户：世界法则不生效)
        new Harmony(nameof(TurnIntoSkeleton)).Patch(AccessTools.Method(typeof(ActionLibrary), nameof(ActionLibrary.turnIntoSkeleton)),
            prefix: new HarmonyMethod(GetType(), nameof(TurnIntoSkeleton)));
        new Harmony(nameof(SpawnNecromancer)).Patch(AccessTools.Method(typeof(DisasterLibrary), nameof(DisasterLibrary.spawnNecromancer)),
            prefix: new HarmonyMethod(GetType(), nameof(SpawnNecromancer)));
        // 社交法则关着：没有城的文明小人也停社交决策(setCity 那处只管进城的)(2026-12-08 用户：世界法则不生效)
        new Harmony(nameof(RegisterDecisions)).Patch(AccessTools.Method(typeof(Actor), "registerDecisions"),
            postfix: new HarmonyMethod(GetType(), nameof(RegisterDecisions)));
        LogService.LogInfo("角色补丁加载成功");
    }

    // Repairs passengers already stranded in a destroyed boat (e.g. from older saves),
    // which would otherwise throw a NullReferenceException every frame.
    public static void CheckInside(Actor __instance)
    {
        if (!__instance.is_inside_boat) return;
        Boat boat = __instance.inside_boat;
        if (boat?.actor != null && boat.actor.isAlive()) return;

        boat?.removePassenger(__instance);
        if (__instance.isAlive() && __instance.current_tile != null)
        {
            __instance.disembarkTo(boat, __instance.current_tile);
        }
        else
        {
            __instance.data.transportID = -1L;
            __instance.exitBoat();
        }
    }

    // showWhisperTip treats its argument as a locale key; the mod also passes already
    // formatted text, which logs "missing text" every time. Show such text as-is.
    // 原版把 $kingdom_A$/$kingdom_B$ 换成 kingdom.name(存档里的原始名，可能还是当年称帝时的旧名，
    // 如现代政府仍叫"越帝国")；这里换成与地图铭牌一致的显示名。
    public static bool ShowWhisperTip(string pText)
    {
        if (string.IsNullOrEmpty(pText)) return true;
        string text = LocalizedTextManager.stringExists(pText) ? LocalizedTextManager.getText(pText) : pText;
        if (Config.whisper_A != null)
            text = text.Replace("$kingdom_A$", EmpireCraftNamePlateLibrary.GetDisplayName(Config.whisper_A));
        if (Config.whisper_B != null)
            text = text.Replace("$kingdom_B$", EmpireCraftNamePlateLibrary.GetDisplayName(Config.whisper_B));
        WorldTip.showNow(text, pTranslate: false, "top", 6f);
        return false;
    }

    public static void BeforeAddMoney(Actor __instance, out int __state)
    {
        __state = __instance?.data?.money ?? 0;
    }

    public static void AddMoney(Actor __instance, int __0, int __state)
    {
        if (__instance?.data == null || __0 <= 0 || ActorMoneyTransfers.IsNonIncomeCredit(__instance)) return;
        int received = ActorMoneyTransfers.Received(__state, __instance.money, __0);
        if (received > 0) LandEconomySystem.RecordIncome(__instance, received);
    }

    public static void RecordBoatTradeArrival(Actor __0, BehResult __result)
    {
        if (__result == BehResult.Continue) ConstitutionalEconomySystem.RecordArrival(__0);
    }

    public static void BeforeTradeUnload(Actor __instance, out TradeDeliverySnapshot __state)
    {
        __state = ConstitutionalEconomySystem.BeforeUnload(__instance);
    }

    public static void AfterTradeUnload(Actor __instance, TradeDeliverySnapshot __state)
    {
        ConstitutionalEconomySystem.AfterUnload(__instance, __state);
    }

    public static void BeforeGatherUnload(Actor __instance, out GoodsLedger.Cargo __state)
    {
        __state = GoodsLedger.Gathered(__instance);
    }

    public static void AfterGatherUnload(GoodsLedger.Cargo __state)
    {
        GoodsLedger.Delivered(__state);
    }

    public static void UpdateMovement(Actor __instance, float pElapsed, float pWalkedDistance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        // 有敌军就打；
        // 自己土地被占且无敌军就夺回；
        // 敌方土地无敌军就占领。
        if (__instance.hasArmy() && EmpireCraftWorldLawLibrary.empirecraft_law_switch_occupy_mode.isEnabled()) 
        {
            EmpireCraftActorCheckWarriorMoveAdvanced.HandleCurrentZoneWarState(__instance);
        }
    }
    public static bool SpawnSkeleton(BaseSimObject pCaster, WorldTile pTile)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pCaster)) return true;
        return EmpireCraftWorldLawLibrary.empirecraft_law_allow_skeleton.isEnabled();
    }

    public static bool TurnIntoSkeleton(BaseSimObject pTarget, ref bool __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pTarget)) return true;
        if (EmpireCraftWorldLawLibrary.empirecraft_law_allow_skeleton.isEnabled()) return true;
        __result = false;
        return false;
    }

    public static bool SpawnNecromancer() => EmpireCraftWorldLawLibrary.empirecraft_law_allow_skeleton.isEnabled();

    public static void RegisterDecisions(Actor __instance)
    {
        if (EmpireCraftWorldLawLibrary.empirecraft_law_allow_social.isEnabled() || __instance?.decisions == null) return;
        // 只管文明小人(动物的生育决策不停)
        if (!__instance.isSapient() || EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        foreach (var a in __instance.decisions)
        {
            if (a != null && BlockDecisions.Contains(a.id)) __instance.setDecisionState(a._index, false);
        }
    }

    public static void IncreaseKills(Actor __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (__instance.GetIdentity() != null)
        {
            __instance.GetIdentity().TotalPerformance += 100;
            __instance.JudgeOfficeLevel();
        }
    }

    public static bool goTo(Actor __instance, WorldTile pTile)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (__instance == null || pTile == null)
        {
            return true;
        }

        return !__instance.ShouldBlockGoToByFrontLine(pTile);
    }

    public static bool GetHit(
        Actor __instance,
        float pDamage,
        bool pFlash,
        AttackType pAttackType,
        BaseSimObject pAttacker = null,
        bool pSkipIfShake = true,
        bool pMetallicWeapon = false,
        bool pCheckDamageReduction = true)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        // 幼帝不受伤(君主改纯数据的国里皇帝落成的实体也认；先判年纪，成年人不用再查)
        if (!__instance.isAdult() && __instance.IsEmperorPerson())
        {
            return false;
        }
        return true;
    }

    public static void SetArmy(Actor __instance, Army pObject)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (__instance.GetIdentity() == null)
        {
            OfficeIdentity identity = new OfficeIdentity
            {
                actor_id = __instance.getID()
            };
            __instance.SetIdentity(identity, true);
            __instance.SetIdentityType(PeerageType.Military);
        }
    }
    public static void UpdateStats(Actor __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (!__instance.hasKingdom()) return;
        if (!__instance.kingdom.IsInEmpire()) return;
        if (__instance.meta_type!=MetaType.Unit) return;
        Empire empire = __instance.kingdom.GetEmpire();
        if (empire == null) return;
        if (__instance.GetOffice()==null||!__instance.GetOffice().powers.Contains(OfficerPowerType.军事))
        {
            if (__instance.isWarrior())
            {
                __instance.stats["warfare"] += empire.Additions.addition[OfficerPowerType.军事];
                __instance.stats["stamina"] += empire.Additions.addition[OfficerPowerType.军事];
            }
        }
        if (__instance.GetOffice()==null||!__instance.GetOffice().powers.Contains(OfficerPowerType.教育))
        {
            __instance.stats["intelligence"] += empire.Additions.addition[OfficerPowerType.教育];
        }

        if (__instance.IsEmperor())
        {
            __instance.stats["cities"] += empire.Additions.addition[OfficerPowerType.人事] + empire.Additions.addition[OfficerPowerType.军事];
        }
    }
    public static void UpdateReligion(Actor __instance, Religion pObject)
    {
        // 原版遗忘宗教时 setReligion(null)
        if (pObject?.data == null || EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (__instance.hasCity())
        {
            if (pObject.GetCity() == null)
            {
                pObject.SetCity(__instance.city);
            }
        }

        if (pObject.GetCity() != null)
        {
            City city = pObject.GetCity();
            var kingdom = city?.kingdom;
            if (kingdom == null) return;
            if (city.isCapitalCity())
            {
                Regime regime = kingdom.GetRegime();
                if (regime == null) return;
                if ((regime.type == RegimeType.Feudalism) && regime.GetReligionLevel() == ReligionLevel.High)
                {
                    if (kingdom.religion == pObject)
                    {
                        regime.religion_point += 1;
                    }
                }
            }
        }
    }
    public static bool Die(Actor __instance, bool pDestroy = false, AttackType pType = AttackType.Other, bool pCountDeath = true,
        bool pLogFavorite = true)
    {
        // 已经死了：原版只在销毁(pDestroy)时再进来，身后事头一回已办，不办第二遍
        if (__instance?.data == null || !__instance.isAlive()) return true;
        // 穿越政权的元老几乎杀不死：挡下的不死，后面的身后事都不做(见 TransmigrantSystem.Shield)
        if (TransmigrantSystem.Shield(__instance, pType, pCountDeath)) return false;
        // 剧本人物戏份没演完不死(见 ScenarioEventSystem.Shield)
        if (EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.Shield(__instance, pCountDeath)) return false;
        // Vanilla only unloads passengers from the boat's death callbacks, which run
        // when it is killed by damage. A direct die()/dieAndDestroy() skips them and
        // leaves passengers pointing at a disposed boat (NRE in u1_checkInside).
        if (__instance.asset?.is_boat == true && __instance.current_tile != null)
        {
            __instance.getSimpleComponent<Boat>()?.unloadPassengers(__instance.current_tile, pRandomForce: true);
        }
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        // 并回人口(族谱先转成虚拟族人，实体再照原版"死"一下移除)不是身故：只走并回一支——不出阁、不离派、不交头衔、不记死亡，
        // 扩展数据照 PersonExtras.OnRemoved 的规矩留官身(见 PersonDeath.OnFolded)
        if (PersonDeath.IsFolding(__instance))
        {
            PersonDeath.OnFolded(__instance);
            return true;
        }
        // 办身后事的途中又被弄死一回(连锁事件)：这一回整个跳过，外层办完照常死
        if (!PersonDeath.EnterDying(__instance)) return false;
        bool done = false;
        try
        {
            bool result = DieOnce(__instance, pType);
            done = true;
            return result;
        }
        finally
        {
            // 半途抛异常(交头衔、兼并、共主……)：原版 die 不往下走、君主还活着，"已排过储君"的记号撤掉，
            // 免得日后废立篡位移走他时 KingLeft 漏排储君(KingLeft 那边也只认已死的君主，见 PersonDeath.TakeSuccessionPrepared)
            if (!done) PersonDeath.DropSuccessionPrepared(__instance);
            PersonDeath.LeaveDying(__instance);
        }
    }

    // 地图上的人真死了(头一回、不是并回人口)：实体专有的身后事(旗舰、征兵人口、族长、元老席位、君主继承与交头衔、封国国君谥、共主、
    // 战时兼并)在这里；生平死因凶手、名将落局、统领、卸任出阁离派、爵位重议、储君、权臣宠臣、谋划这些人物共用的走 PersonDeath.Settle
    // (族谱里没有实体的人身故也走那里)
    private static bool DieOnce(Actor __instance, AttackType pType)
    {
        // 舰队旗舰(原版运兵船)沉没
        NavySystem.OnFlagshipDied(__instance);
        // 动物、怪物没有官职爵位族谱：直接跳过(一次清掉几万只时，逐个遍历各帝国内阁会卡死)
        if (__instance.asset != null && !__instance.asset.civ && !__instance.isKing() &&
            __instance.GetPersonalIdentity() == null) return true;
        // 无小人模式：征召兵战死，他代表的军团一并从人口里扣掉
        CityPopulationSystem.OnSoldierDied(__instance);
        // 实体族长死于战乱饥荒(见 VirtualGenealogySystem)
        VirtualGenealogySystem.OnActorDied(__instance, pType);
        // 元老故去：元老院席位由子女继承(见 TransmigrantSystem)
        TransmigrantSystem.OnActorDied(__instance);
        // 君主身故·前半(记先君、排储君人选、封国国君谥、共主分国、头衔记回国里)：按人的身故入口，原版 king 与纯数据君主落成的实体
        // 都认(见 KingdomRulers.Dying)；不是君主为空
        KingdomRulers.Demise reign = KingdomRulers.Dying(PersonView.Of(__instance), pType);
        // 他做城主的城，留给末尾的战时兼并：纯净地图下城主是城官职的任上者(见 CityLeaders)，身故入口一卸任就认不出了
        City ledCity = CityLeaders.CityOf(__instance);
        // 人物共用的身后事(不在位藩王的谥号、生平死因与凶手、名将落局、统领、卸任、出阁、爵位重议、离派、储君、权臣宠臣、谋划、遗产)：
        // 实体与族谱人同一个入口，在世变身故的这一刻办一次(见 PersonDeath)
        PersonDeath.OnActorDied(__instance, pType);
        // 头衔：君主的交给储君(没有储君的本国头衔留在国里)，别人名下的放掉(见 KingdomRulers.HandTitles)
        KingdomRulers.HandTitles(__instance, reign);
        // 君主身故·后半：原版 king 由原版 die 随后 removeKing(走离位入口)；君主改纯数据的国在这里办离位、君位出缺
        KingdomRulers.Died(reign);

        // Phase 17：战时兼并——城主/国王真正阵亡时，若其城市/首都已经被单一
        // 敌对政权占领到 70% 以上，直接判定失守（见 CityExtension.cs 里
        // TryResolveCityLeaderDeathAnnexation / TryResolveKingDeathAnnexation
        // 的详细说明）。放在这两个方法之后调用，是为了让上面这段既有的
        // 头衔/继承人交接逻辑先在王国领土还完整时跑完，再决定谁接手领土。
        __instance.TryResolveCityLeaderDeathAnnexation(ledCity);
        __instance.TryResolveKingDeathAnnexation();
        return true;
    }

    public static void UpdateAge(Actor __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        __instance?.GetModName()?.RepairOrder(__instance);
        // 过生日：老死、皇嗣夭折、补姓(见 RoyalHouseSystem)
        using (FrameProfiler.Measure("宗室·过生日")) EmpireCraft.Scripts.GeneralSystems.RoyalHouseSystem.OnBirthday(__instance);
        // 名望年结：先去一成，再按身份记年入(见 RenownSystem)
        using (FrameProfiler.Measure("名望·年结")) EmpireCraft.Scripts.GeneralSystems.RenownSystem.Yearly(__instance);
    }

    public static bool CheckNaturalDeath(Actor __instance, ref bool __result)
        => RealisticAgeSystem.CheckNaturalDeath(__instance, ref __result);

    public static void actionLanded(Actor __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        __instance.setTask("do_mod_actor_beh");
    }
    public static void setCity(Actor __instance, City pCity)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (pCity == null) return;
        CultureService.InitializeCityCulture(pCity);
        IdeologyPopulationSystem.OnCityEntered(__instance, pCity);
        // Moving to another city does not erase an existing personal culture.
        if (!__instance.hasCulture())
            CultureService.SyncActorToCityMainCulture(__instance, pCity);
        if (pCity.HasReachedPlayerPopLimit())
        {
            __instance.setHealth(0);
        }

        if (!EmpireCraftWorldLawLibrary.empirecraft_law_allow_social.isEnabled())
        {
            foreach (var a in __instance.decisions)
            {
                if (a != null)
                {
                    if (BlockDecisions.Contains(a.id))
                    {
                        __instance.setDecisionState(a._index, false);
                    }
                }
            }
        }
    }

    public static void setParent(Actor __instance,Actor pParentActor, bool pIncreaseChildren)
    {
        InheritFromParent(__instance, pParentActor);
    }

    public static void setParent2(Actor __instance, Actor pActor, bool pIncreaseChildren = true)
    {
        InheritFromParent(__instance, pActor);
    }

    // 孩子继承父母的理念与氏族身份。父母的个人氏族身份可能尚未建立(或已被清理)，此时跳过，不能抛异常打断生育
    private static void InheritFromParent(Actor child, Actor parent)
    {
        if (child == null || parent == null) return;
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(child)) return;
        IdeologyPopulationSystem.Inherit(child, parent);
        // Both parent callbacks consult the same selection, so the second callback
        // cannot replace the paternal/primary surname merely because it runs last.
        Actor namingParent = SurnameInheritanceSystem.SelectParent(child.getParents()) ?? parent;
        PersonalClanIdentity parentIdentity = parent.GetPersonalIdentity();
        if (parentIdentity?.is_main == true && parentIdentity._specificClan != null)
        {
            // 孩子入哪一族同随谁的姓(宗室优先，再按宗族的男女先后，见 SurnameInheritanceSystem.SelectParent)。
            // 以前父母两边各调一次、谁先调入谁的族(入族只收还没有族的人)：母亲那边先调到，宗室子弟的孩子就入了母族，
            // 宗室一代代只剩在位君主一支(用户 2026-12-11 "至少皇室绝嗣是不合理的"；核心实测四百多年赵宋宗室在世只剩两人)
            PersonalClanIdentity existing = child.GetPersonalIdentity();
            SpecificClan home = parentIdentity._specificClan;
            if (existing?._specificClan == null)
                parentIdentity.addChild(child, true);
            else if (namingParent == parent && existing._specificClan != home)
            {
                SpecificClanManager.MoveToClan(existing, home);
                parentIdentity.addChild(child, true);
            }
            else if (existing._specificClan == home)
                parentIdentity.addChild(child, true);
            else existing.setParent(parentIdentity, false);
        }
        if (namingParent.hasClan() && namingParent.GetPersonalIdentity()?.is_main != false)
            child.setClan(namingParent.clan);
        SurnameInheritanceSystem.TryInheritSurname(child, overwrite: true);
        EnsureChildName(child, namingParent);
        child.GetModName()?.SetName(child);
    }

    private static void EnsureChildName(Actor child, Actor parent)
    {
        Name childName = child?.GetModName();
        if (childName == null || parent?.culture == null || childName.hasFirstName(child)) return;
        OnomasticsData unitNames = CulturePatch.GetOnomasticDataSafe(parent.culture, MetaType.Unit);
        if (unitNames == null) return;
        // 原始阶段取上古名字(见 PrehistoricClanSystem)
        string firstName = PrehistoricClanSystem.AncientGivenName(TechnologySystem.GetCultureOf(parent), child.isSexMale()) ??
                           unitNames.generateName(child.isSexMale() ? ActorSex.Male : ActorSex.Female);
        child.SetFirstName(firstName);
        childName.SetName(child);
    }

    public static void setLover(Actor __instance, Actor pActor)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (pActor==null) return;
        if(__instance.HasSpecificClan())
        {
            PersonalClanIdentity identity = __instance.GetPersonalIdentity();
            identity?.setLover(pActor);
        }
    }
    public static bool showTooltip(Actor __instance, object pUiObject)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        IdeologyPopulationSystem.Get(__instance);
        // 城主按城官职认(纯净地图下城主落成的实体原版 isCityLeader 为假，见 CityLeaderChecks)
        string pType = (__instance.IsEmperorPerson()?"actor_emperor":(__instance.IsRulerPerson() ? "actor_king" : ((!__instance.IsCityLeaderPerson()) ? "actor" : (__instance.isOfficer()? "actor_officer": "actor_leader"))));
        Tooltip.show(pUiObject, pType, new TooltipData
        {
            actor = __instance
        });
        return false;
    }
    public static void setKingdom(Actor __instance, Kingdom pKingdomToSet)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        EmpireCraft.Scripts.HelperFunc.OfficeCandidateRoster.Invalidate();
        if (__instance.city == null) return;
        if (__instance.city.kingdom == null) return;
        if (!pKingdomToSet.IsInEmpire())
        {
            if (__instance.hasArmy())
            {
                var regime = __instance.kingdom.GetRegime();
                if (__instance.city.kingdom.IsInEmpire())
                {
                    if (regime.type==RegimeType.LvLing&&__instance.kingdom.GetLevel()==2)
                    {
                        if (__instance.hasTrait("empireArmedProvinceSoldier"))
                        {
                            __instance.removeTrait("empireArmedProvinceSoldier");
                        }
                    }


                    if ((new[]{RegimeType.LvLing, RegimeType.Feudalism}.Contains(regime.type))&&__instance.kingdom.GetLevel()==0)
                    {
                        if (__instance.hasTrait("empireSoldier"))
                        {
                            __instance.removeTrait("empireSoldier");
                        }

                    }
                }
            }
        }
        else
        {
            __instance.SetEmpire(pKingdomToSet.GetEmpire());
        }
    }
    public static bool setArmy(Actor __instance, Army pObject)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return true;
        if (__instance.city == null) return false;
        if (__instance.city.kingdom == null) return false;
        if(__instance.city.kingdom.IsInEmpire())
        {
            if (__instance.kingdom.GetKingdomType() == KingdomType.LvLing_jiedushi)
            {
                if(!__instance.hasTrait("empireArmedProvinceSoldier")) 
                {
                    __instance.addTrait("empireArmedProvinceSoldier");
                }
            }
            if (__instance.kingdom.IsEmpire())
            {
                if (!__instance.hasTrait("empireSoldier"))
                {
                    __instance.addTrait("empireSoldier");
                }
            }
        }
        return true;
    }

    public static void removeFromArmy(Actor __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if(__instance.hasArmy())
        {
            if (__instance.hasTrait("empireArmedProvinceSoldier"))
            {
                __instance.removeTrait("empireArmedProvinceSoldier");
            }
            if (__instance.hasTrait("empireSoldier")) 
            {
                __instance.removeTrait("empireSoldier");
            }
        }

    }
    // 原版 Dispose 先把 data 置空，removeData(postfix)里的 recordAllInfo 从来不跑：族谱的"享年"停在入谱时的年纪
    // (四岁即位、活到五十多的皇帝，世系图仍写四岁，又有儿子，看着像"四岁皇帝生子"，用户 2026-10-27 转玩家截图)。
    // 在 Dispose 之前先记下年纪与身后的生平
    public static void beforeDispose(Actor __instance)
    {
        if (__instance?.data == null) return;
        // Dispose 会把 data 置空：先记下人物编号，removeData 里判宗族、交官身还要按它取扩展数据(见 PersonExtras)
        if (!EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) PersonExtras.BeginDispose(__instance);
        if (ModClass.IS_CLEAR) return;
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance) || !__instance.HasSpecificClan()) return;
        PersonalClanIdentity pci = __instance.GetPersonalIdentity();
        // 身故时已记下享年与官职爵位(见 PersonDeath.Settle)：销毁时不再重记(那时已卸任、交过头衔，重记就把快照抹了)
        if (pci == null || !pci.is_alive) return;
        pci.recordedAge = __instance.getAge();
        if (__instance.kingdom?.data == null) return;
        try
        {
            pci.recordAllInfo();
        }
        catch (Exception)
        {
            // 生平里的官职、爵位记不全不碍事，年纪已经记下
        }
    }

    public static void removeData(Actor __instance)
    {
        EmpireCraft.Scripts.HelperFunc.OfficeCandidateRoster.Invalidate();
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        IdeologyPopulationSystem.Forget(__instance);
        if (__instance.HasSpecificClan())
        {
            PersonalClanIdentity pci = __instance.GetPersonalIdentity();
            if (pci != null)
            {
                // Preserve the actor id for history/avatar lookups and snapshot live-only data before removal.
                if (__instance.data != null) pci.recordAllInfo();
                // 身故在 die 那一刻已办(族谱记身故、分遗产，见 PersonDeath.Settle)；没经过 die 就被移除的(直接销毁、清世界)在这里记身故
                if (pci.is_alive)
                {
                    if (!ModClass.IS_CLEAR) VirtualGenealogySystem.SettleStoredEstate(pci);
                    pci.is_alive = false;
                    pci.deathday = Date.getDate(World.world.getCurWorldTime());
                }
                pci._specificClan?.checkDispose();
            }
        }
        // 并回人口成了虚拟族人的留下官身，别的删掉(见 PersonExtras)
        __instance.RemoveExtraData<Actor, ActorExtraData>();
        PersonExtras.OnRemoved(__instance);
    }

    public static void set_actor_peerages(Actor __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (__instance.data == null)
        {
            return;
        }
        if (__instance.data.custom_data_string == null)
        {
            __instance.data.custom_data_string = new CustomDataContainer<string> ();
        }
        __instance.data.custom_data_string[CustomDataType.empirecraft_history_record.ToString()] = "";
        __instance.SetPeeragesLevel(PeeragesLevel.peerages_6);
    }

    public static void set_actor_culture(Actor __instance, Culture pCulture)
    {
        if (!isReadyToSet) return;
        if (pCulture == null || __instance == null)
        {
            return;
        }
        CulturePatch.EnsureEmpireNaming(pCulture);
        Name modName = __instance.GetModName();
        if (modName == null) return;
        if (modName.has_whole_name(__instance))
        {
            // Existing name parts survive assimilation; only their cultural formatting changes.
            modName.SetName(__instance);
            return;
        }
        __instance.initializeActorName();
        OnomasticsData unitNames = CulturePatch.GetOnomasticDataSafe(pCulture, MetaType.Unit);
        if (!modName.hasFirstName(__instance) && unitNames != null)
        {
            string firstName = PrehistoricClanSystem.AncientGivenName(TechnologySystem.GetCultureOf(__instance), __instance.isSexMale()) ??
                               unitNames.generateName(__instance.isSexMale() ? ActorSex.Male : ActorSex.Female);
            __instance.SetFirstName(firstName);
        }
        bool flag = false;
        if (!__instance.GetModName().hasFamilyName(__instance))
        {
            flag = SurnameInheritanceSystem.TryInheritSurname(__instance);
            if (!flag&&__instance.hasClan())
            {
                if (!__instance.clan.units.Any(p=>p?.hasCulture() == true))
                {
                    OnomasticsData clanNames = CulturePatch.GetOnomasticDataSafe(pCulture, MetaType.Clan);
                    if (clanNames != null)
                    {
                        __instance.clan.data.name = clanNames.generateName().UseLocalizedNameSeparator();
                    }
                }

                try
                {
                    if (__instance.hasFamily())
                    {
                        __instance.family.data.name = OverallHelperFunc.JoinNameParts(
                            __instance.city?.data?.name ?? "", __instance.clan?.GetMemberSurname(), LM.Get("Family"));
                        __instance.family.SetFamilyCityPre();
                    }
                }
                catch (Exception e)
                {
                    LogService.LogError($"设置姓名失败: {e}");
                }

                __instance.SetFamilyName(__instance.clan.GetMemberSurname());
            } else
            {
                if (!flag&&__instance.hasFamily())
                {
                    if (!__instance.family.HasBeenSetBefored())
                    {
                        OnomasticsData familyNames = CulturePatch.GetOnomasticDataSafe(pCulture, MetaType.Family);
                        if (familyNames != null)
                        {
                            __instance.family.data.name = familyNames.generateName().UseLocalizedNameSeparator();
                            __instance.family.SetFamilyCityPre(false);
                            __instance.SetFamilyName(__instance.family.GetFamilyName());
                        }
                    }
                    
                }
            }

        }
        modName.SetName(__instance);
        __instance.GetPersonalIdentity()?.RecordPendingChildBirthHistory();
    }

    public static int Getmonth()
    {
        return Date.getMonthsSince(World.world.getCurSessionTime()) - startSessionMonth;
    }


    public static void set_actor_clan_name(Actor __instance, Clan pObject)
    {
        if (!isReadyToSet) return;
        if (pObject == null || __instance == null)
        {
            return;
        }
        CulturePatch.EnsureEmpireNaming(__instance.culture);
        if (__instance.GetModName().hasFamilyName(__instance))
        {
            return;
        }

        if (__instance.hasFamily())
        {

            string clanName = pObject.GetMemberSurname();
            string familyEnd = LM.Get("Family");
            if (__instance.city != null)
            {
                string cityName = __instance.city.GetCityName();
                __instance.family.data.name = OverallHelperFunc.JoinNameParts(cityName, clanName, familyEnd);
                __instance.family.SetFamilyCityPre();
            } else
            {
                if (!__instance.family.HasBeenSetBefored())
                {
                    __instance.family.data.name = OverallHelperFunc.JoinNameParts(clanName, familyEnd);
                    __instance.family.SetFamilyCityPre(false);
                }
            }
        }
        //处理氏族名称尾缀英文的问题
        if (!pObject.data.name.EndsWith(LM.Get("Clan")) && pObject.data.name.Contains(LM.Get("Clan")))
        {
            pObject.data.name = pObject.data.name.Substring(0, pObject.data.name.Length - 2);
        }
        else if (!pObject.data.name.EndsWith(LM.Get("Clan")) && !pObject.data.name.Contains(LM.Get("Clan")))
        {
            if (__instance.hasCulture())
            {
                OnomasticsData clanNames = CulturePatch.GetOnomasticDataSafe(__instance.culture, MetaType.Clan);
                if (clanNames != null)
                {
                    pObject.data.name = clanNames.generateName().UseLocalizedNameSeparator();
                    __instance.SetFamilyName(pObject.GetMemberSurname());
                }
            }
        } else
        {
            __instance.SetFamilyName(pObject.GetMemberSurname());
        }
        __instance.initializeActorName();
        __instance.GetModName().SetName(__instance);
        if (!EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance) &&
            __instance.hasClan() && __instance.HasSpecificClan()&&__instance.getChildren().Any())
        {
            PersonalClanIdentity pci = __instance.GetPersonalIdentity();
            if (pci.is_main)
            {
                foreach (var c in __instance.getChildren())
                {
                    c.setClan(pObject);
                }
            }
        }
    }

    public static void set_actor_family_name(Actor __instance, Family pObject)
    {
        if (!isReadyToSet) return;
        if (pObject == null || __instance == null)
        {
            return;
        }
        CulturePatch.EnsureEmpireNaming(__instance.culture);
        // Joining a household changes residence, not an established personal surname.
        Name name = __instance.GetModName();
        if (name == null) return;
        if (!name.hasFamilyName(__instance))
        {
            if (!SurnameInheritanceSystem.TryInheritSurname(__instance))
            {
                if (__instance.hasClan())
                    __instance.SetFamilyName(__instance.clan.GetMemberSurname());
                else if (__instance.hasCulture())
                {
                    if (!pObject.HasBeenSetBefored())
                    {
                        OnomasticsData names = CulturePatch.GetOnomasticDataSafe(__instance.culture, MetaType.Family);
                        if (names != null)
                        {
                            pObject.data.name = names.generateName().UseLocalizedNameSeparator();
                            pObject.SetFamilyCityPre(false);
                        }
                    }
                    __instance.SetFamilyName(pObject.GetFamilyName());
                }
            }
        }
        __instance.initializeActorName();
        name.SetName(__instance);
    }
}
