using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.services;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace EmpireCraft.Scripts.Data;

// 模组存档多核写(用户 2026-11-17 要多核)：存档时世界是停着的(主线程在等)，上百兆的数据只读不改，
// 正好分给几个核同时转成文字——大的列表(族谱、各国各城各人的扩展数据)切成片、每片一个任务，其余每项一个任务；
// 主线程一批一批收回来按原来的先后写盘。写出来的文件同一个核从头写到尾的一字不差(Verify 开着时两样都写、逐字节比)。
// 一批只做"核数的两倍"那么多片，写完就放掉：内存里同时只有一两批的文字，小内存的服务器上不会把整份存档攒在内存里。
// 独立核心和游戏里都开(用户 2026-12-10 存档一回卡 7 秒)。出了岔子(设置不是默认的、哪一片转不出来)退回老办法重写一遍。
// 游戏里每次开游戏后头一回存档多核写完再照老办法写一份逐字节比(SelfCheck)：游戏里有核心里没有的数据(带实体的人物等)，
// 比出不一样就这一局退回一个核写。
public static class ParallelSaveWriter
{
    public static bool Enabled = true;
    // 头一回存档自查过没有(独立核心开服时设 true 跳过，由 --verify-save 管)
    public static bool SelfChecked;
    // 排查用(独立核心的 --verify-save)：多核写完再照老办法写一份到旁边，逐字节比
    public static bool Verify;
    public static int Written, FellBack, Verified, Mismatched;
    public static double LastMilliseconds;
    // 一片至多这么多项；一个列表至少分成这么多片(项少而每项很大的，如史书、帝国，不挤在一片里：
    // 一片的文字是一个字符串，几百兆就占满内存，过了 1G 直接报错、退回一个核从头写)
    private const int ChunkItems = 256, MinPieces = 32;
    // 头一回自查只查这么大以内的：大档再照老办法写一遍要多停几十秒
    private const long SelfCheckBytes = 64L << 20;

    private sealed class Piece
    {
        public object Value;
        public IList List;
        // 字典：键(已转成带引号的文字)，值在 List 里
        public List<string> Keys;
        public int From, To;
        public string Before, After, Text;
    }

    // 先写到旁边、写完整了才换上这个名字；没写成抛异常，原来那份不动(见 SaveGuard)
    public static void Write(string path, SaveData data) => SaveGuard.Replace(path, temporary => WriteTo(temporary, data));

    private static void WriteTo(string path, SaveData data)
    {
        var clock = global::System.Diagnostics.Stopwatch.StartNew();
        if (Enabled && ParallelWork.MaxWorkers > 1)
        {
            try
            {
                WriteChunked(path, data);
                Written++;
                LastMilliseconds = clock.Elapsed.TotalMilliseconds;
                if (Verify) VerifyAgainstPlain(path, data);
                else if (!SelfChecked && SaveArchive.TextBytes(path) > SelfCheckBytes) SelfChecked = true;
                else if (!SelfChecked && SaveGuard.HasRoom(Path.GetDirectoryName(path), new FileInfo(path).Length, out _))
                {
                    SelfChecked = true;
                    int mismatched = Mismatched;
                    VerifyAgainstPlain(path, data);
                    if (Mismatched != mismatched)
                    {
                        // 也可能是两遍之间世界变了(自动存档那一帧还没走完，有国家正好灭亡)：再多核写一遍，同老办法那份一样就不算错
                        WriteChunked(path, data);
                        if (SameText(path, path + ".verify"))
                        {
                            SaveGuard.TryDelete(path + ".verify");
                            LogService.LogInfo("[EmpireCraft][存档] 自查头一遍对不上，是写的时候世界还在变；重写后一致");
                            return;
                        }
                        Enabled = false;
                        // 老办法那份才是对的：挪回存档名
                        File.Copy(path + ".verify", path, true);
                        SaveGuard.TryDelete(path + ".verify");
                        LogService.LogWarning("[EmpireCraft][存档] 多核写与单核不一致，这一局改回一个核写");
                    }
                    else LogService.LogInfo($"[EmpireCraft][存档] 多核写自查一致({ParallelWork.MaxWorkers} 核)");
                }
                return;
            }
            catch (Exception exception) when (!SaveGuard.IsDiskFull(exception))
            {
                FellBack++;
                LogService.LogWarning($"[EmpireCraft][存档] 多核写没成，改回一个核写: {exception.Message}");
            }
        }
        WritePlain(path, data);
        LastMilliseconds = clock.Elapsed.TotalMilliseconds;
    }

    private static void WritePlain(string path, SaveData data)
    {
        // 流式序列化直接写盘：不先攒出一个大字符串
        using StreamWriter writer = SaveArchive.OpenWriter(path);
        JsonSerializer.CreateDefault().Serialize(writer, data);
    }

    private static void WriteChunked(string path, SaveData data)
    {
        JsonSerializer probe = JsonSerializer.CreateDefault();
        // 切片各自转文字要同整份一起转是一个结果：只认默认的设置(不带类型名、不记引用、不省空值与默认值、不排版)
        if (probe.NullValueHandling != NullValueHandling.Include || probe.DefaultValueHandling != DefaultValueHandling.Include ||
            probe.PreserveReferencesHandling != PreserveReferencesHandling.None || probe.TypeNameHandling != TypeNameHandling.None ||
            probe.Formatting != Formatting.None)
            throw new NotSupportedException("序列化设置不是默认的");
        if (probe.ContractResolver.ResolveContract(typeof(SaveData)) is not JsonObjectContract contract)
            throw new NotSupportedException("存档对象不是按字段逐项写的");
        var pieces = new List<Piece>();
        bool firstProperty = true;
        foreach (JsonProperty property in contract.Properties)
        {
            if (property.Ignored || !property.Readable) continue;
            if (property.ShouldSerialize != null && !property.ShouldSerialize(data)) continue;
            if (property.NullValueHandling.HasValue || property.DefaultValueHandling.HasValue || property.Converter != null ||
                property.ItemConverter != null || property.IsReference == true || property.TypeNameHandling.HasValue)
                throw new NotSupportedException("字段 " + property.PropertyName + " 有单独的序列化设置");
            object value = property.ValueProvider.GetValue(data);
            string head = (firstProperty ? "" : ",") + JsonConvert.ToString(property.PropertyName) + ":";
            firstProperty = false;
            Type type = value?.GetType();
            Type shape = type is { IsGenericType: true } ? type.GetGenericTypeDefinition() : null;
            if (value is IList list && shape == typeof(List<>) && list.Count > 1) Split(pieces, list, null, head);
            else if (value is IDictionary map && shape == typeof(Dictionary<,>) && map.Count > 1 && PlainKeys(type))
            {
                var keys = new List<string>(map.Count);
                var values = new List<object>(map.Count);
                foreach (DictionaryEntry entry in map)
                {
                    keys.Add(JsonConvert.ToString(Convert.ToString(entry.Key, CultureInfo.InvariantCulture)));
                    values.Add(entry.Value);
                }
                Split(pieces, values, keys, head);
            }
            else pieces.Add(new Piece { Value = value, Before = head, After = "" });
        }

        int batch = Math.Max(2, ParallelWork.MaxWorkers * 2);
        using StreamWriter writer = SaveArchive.OpenWriter(path);
        writer.Write('{');
        // 压缩、写盘只能一个线程按序来：写着上一批，工作线程同时转下一批
        Task writing = null;
        try
        {
            for (int start = 0; start < pieces.Count; start += batch)
            {
                int count = Math.Min(batch, pieces.Count - start);
                int offset = start;
                Exception failed = null;
                ParallelWork.For(count, index =>
                {
                    try
                    {
                        Render(pieces[offset + index]);
                    }
                    catch (Exception exception)
                    {
                        failed = exception;
                    }
                });
                if (failed != null) throw failed;
                writing?.Wait();
                writing = Task.Run(() =>
                {
                    for (int index = 0; index < count; index++)
                    {
                        Piece piece = pieces[offset + index];
                        writer.Write(piece.Before);
                        writer.Write(piece.Text);
                        writer.Write(piece.After);
                        piece.Text = null;
                    }
                });
            }
            writing?.Wait();
        }
        catch (Exception)
        {
            // 关文件之前先等手上那批写完(写坏了的异常已在往外抛)
            if (writing != null) Task.WaitAny(writing);
            throw;
        }
        writer.Write('}');
    }

    // 键就是文字或整数的字典：键怎么写是定的，可以拆开
    private static bool PlainKeys(Type map) => map.GetGenericArguments()[0] is var key && (key == typeof(string) || key == typeof(int) || key == typeof(long));

    private static void Split(List<Piece> pieces, IList list, List<string> keys, string head)
    {
        int step = Math.Max(1, Math.Min(ChunkItems, list.Count / MinPieces));
        for (int from = 0; from < list.Count; from += step)
        {
            int to = Math.Min(list.Count, from + step);
            pieces.Add(new Piece
            {
                List = list, Keys = keys, From = from, To = to, Before = from == 0 ? head + (keys == null ? "[" : "{") : ",",
                After = to < list.Count ? "" : keys == null ? "]" : "}"
            });
        }
    }

    // 工作线程：一片转成文字。只读，不碰别的片
    private static void Render(Piece piece)
    {
        JsonSerializer serializer = JsonSerializer.CreateDefault();
        var text = new StringBuilder(1 << 14);
        using var output = new StringWriter(text, CultureInfo.InvariantCulture);
        if (piece.List == null)
        {
            using var json = new JsonTextWriter(output) { CloseOutput = false };
            serializer.Serialize(json, piece.Value);
        }
        else
            for (int index = piece.From; index < piece.To; index++)
            {
                if (index > piece.From) output.Write(',');
                if (piece.Keys != null)
                {
                    output.Write(piece.Keys[index]);
                    output.Write(':');
                }
                using var json = new JsonTextWriter(output) { CloseOutput = false };
                serializer.Serialize(json, piece.List[index]);
            }
        output.Flush();
        piece.Text = text.ToString();
    }

    private static void VerifyAgainstPlain(string path, SaveData data)
    {
        string plain = path + ".verify";
        try
        {
            WritePlain(plain, data);
            bool same = SameText(path, plain);
            if (same)
            {
                Verified++;
                File.Delete(plain);
            }
            else
            {
                Mismatched++;
                LogService.LogWarning($"[EmpireCraft][存档] 多核写出来的同一个核写的不一样，两份都留着: {path} / {plain}");
            }
        }
        catch (Exception exception)
        {
            SaveGuard.TryDelete(plain);
            LogService.LogWarning($"[EmpireCraft][存档] 核对没做成: {exception.Message}");
        }
    }

    // 压缩的比解开后的
    private static bool SameText(string first, string second)
    {
        using Stream a = SaveArchive.OpenRead(first), b = SaveArchive.OpenRead(second);
        byte[] left = new byte[1 << 16], right = new byte[1 << 16];
        while (true)
        {
            int read = a.Read(left, 0, left.Length);
            if (read <= 0) return b.Read(right, 0, 1) <= 0;
            int other = 0;
            while (other < read)
            {
                int got = b.Read(right, other, read - other);
                if (got <= 0) return false;
                other += got;
            }
            for (int i = 0; i < read; i++)
                if (left[i] != right[i]) return false;
        }
    }
}
