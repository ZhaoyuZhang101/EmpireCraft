using System;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 打仗按月单独走(用户 2026-12-21 "打仗也打不起来，打起来了也并的特别慢")。
// 军团月结每帧限时，国多、帧长的时候一轮征召、分派要拖过好几个月界：那一局八帧上下，七八个月才结一轮仗。以前各城的交战
// 跟着这一轮走，一轮只算打一个月，"几个月没人来攻就算解围""两个月没打就散场"又按世界时间算，于是回回从头来：围城永远是
// 头一个月，粮耗不完；会战永远是第一个月；打下城外的地，攻城池要再等七八个月。九万兵打一座百人守的城，十年没下来。
//   · 各城的交战自己按月结(见 FrontSystem.BattleTick)：这一轮征召、分派还没轮完，到了月头仗照打；征召、分派照旧分帧慢慢轮；
//   · 一轮赶得上一个月的(机器快、图小，或独立核心)照旧在月末一起结，不多打也不少打；
//   · "几个月以前"按打仗的月份数，见 FrontSystem.WarMonthsSince；
//   · 落后得多时，每帧给征召、分派的时间按帧长放宽，见 LateSlice。
// 这里只算数，不碰世界对象
public static class WarMonths
{
    // 上一个打仗的月份过去这么久(世界秒)、月结还没轮到交战的，不等了先打。比一个月长，免得抢在赶得上的月结前头
    public const double OverdueSeconds = 9d;
    // 这一轮月结的月初离上一个打仗的月份在一个月上下(差不过这么多)，就算赶得上
    private const double SlackSeconds = 2.5d;
    // 落后满 LateMonths 个月时，每帧至多拿出帧长的几成给军团月结；再长不超过 LateCap 毫秒
    public const double LateShare = 0.16d, LateMonths = 3d, LateCap = 24d;
    // 交战自己走时，每帧几毫秒：至少这么多，帧长的按帧长的几成
    private const double BattleSlice = 3d, BattleShare = 0.05d;

    public static bool Overdue(double last, double now) => last >= 0d && now - last >= OverdueSeconds;

    // 不等月结、先打的这个月算在什么时候：一个月一个月往前赶，落后太多的(一帧就过了几个月)不追
    public static double Next(double last, double now) =>
        Math.Max(last + WorldPace.MonthSeconds, now - 2d * WorldPace.MonthSeconds);

    // 月结轮到交战了(这一轮从 round 起)：打不打、算在什么时候。赶得上的算在月初；拖过了月头的接着上一个月往下打，
    // 上个月刚打过的这一轮不再打
    public static bool InRound(double last, double round, double now, out double at)
    {
        at = round;
        if (last < 0d || now < last || Math.Abs(round - last - WorldPace.MonthSeconds) <= SlackSeconds) return true;
        at = Next(last, now);
        return now - last >= WorldPace.MonthSeconds;
    }

    // at 离最近一个打仗的月份有几个月
    public static int Since(double at, double last) => at >= last ? 0 : (int)((last - at) / WorldPace.MonthSeconds + 0.001d);

    // 落后 late 个月、最近一帧 frameMs 毫秒时，每帧给军团月结几毫秒(落后不到一个月的返回 0，照平时的限额)。
    // 一帧一百多毫秒的大图，7 毫秒的限额只占二十分之一，活堆着做不完；帧短的机器上这一条不起作用
    public static double LateSlice(double late, double frameMs) =>
        late < 1d ? 0d : Math.Min(LateCap, Math.Max(0d, frameMs) * LateShare * Math.Min(1d, late / LateMonths));

    public static double BattleSliceOf(double frameMs) => Math.Max(BattleSlice, frameMs * BattleShare);
}
