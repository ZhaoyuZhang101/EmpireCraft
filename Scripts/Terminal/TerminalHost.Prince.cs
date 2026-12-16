using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 扮演皇子(用户 2026-12-10 "还有皇帝自己的养成系统""和权力游戏""比如自己是皇子""要让玩家有成就感, 赚钱培养自己的势力什么的"
// "培养自己的接班人""还有自己的爵位和勋官和职位以及等级""可以想方设法的获取"；参考稿 Tasks/ui-mockups/prince-gentry.png 认可"先做皇子")：
//   · 选人页上挑一位在世君主的儿子来做。席位不领国(Held 为假，君主的谕令一概不开)，另走皇子这一套；
//   · 本人：文才、武略、权谋、德望四才(按人定底子，课业往上加)，每季择一样课业；
//     爵位(无封→郡王→亲王)、勋官(十二转)、职事(无职→诸卫将军→判部事→开府→行台尚书令→监国)、品阶(从九品下→正一品，十八阶)四条梯子，
//     各有几条路子：父皇恩封、请封、军功叙勋、纳资、考课叙阶、观政历练、走门路……；
//   · 家业：王府岁俸(随爵位)、庄田、商铺(买来月月生钱)、门客(养着要钱，构陷宫变要用)；
//   · 争储：诸皇子的储望(圣心、党羽、名望、名分、才具合成)，每季三点行动力：侍疾、孝敬、结交、请缨、联姻、请封、构陷、收买、宫变、就藩；
//     储望领先、圣心够高父皇会册你为储(钦定储君)，父皇驾崩你在储位上就即位，席位转成君主；
//   · 大事抉择：父皇病危、兄弟构陷你……写明胜算代价；
//   · 接班人：立嗣、培养子女；身故后席位跟着嗣子接着玩，家财八成归嗣子；
//   · 功业：一家几代共用一本功业簿。
// 数值都是我定的，写在本文件的常量与表里；皇子的进度随模组存档(SaveData.terminal_princes)
public sealed class PrinceRecord
{
    public long id;
    public int wen = -1, wu, mou, de;
    public float favor = 40f;
    public int peerage, xun, office, grade, merit, service, retainers;
    public int fields, shops, ap = 3, quarter = int.MinValue, course;
    public string tutor;
    public bool fief, married, framed, toppled;
    public int confined;
    public Dictionary<string, float> backers = new();
    public long successor = -1;
    public Dictionary<long, int> training = new();
    public List<string> feats = new();
    public List<string> log = new();
    public string crisis;
    public long crisisTarget = -1;
    public int lastCrisisYear = int.MinValue;
}

public static class PrinceBook
{
    public static readonly Dictionary<long, PrinceRecord> Records = new();

    public static void ResetWorldState() => Records.Clear();

    public static List<PrinceRecord> Save() => Records.Values.ToList();

    public static void Load(List<PrinceRecord> saved)
    {
        Records.Clear();
        if (saved == null) return;
        foreach (PrinceRecord record in saved)
            if (record != null && record.id > 0) Records[record.id] = record;
    }

    public static PrinceRecord Of(PersonView person)
    {
        long id = person.Identity?.id ?? -1L;
        if (id <= 0) return null;
        if (!Records.TryGetValue(id, out PrinceRecord record)) Records[id] = record = new PrinceRecord { id = id };
        if (record.wen < 0) Seed(record, person);
        return record;
    }

    private static void Seed(PrinceRecord record, PersonView person)
    {
        int[] talents = Talents(record.id, person);
        record.wen = talents[0];
        record.wu = talents[1];
        record.mou = talents[2];
        record.de = talents[3];
    }

    // 四才的底子：按人定(同一个人每回一样)，性情加减(世家子弟也用，见 GentryBook)
    internal static int[] Talents(long id, PersonView person)
    {
        var record = new PrinceRecord { id = id };
        uint hash = (uint)(record.id * 2654435761L);
        int Roll(int salt) => 25 + (int)((hash >> salt) % 30u);
        record.wen = Roll(1);
        record.wu = Roll(7);
        record.mou = Roll(13);
        record.de = Roll(19);
        foreach (string trait in person.Traits())
        {
            if (trait.Contains("genius") || trait.Contains("wise")) record.wen += 10;
            if (trait.Contains("strong") || trait.Contains("warrior") || trait.Contains("bloodlust")) record.wu += 10;
            if (trait.Contains("deceitful") || trait.Contains("ambitious") || trait.Contains("greedy")) record.mou += 10;
            if (trait.Contains("honest") || trait.Contains("kind") || trait.Contains("content")) record.de += 10;
        }
        int young = Math.Max(0, 16 - Math.Max(0, person.Age));
        record.wen -= young;
        record.wu -= young;
        record.mou -= young;
        record.wen = Mathf.Clamp(record.wen, 5, 95);
        record.wu = Mathf.Clamp(record.wu, 5, 95);
        record.mou = Mathf.Clamp(record.mou, 5, 95);
        record.de = Mathf.Clamp(record.de, 5, 95);
        return new[] { record.wen, record.wu, record.mou, record.de };
    }
}

public static partial class TerminalHost
{
    // ───────── 规则表 ─────────
    private const int PrinceAp = 3, ConfineQuarters = 4, CrisisAge = 58, MinAdult = 15;
    // 爵位：0 无封 1 郡王 2 亲王；岁俸(每月)；进封要的圣心；请封的花费
    private static readonly int[] PeerageStipend = { 20, 45, 90 };
    private static readonly int[] PeerageFavor = { 0, 55, 70 };
    private static readonly int[] PeerageAskCost = { 0, 1500, 4000 };
    // 勋官十二转：转数 → 叙勋要的战功点；纳资一转的价钱(只买得到前六转)
    private static readonly int[] XunMerit = { 0, 1, 2, 4, 6, 9, 12, 16, 20, 25, 31, 38, 46 };
    private const int XunBuyCost = 1200, XunBuyMax = 6;
    // 职事：0 无职 1 诸卫将军 2 判部事 3 开府仪同 4 行台尚书令 5 监国；各要的(权谋+文才)/2、圣心
    private static readonly int[] OfficeSkill = { 0, 30, 45, 55, 65, 75 };
    private static readonly int[] OfficeFavor = { 0, 45, 55, 65, 75, 85 };
    private const int OfficeBribe = 2000;
    // 品阶十八阶：爵、职、勋各给的底(取最高)，再加资历(每两年考课一阶)
    private static readonly int[] PeerageGrade = { 4, 15, 17 };
    private static readonly int[] OfficeGrade = { 0, 8, 10, 13, 15, 16 };
    private const int MaxGrade = 17;
    // 家业：庄田、商铺的买价与月入，门客月费
    private const int FieldCost = 1500, FieldIncome = 25, ShopCost = 2500, ShopIncome = 45, RetainerCost = 2, RetainerHire = 120;
    private static readonly string[] Courses = { "classics", "riding", "govern", "incognito" };
    private static readonly string[] PrinceActs =
        { "attend", "gift", "befriend", "volunteer", "marry", "petition", "seek_office", "buy_xun", "frame", "bribe", "coup", "fief" };
    private static readonly Dictionary<string, string> PrinceActIcons = new()
    {
        ["attend"] = "g_palace", ["gift"] = "k_treasury", ["befriend"] = "x_minister", ["volunteer"] = "i_campaign", ["marry"] = "d_marry",
        ["petition"] = "i_title", ["seek_office"] = "i_office", ["buy_xun"] = "tk_money", ["frame"] = "g_spy", ["bribe"] = "k_trust",
        ["coup"] = "k_army", ["fief"] = "i_return"
    };
    private static readonly string[] Feats =
    {
        "first_title", "prince_king", "crown", "throne", "xun_9", "xun_12", "office_3", "regent", "rich", "retainers_30",
        "backers_30", "toppled", "scholar", "warrior", "heir_ready", "grade_top"
    };
    private static readonly Dictionary<string, string> FeatIcons = new()
    {
        ["first_title"] = "i_title", ["prince_king"] = "i_title_main", ["crown"] = "i_heir", ["throne"] = "i_crown", ["xun_9"] = "x_general",
        ["xun_12"] = "k_army", ["office_3"] = "i_office", ["regent"] = "i_chief", ["rich"] = "x_wealth", ["retainers_30"] = "k_people",
        ["backers_30"] = "g_court", ["toppled"] = "i_purge", ["scholar"] = "x_edify", ["warrior"] = "arm_cavalry", ["heir_ready"] = "a_lineage",
        ["grade_top"] = "k_mandate"
    };

    // ───────── 席位 ─────────
    private static PersonView PrinceOf(Seat seat) => seat.PrinceKin > 0 ? PersonView.Of(SpecificClanManager.getPerson(seat.PrinceKin)) : default;

    private static bool PrinceMode(Seat seat) => !seat.Held && seat.PrinceKin > 0;

    // 这人眼下的父皇(他父亲在位的国)。父皇不在了、兄弟即位了为空
    private static Kingdom FatherRealm(PersonView prince, out PersonView father)
    {
        father = default;
        Kingdom home = prince.Kingdom;
        foreach (Kingdom realm in CandidateRealms(home))
        {
            PersonView ruler = realm.RulerPerson();
            if (!ruler.Alive || ruler.Identity == null) continue;
            if (KinRoster.Children(ruler.Identity).Any(child => child.id == prince.Identity?.id))
            {
                father = ruler;
                return realm;
            }
        }
        return null;
    }

    private static IEnumerable<Kingdom> CandidateRealms(Kingdom home)
    {
        if (home?.data != null && home.isAlive()) yield return home;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom != home && kingdom?.data != null && kingdom.isAlive() && !kingdom.wild) yield return kingdom;
    }

    // 诸皇子：父皇在世的儿子(成年与否都算，年幼的储望低)
    private static List<PersonView> Brothers(PersonView father) =>
        father.Identity == null ? new List<PersonView>()
            : KinRoster.Children(father.Identity).Select(PersonView.Of).Where(child => child.Alive && child.Male).ToList();

    private static bool PrinceTaken(long kin, Seat except) =>
        SeatByToken.Values.Any(seat => seat != except && (seat.PrinceKin == kin || seat.OfficialKin == kin || seat.LifeKin == kin || seat.Held && seat.Who.Identity?.id == kin));

    // 选人页的皇子名单：城多的国在前，各国君主在世的儿子
    private static JArray PrinceList(Seat seat)
    {
        var list = new JArray();
        foreach (RulerInfo info in Rulers().Where(info => info.Kind is "emperor" or "king").Take(16))
        {
            Kingdom realm = World.world.kingdoms.get(info.KingdomId);
            PersonView father = realm?.RulerPerson() ?? default;
            if (!father.Alive) continue;
            List<PersonView> sons = Brothers(father);
            Dictionary<long, float> hopes = Hopes(realm, father, sons);
            foreach (PersonView son in sons.OrderByDescending(son => hopes.TryGetValue(son.Identity.id, out float h) ? h : 0f).Take(4))
            {
                long kin = son.Identity.id;
                list.Add(new JObject
                {
                    ["kin"] = kin.ToString(), ["name"] = son.Name, ["age"] = Math.Max(0, son.Age), ["realm"] = info.Realm, ["father"] = info.Ruler,
                    ["look"] = Look(son, realm), ["heir"] = realm.GetHeirPerson().Identity?.id == kin,
                    ["hope"] = Mathf.RoundToInt(hopes.TryGetValue(kin, out float hope) ? hope : 0f), ["brothers"] = sons.Count,
                    ["taken"] = PrinceTaken(kin, seat)
                });
            }
        }
        return list;
    }

    // ───────── 储望 ─────────
    // 储望(各人百分占比)：圣心 0.4、党羽(按派系占比与支持度)0.3、名望/10、名分(储君 +25，嫡长 +15)、才具均值 0.1；年幼(15 以下)打对折
    private static Dictionary<long, float> Hopes(Kingdom realm, PersonView father, List<PersonView> sons)
    {
        var raw = new Dictionary<long, float>();
        long heir = realm.GetHeirPerson().Identity?.id ?? -1L;
        PersonView eldest = sons.OrderByDescending(son => son.Age).FirstOrDefault();
        foreach (PersonView son in sons)
        {
            PrinceRecord record = PrinceBook.Of(son);
            if (record == null) continue;
            float value = record.favor * 0.4f + Backing(realm, record) * 0.3f + son.Renown / 10f + (record.wen + record.wu + record.mou + record.de) / 40f;
            if (son.Identity.id == heir) value += 25f;
            else if (eldest.Identity?.id == son.Identity.id) value += 15f;
            if (son.Age < MinAdult) value *= 0.5f;
            if (record.fief || record.confined > 0) value *= 0.3f;
            raw[son.Identity.id] = Mathf.Max(1f, value);
        }
        float total = raw.Values.Sum();
        return raw.ToDictionary(pair => pair.Key, pair => total > 0f ? 100f * pair.Value / total : 0f);
    }

    // 党羽：各派对他的支持度(0~100)乘该派在中枢的占比
    private static float Backing(Kingdom realm, PrinceRecord record)
    {
        Empire empire = realm.GetEmpire();
        if (empire == null || !CourtSystem.Applies(empire)) return record.backers.Values.Sum() / 4f;
        float sum = 0f;
        foreach (FixedFaction faction in CourtSystem.Factions(empire))
            if (record.backers.TryGetValue(faction.GetID(), out float support))
                sum += support / 100f * Convert.ToSingle(faction.CentralRatio);
        return sum;
    }

    // ───────── 每秒 ─────────
    private static void RunPrince(Seat seat)
    {
        if (!PrinceMode(seat)) return;
        PersonView prince = PrinceOf(seat);
        PrinceRecord record = PrinceBook.Of(prince);
        if (!prince.Alive || record == null)
        {
            PrinceDied(seat, record);
            return;
        }
        // 即位了：席位转成君主
        Kingdom ruling = RulingRealm(prince);
        if (ruling != null && prince.Id >= 0)
        {
            Feat(record, "throne");
            seat.PrinceKin = -1;
            Assign(seat, prince.Id);
            return;
        }
        int month = MonthNow();
        if (record.quarter == int.MinValue) record.quarter = month / 3;
        Kingdom realm = FatherRealm(prince, out PersonView father);
        // 月入
        if (seat.PrinceMonth != month)
        {
            seat.PrinceMonth = month;
            int income = PeerageStipend[Mathf.Clamp(record.peerage, 0, 2)] + record.fields * FieldIncome + record.shops * ShopIncome -
                         record.retainers * RetainerCost;
            if (income != 0) prince.AddMoney(income);
        }
        // 季末：课业、行动力、考课
        if (month / 3 > record.quarter)
        {
            record.quarter = month / 3;
            Study(prince, record);
            record.ap = record.confined > 0 ? 0 : PrinceAp;
            if (record.confined > 0) record.confined--;
            record.service++;
            if (record.service % 8 == 0) Promote(record, "grade_review");
            // 子女培养
            foreach (KeyValuePair<long, int> pair in record.training.ToList())
            {
                PersonView child = PersonView.Of(SpecificClanManager.getPerson(pair.Key));
                PrinceRecord kid = child.Alive ? PrinceBook.Of(child) : null;
                if (kid == null)
                {
                    record.training.Remove(pair.Key);
                    continue;
                }
                int cost = pair.Value == 0 ? 150 : pair.Value == 1 ? 100 : 0;
                if (prince.Money < cost) continue;
                prince.AddMoney(-cost);
                if (pair.Value == 0) kid.wen = Math.Min(95, kid.wen + 2);
                else if (pair.Value == 1) kid.wu = Math.Min(95, kid.wu + 2);
                else kid.mou = Math.Min(95, kid.mou + 2);
            }
            if (realm != null) Yearly(seat, prince, record, realm, father);
        }
        Feats_(prince, record, realm);
    }

    private static void Study(PersonView prince, PrinceRecord record)
    {
        int bonus = record.tutor != null ? 1 : 0;
        switch (Courses[Mathf.Clamp(record.course, 0, 3)])
        {
            case "classics":
                record.wen = Math.Min(95, record.wen + 3 + bonus);
                break;
            case "riding":
                record.wu = Math.Min(95, record.wu + 3 + bonus);
                break;
            case "govern":
                record.mou = Math.Min(95, record.mou + 2 + bonus);
                prince.AddRenown(5);
                break;
            default:
                record.de = Math.Min(95, record.de + 2 + bonus);
                if (UnityEngine.Random.value < 0.3f)
                {
                    prince.AddMoney(200);
                    Log(record, LM.Get("terminal_prince_log_incognito"));
                }
                break;
        }
    }

    // 每季：父皇恩封、册储、诸皇子圣心起落、大事
    private static void Yearly(Seat seat, PersonView prince, PrinceRecord record, Kingdom realm, PersonView father)
    {
        List<PersonView> sons = Brothers(father);
        // 别的皇子圣心起落、偶尔构陷你
        foreach (PersonView son in sons)
        {
            if (son.Identity.id == prince.Identity.id) continue;
            PrinceRecord other = PrinceBook.Of(son);
            if (other == null) continue;
            other.favor = Mathf.Clamp(other.favor + UnityEngine.Random.Range(-3f, 3.5f), 0f, 100f);
            if (record.crisis == null && son.Age >= MinAdult && other.mou > 50 && UnityEngine.Random.value < 0.06f)
            {
                record.crisis = "framed";
                record.crisisTarget = son.Identity.id;
            }
        }
        if (record.fief || prince.Age < MinAdult) return;
        // 父皇恩封：圣心够就进一级
        if (record.peerage < 2 && record.favor >= PeerageFavor[record.peerage + 1] && UnityEngine.Random.value < 0.25f)
            Promote(record, "peerage_grace");
        if (record.office < 5 && record.office < 4 && record.favor >= OfficeFavor[record.office + 1] &&
            (record.mou + record.wen) / 2 >= OfficeSkill[record.office + 1] && UnityEngine.Random.value < 0.2f)
            Promote(record, "office_grace");
        // 册储：储望领先十分以上、圣心 70 以上
        Dictionary<long, float> hopes = Hopes(realm, father, sons);
        long me = prince.Identity.id;
        float mine = hopes.TryGetValue(me, out float h) ? h : 0f;
        float rival = hopes.Where(pair => pair.Key != me).Select(pair => pair.Value).DefaultIfEmpty(0f).Max();
        if (realm.GetHeirPerson().Identity?.id != me && mine >= rival + 10f && record.favor >= 70f && UnityEngine.Random.value < 0.3f)
        {
            realm.DesignateHeir(prince);
            Feat(record, "crown");
            Log(record, LM.Get("terminal_prince_log_crowned"));
            Notify(seat, LM.Get("terminal_prince_log_crowned"), "court");
        }
        if (realm.GetHeirPerson().Identity?.id == me && record.office < 5 && father.Age >= CrisisAge && record.favor >= 80f && UnityEngine.Random.value < 0.15f)
        {
            record.office = 5;
            Feat(record, "regent");
            Log(record, LM.Get("terminal_prince_log_regent"));
        }
        // 父皇病危(一年至多一回)
        int year = Date.getCurrentYear();
        if (record.crisis == null && father.Age >= CrisisAge && year != record.lastCrisisYear && UnityEngine.Random.value < 0.12f)
        {
            record.crisis = "dying";
            record.lastCrisisYear = year;
        }
    }

    private static void Promote(PrinceRecord record, string how)
    {
        switch (how)
        {
            case "peerage_grace":
            case "peerage_ask":
            case "peerage_merit":
                if (record.peerage >= 2) return;
                record.peerage++;
                Feat(record, "first_title");
                if (record.peerage >= 2) Feat(record, "prince_king");
                Log(record, string.Format(LM.Get("terminal_prince_log_" + how), LM.Get("terminal_prince_peerage_" + record.peerage)));
                break;
            case "office_grace":
            case "office_bribe":
            case "office_merit":
                if (record.office >= 4) return;
                record.office++;
                Log(record, string.Format(LM.Get("terminal_prince_log_" + how), LM.Get("terminal_prince_office_" + record.office)));
                break;
            case "grade_review":
                if (record.grade >= MaxGrade) return;
                record.grade++;
                Log(record, string.Format(LM.Get("terminal_prince_log_grade_review"), GradeName(Grade(record))));
                break;
        }
    }

    // 品阶：爵、职、勋给的底(取最高)加资历
    private static int Grade(PrinceRecord record) =>
        Mathf.Clamp(Math.Max(Math.Max(PeerageGrade[Mathf.Clamp(record.peerage, 0, 2)], OfficeGrade[Mathf.Clamp(record.office, 0, 5)]), record.xun) + record.grade, 0, MaxGrade);

    private static string GradeName(int grade) => LM.Get("terminal_prince_grade_" + grade);

    private static void Log(PrinceRecord record, string text)
    {
        record.log.Insert(0, Date.getCurrentYear() + "·" + Date.getCurrentMonth() + " " + text);
        if (record.log.Count > 12) record.log.RemoveRange(12, record.log.Count - 12);
    }

    private static void Feat(PrinceRecord record, string feat)
    {
        if (record == null || record.feats.Contains(feat)) return;
        record.feats.Add(feat);
        Log(record, string.Format(LM.Get("terminal_prince_feat_got"), LM.Get("terminal_prince_feat_" + feat)));
    }

    private static void Feats_(PersonView prince, PrinceRecord record, Kingdom realm)
    {
        if (record.xun >= 9) Feat(record, "xun_9");
        if (record.xun >= 12) Feat(record, "xun_12");
        if (record.office >= 3) Feat(record, "office_3");
        if (prince.Money >= 10000) Feat(record, "rich");
        if (record.retainers >= 30) Feat(record, "retainers_30");
        if (realm != null && Backing(realm, record) >= 30f) Feat(record, "backers_30");
        if (record.toppled) Feat(record, "toppled");
        if (record.wen >= 80) Feat(record, "scholar");
        if (record.wu >= 80) Feat(record, "warrior");
        if (Grade(record) >= MaxGrade) Feat(record, "grade_top");
        if (record.successor > 0)
        {
            PrinceRecord kid = PrinceBook.Records.TryGetValue(record.successor, out PrinceRecord found) ? found : null;
            if (kid != null && (kid.wen + kid.wu + kid.mou + kid.de) / 4 >= 60) Feat(record, "heir_ready");
        }
    }

    // 身故：席位跟着嗣子(没立嗣照长子)接着玩，家财八成、功业簿归他
    private static void PrinceDied(Seat seat, PrinceRecord record)
    {
        PersonView dead = PrinceOf(seat);
        long next = record?.successor ?? -1L;
        PersonView heir = next > 0 ? PersonView.Of(SpecificClanManager.getPerson(next)) : default;
        if (!heir.Alive && dead.Identity != null)
            heir = KinRoster.Children(dead.Identity).Select(PersonView.Of).Where(child => child.Alive).OrderByDescending(child => child.Age).FirstOrDefault();
        seat.PrinceKin = -1;
        if (!heir.Alive || heir.Identity == null)
        {
            seat.Vacate("dead");
            seat.FormerRuler = dead.Name;
            return;
        }
        PrinceRecord kid = PrinceBook.Of(heir);
        if (record != null && kid != null)
        {
            foreach (string feat in record.feats)
                if (!kid.feats.Contains(feat)) kid.feats.Add(feat);
            long money = Math.Max(0L, dead.Money);
            if (money > 0) heir.AddMoney((int)Math.Min(int.MaxValue, money * 8 / 10));
            kid.fields += record.fields;
            kid.shops += record.shops;
            kid.retainers += record.retainers / 2;
            kid.peerage = Math.Max(kid.peerage, record.peerage - 1);
            Log(kid, string.Format(LM.Get("terminal_prince_log_inherit"), dead.Name));
        }
        seat.PrinceKin = heir.Identity.id;
        Notify(seat, string.Format(LM.Get("terminal_prince_log_inherit"), dead.Name), "court");
    }

    // ───────── 命令 ─────────
    private static bool PrinceDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("prince:", StringComparison.Ordinal)) return false;
        string what = id.Substring(7);
        if (what == "take")
        {
            if (seat.Held || !long.TryParse(target, out long kin) || PrinceTaken(kin, seat)) return true;
            PersonView person = PersonView.Of(SpecificClanManager.getPerson(kin));
            if (!person.Alive) return true;
            seat.Vacate("none");
            seat.OfficialKin = -1;
            seat.PrinceKin = kin;
            PrinceBook.Of(person);
            seat.NextState = 0f;
            return true;
        }
        if (!PrinceMode(seat)) return true;
        PersonView prince = PrinceOf(seat);
        PrinceRecord record = PrinceBook.Of(prince);
        if (!prince.Alive || record == null) return true;
        Kingdom realm = FatherRealm(prince, out PersonView father);
        switch (what)
        {
            case "leave":
                seat.PrinceKin = -1;
                seat.Vacate("none");
                break;
            case "course":
                if (int.TryParse(choice, out int course)) record.course = Mathf.Clamp(course, 0, 3);
                break;
            case "tutor":
                if (record.tutor == null && prince.Money >= 600)
                {
                    prince.AddMoney(-600);
                    record.tutor = LM.Get("terminal_prince_tutor");
                    Log(record, LM.Get("terminal_prince_log_tutor"));
                }
                break;
            case "buy":
                Buy(prince, record, choice);
                break;
            case "heir":
                if (long.TryParse(target, out long son) && prince.Identity != null && KinRoster.Children(prince.Identity).Any(child => child.id == son))
                {
                    record.successor = son;
                    PrinceBook.Of(PersonView.Of(SpecificClanManager.getPerson(son)));
                    if (int.TryParse(choice, out int way) && way >= 0 && way <= 2) record.training[son] = way;
                }
                break;
            case "crisis":
                Crisis(seat, prince, record, realm, father, choice);
                break;
            default:
                Act(seat, prince, record, realm, father, what);
                break;
        }
        seat.NextState = 0f;
        return true;
    }

    private static void Buy(PersonView prince, PrinceRecord record, string what)
    {
        switch (what)
        {
            case "field" when prince.Money >= FieldCost:
                prince.AddMoney(-FieldCost);
                record.fields++;
                Log(record, LM.Get("terminal_prince_log_field"));
                break;
            case "shop" when prince.Money >= ShopCost:
                prince.AddMoney(-ShopCost);
                record.shops++;
                Log(record, LM.Get("terminal_prince_log_shop"));
                break;
            case "retainer" when prince.Money >= RetainerHire * 5:
                prince.AddMoney(-RetainerHire * 5);
                record.retainers += 5;
                Log(record, LM.Get("terminal_prince_log_retainer"));
                break;
        }
    }

    // 各行动办不办得了(给手机标灰)
    private static string ActBlocked(PersonView prince, PrinceRecord record, Kingdom realm, PersonView father, string act)
    {
        if (record.ap <= 0) return LM.Get("terminal_prince_no_ap");
        if (realm == null && act is not ("buy_xun" or "fief")) return LM.Get("terminal_prince_no_father");
        if (record.fief && act is "frame" or "bribe" or "coup" or "befriend") return LM.Get("terminal_prince_off_fief");
        if (prince.Age < MinAdult && act is not ("attend" or "gift")) return LM.Get("terminal_prince_too_young");
        long money = prince.Money;
        return act switch
        {
            "gift" when money < 500 => LM.Get("terminal_prince_poor"),
            "befriend" when money < 300 => LM.Get("terminal_prince_poor"),
            "volunteer" when realm != null && !realm.hasEnemies() => LM.Get("terminal_prince_no_war"),
            "marry" when record.married => LM.Get("terminal_prince_done"),
            "petition" when record.peerage >= 2 => LM.Get("terminal_prince_done"),
            "petition" when money < PeerageAskCost[record.peerage + 1] => LM.Get("terminal_prince_poor"),
            "petition" when record.favor < PeerageFavor[record.peerage + 1] - 10 => string.Format(LM.Get("terminal_prince_need_favor"), PeerageFavor[record.peerage + 1] - 10),
            "seek_office" when record.office >= 4 => LM.Get("terminal_prince_done"),
            "seek_office" when money < OfficeBribe => LM.Get("terminal_prince_poor"),
            "seek_office" when (record.mou + record.wen) / 2 < OfficeSkill[record.office + 1] - 5 => LM.Get("terminal_prince_unfit"),
            "buy_xun" when record.xun >= XunBuyMax => LM.Get("terminal_prince_xun_cap"),
            "buy_xun" when money < XunBuyCost => LM.Get("terminal_prince_poor"),
            "frame" when Rival(prince, realm, father) == null => LM.Get("terminal_prince_no_rival"),
            "bribe" when money < 800 => LM.Get("terminal_prince_poor"),
            "coup" when record.retainers < 20 => LM.Get("terminal_prince_coup_need"),
            "coup" when father.Age < CrisisAge => LM.Get("terminal_prince_coup_need"),
            "fief" when record.fief => LM.Get("terminal_prince_done"),
            _ => null
        };
    }

    // 储望最高的另一位皇子
    private static PersonView? Rival(PersonView prince, Kingdom realm, PersonView father)
    {
        if (realm == null) return null;
        List<PersonView> sons = Brothers(father);
        Dictionary<long, float> hopes = Hopes(realm, father, sons);
        PersonView best = sons.Where(son => son.Identity.id != prince.Identity.id && son.Age >= MinAdult)
            .OrderByDescending(son => hopes.TryGetValue(son.Identity.id, out float h) ? h : 0f).FirstOrDefault();
        return best.Alive ? best : null;
    }

    private static void Act(Seat seat, PersonView prince, PrinceRecord record, Kingdom realm, PersonView father, string act)
    {
        if (!PrinceActs.Contains(act)) return;
        string blocked = ActBlocked(prince, record, realm, father, act);
        if (blocked != null)
        {
            Notify(seat, blocked, "court");
            return;
        }
        record.ap--;
        float roll = UnityEngine.Random.value;
        string text;
        switch (act)
        {
            case "attend":
                record.favor = Mathf.Min(100f, record.favor + (father.Age >= CrisisAge ? 6f : 4f));
                record.de = Math.Min(95, record.de + 1);
                text = LM.Get("terminal_prince_r_attend");
                break;
            case "gift":
                prince.AddMoney(-500);
                record.favor = Mathf.Min(100f, record.favor + 6f);
                text = LM.Get("terminal_prince_r_gift");
                break;
            case "befriend":
            {
                prince.AddMoney(-300);
                FixedFaction faction = BestFaction(realm, record);
                if (faction == null)
                {
                    record.backers["court"] = Mathf.Min(100f, (record.backers.TryGetValue("court", out float b) ? b : 0f) + 12f);
                    text = LM.Get("terminal_prince_r_befriend_none");
                }
                else
                {
                    string fid = faction.GetID();
                    float gain = 8f + record.mou / 10f;
                    record.backers[fid] = Mathf.Min(100f, (record.backers.TryGetValue(fid, out float b) ? b : 0f) + gain);
                    text = string.Format(LM.Get("terminal_prince_r_befriend"), TerminalIntel.Strip(faction.Name ?? ""), Mathf.RoundToInt(record.backers[fid]));
                }
                break;
            }
            case "volunteer":
            {
                float win = 0.45f + record.wu / 200f;
                if (roll < win)
                {
                    int merit = 1 + (record.wu >= 60 ? 1 : 0);
                    record.merit += merit;
                    record.wu = Math.Min(95, record.wu + 2);
                    record.favor = Mathf.Min(100f, record.favor + 4f);
                    prince.AddRenown(20);
                    while (record.xun < 12 && record.merit >= XunMerit[record.xun + 1]) record.xun++;
                    if (record.merit >= 9 && record.peerage < 2 && UnityEngine.Random.value < 0.3f) Promote(record, "peerage_merit");
                    if (record.merit >= 6 && record.office < 2 && UnityEngine.Random.value < 0.3f) Promote(record, "office_merit");
                    text = string.Format(LM.Get("terminal_prince_r_volunteer_win"), LM.Get("terminal_prince_xun_" + record.xun));
                }
                else
                {
                    record.favor = Mathf.Max(0f, record.favor - 3f);
                    text = LM.Get("terminal_prince_r_volunteer_lose");
                }
                break;
            }
            case "marry":
            {
                record.married = true;
                prince.AddMoney(1000);
                FixedFaction faction = BestFaction(realm, record);
                if (faction != null) record.backers[faction.GetID()] = Mathf.Min(100f, (record.backers.TryGetValue(faction.GetID(), out float b) ? b : 0f) + 20f);
                text = faction == null ? LM.Get("terminal_prince_r_marry_none") : string.Format(LM.Get("terminal_prince_r_marry"), TerminalIntel.Strip(faction.Name ?? ""));
                break;
            }
            case "petition":
            {
                prince.AddMoney(-PeerageAskCost[record.peerage + 1]);
                float chance = 0.4f + (record.favor - PeerageFavor[record.peerage + 1] + 10f) / 40f;
                if (roll < chance)
                {
                    Promote(record, "peerage_ask");
                    text = string.Format(LM.Get("terminal_prince_r_petition_win"), LM.Get("terminal_prince_peerage_" + record.peerage));
                }
                else
                {
                    record.favor = Mathf.Max(0f, record.favor - 4f);
                    text = LM.Get("terminal_prince_r_petition_lose");
                }
                break;
            }
            case "seek_office":
            {
                prince.AddMoney(-OfficeBribe);
                if (roll < 0.55f + record.mou / 200f)
                {
                    Promote(record, "office_bribe");
                    text = string.Format(LM.Get("terminal_prince_r_office_win"), LM.Get("terminal_prince_office_" + record.office));
                }
                else
                {
                    record.de = Math.Max(5, record.de - 3);
                    text = LM.Get("terminal_prince_r_office_lose");
                }
                break;
            }
            case "buy_xun":
                prince.AddMoney(-XunBuyCost);
                record.xun++;
                record.de = Math.Max(5, record.de - 2);
                text = string.Format(LM.Get("terminal_prince_r_buy_xun"), LM.Get("terminal_prince_xun_" + record.xun));
                break;
            case "frame":
            {
                PersonView rival = Rival(prince, realm, father).Value;
                PrinceRecord other = PrinceBook.Of(rival);
                float chance = Mathf.Clamp(0.4f + (record.mou - other.mou) / 200f + record.retainers / 200f, 0.1f, 0.85f);
                if (roll < chance)
                {
                    other.favor = Mathf.Max(0f, other.favor - 15f);
                    record.framed = true;
                    if (realm.GetHeirPerson().Identity?.id == rival.Identity.id && other.favor < 30f)
                    {
                        realm.ClearDesignatedHeir();
                        record.toppled = true;
                    }
                    text = string.Format(LM.Get("terminal_prince_r_frame_win"), rival.Name);
                }
                else
                {
                    record.favor = Mathf.Max(0f, record.favor - 20f);
                    record.de = Math.Max(5, record.de - 5);
                    if (roll > 0.9f) record.confined = ConfineQuarters;
                    text = string.Format(LM.Get(roll > 0.9f ? "terminal_prince_r_frame_confined" : "terminal_prince_r_frame_lose"), rival.Name);
                }
                break;
            }
            case "bribe":
            {
                prince.AddMoney(-800);
                PersonView? rival = Rival(prince, realm, father);
                if (rival != null && roll < 0.6f)
                {
                    PrinceRecord other = PrinceBook.Of(rival.Value);
                    foreach (string key in other.backers.Keys.ToList()) other.backers[key] = Mathf.Max(0f, other.backers[key] - 10f);
                    text = string.Format(LM.Get("terminal_prince_r_bribe_win"), rival.Value.Name);
                }
                else text = LM.Get("terminal_prince_r_bribe_lose");
                break;
            }
            case "coup":
                Coup(seat, prince, record, realm, father);
                return;
            case "fief":
                record.fief = true;
                if (record.peerage < 2) record.peerage = 2;
                record.fields += 3;
                Feat(record, "prince_king");
                text = LM.Get("terminal_prince_r_fief");
                break;
            default:
                return;
        }
        Log(record, text);
        Notify(seat, text, "court");
    }

    private static FixedFaction BestFaction(Kingdom realm, PrinceRecord record)
    {
        Empire empire = realm?.GetEmpire();
        if (empire == null || !CourtSystem.Applies(empire)) return null;
        return CourtSystem.Factions(empire).Where(faction => !faction.Ban)
            .OrderByDescending(faction => Convert.ToSingle(faction.CentralRatio) * (100f - (record.backers.TryGetValue(faction.GetID(), out float b) ? b : 0f)))
            .FirstOrDefault();
    }

    // 宫变：门客、党羽、权谋定胜算；成了钦定为储，败了伏诛
    private static float CoupChance(PrinceRecord record, Kingdom realm) =>
        Mathf.Clamp(0.15f + record.retainers / 150f + Backing(realm, record) / 150f + record.mou / 300f, 0.05f, 0.8f);

    private static void Coup(Seat seat, PersonView prince, PrinceRecord record, Kingdom realm, PersonView father)
    {
        if (UnityEngine.Random.value < CoupChance(record, realm))
        {
            realm.DesignateHeir(prince);
            record.favor = Mathf.Max(10f, record.favor - 30f);
            record.office = 5;
            Feat(record, "crown");
            Feat(record, "regent");
            record.toppled = true;
            Log(record, LM.Get("terminal_prince_r_coup_win"));
            Notify(seat, LM.Get("terminal_prince_r_coup_win"), "court");
            return;
        }
        string cause = string.Format(LM.Get("terminal_prince_coup_death"), father.Alive ? father.Name : "");
        if (prince.Body != null) BiographySystem.Kill(prince.Body, cause, father, executed: true);
        else if (prince.Identity != null && prince.Identity.is_virtual) VirtualGenealogySystem.Kill(prince.Identity, cause, true, father, executed: true);
        Log(record, LM.Get("terminal_prince_r_coup_lose"));
        Notify(seat, LM.Get("terminal_prince_r_coup_lose"), "court");
    }

    // 大事抉择
    private static void Crisis(Seat seat, PersonView prince, PrinceRecord record, Kingdom realm, PersonView father, string choice)
    {
        string crisis = record.crisis;
        if (crisis == null) return;
        record.crisis = null;
        float roll = UnityEngine.Random.value;
        string text;
        if (crisis == "dying")
        {
            switch (choice)
            {
                case "wait":
                {
                    List<PersonView> sons = Brothers(father);
                    Dictionary<long, float> hopes = realm == null ? new() : Hopes(realm, father, sons);
                    float mine = hopes.TryGetValue(prince.Identity.id, out float h) ? h : 0f;
                    record.favor = Mathf.Min(100f, record.favor + 8f);
                    if (realm != null && roll < mine / 100f + record.favor / 400f)
                    {
                        realm.DesignateHeir(prince);
                        Feat(record, "crown");
                        text = LM.Get("terminal_prince_c_wait_win");
                    }
                    else text = LM.Get("terminal_prince_c_wait_lose");
                    break;
                }
                case "rally":
                    if (prince.Money >= 1500)
                    {
                        prince.AddMoney(-1500);
                        foreach (string key in record.backers.Keys.ToList()) record.backers[key] = Mathf.Min(100f, record.backers[key] + 8f);
                        FixedFaction faction = BestFaction(realm, record);
                        if (faction != null) record.backers[faction.GetID()] = Mathf.Min(100f, (record.backers.TryGetValue(faction.GetID(), out float b) ? b : 0f) + 8f);
                    }
                    text = LM.Get("terminal_prince_c_rally");
                    break;
                case "coup":
                    if (realm != null && record.retainers >= 20)
                    {
                        Coup(seat, prince, record, realm, father);
                        return;
                    }
                    text = LM.Get("terminal_prince_coup_need");
                    break;
                default:
                    record.fief = true;
                    if (record.peerage < 2) record.peerage = 2;
                    record.fields += 3;
                    text = LM.Get("terminal_prince_r_fief");
                    break;
            }
        }
        else
        {
            PersonView accuser = record.crisisTarget > 0 ? PersonView.Of(SpecificClanManager.getPerson(record.crisisTarget)) : default;
            PrinceRecord other = accuser.Alive ? PrinceBook.Of(accuser) : null;
            switch (choice)
            {
                case "defend":
                    if (other == null || roll < 0.4f + (record.mou - other.mou) / 150f + record.de / 300f) text = LM.Get("terminal_prince_c_defend_win");
                    else
                    {
                        record.favor = Mathf.Max(0f, record.favor - 12f);
                        text = LM.Get("terminal_prince_c_defend_lose");
                    }
                    break;
                case "counter":
                    if (other != null && roll < 0.3f + (record.mou - other.mou) / 120f)
                    {
                        other.favor = Mathf.Max(0f, other.favor - 15f);
                        record.toppled = true;
                        text = string.Format(LM.Get("terminal_prince_c_counter_win"), accuser.Name);
                    }
                    else
                    {
                        record.favor = Mathf.Max(0f, record.favor - 18f);
                        text = LM.Get("terminal_prince_c_counter_lose");
                    }
                    break;
                default:
                    record.favor = Mathf.Max(0f, record.favor - 5f);
                    record.de = Math.Min(95, record.de + 3);
                    text = LM.Get("terminal_prince_c_endure");
                    break;
            }
        }
        Log(record, text);
        Notify(seat, text, "court");
    }

    // ───────── 给手机 ─────────
    private static JObject PrinceJson(Seat seat)
    {
        if (!PrinceMode(seat)) return null;
        PersonView prince = PrinceOf(seat);
        PrinceRecord record = PrinceBook.Of(prince);
        if (!prince.Alive || record == null) return null;
        Kingdom realm = FatherRealm(prince, out PersonView father);
        Kingdom home = realm ?? prince.Kingdom;
        int income = PeerageStipend[Mathf.Clamp(record.peerage, 0, 2)] + record.fields * FieldIncome + record.shops * ShopIncome - record.retainers * RetainerCost;
        var json = new JObject
        {
            ["kin"] = record.id.ToString(), ["name"] = prince.Name, ["age"] = Math.Max(0, prince.Age), ["look"] = Look(prince, home),
            ["realm"] = home != null ? NameOf(home) : "", ["money"] = prince.Money, ["income"] = income, ["renown"] = prince.Renown,
            ["virtue"] = home != null ? KingdomFlagSystem.VirtueOf(home) : 2, ["ap"] = record.ap, ["apMax"] = PrinceAp, ["confined"] = record.confined, ["fief"] = record.fief,
            ["stats"] = new JArray(record.wen, record.wu, record.mou, record.de), ["course"] = record.course, ["tutor"] = record.tutor,
            ["favor"] = Mathf.RoundToInt(record.favor),
            ["peerage"] = LM.Get("terminal_prince_peerage_" + Mathf.Clamp(record.peerage, 0, 2)), ["peerageLv"] = record.peerage,
            ["xun"] = record.xun > 0 ? LM.Get("terminal_prince_xun_" + record.xun) : LM.Get("terminal_prince_none"), ["xunLv"] = record.xun,
            ["office"] = LM.Get("terminal_prince_office_" + Mathf.Clamp(record.office, 0, 5)), ["officeLv"] = record.office,
            ["grade"] = GradeName(Grade(record)), ["gradeLv"] = Grade(record), ["merit"] = record.merit,
            ["xunNext"] = record.xun < 12 ? XunMerit[record.xun + 1] : -1,
            ["estate"] = new JObject
            {
                ["stipend"] = PeerageStipend[Mathf.Clamp(record.peerage, 0, 2)], ["fields"] = record.fields, ["shops"] = record.shops,
                ["retainers"] = record.retainers, ["fieldCost"] = FieldCost, ["shopCost"] = ShopCost, ["fieldIncome"] = FieldIncome,
                ["shopIncome"] = ShopIncome, ["retainerCost"] = RetainerCost, ["hire"] = RetainerHire * 5
            },
            ["log"] = new JArray(record.log.Cast<object>().ToArray()),
            ["ladders"] = Ladders(record, prince)
        };
        if (father.Alive)
        {
            json["father"] = new JObject { ["name"] = father.Name, ["age"] = Math.Max(0, father.Age), ["look"] = Look(father, realm), ["ill"] = father.Age >= CrisisAge };
            List<PersonView> sons = Brothers(father);
            Dictionary<long, float> hopes = Hopes(realm, father, sons);
            long heir = realm.GetHeirPerson().Identity?.id ?? -1L;
            var race = new JArray();
            foreach (PersonView son in sons.OrderByDescending(son => hopes.TryGetValue(son.Identity.id, out float h) ? h : 0f))
            {
                PrinceRecord other = PrinceBook.Of(son);
                race.Add(new JObject
                {
                    ["kin"] = son.Identity.id.ToString(), ["name"] = son.Name, ["age"] = Math.Max(0, son.Age), ["look"] = Look(son, realm),
                    ["me"] = son.Identity.id == prince.Identity.id, ["heir"] = son.Identity.id == heir,
                    ["hope"] = Mathf.RoundToInt(hopes.TryGetValue(son.Identity.id, out float hope) ? hope : 0f),
                    ["favor"] = Mathf.RoundToInt(other?.favor ?? 0f), ["backing"] = Mathf.RoundToInt(other == null ? 0f : Backing(realm, other)),
                    ["backers"] = BackerIcons(realm, other)
                });
            }
            json["race"] = race;
            json["backing"] = Mathf.RoundToInt(Backing(realm, record));
        }
        var acts = new JArray();
        foreach (string act in PrinceActs)
            acts.Add(new JObject
            {
                ["kind"] = act, ["label"] = LM.Get("terminal_prince_act_" + act), ["icon"] = PrinceActIcons[act],
                ["sub"] = ActSub(prince, record, realm, act), ["off"] = ActBlocked(prince, record, realm, father, act),
                ["dark"] = act is "frame" or "bribe" or "coup"
            });
        json["acts"] = acts;
        if (record.crisis != null) json["crisis"] = CrisisJson(prince, record, realm, father);
        // 子女与接班
        var kids = new JArray();
        if (prince.Identity != null)
            foreach (PersonView child in KinRoster.Children(prince.Identity).Select(PersonView.Of).Where(child => child.Alive).OrderByDescending(child => child.Age))
            {
                PrinceRecord kid = PrinceBook.Of(child);
                if (kid == null) continue;
                kids.Add(new JObject
                {
                    ["kin"] = child.Identity.id.ToString(), ["name"] = child.Name, ["age"] = Math.Max(0, child.Age), ["male"] = child.Male,
                    ["look"] = Look(child, home), ["stats"] = new JArray(kid.wen, kid.wu, kid.mou, kid.de),
                    ["heir"] = record.successor == child.Identity.id,
                    ["train"] = record.training.TryGetValue(child.Identity.id, out int way) ? way : -1
                });
            }
        json["kids"] = kids;
        json["legacy"] = new JObject
        {
            ["money"] = Math.Max(0L, prince.Money) * 8 / 10, ["retainers"] = record.retainers / 2, ["fields"] = record.fields, ["shops"] = record.shops
        };
        var feats = new JArray();
        foreach (string feat in Feats)
            feats.Add(new JObject
            {
                ["key"] = feat, ["label"] = LM.Get("terminal_prince_feat_" + feat), ["how"] = LM.Get("terminal_prince_feat_how_" + feat),
                ["icon"] = FeatIcons[feat], ["got"] = record.feats.Contains(feat)
            });
        json["feats"] = feats;
        return json;
    }

    private static JArray BackerIcons(Kingdom realm, PrinceRecord record)
    {
        var list = new JArray();
        Empire empire = realm?.GetEmpire();
        if (record == null || empire == null || !CourtSystem.Applies(empire)) return list;
        foreach (FixedFaction faction in CourtSystem.Factions(empire))
            if (record.backers.TryGetValue(faction.GetID(), out float support) && support >= 20f)
                list.Add(new JObject { ["name"] = TerminalIntel.Strip(faction.Name ?? ""), ["ideo"] = IdeologyIcon(empire, faction), ["v"] = Mathf.RoundToInt(support) });
        return list;
    }

    // 四条梯子：眼下在哪一级、下一级是什么、有哪几条路子
    private static JArray Ladders(PrinceRecord record, PersonView prince)
    {
        JObject Ladder(string key, string icon, int level, int max, string now, string next, params string[] ways) =>
            new()
            {
                ["key"] = key, ["icon"] = icon, ["level"] = level, ["max"] = max, ["now"] = now, ["next"] = next,
                ["ways"] = new JArray(ways.Where(way => way != null).Cast<object>().ToArray())
            };
        int grade = Grade(record);
        return new JArray
        {
            Ladder("peerage", "i_title", record.peerage, 2, LM.Get("terminal_prince_peerage_" + record.peerage),
                record.peerage < 2 ? LM.Get("terminal_prince_peerage_" + (record.peerage + 1)) : null,
                record.peerage < 2 ? string.Format(LM.Get("terminal_prince_way_peerage_grace"), PeerageFavor[record.peerage + 1]) : null,
                record.peerage < 2 ? string.Format(LM.Get("terminal_prince_way_peerage_ask"), PeerageAskCost[record.peerage + 1]) : null,
                record.peerage < 2 ? LM.Get("terminal_prince_way_peerage_merit") : null, record.peerage < 2 ? LM.Get("terminal_prince_way_fief") : null),
            Ladder("xun", "x_general", record.xun, 12, record.xun > 0 ? LM.Get("terminal_prince_xun_" + record.xun) : LM.Get("terminal_prince_none"),
                record.xun < 12 ? LM.Get("terminal_prince_xun_" + (record.xun + 1)) : null,
                record.xun < 12 ? string.Format(LM.Get("terminal_prince_way_xun_merit"), record.merit, XunMerit[record.xun + 1]) : null,
                record.xun < XunBuyMax ? string.Format(LM.Get("terminal_prince_way_xun_buy"), XunBuyCost) : null),
            Ladder("office", "i_office", record.office, 5, LM.Get("terminal_prince_office_" + record.office),
                record.office < 5 ? LM.Get("terminal_prince_office_" + (record.office + 1)) : null,
                record.office < 4 ? string.Format(LM.Get("terminal_prince_way_office_grace"), OfficeFavor[record.office + 1], OfficeSkill[record.office + 1]) : null,
                record.office < 4 ? string.Format(LM.Get("terminal_prince_way_office_bribe"), OfficeBribe) : null,
                record.office < 2 ? LM.Get("terminal_prince_way_office_merit") : null,
                record.office < 5 ? LM.Get("terminal_prince_way_regent") : null),
            Ladder("grade", "k_mandate", grade, MaxGrade, GradeName(grade), grade < MaxGrade ? GradeName(grade + 1) : null,
                string.Format(LM.Get("terminal_prince_way_grade_review"), 8 - record.service % 8),
                LM.Get("terminal_prince_way_grade_base"))
        };
    }

    private static string ActSub(PersonView prince, PrinceRecord record, Kingdom realm, string act) => act switch
    {
        "gift" => "−500",
        "befriend" => "−300",
        "petition" when record.peerage < 2 => "−" + PeerageAskCost[record.peerage + 1],
        "seek_office" => "−" + OfficeBribe,
        "buy_xun" => "−" + XunBuyCost,
        "bribe" => "−800",
        "coup" when realm != null => string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(CoupChance(record, realm) * 100f)),
        "volunteer" => string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt((0.45f + record.wu / 200f) * 100f)),
        _ => LM.Get("terminal_prince_sub_" + act)
    };

    private static JObject CrisisJson(PersonView prince, PrinceRecord record, Kingdom realm, PersonView father)
    {
        JObject Option(string key, string icon, string odds, string tone) =>
            new() { ["key"] = key, ["icon"] = icon, ["label"] = LM.Get("terminal_prince_c_" + record.crisis + "_" + key),
                ["sub"] = LM.Get("terminal_prince_c_" + record.crisis + "_" + key + "_sub"), ["odds"] = odds, ["tone"] = tone };
        if (record.crisis == "dying")
        {
            float mine = 0f;
            if (realm != null)
            {
                Dictionary<long, float> hopes = Hopes(realm, father, Brothers(father));
                hopes.TryGetValue(prince.Identity.id, out mine);
            }
            int wait = Mathf.RoundToInt(Mathf.Clamp01(mine / 100f + record.favor / 400f) * 100f);
            int coup = realm == null ? 0 : Mathf.RoundToInt(CoupChance(record, realm) * 100f);
            return new JObject
            {
                ["kind"] = "dying", ["title"] = LM.Get("terminal_prince_c_dying"),
                ["text"] = string.Format(LM.Get("terminal_prince_c_dying_text"), father.Alive ? father.Name : ""),
                ["look"] = father.Alive ? Look(father, realm) : null,
                ["options"] = new JArray
                {
                    Option("wait", "g_palace", string.Format(LM.Get("terminal_prince_odds"), wait), "y"),
                    Option("rally", "x_minister", "−1500", "y"),
                    Option("coup", "k_army", record.retainers >= 20 ? string.Format(LM.Get("terminal_prince_odds_death"), coup) : LM.Get("terminal_prince_coup_need"), "r"),
                    Option("fief", "i_return", LM.Get("terminal_prince_safe"), "g")
                }
            };
        }
        PersonView accuser = record.crisisTarget > 0 ? PersonView.Of(SpecificClanManager.getPerson(record.crisisTarget)) : default;
        PrinceRecord other = accuser.Alive ? PrinceBook.Of(accuser) : null;
        int defend = Mathf.RoundToInt(Mathf.Clamp01(other == null ? 1f : 0.4f + (record.mou - other.mou) / 150f + record.de / 300f) * 100f);
        int counter = Mathf.RoundToInt(Mathf.Clamp01(other == null ? 0f : 0.3f + (record.mou - other.mou) / 120f) * 100f);
        return new JObject
        {
            ["kind"] = "framed", ["title"] = LM.Get("terminal_prince_c_framed"),
            ["text"] = string.Format(LM.Get("terminal_prince_c_framed_text"), accuser.Alive ? accuser.Name : ""),
            ["look"] = accuser.Alive ? Look(accuser, realm) : null,
            ["options"] = new JArray
            {
                Option("defend", "g_law", string.Format(LM.Get("terminal_prince_odds"), defend), "y"),
                Option("counter", "g_spy", string.Format(LM.Get("terminal_prince_odds"), counter), "r"),
                Option("endure", "k_trust", LM.Get("terminal_prince_safe"), "g")
            }
        };
    }
}
