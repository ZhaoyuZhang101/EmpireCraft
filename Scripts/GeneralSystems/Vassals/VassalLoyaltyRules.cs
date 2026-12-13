using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 附庸离心的算术(不碰游戏对象)。离心 0–100，每年按下面各条涨落：
//   · 附庸强过宗主本国就不服，远弱于宗主的安分；控制抓得越紧越怨；
//   · 宗主之君昏庸、年幼、被俘都涨，明君消；宗主王权弱则涨、强则消；两国好感、信仰不同各算一笔；
//   · 另有事件：宗主吞并别的附庸、打了败仗、没护住自己，各加一笔(见 VassalLoyalty)。
public static class VassalLoyaltyRules
{
    public const float Max = 100f;
    // 不再随宗主出征、不再随宗主守土
    public const float SkipAttack = 40f, SkipDefence = 55f;
    // 肯加入别人牵头的起兵、肯牵头、不打招呼就走、改投别家、换君时不行礼
    public const float JoinAt = 40f, LeadAt = 55f, WalkAt = 70f, SwitchAt = 50f, RefuseHomageAt = 35f;
    // 忠心的附庸只出这么多兵帮宗主(算国力用)；离心过 JoinAt 的不算。帝国成员折一半
    public const double LoyalVassalShare = 0.35d, MemberShare = 0.5d;
    // 起兵要联军不弱于宗主几成；不称臣而走、不行礼要有宗主几成的本钱；新主要强过旧主几倍
    public const double WarRatio = 0.9d, WalkRatio = 1.3d, HomageRatio = 0.8d, SwitchRatio = 1.2d;
    // 事件
    public const float AnnexedSibling = 15f, AnnexTried = 25f, LordDefeated = 12f, LordVictorious = -8f, Unprotected = 18f,
        LordChanged = 8f, SelfChanged = 4f, HomageRenewed = -10f, ChartersGranted = -35f, RevoltCrushed = -25f;
    // 特许：立约后几年贡赋减半；脱离后几年不再和平归附旧主
    public const int CharterYears = 10, EstrangedYears = 20;

    public static float YearlyDrift(double ratio, int level, int opinion, bool otherFaith, float lordQuality, float lordRoyalPower)
    {
        float drift = -1f;
        drift += ratio >= 1.5d ? 6f : ratio >= 1d ? 4f : ratio >= 0.6d ? 2f : ratio < 0.25d ? -2f : 0f;
        drift += level >= 3 ? 3f : level == 2 ? 1f : 0f;
        // 交好只能稍减(附庸对宗主的好感向来不低)，交恶加得多
        drift += Math.Max(-1.5f, Math.Min(3f, -opinion / 25f));
        if (otherFaith) drift += 2f;
        drift -= lordQuality;
        drift += lordRoyalPower < 35f ? 2f : lordRoyalPower >= 65f ? -2f : 0f;
        return drift;
    }

    public static float TributeFactor(float grudge, bool chartered)
    {
        float factor = grudge < 25f ? 1f : grudge < SkipAttack ? 0.7f : grudge < SkipDefence ? 0.35f : 0f;
        return chartered ? factor * 0.5f : factor;
    }

    // 四档说法：恭顺、观望、离心、思去
    public static int Mood(float grudge) => grudge < 25f ? 0 : grudge < SkipAttack ? 1 : grudge < SkipDefence ? 2 : 3;
}
