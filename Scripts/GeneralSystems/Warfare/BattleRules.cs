using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 会战的数值与算法(根目录 BattleRules.json，见 FrontSystem.Engagements)。算法只认数，不碰世界对象
public sealed class BattleRules
{
    // 陆上行军快几倍(1 时步兵一个月走半块地，八块外的城要走一年半，仗大半耗在路上)
    public float march_pace = 3f;
    // 攻方先到的军等后队几个月再打
    public int mass_months = 1;
    // 多少块地以内、腾得出手的军都赶来
    public float join_zones = 8f;
    // 打满这么多个月还没分出胜负，按当时的战况判；哪一边占到这么多成当月就分胜负
    public int max_months = 6;
    public float decisive = 0.65f;
    // 敌军退了，守军在原处再守几个月(免得来一回撤一回)
    public int post_months = 2;
    // 攻方打赢会战后趁胜追击：这么多个月里在那座城推进快几倍
    public int pursuit_months = 3;
    public float pursuit_pace = 3f;
    // 没有军队守着的城，推进快几倍(与追击取大)
    public float open_pace = 2f;
    // 抽军守城时，正在进攻的军算多远这么多块地
    public float committed_zones = 16f;
    // 打赢会战，胜方各军士气回升多少(好接着打下一仗)
    public float win_org = 35f;
    // 统领的才能：每点武略加多少战力、至多加多少
    public float general_per_warfare = 0.012f;
    public float general_max = 0.25f;
    // 不到四城的小国，住满了几成才谋划对外开战(原版六成，见 NoCommonersPatch.WarNeedScaled)
    public float small_war_fill = 0.35f;

    // 这一仗打成什么样：1 攻方胜、-1 守方胜、0 接着打。ratio 攻方占几成
    public int Verdict(float ratio, bool attackersStand, bool holdersStand, int months)
    {
        if (attackersStand != holdersStand) return attackersStand ? 1 : -1;
        if (!attackersStand || months >= max_months) return ratio >= 0.5f ? 1 : -1;
        return ratio >= decisive ? 1 : ratio <= 1f - decisive ? -1 : 0;
    }

    public float General(int warfare) => 1f + Math.Min(general_max, Math.Max(0, warfare) * general_per_warfare);

    public const string FileName = "BattleRules.json";
    private static BattleRules _config;

    public static BattleRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<BattleRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][会战] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new BattleRules();
        }
    }
}
