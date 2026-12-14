using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"人物"窗口改道到宗族窗口的「档案」页：地图上点人、铭牌、各窗口里的头像与人名都走这里，
// 同没有实体的人(虚拟族人、故人)进的是同一页(以前有实体的进原版窗口、没有实体的进档案页，同一类对象两个去处)。
// 只管族谱里有身份的人；没进族谱的平民、别的生物照旧开原版窗口。档案页的"原版人物窗口"按钮走 OpenVanilla
public class UnitWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "unit";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
        Actor actor = SelectedUnit.unit;
        if (actor?.data == null || actor.isRekt() ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(actor)) return false;
        PersonalClanIdentity identity = SpecificClanManager.PersonByActorId(actor.id);
        if (identity == null) return false;
        SpecificClanWindow.ShowFor(identity, SpecificClanWindow.Page.Profile);
        return true;
    }

    public static void OpenVanilla(Actor actor)
    {
        if (actor?.data == null || actor.isRekt()) return;
#if !EC_SERVER
        SelectedUnit.clear();
        SelectedUnit.select(actor);
#endif
        ShowVanilla(Id);
    }
}
