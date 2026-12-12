using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 封国与食邑找嗣：只传子孙(子亡孙继)，已是一国之君、已有食邑的不兼
public sealed class FiefLine : EmpirePeerageLine
{
    public FiefLine(Empire empire, PersonalClanIdentity predecessor)
        : base(empire, predecessor, actor => Fit(empire, actor), new HashSet<long>(), 0)
    {
    }

    // 地图上的人合不合格(落成以后也照这条复核)
    public static bool Fit(Empire empire, Actor actor) =>
        actor != null && !actor.isRekt() && actor.isAlive() && !actor.IsRulerPerson() && actor.kingdom?.GetEmpire() == empire;

    protected override bool CanInherit(PersonalClanIdentity person) =>
        base.CanInherit(person) && !KingdomRulers.IsRuler(PersonView.Of(person)) && !CityPeerageSystem.Holds(person);
}
