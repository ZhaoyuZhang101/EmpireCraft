using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国库战备银、国家粮仓保底、城库上缴的数(用户 2026-12-23 "国家粮仓没粮""钱也是永远攒不起来")：根目录 ReserveRules.json。
// 平时按岁入养兵，库银留着打仗：储备平时不动，开战放开一部分，生死存亡之战全放开。算法只认数，不碰世界对象
public sealed class ReserveRules
{
    // 国家粮仓留全国几个月的口粮(一户一年 1 份)，只供赈灾与京师，不充军粮、不给移民
    public float granary_months = 1f;
    // 战备银：几个月的必要开支
    public float chest_months = 12f;
    // 开战后战备银还要留几成
    public float war_keep = 0.5f;
    // 战备银以外的库银按几年花掉，摊进养兵的预算
    public float spend_years = 3f;
    // 城库余钱(两年开支以外)每月上缴几成
    public float city_remit = 0.25f;

    // 眼下不能动的库银
    public double Kept(double essentialYear, bool war, bool allOut) =>
        allOut ? 0d : Math.Max(0d, essentialYear) * Math.Max(0f, chest_months) / 12d * (war ? Clamp01(war_keep) : 1f);

    // 一年里可以拿来养兵的库银
    public double ArmyShare(double balance, double kept) => Math.Max(0d, balance - kept) / Math.Max(1f, spend_years);

    // 中央这个月还能替成员补发多少军饷：战备银以外的库银，或当月进项里拨作军费的(used 是这个月已经补发的)，取大的
    public long Grant(long balance, double kept, double incomeYear, double share, long used)
    {
        double flow = Math.Max(0d, incomeYear) * Math.Max(0d, share) / 12d - Math.Max(0L, used);
        return (long)Math.Min(Math.Max(0L, balance), Math.Max(0d, Math.Max(balance - kept, flow)));
    }

    // 粮仓里保底以外的粮
    public float SpareGrain(float stock, float households, bool allOut) =>
        Math.Max(0f, stock - (allOut ? 0f : Math.Max(0f, households) * Math.Max(0f, granary_months) / 12f));

    public int Remit(long surplus) => (int)Math.Min(int.MaxValue, (long)(Math.Max(0L, surplus) * (double)Clamp01(city_remit)));

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    public const string FileName = "ReserveRules.json";
    private static ReserveRules _config;

    public static ReserveRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ReserveRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][府库] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ReserveRules();
        }
    }
}
