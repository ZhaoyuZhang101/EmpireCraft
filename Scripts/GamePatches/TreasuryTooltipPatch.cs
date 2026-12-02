using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GamePatches;

public class TreasuryTooltipPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(TreasuryTooltipPatch)).Patch(
            AccessTools.Method(typeof(TooltipLibrary), "showCity", new[] { typeof(string), typeof(Tooltip), typeof(TooltipData) }),
            transpiler: new HarmonyMethod(GetType(), nameof(CityMoney)),
            postfix: new HarmonyMethod(GetType(), nameof(TradeRouteLine)));
    }

    // 城市、家园、首都提示共用这条原版入口。仅替换资金读取，保留原版其它提示内容。
    public static IEnumerable<CodeInstruction> CityMoney(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var leader = AccessTools.Field(typeof(City), nameof(City.leader));
        var personalMoney = AccessTools.PropertyGetter(typeof(Actor), nameof(Actor.money));
        var treasury = AccessTools.Method(typeof(TreasuryTooltipPatch), nameof(CityTreasury));
        var line = AccessTools.Method(typeof(Tooltip), nameof(Tooltip.addLineIntText), new[] { typeof(string), typeof(int), typeof(string), typeof(bool) });
        var formattedLine = AccessTools.Method(typeof(TreasuryTooltipPatch), nameof(AddMoneyLine));
        int replaced = 0;
        for (int i = 0; i + 4 < codes.Count; i++)
        {
            // 原版链为leader.money、颜色、是否翻译、整数行。完整匹配后再同时
            // 换成字符串读取及字符串行，不能只改一半导致IL栈类型不一致。
            if (codes[i].opcode != OpCodes.Ldfld || !Equals(codes[i].operand, leader) ||
                !Equals(codes[i + 1].operand, personalMoney) || line == null ||
                !Equals(codes[i + 4].operand, line)) continue;
            codes[i].opcode = OpCodes.Nop;
            codes[i].operand = null;
            codes[i + 1].opcode = OpCodes.Call;
            codes[i + 1].operand = treasury;
            codes[i + 4].opcode = OpCodes.Call;
            codes[i + 4].operand = formattedLine;
            replaced++;
        }
        if (replaced == 0) LogService.LogWarning("[EmpireCraft] City tooltip treasury read could not be patched.");
        // 城主那一行按人认(2026-12-02 第 7 期第 4 步，见 CityLeaders)：原版"有原版城主才写名字、才写城库那一行"，
        // 纯净地图下城主多是纯数据人、City.leader 留空，名字成了"-"，城库那一行也没了。名字前、城库前那两处"有没有城主"换成按人判，
        // 名字按人取；宗族那一行(原版城主实体的原版宗族)照旧
        var hasLeader = AccessTools.Method(typeof(City), nameof(City.hasLeader));
        var getName = AccessTools.Method(typeof(Actor), nameof(Actor.getName));
        var leaderShown = AccessTools.Method(typeof(TreasuryTooltipPatch), nameof(HasLeaderPerson));
        var leaderName = AccessTools.Method(typeof(TreasuryTooltipPatch), nameof(LeaderName));
        int named = 0, guarded = 0;
        for (int i = 0; i + 4 < codes.Count; i++)
        {
            if (!Calls(codes[i], hasLeader)) continue;
            // city.hasLeader() → 不成立跳过 → city.leader.getName()
            if (codes[i + 3].opcode == OpCodes.Ldfld && Equals(codes[i + 3].operand, leader) && Calls(codes[i + 4], getName))
            {
                codes[i].opcode = OpCodes.Call;
                codes[i].operand = leaderShown;
                codes[i + 3].opcode = OpCodes.Nop;
                codes[i + 3].operand = null;
                codes[i + 4].opcode = OpCodes.Call;
                codes[i + 4].operand = leaderName;
                named++;
            }
            // city.hasLeader() → 不成立跳过 → 城库那一行("ruler_money"，上面已换成读城库)
            else if (codes[i + 3].opcode == OpCodes.Ldstr && codes[i + 3].operand as string == "ruler_money")
            {
                codes[i].opcode = OpCodes.Call;
                codes[i].operand = leaderShown;
                guarded++;
            }
        }
#if !EC_SERVER
        if (named == 0 || guarded == 0)
            LogService.LogWarning($"[EmpireCraft] 城市提示框城主那一行没换成按人认(名字 {named} 处、城库 {guarded} 处)，纯数据城主照原版写\"-\"");
#endif
        return codes;
    }

    private static bool Calls(CodeInstruction code, global::System.Reflection.MethodInfo method) =>
        method != null && (code.opcode == OpCodes.Call || code.opcode == OpCodes.Callvirt) && Equals(code.operand, method);

    // 城主有没有、叫什么(按人认：原版城主实体，或纯净地图下城官职上的纯数据人，见 CityLeaders)
    public static bool HasLeaderPerson(City city) => city.HasLeaderPerson();

    public static string LeaderName(City city)
    {
        string name = city.LeaderPerson().Name;
        return string.IsNullOrEmpty(name) ? "-" : name;
    }

    // 海上商路行：有商路的港口城显示贸易伙伴与月贸易利得，交战中显示禁运(按位置取参，不依赖原版参数名)
    public static void TradeRouteLine(Tooltip __1, TooltipData __2)
    {
        if (__2.city?.data == null) return;
        // 京师、陪京(见 MultiCapitalSystem)
        string jing = EmpireCraft.Scripts.GeneralSystems.MultiCapitalSystem.JingNameOf(__2.city);
        if (!string.IsNullOrEmpty(jing)) __1.addLineText("city_jing", jing, "#F3C34A");
        string status = EmpireCraft.Scripts.GeneralSystems.TradeRouteSystem.Describe(__2.city);
        if (status != null) __1.addLineText("city_trade_route", status, "#6CC7E7");
    }

    public static void AddMoneyLine(Tooltip tooltip, string key, string value, string color, bool localize)
        => tooltip.addLineText(key, value, color, pLocalize: localize);

    public static string CityTreasury(City city) => MoneyDisplay.Format(city == null ? 0L :
        AncientWarfareCompatibility.OwnsObject(city) ? city.leader?.money ?? 0 : city.GetTreasuryBalance());
}
