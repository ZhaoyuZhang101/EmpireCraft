using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 扮演帝国治下的官员(用户 2026-12-14 "我选了帝国治下的官员几乎就什么都干不了""也没有流官玩法"；
// 参考稿 Tasks/ui-mockups/shell-phone.png)：
//   · 选人页挑一位在任的官——中枢各官职的现任、朝廷直辖各城的长官。席位不领国，跟的是这个人；
//   · 官位是真的：任着哪个官职照官职表认(OfficeObject)，调任、升迁、外放、起复都是真的换官职(SetPerson)；
//   · 地方官「任上」：三年一任，考课四项(户口、钱粮、治安、教化)读本城的实数；每季三枚令牌施政，效果落在本城
//     (府库、民心、积弊、教化)；案牍三件一压；任满按考等、圣眷、座主、门路定升、调、留；
//   · 京官「朝堂」：在议的奏疏附议、驳议(给批红加一项砝码)；查访、弹劾(查实了走律法 Prosecute，两人结怨)；
//     举荐(把人任到空缺上，结成座主门生)；替本派上奏；
//   · 人脉读个人恩怨(PersonalTieSystem)；进退：密折、投帖入派、立党、请外放、乞休、起复。
// 数值都在 Scripts/Regimes/Configs/OfficialSeatRules.json；进度随模组存档(SaveData.terminal_official)
public sealed class OfficialCase
{
    public string kind;
    public string arg;
    public long who = -1;
    public int month;
}

public sealed class OfficialRecord
{
    public long id;
    public float favor = -1f, repute;
    public int tokens = 3, quarter = int.MinValue, heat;
    // 任着的官职、哪个月到任的、官名(离任后留着给页面写"前某官")
    public long post = -1;
    public int postSince = int.MinValue;
    public string postName = "";
    public long cityId = -1;
    // 到任时本城的数(考课拿现在的同它比)
    public int basePop;
    public long baseRemit = -1;
    // 兴学：到哪个月为止本城教化有加成
    public int school = int.MinValue;
    public string plea = "";
    public bool greased;
    public List<OfficialCase> cases = new();
    // 查访攒下的证据(人物编号 → 0~10)，眼下盯着谁、哪条罪
    public Dictionary<long, int> evidence = new();
    public long target = -1;
    public string crime = "graft";
    // 这道奏疏表过态了(记奏疏上奏的时刻)
    public double voiced = -1d;
    public int lastGrade = -1;
    public List<string> log = new();
}

public static class OfficialBook
{
    public static readonly Dictionary<long, OfficialRecord> Records = new();

    public static void ResetWorldState() => Records.Clear();

    public static List<OfficialRecord> Save() => Records.Values.ToList();

    public static void Load(List<OfficialRecord> saved)
    {
        Records.Clear();
        if (saved == null) return;
        foreach (OfficialRecord record in saved)
            if (record != null && record.id > 0) Records[record.id] = record;
    }

    public static OfficialRecord Of(PersonView person)
    {
        long id = person.Identity?.id ?? -1L;
        if (id <= 0) return null;
        if (!Records.TryGetValue(id, out OfficialRecord record)) Records[id] = record = new OfficialRecord { id = id };
        if (record.favor < 0f)
        {
            OfficialSeatConfig rules = OfficialSeatRules.Config;
            record.favor = rules.favor_start;
            record.repute = rules.repute_start + (person.HasTrait("honest") ? 15f : person.HasTrait("greedy") ? -10f : 0f) + Mathf.Min(20f, person.Renown / 20f);
            record.tokens = rules.tokens;
        }
        return record;
    }

    // 兴学的城：教化的强度加一截(见 CultureRadiation 算各城施教强度那一处)
    public static float SchoolBonus(City city)
    {
        if (city?.data == null || Records.Count == 0 || World.world == null) return 0f;
        int month = (int)(World.world.getCurWorldTime() / 5.0);
        long id = city.getID();
        foreach (OfficialRecord record in Records.Values)
            if (record.cityId == id && record.school > month) return OfficialSeatRules.Config.school_bonus;
        return 0f;
    }
}

public static partial class TerminalHost
{
    private static readonly Dictionary<string, string> OfficialActIcons = new()
    {
        ["farm"] = "wheat", ["school"] = "open_book", ["road"] = "road_connect", ["judge"] = "sentencing", ["relief"] = "ding", ["survey"] = "farmland"
    };

    private static readonly string[] OfficialMarkKeys = { "pop", "remit", "order", "edify" };
    private static readonly string[] OfficialMarkIcons = { "people", "ingots", "shield", "edification" };
    private static readonly string[] OfficialCrimes = { "graft", "abuse", "neglect" };

    // ───────── 席位 ─────────
    private static PersonView OfficialOf(Seat seat) => seat.OfficialKin > 0 ? PersonView.Of(SpecificClanManager.getPerson(seat.OfficialKin)) : default;

    private static bool OfficialMode(Seat seat) => !seat.Held && seat.OfficialKin > 0;

    private static bool OfficialTaken(long kin, Seat except) =>
        SeatByToken.Values.Any(seat => seat != except && (seat.OfficialKin == kin || seat.LifeKin == kin || seat.GentryKin == kin || seat.PrinceKin == kin ||
                                                        seat.GeneralKin == kin || seat.Held && seat.Who.Identity?.id == kin));

    // 他眼下的官：任着的官职、做长官的城(京官为空)、所在之国、哪一朝。都没有就是闲居
    private static string OfficialPost(PersonView me, out OfficeObject office, out City city, out Kingdom realm, out Empire court)
    {
        office = me.GetOffice();
        city = CityLeaders.CityOf(me);
        if (city == null && office != null && office.is_local && office.meta_object is City seatCity) city = seatCity;
        if (city != null && office == null) office = city.GetOffice();
        realm = city?.kingdom ?? me.Kingdom;
        court = realm?.GetEmpire();
        return city != null ? "city" : office != null ? "court" : "idle";
    }

    private static string OfficialPostName(OfficeObject office, City city)
    {
        // 城的长官取带官名的全称；中枢的官不带国名(带了就各官都叫国名)
        string name = office == null ? "" : TerminalIntel.Strip((office.is_local && office.meta_object is City
            ? office.GetName(office.meta_object) : office.GetOfficeName()) ?? "");
        return name.Length > 0 ? name : city != null ? city.GetCityName() : "";
    }

    // 朝廷直辖的城：帝国中央之国的城，连流官行政区(不世袭的成员国)的城
    private static IEnumerable<City> CourtCities(Empire court)
    {
        if (court?.data == null) yield break;
        foreach (City city in court.AllCities())
        {
            if (city?.data == null || city.isRekt() || city.kingdom == null || city.kingdom.wild) continue;
            if (city.kingdom == court.CoreKingdom || !Hereditary(city.kingdom)) yield return city;
        }
    }

    private static IEnumerable<OfficeObject> CourtOffices(Empire court)
    {
        foreach (OfficeObject office in court?.data?.centerOffice?.GetAllOffices(court) ?? new List<OfficeObject>())
            // 后宫的位份不是官
            if (office != null && !(office.is_local && office.meta_object is City) && office.ThroneRealm == null &&
                office.leader_select_method != LeaderSelectMethod.Harem) yield return office;
    }

    private static bool OfficialEligible(PersonView person) =>
        person.Alive && person.Adult && (person.Identity?.id ?? -1L) > 0 && RulingRealm(person) == null;

    // 选人页的官员名单：各帝国(城多的在前)中枢各官的现任、直辖各城的长官(人多的城在前)
    private static JArray OfficialList(Seat seat)
    {
        var list = new JArray();
        if (ModClass.EMPIRE_MANAGER == null) return list;
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        var seen = new HashSet<long>();
        IEnumerable<Empire> empires = ModClass.EMPIRE_MANAGER
            .Where(empire => empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom?.data != null)
            .OrderByDescending(empire => empire.AllCities().Count()).Take(rules.roster_empires);
        foreach (Empire court in empires)
        {
            string courtName = TerminalIntel.Strip(court.GetEmpireName() ?? "");
            void Take(PersonView person, string post, string kind, Kingdom realm)
            {
                if (!OfficialEligible(person)) return;
                long kin = person.Identity.id;
                if (!seen.Add(kin)) return;
                list.Add(new JObject
                {
                    ["kin"] = kin.ToString(), ["name"] = person.Name, ["age"] = Math.Max(0, person.Age), ["post"] = post, ["kind"] = kind,
                    ["court"] = courtName, ["look"] = Look(person, realm), ["taken"] = OfficialTaken(kin, seat)
                });
            }
            int n = 0;
            foreach (OfficeObject office in CourtOffices(court))
            {
                if (n >= rules.roster_per_empire) break;
                PersonView holder = office.GetHolder();
                if (!holder.Exists) continue;
                int before = list.Count;
                // 兼着几个官的，照他本人页面上显示的那个官写
                Take(holder, OfficialPostName(holder.GetOffice() ?? office, null), "court", court.CoreKingdom);
                if (list.Count > before) n++;
            }
            n = 0;
            foreach (City city in CourtCities(court).OrderByDescending(city => city.getPopulationPeople()))
            {
                if (n >= rules.roster_per_empire) break;
                PersonView head = CityHead(city, true);
                if (!head.Exists) continue;
                int before = list.Count;
                Take(head, OfficialPostName(city.GetOffice(), city), "city", city.kingdom);
                if (list.Count > before) n++;
            }
        }
        return list;
    }

    // ───────── 考课 ─────────
    private static long OfficialRemit(City city)
    {
        try
        {
            return TreasurySystem.Report(city).transfer_out;
        }
        catch (Exception)
        {
            return 0L;
        }
    }

    // 四项的分(户口、钱粮、治安、教化)
    private static int[] OfficialMarks(OfficialRecord record, City city, Empire court)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        int pop = OfficialSeatRules.Growth(city.getPopulationPeople(), record.basePop, rules.pop_scale);
        // 解款是按一年滚动记的：到任头一年账还没滚满，底数跟着涨到滚满为止，免得一上来就满分
        long remitNow = OfficialRemit(city);
        if (remitNow > record.baseRemit && (record.baseRemit <= 0 || MonthNow() - record.postSince < 12)) record.baseRemit = remitNow;
        int remit = OfficialSeatRules.Growth(remitNow, record.baseRemit, rules.remit_scale);
        int order = Mathf.RoundToInt(Mathf.Clamp(CityStabilitySystem.State(city)?.stability ?? 50f, 0f, 100f));
        City capital = court?.CoreKingdom?.capital ?? city.kingdom?.capital;
        float share = capital != null ? CultureRadiation.Share(city, LayerCityCache.Culture(capital)) : -1f;
        int edify = share < 0f ? 50 : Mathf.RoundToInt(Mathf.Clamp01(share) * 100f);
        return new[] { pop, remit, order, edify };
    }

    // 考等(0 上 … 4 下)：地方官看四项均分；京官看清望与圣眷
    private static int OfficialGrade(OfficialRecord record, City city, Empire court)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        float average = city != null ? (float)OfficialMarks(record, city, court).Average() : record.repute * 0.6f + record.favor * 0.4f;
        return OfficialSeatRules.Grade(average, rules.grades);
    }

    private static int OfficialTermMonths() => Math.Max(1, OfficialSeatRules.Config.term_years) * 12;

    // 到任(头一回见到他在这个官位上)：记下官职、月份、本城的数；请托、门路清掉
    private static void OfficialArrive(OfficialRecord record, OfficeObject office, City city, string name, bool announce)
    {
        record.post = office?.OfficeID ?? -1L;
        record.postSince = MonthNow();
        record.postName = name;
        record.cityId = city?.getID() ?? -1L;
        record.basePop = city?.getPopulationPeople() ?? 0;
        record.baseRemit = city != null ? OfficialRemit(city) : -1L;
        record.plea = "";
        record.greased = false;
        record.cases.Clear();
        if (announce && name.Length > 0) OLog(record, string.Format(LM.Get("terminal_official_log_post"), name));
    }

    private static void OLog(OfficialRecord record, string text)
    {
        record.log.Insert(0, Date.getCurrentYear() + "·" + Date.getCurrentMonth() + " " + text);
        if (record.log.Count > 14) record.log.RemoveRange(14, record.log.Count - 14);
    }

    // ───────── 每秒 ─────────
    private static void RunOfficial(Seat seat)
    {
        if (!OfficialMode(seat)) return;
        PersonView me = OfficialOf(seat);
        OfficialRecord record = me.Alive ? OfficialBook.Of(me) : null;
        if (record == null)
        {
            string name = me.Name;
            seat.OfficialKin = -1;
            seat.Vacate("dead");
            seat.FormerRuler = name;
            return;
        }
        // 登了大位：席位转成君主
        if (RulingRealm(me) != null && me.Id >= 0)
        {
            seat.OfficialKin = -1;
            Assign(seat, me.Id);
            return;
        }
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        string kind = OfficialPost(me, out OfficeObject office, out City city, out Kingdom realm, out Empire court);
        long postNow = kind == "idle" ? -1L : office?.OfficeID ?? -1L;
        if (postNow != record.post || kind == "city" && record.cityId != city.getID())
        {
            if (kind == "idle")
            {
                // 丢了官(罢免、裁撤、城破)
                if (record.post >= 0 || record.cityId >= 0)
                {
                    string text = string.Format(LM.Get("terminal_official_log_lost"), record.postName);
                    OLog(record, text);
                    Notify(seat, text, "court");
                }
                record.post = -1;
                record.cityId = -1;
                record.postSince = MonthNow();
                record.cases.Clear();
            }
            else
            {
                bool first = record.postSince == int.MinValue;
                OfficialArrive(record, office, city, OfficialPostName(office, city), true);
                if (!first) Notify(seat, string.Format(LM.Get("terminal_official_log_post"), record.postName), "court");
            }
        }
        int month = MonthNow();
        if (record.quarter == int.MinValue) record.quarter = month / 3;
        if (seat.OfficialMonth != month)
        {
            seat.OfficialMonth = month;
            int stipend = kind == "city" ? rules.stipend_city : kind == "court" ? rules.stipend_court : 0;
            if (stipend > 0) me.AddMoney(stipend);
        }
        if (month / 3 > record.quarter)
        {
            record.quarter = month / 3;
            record.tokens = rules.tokens;
            if (record.heat > 0 && UnityEngine.Random.value < 0.3f) record.heat--;
            if (kind == "city") OfficialQuarter(seat, me, record, city, court);
        }
        if (kind != "idle" && month - record.postSince >= OfficialTermMonths()) OfficialTermEnd(seat, me, record, office, city, realm, court);
    }

    // 每季(地方官)：压着的案牍过期自己了结；新来一件
    private static void OfficialQuarter(Seat seat, PersonView me, OfficialRecord record, City city, Empire court)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        int month = MonthNow();
        int expired = record.cases.RemoveAll(found => month - found.month >= rules.case_expire_months);
        if (expired > 0)
        {
            Stab(city, -2f * expired);
            string text = LM.Get("terminal_official_log_case_expired");
            OLog(record, text);
            Notify(seat, text, "court");
        }
        if (record.cases.Count >= rules.case_max || UnityEngine.Random.value >= rules.case_chance) return;
        string[] kinds = { "annex", "squeeze", "refugee" };
        string kind = kinds.Where(k => record.cases.All(found => found.kind != k)).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
        if (kind == null) return;
        var item = new OfficialCase { kind = kind, month = month };
        switch (kind)
        {
            case "annex":
            {
                // 本地门第最高的世家
                SpecificClan house = SpecificClanManager._specificClans
                    .Where(clan => clan != null && clan.gentry && clan.Count > 0).OrderByDescending(clan => clan.gentry_pedigree).FirstOrDefault();
                item.arg = house != null ? TerminalIntel.Strip(GentrySystem.JunWang(house)) : "";
                break;
            }
            case "squeeze":
            {
                // 上官：中枢里头一位在任的官(不是自己)
                PersonView boss = CourtOffices(court).Select(office => office.GetHolder()).FirstOrDefault(holder => holder.Exists && holder.Id != me.Id);
                if (!boss.Exists) return;
                item.who = boss.Id;
                item.arg = boss.Name;
                break;
            }
            default:
                item.arg = (200 + UnityEngine.Random.Range(0, 9) * 100).ToString();
                break;
        }
        record.cases.Add(item);
        Notify(seat, string.Format(LM.Get("terminal_official_case_new"), LM.Get("terminal_official_case_" + kind)), "court");
    }

    // 在朝为官的座主有几位(任满时替他说话)
    private static int OfficialPatrons(PersonView me)
    {
        int count = 0;
        foreach (PersonalTie tie in me.Identity?.ties ?? new List<PersonalTie>())
        {
            if (tie == null || tie.kind != PersonalTieSystem.Patron) continue;
            PersonView patron = PersonView.Of(SpecificClanManager.getPerson(tie.other));
            if (patron.Alive && patron.IsOnOffice()) count++;
        }
        return count;
    }

    // 升迁去处：地方官先看中枢的空缺，再看人更多的直辖城；京官没有更高的去处就原地进阶
    private static OfficeObject OfficialUpPost(PersonView me, City city, Empire court)
    {
        OfficeObject vacancy = CourtOffices(court).FirstOrDefault(office => !office.GetHolder().Exists && office.Accepts(me));
        if (vacancy != null || city == null) return vacancy;
        int pop = city.getPopulationPeople();
        return CourtCities(court).Where(other => other != city && other.getPopulationPeople() > pop)
            .OrderBy(other => other.getPopulationPeople()).Select(other => other.GetOffice())
            .FirstOrDefault(office => office != null && OfficialSwappable(office, me));
    }

    // 平调去处：人口相近的另一座直辖城
    private static OfficeObject OfficialMovePost(PersonView me, City city, Empire court)
    {
        int pop = city?.getPopulationPeople() ?? 0;
        return CourtCities(court).Where(other => other != city)
            .OrderBy(other => Math.Abs(other.getPopulationPeople() - pop)).Select(other => other.GetOffice())
            .FirstOrDefault(office => office != null && OfficialSwappable(office, me));
    }

    // 这个官位能换给他：他任得了，现任不是别的席位在做的人
    private static bool OfficialSwappable(OfficeObject office, PersonView me)
    {
        if (!office.Accepts(me)) return false;
        PersonView holder = office.GetHolder();
        if (!holder.Exists) return true;
        long kin = holder.Identity?.id ?? -1L;
        return holder.Id != me.Id && (kin <= 0 || !OfficialTaken(kin, null));
    }

    // 调到这个官位上；原任调来接他的旧任(对调)
    private static bool OfficialTransfer(PersonView me, OfficeObject from, OfficeObject to)
    {
        if (to == null || !to.Accepts(me)) return false;
        PersonView old = to.GetHolder();
        to.SetPerson(me);
        if (to.GetHolder().Id != PersonView.Of(me.Identity).Id) return false;
        if (old.Exists && old.Alive && from != null && from != to && from.Accepts(old)) from.SetPerson(old);
        return true;
    }

    // 任满：考课定等，按考等、圣眷、座主、门路定升、调、留
    private static void OfficialTermEnd(Seat seat, PersonView me, OfficialRecord record, OfficeObject office, City city, Kingdom realm, Empire court)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        int grade = OfficialGrade(record, city, court);
        record.lastGrade = grade;
        string gradeName = LM.Get("terminal_official_grade_" + grade);
        if (grade <= 1)
        {
            OfficialRankSystem.OnPerformance(me);
            record.favor = Mathf.Min(100f, record.favor + (grade == 0 ? 6f : 3f));
            me.AddRenown(grade == 0 ? 20 : 8);
        }
        string oldName = record.postName;
        string text;
        // 下等：有机会罢官
        if (grade >= rules.demote_grade && UnityEngine.Random.value < rules.demote_chance && office != null)
        {
            OfficialRelease(me, office);
            record.favor = Mathf.Max(0f, record.favor - 10f);
            text = string.Format(LM.Get("terminal_official_term_dismissed"), gradeName, oldName);
            OLog(record, text);
            Notify(seat, text, "court");
            return;
        }
        (float up, float move, float stay) = OfficialSeatRules.Outcome(rules, grade, record.favor, OfficialPatrons(me), record.greased, record.plea);
        float roll = UnityEngine.Random.value;
        OfficeObject next = roll < up ? OfficialUpPost(me, city, court) : roll < up + move ? OfficialMovePost(me, city, court) : null;
        bool rose = roll < up;
        if (next != null && OfficialTransfer(me, office, next))
        {
            City seatCity = next.is_local && next.meta_object is City c ? c : null;
            text = string.Format(LM.Get(rose ? "terminal_official_term_up" : "terminal_official_term_move"), gradeName, OfficialPostName(next, seatCity));
        }
        else
        {
            // 没有去处、或掷到留任：连任一届；本该升的原地进一阶
            if (rose) OfficialRankSystem.OnPerformance(me);
            OfficialArrive(record, office, city, oldName, false);
            text = string.Format(LM.Get(rose ? "terminal_official_term_rank" : "terminal_official_term_stay"), gradeName, oldName);
        }
        OLog(record, text);
        Notify(seat, text, "court");
    }

    // 卸任(乞休、罢官)
    private static void OfficialRelease(PersonView me, OfficeObject office)
    {
        if (office == null) return;
        if (me.Body != null)
        {
            me.Body.EndOffice();
            if (me.Body.HasOfficeIdentity()) me.Body.GetIdentity().RemoveOffice();
            else office.RemoveActor();
        }
        else office.ReleaseVirtualHolder();
        FactionPeople.InvalidateHolders();
    }

    // ───────── 给手机 ─────────
    private static JObject OfficialJson(Seat seat)
    {
        if (!OfficialMode(seat)) return null;
        PersonView me = OfficialOf(seat);
        OfficialRecord record = me.Alive ? OfficialBook.Of(me) : null;
        if (record == null) return null;
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        string kind = OfficialPost(me, out OfficeObject office, out City city, out Kingdom realm, out Empire court);
        int month = MonthNow();
        FixedFaction faction = court != null ? FactionOf(court, me) : null;
        var json = new JObject
        {
            ["role"] = "official", ["kin"] = record.id.ToString(), ["name"] = me.Name, ["age"] = Math.Max(0, me.Age), ["look"] = Look(me, realm),
            ["pid"] = Pid(me), ["realm"] = realm != null ? NameOf(realm) : "", ["court"] = court != null ? TerminalIntel.Strip(court.GetEmpireName() ?? "") : "",
            ["kind"] = kind, ["post"] = kind == "idle" ? "" : OfficialPostName(office, city), ["former"] = record.postName,
            ["rank"] = OfficialRankSystem.NameFor(me) ?? "", ["money"] = me.Money,
            ["stipend"] = kind == "city" ? rules.stipend_city : kind == "court" ? rules.stipend_court : 0,
            ["stats"] = new JArray(me.Stat("stewardship"), me.Stat("diplomacy"), me.Stat("warfare"), me.Stat("intelligence")),
            ["favor"] = Mathf.RoundToInt(record.favor), ["repute"] = Mathf.RoundToInt(record.repute), ["tokens"] = record.tokens,
            ["tokensMax"] = rules.tokens, ["heat"] = record.heat, ["log"] = new JArray(record.log.Cast<object>().ToArray())
        };
        Kingdom flagRealm = court?.CoreKingdom ?? realm;
        if (flagRealm != null && FlagTag(flagRealm) is string flag) json["flag"] = flag;
        if (flagRealm != null) json["tint"] = FlagTint(flagRealm);
        if (faction != null) json["fac"] = new JObject { ["name"] = TerminalIntel.Strip(faction.Name ?? ""), ["ideo"] = IdeologyIcon(court, faction) };
        if (kind == "city")
        {
            json["city"] = new JObject { ["id"] = city.getID().ToString(), ["name"] = city.GetCityName() };
            json["term"] = OfficialTermJson(me, record, city, court, month);
            json["acts"] = OfficialActsJson(me, record, city);
            json["cases"] = OfficialCasesJson(me, record);
        }
        else if (kind == "court")
            json["term"] = OfficialTermJson(me, record, null, court, month);
        if (court != null && kind != "idle") json["hall"] = OfficialHallJson(me, record, kind, court, faction);
        json["ties"] = OfficialTiesJson(me, realm);
        json["moves"] = OfficialMovesJson(me, record, kind, court, faction);
        return json;
    }

    private static JObject OfficialTermJson(PersonView me, OfficialRecord record, City city, Empire court, int month)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        int total = OfficialTermMonths(), served = Mathf.Clamp(month - record.postSince, 0, total);
        int grade = OfficialGrade(record, city, court);
        (float up, float move, float stay) = OfficialSeatRules.Outcome(rules, grade, record.favor, OfficialPatrons(me), record.greased, record.plea);
        var json = new JObject
        {
            ["served"] = served, ["total"] = total, ["year"] = served / 12 + 1, ["years"] = rules.term_years, ["grade"] = grade,
            ["gradeName"] = LM.Get("terminal_official_grade_" + grade), ["plea"] = record.plea, ["greased"] = record.greased, ["greaseCost"] = rules.grease_cost
        };
        if (city != null)
        {
            int[] marks = OfficialMarks(record, city, court);
            var rows = new JArray();
            for (int i = 0; i < marks.Length; i++)
                rows.Add(new JObject
                {
                    ["key"] = OfficialMarkKeys[i], ["icon"] = OfficialMarkIcons[i], ["label"] = LM.Get("terminal_official_mark_" + OfficialMarkKeys[i]),
                    ["v"] = marks[i], ["tier"] = marks[i] >= 65 ? 0 : marks[i] >= 40 ? 1 : 2
                });
            json["marks"] = rows;
        }
        OfficeObject upPost = OfficialUpPost(me, city, court);
        OfficeObject movePost = OfficialMovePost(me, city, court);
        string Seat(OfficeObject post) => post == null ? "" : OfficialPostName(post, post.is_local && post.meta_object is City c ? c : null);
        json["next"] = new JArray
        {
            new JObject { ["kind"] = "up", ["name"] = upPost != null ? Seat(upPost) : LM.Get("terminal_official_next_rank"), ["p"] = Mathf.RoundToInt(up * 100f) },
            new JObject { ["kind"] = "move", ["name"] = Seat(movePost), ["p"] = Mathf.RoundToInt(move * 100f) },
            new JObject { ["kind"] = "stay", ["name"] = city != null ? city.GetCityName() : record.postName, ["p"] = Mathf.RoundToInt(stay * 100f) }
        };
        return json;
    }

    private static string OfficialActBlocked(PersonView me, OfficialRecord record, string act)
    {
        OfficialActRule rule = OfficialSeatRules.Act(act);
        if (record.tokens <= 0) return LM.Get("terminal_official_no_token");
        if (rule.money > 0 && me.Money < rule.money) return LM.Get("terminal_prince_poor");
        if (rule.need_favor > 0f && record.favor < rule.need_favor) return LM.Get("terminal_official_need_favor");
        return null;
    }

    private static JArray OfficialActsJson(PersonView me, OfficialRecord record, City city)
    {
        var acts = new JArray();
        int pop = city.getPopulationPeople();
        foreach (string act in OfficialSeatRules.Acts)
        {
            OfficialActRule rule = OfficialSeatRules.Act(act);
            var gains = new JArray();
            if (rule.city_money_per_pop > 0f) gains.Add(new JObject { ["icon"] = "ingots", ["v"] = "+" + Mathf.RoundToInt(pop * rule.city_money_per_pop) });
            if (rule.stability != 0f) gains.Add(new JObject { ["icon"] = "shield", ["v"] = Signed(Mathf.RoundToInt(rule.stability)) });
            if (rule.corruption != 0f) gains.Add(new JObject { ["icon"] = "money_bag", ["v"] = Signed(Mathf.RoundToInt(rule.corruption * 100f)) + "%" });
            if (rule.school_months > 0) gains.Add(new JObject { ["icon"] = "edification", ["v"] = string.Format(LM.Get("terminal_official_months"), rule.school_months) });
            if (rule.repute != 0f) gains.Add(new JObject { ["icon"] = "heat_flag", ["v"] = Signed(Mathf.RoundToInt(rule.repute)) });
            acts.Add(new JObject
            {
                ["kind"] = act, ["label"] = LM.Get("terminal_official_act_" + act), ["icon"] = OfficialActIcons[act],
                ["hint"] = LM.Get("terminal_official_act_" + act + "_hint"), ["cost"] = rule.money, ["gains"] = gains,
                ["off"] = OfficialActBlocked(me, record, act), ["on"] = act == "school" && record.school > MonthNow()
            });
        }
        return acts;
    }

    private static readonly Dictionary<string, string[]> OfficialCaseOptions = new()
    {
        ["annex"] = new[] { "strict", "mediate", "gift" }, ["squeeze"] = new[] { "pay", "refuse", "report" }, ["refugee"] = new[] { "settle", "enlist", "expel" }
    };

    private static readonly Dictionary<string, string> OfficialCaseIcons = new() { ["annex"] = "gentry", ["squeeze"] = "money_bag", ["refugee"] = "people" };
    private static readonly Dictionary<string, string> OfficialCaseTones = new() { ["annex"] = "r", ["squeeze"] = "o", ["refugee"] = "c" };

    private static JArray OfficialCasesJson(PersonView me, OfficialRecord record)
    {
        var rows = new JArray();
        int month = MonthNow(), keep = OfficialSeatRules.Config.case_expire_months;
        for (int i = 0; i < record.cases.Count; i++)
        {
            OfficialCase item = record.cases[i];
            var options = new JArray();
            foreach (string option in OfficialCaseOptions[item.kind])
                options.Add(new JObject
                {
                    ["key"] = option, ["label"] = LM.Get("terminal_official_case_" + item.kind + "_" + option),
                    ["sub"] = LM.Get("terminal_official_case_" + item.kind + "_" + option + "_sub")
                });
            rows.Add(new JObject
            {
                ["i"] = i, ["kind"] = item.kind, ["icon"] = OfficialCaseIcons[item.kind], ["tone"] = OfficialCaseTones[item.kind],
                ["title"] = LM.Get("terminal_official_case_" + item.kind), ["arg"] = item.arg ?? "",
                ["text"] = string.Format(LM.Get("terminal_official_case_" + item.kind + "_text"), item.arg ?? ""),
                ["left"] = Math.Max(0, keep - (month - item.month)), ["options"] = options
            });
        }
        return rows;
    }

    // 同朝在任的官(查访、弹劾、拜座主的人选)：中枢各官，再是直辖各城的长官
    private static List<(PersonView person, string post, City city)> OfficialPeers(PersonView me, Empire court, int max)
    {
        var list = new List<(PersonView, string, City)>();
        var seen = new HashSet<long> { me.Id };
        foreach (OfficeObject office in CourtOffices(court))
        {
            PersonView holder = office.GetHolder();
            if (holder.Exists && holder.Alive && list.Count < max && seen.Add(holder.Id)) list.Add((holder, OfficialPostName(office, null), null));
        }
        foreach (City city in CourtCities(court).OrderByDescending(city => city.getPopulationPeople()))
        {
            if (list.Count >= max) break;
            PersonView head = CityHead(city, true);
            if (head.Exists && head.Alive && seen.Add(head.Id)) list.Add((head, OfficialPostName(city.GetOffice(), city), city));
        }
        return list;
    }

    private static JObject OfficialHallJson(PersonView me, OfficialRecord record, string kind, Empire court, FixedFaction mine)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        var hall = new JObject();
        // 在议的奏疏
        CourtState state = CourtSystem.Applies(court) ? CourtSystem.State(court) : null;
        CourtMemorial memorial = state?.memorial;
        TemporaryFaction claim = memorial != null ? CourtSystem.FindClaim(court, memorial) : null;
        if (claim != null && memorial.stage < 4)
        {
            float yes = 0f, none = 0f, no = 0f;
            var sides = new JArray();
            Dictionary<FixedFaction, float> weights = CourtSystem.Weights(court, CourtSystem.Factions(court));
            foreach (KeyValuePair<FixedFaction, float> pair in weights)
            {
                FixedFaction faction = pair.Key;
                int stance = memorial.stance_overrides.TryGetValue(faction.GetID(), out int forced) ? forced
                    : memorial.stances.TryGetValue(faction.GetID(), out int said) ? said
                    : faction.GetID() == memorial.proposer ? 1 : CourtIssues.StanceLevel(faction, claim);
                if (stance > 0) yes += pair.Value;
                else if (stance < 0) no += pair.Value;
                else none += pair.Value;
                sides.Add(new JObject { ["ideo"] = IdeologyIcon(court, faction), ["s"] = stance, ["mine"] = faction == mine });
            }
            float total = Mathf.Max(0.001f, yes + none + no);
            hall["memorial"] = new JObject
            {
                ["name"] = TerminalIntel.Strip(CourtSystem.IssueName(claim.type, court) ?? ""), ["stage"] = memorial.stage,
                ["yes"] = Mathf.RoundToInt(yes / total * 100f), ["none"] = Mathf.RoundToInt(none / total * 100f), ["no"] = Mathf.RoundToInt(no / total * 100f),
                ["sides"] = sides, ["voiced"] = record.voiced == memorial.proposed,
                ["weight"] = Mathf.RoundToInt(OfficialVoice(record, kind) * 100f), ["off"] = memorial.stage >= 3 ? LM.Get("terminal_official_voice_late") : null
            };
        }
        // 弹劾：人选、证据、胜算
        var targets = new JArray();
        foreach ((PersonView person, string post, City city) in OfficialPeers(me, court, 12))
        {
            FixedFaction side = FactionOf(court, person);
            targets.Add(new JObject
            {
                ["id"] = person.Id.ToString(), ["name"] = person.Name, ["post"] = post, ["look"] = Look(person, court.CoreKingdom), ["pid"] = Pid(person),
                ["ideo"] = side != null ? IdeologyIcon(court, side) : null, ["ev"] = record.evidence.TryGetValue(person.Id, out int ev) ? ev : 0,
                ["rival"] = PersonalTieSystem.TieOf(me.Identity, person.Identity?.id ?? -1L)?.kind == PersonalTieSystem.Rival,
                ["sel"] = person.Id == record.target
            });
        }
        int evidence = record.evidence.TryGetValue(record.target, out int found) ? found : 0;
        var crimes = new JArray();
        foreach (string crime in OfficialCrimes)
            crimes.Add(new JObject { ["key"] = crime, ["label"] = LM.Get("terminal_official_crime_" + crime), ["sel"] = crime == record.crime });
        hall["impeach"] = new JObject
        {
            ["targets"] = targets, ["crimes"] = crimes, ["ev"] = evidence, ["need"] = rules.need_evidence,
            ["odds"] = Mathf.RoundToInt(OfficialSeatRules.ImpeachOdds(rules, evidence, record.repute, record.favor) * 100f),
            ["win"] = new JArray(Mathf.RoundToInt(rules.impeach_win_repute), Mathf.RoundToInt(rules.impeach_win_favor)),
            ["lose"] = new JArray(Mathf.RoundToInt(rules.impeach_lose_repute), Mathf.RoundToInt(rules.impeach_lose_favor)),
            ["probeOff"] = record.target <= 0 ? LM.Get("terminal_official_pick_first") : record.tokens <= 0 ? LM.Get("terminal_official_no_token") : null,
            ["sendOff"] = record.target <= 0 ? LM.Get("terminal_official_pick_first")
                : evidence < rules.need_evidence ? LM.Get("terminal_official_need_evidence")
                : record.tokens <= 0 ? LM.Get("terminal_official_no_token") : null
        };
        // 举荐：空缺、人选(门生、同派不在任的人)
        var vacancies = new JArray();
        foreach (OfficeObject post in CourtOffices(court).Where(post => !post.GetHolder().Exists && post.OpenToRecruits).Take(4))
            vacancies.Add(new JObject { ["id"] = post.OfficeID.ToString(), ["name"] = OfficialPostName(post, null) });
        var people = new JArray();
        foreach (PersonView person in OfficialCandidates(me, mine).Take(5))
            people.Add(new JObject
            {
                ["kin"] = person.Identity.id.ToString(), ["name"] = person.Name, ["age"] = Math.Max(0, person.Age), ["look"] = Look(person, court.CoreKingdom),
                ["pid"] = Pid(person)
            });
        hall["recommend"] = new JObject
        {
            ["posts"] = vacancies, ["people"] = people,
            ["odds"] = Mathf.RoundToInt(Mathf.Clamp01(rules.recommend_base + record.favor * rules.recommend_per_favor) * 100f),
            ["off"] = record.tokens <= 0 ? LM.Get("terminal_official_no_token") : record.favor < rules.recommend_favor ? LM.Get("terminal_official_need_favor") : null
        };
        // 上奏：替本派把一条诉求递上去(京官)
        var bills = new JArray();
        if (kind == "court" && mine != null && !mine.Ban)
            foreach (TemporaryFaction item in (mine.TemporaryFactions ?? new List<TemporaryFaction>())
                     .Where(item => item != null && CourtSystem.CannotGodPropose(court, mine, item) == null).Take(6))
                bills.Add(new JObject { ["id"] = item.type.ToString(), ["name"] = TerminalIntel.Strip(CourtSystem.IssueName(item.type, court) ?? "") });
        hall["bills"] = bills;
        hall["billOff"] = kind != "court" ? LM.Get("terminal_official_need_court") : mine == null ? LM.Get("terminal_official_need_faction")
            : record.tokens < 2 ? LM.Get("terminal_official_no_token") : null;
        return hall;
    }

    // 附议、驳议的分量(准奏率的百分点)
    private static float OfficialVoice(OfficialRecord record, string kind)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        return (kind == "court" ? rules.voice_court : rules.voice_city) + record.repute * rules.voice_per_repute;
    }

    // 举荐的人选：我的门生、同派里不在任的人
    private static IEnumerable<PersonView> OfficialCandidates(PersonView me, FixedFaction mine)
    {
        var seen = new HashSet<long>();
        foreach (PersonalTie tie in me.Identity?.ties ?? new List<PersonalTie>())
        {
            if (tie == null || tie.kind != PersonalTieSystem.Protege) continue;
            PersonView person = PersonView.Of(SpecificClanManager.getPerson(tie.other));
            if (OfficialEligible(person) && !person.IsOnOffice() && seen.Add(person.Identity.id)) yield return person;
        }
        if (mine == null) yield break;
        foreach (PersonView person in mine.MemberViews)
            if (OfficialEligible(person) && !person.IsOnOffice() && person.Id != me.Id && seen.Add(person.Identity.id)) yield return person;
    }

    private static JArray OfficialTiesJson(PersonView me, Kingdom realm)
    {
        var rows = new JArray();
        foreach (PersonalTie tie in me.Identity?.ties ?? new List<PersonalTie>())
        {
            if (tie == null) continue;
            PersonView other = PersonView.Of(SpecificClanManager.getPerson(tie.other));
            if (!other.Exists) continue;
            rows.Add(new JObject
            {
                ["kind"] = tie.kind, ["name"] = other.Name, ["alive"] = other.Alive, ["look"] = other.Alive ? Look(other, realm) : "", ["pid"] = Pid(other),
                ["office"] = other.Alive && other.IsOnOffice()
            });
        }
        return rows;
    }

    private static string OfficialMoveBlocked(PersonView me, OfficialRecord record, string move, string kind, Empire court, FixedFaction mine)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        switch (move)
        {
            case "secret":
                if (kind == "idle") return LM.Get("terminal_official_need_post");
                if (record.target <= 0) return LM.Get("terminal_official_pick_first");
                if ((record.evidence.TryGetValue(record.target, out int ev) ? ev : 0) < rules.secret_need) return LM.Get("terminal_official_need_evidence");
                return record.tokens <= 0 ? LM.Get("terminal_official_no_token") : null;
            case "join":
                if (court == null || !CliqueSystem.Applies(court)) return LM.Get("terminal_official_no_clique");
                if (mine != null) return LM.Get("terminal_prince_done");
                return CliqueSystem.NearestClique(court, me) == null ? LM.Get("terminal_official_no_clique") : null;
            case "found":
                if (kind != "court") return LM.Get("terminal_official_need_court");
                if (court == null || !CliqueSystem.Applies(court)) return LM.Get("terminal_official_no_clique");
                if (mine != null && mine.Leader == me.Id) return LM.Get("terminal_prince_done");
                return record.repute < rules.found_repute ? LM.Get("terminal_official_need_repute") : null;
            case "outpost":
                if (kind != "court") return LM.Get("terminal_official_need_court");
                return OfficialMovePost(me, null, court) == null ? LM.Get("terminal_official_no_vacancy") : null;
            case "retire":
                return kind == "idle" ? LM.Get("terminal_official_need_post") : null;
            case "restore":
                if (kind != "idle") return LM.Get("terminal_prince_done");
                if (me.Money < rules.restore_cost) return LM.Get("terminal_prince_poor");
                return court == null || OfficialMovePost(me, null, court) == null ? LM.Get("terminal_official_no_vacancy") : null;
            case "patron":
                if (court == null) return LM.Get("terminal_official_need_post");
                if (me.Money < rules.patron_cost) return LM.Get("terminal_prince_poor");
                return OfficialPatronPick(me, court).Exists ? null : LM.Get("terminal_official_no_patron");
            default:
                return null;
        }
    }

    // 拜谁做座主：同朝在任、不是宿敌、还不是我座主的头一位中枢官
    private static PersonView OfficialPatronPick(PersonView me, Empire court)
    {
        foreach (OfficeObject office in CourtOffices(court))
        {
            PersonView holder = office.GetHolder();
            if (!holder.Exists || !holder.Alive || holder.Id == me.Id || holder.Identity == null) continue;
            if (PersonalTieSystem.TieOf(me.Identity, holder.Identity.id) != null) continue;
            return holder;
        }
        return default;
    }

    private static readonly string[] OfficialMoves = { "patron", "secret", "join", "found", "outpost", "retire", "restore" };
    private static readonly Dictionary<string, string> OfficialMoveIcons = new()
    {
        ["patron"] = "hands", ["secret"] = "eye", ["join"] = "banners", ["found"] = "flag", ["outpost"] = "city", ["retire"] = "wine", ["restore"] = "seal"
    };

    private static JArray OfficialMovesJson(PersonView me, OfficialRecord record, string kind, Empire court, FixedFaction mine)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        var rows = new JArray();
        foreach (string move in OfficialMoves)
        {
            // 在任的不列起复，闲居的只列起复和拜座主
            if (move == "restore" && kind != "idle" || kind == "idle" && move != "restore" && move != "patron") continue;
            string sub = move switch
            {
                "patron" => OfficialPatronPick(me, court) is { Exists: true } pick ? pick.Name + " · −" + rules.patron_cost : "−" + rules.patron_cost,
                "restore" => "−" + rules.restore_cost,
                "join" => court != null && CliqueSystem.Applies(court) && mine == null && CliqueSystem.NearestClique(court, me) is FixedFaction near
                    ? TerminalIntel.Strip(near.Name ?? "") : "",
                _ => ""
            };
            rows.Add(new JObject
            {
                ["kind"] = move, ["label"] = LM.Get("terminal_official_move_" + move), ["hint"] = LM.Get("terminal_official_move_" + move + "_hint"),
                ["icon"] = OfficialMoveIcons[move], ["sub"] = sub, ["off"] = OfficialMoveBlocked(me, record, move, kind, court, mine)
            });
        }
        return rows;
    }
}
