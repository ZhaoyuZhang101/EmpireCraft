using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 草原(见 NomadRaidSystem)：每国一份，存在 KingdomExtraData.steppe 里，随存档保存；旧档没有这项，第一次结算时补出来
public sealed class SteppeState
{
    // 上次结算的草原压力与四项构成(纪元、牲畜粮食、国库、互市岁币)、结算时间；-1 = 还没算过
    public float pressure;
    public float era, herd, treasury, market;
    public double pressure_at = -1d;
    // 头一次被看到的时间(互市断绝从这时起算)
    public double watch_since = -1d;
    // 盟主威望：率众劫掠得胜几回(打输减一)；记的是哪位首领，换了人从零算
    public int prestige;
    public long prestige_ruler_id = -1L;
    // 上次出兵劫掠(发起或应召)的时间、正在打的劫掠战；-1 = 没有
    public double last_raid_at = -1d;
    public long raid_war_id = -1L;
    // 岁币：上次看到的出钱帝国；岁币停了(到期、付不起)记下原来出钱的国(核心)与时间
    public long tribute_payer_id = -1L;
    public long tribute_cut_from = -1L;
    public double tribute_cut_at = -1d;
    // 互市：上次得市易之利的时间、对方(见 FrontierRelations)
    public double market_at = -1d;
    public long market_partner_id = -1L;
    // 买和开的互市：与哪国(定居一方的核心)、开市的时间；十年内劫掠过也照样通市
    // (旧档只有一份，头一回用到时并进 market_treaties)
    public long market_treaty_with = -1L;
    public double market_treaty_at = -1d;
    // 互市条约：对方(核心) → 开市的时间，各家各算各的
    public Dictionary<long, double> market_treaties;
    // 劫掠收场后待办(下个月办，不在战争收尾那一帧里改帝国、开仗)：成雄主转汗国与要并入的各部；被打退后要反目的各部
    public bool hero_pending;
    public List<long> hero_members;
    // 成雄主的缘由：空 = 劫掠得手；rising = 内迁起兵(见 NomadRising)
    public string hero_cause;
    public List<long> rift_members;
    // 争草场(见 SteppeOrderSystem)：与哪国、上回开打的时间(同一对十年内不再打)
    public Dictionary<long, double> feud_at;
    // 依附强部(见 SteppeOrderSystem)：自愿依附的汗国、依附的时间、当时(或上回看到)的大汗；-1 = 没有
    public long attached_empire_id = -1L;
    public double attached_at = -1d;
    public long attached_khan_id = -1L;
    // 朝贡换赏赐(见 SteppeOrderSystem)：上回得赏赐的时间与宗主(核心)；赏赐断了的时间与那家宗主；-1 = 没有
    public double gift_at = -1d;
    public long gift_from = -1L;
    public double gift_cut_at = -1d;
    public long gift_cut_from = -1L;
    // 中原有隙(见 SteppeSouthRules)：上回结算时压力里这一项多少分、最衰的是哪家(帝国记核心)；旧档没有这项按 0 / -1
    public float opening;
    public long opening_realm_id = -1L;
    // 借兵(见 NomadHire)：应谁之请、为哪场仗出兵，许了哪几座城(空 = 许钱)、许多少钱、应请的时间；-1 = 没有
    public long hire_war_id = -1L;
    public long hire_client_id = -1L;
    public List<long> hire_cities;
    public long hire_money;
    public double hire_at = -1d;
    // 仗打完了：0 = 还没打完，1 = 借兵一方没输(该给)，2 = 输了(约作废)
    public int hire_due;
    // 赖了借兵之账的那家(核心或独立的国)与时间：劫掠时这家分数加倍、草原压力照岁币停付算
    public long hire_grudge_id = -1L;
    public double hire_grudge_at = -1d;
    // 雄主上回亲自南下的时间(见 NomadCampaign)；-1 = 没有，旧档没有这项按 -1
    public double campaign_at = -1d;
    // 与中原(见 SteppeContest)：寇各家的边积的怨(记核心编号)；诸部合势(满 100 推大汗)、上回被推为大汗的时间；
    // 中原各家(记核心)上回拿主意应对它的时间、正为它集结着要出塞的那家；上回结算时得着好处降了几分压力。旧档没有这几项按没有算
    public Dictionary<long, float> heat;
    public float unite;
    public double united_at = -1d;
    public Dictionary<long, double> policy_times;
    public long policy_pending = -1L;
    // 共推为大汗时相连的那一片草原有哪些部(称汗成了才一起记 united_at)
    public List<long> hero_region;
    // 雄主亲征正集结着要打哪国；真开了战才算亲征过一回(见 NomadCampaign.OnWarStarted)
    public long campaign_target = -1L;
    public float favor;
}

// 争草场之战(见 SteppeOrderSystem)：存在 WarExtraData.pasture 里
public sealed class PastureFeudState
{
    public long attacker_id = -1L, defender_id = -1L;
    public string attacker_name = "", defender_name = "", city_names = "";
    // 争的城(守方挨着攻方的非都城，至多两座)
    public List<long> city_ids = new();
    public bool settled;
}

// 劫掠之战(见 NomadRaidSystem)：存在 WarExtraData.raid 里
public sealed class RaidWarState
{
    public long leader_id = -1L;
    public string leader_name = "";
    public string target_name = "";
    // 出兵各部与出兵多少(开战时的兵力，战利品照此分)
    public List<long> members = new();
    public Dictionary<long, float> troops = new();
    // 要洗劫几城才算抢够；已洗劫几城(屯田的边城算半座)、洗劫过的城
    public float goal = 1f;
    public float sacked;
    public List<long> sacked_cities = new();
    // 守方长城关隘之固(0~1)：抢得少、折损大
    public float defense;
    // 从何时起算一年退兵(新开的劫掠之战 = 开战时；旧档里打着的 = 读档后头一回看到时，免得读档就成批收场)
    public double started_at = -1d;
    // 头一支军踏进守方地界的时候，一年退兵从这时算起；还没到为 -1(旧档里打着的照样现查)
    public double reached_at = -1d;
    // 战利品合计(金帛、粮、人口)
    public int loot_money;
    public int loot_food;
    public int loot_people;
    // 买和：0 没买；1 金帛；2 互市；3 和亲岁币
    public int bought_off;
    public int ransom;
    // 以战养乱：汗国有内乱、国库空而南下，打输了乱得更厉害(见 NomadRaidSystem.Diverts)；旧档没有这项按否
    public bool diversion;
    public bool settled;
}
