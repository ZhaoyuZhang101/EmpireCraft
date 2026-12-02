using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;

namespace EmpireCraft.Scripts.Layer;

public sealed class KingdomTitleHolderRelation
{
    public Empire Empire;
    public Actor Holder;
    // 持有人按人(2026-12-02 头衔按人)：君主没有实体时 Holder 为空、这里有人；显示请读它
    public EmpireCraft.Scripts.GeneralSystems.PersonView Person;
    public bool Unlanded;
}

public static class KingdomTitleRelationResolver
{
    public static List<KingdomTitleHolderRelation> ResolveCurrentHolders(KingdomTitle title)
    {
        var result = new List<KingdomTitleHolderRelation>();
        if (title == null || title.isRekt()) return result;

        EmpireCore core = title.title_capital?.GetEmpireCore();
        if (core != null)
        {
            foreach (Empire empire in EmpireCoreManager.GetEmpires(core)
                         .Where(empire => empire != null && !empire.IsArchived())
                         .OrderBy(empire => empire.GetEmpireName()))
            {
                Actor holder = empire.GetLegalPeerageHolder(title);
                Kingdom landedKingdom = empire.GetLandedLegalTitleKingdom(title);
                // 有封地的：封国之君(按人认，没有实体也列)；虚封的：受封的实体
                var person = landedKingdom != null ? landedKingdom.RulerPerson()
                    : holder != null && !holder.isRekt() ? EmpireCraft.Scripts.GeneralSystems.PersonView.Of(holder) : default;
                if (!person.Exists) continue;
                result.Add(new KingdomTitleHolderRelation
                {
                    Empire = empire,
                    Holder = person.Body,
                    Person = person,
                    Unlanded = landedKingdom == null
                });
            }
        }

        bool hasMain = title.main_kingdom != null && !title.main_kingdom.isRekt();
        var direct = hasMain ? title.main_kingdom.RulerPerson() : title.OwnerPerson();
        if (direct.Exists && !result.Any(view => EmpireCraft.Scripts.GeneralSystems.TitleHolders.Same(view.Person, direct)))
        {
            Kingdom directRealm = hasMain ? title.main_kingdom
                : EmpireCraft.Scripts.GeneralSystems.KingdomRulers.RealmOf(direct) ?? direct.Kingdom;
            Empire directEmpire = directRealm?.GetEmpire() ?? directRealm?.GetTakenAllianceEmpire();
            result.Add(new KingdomTitleHolderRelation
            {
                Empire = directEmpire,
                Holder = direct.Body,
                Person = direct,
                Unlanded = !hasMain
            });
        }

        return result;
    }

    public static List<Kingdom> FindCurrentAdministrations(KingdomTitle title)
    {
        if (title == null || title.isRekt()) return new List<Kingdom>();
        return (title.city_list ?? new List<City>())
            .Where(city => city != null && !city.isRekt() && city.kingdom != null)
            .Select(city => city.kingdom)
            .Distinct()
            .Where(kingdom => !kingdom.isRekt() && kingdom.GetAdministrativeTitle() == title)
            .OrderBy(kingdom => kingdom.id)
            .ToList();
    }
}
