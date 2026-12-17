using System;

namespace EmpireCraft.Scripts.HelperFunc;

// 一帧世界走多远。模组的后台活按每帧毫秒、按帧数、按真实秒限量，活却按游戏月份到期：
// 原版最快一档(x20)一帧 0.4 世界秒，一个月十二三帧；调速模组开到 x50、x100，一个月只剩五帧、两帧半，
// 照原来的限量，君主议事、月结年结、朝堂诉求一件都轮不上(群友 2026-12-17 "将时间流速加快到20倍以上，会使得所有国家通通无法通过决策"
// "只要我把速度放慢，就开始正常宣战")。各处照 Rush 放宽：x20 及以下是 1(照旧)，再快按倍数涨，至多 MaxRush。
// 独立核心自己按世界流速给时间(见 SimulationFrameBudget.ServerMilliseconds)，恒为 1
public static class WorldPace
{
    public const double NormalStep = 0.4d, MaxRush = 5d;
    // 一帧跳过这么多世界秒的不算走，是读档、换世界
    private const double JumpSeconds = 60d;
    // 滑动平均：模拟合并时世界时间几帧跳一次(见 SimStepMergePatch)
    private const double Smooth = 0.2d;

    private static object _world;
    private static double _last = -1d;

    // 一帧走多少世界秒(滑动平均)
    public static double Step { get; private set; }

    public static double Rush => SimulationFrameBudget.ServerMilliseconds.HasValue ? 1d : RushOf(Step);

    public static double RushOf(double step) => Math.Max(1d, Math.Min(MaxRush, step / NormalStep));

    // 每帧一回(SimulationFrameBudget.BeginFrame 调)
    internal static void Observe()
    {
        MapBox world = World.world;
        if (world == null) return;
        double now = world.getCurWorldTime();
        double walked = now - _last;
        bool fresh = !ReferenceEquals(_world, world) || _last < 0d || walked < 0d || walked > JumpSeconds;
        _world = world;
        _last = now;
        if (!fresh) Step = Blend(Step, walked);
    }

    public static double Blend(double step, double walked) => step <= 0d ? walked : step + (walked - step) * Smooth;

    // count 件每 months 个月要过一遍，这一帧该过几件
    public static int DuePerFrame(int count, double months) => Due(count, Step, months * Date.getMonthTime());

    public static int Due(int count, double step, double everySeconds) =>
        count <= 0 || step <= 0d || everySeconds <= 0d ? 0 : Math.Min(count, (int)Math.Ceiling(count * step / everySeconds));
}
