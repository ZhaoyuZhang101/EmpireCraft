namespace EmpireCraft.Scripts.Layer
{
    // 受禅之后待定下场的旧君(见 FallenDynastySystem)：记在新朝帝国上，隔几个月由当今看性情、看前朝余威定弑不弑。
    // 旧存档没有这一项，读进来是空表
    public class DeposedSovereign
    {
        // 旧君(受封的那一位)：单位编号、族谱身份
        public long actor_id { get; set; } = -1L;
        public long identity_id { get; set; } = -1L;
        // 前朝皇族、新朝皇族(换了姓又被篡、宗室复辟了就作罢)
        public long clan_id { get; set; } = -1L;
        public long usurper_clan_id { get; set; } = -1L;
        // 旧国号(史书写的是旧号)
        public string dynasty { get; set; } = "";
        // 受禅的时候、隔几个月定下场
        public double at { get; set; } = -1d;
        public int months { get; set; } = 12;
        // 前朝做过天下共主：弑了旧君、后嗣也没了，另立疏属奉祀
        public bool sovereign { get; set; }
    }
}
