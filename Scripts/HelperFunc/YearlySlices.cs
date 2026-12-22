using System;
using System.Collections.Generic;
using System.Diagnostics;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.HelperFunc;

// 全图年度扫描分帧推进(2026-12 明清鼎革性能轮)：以前到期那一帧把全世界做完(宗教、科技、制度漂移单次一两百到三四百毫秒)。
// 现在到期时排好这一年的活(各系统自己的游标)，之后每帧在预算内做一段，做完才算这一年做完：
//   · 一年一次不变：下一年到期时上一年还没做完，先一口气补完再开新的一年(欠账追平，不会永远积压)；
//   · 预算按欠账加码，不看帧时长、倍速：开轮后过了半年还没做完，每帧逐步多给，到一年时给到 5 倍；
//   · 每段(step)只做一小块，返回"还有没有"；推进途中各国各城可能灭亡易主，各段自己做存活判断；
//     逐个做的(StartEach、StartStages)一段做到 StepMs 就停：以前按个数分段，赶上大国、整图一遍的一段就是一两百毫秒；
//     各系统自己按个数分块的循环逐个看 StepDue，做满 StepMs 也停(块的个数只是上限)；
//   · 换了世界(读档时各系统的 ResetWorldState 也会 Cancel)就作废没做完的；
//   · 独立核心(EC_SERVER)照旧到期一次做完；
//   · selfPumped：由所属系统自己每帧调 Pump，PumpAll 不管。PumpAll 以前在原版逐城更新的途中跑，会建国、亡国、整国易主的活当时都改成了自己推
//     (现在 PumpAll 由 WorldYearlyScans 在模组每帧的入口调，不在逐城更新里了)。
public sealed class YearlySlices
{
    // 所有分帧年度扫描每帧共用的预算(毫秒)
    public const double FrameBudgetMs = 3d;
    // 逐个做的一段做到这么久就停(做完手上这一个才看)
    public const double StepMs = 1d;
    private const double MaxCatchUpFactor = 5d;
    private static int _frame = -1;
    private static double _spent;
    private static readonly List<YearlySlices> All = new();
    // 正在做的这一段从哪一刻开始(RunOne 里设；不在分帧里跑时为 0)
    private static long _stepStarted;

    private readonly string _label;
    private Func<bool> _step;
    private object _world;
    private double _startedAt;

    public YearlySlices(string label, bool selfPumped = false)
    {
        _label = label;
        if (!selfPumped) All.Add(this);
    }

    public bool Running => _step != null;

    // 开新的一年：先把上一年剩下的做完(prepare 会改各系统的游标，必须在补完之后)，再排这一年的活并当帧先做一段
    public void Start(Action prepare, Func<bool> step)
    {
        Drain();
        prepare?.Invoke();
        _step = step;
        _world = World.world;
        _startedAt = World.world != null ? World.world.getCurWorldTime() : 0d;
#if EC_SERVER
        Drain();
#else
        Pump();
#endif
    }

    // 逐个做的一轮：开轮时点好名单，每段至多做 batch 个、做到 StepMs 就停(半路没了的由 each 自己认)。
    // 单个很轻的多给几个：别的扫描把共用预算用完时每帧只轮到一段，一段一个会拖上几百帧
    public void StartEach<T>(Func<List<T>> list, Action<T> each, int batch = 1)
    {
        List<T> items = null;
        int at = 0;
        Start(() => items = list(), () =>
        {
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < batch && at < items.Count; i++)
            {
                each(items[at++]);
                if (StepOver(started)) break;
            }
            return at < items.Count;
        });
    }

    // 分几项先后做的一轮(见 SliceStages)：开轮时排好各项，轮到哪项才点那项的名单
    public void StartStages(Func<SliceStages> build)
    {
        SliceStages stages = null;
        Start(() => stages = build(), () => stages.Step());
    }

    internal static bool StepOver(long started) => Elapsed(started) >= StepMs;

    // 正在做的这一段做满 StepMs 了：各系统按个数分块的循环做完手上这一个就看，到了就停、留给下一段。
    // 不在分帧里跑(读档、一口气做完)时恒为否，照旧一块做满
    public static bool StepDue() => _stepStarted != 0 && Elapsed(_stepStarted) >= StepMs;

    public void Cancel()
    {
        _step = null;
        _world = null;
    }

    // 读档、换世界：没做完的一律作废(世界对象可能还是同一个，单凭 _world 认不出来)
    public static void CancelAll()
    {
        foreach (YearlySlices slices in All) slices.Cancel();
    }

    // 一口气做完
    public void Drain()
    {
        while (_step != null) RunOne();
    }

    private void RunOne()
    {
        if (!ReferenceEquals(_world, World.world) || ModClass.IS_CLEAR)
        {
            Cancel();
            return;
        }
        bool more;
        long started = Stopwatch.GetTimestamp();
        // 一段里可能又开别的分帧扫描(天下大势年结里开称帝诊断)：那一段做完把外面这一段的起点还回去
        long outer = _stepStarted;
        _stepStarted = started;
        try
        {
            more = _step();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] {_label} 分帧结算失败: {exception}");
            more = false;
        }
        finally
        {
            _stepStarted = outer;
        }
#if !EC_SERVER
        // 一段就超过 SlowStepMs：分帧切得太粗，这一帧必卡。开着性能诊断时记下是哪项(12-15 宗教两项、游牧劫掠一段四五十毫秒)
        double took = Elapsed(started);
        if (took >= SlowStepMs && FrameProfiler.Enabled)
            EmpireCraft.Scripts.Diagnostics.PerformanceTraceFile.Record($"[EmpireCraft][年度分帧] {_label} 一段 {took:0.0} ms(超过 {SlowStepMs:0} ms，分段太粗)");
#endif
        if (!more) Cancel();
    }

    private const double SlowStepMs = 15d;

    private double Budget()
    {
        if (World.world == null) return FrameBudgetMs;
        double years = Date.getMonthsSince(_startedAt) / 12d;
        if (years <= 0.5d) return FrameBudgetMs;
        return FrameBudgetMs * Math.Min(MaxCatchUpFactor, 1d + (years - 0.5d) * 2d * (MaxCatchUpFactor - 1d));
    }

    // 本帧在共用预算内推进一段(至少做一小块，保证有进展)
    public void Pump()
    {
        if (_step == null) return;
        int frame = FrameStamp.Current;
        if (frame != _frame)
        {
            _frame = frame;
            _spent = 0d;
        }
        double budget = Budget();
        long start = Stopwatch.GetTimestamp();
        do
        {
            RunOne();
        } while (_step != null && _spent + Elapsed(start) < budget);
        _spent += Elapsed(start);
    }

    private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;

    // 每帧调一次(WorldYearlyScans.Tick)：推进所有做到一半的年度扫描
    public static void PumpAll()
    {
        for (int i = 0; i < All.Count; i++)
        {
            YearlySlices slices = All[i];
            if (!slices.Running) continue;
            using (FrameProfiler.Measure(slices._label)) slices.Pump();
        }
    }
}
