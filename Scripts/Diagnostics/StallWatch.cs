using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.Diagnostics;

// 长停顿记录(常开，不用开性能诊断)：一帧超过 1 秒时记一行，写明停在哪。
// 旁边有个线程每 50 毫秒醒一次：
//   · 它自己也睡过了头，说明所有线程一起停住，就是整段垃圾回收(或系统卡死)；
//   · 它照常醒着，说明是主线程自己在忙，记下主线程最后进的计时段(FrameProfiler.LastLabel)，哪段次数最多就是哪段。
// 平时每帧只记几个时刻，没有别的开销
public static class StallWatch
{
    private const double StallMs = 1000d;
    private const int SleepMs = 50, LateMs = 150;

    private static Thread _thread;
    private static volatile bool _run;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, int> Seen = new();
    private static long _frameAt, _beatAt, _frozen, _longestFreeze;
    private static int _collections;
    private static long _heap;
    private static float _heapAt;

    private static double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;

    // 每帧最先调用(ModClass.Update)：结算上一次调用到现在这一段
    public static void FrameTick()
    {
        long now = Stopwatch.GetTimestamp();
        int collections = GC.CollectionCount(0);
        bool playing = Config.game_loaded && !SmoothLoader.isLoading();
        long started = Interlocked.Exchange(ref _frameAt, now);
        if (_thread == null) Start();
        else if (started > 0L && playing && Ms(now - started) >= StallMs) Report(Ms(now - started), collections - _collections);
        lock (Gate)
        {
            Seen.Clear();
            _frozen = _longestFreeze = 0L;
        }
        _collections = collections;
        // 堆大小一秒取一次就够
        if (Time.realtimeSinceStartup - _heapAt >= 1f)
        {
            _heapAt = Time.realtimeSinceStartup;
            _heap = GC.GetTotalMemory(false);
        }
    }

    private static void Start()
    {
        _run = true;
        FramePhaseProbe.Ensure();
        _thread = new Thread(Work) { IsBackground = true, Name = "EmpireCraftStallWatch", Priority = global::System.Threading.ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private static void Work()
    {
        long last = Stopwatch.GetTimestamp();
        while (_run)
        {
            Thread.Sleep(SleepMs);
            long now = Stopwatch.GetTimestamp();
            long late = now - last - SleepMs * Stopwatch.Frequency / 1000L;
            last = now;
            Interlocked.Exchange(ref _beatAt, now);
            long frame = Interlocked.Read(ref _frameAt);
            string label = FrameProfiler.LastLabel ?? "未计时";
            lock (Gate)
            {
                if (Ms(late) >= LateMs)
                {
                    _frozen += late;
                    _longestFreeze = Math.Max(_longestFreeze, late);
                }
                else if (Ms(now - frame) >= 300d)
                {
                    Seen.TryGetValue(label, out int count);
                    Seen[label] = count + 1;
                }
            }
        }
    }

    private static void Report(double ms, int collections)
    {
        var text = new StringBuilder();
        double frozen, longest;
        lock (Gate)
        {
            frozen = Ms(_frozen);
            longest = Ms(_longestFreeze);
            // 刚从停顿里出来，旁边的线程还没来得及记这一段：按它上回醒的时刻补上
            double pending = Ms(Stopwatch.GetTimestamp() - Interlocked.Read(ref _beatAt)) - SleepMs;
            if (pending >= LateMs)
            {
                frozen += pending;
                longest = Math.Max(longest, pending);
            }
            text.Append($"[EmpireCraft][长停顿] {ms:0} ms：全体线程停住 {frozen:0} ms(最长一段 {longest:0} ms，多半是垃圾回收)，");
            var ordered = new List<KeyValuePair<string, int>>(Seen);
            ordered.Sort((a, b) => b.Value.CompareTo(a.Value));
            text.Append("主线程忙时最后进的计时段：");
            if (ordered.Count == 0) text.Append("无");
            for (int i = 0; i < ordered.Count && i < 4; i++) text.Append($"{(i > 0 ? "、" : "")}{ordered[i].Key}×{ordered[i].Value}");
        }
        text.Append($"；回收 {collections} 次，托管堆 {_heap / 1048576L}→{GC.GetTotalMemory(false) / 1048576L} MB");
        text.Append($"；{FramePhaseProbe.Describe()}");
        text.Append($"；{(Config.paused ? "暂停中" : "运行中")}，窗口 {(ScrollWindow.isWindowActive() ? "开 " + ScrollWindow.getCurrentWindow()?.screen_id : "关")}，前台 {(Application.isFocused ? "是" : "否")}");
        if (EmpireCraft.Scripts.Data.BackgroundSave.Busy) text.Append("，正在后台存档");
        string line = text.ToString();
        LogService.LogInfo(line);
        PerformanceTraceFile.Record(line);
    }

    public static void Stop()
    {
        _run = false;
        _thread = null;
    }
}
