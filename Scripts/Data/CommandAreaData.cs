using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 都督区(存 EmpireData.command_areas，见 CommandAreaSystem)：一人统几国的兵，各国的城、税、官照旧
public sealed class CommandAreaData
{
    // 都督诸军：全国听调遣的军都归他(members 不记，按当时算)
    public bool supreme;
    // 持节的人(族谱身份)与他的本国；都督诸军的在朝，本国记 -1
    public long holder_identity_id = -1L;
    public long seat_kingdom_id = -1L;
    // 所统各国(第一个是本国)
    public List<long> members = new();
    public double since = -1d;
    // 跋扈 0~100
    public float defiance;
    // 战时、幼主在位拜的：战事停了、君主成年就交还；权臣自任的随权臣进退
    public bool wartime;
}
