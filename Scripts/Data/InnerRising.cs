using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 西方王国里自家人起兵的一场仗(摄政、教派共用，见 InnerWar.Rise)：自立的那一国、哪场仗、分出的胜负(-1 = 没分)、
// 开打时本国的城、都城、起兵一方开头占几成
public class InnerRising
{
    public long realm = -1L, war = -1L, capital = -1L;
    public int verdict = -1;
    public float start_held;
    public List<long> cities;
}
