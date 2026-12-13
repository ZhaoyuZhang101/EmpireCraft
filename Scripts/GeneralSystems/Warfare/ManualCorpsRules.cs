using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 另外组建的军(诉求「招募新军」、军事页手动组建)也不能超出人口养得出的数。
// 这类军不随军制的兵额增减，以前一直按成军时的满编补员：两三座城的王室编了一支 1736 人的新军，连年打仗，
// 死一个补一个，三十多年把王畿从三万七千人抽到只剩几个人(2026-12-14 春秋剧本)。
//   · 全国这类军的满编合计至多为人口(连在军中的)的 People 成，且不少于军制征兵比例的一半；
//   · 超出的：补员只补到上限，多出 Slack 以上的逐月放归；满编不改，人口回来了照旧补足。
public static class ManualCorpsRules
{
    public const float People = 0.05f, LevyPart = 0.5f, Slack = 1.1f;

    public static float Ceiling(float people, float levyShare) => Math.Max(0f, people) * Math.Max(People, levyShare * LevyPart);

    // 各军按满编的几成养(0~1)
    public static float Scale(float full, float people, float levyShare) =>
        full <= 0f ? 1f : Math.Min(1f, Ceiling(people, levyShare) / full);

    // 这个月放归多少：超出上限 Slack 以上才放，放到上限为止
    public static float Release(float held, float allowed, float share) =>
        held <= allowed * Slack ? 0f : Math.Min(held - allowed, held * Math.Max(0f, Math.Min(1f, share)) + 1f);
}
