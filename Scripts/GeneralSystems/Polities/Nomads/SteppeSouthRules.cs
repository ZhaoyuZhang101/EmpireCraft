using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 中原衰弱时游牧南下的数值与算法(根目录 SteppeSouthRules.json；用户 2026-12-22 问"为什么游牧没有南下的动力"，举唐末、西晋五胡，
// 问答四项全选推荐)。算法只认数，不碰世界对象；用在哪里：
//   · 中原有隙(Gap，0~1)：接壤的定居帝国正统低、积弊深、诸王内战、藩镇割据——算进草原压力(NomadRaidSystem.Assess)，
//     劫掠这样的国得手时出雄主的机会加成(NomadRaidSystem.Hero)；
//   · 衰到底(CoreOpen)：雄主可打中央直辖的边城；比兵力只算肯来救的成员(NomadSouth.ReliefPower)；
//   · 内迁起兵(五胡，NomadRising)：中原大乱时帝国里的游牧之地就地起兵立国，首领称雄主；
//   · 借兵(NomadHire)：内战落了下风的一方向游牧借兵，事后割边城或给钱，赖账游牧记仇。
public sealed class SteppeSouthRules
{
    // ── 中原有隙 ──
    // 正统从多少起算、到多少算满，满时占几成
    public float legit_from = 50f, legit_floor = 10f, legit_weight = 0.45f;
    // 积弊从多少起算(到 100 满)，满时占几成
    public float strain_from = 50f, strain_weight = 0.2f;
    // 诸王内战、叛军打着朝廷时加几成
    public float civil_war = 0.3f;
    // 诸王之乱打得越久隙越大(用户 2026-12-23：八王之乱是游牧入中原的开场)：每打一年再加几成，至多再加几成
    public float princes_per_year = 0.08f, princes_most = 0.4f;
    // 割据、离心的成员占帝国城数的比例 × 几成
    public float split_weight = 0.35f;
    // 诸国并立(用户 2026-12-24 "为什么这种时候游牧不南下"：中原裂成十几朝，各朝新立、正统高积弊低，逐家算都没有隙)：
    // 华夏天下乱世(没有共主)时，最强一家占天下城数到 united_share 算快一统、不加，低到 split_share 算四分五裂、加满 divided_weight。
    // 满分裂加 15.75 分压力，单这一项起不了兵，国库亏空的才过门槛；雄主亲征的门槛(campaign_gap)单这一项就够
    public float united_share = 0.5f, split_share = 0.2f, divided_weight = 0.35f;
    // 有隙满 1 时草原压力加几分(起兵门槛 40，见 SteppeRules.RaidThreshold)：隙到九成(唐末那样正统十几、割据近九成)单这一项就够；
    // 隙不到九成还要有点别的难处——国库亏空、牲畜不足。以前定 35，试跑里唐衰到底十年，回纥压力一直卡在 37~38，一次没南下
    public float pressure_max = 45f;

    // ── 雄主 ──
    // 盟主每回劫掠得手掷一次：头一胜的机会、每多一胜加多少、至多多少。
    // 原来两胜才有 10%、打输清零，约 275 年才出一个；2026-12-22 改头一胜 15%、至多 60%，实玩一局得手 14 回仍没出一个，次日再调高
    public float hero_first = 0.25f, hero_step = 0.15f, hero_most = 0.7f;
    // 劫掠有隙之国得手：出雄主的机会再加 有隙 × hero_bonus
    public float hero_bonus = 0.25f;
    // 单国劫掠本来不掷雄主；对方有隙到多少起也掷，机会打几折(2026-12-23 由五成隙、对折放宽)
    public float single_hero_gap = 0.3f, single_hero_share = 0.7f;
    // 游牧扩张的议程紧迫度(朝堂一回只推一条诉求，按议程分挑；以前游牧扩张是 0，总排在赈济 20、谋求统一 15~25 后面，
    // 试跑里雄主汗国候选、前提都过了也从没提上来)：雄主在位才有，底数 + 四邻最大的有隙 × agenda_gap
    public float agenda_hero = 12f, agenda_gap = 20f;

    // ── 入主之后采纳中原制度(见 CompositeEmpireService.GetAdoptionStatus) ──
    // 据有那种文化天下法理的几分之一(离草每档分母再加 1)；或据地而治：据 adopt_titles 块、治下那种文化的人占 adopt_people 以上。
    // 天命门槛 adopt_mandate，离草每档低 5。以前要过半、天命 40，抽看三份存档没有一个外族王朝采纳过，国号也就改不了
    public int adopt_divisor = 3, adopt_titles = 3, adopt_mandate = 25;
    public float adopt_people = 0.4f;

    // ── 南下目标 ──
    // 雄主兵力要比挨打的那国强几倍，且不少于肯来救的(挨打的、中央、与它接壤的听调成员)几成
    public float south_lead = 1.5f, south_relief_share = 0.5f;

    // ── 雄主亲征(见 NomadCampaign) ──
    // 游牧扩张这条诉求只挂在同化派上、又要当权派来提：试跑里两成的雄主年份朝中没有同化派，有也常不当权，
    // 雄主挨着衰到底的唐十几年不南下。四邻有隙到 campaign_gap、手上没在打游牧扩张、campaign_cooldown_years 年一回，雄主自己发兵
    public float campaign_gap = 0.3f;
    public int campaign_cooldown_years = 3;
    // 已经占着定居之地的，几年就再来一回
    public int press_years = 1;
    // 骑兵到对方肯来救的兵几倍，不看它有没有隙、正统高低，中央也打得
    public float core_open_force = 1.2f;

    // ── 衰到底 ──
    // 正统低于多少、或有隙到多少，雄主的游牧扩张可打中央直辖的边城
    public float core_open_legit = 30f, core_open_gap = 0.7f;
    // 诸国并立到几成(见 Division)起，中央也打得：各朝多半只有中央一国，不放开就无城可打；兵力照旧要比得过肯来救的
    public float core_open_division = 0.5f;

    // ── 以战养乱(用户 2026-12-24 选) ──
    // 国库空、有内乱的大汗国南下劫掠转移矛盾：汗国至少几城、压力里国库一项至少几分、正统低于多少(或正打着内战)算有内乱
    public int diversion_cities = 12;
    public float diversion_treasury = 10f, diversion_legit = 45f;
    // 压力到多少就肯出兵(平时 40)、每年几成机会；手上的仗全是内乱、不超过几场才腾得出手；家里还在打，兵力只算几成
    public float diversion_pressure = 30f, diversion_chance = 0.5f, diversion_power = 0.6f;
    public int diversion_wars = 2;
    // 打输了：积弊加几点、法统扣几点、应召各部反目的机会(平时三成)
    public float diversion_strain = 5f, diversion_infight = 0.6f;
    public int diversion_mandate = 8;

    // ── 内迁起兵(五胡) ──
    // 正统低于多少或诸王内战时才起；一年机会 = 底数 + 有隙 × rise_gap
    public float rise_legit = 50f, rise_base = 0.06f, rise_gap = 0.2f;
    // 游牧之地归本帝国至少几年才算内迁；同一帝国几年内不再起
    public float rise_settled_years = 20f, rise_cooldown_years = 15f;
    // 一回至多带走几座相连的游牧之城
    public int rise_most = 6;

    // ── 借兵 ──
    // 打了几个月起、己方兵力不到对方几成才借；每月机会
    public float hire_after_months = 4f, hire_losing = 0.7f, hire_chance = 0.12f;
    // 借兵一方连同游牧，兵力要凑得到对方几成才借得动(对方是帝国中央的，肯来救的成员都算对方；试跑里只比场上兵力，回纥帮南诏打唐被吃掉一半)
    public float hire_power = 0.8f;
    // 许割几座边城；没有挨着游牧的城则许一笔钱：己方国库的几成
    public int hire_cities = 2;
    public float hire_money_share = 0.3f;
    // 仗打完赖账的机会：底数，对方(借兵的)兵力每多游牧一倍加几成，至多几成
    public float default_base = 0.15f, default_per_ratio = 0.15f, default_most = 0.7f;
    // 赖账后记仇几年(劫掠时这家分数加倍、草原压力照岁币停付算)
    public float grudge_years = 10f;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(1f, value));

    // 中原有隙：legit 正统(0~100)，strain 积弊(0~100)，civilWar 诸王内战/叛军打着朝廷，split 割据离心的城占几成，
    // princesYears 诸王之乱打了几年(没有为 0)
    public float Gap(float legit, float strain, bool civilWar, float split, float princesYears = 0f)
    {
        float legitPart = legit_weight * Clamp((legit_from - legit) / Math.Max(1f, legit_from - legit_floor));
        float strainPart = strain_weight * Clamp((strain - strain_from) / Math.Max(1f, 100f - strain_from));
        return Clamp(legitPart + strainPart + (civilWar ? civil_war : 0f) + split_weight * Clamp(split) +
                     Math.Min(princes_most, princes_per_year * Math.Max(0f, princesYears)));
    }

    // 分裂几成(0~1)：share 是最强一家占天下城数几成
    public float Division(float share) => Clamp((united_share - share) / Math.Max(0.01f, united_share - split_share));

    // 游牧眼里的隙：那一家自己的隙，再加诸国并立
    public float Outer(float gap, float division) => Clamp(gap + divided_weight * Clamp(division));

    // 以战养乱：cities 汗国城数，treasury 压力里国库一项，homeWar 正打着内战，wars 手上几场仗、foreign 其中几场是外战
    public bool Diverts(int cities, float treasury, float pressure, float legit, bool homeWar, int wars, int foreign) =>
        cities >= diversion_cities && treasury >= diversion_treasury && pressure >= diversion_pressure &&
        (homeWar || legit < diversion_legit) && foreign == 0 && wars <= diversion_wars;

    public bool AdoptSettled(int titles, float people) => titles >= adopt_titles && people >= adopt_people;

    public int AdoptMandate(int offGrassTier) => Math.Max(10, adopt_mandate - 5 * offGrassTier);

    public float Pressure(float gap) => pressure_max * Clamp(gap);

    // 只看威望(得手几回)的机会
    public float HeroBase(int prestige) => prestige < 1 ? 0f : Math.Min(hero_most, hero_first + hero_step * (prestige - 1));

    // 劫掠得手出雄主的机会：baseChance 照威望(HeroBase)，league 是不是联盟
    public float HeroChance(float baseChance, float gap, bool league)
    {
        float chance = baseChance + hero_bonus * Clamp(gap);
        if (league) return Clamp(chance);
        return gap >= single_hero_gap ? Clamp(chance * single_hero_share) : 0f;
    }

    public bool CoreOpen(float legit, float gap, float division = 0f) =>
        legit < core_open_legit || gap >= core_open_gap || division >= core_open_division;

    // 雄主打得动这一国：power 本方兵力，target 挨打那国的兵力，relief 肯来救的兵力(含它自己)
    public bool SouthOdds(double power, double target, double relief) => power > target * south_lead && power >= relief * south_relief_share;

    // 门槛是单精度(1.2 实际略大)，按整千分比算，恰好 1200 对 1000 也算够
    public bool Overwhelms(double riders, double relief) => riders >= relief * (Math.Round(core_open_force * 1000d) / 1000d);

    // 雄主在位时游牧扩张的议程紧迫度；gap 是四邻定居帝国里最大的有隙
    public float AgendaUrgency(float gap) => agenda_hero + agenda_gap * Clamp(gap);

    public bool RiseOpen(float legit, bool civilWar) => legit < rise_legit || civilWar;

    public float RiseChance(float gap) => Clamp(rise_base + rise_gap * Clamp(gap));

    // 落了下风才借：ours 己方兵力，theirs 对方兵力，months 打了几个月
    public bool Losing(double ours, double theirs, float months) =>
        months >= hire_after_months && theirs > 0d && ours < theirs * hire_losing;

    // 游牧借得动：nomad 游牧兵力，ours 借兵一方兵力，enemy 对方兵力
    public bool CanHelp(double nomad, double ours, double enemy) => enemy <= 0d || nomad + ours >= enemy * hire_power;

    // 赖账的机会：client 借兵一方的兵力，nomad 游牧兵力
    public float DefaultChance(double client, double nomad)
    {
        double ratio = nomad > 0d ? client / nomad : 4d;
        return Math.Min(default_most, Clamp(default_base + default_per_ratio * (float)Math.Max(0d, ratio - 1d)));
    }

    public const string FileName = "SteppeSouthRules.json";
    private static SteppeSouthRules _config;

    public static SteppeSouthRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<SteppeSouthRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][游牧南下] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new SteppeSouthRules();
        }
    }
}
