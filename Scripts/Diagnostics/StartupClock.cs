using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.Diagnostics;

// 模组初始化各段用了多久，启动完在游戏日志里记一行。
// 起因：有玩家说启动一次要半小时，日志里没有分段，看不出是在编译源码还是在初始化
public static class StartupClock
{
    private static readonly List<KeyValuePair<string, double>> Laps = new();
    private static Stopwatch _watch;
    private static double _last;

    public static void Begin()
    {
        Laps.Clear();
        _last = 0d;
        _watch = Stopwatch.StartNew();
    }

    // 从上一次记到现在这一段叫什么
    public static void Lap(string name)
    {
        if (_watch == null) return;
        double now = _watch.Elapsed.TotalSeconds;
        Laps.Add(new KeyValuePair<string, double>(name, now - _last));
        _last = now;
    }

    public static void Finish(string uid)
    {
        if (_watch == null) return;
        Lap("其余");
        var text = new StringBuilder($"[EmpireCraft][启动] 初始化 {_last:0.0} 秒：");
        text.Append(string.Join("、", Laps.OrderByDescending(lap => lap.Value).Select(lap => $"{lap.Key} {lap.Value:0.00}")));
        text.Append(PrebuiltAssembly.Tidy() ? "；用的是编译好的 DLL" : Compiled(uid) switch
        {
            true => "；这次启动重新编译了源码",
            false => "；用的是上次编译好的",
            _ => ""
        });
        LogService.LogInfo(text.ToString());
        _watch = null;
    }

    // 加载器这次启动有没有重新编译：编译结果的写入时间在进程启动之后就是编过。查不出来(手机版)返回空
    private static bool? Compiled(string uid)
    {
        try
        {
            object folder = Type.GetType("NeoModLoader.constants.Paths, NeoModLoader")?.GetField("CompiledModsPath")?.GetValue(null);
            if (folder is not string path || string.IsNullOrEmpty(uid)) return null;
            string dll = Path.Combine(path, uid + ".dll");
            if (!File.Exists(dll)) return null;
            using Process process = Process.GetCurrentProcess();
            return File.GetLastWriteTime(dll) >= process.StartTime;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
