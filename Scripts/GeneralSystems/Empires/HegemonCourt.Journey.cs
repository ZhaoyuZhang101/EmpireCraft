using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 天子沿路走(用户 2026-12-21 "这个挟持天子我总感觉天子是瞬移过去的一点都不考虑地理因素")。以前谁挟了天子，天子当场就住进他的都城；
// 出奔直接投天下最强的一镇，隔着几家藩镇也一步跨到。现在：
//   · 够得着才挟得到：近藩入京要有一条只经过自己、朝廷、无主之地的陆路(见 Enter)；天子住的城落到哪一镇手里，天子就归哪一镇
//     (见 Captured)；争奉打赢了却没打下那座城的，要有路去迎(见 WonOver)；掌禁军的在宫里挟制，天子不离京(见 Palace)；
//     出奔去投的也要走得到，近的占便宜(见 Refuge)。远镇只能等天子自己走来，走到了才算(见 Arrived)；
//   · 迁驾、还都、出奔都沿路一块块走(见 EmperorTourSystem)，走过哪座城就算驻在哪座城；
//   · 半路：挟着天子走的，沿途不服的镇会截驾，朝廷还有兵的会来夺还；天子出奔，原来那位追得上就抓回去，沿途的镇也可能把他留下。
//     一趟里一家只动一回手，国力差太多的动不了(见 Waylay)；
//   · 路上驾崩，新君随驾接着走；投奔的那一镇没了，另找一家或回京；时局散了、本朝还有都城的，走回都城为止。
// 天子眼下在哪存 EmpireData.hegemon_seat_city 与 tour_*。
public static partial class HegemonCourt
{
    // 路线上别人的地界每块按几倍算：能走自己的地就不借道
    private const float OthersToll = 2.5f, ForeignToll = 6f;
    // 帝国 → 这一趟里动过手、掂量过的各家(主镇或朝廷)。不存档，读档后重问
    private static readonly Dictionary<long, HashSet<long>> Met = new();

    #region 天子在哪

    // 天子眼下驻在哪座城：在路上时是刚走过的那座。不在时局里就是该住的城
    public static City CourtCity(Empire empire)
    {
        if (!Active(empire)) return SeatOf(empire);
        City place = World.world?.cities?.get(empire.data.hegemon_seat_city);
        return Usable(place) ? place : SeatOf(empire);
    }

    // 同上，没记过的(旧档、刚成局)当场补：天子本来就在京里、已住在该住的城的照旧，别的算在该住的城
    private static City Station(Empire empire, City seat)
    {
        City place = World.world.cities.get(empire.data.hegemon_seat_city);
        if (Usable(place)) return place;
        City home = empire.EmperorPerson.City;
        place = Usable(home) && (home == seat || home.kingdom == empire.CoreKingdom) ? home : seat;
        empire.data.hegemon_seat_city = place.data.id;
        return place;
    }

    private static TileZone Whereabouts(Empire empire) => EmperorTourSystem.Away(empire) ?? CourtCity(empire)?.getTile()?.zone;

    // 户籍跟着走。那座城已不在本朝手里的，先记在要去的城，免得随城归了敌国
    private static void Register(Empire empire, City place, City seat)
    {
        City at = place.kingdom?.GetEmpire() == empire ? place : seat;
        PersonView emperor = empire.EmperorPerson;
        if (emperor.City != at) emperor.MoveTo(at);
    }

    // 出奔去投的那一镇；没在出奔、那一镇没了为空
    private static Kingdom HostOf(Empire empire)
    {
        if (!Active(empire) || empire.data.hegemon_host_id < 0 || empire.data.hegemon_kingdom_id >= 0) return null;
        Kingdom host = World.world?.kingdoms?.get(empire.data.hegemon_host_id);
        return IsLord(host) && host.GetEmpire() == empire && host.HasRulerPerson() ? host : null;
    }

    #endregion

    #region 起驾、到达

    // 每月问(见 Update、KingdomRulers.FoldIdle)：先看天子住的城有没有易主，再看该不该上路
    internal static void Attend(Empire empire)
    {
        if (!Active(empire) || !empire.HasEmperorPerson()) return;
        Captured(empire, HolderOf(empire));
        Escort(empire);
    }

    // 天子不在该住的城：从眼下的位置起程，沿路走过去。时局一变当场也问。
    // 储君不上路，天子到了再搬过去
    internal static void Escort(Empire empire)
    {
        if (!Active(empire) || !empire.HasEmperorPerson()) return;
        City seat = SeatOf(empire);
        if (seat == null) return;
        EmpireData data = empire.data;
        City place = Station(empire, seat);
        string kind = HostOf(empire) != null ? EmperorTourSystem.Flight : EmperorTourSystem.Escorted;
        bool road = EmperorTourSystem.OnRoad(empire);
        if (road && data.tour_kind == kind && data.tour_city == seat.data.id)
        {
            Register(empire, place, seat);
            return;
        }
        if (!road && place == seat)
        {
            Gather(empire, seat);
            return;
        }
        if (!road) Met.Remove(empire.id);
        if (!EmperorTourSystem.Travel(empire, kind, place, seat))
        {
            // 原来那座城找不着地块：只好直接安置
            data.hegemon_seat_city = seat.data.id;
            Gather(empire, seat);
            return;
        }
        Register(empire, place, seat);
        LogService.LogInfo($"{Tag} {empire.EmperorPerson.Name} {(road ? "改道" : "起驾")}：{place.GetCityName()} → {seat.GetCityName()}" +
                           $"({(kind == EmperorTourSystem.Flight ? "出奔" : Seized(empire) ? "随权臣" : "回京")})，约 {EmperorTourSystem.MonthsLeft(empire)} 月");
    }

    private static void Gather(Empire empire, City seat)
    {
        PersonView emperor = empire.EmperorPerson;
        if (emperor.City != seat) emperor.MoveTo(seat);
        PersonView heir = empire.CoreKingdom.GetHeirPerson();
        if (heir.Exists && heir.Alive && heir.Body == null && heir.City != seat && !KingdomRulers.IsRuler(heir)) heir.MoveTo(seat);
    }

    // 走到了(见 EmperorTourSystem.Journey)。出奔的到这一刻才归那一镇
    internal static void Arrived(Empire empire, City seat)
    {
        Met.Remove(empire.id);
        if (!empire.HasEmperorPerson()) return;
        if (!Active(empire))
        {
            Gather(empire, seat);
            return;
        }
        Kingdom host = HostOf(empire);
        empire.data.hegemon_seat_city = seat.data.id;
        LogService.LogInfo($"{Tag} {empire.EmperorPerson.Name} 到了{seat.GetCityName()}");
        if (host == null)
        {
            Gather(empire, seat);
            return;
        }
        PersonView ruler = host.RulerPerson();
        Seize(empire, host, Rules.authority_enter);
        Say(empire, ruler, host, "hegemon_flight_arrive_history", true, empire.EmperorPerson.Name, seat.GetCityName(), ruler.Name);
    }

    // 天子住的城归了别的一镇(打下的、并过去的)：天子随城易手
    private static void Captured(Empire empire, Kingdom holder)
    {
        if (EmperorTourSystem.OnRoad(empire)) return;
        City place = World.world.cities.get(empire.data.hegemon_seat_city);
        if (!Usable(place) || !IsLord(place.kingdom) || place.kingdom.GetEmpire() != empire || place == SeatOf(empire)) return;
        Kingdom owner = Bloc(empire, place.kingdom)[0];
        if (holder != null && Bloc(empire, holder).Contains(owner) || !owner.HasRulerPerson()) return;
        PersonView ruler = owner.RulerPerson();
        Seize(empire, owner, Rules.authority_contest);
        Say(empire, ruler, owner, "hegemon_capture_history", true, place.GetCityName(), ruler.Name, owner.GetKingdomName(), empire.EmperorPerson.Name);
    }

    // 争奉打赢了：天子还没落到手里的，要有路去迎(自己、对方、朝廷、无主之地走得通)
    private static bool WonOver(Empire empire, Kingdom victor, Kingdom loser)
    {
        List<Kingdom> bloc = Bloc(empire, victor);
        if (CourtCity(empire)?.kingdom is Kingdom keeper && bloc.Contains(keeper)) return true;
        IEnumerable<Kingdom> open = Alive(loser) && loser.GetEmpire() == empire ? bloc.Concat(Bloc(empire, loser)) : bloc;
        return MonthsTo(empire, victor, open) <= Rules.escort_months;
    }

    // 投奔谁：走得到(只经过本朝的地与无主之地)的里头，国力按路程折下来最大的。没有为空
    private static Kingdom Refuge(Empire empire, IEnumerable<(Kingdom seat, List<Kingdom> bloc, double power)> choices)
    {
        TileZone from = Whereabouts(empire);
        if (from == null) return null;
        Survey survey = Survey.Of(from, empire.CoreKingdom, zone => Open(empire, zone) ? 1f : 0f, Zones(Rules.escort_months));
        Kingdom best = null;
        double most = 0d;
        foreach (var entry in choices)
        {
            float zones = survey.To(entry.seat.capital?.getTile()?.zone);
            if (float.IsInfinity(zones)) continue;
            double reach = Rules.Reach(entry.power, Rules.JourneyMonths(zones));
            if (reach <= most) continue;
            most = reach;
            best = entry.seat;
        }
        return best;
    }

    // 天子上路去投 host。路上没人挟制，走到了才归他
    private static void Fly(Empire empire, Kingdom host, long fled)
    {
        empire.data.hegemon_host_id = host.id;
        empire.data.hegemon_fled_id = fled;
        Escort(empire);
    }

    #endregion

    #region 半路

    // 走进一块新地：驻地跟着换，再看有没有人动手。改了归属、另起行程的返回 true
    internal static bool Passing(Empire empire, TileZone zone)
    {
        if (!Active(empire) || !empire.HasEmperorPerson()) return false;
        City here = zone?.city;
        if (Usable(here) && here.kingdom?.GetEmpire() == empire && here.data.id != empire.data.hegemon_seat_city)
        {
            empire.data.hegemon_seat_city = here.data.id;
            Register(empire, here, here);
        }
        return Waylay(empire, zone, Usable(here) ? here.kingdom : null);
    }

    private static bool Waylay(Empire empire, TileZone zone, Kingdom land)
    {
        Kingdom core = empire.CoreKingdom, holder = HolderOf(empire), host = HostOf(empire), keeper = holder ?? host;
        List<Kingdom> guards = keeper == null ? new List<Kingdom> { core } : Bloc(empire, keeper);
        // 出奔的护驾只有投奔那一镇派来的人
        double guard = Power(guards) * (holder == null && host != null ? Rules.flight_guard : 1f);
        if (!Met.TryGetValue(empire.id, out HashSet<long> met)) Met[empire.id] = met = new HashSet<long>();
        // 朝廷夺还：还有自己的都城可回，走在朝廷的地界里、禁军够得着
        if (holder != null && Usable(core.capital) && core.capital.kingdom == core && !empire.data.hegemon_restored &&
            Present(zone, land, new List<Kingdom> { core }, out bool army) && met.Add(core.id) &&
            UnityEngine.Random.value < Rules.WaylayChance(core.GetNationalPower(), guard,
                Rules.rescue_chance * (0.5f + Math.Max(0f, empire.data.hegemon_throne) / 100f), army))
        {
            string name = holder.RulerPerson().Name, at = PlaceName(empire, zone);
            Release(empire);
            AddThrone(empire, Rules.throne_gain);
            Say(empire, empire.EmperorPerson, core, "hegemon_rescue_history", true, at, name, empire.EmperorPerson.Name);
            Escort(empire);
            return true;
        }
        foreach (var (seat, bloc, power) in Blocs(empire))
        {
            if (guards.Contains(seat) || !Present(zone, land, bloc, out army) || !seat.RulerPerson().Adult) continue;
            bool chasing = holder == null && host != null && bloc.Any(member => member.id == empire.data.hegemon_fled_id);
            // 与护驾的(没有护驾的看朝廷)交好、又没在打仗的，放他过去
            Kingdom toward = keeper ?? core;
            if (!chasing && Friendly(seat, toward) && !bloc.Any(member => member.isInWarWith(toward)) || !met.Add(seat.id)) continue;
            if (UnityEngine.Random.value >= Rules.WaylayChance(power, guard, chasing ? Rules.pursue_chance : Rules.waylay_chance, army)) continue;
            PersonView ruler = seat.RulerPerson();
            string at = PlaceName(empire, zone), key = chasing ? "hegemon_pursue_history" : holder != null ? "hegemon_waylay_history" : "hegemon_detain_history";
            string before = keeper?.RulerPerson().Name ?? "";
            Seize(empire, seat, Rules.authority_enter);
            Say(empire, ruler, seat, key, true, ruler.Name, seat.GetKingdomName(), at, empire.EmperorPerson.Name, before);
            return true;
        }
        return false;
    }

    // 这一方在不在跟前：地是他的，或有兵在附近几块地里(army)
    private static bool Present(TileZone zone, Kingdom land, List<Kingdom> bloc, out bool army)
    {
        army = bloc.Any(member => CorpsSystem.Of(member).Any(corps => !corps.militia && !corps.embarked &&
                                                                      CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), zone) <= Rules.waylay_range));
        return army || land != null && bloc.Contains(land);
    }

    private static string PlaceName(Empire empire, TileZone zone) => (Usable(zone?.city) ? zone.city : CourtCity(empire))?.GetCityName() ?? "";

    // 皇帝标记悬停、手机近况：在路上时往哪去、还要几个月；不在路上为空
    public static string RoadText(Empire empire)
    {
        if (!EmperorTourSystem.OnRoad(empire)) return null;
        string to = SeatOf(empire)?.GetCityName() ?? "";
        int months = Math.Max(1, EmperorTourSystem.MonthsLeft(empire));
        if (HostOf(empire) is Kingdom host) return Text("emperor_tip_state_flight", to, host.RulerPerson().Name, months);
        return HolderOf(empire) is Kingdom holder && !empire.data.hegemon_restored
            ? Text("emperor_tip_state_escort", holder.RulerPerson().Name, to, months)
            : Text("emperor_tip_state_home", to, months);
    }

    #endregion

    #region 路

    // 几个月的路折成官道多少块
    private static float Zones(int months) => months / Rules.JourneyMonths(1f);

    // 无主、本朝的地
    private static bool Open(Empire empire, TileZone zone)
    {
        Kingdom owner = FrontSystem.Controller(zone);
        return Ownerless(owner) || owner.GetEmpire() == empire;
    }

    private static bool Ownerless(Kingdom owner) => owner?.data == null || owner.wild || owner.isNeutral();

    // 这一镇从天子眼下的位置迎驾回都城要几个月，只走 open 各国、朝廷与无主的地；走不通为无穷大
    private static float MonthsTo(Empire empire, Kingdom seat, IEnumerable<Kingdom> open)
    {
        TileZone from = Whereabouts(empire), to = seat.capital?.getTile()?.zone;
        if (from == null || to == null) return float.PositiveInfinity;
        var ours = new HashSet<Kingdom>(open) { empire.CoreKingdom };
        float zones = Survey.Of(from, seat, zone => FrontSystem.Controller(zone) is var owner && (Ownerless(owner) || ours.Contains(owner)) ? 1f : 0f,
            Zones(Rules.escort_months), to).To(to);
        return float.IsInfinity(zones) ? zones : Rules.JourneyMonths(zones);
    }

    // 迁驾走哪条路(见 EmperorTourSystem.Next)：官道为先，尽量走自己人的地界，借道别镇、外国的按几倍远算。走不通为空
    internal static List<int> RouteFor(Empire empire, TileZone from, TileZone to)
    {
        Kingdom keeper = HolderOf(empire) ?? HostOf(empire) ?? empire.CoreKingdom;
        var ours = new HashSet<Kingdom>(IsLord(keeper) ? Bloc(empire, keeper) : new List<Kingdom>()) { empire.CoreKingdom };
        return Survey.Of(from, keeper, zone => FrontSystem.Controller(zone) is var owner && (Ownerless(owner) || ours.Contains(owner)) ? 1f
            : owner.GetEmpire() == empire ? OthersToll : ForeignToll, float.PositiveInfinity, to).Path(to) ?? CorpsSystem.PathFor(from, to);
    }

    // 从一块地走到各处多远(折成官道的块数)。不下海、不翻高山，side 过不去的无人区不进；toll 是这块地按几倍算，0 不让走
    private sealed class Survey
    {
        private readonly Dictionary<int, float> _cost = new();
        private readonly Dictionary<int, int> _back = new();
        private readonly HashSet<int> _done = new();

        public static Survey Of(TileZone from, Kingdom side, Func<TileZone, float> toll, float limit, TileZone goal = null)
        {
            var survey = new Survey();
            var heap = new MinHeap<TileZone>();
            survey._cost[from.id] = 0f;
            heap.Push(0f, from);
            float rough = Rules.RoughZone;
            while (heap.Count > 0)
            {
                TileZone zone = heap.Pop().item;
                if (!survey._done.Add(zone.id)) continue;
                if (zone == goal) break;
                // 迈出这一块要多久看脚下有没有路(同 EmperorTourSystem.Journey)
                float step = RoadNetwork.IsRoad(zone) ? 1f : rough, here = survey._cost[zone.id];
                foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
                {
                    if (next == null || next.world_edge || survey._done.Contains(next.id) || TerrainSystem.Impassable(next) || SeaRegionSystem.IsSea(next) ||
                        !TerrainSystem.Crossable(zone, next) || !WildernessPassage.Passable(next, side)) continue;
                    float share = toll(next);
                    if (share <= 0f) continue;
                    // 斜着走也是一块；一样远的先走直的，免得路线来回折
                    float total = here + step * share * (next.x != zone.x && next.y != zone.y ? 1.01f : 1f);
                    if (total > limit || survey._cost.TryGetValue(next.id, out float known) && known <= total) continue;
                    survey._cost[next.id] = total;
                    survey._back[next.id] = zone.id;
                    heap.Push(total, next);
                }
            }
            return survey;
        }

        public float To(TileZone zone) => zone != null && _done.Contains(zone.id) ? _cost[zone.id] : float.PositiveInfinity;

        public List<int> Path(TileZone zone)
        {
            if (float.IsInfinity(To(zone))) return null;
            var path = new List<int> { zone.id };
            for (int id = zone.id; _back.TryGetValue(id, out int back); id = back) path.Add(back);
            path.Reverse();
            return path;
        }
    }

    #endregion
}
