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
    public PacifyRules pacify = new();
    public LevyRules levy = new();
    public ConductRules conduct = new();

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
        // 前朝亡后第几年到第几年之间会有人打旧国号起事
        public int years_min = 3, years_max = 60;
        // 一年起事的机会(每个前朝)：照例、治它故地的是异族加倍、当朝在末世再加倍
        public float chance = 0.04f;
        // 起事打旗号时自称前朝宗室的机会；前朝还有在世的宗室时真宗室出头的机会
        public float claim = 0.5f, real_share = 0.3f;
        // 声势：真宗室、冒名的义军多几成
        public float real_bonus = 0.6f, fake_bonus = 0.3f;
        // 冒名的一年被揭穿的机会(前朝正统后人还在世加倍)；揭穿了散几成人马
        public float expose = 0.15f, expose_loss = 0.4f;

        public float RiseChance(int years, bool foreign, bool crisis) =>
            years < years_min || years > years_max ? 0f : chance * (foreign ? 2f : 1f) * (crisis ? 2f : 1f);

        public float ExposeChance(bool heirAlive) => Clamp01(expose * (heirAlive ? 2f : 1f));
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
            _config.pacify ??= new PacifyRules();
            _config.levy ??= new LevyRules();
            _config.conduct ??= new ConductRules();
            return _config;
        }
    }
}
