using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 手机上料理国事的几页(奏报、国势、朝局、施政)。参考稿 Tasks/ui-mockups/phone-legacy.png，网页在 Terminal/affairs.js。
// 页面各有一位来人说话；手机已有的数(state 里的度支、朝会、施政……)不重发，这里只补它没有的：谁来禀、怎么说、病根、地图、挑将、断案。
//   本文件：分发、来人、奏报、总览；AffairsField：地图、军务；AffairsHome：度支、律法、诸道、施政、动作
public static partial class TerminalHost
{
    // 每个席位自己的小账：各样事上回办的月份、半年一记的国势(升降小柱图)
    private sealed class AffairsBook
    {
        public long Realm = -1L;
        public int Month = int.MinValue, Half = int.MinValue;
        public readonly Dictionary<string, int> Waits = new();
        public readonly List<(long cities, long people, long army, long treasury)> Trail = new();
    }

    private const int AffairsTrail = 8, MaxIlls = 4;
    private static readonly ConditionalWeakTable<Seat, AffairsBook> AffairsBooks = new();

    private static AffairsBook AffairsOf(Seat seat)
    {
        AffairsBook book = AffairsBooks.GetOrCreateValue(seat);
        long realm = seat.Realm?.id ?? -1L;
        if (book.Realm == realm) return book;
        book.Realm = realm;
        book.Half = int.MinValue;
        book.Waits.Clear();
        book.Trail.Clear();
        return book;
    }

    private static int AffairsWait(Seat seat, string key, int months) =>
        StateAffairsRules.Waiting(AffairsOf(seat).Waits.TryGetValue(key, out int last) ? last : int.MinValue, months, MonthNow());

    private static JObject AffairsPage(Seat seat, string[] parts)
    {
        string arg = parts.Length > 1 ? parts[1] : "", more = parts.Length > 2 ? parts[2] : "";
        JObject json = parts[0] switch
        {
            "memo" => MemoJson(seat, string.Join(":", parts.Skip(1))), "realm" => RealmHomeJson(seat), "purse" => TreasuryJson(seat), "cut" => CutJson(seat),
            "war" => FieldJson(seat, arg, more), "law" => BenchJson(seat, arg), "provs" => ProvincesJson(seat, arg), "court" => CourtroomJson(seat),
            "decide" => DecideJson(seat), "officers" => OfficersJson(seat), "govern" => DeskJson(seat), _ => new JObject()
        };
        if (json == null) return null;
        WithFlag(json, seat.Realm);
        json["realm"] = DipName(seat.Realm);
        return json;
    }

    // ───────── 来人 ─────────
    // 管这一摊的大臣：朝中设了这个职司的官；没有的，从在朝诸臣里照职司固定挑一位；一个都没有的，照本国起名的习惯造一位无名的属官。
    // power 为空找首辅(议程官)
    private static JObject CourtMinister(Seat seat, OfficerPowerType? power, string titleKey, string role = "minister")
    {
        Kingdom realm = seat.Realm;
        Empire court = OwnEmpire(seat);
        string title = EnvoyWords(titleKey, ModernCourt(realm));
        if (court != null && power == null)
        {
            PersonView chief = CourtSystem.AgendaSetterPerson(court);
            if (Serving(chief) && !IsSeatRuler(seat, chief)) return PersonOf(chief, realm, title, role, "chief");
        }
        if (court != null && power is { } wanted)
            foreach (OfficeObject office in court.data.centerOffice?.GetAllOffices(court) ?? new List<OfficeObject>())
            {
                if (office == null || office.is_local || office.leader_select_method == LeaderSelectMethod.Harem || office.powers?.Contains(wanted) != true) continue;
                PersonView holder = office.GetHolder();
                if (Serving(holder) && !IsSeatRuler(seat, holder))
                    return PersonOf(holder, realm, OfficialPostName(office, null) is { Length: > 0 } post ? post : title, role, "office");
            }
        List<PersonView> ministers = Ministers(seat, seat.Who).Where(person => person.Adult).ToList();
        int salt = power == null ? 0 : (int)power.Value + 1;
        if (ministers.Count > 0) return PersonOf(ministers[salt % ministers.Count], realm, title, role, "m");
        long seed = realm.id * 31 + salt * 7 + Date.getCurrentYear() / 20;
        return new JObject
        {
            ["name"] = PersonView.InventName(CultureService.GetRealmCulture(realm), seed), ["title"] = title, ["kin"] = "aide" + seed, ["look"] = LookText(true, 46, role, realm)
        };
    }

    private static JObject Spoken(JObject json, JObject who, string mood, string say)
    {
        json["who"] = who;
        json["mood"] = LM.Get("tst_mood_" + mood);
        json["say"] = say;
        return json;
    }

    // 得失：[文, 好坏]，好坏 g 好 r 坏 o 花费 s 平
    private static JArray Fx(string text, string tone) => new(text, tone);

    private static string Brief(long value) => CorpsSystem.ShortStrength(value);
    private static string Amount(long value) => (value > 0 ? "+" : value < 0 ? "−" : "") + Brief(Math.Abs(value));

    // ───────── ① 奏报 ─────────
    private static readonly Dictionary<string, (OfficerPowerType power, string title, string bg)> EventFaces = new()
    {
        ["disaster"] = (OfficerPowerType.财政, "tst_t_purse", "hall"), ["famine"] = (OfficerPowerType.财政, "tst_t_purse", "village"),
        ["unrest"] = (OfficerPowerType.司法, "tst_t_law", "hall"), ["border"] = (OfficerPowerType.军事, "tst_t_war", "war"),
        ["graft"] = (OfficerPowerType.司法, "tst_t_law", "hall"), ["annex"] = (OfficerPowerType.财政, "tst_t_purse", "hall"),
        ["palace"] = (OfficerPowerType.礼仪, "tst_t_rites", "garden"), ["omen_bad"] = (OfficerPowerType.礼仪, "tst_t_rites", "throne"),
        ["omen_good"] = (OfficerPowerType.礼仪, "tst_t_rites", "throne")
    };

    private static JObject MemoOption(string id, string target, string choice, string label, string sub, bool off, params JArray[] effects)
    {
        var fx = new JArray();
        foreach (JArray effect in effects)
            if (effect != null) fx.Add(effect);
        return new JObject { ["id"] = id, ["target"] = target, ["choice"] = choice, ["label"] = label, ["sub"] = sub, ["off"] = off, ["fx"] = fx };
    }

    private static JObject WithIcon(string icon, JObject option)
    {
        option["ic"] = icon;
        return option;
    }

    // 一件事在清单里的样子：key 点了当面禀报；open 直接去那一页
    private static JObject MemoItem(string key, string icon, string title, string sub, string left, float urgency, string open = null) => new()
    {
        ["key"] = key, ["i"] = icon, ["title"] = title, ["sub"] = sub, ["left"] = left, ["u"] = urgency, ["open"] = open
    };

    private static JObject MemoJson(Seat seat, string pick)
    {
        Kingdom realm = seat.Realm;
        var items = new List<JObject>();
        string Months(int left) => DipF("tst_left_month", left);

        if (EventJson(seat)["event"] is JObject happening && seat.Event != null)
        {
            int left = (int)happening["left"];
            JObject item = MemoItem("event", "fire", (string)happening["title"], null, Months(left), left);
            (OfficerPowerType power, string title, string bg) = EventFaces.TryGetValue(seat.Event.Kind, out var face) ? face : (OfficerPowerType.人事, "tst_t_staff", "throne");
            item["bg"] = bg;
            Spoken(item, CourtMinister(seat, power, title), left <= 2 ? "urgent" : "report", (string)happening["text"]);
            var options = new JArray();
            foreach (JToken option in (JArray)happening["options"])
            {
                string tone = (string)option["tone"];
                options.Add(WithIcon((string)option["icon"], MemoOption("event:choose", null, (string)option["key"], (string)option["label"], (string)option["sub"], (bool)option["off"],
                    Fx((string)option["odds"], tone == "y" ? "o" : tone))));
            }
            item["opts"] = options;
            items.Add(item);
        }
        foreach (JToken token in seat.DecreesCache?["pending"] as JArray ?? new JArray())
        {
            string id = (string)token["id"], kind = (string)token["kind"];
            int left = (int)(token["left"] ?? 0);
            string wait = DipF("tst_left_min", left);
            if (kind == "case")
            {
                items.Add(MemoItem(id, "sentencing", (string)token["title"], (string)token["detail"], wait, 1f + left / 10f, "st:law:" + id.Substring(5)));
                continue;
            }
            JObject item = MemoItem(id, kind == "memorial" ? "edict" : kind == "offer" ? "envoy" : "eye", (string)token["title"], (string)token["detail"], wait, 1f + left / 10f);
            if (kind == "memorial")
            {
                Empire court = OwnEmpire(seat);
                FixedFaction proposer = court == null ? null : CourtSystem.FindFaction(court, CourtSystem.State(court)?.memorial?.proposer);
                PersonView leader = proposer?.GetLeaderPerson() ?? default;
                int support = token["support"] == null ? -1 : (int)token["support"];
                item["bg"] = "throne";
                item["sub"] = support < 0 ? null : DipF("tst_support", support);
                item["sides"] = true;
                Spoken(item, leader.Alive ? PersonOf(leader, realm, TerminalIntel.Strip(proposer.Name ?? ""), "minister", "f") : CourtMinister(seat, null, "tst_t_chief"),
                    "ask", DipF("tst_say_memorial", (string)token["title"]));
                item["opts"] = new JArray
                {
                    MemoOption(id, null, "approve", null, null, false, support >= 0 ? Fx(DipF("tst_support", support), support >= 50 ? "g" : "r") : null, Fx(LM.Get("tst_fx_enact"), "g")),
                    MemoOption(id, null, "reject", null, null, false, Fx(LM.Get("tst_fx_cold"), "r")),
                    MemoOption(id, null, "shelve", null, null, false, Fx(LM.Get("tst_fx_later"), "s"))
                };
            }
            else if (kind == "offer")
            {
                item["bg"] = "hall";
                Offer offer = seat.Offers.FirstOrDefault(found => "offer:" + found.Id == id);
                Kingdom from = offer == null ? null : World.world.kingdoms.get(offer.FromRealm);
                string said = (string)token["detail"];
                Spoken(item, Standing(from) ? SpokesJson(from, "tdip_envoy") : CourtMinister(seat, null, "tst_t_chief"), "ask",
                    string.IsNullOrEmpty(said) ? (string)token["title"] : said);
                item["opts"] = new JArray
                {
                    MemoOption(id, null, "accept", null, null, false, Fx(LM.Get("tst_fx_terms"), "g")), MemoOption(id, null, "refuse", null, null, false, Fx(LM.Get("tst_fx_refuse"), "r"))
                };
            }
            else
            {
                item["bg"] = "night";
                Spoken(item, CourtMinister(seat, OfficerPowerType.司法, "tst_t_law"), "report", DipF("tst_say_caught", (string)token["title"]));
                item["opts"] = new JArray
                {
                    MemoOption(id, null, "kill", null, null, false, Fx(LM.Get("tst_fx_kill"), "r")), MemoOption(id, null, "turn", null, null, false, Fx(LM.Get("tst_fx_turn"), "g")),
                    MemoOption(id, null, "release", null, null, false, Fx(LM.Get("tst_fx_release"), "g"))
                };
            }
            items.Add(item);
        }
        foreach (EnvoyCase envoy in CasesOf(seat))
        {
            if (EnvoyJson(seat, envoy) is not { } brought) continue;
            int left = Math.Max(0, envoy.due - MonthNow());
            items.Add(MemoItem("envoy" + envoy.id, "envoy", DipF("tst_envoy", DipName(World.world.kingdoms.get(envoy.from))), (string)brought["title"], Months(left), left, "case"));
        }
        (int debate, int tenets, int sects, int see) = FaithHot(seat);
        if (debate > 0) items.Add(MemoItem("debate", "open_book", LM.Get("tst_debate"), null, null, 8f, "fa:debate"));
        if (sects > 0) items.Add(MemoItem("sects", "fire", LM.Get("tst_sects"), null, null, 7f, "fa:sects"));
        if (see > 0) items.Add(MemoItem("see", "keys", LM.Get("tst_see"), null, null, 7f, "fa:war"));
        if (tenets > 0) items.Add(MemoItem("tenets", "temple", LM.Get("tst_tenets"), null, null, 12f, "fa:tenets"));
        if (seat.ReformCount > 0) items.Add(MemoItem("reform", "ding", LM.Get("tst_reform"), null, null, 9f, "rf:reform"));
        if (seat.Session?.Issues.Count > 0)
            items.Add(MemoItem("session", "hu", LM.Get("tst_session"), DipF("tst_session_n", seat.Session.Issues.Count), null, 6f, "st:court"));

        items = items.OrderBy(item => (float)item["u"]).ToList();
        // 当面禀的那一件：点了哪件是哪件，没点的取最急的、能当场答的
        JObject front = items.FirstOrDefault(item => (string)item["key"] == pick && item["opts"] != null) ?? items.FirstOrDefault(item => item["opts"] != null);
        var rest = new JArray();
        foreach (JObject item in items)
        {
            if (item == front) continue;
            var row = (JObject)item.DeepClone();
            foreach (string heavy in new[] { "who", "say", "mood", "opts", "bg" }) row.Remove(heavy);
            rest.Add(row);
        }
        var json = new JObject { ["front"] = front, ["rest"] = rest, ["count"] = MemoCount(seat) };
        if (front == null) Spoken(json, CourtMinister(seat, null, "tst_t_chief"), "calm", LM.Get(items.Count == 0 ? "tst_say_quiet" : "tst_say_small"));
        return json;
    }

    // 奏报页签上的角标：要当场答话的几件
    private static int MemoCount(Seat seat) =>
        (seat.Event != null ? 1 : 0) + ((seat.DecreesCache?["pending"] as JArray)?.Count ?? 0) + CasesOf(seat).Count;

    // ───────── ② 国势总览 ─────────
    private static void AffairsMonthly(Seat seat)
    {
        if (!Standing(seat.Realm)) return;
        AffairsBook book = AffairsOf(seat);
        int month = MonthNow();
        if (book.Month == month) return;
        book.Month = month;
        if (book.Half == month / 6) return;
        book.Half = month / 6;
        book.Trail.Add(TrailNow(seat));
        if (book.Trail.Count > AffairsTrail) book.Trail.RemoveAt(0);
    }

    // 这一席管着的各国：有朝廷的数全国，没有的只数本国
    private static List<Kingdom> Ruled(Seat seat) => OwnEmpire(seat) is { } court
        ? court.kingdoms_list.Where(member => Standing(member)).ToList() : new List<Kingdom> { seat.Realm };

    private static (long cities, long people, long army, long treasury) TrailNow(Seat seat)
    {
        Kingdom realm = seat.Realm;
        List<Kingdom> members = Ruled(seat);
        return (members.Sum(member => (long)(member.cities?.Count ?? 0)), Figure(seat, members.Sum(member => (long)member.getPopulationPeople()), -1, 2, out _),
            Figure(seat, members.SelectMany(CorpsSystem.Of).Sum(corps => (long)Mathf.Max(0f, corps.strength)), 1, 3, out _), Figure(seat, realm.GetTreasuryBalance(), 1, 1, out _));
    }

    private static JObject RealmHomeJson(Seat seat)
    {
        var now = TrailNow(seat);
        var trail = AffairsOf(seat).Trail;
        JObject Cell(string id, string icon, Func<(long cities, long people, long army, long treasury), long> pick, string sub, string tone, string open)
        {
            var bars = new JArray();
            foreach (var past in trail) bars.Add(pick(past));
            bars.Add(pick(now));
            return new JObject { ["id"] = id, ["i"] = icon, ["v"] = pick(now), ["bars"] = bars, ["sub"] = sub, ["tone"] = tone, ["open"] = open };
        }
        string Since(long was, long value) => was <= 0 || value == was ? LM.Get("tst_steady") : DipF("tst_since", Amount(value - was));
        string Tone(long was, long value) => was <= 0 || value == was ? "s" : value > was ? "g" : "r";
        (long _, long people0, long army0, long money0) = trail.Count > 1 ? trail[trail.Count - 2] : trail.Count > 0 ? trail[0] : now;
        (long half, float years) = Balance(seat);
        Empire court = OwnEmpire(seat);
        int ruled = court == null ? 0 : court.kingdoms_list.Count(member => Standing(member) && member != seat.Realm);
        List<(string key, float weight, JObject row)> ills = Ills(seat);
        var json = new JObject
        {
            ["cells"] = new JArray
            {
                Cell("cities", "city", row => row.cities, ruled > 0 ? DipF("tst_ruled", ruled) : LM.Get("tst_direct_all"), "s", "st:provs"),
                Cell("people", "people", row => row.people, Since(people0, now.people), Tone(people0, now.people), "st:provs"),
                Cell("army", "military", row => row.army, Since(army0, now.army), Tone(army0, now.army), "st:war"),
                Cell("treasury", "ingots", row => row.treasury, half < 0 ? DipF("tst_years", YearsText(years)) : half > 0 ? DipF("tst_half", Amount(half)) : Since(money0, now.treasury),
                    half < 0 ? "r" : half > 0 ? "g" : "s", "st:purse")
            }
        };
        var rows = new JArray();
        foreach (var ill in ills.Take(MaxIlls)) rows.Add(ill.row);
        json["ills"] = rows;
        json["rank"] = WorldRank(seat);
        return Spoken(json, CourtMinister(seat, null, "tst_t_chief"), ills.Count == 0 ? "calm" : ills[0].weight >= 0.75f ? "urgent" : "worry",
            LM.Get(ills.Count == 0 ? Wars(seat).Count > 0 ? "tst_say_sound_war" : "tst_say_sound" : "tst_say_ill_" + ills[0].key));
    }

    // 天下第几：有朝廷的把藩属、行政区算在一起比，不拿直辖那一块去比别国全境
    private static int WorldRank(Seat seat)
    {
        double Power(Kingdom realm) => realm.GetNationalPower();
        Empire court = OwnEmpire(seat);
        double mine = Ruled(seat).Sum(Power);
        int rank = 1;
        foreach (var group in World.world.kingdoms.list.Where(realm => Standing(realm) && !realm.isNeutral() && !realm.wild).GroupBy(realm => realm.GetEmpire()))
        {
            if (group.Key != null && group.Key == court) continue;
            if (group.Key != null) rank += group.Sum(Power) > mine ? 1 : 0;
            else rank += group.Count(realm => realm != seat.Realm && Power(realm) > mine);
        }
        return rank;
    }

    // 半年结余(报上来的数)与照此库银还撑几年(-1 不亏)
    private static (long half, float years) Balance(Seat seat)
    {
        long half = seat.Fiscals.Count > 0 && seat.Fiscals[0]["balance"] is JToken token ? token.Value<long>() : 0L;
        return (half, StateAffairsRules.YearsLeft(Figure(seat, seat.Realm.GetTreasuryBalance(), 1, 1, out _), half));
    }

    private static string YearsText(float years) => years < 0f ? "—" : years >= 10f ? "10+" : years.ToString("0.#", global::System.Globalization.CultureInfo.InvariantCulture);

    // 病根：逐项看，重的在前；每条写代价与去处
    private static List<(string key, float weight, JObject row)> Ills(Seat seat)
    {
        Kingdom realm = seat.Realm;
        IllRule rule = StateAffairsRules.Config.ills;
        Empire court = OwnEmpire(seat);
        var ills = new List<(string key, float weight, JObject row)>();
        void Add(string key, string icon, float weight, string open, string cost, params object[] args) =>
            ills.Add((key, weight, new JObject { ["id"] = key, ["i"] = icon, ["n"] = DipF("tst_ill_" + key, args), ["cost"] = cost, ["open"] = open, ["hot"] = weight >= 0.75f }));

        (long half, float years) = Balance(seat);
        if (half < 0) Add("deficit", "ingots", years < 2f ? 0.95f : years < 5f ? 0.7f : 0.5f, "st:purse", DipF("tst_years", YearsText(years)), Brief(-half));
        List<CorpsData> corps = CorpsSystem.Of(realm).ToList();
        float strength = corps.Sum(item => Mathf.Max(0f, item.strength)), busy = corps.Where(item => item.task is "attack" or "defend").Sum(item => Mathf.Max(0f, item.strength));
        int wars = Wars(seat).Count;
        if (wars > 0 && strength > 0f && busy / strength >= rule.war_share)
            Add("war", "swords", wars > 1 ? 0.85f : 0.65f, "st:war", DipF("tst_war_share", Mathf.RoundToInt(busy / strength * 100f)), wars);
        if (wars > 0 && FrontLosing(realm) is { } falling) Add("siege", "shield", 0.9f, "st:war:" + falling.data.id, LM.Get("tst_lost_soon"), falling.GetCityName());
        (Kingdom weak, float control) = WeakestProvince(seat);
        if (weak != null && control < rule.control)
            Add("control", "road_connect", 0.5f + (rule.control - control) * 0.5f, "st:provs:" + weak.id, DipF("tst_control", Mathf.RoundToInt(control * 100f)), DipName(weak));
        if (court != null)
        {
            int vacant = (court.data.centerOffice?.GetAllOffices(court) ?? new List<OfficeObject>()).Count(office =>
                office != null && office.leader_select_method != LeaderSelectMethod.Harem && !(office.is_local && office.meta_object is City) && !office.GetHolder().Alive);
            if (vacant >= rule.vacant) Add("vacant", "minister", 0.45f + Mathf.Min(0.3f, vacant * 0.03f), "st:grp:staff", LM.Get("tst_vacant_cost"), vacant);
            if (CourtSystem.Applies(court))
            {
                FixedFaction angry = CourtSystem.Factions(court).OrderByDescending(faction => CourtSystem.FactionState(court, faction).grievance).FirstOrDefault();
                float grudge = angry == null ? 0f : CourtSystem.FactionState(court, angry).grievance;
                if (grudge >= rule.faction)
                    Add("faction", "people", 0.4f + grudge / 200f, "st:court:" + angry.GetID(), DipF("tst_grudge", Mathf.RoundToInt(grudge)), TerminalIntel.Strip(angry.Name ?? ""));
            }
        }
        float anger = PopularGrievance.Index(realm);
        if (anger >= rule.people) Add("people", "farmland", anger / 100f, "st:govern", DipF("tst_anger", Mathf.RoundToInt(anger)));
        if (seat.Corruption >= rule.corruption) Add("graft", "cash_coins", 0.3f + (float)seat.Corruption, "st:officers", DipF("tst_graft", Mathf.RoundToInt((float)seat.Corruption * 100f)));
        if (Hereditary(realm) && !realm.GetHeirPerson().Alive)
            Add("heir", "crown", seat.Who.Age >= 40 ? 0.8f : 0.35f, "st:grp:palace", LM.Get("tst_heir_cost"));
        if (FaithBar(seat) == null && FaithHot(seat).sects > 0) Add("sect", "temple", 0.6f, "fa:sects", LM.Get("tst_sect_cost"));
        return ills.OrderByDescending(ill => ill.weight).ToList();
    }
}
