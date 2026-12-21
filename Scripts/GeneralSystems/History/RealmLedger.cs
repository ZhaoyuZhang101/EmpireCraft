using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 列国账(用户 2026-12-16："我看不到朝代与小国之间的关系""一个帝国灭亡了，那么他的之后的朝代国家都是怎么来的")：
//   · 来历：立国那一刻记下从哪一国分出来、什么缘由、开国之君是谁(OnFounded，四处立国都调)；改朝换代的另起一条；
//   · 往来：每月对一遍各国的上家(见 SubjectChain)与交战双方，起了哪段名分、断了哪段名分，照着记一笔；
//   · 下场：国没了的这个月看都城落在谁手里；帝国另记极盛时的城亡后归了哪几国。
// 旧档没有这本账：头一轮按编年、起事出身、已亡帝国名录补，补不出的留空，不编。
public static class RealmLedger
{
    private const int RealmCap = 3000, TieCap = 6000;
    // 极盛时的城多久没刷新就照眼下重记(年)
    private const double LandYears = 12d;
    private static RealmLedgerData _data = new();
    private static readonly Dictionary<long, RealmEntry> Current = new();
    private static double _last = -1d;

    public static IReadOnlyList<RealmEntry> Realms => _data.realms;
    public static IReadOnlyList<RealmTie> Ties => _data.ties;
    public static RealmEntry Get(int n) => n <= 0 ? null : _data.realms.Find(item => item.n == n);
    public static RealmEntry Of(Kingdom kingdom) => kingdom?.data != null && Current.TryGetValue(kingdom.id, out RealmEntry entry) ? entry : null;

    public static RealmLedgerData Save() => _data;

    public static void ResetWorldState() => Load(null);

    public static void Load(RealmLedgerData saved)
    {
        _data = saved ?? new RealmLedgerData();
        _data.realms ??= new List<RealmEntry>();
        _data.ties ??= new List<RealmTie>();
        _data.realms.RemoveAll(item => item == null);
        _data.ties.RemoveAll(item => item == null);
        _last = -1d;
        Current.Clear();
        foreach (RealmEntry entry in _data.realms)
        {
            if (entry.n >= _data.next) _data.next = entry.n + 1;
            if (entry.realm > 0 && entry.to < 0d) Current[entry.realm] = entry;
        }
    }

    #region 来历

    // 立国的缘由：按是哪个系统立的(调用栈，同 WorldChronicle.KindOfCaller)，先到先得
    private static readonly (string word, string cause)[] Systems =
    {
        ("GraceEdict", "enfeoff"), ("Enfeoff", "enfeoff"), ("Papacy", "faith"), ("Religio", "faith"), ("Republic", "revolution"),
        ("Moderniz", "revolution"), ("ZhouEra", "split"), ("Nomad", "tribe"), ("Tribal", "tribe"), ("CityState", "citystate"), ("Puppet", "puppet"),
        ("Colony", "colony"), ("PersonalUnion", "inherit"), ("WesternRealm", "inherit"), ("RoyalPower", "inherit"), ("Gentry", "gentry"),
        ("ImperialLegitimacy", "royal"), ("StateSettlement", "settle"), ("AdministrativeControl", "warlord"), ("CityStability", "revolt"),
        ("LandEconomy", "revolt"), ("HarshRule", "revolt"), ("Rebellion", "revolt"), ("Famine", "revolt"), ("Scenario", "")
    };

    private static string CauseOf(bool rebellion, bool fellApart)
    {
        try
        {
            foreach (var frame in new global::System.Diagnostics.StackTrace(2, false).GetFrames() ?? Array.Empty<global::System.Diagnostics.StackFrame>())
            {
                Type type = frame?.GetMethod()?.DeclaringType;
                while (type?.DeclaringType != null) type = type.DeclaringType;
                if (type?.Namespace == null || !type.Namespace.StartsWith("EmpireCraft", StringComparison.Ordinal)) continue;
                foreach ((string word, string cause) in Systems)
                    if (type.Name.IndexOf(word, StringComparison.Ordinal) >= 0) return cause;
            }
        }
        catch (Exception)
        {
            // 取不到栈按下面的
        }
        return rebellion ? "revolt" : fellApart ? "split" : "founded";
    }

    // 立国时(城已挂上、新君已就任)。origin：城原属哪一国；enfeoffed：中央封的
    public static void OnFounded(Kingdom kingdom, Kingdom origin, bool rebellion = false, bool fellApart = false, bool enfeoffed = false)
    {
        if (kingdom?.data == null || kingdom.isRekt() || ModClass.IS_CLEAR) return;
        try
        {
            string cause = enfeoffed ? "enfeoff" : CauseOf(rebellion, fellApart);
            RealmEntry mother = origin?.data != null && origin != kingdom ? Of(origin) ?? Open(origin, "", 0) : null;
            // 同姓的另立一国算宗室自立
            PersonView founder = kingdom.RulerPerson(), lord = mother == null ? default : origin.RulerPerson();
            if (cause is "split" or "warlord" or "founded" && HouseOf(founder) != null && HouseOf(lord) != null &&
                SpecificClanManager.SameLineage(HouseOf(founder), HouseOf(lord))) cause = "royal";
            Open(kingdom, cause, mother?.n ?? 0);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][列国账] 记来历失败({kingdom.data.name}): {exception.Message}");
        }
    }

    private static RealmEntry Open(Kingdom kingdom, string cause, int mother)
    {
        if (Current.TryGetValue(kingdom.id, out RealmEntry old))
        {
            // 同一个月里先记了一笔没有来历的，补上
            if (old.mother == 0) old.mother = mother;
            if (string.IsNullOrEmpty(old.cause)) old.cause = cause;
            return old;
        }
        var entry = new RealmEntry { n = _data.next++, realm = kingdom.id, from = World.world.getCurWorldTime(), cause = cause, mother = mother };
        _data.realms.Add(entry);
        Current[kingdom.id] = entry;
        Dress(entry, kingdom);
        Refresh(entry, kingdom);
        Founder(entry, kingdom.RulerPerson());
        return entry;
    }

    private static SpecificClan HouseOf(PersonView person) => person.Identity?._specificClan;

    private static void Founder(RealmEntry entry, PersonView ruler)
    {
        if (!ruler.Exists) return;
        entry.founder = ruler.Identity?.id ?? -1L;
        entry.founder_name = ruler.Name;
    }

    #endregion

    #region 每月一遍

    public static void Tick()
    {
        if (World.world?.kingdoms == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_last >= 0d && now >= _last && now - _last < HelperFunc.WorldPace.MonthSeconds) return;
        bool first = _last < 0d && _data.realms.Count == 0;
        _last = now;
        List<Kingdom> alive = World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom.isCiv()).ToList();
        if (first) Backfill(alive, now);
        foreach (Kingdom kingdom in alive) Observe(kingdom, now);
        var seen = new HashSet<(int, int, string)>();
        foreach (Kingdom kingdom in alive) Bonds(kingdom, seen);
        foreach (War war in World.world.wars.list)
        {
            if (war?.data == null || war.hasEnded()) continue;
            RealmEntry left = Of(war.main_attacker), right = Of(war.main_defender);
            if (left != null && right != null && left != right) seen.Add((Math.Min(left.n, right.n), Math.Max(left.n, right.n), RealmLedgerRules.War));
        }
        var gone = new HashSet<long>(Current.Keys);
        gone.ExceptWith(alive.Select(kingdom => kingdom.id));
        foreach (long id in gone.OrderBy(id => id)) Close(Current[id], now);
        var byId = _data.realms.ToDictionary(item => item.n);
        RealmLedgerRules.Compare(_data.ties, seen, now, (tie, turned) =>
        {
            RealmEntry lord = byId.TryGetValue(tie.a, out RealmEntry a) ? a : null, subject = byId.TryGetValue(tie.b, out RealmEntry b) ? b : null;
            bool war = seen.Contains((Math.Min(tie.a, tie.b), Math.Max(tie.a, tie.b), RealmLedgerRules.War));
            // 改朝换代另起了一条的，名分由新的一条接着
            if (lord?.end == "dynasty" || subject?.end == "dynasty") return "turned";
            if (tie.kind == RealmLedgerRules.War && lord?.to >= 0d) return lord.ender == tie.b ? "destroyed" : "lost";
            return RealmLedgerRules.EndOf(tie.kind, war, turned, lord == null || lord.to >= 0d, subject?.to >= 0d ? subject.end ?? "" : null, subject?.ender == tie.a);
        });
        RealmLedgerRules.TrimTies(_data.ties, TieCap);
        RealmLedgerRules.TrimRealms(_data.realms, _data.ties, RealmCap);
    }

    private static void Observe(Kingdom kingdom, double now)
    {
        RealmEntry entry = Of(kingdom) ?? Open(kingdom, "", 0);
        Empire empire = kingdom.GetEmpire();
        if (empire?.data != null && empire.CoreKingdom == kingdom)
        {
            string dynasty = empire.GetEmpireName();
            PersonView ruler = empire.EmperorPerson;
            SpecificClan house = HouseOf(ruler), former = SpecificClanManager.Get(entry.house);
            // 国号与皇室都换了：改朝换代，从前一朝另起一条
            if (entry.empire_at >= 0d && house != null && former != null && !string.IsNullOrEmpty(dynasty) && !string.IsNullOrEmpty(entry.dynasty) &&
                dynasty != entry.dynasty && !SpecificClanManager.SameLineage(house, former))
            {
                RealmEntry before = entry;
                before.to = now;
                before.end = "dynasty";
                Current.Remove(kingdom.id);
                entry = Open(kingdom, "dynasty", before.n);
                before.ender = entry.n;
                before.heirs = new List<RealmShare> { new() { n = entry.n, cities = empire.cities_list.Count } };
                before.land = null;
            }
            if (entry.empire_at < 0d)
            {
                entry.empire_at = now;
                Dress(entry, kingdom);
            }
            entry.empires ??= new List<long>();
            if (!entry.empires.Contains(empire.data.id)) entry.empires.Add(empire.data.id);
            entry.dynasty = dynasty;
            if (house != null) entry.house = house.id;
            List<City> held = empire.cities_list;
            if (entry.land == null || held.Count >= entry.land.Count || now - entry.land_at > LandYears * 60d)
            {
                entry.land = held.Where(city => city?.data != null).Select(city => city.data.id).ToList();
                entry.land_at = now;
            }
            entry.peak = Math.Max(entry.peak, held.Count);
        }
        Refresh(entry, kingdom);
        // 全名、旗要现拼，错开月份一年对一次
        if ((kingdom.id + (long)(now / HelperFunc.WorldPace.MonthSeconds)) % 12 == 0) Dress(entry, kingdom);
    }

    private static void Dress(RealmEntry entry, Kingdom kingdom)
    {
        Empire empire = kingdom.GetEmpire();
        entry.name = empire != null && empire.CoreKingdom == kingdom ? empire.GetEmpireFullName() : kingdom.GetKingdomFullName();
        List<FlagEntry> flags = kingdom.GetOrCreate().flag_state?.history;
        if (flags is { Count: > 0 }) entry.flag = flags[flags.Count - 1];
    }

    private static void Refresh(RealmEntry entry, Kingdom kingdom)
    {
        if (kingdom.capital?.data != null) entry.capital = kingdom.capital.data.id;
        entry.peak = Math.Max(entry.peak, kingdom.countCities());
        if (entry.founder <= 0 && kingdom.data.timestamp_king_rule >= 0d && World.world.getCurWorldTime() - entry.from < 120d) Founder(entry, kingdom.RulerPerson());
    }

    // 各种名分：同 SubjectChain.Lords，只是记下是哪一种
    private static void Bonds(Kingdom kingdom, HashSet<(int, int, string)> seen)
    {
        RealmEntry own = Of(kingdom);
        void Add(Kingdom lord, string kind)
        {
            RealmEntry above = Of(lord);
            if (above != null && above != own) seen.Add((above.n, own.n, kind));
        }
        Kingdom puppet = PuppetStateSystem.Master(kingdom), metropole = ColonySystem.MetropoleOf(kingdom), feudal = FeudalVassalService.GetOverlord(kingdom);
        if (puppet != null) Add(puppet, RealmLedgerRules.Puppet);
        if (metropole != null && metropole != puppet) Add(metropole, RealmLedgerRules.Colony);
        if (feudal != null && feudal != puppet && feudal != metropole) Add(feudal, RealmLedgerRules.Vassal);
        if (kingdom.HasTakenAlliance()) Add(kingdom.GetTakenAllianceEmpire()?.CoreKingdom, RealmLedgerRules.Tribute);
        Empire empire = kingdom.GetEmpire();
        if (empire?.CoreKingdom is Kingdom core && core != kingdom && core != feudal && core != puppet && core != metropole) Add(core, RealmLedgerRules.Member);
    }

    private static void Close(RealmEntry entry, double now)
    {
        Current.Remove(entry.realm);
        entry.to = now;
        Kingdom holder = World.world.cities.get(entry.capital)?.kingdom;
        RealmEntry ender = holder?.isRekt() == false ? Of(holder) : null;
        bool war = ender != null && _data.ties.Any(tie => tie.kind == RealmLedgerRules.War && (tie.to < 0d || now - tie.to < 60d) &&
                                                         (tie.a == entry.n && tie.b == ender.n || tie.b == entry.n && tie.a == ender.n));
        entry.end = ender == null ? "vanished" : war ? "conquered" : "annexed";
        entry.ender = ender?.n ?? 0;
        if (entry.land == null) return;
        // 极盛时的城如今在谁手里
        entry.heirs = entry.land.Select(id => World.world.cities.get(id)?.kingdom).Select(Of).Where(heir => heir != null).GroupBy(heir => heir.n)
            .Select(group => new RealmShare { n = group.Key, cities = group.Count() }).OrderByDescending(share => share.cities).ToList();
    }

    #endregion

    // 旧档(连剧本开局)头一轮：在世的国按立国时间、起事出身补来历，已亡的帝国照名录补一条
    private static void Backfill(List<Kingdom> alive, double now)
    {
        var fallen = new Dictionary<long, RealmEntry>();
        foreach (FallenEmpireRecord record in FallenEmpireRecords.Records)
        {
            if (record == null || record.id < 0 || fallen.ContainsKey(record.id)) continue;
            var entry = new RealmEntry
            {
                n = _data.next++, name = record.name ?? "", empires = new List<long> { record.id }, from = Math.Max(0d, record.established_at), empire_at = Math.Max(0d, record.established_at),
                flag = record.flags is { Count: > 0 } ? record.flags[record.flags.Count - 1] : null, ender_name = record.fallen_by,
                end = string.IsNullOrEmpty(record.fallen_by) ? "vanished" : "conquered"
            };
            // 不知道哪年亡的照历年数推
            entry.to = record.fallen_at >= 0d ? record.fallen_at : Math.Min(now, entry.from + record.years * 60d);
            EmpireCraftHistory opening = FallenEmpireRecords.Histories(record).FirstOrDefault(reign => !string.IsNullOrEmpty(reign.emperor));
            entry.founder_name = opening?.emperor;
            entry.founder = opening == null ? -1L : Empire.ReignPerson(opening)?.id ?? -1L;
            _data.realms.Add(entry);
            fallen[record.id] = entry;
        }
        foreach (Kingdom kingdom in alive)
        {
            RealmEntry entry = Open(kingdom, "", 0);
            entry.from = Math.Max(0d, kingdom.data.created_time);
            LeaderEntry first = kingdom.data.past_rulers?.FirstOrDefault(item => item != null);
            if (first != null)
            {
                entry.founder = SpecificClanManager.PersonByActorId(first.id)?.id ?? -1L;
                entry.founder_name = first.name;
            }
        }
        foreach (Kingdom kingdom in alive)
        {
            KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
            long rebelled = data.rebellion_origin_empire_ids is { Count: > 0 } ids ? ids[0] : -1L, left = rebelled >= 0 ? rebelled : data.left_empire_id;
            if (left < 0) continue;
            RealmEntry mother = fallen.TryGetValue(left, out RealmEntry old) ? old : Of(ModClass.EMPIRE_MANAGER?.get(left)?.CoreKingdom);
            RealmEntry entry = Of(kingdom);
            // 母国比它还晚的是后来的事，不当来历
            if (mother == null || mother == entry || mother.from > entry.from) continue;
            entry.mother = mother.n;
            entry.cause = rebelled >= 0 ? "revolt" : "split";
        }
        if (alive.Count > 0) LogService.LogInfo($"[EmpireCraft][列国账] 新立一本：在世 {alive.Count} 国，补记已亡帝国 {fallen.Count} 个");
    }
}
