using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 商业城市与雇佣兵的数值与算式(根目录 MerchantRules.json)。纯算，不碰世界
public sealed class MerchantRules
{
    public const int None = 0, Market = 1, Commune = 2, Free = 3;

    // ───── 市镇 ─────
    public int min_cities = 3;
    public float min_wealth = 0.25f, market_wealth = 0.45f;
    public long min_cash = 300L;
    public float petition_chance = 0.4f;
    public int petition_gap_years = 5, answer_months = 3, free_after_years = 8;
    // 各档收民间存款的几成；加价乘几
    public float[] fees = { 0f, 0.1f, 0.25f, 0.45f };
    public float fee_raise = 1.5f, raise_accept = 0.6f, due_share = 0.15f, market_tax = 0.8f;
    public float commune_power = 3f, free_power = 5f;
    public float refuse_anger = 12f, forced_anger = 8f, yearly_anger = 3f, yearly_calm = 6f, grant_calm = 45f, rise_at = 80f;
    public int revolt_years = 4;

    // ───── 商盟 ─────
    public int league_min = 3, league_most = 10, leagues = 2;
    // 离盟首多远以内的港才入得了盟(占地图长边几成)
    public float league_reach = 0.3f, league_gain = 1.2f;
    public float seize_share = 0.05f, claim_factor = 1.5f, mediate_cut = 0.6f, seize_chance = 0.03f;
    public float loan_rate = 0.12f, loan_share = 0.5f, loan_income = 0.8f, loan_chance = 0.06f;
    // 少于这么多不值得开口
    public long loan_least = 100L;
    public int loan_years = 5, shun_years = 10;

    // ───── 佣兵 ─────
    public int companies = 6, company_min = 350, company_max = 3000;
    public float company_share = 0.1f, company_war_years = 2f, company_war_chance = 0.6f, company_poor_chance = 0.5f;
    // 每人每月的价；战力；欠饷后的战力
    public float wage = 0.05f, company_power = 1.15f, unpaid_power = 0.7f, loot_share = 0.1f;
    // 名声到几格就不倒戈
    public int loyal_fame = 4;
    public float outbid = 1.25f;
    // 手里够付几个月就敢雇
    public int company_each = 2, afford_months = 3;
    public float toll_share = 0.02f;
    public int toll_months = 3, idle_years = 5;

    // 这一档的价：民间存款的几成，所以总付得起
    public long Fee(int level, long cash, bool raised) =>
        (long)Math.Min(cash, Math.Max(0L, cash) * fees[Math.Max(0, Math.Min(Free, level))] * (raised ? fee_raise : 1f));

    public long Due(long fee) => Math.Max(1L, (long)(fee * due_share));

    // 下一档求什么：一档一档来，自由之城得自理满几年；realm：本国还拿得出一座城，tech：懂得市政自理
    public int Want(int charter, float years, bool tech, bool realm) => charter switch
    {
        None => Market,
        Market => tech ? Commune : None,
        Commune => years >= free_after_years && realm ? Free : None,
        _ => None
    };

    // 自立之势一年的涨落：没受过委屈就慢慢平息；受过的越攒越快，王权越弱越快
    public float Drift(int refused, int forced, float power)
    {
        int wrongs = refused + forced;
        return wrongs <= 0 ? -yearly_calm : wrongs * yearly_anger * Math.Max(0.4f, 1.6f - power / 100f);
    }

    public bool Rises(float autonomy) => autonomy >= rise_at;

    // 国王准不准：缺钱的、开明的肯准，要得越多越不肯
    public static float GrantChance(int stance, bool needy, int level, float power) =>
        Clamp(0.55f + (needy ? 0.3f : 0f) + stance * 0.2f - level * 0.1f - (level == Free ? power * 0.003f : 0f), 0.05f, 0.95f);

    // ───── 钱庄 ─────
    // 欠多少：单利
    public long Owed(long principal, double years) => (long)Math.Ceiling(principal * (1d + loan_rate * Math.Max(0d, years)));

    // 肯借多少：看盟首有多少存款，也看国王岁入多少、王权稳不稳
    public long Room(long cash, long income, float power, long owed) =>
        Math.Max(0L, (long)Math.Min(cash * loan_share, income * loan_income * (0.5f + power / 100f)) - Math.Max(0L, owed));

    public long Claim(long taken) => Math.Max(1L, (long)(taken * claim_factor));

    // ───── 佣兵 ─────
    public long Price(float men, int fame) => Math.Max(1L, (long)Math.Ceiling(Math.Max(0f, men) * wage * (0.7f + 0.15f * fame)));

    public int Strength(float background) => (int)Clamp(background * company_share, 0f, company_max);

    // 欠饷到第几步：1 出工不出力、2 就地劫掠、3 倒戈、4 夺城；名声好的第三个月散伙走人
    public const int Paid = 0, Slack = 1, Loot = 2, Defect = 3, Seize = 4, Leave = 5;
    public int Step(int owed, int fame) => owed <= 0 ? Paid : owed == 1 ? Slack : owed == 2 ? Loot : fame >= loyal_fame ? Leave : owed == 3 ? Defect : Seize;

    public float Power(int owed) => company_power * (owed > 0 ? unpaid_power : 1f);

    // 忠心：名声打底，每欠一月掉三十
    public static int Loyalty(int owed, int fame) => (int)Clamp(40f + fame * 12f - owed * 30f, 0f, 100f);

    // 出得起几个月的钱才开口
    public static bool Affords(long balance, long reserve, long price, int months) => balance - reserve / 2L >= price * months;

    private static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(max, value));

    public const string FileName = "MerchantRules.json";
    private static MerchantRules _config;

    public static MerchantRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<MerchantRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][市镇] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            _config ??= new MerchantRules();
            if (_config.fees == null || _config.fees.Length <= Free) _config.fees = new MerchantRules().fees;
            return _config;
        }
    }
}
