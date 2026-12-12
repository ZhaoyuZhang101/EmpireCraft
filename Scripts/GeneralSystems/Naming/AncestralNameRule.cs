using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 改朝换代时新皇所在宗族建过帝国，要不要沿用本族旧国号(当作宗室复辟，见 Empire.NewEmperor)。
// 以前只看"宗族建过帝国"：12-12 核心存档里，即墨羊氏 921 年在青州称帝"东齐"，两城、一年即亡；105 年后羊那顺被
// 群臣议立为骠国(天竺)皇帝，骠国帝国就整个改叫"西齐帝国"，史书里也没一句交代。
// 现在照称帝复国的同一套判法(RealmNamingSystem.RestorationHouse 沿分家往上找建过帝国的宗族、本世系没在别处称帝；
// OldDynastyHeir 再看亡国有记录、不过百年、旧号没人在用)，另加旧帝国与这个帝国在同一片天下(两边帝国法理所在天下)。
// 返回沿用其旧号的那一家(可能是父宗族)，不沿用返回 null
public static class AncestralNameRule
{
    public static SpecificClan House(Empire empire, SpecificClan clan)
    {
        if (empire?.data == null || clan == null || !RealmNamingSystem.OldDynastyHeir(clan, empire)) return null;
        SpecificClan house = RealmNamingSystem.RestorationHouse(clan, empire);
        EmpireCore ancestral = RealmNamingSystem.AncestralCore(house);
        EmpireCore current = EmpireCoreManager.Get(empire);
        if (ancestral == null || current == null) return null;
        EmpireCore ancestralLead = TianxiaSystem.Lead(ancestral), currentLead = TianxiaSystem.Lead(current);
        return ancestral == current || ancestralLead != null && ancestralLead == currentLead ? house : null;
    }
}
