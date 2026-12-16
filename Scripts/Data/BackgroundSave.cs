using System;
using System.IO;
using System.Threading.Tasks;
using NeoModLoader.services;
#if !EC_SERVER
using UnityEngine;
#endif

namespace EmpireCraft.Scripts.Data;

// 自动存档不停画面：以前模组数据转文字、写盘都在主线程等着，每五分钟停半秒到四秒。
// 现在自动存档时主线程只收集(几十毫秒)，转文字写盘交给后台；写完之前世界暂停(数据才不会边写边变)，镜头和界面照常动。
// 只管原版的自动存档；手动存档、导出给核心仍当场写完(调用方紧接着就要用文件)。
// 这几样一来就当场等写完：再存一次、清世界、读档、退出、有人解除暂停、拿着神力或开着窗口点击(可能改到正在写的数据)。
// 后台写没成就在主线程照老办法重写一遍；盘满了不重写，再不成就把这一份连文件夹删掉、屏幕上说一声(见 SaveGuard)
public static class BackgroundSave
{
    private static bool _armed;
    private static string _path;
    private static SaveData _data;
    private static Action<double> _after;
    private static Task _task;
    private static bool _pausedByUs;
    private static global::System.Diagnostics.Stopwatch _clock;

    public static bool Busy => _data != null;

    // 正在走原版的自动存档
    public static bool Armed => _armed;

    // 存档收集完了：正在自动存档就接过去后台写，返回 true；after 在写完后由主线程调用(参数是写盘毫秒)
    public static bool TryTake(string path, SaveData data, Action<double> after)
    {
        if (!_armed || _data != null) return false;
        _path = path;
        _data = data;
        _after = after;
        return true;
    }

    // 主线程等后台写完并收尾；没在写时什么都不做
    public static void Finish()
    {
        if (_data == null) return;
        string path = _path;
        bool failedToWrite = false;
        SaveData data = _data;
        Action<double> after = _after;
        Task task = _task;
        try
        {
            if (task == null) ParallelSaveWriter.Write(path, data);
            else
            {
                Exception failed = null;
                try
                {
                    task.Wait();
                }
                catch (Exception exception)
                {
                    failed = exception is AggregateException many ? many.GetBaseException() : exception;
                }
                if (SaveGuard.IsDiskFull(failed)) throw failed;
                if (failed != null)
                {
                    LogService.LogWarning($"[EmpireCraft][存档] 后台写没成，当场重写: {failed.Message}");
                    if (Directory.Exists(Path.GetDirectoryName(path))) ParallelSaveWriter.Write(path, data);
                }
            }
        }
        catch (Exception exception)
        {
            failedToWrite = true;
            LogService.LogError($"[EmpireCraft][存档] 写盘失败: {exception}");
            SaveGuard.DropFolder(Path.GetDirectoryName(path));
            SaveGuard.Tell(exception.Message);
        }
        finally
        {
            _path = null;
            _data = null;
            _after = null;
            _task = null;
            if (_pausedByUs)
            {
                _pausedByUs = false;
                Config.paused = false;
            }
            after?.Invoke(failedToWrite ? -1d : _clock?.Elapsed.TotalMilliseconds ?? 0d);
        }
    }

#if !EC_SERVER
    private static global::System.Diagnostics.Stopwatch _mainClock;

    // 原版自动存档(AutoSaveManager.autoSave)开始、结束(见 SaveManagerPatch)
    public static void BeforeAutoSave()
    {
        _armed = true;
        _mainClock = global::System.Diagnostics.Stopwatch.StartNew();
    }

    public static void AfterAutoSave()
    {
        _armed = false;
        if (_data == null) return;
        // 原版那份也写完了才开始：它收集时会更新各对象的数据
        string folder = Path.GetDirectoryName(_path);
        if (!Directory.Exists(folder))
        {
            // 原版存档出错把文件夹删了：这一份作废，只收尾
            _path = null;
            Action<double> after = _after;
            _data = null;
            _after = null;
            after?.Invoke(0d);
            return;
        }
        if (!Config.paused)
        {
            Config.paused = true;
            _pausedByUs = true;
            // 这一帧主循环的暂停状态早先已经取过，自动存档之后紧接着就是模拟
            if (World.world != null) World.world._is_paused = true;
        }
        string path = _path;
        SaveData data = _data;
        _clock = global::System.Diagnostics.Stopwatch.StartNew();
        _task = Task.Run(() => ParallelSaveWriter.Write(path, data));
        LogService.LogInfo($"[EmpireCraft][存档] 自动存档主线程用时 {_mainClock.Elapsed.TotalMilliseconds:0} ms，模组数据转后台写");
    }

    // 每帧(ModClass.Update)：还在写返回 true，这一帧模组后台都不走
    public static bool Tick()
    {
        if (_data == null) return false;
        bool resumed = _pausedByUs && !Config.paused;
        bool risky = Input.GetMouseButtonDown(0) && World.world != null &&
                     (World.world.isAnyPowerSelected() || ScrollWindow.isWindowActive());
        if (_task is { IsCompleted: false } && !resumed && !risky) return true;
        Finish();
        return false;
    }
#endif
}
