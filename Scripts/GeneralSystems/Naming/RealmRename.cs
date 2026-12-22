using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 照整串国号改名(国家、帝国窗口标题条上的国号，旗帜与颜色窗口的国号页)：打的和眼下的国号一样不算改名。
// 王国记成自定国名、后缀清空——只写存名的话，每月按法理重拼国名时又改回去(同 KingdomWindowPatch.BeforeKingdomRename)
public static class RealmRename
{
    // 国家窗口：帝国中央改帝国国号，其余改本国国名；改成了顺手同步国型、旗上的字
    public static bool Apply(Kingdom kingdom, string typed)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        string name = typed?.Trim() ?? "";
        Empire empire = kingdom.GetEmpire();
        bool changed;
        if (empire != null && !empire.isRekt() && empire.CoreKingdom == kingdom) changed = ApplyEmpire(empire, name);
        else if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom))
        {
            changed = name.Length > 0 && name != kingdom.data.name;
            if (changed)
            {
                kingdom.data.custom_name = true;
                kingdom.setName(name);
            }
        }
        else
        {
            changed = name.Length > 0 && name != kingdom.GetKingdomFullName() && name != kingdom.GetKingdomName();
            if (changed)
            {
                kingdom.SetCustomCountryName(name);
                kingdom.SetCustomCountrySuffix("");
            }
        }
        if (!changed) return false;
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        KingdomFlagSystem.NameChanged();
        return true;
    }

    // 帝国国号；没改成答 false
    public static bool ApplyEmpire(Empire empire, string typed)
    {
        if (empire?.CoreKingdom == null) return false;
        string name = typed?.Trim() ?? "";
        if (name.Length == 0 || name == empire.GetEmpireFullName()) return false;
        // 现代政权、军阀时期改称的政权(中央、临时政府)：国号不是"名号 + 类型"拼出来的，按打的完整国号定名
        if (empire.CoreKingdom.GetRegime()?.type == RegimeType.Modern ||
            empire.GetEmpireFullName() != empire.GetBaseEmpireFullName())
        {
            empire.CoreKingdom.SetCustomCountryName(name);
            empire.CoreKingdom.SetCustomCountrySuffix("");
            return true;
        }
        string typeKey = OverallHelperFunc.ResolveEmpireTypeKey(empire.CoreKingdom.GetRegime(), empire.CoreKingdom);
        name = TypedName.Realm(name, OverallHelperFunc.LocalizeDirectPrefix(empire.data), LM.Has(typeKey ?? "") ? LM.Get(typeKey) : "",
            OverallHelperFunc.SurnameSuffix(empire.data));
        empire.SetEmpireName(name);
        return true;
    }
}
