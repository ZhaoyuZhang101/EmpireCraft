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
        if (__instance.IsEmperor() && !__instance.isAdult())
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
        // 舰队旗舰(原版运兵船)沉没
        NavySystem.OnFlagshipDied(__instance);
        // 动物、怪物没有官职爵位族谱：直接跳过(一次清掉几万只时，逐个遍历各帝国内阁会卡死)
        if (__instance.asset != null && !__instance.asset.civ && !__instance.isKing() &&
            __instance.GetPersonalIdentity() == null) return true;
        // 无小人模式：征召兵战死，他代表的军团一并从人口里扣掉
        CityPopulationSystem.OnSoldierDied(__instance);
        CorpsSystem.OnGeneralDied(__instance);
        // 名将名臣：已成名的转入青史，候选清掉(见 FamousTalentSystem)
        FamousTalentSystem.OnActorDied(__instance, pType);
        VirtualGenealogySystem.OnActorDied(__instance, pType);
        // 元老故去：元老院席位由子女继承(见 TransmigrantSystem)
        TransmigrantSystem.OnActorDied(__instance);
        Kingdom rulingKingdom = __instance.isKing() ? __instance.kingdom : null;
        if (rulingKingdom != null)
            rulingKingdom.GetOrCreate().last_ruler_identity_id = __instance.GetPersonalIdentity()?.id ?? -1L;
        // 只排储君人选、不落成：落成交给王位检查即位那一刻(见 EmpireCraftKingdomBehCheckHeir.PrepareForSuccession)
        if (rulingKingdom != null)
            EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.PrepareForSuccession(rulingKingdom,
                __instance.GetPersonalIdentity(), realize: false);
        if (rulingKingdom != null && !rulingKingdom.IsEmpire() && rulingKingdom.IsInEmpire())
        {
            rulingKingdom.GetOrCreate().last_king_identity_id = __instance.GetPersonalIdentity()?.id ?? -1L;
            // 封国国君身后定谥(湘文侯)
            FeudalPosthumousSystem.OnRulerDied(__instance, rulingKingdom, pType);
        }
        // 不在位的藩王身后定谥(湘献王)；在位的帝王、封国国君另有谥法
        if (rulingKingdom == null || !rulingKingdom.IsEmpire() && rulingKingdom.IsInEmpire())
            PrinceLineage.OnPrinceDied(__instance.GetPersonalIdentity(), pType is AttackType.Weapon or AttackType.Explosion or AttackType.Poison);
        // 共主去世：城邦跟随盟主新君，封建王国按长幼分给子女
        if (rulingKingdom != null) PersonalUnionService.OnRulerDying(__instance);
        rulingKingdom?.SyncRealmTitlesFromRuler(__instance);
        HashSet<long> realmTitleIds = rulingKingdom?.GetRealmTitleIds().ToHashSet() ?? new HashSet<long>();
        // This runs before the actor and its kingdom links are torn down. The
        // identity-only overload avoids touching the actor again during Dispose.
        if (!ModClass.IS_CLEAR)
        {
            PersonalClanIdentity identity = __instance.GetPersonalIdentity();
            if (identity != null && !identity.death_history_recorded)
            {
                identity.death_history_recorded = true;
                // 死因、地点、凶手(见 BiographySystem)；死的是要人，下手的人也记一笔
                Kingdom realm = __instance.kingdom;
                Empire realmEmpire = realm?.GetEmpire();
                identity.RecordPersonalHistory(BiographySystem.DeathText(__instance, pType, out Actor killer),
                    realmEmpire?.GetYearNameWithTime(), realm?.GetKingdomName(), realmEmpire?.id ?? -1L,
                    BiographySystem.DeathKey, killer?.id ?? -1L, major: true);
                BiographySystem.RecordKiller(__instance, killer);
            }
        }

        // 内阁(选帝侯、元老、宗教领袖)、法定爵位里的人不一定是本帝国的，仍逐个帝国查；每死一个文明人都跑，
        // 不再先抄一份帝国列表、逐人逐帝国现取编号(用户 2026-10-26 嫌卡；部落不再是帝国以后帝国也少了)
        long deadId = __instance.getID();
        foreach (var pEmpire in ModClass.EMPIRE_MANAGER)
        {
            if (pEmpire?.data == null || pEmpire.IsArchived()) continue;
            var list = pEmpire.data.CabinetMembers;
            if (list != null && list.Contains(deadId))
            {
                list.Remove(deadId);
            }
            if (pEmpire.data.legal_peerage_holders?.ContainsValue(deadId) == true)
            {
                // Let the empire resolve this vacancy on its next update instead of waiting a full year.
                pEmpire.data.last_legal_peerage_timestamp = -1L;
            }
        }

        var faction = __instance.GetFaction();
        faction?.RemoveMember(__instance);
        // 君主身故、头衔交给储君。储君没有实体(立储不落成)的：先君名下只有本国的头衔，留在国里等新君即位时接，不落成；
        // 还有本国以外的头衔(不交就散了)才这时落成接过去，落成不了的照没有储君
        Actor heirBody = __instance.isKing() ? __instance.kingdom.GetHeir() : null;
        if (heirBody == null && __instance.isKing() && __instance.kingdom.HasHeir() &&
            __instance.GetOwnedTitle()?.Any(titleId => !realmTitleIds.Contains(titleId)) == true)
            heirBody = EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.HeirBody(__instance.kingdom);
        if (heirBody != null)
        {
            var heir = heirBody;
            var titles = __instance.GetOwnedTitle()?.ToList();
            if (titles?.Any()??false)
            {
                foreach (var titleID in titles)
                {
                    var title = ModClass.KINGDOM_TITLE_MANAGER.get(titleID);
                    heir.AddOwnedTitle(title);
                }
            }
        }
        else
        {
            var titles = __instance.GetOwnedTitle()?.ToList();
            if (titles?.Any() ?? false)
            {
                foreach (var titleID in titles)
                {
                    var title = ModClass.KINGDOM_TITLE_MANAGER.get(titleID);
                    if (realmTitleIds.Contains(titleID))
                    {
                        __instance.GetOwnedTitle()?.Remove(titleID);
                        if (title?.owner == __instance) title.owner = null;
                    }
                    else
                    {
                        title?.SetOwner(null);
                    }
                }
            }
        }

        FixedFaction ff = __instance.GetFaction();
        ff?.RemoveMember(__instance);

        // Phase 17：战时兼并——城主/国王真正阵亡时，若其城市/首都已经被单一
        // 敌对政权占领到 70% 以上，直接判定失守（见 CityExtension.cs 里
        // TryResolveCityLeaderDeathAnnexation / TryResolveKingDeathAnnexation
        // 的详细说明）。放在这两个方法之后调用，是为了让上面这段既有的
        // 头衔/继承人交接逻辑先在王国领土还完整时跑完，再决定谁接手领土。
        __instance.TryResolveCityLeaderDeathAnnexation();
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
            parentIdentity.addChild(child, true);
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
        string pType = (__instance.IsEmperor()?"actor_emperor":(__instance.isKing() ? "actor_king" : ((!__instance.isCityLeader()) ? "actor" : (__instance.isOfficer()? "actor_officer": "actor_leader"))));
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
        if (pci == null) return;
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
                if (!ModClass.IS_CLEAR) VirtualGenealogySystem.SettleStoredEstate(pci);
                pci.is_alive = false;
                pci.deathday = Date.getDate(World.world.getCurWorldTime());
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
