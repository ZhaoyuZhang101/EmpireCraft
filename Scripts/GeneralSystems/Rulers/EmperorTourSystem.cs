using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 皇帝出行(纯净地图模式，皇帝标记见 EmperorMarkerRenderer)：皇帝的实体留在原地，地图上的皇帝标记像兵牌一样单独走——
//   · 微服私访：太平年间，皇帝离京去本国的另一座城(三十块地以内)，住三个月再回銮；
//   · 出访交流：去同一帝国的成员国都城，住两个月再回；
//   · 御驾亲征：打仗时随本国兵力最强的一支进攻的军出征，跟着这支军走；仗打完、这支军没了或亲征满三年就回銮；
//   · 每月按机会决定是否出行，两次出行至少隔三年；明君、暴君更常出巡亲征，庸弱、昏聩之君少出门；成年才出行；
//   · 走路：每个世界秒在路上走 0.2 块地(一月一块)，路外减半，按军团的寻路走(优先走路，见 CorpsSystem.PathFor)。
//     按实际过去的世界秒算(以前一轮只算一秒，画面慢的时候一轮过去好几秒，越卡走得越慢)；走不通的也一块块过去，不跳到终点；
//   · 出发时记入史书；换了皇帝(驾崩、废立)行程作罢，标记回到新君所在的城；
//   · 霸府时局里天子被挟往别处、奉还旧都、出奔投人(用户 2026-12-21 "天子是瞬移过去的"，见 HegemonCourt.Journey)也走这一套，
//     路线与快慢由那边定。这两种不分模式都走，皇帝死在路上的由新君接着走；
//   · 就食：漕运断了、京师连月缺粮，天子带朝廷去存粮多的直辖大城(见 GrainRoute)，京师粮路通了再回銮。也不分模式。
// 行程存在帝国存档里(EmpireData.tour_*)。
public static class EmperorTourSystem
{
    private const float ZonesPerSecond = 0.2f, OffRoadShare = 0.5f;
    private const float CooldownYears = 3f, MaxCampaignYears = 3f;
    // 每月出行的机会
    private const float CampaignChance = 0.02f, TourChance = 0.01f, VisitChance = 0.006f;
    private const int TourStayMonths = 3, VisitStayMonths = 2, TourMaxZones = 30;
    // 两轮之间至多补走几秒的路(读档、换世界不算)
    private const float MaxStepSeconds = 20f;

    // Escorted：被人挟着走、奉还旧都；Flight：天子自己出奔；Forage：就食
    public const string Tour = "tour", Visit = "visit", Campaign = "campaign", Escorted = "escort", Flight = "flight", Forage = "forage";

    private static readonly Dictionary<long, (int target, List<int> path)> Paths = new();
    private static readonly Dictionary<long, float> Progress = new();
    private static double _lastSecond = -1d, _lastMonth = -1d;
    private static object _world;

    public static void Tick()
    {
        if (ModClass.EMPIRE_MANAGER == null || World.world == null) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            Paths.Clear();
            Progress.Clear();
            _lastSecond = _lastMonth = -1d;
        }
        double now = World.world.getCurWorldTime();
        bool month = _lastMonth < 0d || now < _lastMonth || Date.getMonthsSince(_lastMonth) >= 1;
        bool second = _lastSecond < 0d || now < _lastSecond || now - _lastSecond >= 1d;
        if (!month && !second) return;
        float seconds = !second ? 0f : _lastSecond < 0d || now < _lastSecond ? 1f : Mathf.Min(MaxStepSeconds, (float)(now - _lastSecond));
        if (month) _lastMonth = now;
        if (second) _lastSecond = now;
        // 出巡亲征只在纯净地图；迁驾、出奔不分模式
        bool touring = PureMapMode.Enabled;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (!touring && !OnRoad(empire) && empire.data?.tour_kind != Forage) continue;
            try { Update(empire, month, seconds, now); }
            catch (Exception exception)
            {
                NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][皇帝出行] 结算失败: {exception.Message}");
            }
        }
    }

    // 皇帝出行在外时所在的地块(在宫里返回 null，标记画在城上)
    public static TileZone Away(Empire empire) =>
        empire?.data == null || string.IsNullOrEmpty(empire.data.tour_kind) ? null : CorpsSystem.ZoneById(empire.data.tour_zone);

    // 天子正被挟往别处、还都或出奔
    public static bool OnRoad(Empire empire) => empire?.data?.tour_kind is Escorted or Flight;

    // 迁驾：从眼下的位置(在外的从所在地块，在城里的从 from)往 to 走。已在路上的就地改道。没有起点的返回 false
    internal static bool Travel(Empire empire, string kind, City from, City to)
    {
        TileZone at = Away(empire) ?? from?.getTile()?.zone;
        if (at == null || to?.data == null) return false;
        Start(empire, empire.EmperorPerson, at, kind, to.data.id, -1L);
        return true;
    }

    // 就食：从宫里沿粮能走的路去 to，住到京师粮路通了再回(见 GrainRoute)。出不了门、已在外头的返回 false
    internal static bool GoForage(Empire empire, City to)
    {
        var data = empire?.data;
        PersonView emperor = empire?.EmperorPerson ?? default;
        if (data == null || !string.IsNullOrEmpty(data.tour_kind) || !emperor.Alive || to?.data == null || to.isRekt()) return false;
        TileZone home = Home(empire)?.getTile()?.zone;
        if (home == null || to.getTile()?.zone == home) return false;
        Start(empire, emperor, home, Forage, to.data.id, -1L);
        Record(empire, emperor, "emperor_forage_history", to.GetCityName());
        return true;
    }

    // 藩国国君入京述职(见 VassalCourt)：只画行程，走法同出访；史书由那边记。不在同一块陆地的不画
    internal static bool GoAudience(Empire court, City to)
    {
        var data = court?.data;
        PersonView ruler = court?.EmperorPerson ?? default;
        TileZone home = Home(court)?.getTile()?.zone, seat = to?.getTile()?.zone;
        if (!PureMapMode.Enabled || data == null || !string.IsNullOrEmpty(data.tour_kind) || !ruler.Alive || home == null || seat == null ||
            home == seat || !CorpsSystem.SameLand(home, seat)) return false;
        Start(court, ruler, home, Visit, to.data.id, -1L);
        return true;
    }

    // 还要走几个月；不在外头、没有去处的给 -1
    public static int MonthsLeft(Empire empire)
    {
        TileZone here = Away(empire);
        if (here == null || !OnRoad(empire)) return -1;
        TileZone target = HegemonCourt.SeatOf(empire)?.getTile()?.zone;
        if (target == null) return -1;
        // 刚起程、改道的还没找路：先找好，按真要走的路估
        if (here != target) Next(empire, here, target);
        float pace = Pace(empire, out float rough), left = 0f;
        if (Paths.TryGetValue(empire.data.id, out var cached) && cached.target == target.id && cached.path?.Count > 1 && cached.path[0] == here.id)
        {
            // 一块地走多久看脚下有没有路(见 Move)
            for (int i = 0; i < cached.path.Count - 1; i++) left += RoadNetwork.IsRoad(CorpsSystem.ZoneById(cached.path[i])) ? 1f : 1f / rough;
            Progress.TryGetValue(empire.data.id, out float progress);
            left -= progress;
        }
        else left = CorpsSystem.ZoneDistance(here, target) / rough;
        return Mathf.Max(1, Mathf.CeilToInt(left / (pace * WorldPace.MonthSeconds)));
    }

    private static float Pace(Empire empire, out float rough)
    {
        bool road = OnRoad(empire);
        rough = road ? 1f / HegemonRules.Config.RoughZone : OffRoadShare;
        return road ? Mathf.Max(0.01f, HegemonRules.Config.journey_pace) : ZonesPerSecond;
    }

    // 画皇帝标记用：出行途中按进度画在所在地块与路线上下一块之间(一块地要走好几秒，只在换地块时跳一下会一卡一卡的)；
    // 在宫里返回 null(画在城上)
    public static Vector3? DrawPosition(Empire empire)
    {
        TileZone zone = Away(empire);
        if (zone?.centerTile == null) return null;
        Vector3 here = zone.centerTile.posV;
        long id = empire.data.id;
        if (!Paths.TryGetValue(id, out var cached) || cached.path == null || cached.path.Count < 2 || cached.path[0] != zone.id)
            return here;
        TileZone next = CorpsSystem.ZoneById(cached.path[1]);
        if (next?.centerTile == null) return here;
        Progress.TryGetValue(id, out float progress);
        return Vector3.Lerp(here, next.centerTile.posV, Mathf.Clamp01(progress));
    }

    public static City Home(Empire empire)
    {
        // 霸府时局里天子驻在哪座城(见 HegemonCourt.CourtCity)
        if (HegemonCourt.Figurehead(empire)) return HegemonCourt.CourtCity(empire);
        City seat = empire == null ? null : empire.EmperorPerson.City;
        // 住的那座城已经丢给别朝的，回本朝都城
        return seat?.data != null && !seat.isRekt() && seat.kingdom?.GetEmpire() == empire ? seat : empire?.CoreKingdom?.capital;
    }

    private static void Update(Empire empire, bool month, float seconds, double now)
    {
        var data = empire?.data;
        if (data == null) return;
        // 皇帝按人认(纯数据皇帝没有实体也照常出巡：走的本来就只是地图上的标记，见 KingdomRulers)
        PersonView emperor = empire.EmperorPerson;
        // 迁驾路上驾崩、换了君主的：时局还在就停着等新君，由他接着走
        bool relay = OnRoad(empire) && HegemonCourt.Active(empire) && !empire.isRekt() && !RepublicSystem.IsRepublic(empire);
        if (relay && !emperor.Alive) return;
        if (!emperor.Alive || RepublicSystem.IsRepublic(empire))
        {
            Clear(empire, false);
            return;
        }
        if (!string.IsNullOrEmpty(data.tour_kind) && !RulerKeys.Is(empire.CoreKingdom, emperor, data.tour_emperor))
        {
            if (relay) data.tour_emperor = RulerKeys.Of(empire.CoreKingdom, emperor);
            else Clear(empire, false);
        }
        if (OnRoad(empire))
        {
            if (seconds > 0f) Journey(empire, seconds);
            return;
        }
        TileZone home = Home(empire)?.getTile()?.zone;
        if (home == null) return;
        if (string.IsNullOrEmpty(data.tour_kind))
        {
            if (month) TryDepart(empire, emperor, home);
            return;
        }
        if (month) CheckStay(empire, now);
        if (seconds > 0f) Move(empire, home, now, seconds);
    }

    // 迁驾、出奔：去处随时局变(见 HegemonCourt.SeatOf)，每进一块新地问一回有没有人截驾(见 HegemonCourt.Passing)
    private static void Journey(Empire empire, float seconds)
    {
        var data = empire.data;
        City seat = HegemonCourt.SeatOf(empire);
        TileZone target = seat?.getTile()?.zone;
        if (target == null)
        {
            Clear(empire, false);
            return;
        }
        data.tour_city = seat.data.id;
        TileZone current = CorpsSystem.ZoneById(data.tour_zone) ?? target;
        long id = data.id;
        Progress.TryGetValue(id, out float progress);
        float pace = Pace(empire, out float rough);
        while (current != target)
        {
            float speed = pace * (RoadNetwork.IsRoad(current) ? 1f : rough), need = (1f - progress) / speed;
            // 先认好下一块：没走到头的这几秒，标记也往前滑
            TileZone next = Next(empire, current, target);
            if (seconds < need)
            {
                Progress[id] = progress + seconds * speed;
                return;
            }
            seconds -= need;
            progress = 0f;
            current = Advance(id, next);
            data.tour_zone = current.id;
            Progress[id] = 0f;
            // 被截住、夺回：那边已另起行程
            if (HegemonCourt.Passing(empire, current)) return;
        }
        Clear(empire, false);
        HegemonCourt.Arrived(empire, seat);
    }

    private static void TryDepart(Empire empire, PersonView emperor, TileZone home)
    {
        var data = empire.data;
        // 被人挟制着，出不了门
        if (HegemonCourt.Held(empire)) return;
        if (RulerQualitySystem.IsMinor(emperor) || data.tour_last >= 0d && Date.getYearsSince(data.tour_last) < CooldownYears) return;
        Kingdom core = empire.CoreKingdom;
        if (core?.data == null) return;
        float mood = RulerQualitySystem.Of(emperor) switch
        {
            RulerQualitySystem.Grade.Wise => 1.5f,
            RulerQualitySystem.Grade.Tyrant => 1.3f,
            RulerQualitySystem.Grade.Weak => 0.4f,
            RulerQualitySystem.Grade.Fatuous => 0.6f,
            RulerQualitySystem.Grade.Dissolute => 0.8f,
            _ => 1f
        };
        if (CorpsSystem.IsAtWar(core))
        {
            if (UnityEngine.Random.value >= CampaignChance * mood) return;
            CorpsData corps = CorpsSystem.Of(core)
                .Where(item => item.task == "attack" && !item.embarked && CorpsSystem.SameLand(home, CorpsSystem.Zone(item)))
                .OrderByDescending(item => item.strength).FirstOrDefault();
            if (corps == null) return;
            Start(empire, emperor, home, Campaign, -1L, corps.id);
            Record(empire, emperor, "emperor_campaign_history", CorpsSystem.Name(corps));
            return;
        }
        float roll = UnityEngine.Random.value;
        if (roll < TourChance * mood)
        {
            City city = core.cities?.Where(item => item?.data != null && !item.isRekt() && item.getTile()?.zone is { } zone &&
                                                   zone != home && CorpsSystem.ZoneDistance(zone, home) <= TourMaxZones &&
                                                   CorpsSystem.SameLand(zone, home)).ToList() is { Count: > 0 } cities
                ? cities[UnityEngine.Random.Range(0, cities.Count)]
                : null;
            if (city == null) return;
            Start(empire, emperor, home, Tour, city.data.id, -1L);
            Record(empire, emperor, "emperor_tour_history", city.GetCityName());
        }
        else if (roll < (TourChance + VisitChance) * mood)
        {
            List<Kingdom> members = World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() &&
                kingdom != core && kingdom.GetEmpire() == empire && kingdom.capital?.getTile()?.zone is { } zone &&
                CorpsSystem.SameLand(zone, home)).ToList();
            if (members.Count == 0) return;
            Kingdom host = members[UnityEngine.Random.Range(0, members.Count)];
            Start(empire, emperor, home, Visit, host.capital.data.id, -1L);
            Record(empire, emperor, "emperor_visit_history", host.data.name);
        }
    }

    private static void Start(Empire empire, PersonView emperor, TileZone home, string kind, long city, long corps)
    {
        var data = empire.data;
        data.tour_kind = kind;
        data.tour_zone = home.id;
        data.tour_city = city;
        data.tour_corps = corps;
        data.tour_since = World.world.getCurWorldTime();
        data.tour_arrived = -1d;
        data.tour_returning = false;
        data.tour_emperor = RulerKeys.Of(empire.CoreKingdom, emperor);
        Paths.Remove(empire.data.id);
        Progress.Remove(empire.data.id);
    }

    private static void Record(Empire empire, PersonView emperor, string key, string where)
    {
        string text = string.Format(LM.Get(key), emperor.Name, where);
        empire.RecordHistory(directContent: text, actorId: emperor.Id);
    }

    // 住满了、仗打完了、随驾的军没了：回銮
    private static void CheckStay(Empire empire, double now)
    {
        var data = empire.data;
        if (data.tour_returning) return;
        if (data.tour_kind == Forage)
        {
            if (data.tour_arrived >= 0d && GrainRoute.MayReturn(empire)) data.tour_returning = true;
            return;
        }
        if (data.tour_kind == Campaign)
        {
            Kingdom core = empire.CoreKingdom;
            if (!CorpsSystem.IsAtWar(core) || CorpsSystem.Find(core, data.tour_corps) == null ||
                Date.getYearsSince(data.tour_since) >= MaxCampaignYears)
                data.tour_returning = true;
            return;
        }
        int stay = data.tour_kind == Visit ? VisitStayMonths : TourStayMonths;
        if (data.tour_arrived >= 0d && Date.getMonthsSince(data.tour_arrived) >= stay) data.tour_returning = true;
    }

    private static TileZone Target(Empire empire, TileZone home)
    {
        var data = empire.data;
        if (data.tour_returning) return home;
        if (data.tour_kind == Campaign) return CorpsSystem.Zone(CorpsSystem.Find(empire.CoreKingdom, data.tour_corps));
        City city = World.world.cities.get(data.tour_city);
        return city?.data != null && !city.isRekt() ? city.getTile()?.zone : null;
    }

    private static void Move(Empire empire, TileZone home, double now, float seconds)
    {
        var data = empire.data;
        TileZone current = CorpsSystem.ZoneById(data.tour_zone) ?? home;
        TileZone target = Target(empire, home);
        if (target == null)
        {
            data.tour_returning = true;
            target = home;
        }
        if (current == target)
        {
            if (data.tour_returning) Clear(empire, true);
            else if (data.tour_arrived < 0d) data.tour_arrived = now;
            return;
        }
        long id = data.id;
        Progress.TryGetValue(id, out float progress);
        progress += ZonesPerSecond * seconds * (RoadNetwork.IsRoad(current) ? 1f : OffRoadShare);
        while (progress >= 1f && current != target)
        {
            progress -= 1f;
            current = Advance(id, Next(empire, current, target));
        }
        Progress[id] = Mathf.Min(progress, 1f);
        data.tour_zone = current.id;
    }

    // 路线上的下一块；路线没有、过时了就另找
    private static TileZone Next(Empire empire, TileZone current, TileZone target)
    {
        long id = empire.data.id;
        if (!Paths.TryGetValue(id, out var cached) || cached.target != target.id || cached.path == null ||
            cached.path.Count < 2 || cached.path[0] != current.id)
        {
            List<int> path = OnRoad(empire) ? HegemonCourt.RouteFor(empire, current, target)
                : empire.data.tour_kind == Forage ? GrainRoute.PathFor(empire, current, target) : CorpsSystem.PathFor(current, target);
            // 没有陆路(隔海等)：直着一块块过去。以前直接跳到终点
            if (path == null || path.Count < 2 || path[0] != current.id) path = Straight(current, target);
            cached = (target.id, path);
            Paths[id] = cached;
        }
        return CorpsSystem.ZoneById(cached.path[1]) ?? target;
    }

    private static TileZone Advance(long id, TileZone next)
    {
        if (Paths.TryGetValue(id, out var cached) && cached.path?.Count > 1) cached.path.RemoveAt(0);
        return next;
    }

    private static List<int> Straight(TileZone from, TileZone to)
    {
        var path = new List<int> { from.id };
        int steps = Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y));
        for (int i = 1; i < steps; i++)
        {
            float share = i / (float)steps;
            TileZone zone = World.world.zone_calculator.getZone(Mathf.RoundToInt(Mathf.Lerp(from.x, to.x, share)), Mathf.RoundToInt(Mathf.Lerp(from.y, to.y, share)));
            if (zone != null && zone.id != path[path.Count - 1]) path.Add(zone.id);
        }
        path.Add(to.id);
        return path;
    }

    private static void Clear(Empire empire, bool arrived)
    {
        var data = empire?.data;
        if (data == null || string.IsNullOrEmpty(data.tour_kind)) return;
        data.tour_kind = "";
        data.tour_zone = -1;
        data.tour_city = -1L;
        data.tour_corps = -1L;
        data.tour_returning = false;
        if (arrived) data.tour_last = World.world.getCurWorldTime();
        Paths.Remove(data.id);
        Progress.Remove(data.id);
    }
}
