using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 近代外交(见 GeneralSystems/Diplomacy/Modern)：邦交、承认、条约、危机、公会议案、谍报。挂在 WorldOrderData.diplomacy 上随存档记，
// 旧档没有就从无到有。国家一律记帝国编号
public class ModernDiplomacyData
{
    // 已经在国际上立足的国家：不在里头的新立之国要一国国争取承认
    public List<long> known = new List<long>();
    public List<RelationData> relations = new List<RelationData>();
    public List<RecognitionData> recognitions = new List<RecognitionData>();
    public List<TreatyData> treaties = new List<TreatyData>();
    public List<GrudgeData> grudges = new List<GrudgeData>();
    public int next_crisis_id = 1;
    public List<CrisisData> crises = new List<CrisisData>();
    // 有热线的几对国家
    public List<HotlineData> hotlines = new List<HotlineData>();
    public int next_motion_id = 1;
    public List<MotionData> motions = new List<MotionData>();
    public List<StationData> stations = new List<StationData>();
    // 一年结一次的轮转：这一年看哪一份
    public int turn;
}

// 两国邦交：a < b；0 断交 1 未建交 2 代办 3 大使 4 盟好(见 EnvoySystem)
public class RelationData
{
    public long a = -1L, b = -1L;
    public int level;
    public double since = -1d;
    // 亲自定的：几年内当局不改
    public bool by_player;
}

// 一国待各国承认：0 新立之国 1 革命政权；已承认它的国家
public class RecognitionData
{
    public long subject = -1L;
    public int reason;
    public double since = -1d;
    public List<long> yes = new List<long>();
}

// 条约：0 互不侵犯 1 共同防御 2 贸易 3 驻军 4 军控(见 TreatySystem)。驻军是 a 驻在 b；imposed 是公会维和立下的，谁也撕不得
public class TreatyData
{
    public int kind;
    public long a = -1L, b = -1L;
    public double since = -1d;
    public int years;
    public bool imposed;
    // 驻军每年付给东道国多少
    public int rent;
}

// 一笔旧怨(或旧情)：from 记着 to；value 随年月淡去
public class GrudgeData
{
    public long from = -1L, to = -1L;
    public int value, years;
    public double since = -1d;
    public string kind = "";
}

public class HotlineData
{
    public long a = -1L, b = -1L;
}

// 一场外交危机(见 CrisisSystem)：a 发难、b 应对。0 领土 1 代理人 2 核 3 边境 4 军备
public class CrisisData
{
    public int id;
    public int kind;
    public long a = -1L, b = -1L;
    // 0 抗议 1 通牒 2 动员 3 对峙；轮到谁(0 = a，1 = b)；这一步几时到期
    public int stage;
    public int turn = 1;
    public double since = -1d, due = -1d, ended = -1d;
    // 所争的城(领土危机)与当时的名字
    public long city = -1L;
    public string stake = "";
    // 调停的国家；调停过没有
    public long mediator = -1L;
    public bool mediated;
    // 收场：0 还没完 1 a 得遂 2 b 得遂 3 各让一步 4 打起来了
    public int outcome;
    public string name_a = "", name_b = "";
}

// 公会的一件议案(见 WorldOrderSystem.Motions)：0 谴责 1 制裁 2 停火 3 维和 4 接纳 5 代表权
public class MotionData
{
    public int id;
    public int kind;
    public long proposer = -1L, target = -1L;
    // 停火、维和、制裁里的另一方；代表权里现占着席的国
    public long other = -1L;
    public double since = -1d, due = -1d, ended = -1d;
    // 各国的票：1 赞成 -1 反对 0 弃权；pinned 是亲自定的，locked 不再按形势改
    public Dictionary<long, int> votes = new Dictionary<long, int>();
    public List<long> pinned = new List<long>();
    // 拉票添的分量
    public Dictionary<long, int> canvassed = new Dictionary<long, int>();
    // 收场：0 还没完 1 通过 2 票数不够 3 被否决
    public int outcome;
    public long vetoed_by = -1L;
    public string name_target = "", name_other = "", name_proposer = "";
}

// 情报站：owner 设在 target 的；根底 0~100；正在办的事(-1 = 没有)与到期
public class StationData
{
    public long owner = -1L, target = -1L;
    public double since = -1d;
    public float depth;
    public int op = -1;
    public double due = -1d;
    public int done, blown;
    // 亲自设的：当局不撤
    public bool by_player;
}
