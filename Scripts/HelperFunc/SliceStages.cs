using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace EmpireCraft.Scripts.HelperFunc;

// 分几项先后做的一串活(年度扫描分帧用，见 YearlySlices.StartStages)：
//   · Each：轮到这一项才点名单，再逐个做；Then：做一次的收尾(写日志、定结果)；
//   · Stream：不先点名单，逐个往下取(给成千上万个的轻活用，比如各宗族族谱里的每个人；里头各段得自己是快照)，隔几个看一次时限；
//   · Step 做一段：做到 YearlySlices.StepMs 就停(一个一个地停，单个很重的也只做一个)，还有剩下的返回 true；
//   · RunAll 一口气做完(读档时用)。半路没了的世界对象由各项自己认
public sealed class SliceStages
{
    private abstract class Stage
    {
        // 做到超时或做完；还有剩下的返回 true
        public abstract bool Run(long started);
    }

    private sealed class EachStage<T> : Stage
    {
        private readonly List<T> _items;
        private readonly Action<T> _each;
        private int _at;

        public EachStage(List<T> items, Action<T> each)
        {
            _items = items;
            _each = each;
        }

        public override bool Run(long started)
        {
            while (_at < _items.Count)
            {
                _each(_items[_at++]);
                if (YearlySlices.StepOver(started)) break;
            }
            return _at < _items.Count;
        }
    }

    private sealed class StreamStage<T> : Stage
    {
        // 隔这么多个才看一次时限：每个人只查几个名字，回回看表反倒占了一截；
        // 也不能隔太多：要重起名的人一个零点几毫秒，以前隔 32 个看一次，一段二十毫秒
        private const int CheckEvery = 4;
        private readonly IEnumerator<T> _items;
        private readonly Action<T> _each;
        private int _done;

        public StreamStage(IEnumerable<T> items, Action<T> each)
        {
            _items = (items ?? Enumerable.Empty<T>()).GetEnumerator();
            _each = each;
        }

        public override bool Run(long started)
        {
            while (_items.MoveNext())
            {
                _each(_items.Current);
                if (++_done % CheckEvery == 0 && YearlySlices.StepOver(started)) return true;
            }
            _items.Dispose();
            return false;
        }
    }

    private sealed class OnceStage : Stage
    {
        private readonly Action _once;
        public OnceStage(Action once) => _once = once;

        public override bool Run(long started)
        {
            _once();
            return false;
        }
    }

    private readonly List<Func<Stage>> _stages = new();
    private int _next;
    private Stage _current;

    public SliceStages Each<T>(Func<IEnumerable<T>> list, Action<T> each)
    {
        _stages.Add(() => new EachStage<T>(list()?.ToList() ?? new List<T>(), each));
        return this;
    }

    public SliceStages Stream<T>(Func<IEnumerable<T>> items, Action<T> each)
    {
        _stages.Add(() => new StreamStage<T>(items(), each));
        return this;
    }

    public SliceStages Then(Action once)
    {
        _stages.Add(() => new OnceStage(once));
        return this;
    }

    public bool Done => _current == null && _next >= _stages.Count;

    // 做一段，还有剩下的返回 true
    public bool Step()
    {
        long started = Stopwatch.GetTimestamp();
        while (!Done)
        {
            _current ??= _stages[_next++]();
            if (!_current.Run(started)) _current = null;
            if (YearlySlices.StepOver(started)) break;
        }
        return !Done;
    }

    public void RunAll()
    {
        while (Step())
        {
        }
    }
}
