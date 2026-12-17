using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 朝廷册封的爵位(恩赏爵位、法理王爵)找嗣：嗣子须在本帝国。地图上的照 isAvailable 判，虚拟族人挑中了再落成复核
// (见 Empire.FindPeerageDescendant)，落成后不合格的记进 rejected 换下一位
public class EmpirePeerageLine : HereditaryLine
{
    private readonly Empire _empire;
    private readonly PersonalClanIdentity _predecessor;
    private readonly Func<Actor, bool> _isAvailable;
    private readonly HashSet<long> _rejected;

    public EmpirePeerageLine(Empire empire, PersonalClanIdentity predecessor, Func<Actor, bool> isAvailable,
        HashSet<long> rejected, int nearKinSteps) : base(predecessor._specificClan)
    {
        _empire = empire;
        _predecessor = predecessor;
        _isAvailable = isAvailable;
        _rejected = rejected;
        NearKinSteps = nearKinSteps;
    }

    protected override int NearKinSteps { get; }

    protected override bool CanInherit(PersonalClanIdentity person) =>
        !_rejected.Contains(person.id) && person.CanHeir(_predecessor) &&
        (!person.is_virtual && _isAvailable(person._actor) ||
         KinRoster.Available(person) && KinRoster.KingdomOf(person)?.GetEmpire() == _empire);
}
