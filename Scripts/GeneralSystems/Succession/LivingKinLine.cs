using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 这一脉还有没有人：不论在不在本国、有没有别的爵位、是不是君主，在世可承宗的都算。
// 判绝嗣用——眼下没有合适的嗣子不等于绝嗣，后人回来了还能承袭
public sealed class LivingKinLine : HereditaryLine
{
    public LivingKinLine(SpecificClan clan, int nearKinSteps) : base(clan) => NearKinSteps = nearKinSteps;

    protected override int NearKinSteps { get; }

    protected override bool CanInherit(PersonalClanIdentity person) => person.CanHeir();

    public static bool Extinct(PersonalClanIdentity predecessor, int nearKinSteps) =>
        predecessor?._specificClan == null ||
        new LivingKinLine(predecessor._specificClan, nearKinSteps).FindHeir(predecessor, out _) == null;
}
