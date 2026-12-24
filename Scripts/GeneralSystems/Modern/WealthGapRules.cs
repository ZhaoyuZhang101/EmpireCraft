using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 贫富差距与资本家两派(见 WealthGapSystem)的数值(ModernRules.json wealth_gap)与纯计算，不碰世界对象
public sealed class WealthGapRules
{
    // 差距的去向：底数，工业化、财阀垄断满额各加多少；市面兴旺、私有化另加；福利、工钱、劳动法每档减，国有化减
    public float base_gap = 25f, industry = 25f, monopoly = 45f, boom = 8f, privatized = 8f;
    public float welfare = 7f, wage = 5f, labour_law = 6f, nationalized = 25f;
    // 每年往去向靠几成
    public float gap_pace = 0.1f, camp_pace = 0.2f;
    // 肯让步的那一派占几成：底数，工会声势、革命形势满额各加多少，工潮、左翼执政另加；垄断满额、取缔工会减
    public float camp_base = 0.25f, camp_union = 0.35f, camp_tension = 0.35f, camp_strike = 0.1f, camp_left = 0.1f, camp_monopoly = 0.35f, camp_banned = 0.1f;
    // 差距到多少两派才争起来，每年争出结果的机会，两回之间隔几年
    public float contest_at = 45f, contest_chance = 0.35f;
    public int contest_gap_years = 4;
    // 让步一回差距当场减多少、肯让步的退掉几成；拖着不办劳工怨气、工会声势、革命形势各加多少
    public float reform_relief = 6f, reform_sated = 0.12f, blocked_grievance = 6f, blocked_union = 4f, blocked_tension = 3f;
    // 过了 high_at 算悬殊，落到 eased_at 以下算平复(各记一笔史)
    public float high_at = 60f, eased_at = 40f;
}

public static class WealthGapLogic
{
    public static float Target(WealthGapRules r, float industry, float monopoly, bool boom, int ownership, int welfare, int wage, int law) =>
        Clamp(r.base_gap + r.industry * industry + r.monopoly * monopoly + (boom ? r.boom : 0f) + (ownership < 0 ? r.privatized : ownership > 0 ? -r.nationalized : 0f) -
              r.welfare * welfare - r.wage * wage - r.labour_law * law, 0f, 100f);

    public static float Camp(WealthGapRules r, float union, float tension, bool strike, bool left, float monopoly, bool banned) =>
        Clamp(r.camp_base + r.camp_union * union / 100f + r.camp_tension * tension / 100f + (strike ? r.camp_strike : 0f) + (left ? r.camp_left : 0f) -
              r.camp_monopoly * monopoly - (banned ? r.camp_banned : 0f), 0.05f, 0.95f);

    // 哪一派说了算：人多的一派胜算更大(两派相当时各半)
    public static float Odds(float camp) => camp * camp / (camp * camp + (1f - camp) * (1f - camp));

    private static float Clamp(float value, float least, float most) => Math.Max(least, Math.Min(most, value));
}
