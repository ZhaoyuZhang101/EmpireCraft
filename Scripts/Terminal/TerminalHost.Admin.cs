using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using EmpireCraft.Scripts.AI;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 管理员(用户 2026-11-13 "我需要终端开启的时候附赠一个管理员账号，只有输入特定的配对码才能进去，无论是否公开，所以我需要一个管理员入口。
// 管理员可以踢出某个玩家，修改某些配置，可以主动调时间流速不需要投票，也可以上帝模式看全图，直接看")，问答定：
//   · 独立身份，不占席位、不领君主；同一部手机可以另配一个普通席位，网页里两个身份点一下切换。领着君主的那个身份照旧有迷雾；
//   · 管理员码(TerminalAdminPass)终端一开就有，只在电脑上的终端窗口里显示。大厅的 /api/join、报给大厅的房间信息、二维码、
//     各席位的状态里都没有它；它也不会因为房间公开就被大厅替人填上——公开不公开，只有凭这个码才进得了管理员；
//   · 能办的：除名(令牌作废)、收回君主、直接定世界流速(不经流速之议，正在议的当场作罢)、暂停与继续、换普通配对码、
//     房间公开与否、房间名、席位上限。终端开关、端口、外网地址、大厅线路不开放：改了会把管理员自己的连接切断；
//   · 锁定时代(用户 2026-11-13 "管理员可以锁定时代")：科技至多到哪个时代，锁在工业时代以前立宪、政党也不新有，
//     已有的不收回；跟着存档走(见 TechnologySystem.EraLock)；
//   · 看的是没有迷雾的全图(借一个不领君主的 Seat 走 BuildMap，没领君主的席位本来就给全图)，各国的军照实兵数都看得见。
// 都在主线程办(命令队列与每秒那一趟)；网络线程只读备好的字符串
public static partial class TerminalHost
{
    private const int MaxAdminArmies = 400, MaxAdminNotes = 8;
    private static readonly TerminalAdminPass AdminPass = new();
    // 已登入的管理员：令牌 → 他那一份全图、军情、状态(Ruler 永远为空)
    private static readonly ConcurrentDictionary<string, Seat> AdminByToken = new();
    // 网页认席位用的记号(令牌的摘要，不把别人的令牌发给管理员)
    private static readonly Dictionary<string, string> SeatKeys = new();
    private static readonly HashSet<string> AdminIds = new()
        { "kick", "recall", "speed", "pause", "new_code", "room_open", "open_mode", "room_name", "seat_limit", "era_lock",
          // 地图卡片上对没人领的国下的令：宣战、议和、拨款/抽走国库、称帝(见 AdminRealmDo)
          "war", "peace", "treasury", "empire",
          // 城卡上对一座城下的令：调安定、划归别国、就地成军(见 AdminCityDo)
          "city_calm", "city_give", "city_levy" };

    public static string AdminCode => AdminPass.Code;
    public static int AdminCount => AdminByToken.Count;
    public static int AdminOnline => AdminByToken.Values.Count(god => god.Watched);

    // 换管理员码(终端窗口上的按钮)：已登入的管理员一并作废，手机上要重新填码
    public static void RenewAdmin()
    {
        AdminPass.Renew();
        AdminByToken.Clear();
    }

    // 窗口要不要重画看的一截：管理员几位、在线几位
    private static string AdminLine() => "|A" + AdminCount + "/" + AdminOnline;

    private static void LoadAdmins()
    {
        AdminPass.Load(Path.Combine(ModClass.ModsConfigFolder(), "EmpireCraft.terminal.admin"));
        SyncAdmins();
    }

    // 令牌表变了(登入顶掉了最早的、换了码)：这边的跟上
    private static void SyncAdmins()
    {
        List<string> tokens = AdminPass.Tokens();
        foreach (string token in AdminByToken.Keys.ToList())
            if (!tokens.Contains(token)) AdminByToken.TryRemove(token, out _);
        foreach (string token in tokens) AdminByToken.GetOrAdd(token, made => new Seat { Token = made, Name = "admin" });
    }

    // ───────── 网络线程 ─────────
    private static TerminalServer.Reply AdminPair(string body)
    {
        string token = AdminPass.TryLogin(Field(body, "code"), out bool locked);
        if (token == null) return locked ? TerminalServer.Reply.Error(429, "locked") : TerminalServer.Reply.Error(403, "wrong_admin");
        SyncAdmins();
        if (AdminByToken.TryGetValue(token, out Seat god)) Interlocked.Exchange(ref god.LastClientTicks, DateTime.UtcNow.Ticks);
        return TerminalServer.Reply.Json("{\"token\":\"" + token + "\",\"admin\":true}");
    }

    // 管理员的请求：总图、山川、军情的取法同席位一样(网页不用两套)，状态与命令是管理员自己的
    private static TerminalServer.Reply AdminHandle(Seat god, string method, string path, string body)
    {
        Interlocked.Exchange(ref god.LastClientTicks, DateTime.UtcNow.Ticks);
        if (method == "GET" && path == "/api/state") return TerminalServer.Reply.Json(god.StateJson ?? "{\"loaded\":false,\"admin\":true}");
        if (method == "GET" && path == "/api/map") return TerminalServer.Reply.Json(god.MapJson ?? "{\"ready\":false}");
        if (method == "GET" && path == "/api/armies") return TerminalServer.Reply.Json(god.ArmyJson ?? "{\"ready\":false}");
        if (method == "POST" && path == "/api/armies") return ArmiesReply(god, body);
        if (method == "POST" && path == "/api/terrain") return TerrainReply(god, body);
        if (method == "POST" && path == "/api/citydetail") return CityDetailReply(god, body);
        if (method == "POST" && path == "/api/city") return CityCardReply(god, body);
        if (method == "POST" && path == "/api/lens") return LensReply(god);
        // 游戏里看核心的实时地图(见 TerminalHost.Live、CoreLiveMap)
        if (method == "GET" && path == "/api/admin/live/map") return LiveReply(true);
        if (method == "GET" && path == "/api/admin/live/army") return LiveReply(false);
        // 世界历史：编年、历朝(见 TerminalHost.History)
        if (method == "POST" && path == "/api/admin/history") return HistoryReply(body);
        // 点图上的国：它的基本数值(见 RealmFigures)
        if (method == "POST" && path == "/api/admin/realm") return RealmFiguresReply(body);
        // 附身没人领着的国、换一国、放手(见 TerminalHost.Possess)
        if (method == "POST" && path == "/api/admin/possess") return PossessReply(god, body);
        // 战事详情(见 TerminalHost.WarRoom)：管理员哪场仗都看得
        if (method == "POST" && path == "/api/war") return WarRoomReply(god, body, true);
        // 律法(见 TerminalHost.Law)：点哪国看哪国，另有神力
        if (method == "POST" && path == "/api/law") return LawReply(god, body, true);
        if (method == "POST" && path == "/api/admin")
        {
            string id = Field(body, "id"), target = Field(body, "target"), choice = Field(body, "choice");
            if (id == null || !AdminIds.Contains(id) || target?.Length > 40 || choice?.Length > 60)
                return TerminalServer.Reply.Error(400, "bad_request");
            Commands.Enqueue(() => AdminDo(god, id, target, choice));
            return TerminalServer.Reply.Json("{\"ok\":true}");
        }
        // 这部手机退出管理员(令牌作废；别的管理员不受影响)
        if (method == "POST" && path == "/api/admin/logout")
        {
            AdminPass.Remove(god.Token);
            AdminByToken.TryRemove(god.Token, out _);
            return TerminalServer.Reply.Json("{\"ok\":true}");
        }
        return TerminalServer.Reply.Error(404, "not_found");
    }

    // ───────── 每秒(主线程) ─────────
    // 没人看着的管理员不备(登入那一下就算看着)；地图取样同席位轮着来，一秒里至多一份
    private static void RunAdmins(bool ready, float now, ref bool mapped)
    {
        if (ready) RunLive(now);
        if (ready && AdminByToken.Values.Any(god => god.Watched)) RunHistory(now);
        if (ready) RunRealmFigures();
        RunPossessions();
        foreach (Seat god in AdminByToken.Values)
        {
            if (!ready)
            {
                // 换世界、读档：全图、山川、军情都从头取
                god.ClearIntel();
                god.StateJson = WaitingJson(true);
                continue;
            }
            bool watched = god.Watched;
            if (!watched && god.StateJson != null && god.MapJson != null) continue;
            try
            {
                if (!mapped && SightDue(god, now, watched))
                {
                    god.NextSight = now + (watched ? SightSeconds : IdleSightSeconds);
                    BuildMap(god);
                    mapped = true;
                }
                GodArmies(god, now);
                if (now >= god.NextState || god.StateJson == null)
                {
                    god.NextState = now + StateSeconds;
                    god.StateJson = AdminState(god, now).ToString(Newtonsoft.Json.Formatting.None);
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][终端] 备管理员状态出错: {exception.Message}");
            }
        }
    }

    // ───────── 点图上的国：基本数值 ─────────
    // 管理员点图上的国，条子里列它的年号、正统、王朝积弊、国库、腐败率、人口、兵力，照实数
    // (用户 2026-11-16 "这里让我能看到他的积弊正统国库年号等基本数值")。年号、正统、王朝积弊是它所在帝国的(行政区跟着中央)，
    // 不在帝国里的国没有这三样。点到哪一国才算哪一国：网络线程记下要看的国，主线程下一秒算好存着，几秒内再问直接给；
    // 手机没取到就隔一会儿再问(同史册的取法)。名目在这边照游戏里的叫法拼好，手机照着列
    private const double RealmFigureSeconds = 4d;
    private static readonly ConcurrentDictionary<long, bool> RealmFigureWant = new();
    private static readonly ConcurrentDictionary<long, (string json, DateTime at)> RealmFigureCache = new();

    private static TerminalServer.Reply RealmFiguresReply(string body)
    {
        if (!long.TryParse(Field(body, "id"), out long id)) return TerminalServer.Reply.Error(400, "bad_request");
        bool known = RealmFigureCache.TryGetValue(id, out var cached);
        if (known && (DateTime.UtcNow - cached.at).TotalSeconds < RealmFigureSeconds) return TerminalServer.Reply.Json(cached.json);
        if (RealmFigureWant.Count < 8) RealmFigureWant[id] = true;
        // 过了时的先给着，新的下一回到
        return TerminalServer.Reply.Json(known ? cached.json : "{\"ready\":false}");
    }

    private static void RunRealmFigures()
    {
        if (RealmFigureWant.IsEmpty) return;
        if (RealmFigureCache.Count > 64) RealmFigureCache.Clear();
        foreach (long id in RealmFigureWant.Keys.ToList())
        {
            RealmFigureWant.TryRemove(id, out _);
            var rows = new JArray();
            string look = null;
            try
            {
                look = RealmFigures(id, rows);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][终端] 备一国的数值出错: {exception.Message}");
            }
            var json = new JObject { ["ready"] = true, ["id"] = id.ToString(), ["figs"] = rows };
            // 君主立绘(卡片头上画)
            if (!string.IsNullOrEmpty(look)) json["look"] = look;
            RealmFigureCache[id] = (json.ToString(Newtonsoft.Json.Formatting.None), DateTime.UtcNow);
        }
    }

    // 一行是 [名目, 数(手机照它的写法缩成几万几千)或写好的字]
    // 每样第三项是手机上的图标名；回君主的立绘参数(没有回 null)
    private static string RealmFigures(long id, JArray rows)
    {
        Kingdom kingdom = null;
        foreach (Kingdom each in World.world.kingdoms)
            if (each?.data != null && !each.isRekt() && !each.wild && each.getID() == id)
            {
                kingdom = each;
                break;
            }
        if (kingdom == null) return null;
        var empire = kingdom.GetEmpire();
        if (empire?.data != null)
        {
            if (RepublicSystem.IsRepublic(empire) || TransmigrantSystem.Governs(empire))
                rows.Add(new JArray(LM.Get("empire_setting_calendar"), empire.GetYearNameWithTime(), "k_years"));
            else if (empire.EmperorPerson.Alive)
            {
                // 通用纪年在停用年号时会拼上君主姓名，数值卡要把在位年数单独标出来。
                if (empire.IsAllowToMakeYearName() && !string.IsNullOrWhiteSpace(empire.data.year_name) || VassalCourt.YearText(empire.CoreKingdom).Length > 0)
                    rows.Add(new JArray(LM.Get("year_name"), TerminalIntel.Strip(empire.GetYearNameWithTime()), "k_years"));
                else
                    rows.Add(new JArray(LM.Get("empire_reign_duration"), string.Format(LM.Get("mod_settings_unit_years"), empire.GetEmperorYear()), "k_years"));
            }
            rows.Add(new JArray(LM.Get(empire.LegitimacyLabelKey), empire.Legitimacy, "k_mandate"));
            if (DynasticCycleSystem.Applies(empire))
                rows.Add(new JArray(LM.Get("label_dynastic_strain"), Mathf.RoundToInt(DynasticCycleSystem.GetPressure(empire)), "i_era"));
        }
        rows.Add(new JArray(LM.Get("label_treasury"), kingdom.GetTreasuryBalance(), "k_treasury"));
        rows.Add(new JArray(LM.Get("empire_rail_corruption"), Mathf.RoundToInt((float)(CorruptionSystem.GetRate(kingdom) * 100d)) + "%", "i_purge"));
        rows.Add(new JArray(LM.Get("i_population"), kingdom.getPopulationPeople(), "k_people"));
        rows.Add(new JArray(LM.Get("empire_rail_warriors"), kingdom.countTotalWarriors(), "k_army"));
        try
        {
            PersonView ruler = kingdom.RulerPerson();
            return ruler.Alive ? Look(ruler, kingdom) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // 各国的军都在图上，照实兵数(上帝视角不打折扣)；几秒看一回，没动就不算新军情
    private static void GodArmies(Seat god, float now)
    {
        if (god.MapCells == null || now < god.NextArmy && god.ArmyJson != null) return;
        using var profile = FrameProfiler.Measure("终端·全图军情");
        god.NextArmy = now + LiveArmySeconds;
        var armies = new JArray();
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (armies.Count >= MaxAdminArmies) break;
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || !god.Slots.TryGetValue(kingdom.getID(), out int slot)) continue;
            foreach (CorpsData corps in kingdom.GetOrCreate().corps ?? new List<CorpsData>())
            {
                if (armies.Count >= MaxAdminArmies) break;
                if (corps.strength < 1f) continue;
                if (CorpsSystem.Zone(corps)?.centerTile == null) continue;
                // 同游戏里的兵牌画的位置(见 CorpsSystem.ShownPosition)
                Vector3 at = CorpsSystem.ShownPosition(corps);
                (double x, double y) = CellOf(god, at.x, at.y);
                var row = new JObject
                {
                    ["r"] = slot, ["n"] = Mathf.RoundToInt(corps.strength), ["x"] = x, ["y"] = y,
                    ["arm"] = CorpsArmSystem.Of(corps).ToString().ToLowerInvariant(), ["name"] = TerminalIntel.Strip(CorpsSystem.Name(corps)),
                    // 编号：手机按它把前后两份军情对上，军牌平滑走过去；去向：画开往哪里(用户 2026-11-16 "士兵也没有前进的指针我都不知道他们要去哪儿")
                    ["id"] = corps.id.ToString()
                };
                row["task"] = corps.embarked ? "sea" : corps.task ?? "reserve";
                AddMarch(row, corps);
                WorldTile to = corps.target_zone_id == corps.zone_id ? null : CorpsSystem.ZoneById(corps.target_zone_id)?.centerTile;
                if (to != null)
                {
                    (double tx, double ty) = CellOf(god, to.x, to.y);
                    row["tx"] = tx;
                    row["ty"] = ty;
                }
                armies.Add(row);
            }
        }
        JArray battles = SeeBattles(god, true);
        JArray crowns = SeeCrowns(god, true);
        string text = armies.ToString(Newtonsoft.Json.Formatting.None) + battles.ToString(Newtonsoft.Json.Formatting.None) +
                      crowns.ToString(Newtonsoft.Json.Formatting.None);
        if (god.ArmyJson != null && text == god.ArmySeenText) return;
        god.ArmySeenText = text;
        god.ArmySnapshot = new ArmyReport(++god.ArmyStamp, new JObject
        {
            ["ready"] = true, ["at"] = MonthNow(), ["every"] = 0, ["armies"] = armies, ["battles"] = battles, ["crowns"] = crowns,
            ["writs"] = new JArray(), ["orders"] = new JObject()
        });
    }

    private static JObject AdminState(Seat god, float now)
    {
        var state = new JObject
        {
            ["loaded"] = true, ["admin"] = true, ["v"] = Version, ["lang"] = LocalizedTextManager.instance?.language is "cz" or "ch" ? LocalizedTextManager.instance.language : "en",
            ["year"] = Date.getCurrentYear(), ["month"] = Date.getCurrentMonth(), ["speed"] = SpeedPercent, ["slowed"] = Slowed,
            ["paused"] = global::Config.paused, ["page"] = PageVersion(), ["mapStamp"] = god.MapStamp, ["armyStamp"] = god.ArmyStamp,
            ["monthNo"] = MonthNow(), ["code"] = Code, ["limit"] = TerminalPairing.Limit, ["maxLimit"] = TerminalPairing.MaxLimit,
            ["clock"] = WorldClock(now),
            ["actual"] = LaggingSpeedPercent,
            ["admins"] = AdminCount, ["openMode"] = OpenOn,
            ["room"] = new JObject
            {
                ["lobby"] = LobbyEnabled, ["online"] = LobbyOnline, ["open"] = RoomOpen, ["name"] = RoomName ?? "",
                ["auto"] = DefaultRoomName(), ["line"] = LobbyCustom ? "custom" : LineKey
            }
        };
        var seats = new JArray();
        foreach (Seat seat in Seats())
        {
            var row = new JObject { ["key"] = SeatKey(seat), ["name"] = SeatLabel(seat), ["online"] = seat.Watched };
            if (seat.Held && seat.Realm?.data != null)
            {
                row["ruler"] = seat.Who.Name;
                row["rid"] = seat.RulerId.ToString();
                row["realm"] = NameOf(seat.Realm);
                row["kid"] = seat.Realm.getID().ToString();
                row["role"] = Role(seat.Realm);
                row["age"] = Math.Max(0, seat.Who.Age);
                row["cities"] = seat.Realm.cities?.Count ?? 0;
                row["look"] = Look(seat.Who, seat.Realm);
                row["color"] = Hex(RealmMiniMap.KingdomColor(seat.Realm));
            }
            else if (OpenRealmOf(seat) is { } held)
            {
                PersonView head = held.RulerPerson();
                row["ruler"] = head.Exists ? head.Name : "";
                row["rid"] = head.Id.ToString();
                row["realm"] = NameOf(held);
                row["kid"] = held.id.ToString();
                row["role"] = Role(held);
                row["cities"] = held.cities.Count;
                row["look"] = head.Exists ? Look(head, held) : "";
                row["color"] = Hex(RealmMiniMap.KingdomColor(held));
            }
            seats.Add(row);
        }
        state["seats"] = seats;
        // 在世的君主(点图上的国看是谁、哪个席位领着)
        var rulers = new JArray();
        foreach (RulerInfo info in Rulers())
            rulers.Add(new JObject
            {
                ["id"] = info.Id.ToString(), ["kid"] = info.KingdomId.ToString(), ["ruler"] = info.Ruler, ["realm"] = info.Realm, ["kind"] = info.Kind,
                ["cities"] = info.Cities, ["age"] = info.Age, ["taken"] = info.TakenBy, ["tianxia"] = info.Tianxia, ["empire"] = info.Empire
            });
        state["rulers"] = rulers;
        AddPossess(state, god, rulers);
        // 办过的事回的话(网页按编号只提示新的)
        var notes = new JArray();
        foreach (Report note in god.Reports) notes.Add(new JObject { ["id"] = note.Id, ["k"] = note.Kind, ["a"] = note.Text });
        state["notes"] = notes;
        AddSpeed(state, god);
        AddEraLock(state);
        return state;
    }

    // 时代锁定(见 TechnologySystem.EraLock)：眼下锁在哪一档、最先进的文化到了哪一档、各档的名字与这一档的几项科技
    private static void AddEraLock(JObject state)
    {
        state["eraLock"] = TechnologySystem.EraLockTier;
        state["industrial"] = TechnologySystem.IndustrialTier;
        try
        {
            state["eraTop"] = TechnologySystem.TopEraTier();
        }
        catch (Exception)
        {
            // 文化表还没备好：不写
        }
        var eras = new JArray();
        foreach ((int tier, string name) in TechnologySystem.EraChoices())
            eras.Add(new JObject
            {
                ["t"] = tier, ["n"] = name,
                ["s"] = string.Join(LocalizedTextManager.instance?.language is "cz" or "ch" ? "、" : ", ",
                    TechnologySystem.Techs.Where(tech => tech.tier == tier).Take(4).Select(tech => TechnologySystem.GetTechName(tech.id)))
            });
        state["eras"] = eras;
    }

    // 锁定或解除时代：各位在位的君主都收到一条(电脑上终端窗口解除时 god 为空)
    public static void LockEra(int tier) => AdminEraLock(null, tier);

    private static void AdminEraLock(Seat god, int tier)
    {
        if (tier == TechnologySystem.EraLockTier) return;
        TechnologySystem.SetEraLock(tier);
        tier = TechnologySystem.EraLockTier;
        string name = tier > 0 ? TechnologySystem.EraNameOfTier(tier) : "";
        string text = tier <= 0 ? LM.Get("terminal_admin_era_unlock")
            : string.Format(LM.Get(TechnologySystem.EraLockBlocksModern ? "terminal_admin_era_lock_modern" : "terminal_admin_era_lock"), name);
        foreach (Seat seat in Seats())
            if (seat.Held)
            {
                Notify(seat, text);
                // 政令清单里立宪、制度的能办不能办跟着变
                seat.DecreesCache = null;
            }
        if (god != null) AdminNote(god, tier > 0 ? "era_lock" : "era_unlock", name);
        foreach (Seat other in AdminByToken.Values) other.NextState = 0f;
        LogService.LogInfo($"[EmpireCraft][终端] 时代锁定：{(tier > 0 ? name : "解除")}");
    }

    private static string SeatKey(Seat seat)
    {
        if (SeatKeys.TryGetValue(seat.Token, out string key)) return key;
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(Encoding.ASCII.GetBytes("ec-seat:" + seat.Token));
            var text = new StringBuilder(12);
            for (int i = 0; i < 6; i++) text.Append(hash[i].ToString("x2"));
            key = text.ToString();
        }
        return SeatKeys[seat.Token] = key;
    }

    private static Seat SeatOfKey(string key) =>
        string.IsNullOrEmpty(key) ? null : Seats().FirstOrDefault(seat => SeatKey(seat) == key);

    // 回给管理员的话：k 是哪一种(网页照它出字)，a 是要嵌进去的名字或数
    private static Kingdom LiveKingdom(string id)
    {
        if (!long.TryParse(id, out long kid)) return null;
        foreach (Kingdom each in World.world.kingdoms)
            if (each?.data != null && !each.isRekt() && !each.wild && each.getID() == kid) return each;
        return null;
    }

    // 有席位领着的国归那位席位办，管理员不替他下令
    private static bool SeatHolds(Kingdom kingdom)
    {
        foreach (Seat seat in SeatByToken.Values)
            if (seat.Held && seat.Realm == kingdom || kingdom != null && seat.Open.Realm == kingdom.id) return true;
        return false;
    }

    private const int MaxAdminGrant = 1_000_000;

    // 提示里写国名：帝国之主写帝国的名字(同地图卡片)
    private static string AdminRealmName(Kingdom kingdom)
    {
        var court = kingdom?.GetEmpire();
        if (court != null && court.CoreKingdom == kingdom) return TerminalIntel.Strip(EmpireLabel(court));
        return NameOf(kingdom);
    }

    private static void AdminRealmDo(Seat god, string id, string target, string choice)
    {
        Kingdom realm = LiveKingdom(target);
        if (realm == null)
        {
            AdminNote(god, "realm_gone");
            return;
        }
        if (SeatHolds(realm))
        {
            AdminNote(god, "realm_held", AdminRealmName(realm));
            return;
        }
        switch (id)
        {
            case "war":
            {
                Kingdom foe = LiveKingdom(choice);
                if (foe == null || foe == realm || realm.isEnemy(foe))
                {
                    AdminNote(god, "war_fail", AdminRealmName(realm));
                    return;
                }
                // 走开战总入口：够不着、世界法则禁了的照样拦下(见 WarReachPatch)
                War war = World.world.diplomacy.startWar(realm, foe, WarTypeLibrary.normal);
                AdminNote(god, war != null ? "war" : "war_fail", AdminRealmName(realm) + " → " + AdminRealmName(foe));
                break;
            }
            case "peace":
            {
                Kingdom foe = LiveKingdom(choice);
                War found = null;
                if (foe != null)
                    foreach (War war in realm.getWars())
                        if (war?.data != null && !war.hasEnded() &&
                            (war.main_attacker == realm && war.main_defender == foe || war.main_attacker == foe && war.main_defender == realm))
                        {
                            found = war;
                            break;
                        }
                if (found == null)
                {
                    AdminNote(god, "peace_fail", AdminRealmName(realm));
                    return;
                }
                World.world.wars.endWar(found, WarWinner.Peace);
                AdminNote(god, "peace", AdminRealmName(realm) + " · " + AdminRealmName(foe));
                break;
            }
            case "treasury":
            {
                if (!int.TryParse(choice, out int amount) || amount == 0 || Math.Abs(amount) > MaxAdminGrant) return;
                // 抽走的不抽成负数
                if (amount < 0) amount = -(int)Math.Min(-(long)amount, Math.Max(0L, realm.GetTreasuryBalance()));
                if (amount != 0) realm.AddMoney(amount, TreasuryCategory.Other);
                AdminNote(god, "treasury", AdminRealmName(realm) + " " + (amount > 0 ? "+" : "") + amount);
                break;
            }
            case "empire":
            {
                if (realm.IsEmpire() || realm.IsInEmpire() || !EmpireCraftKingdomBehCheckEmpire.CanStartEmpireFormation(realm))
                {
                    AdminNote(god, "empire_fail", AdminRealmName(realm) + " · " + Words(EmpireFormationService.Diagnose(realm)));
                    return;
                }
                // 称帝要君主本人出面：纯数据君主落成，办完并回
                Actor king = KingdomRulerSummon.Take(realm, null, out bool fresh);
                bool crowned = false;
                try
                {
                    crowned = king != null && EmpireCraftPlotsAddition.BecomeEmpireAndStartEnfeoff(king);
                }
                finally
                {
                    if (king != null && !king.isRekt() && king.isAlive()) KingdomRulerSummon.Release(king, fresh);
                }
                AdminNote(god, crowned ? "empire" : "empire_fail", AdminRealmName(realm));
                break;
            }
        }
        RealmFigureCache.TryRemove(realm.getID(), out _);
    }

    private static void AdminCityDo(Seat god, string id, string target, string choice)
    {
        City city = long.TryParse(target, out long cid) ? World.world.cities.get(cid) : null;
        if (city?.data == null || city.isRekt() || city.kingdom == null)
        {
            AdminNote(god, "realm_gone");
            return;
        }
        if (SeatHolds(city.kingdom))
        {
            AdminNote(god, "realm_held", AdminRealmName(city.kingdom));
            return;
        }
        string name = city.GetCityName();
        switch (id)
        {
            case "city_calm":
            {
                if (!int.TryParse(choice, out int delta) || delta == 0 || Math.Abs(delta) > 50) return;
                CityStabilityData state = CityStabilitySystem.State(city);
                if (state == null) return;
                // 推一把：月结照旧往本该有的数上漂
                state.stability = CityStabilityRules.Clamp(state.stability + delta);
                AdminNote(god, "city_calm", name + " " + (delta > 0 ? "+" : "") + delta);
                break;
            }
            case "city_give":
            {
                Kingdom to = LiveKingdom(choice);
                // 都城不划(原版换都城的路子太多，划走国都容易把国弄坏)
                if (to == null || to == city.kingdom || city == city.kingdom.capital)
                {
                    AdminNote(god, "city_give_fail", name);
                    return;
                }
                string from = AdminRealmName(city.kingdom);
                city.joinAnotherKingdom(to);
                AdminNote(god, city.kingdom == to ? "city_give" : "city_give_fail",
                    city.kingdom == to ? name + " · " + from + " → " + AdminRealmName(to) : name);
                break;
            }
            case "city_levy":
            {
                // 不出国库、不占手动组建的名额，就地按手动组建的规模成军
                CorpsData corps = CorpsSystem.Enabled
                    ? CorpsSystem.RaiseStanding(city.kingdom, city, CorpsSystem.ManualSize(city.kingdom, city))
                    : null;
                AdminNote(god, corps != null ? "city_levy" : "city_levy_fail",
                    corps != null ? name + " · " + CorpsSystem.ShortStrength(corps.strength) : name);
                break;
            }
        }
        foreach (string key in CityCardCache.Keys.Where(key => key.StartsWith(god.Token + ":", StringComparison.Ordinal)).ToList())
            CityCardCache.TryRemove(key, out _);
    }

    private static void AdminNote(Seat god, string kind, string about = "")
    {
        god.Reports.Add(new Report { Id = ++_seq, Kind = kind, Text = about ?? "" });
        if (god.Reports.Count > MaxAdminNotes) god.Reports.RemoveRange(0, god.Reports.Count - MaxAdminNotes);
        god.NextState = 0f;
    }

    // ───────── 管理员下的令(主线程) ─────────
    private static void AdminDo(Seat god, string id, string target, string choice)
    {
        if (!AdminByToken.ContainsKey(god.Token)) return;
        if (id == "war" || id == "peace" || id == "treasury" || id == "empire")
        {
            AdminRealmDo(god, id, target, choice);
            return;
        }
        if (id.StartsWith("city_", StringComparison.Ordinal))
        {
            AdminCityDo(god, id, target, choice);
            return;
        }
        switch (id)
        {
            case "kick":
            {
                Seat seat = SeatOfKey(target);
                if (seat == null)
                {
                    AdminNote(god, "gone");
                    return;
                }
                string label = SeatLabel(seat);
                Remove(seat);
                SeatKeys.Remove(seat.Token);
                AdminNote(god, "kicked", label);
                break;
            }
            case "recall":
            {
                Seat seat = SeatOfKey(target);
                if (seat == null)
                {
                    AdminNote(god, "gone");
                    return;
                }
                if (!seat.Held) return;
                string who = seat.Who.Name;
                Assign(seat, -1);
                // 手机上写明是收回的(不是驾崩、失位)；人还在位，身后去向那一串(子孙、新君)不给
                seat.VacantReason = "recalled";
                ForgetLegacy(seat);
                seat.NextState = 0f;
                AdminNote(god, "recalled", SeatLabel(seat) + " · " + who);
                break;
            }
            case "speed":
            {
                if (!int.TryParse(choice, out int percent) || percent < 1 || percent > MaxSpeedPercent) return;
                AdminSpeed(percent);
                AdminNote(god, "speed", percent.ToString());
                break;
            }
            case "pause":
            {
                bool on = choice == "on";
                if (global::Config.paused != on)
                {
                    global::Config.paused = on;
                    // 电脑前的人也看得到是怎么停的、怎么走的(同原版的暂停键)
                    WorldTip.instance?.setText(on ? "game_paused" : "game_unpaused");
                }
                foreach (Seat seat in SeatByToken.Values) seat.NextState = 0f;
                AdminNote(god, on ? "paused" : "resumed");
                break;
            }
            case "new_code":
                Pairing.NewCodeNow();
                AdminNote(god, "new_code");
                break;
            case "room_open":
            {
                bool open = choice == "on";
                EmpireCraft.Scripts.UI.Windows.ModSettingsWindow.SetSwitch("terminal_room_open_toggle", open);
                RoomOpen = open;
                AdminNote(god, open ? "room_open" : "room_private");
                break;
            }
            // 开盘模式(见 TerminalHost.Open)：独立服务器没有终端窗口，只能从这里开
            case "open_mode":
            {
                bool on = choice == "on";
                EmpireCraft.Scripts.UI.Windows.ModSettingsWindow.SetSwitch("terminal_open_mode_toggle", on);
                OpenWanted = on;
                AdminNote(god, on ? "open_mode_on" : "open_mode_off");
                break;
            }
            case "room_name":
            {
                string name = CleanRoomName(choice);
                EmpireCraft.Scripts.UI.Windows.ModSettingsWindow.SetText("Terminal_Room_Name_Text", name);
                RoomName = name;
                AdminNote(god, "room_name", name.Length > 0 ? name : DefaultRoomName());
                break;
            }
            case "seat_limit":
            {
                if (!int.TryParse(choice, out int limit) || limit < 1 || limit > TerminalPairing.MaxLimit) return;
                EmpireCraft.Scripts.UI.Windows.ModSettingsWindow.SetText("Terminal_Max_Seats_Text", limit.ToString());
                TerminalPairing.Limit = limit;
                AdminNote(god, "seat_limit", limit.ToString());
                break;
            }
            case "era_lock":
            {
                // 0 = 解除；锁定跟着存档走，世界没读好时不办
                if (!WorldReady() || !int.TryParse(choice, out int tier) || tier < 0 || tier > TechnologySystem.MaxEraTier) return;
                AdminEraLock(god, tier);
                break;
            }
        }
        foreach (Seat other in AdminByToken.Values) other.NextState = 0f;
        EmpireCraft.Scripts.UI.Windows.TerminalWindow.RefreshIfOpen();
    }

    // 直接定世界流速(不经流速之议)：正在议的当场作罢，各位在位的君主都收到一条
    private static void AdminSpeed(int percent)
    {
        bool voided = _vote != null;
        _vote = null;
        SpeedPercent = percent;
        try
        {
            EmpireCraft.Scripts.UI.Windows.ModSettingsWindow.SetText("Terminal_Speed_Text", percent.ToString());
        }
        catch (Exception)
        {
            // 设置没存上：这一局照改后的走
        }
        string text = string.Format(LM.Get(voided ? "terminal_admin_speed_void" : "terminal_admin_speed"), SpeedTimes(percent));
        foreach (Seat seat in Seats())
            if (seat.Held) Notify(seat, text);
        TouchAll();
    }

    private static string CleanRoomName(string text)
    {
        var clean = new StringBuilder();
        foreach (char c in (text ?? "").Trim())
            if (!char.IsControl(c) && c != '<' && c != '>' && clean.Length < MaxRoomName) clean.Append(c);
        return clean.ToString().Trim();
    }
}
