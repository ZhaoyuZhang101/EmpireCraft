using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 圣物与朝圣的规则(根目录 RelicRules.json)。只认数，不碰世界对象；用在哪里见 RelicSystem
public sealed class RelicRules
{
    public bool enabled = true;
    // 头一回铺开、往后每年寻得一件的机会；几成是假的；每年几成机会被揭穿
    public float seed_chance = 0.5f, find_chance = 0.008f, fake = 0.45f, expose = 0.015f;
    // 几座城以上的国，都城才有供得起圣物的大教堂
    public int least_cities = 2;
    // 名声起头几分、每年涨几分、揭穿后剩几分
    public float fame_least = 25f, fame_most = 60f, fame_yearly = 1f, fame_exposed = 5f;
    // 每分名声一年给城库、给民间多少
    public float income = 1.2f, town_income = 2f;
    // 买：每分名声几两，国库得有几倍，每年几成机会去买；改了教的每年几成机会焚毁；遭海寇洗劫几成机会丢失
    public float buy_price = 6f, buy_chance = 0.05f, burn = 0.2f, sack_loss = 0.35f;
    public int buy_reserve = 4;
    // 朝圣路：守圣地的异教之国对本国好感低于几分就断；几成的国断了算全断。断了教权几分就号召得动、发起的机会；没断要几分
    // 断了以后要好过这条线几分才重新通
    public int cut_opinion = -20, cut_ease = 15;
    public float cut_share = 0.5f, cut_authority = 10f, cut_chance = 0.8f, open_authority = 40f;
    // 守着圣地的，每有一国的路通着一年收几两
    public int holy_income = 12;
    // 国王朝圣：每年几成机会、几岁到几岁、隔几年；花岁入几成
    public float trip_chance = 0.015f, trip_cost = 0.05f;
    public int trip_from = 25, trip_until = 65, trip_gap = 15, trip_least = 40, trip_reserve = 4;
    // 来回几个月(每 trip_pace 格一个月)；离国时王权减几分；路上病故(每多一个月再加一点)、被人扣下的机会
    public int trip_months_least = 5, trip_months_most = 24;
    public float trip_pace = 12f, trip_power = -10f, trip_death = 0.02f, trip_death_month = 0.003f, trip_captive = 0.06f;
    // 回来得几分名望、王权、教权；从圣地带回圣物的机会
    public int trip_renown = 30;
    public float trip_gain = 5f, trip_authority = 2f, trip_relic = 0.35f;

    public float Fame(float roll) => fame_least + (fame_most - fame_least) * Math.Max(0f, Math.Min(1f, roll));
    public int Price(float fame) => (int)Math.Round(Math.Max(1f, fame) * buy_price);
    public int Income(float fame) => (int)Math.Round(Math.Max(0f, fame) * income);
    public int TownIncome(float fame) => (int)Math.Round(Math.Max(0f, fame) * town_income);

    public int Months(float tiles) => Math.Max(trip_months_least, Math.Min(trip_months_most, (int)Math.Round(tiles * 2f / Math.Max(1f, trip_pace))));
    public float Death(int months, int age) => (trip_death + trip_death_month * months) * (age >= 50 ? 2f : 1f);
    public int TripCost(long income) => (int)Math.Min(int.MaxValue / 8, Math.Max(trip_least, (long)Math.Round(Math.Max(0L, income) * (double)trip_cost)));

    // 收复另记的那处圣地，教权几分才号召得动
    public float Authority(bool cut) => !enabled ? 30f : cut ? cut_authority : open_authority;

    public const string FileName = "RelicRules.json";
    private static RelicRules _config;

    public static RelicRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<RelicRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][圣物] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new RelicRules();
        }
    }
}
