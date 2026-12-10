using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using HarmonyLib;
using NCMS.Utils;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.General.UI.Prefabs;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;
public class UnitWindowPatch: GamePatch
{
    public ModDeclare declare { get; set; }
    public Actor actor { get; set; }
    public void Initialize()
    {
        // UnitWindow类的补丁
        new Harmony(nameof(set_stats_rows)).Patch(
            AccessTools.Method(typeof(UnitWindow), nameof(UnitWindow.showStatsRows)),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(set_stats_rows))
        );
        // UnitWindow类的补丁
        new Harmony(nameof(OnEnable)).Patch(
            AccessTools.Method(typeof(UnitWindow), nameof(UnitWindow.OnEnable)),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(OnEnable))
        );
        // UnitWindow类的补丁
        new Harmony(nameof(applyInputName)).Patch(
            AccessTools.Method(typeof(UnitWindow), nameof(UnitWindow.onNameChange)),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(applyInputName))
        );
        LogService.LogInfo("角色窗口补丁加载成功");
    }

    public static bool applyInputName(UnitWindow __instance, string pInput)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(SelectedUnit._unit_main)) return true;
        if (!string.IsNullOrEmpty(pInput) && __instance.actor != null && __instance.actor.data != null)
        {
            __instance.actor.initializeActorName();
            Name name = __instance.actor.GetModName();
            bool invert = name.is_invert;
            string[] namePart;
            if (pInput.Contains("\u200A"))
            {
                namePart = pInput.SplitNameParts();
            } else
            {
                namePart = pInput.Split(' ');
            }
            string firstName;
            string familyName;
            if (namePart.Length <= 1)
            {
                familyName = "";
                if (namePart.Length == 1)
                {
                    firstName = namePart[0];
                } else
                {
                    firstName = "";
                }
            } else
            {
                if (invert)
                {
                    firstName = namePart[0].Split(' ').Last();
                    familyName = namePart[1].Split(' ').First();
                }
                else
                {
                    firstName = namePart[1].Split(' ').First();
                    familyName = namePart[0].Split(' ').Last();
                }
            }
            if (familyName != "")
            {
                __instance.actor.SetFamilyName(familyName);
            }
            if (firstName != "")
            {
                __instance.actor.SetFirstName(firstName);
            }
            name.SetName(__instance.actor);
        }
        return false;
    }


    public static void OnEnable(UnitWindow __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(SelectedUnit._unit_main)) return;
        Transform space = __instance.tabs.transform.Find("space (1)");
        if (space != null)
        {
            GameObject.Destroy(space.gameObject);
        }
        if (__instance.tabs._tabs.All(p => p.name != "specific_clan"))
        {
            SimpleWindowTab simpleWindowTab = GameObject.Instantiate(SimpleWindowTab.Prefab);
            simpleWindowTab.Setup("specific_clan", __instance.scroll_window, action:(_) => ShowSpecificClan(__instance.actor), sprite:SpriteTextureLoader.getSprite("ui/specificClanIcon"));
        }
#if !EC_SERVER
        // 特质栏的按钮垫内凹小格(同人物概览的特质格，见 TraitButtonInset)；特质编辑器不动
        foreach (ActorTraitsContainer container in __instance.GetComponentsInChildren<ActorTraitsContainer>(true))
            TraitButtonInset.Attach(container._grid);
#endif
    }

    private static void ShowSpecificClan(Actor actor)
    {
        SpecificClanWindow.ShowFor(actor != null && actor.HasSpecificClan() ? actor.GetPersonalIdentity() : null);
        LogService.LogInfo($"开启SpecificClanWindow");
    }

    public static void OpenHistoryRecordWindow()
    {
        LogService.LogInfo($"OpenHistoryRecordWindow");
    }

    private static void set_stats_rows(UnitWindow __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(SelectedUnit._unit_main)) return;
        Actor actor = __instance?.actor;
        if (actor == null || actor.isRekt()) return;
        __instance.showStatRow("Peerages", actor.GetPeerageDisplayName(), MetaType.Unit, -1L);
        SocialClass socialClass = actor.GetOrCreate().socialClass;
        __instance.showStatRow("SocialClass", socialClass.ToTranslate(), MetaType.Unit, -1L);
        // 刑狱：在押写余下刑期，否则有前科写次数(详见族谱窗口的生平列传)
        if (EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.IsImprisoned(actor))
            __instance.showStatRow("law_person_card", string.Format(LM.Get("law_person_imprisoned"),
                EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.GetImprisonmentYearsLeft(actor)), "#E6A166");
        else
        {
            int convictions = EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.GetConvictions(actor)?.Count ?? 0;
            if (convictions > 0)
                __instance.showStatRow("law_person_card", string.Format(LM.Get("law_person_convictions"), convictions));
        }
        // 君主按人认(君主改纯数据的国里落成的君主实体 isKing() 是假，见 KingdomRulers)
        if (actor.HasTitle() && actor.IsRulerPerson())
        {
            Kingdom titleRealm = KingdomRulers.RealmOf(actor) ?? actor.kingdom;
            string value = titleRealm != null && titleRealm.HasMainTitle() ? titleRealm.GetMainTitle().data.name : actor.GetTitle();
            __instance.showStatRow("EmpireTitle", value, MetaType.None, -1L, pTooltipId: "all_titles",  pTooltipData: GetTooltipAllTitles);
        }

        Kingdom kingdom = actor.city?.kingdom;
        OfficeIdentity identity = actor.GetIdentity();
        OfficialRank rank = OfficialRankSystem.Of(actor);
        if (rank.Shown)
        {
            if (rank.Merit && identity != null)
                __instance.showStatRow("EmpireMerit", LM.Get(String.Join("_", "Huaxia", "meritlevel", identity.peerageType, identity.meritLevel)));
            __instance.showStatRow(rank.LabelKey, rank.Text);
        }
        if (kingdom?.IsInEmpire() == true)
        {
            if (actor.isOfficer() && identity != null)
            {
                string empireOfficialLevelString = OfficeManager.Offices.TryGetValue(identity.GetOfficeId(), out var value)? value.GetName() : "";
                if (!string.IsNullOrEmpty(empireOfficialLevelString))
                {
                    __instance.showStatRow(OfficialRankSystem.IsModern(kingdom) ? "official_rank_office_label" : "OfficialLevel", empireOfficialLevelString); 
                }

                if (actor.GetFaction() != null)
                {
                    __instance.showStatRow("Faction", actor.GetFaction().Name);
                }
            }
        }
    }

    public static TooltipData GetTooltipAllTitles()
    {
        Actor actor = SelectedUnit.unit;
        return new TooltipData
        {
            tip_name = "all_titles",
            tip_description = "all_titles_description",
            actor = actor
        };
    }
}
