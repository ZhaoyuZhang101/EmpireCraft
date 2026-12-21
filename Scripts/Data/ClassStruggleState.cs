using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;

namespace EmpireCraft.Scripts.Data;

// 一个政权里各阶级的分量与动静(见 ClassPowerSystem、ClassMovementSystem)，挂在 InstitutionEmpireState.classes 上，帝国、王国同一份结构。
// 每年结算一次；旧档没有这一份，第一次结算时按当时的国情直接到位
public sealed class ClassStruggleState
{
    // 势力份额(合计 1)；头上的压制；朝廷向着他几分(-1~1)
    public Dictionary<SocialClass, float> power = new();
    public Dictionary<SocialClass, float> held = new();
    public Dictionary<SocialClass, float> regard = new();
    // 时代推着势力走到哪了(对数，逐年向 pull 靠)；时代眼下要把他推到哪；打赢打输留下的声势(逐年淡去)
    public Dictionary<SocialClass, float> sway = new();
    public Dictionary<SocialClass, float> pull = new();
    public Dictionary<SocialClass, float> fortune = new();
    // 各波时代潮走到几成(ClassTide.id → 0~1)
    public Dictionary<string, float> tides = new();
    // 正闹着的
    public Dictionary<SocialClass, ClassMovement> movements = new();
    // 结成一气的：带头的在头一个；空着是没有
    public List<SocialClass> coalition = new();
    public double coalition_since = -1d;
    // 闹出来的损失，按去处合计(ClassAct.effect → 0~1；legitimacy 是分)
    public Dictionary<string, float> losses = new();
    // 哪个阶级哪种闹法哪年写过史书，免得年年写
    public Dictionary<string, double> noted = new();
    // 产业归公几成(见 ClassPowerSystem.Owned)
    public float owned;
    // 军阀、军管治下：兵说了算
    public bool martial;
    public double settled_at = -1d;

    public static void Normalize(ClassStruggleState state)
    {
        if (state == null) return;
        state.power ??= new Dictionary<SocialClass, float>();
        state.held ??= new Dictionary<SocialClass, float>();
        state.regard ??= new Dictionary<SocialClass, float>();
        state.sway ??= new Dictionary<SocialClass, float>();
        state.pull ??= new Dictionary<SocialClass, float>();
        state.fortune ??= new Dictionary<SocialClass, float>();
        state.tides ??= new Dictionary<string, float>();
        state.movements ??= new Dictionary<SocialClass, ClassMovement>();
        state.coalition ??= new List<SocialClass>();
        state.losses ??= new Dictionary<string, float>();
        state.noted ??= new Dictionary<string, double>();
    }
}

public sealed class ClassMovement
{
    public string act = "";
    public double since = -1d;
    // 闹得多凶(0~1)
    public float heat;
    // 朝廷上回怎么答的(yield 让步、buy 花钱买平安、guard 弹压、blocked 有人不答应、none 不理)、几时
    public string answer = "";
    public double answered_at = -1d;
    // 求过几回没成；是哪个阶级不答应
    public int refused;
    public SocialClass? blocked_by;
}
