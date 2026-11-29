using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 公司的钱的算式(见 CompanySystem.Capital.cs)：只有算术，不碰游戏对象，回归测试 Tests/CompanyMoney.Tests.ps1 直接编它
public static class CompanyMoneyRules
{
    // 商税：盈利 × 税率，本国税率重轻按 realmRate ÷ reference 浮动(三成到两倍)；亏了不交、皇商交特许费不另交、不超过手头资本
    public static int Tax(float profit, float capital, bool licensed, float taxRate, float realmRate, float reference)
    {
        if (licensed || profit <= 0f || capital <= 0f || taxRate <= 0f) return 0;
        float scale = Math.Min(2f, Math.Max(0.3f, realmRate / Math.Max(0.01f, reference)));
        return (int)Math.Floor(Math.Min(capital, profit * taxRate * scale));
    }

    // 分红：资本超过 max(留底, 几年盈利) 的部分，分出几成
    public static float Dividend(float capital, float profit, float floor, float years, float share)
    {
        float keep = Math.Max(floor, years * Math.Abs(profit));
        return capital <= keep ? 0f : (capital - keep) * Math.Max(0f, Math.Min(1f, share));
    }

    // 军需订单：军工年产值的几成，至多花国库可支配的几成
    public static int WarOrder(float armsValue, long purse, float share, float budget)
    {
        if (armsValue <= 0f || purse <= 0L) return 0;
        return (int)Math.Floor(Math.Min(armsValue * share, purse * budget));
    }

    // 军需供应：订单够全军一年所需的几成(0~1)
    public static float Munitions(int order, float soldiers, float needPerSoldier)
    {
        if (order <= 0 || soldiers <= 0f) return 0f;
        return Math.Max(0f, Math.Min(1f, order / Math.Max(1f, soldiers * needPerSoldier)));
    }

    // 国家举债时公司借得出多少：正资本的几成
    public static long Lendable(float capital, float lendShare) =>
        capital <= 0f ? 0L : (long)Math.Floor(capital * Math.Max(0f, Math.Min(1f, lendShare)));

    // 出钱建厂：这回肯花多少(资本 ÷ 出资倍数)；城里扩建私营厂区时公司出不出得起
    public static float InvestBudget(float capital, float cover) => capital <= 0f ? 0f : capital / Math.Max(1f, cover);

    public static bool CanFund(float capital, int cost, float cover) => cost > 0 && capital >= cost * Math.Max(1f, cover);
}
