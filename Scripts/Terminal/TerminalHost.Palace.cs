using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 君臣与宫廷(用户 2026-12-10 选的君主玩法第四批"君臣与宫廷：召见、赐宴、宠臣、教导太子、后宫子嗣、君主健康"；2026-12-10 "然后做君臣与宫廷")：
//   · 每季三点宫中行动力，下面各事各花一点；
//   · 群臣：帝国是议事会(CourtSystem.CouncilPeople)，王国是本国官职表上的人；每人对这位君主有一份君臣情谊(按君主记)。
//     召见 +8；赐宴(花国库)全体 +5、名望 +2；宠信一人为宠臣：情谊满、结为恩主门生(PersonalTieSystem.MakePatron)、他那一派圣眷 +10，
//     其余诸臣 −10、吏治积弊 +3；斥责 −20，情谊到 20 以下结怨(MakeRivals)。
//     每季情谊 70 以上的近臣三成进言(各城民心 +1、吏治积弊 −1、或献纳入库)，20 以下的两成告病怨望(他那一派怨望 +5)；情谊每季回落向 50；
//   · 储君与皇子：皇子的四才与扮演皇子同一份(PrinceBook)。亲授：文才或武略 +3；立为储君(KingdomExtension.DesignateHeir)，
//     换掉已立的储君各派怨望 +8；
//   · 后宫：正室与妃嫔(族谱上的 lover、concubines)。宠幸：宠爱 +15，女子 16~45 岁、君主 60 岁以下、她一年内没生过，35% 添一位皇嗣
//    (VirtualGenealogySystem.AddRoyalChild，族谱上记的真子嗣)；体魄 −4；
//     求嗣：不指定是谁，没有配偶也成(RoyalHouseSystem.Beget)，机会同宠幸、膝下无子的加倍，体魄 −4；
//   · 体魄：0~100，按年纪起算；50 岁以上每季 −0.5、50 岁以下体魄不到 60 每季 +1；延医调养(花国库)+8；服食丹药(花国库)五成 +20 并延寿两年、
//     五成 −25；节欲修身(一年一回)+5。体魄 85 以上每年延寿一年(抬高真实年龄的君主保底 royal_anchor_floor，一生至多八年)；
//     体魄 10 以下每季两成驾崩(积劳成疾，走族谱、实体同一套身故)。
// 数值都是我定的，写在本文件的常量里
public sealed class PalaceRecord
{
    public long id;
    public float vigor = -1f;
    public int ap = 3, quarter = int.MinValue, extended, banquetYear = int.MinValue, restraintYear = int.MinValue, lastYear = int.MinValue;
    public long favorite = -1;
    public Dictionary<long, int> rapport = new();
    public Dictionary<long, int> love = new();
    public Dictionary<long, int> lastBirth = new();
    public List<string> log = new();
}

public static class PalaceBook
{
    public static readonly Dictionary<long, PalaceRecord> Records = new();

    public static void ResetWorldState() => Records.Clear();

    public static List<PalaceRecord> Save() => Records.Values.ToList();

    public static void Load(List<PalaceRecord> saved)
    {
        Records.Clear();
        if (saved == null) return;
        foreach (PalaceRecord record in saved)
            if (record != null && record.id > 0) Records[record.id] = record;
    }
}

public static partial class TerminalHost
{
    private const int PalaceAp = 3, MaxMinisters = 8, MaxPalaceLog = 10, MaxExtend = 8;
    private const int SummonGain = 8, BanquetGain = 5, RebukeLoss = 20, FavoriteOthers = 10, TeachGain = 3, LoveGain = 15;
    private const float BirthChance = 0.35f, ElixirWin = 0.5f, DeathAtVigor = 10f, DeathChance = 0.2f;

    private static PalaceRecord PalaceOf(Seat seat, out PersonView ruler)
    {
        ruler = default;
        if (!seat.Held || seat.Realm == null) return null;
        ruler = seat.Realm.RulerPerson();
        long id = ruler.Identity?.id ?? -1L;
        if (id <= 0 || !IsSeatRuler(seat, ruler)) return null;
        if (!PalaceBook.Records.TryGetValue(id, out PalaceRecord record)) PalaceBook.Records[id] = record = new PalaceRecord { id = id };
        if (record.vigor < 0f) record.vigor = Mathf.Clamp(90f - Math.Max(0, ruler.Age - 30) * 1.2f, 20f, 90f);
        return record;
    }

    private static void PalaceLog(PalaceRecord record, string text)
    {
        record.log.Insert(0, Date.getCurrentYear() + "·" + Date.getCurrentMonth() + " " + text);
        if (record.log.Count > MaxPalaceLog) record.log.RemoveRange(MaxPalaceLog, record.log.Count - MaxPalaceLog);
    }

    private static List<PersonView> Ministers(Seat seat, PersonView ruler)
    {
        Empire empire = OwnEmpire(seat);
        IEnumerable<PersonView> people = empire?.data != null && CourtSystem.Applies(empire)
            ? CourtSystem.CouncilPeople(empire)
            : CourtSystem.CoreOfficeHolders(seat.Realm);
        long self = ruler.Identity?.id ?? -1L;
        return people.Where(person => person.Alive && person.Identity != null && person.Identity.id != self)
            .GroupBy(person => person.Identity.id).Select(group => group.First()).Take(MaxMinisters).ToList();
    }

    private static List<PersonView> Consorts(PersonView ruler)
    {
        var list = new List<PersonView>();
        PersonalClanIdentity self = ruler.Identity;
        if (self == null) return list;
        if (self.hasLover() && SpecificClanManager.getPerson(self.lover.identity) is { } wife && wife.is_alive) list.Add(PersonView.Of(wife));
        if (self.concubines != null)
            foreach ((long _, long id) in self.concubines)
                if (SpecificClanManager.getPerson(id) is { } concubine && concubine.is_alive && list.All(p => p.Identity?.id != id))
                    list.Add(PersonView.Of(concubine));
        return list;
    }

    private static int Rapport(PalaceRecord record, long kin) => record.rapport.TryGetValue(kin, out int v) ? v : 50;
    private static void AddRapport(PalaceRecord record, long kin, int delta) => record.rapport[kin] = Mathf.Clamp(Rapport(record, kin) + delta, 0, 100);

    // ───────── 每月看一回：每季回行动力、结情谊与体魄 ─────────
    private static void RunPalace(Seat seat)
    {
        PalaceRecord record = PalaceOf(seat, out PersonView ruler);
        if (record == null) return;
        int quarter = MonthNow() / 3;
        if (record.quarter == int.MinValue) record.quarter = quarter;
        if (quarter <= record.quarter) return;
        record.quarter = quarter;
        record.ap = PalaceAp;
        Kingdom realm = seat.Realm;
        Empire empire = OwnEmpire(seat);
        // 群臣
        foreach (PersonView minister in Ministers(seat, ruler))
        {
            long kin = minister.Identity.id;
            int rapport = Rapport(record, kin);
            if (rapport >= 70 && UnityEngine.Random.value < 0.3f)
            {
                switch (UnityEngine.Random.Range(0, 3))
                {
                    case 0:
                        foreach (City city in realm.cities) Stab(city, 1f);
                        PalaceLog(record, string.Format(LM.Get("terminal_palace_l_advise_people"), minister.Name));
                        break;
                    case 1 when empire != null && MaladySystem.Applies(empire):
                        Malady(empire, MaladySystem.Graft, -1f);
                        PalaceLog(record, string.Format(LM.Get("terminal_palace_l_advise_graft"), minister.Name));
                        break;
                    default:
                        int money = 20 * CityCount(realm);
                        realm.AddMoney(money, TreasuryCategory.Gift);
                        PalaceLog(record, string.Format(LM.Get("terminal_palace_l_advise_money"), minister.Name, money));
                        break;
                }
            }
            else if (rapport <= 20 && UnityEngine.Random.value < 0.2f)
            {
                FixedFaction side = empire != null ? CourtActions.MinisterFaction(empire, minister) : null;
                if (side != null) CourtSystem.AdjustFaction(empire, side, "grievance", 5f);
                PalaceLog(record, string.Format(LM.Get("terminal_palace_l_sulk"), minister.Name));
            }
            if (kin != record.favorite) AddRapport(record, kin, rapport > 50 ? -2 : rapport < 50 ? 2 : 0);
        }
        // 体魄
        int age = ruler.Age;
        if (age >= 50) record.vigor -= 0.5f + (age >= 65 ? 0.5f : 0f);
        else if (record.vigor < 60f) record.vigor += 1f;
        record.vigor = Mathf.Clamp(record.vigor, 0f, 100f);
        int year = Date.getCurrentYear();
        if (year != record.lastYear)
        {
            record.lastYear = year;
            if (record.vigor >= 85f) Extend(ruler, record, 1);
        }
        if (record.vigor <= DeathAtVigor && UnityEngine.Random.value < DeathChance)
        {
            string cause = LM.Get("terminal_palace_death");
            Notify(seat, string.Format(LM.Get("terminal_palace_died"), ruler.Name), "court");
            if (ruler.Body != null) BiographySystem.Kill(ruler.Body, cause, default(PersonView), kind: DeathKind.Other);
            else if (ruler.Identity != null) VirtualGenealogySystem.Kill(ruler.Identity, cause, false, kind: DeathKind.Other);
        }
    }

    // 延寿：抬高真实年龄的君主保底(一生至多 MaxExtend 年)
    private static void Extend(PersonView ruler, PalaceRecord record, int years)
    {
        if (!RealisticAgeSystem.Enabled || ruler.Identity == null || record.extended >= MaxExtend) return;
        years = Math.Min(years, MaxExtend - record.extended);
        int lifespan = RealisticAgeSystem.RoyalLifespan(ruler);
        ruler.Identity.royal_anchor_floor = Math.Max(ruler.Identity.royal_anchor_floor, lifespan + years);
        record.extended += years;
    }

    private static int PalaceCost(Kingdom realm, string act) => act switch
    {
        "banquet" => 50 * CityCount(realm),
        "doctor" => 30 * CityCount(realm),
        "elixir" => 80 * CityCount(realm),
        _ => 0
    };

    // ───────── 下旨 ─────────
    private static bool PalaceDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("palace:")) return false;
        string act = id.Substring(7);
        PalaceRecord record = PalaceOf(seat, out PersonView ruler);
        if (record == null || record.ap <= 0) return true;
        Kingdom realm = seat.Realm;
        Empire empire = OwnEmpire(seat);
        long.TryParse(target ?? "", out long kin);
        int cost = PalaceCost(realm, act);
        if (cost > 0 && realm.GetMoney() < cost)
        {
            Notify(seat, LM.Get("terminal_event_poor"), "court");
            return true;
        }
        PersonView who = kin > 0 && SpecificClanManager.getPerson(kin) is { } person ? PersonView.Of(person) : default;
        string text;
        switch (act)
        {
            case "summon" when who.Alive:
                AddRapport(record, kin, SummonGain);
                text = string.Format(LM.Get("terminal_palace_l_summon"), who.Name);
                break;
            case "banquet":
                if (record.banquetYear == Date.getCurrentYear()) return true;
                record.banquetYear = Date.getCurrentYear();
                foreach (PersonView minister in Ministers(seat, ruler)) AddRapport(record, minister.Identity.id, BanquetGain);
                ruler.AddRenown(2);
                text = string.Format(LM.Get("terminal_palace_l_banquet"), cost);
                break;
            case "favorite" when who.Alive && record.favorite != kin:
                foreach (PersonView minister in Ministers(seat, ruler))
                    if (minister.Identity.id != kin) AddRapport(record, minister.Identity.id, -FavoriteOthers);
                record.favorite = kin;
                record.rapport[kin] = 100;
                PersonalTieSystem.MakePatron(who, ruler, "palace_favorite");
                FixedFaction side = empire != null ? CourtActions.MinisterFaction(empire, who) : null;
                if (side != null) CourtSystem.AdjustFaction(empire, side, "favor", 10f);
                Malady(empire, MaladySystem.Graft, 3f);
                text = string.Format(LM.Get("terminal_palace_l_favorite"), who.Name);
                break;
            case "rebuke" when who.Alive:
                AddRapport(record, kin, -RebukeLoss);
                if (record.favorite == kin) record.favorite = -1;
                if (Rapport(record, kin) < 20) PersonalTieSystem.MakeRivals(who, ruler, "palace_rebuke");
                text = string.Format(LM.Get("terminal_palace_l_rebuke"), who.Name);
                break;
            case "teach" when who.Alive && Brothers(ruler).Any(son => son.Identity?.id == kin):
            {
                PrinceRecord prince = PrinceBook.Of(who);
                if (prince == null) return true;
                bool arms = choice == "wu";
                if (arms) prince.wu = Math.Min(100, prince.wu + TeachGain);
                else prince.wen = Math.Min(100, prince.wen + TeachGain);
                record.vigor = Mathf.Max(0f, record.vigor - 2f);
                text = string.Format(LM.Get(arms ? "terminal_palace_l_teach_wu" : "terminal_palace_l_teach_wen"), who.Name);
                break;
            }
            case "heir" when who.Alive && EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.DesignationPool(realm).Any(person => person.Identity?.id == kin) && realm.GetHeirPerson().Identity?.id != kin:
            {
                bool replaced = realm.HasDesignatedHeir() && realm.DesignatedHeirPerson().Alive;
                realm.DesignateHeir(who);
                realm.SetHeir(who);
                if (replaced) Factions(empire, "grievance", 8f);
                text = string.Format(LM.Get(replaced ? "terminal_palace_l_heir_replace" : "terminal_palace_l_heir"), who.Name);
                break;
            }
            case "love" when who.Alive && Consorts(ruler).Any(c => c.Identity?.id == kin):
            {
                record.love[kin] = Math.Min(100, (record.love.TryGetValue(kin, out int love) ? love : 40) + LoveGain);
                record.vigor = Mathf.Max(0f, record.vigor - 4f);
                int now = MonthNow();
                bool fertile = !who.Male && who.Age >= 16 && who.Age <= 45 && ruler.Age <= 60 &&
                               (!record.lastBirth.TryGetValue(kin, out int last) || now - last >= 12);
                City home = realm.capital ?? realm.cities?.FirstOrDefault();
                if (fertile && UnityEngine.Random.value < BirthChance && ruler.Identity != null &&
                    VirtualGenealogySystem.AddRoyalChild(ruler.Identity, who.Identity, home))
                {
                    record.lastBirth[kin] = now;
                    text = string.Format(LM.Get("terminal_palace_l_birth"), who.Name);
                }
                else text = string.Format(LM.Get("terminal_palace_l_love"), who.Name);
                break;
            }
            // 求嗣：不指定是谁，没有后宫也成；膝下无子的机会加倍
            case "beget" when RoyalHouseSystem.CanBeget(ruler.Identity):
            {
                record.vigor = Mathf.Max(0f, record.vigor - 4f);
                bool born = UnityEngine.Random.value < (Brothers(ruler).Any() ? BirthChance : BirthChance * 2f) && RoyalHouseSystem.Beget(ruler.Identity);
                text = LM.Get(born ? "terminal_palace_l_beget" : "terminal_palace_l_beget_none");
                break;
            }
            case "doctor":
                record.vigor = Mathf.Min(100f, record.vigor + 8f);
                text = string.Format(LM.Get("terminal_palace_l_doctor"), cost);
                break;
            case "elixir":
                if (UnityEngine.Random.value < ElixirWin)
                {
                    record.vigor = Mathf.Min(100f, record.vigor + 20f);
                    Extend(ruler, record, 2);
                    text = LM.Get("terminal_palace_l_elixir_win");
                }
                else
                {
                    record.vigor = Mathf.Max(0f, record.vigor - 25f);
                    text = LM.Get("terminal_palace_l_elixir_lose");
                }
                break;
            case "restraint":
                if (record.restraintYear == Date.getCurrentYear()) return true;
                record.restraintYear = Date.getCurrentYear();
                record.vigor = Mathf.Min(100f, record.vigor + 5f);
                text = LM.Get("terminal_palace_l_restraint");
                break;
            default:
                return true;
        }
        if (cost > 0) realm.SubMoney(cost, act == "banquet" ? TreasuryCategory.Palace : TreasuryCategory.Welfare);
        record.ap--;
        PalaceLog(record, text);
        Notify(seat, text, "court");
        seat.NextState = 0f;
        return true;
    }

    private static string VigorWord(float vigor) =>
        LM.Get(vigor >= 80f ? "terminal_palace_v_strong" : vigor >= 55f ? "terminal_palace_v_fair" : vigor >= 30f ? "terminal_palace_v_weak" : "terminal_palace_v_ill");

    // ───────── 给手机 ─────────
    private static JObject PalaceJson(Seat seat)
    {
        PalaceRecord record = PalaceOf(seat, out PersonView ruler);
        if (record == null) return null;
        Kingdom realm = seat.Realm;
        Empire empire = OwnEmpire(seat);
        var json = new JObject
        {
            ["ap"] = record.ap, ["apMax"] = PalaceAp, ["vigor"] = Mathf.RoundToInt(record.vigor), ["vigorWord"] = VigorWord(record.vigor),
            ["age"] = ruler.Age, ["extended"] = record.extended, ["log"] = new JArray(record.log.Cast<object>().ToArray()),
            ["banquetDone"] = record.banquetYear == Date.getCurrentYear(), ["restraintDone"] = record.restraintYear == Date.getCurrentYear(),
            ["cost"] = new JObject { ["banquet"] = PalaceCost(realm, "banquet"), ["doctor"] = PalaceCost(realm, "doctor"), ["elixir"] = PalaceCost(realm, "elixir") },
            ["money"] = realm.GetMoney(), ["beget"] = RoyalHouseSystem.CanBeget(ruler.Identity)
        };
        if (RealisticAgeSystem.Enabled)
        {
            int lifespan = RealisticAgeSystem.RoyalLifespan(ruler);
            float ratio = lifespan > 0 ? ruler.Age / (float)lifespan : 0f;
            json["years"] = LM.Get(ratio < 0.6f ? "terminal_palace_y_prime" : ratio < 0.85f ? "terminal_palace_y_late" : "terminal_palace_y_end");
        }
        List<PersonView> ministers = Ministers(seat, ruler);
        Dictionary<long, string> titles = OfficeTitles(ministers, realm);
        json["ministers"] = new JArray(ministers.Select(minister =>
        {
            long kin = minister.Identity.id;
            int[] talents = PrinceBook.Talents(kin, minister);
            FixedFaction side = empire != null ? CourtActions.MinisterFaction(empire, minister) : null;
            return new JObject
            {
                ["kin"] = kin.ToString(), ["name"] = minister.Name, ["age"] = minister.Age, ["look"] = Look(minister, realm),
                ["office"] = TerminalIntel.Strip(titles.TryGetValue(kin, out string title) ? title : ""), ["faction"] = side == null ? "" : TerminalIntel.Strip(side.Name ?? ""),
                ["rapport"] = Rapport(record, kin), ["favorite"] = kin == record.favorite, ["stats"] = new JArray(talents.Cast<object>().ToArray())
            };
        }));
        long heir = realm.GetHeirPerson().Identity?.id ?? -1L;
        json["sons"] = new JArray(Brothers(ruler).OrderByDescending(son => son.Age).Take(8).Select(son =>
        {
            PrinceRecord prince = PrinceBook.Of(son);
            return new JObject
            {
                ["kin"] = son.Identity.id.ToString(), ["name"] = son.Name, ["age"] = son.Age, ["look"] = Look(son, realm),
                ["heir"] = son.Identity.id == heir,
                ["stats"] = prince == null ? new JArray() : new JArray(prince.wen, prince.wu, prince.mou, prince.de)
            };
        }));
        // 没有皇子：列可以册立的宗室诸王
        if (!Brothers(ruler).Any())
            json["kinsmen"] = new JArray(EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.DesignationPool(realm).Where(person => person.Identity != null).Take(8)
                .Select(person => new JObject { ["kin"] = person.Identity.id.ToString(), ["name"] = person.Name, ["age"] = person.Age, ["look"] = Look(person, realm), ["heir"] = person.Identity.id == heir }));
        json["consorts"] = new JArray(Consorts(ruler).Select((consort, i) => new JObject
        {
            ["kin"] = consort.Identity.id.ToString(), ["name"] = consort.Name, ["age"] = consort.Age, ["look"] = Look(consort, realm),
            ["wife"] = i == 0 && ruler.Identity.hasLover() && ruler.Identity.lover.identity == consort.Identity.id,
            ["love"] = record.love.TryGetValue(consort.Identity.id, out int love) ? love : 40
        }));
        return json;
    }

    // 诸臣的官职名：官职表扫一遍，只看本国与本国各城的官
    private static Dictionary<long, string> OfficeTitles(List<PersonView> people, Kingdom realm)
    {
        var wanted = new HashSet<long>(people.Select(person => person.Identity.id));
        var titles = new Dictionary<long, string>();
        foreach (OfficeObject office in OfficeManager.Offices.Values)
        {
            if (office == null || office.actor_id <= 0) continue;
            object meta = office.meta_object;
            if (!ReferenceEquals(meta, realm) && !(meta is City city && city.kingdom == realm)) continue;
            long kin = CourtSystem.HolderOf(office).Identity?.id ?? -1L;
            if (!wanted.Contains(kin) || titles.ContainsKey(kin)) continue;
            string name = office.GetName(realm);
            if (!string.IsNullOrEmpty(name)) titles[kin] = name;
        }
        return titles;
    }
}
