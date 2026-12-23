using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 版图连片(用户 2026-12-23 "王朝一乱起来就会有好多的飞地,怎么彻底根治""在战场结算的时候就把城市分配好""或者起义的时候")。
// 存档里 612 城的一局，乱世二十年整城的飞地从 5 片涨到 51 片，43 片夹在几家之间：年度审计只收九成被一家围住的，
// 挨着敌国的又一律不动，天下一乱就没人管。改成城一易主就查，占城、议和、起事、自立、撤守走的都是同一道门(City.setKingdom)：
//   · 易主的两国、邻城所属各国记下来，这一批城交割完，下一帧起逐国查：与都城那片连不上的整城，当场定归属；
//   · 不过 merge_cities 座的小片，归接壤最长的一家(交战的敌国按 foe_weight 加重)，只归与它本土连着的，免得换个主人还是飞地；
//     有外交自主的成员国整国在片里的不吞并，离开帝国自立；
//   · 更大的片、没人接得住的，自立；停战后四面都是同一家的例外，再大也划给它。还在打仗时先等 large_months 个月：战线来回拉锯，隔断两个月就丢半壁江山太过；
//   · 城里有能打的军的，守满 SiegeRules.pocket_garrison_months 个月再定，投敌的军随城放下兵器(同 FrontSystem.CutOff)；
//   · 都城困在小片里、别处大得多的，都城迁到大的那片，旧都照有军驻守的算。
// 连不连得上：过自己的地、自己占着的地、宗主一家(见 EnclosedSubjects.Head)的地、无主的荒野、内河与湖都算连着，
// 隔着别国才算隔断。
// 霸府时局里各镇、奉义帝的各国各算各的，借道别家不算连着。隔海的归年度审计；打着仗时有港口没被封锁的当滩头，守 port_months 个月。
// 开局就隔断着的(剧本照史实摆的，如法兰西的波尔多)不归这里管，易主以前照旧只归年度审计。
// 没有城易主、版图却换了算法的(成了霸府时局的镇、奉了义帝、换了宗主)，每月比一遍各国归哪家算，变了就查；
// 各算各的那些不进年度审计，每年在这里轮一遍。
// 年度审计先走一遍这里，旧存档里已有的飞地一年内收拾完。等着的几片不存档，读档后重新数月份
public static class RealmContinuity
{
    private static readonly Queue<long> Pending = new();
    private static readonly HashSet<long> Queued = new();
    // 城 → 哪一国手里隔断的、哪时断的
    private static readonly Dictionary<long, (long realm, double at)> Since = new();
    // 世界时间不到两个月(每月五个时间单位)的算新开的世界
    private const double Opening = 10d;
    // 新开的世界里还没记过开局飞地的各国
    private static readonly HashSet<long> OpeningRealms = new();
    // 各国上个月归哪家算(连片单位、宗主一家)
    private static readonly Dictionary<long, (long unit, long head)> Ties = new();
    private static object _world;
    private static double _lastMonth = -1d;

    // 一座城断开的一截不到这么多块地的算碎地(同 CityFragmentSystem)
    internal const int Fragment = 4;

    private sealed class Piece
    {
        public readonly List<City> cities = new();
        public readonly HashSet<TileZone> zones = new();
    }

    public static void ResetWorldState()
    {
        Pending.Clear();
        Queued.Clear();
        Since.Clear();
        OpeningRealms.Clear();
        Ties.Clear();
        _world = null;
        _lastMonth = -1d;
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Alive(City city) => city?.data != null && !city.isRekt() && !AncientWarfareCompatibility.OwnsObject(city);

    // 霸府时局里的各镇、奉义帝的各国(见 RighteousEmperor)：版图各算各的
    private static bool Separate(Kingdom kingdom) => HegemonCourt.IsLord(kingdom) || RighteousEmperor.IsLord(kingdom);

    // 算连片的单位：帝国合起来算，上面这些各算各的
    private static Kingdom Unit(Kingdom kingdom) => Separate(kingdom) ? kingdom : FrontSystem.Realm(kingdom);

    private static bool Loading => World.world == null || ModClass.IS_CLEAR || !Config.game_loaded || SmoothLoader.isLoading() || DiplomacyLaws.Scenario;

    // 城易主：易主前后的两国、邻城所属各国都要查
    public static void Note(City city, Kingdom former)
    {
        if (Loading || city == null) return;
        // 易过主的不再算开局就隔断着的
        if (Alive(city)) city.GetOrCreate().opening_exclave_of = -1L;
        Note(former);
        Note(city.kingdom);
        foreach (City next in (IEnumerable<City>)city.neighbours_cities ?? Array.Empty<City>()) Note(next?.kingdom);
    }

    public static void Note(Kingdom kingdom)
    {
        if (Loading || !Alive(kingdom)) return;
        Kingdom unit = Unit(kingdom);
        if (Alive(unit) && Queued.Add(unit.id)) Pending.Enqueue(unit.id);
    }

    public static void Tick()
    {
        MapBox world = World.world;
        if (world?.kingdoms == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, world))
        {
            ResetWorldState();
            _world = world;
            if (world.getCurWorldTime() < Opening)
                foreach (Kingdom kingdom in world.kingdoms.list)
                {
                    Note(kingdom);
                    if (Alive(kingdom)) OpeningRealms.Add(Unit(kingdom).id);
                }
        }
        double now = world.getCurWorldTime();
        if (_lastMonth < 0d || now < _lastMonth || Date.getMonthsSince(_lastMonth) >= 1)
        {
            _lastMonth = now;
            // 等着期满的每月再看
            foreach (long id in Since.Keys.ToList())
                if (world.cities.get(id) is { } city && Alive(city) && Alive(city.kingdom) && Unit(city.kingdom).id == Since[id].realm) Note(city.kingdom);
                else Since.Remove(id);
            Retie(world);
        }
        // 和约割的城还没交割完，中途的版图不作数
        if (Pending.Count == 0 || WarGoalSystem.Ceding || !SimulationFrameBudget.HasTime) return;
        long next = Pending.Dequeue();
        Queued.Remove(next);
        Settle(world.kingdoms.get(next));
    }

    // 盛唐局淮南的寿州：唐朝合起来算时连着，霸府时局一来各镇各算各的就断了，可没有城易主，挂了两年没人查
    private static void Retie(MapBox world)
    {
        bool first = Ties.Count == 0;
        int month = Date.getCurrentMonth() % 12;
        foreach (Kingdom kingdom in world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            (long unit, long head) now = (Unit(kingdom)?.id ?? -1L, EnclosedSubjects.Head(kingdom)?.id ?? -1L);
            bool changed = Ties.TryGetValue(kingdom.id, out (long unit, long head) was) && was != now;
            Ties[kingdom.id] = now;
            if (changed || Separate(kingdom) && (first || kingdom.id % 12 == month)) Note(kingdom);
            if (!changed) continue;
            // 原来那一家也可能因此断开
            Note(world.kingdoms.get(was.unit));
            Note(world.kingdoms.get(was.head));
        }
        if (Ties.Count > world.kingdoms.list.Count * 2)
            foreach (long id in Ties.Keys.Where(id => !Alive(world.kingdoms.get(id))).ToList()) Ties.Remove(id);
    }

    public static void Settle(Kingdom realm)
    {
        if (!Alive(realm) || Unit(realm) != realm || AncientWarfareCompatibility.Owns(realm) || ColonySystem.IsColony(realm) || !Alive(realm.capital)) return;
        // 义帝的朝廷不占地，名下的城当月就交给盟主
        if (RighteousEmperor.Active(realm.GetEmpire()) && !RighteousEmperor.IsLord(realm)) return;
        try
        {
            bool opening = OpeningRealms.Remove(realm.id);
            List<Piece> pieces = Pieces(realm);
            if (pieces.Count < 2) { Forget(pieces); return; }
            Piece seat = pieces.FirstOrDefault(piece => piece.cities.Contains(realm.capital));
            if (seat == null) return;
            Piece home = opening ? seat : Home(realm, pieces, seat);
            Forget(new[] { home });
            if (opening)
            {
                foreach (Piece piece in pieces)
                    if (piece != seat)
                        foreach (City city in piece.cities) city.GetOrCreate().opening_exclave_of = realm.id;
                return;
            }
            foreach (Piece piece in pieces)
                if (piece != home && !piece.cities.All(city => city.GetOrCreate().opening_exclave_of == realm.id)) Resolve(realm, home, piece, piece == seat);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][版图连片] {realm.data?.name}: {exception}");
        }
    }

    private static void Forget(IEnumerable<Piece> pieces)
    {
        foreach (Piece piece in pieces)
            foreach (City city in piece.cities) Since.Remove(city.id);
    }

    private static List<City> Cities(Kingdom realm) =>
        (realm.IsEmpire() ? StateSettlementSystem.ExpansionCities(realm).Where(city => !Separate(city.kingdom)) : realm.cities)
        .Where(Alive).Distinct().ToList();

    // 整城归到地最多的那一片；只有零碎地块的片不算(归 CityFragmentSystem)
    private static List<Piece> Pieces(Kingdom realm)
    {
        List<City> cities = Cities(realm);
        bool lord = Separate(realm);
        Kingdom head = EnclosedSubjects.Head(realm);
        var kin = new Dictionary<Kingdom, bool>();
        bool Kin(Kingdom other)
        {
            if (!Alive(other)) return false;
            if (!kin.TryGetValue(other, out bool same))
                kin[other] = same = Unit(other) == realm || !lord && EnclosedSubjects.Head(other) == head && !FrontSystem.Hostile(other, realm);
            return same;
        }
        bool Link(TileZone zone) => zone.city != null ? Kin(zone.city.kingdom) || Kin(FrontSystem.Controller(zone))
            : SeaRegionSystem.IsSea(zone) ? !SeaRegionSystem.IsOpenSea(SeaRegionSystem.Of(zone))
            : WildernessSystem.OwnerOf(zone) is not Kingdom holder || !Alive(holder) || Kin(holder);
        var at = new Dictionary<TileZone, Piece>();
        foreach (List<TileZone> part in RealmPieces.Split(cities, Link))
        {
            var piece = new Piece();
            foreach (TileZone zone in part)
            {
                piece.zones.Add(zone);
                at[zone] = piece;
            }
        }
        // 一座城的地断成几截、每截都够大的，几截算连着：城是一个整体。以前只看城心，都城的地断成 5 块和 25 块、城心在小的那截，
        // 紧挨着大的那截的邻城就被当成飞地(盛唐开局的北欧两城小国)。每截不到 Fragment 块的是碎地，不拿来连
        var owners = new Dictionary<City, Piece>();
        foreach (City city in cities)
        {
            var parts = (city.zones ?? new List<TileZone>()).Where(zone => zone != null && at.ContainsKey(zone)).GroupBy(zone => at[zone])
                .OrderByDescending(group => group.Count()).Select(group => (piece: group.Key, count: group.Count())).ToList();
            if (parts.Count == 0) continue;
            Piece main = parts[0].piece;
            owners[city] = main;
            foreach ((Piece other, int count) in parts.Skip(1))
            {
                if (count < Fragment) continue;
                main.zones.UnionWith(other.zones);
                foreach (TileZone zone in other.zones) at[zone] = main;
                foreach (City moved in owners.Where(pair => pair.Value == other).Select(pair => pair.Key).ToList()) owners[moved] = main;
            }
        }
        foreach (var pair in owners) pair.Value.cities.Add(pair.Key);
        return at.Values.Distinct().Where(piece => piece.cities.Count > 0).ToList();
    }

    // 本土那片：都城所在；别处大得多的，中央在那里有城就迁过去
    private static Piece Home(Kingdom realm, List<Piece> pieces, Piece seat)
    {
        ProvinceRules rules = ProvinceRules.Config;
        Piece large = pieces.OrderByDescending(piece => piece.cities.Count).First();
        if (large == seat || seat.cities.Count > rules.merge_cities || large.cities.Count < seat.cities.Count * rules.capital_shift ||
            ZhouEraSystem.Applies(realm.GetEmpire()) || !SameLand(large, realm.capital)) return seat;
        City next = large.cities.Where(city => city.kingdom == realm && !(city.GetOrCreate().OccupiedStatus?.Count > 0))
            .OrderByDescending(city => CityPopulationSystem.GetTotal(city)).ThenBy(city => city.id).FirstOrDefault();
        if (next == null) return seat;
        realm.setCapital(next);
        if (realm.capital != next) return seat;
        LogService.LogInfo($"[EmpireCraft][版图连片] {realm.GetKingdomName()} 都城困在 {Names(seat.cities)}，迁往 {next.data.name}");
        return large;
    }

    private static bool SameLand(Piece piece, City seat) =>
        seat?.getTile() is WorldTile home && piece.cities.Any(city => city.getTile() is WorldTile at && at.isSameIsland(home));

    private static string Names(IEnumerable<City> cities) => string.Join(LM.Get("list_separator"), cities.Select(city => city.data.name));

    private static void Resolve(Kingdom realm, Piece home, Piece piece, bool formerSeat)
    {
        ProvinceRules rules = ProvinceRules.Config;
        bool war = piece.cities.Any(city => city.kingdom.hasEnemies()) || realm.hasEnemies();
        if (!SameLand(piece, home.cities[0]) || piece.cities.Any(city => MembershipCooldown.ManualJoinActive(city.kingdom)))
        {
            Forget(new[] { piece });
            return;
        }
        double now = World.world.getCurWorldTime(), since = now;
        foreach (City city in piece.cities)
            if (Since.TryGetValue(city.id, out (long realm, double at) entry) && entry.realm == realm.id && entry.at <= now) since = Math.Min(since, entry.at);
        foreach (City city in piece.cities) Since[city.id] = (realm.id, since);
        // 正被攻打的由战线定归属
        if (piece.cities.Any(city => city.GetOrCreate().OccupiedStatus?.Count > 0)) return;
        List<(Kingdom kingdom, CorpsData corps)> garrison = !CorpsSystem.Enabled ? new List<(Kingdom, CorpsData)>()
            : CorpsSystem.All().Where(entry => !entry.corps.embarked && FrontSystem.Friendly(realm, entry.kingdom) &&
                                               CorpsSystem.Zone(entry.corps) is TileZone zone && piece.zones.Contains(zone)).ToList();
        bool small = piece.cities.Count <= rules.merge_cities;
        bool defended = formerSeat || garrison.Any(entry => !entry.corps.militia && entry.corps.strength >= 1f);
        bool supplied = war && piece.cities.Any(city => NavySystem.IsPort(city) && !NavySystem.IsBlockaded(city));
        int wait = !war ? 0 : Math.Max(supplied ? rules.port_months : 0, Math.Max(defended ? SiegeRules.Config.pocket_garrison_months : 0, small ? 0 : rules.large_months));
        if (wait > 0 && Date.getMonthsSince(since) < wait) return;
        // 有外交自主的成员国整国在这一片里：不吞并，离开帝国自立
        var own = new HashSet<City>(piece.cities);
        bool autonomous = piece.cities.Select(city => city.kingdom).Distinct()
            .Any(owner => owner != realm && owner.cities.All(own.Contains) && owner.GetRegime()?.IsAllowDiplomacy() == true);
        // 停战后四面都是同一家的，再大也划给它(用户 2026-12-21 定的，见 ExclaveMaintenanceSystem)
        bool join = small || !war && EnclosedSubjects.Encloser(piece.zones, rules.enclosed_share) != null;
        if (join && !autonomous && Join(realm, piece, garrison) || Secede(realm, piece)) Forget(new[] { piece });
    }

    // 接壤最长、本土与这一片连得上的一家接过去
    private static bool Join(Kingdom realm, Piece piece, List<(Kingdom kingdom, CorpsData corps)> garrison)
    {
        var contact = new Dictionary<Kingdom, Dictionary<City, int>>();
        foreach (TileZone zone in piece.zones)
            foreach (TileZone next in zone.neighbours ?? Array.Empty<TileZone>())
            {
                if (next?.city is not City other || !Alive(other) || next.tiles_with_ground <= 0 || !Alive(other.kingdom)) continue;
                Kingdom unit = Unit(other.kingdom);
                if (unit == realm) continue;
                if (!contact.TryGetValue(unit, out Dictionary<City, int> cities)) contact[unit] = cities = new Dictionary<City, int>();
                cities[other] = cities.TryGetValue(other, out int count) ? count + 1 : 1;
            }
        foreach (var pair in contact.OrderByDescending(pair => pair.Value.Values.Sum() * (FrontSystem.Hostile(pair.Key, realm) ? ProvinceRules.Config.foe_weight : 1f))
                     .ThenBy(pair => pair.Key.id))
        {
            Kingdom lord = pair.Key;
            if (AncientWarfareCompatibility.Owns(lord) || !FrontSystem.Hostile(lord, realm) && DiplomacyLaws.VassalBlocked) continue;
            Piece base0 = Pieces(lord).FirstOrDefault(part => part.cities.Contains(lord.capital));
            if (base0 == null || base0.cities.Count < piece.cities.Count) continue;
            City touch = pair.Value.Where(entry => base0.cities.Contains(entry.Key)).OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key.id)
                .Select(entry => entry.Key).FirstOrDefault();
            if (touch == null) continue;
            Kingdom receiver = touch.kingdom;
            if (piece.cities.Any(city => PettyRebellion.Blocks(lord, city) || HolyRomanSystem.BlocksFeudCity(receiver, city))) continue;
            var own = new HashSet<City>(piece.cities);
            if (piece.cities.Select(city => city.kingdom).Distinct().Any(owner => owner.cities.All(own.Contains) && !WesternRealm.MayTakeRealm(receiver, owner))) continue;
            Empire empire = Separate(lord) ? null : EnclosedSubjects.ReceivingEmpire(receiver);
            string names = Names(piece.cities), former = realm.GetKingdomName(), to = empire?.GetEmpireName() ?? receiver.GetKingdomName();
            EnclosedSubjects.Transfer(piece.cities, receiver, empire);
            if (piece.cities.All(city => Unit(city.kingdom) == realm)) continue;
            string text = string.Format(LM.Get("exclave_cut_join_history"), former, names, to);
            EventRecorder.Record(realm.GetEmpire(), logKingdom: realm, text: text);
            EventRecorder.Record(receiver, text);
            LogService.LogInfo($"[EmpireCraft][版图连片] {former} 的 {names}({piece.cities.Count}城) 与本土隔断，归接壤的 {to}");
            // 投敌的，城里的军随城放下兵器
            foreach ((Kingdom kingdom, CorpsData corps) in garrison)
                if (CorpsSystem.Zone(corps) is TileZone zone && FrontSystem.Controller(zone) is Kingdom holder && FrontSystem.Hostile(kingdom, holder))
                    EncirclementSystem.LayDown(kingdom, corps, zone);
            return true;
        }
        return false;
    }

    // 整片自立：成员国的都城在片里的，片外的城交回中央，整国离开；其余的城由当地首领立国
    private static bool Secede(Kingdom realm, Piece piece)
    {
        if (SecessionGate.Forbids("版图隔断自立", piece.cities[0].data.name)) return false;
        var own = new HashSet<City>(piece.cities);
        var gone = new List<string>();
        string names = Names(piece.cities);
        foreach (IGrouping<Kingdom, City> group in piece.cities.GroupBy(city => city.kingdom).ToList())
        {
            Kingdom owner = group.Key;
            if (owner != realm && own.Contains(owner.capital))
            {
                foreach (City city in owner.cities.Where(city => !own.Contains(city)).ToList()) city.joinAnotherKingdom(realm);
                owner.FinishedSelfPlot();
                owner.GetEmpire()?.leave(owner, true, false);
                if (owner.IsInEmpire()) continue;
                EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(owner);
                gone.Add(owner.GetKingdomName());
                continue;
            }
            List<City> cluster = group.Where(city => city != owner.capital)
                .OrderByDescending(city => CityPopulationSystem.GetTotal(city)).ThenBy(city => city.id).ToList();
            if (cluster.Count == 0) continue;
            Kingdom local = AdministrativeControlSystem.ReleaseToLocal(realm, cluster, _ => "independent", out _);
            if (local != null) gone.Add(local.GetKingdomName());
        }
        if (gone.Count == 0) return false;
        EventRecorder.Record(realm.GetEmpire(), logKingdom: realm, text: string.Format(LM.Get("exclave_independence_history"),
            realm.GetKingdomName(), names, string.Join(LM.Get("list_separator"), gone)));
        LogService.LogInfo($"[EmpireCraft][版图连片] {realm.GetKingdomName()} 的 {names}({own.Count}城) 与本土隔断，自立为 {string.Join("、", gone)}");
        return true;
    }
}
