using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 民间起义的总闸(用户 2026-12-21 截图满地饥民军、教军，"起义过的国家内部就不要再继续起义了"，"这个诸侯割据时代最后越来越碎"，
// "或者是给一般的王国也加上积弊")：那局存档 131 个起义国里有 57 个是从别的起义国里再分出来的，一城一国、越分越碎。
//   · 没归入哪个帝国的，各记各的积弊(见 RealmStrain)，没攒到危机线境内不爆起义——饥民、教门、苛政、失地、阶层、举教、城离心都不起，
//     别处的叛军也拉不走它的城；起义起家的从起事那年从零攒起，够太平一两代人；
//   · 自己称了帝、或归了帝国的，照王朝自己的规矩；起义起家的(缘由记在 last_rebellion_cause)起事后 quiet_years 年内不爆；
//   · 近代国家不在此列(革命、政变、独立另有规矩)；藩镇自立、兵谏、争位这些上层的乱子照旧，只管民间起义。
// 数值在 UprisingRules.json
public static class RisenRealms
{
    private static RebellionCauseData Cause(Kingdom kingdom) =>
        kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetOrCreate().last_rebellion_cause;

    public static bool Rose(Kingdom kingdom) => Cause(kingdom) != null;

    // 起事后过了几年；没起过事、或旧档没记时间的当作很久以前
    public static int Years(Kingdom kingdom)
    {
        double at = Cause(kingdom)?.timestamp ?? -1d;
        return at < 0d || World.world == null || World.world.getCurWorldTime() < at ? int.MaxValue : Date.getYearsSince(at);
    }

    // 境内不再爆起义
    public static bool Quiet(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || ModernStability.IsModern(kingdom)) return false;
        Empire empire = kingdom.GetEmpire();
        return UprisingRules.Config.Quiet(Rose(kingdom), empire != null && !empire.isRekt(), Years(kingdom), RealmStrain.InCrisis(kingdom));
    }

    // 民间起义的闸：照一切自动起事的闸，再加上面这条
    public static bool CanRise(Kingdom kingdom) => RebellionSystem.CanAttempt(kingdom) && !Quiet(kingdom);
}
