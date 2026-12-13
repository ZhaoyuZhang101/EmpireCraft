using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 扮演边将(用户 2026-12-10 "然后做边将"；参考稿 Tasks/ui-mockups/prince-gentry.png 第①屏"边将 · 目标：自立或封王"，与皇子、世家子弟同一套页面)：
//   · 选人页挑一位在世的军团统领(CorpsSystem 挂名统领或统领实体)来做，边镇的排前面。席位不领国，另走边将这一套；
//   · 本人：四才与课业同皇子；军职(校尉→中郎将→将军→都督→节度使→大将军)、爵位(县男→国公→异姓王)、勋官、品阶四条梯子；
//   · 兵权页：所统那支军(真军团：兵力、组织度、老兵、任务、军镇)，军心(兵向着你)、猜忌(朝廷疑你)、圣眷三样此消彼长；
//     练兵、犒赏、出击立功、屯田、入朝述职、送子入质、结交中使、请封；吃空饷、纵兵掳掠、自立是暗路；
//   · 自立：军心够就以军镇之城自成一国(KingdomFounding.Found)、本军随你(CorpsSystem.Transfer)、与旧主开战，席位转成君主；
//   · 大事：猜忌太重朝廷召还(交兵权、称病、就此自立)，军心太低兵变；
//   · 接班：节度使军心足，嗣子接掌本军(藩镇父死子继)，否则只承家业。
// 数值都是我定的，写在本文件的常量与表里；进度随模组存档(SaveData.terminal_generals)
public sealed class GeneralRecord
{
    public long id;
    public int wen = -1, wu, mou, de;
    public float favor = 45f, loyalty = 50f, suspicion = 20f;
    public int post, peerage, xun, grade, merit, service, guards;
    public int fields, shops, ap = 3, quarter = int.MinValue, course;
    public string tutor;
    public bool married, hostage, seeded;
    public int heat;
    // 上回所统的军(身故时嗣子接掌用；统领一死军上的名字就清了)
    public long corpsId = -1;
    public long successor = -1;
    public Dictionary<long, int> training = new();
    public List<string> feats = new();
    public List<string> log = new();
    public string crisis;
}

public static class GeneralBook
{
    public static readonly Dictionary<long, GeneralRecord> Records = new();

    public static void ResetWorldState() => Records.Clear();

    public static List<GeneralRecord> Save() => Records.Values.ToList();

    public static void Load(List<GeneralRecord> saved)
    {
        Records.Clear();
        if (saved == null) return;
        foreach (GeneralRecord record in saved)
            if (record != null && record.id > 0) Records[record.id] = record;
    }

    public static GeneralRecord Of(PersonView person)
    {
        long id = person.Identity?.id ?? -1L;
        if (id <= 0) return null;
        if (!Records.TryGetValue(id, out GeneralRecord record)) Records[id] = record = new GeneralRecord { id = id };
        if (record.wen < 0)
        {
            int[] talents = PrinceBook.Talents(id, person);
            record.wen = talents[0];
            record.wu = Math.Min(95, talents[1] + 15);
            record.mou = talents[2];
            record.de = talents[3];
        }
        return record;
    }
}

public static partial class TerminalHost
{
    // ───────── 规矩 ─────────
    private const int GeneralAp = 3, GeneralMaxPost = 6, GeneralMaxPeerage = 7;
    private static readonly int[] GeneralStipend = { 0, 20, 35, 50, 80, 120, 160 };
    // 军职：要的战功、圣眷(朝廷擢升)
    private static readonly int[] PostMerit = { 0, 0, 2, 5, 9, 15, 24 };
    private static readonly int[] PostFavor = { 0, 0, 30, 40, 50, 60, 80 };
    private static readonly int[] PostGrade = { 0, 8, 10, 12, 14, 15, 16 };
    private static readonly int[] GeneralPeerageGrade = { 0, 8, 9, 11, 12, 15, 16, 17 };
    // 爵位：要的战功(异姓王要另加圣眷 90，或自立称王)
    private static readonly int[] GeneralPeerageMerit = { 0, 4, 7, 11, 16, 22, 30, 40 };
    private const int GuardCost = 3, GuardHire = 150, TuntianCost = 1000, TuntianIncome = 30, PetitionCost = 3000;

    private static readonly string[] GeneralActs =
        { "drill", "reward", "sortie", "tuntian", "memorial", "hostage", "eunuch", "petition", "seek_command", "secret", "skim", "raid", "rebel" };

    private static readonly Dictionary<string, string> GeneralActIcons = new()
    {
        ["drill"] = "arm_infantry", ["reward"] = "k_treasury", ["sortie"] = "i_campaign", ["tuntian"] = "x_village", ["memorial"] = "g_palace",
        ["hostage"] = "i_heir", ["eunuch"] = "x_minister", ["petition"] = "i_title", ["seek_command"] = "x_general", ["secret"] = "g_spy", ["skim"] = "tk_money",
        ["raid"] = "g_spy", ["rebel"] = "k_army"
    };

    private static readonly string[] GeneralFeats =
    {
        "post_5", "post_6", "peerage_1", "peerage_7", "xun_12", "merit_10", "army_10k", "loyal_90", "hostage", "throne", "hereditary", "rich",
        "guards_100", "veteran", "warrior", "heir_ready"
    };

    private static readonly Dictionary<string, string> GeneralFeatIcons = new()
    {
        ["post_5"] = "x_general", ["post_6"] = "i_chief", ["peerage_1"] = "i_title", ["peerage_7"] = "i_title_main", ["xun_12"] = "k_mandate",
        ["merit_10"] = "i_campaign", ["army_10k"] = "k_army", ["loyal_90"] = "k_trust", ["hostage"] = "i_heir", ["throne"] = "i_crown",
        ["hereditary"] = "a_lineage", ["rich"] = "x_wealth", ["guards_100"] = "x_barracks", ["veteran"] = "arm_cavalry", ["warrior"] = "arm_infantry",
        ["heir_ready"] = "a_clan"
    };

    // ───────── 席位 ─────────
    private static PersonView GeneralOf(Seat seat) => seat.GeneralKin > 0 ? PersonView.Of(SpecificClanManager.getPerson(seat.GeneralKin)) : default;

    private static bool GeneralMode(Seat seat) => !seat.Held && seat.GeneralKin > 0;

    private static bool GeneralTaken(long kin, Seat except) =>
        SeatByToken.Values.Any(seat => seat != except &&
                                       (seat.GeneralKin == kin || seat.GentryKin == kin || seat.PrinceKin == kin || seat.OfficialKin == kin || seat.Held && seat.Who.Identity?.id == kin));

    private static Kingdom CorpsRealm(CorpsData corps) => corps == null ? null : World.world.kingdoms.get(corps.kingdom_id) is Kingdom kingdom &&
        kingdom.data != null && kingdom.isAlive() ? kingdom : null;

    // 军镇是不是边镇：邻城有别国的
    private static bool Frontier(City home) =>
        home?.kingdom != null && home.neighbours_cities.Any(city => city?.kingdom != null && city.kingdom != home.kingdom && !city.kingdom.wild);

    // 选人页的边将名单：统领在世、不是君主，边镇在前、兵多在前
    private static JArray GeneralList(Seat seat)
    {
        var list = new JArray();
        if (!CorpsSystem.Enabled) return list;
        var rows = new List<(Kingdom kingdom, CorpsData corps, PersonView general, bool frontier)>();
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
        {
            if (corps == null || corps.militia || !CorpsSystem.HasGeneral(corps) || kingdom?.data == null || kingdom.wild) continue;
            PersonView general = CorpsSystem.GeneralView(corps);
            if (!general.Alive || general.Identity == null || RulingRealm(general) != null) continue;
            rows.Add((kingdom, corps, general, Frontier(CorpsSystem.Home(corps))));
        }
        foreach (var row in rows.OrderByDescending(row => row.frontier).ThenByDescending(row => row.corps.strength).Take(20))
        {
            long kin = row.general.Identity.id;
            list.Add(new JObject
            {
                ["kin"] = kin.ToString(), ["name"] = row.general.Name, ["age"] = Math.Max(0, row.general.Age), ["realm"] = NameOf(row.kingdom),
                ["corps"] = TerminalIntel.Strip(CorpsSystem.Name(row.corps)), ["strength"] = Mathf.RoundToInt(row.corps.strength),
                ["home"] = CorpsSystem.Home(row.corps)?.GetCityName() ?? "", ["frontier"] = row.frontier, ["look"] = Look(row.general, row.kingdom),
                ["taken"] = GeneralTaken(kin, seat)
            });
        }
        return list;
    }

    // 第一回坐上：按所统兵力与边镇定起步军职
    private static void SeedGeneral(GeneralRecord record, CorpsData corps)
    {
        if (record.seeded) return;
        record.seeded = true;
        if (corps == null)
        {
            record.post = Math.Max(record.post, 1);
            return;
        }
        bool frontier = Frontier(CorpsSystem.Home(corps));
        record.post = corps.strength >= 25000f && frontier ? 5 : corps.strength >= 12000f ? 4 : 3;
        record.merit = Math.Max(record.merit, PostMerit[record.post] / 2);
        record.suspicion = Mathf.Clamp(15f + corps.strength / 1000f, 0f, 60f);
    }

    // ───────── 每秒 ─────────
    private static void RunGeneral(Seat seat)
    {
        if (!GeneralMode(seat)) return;
        PersonView me = GeneralOf(seat);
        GeneralRecord record = GeneralBook.Of(me);
        if (!me.Alive || record == null)
        {
            GeneralDied(seat, record);
            return;
        }
        if (RulingRealm(me) != null && me.Id >= 0)
        {
            GFeatG(record, "throne");
            seat.GeneralKin = -1;
            Assign(seat, me.Id);
            return;
        }
        CorpsData corps = CorpsSystem.CorpsOf(me);
        SeedGeneral(record, corps);
        if (corps != null) record.corpsId = corps.id;
        int month = MonthNow();
        if (record.quarter == int.MinValue) record.quarter = month / 3;
        if (seat.GeneralMonth != month)
        {
            seat.GeneralMonth = month;
            int income = GeneralIncome(record);
            if (income != 0) me.AddMoney(income);
        }
        if (month / 3 > record.quarter)
        {
            record.quarter = month / 3;
            GeneralQuarter(seat, me, record, corps);
        }
        GeneralFeatCheck(me, record, corps);
    }

    private static int GeneralIncome(GeneralRecord record) =>
        GeneralStipend[Mathf.Clamp(record.post, 0, GeneralMaxPost)] + record.fields * TuntianIncome + record.shops * ShopIncome - record.guards * GuardCost;

    private static void GeneralQuarter(Seat seat, PersonView me, GeneralRecord record, CorpsData corps)
    {
        int bonus = record.tutor != null ? 1 : 0;
        switch (Mathf.Clamp(record.course, 0, 3))
        {
            case 0: record.wen = Math.Min(95, record.wen + 3 + bonus); break;
            case 1: record.wu = Math.Min(95, record.wu + 3 + bonus); break;
            case 2:
                record.mou = Math.Min(95, record.mou + 2 + bonus);
                me.AddRenown(5);
                break;
            default: record.de = Math.Min(95, record.de + 2 + bonus); break;
        }
        record.ap = GeneralAp;
        Kingdom realm = CorpsRealm(corps) ?? me.Kingdom;
        // 军心：饷足则升、欠饷则降，德望、牙兵稳住；太高慢慢回落
        if (corps != null && realm != null)
        {
            if (CorpsSystem.Unpaid(realm)) record.loyalty -= 6f;
            else if (CorpsSystem.WellPaid(realm)) record.loyalty += 3f;
            record.loyalty += (record.de - 50) / 25f + record.guards / 50f;
            if (record.loyalty > 75f) record.loyalty -= 1.5f;
            // 仗打着：按武略与本军老兵自得战功
            if (CorpsSystem.IsAtWar(realm) && corps.task is "attack" or "defend" && UnityEngine.Random.value < 0.35f + record.wu / 300f)
            {
                record.merit++;
                record.xun = XunFor(record);
            }
        }
        else record.loyalty -= 2f;
        record.loyalty = Mathf.Clamp(record.loyalty, 0f, 100f);
        // 猜忌：兵多、军心向你、牙兵多、功高、节度一方都招疑；圣眷、质子能压
        float target = (corps?.strength ?? 0f) / 500f + record.loyalty / 3f + record.guards / 3f + record.merit + (record.post >= 5 ? 15f : 0f) -
                       record.favor / 4f - (record.hostage ? 20f : 0f) + record.heat * 4f;
        record.suspicion = Mathf.Clamp(record.suspicion + (target - record.suspicion) * 0.15f, 0f, 100f);
        if (record.heat > 0 && UnityEngine.Random.value < 0.3f) record.heat--;
        record.service++;
        if (record.service % 8 == 0) record.grade = Math.Min(MaxGrade, record.grade + 1);
        // 朝廷擢升：战功、圣眷都够就升一级(大将军要在京里有人：圣眷 80)
        if (corps != null && record.post < GeneralMaxPost && record.merit >= PostMerit[record.post + 1] && record.favor >= PostFavor[record.post + 1] &&
            UnityEngine.Random.value < 0.35f)
        {
            record.post++;
            string text = string.Format(LM.Get("terminal_general_log_post"), LM.Get("terminal_general_post_" + record.post));
            GLogG(record, text);
            Notify(seat, text, "court");
        }
        // 军功进爵(至多国公)
        while (record.peerage < 6 && record.merit >= GeneralPeerageMerit[record.peerage + 1])
        {
            record.peerage++;
            GLogG(record, string.Format(LM.Get("terminal_gentry_log_peerage_merit"), PeerageNameG(record.peerage)));
        }
        // 子女培养(同皇子)
        foreach (KeyValuePair<long, int> pair in record.training.ToList())
        {
            PersonView child = PersonView.Of(SpecificClanManager.getPerson(pair.Key));
            GeneralRecord kid = child.Alive ? GeneralBook.Of(child) : null;
            if (kid == null)
            {
                record.training.Remove(pair.Key);
                continue;
            }
            int cost = pair.Value == 0 ? 150 : pair.Value == 1 ? 100 : 0;
            if (me.Money < cost) continue;
            me.AddMoney(-cost);
            if (pair.Value == 0) kid.wen = Math.Min(95, kid.wen + 2);
            else if (pair.Value == 1) kid.wu = Math.Min(95, kid.wu + 2);
            else kid.mou = Math.Min(95, kid.mou + 2);
        }
        // 大事
        if (record.crisis == null && corps != null)
        {
            if (record.suspicion >= 70f && UnityEngine.Random.value < 0.25f) record.crisis = "recall";
            else if (record.loyalty < 25f && UnityEngine.Random.value < 0.3f) record.crisis = "mutiny";
        }
    }

    private static int XunFor(GeneralRecord record)
    {
        int xun = record.xun;
        while (xun < 12 && record.merit >= XunMerit[xun + 1]) xun++;
        return xun;
    }

    private static string PeerageNameG(int level) =>
        level <= 0 ? LM.Get("terminal_prince_none") : level >= 7 ? LM.Get("terminal_general_peerage_7") : LM.Get("terminal_gentry_peerage_" + level);

    private static int GeneralGrade(GeneralRecord record) =>
        Mathf.Clamp(Math.Max(Math.Max(PostGrade[Mathf.Clamp(record.post, 0, GeneralMaxPost)], GeneralPeerageGrade[Mathf.Clamp(record.peerage, 0, GeneralMaxPeerage)]),
            record.xun) + record.grade, 0, MaxGrade);

    private static void GLogG(GeneralRecord record, string text)
    {
        record.log.Insert(0, Date.getCurrentYear() + "·" + Date.getCurrentMonth() + " " + text);
        if (record.log.Count > 12) record.log.RemoveRange(12, record.log.Count - 12);
    }

    private static void GFeatG(GeneralRecord record, string feat)
    {
        if (record == null || record.feats.Contains(feat)) return;
        record.feats.Add(feat);
        GLogG(record, string.Format(LM.Get("terminal_prince_feat_got"), LM.Get("terminal_general_feat_" + feat)));
    }

    private static void GeneralFeatCheck(PersonView me, GeneralRecord record, CorpsData corps)
    {
        if (record.post >= 5) GFeatG(record, "post_5");
        if (record.post >= 6) GFeatG(record, "post_6");
        if (record.peerage >= 1) GFeatG(record, "peerage_1");
        if (record.peerage >= 7) GFeatG(record, "peerage_7");
        if (record.xun >= 12) GFeatG(record, "xun_12");
        if (record.merit >= 10) GFeatG(record, "merit_10");
        if (corps != null && corps.strength >= 10000f) GFeatG(record, "army_10k");
        if (record.loyalty >= 90f) GFeatG(record, "loyal_90");
        if (record.hostage) GFeatG(record, "hostage");
        if (me.Money >= 10000) GFeatG(record, "rich");
        if (record.guards >= 100) GFeatG(record, "guards_100");
        if (corps != null && corps.veterancy >= 60f) GFeatG(record, "veteran");
        if (record.wu >= 80) GFeatG(record, "warrior");
        if (record.successor > 0 && GeneralBook.Records.TryGetValue(record.successor, out GeneralRecord kid) &&
            (kid.wen + kid.wu + kid.mou + kid.de) / 4 >= 60) GFeatG(record, "heir_ready");
    }

    // 身故：嗣子(没立嗣照长子)接着玩；节度使而军心足的，嗣子接掌本军(父死子继)
    private static void GeneralDied(Seat seat, GeneralRecord record)
    {
        PersonView dead = GeneralOf(seat);
        long next = record?.successor ?? -1L;
        PersonView heir = next > 0 ? PersonView.Of(SpecificClanManager.getPerson(next)) : default;
        if (!heir.Alive && dead.Identity != null)
            heir = KinRoster.Children(dead.Identity).Select(PersonView.Of).Where(child => child.Alive && child.Male).OrderByDescending(child => child.Age)
                .FirstOrDefault();
        seat.GeneralKin = -1;
        if (!heir.Alive || heir.Identity == null)
        {
            seat.Vacate("dead");
            seat.FormerRuler = dead.Name;
            return;
        }
        GeneralRecord kid = GeneralBook.Of(heir);
        if (record != null && kid != null)
        {
            foreach (string feat in record.feats)
                if (!kid.feats.Contains(feat)) kid.feats.Add(feat);
            long money = Math.Max(0L, dead.Money);
            if (money > 0) heir.AddMoney((int)Math.Min(int.MaxValue, money * 8 / 10));
            kid.fields += record.fields;
            kid.shops += record.shops;
            kid.guards += record.guards / 2;
            kid.peerage = Math.Max(kid.peerage, record.peerage - 1);
            kid.seeded = true;
            GLogG(kid, string.Format(LM.Get("terminal_prince_log_inherit"), dead.Name));
            // 藩镇父死子继：节度使、军心六成以上、嗣子成年，接掌父亲那支军
            CorpsData corps = record.corpsId >= 0 ? CorpsSystem.All().Select(pair => pair.corps).FirstOrDefault(c => c.id == record.corpsId) : null;
            Kingdom realm = CorpsRealm(corps);
            if (corps != null && realm != null && record.post >= 5 && record.loyalty >= 60f && heir.Age >= MinAdult && !CorpsSystem.HasGeneral(corps) &&
                CorpsSystem.AssignGeneral(realm, corps, heir))
            {
                kid.post = Math.Max(kid.post, 4);
                kid.loyalty = record.loyalty * 0.8f;
                kid.suspicion = Mathf.Min(100f, record.suspicion + 10f);
                GFeatG(kid, "hereditary");
                GLogG(kid, LM.Get("terminal_general_log_hereditary"));
            }
            else kid.post = Math.Max(kid.post, 1);
        }
        seat.GeneralKin = heir.Identity.id;
        Notify(seat, string.Format(LM.Get("terminal_prince_log_inherit"), dead.Name), "court");
    }

    // ───────── 命令 ─────────
    private static bool GeneralDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("general:", StringComparison.Ordinal)) return false;
        string what = id.Substring(8);
        if (what == "take")
        {
            if (seat.Held || !long.TryParse(target, out long kin) || GeneralTaken(kin, seat)) return true;
            PersonView person = PersonView.Of(SpecificClanManager.getPerson(kin));
            if (!person.Alive) return true;
            seat.Vacate("none");
            seat.GeneralKin = kin;
            seat.OfficialKin = -1;
            GeneralBook.Of(person);
            seat.NextState = 0f;
            return true;
        }
        if (!GeneralMode(seat)) return true;
        PersonView me = GeneralOf(seat);
        GeneralRecord record = GeneralBook.Of(me);
        if (!me.Alive || record == null) return true;
        CorpsData corps = CorpsSystem.CorpsOf(me);
        switch (what)
        {
            case "leave":
                seat.GeneralKin = -1;
                seat.Vacate("none");
                break;
            case "course":
                if (int.TryParse(choice, out int course)) record.course = Mathf.Clamp(course, 0, 3);
                break;
            case "tutor":
                if (record.tutor == null && me.Money >= 600)
                {
                    me.AddMoney(-600);
                    record.tutor = LM.Get("terminal_prince_tutor");
                    GLogG(record, LM.Get("terminal_prince_log_tutor"));
                }
                break;
            case "buy":
                if (choice == "field" && me.Money >= TuntianCost)
                {
                    me.AddMoney(-TuntianCost);
                    record.fields++;
                    GLogG(record, LM.Get("terminal_general_log_tuntian"));
                }
                else if (choice == "shop" && me.Money >= ShopCost)
                {
                    me.AddMoney(-ShopCost);
                    record.shops++;
                    GLogG(record, LM.Get("terminal_prince_log_shop"));
                }
                else if (choice == "retainer" && me.Money >= GuardHire * 5)
                {
                    me.AddMoney(-GuardHire * 5);
                    record.guards += 5;
                    GLogG(record, LM.Get("terminal_general_log_guards"));
                }
                break;
            case "heir":
                if (long.TryParse(target, out long son) && me.Identity != null && KinRoster.Children(me.Identity).Any(child => child.id == son))
                {
                    record.successor = son;
                    GeneralBook.Of(PersonView.Of(SpecificClanManager.getPerson(son)));
                    if (int.TryParse(choice, out int way) && way >= 0 && way <= 2) record.training[son] = way;
                }
                break;
            case "crisis":
                GeneralCrisis(seat, me, record, corps, choice);
                break;
            default:
                GeneralAct(seat, me, record, corps, what);
                break;
        }
        seat.NextState = 0f;
        return true;
    }

    private static int RewardCost(CorpsData corps) => corps == null ? 0 : Mathf.Max(200, Mathf.RoundToInt(corps.strength / 20f));

    private static float RebelChance(GeneralRecord record, CorpsData corps) =>
        Mathf.Clamp01(record.loyalty / 100f * 0.7f + record.guards / 300f + record.mou / 400f - (record.hostage ? 0.1f : 0f));

    private static CorpsData FreeCorps(Kingdom realm) =>
        realm == null ? null : CorpsSystem.Of(realm).Where(c => !c.militia && !CorpsSystem.HasGeneral(c)).OrderByDescending(c => c.strength).FirstOrDefault();

    private static string GeneralBlocked(PersonView me, GeneralRecord record, CorpsData corps, string act)
    {
        if (record.ap <= 0) return LM.Get("terminal_prince_no_ap");
        Kingdom realm = CorpsRealm(corps) ?? me.Kingdom;
        long money = me.Money;
        bool needsArmy = act is "drill" or "reward" or "sortie" or "skim" or "raid" or "rebel";
        if (needsArmy && corps == null) return LM.Get("terminal_general_no_army");
        return act switch
        {
            "drill" when money < 300 => LM.Get("terminal_prince_poor"),
            "reward" when money < RewardCost(corps) => LM.Get("terminal_prince_poor"),
            "sortie" when realm == null || !CorpsSystem.IsAtWar(realm) => LM.Get("terminal_prince_no_war"),
            "sortie" when corps.org < 30f => LM.Get("terminal_general_tired"),
            "tuntian" when money < TuntianCost => LM.Get("terminal_prince_poor"),
            "hostage" when record.hostage => LM.Get("terminal_prince_done"),
            "hostage" when me.Identity == null || !KinRoster.Children(me.Identity).Any() => LM.Get("terminal_general_no_son"),
            "eunuch" when money < 800 => LM.Get("terminal_prince_poor"),
            "petition" when record.peerage >= 6 && record.favor < 90f => string.Format(GW(me, "terminal_prince_need_favor"), 90),
            "petition" when record.peerage >= GeneralMaxPeerage => LM.Get("terminal_prince_done"),
            "petition" when money < PetitionCost => LM.Get("terminal_prince_poor"),
            "petition" when record.favor < 50f => string.Format(GW(me, "terminal_prince_need_favor"), 50),
            "seek_command" when corps != null => LM.Get("terminal_prince_done"),
            "seek_command" when record.favor < 45f => string.Format(GW(me, "terminal_prince_need_favor"), 45),
            "seek_command" when FreeCorps(me.Kingdom) == null => LM.Get("terminal_general_no_free"),
            "raid" when realm == null || !CorpsSystem.IsAtWar(realm) => LM.Get("terminal_prince_no_war"),
            "secret" when !QingyiSystem.Mizhe(me.Kingdom?.GetEmpire()) => CourtCustoms.Text("terminal_general_no_mizhe", me.Kingdom?.GetEmpire()),
            "rebel" when record.loyalty < 60f => LM.Get("terminal_general_need_loyalty"),
            "rebel" when CorpsSystem.Home(corps)?.kingdom != realm => LM.Get("terminal_general_no_base"),
            _ => null
        };
    }

    private static void GeneralAct(Seat seat, PersonView me, GeneralRecord record, CorpsData corps, string act)
    {
        if (!GeneralActs.Contains(act)) return;
        string blocked = GeneralBlocked(me, record, corps, act);
        if (blocked != null)
        {
            Notify(seat, blocked, "court");
            return;
        }
        record.ap--;
        float roll = UnityEngine.Random.value;
        Kingdom realm = CorpsRealm(corps) ?? me.Kingdom;
        string text;
        switch (act)
        {
            case "drill":
                me.AddMoney(-300);
                corps.org = Mathf.Min(100f, corps.org + 15f);
                corps.veterancy = Mathf.Min(100f, corps.veterancy + 2f);
                record.loyalty = Mathf.Min(100f, record.loyalty + 2f);
                text = LM.Get("terminal_general_r_drill");
                break;
            case "reward":
                me.AddMoney(-RewardCost(corps));
                record.loyalty = Mathf.Min(100f, record.loyalty + 10f);
                record.suspicion = Mathf.Min(100f, record.suspicion + 3f);
                text = LM.Get("terminal_general_r_reward");
                break;
            case "sortie":
            {
                float win = Mathf.Clamp01(0.35f + record.wu / 200f + corps.org / 400f + corps.veterancy / 400f);
                corps.org = Mathf.Max(0f, corps.org - 15f);
                if (roll < win)
                {
                    int got = 1 + (roll < win * 0.4f ? 1 : 0);
                    record.merit += got;
                    record.xun = XunFor(record);
                    corps.veterancy = Mathf.Min(100f, corps.veterancy + 3f);
                    record.favor = Mathf.Min(100f, record.favor + 3f);
                    me.AddRenown(10);
                    text = string.Format(LM.Get("terminal_general_r_sortie_win"), got);
                }
                else
                {
                    corps.strength *= 0.93f;
                    record.loyalty = Mathf.Max(0f, record.loyalty - 5f);
                    text = LM.Get("terminal_general_r_sortie_lose");
                }
                break;
            }
            case "tuntian":
                me.AddMoney(-TuntianCost);
                record.fields++;
                record.favor = Mathf.Min(100f, record.favor + 1f);
                text = LM.Get("terminal_general_log_tuntian");
                break;
            case "memorial":
                record.favor = Mathf.Min(100f, record.favor + 5f);
                record.suspicion = Mathf.Max(0f, record.suspicion - 10f);
                text = LM.Get("terminal_general_r_memorial");
                break;
            case "hostage":
                record.hostage = true;
                record.suspicion = Mathf.Max(0f, record.suspicion - 25f);
                record.favor = Mathf.Min(100f, record.favor + 5f);
                text = LM.Get("terminal_general_r_hostage");
                break;
            case "eunuch":
                me.AddMoney(-800);
                record.favor = Mathf.Min(100f, record.favor + 6f);
                record.suspicion = Mathf.Max(0f, record.suspicion - 5f);
                text = LM.Get("terminal_general_r_eunuch");
                break;
            case "petition":
                me.AddMoney(-PetitionCost);
                if (roll < 0.3f + record.favor / 200f + record.merit / 100f)
                {
                    record.peerage++;
                    text = string.Format(LM.Get("terminal_general_r_petition_win"), PeerageNameG(record.peerage));
                }
                else
                {
                    record.suspicion = Mathf.Min(100f, record.suspicion + 5f);
                    text = LM.Get("terminal_general_r_petition_lose");
                }
                break;
            case "seek_command":
            {
                CorpsData free = FreeCorps(me.Kingdom);
                if (free != null && CorpsSystem.AssignGeneral(me.Kingdom, free, me))
                {
                    record.post = Math.Max(record.post, 3);
                    record.loyalty = 40f;
                    text = string.Format(LM.Get("terminal_general_r_command"), TerminalIntel.Strip(CorpsSystem.Name(free)));
                }
                else text = LM.Get("terminal_general_no_free");
                break;
            }
            case "secret":
                // 上密折：绕过内阁直达御前；泄露了内阁与同僚生疑
                if (QingyiSystem.GeneralMemorialLeaks())
                {
                    record.favor = Mathf.Min(100f, record.favor + 2f);
                    record.suspicion = Mathf.Min(100f, record.suspicion + 8f);
                    text = CourtCustoms.Text("terminal_general_r_secret_leak", me.Kingdom?.GetEmpire());
                }
                else
                {
                    record.favor = Mathf.Min(100f, record.favor + 6f);
                    record.suspicion = Mathf.Max(0f, record.suspicion - 12f);
                    text = CourtCustoms.Text("terminal_general_r_secret", me.Kingdom?.GetEmpire());
                }
                break;
            case "skim":
            {
                int take = Mathf.Max(100, Mathf.RoundToInt(corps.strength * 0.05f));
                me.AddMoney(take);
                record.heat += 2;
                record.loyalty = Mathf.Max(0f, record.loyalty - 3f);
                text = string.Format(LM.Get("terminal_general_r_skim"), take);
                break;
            }
            case "raid":
            {
                int take = Mathf.Max(200, Mathf.RoundToInt(corps.strength * 0.08f));
                me.AddMoney(take);
                record.de = Math.Max(5, record.de - 4);
                record.loyalty = Mathf.Min(100f, record.loyalty + 4f);
                record.heat += 2;
                text = string.Format(LM.Get("terminal_general_r_raid"), take);
                break;
            }
            default: // rebel
                text = Rebel(seat, me, record, corps, roll);
                if (text == null)
                {
                    record.ap++;
                    return;
                }
                break;
        }
        GLogG(record, text);
        Notify(seat, text, "court");
    }

    // 自立：成了以军镇之城立国、本军随你、与旧主开战(下一拍席位转成君主)；败了兵不从，召还
    private static string Rebel(Seat seat, PersonView me, GeneralRecord record, CorpsData corps, float roll)
    {
        Kingdom origin = CorpsRealm(corps);
        City home = CorpsSystem.Home(corps);
        if (origin == null || home == null || home.kingdom != origin) return LM.Get("terminal_general_no_base");
        if (roll >= RebelChance(record, corps))
        {
            record.loyalty = Mathf.Max(0f, record.loyalty - 30f);
            record.suspicion = 100f;
            record.crisis = "recall";
            return LM.Get("terminal_general_r_rebel_fail");
        }
        Kingdom rebel = KingdomFounding.Found(home, me, rebellion: true);
        if (rebel == null)
        {
            Notify(seat, LM.Get("terminal_general_rebel_forbidden"), "court");
            return null;
        }
        if (!rebel.StartLocalRebelling(EmpireWarType.地方叛乱))
        {
            RebellionStartupService.RollbackCitySplit(home, origin, rebel);
            Notify(seat, LM.Get("terminal_general_rebel_forbidden"), "court");
            return null;
        }
        War war = World.world.diplomacy.startWar(rebel, origin, WarTypeLibrary.rebellion);
        if (war == null)
        {
            RebellionStartupService.RollbackCitySplit(home, origin, rebel);
            Notify(seat, LM.Get("terminal_general_rebel_forbidden"), "court");
            return null;
        }
        war.SetEmpireWarType(EmpireWarType.地方叛乱);
        war.data.name = string.Format(LM.Get("terminal_general_rebel_war"), home.GetCityName(), me.Name);
        CorpsSystem.Transfer(corps, origin, rebel, home);
        record.peerage = GeneralMaxPeerage;
        record.crisis = null;
        string history = string.Format(LM.Get("terminal_general_rebel_history"), me.Name, home.GetCityName(), NameOf(origin));
        EventRecorder.Record(origin, history, me);
        return history;
    }

    private static void GeneralCrisis(Seat seat, PersonView me, GeneralRecord record, CorpsData corps, string choice)
    {
        if (record.crisis == null) return;
        float roll = UnityEngine.Random.value;
        string text;
        if (record.crisis == "recall")
        {
            switch (choice)
            {
                case "obey":
                    if (corps != null) CorpsSystem.LoseGeneral(me);
                    record.suspicion = 10f;
                    record.favor = Mathf.Min(100f, record.favor + 10f);
                    record.de = Math.Min(95, record.de + 3);
                    text = LM.Get("terminal_general_c_obey");
                    break;
                case "excuse":
                    record.suspicion = Mathf.Min(100f, record.suspicion + 10f);
                    record.favor = Mathf.Max(0f, record.favor - 15f);
                    text = LM.Get("terminal_general_c_excuse");
                    break;
                default: // rebel
                    if (corps == null) return;
                    record.crisis = null;
                    string done = Rebel(seat, me, record, corps, roll);
                    if (done == null) return;
                    GLogG(record, done);
                    Notify(seat, done, "court");
                    return;
            }
        }
        else
        {
            switch (choice)
            {
                case "pay":
                    int cost = Mathf.Max(300, Mathf.RoundToInt((corps?.strength ?? 0f) / 10f));
                    if (me.Money < cost) return;
                    me.AddMoney(-cost);
                    record.loyalty = Mathf.Min(100f, record.loyalty + 25f);
                    text = LM.Get("terminal_general_c_pay");
                    break;
                case "purge":
                    if (roll < 0.5f + record.guards / 200f)
                    {
                        record.loyalty = Mathf.Min(100f, record.loyalty + 12f);
                        record.de = Math.Max(5, record.de - 4);
                        text = LM.Get("terminal_general_c_purge_win");
                    }
                    else
                    {
                        if (corps != null) CorpsSystem.LoseGeneral(me);
                        text = LM.Get("terminal_general_c_purge_lose");
                    }
                    break;
                default: // flee
                    if (corps != null) CorpsSystem.LoseGeneral(me);
                    record.favor = Mathf.Max(0f, record.favor - 10f);
                    text = LM.Get("terminal_general_c_flee");
                    break;
            }
        }
        record.crisis = null;
        GLogG(record, text);
        Notify(seat, text, "court");
    }

    // ───────── 给手机(与皇子同一套页面：P.role = general) ─────────
    private static JObject GeneralJson(Seat seat)
    {
        if (!GeneralMode(seat)) return null;
        PersonView me = GeneralOf(seat);
        GeneralRecord record = GeneralBook.Of(me);
        if (!me.Alive || record == null) return null;
        CorpsData corps = CorpsSystem.CorpsOf(me);
        Kingdom home = CorpsRealm(corps) ?? me.Kingdom;
        int grade = GeneralGrade(record);
        var json = new JObject
        {
            ["role"] = "general", ["kin"] = record.id.ToString(), ["name"] = me.Name, ["age"] = Math.Max(0, me.Age), ["look"] = Look(me, home),
            ["realm"] = home != null ? NameOf(home) : "", ["money"] = me.Money, ["income"] = GeneralIncome(record), ["renown"] = me.Renown,
            ["virtue"] = home != null ? KingdomFlagSystem.VirtueOf(home) : 2, ["ap"] = record.ap, ["apMax"] = GeneralAp, ["confined"] = 0, ["fief"] = false,
            ["stats"] = new JArray(record.wen, record.wu, record.mou, record.de), ["course"] = record.course, ["tutor"] = record.tutor,
            ["favor"] = Mathf.RoundToInt(record.favor), ["loyalty"] = Mathf.RoundToInt(record.loyalty), ["suspicion"] = Mathf.RoundToInt(record.suspicion),
            ["merit"] = record.merit, ["heat"] = record.heat, ["hostage"] = record.hostage,
            ["peerage"] = LM.Get("terminal_general_post_" + Mathf.Clamp(record.post, 0, GeneralMaxPost)), ["grade"] = GradeName(grade),
            ["estate"] = new JObject
            {
                ["stipend"] = GeneralStipend[Mathf.Clamp(record.post, 0, GeneralMaxPost)], ["fields"] = record.fields, ["shops"] = record.shops,
                ["retainers"] = record.guards, ["fieldCost"] = TuntianCost, ["shopCost"] = ShopCost, ["fieldIncome"] = TuntianIncome,
                ["shopIncome"] = ShopIncome, ["retainerCost"] = GuardCost, ["hire"] = GuardHire * 5
            },
            ["log"] = new JArray(record.log.Cast<object>().ToArray()),
            ["ladders"] = GeneralLadders(me, record),
            ["words"] = GeneralWords(me)
        };
        if (corps != null)
        {
            City city = CorpsSystem.Home(corps);
            var army = new JObject
            {
                ["name"] = TerminalIntel.Strip(CorpsSystem.Name(corps)), ["strength"] = Mathf.RoundToInt(corps.strength), ["full"] = Mathf.RoundToInt(corps.full),
                ["org"] = Mathf.RoundToInt(corps.org), ["vet"] = CorpsVeterancy.TierName(corps), ["task"] = LM.Get("corps_task_" + corps.task),
                ["home"] = city?.GetCityName() ?? "", ["frontier"] = Frontier(city), ["rebel"] = Mathf.RoundToInt(RebelChance(record, corps) * 100f)
            };
            if (corps.arm >= 0)
            {
                var arm = (CorpsArmSystem.Arm)corps.arm;
                army["arm"] = CorpsArmSystem.Name(arm);
                army["armIcon"] = "arm_" + arm.ToString().ToLowerInvariant();
            }
            if (home != null && CorpsSystem.IsAtWar(home))
                army["enemies"] = new JArray(home.getWars().Select(war => war.getMainAttacker() == home ? war.getMainDefender() : war.getMainAttacker())
                    .Where(enemy => enemy?.data != null).Select(enemy => (object)NameOf(enemy)).Distinct().Take(3).ToArray());
            json["army"] = army;
        }
        var acts = new JArray();
        foreach (string act in GeneralActs)
            acts.Add(new JObject
            {
                ["kind"] = act, ["label"] = CourtCustoms.Text("terminal_general_act_" + act, me.Kingdom?.GetEmpire()), ["icon"] = GeneralActIcons[act],
                ["sub"] = GeneralActSub(me, record, corps, act), ["off"] = GeneralBlocked(me, record, corps, act),
                ["dark"] = act is "skim" or "raid" or "rebel"
            });
        json["acts"] = acts;
        if (record.crisis != null) json["crisis"] = GeneralCrisisJson(me, record, corps);
        var kids = new JArray();
        if (me.Identity != null)
            foreach (PersonView child in KinRoster.Children(me.Identity).Select(PersonView.Of).Where(child => child.Alive).OrderByDescending(child => child.Age))
            {
                GeneralRecord kid = GeneralBook.Of(child);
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
            ["money"] = Math.Max(0L, me.Money) * 8 / 10, ["retainers"] = record.guards / 2, ["fields"] = record.fields, ["shops"] = record.shops,
            ["army"] = record.post >= 5 && record.loyalty >= 60f
        };
        var feats = new JArray();
        foreach (string feat in GeneralFeats)
            feats.Add(new JObject
            {
                ["key"] = feat, ["label"] = LM.Get("terminal_general_feat_" + feat), ["how"] = LM.Get("terminal_general_feat_how_" + feat),
                ["icon"] = GeneralFeatIcons[feat], ["got"] = record.feats.Contains(feat)
            });
        json["feats"] = feats;
        return json;
    }

    private static JArray GeneralLadders(PersonView me, GeneralRecord record)
    {
        JObject Ladder(string key, string icon, int level, int max, string now, string next, params string[] ways) =>
            new()
            {
                ["key"] = key, ["icon"] = icon, ["level"] = level, ["max"] = max, ["now"] = now, ["next"] = next,
                ["ways"] = new JArray(ways.Where(way => way != null).Cast<object>().ToArray())
            };
        int o = record.post, p = record.peerage, grade = GeneralGrade(record);
        string Post(int i) => LM.Get("terminal_general_post_" + i);
        return new JArray
        {
            Ladder("office", "x_general", o, GeneralMaxPost, Post(o), o < GeneralMaxPost ? Post(o + 1) : null,
                o < GeneralMaxPost ? string.Format(GW(me, "terminal_general_way_post"), record.merit, PostMerit[o + 1], Mathf.RoundToInt(record.favor), PostFavor[o + 1]) : null,
                LM.Get("terminal_general_way_sortie"), o == 0 ? GW(me, "terminal_general_way_command") : null),
            Ladder("peerage", "i_title", p, GeneralMaxPeerage, PeerageNameG(p), p < GeneralMaxPeerage ? PeerageNameG(p + 1) : null,
                p < 6 ? string.Format(LM.Get("terminal_gentry_way_peerage_merit"), record.merit, GeneralPeerageMerit[p + 1]) : null,
                string.Format(GW(me, "terminal_general_way_petition"), PetitionCost),
                GW(me, "terminal_general_way_king")),
            Ladder("xun", "k_mandate", record.xun, 12, record.xun > 0 ? LM.Get("terminal_prince_xun_" + record.xun) : LM.Get("terminal_prince_none"),
                record.xun < 12 ? LM.Get("terminal_prince_xun_" + (record.xun + 1)) : null,
                record.xun < 12 ? string.Format(LM.Get("terminal_prince_way_xun_merit"), record.merit, XunMerit[record.xun + 1]) : null),
            Ladder("grade", "i_office", grade, MaxGrade, GradeName(grade), grade < MaxGrade ? GradeName(grade + 1) : null,
                string.Format(LM.Get("terminal_prince_way_grade_review"), 8 - record.service % 8), LM.Get("terminal_general_way_grade_base"))
        };
    }

    // 手机页面自带的华夏原文(军心 · 猜忌 · 圣眷)，本朝另有说法的由 words 换掉
    private static readonly string[] GeneralPageWords = { "pr_j_three", "pr_j_favor" };

    private static JObject GeneralWords(PersonView me)
    {
        var words = new JObject();
        Empire empire = me.Kingdom?.GetEmpire();
        foreach (string word in GeneralPageWords)
            if (CourtCustoms.Variant("terminal_" + word, empire) is string text) words[word] = text;
        return words;
    }

    // 带圣眷的字按本朝文化换说法(恩宠、信任……，见 CourtCustoms)
    private static string GW(PersonView me, string key) => CourtCustoms.Text(key, me.Kingdom?.GetEmpire());

    private static string GeneralActSub(PersonView me, GeneralRecord record, CorpsData corps, string act) => act switch
    {
        "drill" => "−300",
        "reward" => "−" + RewardCost(corps),
        "sortie" when corps != null => string.Format(LM.Get("terminal_prince_odds"),
            Mathf.RoundToInt(Mathf.Clamp01(0.35f + record.wu / 200f + corps.org / 400f + corps.veterancy / 400f) * 100f)),
        "tuntian" => "−" + TuntianCost,
        "eunuch" => "−800",
        "petition" => "−" + PetitionCost,
        "skim" when corps != null => "+" + Mathf.Max(100, Mathf.RoundToInt(corps.strength * 0.05f)),
        "raid" when corps != null => "+" + Mathf.Max(200, Mathf.RoundToInt(corps.strength * 0.08f)),
        "rebel" when corps != null => string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(RebelChance(record, corps) * 100f)),
        _ => GW(me, "terminal_general_sub_" + act)
    };

    private static JObject GeneralCrisisJson(PersonView me, GeneralRecord record, CorpsData corps)
    {
        JObject Option(string key, string icon, string odds, string tone) =>
            new() { ["key"] = key, ["icon"] = icon, ["label"] = LM.Get("terminal_general_c_" + record.crisis + "_" + key),
                ["sub"] = GW(me, "terminal_general_c_" + record.crisis + "_" + key + "_sub"), ["odds"] = odds, ["tone"] = tone };
        if (record.crisis == "recall")
            return new JObject
            {
                ["kind"] = "recall", ["title"] = LM.Get("terminal_general_c_recall"), ["text"] = LM.Get("terminal_general_c_recall_text"),
                ["options"] = new JArray
                {
                    Option("obey", "g_palace", LM.Get("terminal_prince_safe"), "g"),
                    Option("excuse", "k_trust", LM.Get("terminal_general_risky"), "y"),
                    Option("rebel", "k_army", corps != null ? string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(RebelChance(record, corps) * 100f))
                        : LM.Get("terminal_general_no_army"), "r")
                }
            };
        int cost = Mathf.Max(300, Mathf.RoundToInt((corps?.strength ?? 0f) / 10f));
        return new JObject
        {
            ["kind"] = "mutiny", ["title"] = LM.Get("terminal_general_c_mutiny"), ["text"] = LM.Get("terminal_general_c_mutiny_text"),
            ["options"] = new JArray
            {
                Option("pay", "k_treasury", "−" + cost, "y"),
                Option("purge", "g_law", string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(Mathf.Clamp01(0.5f + record.guards / 200f) * 100f)), "r"),
                Option("flee", "i_return", LM.Get("terminal_prince_safe"), "g")
            }
        };
    }
}
