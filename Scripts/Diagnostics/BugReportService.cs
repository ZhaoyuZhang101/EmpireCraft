using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Threading;
using EmpireCraft.Scripts.Data;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Diagnostics;

public enum BugReportSendStatus
{
    Idle,
    Sending,
    Sent,
    DraftOpened,
    Cancelled,
    PlayerLogMissing,
    SaveDataMissing,
    PayloadTooLarge,
    Failed
}

public sealed class BugReportSendResult
{
    public BugReportSendStatus Status;
    public string ReportDirectory;
    public string Error;
    public string ReportId;
    public bool SaveDataIncluded;
    public bool EmailSent;
    public int SavedFileCount;
    public long Revision;
}

// 上传(选线路、拼 multipart、看回话)在 BugReportUpload.cs
public static partial class BugReportService
{
    private const long MaximumCombinedUploadBytes = 90L * 1024L * 1024L;
    private const long SummarySizeReserveBytes = 256L * 1024L;
    private static readonly object SendSync = new();
    private static bool _sendBusy;
    private static BugReportSendResult _sendSnapshot = new()
    {
        Status = BugReportSendStatus.Idle
    };

    private sealed class ReportEnvironment
    {
        public string PlayerLogPath;
        public string SaveDataPath;
        public string DebugLogPath;
        public string LegacyReportRoot;
        public string ModVersion;
        public string WorldBoxVersion;
        public string OperatingSystem;
        public string ProcessorType;
        public int ProcessorCount;
        public int SystemMemorySize;
        public string GraphicsDeviceName;
    }

    public static string FindPlayerLog()
    {
        try
        {
            var property = typeof(Application).GetProperty("consoleLogPath");
            string unityPath = property?.GetValue(null, null) as string;

            if (!string.IsNullOrWhiteSpace(unityPath) && File.Exists(unityPath))
                return unityPath;
        }
        catch
        {
            // Older Unity versions do not expose consoleLogPath.
        }

        var candidates = new List<string>();

        string home =
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        string local =
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        string localRoot = string.IsNullOrWhiteSpace(local)
            ? null
            : Directory.GetParent(local)?.FullName;

        if (!string.IsNullOrWhiteSpace(localRoot))
        {
            candidates.Add(
                Path.Combine(
                    localRoot,
                    "LocalLow",
                    "mkarpenko",
                    "WorldBox",
                    "Player.log"
                )
            );
        }

        if (!string.IsNullOrWhiteSpace(home))
        {
            candidates.Add(
                Path.Combine(
                    home,
                    "Library",
                    "Logs",
                    "mkarpenko",
                    "WorldBox",
                    "Player.log"
                )
            );

            candidates.Add(
                Path.Combine(
                    home,
                    ".config",
                    "unity3d",
                    "mkarpenko",
                    "WorldBox",
                    "Player.log"
                )
            );
        }

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return candidates.Count > 0
            ? candidates[0]
            : "Player.log";
    }

    // 玩家在反馈窗口里写的问题描述，写进报告摘要(EmpireCraft-report.txt)的开头；过长的截断
    public const int MaximumDescriptionLength = 2000;

    public static BugReportSendResult Send(bool includeSaveData = false, string description = "")
    {
        return Send(CaptureEnvironment(), includeSaveData, description);
    }

    public static BugReportSendResult BeginSend(bool includeSaveData = false, string description = "")
    {
        ReportEnvironment environment = CaptureEnvironment();

        lock (SendSync)
        {
            if (_sendBusy)
                return CloneResult(_sendSnapshot);

            BugReportSendResult validation;
            try
            {
                validation = ValidateEnvironment(
                    environment,
                    includeSaveData
                );
            }
            catch (Exception error)
            {
                validation = new BugReportSendResult
                {
                    Status = BugReportSendStatus.Failed,
                    SaveDataIncluded = includeSaveData,
                    Error = error.Message
                };
            }
            if (validation != null)
            {
                PublishLocked(validation);
                return CloneResult(_sendSnapshot);
            }

            _sendBusy = true;
            PublishLocked(new BugReportSendResult
            {
                Status = BugReportSendStatus.Sending,
                SaveDataIncluded = includeSaveData
            });
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            BugReportSendResult result;
            try
            {
                result = Send(environment, includeSaveData, description);
            }
            catch (Exception error)
            {
                result = new BugReportSendResult
                {
                    Status = BugReportSendStatus.Failed,
                    SaveDataIncluded = includeSaveData,
                    Error = error.Message
                };
            }

            lock (SendSync)
            {
                _sendBusy = false;
                PublishLocked(result);
            }
        });

        return GetSendSnapshot();
    }

    public static BugReportSendResult GetSendSnapshot()
    {
        lock (SendSync)
        {
            return CloneResult(_sendSnapshot);
        }
    }

    private static BugReportSendResult Send(
        ReportEnvironment environment,
        bool includeSaveData,
        string description
    )
    {
        try
        {
            CleanupLegacyReportFiles(environment.LegacyReportRoot);

            BugReportSendResult validation = ValidateEnvironment(
                environment,
                includeSaveData
            );
            if (validation != null)
                return validation;

            List<ReportFile> files = BuildReportFiles(
                environment,
                includeSaveData,
                description,
                out bool saveDataIncluded
            );

            UploadReceipt receipt = UploadWithFallback(
                files,
                environment.ModVersion,
                environment.WorldBoxVersion
            );

            return new BugReportSendResult
            {
                Status = BugReportSendStatus.Sent,
                ReportDirectory = null,
                ReportId = receipt.ReportId,
                SaveDataIncluded = saveDataIncluded,
                EmailSent = receipt.EmailSent,
                SavedFileCount = receipt.SavedFileCount
            };
        }
        catch (Exception error)
        {
            return new BugReportSendResult
            {
                Status = BugReportSendStatus.Failed,
                ReportDirectory = null,
                SaveDataIncluded = includeSaveData,
                Error = error.Message
            };
        }
    }

    public static string FindEmpireCraftSaveData()
    {
        string path = DataManager.CurrentSaveDataPath;
        if (string.IsNullOrWhiteSpace(path))
            return "";

        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    public static string GetModAuthor()
    {
        return GetManifestValue("author", "EmpireCraft");
    }

    private static ReportEnvironment CaptureEnvironment()
    {
        return new ReportEnvironment
        {
            PlayerLogPath = FindPlayerLog(),
            SaveDataPath = FindEmpireCraftSaveData(),
            DebugLogPath = Path.Combine(
                ModClass._declare?.FolderPath ?? "",
                "EmpireCraft.debug.log"
            ),
            LegacyReportRoot = Path.Combine(
                Application.persistentDataPath,
                "EmpireCraftBugReports"
            ),
            ModVersion = GetModVersion(),
            WorldBoxVersion = Application.version,
            OperatingSystem = SystemInfo.operatingSystem,
            ProcessorType = SystemInfo.processorType,
            ProcessorCount = SystemInfo.processorCount,
            SystemMemorySize = SystemInfo.systemMemorySize,
            GraphicsDeviceName = SystemInfo.graphicsDeviceName
        };
    }

    private static BugReportSendResult ValidateEnvironment(
        ReportEnvironment environment,
        bool includeSaveData
    )
    {
        if (!File.Exists(environment.PlayerLogPath))
        {
            return new BugReportSendResult
            {
                Status = BugReportSendStatus.PlayerLogMissing
            };
        }

        if (includeSaveData &&
            (string.IsNullOrWhiteSpace(environment.SaveDataPath) ||
             !File.Exists(environment.SaveDataPath)))
        {
            return new BugReportSendResult
            {
                Status = BugReportSendStatus.SaveDataMissing
            };
        }

        long payloadBytes = new FileInfo(environment.PlayerLogPath).Length;
        if (File.Exists(environment.DebugLogPath))
            payloadBytes += new FileInfo(environment.DebugLogPath).Length;
        if (includeSaveData)
            payloadBytes += new FileInfo(environment.SaveDataPath).Length;

        if (payloadBytes + SummarySizeReserveBytes > MaximumCombinedUploadBytes)
        {
            return new BugReportSendResult
            {
                Status = BugReportSendStatus.PayloadTooLarge,
                SaveDataIncluded = includeSaveData,
                Error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Report size is {0:0.0} MB; the upload limit is {1} MB.",
                    payloadBytes / 1024d / 1024d,
                    MaximumCombinedUploadBytes / 1024L / 1024L
                )
            };
        }

        return null;
    }

    private static void PublishLocked(BugReportSendResult result)
    {
        result ??= new BugReportSendResult
        {
            Status = BugReportSendStatus.Failed,
            Error = "Unknown bug report error."
        };
        result.Revision = _sendSnapshot.Revision + 1;
        _sendSnapshot = result;
    }

    private static BugReportSendResult CloneResult(BugReportSendResult source)
    {
        return new BugReportSendResult
        {
            Status = source.Status,
            ReportDirectory = source.ReportDirectory,
            Error = source.Error,
            ReportId = source.ReportId,
            SaveDataIncluded = source.SaveDataIncluded,
            EmailSent = source.EmailSent,
            SavedFileCount = source.SavedFileCount,
            Revision = source.Revision
        };
    }

    public static bool OpenPlayerLogFolder()
    {
        string path = FindPlayerLog();

        if (!File.Exists(path))
            return false;

        RevealFile(path);
        return true;
    }

    public static bool OpenEmpireCraftSaveFolder()
    {
        string path = FindEmpireCraftSaveData();

        if (!File.Exists(path))
            return false;

        RevealFile(path);
        return true;
    }

    private static List<ReportFile> BuildReportFiles(
        ReportEnvironment environment,
        bool includeSaveData,
        string description,
        out bool saveDataIncluded
    )
    {
        var files = new List<ReportFile>();

        files.Add(
            new ReportFile
            {
                Name = "Player.log",
                ContentType = "text/plain",
                SourcePath = environment.PlayerLogPath,
                Length = new FileInfo(environment.PlayerLogPath).Length
            }
        );

        if (File.Exists(environment.DebugLogPath))
        {
            files.Add(
                new ReportFile
                {
                    Name = "EmpireCraft.debug.log",
                    ContentType = "text/plain",
                    SourcePath = environment.DebugLogPath,
                    Length = new FileInfo(environment.DebugLogPath).Length
                }
            );
        }

        saveDataIncluded = false;
        string saveDataStatus = includeSaveData
            ? "included as " + DataManager.EmpireCraftSaveFileName
            : "not requested by the user";

        if (includeSaveData)
        {
            files.Add(
                new ReportFile
                {
                    Name = DataManager.EmpireCraftSaveFileName,
                    ContentType = "application/json; charset=utf-8",
                    SourcePath = environment.SaveDataPath,
                    Length = new FileInfo(environment.SaveDataPath).Length
                }
            );
            saveDataIncluded = true;
        }

        byte[] summaryBytes = new UTF8Encoding(false).GetBytes(
            BuildSummary(environment, saveDataIncluded, saveDataStatus, description)
        );

        files.Add(
            new ReportFile
            {
                Name = "EmpireCraft-report.txt",
                ContentType = "text/plain; charset=utf-8",
                Length = summaryBytes.LongLength,
                Data = summaryBytes
            }
        );

        long totalBytes = 0;

        foreach (ReportFile file in files)
        {
            totalBytes += file.Length;
        }

        if (totalBytes <= 0)
            throw new Exception("No bug report data was collected.");

        if (totalBytes > MaximumCombinedUploadBytes)
        {
            throw new Exception(
                "Bug report files are too large to upload."
            );
        }

        return files;
    }

    private static string BuildSummary(
        ReportEnvironment environment,
        bool saveDataIncluded,
        string saveDataStatus,
        string description
    )
    {
        var text = new StringBuilder();

        text.AppendLine("EmpireCraft automatic bug report");
        description = description?.Trim() ?? "";
        if (description.Length > MaximumDescriptionLength)
            description = description.Substring(0, MaximumDescriptionLength) + " …";
        text.AppendLine();
        text.AppendLine("=== Player description ===");
        text.AppendLine(description.Length > 0 ? description : "(none)");
        text.AppendLine("==========================");
        text.AppendLine();
        text.AppendLine($"Created: {DateTime.Now:O}");
        text.AppendLine($"EmpireCraft: {environment.ModVersion}");
        text.AppendLine($"WorldBox: {environment.WorldBoxVersion}");
        text.AppendLine($"Operating system: {environment.OperatingSystem}");
        text.AppendLine(
            $"CPU: {environment.ProcessorType} " +
            $"({environment.ProcessorCount} threads)"
        );
        text.AppendLine(
            $"Memory: {environment.SystemMemorySize} MB"
        );
        text.AppendLine(
            $"GPU: {environment.GraphicsDeviceName}"
        );
        text.AppendLine();
        text.AppendLine(
            "Player.log is included automatically."
        );
        text.AppendLine(
            "EmpireCraft save data: " +
            (saveDataIncluded
                ? saveDataStatus
                : saveDataStatus + ".")
        );

        return text.ToString();
    }

    private static string GetModVersion()
    {
        return GetManifestValue("version", "unknown");
    }

    private static string GetManifestValue(string key, string fallback)
    {
        try
        {
            string path = Path.Combine(
                ModClass._declare?.FolderPath ?? "",
                "mod.json"
            );

            if (File.Exists(path))
            {
                return JObject
                    .Parse(File.ReadAllText(path))
                    .Value<string>(key)
                    ?? fallback;
            }
        }
        catch
        {
            // A malformed manifest should not prevent collecting a report.
        }

        return fallback;
    }

    private static void CleanupLegacyReportFiles(string legacyRoot)
    {
        try
        {
            if (Directory.Exists(legacyRoot))
                Directory.Delete(legacyRoot, true);
        }
        catch
        {
            // Cleanup failure should never block sending a report.
        }
    }

    private static void RevealFile(string path)
    {
        if (
            Environment.OSVersion.Platform ==
            PlatformID.Win32NT
        )
        {
            // Unity 的 consoleLogPath 给的是正斜杠路径(C:/Users/.../Player.log)，explorer 的 /select 不认，
            // 会退回去打开"文档"之类的默认位置。先规范成反斜杠的绝对路径。
            string windowsPath = Path.GetFullPath(path).Replace('/', '\\');
            try
            {
                Process.Start(
                    new ProcessStartInfo(
                        "explorer.exe",
                        $"/select,\"{windowsPath}\""
                    )
                    {
                        UseShellExecute = true
                    }
                );
                return;
            }
            catch
            {
                // explorer 起不来就退回直接打开所在文件夹
            }
        }

        OpenDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
    }

    private static void OpenDirectory(string directory)
    {
        if (
            string.IsNullOrWhiteSpace(directory) ||
            !Directory.Exists(directory)
        )
        {
            return;
        }

        Process.Start(
            new ProcessStartInfo(directory)
            {
                UseShellExecute = true
            }
        );
    }
}
