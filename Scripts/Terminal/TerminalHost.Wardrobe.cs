using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 衣冠(用户 2026-11-12 "玩家可以去购买衣服，不同朝代和时期的服饰也要适配，以及官服"；2026-12-10 "帝国核心的人物立绘和衣橱系统"
// 换成 Tools/PixelFolk/normal 的 v2 人偶与服饰)。衣裳是一件一件的(Terminal/wardrobe.json，由 Tools/PixelFolk/normal/terminal_pack.py
// 照 terminal_map.json 写出)：每件写着是哪一样(衣袍、外衣、裙裤、鞋履、腰带、冠帽、项饰、手持、腰饰、胸针、发簪)、哪个文化的、
// 通行在哪几个时期、哪一类。只在终端这头：
//   · 别人穿什么不用管——手机按各人的文化、时期、身份自己配(见网页的 lookParts)；
//   · 君主自己可以买衣服换上：花的是君主的私财(同雇暗探)。价钱看是哪一类、哪一样；别的文化的贵一倍；已经过时的古装贵五成；
//     比本国眼下的时期还新的买不到；男女的衣裳不混穿；
//   · 买来的进衣柜，随时换，也可以换回本来的装束或让这一样空着。别的席位看这位君主，看到的就是他穿着的这一身；
//   · 发式另买；近代以后可以染发(每回现付)；穿着能染的便服可以换布料配色(每回现付)；
//   · 佩饰带加成(用户 2026-12-10 选"折算成游戏属性")：照实际戴着的件数求和、折成治理/外交/智谋/军事(wardrobe.json 的 stat_map)，
//     只在取数时加上(见 PersonView.Stat 与 WornStat)，摘下就没了，不往人物的底数里加。
// 衣柜跟着这一回扮演的君主，不存档。价钱是我定的，用户没逐条确认
public static partial class TerminalHost
{
    // 能买来换的衣裳那几样(发式、染发、布料配色另算)
    private static readonly string[] WearSlots = { "robe", "outer", "legs", "shoes", "belt", "hat", "neck", "hand", "charm", "brooch", "pin" };
    private static readonly Regex DyeHex = new("^#[0-9a-fA-F]{6}$");

    private sealed class Garment
    {
        public string Slot, Id, Name, Civ, Kind, Sex;
        public bool ChildFit;
        public int First, Last = 6;
        public Dictionary<string, int> Bonuses = new();
    }

    private sealed class WardrobeRules
    {
        public readonly Dictionary<string, Garment> Items = new();
        public readonly Dictionary<string, Garment> Hair = new();
        public readonly Dictionary<string, Garment> Faces = new();
        public readonly Dictionary<string, double> KindPrice = new();
        public readonly Dictionary<string, double> SlotPrice = new();
        public readonly List<string> Dyes = new();
        public readonly List<string> Fabrics = new();
        public readonly Dictionary<string, string> StatMap = new();
        public int HairPrice = 10, FabricPrice = 15, DyePrice = 24, DyeCustomPrice = 36, DyeFrom = 5;
    }

    private static WardrobeRules _wardrobe = new();
    private static DateTime _wardrobeStamp;

    // 衣冠的清单。文件换了才重读；没有这份文件就是空的(铺子不开)
    private static WardrobeRules Wardrobe()
    {
        try
        {
            string path = _pagePath == null ? null : Path.Combine(Path.GetDirectoryName(_pagePath) ?? "", "wardrobe.json");
            if (path == null || !File.Exists(path)) return _wardrobe;
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            if (stamp == _wardrobeStamp) return _wardrobe;
            _wardrobeStamp = stamp;
            var loaded = new WardrobeRules();
            JObject root = JObject.Parse(File.ReadAllText(path));
            if (root["items"] is JObject items)
            {
                foreach (KeyValuePair<string, JToken> pair in items)
                {
                    if (pair.Value is not JObject item) continue;
                    string slot = item["slot"]?.ToString();
                    if (!WearSlots.Contains(slot)) continue;
                    var garment = new Garment
                    {
                        Slot = slot, Id = pair.Key, Name = item["name"]?.ToString() ?? pair.Key, Civ = item["civ"]?.ToString() ?? "any",
                        Kind = item["kind"]?.ToString() ?? "casual", Sex = item["sex"]?.ToString() ?? "any",
                        First = item["first"]?.Value<int>() ?? 0, Last = item["last"]?.Value<int>() ?? 6,
                        ChildFit = item["fit"]?.ToString() == "child"
                    };
                    if (item["bonuses"] is JObject bonuses)
                        foreach (KeyValuePair<string, JToken> bonus in bonuses) garment.Bonuses[bonus.Key] = bonus.Value.Value<int>();
                    loaded.Items[slot + ":" + pair.Key] = garment;
                }
            }
            if (root["hair"] is JObject hair)
                foreach (KeyValuePair<string, JToken> pair in hair)
                    loaded.Hair[pair.Key] = new Garment
                    {
                        Slot = "hair", Id = pair.Key, Name = pair.Value["name"]?.ToString() ?? pair.Key,
                        Sex = pair.Value["sex"]?.ToString() ?? "any", ChildFit = pair.Value["fit"]?.ToString() == "child"
                    };
            if (root["faces"] is JObject faces)
                foreach (KeyValuePair<string, JToken> pair in faces)
                    loaded.Faces[pair.Key] = new Garment
                    {
                        Slot = "face", Id = pair.Key, Sex = pair.Value["sex"]?.ToString(),
                        ChildFit = pair.Value["fit"]?.ToString() == "child"
                    };
            if (root["price"] is JObject price)
            {
                if (price["kind"] is JObject kinds)
                    foreach (KeyValuePair<string, JToken> pair in kinds) loaded.KindPrice[pair.Key] = pair.Value.Value<double>();
                if (price["slot"] is JObject slots)
                    foreach (KeyValuePair<string, JToken> pair in slots) loaded.SlotPrice[pair.Key] = pair.Value.Value<double>();
                loaded.HairPrice = price["hair"]?.Value<int>() ?? loaded.HairPrice;
                loaded.FabricPrice = price["fabric"]?.Value<int>() ?? loaded.FabricPrice;
            }
            if (root["dye"] is JObject dye)
            {
                loaded.Dyes.AddRange((dye["palettes"] as JArray)?.Select(token => token.ToString()) ?? Enumerable.Empty<string>());
                loaded.DyePrice = dye["price"]?.Value<int>() ?? loaded.DyePrice;
                loaded.DyeCustomPrice = dye["custom_price"]?.Value<int>() ?? loaded.DyeCustomPrice;
                loaded.DyeFrom = dye["from_period"]?.Value<int>() ?? loaded.DyeFrom;
            }
            loaded.Fabrics.AddRange((root["fabric"] as JArray)?.Select(token => token.ToString()) ?? Enumerable.Empty<string>());
            if (root["stat_map"] is JObject map)
                foreach (KeyValuePair<string, JToken> pair in map) loaded.StatMap[pair.Key] = pair.Value.ToString();
            _wardrobe = loaded;
            _worn = null;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][终端] 衣冠的清单没读成: {exception.Message}");
        }
        return _wardrobe;
    }

    // 这一国算哪个文化的衣冠、眼下是哪个时期(同网页的 ptCiv/ptPeriod 一个算法)
    private static string WearCiv(Kingdom kingdom)
    {
        string line = RealmNamingSystem.LineOf(kingdom);
        string culture = CultureService.GetRealmCulture(kingdom);
        if (string.Equals(culture, "China", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(culture, "Huaxia", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(culture, "Shanhai", StringComparison.OrdinalIgnoreCase)) return "hx";
        return line switch
        {
            "Huaxia" or "Origins" or "" => "other",
            "Youmu" => "nomad",
            "Arabic" => "arab",
            "Japan" => "jp",
            _ => "west"
        };
    }

    private static int WearPeriod(Kingdom kingdom)
    {
        int tier = EmpireLawSystem.GetEraTier(kingdom);
        int period = tier <= 2 ? 0 : tier == 3 ? 1 : tier == 4 ? 2 : tier == 5 ? 3 : tier == 6 ? 4 : tier <= 8 ? 5 : 6;
        return kingdom?.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Modern ? Math.Max(5, period) : period;
    }

    // 这位君主买这一件要多少私财；买不了给 -1
    private static int WearPrice(Seat seat, Garment garment, WardrobeRules rules)
    {
        if (!FitsWardrobe(seat.Who, garment)) return -1;
        int period = WearPeriod(seat.Realm);
        if (garment.First > period) return -1;
        double price = (rules.KindPrice.TryGetValue(garment.Kind, out double kind) ? kind : 60d) *
                       (rules.SlotPrice.TryGetValue(garment.Slot, out double slot) ? slot : 1d);
        // 日本的衣冠借华夏的(v2 还没画日本的)，不算别的文化
        string civ = WearCiv(seat.Realm);
        if (garment.Civ != "any" && garment.Civ != civ && !(civ == "jp" && garment.Civ == "hx")) price *= 2d;
        if (garment.Last < period) price *= 1.5d;
        return Math.Max(5, (int)Math.Round(price));
    }

    private static bool ChildWardrobe(PersonView person) => person.Age >= 0 && !person.Adult;

    private static bool FitsWardrobe(PersonView person, Garment item) =>
        item.ChildFit == ChildWardrobe(person) && (item.Sex == "any" || item.Sex == (person.Male ? "m" : "f"));

    // 君主穿着的(给 Look 接在后头)：哪一样=哪一件，逗号隔开；"none" 是这一样空着，发式/染发/布料配色也在里头
    // 按人物编号认(君主改纯数据后多半没有实体；落成、并回换了编号席位会跟上，见 SeatPerson)
    private static string WearOf(long personId)
    {
        if (personId <= 0) return "";
        Seat seat = SeatByToken.Values.FirstOrDefault(found => found.Held && found.RulerId == personId);
        if (seat == null || seat.Wear.Count == 0) return "";
        return string.Join(",", seat.Wear.Select(pair => pair.Key + "=" + pair.Value));
    }

    // 佩饰的加成，按人物编号：游戏属性 → 加多少。戴着的变了就作废重算(见 WornChanged)
    private static Dictionary<long, Dictionary<string, int>> _worn;

    internal static void WornChanged() => _worn = null;

    // 取人物属性时加上的(见 PersonView.Stat)：没人扮演、没戴佩饰的都是 0
    internal static int WornStat(long personId, string stat)
    {
        Dictionary<long, Dictionary<string, int>> worn = _worn;
        if (worn == null)
        {
            worn = BuildWorn(out bool settled);
            if (settled) _worn = worn;
        }
        return worn.Count > 0 && worn.TryGetValue(personId, out Dictionary<string, int> bonus) && bonus.TryGetValue(stat, out int value) ? value : 0;
    }

    private static Dictionary<long, Dictionary<string, int>> BuildWorn(out bool settled)
    {
        settled = false;
        var worn = new Dictionary<long, Dictionary<string, int>>();
        try
        {
            WardrobeRules rules = _wardrobe;
            foreach (Seat seat in SeatByToken.Values.ToArray())
            {
                if (!seat.Held || seat.RulerId <= 0) continue;
                Dictionary<string, int> bonus = WornBonus(seat, rules);
                if (bonus.Count > 0) worn[seat.RulerId] = bonus;
            }
        }
        catch (Exception)
        {
            // 席位正被改：下回再算
            return new Dictionary<long, Dictionary<string, int>>();
        }
        settled = true;
        return worn;
    }

    private static Dictionary<string, int> WornBonus(Seat seat, WardrobeRules rules)
    {
        var bonus = new Dictionary<string, int>();
        PersonView wearer = seat.Who;
        foreach (KeyValuePair<string, string> pair in seat.Wear.ToArray())
        {
            if (!rules.Items.TryGetValue(pair.Key + ":" + pair.Value, out Garment garment) || !FitsWardrobe(wearer, garment)) continue;
            foreach (KeyValuePair<string, int> item in garment.Bonuses)
            {
                if (!rules.StatMap.TryGetValue(item.Key, out string stat)) continue;
                bonus.TryGetValue(stat, out int had);
                bonus[stat] = had + item.Value;
            }
        }
        return bonus;
    }

    // 给手机的：私财、衣柜、穿着、铺子里各件的价钱(买得了的才有)、染发与配色、佩饰加成
    private static JObject ShopJson(Seat seat)
    {
        WardrobeRules rules = Wardrobe();
        PersonView wearer = seat.Who;
        bool child = ChildWardrobe(wearer);
        bool FitsKey(string key)
        {
            if (key.StartsWith("face:", StringComparison.Ordinal))
                return rules.Faces.TryGetValue(key.Substring(5), out Garment face) && FitsWardrobe(wearer, face);
            if (key.StartsWith("hair:", StringComparison.Ordinal))
                return rules.Hair.TryGetValue(key.Substring(5), out Garment hair) && FitsWardrobe(wearer, hair);
            if (child && !key.StartsWith("robe:", StringComparison.Ordinal) && !key.StartsWith("pin:", StringComparison.Ordinal))
                return false;
            return !rules.Items.TryGetValue(key, out Garment item) || FitsWardrobe(wearer, item);
        }
        var price = new JObject();
        foreach (KeyValuePair<string, Garment> pair in rules.Items)
        {
            int cost = WearPrice(seat, pair.Value, rules);
            if (cost >= 0) price[pair.Key] = cost;
        }
        foreach (Garment hair in rules.Hair.Values)
            if (FitsWardrobe(wearer, hair)) price["hair:" + hair.Id] = rules.HairPrice;
        var wear = new JObject();
        foreach (KeyValuePair<string, string> pair in seat.Wear)
            if (FitsKey(pair.Key + ":" + pair.Value)) wear[pair.Key] = pair.Value;
        var bonus = new JObject();
        foreach (KeyValuePair<string, int> pair in WornBonus(seat, rules)) bonus[pair.Key] = pair.Value;
        return new JObject
        {
            ["money"] = wearer.Money, ["own"] = new JArray(seat.Wardrobe.Where(FitsKey).ToArray()), ["wear"] = wear, ["price"] = price, ["bonus"] = bonus,
            ["dye"] = new JObject
            {
                ["open"] = !child && WearPeriod(seat.Realm) >= rules.DyeFrom, ["price"] = rules.DyePrice, ["custom"] = rules.DyeCustomPrice,
                ["palettes"] = new JArray(rules.Dyes.ToArray())
            },
            ["fabric"] = new JObject { ["price"] = rules.FabricPrice }
        };
    }

    private static bool Pay(Seat seat, int cost)
    {
        // 私财按人记(没有实体的君主是族谱里的钱包，见 PersonView.Money)
        if (seat.Who.Money < cost)
        {
            Notify(seat, LM.Get("terminal_wear_poor"));
            return false;
        }
        seat.Who.AddMoney(-cost);
        return true;
    }

    // 手机上当场办的：买一件(wear_buy)、换上/换回/空着(wear_put)、染发(wear_dye)、布料配色(wear_fabric)。
    // target 是 "哪一样:名字"：名字空着是换回本来的，"none" 是这一样空着。是这几样返回 true
    private static bool WearDecree(Seat seat, string id, string target)
    {
        if (id != "wear_buy" && id != "wear_put" && id != "wear_dye" && id != "wear_fabric") return false;
        seat.Acks++;
        seat.NextState = seat.NextDecrees = 0f;
        string[] parts = (target ?? "").Split(new[] { ':' }, 2);
        if (parts.Length != 2) return true;
        string slot = parts[0], name = parts[1];
        WardrobeRules rules = Wardrobe();
        bool garment = WearSlots.Contains(slot);
        PersonView wearer = seat.Who;
        // 容貌随人物选择，不计入衣柜商品，也不扣私财。
        if (slot == "face")
        {
            if (id != "wear_put") return true;
            if (name.Length == 0) seat.Wear.Remove(slot);
            else if (rules.Faces.TryGetValue(name, out Garment face) && FitsWardrobe(wearer, face))
                seat.Wear[slot] = name;
            return true;
        }
        if (ChildWardrobe(wearer) && slot != "robe" && slot != "pin" && slot != "hair") return true;
        if (slot == "hair" && name.Length != 0 &&
            (!rules.Hair.TryGetValue(name, out Garment hair) || !FitsWardrobe(wearer, hair))) return true;
        if (id == "wear_dye")
        {
            if (slot != "dye" || WearPeriod(seat.Realm) < rules.DyeFrom) return true;
            bool custom = DyeHex.IsMatch(name);
            if (!custom && !rules.Dyes.Contains(name) || seat.Wear.TryGetValue("dye", out string had) && had == name) return true;
            if (Pay(seat, custom ? rules.DyeCustomPrice : rules.DyePrice)) seat.Wear["dye"] = name.ToLowerInvariant();
            return true;
        }
        if (id == "wear_fabric")
        {
            if (slot != "fabric" || !rules.Fabrics.Contains(name)) return true;
            string current = seat.Wear.TryGetValue("fabric", out string was) ? was : "original";
            if (current == name) return true;
            if (!Pay(seat, rules.FabricPrice)) return true;
            if (name == "original") seat.Wear.Remove("fabric");
            else seat.Wear["fabric"] = name;
            return true;
        }
        if (!garment && slot != "hair") return true;
        if (id == "wear_put")
        {
            if (name.Length == 0) seat.Wear.Remove(slot);
            else if (name == "none" && garment && slot != "robe") seat.Wear[slot] = "none";
            else if (seat.Wardrobe.Contains(target) && (!garment ||
                     rules.Items.TryGetValue(target, out Garment owned) && FitsWardrobe(wearer, owned))) seat.Wear[slot] = name;
            WornChanged();
            return true;
        }
        if (seat.Wardrobe.Contains(target)) return true;
        int cost;
        if (slot == "hair")
        {
            cost = rules.HairPrice;
        }
        else
        {
            if (!rules.Items.TryGetValue(target, out Garment item)) return true;
            cost = WearPrice(seat, item, rules);
            if (cost < 0) return true;
        }
        if (!Pay(seat, cost)) return true;
        seat.Wardrobe.Add(target);
        // 买了就穿上
        seat.Wear[slot] = name;
        WornChanged();
        return true;
    }
}
