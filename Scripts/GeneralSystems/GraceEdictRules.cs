using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 推恩令与食邑的算式(见 GraceEdictService、CityPeerageSystem)：只有算术，回归测试 Tests/GraceEdict.Tests.ps1 直接编它
public static class GraceEdictRules
{
    // 一次传位分出去几城：每位没有承国的子孙一城，至多都城以外的一半(单数进一)
    public static int Cuts(int otherCities, int youngerSons) =>
        otherCities <= 0 || youngerSons <= 0 ? 0 : Math.Min(youngerSons, (otherCities + 1) / 2);

    // 抗命的概率：strength = 封国兵力 ÷ 朝廷兵力(朝廷的按天命、府库打过折，见 VassalInvestitureService)，不到四分之一的不敢；
    // 旗鼓相当六成，怨望深的(对朝廷好感二十以下起算，负八十算满)至多再加三成，合起来至多八成
    public const float DareStrength = 0.25f, DefianceMax = 0.8f;

    public static float DefianceChance(float strength, int opinion)
    {
        if (strength < DareStrength) return 0f;
        float bold = Math.Min(1f, (strength - DareStrength) / (1f - DareStrength));
        float bitter = Math.Max(0f, Math.Min(1f, (20 - opinion) / 100f));
        return Math.Min(DefianceMax, bold * 0.6f + bitter * 0.3f);
    }

    // 食邑从这座城的实收税里分几成：侯一成，王两成
    public const double MarquisShare = 0.1d, KingShare = 0.2d;

    public static int Feed(int tax, bool king, ref double carry)
    {
        if (tax <= 0) return 0;
        double due = tax * (king ? KingShare : MarquisShare) + Math.Max(0d, carry);
        int whole = Math.Min(tax, (int)due);
        carry = due - whole;
        return whole;
    }

    // 朝廷缺钱时一年里借故夺爵的机会、一次夺几家(五家里一家，至少一家)
    public const float PurgeChance = 0.15f;

    public static int PurgeCount(int held) => held <= 0 ? 0 : Math.Max(1, (held + 4) / 5);
}
