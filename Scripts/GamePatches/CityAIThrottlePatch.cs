using System.Diagnostics;
using ai.behaviours;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GamePatches;

// 城市 AI 限流(帧数忽高忽低的大头)：
//   · 忠诚：原版城市 AI 每零点几秒就强制重算一次忠诚(绕过它自己三秒的缓存)，每次把忠诚表逐项算一遍，
//     全图几十座城下来每帧好几毫秒；改为每座城至多每个游戏月(五个游戏秒)强制重算一次——游戏秒随倍速变快，
//     以前两秒一次，四百座城开二十倍速时每秒重算四千次(性能日志里城市忠诚检查每帧近 3 毫秒)，
//     忠诚要的模组各项也都是按月结算的；
//     各城到期的时刻常挤在一起(一帧补跑几步模拟时尤甚)，一帧查几百座城要二十来毫秒：每帧至多花 LoyaltyBudgetMs，
//     没轮上的照用旧值、往后几帧再查；拖过 LoyaltyOverdueSeconds 的不再等，当场查；
//   · 建造(无小人模式)：开工由模组的城市建设按月推进(CityConstructionSystem.StartNext)，原版每五秒一次的建造检查
//     是重复的，而一次要挑可建的建筑、找空地，十几到三十毫秒，各城轮流冒尖峰——跳过；
//   · 建筑连路(纯净地图)：路是模拟的(见 RoadNetwork)，原版建造前给随机一座建筑寻路连路，白算，跳过。
public class CityAIThrottlePatch : GamePatch
{
    public ModDeclare declare { get; set; }
    private const float LoyaltySeconds = 5f;
    private const float LoyaltyOverdueSeconds = 20f;
    private const double LoyaltyBudgetMs = 2d;
    private static int _loyaltyFrame = -1;
    private static long _loyaltyTicks;

    public void Initialize()
    {
        var harmony = new Harmony(nameof(CityAIThrottlePatch));
        harmony.Patch(AccessTools.Method(typeof(CityBehCheckLoyalty), nameof(CityBehCheckLoyalty.execute)),
            prefix: new HarmonyMethod(typeof(CityAIThrottlePatch), nameof(BeforeCheckLoyalty)),
            postfix: new HarmonyMethod(typeof(CityAIThrottlePatch), nameof(AfterCheckLoyalty)));
        harmony.Patch(AccessTools.Method(typeof(CityBehBuild), nameof(CityBehBuild.execute)),
            prefix: new HarmonyMethod(typeof(CityAIThrottlePatch), nameof(BeforeBuild)));
        harmony.Patch(AccessTools.Method(typeof(CityBehBuild), nameof(CityBehBuild.makeRoadsBuildings)),
            prefix: new HarmonyMethod(typeof(CityAIThrottlePatch), nameof(BeforeRoads)));
    }

    // __state：这一回起算的时刻，0 = 没查
    private static bool BeforeCheckLoyalty(City pCity, ref BehResult __result, out long __state)
    {
        __state = 0L;
        if (pCity?.data == null || World.world == null) return true;
        float elapsed = World.world.getWorldTimeElapsedSince(pCity._loyalty_last_time);
        if (elapsed >= LoyaltySeconds && (elapsed >= LoyaltyOverdueSeconds || WithinLoyaltyBudget()))
        {
            __state = Stopwatch.GetTimestamp();
            return true;
        }
        __result = BehResult.Continue;
        return false;
    }

    private static void AfterCheckLoyalty(long __state)
    {
        if (__state != 0L) _loyaltyTicks += Stopwatch.GetTimestamp() - __state;
    }

    private static bool WithinLoyaltyBudget()
    {
        int frame = UnityEngine.Time.frameCount;
        if (_loyaltyFrame != frame)
        {
            _loyaltyFrame = frame;
            _loyaltyTicks = 0L;
        }
        return _loyaltyTicks * 1000d / Stopwatch.Frequency < LoyaltyBudgetMs;
    }

    private static bool BeforeBuild(City pCity, ref BehResult __result)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || pCity == null || AncientWarfareCompatibility.OwnsObject(pCity))
            return true;
        __result = BehResult.Continue;
        return false;
    }

    private static bool BeforeRoads() => !PureMapMode.Enabled;
}
