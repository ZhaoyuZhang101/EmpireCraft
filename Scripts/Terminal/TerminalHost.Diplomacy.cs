using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 手机外交(用户 2026-12-16 认可的参考稿 Tasks/ui-mockups/phone-diplomacy.png；页面在 Terminal/diplomacy.js)：
//   · 列国：本国居中，各国君主围一圈，线的颜色粗细看亲疏；下面列最急的几件事；
//   · 一国：君主本人、所求所忌、好感的来历、能办的事(办不成的说缘由)；
//   · 议价：两边往天平上摆条件，挑一位使臣去谈，口才、交情、军威都算数；
//   · 盟约：各国之间的约与到期；来使见 TerminalHost.Envoys，近代四页见 TerminalHost.DiplomacyModern。
// 页面点开才向游戏要(/api/diplomacy，主线程备好一份)；办事仍走谕令：遣使往返的照旧是 diplo:<动作>，当面、当场的是 dip:<动作>
public static partial class TerminalHost
{
    private const string SpeakerTag = "e:";
    private const int MaxSpeakers = 3;
    private static readonly ConcurrentDictionary<string, string> DiploWant = new(), DiploReady = new();

    // 一国那页的动作格：三组(结交、利害、翻脸)。一格里列几样的，取眼下办得成的头一样
    private static readonly (string id, string[][] cells)[] DealGroups =
    {
        ("amity", new[] { new[] { "opinion_up" }, new[] { "ally" }, new[] { "marry" }, new[] { "pact" }, new[] { "access_short" }, new[] { "access_long" }, new[] { "protect" } }),
        ("gain", new[]
        {
            new[] { Trade }, new[] { "trade_peace", "trade_war" }, new[] { "end_tribute", "tribute" }, new[] { "release_vassal", "vassalize" }, new[] { Submit }
        }),
        ("break", new[] { new[] { "leave_alliance" }, new[] { "declare" }, new[] { "peace" }, new[] { "access_end" } })
    };

    private static TerminalServer.Reply DiploReply(Seat seat, string body)
    {
        string what = Field(body, "id") ?? "hub";
        if (what.Length > 120) return TerminalServer.Reply.Error(400, "bad_request");
        string key = seat.Token + "|" + what;
        if (DiploReady.TryRemove(key, out string built)) return TerminalServer.Reply.Json(built);
        if (DiploWant.Count < 64) DiploWant[key] = what;
        return TerminalServer.Reply.Json("{\"ready\":false}");
    }

    // 主线程：一帧至多备一份
    private static void RunDiplo()
    {
        if (DiploWant.IsEmpty || !WorldReady()) return;
        if (DiploReady.Count > 64) DiploReady.Clear();
        string key = DiploWant.Keys.First();
        if (!DiploWant.TryRemove(key, out string what) || !SeatByToken.TryGetValue(key.Substring(0, key.IndexOf('|')), out Seat seat)) return;
        JObject built = null;
        if (seat.Held && Standing(seat.Realm))
            try
            {
                built = DiploPage(seat, what);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][终端] 备外交页 {what} 出错: {exception}");
            }
        built ??= new JObject { ["gone"] = true };
        built["ready"] = true;
        Empire own = ModernOf(seat.Realm);
        built["modern"] = own != null;
        // 布景照哪一脉、是不是近代(见 diplomacy.js)
        built["line"] ??= RealmNamingSystem.LineOf(seat.Realm) ?? "";
        built["modernSet"] = ModernCourt(seat.Realm);
        built["cases"] = CasesOf(seat).Count;
        built["crises"] = own != null && CrisisSystem.Involving(own) != null ? 1 : 0;
        if (seat.DipNote != null) built["note"] = new JObject { ["id"] = seat.DipNoteId, ["text"] = seat.DipNote, ["ok"] = seat.DipNoteOk };
        DiploReady[key] = built.ToString(Newtonsoft.Json.Formatting.None);
    }

    // 独立核心里没有原版的译文：原版那几项用自己的说法，再没有就并成一句"别的缘故"
    private static string OpinionLabel(string key)
    {
        foreach (string name in new[] { key, "tdip_op_" + (key ?? "").Replace("opinion_", "") })
        {
            string text = LM.Get(name);
            if (!string.IsNullOrWhiteSpace(text) && text != name) return TerminalIntel.Strip(text);
        }
        return LM.Get("tdip_g_other");
    }

    // 外交上的称呼：帝国用国号("清"的朝廷不叫"清 直隶省")，别的照国名；中文里名与后缀之间不留空
    private static string DipName(Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        string name = kingdom.GetEmpire() is { } empire && empire.CoreKingdom == kingdom ? TerminalIntel.Strip(EmpireLabel(empire) ?? "") : "";
        if (name.Length == 0) name = NameOf(kingdom);
        return name.Any(letter => letter >= 0x2E80) ? name.Replace(" ", "") : name;
    }

    // 近代的说法与布景：政体是近代国家的，或朝廷已按近代国家行事的(君主立宪之国政体不叫近代)
    private static bool ModernCourt(Kingdom kingdom) =>
        kingdom?.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Modern || kingdom != null && ModernOf(kingdom) != null;

    private static JObject DiploPage(Seat seat, string what)
    {
        string[] parts = what.Split(':');
        // 制度与科技的几页(见 TerminalHost.Reform、TerminalHost.ReformTech)
        if (parts[0] == "rf") return parts.Length < 2 ? null : ReformPage(seat, parts.Skip(1).ToArray());
        // 宗教的几页(见 TerminalHost.Faith、TerminalHost.FaithSee)
        if (parts[0] == "fa") return parts.Length < 2 ? null : FaithPage(seat, parts.Skip(1).ToArray());
        // 奏报、国势、朝局、施政各页(见 TerminalHost.Affairs)
        if (parts[0] == "st") return parts.Length < 2 ? null : AffairsPage(seat, parts.Skip(1).ToArray());
        Kingdom other = parts.Length > 1 && long.TryParse(parts[1], out long id) ? World.world.kingdoms.get(id) : null;
        if (other != null && (!Standing(other) || other == seat.Realm || !seat.Known.Contains(other.id))) other = null;
        switch (parts[0])
        {
            case "hub": return HubJson(seat);
            case "pacts": return PactsJson(seat);
            case "case":
                EnvoyCase item = CasesOf(seat).FirstOrDefault();
                return new JObject { ["item"] = item == null ? null : EnvoyJson(seat, item) };
            case "realm": return other == null ? null : RealmPageJson(seat, other);
            case "table": return other == null || parts.Length < 3 ? null : TableJson(seat, other, parts[2]);
            default: return ModernPage(seat, parts, other);
        }
    }

    private static void DipNote(Seat seat, string text, bool ok)
    {
        seat.DipNote = text;
        seat.DipNoteOk = ok;
        seat.DipNoteId++;
        Notify(seat, text, "order");
    }

    // 当面、当场的事：来使答话与近代四页。真 = 这道命令归这里管
    private static bool DipDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("dip:", StringComparison.Ordinal)) return false;
        if (!seat.Held || !WorldReady() || !Standing(seat.Realm)) return true;
        long.TryParse(target, out long number);
        string what = id.Substring(4);
        if (what is "case" or "table")
        {
            EnvoyCase item = CasesOf(seat).FirstOrDefault(found => found.id == number);
            if (item == null) return true;
            if (what == "case") EnvoyAnswer(seat, item, choice);
            else EnvoyTable(seat, item, choice);
            return true;
        }
        ModernDecree(seat, what, number, choice);
        return true;
    }

    // ───────── 列国 ─────────
    private static JObject RealmRow(Seat seat, Kingdom other)
    {
        PersonView ruler = other.RulerPerson();
        return WithFlag(new JObject
        {
            ["id"] = other.id.ToString(), ["name"] = DipName(other), ["ruler"] = ruler.Exists ? ruler.Name : "", ["kin"] = ruler.Identity?.id.ToString() ?? "r" + other.id,
            ["look"] = ruler.Exists ? Look(ruler, other) : LookText(true, 40, Role(other), other), ["op"] = DiplomacyLedger.Opinion(other, seat.Realm),
            ["player"] = HostOf(other, seat) != null
        }, other);
    }

    private static bool SubjectOf(Kingdom other, Kingdom lord) =>
        FeudalVassalService.GetOverlord(other) == lord || ColonySystem.MetropoleOf(other) == lord || lord.GetEmpire() is { } empire && empire.CoreKingdom == lord &&
        (other.GetEmpire() == empire || other.GetTakenAllianceEmpire() == empire);

    // 亲疏：war、subject、warm、wary、cold；连线上的图标
    private static (string rel, string mark) RelationOf(Seat seat, Kingdom other)
    {
        Kingdom realm = seat.Realm;
        TerminalDiplomacyConfig rules = TerminalDiplomacyRules.Config;
        if (realm.isInWarWith(other)) return ("war", "war");
        if (SubjectOf(other, realm)) return ("subject", "subject");
        if (SubjectOf(realm, other)) return ("subject", "lord");
        int opinion = DiplomacyLedger.Opinion(other, realm);
        string mark = DiplomacyLedger.Allied(realm, other) || Allied(realm, other) ? "ally" : RoyalMarriageSystem.Allied(realm, other) ? "marry" : "";
        return (mark == "ally" || opinion >= rules.warm ? "warm" : opinion <= rules.cold ? "cold" : "wary", mark);
    }

    private static List<Kingdom> KnownRealms(Seat seat) => seat.Known.Select(id => World.world.kingdoms.get(id))
        .Where(other => Standing(other) && other != seat.Realm).ToList();

    private static bool Province(Kingdom other) => other.GetEmpire() is { } court && court.CoreKingdom != other;

    private static JObject HubJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        TerminalDiplomacyConfig rules = TerminalDiplomacyRules.Config;
        HashSet<Kingdom> near = DiplomacyLedger.NeighboursOf(realm);
        bool modern = ModernOf(realm) != null;
        // 先按轻重排好，再只给要画的那些备立绘
        List<Kingdom> known = KnownRealms(seat);
        // 知道的各国里国力居前的几家总要上图(大国之名年底才评，开局还没有)
        var big = new HashSet<Kingdom>(known.Where(other => !Province(other) && !SubjectOf(other, realm) && ColonySystem.MetropoleOf(other) == null)
            .OrderByDescending(other => other.GetEmpire() is { } court ? court.GetNationalPower() : other.GetNationalPower()).Take(rules.big_nodes));
        var ranked = known.Select(other =>
        {
            (string rel, string mark) = RelationOf(seat, other);
            // 打着的、结着盟的、真人领着的在前，再看接壤的、国力大的；别国朝廷底下的郡县封国靠后
            bool inner = Province(other) && mark != "subject";
            double score = (rel == "war" && !inner ? 1000 : mark == "lord" ? 900 : 0) + (mark == "subject" ? 300 : mark == "war" && inner ? 0 : mark.Length > 0 ? 400 : 0) + (modern && ModernOf(other) is { } state && WorldOrderSystem.IsGreatPower(state) ? 300 : 0) + (HostOf(other, seat) != null ? 350 : 0) +
                           (near.Contains(other) ? 250 : 0) + Math.Min(200, Math.Abs(DiplomacyLedger.Opinion(other, realm))) + (big.Contains(other) ? 500 : 0) - (inner ? 600 : 0);
            return (other, rel, mark, score);
        }).OrderByDescending(item => item.score).ToList();
        // 属国再多，图上也只留几席，别把外邦全挤下去
        var spare = ranked.Where(item => item.mark == "subject").Skip(rules.subject_nodes).ToList();
        if (ranked.Count - spare.Count >= rules.nodes) ranked = ranked.Except(spare).Take(rules.nodes).Concat(ranked.Except(spare).Skip(rules.nodes).Concat(spare).OrderByDescending(item => item.score)).ToList();
        JObject Node((Kingdom other, string rel, string mark, double score) item)
        {
            JObject row = RealmRow(seat, item.other);
            row["rel"] = item.rel;
            row["mark"] = item.mark;
            return row;
        }

        var urgent = new List<(int weight, JObject row)>();
        void Urge(int weight, string icon, string text, string sub, string open, bool hot = false) => urgent.Add((weight, new JObject
        {
            ["icon"] = icon, ["text"] = text, ["sub"] = sub ?? "", ["open"] = open, ["hot"] = hot
        }));
        foreach (EnvoyCase item in CasesOf(seat))
            Urge(100, "envoy", DipF("tdip_u_case", DipName(World.world.kingdoms.get(item.from)), LM.Get("tdip_c_" + item.kind)), DipF("tdip_left_months", Math.Max(0, item.due - MonthNow())), "case", true);
        Empire mine = OwnEmpire(seat);
        foreach ((Kingdom author, Kingdom target, List<Kingdom> _) in WarMuster.Entries())
            if (Standing(author) && seat.Known.Contains(author.id) && (target == realm || mine != null && target?.GetEmpire() == mine) && author != realm && (mine == null || author.GetEmpire() != mine))
                Urge(90, "war", DipF("tdip_u_muster", DipName(author)), LM.Get("tdip_u_muster_sub"), "realm:" + author.id, true);
        if (ModernOf(realm) is { } own && CrisisSystem.Involving(own) is { } crisis)
            Urge(95, "crisis", CrisisTitle(crisis), CrisisSystem.StageName(crisis.stage) + " · " + DipF("tdip_left_months", CrisisSystem.MonthsLeft(crisis)), "crisis", true);
        double now = World.world.getCurWorldTime();
        foreach ((Kingdom foe, string rel, string _, double score) in ranked.Where(item => item.rel == "war" && !Province(item.other)).Take(2))
            Urge(60, "war", DipF("tdip_u_war", DipName(foe)), LM.Get("tdip_g_opinion") + " " + DiplomacyLedger.Opinion(foe, realm), "realm:" + foe.id);
        foreach ((Kingdom other, string _, string _, double _) in ranked.Where(item => item.mark != "").Take(24))
        {
            foreach (DiplomacyLedger.Tie tie in DiplomacyLedger.Ties(realm, other))
            {
                if (tie.until <= now || tie.until - now > rules.expiring_years * 60d) continue;
                int years = Mathf.Max(1, Mathf.CeilToInt((float)((tie.until - now) / 60d)));
                Urge(40 - years, "expire", DipF("tdip_u_expire", DipName(other), TerminalIntel.Strip(tie.text)), DipF("tdip_u_expire_sub", years), "realm:" + other.id);
            }
            int opinion = DiplomacyLedger.Opinion(other, realm);
            if (opinion <= rules.cold && SubjectOf(other, realm))
                Urge(50, "restless", DipF("tdip_u_restless", DipName(other)), LM.Get("tdip_g_opinion") + " " + opinion, "realm:" + other.id);
        }
        foreach (EnvoyCase debt in EnvoyBook.Data.cases.Where(item => item.realm == realm.id && item.phase == EnvoyCase.Debt))
            Urge(10, "debt", DipF("tdip_u_debt", DipName(World.world.kingdoms.get(debt.from)), debt.amount), DipF("tdip_left_months", Math.Max(0, debt.due - MonthNow())), "realm:" + debt.from);

        var json = new JObject
        {
            ["me"] = new JObject { ["look"] = Look(seat.Who, realm), ["kin"] = seat.Who.Identity?.id.ToString() ?? "me", ["name"] = DipName(realm) },
            ["nodes"] = new JArray(ranked.Take(rules.nodes).Select(Node)), ["rest"] = new JArray(ranked.Skip(rules.nodes).Take(rules.rest).Select(Node)),
            ["urgent"] = new JArray(urgent.OrderByDescending(item => item.weight).Take(6).Select(item => item.row))
        };
        return WithFlag(json, realm);
    }

    private static JObject PactsJson(Seat seat)
    {
        var rows = new JArray();
        foreach (Kingdom other in KnownRealms(seat))
        {
            if (rows.Count >= TerminalDiplomacyRules.Config.rest) break;
            // 别国朝廷底下的郡县跟着朝廷走，不单列
            if (Province(other) && other.GetEmpire() != seat.Realm.GetEmpire()) continue;
            List<DiplomacyLedger.Tie> ties = DiplomacyLedger.Ties(seat.Realm, other);
            bool sworn = Allied(seat.Realm, other);
            if (ties.Count == 0 && !sworn) continue;
            JObject row = RealmRow(seat, other);
            JArray list = TiesJson(ties);
            if (sworn) list.AddFirst(new JObject { ["text"] = LM.Get("tdip_ruler_pact"), ["hex"] = "#E8BC55", ["term"] = "" });
            row["ties"] = list;
            rows.Add(row);
        }
        return new JObject { ["rows"] = rows };
    }

    private static JArray TiesJson(IEnumerable<DiplomacyLedger.Tie> ties) => new(ties.Take(5).Select(tie => new JObject
    {
        ["text"] = TerminalIntel.Strip(tie.text), ["hex"] = tie.hex, ["term"] = TerminalIntel.Strip(DiplomacyLedger.TermText(tie) ?? "")
    }));

    // ───────── 一国 ─────────
    private static JObject RealmPageJson(Seat seat, Kingdom other)
    {
        Kingdom realm = seat.Realm;
        PersonView ruler = other.RulerPerson();
        JObject json = RealmRow(seat, other);
        (string rel, string mark) = RelationOf(seat, other);
        float ratio = ArmyRatio(other, realm);
        Kingdom dread = other.getWars().Where(war => war?.data != null && !war.hasEnded()).Select(war => WarFoe(war, other)).FirstOrDefault(foe => Standing(foe) && foe != realm) ??
                        DiplomacyLedger.NeighboursOf(other).Where(next => Standing(next) && !DiplomacyLedger.SameBloc(next, other) && next != realm)
                            .OrderByDescending(next => next.GetNationalPower()).FirstOrDefault();
        City coveted = DiplomacyLedger.Opinion(other, realm) < 0 ? EnvoyCity(realm, other) : null;
        bool person = ruler.Alive && ruler.Identity != null;
        json["rel"] = rel;
        json["mark"] = mark;
        json["title"] = TerminalIntel.Strip(other.GetKingdomFullName());
        json["cities"] = CityCount(other);
        json["age"] = person ? Math.Max(0, ruler.Age) : -1;
        json["want"] = coveted != null ? coveted.GetCityName() : person ? LM.Get("life_want_" + LifeWant(ruler)) : "";
        json["fear"] = dread != null ? DipF("tdip_dread", DipName(dread)) : person ? LM.Get("life_fear_" + LifeFear(ruler)) : "";
        json["force"] = ratio >= 10f ? LM.Get("tdip_force_far") : DipF("tdip_force", Mathf.Max(0.1f, Mathf.RoundToInt(ratio * 10f) / 10f));
        json["line"] = RealmNamingSystem.LineOf(other) ?? "";
        json["court"] = ModernCourt(other);
        json["state"] = ModernOf(realm) != null && ModernOf(other) != null;
        json["parts"] = new JArray((DiplomacyLedger.OpinionOf(other, realm)?.results ?? new Dictionary<OpinionAsset, int>()).Where(part => part.Value != 0)
            .GroupBy(part => OpinionLabel(part.Value > 0 || string.IsNullOrEmpty(part.Key.translation_key_negative) ? part.Key.translation_key : part.Key.translation_key_negative)).Select(group => new JObject { ["n"] = group.Key, ["v"] = group.Sum(part => part.Value) })
            .OrderByDescending(part => Math.Abs((int)part["v"])).Take(5));
        json["ties"] = TiesJson(DiplomacyLedger.Ties(realm, other));
        json["months"] = EnvoyMonths(seat, other);
        json["greet"] = GreetCost(realm);
        json["groups"] = new JArray(DealGroups.Select(group => new JObject
        {
            ["id"] = group.id, ["items"] = new JArray(group.cells.Select(cell => DealCell(seat, other, cell)))
        }));
        return json;
    }

    private static JObject DealCell(Seat seat, Kingdom other, string[] choices)
    {
        string picked = null, reason = null;
        foreach (string choice in choices)
        {
            picked = choice;
            reason = DealBlock(seat, other, choice);
            if (reason == null) break;
        }
        var cell = new JObject { ["id"] = picked, ["name"] = LM.Get("tdip_a_" + picked), ["table"] = ScaleDeals.ContainsKey(picked) };
        if (reason != null) cell["off"] = reason;
        if (seat.Orders.Any(order => order.State == "sent" && order.Kind == "diplo" && order.Target == other.id && order.Arg == picked)) cell["sent"] = true;
        return cell;
    }

    // 办不成的缘由；办得成给空
    private static string DealBlock(Seat seat, Kingdom other, string action)
    {
        Kingdom realm = seat.Realm;
        if (action == Trade) return realm.isInWarWith(other) ? Words("diplomacy_reason_at_war") : null;
        if (action == Submit) return SubmitBlock(realm, other, out _) is string no ? Words(no) : null;
        if (action == "opinion_up")
            return realm.isInWarWith(other) ? Words("diplomacy_reason_at_war") : realm.GetMoney() < GreetCost(realm) ? LM.Get("tdip_no_money") : null;
        if (action == "ally" && HostOf(other, seat) != null && !Allied(realm, other) || action == "leave_alliance" && Allied(realm, other)) return null;
        // 已许了道的不再借；换长约先撤旧约
        if (action is "access_short" or "access_long" && MilitaryAccessSystem.Find(other, realm) != null) return Words("diplomacy_reason_already");
        string reason = DiplomacyActions.Check(ActionOf(action), realm, other);
        if (reason == null && action == "marry" && !RoyalMarriageSystem.HasMatch(realm, other)) reason = "diplomacy_reason_no_match";
        return reason == null ? null : Words(reason);
    }

    // 修好：送一份礼，两国情面添几分(不是神力好感，见 EnvoyBook)
    private static int GreetCost(Kingdom realm) => TerminalDiplomacyRules.Config.greet_cost * CityCount(realm);

    private static string Greet(Kingdom realm, Kingdom other)
    {
        int cost = GreetCost(realm);
        if (realm.isInWarWith(other)) return "diplomacy_reason_at_war";
        if (realm.GetMoney() < cost) return "tdip_no_money";
        realm.AddMoney(-cost, TreasuryCategory.Diplomacy);
        other.AddMoney(cost, TreasuryCategory.Diplomacy);
        EnvoyBook.Shift(realm, other, TerminalDiplomacyRules.Config.greet_gain);
        return null;
    }

    // ───────── 议价 ─────────
    private sealed class Speaker
    {
        public PersonView Person;
        public int Tongue, Tie, Awe;
        public bool Greedy, General;
    }

    // 派得出去的使臣：朝中口才最好的两位，加一位带兵的(军威)
    private static List<Speaker> Speakers(Seat seat, Kingdom other)
    {
        Kingdom realm = seat.Realm;
        PersonalClanIdentity ruler = other.RulerPerson().Identity;
        float ratio = ArmyRatio(realm, other);
        Speaker Make(PersonView person, bool general)
        {
            PersonalTie tie = ruler == null ? null : person.Identity.ties?.FirstOrDefault(found => found?.other == ruler.id);
            bool kin = ruler?._specificClan != null && person.Identity._specificClan == ruler._specificClan;
            return new Speaker
            {
                Person = person, General = general, Tongue = Tongue(person), Tie = tie?.kind == PersonalTieSystem.Rival ? -1 : tie != null || kin ? 1 : 0,
                Awe = !general ? 0 : ratio >= 1.2f ? 1 : ratio <= 0.8f ? -1 : 0, Greedy = person.HasTrait("greedy")
            };
        }
        List<Speaker> list = Ministers(seat, seat.Who).Where(person => person.Adult).Select(person => Make(person, false))
            .OrderByDescending(speaker => speaker.Tongue + speaker.Tie * 15).ToList();
        long self = seat.Who.Identity?.id ?? -1L;
        Speaker soldier = CorpsSystem.Of(realm).Where(CorpsSystem.HasGeneral).Select(CorpsSystem.GeneralView)
            .Where(person => person.Alive && person.Identity != null && person.Identity.id != self)
            .Take(12).Select(person => Make(person, true)).OrderByDescending(speaker => speaker.Tongue).FirstOrDefault();
        if (soldier == null) return list.Take(MaxSpeakers).ToList();
        list = list.Where(speaker => speaker.Person.Identity.id != soldier.Person.Identity.id).Take(MaxSpeakers - 1).ToList();
        list.Add(soldier);
        return list;
    }

    // 这桩事的分量：要价；要价太小的照它全国的一点算，免得口才一点用没有
    private static int DealScale(int need, Kingdom other) =>
        Math.Max(10, Math.Max(Math.Abs(need), (int)Math.Round(PeaceTermRules.RealmValue(other) * TerminalDiplomacyRules.Config.scale_share)));

    // 手机选的使臣("e:族谱编号")：至多带一位
    private static IEnumerable<string> SpeakerOf(string choice) =>
        (choice ?? "").Split(',').Where(part => part.StartsWith(SpeakerTag, StringComparison.Ordinal) && long.TryParse(part.Substring(SpeakerTag.Length), out _)).Take(1);

    private static int SpeakerBonus(Speaker speaker, int scale) =>
        TerminalDiplomacyRules.Persuasion(TerminalDiplomacyRules.Config, scale, speaker.Tongue, speaker.Tie, speaker.Awe);

    // 谈没谈成：天平上的差额加使臣的游说，再看成算。choice 里 "e:族谱编号" 是使臣；aside 是使臣误事的一句话
    private static bool Persuaded(Seat seat, string choice, Kingdom other, List<Term> terms, int need, out string aside)
    {
        aside = "";
        TerminalDiplomacyConfig rules = TerminalDiplomacyRules.Config;
        int scale = DealScale(need, other), margin = terms.Sum(term => term.Give ? term.Value : -term.Value) - need;
        string tag = SpeakerOf(choice).FirstOrDefault();
        Speaker speaker = tag == null || !long.TryParse(tag.Substring(SpeakerTag.Length), out long kin) ? null
            : Speakers(seat, other).FirstOrDefault(found => found.Person.Identity.id == kin);
        if (speaker != null)
        {
            int bonus = SpeakerBonus(speaker, scale);
            if (speaker.Greedy && bonus > 0 && UnityEngine.Random.value < rules.bribe)
            {
                bonus = 0;
                aside = " " + DipF("tdip_bribed", speaker.Person.Name);
            }
            margin += bonus;
        }
        return UnityEngine.Random.value < TerminalDiplomacyRules.DealOdds(rules, margin, scale, speaker != null);
    }

    private static JObject TableJson(Seat seat, Kingdom other, string deal)
    {
        EnvoyCase item = deal == "case" ? CasesOf(seat).FirstOrDefault(found => found.from == other.id) : null;
        if (item == null && !ScaleDeals.ContainsKey(deal)) return null;
        TerminalDiplomacyConfig rules = TerminalDiplomacyRules.Config;
        int need = item != null ? EnvoyNeed(seat, item, other) : Need(deal, seat.Realm, other), scale = DealScale(need, other);
        List<Term> terms = TermOptions(seat.Realm, other);
        bool human = item == null && HostOf(other, seat) != null;
        JObject json = RealmRow(seat, other);
        json["deal"] = deal;
        json["title"] = LM.Get(item != null ? "tdip_c_" + item.kind : "tdip_a_" + deal);
        json["need"] = need;
        json["scale"] = scale;
        json["slack"] = rules.slack;
        json["near"] = rules.near;
        json["human"] = human;
        json["months"] = item != null ? 0 : EnvoyMonths(seat, other);
        if (item != null)
        {
            json["case"] = item.id;
            json["kind"] = item.kind;
        }
        else if (DealBlock(seat, other, deal) is string off) json["off"] = off;
        json["terms"] = new JArray(terms.Where(term => term.Value != 0).Select(term => new JObject
        {
            ["id"] = term.Id, ["give"] = term.Give, ["money"] = term.Money, ["value"] = term.Value, ["label"] = TerminalIntel.Strip(term.Label), ["kind"] = term.Kind ?? ""
        }));
        json["speakers"] = new JArray((human ? new List<Speaker>() : Speakers(seat, other)).Select(speaker => new JObject
        {
            ["kin"] = speaker.Person.Identity.id.ToString(), ["name"] = speaker.Person.Name, ["look"] = Look(speaker.Person, seat.Realm), ["tongue"] = speaker.Tongue,
            ["bonus"] = SpeakerBonus(speaker, scale),
            ["note"] = LM.Get(speaker.Tie > 0 ? "tdip_s_friend" : speaker.Tie < 0 ? "tdip_s_rival" : speaker.Greedy ? "tdip_s_greedy" : speaker.Awe > 0 ? "tdip_s_awe"
                : speaker.General ? "tdip_s_soldier" : "tdip_s_plain")
        }));
        return json;
    }

    // ───────── 天平上新添的几样条件：互不相犯、撤军、质子、借道 ─────────
    private static void AddDealTerms(List<Term> terms, Kingdom payer, Kingdom taker, bool give, string side)
    {
        if (payer.isInWarWith(taker)) return;
        TerminalDiplomacyConfig rules = TerminalDiplomacyRules.Config;
        // 越强的一方许下不动兵，越值钱
        float press = Mathf.Clamp((float)(payer.GetNationalPower() / Math.Max(1d, taker.GetNationalPower())), 0.3f, 2f);
        void Put(string kind, double share, double weight, string label) => terms.Add(new Term
        {
            Id = side + ":x:" + kind, Give = give, Kind = kind, Value = Math.Max(1, (int)Math.Round(PeaceTermRules.RealmValue(taker) * share * weight)), Label = label
        });
        double ended = World.world.diplomacy?.getRelation(payer, taker)?.data?.timestamp_last_war_ended ?? -1d;
        if (!WarGate.Forbidden(payer, taker) && (ended <= 0d || Date.getYearsSince(ended) >= SimGlobals.m.minimum_years_between_wars))
            Put("truce", rules.truce_share, press, DipF("tdip_t_truce", SimGlobals.m.minimum_years_between_wars));
        if (WarMuster.Against(payer, taker)) Put("withdraw", rules.withdraw_share, press, LM.Get("tdip_t_withdraw"));
        // 质子只管得住属国(见 HostageSystem)
        if (SubjectOf(payer, taker) && !HostageSystem.HostageOf(payer).Alive) Put("hostage", rules.hostage_share, 1d, LM.Get("tdip_t_hostage"));
        if (MilitaryAccessSystem.Find(payer, taker) == null && DiplomacyActions.Check(ActionOf("access_short"), taker, payer) == null)
            Put("access", rules.passage_share, 1d, LM.Get("tdip_a_access_short"));
    }

    // 真 = 这样条件归这里兑现
    private static bool SettleDeal(Term term, Kingdom payer, Kingdom taker)
    {
        switch (term.Kind)
        {
            case "truce":
                Truce(payer, taker);
                return true;
            case "withdraw":
                WarMuster.StandDown(payer, taker);
                return true;
            case "hostage":
                HostageSystem.Send(taker, payer);
                return true;
            case "access":
                DiplomacyActions.Do(ActionOf("access_short"), taker, payer, DiplomacyActions.Goals[0]);
                return true;
            default: return false;
        }
    }
}
