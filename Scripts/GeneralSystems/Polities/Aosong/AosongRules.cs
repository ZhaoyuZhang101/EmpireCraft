using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 澳宋的营生(2026-12-27，照原著补"处处不够用"那一面)：数在 Scripts/Regimes/Configs/Transmigrant/Undertakings.json。
// 这里只认数，不碰世界对象；取数与落实在 TransmigrantSystem.Postings(元老分派、生活秘书、泄密)、
// TransmigrantSystem.Stations(外派站)、TransmigrantSystem.Siege(官军围剿与瞒报)、TransmigrantSystem.Growth(军队、粮食)
public sealed class AosongRules
{
    // 元老分派：能办事的元老 = 在世、未过 senator_max_age 的 × senator_share(原著里不少人只领工分)，生活秘书配满再多 secretary_bonus
    public int senator_max_age = 65;
    public float senator_share = 0.55f, secretary_bonus = 0.2f;
    public float per_corps = 8f, per_city = 5f, per_station = 6f, per_factory = 3f;
    // 归化民干部顶得上元老：每 cadres_per_senator 名顶一个，至多顶掉各城所需的 cadre_relief_max
    public float cadres_per_senator = 25f, cadre_relief_max = 0.6f;
    public float workshop_floor = 0.6f, campaign_cover = 0.5f;
    public float secretary_intake = 60f, secretary_cost = 1f, secretary_upkeep = 0.1f;
    public float leak_base = 0.04f, leak_per_station = 0.02f, leak_secretary = 0.03f, leak_security = 0.5f, leak_max = 0.35f, leak_progress = 0.25f;
    // 外派站：下标是阶段
    // 落在西方(见 TransmigrantSystem.West)：特许状、军火、难民、列强讨伐、共和与联合
    public int charter_cost = 200, charter_due = 50;
    public float charter_relief = 3f, vouch_relief = 1.5f, heresy_yearly = 9f, heresy_shielded = 0.5f, republic_alarm = 40f;
    public int arms_clients_max = 4;
    public float arms_share = 0.08f, arms_max = 200f, arms_bonus = 1.1f, leak_per_client = 0.015f;
    public float haven_war = 1.5f, haven_faith = 2f;
    public float coalition_from = 50f, coalition_won = -60f, coalition_odds = 2f;
    public int coalition_reach = 60, coalition_max = 4;
    public int republic_cities = 12, union_cities = 20, union_size = 2, union_reach = 30;
    public float union_chance = 0.3f, union_odds = 3f;
    public int[] station_caps = { 0, 0, 1, 2, 3, 4, 5 };
    public int station_cost = 200;
    public float station_profit = 0.01f, station_profit_max = 300f, station_refugee = 1.5f, station_odds = 0.85f;
    // 公营贸易：元老院分出口收入的几成；一城一年至多出存款的几成
    public float trade_state_share = 0.4f, trade_savings_max = 0.1f;
    public int siege_from_year = 1, siege_reach = 36, siege_gap = 2;
    public float siege_min_army = 200f, siege_chance = 0.25f, siege_chance_per_suspicion = 0.004f, siege_chance_due = 0.8f;
    public float silver_share = 0.2f, silver_max = 400f;
    public float suspicion_max = 100f, suspicion_hushed = 12f, suspicion_campaign = 15f, suspicion_per_city = 1.5f, suspicion_lost = -20f, suspicion_fade = -3f;
    public float bribe_cost = 80f, bribe_relief = 5f;
    // 交战战力加成(穿越政权与它的殖民地)：炮兵、弹药、军医都是现代的，几百人打得垮几千官军
    public float combat_bonus = 2.5f;
    // 打别国的属地，它背后的帝国会来几成
    public float backing_share = 0.6f;
    // 伏波军练到本阶段底数的几成才主动出兵
    public float campaign_ready = 0.7f;
    // 打完一仗隔几年再打
    public float campaign_gap = 0.5f;
    // 降临：几个地块以内找空海岸，再远就从当地的城切一块岸边(见 TransmigrantSystem.FindLandingZone)
    // 老家那座岛不过几座城才算老家(home_island_max，见 TransmigrantSystem.HomeIsland)
    // 名义宗主要在几个地块以内有城(lord_reach，见 TransmigrantSystem.PickLord)
    // 门户(见 TransmigrantSystem.Gateway)：几块、拿下几成的城算数、碰不上打得动的等几年再去打别处
    public int landing_reach = 4;
    public int home_island_max = 12;
    public int gateway_count = 3, gateway_wait = 3, gateway_reach = 60, lord_reach = 40;
    public float gateway_share = 0.6f;
    public float army_split = 2500f, contest_odds = 2f;
    public int army_count_max = 4;
    // 伏波军各阶段的底数，下标是阶段
    public int[] army_stage = { 500, 500, 800, 1500, 2500, 4000, 5000 };
    public float grain_homegrown = 0.4f, grain_price = 0.2f, grain_reserve = 2f;
    public float ship_cost_share = 0.25f, ship_broke_pace = 0.25f, ship_steel_weight = 0.6f;

    public enum Duty { Army, District, Station, Workshop }
    public const int DutyCount = 4;

    // 几件差事各要多少元老
    public float[] Needs(int corps, int cities, int stations, int factories, float cadres)
    {
        float district = cities * per_city;
        district -= Math.Min(district * cadre_relief_max, cadres / Math.Max(1f, cadres_per_senator));
        return new[] { corps * per_corps, district, stations * per_station, factories * per_factory };
    }

    public float Secretarial(float secretaries, int senators) => senators <= 0 ? 0f : Clamp01(secretaries / senators);

    public float Able(int senators, float secretaries) => senators * senator_share * (1f + secretary_bonus * Secretarial(secretaries, senators));

    // 按先后派：军队、各城、外派站、工场，前面的够了才轮到后面
    public float[] Assign(float able, float[] needs)
    {
        var given = new float[DutyCount];
        for (int i = 0; i < DutyCount; i++)
        {
            given[i] = Math.Min(Math.Max(0f, able), needs[i]);
            able -= given[i];
        }
        return given;
    }

    public static float Cover(float given, float need) => need <= 0f ? 1f : Clamp01(given / need);

    // 元老照看不到的工场，领先别国的那一截打折
    public float WorkshopFactor(float cover) => workshop_floor + (1f - workshop_floor) * Clamp01(cover);

    // 今年培养几名生活秘书：一位元老一名，钱不够少收
    public float SecretaryIntake(float have, int senators, float money) =>
        Math.Max(0f, Math.Min(Math.Min(secretary_intake, senators - have), money / Math.Max(0.01f, secretary_cost)));

    public float LeakChance(int stations, float secretarial, bool security, int clients = 0) =>
        Math.Min(leak_max, (leak_base + leak_per_station * stations + leak_per_client * clients + leak_secretary * Clamp01(secretarial)) * (security ? leak_security : 1f));

    public int StationCap(int stage) => At(station_caps, stage);
    public int ArmyFloor(int stage) => At(army_stage, stage);

    private static int At(int[] table, int stage) =>
        table == null || table.Length == 0 ? 0 : table[Math.Max(0, Math.Min(table.Length - 1, stage))];

    public float StationProfit(float savings) => Math.Max(0f, Math.Min(station_profit_max, savings * station_profit));

    // due：共同纲领已过、还没打过反围剿，地方官迟早要来
    public float SiegeChance(float suspicion, bool due) =>
        Clamp01(Math.Max(due ? siege_chance_due : 0f, siege_chance + Math.Max(0f, suspicion) * siege_chance_per_suspicion));

    // 地方官私下赔的银子
    public float Silver(float treasury) => Math.Max(0f, Math.Min(silver_max, treasury * silver_share));

    public float Suspect(float suspicion, float change) => Math.Max(0f, Math.Min(suspicion_max, suspicion + change));

    // 一年里朝廷疑心涨落：据有宗主名下的城越多越瞒不住；买通了的往下压
    public float YearlySuspicion(int taken, int bribed) => suspicion_fade + taken * suspicion_per_city - bribed * bribe_relief;

    // 发特许状的君主不奉教廷，疑心涨得慢
    public float Wariness(bool shielded) => shielded ? heresy_shielded : 1f;

    public float WestSuspicion(int taken, int bribed, bool chartered, bool shielded) =>
        suspicion_fade + (heresy_yearly + taken * suspicion_per_city) * Wariness(shielded) - bribed * vouch_relief - (chartered ? charter_relief : 0f);

    public float ArmsSale(float treasury) => Math.Max(0f, Math.Min(arms_max, treasury * arms_share));

    // 伏波军分几支
    public int ArmyCount(float total) => Math.Max(1, Math.Min(army_count_max, (int)Math.Ceiling(total / Math.Max(1f, army_split))));

    // 定额以内的军舰：缺钢造得慢，国库空了更慢，但不停
    public float ShipPace(float pace, float steelShortage, bool funded) =>
        pace * (1f - ship_steel_weight * Clamp01(steelShortage)) * (funded ? 1f : ship_broke_pace);

    public int ShipCost(int cost) => (int)Math.Ceiling(cost * ship_cost_share);

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    private static AosongRules _config;

    public static AosongRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "Transmigrant", "Undertakings.json");
                // 数组整个换掉，不接在默认值后面
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<AosongRules>(File.ReadAllText(path),
                    new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][穿越] Undertakings.json 读取失败，按默认数值：{exception.Message}");
            }
            return _config ??= new AosongRules();
        }
    }
}
