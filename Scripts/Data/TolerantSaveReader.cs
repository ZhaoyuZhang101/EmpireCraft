using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Data;

// 读模组存档时，哪一处跟现在的数据结构对不上(旧版存的格式)，就只丢那一处，其余照读。
// 以前一处转不了，整份模组数据就作废，各国政体全按文化重定(用户 2026-12-19 转玩家反馈"加载存档会失败")；
// 再有没兼容到的旧字段，也只少那一项。丢了哪些写进日志(见 Summary)。
// 文件截断、不是合法 JSON 的照旧抛出，由调用方当作读不出来。
public static class TolerantSaveReader
{
    // 一份存档最多跳过这么多处：再多多半是文件本身坏了，照抛
    public const int MaxDropped = 10000;
    private const int LoggedKinds = 8;

    public static T Read<T>(TextReader text, List<string> dropped)
    {
        JsonSerializer serializer = JsonSerializer.CreateDefault();
        int count = 0;
        serializer.Error += (_, args) =>
        {
            // 错误先报给出错的那一层，在那里接住就只丢那一个值，不再往外报
            if (!Skippable(args.ErrorContext.Error) || ++count > MaxDropped) return;
            dropped?.Add(args.ErrorContext.Path ?? "");
            args.ErrorContext.Handled = true;
        };
        using var json = new JsonTextReader(text) { CloseInput = false };
        return serializer.Deserialize<T>(json);
    }

    // 值本身读完整了、只是转不成现在的类型的才跳过；读坏了(截断、乱码)的不跳，免得在坏文件里越读越乱
    private static bool Skippable(global::System.Exception error) => error switch
    {
        JsonReaderException reader => reader.Message.StartsWith("Could not convert", global::System.StringComparison.Ordinal),
        JsonSerializationException => true,
        _ => error is global::System.FormatException or global::System.InvalidCastException or global::System.ArgumentException
    };

    // 日志用：按去掉下标的路径归类，处数多的在前
    public static string Summary(List<string> dropped)
    {
        if (dropped == null || dropped.Count == 0) return "";
        IEnumerable<string> kinds = dropped.GroupBy(path => Regex.Replace(path, @"\[\d+\]", "[]"))
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, global::System.StringComparer.Ordinal)
            .Take(LoggedKinds).Select(group => $"{group.Key}×{group.Count()}");
        int kindCount = dropped.Select(path => Regex.Replace(path, @"\[\d+\]", "[]")).Distinct().Count();
        return $"{dropped.Count} 处({kindCount} 种)：{string.Join(", ", kinds)}{(kindCount > LoggedKinds ? " 等" : "")}";
    }
}
