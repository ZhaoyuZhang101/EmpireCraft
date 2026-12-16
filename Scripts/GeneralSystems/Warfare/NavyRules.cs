using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 造舰的价钱与另行组建舰队的定额(根目录 NavyRules.json，见 NavySystem.Orders)。算法只认数，不碰世界对象
public sealed class NavyRules
{
    // 一艘战舰、一艘运输船的价钱，再乘舰种倍率(见 NavySystem.Tier)
    public float warship_cost = 15f;
    public float transport_cost = 6f;
    // 一国至多另建几支：按港口数，至少 fleets_min 支
    public int fleets_min = 2;
    public float fleets_per_port = 1f;
    // 新建时一支至多订多少艘
    public int warships_max = 20;
    public int transports_max = 20;
    // 每支每月下水几艘
    public float ships_per_month = 1f;

    public int ShipCost(bool warship, float tier) => (int)Math.Round((warship ? warship_cost : transport_cost) * tier);

    public int Cost(int warships, int transports, float tier) => Math.Max(0, warships) * ShipCost(true, tier) + Math.Max(0, transports) * ShipCost(false, tier);

    public int Limit(int ports) => ports <= 0 ? 0 : Math.Max(fleets_min, (int)(ports * fleets_per_port));

    public int Months(int ships) => ships <= 0 ? 0 : (int)Math.Ceiling(ships / Math.Max(0.01f, ships_per_month));

    // 下一艘造战舰还是运输船：剩得多的先造
    public static bool WarshipNext(int warships, int transports) => warships >= transports;

    public const string FileName = "NavyRules.json";
    private static NavyRules _config;

    public static NavyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<NavyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][海军] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new NavyRules();
        }
    }
}
