namespace EmpireCraft.Scripts.Data;

// 一座港口城的船队账(见 BoatLedger)：纯净地图下商船、渔船只记几艘，不生成原版船。
// 上限同原版：每座码头每类至多 1 艘，所以各类至多 = 城里码头数
public class PortBoats
{
    public int trading;
    public int fishing;

    public bool ShouldSerializetrading() => trading != 0;
    public bool ShouldSerializefishing() => fishing != 0;

    public int Total => trading + fishing;
}
