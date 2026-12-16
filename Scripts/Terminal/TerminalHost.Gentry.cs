using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 扮演世家子弟(用户 2026-12-10 "然后做世家"；参考稿 Tasks/ui-mockups/prince-gentry.png 第①⑤⑥⑦屏，和皇子同一套页面)：
//   · 选人页挑一位大家族(GentrySystem 立的世家)在世的成年男丁来做。席位不领国，另走世家子弟这一套；
//   · 本人：四才与课业同皇子；仕途(白身→入仕→县令→郡守→侍郎→尚书→宰执)、爵位五等(县男→国公)、勋官十二转、品阶四条梯子，
//     各有几条路子：应举(中了算本族科名，GentrySystem.OnExamPassed)、求举荐(按门第)、走门路、考课(才具+圣眷+靠山+门生)、
//     从龙之功、军功、宰执恩封；
//   · 宗族：郡望、门第、族众、族产，族中位次(官、爵、名望、捐入族产)，位次第一主持族务、可动用族产；
//   · 家业：俸禄(随仕途)、庄园(置田也替本族买郡望田 GentrySystem.BuyLandWith)、作坊、海船(一年一成翻船)、部曲、门生故吏；
//   · 势力：圣眷、靠山、门生；押宝皇子(那位皇子即位得从龙之功，别人即位失势)；弹劾、兼并是暗路，攒"物议"招来御史弹劾；
//   · 大事：被弹劾、易主(所在之国换了主)；
//   · 接班：立嗣、培养(多一条荫补)，身故嗣子接着玩，爵位降一等袭。
// 数值都是我定的，写在本文件的常量与表里；进度随模组存档(SaveData.terminal_gentry)
public sealed class GentryRecord
{
    public long id;
    public int wen = -1, wu, mou, de;
    public float favor = 30f, patron;
    public int office, peerage, xun, grade, merit, service, retainers, proteges;
    public int fields, shops, ships, ap = 3, quarter = int.MinValue, course;
    public string tutor;
    public bool married, lead;
    public int donated, heat;
    public int lastExamYear = int.MinValue, lastRecommendYear = int.MinValue;
    public long bet = -1, betRuler = -1, betRealm = -1, realmId = -1;
    public long successor = -1;
    // 仕途补给他的那个真实官职(见 TerminalHost.OfficialCareer)；旧档没有这一项，读出 -1
    public long seat = -1;
    public Dictionary<long, int> training = new();
    public List<string> feats = new();
    public List<string> log = new();
    public string crisis;
    public string crisisArg;
}

public static class GentryBook
{
    public static readonly Dictionary<long, GentryRecord> Records = new();

    public static void ResetWorldState() => Records.Clear();

    public static List<GentryRecord> Save() => Records.Values.ToList();

    public static void Load(List<GentryRecord> saved)
    {
        Records.Clear();
        if (saved == null) return;
        foreach (GentryRecord record in saved)
            if (record != null && record.id > 0) Records[record.id] = record;
    }

    public static GentryRecord Of(PersonView person)
    {
        long id = person.Identity?.id ?? -1L;
        if (id <= 0) return null;
        if (!Records.TryGetValue(id, out GentryRecord record)) Records[id] = record = new GentryRecord { id = id };
        if (record.wen < 0)
        {
            int[] talents = PrinceBook.Talents(id, person);
            record.wen = talents[0];
            record.wu = talents[1];
            record.mou = talents[2];
            record.de = talents[3];
            // 门第高的起步圣眷高些
            SpecificClan clan = person.Identity?._specificClan;
            if (clan != null && clan.gentry) record.favor += (5 - GentrySystem.Grade(clan.gentry_pedigree)) * 5f;
        }
        return record;
    }
}

public static partial class TerminalHost
{
    // ───────── 规矩 ─────────
    private const int GentryAp = 3, GentryMaxOffice = 6, GentryMaxPeerage = 6;
    private static readonly int[] GentryStipend = { 0, 15, 30, 50, 80, 120, 180 };
    // 考课升到这一级要的分(才具均值 + 圣眷/5 + 靠山/10 + 门生/2)
    private static readonly int[] GentryReview = { 0, 0, 40, 50, 60, 72, 85 };
    private static readonly int[] GentryOfficeGrade = { 0, 1, 6, 8, 11, 13, 15 };
    private static readonly int[] GentryPeerageGrade = { 0, 8, 9, 11, 12, 15, 16 };
    // 军功进爵要的战功
    private static readonly int[] GentryPeerageMerit = { 0, 6, 10, 16, 24, 34, 46 };
    // 求举荐(察举、中正品评)按门第甲乙丙丁的机会；不是世家的按丁等减半
    private static readonly float[] RecommendChance = { 0f, 0.7f, 0.5f, 0.3f, 0.15f };
    private const int ShipCost = 2000, ShipIncome = 70, DonateAmount = 1500, BetCost = 1000;

    private static readonly string[] GentryActs =
        { "exam", "recommend", "seek_office", "befriend", "host", "volunteer", "marry", "donate", "bet", "purse", "impeach", "annex" };

    private static readonly Dictionary<string, string> GentryActIcons = new()
    {
        ["exam"] = "x_edify", ["recommend"] = "x_minister", ["seek_office"] = "i_office", ["befriend"] = "k_trust", ["host"] = "x_talent",
        ["volunteer"] = "i_campaign", ["marry"] = "d_marry", ["donate"] = "a_clan", ["bet"] = "i_heir", ["purse"] = "k_treasury",
        ["impeach"] = "g_law", ["annex"] = "x_village"
    };

    private static readonly string[] GentryFeats =
    {
        "first_post", "jinshi", "office_4", "office_6", "peerage_1", "peerage_6", "xun_9", "rich", "proteges_30", "clan_lead", "clan_top",
        "kingmaker", "troops_50", "scholar", "grade_top", "heir_ready"
    };

    private static readonly Dictionary<string, string> GentryFeatIcons = new()
    {
        ["first_post"] = "i_office", ["jinshi"] = "x_edify", ["office_4"] = "x_minister", ["office_6"] = "i_chief", ["peerage_1"] = "i_title",
        ["peerage_6"] = "i_title_main", ["xun_9"] = "x_general", ["rich"] = "x_wealth", ["proteges_30"] = "k_people", ["clan_lead"] = "a_clan",
        ["clan_top"] = "a_lineage", ["kingmaker"] = "i_crown", ["troops_50"] = "x_barracks", ["scholar"] = "x_temple", ["grade_top"] = "k_mandate",
        ["heir_ready"] = "i_heir"
    };

    // ───────── 席位 ─────────
    private static PersonView GentryOf(Seat seat) => seat.GentryKin > 0 ? PersonView.Of(SpecificClanManager.getPerson(seat.GentryKin)) : default;

    private static bool GentryMode(Seat seat) => !seat.Held && seat.GentryKin > 0;

    private static SpecificClan ClanOf(PersonView person) => person.Identity?._specificClan;

    private static bool GentryTaken(long kin, Seat except) =>
        SeatByToken.Values.Any(seat => seat != except && (seat.GentryKin == kin || seat.PrinceKin == kin || seat.OfficialKin == kin || seat.LifeKin == kin || seat.Held && seat.Who.Identity?.id == kin));

    // 选人页的世家子弟名单：门第高的世家在前，每家至多三位在世成年男丁(君主除外)
    private static JArray GentryList(Seat seat)
    {
        var list = new JArray();
        IEnumerable<SpecificClan> clans = SpecificClanManager._specificClans
            .Where(clan => clan != null && clan.gentry && clan.Count > 0).OrderByDescending(clan => clan.gentry_pedigree).Take(14);
        foreach (SpecificClan clan in clans)
        {
            List<PersonView> men = clan.LivingPeople.Select(PersonView.Of)
                .Where(person => person.Alive && person.Male && person.Age >= MinAdult && RulingRealm(person) == null)
                .OrderByDescending(person => person.InOffice).ThenByDescending(person => person.Renown).Take(3).ToList();
            foreach (PersonView man in men)
            {
                long kin = man.Identity.id;
                Kingdom realm = man.Kingdom;
                list.Add(new JObject
                {
                    ["kin"] = kin.ToString(), ["name"] = man.Name, ["age"] = Math.Max(0, man.Age), ["clan"] = TerminalIntel.Strip(GentrySystem.JunWang(clan)),
                    ["grade"] = GentrySystem.GradeName(clan), ["realm"] = realm != null ? NameOf(realm) : "", ["look"] = Look(man, realm),
                    ["office"] = man.InOffice, ["taken"] = GentryTaken(kin, seat)
                });
            }
        }
        return list;
    }

    // ───────── 每秒 ─────────
    private static void RunGentry(Seat seat)
    {
        if (!GentryMode(seat)) return;
        PersonView me = GentryOf(seat);
        GentryRecord record = GentryBook.Of(me);
        if (!me.Alive || record == null)
        {
            GentryDied(seat, record);
            return;
        }
        // 登了大位(篡位、被拥立)：席位转成君主
        if (RulingRealm(me) != null && me.Id >= 0)
        {
            seat.GentryKin = -1;
            Assign(seat, me.Id);
            return;
        }
        int month = MonthNow();
        if (record.quarter == int.MinValue) record.quarter = month / 3;
        if (seat.GentryMonth != month)
        {
            seat.GentryMonth = month;
            int income = GentryIncome(record);
            if (income != 0) me.AddMoney(income);
        }
        if (month / 3 > record.quarter)
        {
            record.quarter = month / 3;
            GentryQuarter(seat, me, record);
        }
        GentryFeatCheck(me, record);
    }

    private static int GentryIncome(GentryRecord record) =>
        GentryStipend[Mathf.Clamp(record.office, 0, GentryMaxOffice)] + record.fields * FieldIncome + record.shops * ShopIncome + record.ships * ShipIncome +
        record.proteges - record.retainers * RetainerCost;

    private static void GentryQuarter(Seat seat, PersonView me, GentryRecord record)
    {
        // 课业(同皇子)
        int bonus = record.tutor != null ? 1 : 0;
        switch (Mathf.Clamp(record.course, 0, 3))
        {
            case 0: record.wen = Math.Min(95, record.wen + 3 + bonus); break;
            case 1: record.wu = Math.Min(95, record.wu + 3 + bonus); break;
            case 2:
                record.mou = Math.Min(95, record.mou + 2 + bonus);
                me.AddRenown(5);
                break;
            default:
                record.de = Math.Min(95, record.de + 2 + bonus);
                break;
        }
        record.ap = GentryAp;
        // 仕途落到真实官职上(见 TerminalHost.OfficialCareer)
        GentrySeatSync(me, record);
        record.patron = Mathf.Max(0f, record.patron - 1f);
        if (record.office > 0)
        {
            record.service++;
            if (record.service % 8 == 0)
            {
                record.grade = Math.Min(MaxGrade, record.grade + 1);
                GentryReviewNow(seat, record);
            }
        }
        // 海船：每季四十分之一翻船(一年约一成)
        for (int i = 0; i < record.ships; i++)
            if (UnityEngine.Random.value < 0.025f)
            {
                record.ships--;
                GLog(record, LM.Get("terminal_gentry_log_ship_lost"));
                break;
            }
        // 子女培养：0 延名师 1 习武 2 带在身边 3 荫补(成年、你官居郡守以上)
        foreach (KeyValuePair<long, int> pair in record.training.ToList())
        {
            PersonView child = PersonView.Of(SpecificClanManager.getPerson(pair.Key));
            GentryRecord kid = child.Alive ? GentryBook.Of(child) : null;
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
            else if (pair.Value == 2) kid.mou = Math.Min(95, kid.mou + 2);
            else if (child.Age >= MinAdult && kid.office == 0 && record.office >= 3)
            {
                kid.office = 1;
                GLog(record, string.Format(LM.Get("terminal_gentry_log_yin"), child.Name));
            }
        }
        // 族中位次
        SpecificClan clan = ClanOf(me);
        bool lead = clan != null && ClanRank(me, record, clan, out _) == 1 && me.Age >= 25;
        if (lead && !record.lead) GLog(record, LM.Get("terminal_gentry_log_lead"));
        record.lead = lead;
        // 押宝的皇子：他即位得从龙之功，别人即位失势
        if (record.bet > 0)
        {
            Kingdom realm = World.world.kingdoms.get(record.betRealm);
            PersonView ruler = realm?.data != null && realm.isAlive() ? realm.RulerPerson() : default;
            long now = ruler.Identity?.id ?? -1L;
            if (now == record.bet)
            {
                record.peerage = Math.Min(GentryMaxPeerage, record.peerage + 2);
                record.office = Math.Min(5, record.office + 1);
                record.favor = Mathf.Min(100f, record.favor + 30f);
                GFeat(record, "kingmaker");
                string text = string.Format(LM.Get("terminal_gentry_log_bet_win"), ruler.Name);
                GLog(record, text);
                Notify(seat, text, "court");
                record.bet = -1;
            }
            else if (now != record.betRuler || !PersonView.Of(SpecificClanManager.getPerson(record.bet)).Alive)
            {
                record.favor = Mathf.Max(0f, record.favor - 20f);
                if (record.office > 1 && UnityEngine.Random.value < 0.5f) record.office--;
                string text = LM.Get("terminal_gentry_log_bet_lose");
                GLog(record, text);
                Notify(seat, text, "court");
                record.bet = -1;
            }
        }
        // 宰执与爵位
        if (record.office == 5 && record.favor >= 80f && me.Renown >= 300 && UnityEngine.Random.value < 0.15f)
        {
            record.office = 6;
            GLog(record, string.Format(LM.Get("terminal_gentry_log_office"), LM.Get("terminal_gentry_office_6")));
        }
        if (record.office >= 5 && record.peerage < 4 && UnityEngine.Random.value < 0.08f)
        {
            record.peerage++;
            GLog(record, string.Format(LM.Get("terminal_gentry_log_peerage_grace"), LM.Get("terminal_gentry_peerage_" + record.peerage)));
        }
        // 易主
        long realmNow = me.Kingdom?.data?.id ?? -1L;
        if (record.realmId < 0) record.realmId = realmNow;
        else if (realmNow >= 0 && realmNow != record.realmId)
        {
            Kingdom old = World.world.kingdoms.get(record.realmId);
            record.realmId = realmNow;
            if (record.crisis == null)
            {
                record.crisis = "new_lord";
                record.crisisArg = old?.data != null ? NameOf(old) : "";
            }
        }
        // 物议：暗路做多了御史弹劾
        if (record.crisis == null && record.heat > 0 && UnityEngine.Random.value < record.heat * 0.04f)
        {
            record.crisis = "impeached";
            record.heat = Math.Max(0, record.heat - 2);
        }
        else if (record.heat > 0 && UnityEngine.Random.value < 0.3f) record.heat--;
    }

    // 考课：够分升一级(至多尚书)，不够不升
    private static void GentryReviewNow(Seat seat, GentryRecord record)
    {
        if (record.office <= 0 || record.office >= 5) return;
        int score = GentryScore(record);
        int need = GentryReview[record.office + 1];
        if (record.office + 1 == 5 && record.patron < 50f && record.favor < 70f) return;
        if (score < need) return;
        record.office++;
        string text = string.Format(LM.Get("terminal_gentry_log_review"), LM.Get("terminal_gentry_office_" + record.office));
        GLog(record, text);
        Notify(seat, text, "court");
    }

    private static int GentryScore(GentryRecord record) =>
        (record.wen + record.mou + record.de) / 3 + Mathf.RoundToInt(record.favor / 5f + record.patron / 10f) + record.proteges / 2;

    // 族中位次(1 起)：官、爵、名望、捐入族产比在世的成年男丁
    private static int ClanRank(PersonView me, GentryRecord record, SpecificClan clan, out List<(PersonView person, int score)> table)
    {
        int Mine() => record.office * 15 + record.peerage * 10 + me.Renown / 5 + record.donated / 300;
        table = clan.LivingPeople.Select(PersonView.Of)
            .Where(person => person.Alive && person.Male && person.Age >= MinAdult)
            .Select(person => (person, person.Identity.id == me.Identity.id ? Mine()
                : (person.InOffice ? 40 : 0) + (person.IsKing ? 100 : 0) + person.Renown / 5 +
                  (GentryBook.Records.TryGetValue(person.Identity.id, out GentryRecord other) ? other.office * 15 + other.donated / 300 : 0)))
            .OrderByDescending(pair => pair.Item2).ToList();
        int index = table.FindIndex(pair => pair.person.Identity.id == me.Identity.id);
        return index < 0 ? table.Count + 1 : index + 1;
    }

    private static int GentryGrade(GentryRecord record)
    {
        int bottom = Math.Max(Math.Max(GentryOfficeGrade[Mathf.Clamp(record.office, 0, GentryMaxOffice)],
            GentryPeerageGrade[Mathf.Clamp(record.peerage, 0, GentryMaxPeerage)]), record.xun);
        return Mathf.Clamp(bottom + record.grade, 0, MaxGrade);
    }

    // 白身：无官无爵无勋
    private static bool Unranked(GentryRecord record) => record.office == 0 && record.peerage == 0 && record.xun == 0;

    private static void GLog(GentryRecord record, string text)
    {
        record.log.Insert(0, Date.getCurrentYear() + "·" + Date.getCurrentMonth() + " " + text);
        if (record.log.Count > 12) record.log.RemoveRange(12, record.log.Count - 12);
    }

    private static void GFeat(GentryRecord record, string feat)
    {
        if (record == null || record.feats.Contains(feat)) return;
        record.feats.Add(feat);
        GLog(record, string.Format(LM.Get("terminal_prince_feat_got"), LM.Get("terminal_gentry_feat_" + feat)));
    }

    private static void GentryFeatCheck(PersonView me, GentryRecord record)
    {
        if (record.office >= 1) GFeat(record, "first_post");
        if (record.office >= 4) GFeat(record, "office_4");
        if (record.office >= 6) GFeat(record, "office_6");
        if (record.peerage >= 1) GFeat(record, "peerage_1");
        if (record.peerage >= 6) GFeat(record, "peerage_6");
        if (record.xun >= 9) GFeat(record, "xun_9");
        if (me.Money >= 10000) GFeat(record, "rich");
        if (record.proteges >= 30) GFeat(record, "proteges_30");
        if (record.lead) GFeat(record, "clan_lead");
        SpecificClan clan = ClanOf(me);
        if (clan != null && clan.gentry && GentrySystem.Grade(clan.gentry_pedigree) == 1) GFeat(record, "clan_top");
        if (record.retainers >= 50) GFeat(record, "troops_50");
        if (record.wen >= 80) GFeat(record, "scholar");
        if (GentryGrade(record) >= MaxGrade) GFeat(record, "grade_top");
        if (record.successor > 0 && GentryBook.Records.TryGetValue(record.successor, out GentryRecord kid) &&
            (kid.wen + kid.wu + kid.mou + kid.de) / 4 >= 60) GFeat(record, "heir_ready");
    }

    // 身故：席位跟着嗣子(没立嗣照长子)，家财八成、产业、一半部曲门生、降一等袭爵、功业簿
    private static void GentryDied(Seat seat, GentryRecord record)
    {
        PersonView dead = GentryOf(seat);
        long next = record?.successor ?? -1L;
        PersonView heir = next > 0 ? PersonView.Of(SpecificClanManager.getPerson(next)) : default;
        if (!heir.Alive && dead.Identity != null)
            heir = KinRoster.Children(dead.Identity).Select(PersonView.Of).Where(child => child.Alive && child.Male).OrderByDescending(child => child.Age)
                .FirstOrDefault();
        seat.GentryKin = -1;
        if (!heir.Alive || heir.Identity == null)
        {
            seat.Vacate("dead");
            seat.FormerRuler = dead.Name;
            return;
        }
        GentryRecord kid = GentryBook.Of(heir);
        if (record != null && kid != null)
        {
            foreach (string feat in record.feats)
                if (!kid.feats.Contains(feat)) kid.feats.Add(feat);
            long money = Math.Max(0L, dead.Money);
            if (money > 0) heir.AddMoney((int)Math.Min(int.MaxValue, money * 8 / 10));
            kid.fields += record.fields;
            kid.shops += record.shops;
            kid.ships += record.ships;
            kid.retainers += record.retainers / 2;
            kid.proteges += record.proteges / 2;
            kid.peerage = Math.Max(kid.peerage, record.peerage - 1);
            GLog(kid, string.Format(LM.Get("terminal_prince_log_inherit"), dead.Name));
        }
        seat.GentryKin = heir.Identity.id;
        Notify(seat, string.Format(LM.Get("terminal_prince_log_inherit"), dead.Name), "court");
    }

    // ───────── 命令 ─────────
    private static bool GentryDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("gentry:", StringComparison.Ordinal)) return false;
        string what = id.Substring(7);
        if (what == "take")
        {
            if (seat.Held || !long.TryParse(target, out long kin) || GentryTaken(kin, seat)) return true;
            PersonView person = PersonView.Of(SpecificClanManager.getPerson(kin));
            if (!person.Alive) return true;
            seat.Vacate("none");
            seat.GentryKin = kin;
            seat.OfficialKin = -1;
            GentryBook.Of(person);
            seat.NextState = 0f;
            return true;
        }
        if (!GentryMode(seat)) return true;
        PersonView me = GentryOf(seat);
        GentryRecord record = GentryBook.Of(me);
        if (!me.Alive || record == null) return true;
        switch (what)
        {
            case "leave":
                seat.GentryKin = -1;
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
                    GLog(record, LM.Get("terminal_prince_log_tutor"));
                }
                break;
            case "buy":
                GentryBuy(me, record, choice);
                break;
            case "heir":
                if (long.TryParse(target, out long son) && me.Identity != null && KinRoster.Children(me.Identity).Any(child => child.id == son))
                {
                    record.successor = son;
                    GentryBook.Of(PersonView.Of(SpecificClanManager.getPerson(son)));
                    if (int.TryParse(choice, out int way) && way >= 0 && way <= 3) record.training[son] = way;
                }
                break;
            case "crisis":
                GentryCrisis(seat, me, record, choice);
                break;
            default:
                GentryAct(seat, me, record, what);
                break;
        }
        seat.NextState = 0f;
        return true;
    }

    private static void GentryBuy(PersonView me, GentryRecord record, string what)
    {
        switch (what)
        {
            case "field" when me.Money >= FieldCost:
                me.AddMoney(-FieldCost);
                record.fields++;
                // 置田也替本族在郡望买进田产(钱付给卖地的百姓)
                SpecificClan clan = ClanOf(me);
                if (GentrySystem.IsLanded(clan)) GentrySystem.BuyLandWith(clan.id, FieldCost);
                GLog(record, LM.Get("terminal_prince_log_field"));
                break;
            case "shop" when me.Money >= ShopCost:
                me.AddMoney(-ShopCost);
                record.shops++;
                GLog(record, LM.Get("terminal_prince_log_shop"));
                break;
            case "ship" when me.Money >= ShipCost:
                me.AddMoney(-ShipCost);
                record.ships++;
                GLog(record, LM.Get("terminal_gentry_log_ship"));
                break;
            case "retainer" when me.Money >= RetainerHire * 5:
                me.AddMoney(-RetainerHire * 5);
                record.retainers += 5;
                GLog(record, LM.Get("terminal_gentry_log_retainer"));
                break;
        }
    }

    private static int SeekOfficeCost(GentryRecord record) => 1000 + 1000 * record.office;

    // 押宝的那位皇子：储君，没有就储望最高的
    private static PersonView BetTarget(PersonView me, out Kingdom realm, out PersonView ruler)
    {
        realm = me.Kingdom;
        ruler = realm?.data != null && realm.isAlive() ? realm.RulerPerson() : default;
        if (!ruler.Alive) return default;
        PersonView heir = realm.GetHeirPerson();
        if (heir.Alive && heir.Identity != null && heir.Identity.id != me.Identity?.id) return heir;
        List<PersonView> sons = Brothers(ruler);
        if (sons.Count == 0) return default;
        Dictionary<long, float> hopes = Hopes(realm, ruler, sons);
        return sons.OrderByDescending(son => hopes.TryGetValue(son.Identity.id, out float h) ? h : 0f).First();
    }

    private static string GentryBlocked(PersonView me, GentryRecord record, string act)
    {
        if (record.ap <= 0) return LM.Get("terminal_prince_no_ap");
        long money = me.Money;
        int year = Date.getCurrentYear();
        return act switch
        {
            "exam" when record.office >= 2 => LM.Get("terminal_prince_done"),
            "exam" when year == record.lastExamYear => LM.Get("terminal_gentry_once_year"),
            "recommend" when record.office >= 1 => LM.Get("terminal_prince_done"),
            "recommend" when year - record.lastRecommendYear < 2 => LM.Get("terminal_gentry_once_year"),
            "seek_office" when record.office >= 3 => LM.Get("terminal_gentry_bribe_cap"),
            "seek_office" when money < SeekOfficeCost(record) => LM.Get("terminal_prince_poor"),
            "seek_office" when (record.mou + record.wen) / 2 < 25 + record.office * 10 => LM.Get("terminal_prince_unfit"),
            "befriend" when money < 300 => LM.Get("terminal_prince_poor"),
            "host" when money < 400 => LM.Get("terminal_prince_poor"),
            "volunteer" when me.Kingdom == null || !me.Kingdom.hasEnemies() => LM.Get("terminal_prince_no_war"),
            "marry" when record.married => LM.Get("terminal_prince_done"),
            "donate" when ClanOf(me) == null => LM.Get("terminal_gentry_no_clan"),
            "donate" when money < DonateAmount => LM.Get("terminal_prince_poor"),
            "bet" when record.bet > 0 => LM.Get("terminal_prince_done"),
            "bet" when money < BetCost => LM.Get("terminal_prince_poor"),
            "bet" when !BetTarget(me, out _, out _).Alive => LM.Get("terminal_gentry_no_prince"),
            "purse" when !record.lead => LM.Get("terminal_gentry_need_lead"),
            "purse" when (ClanOf(me)?.gentry_purse ?? 0f) < 500f => LM.Get("terminal_gentry_purse_empty"),
            "impeach" when record.office < 3 => LM.Get("terminal_gentry_need_office"),
            _ => null
        };
    }

    private static void GentryAct(Seat seat, PersonView me, GentryRecord record, string act)
    {
        if (!GentryActs.Contains(act)) return;
        string blocked = GentryBlocked(me, record, act);
        if (blocked != null)
        {
            Notify(seat, blocked, "court");
            return;
        }
        record.ap--;
        float roll = UnityEngine.Random.value;
        SpecificClan clan = ClanOf(me);
        string text;
        switch (act)
        {
            case "exam":
            {
                record.lastExamYear = Date.getCurrentYear();
                float pass = Mathf.Clamp01(0.1f + (record.wen - 40) / 80f);
                if (roll < pass)
                {
                    bool jinshi = roll < pass * 0.35f;
                    record.office = Math.Max(record.office, jinshi ? 2 : 1);
                    me.AddRenown(jinshi ? 40 : 15);
                    GentrySystem.OnExamPassed(me, jinshi);
                    if (jinshi) GFeat(record, "jinshi");
                    text = LM.Get(jinshi ? "terminal_gentry_r_jinshi" : "terminal_gentry_r_exam");
                }
                else text = string.Format(LM.Get("terminal_gentry_r_exam_fail"), Mathf.RoundToInt(pass * 100f));
                break;
            }
            case "recommend":
            {
                record.lastRecommendYear = Date.getCurrentYear();
                int tier = clan != null && clan.gentry ? GentrySystem.Grade(clan.gentry_pedigree) : 4;
                float chance = RecommendChance[tier] * (GentrySystem.OfHouse(clan) ? 1f : 0.5f) + me.Renown / 2000f + record.de / 400f;
                if (roll < chance)
                {
                    record.office = 1;
                    text = LM.Get("terminal_gentry_r_recommend");
                }
                else text = LM.Get("terminal_gentry_r_recommend_fail");
                break;
            }
            case "seek_office":
                me.AddMoney(-SeekOfficeCost(record));
                record.heat++;
                record.office++;
                text = string.Format(LM.Get("terminal_gentry_log_office"), LM.Get("terminal_gentry_office_" + record.office));
                break;
            case "befriend":
                me.AddMoney(-300);
                record.patron = Mathf.Min(100f, record.patron + 10f);
                record.favor = Mathf.Min(100f, record.favor + 2f);
                text = LM.Get("terminal_gentry_r_befriend");
                break;
            case "host":
                me.AddMoney(-400);
                me.AddRenown(8);
                if (record.office >= 2) record.proteges++;
                text = LM.Get("terminal_gentry_r_host");
                break;
            case "volunteer":
            {
                float win = 0.45f + record.wu / 200f + record.retainers / 400f;
                if (roll < win)
                {
                    int got = 2 + record.retainers / 20;
                    record.merit += got;
                    while (record.xun < 12 && record.merit >= XunMerit[record.xun + 1]) record.xun++;
                    while (record.peerage < 4 && record.merit >= GentryPeerageMerit[record.peerage + 1])
                    {
                        record.peerage++;
                        GLog(record, string.Format(LM.Get("terminal_gentry_log_peerage_merit"), LM.Get("terminal_gentry_peerage_" + record.peerage)));
                    }
                    record.favor = Mathf.Min(100f, record.favor + 3f);
                    text = string.Format(LM.Get("terminal_gentry_r_volunteer_win"), got);
                }
                else
                {
                    record.retainers = Math.Max(0, record.retainers - 5);
                    text = LM.Get("terminal_gentry_r_volunteer_lose");
                }
                break;
            }
            case "marry":
                record.married = true;
                me.AddRenown(15);
                record.patron = Mathf.Min(100f, record.patron + 15f);
                me.AddMoney(800);
                text = LM.Get("terminal_gentry_r_marry");
                break;
            case "donate":
                me.AddMoney(-DonateAmount);
                clan.gentry_purse += DonateAmount;
                record.donated += DonateAmount;
                record.de = Math.Min(95, record.de + 1);
                text = LM.Get("terminal_gentry_r_donate");
                break;
            case "bet":
            {
                PersonView prince = BetTarget(me, out Kingdom realm, out PersonView ruler);
                me.AddMoney(-BetCost);
                record.bet = prince.Identity.id;
                record.betRuler = ruler.Identity?.id ?? -1L;
                record.betRealm = realm.data.id;
                // 那位皇子(要是有人在做)记下这家的支持
                PrinceRecord theirs = PrinceBook.Of(prince);
                FixedFaction faction = clan != null ? GentrySystem.Faction(clan) : null;
                if (theirs != null && faction != null)
                    theirs.backers[faction.GetID()] = Mathf.Min(100f, (theirs.backers.TryGetValue(faction.GetID(), out float v) ? v : 0f) + 10f);
                if (theirs != null) theirs.favor = Mathf.Min(100f, theirs.favor + 1f);
                text = string.Format(LM.Get("terminal_gentry_r_bet"), prince.Name);
                break;
            }
            case "purse":
            {
                int take = Mathf.FloorToInt(Mathf.Min(clan.gentry_purse * 0.3f, 3000f));
                clan.gentry_purse -= take;
                me.AddMoney(take);
                record.donated = Math.Max(0, record.donated - take);
                record.heat++;
                text = string.Format(LM.Get("terminal_gentry_r_purse"), take);
                break;
            }
            case "impeach":
            {
                float win = 0.35f + (record.mou - 50) / 100f + record.patron / 300f;
                if (roll < win)
                {
                    record.merit++;
                    record.proteges += 3;
                    record.favor = Mathf.Min(100f, record.favor + 5f);
                    text = LM.Get("terminal_gentry_r_impeach_win") + GentryImpeachReal(me);
                }
                else
                {
                    record.favor = Mathf.Max(0f, record.favor - 15f);
                    record.heat += 2;
                    text = LM.Get("terminal_gentry_r_impeach_lose");
                }
                break;
            }
            default: // annex
                record.fields++;
                record.de = Math.Max(5, record.de - 3);
                record.heat += 2;
                if (GentrySystem.IsLanded(clan)) GentrySystem.BuyLandWith(clan.id, FieldCost * 0.3f);
                text = LM.Get("terminal_gentry_r_annex");
                break;
        }
        GLog(record, text);
        Notify(seat, text, "court");
    }

    private static void GentryCrisis(Seat seat, PersonView me, GentryRecord record, string choice)
    {
        if (record.crisis == null) return;
        float roll = UnityEngine.Random.value;
        string text = null;
        if (record.crisis == "impeached")
        {
            switch (choice)
            {
                case "defend":
                    if (roll < DefendChance(record)) text = LM.Get("terminal_gentry_c_defend_win");
                    else
                    {
                        if (record.office > 0) record.office--;
                        else me.AddMoney(-(int)Math.Min(1000L, Math.Max(0L, me.Money)));
                        record.favor = Mathf.Max(0f, record.favor - 15f);
                        text = LM.Get("terminal_gentry_c_defend_lose");
                    }
                    break;
                case "bribe":
                    if (me.Money < 2000) return;
                    me.AddMoney(-2000);
                    if (roll < 0.85f) text = LM.Get("terminal_gentry_c_bribe_win");
                    else
                    {
                        record.heat += 2;
                        if (record.office > 0) record.office--;
                        text = LM.Get("terminal_gentry_c_bribe_lose");
                    }
                    break;
                case "scapegoat":
                    record.donated = Math.Max(0, record.donated - 3000);
                    record.de = Math.Max(5, record.de - 4);
                    text = LM.Get("terminal_gentry_c_scapegoat");
                    break;
                default:
                    if (record.office > 0) record.office--;
                    record.de = Math.Min(95, record.de + 3);
                    text = LM.Get("terminal_gentry_c_resign");
                    break;
            }
        }
        else
        {
            switch (choice)
            {
                case "serve":
                    record.favor = 40f;
                    record.office = Math.Min(record.office, 3);
                    record.de = Math.Max(5, record.de - 2);
                    text = LM.Get("terminal_gentry_c_serve");
                    break;
                case "recluse":
                    record.office = 0;
                    me.AddRenown(30);
                    record.de = Math.Min(95, record.de + 5);
                    text = LM.Get("terminal_gentry_c_recluse");
                    break;
                case "resist":
                    if (record.retainers < 30) return;
                    if (roll < Mathf.Clamp01(record.retainers / 100f))
                    {
                        me.AddRenown(40);
                        record.merit += 3;
                        text = LM.Get("terminal_gentry_c_resist_win");
                    }
                    else
                    {
                        record.fields /= 2;
                        record.retainers = 0;
                        text = LM.Get("terminal_gentry_c_resist_lose");
                    }
                    break;
                default:
                    me.AddMoney(record.fields * FieldCost / 3);
                    record.fields /= 2;
                    record.office = 0;
                    text = LM.Get("terminal_gentry_c_flee");
                    break;
            }
        }
        record.crisis = null;
        record.crisisArg = null;
        if (text == null) return;
        GLog(record, text);
        Notify(seat, text, "court");
    }

    private static float DefendChance(GentryRecord record) => Mathf.Clamp01(0.35f + record.de / 200f + record.patron / 200f);

    // ───────── 给手机(与皇子同一套页面：P.role = gentry) ─────────
    private static JObject GentryJson(Seat seat)
    {
        if (!GentryMode(seat)) return null;
        PersonView me = GentryOf(seat);
        GentryRecord record = GentryBook.Of(me);
        if (!me.Alive || record == null) return null;
        Kingdom home = me.Kingdom;
        SpecificClan clan = ClanOf(me);
        int grade = GentryGrade(record);
        string gradeName = Unranked(record) ? LM.Get("terminal_gentry_plain") : GradeName(grade);
        var json = new JObject
        {
            ["role"] = "gentry", ["kin"] = record.id.ToString(), ["name"] = me.Name, ["age"] = Math.Max(0, me.Age), ["look"] = Look(me, home),
            ["realm"] = home != null ? NameOf(home) : "", ["money"] = me.Money, ["income"] = GentryIncome(record), ["renown"] = me.Renown,
            ["virtue"] = home != null ? KingdomFlagSystem.VirtueOf(home) : 2, ["ap"] = record.ap, ["apMax"] = GentryAp, ["confined"] = 0, ["fief"] = false,
            ["stats"] = new JArray(record.wen, record.wu, record.mou, record.de), ["course"] = record.course, ["tutor"] = record.tutor,
            ["favor"] = Mathf.RoundToInt(record.favor), ["patron"] = Mathf.RoundToInt(record.patron), ["proteges"] = record.proteges,
            ["peerage"] = LM.Get("terminal_gentry_office_" + Mathf.Clamp(record.office, 0, GentryMaxOffice)),
            ["grade"] = gradeName,
            ["estate"] = new JObject
            {
                ["stipend"] = GentryStipend[Mathf.Clamp(record.office, 0, GentryMaxOffice)], ["fields"] = record.fields, ["shops"] = record.shops,
                ["ships"] = record.ships, ["retainers"] = record.retainers, ["proteges"] = record.proteges, ["fieldCost"] = FieldCost, ["shopCost"] = ShopCost,
                ["shipCost"] = ShipCost, ["fieldIncome"] = FieldIncome, ["shopIncome"] = ShopIncome, ["shipIncome"] = ShipIncome,
                ["retainerCost"] = RetainerCost, ["hire"] = RetainerHire * 5
            },
            ["log"] = new JArray(record.log.Cast<object>().ToArray()),
            ["ladders"] = GentryLadders(record, me)
        };
        // 宗族
        if (clan != null)
        {
            int rank = ClanRank(me, record, clan, out List<(PersonView person, int score)> table);
            var members = new JArray();
            foreach ((PersonView person, int score) in table.Take(5))
                members.Add(new JObject
                {
                    ["kin"] = person.Identity.id.ToString(), ["name"] = person.Name, ["age"] = Math.Max(0, person.Age), ["look"] = Look(person, person.Kingdom),
                    ["me"] = person.Identity.id == me.Identity.id, ["office"] = person.InOffice, ["king"] = person.IsKing, ["score"] = score
                });
            var c = new JObject
            {
                ["name"] = TerminalIntel.Strip(clan.gentry ? GentrySystem.JunWang(clan) : clan.name ?? ""), ["gentry"] = clan.gentry,
                ["grade"] = clan.gentry ? GentrySystem.GradeName(clan) : LM.Get("terminal_gentry_commoner"),
                ["pedigree"] = Mathf.RoundToInt(clan.gentry_pedigree), ["kin"] = GentrySystem.Members(clan), ["purse"] = Mathf.RoundToInt(clan.gentry_purse),
                ["rank"] = rank, ["of"] = table.Count, ["lead"] = record.lead, ["members"] = members
            };
            FixedFaction faction = GentrySystem.Faction(clan);
            Empire empire = home?.GetEmpire();
            if (faction != null)
            {
                c["faction"] = TerminalIntel.Strip(faction.Name ?? "");
                if (empire != null) c["ideo"] = IdeologyIcon(empire, faction);
            }
            json["clan"] = c;
        }
        // 押宝
        if (record.bet > 0)
        {
            PersonView prince = PersonView.Of(SpecificClanManager.getPerson(record.bet));
            if (prince.Alive) json["bet"] = new JObject { ["name"] = prince.Name, ["look"] = Look(prince, prince.Kingdom) };
        }
        var acts = new JArray();
        foreach (string act in GentryActs)
            acts.Add(new JObject
            {
                ["kind"] = act, ["label"] = LM.Get("terminal_gentry_act_" + act), ["icon"] = GentryActIcons[act],
                ["sub"] = GentryActSub(me, record, act), ["off"] = GentryBlocked(me, record, act), ["dark"] = act is "impeach" or "annex" or "purse"
            });
        json["acts"] = acts;
        json["heat"] = record.heat;
        if (record.crisis != null) json["crisis"] = GentryCrisisJson(me, record);
        var kids = new JArray();
        if (me.Identity != null)
            foreach (PersonView child in KinRoster.Children(me.Identity).Select(PersonView.Of).Where(child => child.Alive).OrderByDescending(child => child.Age))
            {
                GentryRecord kid = GentryBook.Of(child);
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
            ["money"] = Math.Max(0L, me.Money) * 8 / 10, ["retainers"] = record.retainers / 2, ["fields"] = record.fields, ["shops"] = record.shops,
            ["proteges"] = record.proteges / 2
        };
        var feats = new JArray();
        foreach (string feat in GentryFeats)
            feats.Add(new JObject
            {
                ["key"] = feat, ["label"] = LM.Get("terminal_gentry_feat_" + feat), ["how"] = LM.Get("terminal_gentry_feat_how_" + feat),
                ["icon"] = GentryFeatIcons[feat], ["got"] = record.feats.Contains(feat)
            });
        json["feats"] = feats;
        return json;
    }

    private static JArray GentryLadders(GentryRecord record, PersonView me)
    {
        JObject Ladder(string key, string icon, int level, int max, string now, string next, params string[] ways) =>
            new()
            {
                ["key"] = key, ["icon"] = icon, ["level"] = level, ["max"] = max, ["now"] = now, ["next"] = next,
                ["ways"] = new JArray(ways.Where(way => way != null).Cast<object>().ToArray())
            };
        int o = record.office, p = record.peerage, grade = GentryGrade(record);
        string Office(int i) => LM.Get("terminal_gentry_office_" + i);
        string Peerage(int i) => LM.Get("terminal_gentry_peerage_" + i);
        return new JArray
        {
            Ladder("office", "i_office", o, GentryMaxOffice, Office(o), o < GentryMaxOffice ? Office(o + 1) : null,
                o < 2 ? LM.Get("terminal_gentry_way_exam") : null,
                o < 1 ? LM.Get("terminal_gentry_way_recommend") : null,
                o < 3 ? string.Format(LM.Get("terminal_gentry_way_bribe"), SeekOfficeCost(record)) : null,
                o >= 1 && o < 5 ? string.Format(LM.Get("terminal_gentry_way_review"), GentryScore(record), GentryReview[o + 1], 8 - record.service % 8) : null,
                o == 4 ? LM.Get("terminal_gentry_way_shangshu") : null,
                o == 5 ? LM.Get("terminal_gentry_way_zaizhi") : null,
                LM.Get("terminal_gentry_way_kingmaker")),
            Ladder("peerage", "i_title", p, GentryMaxPeerage, p > 0 ? Peerage(p) : LM.Get("terminal_prince_none"), p < GentryMaxPeerage ? Peerage(p + 1) : null,
                p < 4 ? string.Format(LM.Get("terminal_gentry_way_peerage_merit"), record.merit, GentryPeerageMerit[p + 1]) : null,
                p < 4 ? LM.Get("terminal_gentry_way_peerage_grace") : null,
                LM.Get("terminal_gentry_way_kingmaker"), LM.Get("terminal_gentry_way_inherit")),
            Ladder("xun", "x_general", record.xun, 12, record.xun > 0 ? LM.Get("terminal_prince_xun_" + record.xun) : LM.Get("terminal_prince_none"),
                record.xun < 12 ? LM.Get("terminal_prince_xun_" + (record.xun + 1)) : null,
                record.xun < 12 ? string.Format(LM.Get("terminal_prince_way_xun_merit"), record.merit, XunMerit[record.xun + 1]) : null),
            Ladder("grade", "k_mandate", Unranked(record) ? 0 : grade + 1, MaxGrade + 1, Unranked(record) ? LM.Get("terminal_gentry_plain") : GradeName(grade),
                grade < MaxGrade ? GradeName(Unranked(record) ? grade : grade + 1) : null,
                LM.Get("terminal_gentry_way_grade_base"))
        };
    }

    private static string GentryActSub(PersonView me, GentryRecord record, string act) => act switch
    {
        "exam" => string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(Mathf.Clamp01(0.1f + (record.wen - 40) / 80f) * 100f)),
        "seek_office" => "−" + SeekOfficeCost(record),
        "befriend" => "−300",
        "host" => "−400",
        "donate" => "−" + DonateAmount,
        "bet" => BetTarget(me, out _, out _) is { Alive: true } prince ? prince.Name : "−" + BetCost,
        "volunteer" => string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(Mathf.Clamp01(0.45f + record.wu / 200f + record.retainers / 400f) * 100f)),
        "impeach" => string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(Mathf.Clamp01(0.35f + (record.mou - 50) / 100f + record.patron / 300f) * 100f)),
        _ => LM.Get("terminal_gentry_sub_" + act)
    };

    private static JObject GentryCrisisJson(PersonView me, GentryRecord record)
    {
        JObject Option(string key, string icon, string odds, string tone) =>
            new() { ["key"] = key, ["icon"] = icon, ["label"] = LM.Get("terminal_gentry_c_" + record.crisis + "_" + key),
                ["sub"] = LM.Get("terminal_gentry_c_" + record.crisis + "_" + key + "_sub"), ["odds"] = odds, ["tone"] = tone };
        if (record.crisis == "impeached")
            return new JObject
            {
                ["kind"] = "impeached", ["title"] = LM.Get("terminal_gentry_c_impeached"), ["text"] = LM.Get("terminal_gentry_c_impeached_text"),
                ["options"] = new JArray
                {
                    Option("defend", "g_law", string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(DefendChance(record) * 100f)), "y"),
                    Option("bribe", "k_treasury", me.Money >= 2000 ? "−2000 · 85%" : LM.Get("terminal_prince_poor"), "r"),
                    Option("scapegoat", "a_clan", LM.Get("terminal_prince_safe"), "r"),
                    Option("resign", "i_return", LM.Get("terminal_prince_safe"), "g")
                }
            };
        return new JObject
        {
            ["kind"] = "new_lord", ["title"] = LM.Get("terminal_gentry_c_new_lord"),
            ["text"] = string.Format(LM.Get("terminal_gentry_c_new_lord_text"), record.crisisArg ?? "", me.Kingdom != null ? NameOf(me.Kingdom) : ""),
            ["options"] = new JArray
            {
                Option("serve", "i_office", LM.Get("terminal_prince_safe"), "y"),
                Option("recluse", "x_temple", LM.Get("terminal_prince_safe"), "g"),
                Option("resist", "x_barracks", record.retainers >= 30
                    ? string.Format(LM.Get("terminal_prince_odds"), Mathf.RoundToInt(Mathf.Clamp01(record.retainers / 100f) * 100f))
                    : LM.Get("terminal_gentry_need_troops"), "r"),
                Option("flee", "i_return", LM.Get("terminal_prince_safe"), "g")
            }
        };
    }
}
