using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 君主志向与青史评价(用户 2026-12-10 选的君主玩法第三批"志向与青史：即位立志，一生记功过，身后定谥号和史官评语，多人时可以互相比"；
// 2026-12-10 "然后做君主志向与青史评价")：
//   · 立志：领着君主时挑一个志向，各有看得见的目标(按立志那年的国势起算)：开疆拓土(城池一倍半)、富国裕民(国库按城数)、
//     天下太平(各城民心均值 70 且不打仗满三年)、中兴社稷(帝国正统 +20)、革除积弊(帝国积弊均值 −20)、名垂青史(名望 +300)；
//     达成记大功、加名望，可以再立；中途改志记一过；
//   · 功过簿：每年按城池得失、战胜战败、平叛失利(帝国在位记录 ReignRecordSystem)记功过，事件抉择(TerminalHost.Events)也记；
//   · 青史：在位时照游戏的谥法(PosthumousNameGenerator.Decide，拿当下的在位统计)预拟庙号谥号(每年重拟一次)，按功过分五等写史臣评语；
//     君主身故、失位或换人时定稿入青史，之后嗣君追谥了就换成真的谥号；
//   · 多人：各席位当今之君的志向、功过、品第并排看，青史榜列历代定稿。
// 数值都是我定的，写在本文件的常量里。王国之君没有帝国在位记录：不拟谥号，只记城池得失与事件
public sealed class MeritEntry
{
    public int year, pts;
    public string text = "";
}

public sealed class AmbitionRecord
{
    public long id;
    public string seat = "", ruler = "", realm = "", ambition = "";
    public int startYear, endYear = -1, since, changed = int.MinValue;
    public int baseCities, baseMoney, baseMandate = -1, baseMalady = -1, baseRenown, peaceYears;
    public int lastYear = int.MinValue, lastCities = -1, lastWon, lastLost, lastRebels;
    public int score;
    public List<string> done = new();
    public List<MeritEntry> merits = new();
    public bool finished;
    public string tier = "", comment = "", shi = "", shiReason = "";
    public long empireId = -1, reignId = -1, realmId = -1;
}

public static class AmbitionBook
{
    public static readonly Dictionary<long, AmbitionRecord> Records = new();

    public static void ResetWorldState() => Records.Clear();

    public static List<AmbitionRecord> Save() => Records.Values.ToList();

    public static void Load(List<AmbitionRecord> saved)
    {
        Records.Clear();
        if (saved == null) return;
        foreach (AmbitionRecord record in saved)
            if (record != null && record.id > 0) Records[record.id] = record;
    }
}

public static partial class TerminalHost
{
    private static readonly string[] Ambitions = { "expand", "wealth", "peace", "restore", "reform", "renown" };
    private static readonly Dictionary<string, string> AmbitionIcons = new()
    {
        ["expand"] = "k_cities", ["wealth"] = "k_treasury", ["peace"] = "g_palace", ["restore"] = "k_mandate",
        ["reform"] = "g_law", ["renown"] = "a_history"
    };
    private const int AmbitionDone = 30, AmbitionDoneRenown = 100, AmbitionChange = -10, AmbitionChangeMonths = 12, MaxMerits = 30;
    private const int PeaceStability = 70, PeaceYears = 3, RestoreGain = 20, ReformDrop = 20, RenownGain = 300, WealthPerCity = 400;
    // 品第：功过合计到这些分就进上一等
    private static readonly int[] TierScores = { -60, -20, 20, 60 };
    private static readonly string[] Tiers = { "tyrant", "mediocre", "steady", "able", "sage" };

    private static bool EmperorSeat(Seat seat, out Empire empire)
    {
        empire = OwnEmpire(seat);
        return empire?.data != null;
    }

    private static bool AmbitionOpen(Seat seat, string key)
    {
        bool emperor = EmperorSeat(seat, out Empire empire);
        return key switch
        {
            "restore" => emperor,
            "reform" => emperor && MaladySystem.Applies(empire),
            _ => true
        };
    }

    private static AmbitionRecord AmbitionOf(Seat seat)
    {
        if (!seat.Held || seat.Realm == null) return null;
        PersonView ruler = seat.Realm.RulerPerson();
        long id = ruler.Identity?.id ?? -1L;
        if (id <= 0 || !IsSeatRuler(seat, ruler)) return null;
        if (AmbitionBook.Records.TryGetValue(id, out AmbitionRecord record))
        {
            if (record.finished) return null;
        }
        else
        {
            AmbitionBook.Records[id] = record = new AmbitionRecord
            {
                id = id, ruler = ruler.Name, realm = NameOf(seat.Realm), startYear = Date.getCurrentYear(),
                lastCities = seat.Realm.cities?.Count ?? 0
            };
            Empire empire = EmperorSeat(seat, out Empire own) ? own : null;
            if (empire?.data?.currentHistory is { } reign)
            {
                record.lastWon = reign.wars_won;
                record.lastLost = reign.wars_lost;
                record.lastRebels = reign.rebellions_lost;
            }
        }
        record.seat = seat.Name ?? "";
        record.ruler = ruler.Name;
        record.realm = NameOf(seat.Realm);
        record.realmId = seat.Realm.id;
        return record;
    }

    private static float AverageStability(Kingdom realm)
    {
        var values = realm.cities?.Select(city => CityStabilitySystem.State(city)?.stability).Where(v => v.HasValue).Select(v => v.Value).ToList();
        return values == null || values.Count == 0 ? 50f : values.Average();
    }

    // 志向进度：0..1
    private static float AmbitionProgress(Seat seat, AmbitionRecord record, out string now, out string goal)
    {
        Kingdom realm = seat.Realm;
        EmperorSeat(seat, out Empire empire);
        now = goal = "";
        switch (record.ambition)
        {
            case "expand":
            {
                int target = Math.Max(record.baseCities + 3, Mathf.CeilToInt(record.baseCities * 1.5f));
                int have = realm.cities?.Count ?? 0;
                now = have.ToString(); goal = target.ToString();
                return Mathf.Clamp01((have - record.baseCities) / (float)Math.Max(1, target - record.baseCities));
            }
            case "wealth":
            {
                int target = Math.Max(record.baseMoney * 3 / 2, WealthPerCity * CityCount(realm));
                int have = realm.GetMoney();
                now = have.ToString(); goal = target.ToString();
                return Mathf.Clamp01(have / (float)Math.Max(1, target));
            }
            case "peace":
                now = Mathf.RoundToInt(AverageStability(realm)) + " · " + record.peaceYears;
                goal = PeaceStability + " · " + PeaceYears;
                return Mathf.Clamp01(record.peaceYears / (float)PeaceYears);
            case "restore":
            {
                if (empire == null) return 0f;
                int target = Math.Min(100, record.baseMandate + RestoreGain);
                now = empire.Mandate.ToString(); goal = target.ToString();
                return Mathf.Clamp01((empire.Mandate - record.baseMandate) / (float)Math.Max(1, target - record.baseMandate));
            }
            case "reform":
            {
                if (empire == null) return 0f;
                int target = Math.Max(0, record.baseMalady - ReformDrop);
                int have = Mathf.RoundToInt(MaladySystem.Average(empire));
                now = have.ToString(); goal = target.ToString();
                return Mathf.Clamp01((record.baseMalady - have) / (float)Math.Max(1, record.baseMalady - target));
            }
            case "renown":
            {
                int target = record.baseRenown + RenownGain, have = realm.RulerPerson().Renown;
                now = have.ToString(); goal = target.ToString();
                return Mathf.Clamp01((have - record.baseRenown) / (float)RenownGain);
            }
        }
        return 0f;
    }

    private static void Merit(AmbitionRecord record, int pts, string text)
    {
        if (record == null || pts == 0) return;
        record.score += pts;
        record.merits.Insert(0, new MeritEntry { year = Date.getCurrentYear(), pts = pts, text = text });
        if (record.merits.Count > MaxMerits) record.merits.RemoveRange(MaxMerits, record.merits.Count - MaxMerits);
    }

    // 事件抉择记功过(见 TerminalHost.Events)
    private static readonly HashSet<string> MeritChoices = new() { "grain", "silver", "remit", "envoy", "punish", "survey", "curb", "edict", "rites", "amnesty", "dismiss", "execute", "reinforce", "yield", "grant", "respect", "drop_case", "recall", "consult" };
    private static readonly HashSet<string> FaultChoices = new() { "cover", "favor", "ignore", "flog", "duoqing", "rewrite", "kill_historian", "purge", "punish_one" };
    private static void EventMerit(Seat seat, string option, string kind, string text)
    {
        AmbitionRecord record = AmbitionOf(seat);
        if (record == null) return;
        if (option == "leave") Merit(record, kind == "annex" ? -3 : -5, text);
        else if (MeritChoices.Contains(option)) Merit(record, 3, text);
        else if (FaultChoices.Contains(option)) Merit(record, -3, text);
    }

    // ───────── 每月看一回；每年记一回城池战事的功过 ─────────
    private static void RunAmbition(Seat seat)
    {
        // 所跟的君主不在了(身故、失位、换人)：定稿入青史
        if (seat.AmbKin > 0)
        {
            long current = seat.Held && seat.Realm != null ? seat.Realm.RulerPerson().Identity?.id ?? -1L : -1L;
            if (current != seat.AmbKin)
            {
                // 只是这个席位换了人、那位还在位：不定稿
                if (AmbitionBook.Records.TryGetValue(seat.AmbKin, out AmbitionRecord gone) && !gone.finished && !StillReigning(gone)) Finalize(gone);
                seat.AmbKin = -1;
            }
        }
        AmbitionRecord record = AmbitionOf(seat);
        if (record == null) return;
        seat.AmbKin = record.id;
        Kingdom realm = seat.Realm;
        EmperorSeat(seat, out Empire empire);
        if (empire != null)
        {
            record.empireId = empire.id;
            record.reignId = empire.data.currentHistory?.id ?? -1L;
        }
        int year = Date.getCurrentYear();
        if (record.lastYear == int.MinValue) record.lastYear = year;
        if (year > record.lastYear)
        {
            record.lastYear = year;
            int cities = realm.cities?.Count ?? 0;
            if (record.lastCities >= 0 && cities != record.lastCities)
            {
                int delta = cities - record.lastCities;
                Merit(record, delta > 0 ? delta * 2 : delta * 3,
                    string.Format(LM.Get(delta > 0 ? "terminal_amb_m_gain" : "terminal_amb_m_loss"), Math.Abs(delta)));
            }
            record.lastCities = cities;
            if (empire?.data?.currentHistory is { } reign)
            {
                if (reign.wars_won > record.lastWon) Merit(record, 5 * (reign.wars_won - record.lastWon), string.Format(LM.Get("terminal_amb_m_won"), reign.wars_won - record.lastWon));
                if (reign.wars_lost > record.lastLost) Merit(record, -6 * (reign.wars_lost - record.lastLost), string.Format(LM.Get("terminal_amb_m_lost"), reign.wars_lost - record.lastLost));
                if (reign.rebellions_lost > record.lastRebels) Merit(record, -8 * (reign.rebellions_lost - record.lastRebels), LM.Get("terminal_amb_m_rebels"));
                record.lastWon = reign.wars_won;
                record.lastLost = reign.wars_lost;
                record.lastRebels = reign.rebellions_lost;
            }
            if (record.ambition == "peace")
                record.peaceYears = AverageStability(realm) >= PeaceStability && !CorpsSystem.IsAtWar(realm) ? record.peaceYears + 1 : 0;
            record.shi = "";
        }
        if (string.IsNullOrEmpty(record.ambition)) return;
        if (AmbitionProgress(seat, record, out _, out _) >= 1f)
        {
            record.done.Add(record.ambition);
            Merit(record, AmbitionDone, string.Format(LM.Get("terminal_amb_m_done"), LM.Get("terminal_amb_" + record.ambition)));
            realm.RulerPerson().AddRenown(AmbitionDoneRenown);
            Notify(seat, string.Format(LM.Get("terminal_amb_done"), LM.Get("terminal_amb_" + record.ambition)), "court");
            record.ambition = "";
        }
    }

    private static void SetBase(Seat seat, AmbitionRecord record)
    {
        Kingdom realm = seat.Realm;
        EmperorSeat(seat, out Empire empire);
        record.since = MonthNow();
        record.baseCities = realm.cities?.Count ?? 0;
        record.baseMoney = realm.GetMoney();
        record.baseMandate = empire != null ? empire.Mandate : -1;
        record.baseMalady = empire != null && MaladySystem.Applies(empire) ? Mathf.RoundToInt(MaladySystem.Average(empire)) : -1;
        record.baseRenown = realm.RulerPerson().Renown;
        record.peaceYears = 0;
    }

    private static bool AmbitionDecree(Seat seat, string id, string choice)
    {
        if (id != "ambition:set") return false;
        AmbitionRecord record = AmbitionOf(seat);
        if (record == null || choice == null || !Ambitions.Contains(choice) || !AmbitionOpen(seat, choice)) return true;
        if (record.ambition == choice) return true;
        if (!string.IsNullOrEmpty(record.ambition))
        {
            if (MonthNow() - record.since < AmbitionChangeMonths) return true;
            Merit(record, AmbitionChange, string.Format(LM.Get("terminal_amb_m_change"), LM.Get("terminal_amb_" + record.ambition)));
        }
        record.ambition = choice;
        SetBase(seat, record);
        string text = string.Format(LM.Get("terminal_amb_vow"), record.ruler, LM.Get("terminal_amb_" + choice));
        record.merits.Insert(0, new MeritEntry { year = Date.getCurrentYear(), pts = 0, text = text });
        Notify(seat, text, "court");
        seat.NextState = 0f;
        return true;
    }

    // ───────── 评语 ─────────
    private static int TierOf(int score)
    {
        int tier = 0;
        while (tier < TierScores.Length && score >= TierScores[tier]) tier++;
        return tier;
    }

    private static string Comment(AmbitionRecord record, int years)
    {
        var parts = new List<string>();
        if (record.done.Count > 0) parts.Add(string.Format(LM.Get("terminal_amb_c_done"), string.Join(LM.Get("terminal_amb_c_sep"), record.done.Select(key => LM.Get("terminal_amb_" + key)))));
        int gained = record.merits.Where(m => m.pts > 0).Sum(m => m.pts), lost = -record.merits.Where(m => m.pts < 0).Sum(m => m.pts);
        if (gained > 0 || lost > 0) parts.Add(string.Format(LM.Get("terminal_amb_c_tally"), gained, lost));
        string body = parts.Count > 0 ? string.Join(LM.Get("terminal_amb_c_sep"), parts) + LM.Get("terminal_amb_c_end") : "";
        return string.Format(LM.Get("terminal_amb_c_head"), record.ruler, Math.Max(0, years)) + body +
               LM.Get("terminal_amb_c_" + Tiers[TierOf(record.score)]);
    }

    // 照游戏的谥法拿当下的在位统计预拟(帝国才有)：庙号谥号与缘由；每年重拟一次(用字有随机)
    private static void PreviewShi(Seat seat, AmbitionRecord record)
    {
        if (!string.IsNullOrEmpty(record.shi) || !EmperorSeat(seat, out Empire empire)) return;
        EmpireCraftHistory reign = empire.data.currentHistory;
        if (reign == null || !empire.AllowsPosthumousNames()) return;
        try
        {
            PersonView ruler = seat.Realm.RulerPerson();
            var draft = new EmpireCraftHistory
            {
                id = reign.id, identity_id = reign.identity_id, emperor = reign.emperor, dynasty_name = reign.dynasty_name,
                royal_surname = reign.royal_surname, empire_name = reign.empire_name, is_first = reign.is_first,
                total_time = Date.getYearsSince(empire.data.newEmperor_timestamp), start_cities = reign.start_cities,
                max_cities = Math.Max(reign.max_cities, empire.countCities()), end_cities = empire.countCities(),
                start_mandate = reign.start_mandate, end_mandate = empire.Mandate, wars_won = reign.wars_won,
                wars_lost = reign.wars_lost, rebellions = reign.rebellions, rebellions_lost = reign.rebellions_lost,
                age_at_end = ruler.Age, restorer = ruler.HasTrait(RulerTraitSystem.Restorer) || ruler.HasTrait(RulerTraitSystem.GreatRestorer),
                ruler_grade = RulerQualitySystem.Of(ruler).ToString(), was_controlled = reign.was_controlled || empire.data.is_been_controlled
            };
            var names = PosthumousNameGenerator.Decide(empire, draft);
            record.shi = (names.HasTemple ? LM.Get(names.miao) + LM.Get(names.miao_suffix) + " · " : "") + LM.Get(names.shi);
            record.shiReason = LM.Get(names.reason);
        }
        catch (Exception)
        {
            record.shi = "";
        }
    }

    private static bool StillReigning(AmbitionRecord record)
    {
        Kingdom realm = record.realmId >= 0 ? World.world.kingdoms.get(record.realmId) : null;
        return realm?.data != null && !realm.isRekt() && realm.RulerPerson().Identity?.id == record.id;
    }

    private static void Finalize(AmbitionRecord record)
    {
        record.finished = true;
        record.endYear = Date.getCurrentYear();
        record.tier = Tiers[TierOf(record.score)];
        record.comment = Comment(record, record.endYear - record.startYear);
    }

    // 定稿之后嗣君追谥了：换成真谥号
    private static string FinalShi(AmbitionRecord record)
    {
        if (record.empireId < 0 || record.reignId < 0) return record.shi;
        Empire empire = ModClass.EMPIRE_MANAGER?.get(record.empireId);
        EmpireCraftHistory reign = empire?.data?.history?.FirstOrDefault(h => h != null && h.id == record.reignId);
        if (reign == null || string.IsNullOrEmpty(reign.shihao_name)) return record.shi;
        return (string.IsNullOrEmpty(reign.miaohao_name) ? "" : LM.Get(reign.miaohao_name) + LM.Get(reign.miaohao_suffix) + " · ") +
               LM.Get(reign.shihao_name);
    }

    private static JObject AnnalRow(AmbitionRecord record, bool final) => new()
    {
        ["seat"] = record.seat, ["ruler"] = record.ruler, ["realm"] = record.realm, ["score"] = record.score,
        ["tier"] = LM.Get("terminal_amb_tier_" + (final ? record.tier : Tiers[TierOf(record.score)])),
        ["tierLv"] = Array.IndexOf(Tiers, final ? record.tier : Tiers[TierOf(record.score)]),
        ["years"] = (final ? record.endYear : Date.getCurrentYear()) - record.startYear,
        ["ambition"] = string.IsNullOrEmpty(record.ambition) ? "" : LM.Get("terminal_amb_" + record.ambition),
        ["done"] = record.done.Count, ["shi"] = final ? FinalShi(record) : record.shi, ["comment"] = final ? record.comment : ""
    };

    // ───────── 给手机 ─────────
    private static JObject AmbitionJson(Seat seat)
    {
        AmbitionRecord record = AmbitionOf(seat);
        if (record == null) return null;
        PreviewShi(seat, record);
        var json = AnnalRow(record, false);
        json["comment"] = Comment(record, Date.getCurrentYear() - record.startYear);
        json["shiReason"] = record.shiReason;
        json["emperor"] = EmperorSeat(seat, out _);
        if (!string.IsNullOrEmpty(record.ambition))
        {
            float progress = AmbitionProgress(seat, record, out string now, out string goal);
            json["current"] = new JObject
            {
                ["key"] = record.ambition, ["icon"] = AmbitionIcons[record.ambition], ["label"] = LM.Get("terminal_amb_" + record.ambition),
                ["goal"] = LM.Get("terminal_amb_" + record.ambition + "_goal"), ["now"] = now, ["target"] = goal,
                ["progress"] = Mathf.RoundToInt(progress * 100f),
                ["lock"] = Math.Max(0, AmbitionChangeMonths - (MonthNow() - record.since))
            };
        }
        json["options"] = new JArray(Ambitions.Select(key => new JObject
        {
            ["key"] = key, ["icon"] = AmbitionIcons[key], ["label"] = LM.Get("terminal_amb_" + key),
            ["sub"] = LM.Get("terminal_amb_" + key + "_goal"), ["off"] = !AmbitionOpen(seat, key), ["done"] = record.done.Count(d => d == key)
        }));
        json["merits"] = new JArray(record.merits.Take(12).Select(m => new JObject { ["year"] = m.year, ["pts"] = m.pts, ["text"] = m.text }));
        // 各席位当今之君并排、青史榜(定稿的按功过排前十)
        json["peers"] = new JArray(SeatByToken.Values.Where(other => other.Held && other.Realm != null)
            .Select(other => AmbitionBook.Records.TryGetValue(other.AmbKin, out AmbitionRecord r) && !r.finished ? r : null)
            .Where(r => r != null).OrderByDescending(r => r.score).Select(r =>
            {
                JObject row = AnnalRow(r, false);
                row["me"] = r.id == record.id;
                return row;
            }));
        json["annals"] = new JArray(AmbitionBook.Records.Values.Where(r => r.finished).OrderByDescending(r => r.score).Take(10)
            .Select(r => AnnalRow(r, true)));
        return json;
    }
}
