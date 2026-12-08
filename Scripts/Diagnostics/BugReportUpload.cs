using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.Diagnostics;

// 错误报告的上传：选线路、拼 multipart、看回话。不碰 Unity 和游戏数据，回归测试(Tests/BugReportLines.Tests.py)直接编这个文件跑。
public static partial class BugReportService
{
    // 三个地址，交之前同时探一下(GET，任何 HTTP 回话都算通)，按回话先后去交，前一个没交上再交后一个：
    // workers.dev 是 Cloudflare 上的 empirecraft-bug-report(Tools/BugReportWorker/worker.js)，国内连不上；
    // bug.cmhai.tech 是阿里云服务器(大厅进程里的 Tools/TerminalLobby/bug_report_service.py，接口相同)；
    // lobby.cmhai.tech/bug-report 是同一台服务器挂在大厅域名下，bug.cmhai.tech 的解析没生效时也能交。
    // cmhgamedev.dpdns.org 2026-11-28 被 Cloudflare 封了，不再用
    private static readonly string[] BugReportEndpoints =
    {
        "https://empirecraft-bug-report.zhangzhaoyu101.workers.dev/",
        "https://bug.cmhai.tech/",
        "https://lobby.cmhai.tech/bug-report"
    };

    private const int UploadTimeoutMilliseconds = 120000;
    // 探路最多等多久：国内连 workers.dev 常是一直连不上，不能像上传那样干等两分钟
    private const int ProbeTimeoutMilliseconds = 8000;

    internal sealed class ReportFile
    {
        public string Name;
        public string ContentType;
        public string SourcePath;
        public long Length;
        public byte[] Data;
    }

    internal sealed class UploadReceipt
    {
        public string ReportId;
        public int SavedFileCount;
        public bool EmailSent;
    }


    // 各地址同时探一下，按回话先后排；没回话的按原来的次序接在后面
    private static List<string> OrderEndpointsByReachability(string[] endpoints)
    {
        var answered = new List<string>();
        // 不 Dispose：等超时后还没回来的探路线程稍后照样要 Signal
        var done = new CountdownEvent(endpoints.Length);
        foreach (string endpoint in endpoints)
        {
            string address = endpoint;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (Probe(address))
                        lock (answered) answered.Add(address);
                }
                catch (Exception)
                {
                    // 探不通的排到最后
                }
                finally
                {
                    done.Signal();
                }
            });
        }
        done.Wait(ProbeTimeoutMilliseconds + 2000);

        var ordered = new List<string>();
        lock (answered) ordered.AddRange(answered);
        foreach (string endpoint in endpoints)
            if (!ordered.Contains(endpoint)) ordered.Add(endpoint);
        return ordered;
    }

    private static bool Probe(string endpoint)
    {
#pragma warning disable SYSLIB0014
        HttpWebRequest request = (HttpWebRequest)WebRequest.Create(endpoint);
#pragma warning restore SYSLIB0014
        request.Method = "GET";
        request.Timeout = ProbeTimeoutMilliseconds;
        request.ReadWriteTimeout = ProbeTimeoutMilliseconds;
        request.KeepAlive = false;
        request.Accept = "application/json";
        request.UserAgent = "EmpireCraft-BugReporter/2.0";
        request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);
        try
        {
            using (request.GetResponse())
                return true;
        }
        catch (WebException error) when (error.Response != null)
        {
            // workers.dev 对 GET 回 405，也说明连得上
            error.Response.Close();
            return true;
        }
    }

    internal static UploadReceipt UploadWithFallback(
        IReadOnlyList<ReportFile> files,
        string modVersion,
        string worldBoxVersion
    )
    {
        EmpireCraftUpdateService.EnableTls12();

        string boundary =
            "----------------EmpireCraft" +
            DateTime.UtcNow.Ticks.ToString(
                "x",
                CultureInfo.InvariantCulture
            );

        var failures = new List<string>();

        // 先探路：回话快的线路排前头，探不通的排最后(探活可能看错，照样再试一次)
        foreach (string endpoint in OrderEndpointsByReachability(BugReportEndpoints))
        {
            try
            {
                UploadReceipt receipt = UploadToEndpoint(
                    endpoint,
                    boundary,
                    files,
                    modVersion,
                    worldBoxVersion
                );

                if (receipt.SavedFileCount < files.Count)
                {
                    throw new Exception(
                        $"Server saved {receipt.SavedFileCount} of {files.Count} report files."
                    );
                }

                return receipt;
            }
            catch (Exception error)
            {
                failures.Add(
                    endpoint + " -> " + error.Message
                );
            }
        }

        throw new Exception(
            "All bug report servers failed.\n" +
            string.Join("\n", failures)
        );
    }

    private static void WriteMultipartBody(
        Stream body,
        IReadOnlyList<ReportFile> files,
        string boundary,
        string modVersion,
        string worldBoxVersion
    )
    {
        WriteFormField(
            body,
            boundary,
            "empirecraftVersion",
            modVersion
        );

        WriteFormField(
            body,
            boundary,
            "worldboxVersion",
            worldBoxVersion
        );

        foreach (ReportFile file in files)
        {
            WriteFilePart(
                body,
                boundary,
                "files",
                file
            );
        }

        WriteUtf8(body, "--" + boundary + "--\r\n");
    }

    private static UploadReceipt UploadToEndpoint(
        string endpoint,
        string boundary,
        IReadOnlyList<ReportFile> files,
        string modVersion,
        string worldBoxVersion
    )
    {
#pragma warning disable SYSLIB0014
        HttpWebRequest request =
            (HttpWebRequest)WebRequest.Create(endpoint);
#pragma warning restore SYSLIB0014

        request.Method = "POST";
        request.ContentType =
            "multipart/form-data; boundary=" + boundary;
        request.Timeout = UploadTimeoutMilliseconds;
        request.ReadWriteTimeout = UploadTimeoutMilliseconds;
        request.KeepAlive = false;
        request.ContentLength = CalculateMultipartLength(
            files,
            boundary,
            modVersion,
            worldBoxVersion
        );
        request.AllowWriteStreamBuffering = false;
        request.Accept = "application/json";
        request.UserAgent = "EmpireCraft-BugReporter/2.0";
        request.AutomaticDecompression =
            DecompressionMethods.GZip | DecompressionMethods.Deflate;
        request.CachePolicy = new RequestCachePolicy(
            RequestCacheLevel.BypassCache
        );

        request.Headers["X-EmpireCraft-Version"] =
            modVersion;

        request.Headers["X-WorldBox-Version"] =
            worldBoxVersion;

        request.Headers["X-EmpireCraft-Report-Time"] =
            DateTime.UtcNow.ToString("O");

        try
        {
            using (Stream requestStream = request.GetRequestStream())
            {
                WriteMultipartBody(
                    requestStream,
                    files,
                    boundary,
                    modVersion,
                    worldBoxVersion
                );
            }

            using (HttpWebResponse response =
                   (HttpWebResponse)request.GetResponse())
            {
                int statusCode = (int)response.StatusCode;

                if (statusCode < 200 || statusCode >= 300)
                {
                    throw new Exception(
                        $"HTTP {statusCode}"
                    );
                }

                string responseText;
                using (Stream stream = response.GetResponseStream())
                using (var reader = new StreamReader(stream))
                {
                    responseText = reader.ReadToEnd();
                }

                JObject payload;
                try
                {
                    payload = JObject.Parse(responseText);
                }
                catch (Exception error)
                {
                    throw new Exception(
                        "Bug report server returned an invalid response: " +
                        error.Message
                    );
                }

                if (payload.Value<bool?>("success") != true)
                {
                    throw new Exception(
                        payload.Value<string>("error") ??
                        "Bug report server did not confirm the upload."
                    );
                }

                // 国内线路(bug_report_service.py)报告存在服务器上就回 stored=true，邮件在后台发、发不出也不算没交上；
                // Cloudflare 那条只回 emailSent，邮件没发出去就换下一条线路再交一次(同以前)
                bool emailSent = payload.Value<bool?>("emailSent") == true;
                bool stored = payload.Value<bool?>("stored") == true;
                if (!emailSent && !stored)
                {
                    throw new Exception(
                        "Report was stored, but the author notification failed: " +
                        (payload.Value<string>("emailError") ?? "unknown error")
                    );
                }

                return new UploadReceipt
                {
                    ReportId = payload.Value<string>("reportId"),
                    SavedFileCount = payload.Value<int?>("savedFiles") ?? 0,
                    EmailSent = emailSent
                };
            }
        }
        catch (WebException webError)
        {
            HttpWebResponse response =
                webError.Response as HttpWebResponse;

            if (response != null)
            {
                int statusCode = (int)response.StatusCode;
                string responseText = "";

                try
                {
                    using (Stream stream = response.GetResponseStream())
                    using (var reader = new StreamReader(stream))
                    {
                        responseText = reader.ReadToEnd();
                    }
                }
                catch
                {
                    // Ignore secondary response-reading errors.
                }

                if (!string.IsNullOrWhiteSpace(responseText))
                {
                    throw new Exception(
                        $"HTTP {statusCode} - {responseText}"
                    );
                }

                throw new Exception(
                    $"HTTP {statusCode}"
                );
            }

            throw new Exception(webError.Message);
        }
    }

    private static void WriteFormField(
        Stream stream,
        string boundary,
        string name,
        string value
    )
    {
        WriteUtf8(stream, BuildFormFieldText(boundary, name, value));
    }

    private static string BuildFormFieldText(
        string boundary,
        string name,
        string value
    )
    {
        var builder = new StringBuilder();

        builder.Append("--");
        builder.Append(boundary);
        builder.Append("\r\n");
        builder.Append(
            "Content-Disposition: form-data; name=\""
        );
        builder.Append(name);
        builder.Append("\"\r\n\r\n");
        builder.Append(value ?? "");
        builder.Append("\r\n");

        return builder.ToString();
    }

    private static void WriteFilePart(
        Stream stream,
        string boundary,
        string fieldName,
        ReportFile file
    )
    {
        WriteUtf8(
            stream,
            BuildFilePartHeader(boundary, fieldName, file)
        );

        if (file.Data != null)
        {
            if (file.Data.LongLength != file.Length)
                throw new Exception("Bug report data length changed before upload.");
            stream.Write(file.Data, 0, file.Data.Length);
        }
        else
        {
            CopyFileToRequest(file, stream);
        }

        WriteUtf8(stream, "\r\n");
    }

    private static string BuildFilePartHeader(
        string boundary,
        string fieldName,
        ReportFile file
    )
    {
        var header = new StringBuilder();

        header.Append("--");
        header.Append(boundary);
        header.Append("\r\n");
        header.Append(
            "Content-Disposition: form-data; name=\""
        );
        header.Append(fieldName);
        header.Append("\"; filename=\"");
        header.Append(EscapeHeaderValue(file.Name));
        header.Append("\"\r\n");
        header.Append("Content-Type: ");
        header.Append(
            string.IsNullOrWhiteSpace(file.ContentType)
                ? "application/octet-stream"
                : file.ContentType
        );
        header.Append("\r\n\r\n");

        return header.ToString();
    }

    private static void CopyFileToRequest(
        ReportFile file,
        Stream destination
    )
    {
        using var input = new FileStream(
            file.SourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );

        var buffer = new byte[64 * 1024];
        long remaining = file.Length;
        while (remaining > 0)
        {
            int requested = (int)Math.Min(buffer.Length, remaining);
            int read = input.Read(buffer, 0, requested);
            if (read <= 0)
            {
                throw new Exception(
                    "A bug report file changed while it was being uploaded: " +
                    file.Name
                );
            }

            destination.Write(buffer, 0, read);
            remaining -= read;
        }
    }

    private static long CalculateMultipartLength(
        IReadOnlyList<ReportFile> files,
        string boundary,
        string modVersion,
        string worldBoxVersion
    )
    {
        long length = Encoding.UTF8.GetByteCount(
            BuildFormFieldText(
                boundary,
                "empirecraftVersion",
                modVersion
            )
        );
        length += Encoding.UTF8.GetByteCount(
            BuildFormFieldText(
                boundary,
                "worldboxVersion",
                worldBoxVersion
            )
        );

        foreach (ReportFile file in files)
        {
            length += Encoding.UTF8.GetByteCount(
                BuildFilePartHeader(boundary, "files", file)
            );
            length += file.Length;
            length += 2;
        }

        length += Encoding.UTF8.GetByteCount(
            "--" + boundary + "--\r\n"
        );
        return length;
    }

    private static string EscapeHeaderValue(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "file";

        return value
            .Replace("\\", "_")
            .Replace("\"", "_")
            .Replace("\r", "_")
            .Replace("\n", "_");
    }

    private static void WriteUtf8(
        Stream stream,
        string text
    )
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
