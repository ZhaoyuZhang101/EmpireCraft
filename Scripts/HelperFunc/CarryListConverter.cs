using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace EmpireCraft.Scripts.HelperFunc;

// 一长串同类条目(一族的人、一个人的生平)里，挨着的几条常有几栏一样(同族、同姓、同一个国家、同一天)：
// 这几栏同上一条一样就不写，读时先照上一条填好、写了的再盖上去。其余字段照各自的 ShouldSerialize 写。
// 只在 SaveArchive.Compact 开着时这样写；关着(独立核心、导出给核心)照老样子写。读的时候两样都认
public abstract class CarryListConverter<T> : JsonConverter where T : class, new()
{
    // 同上一条一样就不写的栏
    protected abstract string[] Carried { get; }

    // 这一栏归子类管：返回 true 就不照常写(要写的子类自己写了)
    protected virtual bool Handles(JsonWriter writer, string property, T item) => false;

    // 读之前先填的初值、读完之后补的
    protected virtual void Prepare(T item)
    {
    }

    protected virtual void Finish(T item)
    {
    }

    private JsonObjectContract _contract;
    private HashSet<string> _carried;
    private JsonProperty[] _carriedProperties;

    // 几个工作线程会同时写：备齐了最后才放 _contract
    private JsonObjectContract Contract(JsonSerializer serializer)
    {
        if (_contract != null) return _contract;
        var contract = (JsonObjectContract)serializer.ContractResolver.ResolveContract(typeof(T));
        _carriedProperties = Carried.Select(name => contract.Properties.GetProperty(name, StringComparison.Ordinal) ??
                                                    throw new JsonSerializationException(typeof(T).Name + " 没有 " + name)).ToArray();
        _carried = new HashSet<string>(Carried);
        global::System.Threading.Thread.MemoryBarrier();
        return _contract = contract;
    }

    protected void WriteItems(JsonWriter writer, IEnumerable<T> items, JsonSerializer serializer)
    {
        JsonObjectContract contract = Contract(serializer);
        T before = null;
        writer.WriteStartArray();
        foreach (T item in items)
        {
            if (item == null)
            {
                writer.WriteNull();
                continue;
            }
            writer.WriteStartObject();
            foreach (JsonProperty property in contract.Properties)
            {
                if (property.Ignored || !property.Readable) continue;
                if (_carried.Contains(property.PropertyName))
                {
                    // 头一条写全。"不写"的意思是同上一条一样，所以是初始值也得写
                    object value = property.ValueProvider.GetValue(item);
                    if (before != null && Equals(value, property.ValueProvider.GetValue(before))) continue;
                    writer.WritePropertyName(property.PropertyName);
                    writer.WriteValue(value);
                    continue;
                }
                if (Handles(writer, property.PropertyName, item)) continue;
                if (property.ShouldSerialize != null && !property.ShouldSerialize(item)) continue;
                writer.WritePropertyName(property.PropertyName);
                object content = property.ValueProvider.GetValue(item);
                if (content == null) writer.WriteNull();
                else if (content is string or long or int or double or float or bool) writer.WriteValue(content);
                else serializer.Serialize(writer, content);
            }
            writer.WriteEndObject();
            before = item;
        }
        writer.WriteEndArray();
    }

    // 读完停在 ]
    protected List<T> ReadItems(JsonReader reader, JsonSerializer serializer)
    {
        Contract(serializer);
        var items = new List<T>();
        T before = null;
        while (reader.Read() && reader.TokenType != JsonToken.EndArray)
        {
            if (reader.TokenType != JsonToken.StartObject)
            {
                if (reader.TokenType != JsonToken.Null) reader.Skip();
                items.Add(null);
                continue;
            }
            var item = new T();
            if (before != null)
                foreach (JsonProperty property in _carriedProperties) property.ValueProvider.SetValue(item, property.ValueProvider.GetValue(before));
            Prepare(item);
            serializer.Populate(reader, item);
            Finish(item);
            items.Add(item);
            before = item;
        }
        return items;
    }
}

// 生平：国、日子常同上一条一样。瘦身的写法外面包一层 {"carry":[...]}，同老写法(直接是列表，省掉的栏是初始值)分得开
public sealed class PersonalHistoryListConverter : CarryListConverter<PersonalHistoryRecord>
{
    protected override string[] Carried => new[] { "timestamp", "date", "kingdom_name", "empire_id" };

    public override bool CanConvert(Type objectType) => objectType == typeof(List<PersonalHistoryRecord>);

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        if (value is not List<PersonalHistoryRecord> records)
        {
            writer.WriteNull();
            return;
        }
        // 只有一条的没有上一条可省
        if (!SaveArchive.Compact || records.Count < 2)
        {
            serializer.Serialize(writer, records);
            return;
        }
        writer.WriteStartObject();
        writer.WritePropertyName("carry");
        WriteItems(writer, records, serializer);
        writer.WriteEndObject();
    }

    public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null) return null;
        if (reader.TokenType != JsonToken.StartObject) return serializer.Deserialize<List<PersonalHistoryRecord>>(reader);
        var records = new List<PersonalHistoryRecord>();
        while (reader.Read() && reader.TokenType != JsonToken.EndObject)
        {
            reader.Read();
            if (reader.TokenType == JsonToken.StartArray) records = ReadItems(reader, serializer);
            else reader.Skip();
        }
        return records;
    }
}

// 一族的人：瘦身的写法是列表(老写法是"身份编号 → 人"的字典，编号在人身上又写一遍)。
//   · 宗族编号、种族、文化、姓、所在城同上一位一样的不写；
//   · 子女不写：读档时本来就清空、按各人的父母重算(见 SpecificClanManager.RebuildCache)；
//   · 名能由全名去掉姓得出的不写；已故、男、没有单位编号的不写
public sealed class ClanPeopleConverter : CarryListConverter<PersonalClanIdentity>
{
    protected override string[] Carried => new[] { "specific_clan_id", "species", "culture", "surname", "virtual_city_id" };

    public override bool CanConvert(Type objectType) => objectType == typeof(Dictionary<long, PersonalClanIdentity>);

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        if (value is not Dictionary<long, PersonalClanIdentity> people)
        {
            writer.WriteNull();
            return;
        }
        // 编号对不上的(不该有)照老样子写，不丢
        if (!SaveArchive.Compact || people.Any(entry => entry.Value == null || entry.Value.id != entry.Key)) serializer.Serialize(writer, people);
        else WriteItems(writer, people.Values, serializer);
    }

    public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null) return null;
        if (reader.TokenType != JsonToken.StartArray) return serializer.Deserialize<Dictionary<long, PersonalClanIdentity>>(reader);
        List<PersonalClanIdentity> items = ReadItems(reader, serializer);
        var people = new Dictionary<long, PersonalClanIdentity>(items.Count);
        foreach (PersonalClanIdentity person in items)
            if (person != null) people[person.id] = person;
        return people;
    }

    protected override bool Handles(JsonWriter writer, string property, PersonalClanIdentity person)
    {
        switch (property)
        {
            case "children":
                return true;
            case "sex":
                return person.sex == ActorSex.Male;
            case "is_alive":
                return !person.is_alive;
            case "actor_id":
                return person.actor_id == -1L;
            case "deathday":
                return person.deathday == "";
            case "given_name":
                if (person.given_name != GivenOf(person))
                {
                    writer.WritePropertyName(property);
                    writer.WriteValue(person.given_name);
                }
                return true;
            default:
                return false;
        }
    }

    protected override void Prepare(PersonalClanIdentity person)
    {
        person.sex = ActorSex.Male;
        person.actor_id = -1L;
        person.deathday = "";
        person.given_name = NotWritten;
    }

    protected override void Finish(PersonalClanIdentity person)
    {
        if (ReferenceEquals(person.given_name, NotWritten)) person.given_name = GivenOf(person);
    }

    private static readonly string NotWritten = new('?', 1);
    private static readonly char[] Separators = { ' ', '\u200a' };

    // 全名去掉打头或收尾的姓
    private static string GivenOf(PersonalClanIdentity person)
    {
        string name = person.name ?? "", surname = person.surname ?? "";
        if (surname.Length == 0) return name;
        if (name.StartsWith(surname, StringComparison.Ordinal)) return name.Substring(surname.Length).TrimStart(Separators);
        return name.EndsWith(surname, StringComparison.Ordinal) ? name.Substring(0, name.Length - surname.Length).TrimEnd(Separators) : "";
    }
}
