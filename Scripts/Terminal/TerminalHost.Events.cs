using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 事件抉择(用户 2026-12-10 选的君主玩法第二批"事件抉择：灾异、边报、宫闱、祥瑞等，每件两三个选项，结果接到真机制上"；
// 2026-12-10 "然后做事件抉择")：
//   · 领着君主的席位每季约一半机会来一件事，事由取自游戏里眼下真有的情形：本国某城遭灾(DisasterSystem)、缺粮、民心低落，
//     本国在打仗(边报，挑接敌的城)，帝国吏治、兼并两项积弊重(MaladySystem)，宫闱干政，天象示警、祥瑞；同一种事一年至多一回；
//   · 每件三个选项，写明花多少、得失如何，选了当场落到真机制上：国库(AddMoney/SubMoney)、国家粮仓(GranarySystem.Relieve)、
//     各城民心(CityStabilitySystem.State)、饥民起义(LandEconomySystem.StartFamineRebellion)、组建新军(CorpsSystem.RaiseManual)、
//     各军组织度、积弊(MaladySystem.Relieve/Aggravate)、大赦(EmpireLawSystem.GrantAmnesty)、各派圣眷怨望(CourtSystem.AdjustFaction)、君主名望；
//   · 半年不决按最后一项(多是"不理")办，逾期也算选了。
// 数值都是我定的，写在本文件的常量里。事件不进存档(读档后重新起)，同类事的冷却跟着世界清空
public static partial class TerminalHost
{
    internal sealed class RulerEvent
    {
        public string Kind;
        public long CityId = -1;
        public string Arg;
        public int Since;
        // 朝堂之事(丁忧、死谏伏阙，见 QingyiSystem)：那件事起的时刻，用来认它还在不在
        public double Affair = -1d;
    }

    private const float EventChance = 0.55f;
    private const int EventCooldownMonths = 12, EventExpireMonths = 6;
    private static readonly Dictionary<(long realm, string kind), int> EventCooldown = new();

    private static readonly Dictionary<string, string[]> EventOptions = new()
    {
        ["disaster"] = new[] { "grain", "silver", "leave" },
        ["famine"] = new[] { "grain", "remit", "leave" },
        ["unrest"] = new[] { "envoy", "suppress", "remit" },
        ["border"] = new[] { "reinforce", "feast", "fortify" },
        ["graft"] = new[] { "punish", "fine", "cover" },
        ["annex"] = new[] { "survey", "curb", "leave" },
        ["palace"] = new[] { "execute", "exile", "favor" },
        ["omen_bad"] = new[] { "edict", "rites", "ignore" },
        ["omen_good"] = new[] { "amnesty", "record", "dismiss" },
        // 朝堂之事：选项与 QingyiSystem 的一致，最后一项是半年不定时的办法
        ["court_mourning"] = QingyiSystem.MourningOptions,
        ["court_sijian"] = QingyiSystem.RemonstranceOptions,
        ["court_fuque"] = QingyiSystem.RemonstranceOptions,
        ["court_diary"] = QingyiSystem.DiaryOptions,
        ["court_wenziyu"] = QingyiSystem.WenziyuOptions,
        ["court_zhishi"] = QingyiSystem.ZhishiOptions,
        ["court_qifu"] = QingyiSystem.QifuOptions,
        ["court_mizhe_open"] = QingyiSystem.MizheOpenOptions,
        ["court_mizhe_leak"] = QingyiSystem.MizheLeakOptions
    };

    private static readonly Dictionary<string, string> EventIcons = new()
    {
        ["grain"] = "x_village", ["silver"] = "k_treasury", ["leave"] = "i_return", ["remit"] = "tk_money", ["envoy"] = "x_minister",
        ["suppress"] = "k_army", ["reinforce"] = "i_recruit", ["feast"] = "k_treasury", ["fortify"] = "x_barracks", ["punish"] = "g_law",
        ["fine"] = "tk_money", ["cover"] = "i_return", ["survey"] = "x_village", ["curb"] = "g_law", ["execute"] = "i_dead", ["exile"] = "i_return",
        ["favor"] = "g_palace", ["edict"] = "a_history", ["rites"] = "x_temple", ["ignore"] = "i_return", ["amnesty"] = "g_law",
        ["record"] = "a_history", ["dismiss"] = "x_edify",
        ["duoqing"] = "x_minister", ["duoqing_rites"] = "x_temple", ["grant"] = "i_return", ["yield"] = "a_history", ["flog"] = "i_dead",
        ["shelve"] = "i_return", ["rewrite"] = "a_history", ["kill_historian"] = "i_dead", ["respect"] = "x_edify", ["purge"] = "g_law",
        ["punish_one"] = "i_dead", ["drop_case"] = "i_return", ["keep"] = "x_minister", ["grant_gold"] = "k_treasury", ["retire"] = "i_return", ["recall"] = "i_title",
        ["consult"] = "a_history", ["adopt"] = "g_spy", ["investigate"] = "g_law", ["abolish"] = "i_return", ["no_recall"] = "i_return", ["reject_mizhe"] = "i_return", ["let_be"] = "i_return"
    };

    private static int CityCount(Kingdom realm) => Math.Max(1, realm?.cities?.Count ?? 1);

    // 花费按国家大小：每城若干
    private static int EventCost(Kingdom realm, string kind, string option) => option switch
    {
        "silver" => 120 * CityCount(realm),
        "remit" => 160 * CityCount(realm),
        "envoy" => 60 * CityCount(realm),
        "grant_gold" => 60 * CityCount(realm),
        "feast" => 80 * CityCount(realm),
        "survey" => 100 * CityCount(realm),
        "rites" => 60 * CityCount(realm),
        "amnesty" => 40 * CityCount(realm),
        "duoqing_rites" => QingyiSystem.Cost(realm?.GetEmpire(), option),
        _ => 0
    };

    // ───────── 每季起一件 ─────────
    private static void RunEvents(Seat seat)
    {
        Kingdom realm = seat.Realm;
        if (!seat.Held || realm?.data == null || !IsSeatRuler(seat, realm.RulerPerson())) return;
        int now = MonthNow();
        // 朝堂之事(丁忧要不要夺情、死谏伏阙怎么处置)：手头没有别的事就先递上来
        Empire court = realm.GetEmpire();
        if (seat.Event == null && court != null && court.CoreKingdom == realm && QingyiSystem.Pending(court) is CourtAffair affair)
        {
            seat.Event = new RulerEvent { Kind = "court_" + affair.kind, Arg = QingyiSystem.Describe(court, affair), Since = now, Affair = affair.since };
            Notify(seat, string.Format(LM.Get("terminal_event_new"), EventTitle(seat, seat.Event)), "court");
            return;
        }
        if (seat.Event != null)
        {
            if (!EventValid(realm, seat.Event)) seat.Event = null;
            else if (now - seat.Event.Since >= EventExpireMonths)
            {
                string[] options = EventOptions[seat.Event.Kind];
                ResolveEvent(seat, options[options.Length - 1], true);
            }
            return;
        }
        if (seat.EventNext == int.MinValue) seat.EventNext = now + 1;
        if (now < seat.EventNext) return;
        seat.EventNext = now + 3;
        if (UnityEngine.Random.value > EventChance) return;
        RulerEvent picked = PickEvent(realm, now);
        if (picked == null) return;
        seat.Event = picked;
        EventCooldown[(realm.id, picked.Kind)] = now;
        Notify(seat, string.Format(LM.Get("terminal_event_new"), EventTitle(seat, picked)), "court");
    }

    private static bool Cooling(Kingdom realm, string kind, int now) =>
        EventCooldown.TryGetValue((realm.id, kind), out int at) && now - at < EventCooldownMonths;

    private static RulerEvent PickEvent(Kingdom realm, int now)
    {
        var pool = new List<(RulerEvent ev, float weight)>();
        void Add(string kind, float weight, City city = null, string arg = null)
        {
            if (Cooling(realm, kind, now)) return;
            pool.Add((new RulerEvent { Kind = kind, CityId = city?.data?.id ?? -1L, Arg = arg, Since = now }, weight));
        }
        List<City> cities = realm.cities?.Where(city => city?.data != null && !city.isRekt()).ToList() ?? new List<City>();
        City struck = cities.Where(DisasterSystem.Active).OrderByDescending(DisasterSystem.RecentLevel).FirstOrDefault();
        if (struck != null) Add("disaster", 3f, struck, DisasterSystem.KindName(struck));
        City hungry = cities.FirstOrDefault(city => CityPopulationSystem.Get(city)?.last_food_shortage > 0f);
        if (hungry != null && hungry != struck) Add("famine", 2.5f, hungry);
        City restless = cities.Select(city => (city, stability: CityStabilitySystem.State(city)?.stability ?? 50f))
            .Where(pair => pair.stability < 30f).OrderBy(pair => pair.stability).Select(pair => pair.city).FirstOrDefault();
        if (restless != null) Add("unrest", 2f, restless);
        if (CorpsSystem.IsAtWar(realm))
        {
            City front = cities.FirstOrDefault(city => city.neighbours_cities.Any(other => other?.kingdom != null && other.kingdom != realm &&
                                                                                                   realm.isEnemy(other.kingdom)));
            if (front != null)
            {
                Kingdom enemy = front.neighbours_cities.Select(other => other?.kingdom).First(other => other != null && other != realm && realm.isEnemy(other));
                Add("border", 2.5f, front, NameOf(enemy));
            }
        }
        Empire empire = realm.GetEmpire();
        bool mine = empire != null && empire.CoreKingdom == realm;
        if (mine && MaladySystem.Applies(empire))
        {
            if (MaladySystem.Get(empire, MaladySystem.Graft) >= 40f) Add("graft", 1.5f);
            if (MaladySystem.Get(empire, MaladySystem.Annexation) >= 40f) Add("annex", 1.5f);
            Add("palace", 0.7f);
        }
        Add("omen_bad", 0.6f);
        if (struck == null && !CorpsSystem.IsAtWar(realm)) Add("omen_good", 0.8f);
        if (pool.Count == 0) return null;
        float total = pool.Sum(pair => pair.weight), roll = UnityEngine.Random.value * total;
        foreach ((RulerEvent ev, float weight) in pool)
        {
            roll -= weight;
            if (roll <= 0f) return ev;
        }
        return pool[pool.Count - 1].ev;
    }

    private static City EventCity(RulerEvent ev) => ev.CityId >= 0 && World.world.cities.get(ev.CityId) is City city && city.data != null && !city.isRekt() ? city : null;

    // 事由还在不在：城丢了的作废
    private static bool EventValid(Kingdom realm, RulerEvent ev) =>
        ev.Affair >= 0d
            ? QingyiSystem.Pending(realm.GetEmpire()) is CourtAffair affair && affair.since == ev.Affair
            : ev.CityId < 0 || EventCity(ev) is City city && city.kingdom == realm;

    // 朝堂之事的叫法按本朝文化(见 CourtCustoms)；别的事照原文
    private static string EventTitle(Seat seat, RulerEvent ev) => EvText(seat, "terminal_event_" + ev.Kind);

    private static string EvText(Seat seat, string key) => CourtCustoms.Text(key, seat?.Realm?.GetEmpire());

    // ───────── 选了 ─────────
    private static bool EventDecree(Seat seat, string id, string choice)
    {
        if (id != "event:choose") return false;
        if (seat.Event == null || choice == null || !EventOptions[seat.Event.Kind].Contains(choice)) return true;
        ResolveEvent(seat, choice, false);
        seat.NextState = 0f;
        return true;
    }

    private static void ResolveEvent(Seat seat, string option, bool lapsed)
    {
        RulerEvent ev = seat.Event;
        seat.Event = null;
        Kingdom realm = seat.Realm;
        if (ev == null || realm?.data == null) return;
        City city = EventCity(ev);
        PersonView ruler = realm.RulerPerson();
        Empire empire = realm.GetEmpire();
        if (empire != null && empire.CoreKingdom != realm) empire = null;
        int cost = EventCost(realm, ev.Kind, option);
        if (cost > 0 && realm.GetMoney() < cost)
        {
            // 国库不够：只能按最后一项办
            if (!lapsed)
            {
                Notify(seat, LM.Get("terminal_event_poor"), "court");
                seat.Event = ev;
                return;
            }
            cost = 0;
        }
        if (cost > 0) realm.SubMoney(cost, option is "rites" or "duoqing_rites" ? TreasuryCategory.Rites : TreasuryCategory.Welfare);
        string cityName = city?.GetCityName() ?? "";
        string result;
        switch (option)
        {
            case "grain":
            {
                float got = city != null ? GranarySystem.Relieve(city, 400f) : 0f;
                if (got >= 1f)
                {
                    Stab(city, 12f);
                    ruler.AddRenown(5);
                    result = string.Format(LM.Get("terminal_event_r_grain"), cityName, Mathf.RoundToInt(got));
                }
                else
                {
                    Stab(city, 3f);
                    result = string.Format(LM.Get("terminal_event_r_grain_empty"), cityName);
                }
                break;
            }
            case "silver":
                Stab(city, 10f);
                ruler.AddRenown(5);
                result = string.Format(LM.Get("terminal_event_r_silver"), cityName, cost);
                break;
            case "remit":
                if (city != null) Stab(city, 18f);
                else foreach (City c in realm.cities) Stab(c, 5f);
                ruler.AddRenown(6);
                result = string.Format(LM.Get("terminal_event_r_remit"), cityName, cost);
                break;
            case "envoy":
                Stab(city, 12f);
                result = string.Format(LM.Get("terminal_event_r_envoy"), cityName);
                break;
            case "suppress":
            {
                Stab(city, 6f);
                CityStabilityData state = city != null ? CityStabilitySystem.State(city) : null;
                if (state != null) state.fear = Mathf.Min(100f, state.fear + 10f);
                ruler.AddRenown(-3);
                result = string.Format(LM.Get("terminal_event_r_suppress"), cityName);
                break;
            }
            case "leave" when ev.Kind is "disaster" or "famine":
            {
                Stab(city, -8f);
                Kingdom rebel = city != null && UnityEngine.Random.value < 0.35f ? LandEconomySystem.StartFamineRebellion(city, 1, ev.Kind == "disaster") : null;
                result = string.Format(LM.Get(rebel != null ? "terminal_event_r_leave_rebel" : "terminal_event_r_leave"), cityName);
                break;
            }
            case "reinforce":
            {
                CorpsData raised = city != null ? CorpsSystem.RaiseManual(realm, city, fromTreasury: true) : null;
                result = raised != null
                    ? string.Format(LM.Get("terminal_event_r_reinforce"), cityName, Mathf.RoundToInt(raised.strength))
                    : string.Format(LM.Get("terminal_event_r_reinforce_fail"), CorpsSystem.LastManualFailure ?? "");
                break;
            }
            case "feast":
                foreach (CorpsData corps in CorpsSystem.Of(realm)) corps.org = Mathf.Min(100f, corps.org + 10f);
                result = LM.Get("terminal_event_r_feast");
                break;
            case "fortify":
            {
                Stab(city, -5f);
                CityStabilityData state = city != null ? CityStabilitySystem.State(city) : null;
                if (state != null) state.fear = Mathf.Min(100f, state.fear + 5f);
                foreach (CorpsData corps in CorpsSystem.Of(realm).Where(corps => corps.task == "defend")) corps.entrench = Mathf.Min(0.3f, corps.entrench + 0.1f);
                result = string.Format(LM.Get("terminal_event_r_fortify"), cityName);
                break;
            }
            case "punish":
            {
                Malady(empire, MaladySystem.Graft, -10f);
                int recovered = 50 * CityCount(realm);
                realm.AddMoney(recovered, TreasuryCategory.RecoveredFunds);
                Factions(empire, "grievance", 5f);
                result = string.Format(LM.Get("terminal_event_r_punish"), recovered);
                break;
            }
            case "fine":
                Malady(empire, MaladySystem.Graft, -3f);
                result = LM.Get("terminal_event_r_fine");
                break;
            case "cover":
                Malady(empire, MaladySystem.Graft, 6f);
                Factions(empire, "favor", 3f);
                result = LM.Get("terminal_event_r_cover");
                QingyiSystem.Record(empire, "court_diary_cover");
                break;
            case "survey":
                Malady(empire, MaladySystem.Annexation, -10f);
                Factions(empire, "grievance", 6f);
                result = LM.Get("terminal_event_r_survey");
                break;
            case "curb":
                Malady(empire, MaladySystem.Annexation, -4f);
                ruler.AddRenown(5);
                result = LM.Get("terminal_event_r_curb");
                break;
            case "leave":
                Malady(empire, MaladySystem.Annexation, 5f);
                result = LM.Get("terminal_event_r_annex_leave");
                break;
            case "execute":
                Malady(empire, MaladySystem.Factionalism, -4f);
                ruler.AddRenown(5);
                result = LM.Get("terminal_event_r_execute");
                break;
            case "exile":
                Malady(empire, MaladySystem.Factionalism, -2f);
                result = LM.Get("terminal_event_r_exile");
                break;
            case "favor":
                Malady(empire, MaladySystem.Graft, 4f);
                ruler.AddRenown(-5);
                result = LM.Get("terminal_event_r_favor");
                QingyiSystem.Record(empire, "court_diary_favor");
                break;
            case "edict":
                ruler.AddRenown(-5);
                Factions(empire, "grievance", -6f);
                foreach (City c in realm.cities) Stab(c, 2f);
                result = LM.Get("terminal_event_r_edict");
                break;
            case "rites":
                foreach (City c in realm.cities) Stab(c, 3f);
                ruler.AddRenown(3);
                result = string.Format(LM.Get("terminal_event_r_rites"), cost);
                break;
            case "ignore":
                Factions(empire, "grievance", 4f);
                result = LM.Get("terminal_event_r_ignore");
                QingyiSystem.Record(empire, "court_diary_ignore");
                break;
            case "amnesty":
            {
                bool done = EmpireLawSystem.GrantAmnesty(realm, "law_amnesty_reason_grace");
                foreach (City c in realm.cities) Stab(c, 4f);
                ruler.AddRenown(5);
                result = LM.Get(done ? "terminal_event_r_amnesty" : "terminal_event_r_amnesty_soon");
                break;
            }
            case "record":
                ruler.AddRenown(10);
                result = LM.Get("terminal_event_r_record");
                break;
            case "duoqing":
            case "duoqing_rites":
            case "grant":
            case "yield":
            case "flog":
            case "shelve":
            case "rewrite":
            case "kill_historian":
            case "respect":
            case "purge":
            case "punish_one":
            case "drop_case":
            case "keep":
            case "grant_gold":
            case "retire":
            case "recall":
            case "consult":
            case "adopt":
            case "investigate":
            case "abolish":
            case "no_recall":
            case "reject_mizhe":
            case "let_be":
                result = QingyiSystem.Resolve(realm.GetEmpire(), option, true) ?? LM.Get("terminal_event_r_gone");
                break;
            default: // dismiss
                Factions(empire, "favor", 3f);
                ruler.AddRenown(3);
                result = LM.Get("terminal_event_r_dismiss");
                break;
        }
        string text = (lapsed ? LM.Get("terminal_event_lapsed") : "") + EventTitle(seat, ev) + LM.Get("punct_colon") + result;
        seat.EventLog.Insert(0, Date.getCurrentYear() + "·" + Date.getCurrentMonth() + " " + text);
        if (seat.EventLog.Count > 8) seat.EventLog.RemoveRange(8, seat.EventLog.Count - 8);
        Notify(seat, text, "court");
        EventMerit(seat, option, ev.Kind, EventTitle(seat, ev) + LM.Get("punct_colon") + EvText(seat, "terminal_event_o_" + (option == "leave" && ev.Kind == "annex" ? "annex_leave" : option)));
    }

    private static void Stab(City city, float delta)
    {
        CityStabilityData state = city != null ? CityStabilitySystem.State(city) : null;
        if (state != null) state.stability = Mathf.Clamp(state.stability + delta, 0f, 100f);
    }

    private static void Malady(Empire empire, string key, float delta)
    {
        if (empire == null || !MaladySystem.Applies(empire)) return;
        if (delta < 0f) MaladySystem.Relieve(empire, key, -delta);
        else MaladySystem.Aggravate(empire, key, delta);
    }

    private static void Factions(Empire empire, string field, float delta)
    {
        if (empire == null || !CourtSystem.Applies(empire)) return;
        foreach (FixedFaction faction in CourtSystem.Factions(empire)) CourtSystem.AdjustFaction(empire, faction, field, delta);
    }

    // ───────── 给手机：与皇子大事同一种卡(标题、缘由、选项写得失) ─────────
    private static JObject EventJson(Seat seat)
    {
        RulerEvent ev = seat.Event;
        var json = new JObject { ["log"] = new JArray(seat.EventLog.Cast<object>().ToArray()) };
        if (ev == null || seat.Realm == null) return json;
        Kingdom realm = seat.Realm;
        City city = EventCity(ev);
        string cityName = city?.GetCityName() ?? "";
        var options = new JArray();
        string[] keys = EventOptions[ev.Kind];
        for (int i = 0; i < keys.Length; i++)
        {
            string key = keys[i];
            int cost = EventCost(realm, ev.Kind, key);
            string label = key == "leave" && ev.Kind == "annex" ? "terminal_event_o_annex_leave" : "terminal_event_o_" + key;
            options.Add(new JObject
            {
                ["key"] = key, ["icon"] = EventIcons[key], ["label"] = EvText(seat, label), ["sub"] = EvText(seat, label + "_sub"),
                ["odds"] = cost > 0 ? "−" + cost : LM.Get(i == keys.Length - 1 ? "terminal_event_default" : "terminal_prince_safe"),
                ["tone"] = cost > realm.GetMoney() ? "r" : i == keys.Length - 1 ? "r" : cost > 0 ? "y" : "g", ["off"] = cost > realm.GetMoney()
            });
        }
        json["event"] = new JObject
        {
            ["kind"] = ev.Kind, ["title"] = EventTitle(seat, ev),
            ["text"] = string.Format(EvText(seat, "terminal_event_" + ev.Kind + "_text"), cityName, ev.Arg ?? ""),
            ["left"] = Math.Max(0, EventExpireMonths - (MonthNow() - ev.Since)), ["options"] = options
        };
        return json;
    }
}
