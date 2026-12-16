using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 身份玩法的底子(用户 2026-12-16 "后宫, 皇帝, 皇子, 世家, 边将, 官员, 普通领主, 国王, 城主都没有很好玩和代入感"，
// 参考稿 Tasks/ui-mockups/persona-scenes.png)：九种身份共用一套——
//   · 眼前：有人上门、有话说，三样抉择各写明代价，定了有下文(TerminalHost.LifeStories)；
//   · 人物：身边的人记得往日的事(feel、memories)，谈心、送礼、结盟、设局；
//   · 前程：钱粮、部曲、人望、党羽四样家底，城主如何做到皇帝的几条路与眼下差什么(TerminalHost.LifeRise)；
//   · 家业：立继承人、生前交割、教养；死后席位自己跳到子嗣身上(TerminalHost.LifeHeirs)。
// 席位跟的是同一个人：他得了军就成统领、入了朝就成朝官、登了位就成君主，丢了位子就成闲居之人。
// 后宫、城主、闲居没有专门的席位，都用 seat.LifeKin；皇子、世家子弟、边将、官员、君主照旧用各自的席位，外加这一套。
// 数值与故事在 Scripts/Regimes/Configs/LifeStories.json；进度随模组存档(SaveData.terminal_lives)
public sealed class LifeMemory
{
    public long who = -1;
    public string text = "";
    public int delta, year;
}

public sealed class LifeArc
{
    public string id, stage;
    // 几时到的这一步、来的是谁(族谱编号；没有真人的记说法 npc)
    public int since;
    public long who = -1;
    public string npc;
}

public sealed class LifeRecord
{
    public long id;
    public string role = "";
    public int ap = 3, quarter = int.MinValue, month = int.MinValue;
    // 家底：人望(0~100)、党羽(0~100)、部曲(人)、田产(处)
    public float fame = -1f, allies;
    public int retinue, estate;
    public Dictionary<string, float> gauges = new();
    public Dictionary<long, float> feel = new();
    public List<LifeMemory> memories = new();
    // 故事：眼下这一件、下一件最早几时、演过的几时了结、这一件走过的步子、刚定下那一样的下文
    public LifeArc arc;
    public int arcNext = int.MinValue;
    public Dictionary<string, int> done = new();
    public List<string> beats = new();
    public string outcome;
    public Dictionary<string, float> outcomeGain = new();
    public bool outcomeWon;
    // 家业：立的继承人、生前交割给各人的钱、自己受过的教养(四才各加几点)
    public long heir = -1;
    public Dictionary<long, int> given = new();
    public int[] taught = new int[4];
    // 一生经过的身份、几时坐上的、定过几桩事(身后那一屏用)
    public List<string> walks = new();
    public int since = int.MinValue, deeds;
    public List<string> log = new();
}

public static class LifeBook
{
    public static readonly Dictionary<long, LifeRecord> Records = new();

    public static void ResetWorldState() => Records.Clear();

    public static List<LifeRecord> Save() => Records.Values.ToList();

    public static void Load(List<LifeRecord> saved)
    {
        Records.Clear();
        if (saved == null) return;
        foreach (LifeRecord record in saved)
        {
            if (record == null || record.id <= 0) continue;
            if (record.taught == null || record.taught.Length < 4) record.taught = new int[4];
            Records[record.id] = record;
        }
    }

    public static LifeRecord Of(PersonView person)
    {
        long id = person.Identity?.id ?? -1L;
        if (id <= 0) return null;
        if (!Records.TryGetValue(id, out LifeRecord record)) Records[id] = record = new LifeRecord { id = id, ap = LifeStoryRules.Config.ap };
        if (record.fame < 0f) record.fame = Mathf.Clamp(10f + person.Renown / 12f, 5f, 60f);
        return record;
    }
}

public static partial class TerminalHost
{
    // 这一轮里这个席位做的人与他的处境(都从世界里现取，不留着)
    private sealed class LifeScene
    {
        public Seat Seat;
        public PersonView Me, Lord;
        public string Role;
        public Kingdom Realm;
        public City City;
        public LifeRecord Record;
        public Empire Empire => Realm?.GetEmpire();
        public bool Ruler => Seat.Held;
    }

    private static PersonView LifeOf(long kin) => kin > 0 ? PersonView.Of(SpecificClanManager.getPerson(kin)) : default;

    private static bool LifeMode(Seat seat) => !seat.Held && seat.LifeKin > 0;

    // 席位眼下做的是哪一位(族谱编号)，不论哪种席位
    private static long LifeKinOf(Seat seat) =>
        seat.Held ? seat.Who.Identity?.id ?? -1L
            : seat.PrinceKin > 0 ? seat.PrinceKin : seat.GentryKin > 0 ? seat.GentryKin
            : seat.GeneralKin > 0 ? seat.GeneralKin : seat.OfficialKin > 0 ? seat.OfficialKin : seat.LifeKin;

    private static bool LifeTaken(long kin, Seat except) =>
        kin > 0 && SeatByToken.Values.Any(seat => seat != except && seat.Possessor == null && LifeKinOf(seat) == kin);

    private static void LifeClear(Seat seat) =>
        seat.PrinceKin = seat.GentryKin = seat.GeneralKin = seat.OfficialKin = seat.LifeKin = -1;

    // 后宫的位份不是官
    private static bool IsHaremSeat(this OfficeObject office) => office.leader_select_method == LeaderSelectMethod.Harem;

    private static bool IsCourtSeat(OfficeObject office) =>
        office != null && !(office.is_local && office.meta_object is City) && !office.IsHaremSeat() && office.ThroneRealm == null;

    // 后宫：她的夫君(在位之君)；夫君不在了、儿子在位的，认儿子(太后)
    private static PersonView LifeHusband(PersonView me, out Kingdom realm)
    {
        realm = null;
        PersonalClanIdentity self = me.Identity;
        if (self == null || me.Male) return default;
        foreach (Kingdom kingdom in CandidateRealms(me.Kingdom))
        {
            PersonView ruler = kingdom.RulerPerson();
            if (!ruler.Alive || ruler.Identity == null || ruler.Identity.id == self.id) continue;
            if (ruler.Identity.mother != self.id && Consorts(ruler).All(consort => consort.Identity.id != self.id)) continue;
            realm = kingdom;
            return ruler;
        }
        return default;
    }

    private static string LifeRole(Seat seat, PersonView me)
    {
        if (seat.Held)
            return Role(seat.Realm) switch
            {
                "emperor" => "emperor", "official" => "official", "king" => EmpireFormationService.IsSubject(seat.Realm) ? "lord" : "king", _ => "lord"
            };
        if (seat.PrinceKin > 0) return "prince";
        if (seat.GentryKin > 0) return "gentry";
        if (seat.GeneralKin > 0) return "general";
        if (seat.OfficialKin > 0) return "official";
        if (CityLeaders.CityOf(me) != null) return "mayor";
        return !me.Male && LifeHusband(me, out _).Exists ? "consort" : "idle";
    }

    private static LifeScene LifeSceneOf(Seat seat)
    {
        if (seat.Possessor != null) return null;
        PersonView me = seat.Held ? seat.Who : LifeOf(LifeKinOf(seat));
        if (!me.Alive || me.Identity == null) return null;
        LifeRecord record = LifeBook.Of(me);
        if (record == null) return null;
        var scene = new LifeScene { Seat = seat, Me = me, Record = record, Role = LifeRole(seat, me), Realm = seat.Held ? seat.Realm : me.Kingdom };
        if (scene.Role == "consort") scene.Lord = LifeHusband(me, out scene.Realm);
        else if (scene.Role == "prince")
        {
            Kingdom home = FatherRealm(me, out PersonView father);
            scene.Lord = father;
            scene.Realm = home ?? me.Kingdom;
        }
        else if (seat.Held)
            // 成员国之君的主君是皇帝；独立之君、皇帝没有主君
            scene.Lord = scene.Empire != null && scene.Empire.CoreKingdom != seat.Realm ? scene.Empire.EmperorPerson : default;
        else
        {
            if (scene.Role == "general" && CorpsRealm(CorpsSystem.CorpsOf(me)) is { } camp) scene.Realm = camp;
            PersonView ruler = scene.Realm?.RulerPerson() ?? default;
            // 流官行政区的主官也是臣子：在他治下的认皇帝
            if (scene.Empire != null && (!ruler.Exists || !Hereditary(scene.Realm))) ruler = scene.Empire.EmperorPerson;
            scene.Lord = ruler.Alive && ruler.Identity != null && ruler.Identity.id != me.Identity.id ? ruler : default;
        }
        scene.City = seat.Held ? seat.Realm?.capital : CityLeaders.CityOf(me) ?? me.City ?? scene.Realm?.capital;
        if (scene.City?.data == null || scene.City.isRekt()) scene.City = null;
        return scene;
    }

    // ───────── 每秒 ─────────
    private static void RunLife(Seat seat)
    {
        if (seat.Possessor != null) return;
        using var profile = FrameProfiler.Measure("终端·身份玩法");
        if (LifeMode(seat))
        {
            // 这几种身份没有专门的席位替它看生死：身故在这里腾位，下面再传给子嗣
            PersonView me = LifeOf(seat.LifeKin);
            if (me.Alive) LifeShift(seat);
            else
            {
                string name = me.Name, realm = NameOf(me.Kingdom);
                seat.LifeKin = -1;
                seat.Vacate("dead");
                seat.FormerRuler = name;
                seat.FormerRealm = realm;
            }
        }
        long now = LifeKinOf(seat);
        if (now != seat.LifeSeen) LifePassed(seat, now);
        LifeScene scene = LifeSceneOf(seat);
        if (scene == null) return;
        // 记下这一轮坐的是哪种席位：皇子、世家、边将身后的家财由各自的接班办过了，不重复给
        seat.LifeSeenSeat = seat.Held ? "ruler" : seat.PrinceKin > 0 || seat.GentryKin > 0 || seat.GeneralKin > 0 ? "own" : "";
        LifeRecord record = scene.Record;
        int month = MonthNow();
        if (record.since == int.MinValue) record.since = month;
        if (record.role != scene.Role)
        {
            bool first = record.role.Length == 0;
            record.role = scene.Role;
            record.walks.Add(scene.Role);
            if (record.walks.Count > 12) record.walks.RemoveAt(0);
            // 换了身份：旧身份上没了结的事不作数
            if (first) LifeSeed(scene);
            else
            {
                record.arc = null;
                record.beats.Clear();
                LifeLog(record, string.Format(LM.Get("life_log_shift"), LM.Get("life_role_" + scene.Role)));
            }
        }
        if (record.month == month) return;
        record.month = month;
        int income = record.estate * LifeStoryRules.Config.estate_income;
        if (LifeMode(seat) && LifeStoryRules.Config.income.TryGetValue(scene.Role, out int wage)) income += wage;
        if (income > 0) scene.Me.AddMoney(income);
        if (record.quarter == int.MinValue) record.quarter = month / 3;
        if (month / 3 > record.quarter)
        {
            record.quarter = month / 3;
            record.ap = LifeStoryRules.Config.ap;
            LifeDrift(record);
        }
        LifeStoryMonth(scene, month);
    }

    // 头一回坐上：按身份给起步的部曲
    private static void LifeSeed(LifeScene scene)
    {
        if (scene.Record.retinue > 0) return;
        scene.Record.retinue = scene.Role switch
        {
            "mayor" => 60, "general" => 80, "gentry" => 50, "prince" => 30, "lord" or "king" or "emperor" => 200, _ => 10
        };
    }

    // 每季：各样自己慢慢回落；久不走动的交情淡了
    private static void LifeDrift(LifeRecord record)
    {
        record.allies = Mathf.Max(0f, record.allies - 1f);
        foreach (string key in record.gauges.Keys.ToList())
            record.gauges[key] = Mathf.MoveTowards(record.gauges[key], LifeBase(key), 1f);
        foreach (long kin in record.feel.Keys.ToList())
        {
            float value = Mathf.MoveTowards(record.feel[kin], 0f, 0.5f);
            if (Mathf.Approximately(value, 0f) && record.memories.All(memory => memory.who != kin)) record.feel.Remove(kin);
            else record.feel[kin] = value;
        }
    }

    // 闲居、城主、后宫的席位：他得了别的身份(登位、领军、入朝)，席位跟着转过去
    private static void LifeShift(Seat seat)
    {
        PersonView me = LifeOf(seat.LifeKin);
        if (!me.Alive) return;
        if (RulingRealm(me) != null && me.Id >= 0 ? TakenBy(me.Id, seat) == null
            : CorpsSystem.CorpsOf(me) != null || CityLeaders.CityOf(me) == null && me.Kingdom?.GetEmpire() != null && IsCourtSeat(me.GetOffice()))
            LifeRoute(seat, me);
    }

    // 把席位放到这个人身上：照他眼下的真实处境归到哪种席位
    private static bool LifeRoute(Seat seat, PersonView person)
    {
        long kin = person.Identity?.id ?? -1L;
        if (!person.Alive || kin <= 0 || LifeTaken(kin, seat)) return false;
        if (RulingRealm(person) != null && person.Id >= 0) return Assign(seat, person.Id);
        seat.Vacate("none");
        LifeClear(seat);
        SpecificClan clan = ClanOf(person);
        bool mayor = CityLeaders.CityOf(person) != null;
        if (CorpsSystem.CorpsOf(person) != null)
        {
            seat.GeneralKin = kin;
            GeneralBook.Of(person);
        }
        else if (person.Male && FatherRealm(person, out _) != null)
        {
            seat.PrinceKin = kin;
            PrinceBook.Of(person);
        }
        else if (!mayor && person.Kingdom?.GetEmpire() != null && IsCourtSeat(person.GetOffice()))
        {
            seat.OfficialKin = kin;
            OfficialBook.Of(person);
        }
        else if (!mayor && person.Male && clan != null && clan.gentry && person.Age >= MinAdult)
        {
            seat.GentryKin = kin;
            GentryBook.Of(person);
        }
        else seat.LifeKin = kin;
        seat.NextState = seat.NextSight = 0f;
        return true;
    }

    private static void LifeLog(LifeRecord record, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        record.log.Insert(0, Date.getCurrentYear() + "·" + Date.getCurrentMonth() + " " + text);
        int max = LifeStoryRules.Config.log_max;
        if (record.log.Count > max) record.log.RemoveRange(max, record.log.Count - max);
    }

    // ───────── 四才 ─────────
    private static int[] LifeStats(LifeScene scene) => scene.Role switch
    {
        "prince" when PrinceBook.Of(scene.Me) is { } p => new[] { p.wen, p.wu, p.mou, p.de },
        "gentry" when GentryBook.Of(scene.Me) is { } g => new[] { g.wen, g.wu, g.mou, g.de },
        "general" when GeneralBook.Of(scene.Me) is { } j => new[] { j.wen, j.wu, j.mou, j.de },
        _ => LifeTalents(scene.Me, scene.Record)
    };

    // 天生的底子加受过的教养
    private static int[] LifeTalents(PersonView person, LifeRecord record)
    {
        int[] stats = PrinceBook.Talents(person.Identity.id, person);
        for (int i = 0; i < 4; i++) stats[i] = Mathf.Clamp(stats[i] + (record?.taught?[i] ?? 0), 5, 95);
        return stats;
    }

    // ───────── 选人页：后宫、城主的名单 ─────────
    private static JArray LifeLists(Seat seat)
    {
        float now = Time.realtimeSinceStartup;
        // 要扫各国各城：几秒算一回
        if (seat.LifeRoster != null && now < seat.NextLifeRoster) return seat.LifeRoster;
        seat.NextLifeRoster = now + 6f;
        var list = new JArray();
        foreach (RulerInfo info in Rulers().Where(info => info.Kind != "official").Take(24))
        {
            Kingdom realm = World.world.kingdoms.get(info.KingdomId);
            PersonView ruler = realm?.RulerPerson() ?? default;
            if (!ruler.Alive || ruler.Identity == null) continue;
            bool sonless = Brothers(ruler).Count == 0;
            foreach (PersonView consort in Consorts(ruler).Where(consort => consort.Adult && !consort.Male).Take(4))
                list.Add(LifeRow(seat, consort, "consort", realm, string.Format(LM.Get("life_pick_consort"), NameOf(realm), ruler.Name), sonless));
        }
        int n = 0;
        foreach (Kingdom realm in World.world.kingdoms.Where(kingdom => kingdom?.data != null && kingdom.isAlive() && !kingdom.wild && kingdom.cities != null)
                     .OrderByDescending(kingdom => kingdom.cities.Count))
        {
            if (n >= 30) break;
            foreach (City city in realm.cities.Where(city => city?.data != null && !city.isRekt()).OrderByDescending(city => city.getPopulationPeople()).Take(4))
            {
                PersonView head = CityHead(city, true);
                if (!head.Alive || !head.Adult || head.Identity == null || RulingRealm(head) != null) continue;
                float order = CityStabilitySystem.State(city)?.stability ?? 50f;
                list.Add(LifeRow(seat, head, "mayor", realm, string.Format(LM.Get("life_pick_mayor"), NameOf(realm), city.GetCityName()), order < 35f));
                if (++n >= 30) break;
            }
        }
        return seat.LifeRoster = list;
    }

    private static JObject LifeRow(Seat seat, PersonView person, string role, Kingdom realm, string sub, bool hot) => new()
    {
        ["kin"] = person.Identity.id.ToString(), ["name"] = person.Name, ["age"] = Math.Max(0, person.Age), ["role"] = role, ["sub"] = sub,
        ["look"] = Look(person, realm), ["taken"] = LifeTaken(person.Identity.id, seat), ["hot"] = hot
    };

    // ───────── 命令 ─────────
    private static bool LifeDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("life:", StringComparison.Ordinal)) return false;
        string what = id.Substring(5);
        if (!long.TryParse(target, out long kin)) kin = -1L;
        seat.NextState = 0f;
        if (what == "elegy")
        {
            seat.Elegy = null;
            return true;
        }
        if (!WorldReady()) return true;
        if (what == "take")
        {
            if (seat.Held || LifeTaken(kin, seat)) return true;
            PersonView person = LifeOf(kin);
            if (!person.Alive) return true;
            seat.Elegy = null;
            // 另择一人，不算传承
            seat.LifeSeen = -1;
            LifeRoute(seat, person);
            return true;
        }
        LifeScene scene = LifeSceneOf(seat);
        if (scene == null) return true;
        switch (what)
        {
            case "leave":
                if (seat.Held) break;
                LifeClear(seat);
                seat.LifeSeen = -1;
                seat.Vacate("none");
                break;
            case "ok":
                scene.Record.outcome = null;
                break;
            case "choose":
                LifeChoose(scene, choice);
                break;
            case "talk":
            case "gift":
            case "ally":
            case "scheme":
                LifeDeal(scene, what, kin);
                break;
            case "grow":
                LifeGrowAct(scene, choice);
                break;
            case "rise":
                LifeRise(scene, choice);
                break;
            case "heir":
            case "give":
            case "teach":
            case "handover":
                LifeFamily(scene, what, kin, choice);
                break;
        }
        return true;
    }

    // ───────── 给手机 ─────────
    private static void AddLife(JObject state, Seat seat)
    {
        if (seat.Possessor != null || state == null) return;
        try
        {
            if (seat.Elegy != null) state["elegy"] = seat.Elegy;
            if (!seat.Held && LifeKinOf(seat) <= 0)
            {
                state["lifes"] = LifeLists(seat);
                if (seat.LifeKindred.Count > 0) state["kindred"] = LifeKindredJson(seat);
                return;
            }
            LifeScene scene = LifeSceneOf(seat);
            if (scene != null) state["life"] = LifeJson(scene);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][身份玩法] 备页出错: {exception}");
        }
    }

    private static JObject LifeJson(LifeScene scene)
    {
        PersonView me = scene.Me;
        LifeRecord record = scene.Record;
        var json = new JObject
        {
            ["role"] = scene.Role, ["roleName"] = LifeText(scene, "life_role_" + scene.Role), ["kin"] = me.Identity.id.ToString(), ["name"] = me.Name,
            ["age"] = Math.Max(0, me.Age), ["look"] = Look(me, scene.Realm), ["realm"] = NameOf(scene.Realm), ["tint"] = FlagTint(scene.Realm),
            ["place"] = scene.City?.GetCityName() ?? "", ["ap"] = record.ap, ["apMax"] = LifeStoryRules.Config.ap, ["own"] = LifeMode(scene.Seat),
            ["title"] = LifeTitle(scene), ["stats"] = new JArray(LifeStats(scene).Cast<object>().ToArray()), ["adult"] = me.Adult,
            ["line"] = RealmNamingSystem.LineOf(scene.Realm) ?? "", ["modern"] = LifeGauge(scene, "modern") > 0f,
            ["log"] = new JArray(record.log.Cast<object>().ToArray())
        };
        WithFlag(json, scene.Realm);
        json["gauges"] = new JArray(LifeGaugeKeys(scene).Select(key =>
        {
            float value = LifeGauge(scene, key);
            return new JObject { ["k"] = key, ["n"] = LM.Get("life_g_" + key), ["v"] = float.IsNaN(value) ? 0 : Mathf.RoundToInt(value) };
        }));
        JObject arc = LifeArcJson(scene);
        if (arc != null) json["arc"] = arc;
        if (record.outcome != null)
            json["outcome"] = new JObject { ["text"] = record.outcome, ["won"] = record.outcomeWon, ["gain"] = LifeGains(record.outcomeGain) };
        json["people"] = LifePeopleJson(scene);
        json["assets"] = new JObject
        {
            ["money"] = LifePurse(scene), ["retinue"] = record.retinue, ["fame"] = Mathf.RoundToInt(record.fame),
            ["allies"] = Mathf.RoundToInt(LifeGauge(scene, "allies")), ["estate"] = record.estate
        };
        json["grow"] = LifeGrowJson(scene);
        json["paths"] = LifePathsJson(scene);
        json["family"] = LifeFamilyJson(scene);
        return json;
    }

    // 抬头那一行的身份：位份、城、官、军
    private static string LifeTitle(LifeScene scene)
    {
        PersonView me = scene.Me;
        switch (scene.Role)
        {
            case "consort":
                string rank = OfficeTitles(new List<PersonView> { me }, scene.Realm).Values.FirstOrDefault();
                if (!string.IsNullOrEmpty(rank)) return TerminalIntel.Strip(rank);
                return LifeText(scene, scene.Lord.Identity?.mother == me.Identity.id ? "life_title_dowager"
                    : scene.Lord.Identity?.hasLover() == true && scene.Lord.Identity.lover.identity == me.Identity.id ? "life_title_wife" : "life_title_consort");
            case "mayor":
                return OfficialPostName(scene.City?.GetOffice(), scene.City);
            case "general":
                CorpsData corps = CorpsSystem.CorpsOf(me);
                return corps != null ? TerminalIntel.Strip(CorpsSystem.Name(corps)) : LM.Get("life_role_general");
            case "official" when !scene.Seat.Held:
                OfficialPost(me, out OfficeObject office, out City city, out _, out _);
                return OfficialPostName(office, city) is { Length: > 0 } post ? post : LM.Get("life_role_idle");
            case "gentry" when ClanOf(me) is { } clan:
                return TerminalIntel.Strip(GentrySystem.JunWang(clan) ?? "");
            default:
                return LifeText(scene, "life_role_" + scene.Role);
        }
    }
}
