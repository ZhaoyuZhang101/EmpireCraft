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

// 开盘模式看天下：隔几秒把各国国力、战事、城池归属看一遍，比着上一遍出战报(上电脑的横幅)；手机要的地图与各国的数也在这里出。朝廷派流官的省并进帝国之主里算
public static partial class TerminalHost
{
    public sealed class OpenInfo
    {
        public Kingdom Realm;
        public long Id;
        public double Power, Army;
        public int Cities;
        // 有君主、能领的
        public bool Listed;
        public string Name = "";
        internal string Flag, Color;
    }

    // 一条战报：电脑横幅照 A、B 两国画
    public sealed class OpenEvent
    {
        public int Id, Count;
        public string Kind, NameA = "", NameB = "", PlayerA, PlayerB;
        public Kingdom A, B;
    }

    private sealed class OpenWar
    {
        public long Attacker, Defender;
    }

    // 发给手机的那两份(网络线程只读)：各国的数、地图。换了世界也接着往上数，旧的版号不会再用
    private sealed class OpenShot
    {
        public int Stamp;
        public string Json, Body;
        public long[] Ids;
    }

    // 国力从大到小
    public static readonly List<OpenInfo> OpenInfos = new();
    private static readonly Dictionary<long, OpenInfo> OpenInfoOf = new();
    public static readonly List<OpenEvent> OpenEvents = new();
    private static readonly Dictionary<long, OpenWar> OpenFights = new();
    private static readonly Dictionary<long, long> OpenCityOwner = new(), OpenLastLoss = new();
    private static HashSet<(long, long)> _openFoes = new();
    private static volatile OpenShot _openShot, _openMap;
    private static float _openNext, _openMapAt;
    // 从钟点起数：重开游戏也不会同大厅、手机上存着的旧版撞号
    private static int _openStamp = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1750000000L);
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
        _openShot = _openMap = _openArmies = null;
        _openMapAt = _openArmyAt = 0f;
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
        foreach (OpenInfo info in OpenInfos) OpenInfoOf[info.Id] = info;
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
            SeeWar(war);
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
    private static void SeeWar(War war)
    {
        if (OpenFights.ContainsKey(war.data.id)) return;
        Kingdom attacker = OpenHead(war.main_attacker), defender = OpenHead(war.main_defender);
        if (attacker?.data == null || defender?.data == null || attacker == defender) return;
        OpenFights[war.data.id] = new OpenWar { Attacker = attacker.id, Defender = defender.id };
        if (_openPrimed && Newsworthy(attacker.id, defender.id)) OpenNews("war", attacker, defender);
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
            if (Held(to) || Held(from)) OpenNews("city", LiveRealm(to), World.world.kingdoms.get(from), pair.Value.Count, from);
        }
    }

    private static void SeeFallen(Dictionary<long, Kingdom> heads)
    {
        foreach (OpenInfo gone in OpenBefore.Values)
        {
            if (LiveRealm(gone.Id) is { } still && still.cities.Count > 0) continue;
            Kingdom killer = OpenLastLoss.TryGetValue(gone.Id, out long id) && _openFoes.Contains(OpenPair(id, gone.Id)) ? LiveRealm(id) : null;
            OpenLastLoss.Remove(gone.Id);
            if (Held(gone.Id) || killer != null && Held(killer.id) || gone.Cities >= OpenModeRules.Config.news_cities) OpenNews("fell", killer, gone.Realm, 0, gone.Id);
        }
    }

    // ───────── 战报 ─────────
    // a 做的事，b 是对方；对方已经亡了的给它的编号，好取上一遍记下的名字与旗
    private static void OpenNews(string kind, Kingdom a, Kingdom b, int count = 0, long lost = -1L)
    {
        void Side(Kingdom realm, long id, out string name, out string player)
        {
            if (realm?.data != null) id = realm.id;
            player = id >= 0 && OpenHolders.TryGetValue(id, out Seat seat) ? SeatLabel(seat) : null;
            OpenInfo info = OpenInfoOf.TryGetValue(id, out OpenInfo now) ? now : OpenBefore.TryGetValue(id, out OpenInfo before) ? before : null;
            name = info?.Name ?? (realm?.data != null ? OpenName(realm) : "");
        }
        var made = new OpenEvent { Id = ++_openId, Kind = kind, Count = count, A = a, B = b };
        Side(a, -1L, out made.NameA, out made.PlayerA);
        Side(b, lost, out made.NameB, out made.PlayerB);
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
        var rows = new JArray();
        var ids = new List<long>();
        int at = 0;
        foreach (OpenInfo info in OpenInfos)
        {
            bool held = OpenHolders.TryGetValue(info.Id, out Seat holder);
            if (!held && (!info.Listed || at++ >= rules.realms)) continue;
            Kingdom realm = info.Realm;
            var row = new JObject
            {
                ["id"] = info.Id.ToString(), ["n"] = info.Name, ["c"] = info.Color, ["f"] = info.Flag, ["city"] = info.Cities, ["army"] = Coarse(info.Army),
                ["ally"] = new JArray(OpenAllies(realm).Select(other => other.id.ToString())),
                ["foe"] = new JArray((foes.TryGetValue(info.Id, out HashSet<long> set) ? set : new HashSet<long>()).OrderBy(id => id).Select(id => id.ToString()))
            };
            if (held) row["p"] = SeatLabel(holder);
            rows.Add(row);
            ids.Add(info.Id);
        }
        string body = rows.ToString(Newtonsoft.Json.Formatting.None);
        if (_openShot?.Body == body) return;
        int stamp = ++_openStamp;
        _openShot = new OpenShot { Stamp = stamp, Body = body, Ids = ids.ToArray(), Json = "{\"stamp\":" + stamp + ",\"rows\":" + body + "}" };
    }

    // ───────── 地图 ─────────
    // 一格一格记归谁(流官的省算朝廷的，被敌军占着的算占领方的)：-2 水、-1 无主，其余是 ids 里第几国；横着数，"值,连着几格"成对写。
    // 行 0 在上(游戏里 y 朝上，这里翻过来)。有人看着才算
    private static void RunOpenMap(float now, ref bool mapped)
    {
        if (mapped || now < _openMapAt || OpenPresent == 0) return;
        _openMapAt = now + OpenModeRules.Config.map_seconds;
        mapped = true;
        ZoneCalculator calc = World.world.zone_calculator;
        int width = calc.zones_total_x, height = calc.zones_total_y;
        if (width < 1 || height < 1) return;
        var taken = new Dictionary<int, (City city, Kingdom by)>();
        foreach (City city in World.world.cities)
        {
            if (city?.data == null || city.isRekt() || city.kingdom?.data == null) continue;
            Dictionary<long, List<int>> occupied = city.GetOrCreate().OccupiedStatus;
            if (occupied == null || occupied.Count == 0) continue;
            foreach (KeyValuePair<long, List<int>> pair in occupied)
            {
                if (pair.Value == null || pair.Value.Count == 0 || LiveRealm(pair.Key) is not { } by || by.wild || !FrontSystem.Hostile(city.kingdom, by)) continue;
                foreach (int zoneId in pair.Value) taken[zoneId] = (city, by);
            }
        }
        var index = new Dictionary<long, int>();
        var heads = new Dictionary<long, int>();
        int Of(Kingdom kingdom)
        {
            if (heads.TryGetValue(kingdom.id, out int known)) return known;
            Kingdom head = OpenHead(kingdom);
            if (!index.TryGetValue(head.id, out int found)) index[head.id] = found = index.Count;
            return heads[kingdom.id] = found;
        }
        var cells = new StringBuilder();
        int last = int.MinValue, run = 0;
        for (int y = height - 1; y >= 0; y--)
        for (int x = 0; x < width; x++)
        {
            TileZone zone = calc.getZone(x, y);
            int value = -2;
            if (zone != null)
            {
                City city = zone.city;
                if (city?.data == null || city.isRekt()) city = null;
                Kingdom kingdom = city != null && taken.TryGetValue(zone.id, out (City city, Kingdom by) held) && held.city == city ? held.by : city?.kingdom ?? WildernessSystem.OwnerOf(zone);
                if (kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild) value = Of(kingdom);
                else if (zone.centerTile?.Type != null && !zone.centerTile.Type.liquid) value = -1;
            }
            if (value == last)
            {
                run++;
                continue;
            }
            if (run > 0) cells.Append(last).Append(',').Append(run).Append(',');
            last = value;
            run = 1;
        }
        cells.Append(last).Append(',').Append(run);
        string body = "\"w\":" + width + ",\"h\":" + height + ",\"ids\":[" + string.Join(",", index.OrderBy(pair => pair.Value).Select(pair => "\"" + pair.Key + "\"")) + "],\"cells\":[" + cells + "]}";
        if (_openMap?.Body == body) return;
        int stamp = ++_openStamp;
        _openMap = new OpenShot { Stamp = stamp, Body = body, Json = "{\"stamp\":" + stamp + "," + body };
    }

    // 网络线程：GET /open/world-<版>.json、/open/map-<版>.json、/open/army-<版>.json，给眼下的那一版。各人都一样、也都在直播画面上，不验令牌，
    // 大厅才存得下、不必每部手机都问一趟房主(存法见 Tools/TerminalLobby 的 keeping)
    private static TerminalServer.Reply? OpenPublic(string method, string path)
    {
        if (method != "GET" || !path.StartsWith("/open/", StringComparison.Ordinal)) return null;
        OpenShot shot = !OpenOn ? null : path.StartsWith("/open/map-", StringComparison.Ordinal) ? _openMap : path.StartsWith("/open/army-", StringComparison.Ordinal) ? _openArmies : path.StartsWith("/open/world-", StringComparison.Ordinal) ? _openShot : null;
        return shot == null ? TerminalServer.Reply.Error(404, "not_ready") : TerminalServer.Reply.Json(shot.Json);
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

    private static void PublishRelations(Seat seat)
    {
        string rows = seat.Open.Rel.ToString(Newtonsoft.Json.Formatting.None), last = seat.Open.RelJson;
        if (last != null && last.EndsWith(",\"rows\":" + rows + "}", StringComparison.Ordinal)) return;
        seat.Open.RelStamp = ++_openId;
        seat.Open.RelJson = "{\"stamp\":" + seat.Open.RelStamp + ",\"me\":\"" + seat.Open.Realm + "\",\"rows\":" + rows + "}";
    }

    // 对各国能办什么：每秒至多替一个席位算
    private static void SeeRelations(float now)
    {
        Seat due = null;
        foreach (Seat seat in OpenHolders.Values)
            if (seat.Watched && now >= seat.Open.NextRel && (due == null || seat.Open.NextRel < due.Open.NextRel)) due = seat;
        if (due == null || OpenRealmOf(due) is not { } realm) return;
        due.Open.NextRel = now + OpenModeRules.Config.reach_seconds;
        due.Open.Rel = OpenRelations(realm);
        PublishRelations(due);
        due.NextState = 0f;
    }
}
