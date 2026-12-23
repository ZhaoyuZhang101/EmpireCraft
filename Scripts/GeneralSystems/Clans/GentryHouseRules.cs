using System;
using EmpireCraft.Scripts.GeneralSystems.Succession;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世家与豪族的分界、衰落、分家、世爵承袭的算式(见 GentrySystem.Grades、GentrySystem.Peerage)：只有算术，
// 回归测试 Tests/GentryHouses.Tests.ps1 直接编它
public static class GentryHouseRules
{
    // 世家：同源各支合算，满百年、族人分布两城以上、族中有人有官职，门第 40 以上；列入以后门第跌破 32、或四代(120 年)无人出仕才除名
    public const int HouseYears = 100, HouseCities = 2;
    public const float HouseEnter = 40f, HouseLeave = 32f;
    // 无人出仕：头一代(30 年)不打折，此后先世官爵、族大两项逐年减，到四代减完
    public const int IdleGrace = 30, IdleEnd = 120;

    public static bool CanEnter(float pedigree, float years, int cities, bool office, float yearsNeeded = HouseYears) =>
        pedigree >= HouseEnter && years >= yearsNeeded && cities >= HouseCities && office;

    public static bool CanStay(float pedigree, float idleYears) => pedigree >= HouseLeave && idleYears < IdleEnd;

    public static float Fade(float idleYears) =>
        Math.Max(0f, Math.Min(1f, 1f - (idleYears - IdleGrace) / (IdleEnd - IdleGrace)));

    // 分家：门第、族众、积蓄按人数分，分出去的至多一半(本宗仍是本宗)
    public static float SplitShare(int leaving, int before) =>
        leaving <= 0 || before <= 0 ? 0f : Math.Min(0.5f, leaving / (float)before);

    // 世爵分六等次：公 1~2、侯 3~4、伯 5~6，降过 6 爵除。子孙每代降一等次，即两代降一等
    public const int StepLow = 6, StepsPerRank = 2;

    // 承袭降几等次：子孙、嗣子 1，近支 2，远支 3；族中有人在中枢为官或是名将名臣的少降一等次；世袭罔替不降
    public static int Demotion(HeirWay way, bool merit, bool perpetual)
    {
        if (perpetual || way is HeirWay.Founder or HeirWay.Ennobled) return 0;
        int drop = way == HeirWay.Distant ? 3 : way == HeirWay.Near ? 2 : 1;
        return merit ? drop - 1 : drop;
    }

    // 承袭后的等次(大于 StepLow = 爵除)；功劳显赫(中枢两人以上)而不必降的升回一等次，不超过初封
    public static int Inherit(int step, int firstStep, HeirWay way, bool merit, bool great, bool perpetual)
    {
        int drop = Demotion(way, merit, perpetual);
        return drop == 0 && great && step > firstStep ? step - 1 : step + drop;
    }

    // 初封：开国功臣看门第封公、侯；平时看中枢人数封侯、伯
    public static int FirstStep(bool founding, float pedigree, int court) =>
        founding ? pedigree >= 70f ? 1 : 3 : court >= 2 ? 3 : 5;

    // 一朝的世爵名额：每四城一个，至少 3、至多 24；其中世袭罔替至多 3 家
    public const int PerpetualMax = 3;
    public static int Quota(int cities) => Math.Max(3, Math.Min(24, cities / 4));

    // ── 门第为本(用户 2026-12-22 "把门第改成门第生官，改朝换代世家照用")──
    // 以前门第主要看眼下有几人在任(官爵一项至多 60 分，年深至多 10 分、满 150 年到顶)：一换朝代丢了官，门第跟着往下掉，
    // 世家随前朝一起倒。史上是门第在前、官在后——起家官按门第给，旧族不论谁坐江山照样做官。
    // 当世官爵、先世官爵各至多 30 分；年深按对数长(百年约 9 分、三百年约 15 分、千年到 20 分)
    public const float OfficeCap = 30f, AncestryCap = 30f, AgeCap = 20f, AgeUnit = 25f, AgePerDoubling = 4f;

    public static float AgePoints(float years) =>
        years <= 0f ? 0f : Math.Min(AgeCap, AgePerDoubling * (float)Math.Log(1d + years / AgeUnit, 2d));

    // 门第固化：列为世家越久跌得越慢(百年减半、三百年只剩四分之一)；豪族不打折
    public const float InertiaYears = 100f;

    public static float FallFactor(float houseYears) => 1f / (1f + Math.Max(0f, houseYears) / InertiaYears);

    // 门第生官：补官挑哪一家按势力的平方，族中眼下无人在任的世家加重(起家)，前朝旧臣之家新朝头二十年再加重(照用)。
    // 开了科举的朝代(用户 2026-12-22 "减半后再跑")，起家、照用多出来的分量减半：唐以后世家渐渐淡出中枢。
    // 核心盛唐 220 年实测，不减半时帝国中枢平均近半出自世家、个别朝代全是
    public const float IdleWeight = 3f, RetainWeight = 3f, ExamShare = 0.5f;
    public const int RetainYears = 20;

    // 加重的倍数：不开科举照原数，开了科举多出来的那部分减半(3 倍 → 2 倍)
    public static float Boost(float weight, bool exam) => exam ? 1f + (weight - 1f) * ExamShare : weight;

    public static float PickWeight(float influence, bool idle, bool retained, bool exam = false)
    {
        float weight = Math.Max(1f, influence);
        return weight * weight * (idle ? Boost(IdleWeight, exam) : 1f) * (retained ? Boost(RetainWeight, exam) : 1f);
    }

    // 新朝补官：常例没挑上世家时，前朝旧臣之家再有这么大机会补上(开了科举减半)
    public const float RetainChance = 0.5f;

    public static float RetainChanceFor(bool exam) => exam ? RetainChance * ExamShare : RetainChance;

    public static bool Retaining(float yearsSinceChange) => yearsSinceChange >= 0f && yearsSinceChange < RetainYears;

    // 易代降封：前朝所封世爵，新朝降一等(两个等次)，降过伯爵就除
    public static int Regrant(int step) => step + StepsPerRank;

    // 衍圣公(先师之后，见 GentrySystem.Sage)：门第保底；奉着衍圣公的一朝正统加多少
    public const float SageFloor = 60f;
    public const int SageLegitimacy = 3;
    // 奉的是自己另立的那一位，只加这么多；册封衍圣公、承道统的一朝天命加多少，宗子不受封的扣多少
    public const int PuppetLegitimacy = 1, SageInvestMandate = 5, SageRefusedMandate = -3;
    // 异族入主时宗子不受封的机会
    public const float SageRefuseChance = 0.5f;
    // 祭先师：几年一祭；君主亲祭的机会与所加天命；主祭的衍圣公名望
    public const int SageRiteYears = 5, SageRiteMandate = 2, SageRiteRenown = 5;
    public const float SageImperialRite = 0.25f;
}
