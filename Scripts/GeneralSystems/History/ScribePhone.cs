#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 手机上的收发：用 Unity 自带的 UnityWebRequest。它只能在主线程上发、上看，所以后台把要发的递过来(Begin)，
// 主线程每帧推一推(Tick，由 HistoryScribe.Tick 叫)，后台等着取。
// 全走反射：手机版加载器在手机上编译源码，少一个程序集整个模组就编不过(见 CLAUDE.md)
public static class ScribePhone
{
    // Unity 这套起不来，一个字也没发出去
    public sealed class Unusable : Exception
    {
    }

    public sealed class Call
    {
        internal ScribeWire Wire;
        internal object Request, Handler;
        internal double Moved, Read;
        internal ulong Down, Up;
        internal int Seen;
        internal bool Sent;
        internal volatile bool Dropped;
        public volatile bool Done;
        // 以下都在 Done 之前写好
        public volatile byte[] Bytes = Array.Empty<byte>();
        public volatile string Failed;
        public volatile int Status;
        public volatile bool Unusable;
    }

    // 边收边看时隔多久取一回(秒)
    private const double ReadGap = 0.2d;
    private static readonly List<Call> Calls = new();
    private static readonly Stopwatch Watch = Stopwatch.StartNew();
    private static double _last;
    private static volatile bool _ready;
    private static bool _looked;
    private static Type _request, _buffer, _raw;

    public static bool Ready => _ready;

    private static double Now => Watch.Elapsed.TotalSeconds;

    public static Call Begin(ScribeWire wire)
    {
        var call = new Call { Wire = wire };
        lock (Calls) Calls.Add(call);
        return call;
    }

    // ───────── 主线程 ─────────
    public static void Tick()
    {
        if (!_looked)
        {
            _looked = true;
            if (UnityEngine.Application.isMobilePlatform) Look();
        }
        if (!_ready) return;
        List<Call> calls;
        // 切到别的应用去了一阵：那段不算没动静
        double now = Now, away = now - _last > 5d ? now - _last : 0d;
        _last = now;
        lock (Calls)
        {
            if (Calls.Count == 0) return;
            calls = new List<Call>(Calls);
        }
        foreach (Call call in calls)
        {
            call.Moved += away;
            bool over;
            try
            {
                over = Push(call);
            }
            catch (Exception exception)
            {
                Exception inner = exception is TargetInvocationException { InnerException: { } cause } ? cause : exception;
                LogService.LogWarning($"[EmpireCraft][联网] Unity 联网出错: {inner.GetType().Name}");
                if (call.Sent) call.Failed = "network";
                else call.Unusable = true;
                over = true;
            }
            if (!over) continue;
            lock (Calls) Calls.Remove(call);
            Close(call);
            call.Done = true;
        }
    }

    internal static void Look()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            _request ??= assembly.GetType("UnityEngine.Networking.UnityWebRequest", false);
            _buffer ??= assembly.GetType("UnityEngine.Networking.DownloadHandlerBuffer", false);
            _raw ??= assembly.GetType("UnityEngine.Networking.UploadHandlerRaw", false);
        }
        // 还没用到过的程序集不在已载入的单子上
        try
        {
            Assembly module = _request == null || _buffer == null || _raw == null ? Assembly.Load("UnityEngine.UnityWebRequestModule") : null;
            _request ??= module?.GetType("UnityEngine.Networking.UnityWebRequest", false);
            _buffer ??= module?.GetType("UnityEngine.Networking.DownloadHandlerBuffer", false);
            _raw ??= module?.GetType("UnityEngine.Networking.UploadHandlerRaw", false);
        }
        catch (Exception)
        {
            // 没有这个程序集
        }
        _ready = _request != null && _buffer != null && _raw != null;
        LogService.LogInfo("[EmpireCraft][联网] 手机上走 " + (_ready ? "Unity" : ".NET"));
    }

    private static object Get(object from, string name) => from.GetType().GetProperty(name)?.GetValue(from, null);
    private static void Set(object on, string name, object value) => on.GetType().GetProperty(name).SetValue(on, value, null);

    // 完了返回真
    private static bool Push(Call call)
    {
        ScribeWire wire = call.Wire;
        if (call.Dropped || wire.Cancelled)
        {
            if (call.Sent) _request.GetMethod("Abort", Type.EmptyTypes)?.Invoke(call.Request, null);
            return true;
        }
        if (!call.Sent)
        {
            Send(call, wire);
            call.Sent = true;
            call.Moved = Now;
            return false;
        }
        int status = Convert.ToInt32(Get(call.Request, "responseCode"));
        ulong up = Convert.ToUInt64(Get(call.Request, "uploadedBytes")), down = Convert.ToUInt64(Get(call.Request, "downloadedBytes"));
        if (up != call.Up || down != call.Down || status != call.Status) call.Moved = Now;
        (call.Up, call.Down, call.Status) = (up, down, status);
        if (up > 0 || status > 0) wire.Posted?.Invoke();
        bool done = (bool)Get(call.Request, "isDone");
        if (done || wire.Line != null && (int)down != call.Seen && Now - call.Read >= ReadGap)
        {
            call.Bytes = Get(call.Handler, "data") as byte[] ?? call.Bytes;
            (call.Seen, call.Read) = ((int)down, Now);
        }
        if (done)
        {
            // 有状态码的由叫的人照状态码办(三百几的 Unity 也算出错)；没有的是没连上，或收到一半断了
            string error = Get(call.Request, "error") as string;
            if (!string.IsNullOrEmpty(error) && status < 300)
            {
                call.Failed = error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 || error.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ? "timeout" : "network";
                LogService.LogInfo("[EmpireCraft][联网] 没连上: " + error.Replace(wire.Address.Host, "…"));
            }
            return true;
        }
        if (Now - call.Moved < (status > 0 ? wire.Idle : wire.Connect)) return false;
        _request.GetMethod("Abort", Type.EmptyTypes)?.Invoke(call.Request, null);
        call.Failed = "timeout";
        return true;
    }

    private static void Send(Call call, ScribeWire wire)
    {
        call.Request = Activator.CreateInstance(_request, wire.Address.AbsoluteUri, wire.Body != null ? "POST" : "GET");
        call.Handler = Activator.CreateInstance(_buffer);
        Set(call.Request, "downloadHandler", call.Handler);
        MethodInfo header = _request.GetMethod("SetRequestHeader", new[] { typeof(string), typeof(string) });
        void Head(string name, string value) => header.Invoke(call.Request, new object[] { name, value });
        if (wire.Body != null)
        {
            Set(call.Request, "uploadHandler", Activator.CreateInstance(_raw, new object[] { Encoding.UTF8.GetBytes(wire.Body) }));
            Head("Content-Type", "application/json; charset=utf-8");
        }
        Head("Accept", wire.Accept);
        if (wire.Key.Length > 0) Head("Authorization", "Bearer " + wire.Key);
        Set(call.Request, "redirectLimit", 0);
        _request.GetMethod("SendWebRequest", Type.EmptyTypes).Invoke(call.Request, null);
    }

    private static void Close(Call call)
    {
        try
        {
            (call.Request as IDisposable)?.Dispose();
        }
        catch (Exception)
        {
            // 关不掉就由它自己回收
        }
    }
}
#endif
