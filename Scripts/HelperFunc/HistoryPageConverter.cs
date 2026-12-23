using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Layer;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.HelperFunc;

// 一朝史书的条目怎么存。每条都带着当时全国的城名单，以前条条写全：两三百城的国家，一局写几万遍，
// 存档大半是城名(玩家 2026-12-23 存一次 2G、一自动存档就卡死)。现在：
//   · 本朝头一条写全(cities)；往后同上一条一样的不写，差几座的只写增减(cities_in、cities_out)，差得多的仍写全；
//   · 空名单照写，不算"上一条"。
// 读时补回每条的全名单，名单一样的共用一份、城名共用一个字符串(旧档条条写全的，读进来也这样并掉)。
// 名单的先后不保留：用它的地方只看有哪些城、有几座(见 NationAnnals)
public sealed class HistoryPageConverter : JsonConverter
{
    public override bool CanConvert(Type objectType) => objectType == typeof(List<HistoryDescription>);

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        if (value is not List<HistoryDescription> page)
        {
            writer.WriteNull();
            return;
        }
        List<string> before = null;
        writer.WriteStartArray();
        foreach (HistoryDescription item in page)
        {
            if (item == null)
            {
                writer.WriteNull();
                continue;
            }
            writer.WriteStartObject();
            writer.WritePropertyName("time");
            writer.WriteValue(item.time);
            if (item.cities == null || item.cities.Count == 0) WriteNames(writer, "cities", new List<string>());
            else
            {
                if (before == null) WriteNames(writer, "cities", item.cities);
                else if (!Same(before, item.cities))
                {
                    List<string> gained = Minus(item.cities, before), lost = Minus(before, item.cities);
                    if (gained.Count + lost.Count >= item.cities.Count) WriteNames(writer, "cities", item.cities);
                    else
                    {
                        if (gained.Count > 0) WriteNames(writer, "cities_in", gained);
                        if (lost.Count > 0) WriteNames(writer, "cities_out", lost);
                    }
                }
                before = item.cities;
            }
            writer.WritePropertyName("description");
            writer.WriteValue(item.description);
            writer.WritePropertyName("timestamp");
            writer.WriteValue(item.timestamp);
            writer.WritePropertyName("actor_id");
            writer.WriteValue(item.actor_id);
            writer.WritePropertyName("kingdom_id");
            writer.WriteValue(item.kingdom_id);
            if (item.ShouldSerializekind())
            {
                writer.WritePropertyName("kind");
                writer.WriteValue(item.kind);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null) return null;
        if (reader.TokenType != JsonToken.StartArray) throw new JsonSerializationException("史书条目不是列表: " + reader.Path);
        var page = new List<HistoryDescription>();
        List<string> before = null;
        while (reader.Read() && reader.TokenType != JsonToken.EndArray)
        {
            // 每条仍经 HistoryDescriptionConverter(更早的旧档一条是一个字符串)
            HistoryDescription item = serializer.Deserialize<HistoryDescription>(reader);
            page.Add(item);
            if (item != null) Restore(item, ref before);
        }
        return page;
    }

    private static void Restore(HistoryDescription item, ref List<string> before)
    {
        List<string> gained = item.cities_in, lost = item.cities_out;
        item.cities_in = item.cities_out = null;
        if (item.cities == null)
        {
            if (before == null)
            {
                item.cities = new List<string>();
                return;
            }
            if (gained == null && lost == null)
            {
                item.cities = before;
                return;
            }
            item.cities = lost == null ? new List<string>(before) : Minus(before, lost);
            if (gained != null) item.cities.AddRange(gained);
        }
        if (item.cities.Count == 0) return;
        if (before != null && Same(before, item.cities)) item.cities = before;
        else
        {
            for (int i = 0; i < item.cities.Count; i++)
                if (item.cities[i] != null) item.cities[i] = string.Intern(item.cities[i]);
            before = item.cities;
        }
    }

    // 城名和数目都一样(可能有同名的城)，先后不论
    public static bool Same(List<string> first, List<string> second)
    {
        if (ReferenceEquals(first, second)) return true;
        if (first == null || second == null || first.Count != second.Count) return false;
        bool ordered = true;
        for (int i = 0; i < first.Count && ordered; i++) ordered = first[i] == second[i];
        return ordered || Minus(first, second).Count == 0;
    }

    // from 里去掉 taken 里的，同名的一个抵一个
    private static List<string> Minus(List<string> from, List<string> taken)
    {
        var left = new Dictionary<string, int>(taken.Count, StringComparer.Ordinal);
        foreach (string name in taken)
        {
            left.TryGetValue(name ?? "", out int count);
            left[name ?? ""] = count + 1;
        }
        var result = new List<string>();
        foreach (string name in from)
        {
            if (left.TryGetValue(name ?? "", out int count) && count > 0) left[name ?? ""] = count - 1;
            else result.Add(name);
        }
        return result;
    }

    private static void WriteNames(JsonWriter writer, string property, List<string> names)
    {
        writer.WritePropertyName(property);
        writer.WriteStartArray();
        foreach (string name in names) writer.WriteValue(name);
        writer.WriteEndArray();
    }
}
