using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GamePatches;

// 纯净地图下城主是纯数据人(2026-12-02 第 7 期第 4 步，见 CityLeaders)，多数城里一个实体都没有。原版 City.update 遇到
// "非野外国家、城里没有单位"就转中立并直接返回，后面的城市状态、居民、城市 AI(收税、腐败、查律法、入叛、挂回官职……)、占领全不跑。
// 这里把那一处"有没有单位"换成"城里还有人"：有单位、或(纯净地图下)人口还在、受保护的照常往下更新；真正的空城照旧转中立
// (见 NoCommonersPatch.BeforeTurnCityToNeutral)
public class CityLeaderPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
#if !EC_SERVER
        try
        {
            new Harmony("EmpireCraft.CityLeader.Update").Patch(AccessTools.Method(typeof(City), nameof(City.update)),
                transpiler: new HarmonyMethod(typeof(CityLeaderPatch), nameof(KeepUpdatingWithoutUnits)));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 纯净地图空城照常更新补丁未生效: {exception.Message}");
        }
        try
        {
            new Harmony("EmpireCraft.CityLeader.Destruction").Patch(
                AccessTools.Method(typeof(ai.behaviours.CityBehCheckDestruction), nameof(ai.behaviours.CityBehCheckDestruction.execute)),
                prefix: new HarmonyMethod(typeof(CityLeaderPatch), nameof(SkipDestructionCheck)));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 纯净地图毁城检查补丁未生效: {exception.Message}");
        }
#endif
    }

#if !EC_SERVER
    // 核心的替身层 City.update 直接走核心自己的城市步进(ServerAi.StepCity)，没有这一处，也没有 hasUnits
    public static IEnumerable<CodeInstruction> KeepUpdatingWithoutUnits(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo populated = AccessTools.Method(typeof(CityLeaderPatch), nameof(Populated));
        int replaced = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            // City.update 里只有这一处 this.hasUnits()：栈上是这座城，换成同签名的静态判断
            if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) &&
                instruction.operand is MethodInfo method && method.Name == "hasUnits" && method.GetParameters().Length == 0)
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = populated;
                replaced++;
            }
            yield return instruction;
        }
        if (replaced != 1) LogService.LogWarning($"[EmpireCraft] 纯净地图空城照常更新补丁：City.update 里找到 {replaced} 处 hasUnits");
    }

    public static bool Populated(City city)
    {
        if (city.hasUnits()) return true;
        if (!CityLeaders.DataMode(city)) return false;
        return CityPopulationSystem.HasPeople(city) || CityTerritoryProtection.ShouldKeepVirtualOwner(city);
    }

    // 原版毁城检查(排外的异族君主占城：城里没有本城单位站着，就把本城单位赶出城、卸城主，城随后因没有单位转中立)：
    // 靠"城里还有本城单位"提前返回。纯数据的城本来就没有单位，照常更新后每跑一次都走到底，给守方全国记一次毁城、攻方记一次破城的心情，
    // 城却并不因此毁掉(存续看人口，见 Populated)。这些城不跑它
    public static bool SkipDestructionCheck(City pCity, ref ai.behaviours.BehResult __result)
    {
        if (!CityLeaders.DataMode(pCity)) return true;
        __result = ai.behaviours.BehResult.Continue;
        return false;
    }
#endif
}
