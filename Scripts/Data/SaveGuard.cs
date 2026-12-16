using System;
using System.IO;
using System.Runtime.InteropServices;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.Data;

// 存档写盘的保护(用户 2026-12-16 C 盘写满，两份自动存档的模组数据成了空文件，读了会丢模组内容)：
//   · 存之前看剩余空间，按上一份的大小估，不够就不存，原来的存档不动；
//   · 一律先写旁边的 .tmp，写完整了才换上正式的名字；中途失败删掉残件，旧的那份还在原处；
//   · 自动存档没写成，连它新建的文件夹一起删：留着看上去是一份正常的存档，还会把好的旧档挤掉。
public static class SaveGuard
{
    // 按上一份的大小放宽两成(世界一直在长)，再给原版那几个文件和系统留一点
    private const double Growth = 1.2d;
    private const long Margin = 128L << 20;

    // 上一份模组存档有多大；这一局还没存过的按读进来的那份
    public static long LastBytes;

    // 排查、测试用：顶替真的剩余空间
    public static Func<string, long> FreeBytesOverride;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(string folder, out ulong available, out ulong total, out ulong free);

    // 这个文件夹所在的盘还剩多少；问不出来返回 -1。按文件夹问(不按盘符)：文件夹可能是指向别的盘的联接。
    // 只在 Windows 上问：手机上问根目录得到的是系统分区，常年是 0
    public static long FreeBytes(string folder)
    {
        if (FreeBytesOverride != null) return FreeBytesOverride(folder);
        try
        {
            string full = Path.GetFullPath(folder);
            if (full.Length < 2 || full[1] != ':') return -1L;
            while (!string.IsNullOrEmpty(full) && !Directory.Exists(full)) full = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(full)) return -1L;
            if (!full.EndsWith("\\", StringComparison.Ordinal)) full += "\\";
            return GetDiskFreeSpaceExW(full, out ulong available, out _, out _) ? (long)Math.Min(available, long.MaxValue) : -1L;
        }
        catch (Exception)
        {
            return -1L;
        }
    }

    public static bool HasRoom(string folder, long expected, out long free)
    {
        free = FreeBytes(folder);
        return free < 0L || free >= (long)(Math.Max(0L, expected) * Growth) + Margin;
    }

    // 存之前：不够就抛，由调用方决定怎么收场
    public static void RequireRoom(string folder, string loadedFrom)
    {
        long expected = LastBytes;
        if (expected <= 0L && !string.IsNullOrEmpty(loadedFrom) && File.Exists(loadedFrom)) expected = new FileInfo(loadedFrom).Length;
        if (HasRoom(folder, expected, out long free)) return;
        throw new IOException(string.Format(LM.Get("save_no_room"), free >> 20, ((long)(expected * Growth) + Margin) >> 20));
    }

    // 先写 .tmp 再换名。失败时删残件、旧的放回原处，异常照抛
    public static void Replace(string path, Action<string> write)
    {
        string temporary = path + ".tmp", old = path + ".old";
        try
        {
            write(temporary);
            if (!Complete(temporary)) throw new IOException("存档没有写完整");
            TryDelete(old);
            if (File.Exists(path)) File.Move(path, old);
            try
            {
                File.Move(temporary, path);
            }
            catch (Exception)
            {
                if (!File.Exists(path) && File.Exists(old)) File.Move(old, path);
                throw;
            }
            TryDelete(old);
            LastBytes = new FileInfo(path).Length;
        }
        catch (Exception exception)
        {
            TryDelete(temporary);
            // 调用方按 IOException 接
            if (exception is not IOException && IsDiskFull(exception)) throw new IOException(exception.GetBaseException().Message, exception);
            throw;
        }
    }

    // 有没有写到最后一个括号
    private static bool Complete(string path)
    {
        using FileStream stream = File.OpenRead(path);
        if (stream.Length < 2L) return false;
        stream.Seek(-1L, SeekOrigin.End);
        return stream.ReadByte() == '}';
    }

    // 自动存档没写成：删掉它刚建的那个文件夹
    public static void DropFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][存档] 残缺的自动存档没删掉 {folder}: {exception.Message}");
        }
    }

    // 转文字的库可能在外面包一层，看最里面那个
    public static bool IsDiskFull(Exception exception) =>
        exception?.GetBaseException() is IOException inner && (inner.HResult & 0xFFFF) is 39 or 112;

    // 主线程：屏幕上说一声
    public static void Tell(string reason)
    {
        LogService.LogWarning("[EmpireCraft][存档] 没存成: " + reason);
        try
        {
            WorldTip.showNow(string.Format(LM.Get("save_not_written"), reason), false, "top", 8f);
        }
        catch (Exception)
        {
            // 界面还没起来
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // 留着下回覆盖
        }
    }
}
