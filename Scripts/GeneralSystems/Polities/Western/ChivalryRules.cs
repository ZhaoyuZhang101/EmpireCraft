using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 赎金与比武的规则(根目录 ChivalryRules.json)。只认数，不碰世界对象；用在哪里见 ChivalrySystem
public sealed class ChivalryRules
{
    public bool enabled = true;
    // 身价：至少几两；名望几倍；领地一年收入的几倍；储君再翻几倍
    public long price_least = 60;
    public float price_renown = 2f, price_income = 1f, price_heir = 3f;
    // 每月：他的城拿出存银几成，国库帮几成(王室近亲、储君帮得多)；赎金里归擒他那国几成，余下归擒他的人
    public float city_share = 0.12f, realm_share = 0.01f, kin_share = 0.05f, captor_share = 0.67f;
    // 每年几成机会逃回来；几年赎不回家里另立当家人；至多关几年，到时没赎清的几成病死、余下放归；国王阵前被擒几成照俘君办；本该阵前斩杀的几成留着索赎
    public float escape = 0.03f, die_unpaid = 0.35f, king_seized = 1f, spare = 0.5f;
    public int replace_years = 4, most_years = 8;
    // 比武：每年几成机会，好名的君主几倍；几年一回；花岁入几成、至少几两；国库得有几倍才办
    public float tourney_chance = 0.12f, tourney_keen = 1.6f, tourney_cost = 0.08f;
    public int tourney_years = 8, tourney_least = 40, tourney_reserve = 4;
    // 下场的：几岁到几岁；国王几岁以下、几成机会亲自下场；至少几人；本国至多几人，请几国、每国几人
    public int knight_from = 16, knight_until = 45, ruler_until = 40, least_knights = 4, own_knights = 5, guest_realms = 3, guest_knights = 2;
    public float ruler_rides = 0.35f;
    // 夺魁、办会的各得几分名望；几成机会出事，出事的几成送命；来客与主家几年里好感加几分
    public int champion_renown = 25, host_renown = 8, tie_years = 8, tie_opinion = 15;
    public float accident = 0.08f, accident_death = 0.4f;

    public long Price(int renown, long landIncome, bool heir) =>
        (long)Math.Round(Math.Max(price_least, Math.Max(0, renown) * price_renown + Math.Max(0L, landIncome) * price_income) * (heir ? price_heir : 1f));

    // 本月凑得出多少：城里、国库；不超过还欠的
    public (long city, long realm) Pay(long owed, long city, long realm, bool kin)
    {
        long fromCity = Math.Min(Math.Max(0L, owed), (long)Math.Round(Math.Max(0L, city) * (double)city_share));
        long fromRealm = Math.Min(Math.Max(0L, owed - fromCity), (long)Math.Round(Math.Max(0L, realm) * (double)(kin ? kin_share : realm_share)));
        return (fromCity, fromRealm);
    }

    public int TourneyCost(long income) => (int)Math.Min(int.MaxValue / 8, Math.Max(tourney_least, (long)Math.Round(Math.Max(0L, income) * (double)tourney_cost)));

    public bool Rides(int age, bool ruler) => age >= knight_from && age <= (ruler ? ruler_until : knight_until);

    // 武艺：统兵、名望，三十上下最好；luck 是临场(0～1)
    public float Prowess(int warfare, int renown, int age, float luck) => warfare * 2f + Math.Min(30f, Math.Max(0, renown) * 0.05f) - Math.Abs(age - 29) * 0.8f + luck * 25f;

    public const string FileName = "ChivalryRules.json";
    private static ChivalryRules _config;

    public static ChivalryRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ChivalryRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][骑士] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ChivalryRules();
        }
    }
}
