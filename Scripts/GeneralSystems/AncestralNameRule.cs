using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 改朝换代时新皇所在宗族建过帝国，要不要沿用本族旧国号(当作宗室复辟，见 Empire.NewEmperor)。
// 以前只看"宗族建过帝国"：12-12 核心存档里，即墨羊氏 921 年在青州称帝"东齐"，两城、一年即亡；105 年后羊那顺被
// 群臣议立为骠国(天竺)皇帝，骠国帝国就整个改叫"西齐帝国"，史书里也没一句交代。
// 现在要两条都满足才沿用：
//   · 旧帝国与这个帝国在同一片天下(按两边的帝国法理所在天下比；旧帝国法理查不到就不沿用)；
//   · 旧帝国亡了不到 MaxYears 年(同起兵打前朝旗号的年限，见 RealmNamingSystem.RebelBannerMaxYears)
public static class AncestralNameRule
{
    private const int MaxYears = 200;

    public static bool Applies(Empire empire, SpecificClan clan)
    {
        if (empire?.data == null || clan == null || !clan.HasHistoryEmpire()) return false;
        EmpireCore ancestral = RealmNamingSystem.AncestralCore(clan);
        EmpireCore current = EmpireCoreManager.Get(empire);
        if (ancestral == null || current == null) return false;
        EmpireCore ancestralLead = TianxiaSystem.Lead(ancestral), currentLead = TianxiaSystem.Lead(current);
        bool sameRealm = ancestral == current || ancestralLead != null && ancestralLead == currentLead;
        if (!sameRealm) return false;
        if (clan.empire_fall_timestamp >= 0d && World.world != null &&
            World.world.getCurWorldTime() >= clan.empire_fall_timestamp &&
            Date.getYearsSince(clan.empire_fall_timestamp) > MaxYears) return false;
        return true;
    }
}
