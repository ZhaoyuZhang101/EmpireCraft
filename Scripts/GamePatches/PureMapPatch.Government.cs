using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 现代国家的都城(用户 2026-12-08 看临高元老院的都城还是一座朱墙黄瓦的宫城："现代国家的话如果要保留古代建筑那么也应该是古迹，
// 像这种办公或者政府要单独建造")：
//   · 古迹：现代国家(ModernStability.IsModern)城里留着的宫城、王宫照原样画，只是褪了色(当文物保护起来)，标注改叫故宫、旧王宫；
//     教廷大教堂、清真寺、神庙这些宗教地标照旧；
//   · 政府大楼：现代国家的都城另占城心旁边一块地(没有宫城的就在城心)，画一座政府大楼——草坪里一栋石材平顶大楼，
//     正中高起一段、顶上一座铜绿穹顶，南面柱廊；楼前广场、旗杆挂国旗色的旗、两方水池，两侧一行树。新城区不往这块地上开发。
public partial class PureMapPatch
{
    private static readonly Color32 GovStone = Rgb(224, 218, 206), GovStoneDark = Rgb(186, 178, 164), GovRoof = Rgb(204, 200, 192),
        GovDome = Rgb(112, 164, 146), GovDomeLit = Rgb(158, 200, 182), GovColumn = Rgb(242, 238, 228), GovShade = Rgb(150, 142, 128),
        GovPaving = Rgb(212, 206, 194), GovLawn = Rgb(150, 188, 116), GovLawnDark = Rgb(136, 174, 104), GovPole = Rgb(70, 70, 76);

    // 现代国家城里的古迹：宫城、王宫褪色的程度
    private const float HeritageFade = 0.42f;
    private static readonly Color32 HeritageWash = Rgb(206, 198, 184);

    private static bool ModernState(City city, bool camp) =>
        !camp && PeakReady(city) && ModernStability.IsModern(city.kingdom);

    // 地方定宫城的去留(用户 2026-12-08 "地方也可以决定拆除古迹还是保留")：头一回成了现代国家时按城编号定下来，记进存档；
    // 激进的革命理念(共产、无政府)一半会拆、法西斯三成，别的一成。城池全图里可以手动改(见 CityPlanEditing.ToggleHeritage)
    private static int DecideHeritage(City city)
    {
        PartyIdeology ideology = IdeologyFamilies.StateIdeology(city.kingdom);
        float raze = ideology is PartyIdeology.Communism or PartyIdeology.Anarchism ? 0.5f : ideology == PartyIdeology.Fascism ? 0.3f : 0.1f;
        return Hash01(city.data.id * 7349L + 11L) < raze ? 2 : 1;
    }

    // 城池全图里能不能改宫城去留：只看是不是现代国家(见 CityPlanEditing.ToggleHeritage)
    internal static bool ModernStateCity(City city) => city?.kingdom != null && ModernStability.IsModern(city.kingdom);

    // 政府大楼占哪块地：没有宫城就在城心；有宫城在城心南、东、西、北挨着的一块建成地块，都没建成就挑一块本城的地并进城区
    private static int GovernmentZone(City city, CityPlan plan, TileZone center)
    {
        if (plan.landmark.Count == 0 || !plan.landmark.Contains(center.id)) return center.id;
        TileZone pick = null;
        foreach ((int dx, int dy) in new[] { (0, -1), (1, 0), (-1, 0), (0, 1), (1, -1), (-1, -1), (1, 1), (-1, 1) })
        {
            TileZone zone = World.world.zone_calculator.getZone(center.x + dx, center.y + dy);
            if (zone == null || zone.city != city || plan.landmark.Contains(zone.id)) continue;
            if (plan.built.Contains(zone.id)) return zone.id;
            if (pick == null && zone.centerTile?.Type != null && !zone.centerTile.Type.liquid) pick = zone;
        }
        if (pick == null) return -1;
        plan.built.Add(pick.id);
        return pick.id;
    }

    // 褪色(古迹)
    private static Color32 Faded(Color32 color)
    {
        int gray = (color.r * 30 + color.g * 59 + color.b * 11) / 100;
        var flat = new Color32((byte)gray, (byte)gray, (byte)gray, color.a);
        return Lerp(Lerp(color, flat, HeritageFade), HeritageWash, 0.12f);
    }

    // 精细图：宫城、王宫那几块地整片褪色(画完地标、城墙之前)
    private static void Heritage(Canvas c, CityPlan plan)
    {
        int size = Config.CITY_ZONE_SIZE, s = DetailScale;
        foreach (TileZone zone in c.City.zones)
        {
            if (zone == null || !plan.landmark.Contains(zone.id)) continue;
            int x0 = (zone.x * size - c.X0) * s, y0 = (zone.y * size - c.Y0) * s;
            for (int py = y0; py < y0 + size * s; py++)
            for (int px = x0; px < x0 + size * s; px++)
            {
                if (!c.In(px, py)) continue;
                byte kind = c.Kind(px, py);
                if (kind is KWater or KOff or KEmpty) continue;
                int i = py * c.PW + px;
                c.Pixels[i] = Faded(c.Pixels[i]);
            }
        }
    }

    // 粗图(一格一像素)：草坪、楼、正中高起一段、楼前广场与中路
    private static Color32 GovernmentCoarse(Color32 color, int lx, int ly)
    {
        if (lx == 0 || ly == 0 || lx == 7 || ly == 7) return Lerp(color, GovPaving, 0.8f);
        if (ly >= 4 && ly <= 6 && lx >= 1 && lx <= 6) return Lerp(color, lx is 3 or 4 ? GovDome : GovStone, 0.9f);
        if (lx is 3 or 4) return Lerp(color, GovPaving, 0.85f);
        return Lerp(color, (lx + ly) % 2 == 0 ? GovLawn : GovLawnDark, 0.85f);
    }

    // 精细图：一座政府大楼(见文件头)。u 从地块西沿往东数，v 从南沿往北数
    private static void DrawGovernment(Canvas c, CityPlan plan, Color32 tint)
    {
        TileZone zone = c.City.zones.FirstOrDefault(item => item != null && item.id == plan.government);
        if (zone == null) return;
        int size = Config.CITY_ZONE_SIZE, s = DetailScale, n = size * s;
        int x0 = (zone.x * size - c.X0) * s, y0 = (zone.y * size - c.Y0) * s;
        void Put(int u, int v, Color32 color, byte kind = KFixed)
        {
            if (u < 0 || v < 0 || u >= n || v >= n || !c.In(x0 + u, y0 + v)) return;
            WorldTile tile = c.Tile(x0 + u, y0 + v);
            if (tile?.Type == null || tile.Type.liquid) return;
            c.Put(x0 + u, y0 + v, Lerp(tint, color, 0.93f), kind);
        }
        void Box(int u0, int v0, int u1, int v1, Color32 color, byte kind = KFixed)
        {
            for (int v = v0; v <= v1; v++)
            for (int u = u0; u <= u1; u++)
                Put(u, v, color, kind);
        }
        int mid = n / 2;
        // 草坪(细细的修剪纹)、外圈人行道
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
            Put(u, v, u == 0 || v == 0 || u == n - 1 || v == n - 1 ? GovPaving : (u + v * 3) % 7 == 0 ? GovLawnDark : GovLawn, KPlaza);
        // 两侧一行树
        for (int v = 3; v < n - 3; v += 3)
        {
            Put(2, v, TreeDark, KPlaza);
            Put(n - 3, v, TreeDark, KPlaza);
        }
        // 楼前广场、南门进来的中路
        int plazaTop = n * 7 / 16;
        Box(mid - 7, 3, mid + 6, plazaTop, GovPaving, KPlaza);
        Box(mid - 2, 0, mid + 1, plazaTop, GovPaving, KPlaza);
        for (int u = mid - 7; u <= mid + 6; u += 2) Put(u, plazaTop, GovStoneDark, KPlaza);
        // 两方水池
        Box(mid - 6, 5, mid - 4, 7, PalaceWater, KPlaza);
        Box(mid + 3, 5, mid + 5, 7, PalaceWater, KPlaza);
        Put(mid - 6, 7, PalaceWaterLit, KPlaza);
        Put(mid + 3, 7, PalaceWaterLit, KPlaza);
        // 旗杆与国旗(国家主色)
        Color32 flag = c.City.kingdom?.getColor() is { } kc ? (Color32)kc.getColorMain() : Rgb(196, 52, 48);
        flag.a = 255;
        Box(mid, 8, mid, 13, GovPole, KPlaza);
        Box(mid + 1, 11, mid + 3, 13, flag, KPlaza);
        // 主楼：两翼石材平顶(女儿墙一圈深色)，正中高起一段
        int b0 = plazaTop + 2, b1 = n - 4, w0 = 4, w1 = n - 5;
        // 影子落在东南
        Box(w0 + 1, b0 - 1, w1 + 1, b0 - 1, GovShade, KPlaza);
        Box(w1 + 1, b0 - 1, w1 + 1, b1 - 1, GovShade, KPlaza);
        Box(w0, b0, w1, b1, GovRoof, KBuilding);
        for (int u = w0; u <= w1; u++)
        {
            Put(u, b0, GovStoneDark, KBuilding);
            Put(u, b1, GovStoneDark, KBuilding);
        }
        for (int v = b0; v <= b1; v++)
        {
            Put(w0, v, GovStoneDark, KBuilding);
            Put(w1, v, GovStoneDark, KBuilding);
        }
        // 两翼楼顶的天窗、设备
        for (int u = w0 + 3; u <= w1 - 3; u += 4)
            if (u < mid - 5 || u > mid + 4) Put(u, (b0 + b1) / 2, GovShade, KBuilding);
        // 正中高起一段(石材，南面伸出柱廊)
        int c0 = mid - 5, c1 = mid + 4;
        Box(c0 + 1, b0 - 3, c1 + 1, b0 - 3, GovShade, KPlaza);
        Box(c0, b0 - 2, c1, b1 + 1, GovStone, KBuilding);
        for (int u = c0; u <= c1; u += 2) Put(u, b0 - 2, GovColumn, KBuilding);
        for (int u = c0 + 1; u <= c1; u += 2) Put(u, b0 - 2, GovStoneDark, KBuilding);
        // 穹顶：铜绿，西北亮、东南暗
        int dcx = mid, dcy = (b0 + b1) / 2 + 1, r = Mathf.Max(3, (c1 - c0) / 2 - 1);
        for (int v = -r; v <= r; v++)
        for (int u = -r; u <= r; u++)
        {
            if (u * u + v * v > r * r) continue;
            Color32 tone = u - v < -r / 2 ? GovDomeLit : u - v > r ? Darker(GovDome, 0.8f) : GovDome;
            Put(dcx + u, dcy + v, tone, KBuilding);
        }
        Put(dcx, dcy, GovColumn, KBuilding);
        c.Labels.Add(new DetailLabel
        {
            Tile = c.TileAt(x0 + mid, y0 + (b0 + b1) / 2f), Icon = "government", Key = zone.id * 7919L + 17, Weight = n * n
        });
    }
}
