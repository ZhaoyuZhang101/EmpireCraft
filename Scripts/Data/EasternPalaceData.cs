using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 东宫(见 EasternPalace)：哪位太子的、三位属官、有没有监国。旧档没有这一份，照空的读
public class EasternPalaceData
{
    // 太子的族谱编号(-1 = 还没有东宫)
    public long heir = -1L;
    // 属官：职名(tutor、intendant、companion) → 人物编号
    public Dictionary<string, long> staff = new();
    // 监国的缘由：old 年迈、idle 怠政、away 出行在外；空 = 没有监国
    public string regency = "";
    public double regency_since = -1d;
    // 上回被收回大政的时间
    public double revoked_at = -1d;
}
