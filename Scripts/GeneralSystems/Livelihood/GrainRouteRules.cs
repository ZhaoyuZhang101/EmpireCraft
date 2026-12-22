using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 漕运(京师粮路)的数(见 GrainRoute)：根目录 GrainRouteRules.json。算法只认数，不碰世界对象
public sealed class GrainRouteRules
{
    public bool enabled = true;
    // 帝国至少几座城才有漕运(一两座城的小朝廷就地吃)
    public int min_cities = 4;
    // 每年漕额：京城户数的几成(百官、宫廷、禁军家眷)，外加每座听命中央的城几份(官俸)
    public float court_share = 0.3f, per_city = 2f;
    // 一个月至多从粮区的余粮里调几成(太平年间也不会把各地掏空)；一座城一个月至多出它余粮的几成、至多运漕额的几成(一条路运力有限)
    public float max_draw = 0.15f, city_draw = 0.5f, ship_share = 0.35f;
    // 存粮超过户数几倍的城才算有余粮
    public float cushion = 1.5f;
    // 路：路外一块折成官道几块；割据军府的地多走几倍、每经一镇截留几成；最远找多远(折成官道的块数)
    public float rough = 2f, garrison_toll = 1.5f, skim = 0.15f, reach = 400f;
    // 路上折损：每块几成，至多几成；到京至少剩几成
    public float loss_per_zone = 0.003f, loss_cap = 0.4f, arrive_floor = 0.1f;
    // 运不够时京城自己的存粮至多吃到剩户数的几倍
    public float keep = 0.5f;
    // 京师缺粮按月平滑：新的一个月占几成
    public float smooth = 0.5f;
    // 京师缺几成粮，禁军忠诚目标就降几成 × 这么多(见 PalaceArmySystem)
    public float palace_loyalty = 40f;
    // 缺粮到几成记"漕运断绝"，回到几成以下记"复通"
    public float cut_line = 0.3f, restore_line = 0.1f;
    // 就食：连着几个月缺粮几成以上；去的城离京至多多远(折成官道的块数)、存粮至少够朝廷吃几个月；
    // 回銮：京师粮路能运到几成、连着几个月；至多住几年
    public int forage_months = 2, return_months = 2, forage_years = 3;
    public float forage_hunger = 0.3f, forage_reach = 120f, forage_stock_months = 6f, return_share = 0.8f;

    public float Rough => Math.Max(1f, rough);

    // 一年的漕额
    public float Quota(float seatHouseholds, int directCities) =>
        Math.Max(0f, seatHouseholds * court_share + Math.Max(0, directCities) * per_city);

    // 运到京城还剩几成：路程折损与沿途截留
    public float Arrive(float cost, int garrisons)
    {
        float loss = Math.Min(loss_cap, Math.Max(0f, cost) * loss_per_zone);
        float kept = (float)Math.Pow(1f - Clamp01(skim), Math.Max(0, garrisons));
        return Math.Max(arrive_floor, (1f - loss) * kept);
    }

    // 平滑后的缺粮
    public float Smooth(float old, float now, int months) =>
        Clamp01(old + (Clamp01(now) - Clamp01(old)) * (1f - (float)Math.Pow(1f - Clamp01(smooth), Math.Max(1, months))));

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    public const string FileName = "GrainRouteRules.json";
    private static GrainRouteRules _config;

    public static GrainRouteRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<GrainRouteRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][漕运] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new GrainRouteRules();
        }
    }
}
