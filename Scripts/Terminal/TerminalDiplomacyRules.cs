using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Terminal;

// 手机外交的规矩与数值(配置见 Scripts/Regimes/Configs/TerminalDiplomacy.json，用在 TerminalHost.Envoys、TerminalHost.Diplomacy)：
//   · 来使：别国几时来、为什么事来、每样答话要什么、落下什么；
//   · 出使：使臣的口才、交情、军威折成多少分量，天平差一点时有几成把握。
// 条件的写法同身份玩法("opinion<-10"，见 LifeStoryRules.Met)；读数在 TerminalHost.Envoys 的 EnvoyGauge。
// 文字不在这里：tdip_c_<事由>(题目)、tdip_c_<事由>_<第几回>(使者的话)、tdip_o_<事由>_<答话>(按钮)
public sealed class EnvoyOption
{
    // grant 照办、table 上天平、delay 厚礼拖延、refuse 回绝、detain 扣下使者、return 回礼、shelter 庇护
    public string id;
    // goodwill 两国情面、mandate 天命、renown 君主名望
    public Dictionary<string, float> gain = new();
    // 花费：每城多少(照本国城数算)
    public float cost;
    // 成算的底数；不写就是必成
    public float odds = 1f;
    // 惹恼对方、过几个月打上门来的底数
    public float wrath;
}

public sealed class EnvoyDemand
{
    public string id;
    public string[] when = Array.Empty<string>();
    public float weight = 1f;
    // 逼上门来的：拖延一回便再来一回，话一回比一回重
    public bool hostile;
    // 上天平时要抵多少：所求之物(城、银)值的几成
    public float price = 0.8f;
    public string bg = "hall";
    public List<EnvoyOption> opts = new();
}

public sealed class TerminalDiplomacyConfig
{
    // 每月有几成机会来使、两次之间至少隔几个月、等几个月没答话使者自去、拖延成了隔多久再来、惹恼了几个月后动手
    public float chance = 0.16f;
    public int gap_months = 6, expire_months = 12, return_months = 12, wrath_months = 3, rounds = 3;
    // 两国情面(来使、出使落下的好感)：至多多少、几年淡尽
    public int goodwill_max = 60, goodwill_years = 30;
    // 借款：借出去多少(每城)、几个月还、还几成、肯还的底数
    public float loan_per_city = 150f, loan_back = 1.2f, loan_odds = 0.75f;
    public int loan_months = 36;
    // 拖延的成算：情面每一分添多少、对方比本国强一倍减多少
    public float delay_feel = 0.003f, delay_ratio = 0.2f;
    // 动手的机会：对方比本国强一倍添多少、每多来一回添多少
    public float wrath_ratio = 0.35f, wrath_round = 0.1f;
    // 使臣：口才(50 为平)满分顶多少、与对方君臣有旧、有怨、军威，都是占要价的几成；贪的几成机会受贿(游说全废)
    public float tongue = 0.4f, friend = 0.15f, rival = 0.2f, awe = 0.12f, bribe = 0.25f;
    // 差一点时：差到要价的几成就全无把握、刚好够不上时顶多几成把握
    public float slack = 0.35f, near = 0.9f;
    // 天平上新添的几样：互不相犯、撤军、质子、借道各值一国的几成
    public float truce_share = 0.02f, withdraw_share = 0.03f, hostage_share = 0.05f, passage_share = 0.015f;
    // 修好：每城送多少礼、情面添几分
    public int greet_cost = 12, greet_gain = 8;
    // 一桩事的分量至少算对方全国的几成(要价太小时，口才照样有用)
    public float scale_share = 0.02f;
    // 对方有求而来时上天平，肯让出多少(占它全国的几成)
    public float eager_share = 0.04f;
    // 列国图上至多画几国、其余至多列几国、从多少算交好与交恶
    public float gift_cap = 0.35f;
    public int nodes = 8, subject_nodes = 3, big_nodes = 3, rest = 60, warm = 20, cold = -20;
    // 约期剩几年算"将满"
    public int expiring_years = 3;
    public List<EnvoyDemand> demands = new();
}

public static class TerminalDiplomacyRules
{
    private static TerminalDiplomacyConfig _config;

    public static TerminalDiplomacyConfig Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "TerminalDiplomacy.json");
                _config = JsonConvert.DeserializeObject<TerminalDiplomacyConfig>(File.ReadAllText(path)) ?? new TerminalDiplomacyConfig();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][手机外交] TerminalDiplomacy.json 读取失败，没有来使：{exception.Message}");
                _config = new TerminalDiplomacyConfig();
            }
            _config.demands ??= new List<EnvoyDemand>();
            return _config;
        }
    }

    private static float Clamp(float value, float low, float high) => Math.Max(low, Math.Min(high, value));

    // 眼下说得通的事由里按分量挑一件；roll 是 0~1
    public static EnvoyDemand Pick(IEnumerable<EnvoyDemand> demands, Func<string, float> gauge, float roll)
    {
        List<EnvoyDemand> open = demands.Where(demand => demand != null && demand.weight > 0f && LifeStoryRules.MetAll(demand.when, gauge)).ToList();
        float total = open.Sum(demand => demand.weight);
        if (total <= 0f) return null;
        float mark = Clamp(roll, 0f, 0.9999f) * total;
        foreach (EnvoyDemand demand in open)
        {
            mark -= demand.weight;
            if (mark < 0f) return demand;
        }
        return open[open.Count - 1];
    }

    // 厚礼拖延的成算。ratio：对方兵力是本国几倍
    // 答话的花销：按城数；打发来要钱的，至多花到所求的几成(asked 为 0 不封顶)
    public static int Price(TerminalDiplomacyConfig c, EnvoyOption option, int cities, int asked)
    {
        if (option.cost <= 0f) return 0;
        float price = option.cost * cities;
        if (asked > 0) price = Math.Min(price, asked * c.gift_cap);
        return Math.Max(1, (int)Math.Round(price));
    }

    public static float DelayOdds(TerminalDiplomacyConfig c, float odds, float opinion, float ratio) =>
        odds >= 1f ? 1f : Clamp(odds + opinion * c.delay_feel - (ratio - 1f) * c.delay_ratio, 0.05f, 0.9f);

    // 惹恼以后打上门来的机会；底数是零的事不会惹出兵来
    public static float WrathOdds(TerminalDiplomacyConfig c, float wrath, float ratio, int round) =>
        wrath <= 0f ? 0f : Clamp(wrath + (ratio - 1f) * c.wrath_ratio + (round - 1) * c.wrath_round, 0.05f, 0.95f);

    // 情面随年月淡去；刚记下的是原数
    public static int Faded(TerminalDiplomacyConfig c, int value, float years) =>
        (int)Math.Round(value * Clamp(1f - Math.Max(0f, years) / Math.Max(1, c.goodwill_years), 0f, 1f));

    public static int Goodwill(TerminalDiplomacyConfig c, int now, int delta) => Math.Max(-c.goodwill_max, Math.Min(c.goodwill_max, now + delta));

    // 使臣的游说抵得多少要价。scale：这桩事的分量；tie：1 有旧、-1 有怨；awe：带兵的人去，1 本国兵强、-1 兵弱、0 不论
    public static int Persuasion(TerminalDiplomacyConfig c, int scale, int tongue, int tie, int awe) =>
        (int)Math.Round(scale * ((tongue - 50) / 50f * c.tongue + (tie > 0 ? c.friend : tie < 0 ? -c.rival : 0f) + awe * c.awe));

    // 天平上的把握：够了必成；差一点的看差多少；差得远的全无把握。没有使臣当面说合(spoken 为假)，差一点也不成
    public static float DealOdds(TerminalDiplomacyConfig c, int margin, int scale, bool spoken)
    {
        if (margin >= 0) return 1f;
        if (!spoken) return 0f;
        float room = Math.Max(1f, scale * c.slack);
        return Clamp((1f + margin / room) * c.near, 0f, c.near);
    }
}
