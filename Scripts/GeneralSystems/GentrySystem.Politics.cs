using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 大家族在朝(用户 2026-11-29 "世家能不能再完善下，感觉对朝堂影响不大就算有，ui上也没体现出来"，问答四项全要、三处界面都要)：
//   · 中枢席位：帝国中枢各官(三公九卿、三省六部、内阁……)有几席出自大家族，按郡望归到各家(一月一算，见 Picture)；
//   · 上天平：奏议批红多一枚「世家」砝码——议题对大家族的利害(均田、开科取士、抑豪强、修氏族志反对，确认特权、世袭、减税赞成，
//     照 CourtDoctrine 门阀世族那张利害表) × 在朝大家族的分量(中枢席位占比越高越重)；
//   · 门阀专权：中枢三成以上出自大家族时门阀势盛，六成以上门阀专权——议程官出身大家族的会压下伤及大家族的奏议，批红再加一枚
//     「门阀把持」砝码(把持度越高越往大家族的利害偏)，皇权旁落(法统每年 -1)；
//   · 结党：每家大家族依附族中在朝之人最多的那个派系，派系每年的资本、圣眷随背后大家族的门第涨(至多 +4、+2)；
//     大家族被抄、抑豪强、门第大跌、衰落时牵连所依附的派系(圣眷 -3、资本 -5)；
//   · 拥立：议立新君廷议时大家族也拥立一人(外家、妻族是大家族的优先，幼主便于把持)，分量按中枢席位占比；
//     拥立的人选得立，在朝的几家有拥立之功(门第 +4、朝廷关系 +10)，没立成朝廷关系 -5；
//   · 神力：宗族窗口「拉拢」(族中一人补中枢空缺的官、朝廷关系 +3)、「打压」(贬斥族中在中枢的一人、门第 -3、牵连派系)。
public static partial class GentrySystem
{
    private const float ImplicateFavor = -3f, ImplicateCapital = -5f, EnthroneJolt = 4f;

    public sealed class CourtPicture
    {
        public int seats, gentrySeats;
        // 本族在中枢的人与官(按人：纯净地图下的数据官员没有实体)
        public readonly Dictionary<long, List<(PersonView person, string office)>> byClan = new();
        public float Share => seats <= 0 ? 0f : gentrySeats / (float)seats;
    }

    private static readonly Dictionary<long, (double at, CourtPicture picture)> Pictures = new();

    // 中枢席位里的大家族(一月一算)
    public static CourtPicture Picture(Empire empire)
    {
        var picture = new CourtPicture();
        if (empire?.data == null) return picture;
        double now = World.world.getCurWorldTime();
        if (Pictures.TryGetValue(empire.data.id, out var cached) && now >= cached.at && Date.getMonthsSince(cached.at) < 1) return cached.picture;
        try
        {
            foreach (OfficeObject office in CourtSystem.CoreOfficeObjects(empire).Concat(CourtSystem.DivisionOfficeObjects(empire)).Distinct())
            {
                // 任上的人按人认(纯净地图下的数据官员没有实体，宗族看族谱)
                PersonView holder = office?.GetHolder() ?? default;
                if (!holder.Alive) continue;
                picture.seats++;
                SpecificClan clan = holder.Identity?._specificClan;
                if (clan == null || !clan.gentry) continue;
                picture.gentrySeats++;
                if (!picture.byClan.TryGetValue(clan.id, out var list)) picture.byClan[clan.id] = list = new List<(PersonView, string)>();
                list.Add((holder, office.GetName()));
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][世家] 中枢席位统计失败: {exception.Message}");
        }
        if (Pictures.Count > 256) Pictures.Clear();
        Pictures[empire.data.id] = (now, picture);
        return picture;
    }

    // 门阀把持度 0~1：中枢三成出自大家族起算，七成满
    public static float Grip(Empire empire) => GentryRules.Grip(Picture(empire).Share);

    // 门阀的势头：0 皇权尚固、1 门阀势盛、2 门阀专权
    public static int GripLevel(Empire empire) => GentryRules.GripLevel(Picture(empire).Share);

    // 在朝的大家族(中枢有人的)，门第从高到低
    public static List<SpecificClan> InCourt(Empire empire) =>
        Picture(empire).byClan.Keys.Select(SpecificClanManager.Get).Where(clan => clan != null).OrderByDescending(clan => clan.gentry_pedigree).ToList();

    #region 天平

    // 批红的「世家」砝码(见 CourtSystem.ApprovalFactors)：利害 × 在朝分量；arg 是领头的两家与家数
    public static float CourtLean(Empire empire, TemporaryFactionType issue, out string arg)
    {
        arg = "";
        int interest = CourtDoctrine.GreatClansInterest(issue);
        CourtPicture picture = Picture(empire);
        if (interest == 0 || picture.gentrySeats == 0) return 0f;
        arg = Leaders(empire) + "|" + picture.byClan.Count;
        return GentryRules.Lean(interest, picture.Share);
    }

    // 批红的「门阀把持」砝码：把持度越高越往大家族的利害偏
    public static float GripPullOn(Empire empire, TemporaryFactionType issue, out string arg)
    {
        arg = "";
        float grip = Grip(empire);
        int interest = CourtDoctrine.GreatClansInterest(issue);
        if (grip <= 0f || interest == 0) return 0f;
        arg = Mathf.RoundToInt(Picture(empire).Share * 100f).ToString();
        return GentryRules.GripPull(grip, interest);
    }

    private static string Leaders(Empire empire) => string.Join("、", InCourt(empire).Take(2).Select(JunWang));

    // 票拟：议程官出身大家族、议题伤及大家族(利害 -5 以下)时，按把持度压下的机会(见 CourtSystem.Draft)
    public static float DraftBlockChance(Empire empire, Actor setter, TemporaryFactionType issue)
    {
        if (setter == null) return 0f;
        return GentryRules.DraftBlock(Grip(empire), CourtDoctrine.GreatClansInterest(issue), IsGentry(setter));
    }

    #endregion

    #region 结党

    // 一家大家族依附的派系：族中在朝之人最多的那个
    public static FixedFaction Faction(SpecificClan clan)
    {
        if (clan == null) return null;
        return clan.LivingPeople.Select(person => person.is_virtual ? null : person._actor)
            .Where(actor => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.GetFaction() != null)
            .GroupBy(actor => actor.GetFaction()).OrderByDescending(group => group.Count()).Select(group => group.Key).FirstOrDefault();
    }

    private static readonly Dictionary<long, (int year, Dictionary<string, List<long>> map)> Backers = new();

    // 派系背后的大家族(一年一算)
    public static List<SpecificClan> BackersOf(Empire empire, FixedFaction faction)
    {
        if (empire?.data == null || faction == null) return new List<SpecificClan>();
        int year = Date.getCurrentYear();
        if (!Backers.TryGetValue(empire.data.id, out var cached) || cached.year != year)
        {
            var map = new Dictionary<string, List<long>>();
            foreach (SpecificClan clan in Of(empire))
                if (Faction(clan) is { } backed)
                {
                    if (!map.TryGetValue(backed.GetID(), out var list)) map[backed.GetID()] = list = new List<long>();
                    list.Add(clan.id);
                }
            cached = (year, map);
            if (Backers.Count > 256) Backers.Clear();
            Backers[empire.data.id] = cached;
        }
        return cached.map.TryGetValue(faction.GetID(), out var ids)
            ? ids.Select(SpecificClanManager.Get).Where(clan => clan != null && clan.gentry).ToList()
            : new List<SpecificClan>();
    }

    // 派系每年的资本、圣眷加成(见 CourtSystem.Income)：背后大家族门第每 50 分资本 +1(至多 4)、圣眷 +0.5(至多 2)
    public static (float capital, float favor) Backing(Empire empire, FixedFaction faction)
    {
        float pedigree = BackersOf(empire, faction).Sum(clan => clan.gentry_pedigree);
        return (GentryRules.BackingCapital(pedigree), GentryRules.BackingFavor(pedigree));
    }

    // 大家族失势牵连所依附的派系
    private static void Implicate(SpecificClan clan)
    {
        Empire empire = RealmOf(Seat(clan));
        FixedFaction faction = empire == null ? null : Faction(clan);
        if (faction == null) return;
        CourtSystem.AdjustFaction(empire, faction, "favor", ImplicateFavor);
        CourtSystem.AdjustFaction(empire, faction, "capital", ImplicateCapital);
    }

    #endregion

    #region 拥立

    // 议立新君的廷议(见 SuccessionCouncilSystem.Debate)：大家族也拥立一人，分量按中枢席位占比
    public static void BackSuccession(Empire empire, CourtSuccession council, List<string> items)
    {
        CourtPicture picture = Picture(empire);
        if (council?.candidates == null || council.candidates.Count == 0 || picture.Share < 0.1f) return;
        int best = -1;
        float bestScore = float.MinValue;
        for (int i = 0; i < council.candidates.Count; i++)
        {
            CourtSuccessionCandidate candidate = council.candidates[i];
            float score = UnityEngine.Random.Range(0f, 5f);
            PersonalClanIdentity person = candidate.identity > 0 ? SpecificClanManager.getPerson(candidate.identity) : null;
            // 外家、妻族是大家族的优先(门第越高越亲)
            SpecificClan mother = person != null && person.mother > 0 ? SpecificClanManager.getPerson(person.mother)?._specificClan : null;
            SpecificClan wife = person != null && person.lover.identity > 0 ? SpecificClanManager.getPerson(person.lover.identity)?._specificClan : null;
            if (mother?.gentry == true) score += mother.gentry_pedigree * 0.5f;
            if (wife?.gentry == true) score += wife.gentry_pedigree * 0.4f;
            // 幼主便于把持
            if (candidate.age < 18) score += 10f;
            if (score <= bestScore) continue;
            bestScore = score;
            best = i;
        }
        if (best < 0) return;
        float total = council.weights.Values.Sum();
        council.backing[GentryBackerKey] = best;
        council.weights[GentryBackerKey] = Mathf.Max(0.01f, total) * picture.Share * 0.6f;
        items?.Add(string.Format(CourtCustoms.Text("court_succession_debate_item", empire), Term("empire_gentry", empire), council.candidates[best].name));
    }

    public const string GentryBackerKey = "gentry";

    // 定策之后：大家族拥立的人选立了，在朝的几家有拥立之功；没立成朝廷关系转差
    public static void OnEnthroned(Empire empire, CourtSuccession council)
    {
        if (council == null || !council.backing.TryGetValue(GentryBackerKey, out int backed)) return;
        if (backed != council.chosen)
        {
            ShiftFavor(empire, -5f);
            return;
        }
        ShiftFavor(empire, 10f);
        foreach (SpecificClan clan in InCourt(empire).Take(3))
            Jolt(clan, "gentry_cause_enthroned", EnthroneJolt, council.candidates[backed].name);
    }

    #endregion

    #region 门阀的势头(每年)

    private static readonly Dictionary<long, int> NotedLevel = new();

    // 每年(YearlyCourt)：门阀专权的皇权旁落；势头换了档记一笔
    private static void YearlyGrip(Empire empire)
    {
        int level = GripLevel(empire);
        if (level >= 2) empire.AddMandate(-1);
        if (NotedLevel.TryGetValue(empire.data.id, out int noted) && noted != level)
            empire.RecordHistory(directContent: string.Format(LM.Get("gentry_grip_history_" + level), empire.GetEmpireFullName(),
                Mathf.RoundToInt(Picture(empire).Share * 100f), Leaders(empire)));
        NotedLevel[empire.data.id] = level;
    }

    #endregion

    #region 神力：拉拢、打压

    // 拉拢：族中一位成年在世的人补中枢空着的官(同捐纳补官，见 CompanySystem.GrantOffice)，朝廷关系 +3
    public static string Court(SpecificClan clan)
    {
        Empire empire = RealmOf(Seat(clan));
        if (clan == null || !clan.gentry || empire?.data == null) return "gentry_act_not_gentry";
        List<(int slot, OfficeObject office)> vacant = PrivyPurse.VacantOffices(empire);
        if (vacant.Count == 0) return "gentry_act_no_vacancy";
        // 纯净地图下没有实体的族人也能补(纯数据官员，见 OfficeObject.SetPerson)；有小人的模式只挑地图上的人
        foreach (PersonView person in clan.LivingPeople.Select(member => PersonView.Of(member))
                     .Where(person => (person.Body != null || PureMapMode.Enabled && person.Virtual) && person.Adult && !person.InOffice))
            foreach ((int _, OfficeObject office) in vacant)
            {
                if (office == null || !office.Accepts(person)) continue;
                office.SetPerson(person);
                if (office.GetHolder().Id != person.Id) continue;
                ShiftFavor(empire, 3f);
                Pictures.Remove(empire.data.id);
                NoteClan(clan, "clan_history_gentry_cause", string.Format(LM.Get("gentry_courted_history"), JunWang(clan), person.Name, office.GetName()));
                return null;
            }
        return "gentry_act_no_candidate";
    }

    // 打压：贬斥族中在中枢的一人，门第 -3、朝廷关系 -3、牵连所依附的派系
    public static string Suppress(SpecificClan clan)
    {
        Empire empire = RealmOf(Seat(clan));
        if (clan == null || !clan.gentry || empire?.data == null) return "gentry_act_not_gentry";
        foreach (OfficeObject office in CourtSystem.CoreOfficeObjects(empire).Concat(CourtSystem.DivisionOfficeObjects(empire)))
        {
            // 任上的人按人认(纯净地图下的数据官员没有实体)
            PersonView holder = office?.GetHolder() ?? default;
            if (!holder.Alive || holder.Identity?._specificClan != clan) continue;
            string name = holder.Name, title = office.GetName();
            if (holder.Body != null) office.RemoveActor();
            else office.ReleaseVirtualHolder();
            ShiftFavor(empire, -3f);
            Pictures.Remove(empire.data.id);
            Implicate(clan);
            Jolt(clan, "gentry_cause_suppressed", -3f, name, title);
            return null;
        }
        return "gentry_act_none_in_court";
    }

    #endregion
}
