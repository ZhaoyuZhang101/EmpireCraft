using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 谱牒(用户 2026-12-22 "未来可能还会有人把姓氏改回来或者有人假托""不要忘干净，参考历史上的族谱"，问答选了
// "缘由没了就复姓""三种假托都做")。照宋以后私家修谱的做法：
//   · 本姓：凡改姓(清算后避祸、易俗改制、宗族窗口手改)都在谱上记一笔本姓与缘由(SpecificClan.surname_changes)，族谱不忘；
//     人物档案的姓氏一行带上本姓；
//   · 复姓：逼他改姓的那一朝亡了、换了姓，每年按机会复本姓、认祖归宗；修谱那一年机会加倍；族人做了一国之君、
//     前朝真宗室起事复国(见 PretenderSystem)当场复姓；手改的只记不复。避祸改了姓还没复的支脉，再有清算不在名单上；
//   · 赐姓：受赐国姓的也记本姓(见 SurnameGrantSystem)，那一朝亡了偶有复本姓的；
//   · 修谱：世家、豪族三十年一修(按宗族错开)。修谱时查出攀附本族的冒认者；
//   · 假托：开国之君自称同姓前朝、同姓先师之后(托着加正统，被揭穿了减)，起事冒称前朝之后(见 PretenderSystem，
//     前朝谱牒可考的更容易揭穿)，豪族修谱攀附同姓名门(门第加一截，名门修谱时可能被斥)。
// 数在 GenealogyRules.json 的 register 一节。年结跟着世家年结(GentrySystem.FinishPass)，按宗族分帧，只在主线程
public static class LineageBook
{
    private static GenealogyRules.Register Rules => GenealogyRules.Config.register;

    private const string Tag = "[EmpireCraft][谱牒]";
    public const string Flee = "flee", Reform = "reform", Manual = "manual", Grant = "grant";
    public const string KindDynasty = "dynasty", KindSage = "sage", KindHouse = "house";

    private static double Now => World.world.getCurWorldTime();

    private static int YearsSince(double at) => at < 0d || Now < at ? -1 : Date.getYearsSince(at);

    #region 本姓

    // 宗族改姓之前记下本姓(clan.name、clan.shi 还是旧的)。realm：逼他改姓的那一朝(避祸、易俗)，手改的不给
    public static void NoteSurnameChange(SpecificClan clan, string to, string reason, CompanyRealm realm = null)
    {
        if (clan == null || string.IsNullOrWhiteSpace(to) || string.Equals(to, clan.name, StringComparison.Ordinal)) return;
        clan.surname_changes ??= new List<SurnameChange>();
        clan.surname_changes.Add(new SurnameChange
        {
            from = clan.name ?? "", from_shi = clan.shi ?? "", to = to, reason = reason ?? "", realm_key = realm?.Key ?? -1L,
            ruling_clan = RulingRoot(realm), at = Now, realm_name = EmpireCoreManager.NormalizeCoreName(realm?.ShortName ?? "")
        });
    }

    private static SurnameChange Last(SpecificClan clan) => clan?.surname_changes is { Count: > 0 } list ? list[list.Count - 1] : null;

    // 本支或上面哪一支改了姓还没复(改姓以后分出去的小支姓跟着，谱上那一笔记在改姓的那一支)
    private static (SpecificClan owner, SurnameChange change) Active(SpecificClan clan)
    {
        var visited = new HashSet<long>();
        for (SpecificClan current = clan; current != null && visited.Add(current.id);
             current = current.parent_clan_id >= 0 ? SpecificClanManager.Get(current.parent_clan_id) : null)
        {
            if (current.name != clan.name) break;
            if (Last(current) is { } change) return (current, change);
        }
        return (null, null);
    }

    private static bool Under(SpecificClan clan, SpecificClan owner)
    {
        var visited = new HashSet<long>();
        for (SpecificClan current = clan; current != null && visited.Add(current.id);
             current = current.parent_clan_id >= 0 ? SpecificClanManager.Get(current.parent_clan_id) : null)
            if (current == owner) return true;
        return false;
    }

    // 避祸改了姓、还没复本姓的支脉(清算名单不算它，见 FallenDynastySystem.Living)
    public static bool Hidden(SpecificClan clan) => Active(clan).change?.reason == Flee;

    // 改过姓还没复(哪一种缘由都算)
    public static bool Renamed(SpecificClan clan) => Active(clan).change != null;

    // 受赐国姓、还用着的那一笔；没有为空
    public static SurnameChange GrantOf(SpecificClan clan) => Active(clan).change is { reason: Grant } change ? change : null;

    // 受赐国姓的，赐姓那一朝亡了不出 grant_name_years 年：那一朝的国号。没有为空
    public static string GrantedDynasty(SpecificClan clan)
    {
        if (GrantOf(clan) is not { } change || string.IsNullOrWhiteSpace(change.realm_name) || !CauseGone(change)) return null;
        double fall = SpecificClanManager.Get(change.ruling_clan)?.empire_fall_timestamp ?? -1d;
        return YearsSince(fall) > Rules.grant_name_years ? null : change.realm_name;
    }

    // 这一家的国姓是不是 dynasty 那一族赐的
    public static bool GrantedBy(SpecificClan clan, SpecificClan dynasty) =>
        dynasty != null && GrantOf(clan) is { ruling_clan: >= 0 } change &&
        SpecificClanManager.SameLineage(SpecificClanManager.Get(change.ruling_clan), dynasty);

    // 人物档案的姓氏一行：改过姓还没复的带上本姓；姓氏一行已经写出始祖之姓("王氏(出自朱姓)")的不重复
    public static string WithOrigin(SpecificClan clan, string line)
    {
        SurnameChange change = Active(clan).change;
        if (change == null || string.IsNullOrWhiteSpace(change.from) || change.from == clan.name || clan.GetRootClan()?.name == change.from)
            return line;
        return string.Format(LM.Get("clan_surname_with_origin"), line, change.from);
    }

    // 那一朝的皇族(王室)始祖宗族
    private static long RulingRoot(CompanyRealm realm) =>
        realm?.Core == null ? -1L : realm.Core.RulerPerson().Identity?._specificClan?.GetRootClan()?.id ?? -1L;

    private static CompanyRealm RealmByKey(long key)
    {
        if (key < 0) return null;
        if (key % 2 == 0) return CompanyRealm.Of(ModClass.EMPIRE_MANAGER?.get(key / 2));
        Kingdom kingdom = World.world.kingdoms?.get((key - 1) / 2);
        CompanyRealm realm = CompanyRealm.Of(kingdom);
        return realm != null && !realm.IsEmpire ? realm : null;
    }

    // 改姓的缘由没了：逼他改姓的那一朝亡了，或换了别姓坐江山
    private static bool CauseGone(SurnameChange change)
    {
        if (change.realm_key < 0) return change.reason != Manual;
        CompanyRealm realm = RealmByKey(change.realm_key);
        if (realm == null || !realm.IsAlive) return true;
        if (change.ruling_clan < 0) return false;
        long now = RulingRoot(realm);
        return now >= 0 && now != change.ruling_clan &&
               !SpecificClanManager.SameLineage(SpecificClanManager.Get(now), SpecificClanManager.Get(change.ruling_clan));
    }

    // 复本姓：改姓的那一支和改姓以后从它分出去、还用着新姓的小支，族人的姓一起改回(照 SurnameInheritanceSystem.RenameClan)，
    // 改姓那一支的氏改回原样，谱上退掉这一条
    public static bool Restore(SpecificClan clan, string why)
    {
        SurnameChange last = Last(clan);
        if (last == null || string.IsNullOrWhiteSpace(last.from)) return false;
        string now = clan.name ?? "";
        foreach (SpecificClan branch in SpecificClanManager.LineageClans(clan).Where(branch => branch != clan && branch.name == now && Under(branch, clan)).ToList())
            SurnameInheritanceSystem.RenameClan(branch, last.from);
        SurnameInheritanceSystem.RenameClan(clan, last.from);
        clan.shi = last.from_shi ?? "";
        clan.surname_changes.RemoveAt(clan.surname_changes.Count - 1);
        SpecificClanManager.SyncAllVanillaClanNames();
        GentrySystem.NoteLineage(clan, "clan_history_lineage_restored", string.Format(LM.Get(why), now, clan.name));
        LogService.LogInfo($"{Tag} {now}复本姓{clan.name}");
        return true;
    }

    // 前朝真宗室出面起事(见 PretenderSystem)：避祸改了姓的当场复姓号召
    public static void Reclaim(SpecificClan clan)
    {
        (SpecificClan owner, SurnameChange change) = Active(clan);
        if (change != null && change.reason != Manual) Restore(owner, "lineage_surname_reclaimed");
    }

    #endregion

    #region 清算后避祸改姓

    // 清算之后(见 FallenDynastySystem.Purge、Sack)：在新朝境内活下来的前朝宗室，每一支按机会整支改姓避祸、别为一支。
    // by：清算的那一国(它所在的一朝是逼他改姓的)
    public static void OnPurgeSurvivors(IEnumerable<PersonalClanIdentity> people, Func<PersonalClanIdentity, bool> inside, Kingdom by)
    {
        CompanyRealm realm = CompanyRealm.Of(by);
        if (people == null || realm == null) return;
        List<PersonalClanIdentity> survivors = people.Where(person => person is { is_alive: true, is_concubine: false } && inside(person))
            .Distinct().ToList();
        foreach (IGrouping<SpecificClan, PersonalClanIdentity> group in survivors.Where(person => person._specificClan != null)
                     .GroupBy(person => person._specificClan).ToList())
        {
            SpecificClan source = group.Key;
            if (Hidden(source) || UnityEngine.Random.value >= Rules.flee_rename) continue;
            PersonalClanIdentity elder = group.OrderBy(person => person.generation).ThenByDescending(person => person.age).First();
            City city = PersonView.Of(elder).City;
            string culture = elder.culture ?? "";
            var taken = new HashSet<string>(SpecificClanManager._specificClans.Where(clan => clan != null && !string.IsNullOrWhiteSpace(clan.name))
                .Select(clan => clan.name));
            string surname = CultureReformSystem.NewSurname(culture, CultureService.GetNativeCultureObject(culture), taken, elder.id);
            if (string.IsNullOrWhiteSpace(surname) || surname == source.name) continue;
            // 一支都在这里的整支改姓；始祖宗族(皇族玉牒那一家)不动，活下来的别为一支
            bool whole = source.parent_clan_id >= 0 &&
                         source.LivingPeople.Where(person => person is { is_main: true, is_concubine: false }).All(group.Contains);
            SpecificClan branch = whole ? source : ClanBranchSystem.SplitRefuge(source, group.ToList(), elder, city);
            if (branch == null) continue;
            string before = branch.name;
            NoteSurnameChange(branch, surname, Flee, realm);
            SurnameInheritanceSystem.RenameClan(branch, surname);
            // 新姓立为本支的氏，档案上才显出新姓(见 SpecificClan.SurnameRoot)
            branch.shi = surname;
            SpecificClanManager.SyncAllVanillaClanNames();
            GentrySystem.NoteLineage(branch, "clan_history_lineage_fled",
                string.Format(LM.Get("lineage_surname_fled"), elder.name, realm.ShortName, before, surname));
            LogService.LogInfo($"{Tag} {before}氏宗室{group.Count()}人避{realm?.ShortName}之祸改姓{surname}");
        }
    }

    #endregion

    #region 年结：修谱、复姓、攀附

    private static readonly FrameBudgetQueue<long> Queue = new(1.0d, Tend, "谱牒");
    // 世家按姓(找攀附的名门)，名门 → 攀附它的人家(修谱时查)
    private static readonly Dictionary<string, List<SpecificClan>> GreatBySurname = new();
    private static readonly Dictionary<long, List<long>> Attached = new();

    public static void ResetWorldState()
    {
        Queue.Cancel();
        GreatBySurname.Clear();
        Attached.Clear();
    }

    public static void Tick()
    {
        if (Queue.Active) Queue.Tick();
    }

    // 世家年结办完以后(见 GentrySystem.FinishPass)
    public static void Yearly()
    {
        if (World.world == null) return;
        GreatBySurname.Clear();
        Attached.Clear();
        var ids = new List<long>();
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
        {
            if (clan == null) continue;
            if (clan.gentry && clan.Count > 0 && !string.IsNullOrWhiteSpace(clan.name))
            {
                if (!GreatBySurname.TryGetValue(clan.name, out var list)) GreatBySurname[clan.name] = list = new List<SpecificClan>();
                list.Add(clan);
            }
            if (clan.claim_kind == KindHouse && clan.claimed_clan >= 0 && clan.claim_exposed_at < 0d && !clan.claim_settled)
            {
                if (!Attached.TryGetValue(clan.claimed_clan, out var claimants)) Attached[clan.claimed_clan] = claimants = new List<long>();
                claimants.Add(clan.id);
            }
            if (clan.surname_changes is { Count: > 0 } || clan.gentry || clan.gentry_local) ids.Add(clan.id);
        }
        Claims();
        SurnameGrantSystem.Yearly();
        Queue.Start(ids);
    }

    private static void Tend(long id)
    {
        SpecificClan clan = SpecificClanManager.Get(id);
        if (clan == null || clan.Count == 0) return;
        bool revising = (clan.gentry || clan.gentry_local) && Rules.Revises(YearsSince(clan.revised_at), clan.id, Date.getCurrentYear());
        if (revising) Revise(clan);
        if (Last(clan) is not { } last) return;
        // 靠国姓立了国的，不复本姓
        if (last.reason == Grant && clan.LivingPeople.Any(person => person != null && KingdomRulers.IsRuler(PersonView.Of(person)))) return;
        // 族人做了一国之君：避祸的姓当场复
        bool reigns = last.reason == Flee && clan.LivingPeople.Any(person => person != null && KingdomRulers.IsRuler(PersonView.Of(person)));
        if (reigns || UnityEngine.Random.value < Rules.RestoreChance(last.reason, CauseGone(last), revising, Math.Max(0, YearsSince(last.at))))
            Restore(clan, "lineage_surname_restored");
    }

    // 修谱：记一笔；攀附本族的人家，名门头一回修谱时查一回——查出斥为冒认，没查出就认作同宗、以后不再查(史上攀附郡望多半成了)；
    // 豪族自己修谱时攀附同姓名门
    private static void Revise(SpecificClan clan)
    {
        clan.revised_at = Now;
        if (clan.gentry) GentrySystem.NoteLineage(clan, "clan_history_lineage_revise", string.Format(LM.Get("lineage_revised"), GentrySystem.JunWang(clan)),
            routine: true);
        if (Attached.TryGetValue(clan.id, out var claimants))
            foreach (long claimantId in claimants)
            {
                SpecificClan claimant = SpecificClanManager.Get(claimantId);
                if (claimant == null || claimant.claim_exposed_at >= 0d || claimant.claim_settled) continue;
                bool exposed = UnityEngine.Random.value < Rules.attach_expose;
                if (exposed) claimant.claim_exposed_at = Now;
                else claimant.claim_settled = true;
                string text = string.Format(LM.Get(exposed ? "lineage_attach_exposed" : "lineage_attach_accepted"), GentrySystem.JunWang(claimant),
                    GentrySystem.JunWang(clan));
                string key = exposed ? "clan_history_lineage_exposed" : "clan_history_lineage_claim";
                GentrySystem.NoteLineage(claimant, key, text);
                GentrySystem.NoteLineage(clan, key, text, routine: !exposed);
            }
        if (clan.gentry || !clan.gentry_local || clan.claimed_clan >= 0 || UnityEngine.Random.value >= Rules.attach_chance) return;
        if (!GreatBySurname.TryGetValue(clan.name ?? "", out var houses)) return;
        SpecificClan target = houses.Where(house => house != clan && !SpecificClanManager.SameLineage(house, clan))
            .OrderByDescending(house => house.gentry_pedigree).FirstOrDefault();
        if (target == null) return;
        clan.claimed_clan = target.id;
        clan.claim_kind = KindHouse;
        clan.claim_at = Now;
        clan.claim_exposed_at = -1d;
        clan.claim_settled = false;
        GentrySystem.NoteLineage(clan, "clan_history_lineage_claim",
            string.Format(LM.Get("lineage_attach"), GentrySystem.JunWang(clan), GentrySystem.JunWang(target)));
    }

    // 攀附名门的门第加成(先世官爵一项，见 GentrySystem.Pedigree)：攀附着、没被揭穿、那家名门还在
    public static float AttachBonus(SpecificClan clan) =>
        clan != null && clan.claim_kind == KindHouse && clan.claimed_clan >= 0 && clan.claim_exposed_at < 0d &&
        SpecificClanManager.Get(clan.claimed_clan) is { Count: > 0 }
            ? Rules.attach_bonus
            : 0f;

    #endregion

    #region 开国之君假托

    // 被托的那一族谱牒可考：一族上下还有人在世(能拿家谱对质)，或近两轮修过谱
    private static bool Kept(SpecificClan clan)
    {
        if (clan == null) return false;
        if (SpecificClanManager.LineageClans(clan).Any(branch => branch.Count > 0)) return true;
        int years = YearsSince(clan.revised_at);
        return years >= 0 && years < Rules.revise_years * 2;
    }

    // 起事冒名前朝之后(见 PretenderSystem.Expose)：前朝谱牒可考的更容易揭穿
    public static float PretenderFactor(SpecificClan fallen) => Kept(fallen) ? Rules.pretender_kept : 1f;

    private static void Claims()
    {
        foreach (Empire empire in ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.CoreKingdom == null) continue;
            SpecificClan root = empire.EmpireSpecificClan?.GetRootClan();
            if (root == null) continue;
            if (root.claim_at < 0d)
            {
                if (DynasticCycleSystem.GetAge(empire) <= Rules.claim_window) Claim(empire, root);
                continue;
            }
            if (root.claim_kind is not (KindDynasty or KindSage) || root.claim_exposed_at >= 0d) continue;
            SpecificClan target = SpecificClanManager.Get(root.claimed_clan);
            if (UnityEngine.Random.value >= Rules.ExposeChance(Kept(target))) continue;
            root.claim_exposed_at = Now;
            Record(empire, string.Format(LM.Get("lineage_claim_exposed"), empire.GetEmpireName(), ClaimedName(root)));
            MonarchyLegitimacy.Invalidate(empire);
        }
    }

    // 新朝开国(王朝头几年里看一回)：同姓的前朝、同姓的先师之后，按机会自称其后
    private static void Claim(Empire empire, SpecificClan root)
    {
        root.claim_at = Now;
        string surname = root.name ?? "";
        // 国姓是受赐来的，人所共知，不另托前朝之胄
        if (surname.Length == 0 || GrantOf(root) != null) return;
        SpecificClan dynasty = SpecificClanManager._specificClans
            .Where(clan => clan != null && clan.parent_clan_id < 0 && clan != root && clan.name == surname && clan.HasHistoryEmpire() &&
                           clan.empire_fall_timestamp >= 0d && YearsSince(clan.empire_fall_timestamp) is int years && years >= 0 &&
                           years <= Rules.claim_years && !SpecificClanManager.SameLineage(clan, root))
            .OrderByDescending(clan => clan.empire_fall_timestamp).FirstOrDefault();
        string kind = null;
        SpecificClan target = null;
        if (dynasty != null && UnityEngine.Random.value < Rules.claim_dynasty)
        {
            kind = KindDynasty;
            target = dynasty;
        }
        else if (GentrySystem.Sages().FirstOrDefault(clan => clan.name == surname && !SpecificClanManager.SameLineage(clan, root)) is { } sage &&
                 UnityEngine.Random.value < Rules.claim_sage)
        {
            kind = KindSage;
            target = sage;
        }
        if (target == null) return;
        root.claimed_clan = target.id;
        root.claim_kind = kind;
        root.claim_exposed_at = -1d;
        PersonView emperor = empire.EmperorPerson;
        Record(empire, string.Format(LM.Get("lineage_claim"), emperor.Alive ? emperor.Name : empire.GetEmpireName(), ClaimedName(root)), emperor);
        MonarchyLegitimacy.Invalidate(empire);
    }

    // 托的是谁："某朝"(前朝的国号)、"先师某人"
    private static string ClaimedName(SpecificClan root)
    {
        SpecificClan target = SpecificClanManager.Get(root.claimed_clan);
        if (root.claim_kind == KindSage) return GentrySystem.SageTitle(target);
        string name = EmpireCoreManager.NormalizeCoreName(target?.empire_name ?? "");
        return string.IsNullOrWhiteSpace(name) ? target?.name ?? "" : name;
    }

    // 正统构成(见 MonarchyLegitimacy.Breakdown)：托着前代之后、被揭穿、奉衍圣公
    public static void LegitimacyItems(Empire empire, List<(string key, int value)> items)
    {
        SpecificClan root = empire?.EmpireSpecificClan?.GetRootClan();
        if (root != null && root.claim_kind is KindDynasty or KindSage)
        {
            int years = YearsSince(root.claim_exposed_at);
            int value = Rules.ClaimLegitimacy(true, root.claim_exposed_at < 0d ? -1d : Math.Max(0, years));
            if (value != 0) items.Add((value > 0 ? "mandate_descent_claim" : "mandate_descent_exposed", value));
        }
        // 受赐国姓、接着打那一朝国号的(后唐)
        if (GrantOf(root) is { } granted && Rules.grant_legitimacy != 0 && granted.realm_name == EmpireCoreManager.NormalizeCoreName(empire.GetEmpireName()))
            items.Add(("mandate_granted_surname", Rules.grant_legitimacy));
        if (GentrySystem.HostsSage(empire)) items.Add(("mandate_sage_house", GentrySystem.SageLegitimacy(empire)));
    }

    private static void Record(Empire empire, string text, PersonView person = default)
    {
        EventRecorder.Record(empire, text, person);
        LogService.LogInfo($"{Tag} {text}");
    }

    #endregion
}
