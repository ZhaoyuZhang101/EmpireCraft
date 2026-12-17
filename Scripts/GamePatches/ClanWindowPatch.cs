using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.api.attributes;
using NeoModLoader.General;
using NeoModLoader.General.UI.Prefabs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine.UI;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;
public class ClanWindowPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(onNameChange)).Patch(
            AccessTools.Method(typeof(ClanWindow), nameof(ClanWindow.onNameChange)),
            postfix: new HarmonyMethod(GetType(), nameof(onNameChange))
        );
    }

    public static void onNameChange(ClanWindow __instance, string pInput)
    {
        if (pInput != null && __instance.meta_object != null)
        {
            if (__instance.meta_object.meta_type==MetaType.Clan)
            {
                Clan clan = __instance.meta_object;
                string surname = TypedName.Surname(pInput, LM.Get("Clan"));
                if (surname.Length > 0)
                {
                    clan.data.name = OverallHelperFunc.JoinNameParts(surname, LM.Get("Clan"));
                    foreach (Actor actor in clan.units)
                    {
                        actor.initializeActorName();
                        actor.SetFamilyName(surname);
                        actor.GetModName().SetName(actor);
                    }
                }
                else
                {
                    clan.data.name = pInput;

                }
                __instance._name_input.setText(clan.data.name);
            }
        }
        __instance.updateStats();
    }
}
