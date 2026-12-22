using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 粮道画在地图上、写进提示(只给界面用)：照月结找补给线的同一套走法(见 SupplyLine)把路线取出来，不改各军的补给
public static partial class LogisticsSystem
{
    public sealed class SupplyRoute
    {
        // 从起运的城(海外的是卸粮的岸边)到军所在的地块
        public readonly List<TileZone> Zones = new();
        // 起运的城；从海上卸粮的没有
        public City Source;
        // 断了的：从第几块起过不去；没断为 -1
        public int CutAt = -1;
        public int At;
        public bool Cut;
        public float Time;
    }

    private const float RouteSeconds = 4f;
    private const int MostRoutes = 512;
    private static readonly Dictionary<long, SupplyRoute> Routes = new();

    public static void ResetRoutes() => Routes.Clear();

    // 这支军的粮道；在船上、就在自己城里的没有。几秒(真实时间)内用上回找的；fresh 为假时没找过的也不找，给 null
    public static SupplyRoute Route(Kingdom kingdom, CorpsData corps, bool fresh, out bool searched)
    {
        searched = false;
        if (kingdom?.data == null || corps == null || corps.embarked || CorpsSystem.Zone(corps) is not { } zone) return null;
        bool cut = corps.supply <= 0f;
        float now = Time.unscaledTime;
        if (Routes.TryGetValue(corps.id, out SupplyRoute known) && known.At == zone.id && known.Cut == cut && now >= known.Time && now - known.Time < RouteSeconds)
            return known.Zones.Count < 2 ? null : known;
        if (!fresh) return known == null || known.Zones.Count < 2 ? null : known;
        searched = true;
        if (Routes.Count >= MostRoutes) Routes.Clear();
        SupplyRoute route = Trace(kingdom, corps, zone, cut);
        route.At = zone.id;
        route.Cut = cut;
        route.Time = now;
        Routes[corps.id] = route;
        return route.Zones.Count < 2 ? null : route;
    }

    private static SupplyRoute Trace(Kingdom kingdom, CorpsData corps, TileZone zone, bool cut)
    {
        var route = new SupplyRoute();
        City home = CorpsSystem.Home(corps);
        Dictionary<int, int> sea = home != null && !CorpsSystem.SameLand(zone, home.getTile()?.zone) ? SeaLanding.Reachable(kingdom) : null;
        // 敌友按这一国现查，用完清掉，不留给月结
        Relations.Clear();
        _tracing = true;
        try
        {
            SupplyLine(kingdom, zone, sea, NavySystem.MaxRange(kingdom));
            // 正经的路找不到：当敌军占着的地也走得过去再找一条，看断在哪里
            bool blocked = _origin == null;
            if (blocked)
            {
                _throughEnemy = true;
                SupplyLine(kingdom, zone, sea, NavySystem.MaxRange(kingdom));
            }
            if (_origin == null || _origin == zone) return route;
            for (TileZone step = _origin; step != null && route.Zones.Count <= MaxSupplyDepth + 1; step = CorpsSystem.ZoneById(_from[step.id]))
            {
                route.Zones.Add(step);
                if (step == zone) break;
            }
            City city = _origin.city;
            if (city?.data != null && !city.isRekt() && city.getTile()?.zone == _origin) route.Source = city;
            if (blocked)
                for (int i = 1; i < route.Zones.Count && route.CutAt < 0; i++)
                    if (Relation(kingdom, FrontSystem.Controller(route.Zones[i])) == RelationHostile) route.CutAt = i;
            // 月结时断了、眼下又通了的：下回月结才接上，先当断在军前
            if (cut && route.CutAt < 0) route.CutAt = route.Zones.Count - 1;
            return route;
        }
        finally
        {
            _tracing = _throughEnemy = false;
            Relations.Clear();
        }
    }
}
