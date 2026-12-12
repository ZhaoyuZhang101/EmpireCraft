using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems;

// 大家族(世家、名门……)与商业、天下相连的算式(见 GentrySystem.Commerce)：只有算术，回归测试 Tests/GentryCommerce.Tests.ps1 直接编它
public static class GentryRules
{
    public const float WealthCap = 12f, ModernWealthCap = 18f, WealthUnit = 50f;

    // 家资入门第：本族商号、公司的身价按对数折分(身价 200 约 2.8、1000 约 5.3、5000 约 8)，至多 12；
    // 近代以后实业更要紧：系数 6、至多 18
    public static float WealthPoints(float worth, bool modern)
    {
        if (worth <= 0f) return 0f;
        float points = (modern ? 6f : 4f) * (float)Math.Log10(1d + worth / WealthUnit);
        return Math.Min(modern ? ModernWealthCap : WealthCap, points);
    }

    // 兴衰缘由：两年的门第分项相比，变化最大的一项(skip 那一项不看，年深只涨不跌)，至少 threshold 分；没有返回 -1
    public static int CausePart(IList<float> old, IList<float> now, int skip, float threshold)
    {
        if (old == null || now == null || old.Count != now.Count) return -1;
        int pick = -1;
        float best = threshold;
        for (int i = 0; i < now.Count; i++)
        {
            if (i == skip) continue;
            float change = Math.Abs(now[i] - old[i]);
            if (change < best) continue;
            best = change;
            pick = i;
        }
        return pick;
    }

    // 商号分红拿几成买郡望的田：钱折成份数，一年至多 maxPoints 份
    public static float LandPoints(float money, float pricePerPoint, float maxPoints)
    {
        if (money <= 0f || pricePerPoint <= 0f) return 0f;
        return Math.Min(maxPoints, money / pricePerPoint);
    }

    // 郡望陷于外族时南渡的机会、带走的家资：甲等(1)最多，丁等(4)最少
    public static float ExileChance(int grade) => grade <= 1 ? 0.8f : grade == 2 ? 0.6f : grade == 3 ? 0.4f : 0.2f;

    public static float ExileShare(int grade) => grade <= 1 ? 0.5f : grade == 2 ? 0.4f : grade == 3 ? 0.3f : 0.2f;

    // 南渡来投的世家给新朝的法统：每家 2，至多 10
    public static int ExileMandate(int families) => Math.Min(10, Math.Max(0, families) * 2);

    // 起兵时郡望在那里的大家族出钱扶持的机会与出资比例(丙等以上才出)
    public static float BackChance(int grade) => grade <= 1 ? 0.5f : grade == 2 ? 0.4f : grade == 3 ? 0.25f : 0f;

    public static float BackShare(int grade) => grade <= 1 ? 0.4f : grade == 2 ? 0.3f : 0.2f;

    // 扶持的那一方成了大业(立了帝国)：从龙之功；败亡了：附逆受累
    public const float BackedWin = 8f, BackedLoss = 6f, SeatFall = 3f;

    // 大家族自家的产业(用户 2026-11-29 "世家总有自得产业嘛"，问答三样都要)：
    //   庄园积蓄——田租(每份田一年 2 两，族众每人再 0.05 两：佃户的钱)存进本族的积蓄，积蓄过 300 两的部分每年花掉两成在本地(宴饮、园林、门客)；
    //   庄园作价——田产按地价三成折进家资；郡望自开作坊商号——甲等至多三处、乙等两处、丙丁一处；
    //   承办官办厂(官督商办)——官办厂盈利的三成拨给承办的世家，门第越高越容易接手
    public const float RentPerShare = 2f, RentPerKin = 0.05f, EstateValueShare = 0.3f, PurseKeep = 300f, LuxuryShare = 0.2f,
        ContractShare = 0.3f, ContractBase = 0.2f;

    public static float Rent(float landShare, float kin) => Math.Max(0f, landShare) * RentPerShare + Math.Max(0f, kin) * RentPerKin;

    public static float EstateWorth(float landShare, float pricePerPoint) => Math.Max(0f, landShare) * Math.Max(0f, pricePerPoint) * EstateValueShare;

    public static float Luxury(float purse) => purse <= PurseKeep ? 0f : (purse - PurseKeep) * LuxuryShare;

    public static int EstateTarget(int grade) => grade <= 1 ? 3 : grade == 2 ? 2 : 1;

    public static float ContractChance(float pedigree) => Math.Max(0f, Math.Min(1f, pedigree / 100f)) * ContractBase;

    public static int ContractPay(float profit, long treasury) =>
        profit <= 0f || treasury <= 0L ? 0 : (int)Math.Min(treasury, (long)Math.Floor(profit * ContractShare));

    // 在朝(见 GentrySystem.Politics)：中枢三成出自大家族起算把持度、七成满；三成门阀势盛、六成门阀专权
    public const float GripFrom = 0.3f, GripFull = 0.7f, StrongShare = 0.3f, MonopolyShare = 0.6f;

    public static float Grip(float share) => Math.Max(0f, Math.Min(1f, (share - GripFrom) / (GripFull - GripFrom)));

    public static int GripLevel(float share) => share >= MonopolyShare ? 2 : share >= StrongShare ? 1 : 0;

    // 批红的「世家」砝码：利害(-10~10)/10 × (0.08 + 0.22 × 中枢占比)；「门阀把持」砝码：把持度 × 利害/10 × 0.2
    public static float Lean(int interest, float share) => share <= 0f ? 0f : interest / 10f * (0.08f + 0.22f * Math.Max(0f, Math.Min(1f, share)));

    public static float GripPull(float grip, int interest) => grip * interest / 10f * 0.2f;

    // 票拟：伤及大家族(利害 -5 以下)、议程官出身大家族时压下的机会 = 把持度 × 0.7
    public static float DraftBlock(float grip, int interest, bool gentrySetter) => !gentrySetter || interest > -5 ? 0f : grip * 0.7f;

    // 派系每年随背后大家族门第(合计)涨的资本、圣眷：每 50 分资本 1(至多 4)、每 100 分圣眷 1(至多 2)
    public static float BackingCapital(float pedigree) => Math.Min(4f, Math.Max(0f, pedigree) / 50f);

    public static float BackingFavor(float pedigree) => Math.Min(2f, Math.Max(0f, pedigree) / 100f);

    // 两国之间大家族联姻、跨境开分号得的好感：联姻每对 5、分号每家 3，至多 15
    public static int TieOpinion(int marriages, int branches) => Math.Min(15, Math.Max(0, marriages) * 5 + Math.Max(0, branches) * 3);
}
