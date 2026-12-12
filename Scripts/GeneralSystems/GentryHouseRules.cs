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
}
