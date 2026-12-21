using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 一场叛乱平到了哪一步(见 SuppressionSystem)，记在战争上随存档走；旧档没有这一份，下个月从头排
public sealed class SuppressionState
{
    // 0 附近驻军 / 1 邻近增援 / 2 中央军 / 3 坐大；从何时起，那时叛军有几座城
    public int stage;
    public double since = -1d;
    public int cities;
    // 陆路调得到的兵不够，还得跨海去：不再限着谁去
    public bool open;
    // 放去平这场叛乱的军
    public List<long> called = new();
    // 集结成一股的大军：各军、领头的一支、在哪块地集结、从何时起、开拔了没有。rally 为 -1 = 不集结，各走各的
    public List<long> army = new();
    public long lead = -1L;
    public int rally = -1;
    public double rally_since = -1d;
    public bool marching;
    // 已经抽过兵的边镇
    public List<long> relieved = new();
}
