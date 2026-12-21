using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 遣去观摩外制的使者
public sealed class ReformMission
{
    public long realm;
    public string node;
    // 下回结算是几月、还剩几年
    public int due, left;
}

// 在外求学的人
public sealed class ReformStudent
{
    public long id, realm, host;
    // 族谱编号；-1 是没有名姓的寒门士子
    public long kin = -1L;
    public string name, tech, idea;
    public int due, started;
    public float odds, stay;
}

public sealed class ReformLedger
{
    public long next = 1;
    // 各国排在后头的制度
    public Dictionary<long, List<string>> queues = new();
    public List<ReformMission> missions = new();
    public List<ReformStudent> students = new();
    // 各样办法隔多久才能再用："国|办法" → 几月以后
    public Dictionary<string, int> waits = new();
    // 学成不归的人，不再派
    public List<long> lost = new();
}

// 手机制度与科技的账本，随模组存档(SaveData.terminal_reform)
public static class ReformBook
{
    internal static ReformLedger Data = new();

    public static void ResetWorldState() => Data = new ReformLedger();

    public static ReformLedger Save() => Data;

    public static void Load(ReformLedger saved)
    {
        ResetWorldState();
        if (saved == null) return;
        Data = saved;
        Data.queues ??= new Dictionary<long, List<string>>();
        Data.missions = (saved.missions ?? new List<ReformMission>()).Where(item => item?.node != null).ToList();
        Data.students = (saved.students ?? new List<ReformStudent>()).Where(item => item?.tech != null).ToList();
        Data.waits ??= new Dictionary<string, int>();
        Data.lost ??= new List<long>();
    }

    internal static List<string> QueueOf(Kingdom realm)
    {
        if (!Data.queues.TryGetValue(realm.id, out List<string> queue) || queue == null) Data.queues[realm.id] = queue = new List<string>();
        return queue;
    }

    internal static int WaitLeft(Kingdom realm, string what, int month) => Data.waits.TryGetValue(realm.id + "|" + what, out int until) ? Mathf.Max(0, until - month) : 0;

    internal static void Wait(Kingdom realm, string what, int until) => Data.waits[realm.id + "|" + what] = until;

    // 亡了的国、过了期的销账
    internal static void Prune(int month)
    {
        bool Gone(long id) => World.world.kingdoms.get(id) is not { } kingdom || kingdom.data == null || kingdom.isRekt();
        foreach (long id in Data.queues.Keys.Where(id => Gone(id) || Data.queues[id] == null || Data.queues[id].Count == 0).ToList()) Data.queues.Remove(id);
        foreach (string key in Data.waits.Where(pair => pair.Value <= month).Select(pair => pair.Key).ToList()) Data.waits.Remove(key);
        Data.missions.RemoveAll(item => Gone(item.realm));
        Data.students.RemoveAll(item => Gone(item.realm));
    }
}

// 手机制度的外制一页(参考稿 ⑤)：与谁来往久了就学得到谁的制度。接触、学得到与否照制度系统的规则，
// 学得到了可以交朝议推行(同本线的变法，见 InstitutionSystem.Adoption)；这里另添三样：延请客卿(当场添接触)、遣使观摩(逐年添)、严守祖制(不再接触，同文化里国力居首的说了算)
public static partial class TerminalHost
{
    private static string CultureOf(Kingdom kingdom) => InstitutionRealm.Of(kingdom)?.Culture;

    private static void RunMissions(Seat seat, InstitutionRealm realm, int month)
    {
        TerminalReformConfig rules = TerminalReformRules.Config;
        foreach (ReformMission item in ReformBook.Data.missions.Where(item => item.realm == seat.Realm.id && item.due <= month).ToList())
        {
            bool learned = InstitutionSystem.IsEnacted(realm.Culture, item.node);
            bool paid = learned || Spend(seat.Realm, TerminalReformRules.Price(rules.observe_cost, CityCount(seat.Realm)), TreasuryCategory.Diplomacy);
            bool gained = !learned && paid && InstitutionSystem.AddExposure(realm.Culture, item.node, rules.observe_gain);
            item.due = month + 12;
            item.left--;
            if (gained && item.left > 0) continue;
            ReformBook.Data.missions.Remove(item);
            Notify(seat, DipF(learned ? "tref_n_learned" : paid ? "tref_n_home" : "tref_n_poor", InstitutionSystem.GetNodeName(InstitutionDefinitionRegistry.Get(item.node), realm.Culture)));
        }
    }

    // 两国是什么来往，往来越密越靠前
    private static (string tie, int rank) TieOf(Seat seat, Kingdom other, HashSet<Kingdom> near) =>
        seat.Realm.isInWarWith(other) ? ("war", 1) : DiplomacyLedger.Allied(seat.Realm, other) ? ("ally", 5) : SubjectOf(other, seat.Realm) || SubjectOf(seat.Realm, other) ? ("subject", 4)
        : near.Contains(other) ? ("border", 3) : ("trade", 2);

    // 严守祖制是一整个文化的事：要在同文化各国里国力居首才说了算
    private static bool LeadsCulture(InstitutionRealm realm)
    {
        string culture = realm.Culture;
        double Power(Kingdom kingdom) => kingdom.GetEmpire() is { } empire && empire.CoreKingdom == kingdom ? empire.GetNationalPower() : kingdom.GetNationalPower();
        double own = Power(realm.Core);
        return !World.world.kingdoms.list.Any(other => other != realm.Core && Standing(other) && !other.wild && !Province(other) && CultureOf(other) == culture && Power(other) > own);
    }

    private static JObject AlienJson(Seat seat, string pick)
    {
        string bar = ReformBar(seat, out InstitutionRealm realm);
        if (realm?.State == null) return null;
        TerminalReformConfig rules = TerminalReformRules.Config;
        string culture = realm.Culture;
        bool modern = ModernCourt(seat.Realm);
        int month = MonthNow(), cities = CityCount(seat.Realm);
        CultureInstitutionState state = InstitutionSystem.GetOrCreateCultureState(culture);
        if (state == null) return null;
        HashSet<Kingdom> near = DiplomacyLedger.NeighboursOf(seat.Realm);
        // 知道的各国，来往密的在前：一项制度从头一个行着它的那国学
        var known = KnownRealms(seat).Where(other => !Province(other)).Select(other => (realm: other, culture: CultureOf(other), tie: TieOf(seat, other, near)))
            .Where(item => item.culture != null).OrderByDescending(item => item.tie.rank).ToList();
        var rows = InstitutionSystem.BuildCultureForeignView(culture).Where(view => view.Status is not (InstitutionNodeStatus.Absorbed or InstitutionNodeStatus.ForeignShunned))
            .OrderBy(view => view.Status == InstitutionNodeStatus.ForeignLocked).ThenByDescending(view => view.Exposure).Take(12)
            .Select(view => (view, source: known.FirstOrDefault(item => InstitutionSystem.IsEnacted(item.culture, view.Node.id)))).ToList();
        var json = new JObject
        {
            ["off"] = bar == null ? null : LM.Get(bar), ["count"] = rows.Count, ["rows"] = new JArray(rows.Select(item =>
            {
                JObject row = NodeRow(item.view.Node, culture);
                row["v"] = Mathf.RoundToInt(item.view.Exposure);
                row["mark"] = Mathf.RoundToInt(item.view.RequiredExposure);
                row["left"] = TerminalReformRules.ContactYearsLeft(item.view.Exposure, item.view.ContactYears, item.view.RequiredExposure, item.view.RequiredContactYears,
                    item.view.ContactYears > 0 ? item.view.Exposure / item.view.ContactYears : 0f);
                row["ok"] = item.view.Status == InstitutionNodeStatus.ForeignReady;
                row["far"] = item.view.Status == InstitutionNodeStatus.ForeignLocked;
                row["src"] = item.source.realm == null ? "" : DipName(item.source.realm);
                row["tie"] = item.source.realm == null ? "" : LM.Get("tref_tie_" + item.source.tie.tie);
                return item.source.realm == null ? row : WithFlag(row, item.source.realm);
            })),
            ["shunned"] = new JArray(state.shunned_node_ids.Select(InstitutionDefinitionRegistry.Get).Where(node => node != null).Select(node => NodeRow(node, culture)))
        };
        var chosen = rows.FirstOrDefault(item => item.view.Node.id == pick);
        if (chosen.view == null) chosen = rows.FirstOrDefault();
        if (chosen.view == null)
        {
            json["who"] = SpokesJson(seat.Realm, "tref_t_sponsor");
            json["say"] = RefName("say_alien_none", modern);
            return json;
        }
        InstitutionNodeConfig picked = chosen.view.Node;
        Kingdom home = chosen.source.realm;
        json["pick"] = picked.id;
        json["pickName"] = InstitutionSystem.GetNodeName(picked, culture);
        json["desc"] = TerminalIntel.Strip(InstitutionSystem.GetNodeDescription(picked, culture));
        json["who"] = SpokesJson(home ?? seat.Realm, home != null ? "tref_t_guest" : "tref_t_sponsor");
        json["say"] = SayOf("alien", picked, culture, modern);
        json["mood"] = LM.Get("tref_mood_offer");
        // 客卿是那一国的人，布景仍在本国
        json["line"] = RealmNamingSystem.LineOf(seat.Realm) ?? "";
        bool locked = chosen.view.Status == InstitutionNodeStatus.ForeignLocked, sent = ReformBook.Data.missions.Any(item => item.realm == seat.Realm.id && item.node == picked.id);
        string Off(string id, int cost)
        {
            if (bar != null) return bar;
            if (id == "shun") return LeadsCulture(realm) ? null : "tref_off_culture";
            if (locked) return "tref_off_level";
            if (id == "adopt") return Startable(realm, picked, false) is (false, string why) ? why : null;
            if (home == null) return "tref_off_source";
            if (seat.Realm.isInWarWith(home)) return "tref_off_foe";
            if (id == "invite" && ReformBook.WaitLeft(seat.Realm, "invite", month) > 0) return "tref_off_wait";
            if (id == "observe" && sent) return "tref_off_sent";
            if (id == "observe" && ReformBook.Data.missions.Count(item => item.realm == seat.Realm.id) >= rules.observe_max) return "tref_off_busy";
            return seat.Realm.GetMoney() < cost ? "tref_off_money" : null;
        }
        JObject Act(string id, string icon, int cost, float gain)
        {
            string off = Off(id, cost);
            return new JObject
            {
                ["id"] = id, ["i"] = icon, ["n"] = RefName("x_" + id, modern), ["cost"] = cost, ["v"] = Mathf.RoundToInt(gain), ["off"] = off == null ? null : OffText(off, seat.Realm, id)
            };
        }
        JObject adopt = Act("adopt", "edict", 0, 0f);
        adopt["y"] = YearsFor(realm, picked, InstitutionSystem.CalculatePoliticalBalance(realm, picked));
        json["acts"] = new JArray(adopt, Act("invite", "minister", TerminalReformRules.Price(rules.invite_cost, cities), rules.invite_gain),
            Act("observe", "envoy", TerminalReformRules.Price(rules.observe_cost, cities), rules.observe_gain), Act("shun", "lock", 0, realm.IsEmpire ? rules.shun_relief : 0f));
        return json;
    }

    private static void AlienAct(Seat seat, InstitutionRealm realm, string act, string id)
    {
        TerminalReformConfig rules = TerminalReformRules.Config;
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(id);
        if (node == null) return;
        string culture = realm.Culture, name = InstitutionSystem.GetNodeName(node, culture), off;
        if (act == "open") off = LeadsCulture(realm) ? null : LM.Get("tref_off_culture");
        else
        {
            // 与页面上那一格同一个判断：页面说办不了的，命令也办不了
            JObject page = AlienJson(seat, id);
            JToken cell = (string)page?["pick"] == id ? page["acts"]?.FirstOrDefault(item => (string)item["id"] == act) : null;
            off = cell == null ? LM.Get("tref_off_none") : (string)cell["off"];
        }
        if (off != null)
        {
            DipNote(seat, off, false);
            return;
        }
        int cities = CityCount(seat.Realm);
        switch (act)
        {
            case "open":
                InstitutionSystem.Shun(culture, id, true);
                break;
            case "shun":
                InstitutionSystem.Shun(culture, id, false);
                ReformBook.Data.missions.RemoveAll(item => item.realm == seat.Realm.id && item.node == id);
                if (realm.IsEmpire) ClassSoothing.Aggrieve(realm.State, SocialClass.Noble, -rules.shun_relief);
                break;
            case "adopt":
                if (!InstitutionSystem.StartReform(realm, id))
                {
                    DipNote(seat, LM.Get("tref_off_none"), false);
                    return;
                }
                ReformBook.Data.missions.RemoveAll(item => item.realm == seat.Realm.id && item.node == id);
                break;
            case "invite":
                Spend(seat.Realm, TerminalReformRules.Price(rules.invite_cost, cities), TreasuryCategory.Diplomacy);
                InstitutionSystem.AddExposure(culture, id, rules.invite_gain);
                ReformBook.Wait(seat.Realm, "invite", MonthNow() + rules.invite_wait);
                break;
            default:
                Spend(seat.Realm, TerminalReformRules.Price(rules.observe_cost, cities), TreasuryCategory.Diplomacy);
                InstitutionSystem.AddExposure(culture, id, rules.observe_gain);
                ReformBook.Data.missions.Add(new ReformMission { realm = seat.Realm.id, node = id, due = MonthNow() + 12, left = rules.observe_years - 1 });
                break;
        }
        DipNote(seat, DipF("tref_r_" + act, name), true);
    }
}
