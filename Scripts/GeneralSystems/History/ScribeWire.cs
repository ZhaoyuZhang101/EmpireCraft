#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using EmpireCraft.Scripts.Diagnostics;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 那头没答应的：状态码；没连上的是 0。只带缘由，不带地址
public sealed class ScribeWireException : Exception
{
    public readonly string Why;
    public readonly int Status;

    public ScribeWireException(string why, int status = 0) : base(why)
    {
        Why = why;
        Status = status;
    }
}

// 一次收发：修史、AI 执政、召见问对、充值共用。不跟着跳转走(密钥只交给填的那个地址)、有时限，在后台线程里叫。
//   · 电脑上用 .NET 自带的；
//   · 手机上它一启动就抛异常(ServicePointManager 的静态构造，2026-10-22 起就知道)，一概连不上(群友 2026-12-17 充值报
//     「连不上接口」)，改走 Unity 自带的(见 ScribePhone)；Unity 那套也起不来时再试 .NET 的。
public sealed class ScribeWire
{
    public Uri Address;
    // 等应声、等下一段各至多多少秒
    public int Connect = 20, Idle = 20;
    public string Key = "", Accept = "application/json";
    // 有就是 POST，没有是 GET
    public string Body;
    // 边收边看：来一行叫一次，返回真就不再收
    public Func<string, bool> Line;
    // 发出去了(断在半路也当花了钱算)
    internal Action Posted;
    internal volatile bool Cancelled;
    private const int Lines = 16;
    private HttpWebRequest _request;

    public int Status { get; private set; }
    // 那头拒了(四百几、五百几)时回的话，至多 SaidMost 字；充值凭它说清为什么不办
    public string Said { get; private set; } = "";
    private const int SaidMost = 2048;

    private static string Cut(string text) => text.Length > SaidMost ? text.Substring(0, SaidMost) : text;

    // 收完返回全文；边收边看的返回空。三百几的也照收，Status 里是什么由叫的人看
    public string Run()
    {
        if (ScribePhone.Ready)
            try
            {
                return Phone();
            }
            catch (ScribePhone.Unusable)
            {
                // 还没发出去，换一套再试
            }
        return Desk();
    }

    public void Abort()
    {
        Cancelled = true;
        _request?.Abort();
    }

    private string Desk()
    {
        EmpireCraftUpdateService.EnableTls12();
#pragma warning disable SYSLIB0014
        var request = (HttpWebRequest)WebRequest.Create(Address);
#pragma warning restore SYSLIB0014
        // 同一个地址默认只许两条连接：几篇一起写、几国一起问，后来的会堵着等到超时
        if (request.ServicePoint.ConnectionLimit < Lines) request.ServicePoint.ConnectionLimit = Lines;
        request.Accept = Accept;
        request.UserAgent = "EmpireCraft-Scribe/1.0";
        request.Timeout = Connect * 1000;
        request.ReadWriteTimeout = Idle * 1000;
        request.AllowAutoRedirect = false;
        request.KeepAlive = false;
        if (Key.Length > 0) request.Headers["Authorization"] = "Bearer " + Key;
        _request = request;
        if (Cancelled) return "";
        if (Body != null)
        {
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            byte[] bytes = Encoding.UTF8.GetBytes(Body);
            request.ContentLength = bytes.Length;
            using Stream output = request.GetRequestStream();
            output.Write(bytes, 0, bytes.Length);
        }
        Posted?.Invoke();
        if (Cancelled) return "";
        HttpWebResponse answered;
        try
        {
            answered = (HttpWebResponse)request.GetResponse();
        }
        catch (WebException web) when (web.Response is HttpWebResponse refused)
        {
            try
            {
                using var said = new StreamReader(refused.GetResponseStream(), Encoding.UTF8);
                var buffer = new char[SaidMost];
                Said = new string(buffer, 0, said.ReadBlock(buffer, 0, SaidMost));
            }
            catch (Exception)
            {
                // 读不出来就只凭状态码
            }
            throw;
        }
        using var response = answered;
        Status = (int)response.StatusCode;
        using var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8);
        if (Line == null || Status >= 300) return reader.ReadToEnd();
        while (!Cancelled && reader.ReadLine() is { } line)
            if (Line(line)) break;
        return "";
    }

    private string Phone()
    {
        ScribePhone.Call call = ScribePhone.Begin(this);
        var lines = new ScribeLines();
        bool enough = false;
        while (true)
        {
            // 先看完没完再取：完了之后取到的就是全部
            bool done = call.Done;
            if (Line != null)
                foreach (string line in lines.Take(call.Bytes, done))
                    if (!enough && !Cancelled && Line(line)) enough = call.Dropped = true;
            if (done || enough) break;
            if (Cancelled)
            {
                call.Dropped = true;
                return "";
            }
            Thread.Sleep(30);
        }
        Status = call.Status;
        if (call.Unusable) throw new ScribePhone.Unusable();
        if (enough) return "";
        if (call.Failed != null) throw new ScribeWireException(call.Failed);
        if (Status >= 400)
        {
            Said = Cut(Encoding.UTF8.GetString(call.Bytes));
            throw new ScribeWireException(ScribeRules.Failure(Status), Status);
        }
        return Line == null ? Encoding.UTF8.GetString(call.Bytes) : "";
    }

    // 没办成的缘由(见 ScribeRules.Failure)与状态码
    public static (string why, int status) Explain(Exception exception, int status = 0)
    {
        if (exception is ScribeWireException told) return (told.Why, told.Status > 0 ? told.Status : status);
        if (exception is WebException web)
        {
            if (web.Response is not HttpWebResponse answer) return (web.Status == WebExceptionStatus.Timeout ? "timeout" : "network", status);
            status = (int)answer.StatusCode;
            answer.Close();
            return (ScribeRules.Failure(status), status);
        }
        // 不是网络上的事：只记是哪一种错，原文里可能带着地址
        LogService.LogInfo($"[EmpireCraft][联网] 出错: {exception.GetType().Name} {exception.InnerException?.GetType().Name}");
        return ("network", status);
    }

    public static int StatusOf(Exception exception) =>
        exception is ScribeWireException told ? told.Status : exception is WebException { Response: HttpWebResponse answer } ? (int)answer.StatusCode : 0;
}

// 把陆续收到的字节按行切开：半行、半个字留到下一回
public sealed class ScribeLines
{
    private int _at;

    public List<string> Take(byte[] bytes, bool last)
    {
        var lines = new List<string>();
        for (int at = _at; at < bytes.Length; at++)
        {
            if (bytes[at] != (byte)'\n') continue;
            lines.Add(Encoding.UTF8.GetString(bytes, _at, at - _at).TrimEnd('\r'));
            _at = at + 1;
        }
        if (last && _at < bytes.Length)
        {
            lines.Add(Encoding.UTF8.GetString(bytes, _at, bytes.Length - _at).TrimEnd('\r'));
            _at = bytes.Length;
        }
        return lines;
    }
}
#endif
