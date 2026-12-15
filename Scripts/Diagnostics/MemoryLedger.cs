#if !EC_SERVER
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.Diagnostics;

// 托管堆账(12-02 明清鼎革：一进剧本托管堆从 0.7 GB 涨到 3.3 GB，玩二十分钟到 4.1 GB)：
// 开着性能诊断时，进图两分钟后记一次、之后每十分钟一次，把模组各静态字段挂着的数据粗估大小(数组按元素、集合按条目、
// 模组自己的类按字段往下走，原版与 Unity 的对象只算一个引用不往下走)，列前三十名与上次相比涨了多少；
// 另列原版各管理器的对象数。估的是量级，用来找哪张表在无限涨，不是精确字节数。
// 走一遍要一两秒(几十万个对象)，诊断日志里每十分钟一次一两秒的长停顿就是它(12-15 日志)：现在到点了先看托管堆，
// 比上次走的时候涨了 GrowthBytes 以上才走(头一次照旧走，留个底)；走完把用时记进性能日志，长停顿对得上号
internal static class MemoryLedger
{
    private const float FirstDelaySeconds = 120f;
    private const float IntervalSeconds = 600f;
    private const long GrowthBytes = 512L * 1024 * 1024;
    private static long _lastHeap = -1L;
    private const int SampleLimit = 2048;     // 一个集合超过这么多条只走前这么多条，按平均推全体
    private const int MaxDepth = 8;
    private const int TopCount = 30;

    private static float _nextAt = -1f;
    private static readonly Dictionary<string, long> LastBytes = new();
    private static readonly Dictionary<string, int> LastVanilla = new();
    private static readonly Assembly ModAssembly = typeof(MemoryLedger).Assembly;

    public static void Tick()
    {
        if (!FrameProfiler.Enabled || World.world == null || !Config.game_loaded || SmoothLoader.isLoading())
        {
            if (!FrameProfiler.Enabled) _nextAt = -1f;
            return;
        }
        float now = Time.realtimeSinceStartup;
        if (_nextAt < 0f)
        {
            _nextAt = now + FirstDelaySeconds;
            return;
        }
        if (now < _nextAt) return;
        _nextAt = now + IntervalSeconds;
        long heap = GC.GetTotalMemory(false);
        if (_lastHeap >= 0L && heap - _lastHeap < GrowthBytes) return;
        _lastHeap = heap;
        try { Run(); }
        catch (Exception exception) { LogService.LogWarning($"[EmpireCraft][托管堆账] 出错: {exception.Message}"); }
    }

    private static void Run()
    {
        var watch = Stopwatch.StartNew();
        var walker = new Walker();
        var rows = new List<(string name, long bytes, int count)>();
        foreach (Type type in SafeTypes())
        {
            if (type.IsGenericTypeDefinition || type.ContainsGenericParameters) continue;
            FieldInfo[] fields;
            try { fields = type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
            catch { continue; }
            foreach (FieldInfo field in fields)
            {
                if (field.IsLiteral || field.FieldType.IsPrimitive || field.FieldType.IsEnum) continue;
                object value;
                try { value = field.GetValue(null); }
                catch { continue; }
                if (value == null || value is string) continue;
                long bytes;
                try { bytes = walker.Size(value, MaxDepth); }
                catch { continue; }
                if (bytes < 64 * 1024) continue;
                rows.Add((ShortName(type) + "." + field.Name, bytes, EntryCount(value)));
            }
        }
        rows.Sort((a, b) => b.bytes.CompareTo(a.bytes));
        long total = 0;
        foreach (var row in rows) total += row.bytes;
        var text = new StringBuilder();
        text.Append($"[EmpireCraft][托管堆账] 模组静态数据约 {Mb(total)}(估)，托管堆 {Mb(GC.GetTotalMemory(false))}，" +
                    $"走了 {walker.Nodes} 个对象、用时 {watch.ElapsedMilliseconds} ms；前 {TopCount} 名：");
        int shown = 0;
        var current = new Dictionary<string, long>();
        foreach (var row in rows)
        {
            current[row.name] = row.bytes;
            if (shown++ >= TopCount) continue;
            text.Append($"{row.name} {Mb(row.bytes)}({row.count} 条");
            if (LastBytes.TryGetValue(row.name, out long last)) text.Append($"，比上次 {(row.bytes >= last ? "+" : "-")}{Mb(Math.Abs(row.bytes - last))}");
            text.Append(")；");
        }
        // 涨得最多的(不在前三十名里也报)
        var grown = rows.Where(r => LastBytes.TryGetValue(r.name, out long l) && r.bytes - l > 8L * 1024 * 1024)
            .OrderByDescending(r => r.bytes - LastBytes[r.name]).Take(10).ToList();
        if (grown.Count > 0)
        {
            text.Append(" 涨最多：");
            foreach (var row in grown) text.Append($"{row.name} +{Mb(row.bytes - LastBytes[row.name])}；");
        }
        LastBytes.Clear();
        foreach (var pair in current) LastBytes[pair.Key] = pair.Value;
        LogService.LogInfo(text.ToString());
        PerformanceTraceFile.Record($"[EmpireCraft][托管堆账] 走了 {walker.Nodes} 个对象、用时 {watch.ElapsedMilliseconds} ms(这一帧会停顿)，托管堆 {Mb(GC.GetTotalMemory(false))}");

        var vanilla = new StringBuilder("[EmpireCraft][托管堆账] 原版对象数：");
        try
        {
            foreach (BaseSystemManager manager in World.world.list_all_sim_managers)
            {
                if (manager == null) continue;
                string name = manager.GetType().Name;
                int count = manager.Count;
                vanilla.Append($"{name} {count}");
                if (LastVanilla.TryGetValue(name, out int last) && last != count) vanilla.Append($"({(count >= last ? "+" : "")}{count - last})");
                vanilla.Append("；");
                LastVanilla[name] = count;
            }
        }
        catch (Exception exception) { vanilla.Append("出错 " + exception.Message); }
        LogService.LogInfo(vanilla.ToString());
    }

    private static IEnumerable<Type> SafeTypes()
    {
        try { return ModAssembly.GetTypes(); }
        catch (ReflectionTypeLoadException exception) { return exception.Types.Where(t => t != null); }
    }

    private static string ShortName(Type type) => type.DeclaringType != null ? ShortName(type.DeclaringType) + "+" + type.Name : type.Name;
    private static string Mb(long bytes) => bytes >= 1024L * 1024 ? $"{bytes / 1048576.0:0.0} MB" : $"{bytes / 1024.0:0} KB";

    private static int EntryCount(object value) => value switch
    {
        ICollection collection => collection.Count,
        _ => 1
    };

    private sealed class RefComparer : IEqualityComparer<object>
    {
        public static readonly RefComparer Instance = new();
        public new bool Equals(object a, object b) => ReferenceEquals(a, b);
        public int GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
    }

    private sealed class Walker
    {
        private const long NodeBudget = 6_000_000;
        private readonly HashSet<object> _seen = new(RefComparer.Instance);
        private static readonly Dictionary<Type, FieldInfo[]> FieldCache = new();
        public long Nodes;

        public long Size(object value, int depth)
        {
            if (value == null) return 0;
            Type type = value.GetType();
            if (type.IsValueType) return ValueSize(value, type, depth);
            if (value is string text) return _seen.Add(value) ? 20 + 2L * text.Length : 0;
            if (value is UnityEngine.Object) return 0;
            if (!_seen.Add(value)) return 0;
            Nodes++;
            if (Nodes > NodeBudget || depth <= 0) return 24;
            if (value is Array array) return ArraySize(array, depth);
            if (value is IDictionary dictionary) return DictionarySize(dictionary, depth);
            if (IsCollection(type) && value is IEnumerable sequence) return SequenceSize(sequence, value as ICollection, depth);
            if (type.Assembly != ModAssembly) return 24; // 原版、Unity、别的模组的对象只算引用
            return ObjectSize(value, type, depth);
        }

        private static bool IsCollection(Type type)
        {
            string ns = type.Namespace;
            return ns != null && (ns.StartsWith("System.Collections", StringComparison.Ordinal));
        }

        private long ArraySize(Array array, int depth)
        {
            Type element = array.GetType().GetElementType();
            long size = 32 + (long)array.Length * SlotSize(element);
            if (element == null || element.IsPrimitive || element.IsEnum || array.Rank != 1) return size;
            int n = array.Length, walk = Math.Min(n, SampleLimit);
            long inner = 0;
            for (int i = 0; i < walk; i++) inner += Size(array.GetValue(i), depth - 1);
            return size + (walk > 0 ? inner * n / walk : 0);
        }

        private long DictionarySize(IDictionary dictionary, int depth)
        {
            int n = dictionary.Count, walk = 0;
            long inner = 0;
            IDictionaryEnumerator e = dictionary.GetEnumerator();
            while (walk < SampleLimit && e.MoveNext())
            {
                inner += 24 + Size(e.Key, depth - 1) + Size(e.Value, depth - 1);
                walk++;
            }
            return 80 + (walk > 0 ? inner * n / walk : 0);
        }

        private long SequenceSize(IEnumerable sequence, ICollection collection, int depth)
        {
            int n = collection?.Count ?? -1, walk = 0;
            long inner = 0;
            foreach (object item in sequence)
            {
                if (walk >= SampleLimit) break;
                inner += 8 + Size(item, depth - 1);
                walk++;
            }
            if (n < 0) n = walk;
            return 48 + (walk > 0 ? inner * n / walk : 0);
        }

        private long ObjectSize(object value, Type type, int depth)
        {
            long size = 16;
            foreach (FieldInfo field in Fields(type))
            {
                Type ft = field.FieldType;
                size += SlotSize(ft);
                if (ft.IsPrimitive || ft.IsEnum) continue;
                object child;
                try { child = field.GetValue(value); }
                catch { continue; }
                size += Size(child, depth - 1);
            }
            return size;
        }

        private long ValueSize(object boxed, Type type, int depth)
        {
            if (type.IsPrimitive || type.IsEnum) return 0; // 已算在槽位里
            long size = 0;
            foreach (FieldInfo field in Fields(type))
            {
                Type ft = field.FieldType;
                if (ft.IsPrimitive || ft.IsEnum) continue;
                object child;
                try { child = field.GetValue(boxed); }
                catch { continue; }
                size += Size(child, depth - 1);
            }
            return size;
        }

        private static FieldInfo[] Fields(Type type)
        {
            if (FieldCache.TryGetValue(type, out FieldInfo[] fields)) return fields;
            var list = new List<FieldInfo>();
            for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
                list.AddRange(t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            return FieldCache[type] = list.ToArray();
        }

        private static long SlotSize(Type type)
        {
            if (type == null) return 8;
            if (!type.IsValueType) return 8;
            if (type.IsEnum) type = Enum.GetUnderlyingType(type);
            if (type == typeof(bool) || type == typeof(byte) || type == typeof(sbyte)) return 1;
            if (type == typeof(short) || type == typeof(ushort) || type == typeof(char)) return 2;
            if (type == typeof(int) || type == typeof(uint) || type == typeof(float)) return 4;
            if (type == typeof(long) || type == typeof(ulong) || type == typeof(double)) return 8;
            if (type == typeof(decimal)) return 16;
            long size = 0;
            foreach (FieldInfo field in Fields(type)) size += SlotSize(field.FieldType);
            return Math.Max(1, size);
        }
    }
}
#endif
