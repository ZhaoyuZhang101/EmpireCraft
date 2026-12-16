using System;
using System.Collections.Generic;
using System.Diagnostics;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.HelperFunc;

/// <summary>
/// 一个帝国要连着做的一串结算，排队分帧做：先来后到，每帧做几毫秒、至少一步。独立服务器不画画面，照旧当场做完。
/// 用的有帝国年结(ConstitutionalEconomySystem)、朋党年结(CliqueSystem)。
/// </summary>
public sealed class EmpireStepQueue
{
    private sealed class Work
    {
        public Empire empire;
        public int next;
    }

    private readonly string _timing;
    private readonly (string label, Action<Empire> run)[] _steps;
    private readonly double _frameMs, _crowdedMs;
    private readonly int _crowded;
    private readonly List<Work> _queue = new();

    // frameMs：每帧做几毫秒；排着的帝国超过 crowded 个放宽到 crowdedMs
    public EmpireStepQueue(string timing, (string label, Action<Empire> run)[] steps, double frameMs, double crowdedMs, int crowded)
    {
        _timing = timing;
        _steps = steps;
        _frameMs = frameMs;
        _crowdedMs = crowdedMs;
        _crowded = crowded;
    }

    public void Clear() => _queue.Clear();

    public void Begin(Empire empire)
    {
        // 上一回的还没做完(极少)：先补完，再排新的一回
        int old = _queue.FindIndex(work => work.empire == empire);
        if (old >= 0)
        {
            Work left = _queue[old];
            _queue.RemoveAt(old);
            while (Step(left)) { }
        }
        var fresh = new Work { empire = empire };
#if EC_SERVER
        while (Step(fresh)) { }
#else
        _queue.Add(fresh);
#endif
    }

    // 每帧由战略调度调一次
    public void Tick()
    {
        if (_queue.Count == 0) return;
        using var timing = FrameProfiler.Measure(_timing);
        double limit = _queue.Count > _crowded ? _crowdedMs : _frameMs;
        var watch = Stopwatch.StartNew();
        do
        {
            Work work = _queue[0];
            if (!Step(work)) _queue.Remove(work);
        } while (_queue.Count > 0 && watch.Elapsed.TotalMilliseconds < limit);
    }

    // 做一步；这个帝国还有剩下的返回 true。中途帝国亡了就不再往下做
    private bool Step(Work work)
    {
        Empire empire = work.empire;
        if (work.next >= _steps.Length || empire?.data == null || empire.isRekt() || empire.IsArchived() ||
            empire.CoreKingdom == null || empire.CoreKingdom.isRekt()) return false;
        (string label, Action<Empire> run) = _steps[work.next++];
        try
        {
            using (FrameProfiler.Measure(label)) run(empire);
        }
        catch (Exception exception)
        {
            // 一步出错不连累后面的
            LogService.LogWarning($"[EmpireCraft] {label} {empire.GetEmpireName()} 结算失败: {exception}");
        }
        return work.next < _steps.Length;
    }
}
