using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 开盘模式看天下：隔几秒把各国国力、战事、城池归属看一遍，比着上一遍记战功、出战报。朝廷派流官的省并进帝国之主里算
public static partial class TerminalHost
{
    public sealed class OpenInfo
    {
        public Kingdom Realm;
        public long Id;
        public double Power, Army;
        public int Cities, Rank;
        // 有君主、能领的
        public bool Listed;
        public string Name = "";
        internal string Flag, Color;
    }

    // 一条战报：手机上按 k 出字，电脑横幅照 A、B 两国画
    public sealed class OpenEvent
    {
        public int Id, Count;
        public string Kind, NameA = "", NameB = "", PlayerA, PlayerB;
        public Kingdom A, B;
        internal string Json;
    }

    private sealed class OpenWar
    {
        public long Attacker, Defender;
        public int AttackerGot, DefenderGot, Score;
    }

    // 发给手机的那一份(网络线程只读)
    private sealed class OpenShot
    {
        public int Stamp;
        public (long id, string json, int stamp)[] Rows;
        public (int id, string json)[] News;
    }

    // 国力从大到小
    public static readonly List<OpenInfo> OpenInfos = new();
    private static readonly Dictionary<long, OpenInfo> OpenInfoOf = new();
    public static readonly List<OpenEvent> OpenEvents = new();
    private static readonly Dictionary<long, OpenWar> OpenFights = new();
    private static readonly Dictionary<long, long> OpenCityOwner = new(), OpenLastLoss = new();
    private static HashSet<(long, long)> _openFoes = new();
    private static readonly Dictionary<long, (string json, int stamp)> OpenRows = new();
    private static volatile OpenShot _openShot;
    private static float _openNext;
    private static int _openStamp;
    private static bool _openPrimed;

    private static void ResetOpenWorld()
    {
        OpenInfos.Clear();
        OpenInfoOf.Clear();
        OpenEvents.Clear();
        OpenFights.Clear();
        OpenCityOwner.Clear();
        OpenLastLoss.Clear();
        _openFoes.Clear();
        OpenRows.Clear();
        _openShot = null;
        _openPrimed = false;
        _openNext = 0f;
    }

    // 流官的省算朝廷的
    private static Kingdom OpenHead(Kingdom kingdom) =>
        kingdom?.data != null && Role(kingdom) == "official" ? kingdom.GetEmpire()?.CoreKingdom ?? kingdom : kingdom;

    private static (long, long) OpenPair(long a, long b) => a < b ? (a, b) : (b, a);

    private static void RunOpenWorld(float now)
    {
        if (now >= _openNext)
        {
            _openNext = now + OpenModeRules.Config.world_seconds;
            var heads = new Dictionary<long, Kingdom>();
            Survey(heads);
            var foes = new Dictionary<long, HashSet<long>>();
            SeeWars(heads, foes);
            SeeCities(heads);
            SeeFallen(heads);
            _openPrimed = true;
            Publish(foes);
        }
        SeeRelations(now);
    }

    private static void Survey(Dictionary<long, Kingdom> heads)
    {
        var found = new Dictionary<long, OpenInfo>();
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom.isNeutral() || kingdom.cities.Count == 0) continue;
            Kingdom head = OpenHead(kingdom);
            if (head?.data == null || head.isRekt()) head = kingdom;
            heads[kingdom.id] = head;
            if (!found.TryGetValue(head.id, out OpenInfo info))
                found[head.id] = info = new OpenInfo { Realm = head, Id = head.id, Name = OpenName(head), Listed = OpenEligible(head), Flag = FlagTag(head),
                    Color = Hex(RealmMiniMap.KingdomColor(head)) };
            info.Power += kingdom.GetNationalPower();
            info.Army += CorpsSystem.Strength(kingdom);
            info.Cities += kingdom.cities.Count;
        }
        OpenBefore.Clear();
        foreach (OpenInfo info in OpenInfos) OpenBefore[info.Id] = info;
        OpenInfos.Clear();
        OpenInfoOf.Clear();
        OpenInfos.AddRange(found.Values.OrderByDescending(info => info.Power));
        foreach (OpenInfo info in OpenInfos)
        {
            OpenInfoOf[info.Id] = info;
            info.Rank = OpenModeRules.RankOf(OpenInfos.Select(other => other.Power), info.Power);
        }
    }

    private static readonly Dictionary<long, OpenInfo> OpenBefore = new();

    private static bool Held(long id) => OpenHolders.ContainsKey(id);

    private static long HeadId(Dictionary<long, Kingdom> heads, Kingdom kingdom) =>
        kingdom?.data == null ? -1L : heads.TryGetValue(kingdom.id, out Kingdom head) ? head.id : kingdom.id;

    // 有人领着的国卷进去的，或两边都不小的，才上战报
    private static bool Newsworthy(long a, long b)
    {
        if (Held(a) || Held(b)) return true;
        int least = OpenModeRules.Config.news_cities;
        return OpenInfoOf.TryGetValue(a, out OpenInfo one) && OpenInfoOf.TryGetValue(b, out OpenInfo two) && one.Cities >= least && two.Cities >= least;
    }

    private static void SeeWars(Dictionary<long, Kingdom> heads, Dictionary<long, HashSet<long>> foes)
    {
        var pairs = new HashSet<(long, long)>();
        var seen = new HashSet<long>();
        foreach (War war in World.world.wars.list.ToList())
        {
            if (war?.data == null || war.hasEnded()) continue;
            seen.Add(war.data.id);
            foreach (Kingdom attacker in war.getAttackers())
            foreach (Kingdom defender in war.getDefenders())
            {
                long a = HeadId(heads, attacker), b = HeadId(heads, defender);
                if (a < 0 || b < 0 || a == b || !pairs.Add(OpenPair(a, b))) continue;
                foreach ((long one, long two) in new[] { (a, b), (b, a) })
                {
                    if (!foes.TryGetValue(one, out HashSet<long> set)) foes[one] = set = new HashSet<long>();
                    set.Add(two);
                }
            }
            OpenWar record = SeeWar(war, heads);
            // 势头：两边打下、占着的本钱各占对方全国几成
            if (record != null && (Held(record.Attacker) || Held(record.Defender))) record.Score = WarScore(war, record);
        }
        foreach (long gone in OpenFights.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            OpenWar record = OpenFights[gone];
            OpenFights.Remove(gone);
            if (OpenInfoOf.ContainsKey(record.Attacker) && OpenInfoOf.ContainsKey(record.Defender) && Newsworthy(record.Attacker, record.Defender))
                OpenNews("peace", LiveRealm(record.Attacker), LiveRealm(record.Defender));
        }
        // 上一遍还在打的也留着：城陷与停战常在同一刻
        pairs.UnionWith(_openFoesNow);
        _openFoes = pairs;
        _openFoesNow = new HashSet<(long, long)>(foes.SelectMany(entry => entry.Value.Select(other => OpenPair(entry.Key, other))));
    }

    private static HashSet<(long, long)> _openFoesNow = new();

    // 头一回见到的仗记下来，出一条战报
    private static OpenWar SeeWar(War war, Dictionary<long, Kingdom> heads = null)
    {
        if (OpenFights.TryGetValue(war.data.id, out OpenWar record)) return record;
        Kingdom attacker = OpenHead(war.main_attacker), defender = OpenHead(war.main_defender);
        if (attacker?.data == null || defender?.data == null || attacker == defender) return null;
        OpenFights[war.data.id] = record = new OpenWar { Attacker = attacker.id, Defender = defender.id };
        if (_openPrimed && Newsworthy(attacker.id, defender.id)) OpenNews("war", attacker, defender);
        return record;
    }

    private static int WarScore(War war, OpenWar record)
    {
        float Share(int got, long foe) => OpenInfoOf.TryGetValue(foe, out OpenInfo info) ? got / (float)Math.Max(1, info.Cities + got) : 0f;
        float score = Share(record.AttackerGot, record.Defender) - Share(record.DefenderGot, record.Attacker);
        if (PeaceTable.Usable(war))
        {
            float mine = PeaceTermRules.LeverageOf(war, true).Cities / (float)Math.Max(1, PeaceTermRules.RealmValue(war.main_defender));
            float theirs = PeaceTermRules.LeverageOf(war, false).Cities / (float)Math.Max(1, PeaceTermRules.RealmValue(war.main_attacker));
            score = Mathf.Abs(mine - theirs) > Mathf.Abs(score) ? mine - theirs : score;
        }
        return Mathf.RoundToInt(Mathf.Clamp(score, -1f, 1f) * 100f);
    }

    // 城易主：两国正打着(或刚停)的才算打下来的
    private static void SeeCities(Dictionary<long, Kingdom> heads)
    {
        var moved = new Dictionary<(long to, long from), List<City>>();
        var live = new HashSet<long>();
        foreach (City city in World.world.cities)
        {
            if (city?.data == null || city.isRekt() || city.kingdom?.data == null) continue;
            long id = city.getID(), owner = HeadId(heads, city.kingdom);
            live.Add(id);
            bool known = OpenCityOwner.TryGetValue(id, out long before);
            OpenCityOwner[id] = owner;
            if (!known || before == owner) continue;
            OpenLastLoss[before] = owner;
            if (!_openFoes.Contains(OpenPair(before, owner))) continue;
            if (!moved.TryGetValue((owner, before), out List<City> cities)) moved[(owner, before)] = cities = new List<City>();
            cities.Add(city);
        }
        if (OpenCityOwner.Count > live.Count)
            foreach (long gone in OpenCityOwner.Keys.Where(id => !live.Contains(id)).ToList()) OpenCityOwner.Remove(gone);
        foreach (KeyValuePair<(long to, long from), List<City>> pair in moved)
        {
            (long to, long from) = pair.Key;
            int count = pair.Value.Count;
            if (OpenHolders.TryGetValue(to, out Seat seat)) seat.Open.Taken += count;
            foreach (OpenWar war in OpenFights.Values)
                if (war.Attacker == to && war.Defender == from) war.AttackerGot += count;
                else if (war.Attacker == from && war.Defender == to) war.DefenderGot += count;
            if (Held(to) || Held(from)) OpenNews("city", LiveRealm(to), World.world.kingdoms.get(from), count, count == 1 ? pair.Value[0].GetCityName() : null, from);
        }
    }

    private static void SeeFallen(Dictionary<long, Kingdom> heads)
    {
        foreach (OpenInfo gone in OpenBefore.Values)
        {
            if (LiveRealm(gone.Id) is { } still && still.cities.Count > 0) continue;
            Kingdom killer = OpenLastLoss.TryGetValue(gone.Id, out long id) && _openFoes.Contains(OpenPair(id, gone.Id)) ? LiveRealm(id) : null;
            OpenLastLoss.Remove(gone.Id);
            if (killer != null && OpenHolders.TryGetValue(killer.id, out Seat winner)) winner.Open.Felled++;
            if (Held(gone.Id) || killer != null && Held(killer.id) || gone.Cities >= OpenModeRules.Config.news_cities) OpenNews("fell", killer, gone.Realm, 0, null, gone.Id);
        }
    }

    // ───────── 战报 ─────────
    // a 做的事，b 是对方；对方已经亡了的给它的编号，好取上一遍记下的名字与旗
    private static void OpenNews(string kind, Kingdom a, Kingdom b, int count = 0, string city = null, long lost = -1L)
    {
        JObject Side(Kingdom realm, long id, out string name, out string player)
        {
            if (realm?.data != null) id = realm.id;
            name = "";
            player = id >= 0 && OpenHolders.TryGetValue(id, out Seat seat) ? SeatLabel(seat) : null;
            if (id < 0) return null;
            OpenInfo info = OpenInfoOf.TryGetValue(id, out OpenInfo now) ? now : OpenBefore.TryGetValue(id, out OpenInfo before) ? before : null;
            name = info?.Name ?? (realm?.data != null ? OpenName(realm) : "");
            var side = new JObject { ["id"] = id.ToString(), ["n"] = name, ["f"] = info?.Flag ?? FlagTag(realm), ["c"] = info?.Color };
            if (player != null) side["p"] = player;
            return side;
        }
        var made = new OpenEvent { Id = ++_openId, Kind = kind, Count = count, A = a, B = b };
        var json = new JObject { ["id"] = made.Id, ["k"] = kind, ["y"] = Date.getCurrentYear(), ["m"] = Date.getCurrentMonth(),
            ["a"] = Side(a, -1L, out made.NameA, out made.PlayerA), ["b"] = Side(b, lost, out made.NameB, out made.PlayerB) };
        if (count > 0) json["n"] = count;
        if (!string.IsNullOrEmpty(city)) json["t"] = city;
        made.Json = json.ToString(Newtonsoft.Json.Formatting.None);
        OpenEvents.Add(made);
        if (OpenEvents.Count > OpenModeRules.Config.news) OpenEvents.RemoveAt(0);
        _openNext = Math.Min(_openNext, Time.realtimeSinceStartup + 1f);
    }

    // ───────── 发给手机 ─────────
    private static IEnumerable<Kingdom> OpenAllies(Kingdom realm)
    {
        foreach ((long first, long second) in RulerPacts)
        {
            if (first != realm.id && second != realm.id) continue;
            Kingdom other = LiveRealm(first == realm.id ? second : first);
            if (other != null) yield return other;
        }
        if (!realm.hasAlliance()) yield break;
        foreach (Kingdom other in realm.getAlliance().kingdoms_list)
            if (other?.data != null && other != realm && !other.isRekt() && !Allied(realm, other)) yield return other;
    }

    // 兵数、国力取两位有效数字，免得每回都算变了、各部手机都来取
    private static long Coarse(double value)
    {
        if (value < 100d) return (long)Math.Round(value);
        double unit = Math.Pow(10d, Math.Floor(Math.Log10(value)) - 1d);
        return (long)(Math.Round(value / unit) * unit);
    }

    private static void Publish(Dictionary<long, HashSet<long>> foes)
    {
        OpenModeConfig rules = OpenModeRules.Config;
        int next = _openStamp + 1;
        bool changed = false;
        var rows = new List<(long, string, int)>();
        int listed = OpenInfos.Count(info => info.Listed), at = 0;
        foreach (OpenInfo info in OpenInfos)
        {
            bool held = OpenHolders.TryGetValue(info.Id, out Seat holder);
            if (!held && (!info.Listed || at++ >= rules.realms)) continue;
            Kingdom realm = info.Realm;
            PersonView ruler = realm.RulerPerson();
            Empire empire = realm.GetEmpire();
            var row = new JObject
            {
                ["id"] = info.Id.ToString(), ["n"] = info.Name, ["c"] = info.Color, ["f"] = info.Flag, ["role"] = Role(realm),
                // 名次由网页照各国的数排，不写在行里(一国升降，后面的行就全变了)
                ["city"] = info.Cities, ["army"] = Coarse(info.Army), ["pow"] = Coarse(info.Power),
                ["g"] = OpenModeRules.Grade(rules, info.Rank, listed), ["ruler"] = ruler.Exists ? ruler.Name : "", ["rid"] = ruler.Exists ? ruler.Id.ToString() : "",
                ["look"] = ruler.Exists ? Look(ruler, realm) : "", ["line"] = RealmNamingSystem.LineOf(realm) ?? "", ["ally"] = new JArray(OpenAllies(realm).Select(other => other.id.ToString())),
                ["foe"] = new JArray((foes.TryGetValue(info.Id, out HashSet<long> set) ? set : new HashSet<long>()).OrderBy(id => id).Select(id => id.ToString()))
            };
            if (ModernOf(realm) != null) row["mod"] = true;
            if (empire?.CoreKingdom != null && empire.CoreKingdom != realm)
            {
                row["emp"] = empire.CoreKingdom.id.ToString();
                row["en"] = TerminalIntel.Strip(EmpireLabel(empire));
            }
            if (held)
            {
                row["p"] = SeatLabel(holder);
                row["on"] = holder.Watched;
                row["m"] = OpenModeRules.Merit(rules, holder.Open.Taken, holder.Open.Felled);
                row["y"] = Math.Max(0, MonthNow() - holder.Open.Since) / 12;
            }
            string json = row.ToString(Newtonsoft.Json.Formatting.None);
            if (!OpenRows.TryGetValue(info.Id, out (string json, int stamp) old) || old.json != json)
            {
                OpenRows[info.Id] = old = (json, next);
                changed = true;
            }
            rows.Add((info.Id, old.json, old.stamp));
        }
        var keep = new HashSet<long>(rows.Select(row => row.Item1));
        foreach (long gone in OpenRows.Keys.Where(id => !keep.Contains(id)).ToList())
        {
            OpenRows.Remove(gone);
            changed = true;
        }
        OpenShot last = _openShot;
        int newest = OpenEvents.Count == 0 ? 0 : OpenEvents[OpenEvents.Count - 1].Id;
        if (!changed && last != null && (last.News.Length == 0 ? 0 : last.News[last.News.Length - 1].id) == newest) return;
        _openStamp = next;
        _openShot = new OpenShot { Stamp = next, Rows = rows.ToArray(), News = OpenEvents.Select(item => (item.Id, item.Json)).ToArray() };
    }

    // 网络线程：{have: 手里是第几版, news: 看到第几条战报}。order 是眼下的各国(按国力)，rows 只给变了的
    private static TerminalServer.Reply OpenWorldReply(string body)
    {
        OpenShot shot = _openShot;
        if (shot == null) return TerminalServer.Reply.Json("{\"ready\":false}");
        int.TryParse(Field(body, "have"), out int have);
        int.TryParse(Field(body, "news"), out int read);
        // 手里的比这边还新：游戏重开过，整份给
        if (have > shot.Stamp) have = read = 0;
        var text = new StringBuilder("{\"ready\":true,\"stamp\":").Append(shot.Stamp).Append(",\"whole\":").Append(have == 0 ? "true" : "false").Append(",\"order\":[");
        text.Append(string.Join(",", shot.Rows.Select(row => "\"" + row.id + "\""))).Append("],\"rows\":[");
        text.Append(string.Join(",", shot.Rows.Where(row => row.stamp > have).Select(row => row.json))).Append("],\"news\":[");
        text.Append(string.Join(",", shot.News.Where(item => item.id > read).Select(item => item.json))).Append("]}");
        return TerminalServer.Reply.Json(text.ToString());
    }

    // 本国卷着的仗。流官的省替朝廷打的也是本国的
    private static List<War> OpenWarsWith(Kingdom realm) => World.world.wars.list
        .Where(war => war?.data != null && !war.hasEnded() && Camp(realm).Any(war.hasKingdom)).ToList();

    private static IEnumerable<Kingdom> Camp(Kingdom realm)
    {
        yield return realm;
        Empire empire = realm.GetEmpire();
        if (empire?.CoreKingdom != realm) yield break;
        foreach (Kingdom member in empire.kingdoms_list)
            if (member?.data != null && member != realm && !member.isRekt() && Role(member) == "official") yield return member;
    }

    private static bool OnAttack(War war, Kingdom realm) => Camp(realm).Any(war.isAttacker);

    private static bool LeadsWar(War war, Kingdom realm) => OpenHead(war.main_attacker) == realm || OpenHead(war.main_defender) == realm;

    // 本国的仗：对手、几个月、势头(正数是本国占上风)、夺了几城丢了几城
    private static JArray OpenWarsOf(Kingdom realm)
    {
        var list = new JArray();
        foreach (War war in OpenWarsWith(realm))
        {
            bool attacker = OnAttack(war, realm);
            Kingdom foe = OpenHead(attacker ? war.main_defender : war.main_attacker);
            if (foe?.data == null || foe == realm) continue;
            OpenFights.TryGetValue(war.data.id, out OpenWar record);
            int score = record?.Score ?? 0;
            list.Add(new JObject
            {
                ["id"] = foe.id.ToString(), ["att"] = attacker, ["months"] = Date.getMonthsSince(war.data.created_time), ["score"] = attacker ? score : -score,
                ["got"] = record == null ? 0 : attacker ? record.AttackerGot : record.DefenderGot, ["lost"] = record == null ? 0 : attacker ? record.DefenderGot : record.AttackerGot,
                ["main"] = LeadsWar(war, realm), ["name"] = OpenName(foe)
            });
        }
        return list;
    }

    private static void PublishRelations(Seat seat)
    {
        string rows = seat.Open.Rel.ToString(Newtonsoft.Json.Formatting.None), last = seat.Open.RelJson;
        if (last != null && last.EndsWith(",\"rows\":" + rows + "}", StringComparison.Ordinal)) return;
        seat.Open.RelStamp = ++_openId;
        seat.Open.RelJson = "{\"stamp\":" + seat.Open.RelStamp + ",\"me\":\"" + seat.Open.Realm + "\",\"rows\":" + rows + "}";
    }

    // 对各国的好感与能办什么：每秒至多替一个席位算
    private static void SeeRelations(float now)
    {
        Seat due = null;
        foreach (Seat seat in OpenHolders.Values)
            if (seat.Watched && now >= seat.Open.NextRel && (due == null || seat.Open.NextRel < due.Open.NextRel)) due = seat;
        if (due == null || OpenRealmOf(due) is not { } realm) return;
        due.Open.NextRel = now + OpenModeRules.Config.reach_seconds;
        due.Open.Rel = OpenRelations(due, realm);
        PublishRelations(due);
        due.NextState = 0f;
    }
}
