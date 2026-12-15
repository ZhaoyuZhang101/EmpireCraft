using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 围城耗粮的数值与算法(根目录 SiegeRules.json，见 FrontSystem.Siege)。算法只认数，不碰世界对象
public sealed class SiegeRules
{
    // 一座城至少够吃几个月(户有余粮)；仓里的存粮另加，至多加这么多个月
    public float base_months = 6f;
    public float stock_months_max = 24f;
    // 围得松时(城外的地、通往别城的路都在)一个月只算耗这么多，围死了耗满一个月
    public float open_burn = 0.35f;
    // 守军也要吃饭：守军与百姓一样多时，耗粮至多再加这么多倍
    public float garrison_mouths_max = 1f;
    // 断了陆路、港口还通着的城，算围住几成
    public float port_tightness = 0.5f;
    // 解围满几个月，城里重新备粮
    public int lift_months = 3;
    // 粮尽之后：守军每月多掉的组织度、逃散的比例，守城战力每月减几成、最低剩几成
    public float starve_org = 6f;
    public float starve_desert = 0.04f;
    public float weaken_per_month = 0.08f;
    public float weaken_floor = 0.35f;
    // 粮尽第几个月起可能开城，每多一个月加多少，至多多少
    public int yield_from_month = 3;
    public float yield_step = 0.1f;
    public float yield_max = 0.6f;

    // 被围之初存粮够吃几个月：need 是全城一个月的口粮
    public float Stores(float stock, float need) =>
        base_months + (need <= 0f ? 0f : Math.Max(0f, Math.Min(stock_months_max, stock / need)));

    // 围得多紧(0~1)：城外的地丢了几成；四邻没有一座自己人的城就是断了外援，港口还通着的打折
    public float Tightness(float lostShare, bool cutOff, bool portOpen)
    {
        float tight = Math.Max(0f, Math.Min(1f, lostShare));
        if (cutOff) tight = Math.Max(tight, portOpen ? port_tightness : 1f);
        return tight;
    }

    // 一个月耗掉几个月的粮
    public float Burn(float tightness, float garrison, float people) =>
        (open_burn + (1f - open_burn) * Math.Max(0f, Math.Min(1f, tightness))) *
        (1f + garrison_mouths_max * (people <= 0f ? 1f : Math.Max(0f, Math.Min(1f, garrison / people))));

    // 粮尽第 months 个月，守城战力剩几成
    public float Defence(int months) => months <= 0 ? 1f : Math.Max(weaken_floor, 1f - weaken_per_month * months);

    // 粮尽第 months 个月，这个月开城的概率
    public float YieldChance(int months) =>
        months < yield_from_month ? 0f : Math.Min(yield_max, yield_step * (months - yield_from_month + 1));

    public const string FileName = "SiegeRules.json";
    private static SiegeRules _config;

    public static SiegeRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<SiegeRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][围城] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new SiegeRules();
        }
    }
}
