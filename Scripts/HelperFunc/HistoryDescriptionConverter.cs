using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.HelperFunc;

// 史册条目(HistoryDescription)的旧档兼容：2026-04(cf1380d6)以前的模组存档把一条记成一个字符串"纪年_内容"，
// 改成对象后读这种旧档整份模组数据都读不出来(用户 2026-12-19 进旧存档报错，各国被按文化重定政体)。
// 读到字符串就按第一个下划线拆回纪年与内容；对象照常读；写出不经这里
public sealed class HistoryDescriptionConverter : JsonConverter
{
    public override bool CanConvert(Type objectType) => objectType == typeof(HistoryDescription);

    public override bool CanWrite => false;

    public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
    {
        switch (reader.TokenType)
        {
            case JsonToken.Null:
                return null;
            case JsonToken.String:
                return FromLegacy((string)reader.Value);
            default:
                // 照常按字段读(Populate 不再经过这个转换器，不会绕回来)
                HistoryDescription description = existingValue as HistoryDescription ?? new HistoryDescription();
                serializer.Populate(reader, description);
                return description;
        }
    }

    // "元乐 1年_戈 祺 在 满洲 登基, 年号 元乐" → 纪年"元乐 1年"、内容"戈 祺 在 满洲 登基, 年号 元乐"；没有下划线的整段当内容
    public static HistoryDescription FromLegacy(string text)
    {
        text ??= "";
        int cut = text.IndexOf('_');
        return new HistoryDescription
        {
            time = cut >= 0 ? text.Substring(0, cut) : "",
            description = cut >= 0 ? text.Substring(cut + 1) : text,
            cities = new List<string>()
        };
    }

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) =>
        throw new NotSupportedException();
}
