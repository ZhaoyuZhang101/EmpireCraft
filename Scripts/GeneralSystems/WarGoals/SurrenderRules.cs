using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 存亡关头各国怎么选(用户 2026-12-17「被灭的时候自己选择死战还是直接诚服?」「我发现只有打仗没了投降」)。
// 数值在根目录 SurrenderRules.json；算法只认数，不碰世界对象(见 SurrenderSystem)
public sealed class SurrenderRules
{
    public const string Stand = "stand", Cede = "cede", Submit = "submit", Yield = "yield";

    // 丢了几成的城、敌方国力几倍于己，才算到了存亡关头；统一天下的仗要丢得更多才肯降
    public float lost_share = 0.34f, deep_share = 0.5f, annex_share = 0.7f, power_ratio = 2f;
    // 誓死一战管几年；动员几座城、各征几成丁壮
    public int stand_years = 3, stand_cities = 12;
    public float stand_levy = 0.04f;
    // 求降的意思有多重(0~1)：底数、丢城、失都、国力悬殊加；得人心、敌是异族、雄主减；昏弱、幼主加
    public float @base = 0.1f, per_lost = 0.6f, capital = 0.15f, per_ratio = 0.06f, ratio_most = 0.3f, legitimacy = 0.25f, alien = 0.15f, hero = 0.25f, weak = 0.15f, minor = 0.1f;
    // 认输的价钱：到手的值认输一方剩下家底的几成，得胜的一方就肯收(议和台的意愿把战局悬殊算作不肯罢手的缘由，悬殊越大越降不成)
    public float price_cede = 0.25f;
    public float price_submit = 0.15f;
    // total 是议和台上的意愿，gain 是到手的折价，realm 是认输一方的家底
    public bool Takes(string way, int total, int gain, int realm) => total >= 0 || gain > 0 && gain >= realm * (way == Submit ? price_submit : price_cede);

    // 割地求和时除了已失之城，至多再让出眼下几成的城
    public float cede_most = 0.34f;
    // 求降的意思不到这么重、这一年也没动摇的，誓死一战
    public float stand_below = 0.3f;

    public bool Dire(float lost, bool capitalLost, float ratio, int theirGain, int ourGain) =>
        (capitalLost || lost >= lost_share) && theirGain > ourGain && ratio >= power_ratio;

    public float Will(float lost, bool capitalLost, float ratio, float orthodoxy, bool foreign, bool brave, bool feeble, bool child)
    {
        float will = @base + per_lost * lost + (capitalLost ? capital : 0f) + Math.Min(ratio_most, Math.Max(0f, ratio - power_ratio) * per_ratio) - legitimacy * orthodoxy;
        if (foreign) will -= alien;
        if (brave) will -= hero;
        if (feeble) will += weak;
        if (child) will += minor;
        return Math.Max(0f, Math.Min(1f, will));
    }

    // 这一年怎么选，空是再撑一年；roll 在 0~1
    public string Choose(float will, float roll, float lost) =>
        roll >= will ? will < stand_below ? Stand : "" : lost >= annex_share ? Yield : lost >= deep_share ? Submit : Cede;

    // 选定的谈不成怎么退：割地与称臣互为退路；都不成就接着打，来年再掂量。举国归附只出自本意
    public static IEnumerable<string> From(string first)
    {
        yield return first;
        if (first != Yield) yield return first == Cede ? Submit : Cede;
    }

    public const string FileName = "SurrenderRules.json";
    private static SurrenderRules _config;

    public static SurrenderRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<SurrenderRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][请降] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new SurrenderRules();
        }
    }
}
