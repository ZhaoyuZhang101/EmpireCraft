using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 一支远征军(见 ExpeditionSystem)：从远处点来的几支军先会合，再合成一股开往前线。记在帝国核心国(没有帝国的就是本国)上随存档走
public sealed class ExpeditionArmy
{
    // 去哪座城(敌城，或正受攻的自家城)
    public long target = -1L;
    public List<long> army = new();
    public long lead = -1L;
    // 在哪块地会合、从何时起
    public int rally = -1;
    public double since = -1d;
    // 开拔了没有、何时开拔
    public bool marching;
    public double marched_at = -1d;
    // 要渡海：会合地是港口，开拔后各军按登陆的规矩上船，不合成一股
    public bool sea;
}
