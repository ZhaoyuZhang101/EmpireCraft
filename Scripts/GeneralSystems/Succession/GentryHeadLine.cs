using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 世家宗子(连同世爵)找嗣：四步都走。远支取亲疏最近的；谱上一个男丁都没有而族众还在的，补记一人入谱(见 GentrySystem.Kin)
public sealed class GentryHeadLine : HereditaryLine
{
    private readonly IReadOnlyCollection<SpecificClan> _branches;

    public GentryHeadLine(SpecificClan clan, IReadOnlyCollection<SpecificClan> branches) : base(clan) => _branches = branches;

    protected override int NearKinSteps => 3;

    protected override bool CanInherit(PersonalClanIdentity person) => GentrySystem.CanLead(person);

    protected override PersonalClanIdentity Adopt(PersonalClanIdentity predecessor)
    {
        if (predecessor == null || !CityPopulationSystem.AbstractPopulationEnabled || !Clan.isMalePriority()) return null;
        PersonalClanIdentity heir = VirtualGenealogySystem.AdoptHeir(Clan, predecessor, _branches, invent: false);
        return heir != null && CanInherit(heir) ? heir : null;
    }

    protected override PersonalClanIdentity Distant(PersonalClanIdentity predecessor)
    {
        Dictionary<long, int> ancestors = EmpireCraftKingdomBehCheckHeir.Ancestors(predecessor);
        return new[] { Clan }.Concat(_branches).SelectMany(branch => branch.LivingPeople).Where(CanInherit)
                   .OrderBy(person => EmpireCraftKingdomBehCheckHeir.Kinship(person, ancestors))
                   .ThenBy(person => person.generation).ThenByDescending(person => person.age).FirstOrDefault()
               ?? GentrySystem.RecordHead(Clan);
    }
}
