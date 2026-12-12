using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 世代相传之物(爵位、世家宗子)找嗣的通用步骤：子孙 → 近支 → 过继 → 远支，前一步有人就不走下一步。
// 子类只说三件事：谁能承袭(CanInherit)、近支认到几代(NearKinSteps)、有没有过继与远支(Adopt、Distant)。
// 长幼先后一律照 PeerageSuccessionRules。皇位另有继承法，不走这里(见 EmpireCraftKingdomBehCheckHeir)
public abstract class HereditaryLine
{
    protected readonly SpecificClan Clan;

    protected HereditaryLine(SpecificClan clan) => Clan = clan;

    protected abstract bool CanInherit(PersonalClanIdentity person);

    // 近支往上认几代(0 = 只传子孙)
    protected virtual int NearKinSteps => 0;

    protected virtual PersonalClanIdentity Adopt(PersonalClanIdentity predecessor) => null;

    protected virtual PersonalClanIdentity Distant(PersonalClanIdentity predecessor) => null;

    public PersonalClanIdentity FindHeir(PersonalClanIdentity predecessor, out HeirWay way)
    {
        way = HeirWay.Direct;
        PersonalClanIdentity heir = Descendant(predecessor);
        if (heir != null) return heir;

        way = HeirWay.Near;
        PersonalClanIdentity ancestor = LineParent(predecessor);
        for (int step = 0; step < NearKinSteps && ancestor != null; step++, ancestor = LineParent(ancestor))
        {
            heir = Descendant(ancestor);
            if (heir != null) return heir;
        }

        way = HeirWay.Adopted;
        heir = Adopt(predecessor);
        if (heir != null) return heir;

        way = HeirWay.Distant;
        return Distant(predecessor);
    }

    // 各房各出一人(长房在前)：儿子在世又合格的是他自己，不然由他的子孙代他这一房。分家产、分封诸子用
    public IEnumerable<PersonalClanIdentity> Branches(PersonalClanIdentity predecessor) =>
        Children(predecessor).Where(InLine).Select(child => CanInherit(child) ? child : Descendant(child)).Where(heir => heir != null);

    // 本宗那一边的父母：一般是父亲，母系的宗族是母亲
    public static PersonalClanIdentity LineParent(PersonalClanIdentity person)
    {
        if (person == null) return null;
        PersonalClanIdentity father = SpecificClanManager.getPerson(person.father);
        if (father != null && father.is_main) return father;
        PersonalClanIdentity mother = SpecificClanManager.getPerson(person.mother);
        return mother != null && mother.is_main ? mother : null;
    }

    private PersonalClanIdentity Descendant(PersonalClanIdentity ancestor) =>
        PeerageSuccessionRules.FindDescendant(ancestor, Children, InLine, CanInherit, person => person.id);

    private static IEnumerable<PersonalClanIdentity> Children(PersonalClanIdentity person) =>
        SpecificClanManager.getChildren(person).Select(item => item.Item2).Where(child => child != null)
            .OrderBy(child => child.rank).ThenBy(child => child.id);

    // 分出去的支也是本宗的子孙
    private bool InLine(PersonalClanIdentity person) =>
        person.is_main && person.IsHeirPriority() && SpecificClanManager.SameLineage(person._specificClan, Clan);
}
