using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 边疆伯爵领是替主君守边的：得有主君(在帝国里，或是别国的附庸)，又挨着主君一系之外、文化或信仰不同的国。
// 以前只要挨着任何外国就算，独立小国个个成了边疆伯爵领；不合的照寻常伯爵领(Feudalism 配置的 march_border 条件)。
public static class WesternMarch
{
    public static bool Is(Kingdom kingdom)
    {
        if (kingdom?.cities == null || kingdom.IsEmpire()) return false;
        if (!kingdom.IsInEmpire() && FeudalVassalService.GetOverlord(kingdom) == null) return false;
        Kingdom top = EmpireCoreControl.Sovereign(kingdom);
        string culture = CultureService.GetRealmCulture(kingdom);
        foreach (City city in kingdom.cities)
            foreach (Kingdom next in city.neighbours_kingdoms)
            {
                if (next?.data == null || next == kingdom || next.isRekt() || next.wild || next.IsInSameEmpire(kingdom) ||
                    EmpireCoreControl.Sovereign(next) == top) continue;
                if (next.hasReligion() && kingdom.hasReligion() && next.religion != kingdom.religion) return true;
                string other = CultureService.GetRealmCulture(next);
                if (CultureService.IsValidCulture(culture) && CultureService.IsValidCulture(other) && culture != other) return true;
            }
        return false;
    }
}
