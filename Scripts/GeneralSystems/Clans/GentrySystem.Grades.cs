using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世家与豪族(用户 2026-12-12 转群友"世家太多质量太低""传承百年以上方可为世家""世家就是跨州连省的大族"，定"按这套和前面四条一起做")。
// 查 12-10 的存档：1052 家世家占在世宗族三成六，其中 682 家官爵分为 0 也掉不下去，669 家与别的世家同出一源。
//   · 豪族(gentry_local)：门第 30 以上、跌破 22 除名。只在地方上有势力——荫户、部曲、坞堡、兼并、作坊商号照有，不算朝堂上的世家；
//   · 世家(gentry)：同源各支合算一家，只有势力最大的一支挂世家之名(别的支仍是豪族)。满百年、族人在两城以上、族中有人有官职、
//     门第 40 以上才列入；门第跌破 32，或同源各支四代(120 年)无人出仕，降回豪族；
//   · 剧本开局立的世家(SeedScenario)本是旧族，不等百年；
//   · 衰落：无人出仕满一代以后，先世官爵、族大两项逐年打折，四代减完(见 Fade)；
//   · 分家：门第、族众、积蓄按人数分给支脉(见 DivideHouse)，不再凭空多出一份。
public static partial class GentrySystem
{
    // 在地方上有势力的大族：世家与豪族
    public static bool IsLanded(SpecificClan clan) => clan != null && (clan.gentry || clan.gentry_local);

    private const int HouseRevision = 1;

    // 各族这一轮评门第时顺手记下的：各城在世族人数、有没有人有官职
    private sealed class HouseFacts
    {
        public readonly Dictionary<long, int> cities = new();
        public bool office;
        // 族中有人统领一军
        public bool arms;
        // 族中最高的爵级(见 GentrySystem.Nobility)
        public int title;
    }

    private static readonly Dictionary<long, HouseFacts> Facts = new();

    // 姓的始祖宗族 → 这一姓挂世家之名的那一支；当代宗子 → 他那一家。一月一更，读档、换世界时重建
    private static readonly Dictionary<long, long> Mains = new();
    private static readonly Dictionary<long, long> Heads = new();
    private static object _houseList;
    private static double _housesAt = -1d;

    // 各城上回记部曲驻守的时间(只管记不记史书、上不上提示，兵照聚)
    private static readonly Dictionary<long, double> MusterNoted = new();
    private const int MusterNoteYears = 10, MusterNoteMen = 20;

    // 一座边城常年告急，年年聚兵年年记就刷屏了：二十人以上才记，同城十年一记
    private static bool NoteMuster(City city, int men)
    {
        double now = World.world.getCurWorldTime();
        if (men < MusterNoteMen || MusterNoted.TryGetValue(city.data.id, out double last) && now >= last &&
            Date.getYearsSince(last) < MusterNoteYears) return false;
        MusterNoted[city.data.id] = now;
        return true;
    }

    private static void ResetHouses()
    {
        _houseList = null;
        MusterNoted.Clear();
        Mains.Clear();
        Heads.Clear();
    }

    private static void IndexHouses(bool force = false)
    {
        double now = World.world?.getCurWorldTime() ?? -1d;
        if (!force && ReferenceEquals(_houseList, SpecificClanManager._specificClans) && now >= _housesAt && Date.getMonthsSince(_housesAt) < 1) return;
        _houseList = SpecificClanManager._specificClans;
        _housesAt = now;
        Mains.Clear();
        Heads.Clear();
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
        {
            if (clan == null) continue;
            if (clan.gentry) Mains[clan.SurnameRoot()?.id ?? clan.id] = clan.id;
            if (HeadOf(clan) is { } head) Heads[head.identity] = clan.id;
        }
    }

    // 这一族所属的世家(同源各支合算一家，返回挂名的那一支)；不属世家返回空
    public static SpecificClan GreatHouse(SpecificClan clan)
    {
        if (clan == null || clan.gentry) return clan;
        IndexHouses();
        return Mains.TryGetValue(clan.SurnameRoot()?.id ?? clan.id, out long id) && SpecificClanManager.Get(id) is { gentry: true } main ? main : null;
    }

    public static bool OfHouse(SpecificClan clan) => GreatHouse(clan) != null;

    private static void Observe(SpecificClan clan, List<PersonalClanIdentity> living) => Facts[clan.id] = Gather(living);

    private static HouseFacts Gather(List<PersonalClanIdentity> living)
    {
        var facts = new HouseFacts();
        foreach (PersonalClanIdentity person in living)
        {
            PersonView view = PersonView.Of(person);
            long city = view.City?.data?.id ?? -1L;
            if (city > 0) facts.cities[city] = facts.cities.TryGetValue(city, out int count) ? count + 1 : 1;
            facts.title = Mathf.Max(facts.title, TitleOf(view));
            facts.arms |= CorpsSystem.IsGeneral(view);
            if (!facts.office) facts.office = !string.IsNullOrEmpty(person.officeName) || Serving(person) || view.IsKing;
        }
        return facts;
    }

    // 离世家还差什么(宗族窗口总览)：同源各支合算的立族年数、族人过两口的城数、有没有人做官
    public static (float years, int cities, bool office) HouseProgress(SpecificClan clan)
    {
        SpecificClan root = clan.SurnameRoot() ?? clan;
        var cities = new Dictionary<long, int>();
        bool office = false;
        float years = YearsOf(root);
        foreach (SpecificClan branch in SpecificClanManager._specificClans.Where(other => other != null && (other.SurnameRoot() ?? other) == root).ToList())
        {
            HouseFacts facts = Gather(branch.LivingPeople);
            office |= facts.office;
            if (IsLanded(branch)) years = Mathf.Max(years, YearsOf(branch));
            foreach (KeyValuePair<long, int> city in facts.cities)
                cities[city.Key] = cities.TryGetValue(city.Key, out int count) ? count + city.Value : city.Value;
        }
        return (years, cities.Count(city => city.Value >= 2), office);
    }

    // 无人出仕多少年(没记过 = 有人出仕)
    public static float IdleYears(SpecificClan clan)
    {
        double now = World.world.getCurWorldTime();
        return clan == null || clan.gentry_idle_since < 0d || now < clan.gentry_idle_since ? 0f : Date.getYearsSince(clan.gentry_idle_since);
    }

    // 列为世家多少年(旧档没记的按立族年数)
    private static float GreatYears(SpecificClan clan)
    {
        double now = World.world.getCurWorldTime();
        return clan != null && clan.gentry_since >= 0d && now >= clan.gentry_since ? Date.getYearsSince(clan.gentry_since) : YearsOf(clan);
    }

    private static float YearsOf(SpecificClan clan)
    {
        double now = World.world.getCurWorldTime();
        return clan == null || clan.established_timestamp < 0d || now < clan.established_timestamp
            ? 0f : Date.getYearsSince(clan.established_timestamp);
    }

    // 一轮门第评完：同源各支合起来定哪一支是世家
    private static void RankHouses()
    {
        double now = World.world.getCurWorldTime();
        var houses = new Dictionary<long, List<SpecificClan>>();
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
        {
            // 没有实际族人的不参评；无家可归的(没有田、祖籍城也没了)照旧按各族的记录
            if (clan == null || !clan.gentry_assessed || !Facts.ContainsKey(clan.id)) continue;
            long root = clan.SurnameRoot()?.id ?? clan.id;
            if (!houses.TryGetValue(root, out var list)) houses[root] = list = new List<SpecificClan>();
            list.Add(clan);
        }
        foreach (KeyValuePair<long, List<SpecificClan>> house in houses)
        {
            List<SpecificClan> landed = house.Value.Where(IsLanded).ToList();
            // 西方贵族各支按各自的爵位算(见 GentrySystem.Nobility)，不参加同源合算
            List<SpecificClan> nobles = landed.Where(IsNobility).ToList();
            RankNobles(nobles);
            landed.RemoveAll(nobles.Contains);
            if (landed.Count == 0) continue;
            bool office = false;
            var cities = new Dictionary<long, int>();
            foreach (SpecificClan clan in house.Value)
            {
                HouseFacts facts = Facts[clan.id];
                office |= facts.office;
                foreach (KeyValuePair<long, int> city in facts.cities)
                    cities[city.Key] = cities.TryGetValue(city.Key, out int count) ? count + city.Value : city.Value;
            }
            foreach (SpecificClan clan in landed)
                clan.gentry_idle_since = office ? -1d : clan.gentry_idle_since < 0d || now < clan.gentry_idle_since ? now : clan.gentry_idle_since;
            float years = Mathf.Max(landed.Max(YearsOf), YearsOf(SpecificClanManager.Get(house.Key)));
            // 势力最大的一支；眼下挂着世家之名的占先(旁支要强出一半才易宗)
            SpecificClan main = landed.OrderByDescending(clan => Influence(clan) * (clan.gentry ? 1.5f : 1f)).ThenBy(clan => clan.id).First();
            SpecificClan former = landed.FirstOrDefault(clan => clan.gentry && clan != main);
            bool old = landed.Any(clan => clan.gentry && clan.gentry_revision < HouseRevision);
            bool established = landed.Any(clan => clan.gentry);
            // 旧档的世家按新的条件重新过一遍(开局不满百年的旧档只要求与天地同寿)
            bool great = established && !old ? GentryHouseRules.CanStay(main.gentry_pedigree, IdleYears(main))
                : GentryHouseRules.CanEnter(main.gentry_pedigree, years, cities.Count(city => city.Value >= 2), office,
                    old ? Mathf.Min(GentryHouseRules.HouseYears, Date.getYearsSince(0d)) : GentryHouseRules.HouseYears);
            foreach (SpecificClan clan in landed)
            {
                if (clan == main && great)
                {
                    if (!clan.gentry) Promote(clan, former, quiet: old || established);
                }
                else if (clan.gentry) Demote(clan, quiet: old || great);
                clan.gentry_revision = HouseRevision;
            }
            foreach (SpecificClan branch in house.Value.Where(clan => clan != main && !nobles.Contains(clan))) MoveHouse(branch, main);
        }
    }

    private static void Promote(SpecificClan clan, SpecificClan former, bool quiet)
    {
        clan.gentry = true;
        clan.gentry_local = false;
        clan.gentry_since = former?.gentry_since ?? World.world.getCurWorldTime();
        clan.gentry_noted_grade = Grade(clan.gentry_pedigree);
        if (quiet) return;
        string text = string.Format(Term("gentry_rise_history", clan), JunWang(clan), GradeName(clan));
        Record(Seat(clan), text);
        NoteClan(clan, "clan_history_gentry_rise", text);
    }

    private static void Demote(SpecificClan clan, bool quiet)
    {
        clan.gentry = false;
        clan.gentry_local = true;
        if (quiet) return;
        Implicate(clan);
        string text = IsNobility(clan) ? string.Format(LM.Get(clan.noble_title == NobilityRules.Knight ? "noble_sunk_knight_history" : "noble_sunk_history"), JunWang(clan)) : IdleYears(clan) >= GentryHouseRules.IdleGrace
            ? string.Format(Term("gentry_to_local_history", clan), JunWang(clan))
            : string.Format(LM.Get("gentry_to_local_weak"), JunWang(clan), Term("gentry_word_local", clan));
        Record(Seat(clan), text);
        NoteClan(clan, "clan_history_gentry_decline", text);
    }

    // 分家(见 ClanBranchSystem.Split)：门第、族众、积蓄按人数分给支脉；支脉不再另评一份门第
    public static void DivideHouse(SpecificClan parent, SpecificClan branch, int leaving, int before)
    {
        if (parent == null || branch == null || !parent.gentry_assessed || Ruling.Contains(parent)) return;
        float share = GentryHouseRules.SplitShare(leaving, before);
        if (share <= 0f) return;
        branch.gentry_assessed = true;
        branch.gentry_revision = HouseRevision;
        branch.gentry_idle_since = parent.gentry_idle_since;
        branch.gentry_seat_city_id = branch.ancestral_city_id > 0 ? branch.ancestral_city_id : parent.gentry_seat_city_id;
        branch.gentry_pedigree = parent.gentry_pedigree * share;
        branch.gentry_kin = parent.gentry_kin * share;
        branch.gentry_purse = parent.gentry_purse * share;
        parent.gentry_pedigree -= branch.gentry_pedigree;
        parent.gentry_kin -= branch.gentry_kin;
        parent.gentry_purse -= branch.gentry_purse;
    }

    // 本宗凋尽、支脉承嗣：商号、承办的官办厂、积蓄、世爵一并归承嗣的一支
    private static void HandEstate(SpecificClan clan, SpecificClan heir)
    {
        heir.gentry_purse += Mathf.Max(0f, clan.gentry_purse);
        clan.gentry_purse = 0f;
        foreach (CompanyData company in CompanySystem.All)
        {
            if (company.clan_id == clan.id) company.clan_id = heir.id;
            if (company.contractor_clan_id == clan.id) company.contractor_clan_id = heir.id;
        }
        MoveHouse(clan, heir);
    }

    // 郡望带上是世家还是豪族："某城世家某氏"
    public static string Standing(SpecificClan clan) =>
        Term(clan != null && clan.gentry ? "gentry_word_house" : "gentry_word_local", clan);

    // 郡望在本帝国的豪族家数(界面用)
    public static int LocalCount(Empire empire) => empire?.data == null ? 0
        : SpecificClanManager._specificClans.Count(clan => clan != null && clan.gentry_local && clan.Count > 0 && EmpireOf(Seat(clan)) == empire);
}
