using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 霸府时局的数值与判定(根目录 HegemonRules.json，流程见 HegemonCourt)。算法只认数，不碰世界对象。
// 国力都按「一方势力」算：一镇连同它兼领的各镇
public sealed class HegemonRules
{
    public bool enabled = true;
    // 有几家能做军府才成局；不等土崩瓦解、自然演变成局：世袭军府占成员几成、国力合计是朝廷几倍、正统低于多少
    public int min_lords = 3;
    public float drift_share = 0.5f, drift_power = 1.5f;
    public int drift_legitimacy = 40;
    // 藩镇一步步坐大(自主外交→世袭→不养中央军)：正统不过多少才迈步、边镇的向背低于多少就算离心(内地的 0)、
    // 每镇每年的机会、一年至多几镇、迈一步后歇几年
    public int entrench_legitimacy = 60, frontier_allegiance = 50;
    public float entrench_chance = 0.35f;
    public int entrench_per_year = 3, step_years = 3;
    // 无人挟制天子时入京：国力至少是朝廷的几倍、每年的机会；朝廷无主久了门槛逐年降，最低到几倍
    public float enter_power = 1.2f, enter_chance = 0.5f, enter_ease = 0.1f, enter_floor = 0.7f;
    // 争奉天子：国力至少是当权者几成、每年的机会；当权者掌朝头几年没人来争
    public float contest_ratio = 0.8f, contest_chance = 0.2f;
    public int contest_grace_years = 3;
    // 天子出奔：另一方是当权者几倍、每年的机会
    public float flee_ratio = 1.8f, flee_chance = 0.25f;
    // 天子沿路走(用户 2026-12-21 "这个挟持天子我总感觉天子是瞬移过去的一点都不考虑地理因素")：官道上一个世界秒走几块地、路外折几成；
    // 率兵入京的镇，迎驾回自己都城至多走几个月；争奉打赢了来迎、天子出奔，至多走几个月；掂量哪家时，路程每多 reach_half 个月国力折半
    public float journey_pace = 0.3f, journey_offroad = 0.5f;
    public int enter_months = 18, escort_months = 30, reach_half = 12;
    // 半路截驾、夺回：国力至少是护驾一方几成才动得了手；机会 = 底数 × 国力之比(至多两倍)，兵就在跟前(几块地以内)再加，至多几成。
    // 底数：沿途不服的镇、朝廷夺还(再看天子威望)、原来的当权者追出奔的天子；天子出奔，投奔的那一镇的兵还在远处，只算几成
    public float waylay_ratio = 0.4f, waylay_chance = 0.25f, waylay_army = 0.15f, waylay_max = 0.7f, rescue_chance = 0.15f, pursue_chance = 0.35f,
        flight_guard = 0.6f;
    public int waylay_range = 2;
    // 掌禁军的在宫里挟制天子(没有军府挟制时)：禁军忠诚低于多少才动心；每年的机会 = 底数 × 差多少，天子幼弱昏庸的加倍，
    // 掌兵满几年的加一半
    public float palace_loyalty = 60f, palace_chance = 0.35f;
    public int palace_years = 8;
    // 诏邻镇讨伐够不着的强镇(用户 2026-12-21 "那远方的强镇呢""怎么去平衡")：每年的机会；应诏各镇合计至少是对方几倍才打；
    // 打赢天子威望涨多少(打输跌一半)，没人应诏跌多少
    public float decree_chance = 0.25f, decree_ratio = 1.05f, decree_gain = 10f, decree_snub = 4f;
    // 换人授节(同日 "节度使也不可能平白的被换吧")：节度使换了人，继任的要请朝廷授节，朝廷借此令他割地另置一镇。
    // 几座城以上的才提；肯割的机会 = 底数 + 威望每点加多少 − 国力超过朝廷(连同肯帮忙的邻镇一半)五成的每一倍扣多少，交好的再加；
    // 不到 invest_dare 的朝廷不敢提。割几成城、至多几座；抗命的朝廷跌多少威望、下诏讨他的机会
    public int invest_cities = 5, invest_max = 4;
    public float invest_base = 0.3f, invest_prestige = 0.006f, invest_strength = 0.4f, invest_good = 0.15f, invest_dare = 0.15f, invest_share = 0.34f,
        invest_drop = 6f, invest_war = 0.6f;
    // 诸镇火并
    public float feud_chance = 0.25f;
    public int feuds_per_year = 4;
    // 奉诏讨伐：每年的机会、要比对方强几倍；弱到几成的亲附者随征
    public float edict_chance = 0.6f, edict_ratio = 1.2f, follow_ratio = 0.5f;
    // 弱到几成的邻镇望风归附、每年的机会
    public float submit_ratio = 0.25f, submit_chance = 0.35f;
    // 不奉诏的强镇出兵相救：至少是当权者几成、机会
    public float defy_ratio = 0.6f, defy_chance = 0.35f;
    public int reward_renown = 30;
    // 自领邻镇：对方弱到几成、每年的机会、一人至多几镇
    public float adopt_ratio = 0.45f, adopt_chance = 0.15f;
    public int area_max_members = 6;
    // 权臣的权威(0~100，用户 2026-12-18 "积攒自己的权威值, 满了就可以加九锡, 封王禅让")：入京、争到天子时的起点，
    // 每年自涨，奉诏讨平一镇、招抚一镇、讨平僭越、讨僭越时诸镇每下一城、击退外敌各涨多少；
    // 打输、一镇不奉诏各跌多少；新君承袭留几成
    public float authority_enter = 12f, authority_contest = 25f, authority_year = 1f, authority_edict = 10f, authority_submit = 4f,
        authority_crusade = 25f, authority_crusade_city = 3f, authority_guard = 6f, authority_loss = 15f, authority_defied = 3f,
        authority_heir = 0.6f;
    // 越强涨得越快(用户 2026-12-20 "越强篡位或者独立的概率越大"；以前一年只涨 1，入京 12 起步，封国公要二十多年、九锡要近九十年)：
    // 每年再按国力压过别镇合计的倍数加，每倍加 authority_dominance，至多按 dominance_cap 倍算
    public float authority_dominance = 6f, dominance_cap = 2f;
    // 封国公、加九锡封王要多少权威；加九锡满几年才受禅
    public float duke_authority = 35f, king_authority = 100f;
    public int accept_years = 2;
    // 受禅要压得住会起兵的别镇(合计国力的几倍)；占天下几成算归一；每年的机会
    public float accept_power = 1.1f, unified_share = 0.9f, accept_chance = 0.5f;
    // 等不及九锡的(用户 2026-12-20 "越强篡位概率越大""称帝的门槛可以定高点")：掌朝满几年、封了国公，国力至少是会起兵的别镇合计的
    // rash_power 倍；智谋不过 dull_intelligence 的不等封公，门槛乘 dull_rash。每年的机会按倍数涨：rash_chance × 倍数/门槛，
    // 智谋短浅的再加倍，至多 rash_max。受禅的机会也按倍数涨：accept_chance × 倍数/accept_power
    public int dull_intelligence = 3, rash_years = 5;
    public float rash_power = 1.2f, dull_rash = 0.5f, rash_chance = 0.12f, rash_max = 0.5f;
    // 区域霸主称帝(用户 2026-12-20 "一个是区域霸主称帝一个是篡位称帝""称帝的门槛可以定高点""称帝算法可以把法理亲疏考虑进去")：
    // 不挟天子的一方，成局满几年、至少几城；国力至少是当权者(没人挟制时是朝廷)连同接壤各镇合计的 proclaim_power 倍；
    // 据有一方：起家那块法理与它的同系各块(亲疏够同系)里占几成城、自家的城又有几成在这一片里。
    // 每年的机会 = proclaim_chance × 国力倍数 × 同系占比/门槛，至多 proclaim_max。
    // 篡位之后起兵不奉新朝的各镇：够据有一方、城数的，按 proclaim_after 的机会就地称帝
    public int proclaim_years = 5, proclaim_cities = 8;
    // 共主朝廷还没进割据时，别国自己据有天下几成城也可以称帝(见 EmpireFormationService.StandingCourt)
    public float proclaim_share = 1f / 3f;
    // 乱世无主时的帝号(见 ThroneClaims)：国势至少是最强一家的几成、占天下几成；已称帝的跌到门槛几成以下，每年至多几成机会去帝号称王
    public float throne_ratio = 0.3f, throne_floor = 0.1f, throne_keep = 0.7f, throne_lapse = 0.4f;
    public float proclaim_power = 1f, proclaim_kin = 0.6f, proclaim_core = 0.6f, proclaim_chance = 0.08f, proclaim_max = 0.35f, proclaim_after = 0.5f;
    // 时局里谁称帝都先掂量别的节度使：国力不到别镇合计几成的不称
    public float deter_ratio = 0.7f;
    // 号召诸镇讨僭越：每年的机会；应召的机会 = 底数 + 权威每点加多少，交好的再加、接壤的再加；一次至多几镇
    public float call_chance = 0.5f, call_base = 0.15f, call_authority = 0.006f, call_good = 0.2f, call_near = 0.15f;
    public int call_max = 5;
    // 同朝相救(外敌打任何一镇、打朝廷)：相邻的来援机会；不相邻的要有人挟制天子、凭他的号令；交恶的减多少；正与别镇火并的乘几成
    public float guard_near = 0.65f, guard_far = 0.1f, guard_bad = 0.3f, guard_busy = 0.6f;
    public int guard_max = 4;
    // 天子的威望(0~100)：成局时按正统折几成、每年按资质涨跌；权臣打输、天子博弈得手各涨多少，权臣进爵跌多少
    public float throne_start = 0.4f, throne_wise = 3f, throne_dull = -1.5f, throne_gain = 12f, throne_drop = 15f;
    // 诸镇供奉朝廷(百分数，从各镇赋税里拨)：挟制天子的一方、别镇各几成；别镇一年定一回，
    // 机会 = 底数 + 权威与威望里高的每点加多少，交好的、受过封的再加；过半的镇供奉，天子威望一年至多涨多少(都不供奉跌这么多)
    public int tribute_holder = 8, tribute_lord = 4;
    public float tribute_base = 0.15f, tribute_prestige = 0.006f, tribute_good = 0.2f, tribute_ranked = 0.15f, tribute_throne = 2f;
    // 诸镇的向背(见 HegemonCourt.Friendly)，不低于 0 算亲附：当权者的权威(对朝廷看天子威望)离五十每点几分；他的国力是当权者的几成，比一半每多一成倍扣多少；
    // 受过封的加多少；各家本来的亲疏上下浮动多少；平日恩怨至多算多少；没加九锡就称帝，名分不正，再扣多少
    public float regard_weight = 0.5f, regard_strength = 60f, regard_ranked = 20f, regard_temper = 30f, regard_ties = 60f, regard_name = 30f;
    // 奉天子还都：威望要多高、每年的机会、权臣因此得多少权威
    public float restore_throne = 45f, restore_chance = 0.3f, restore_authority = 8f;
    // 天子博弈：每年走一步的机会(庸主照此，明君加倍，昏君、弱主减半)；衣带诏泄密的机会、驳九锡扣的权威
    public float gambit_chance = 0.12f, gambit_leak = 0.4f, gambit_refuse = 25f;
    // 驳过一回九锡，隔几年才能再驳；天子威望每年往五十回落几成
    public int refuse_years = 10;
    public float throne_settle = 0.08f;
    // 法理须请封：节度使没受封不得自取王国法理；脱离帝国的旧镇在时局头几年里也一样
    public int grant_years = 20;
    // 不奉新朝的几镇合计不到篡位者几成的，也都改奉新朝(远在一方又据有一方的照旧不奉)；够的推最强一家拥立前朝幼主。
    // 以前是两成五，一个兼领了大半军府的权臣篡位，各镇凑不够就一齐投了新朝
    public float patron_ratio = 0.1f;
    // 受禅那一刻，没算在会起兵里的各镇各自掂量(用户 2026-12-20 "他称帝后为什么所有的诸侯就瞬间并进去了，居然没一个不服的"
    // "而且他可是篡位啊 诸侯就这么投降了")：不奉新朝的机会 = 底数，前朝天子的威望每点加多少，不与篡位者接壤(鞭长莫及)、
    // 据有一方(见 proclaim_kin、proclaim_core)各加，与他交好的减，至多 refuse_max
    public float refuse_base = 0.1f, refuse_throne = 0.004f, refuse_far = 0.2f, refuse_region = 0.25f, refuse_good = 0.2f, refuse_max = 0.8f;
    // 还没篡位时另立宗室：至少是当权者几成、每年的机会、掌朝头几年不另立
    public float rival_ratio = 0.7f, rival_chance = 0.03f;
    public int rival_grace_years = 4;
    // 给亲附的镇封国公：每年的机会
    public float ennoble_chance = 0.2f;
    // 明君谋诛权臣：每年的机会、成事的机会；无人挟制时收回一镇的机会
    public float plot_chance = 0.04f, plot_success = 0.35f, reclaim_chance = 0.4f;

    // 专权、封国公、加九锡封王(同 Empire.PowerfulMinisterStage* 的 1、2、3)
    public const int StageDominant = 1, StageDuke = 2, StageKing = 3;

    public bool Drifts(int lords, int members, double lordPower, double corePower, int legitimacy) =>
        enabled && lords >= min_lords && lords >= members * drift_share && lordPower >= corePower * drift_power &&
        legitimacy < drift_legitimacy;

    // 向背(去掉名分，见 RebellionSystem.SecessionAllegiance)算不算离心：边镇握重兵，离心得早
    public bool Estranged(int allegiance, bool frontier) => allegiance < (frontier ? frontier_allegiance : 0);

    // years：成局几年了
    public bool MayEnter(double power, double corePower, int years) =>
        power >= corePower * Math.Max(enter_floor, enter_power - enter_ease * Math.Max(0, years));

    public bool MayContest(double power, double holder, int years) => years >= contest_grace_years && power >= holder * contest_ratio;

    public bool MayFlee(double power, double holder) => power >= holder * flee_ratio;

    // 几个月路程：zones 是折成官道的块数(路外一块按 1 / journey_offroad 算)。一个月 5 个世界秒(见 WorldPace.MonthSeconds)
    public float JourneyMonths(float zones) => zones / Math.Max(0.01f, journey_pace * 5f);

    // 路外一块地抵官道几块
    public float RoughZone => 1f / Math.Max(0.1f, Math.Min(1f, journey_offroad));

    // 隔着 months 个月的路，这份国力使得出多少：鞭长莫及，近的占便宜
    public double Reach(double power, float months) => power * Math.Pow(0.5d, Math.Max(0f, months) / Math.Max(1, reach_half));

    // 半路动手得不得手。guard：护驾一方的国力；army：动手的兵就在跟前
    public float WaylayChance(double power, double guard, float chance, bool army) =>
        power < guard * waylay_ratio ? 0f
            : Math.Max(0f, Math.Min(waylay_max, chance * (float)Math.Min(2d, guard <= 0d ? 2d : power / guard) + (army ? waylay_army : 0f)));

    // 禁军统领这一年在宫里挟制天子的机会。weak：天子年幼或庸弱昏聩；years：他掌禁军几年了
    public float PalaceChance(float loyalty, bool weak, int years) =>
        loyalty >= palace_loyalty ? 0f
            : Math.Min(0.9f, palace_chance * (palace_loyalty - loyalty) / Math.Max(1f, palace_loyalty) * (weak ? 2f : 1f) * (years >= palace_years ? 1.5f : 1f));

    // 新任节度使肯不肯割地换节钺。weight：天子威望(有人挟制时是当权者的权威)；ratio：他的国力是朝廷连同帮手的几倍
    public float YieldChance(float weight, double ratio, bool good) =>
        Math.Max(0f, Math.Min(0.9f, invest_base + weight * invest_prestige - (float)Math.Max(0d, ratio - 0.5d) * invest_strength + (good ? invest_good : 0f)));

    // 割几座城另置一镇：原镇至少留一半
    public int CedeCities(int cities) => cities < invest_cities ? 0 : Math.Max(1, Math.Min(Math.Min(invest_max, cities / 2), (int)Math.Round(cities * invest_share)));

    public bool Submits(double power, double holder) => power < holder * submit_ratio;

    public bool Follows(double power, double holder) => power < holder * follow_ratio;

    public bool Defies(double power, double holder) => power >= holder * defy_ratio;

    // 凭权威进位，一年至多升一级；天下已归一的没有谁可忌惮，按满算
    public int Stage(int current, float authority, bool unified)
    {
        int due = unified || authority >= king_authority ? StageKing : authority >= duke_authority ? StageDuke : StageDominant;
        return Math.Max(current, Math.Min(due, Math.Max(StageDominant, current + 1)));
    }

    // 新君承袭：旧威名留几成
    public float Inherited(float authority) => Clamp(authority * authority_heir);

    public static float Clamp(float value) => Math.Max(0f, Math.Min(100f, value));

    // 归一：再无别镇、占天下九成或别无他国
    public bool Unified(int rivals, float share, bool alone) => rivals == 0 && (share >= unified_share || alone);

    public enum Throne { Wait, Accept, Rash }

    // 国力是对方的几倍，至多按 dominance_cap 算；对方没有兵按满算
    public double Dominance(double power, double others) => others <= 0d ? dominance_cap : Math.Min(dominance_cap, Math.Max(0d, power / others));

    // 当权者这一年涨的权威
    public float YearAuthority(double power, double others) => authority_year + authority_dominance * (float)Dominance(power, others);

    // 称不称帝：忌惮的是别的节度使，不是天子。加过九锡、满了年头，权威仍满、压得住会起兵的别镇(或天下已归一)才受禅；
    // 等不及的要封了国公、兵力压过会起兵的别镇(智谋短浅的不等封公、门槛减半)
    public Throne WantsThrone(bool unified, int stage, float authority, int kingYears, double power, double foes, int intelligence, int years) =>
        WantsThrone(unified, stage, authority, kingYears, power, foes, intelligence, years, out _);

    // chance：这一年真动手的机会，越强越大
    public Throne WantsThrone(bool unified, int stage, float authority, int kingYears, double power, double foes, int intelligence, int years, out float chance)
    {
        chance = 0f;
        if (stage >= StageKing && kingYears >= accept_years && (unified || authority >= king_authority * 0.8f && power >= foes * accept_power))
        {
            chance = unified ? 0.95f : Math.Min(0.95f, accept_chance * (float)(Dominance(power, foes) / accept_power));
            return Throne.Accept;
        }
        bool dull = intelligence <= dull_intelligence;
        float bar = rash_power * (dull ? dull_rash : 1f);
        if (unified || years < rash_years || !dull && stage < StageDuke || power < foes * bar) return Throne.Wait;
        chance = Math.Min(rash_max, rash_chance * (float)(Dominance(power, foes) / bar) * (dull ? 2f : 1f));
        return Throne.Rash;
    }

    // 区域霸主称帝这一年的机会；不够格为 0。foes：当权者(没人挟制时是朝廷)连同接壤各镇合计；
    // kinHeld：起家那片同系法理里占几成城；kinWithin：自家的城几成在那一片里
    public float ProclaimChance(int years, int cities, double power, double foes, float kinHeld, float kinWithin)
    {
        if (years < proclaim_years || cities < proclaim_cities || kinHeld < proclaim_kin || kinWithin < proclaim_core) return 0f;
        if (power < foes * proclaim_power) return 0f;
        return Math.Min(proclaim_max, proclaim_chance * (float)Dominance(power, foes * proclaim_power) * kinHeld / proclaim_kin);
    }

    // throne：前朝天子的威望(0~100)
    public float RefuseChance(bool far, bool region, bool good, float throne) =>
        Math.Max(0f, Math.Min(refuse_max, refuse_base + Math.Max(0f, throne) * refuse_throne + (far ? refuse_far : 0f) +
                                          (region ? refuse_region : 0f) - (good ? refuse_good : 0f)));

    public bool Region(float kinHeld, float kinWithin) => kinHeld >= proclaim_kin && kinWithin >= proclaim_core;

    // 篡位后不奉新朝的一镇能不能就地称帝(据有一方、城够)
    public bool ProclaimsAfter(int cities, float kinHeld, float kinWithin) => cities >= proclaim_cities && Region(kinHeld, kinWithin);

    // 时局里称帝：国力不到别的节度使合计几成的不敢
    public bool Deters(double power, double others) => others > 0d && power < others * deter_ratio;

    // 应不应号召：权臣的权威、与他的交情、是否挨着
    public float AnswerChance(float authority, bool good, bool near) =>
        Math.Max(0f, Math.Min(0.95f, call_base + authority * call_authority + (good ? call_good : 0f) + (near ? call_near : 0f)));

    // 外敌打同朝的一镇，救不救。held：有人挟制天子、能下诏调兵
    public float GuardChance(bool near, bool held, float authority, bool good) =>
        Math.Max(0f, Math.Min(0.95f, (near ? guard_near : held ? guard_far + authority * call_authority : 0f) - (good ? 0f : guard_bad)));

    // 别镇这一年供不供奉朝廷
    public float TributeChance(float prestige, bool good, bool ranked) =>
        Math.Max(0f, Math.Min(0.95f, tribute_base + prestige * tribute_prestige + (good ? tribute_good : 0f) + (ranked ? tribute_ranked : 0f)));

    // ties 平日恩怨(已去掉同朝、受封这些名分)；weight 权威或威望；ratio 自己的国力是对方的几倍；temper 0~1 各家本来的亲疏
    public float Regard(float ties, float weight, double ratio, bool ranked, float temper) =>
        Math.Max(-regard_ties, Math.Min(regard_ties, ties)) + (weight - 50f) * regard_weight +
        (0.5f - (float)Math.Max(0d, Math.Min(1.5d, ratio))) * regard_strength + (ranked ? regard_ranked : 0f) + (temper * 2f - 1f) * regard_temper;

    public float TributeThrone(int paying, int lords) => lords <= 0 ? 0f : tribute_throne * (2f * paying / lords - 1f);

    // 天子这一年走不走一步棋
    public float GambitChance(int grade) => gambit_chance * (grade > 0 ? 2f : grade < 0 ? 0.5f : 1f);

    public const string FileName = "HegemonRules.json";
    private static HegemonRules _config;

    public static HegemonRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<HegemonRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][霸府] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new HegemonRules();
        }
    }
}
