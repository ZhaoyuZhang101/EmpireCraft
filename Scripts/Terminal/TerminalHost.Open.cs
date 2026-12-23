using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 开盘模式(用户 2026-12-24，给直播用)：扮演模式的简化版。房主在终端窗口开了以后，观众扫码各领一国(君主或藩王)，
// 只管同谁打仗、同谁结盟，下了就办；一国一人，亡了国才能另挑，国少人多就排队。
//   · 席位跟着国走，不跟着君主走：开盘时席位不领君主(RulerId 是 -1)，奏议、案子照旧由朝廷自己办，世界也不放慢；
//   · 手机上挑国时有地图(各部手机共用一张 OpenView)，入座以后不发地图；
//   · 天下大势(各国、战报)一份大家共用，手机报上手里是第几版，只补变了的(见 OpenWorldReply)；
//   · 下令见 TerminalHost.OpenOrders，看天下、记战功与战报见 TerminalHost.OpenWorld；数值在 Scripts/Regimes/Configs/OpenMode.json。
public static partial class TerminalHost
{
    // 别人递来、等着答话的事：结盟、议和、称臣、停战约、约战(Arg 是打哪一国)
    internal sealed class OpenAsk
    {
        public int Id;
        public string From, Kind;
        public long Realm, Arg;
        public float Until;
    }

    internal sealed class OpenSeat
    {
        // 领着哪一国(-1 没领)；Ruler 是那国眼下君主的编号，只给"这位君主有没有人领着"用
        public long Realm = -1L, Ruler = -1L;
        // 给人看的国名；认是不是原来那一国用的本名
        public string RealmName = "", RealmKey = "";
        // 排队的先后(越小越先)、领国的月份
        public int Join, Since;
        public int Peak, Taken, Felled, BestRank;
        public float SeenAt;
        public readonly List<OpenAsk> Asks = new();
        public readonly List<JObject> Notes = new();
        // 对各国的好感、能不能打、能不能盟
        public JObject Rel;
        public float NextRel;
        // 发给手机的那一份(网络线程只读)；第几版写在 state 里，手机对不上才来取
        public volatile string RelJson;
        public int RelStamp;
        // 上一国的下场
        public JObject Fall;
        // 离间过谁：哪个月起才能再来
        public readonly Dictionary<long, int> Sown = new();

        public void Clear()
        {
            Realm = Ruler = -1L;
            Peak = Taken = Felled = BestRank = 0;
            Asks.Clear();
            Sown.Clear();
            Rel = null;
            RelJson = null;
            RelStamp = 0;
            NextRel = 0f;
        }
    }

    // 房主开没开(设置里的开关)、直播牌子画不画
    public static volatile bool OpenWanted;
    public static bool OpenBoardWanted = true;
    public static bool OpenOn => Enabled && OpenWanted;

    private static readonly Seat OpenView = new() { Token = "00000000000000000000000000000000", Name = "" };
    // 国 → 领着它的席位(主线程)
    private static readonly Dictionary<long, Seat> OpenHolders = new();
    private static readonly List<Seat> OpenLine = new();
    private static bool _openRan;
    private static float _openMapAt;
    private static int _openJoin, _openId;

    // ───────── 给电脑画面 ─────────
    // 这一国是谁在领(画在国名下方)；没人领、没开盘为 null
    public static string OpenPlayer(Kingdom kingdom) =>
        OpenHolders.Count > 0 && kingdom?.data != null && OpenHolders.TryGetValue(kingdom.id, out Seat seat) ? SeatLabel(seat) : null;

    public static int OpenPresent => SeatByToken.Values.Count(seat => seat.Possessor == null && seat.Watched);
    public static int OpenFree { get; private set; }
    public static int OpenWaiting => OpenLine.Count;

    // 终端窗口的席位名单用：这个席位领着哪一国
    public static Kingdom OpenRealmOf(Seat seat) => seat == null || seat.Open.Realm < 0 ? null : LiveRealm(seat.Open.Realm);

    // 房主改名称(名称会上直播画面)
    public static void Rename(Seat seat, string name)
    {
        if (seat == null) return;
        seat.Name = Pairing.Rename(seat.Token, name);
        seat.NextState = 0f;
        _openNext = 0f;
    }

    // 帝国之主写帝国的名号，不写直辖的那一省
    private static string OpenName(Kingdom kingdom)
    {
        Empire empire = kingdom?.data == null ? null : kingdom.GetEmpire();
        return empire?.CoreKingdom == kingdom && empire != null ? TerminalIntel.Strip(EmpireLabel(empire)) : NameOf(kingdom);
    }

    private static Kingdom LiveRealm(long id) =>
        id >= 0L && World.world?.kingdoms?.get(id) is { } kingdom && kingdom.data != null && !kingdom.isRekt() ? kingdom : null;

    // ───────── 每秒 ─────────
    // 在各席位之前走：开关切换、看天下、排队
    private static void RunOpen(bool ready, float now)
    {
        bool on = OpenOn;
        TerminalPairing.Evict ??= OpenEvict;
        TerminalPairing.OpenRoom = on ? OpenModeRules.Config.room : 0;
        if (!on)
        {
            if (_openRan) CloseOpen(ready);
            _openRan = false;
            return;
        }
        if (!_openRan)
        {
            _openRan = true;
            foreach (Seat seat in SeatByToken.Values)
            {
                seat.Open.SeenAt = now;
                seat.NextState = 0f;
            }
        }
        if (!ready) return;
        RunOpenWorld(now);
        OpenLine.Clear();
        OpenLine.AddRange(SeatByToken.Values.Where(seat => seat.Possessor == null && seat.Open.Realm < 0 && seat.Watched).OrderBy(seat => Join(seat)));
        OpenFree = OpenInfos.Count(info => info.Listed && !OpenHolders.ContainsKey(info.Id));
    }

    private static int Join(Seat seat) => seat.Open.Join > 0 ? seat.Open.Join : seat.Open.Join = ++_openJoin;

    // 收盘：领着国的席位接着领那位君主，多出来的空席位撤掉
    private static void CloseOpen(bool ready)
    {
        foreach (Seat seat in SeatByToken.Values.ToList())
        {
            Kingdom realm = OpenRealmOf(seat);
            seat.Open.Clear();
            seat.Open.Fall = null;
            seat.Open.Notes.Clear();
            seat.NextState = 0f;
            if (!ready || realm == null || seat.Possessor != null) continue;
            PersonView ruler = realm.RulerPerson();
            if (ruler.Alive && ruler.Id > 0) Assign(seat, ruler.Id);
        }
        ResetOpen();
        foreach (Seat seat in Seats().Where(seat => !seat.Held && !seat.Watched).ToList())
        {
            if (Pairing.Seats().Count <= TerminalPairing.Limit) break;
            Pairing.Remove(seat.Token);
            SeatByToken.TryRemove(seat.Token, out _);
        }
    }

    // 换世界、收盘：记的都作废。领着的国按编号与国名留着，读回同一局时接着领(见 OpenTick)
    private static void ResetOpen()
    {
        OpenHolders.Clear();
        OpenLine.Clear();
        OpenTruces.Clear();
        OpenFree = 0;
        _openMapAt = 0f;
        OpenView.ClearIntel();
        ResetOpenWorld();
    }

    // 一个席位的这一秒
    private static void OpenTick(Seat seat, float now)
    {
        OpenSeat open = seat.Open;
        OpenModeConfig rules = OpenModeRules.Config;
        // 开盘前领着的、电脑上指派的君主：换成领他的国
        if (seat.RulerId >= 0)
        {
            Kingdom ruling = RulingRealm(SeatPerson(seat));
            Assign(seat, -1);
            if (ruling != null && OpenEligible(ruling) && !OpenHolders.ContainsKey(ruling.id)) TakeRealm(seat, ruling, false);
        }
        bool watched = seat.Watched;
        if (watched) open.SeenAt = now;
        Kingdom realm = null;
        if (open.Realm >= 0)
        {
            realm = LiveRealm(open.Realm);
            // 读了档：编号对得上、国名也对得上的才是原来那一国
            if (realm != null && !OpenHolders.ContainsKey(realm.id))
            {
                if (NameOf(realm) == open.RealmKey && OpenEligible(realm)) OpenHolders[realm.id] = seat;
                else
                {
                    open.Clear();
                    realm = null;
                }
            }
            if (open.Realm >= 0 && (realm == null || realm.cities.Count == 0 || Role(realm) == "official"))
            {
                OpenFall(seat, realm == null || realm.cities.Count == 0 ? "fell" : "absorbed");
                realm = null;
            }
            else if (realm != null && now - open.SeenAt > rules.idle_minutes * 60f)
            {
                OpenRelease(seat);
                OpenNote(seat, "idle", false, OpenName(realm));
                realm = null;
            }
        }
        if (realm != null)
        {
            open.RealmName = OpenName(realm);
            open.RealmKey = NameOf(realm);
            PersonView ruler = realm.RulerPerson();
            open.Ruler = ruler.Alive ? ruler.Id : -1L;
            open.Peak = Math.Max(open.Peak, realm.cities.Count);
            if (OpenInfoOf.TryGetValue(realm.id, out OpenInfo info) && info.Rank > 0) open.BestRank = open.BestRank == 0 ? info.Rank : Math.Min(open.BestRank, info.Rank);
        }
        for (int i = open.Asks.Count - 1; i >= 0; i--)
        {
            OpenAsk ask = open.Asks[i];
            if (now < ask.Until && LiveRealm(ask.Realm) != null) continue;
            open.Asks.RemoveAt(i);
            if (SeatByToken.TryGetValue(ask.From, out Seat from)) OpenNote(from, "unanswered", false, realm == null ? "" : OpenName(realm), ask.Kind);
        }
        if (now < seat.NextState || !watched && seat.StateJson != null) return;
        seat.NextState = now + StateSeconds;
        seat.StateJson = OpenState(seat, realm, now).ToString(Newtonsoft.Json.Formatting.None);
    }

    // ───────── 领国、交还、亡国 ─────────
    // 能领的国：有城有君的独立国、帝国之主、藩王；流官的省不算，交给 AI 执政的不算
    private static bool OpenEligible(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom.isNeutral() || kingdom.cities.Count == 0 || !kingdom.HasRulerPerson()) return false;
        return Role(kingdom) != "official" && AiRulerBook.Of(kingdom) is not { active: true };
    }

    private static void TakeRealm(Seat seat, Kingdom realm, bool told = true)
    {
        OpenSeat open = seat.Open;
        open.Clear();
        open.Fall = null;
        open.Realm = realm.id;
        open.RealmName = OpenName(realm);
        open.RealmKey = NameOf(realm);
        open.Since = MonthNow();
        open.Peak = realm.cities.Count;
        open.SeenAt = Time.realtimeSinceStartup;
        PersonView ruler = realm.RulerPerson();
        open.Ruler = ruler.Alive ? ruler.Id : -1L;
        if (open.Ruler > 0) YieldPossession(open.Ruler);
        OpenHolders[realm.id] = seat;
        _openNext = seat.NextState = 0f;
        if (told) OpenNews("take", realm, null);
    }

    private static void OpenRelease(Seat seat)
    {
        if (seat.Open.Realm >= 0 && OpenHolders.TryGetValue(seat.Open.Realm, out Seat holder) && holder == seat) OpenHolders.Remove(seat.Open.Realm);
        seat.Open.Clear();
        // 重新排队：排到最后
        seat.Open.Join = 0;
        _openNext = seat.NextState = 0f;
    }

    private static void OpenFall(Seat seat, string why)
    {
        OpenSeat open = seat.Open;
        var fall = new JObject
        {
            ["why"] = why, ["realm"] = open.RealmName, ["years"] = Math.Max(0, MonthNow() - open.Since) / 12, ["peak"] = open.Peak,
            ["taken"] = open.Taken, ["felled"] = open.Felled, ["merit"] = OpenModeRules.Merit(OpenModeRules.Config, open.Taken, open.Felled),
            ["rank"] = open.BestRank
        };
        OpenRelease(seat);
        open.Fall = fall;
    }

    // 给席位的一句回话：k 是哪一种(网页照它出字)，a 是嵌进去的国名
    private static void OpenNote(Seat seat, string key, bool good, params string[] names)
    {
        seat.Open.Notes.Add(new JObject { ["id"] = ++_openId, ["k"] = key, ["ok"] = good, ["a"] = new JArray(names) });
        if (seat.Open.Notes.Count > 6) seat.Open.Notes.RemoveAt(0);
        seat.NextState = 0f;
    }

    // ───────── 状态 ─────────
    private static JObject OpenState(Seat seat, Kingdom realm, float now)
    {
        OpenSeat open = seat.Open;
        OpenModeConfig rules = OpenModeRules.Config;
        OpenShot shot = _openShot;
        int place = realm == null ? OpenLine.IndexOf(seat) : -1;
        var body = new JObject
        {
            ["stamp"] = shot?.Stamp ?? 0, ["free"] = OpenFree, ["here"] = OpenPresent, ["wait"] = OpenLine.Count, ["place"] = place,
            ["may"] = realm == null && OpenModeRules.MayPick(place, OpenFree, OpenHolders.Count, rules.players), ["notes"] = new JArray(open.Notes),
            ["rules"] = new JObject { ["truce"] = rules.truce_years, ["ask"] = (int)rules.ask_seconds, ["submit"] = rules.submit_ratio, ["odds"] = rules.sow_odds }
        };
        if (open.Fall != null) body["fall"] = open.Fall;
        if (realm != null)
        {
            body["me"] = new JObject
            {
                ["id"] = realm.id.ToString(), ["name"] = open.RealmName, ["years"] = Math.Max(0, MonthNow() - open.Since) / 12, ["taken"] = open.Taken,
                ["felled"] = open.Felled, ["merit"] = OpenModeRules.Merit(rules, open.Taken, open.Felled), ["money"] = (long)realm.GetMoney(),
                ["gift"] = GreetCost(realm), ["gain"] = TerminalDiplomacyRules.Config.greet_gain, ["sow"] = SowCost(realm),
                ["core"] = realm.GetEmpire()?.CoreKingdom is { } core && core != realm ? core.id.ToString() : null
            };
            body["wars"] = OpenWarsOf(realm);
            body["asks"] = new JArray(open.Asks.Select(ask => new JObject
            {
                ["id"] = ask.Id, ["k"] = ask.Kind, ["from"] = ask.Realm.ToString(), ["arg"] = ask.Arg < 0 ? null : ask.Arg.ToString(),
                ["left"] = Math.Max(0, (int)(ask.Until - now))
            }));
            body["relStamp"] = open.RelStamp;
        }
        var state = new JObject
        {
            ["loaded"] = true, ["v"] = Version, ["lang"] = LocalizedTextManager.instance?.language is "cz" or "ch" ? LocalizedTextManager.instance.language : "en",
            ["seat"] = SeatLabel(seat), ["year"] = Date.getCurrentYear(), ["month"] = Date.getCurrentMonth(), ["speed"] = 100, ["paused"] = global::Config.paused,
            ["page"] = PageVersion(), ["clock"] = WorldClock(now), ["vacant"] = realm == null, ["open"] = body
        };
        // 挑国的才看地图
        if (realm == null) state["mapStamp"] = OpenView.MapStamp;
        return state;
    }

    // 挑国用的那张地图：有人在挑才算，大家共用
    private static void RunOpenMap(float now, ref bool mapped)
    {
        if (mapped || OpenLine.Count == 0 || now < _openMapAt) return;
        _openMapAt = now + OpenModeRules.Config.map_seconds;
        BuildMap(OpenView);
        mapped = true;
    }

    // ───────── 网络线程 ─────────
    // 开盘时席位的请求；回 null 就照扮演模式的走
    private static TerminalServer.Reply? OpenHandle(Seat mine, string method, string path, string body)
    {
        if (!OpenOn || mine.Possessor != null) return null;
        switch (path)
        {
            case "/api/map": return TerminalServer.Reply.Json(OpenView.MapJson ?? "{\"ready\":false}");
            // 各部手机手里的版本不一样，共用的这份总给整份
            case "/api/terrain": return TerrainReply(OpenView, "{\"have\":0,\"p\":" + (int.TryParse(Field(body, "p"), out int part) ? part : 0) + "}");
            case "/api/citydetail": return CityDetailReply(OpenView, body);
            case "/api/open/world": return OpenWorldReply(body);
            case "/api/open/rel": return TerminalServer.Reply.Json(mine.Open.RelJson ?? "{}");
            case "/api/open":
                string act = Field(body, "do");
                if (string.IsNullOrEmpty(act) || act.Length > 16) return TerminalServer.Reply.Error(400, "bad_request");
                long.TryParse(Field(body, "target"), out long target);
                if (!long.TryParse(Field(body, "arg"), out long arg)) arg = -1L;
                Commands.Enqueue(() => OpenOrder(mine, act, target, arg));
                return TerminalServer.Reply.Json("{\"ok\":true}");
            // 扮演模式的命令开盘时不办
            case "/api/choose":
            case "/api/decree":
                return TerminalServer.Reply.Error(409, "open_mode");
        }
        return null;
    }

    // 房间满了：让离线最久、没领国的那个席位腾位置(网络线程)
    internal static string OpenEvict()
    {
        Seat gone = SeatByToken.Values.Where(seat => seat.Possessor == null && seat.Open.Realm < 0 && !seat.Watched)
            .OrderBy(seat => Interlocked.Read(ref seat.LastClientTicks)).FirstOrDefault();
        if (gone == null) return null;
        SeatByToken.TryRemove(gone.Token, out _);
        return gone.Token;
    }
}
