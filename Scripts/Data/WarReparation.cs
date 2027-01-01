namespace EmpireCraft.Scripts.Data;

// 一笔战争赔款(见 WarReparationsSystem)：按月付给收款国，付不起顺延
public sealed class WarReparation
{
    public long creditor_kingdom_id = -1L;
    public long monthly;
    public int months_left;
    // 这一期付了一部分、还差多少；-1 = 这一期还没付过(旧档没有这一项，也按没付过算)
    public long owing = -1L;
}
