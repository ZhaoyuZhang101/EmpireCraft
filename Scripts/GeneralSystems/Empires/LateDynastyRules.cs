using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 末年诸事的数(见 LateDynasty)：根目录 LateDynastyRules.json，一条一节。算法只认数，不碰世界对象
public sealed class LateDynastyRules
{
    public EpidemicRules epidemic = new();
    public StipendRules stipend = new();
    public CoinageRules coinage = new();
    public DikeRules dike = new();
    public MutinyRules mutiny = new();
    public ProphecyRules prophecy = new();
    public PretenderRules pretender = new();
    public RighteousRules righteous = new();
    public PacifyRules pacify = new();
    public LevyRules levy = new();
    public ConductRules conduct = new();
    public MineRules mines = new();
    public SaltRules salt = new();
    public PirateRules pirate = new();
    public PenanceRules penance = new();
    public EunuchRules eunuch = new();
    public LoyalistRules loyalist = new();
    public UpbringingRules upbringing = new();
    public PrincesRules princes = new();

    // 大疫(见 EpidemicSystem)
    public sealed class EpidemicRules
    {
        public bool enabled = true;
        // 每月起疫的机会：连荒的城、被围的城；受了疫灾的城当场起疫(见 DisasterSystem)
        public float famine_chance = 0.002f, siege_chance = 0.01f;
        // 疫势(0~1)：起时几成，头几个月每月涨几成，之后每月落几成，落到几成以下疫散
        public float start = 0.4f, rise = 0.2f, fade = 0.1f, end_line = 0.08f;
        public int rise_months = 3;
        // 疫势满时每月死几成人；进了近代乘几成
        public float death = 0.03f, modern_factor = 0.3f;
        // 每月传给邻城的机会(乘本城疫势)：修通的官道、没路的邻城
        public float road_spread = 0.08f, near_spread = 0.02f;
        // 军：驻在疫城的军染上的机会、染疫的军把疫带进没疫的城的机会、每月折几成兵(乘疫势)、军中疫几个月才散
        public float corps_catch = 0.3f, corps_spread = 0.15f, corps_loss = 0.02f;
        public int corps_months = 3;
        // 疫过几年不再染
        public int immune_years = 10;
        // 疫城安定度扣多少(乘疫势)
        public float stability = 12f;
        // 疫城占全帝国几成以上，每年推高王朝积弊多少(乘疫城占比)
        public float strain = 2f;

        public float Next(float level, int months) =>
            months <= rise_months ? Clamp01(level + rise) : Clamp01(level - fade);

        public bool Ends(float level, int months) => months > rise_months && level < end_line;

        public float Deaths(float level, bool modern) => Clamp01(level) * death * (modern ? modern_factor : 1f);

        public float Spread(float level, bool road) => Clamp01(level) * (road ? road_spread : near_spread);
    }

    // 宗禄(见 RoyalStipend)
    public sealed class StipendRules
    {
        public bool enabled = true;
        // 一人几份：亲王郡王、三代以内的近支、其余疏属
        public float prince_shares = 20f, near_shares = 3f, kin_shares = 1f;
        // 一份每年吃朝廷岁入的几成；宗禄合计至多吃岁入几成
        public float share_rate = 0.0015f, max_share = 0.6f;
        // 一座城每回收税至多先扣几成给就地的宗室，扣不完的年底由国库补，国库也补不上就欠着
        public float local_cap = 0.6f;
        // 供养宗室以后多给几成；限宗禄每回减到几成、至多减到几成
        public float feed_bonus = 1.5f, cut_factor = 0.5f, cut_floor = 0.25f;
        // 宗禄每占岁入一成，冗费积弊每年涨多少(见 MaladySystem)
        public float bloat = 1.5f;
        // 欠着的宗禄每占一成，贵族怨气每年涨多少
        public float noble_arrears = 4f;
        // 宗禄占岁入几成以上才有人上奏限禄
        public float reform_line = 0.15f;

        public float Shares(bool prince, bool near) => prince ? prince_shares : near ? near_shares : kin_shares;

        // 一年该给的宗禄
        public float Owed(float shares, float income, float factor) =>
            Math.Max(0f, Math.Min(income * max_share, shares * share_rate * income * Math.Max(0f, factor)));

        public float Cut(float factor) => Math.Max(cut_floor, factor * cut_factor);
    }

    // 钱法(见 CoinageSystem)
    public sealed class CoinageRules
    {
        public bool enabled = true;
        // 国库余钱不够补几个月的亏空就铸劣钱、滥发钞
        public float deficit_months = 3f;
        // 一回败坏几成、至多几成；当年多进岁入的几成(钱越烂进得越少)
        public float step = 0.15f, max = 0.9f, gain = 0.25f;
        // 不再铸劣钱的年头每年自己回几成
        public float recover = 0.02f;
        // 败坏满时：苛政加多少、互市商税少几成、安定度扣多少、王朝积弊每年加多少；商人、农民怨气每年各涨多少
        public float harsh = 20f, trade = 0.4f, stability = 8f, strain = 0.6f, merchant = 6f, peasant = 4f;
        // 败坏几成以上才有人上奏整顿；整顿收兑旧钱花岁入的几成，败坏去掉几成
        public float reform_line = 0.3f, reform_cost = 0.3f, reform_cut = 0.7f;

        public bool Short(float money, float monthlyDeficit) => monthlyDeficit > 0f && money < monthlyDeficit * deficit_months;

        public float Debase(float level) => Math.Min(max, Clamp01(level) + step);

        public float Gain(float income, float level) => Math.Max(0f, income) * gain * (1f - Clamp01(level));

        public float Recover(float level) => Math.Max(0f, Clamp01(level) - recover);

        public float Reform(float level) => Clamp01(level) * (1f - Clamp01(reform_cut));

        public float TradeFactor(float level) => 1f - trade * Clamp01(level);
    }

    // 河工(见 DikeSystem)
    public sealed class DikeRules
    {
        public bool enabled = true;
        // 城里的水(见 CityGeographySystem.River)到几成才算沿河的城
        public float min_river = 0.35f;
        // 河堤每年坏几成：照例、吏治积弊满时另加、打着仗另加、国库空了另加
        public float decay = 0.03f, graft = 0.05f, war = 0.02f, bankrupt = 0.04f;
        // 河堤全坏时一座沿河的城一年决口的机会(乘城里的水)；一个帝国一年至多决几城
        public float flood = 0.12f;
        public int max_floods = 4;
        // 决口：死几成人(大决)、冲走几成存粮、毁几成村镇(大决)
        public float flood_death = 0.04f, flood_food = 0.5f, raze = 0.3f;
        // 河堤坏到几成以下有人上奏治河；治河每座沿河的城记几分工役(大兴土木)
        public float works_line = 0.6f, works_labor = 0.4f;
        // 末世治河，民夫聚在一处，就地起事的机会
        public float works_unrest = 0.25f;
        // 决口当年安定度扣多少(大决，中、小按级折)
        public float stability = 10f;

        public float Decay(float dike, float graftSeverity, bool atWar, bool broke) =>
            Clamp01(dike - decay - graft * Clamp01(graftSeverity) - (atWar ? war : 0f) - (broke ? bankrupt : 0f));

        public float FloodChance(float dike, float river)
        {
            float worn = 1f - Clamp01(dike);
            return flood * worn * worn * Clamp01(river);
        }

        // 决口几级：堤坏七成以上大决，四成以上中决
        public int FloodLevel(float dike) => 1f - Clamp01(dike) >= 0.7f ? 3 : 1f - Clamp01(dike) >= 0.4f ? 2 : 1;
    }

    // 戍卒哗变、裁驿裁兵(见 GarrisonMutiny)
    public sealed class MutinyRules
    {
        public bool enabled = true;
        // 戍满几年还不得归；欠饷几成以上、或连欠几个月
        public float term_years = 6f, arrears = 0.25f;
        public int unpaid_months = 2;
        // 一年哗变的机会：过期一个戍期加一份，欠饷每一成加一份
        public float chance = 0.15f, max_chance = 0.6f;
        // 家乡离镇城至少几块地才想家
        public float far = 30f;
        // 哗变的戍卒每月往家乡打一城的机会；家乡打不下、走够几个月就地成了流寇
        public float march_chance = 0.6f;
        public int march_months = 24;
        // 裁驿裁兵：管几年；养路钱打几折；裁掉常备军的几成；被裁的人给起事添几成声势
        public int cut_years = 10;
        public float road_factor = 0.5f, disband_share = 0.2f, laid_off = 0.3f;

        public float Chance(float years, float shortfall, int unpaid)
        {
            if (years < term_years || shortfall < arrears && unpaid < unpaid_months) return 0f;
            float overdue = (years - term_years) / Math.Max(1f, term_years);
            return Math.Min(max_chance, chance * (1f + overdue + Clamp01(shortfall) * 4f));
        }
    }

    // 谶语(见 ProphecySystem)
    public sealed class ProphecyRules
    {
        public bool enabled = true;
        // 王朝积弊到几成(或正统崩坏)以后，一年冒出谶语的机会；谶语传几年
        public float pressure = 60f, chance = 0.12f;
        public int years = 40;
        // 应谶的姓起事，义军多几成声势
        public float rebel_bonus = 0.5f;
        // 君主猜忌这个姓的名臣名将，猜忌长得快几倍(见 ThroneSuspicion)
        public float suspicion = 2.5f;
        // 一年诛杀同姓重臣的机会：寻常之君，贤君不杀、暴君加倍、多疑再乘一倍半
        public float purge = 0.2f;
        // 诛了重臣，官员怨气涨多少
        public float officer = 3f;

        public float PurgeChance(int temper, bool paranoid) => Clamp01(purge * Math.Max(0, temper) * (paranoid ? 1.5f : 1f));
    }

    // 冒名宗室、遗民复国(见 PretenderSystem)
    public sealed class PretenderRules
    {
        public bool enabled = true;
        // 前朝亡后头几年还没人打旧国号起事；没有总年限，翻篇看朝代(见 FormerDynasties)
        public int years_min = 3;
        // 一年起事的机会：头 fresh_years 年 fresh_chance，再过 fade_years 年淡到 chance，不归零；
        // 治它故地的皇族是异族，这两段年数都乘 foreign_span、机会加倍；当朝在末世再加倍；短命的前朝按分量打折，至多打到 appeal_min
        public float chance = 0.02f, fresh_chance = 0.1f, appeal_min = 0.3f;
        public int fresh_years = 20, fade_years = 40;
        public float foreign_span = 3f;
        // 前朝的分量：国祚满 full_years 年算 1，做过天下共主另加 sovereign_weight
        public float full_years = 100f, sovereign_weight = 0.5f;
        // 后来的一朝在同一块帝国法理上撑满几年(或做过天下共主)才算坐稳过；它比前朝至少晚亡这么多年
        public int successor_years = 10;
        // 起事打旗号时自称前朝宗室的机会；前朝还有在世的宗室时真宗室出头的机会
        public float claim = 0.5f, real_share = 0.3f;
        // 声势：真宗室、冒名的义军多几成
        public float real_bonus = 0.6f, fake_bonus = 0.3f;
        // 冒名的一年被揭穿的机会(前朝正统后人还在世加倍)；揭穿了散几成人马
        public float expose = 0.15f, expose_loss = 0.4f;

        public float Weight(int reign, bool sovereign) =>
            Clamp01(reign / Math.Max(1f, full_years)) + (sovereign ? sovereign_weight : 0f);

        // gap：后来的一朝比前朝晚亡几年
        public bool Succeeds(int reign, bool sovereign, bool sameCore, int gap) =>
            gap >= successor_years && (sovereign || sameCore && reign >= successor_years);

        public float RiseChance(int years, bool foreign, bool crisis, float weight)
        {
            if (years < years_min) return 0f;
            float span = foreign ? Math.Max(1f, foreign_span) : 1f;
            float faded = Clamp01((years - fresh_years * span) / Math.Max(1f, fade_years * span));
            return Clamp01((fresh_chance + (chance - fresh_chance) * faded) * (foreign ? 2f : 1f) * (crisis ? 2f : 1f) *
                           Math.Max(appeal_min, Clamp01(weight)));
        }

        public float ExposeChance(bool heirAlive) => Clamp01(expose * (heirAlive ? 2f : 1f));
    }

    // 异族王朝解体(见 ForeignCollapse)、共立前朝宗室(见 RighteousEmperor)
    public sealed class RighteousRules
    {
        public bool shatter = true, enabled = true;
        // 解体时自立的各国打前朝旗号的机会
        public float banner_share = 0.5f;
        // 解体几个月后开始寻访宗室、几年以内、每月的机会、同一旗号至少几国
        public int delay_months = 6, window_years = 12, min_banners = 1;
        public float chance = 0.08f;
        // 找不到真宗室时立冒名的机会；冒名的一年败露的机会
        public float fake = 0.5f, expose = 0.08f;
        // 没打旗号的各国每月投义军的机会，再乘下面奉不奉的机会
        public float enlist = 0.15f;
        // 没打旗号的各国奉不奉：照例的机会，与盟主交好加、交恶减多少
        public float follow = 0.55f, follow_opinion = 0.25f;
        // 盟主自立：几年以内不动，之后每年的机会；国力占各国合计 strong_share 以上乘 strong_factor，不到的乘 weak_factor
        public int grace_years = 3;
        public float seize = 0.15f, strong_share = 0.45f, strong_factor = 2f, weak_factor = 0.4f;
        // 弑君(不然受禅)的机会，暴君加、明君减多少
        public float slay = 0.5f, slay_temper = 0.35f;
        // 各国不服的机会：弑君、受禅；与盟主交好减、交恶加多少
        public float defy_slay = 0.65f, defy_abdicate = 0.3f, defy_opinion = 0.2f;
        // 皇位空几个月没人接，盟主另迎宗室
        public int vacancy_months = 2;

        public float FollowChance(bool friendly) => Clamp01(follow + (friendly ? follow_opinion : -follow_opinion));

        public float SeizeChance(int years, float share) =>
            years < grace_years ? 0f : Clamp01(seize * (share >= strong_share ? strong_factor : weak_factor));

        public float SlayChance(bool wise, bool tyrant) => Clamp01(slay + (tyrant ? slay_temper : wise ? -slay_temper : 0f));

        public float DefyChance(bool slain, bool friendly) =>
            Clamp01((slain ? defy_slay : defy_abdicate) + (friendly ? -defy_opinion : defy_opinion));
    }

    // 招抚流寇、受抚复叛(见 Pacification)
    public sealed class PacifyRules
    {
        public bool enabled = true;
        // 势穷：据着的城全被围，或兵不到朝廷正规军几成
        public float weak_share = 0.15f;
        // 肯受抚的机会：照例；全被围的乘几倍；首领有野心的乘几成
        public float accept = 0.6f, besieged_factor = 1.3f, ambitious_factor = 0.5f;
        // 兵到朝廷正规军几成、或据着几座城以上的，带着原部安插成一镇；不到的打散，兵编进官军
        public float garrison_share = 0.06f;
        public int garrison_cities = 2;
        // 抚饷：一年照这一镇的兵每人给多少(平时的军饷是 0.1，见 CityStabilityRules.CorpsAnnual)，从朝廷国库出；给不足算欠饷
        public float pay_per_man = 0.1f;
        // 一年复叛的机会：照例、欠饷那年另加；首领有野心、朝廷势衰(天命跌破几成，或京师被围)各乘几倍；至多几成
        public float relapse = 0.03f, relapse_unpaid = 0.25f, relapse_ambitious = 2f, relapse_weak = 2f, relapse_max = 0.8f;
        public int relapse_mandate = 30;
        // 被裁被调：削藩点到它时复叛的机会；裁驿裁兵时每一镇复叛的机会
        public float relapse_curbed = 0.7f, relapse_cut = 0.3f;
        // 受抚头几年不叛(被裁被调除外)；过了几年就当寻常军府，不再记着
        public int grace_years = 1, settle_years = 15;

        public bool Plight(bool besieged, float band, float court) => besieged || band < court * weak_share;

        public float AcceptChance(bool besieged, bool ambitious) =>
            Clamp01(accept * (besieged ? besieged_factor : 1f) * (ambitious ? ambitious_factor : 1f));

        public bool Garrison(float band, float court, int cities) => cities >= garrison_cities || band >= court * garrison_share;

        public int Pay(float men) => men <= 0f ? 0 : (int)Math.Ceiling(men * pay_per_man);

        public float RelapseChance(float years, bool unpaid, bool ambitious, bool weak)
        {
            if (years < grace_years || years >= settle_years) return 0f;
            float chance = relapse + (unpaid ? relapse_unpaid : 0f);
            return Math.Min(relapse_max, chance * (ambitious ? relapse_ambitious : 1f) * (weak ? relapse_weak : 1f));
        }
    }

    // 律令制帝国的地方募兵、督抚坐大(见 ProvincialLevy.Court)；八旗之国的团练成勇营另按 BannerRules
    public sealed class LevyRules
    {
        public bool enabled = true;
        // 最早的一场民变过了几年还没平才办；几年一处、至多几处
        public int years = 3, interval = 5, max = 4;
        // 募几成人：治所的百姓几成，至少多少
        public float people_share = 0.03f, people_min = 600f;
        // 天命跌破多少，办过募兵的督抚拥兵自重
        public int autonomy_mandate = 30;

        public bool Due(int rebellions, int rebellionYears, float yearsSinceLast, int raised) =>
            rebellions > 0 && rebellionYears >= years && raised < max && (yearsSinceLast < 0f || yearsSinceLast >= interval);

        public float People(float background) => Math.Max(people_min, background * people_share);
    }

    // 官军扰民(见 TroopConduct)
    public sealed class ConductRules
    {
        public bool enabled = true;
        // 扰得多凶(0~1)：欠饷或克扣几成、王朝积弊过了哪条线以后、在打仗，各占几分
        public float pay_weight = 0.6f, late_weight = 0.5f, war_weight = 0.1f, late_from = 50f;
        // 主将残暴(邪恶、嗜血、贪婪)乘几倍；仁厚正直乘几成；会治军(兵法到多少)乘几成
        public float cruel = 1.6f, kind = 0.6f, disciplined = 0.4f;
        public int discipline_warfare = 18;
        // 到几成以上才算扰民
        public float min_level = 0.15f;
        // 扰到的城：安定度扣多少、每月掠走存粮几成(都乘扰得多凶)；忠诚扣多少、记几年(逐年淡去)；流寇在这里裹挟人多几成
        public float stability = 10f, loot = 0.08f, loyalty = 20f, press_bonus = 0.5f;
        public int memory_years = 5, stability_months = 3;
        // 扰到几成以上进史书(一个国一年至多一条)
        public float history_level = 0.6f;

        public float Level(float pay, float pressure, bool atWar, float general)
        {
            float late = pressure <= late_from ? 0f : Clamp01((pressure - late_from) / Math.Max(1f, 100f - late_from));
            float level = Clamp01(pay) * pay_weight + late * late_weight + (atWar ? war_weight : 0f);
            level = Clamp01(level * general);
            return level < min_level ? 0f : level;
        }

        public float General(bool cruelTrait, bool kindTrait, int warfare) =>
            (cruelTrait ? cruel : 1f) * (kindTrait ? kind : 1f) * (warfare >= discipline_warfare ? disciplined : 1f);

        // 过了几年还剩几成
        public float Fade(float level, float years) => years >= memory_years ? 0f : Clamp01(level) * (1f - Math.Max(0f, years) / memory_years);
    }

    // 矿监税使(见 MiningCommissioners)
    public sealed class MineRules
    {
        public bool enabled = true;
        // 内帑紧：君主的私财不到国库几个月的进项
        public float purse_months = 3f;
        // 派到几座城、管几年
        public int cities = 8, years = 10;
        // 每月从城库里拿几成、一城一月至多多少
        public float take_share = 0.03f;
        public int take_max = 400;
        // 派去的城：安定扣多少；每城每年商人怨望涨多少
        public float stability = 6f, grievance = 0.6f;
        // 每城每年罢市、打死税监的机会(商人怨望满了乘几倍)；罢了几年，那几年商税、工税收不上来几成
        public float riot = 0.12f, riot_grievance = 1f, strike_loss = 0.6f;
        public int strike_years = 2;
        // 撤回：商人怨望降多少
        public float recall_relief = 6f;

        public bool Tight(long purse, float monthly) => monthly > 0f && purse < monthly * purse_months;

        public int Take(int cityMoney) => cityMoney <= 0 ? 0 : Math.Min(take_max, (int)(cityMoney * take_share));

        public float MonthlyRiot(float grievance) => Clamp01(riot / 12f * (1f + Clamp01(grievance / 100f) * riot_grievance));
    }

    // 私盐与盐枭(见 SaltSmuggling)
    public sealed class SaltRules
    {
        public bool enabled = true;
        // 盐铁专营管几年
        public int monopoly_years = 40;
        // 私盐几成(0~1)：专营时的底子、不专营时的底子；苛捐杂税每成加几分；王朝积弊过了哪条线以后加几分
        public float monopoly_base = 0.15f, free_base = 0.02f, levies_weight = 0.5f, late_weight = 0.3f, late_from = 50f;
        // 产盐之城的税流失几成(乘私盐几成)
        public float tax_loss = 0.5f;
        // 私盐过几成，产盐之城起事的是盐枭：兵多几成(乘私盐几成)、另带多少钱
        public float smuggler_line = 0.25f, smuggler_bonus = 0.8f;
        public int smuggler_money = 300;
        // 私盐过几成进史书(几年一条)
        public float history_line = 0.4f;
        public int history_years = 10;

        public float Level(bool monopoly, float levies, float pressure)
        {
            float late = pressure <= late_from ? 0f : Clamp01((pressure - late_from) / Math.Max(1f, 100f - late_from));
            return Clamp01((monopoly ? monopoly_base : free_base) + Clamp01(levies) * levies_weight + late * late_weight);
        }

        public float TaxFactor(float level) => 1f - Clamp01(level) * tax_loss;

        public bool Smuggler(float level) => level >= smuggler_line;

        public float Bonus(float level) => Smuggler(level) ? Clamp01(level) * smuggler_bonus : 0f;
    }

    // 海寇(见 PirateSystem)：不立国，据着沿海几处据点出海劫掠
    public sealed class PirateRules
    {
        public bool enabled = true;
        // 起：王朝积弊到多少以上，一个帝国一年起一股的机会；海禁时乘几成；一个帝国至多几股
        public float pressure = 50f, rise = 0.12f, ban_rise = 0.4f;
        public int max_bands = 2;
        // 起时多少人、多少船；一股至多几处据点
        public float start_men = 600f;
        public int start_ships = 6, max_bases = 3;
        // 每月从据点百姓里裹进几成人(海禁时乘几成)；每多少人养一条船、一月造几条、一处至多多少条
        public float grow = 0.004f, ban_grow = 0.3f, men_per_ship = 120f, ship_build = 0.5f;
        public int max_ships = 40;
        // 一处的人到多少分出新据点，分走几成
        public float split_men = 1500f, split_share = 0.35f;
        // 每几个月出海劫掠一回；劫多远的城(格)：还要同在据点所在海区或邻海区
        public int raid_months = 3;
        public float reach = 160f;
        // 劫掠成算：海寇的人 ÷ (海寇的人 + 城里官军 × 几倍)
        public float defend = 1.5f;
        // 劫成了：拿走城库几成钱、存粮几成、百姓几成；那城安定扣多少、记几个月
        public float loot_money = 0.15f, loot_food = 0.1f, loot_people = 0.01f, raid_stability = 15f;
        public int raid_months_memory = 6;
        // 劫不成，海寇折几成人
        public float repelled_loss = 0.15f;
        // 水师截击：成算 = 战船 ÷ (战船 + 海寇船 × 几成)；截住了海寇折几成船、几成人，水师折几成战船
        public float pirate_ship = 0.6f, intercept_ships = 0.3f, intercept_men = 0.15f, navy_loss = 0.1f;
        // 剿：每月折掉 驻在据点的官军 × 几成 的人；人少于多少据点就拔了
        public float suppress = 0.08f, clear_men = 150f;
        // 据点那座城：税收不上来几成、安定扣多少；驻防看它的威胁(同虎视眈眈的强邻)
        public float base_tax = 0.7f, base_stability = 15f, threat = 4f;
        // 海禁：管几年；沿海之城的贸易少几成；商人怨望涨多少
        public int ban_years = 15;
        public float ban_trade = 0.4f, ban_grievance = 10f;
        // 招抚：一股的人到多少以上带着据点安插成一镇(船成本镇水师)，不到的船并进官军水师、人散；
        // 肯受抚的机会：照例、两年内丢过据点或人不到起时那么多的、首领有野心的乘几成
        public float garrison_men = 2000f, accept = 0.5f, accept_cornered = 0.85f, ambitious_factor = 0.5f;
        public int cornered_years = 2;

        public float RiseChance(float pressureNow, bool banned) =>
            pressureNow < pressure ? 0f : Clamp01(rise * (banned ? ban_rise : 1f));

        public float Recruits(float background, bool banned) => Math.Max(0f, background) * grow * (banned ? ban_grow : 1f);

        public int ShipRoom(float men) => Math.Min(max_ships, (int)(Math.Max(0f, men) / Math.Max(1f, men_per_ship)));

        public float RaidOdds(float men, float garrison) => men <= 0f ? 0f : men / (men + Math.Max(0f, garrison) * defend);

        public float InterceptOdds(int warships, int ships) =>
            warships <= 0 ? 0f : warships / (warships + Math.Max(0, ships) * pirate_ship);

        public float Suppressed(float troops) => Math.Max(0f, troops) * suppress;

        public float AcceptChance(bool cornered, bool ambitious) =>
            Clamp01((cornered ? accept_cornered : accept) * (ambitious ? ambitious_factor : 1f));

        public bool Garrison(float men) => men >= garrison_men;
    }

    // 罪己诏与策免(见 PenanceSystem)：大灾、大败、京师失陷之后朝廷的应对
    public sealed class PenanceRules
    {
        public bool enabled = true;
        // 灾异的分量：疫城、饥荒之城、河决之城各占几成 × 多少；京师失陷、被围；一年丢了几成城 × 多少
        public float epidemic = 40f, famine = 30f, flood = 40f, capital_lost = 40f, capital_besieged = 15f, land_lost = 80f;
        // 攒到多少应对；每年淡去几成；应对过几年内不再
        public float line = 30f, fade = 0.5f;
        public int gap_years = 5;
        // 罪己诏：各城安定 +多少、帝国威望少几成、民怨降多少
        public float edict_stability = 8f, edict_renown = 0.05f, edict_grievance = 8f;
        // 策免：那一派怨望 +多少、民怨降多少
        public float dismiss_grievance = 20f, dismiss_relief = 4f;
        // 置若罔闻：民怨 +多少
        public float ignore_grievance = 8f;

        public float Weight(float epidemicShare, float famineShare, float floodShare, bool capitalLost, bool besieged, float lostShare) =>
            Clamp01(epidemicShare) * epidemic + Clamp01(famineShare) * famine + Clamp01(floodShare) * flood +
            (capitalLost ? capital_lost : besieged ? capital_besieged : 0f) + Clamp01(lostShare) * land_lost;

        public float Carry(float before, float added) => Math.Max(0f, before) * (1f - Clamp01(fade)) + Math.Max(0f, added);
    }

    // 宦官掌禁军：定策、先下手(见 EunuchCoup)
    public sealed class EunuchRules
    {
        public bool enabled = true;
        // 宦官定策：年幼的人选加多少分
        public float young_bonus = 40f;
        // 外朝请诛宦官时宦官先下手的机会：照例；禁军忠心(忠诚到多少)乘几倍；君主昏弱或年幼乘几倍；至多几成
        public float strike = 0.35f, strike_loyal = 1.5f, loyal_line = 60f, strike_weak = 1.5f, strike_max = 0.85f;
        // 先下手以后废立的机会(在位的是幼主不废)
        public float depose = 0.4f;

        public float StrikeChance(bool loyal, bool weakRuler) =>
            Math.Min(strike_max, strike * (loyal ? strike_loyal : 1f) * (weakRuler ? strike_weak : 1f));
    }

    // 殉国与不仕新朝(见 LoyalistSystem)
    public sealed class LoyalistRules
    {
        public bool enabled = true;
        // 殉国：亡国时朝中正直之臣几成殉国、宽厚之臣几成；至多几人
        public float martyr = 0.35f, martyr_kind = 0.12f;
        public int martyr_max = 6;
        // 不仕新朝：前朝故地几年里名士不肯出仕；补官推不出人的机会、城的忠诚扣多少(都逐年淡去)
        public int years = 25;
        public float refuse = 0.5f, loyalty = 15f;

        public float Share(float yearsSince) => yearsSince < 0f || yearsSince >= years ? 0f : 1f - yearsSince / years;

        public float RefuseChance(float yearsSince) => Clamp01(refuse * Share(yearsSince));

        public float LoyaltyPenalty(float yearsSince) => loyalty * Share(yearsSince);
    }

    // 君主的成长环境(深宫之弊，见 RulerQualitySystem.PalaceDecay)：越大越难出明君、越容易出昏暴之君，负数是加成。
    // 2026-12-23 用户"调低后期概率"：以前每百年加 1、积弊满加 0.67、封顶 1.5，两百年的老朝里明君只剩百分之三
    public sealed class UpbringingRules
    {
        // 开国前出生、在马上民间长大的；立国头 early_years 年里长大的二三代
        public float founder = -0.3f, early = -0.1f;
        public int early_years = 60;
        // 之后的底数、每百年加多少、王朝积弊满(100)时加多少、至多多少
        public float later = 0.1f, per_century = 0.5f, strain = 0.33f, most = 0.7f;

        // courtAge 朝廷年岁，rulerAge 君主年纪，pressure 王朝积弊(0~100)
        public float Decay(int courtAge, int rulerAge, float pressure)
        {
            if (courtAge <= rulerAge) return founder;
            float strained = strain * Clamp01(pressure / 100f);
            float decay = courtAge < early_years ? early + strained
                : later + (courtAge - early_years) / 100f * per_century + strained;
            return Math.Min(most, decay);
        }
    }

    // 诸王之乱：新君弱、藩王强时并起争位(见 PrinceStruggleSystem.YearlyPrinces)
    public sealed class PrincesRules
    {
        public bool enabled = true;
        // 新君即位几年以内；同一朝闹过一回隔几年
        public int reign_years = 8, cooldown_years = 20;
        // 每年的机会 = 底数 × 新君有多弱，至多几成
        public float chance = 0.08f, chance_most = 0.3f;
        // 新君有多弱：年幼、庸弱、昏聩荒淫暴虐；受制于权臣外戚的另加
        public float minor = 1.5f, weak = 0.7f, unfit = 1.2f, controlled = 0.7f;
        // 藩王个人的实力(名望、统兵、年纪)至少是新君几成；至少几家、至多几家；合起来的国力至少是朝廷几成
        public float rise_ratio = 0.6f;
        public int least = 2, most = 8;
        public float power_share = 0.4f;
        // 最强的 least 家必起，余下每家跟着起兵的机会
        public float join_chance = 0.6f;

        public bool Fresh(int years) => years >= 0 && years < reign_years;

        public float Weakness(bool isMinor, bool isWeak, bool isUnfit, bool isControlled) =>
            (isMinor ? minor : isUnfit ? unfit : isWeak ? weak : 0f) + (isControlled ? controlled : 0f);

        public float Chance(float weakness) => weakness <= 0f ? 0f : Math.Min(chance_most, chance * weakness);

        public bool Strong(int count, double princesPower, double courtPower) =>
            count >= least && princesPower >= courtPower * power_share;
    }

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    public const string FileName = "LateDynastyRules.json";
    private static LateDynastyRules _config;

    public static LateDynastyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<LateDynastyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][末年] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            _config ??= new LateDynastyRules();
            _config.epidemic ??= new EpidemicRules();
            _config.stipend ??= new StipendRules();
            _config.coinage ??= new CoinageRules();
            _config.dike ??= new DikeRules();
            _config.mutiny ??= new MutinyRules();
            _config.prophecy ??= new ProphecyRules();
            _config.pretender ??= new PretenderRules();
            _config.righteous ??= new RighteousRules();
            _config.pacify ??= new PacifyRules();
            _config.levy ??= new LevyRules();
            _config.upbringing ??= new UpbringingRules();
            _config.princes ??= new PrincesRules();
            _config.conduct ??= new ConductRules();
            _config.mines ??= new MineRules();
            _config.salt ??= new SaltRules();
            _config.pirate ??= new PirateRules();
            _config.penance ??= new PenanceRules();
            _config.eunuch ??= new EunuchRules();
            _config.loyalist ??= new LoyalistRules();
            return _config;
        }
    }
}
