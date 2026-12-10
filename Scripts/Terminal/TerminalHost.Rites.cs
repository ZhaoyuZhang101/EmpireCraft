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

// 大兴与典礼(用户 2026-12-10 选的君主玩法第五批"大兴与典礼：巡游、封禅、修陵、开科、大赦、祭祀"；2026-12-10 "然后做大兴与典礼")：
//   · 典礼(当场办，各有冷却，按国记)：
//       封禅——帝国、受了天命或在开国气象里(同朝议封禅 TempFac_封禅 的条件)，五十年一次：法统 +8、名望 +50，全境工役(大兴土木)、农民怨气 +3；
//       郊祀——三年一次：法统 +3(王国名望 +10)，一成大吉再 +2；
//       恩科——帝国有科举、新君三年内、科场太平、国库够(KejuSystem.GraceOpen)：照游戏的恩科办(HoldGrace)；
//       大赦——一年一次(EmpireLawSystem.GrantAmnesty)：各城民心 +4、名望 +5；
//       巡狩——五年一次：民心最低的五座城 +8、名望 +15，记工役，体魄 −5(TerminalHost.Palace)。微服私访另在亲征私访里(TerminalHost.Journey)；
//   · 大兴(一次只兴一项，开工先付一半，余下逐年付；国库付不出那年停工、农民怨气 +2)：
//       修陵五年(开工记大兴土木)：告成名望 +80；营建宫室四年：告成名望 +40、法统 +2，吏治积弊 +3；
//       兴修水利三年：告成户口最多的八城各存粮入库、民心 +6，农民怨气 −6、地主 −2；中途罢役白花已付的钱、记一过。
//   · 都记史(EventRecorder)、记功过(TerminalHost.Ambition)。数值都是我定的，写在本文件的常量里
public sealed class RitesRecord
{
    public long id;
    public Dictionary<string, int> last = new();
    public string project = "";
    public int projectStart, projectDone, projectPaid = int.MinValue, projectStalls;
    public long projectCost;
    public List<string> log = new();
}

public static class RitesBook
{
    public static readonly Dictionary<long, RitesRecord> Records = new();

    public static void ResetWorldState() => Records.Clear();

    public static List<RitesRecord> Save() => Records.Values.ToList();

    public static void Load(List<RitesRecord> saved)
    {
        Records.Clear();
        if (saved == null) return;
        foreach (RitesRecord record in saved)
            if (record != null && record.id > 0) Records[record.id] = record;
    }
}

public static partial class TerminalHost
{
    private static readonly string[] Ceremonies = { "fengshan", "suburb", "grace", "amnesty", "progress" };
    private static readonly string[] Works = { "tomb", "palace", "water" };
    private static readonly Dictionary<string, int> CeremonyCooldown = new() { ["fengshan"] = 50, ["suburb"] = 3, ["grace"] = 0, ["amnesty"] = 1, ["progress"] = 5 };
    private static readonly Dictionary<string, int> CeremonyCostPerCity = new() { ["fengshan"] = 300, ["suburb"] = 100, ["grace"] = 0, ["amnesty"] = 40, ["progress"] = 150 };
    private static readonly Dictionary<string, int> WorkYears = new() { ["tomb"] = 5, ["palace"] = 4, ["water"] = 3 };
    private static readonly Dictionary<string, int> WorkCostPerCity = new() { ["tomb"] = 600, ["palace"] = 500, ["water"] = 300 };
    private static readonly Dictionary<string, string> RitesIcons = new()
    {
        ["fengshan"] = "k_mandate", ["suburb"] = "x_temple", ["grace"] = "x_edify", ["amnesty"] = "g_law", ["progress"] = "i_tour",
        ["tomb"] = "i_dead", ["palace"] = "x_palace", ["water"] = "x_village"
    };

    private static RitesRecord RitesOf(Seat seat)
    {
        if (!seat.Held || seat.Realm?.data == null || !IsSeatRuler(seat, seat.Realm.RulerPerson())) return null;
        long id = seat.Realm.id;
        if (!RitesBook.Records.TryGetValue(id, out RitesRecord record)) RitesBook.Records[id] = record = new RitesRecord { id = id };
        return record;
    }

    private static void RitesLog(RitesRecord record, string text)
    {
        record.log.Insert(0, Date.getCurrentYear() + "·" + Date.getCurrentMonth() + " " + text);
        if (record.log.Count > 10) record.log.RemoveRange(10, record.log.Count - 10);
    }

    private static int RitesCost(Kingdom realm, string key) =>
        (CeremonyCostPerCity.TryGetValue(key, out int a) ? a : WorkCostPerCity.TryGetValue(key, out int b) ? b : 0) * CityCount(realm);

    // 还要等几年(0 = 可办)
    private static int RitesWait(RitesRecord record, string key)
    {
        int cooldown = CeremonyCooldown.TryGetValue(key, out int c) ? c : 0;
        if (cooldown <= 0 || !record.last.TryGetValue(key, out int at)) return 0;
        return Math.Max(0, at + cooldown - Date.getCurrentYear());
    }

    // 办不成的缘由(空 = 可办)
    private static string RitesBlock(Seat seat, RitesRecord record, string key)
    {
        Kingdom realm = seat.Realm;
        Empire empire = OwnEmpire(seat);
        int wait = RitesWait(record, key);
        if (wait > 0) return string.Format(LM.Get("terminal_rites_wait"), wait);
        switch (key)
        {
            case "fengshan":
                if (empire == null) return LM.Get("terminal_rites_need_emperor");
                if (!realm.RulerPerson().Adult || TianxiaSystem.MandateOf(realm) == null && !UnificationSystem.InGrace(realm))
                    return LM.Get("terminal_rites_need_mandate");
                break;
            case "grace":
                if (empire == null || !KejuSystem.HasKeju(empire)) return LM.Get("terminal_rites_need_keju");
                if (!KejuSystem.GraceOpen(empire)) return LM.Get("terminal_rites_grace_closed");
                break;
            case "tomb" or "palace" or "water":
                if (!string.IsNullOrEmpty(record.project)) return LM.Get("terminal_rites_busy");
                if (realm.GetMoney() < RitesCost(realm, key) / 2) return LM.Get("terminal_event_poor");
                return null;
        }
        if (realm.GetMoney() < RitesCost(realm, key)) return LM.Get("terminal_event_poor");
        return null;
    }

    private static void RitesMerit(Seat seat, int pts, string text) => Merit(AmbitionOf(seat), pts, text);

    private static void RitesHistory(Seat seat, string text)
    {
        Empire empire = OwnEmpire(seat);
        if (empire != null) EventRecorder.Record(empire, text, seat.Realm.RulerPerson());
        else EventRecorder.Record(seat.Realm, text, seat.Realm.RulerPerson());
    }

    // ───────── 下旨 ─────────
    private static bool RitesDecree(Seat seat, string id, string choice)
    {
        if (id != "rites:hold" && id != "rites:stop") return false;
        RitesRecord record = RitesOf(seat);
        if (record == null) return true;
        Kingdom realm = seat.Realm;
        Empire empire = OwnEmpire(seat);
        PersonView ruler = realm.RulerPerson();
        string name = ruler.Name;
        if (id == "rites:stop")
        {
            if (string.IsNullOrEmpty(record.project)) return true;
            string stopped = string.Format(LM.Get("terminal_rites_l_stop"), LM.Get("terminal_rites_" + record.project));
            RitesMerit(seat, -5, stopped);
            RitesLog(record, stopped);
            record.project = "";
            Notify(seat, stopped, "court");
            seat.NextState = 0f;
            return true;
        }
        if (choice == null || !Ceremonies.Contains(choice) && !Works.Contains(choice) || RitesBlock(seat, record, choice) != null) return true;
        int cost = RitesCost(realm, choice);
        string text;
        if (Works.Contains(choice))
        {
            int first = cost / 2;
            realm.SubMoney(first, TreasuryCategory.Construction);
            record.project = choice;
            record.projectStart = Date.getCurrentYear();
            record.projectDone = 0;
            record.projectPaid = Date.getCurrentYear();
            record.projectCost = cost;
            record.projectStalls = 0;
            if (choice == "water") CorveeSystem.Add(realm, 8 * CorveeSystem.IrrigationPerCity, false);
            else CorveeSystem.AddPerCity(realm, choice == "tomb" ? 0.3f : 0.2f, true);
            text = string.Format(LM.Get("terminal_rites_l_start"), name, LM.Get("terminal_rites_" + choice), first);
            RitesHistory(seat, text);
        }
        else
        {
            if (cost > 0) realm.SubMoney(cost, TreasuryCategory.Rites);
            record.last[choice] = Date.getCurrentYear();
            switch (choice)
            {
                case "fengshan":
                    empire.AddMandate(8);
                    ruler.AddRenown(50);
                    CorveeSystem.AddPerCity(realm, CorveeSystem.FengshanPerCity, true);
                    ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, 3f);
                    text = string.Format(LM.Get("terminal_rites_l_fengshan"), name);
                    RitesMerit(seat, 10, text);
                    break;
                case "suburb":
                {
                    bool lucky = UnityEngine.Random.value < 0.1f;
                    if (empire != null) empire.AddMandate(lucky ? 5 : 3);
                    else ruler.AddRenown(lucky ? 15 : 10);
                    text = string.Format(LM.Get(lucky ? "terminal_rites_l_suburb_lucky" : "terminal_rites_l_suburb"), name);
                    break;
                }
                case "grace":
                    KejuSystem.HoldGrace(empire);
                    text = string.Format(LM.Get("terminal_rites_l_grace"), name);
                    RitesMerit(seat, 3, text);
                    break;
                case "amnesty":
                    EmpireLawSystem.GrantAmnesty(realm, "law_amnesty_reason_grace");
                    foreach (City city in realm.cities) Stab(city, 4f);
                    ruler.AddRenown(5);
                    text = string.Format(LM.Get("terminal_rites_l_amnesty"), name);
                    RitesMerit(seat, 2, text);
                    break;
                default: // progress
                {
                    List<City> visited = realm.cities.Where(city => city?.data != null)
                        .OrderBy(city => CityStabilitySystem.State(city)?.stability ?? 50f).Take(5).ToList();
                    foreach (City city in visited) Stab(city, 8f);
                    ruler.AddRenown(15);
                    CorveeSystem.AddPerCity(realm, 0.1f, false);
                    PalaceRecord palace = PalaceOf(seat, out _);
                    if (palace != null) palace.vigor = Mathf.Max(0f, palace.vigor - 5f);
                    text = string.Format(LM.Get("terminal_rites_l_progress"), name, string.Join(LM.Get("terminal_amb_c_sep"), visited.Select(city => city.GetCityName())));
                    RitesMerit(seat, 3, text);
                    break;
                }
            }
            RitesHistory(seat, text);
        }
        RitesLog(record, text);
        Notify(seat, text, "court");
        seat.NextState = 0f;
        return true;
    }

    // ───────── 每月看一回：大兴逐年付钱、推进、告成 ─────────
    private static void RunRites(Seat seat)
    {
        RitesRecord record = RitesOf(seat);
        if (record == null || string.IsNullOrEmpty(record.project)) return;
        int year = Date.getCurrentYear();
        if (year <= record.projectPaid) return;
        record.projectPaid = year;
        Kingdom realm = seat.Realm;
        Empire empire = OwnEmpire(seat);
        int years = WorkYears[record.project];
        int instalment = (int)(record.projectCost / 2 / Math.Max(1, years));
        string work = LM.Get("terminal_rites_" + record.project);
        if (realm.GetMoney() < instalment)
        {
            record.projectStalls++;
            if (empire != null) ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, 2f);
            RitesLog(record, string.Format(LM.Get("terminal_rites_l_stall"), work));
            Notify(seat, string.Format(LM.Get("terminal_rites_l_stall"), work), "court");
            return;
        }
        realm.SubMoney(instalment, TreasuryCategory.Construction);
        record.projectDone++;
        if (record.projectDone < years) return;
        PersonView ruler = realm.RulerPerson();
        string text;
        switch (record.project)
        {
            case "tomb":
                ruler.AddRenown(80);
                text = string.Format(LM.Get("terminal_rites_l_tomb_done"), ruler.Name);
                break;
            case "palace":
                ruler.AddRenown(40);
                empire?.AddMandate(2);
                Malady(empire, MaladySystem.Graft, 3f);
                text = string.Format(LM.Get("terminal_rites_l_palace_done"), ruler.Name);
                break;
            default:
            {
                List<City> cities = realm.cities.Where(city => city?.data != null).OrderByDescending(CityPopulationSystem.Households).Take(8).ToList();
                float grain = 0f;
                foreach (City city in cities)
                {
                    Stab(city, 6f);
                    grain += Mathf.Clamp(CityPopulationSystem.Households(city) * 0.3f, 10f, 300f);
                }
                GranarySystem.Donate(realm, grain);
                if (empire != null)
                {
                    ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, -6f);
                    ClaimPolicySystem.AddGrievance(empire, SocialClass.Landlord, -2f);
                }
                text = string.Format(LM.Get("terminal_rites_l_water_done"), cities.Count, Mathf.RoundToInt(grain));
                break;
            }
        }
        RitesMerit(seat, 8, text);
        RitesHistory(seat, text);
        RitesLog(record, text);
        Notify(seat, text, "court");
        record.project = "";
    }

    // ───────── 给手机 ─────────
    private static JObject RitesJson(Seat seat)
    {
        RitesRecord record = RitesOf(seat);
        if (record == null) return null;
        Kingdom realm = seat.Realm;
        JObject Row(string key) => new()
        {
            ["key"] = key, ["icon"] = RitesIcons[key], ["label"] = LM.Get("terminal_rites_" + key), ["sub"] = LM.Get("terminal_rites_" + key + "_sub"),
            ["cost"] = Works.Contains(key) ? RitesCost(realm, key) / 2 : RitesCost(realm, key), ["block"] = RitesBlock(seat, record, key),
            ["years"] = WorkYears.TryGetValue(key, out int years) ? years : 0
        };
        var json = new JObject
        {
            ["ceremonies"] = new JArray(Ceremonies.Select(Row)), ["works"] = new JArray(Works.Select(Row)),
            ["log"] = new JArray(record.log.Cast<object>().ToArray()), ["money"] = realm.GetMoney()
        };
        if (!string.IsNullOrEmpty(record.project))
        {
            int years = WorkYears[record.project];
            json["project"] = new JObject
            {
                ["key"] = record.project, ["icon"] = RitesIcons[record.project], ["label"] = LM.Get("terminal_rites_" + record.project),
                ["done"] = record.projectDone, ["years"] = years, ["progress"] = Mathf.RoundToInt(record.projectDone * 100f / years),
                ["instalment"] = (int)(record.projectCost / 2 / Math.Max(1, years)), ["stalls"] = record.projectStalls
            };
        }
        return json;
    }
}
