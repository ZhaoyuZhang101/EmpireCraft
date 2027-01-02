using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 游牧与中原的博弈、胡汉交融的数值与算法(根目录 SteppeContestRules.json；用户 2027-01-01 "游牧还是很弱""没有与华夏博弈的感觉"
// "也没有交融的感觉""还有氏族汉化改姓")。算法只认数，不碰世界对象；用在哪里见 SteppeContest：
//   · 全民皆兵：守着草原的游牧征兵两成、自备鞍马少领军饷；
//   · 劫掠比边军：只比边境当地的守军与少许援兵，不再拿人口占大头的国力比整个帝国；
//   · 秋季寇边：不打成战争，抢边城近郊，抢得着抢不着看骑兵、守军、长城；
//   · 合部推汗：中原一统，草原各部的合势逐年涨，满了推最强一部为大汗；
//   · 中原应对：和亲岁币、开互市、出塞、扶一部打一部；得了好处草原压力就降，时机到了照样背约；
//   · 交融：部众内附、蕃将、互市城杂居、质子、甥舅、氏族改汉姓。
public sealed class SteppeContestRules
{
    // ── 全民皆兵 ──
    public float levy_share = 0.2f, pay_factor = 0.5f;
    // 雄主南下时军饷再打到几折(掳获当饷)
    public float plunder_pay = 0.15f;

    // ── 劫掠比边军 ──
    // 能上马的按兵源的几成算；一骑抵几个守卒；边城民壮占当地兵源几成；别处的兵赶来几成
    public float rider_share = 0.7f, rider_worth = 1.4f, local_militia = 0.03f, relief_share = 0.05f;

    // ── 秋季寇边 ──
    public int foray_month = 9;
    // 一年机会 = 底数 + 草原压力/100 × foray_pressure + 对方有隙 × foray_gap，至多 foray_most；得着好处的再打 foray_paid 折
    public float foray_base = 0.25f, foray_pressure = 0.7f, foray_gap = 0.25f, foray_most = 0.6f, foray_paid = 0.4f;
    // 抢得着的机会：势均力敌 foray_even，骑兵每多守军一倍加 foray_odds(至多加两倍、至少减一倍)；长城关隘、边镇各减几成
    public float foray_even = 0.4f, foray_odds = 0.2f, foray_wall = 0.3f, foray_post = 0.15f;
    // 抢到的是洗劫一城的几成；吃了亏折几成骑兵
    public float foray_loot = 0.3f, foray_loss = 0.04f;
    // 积怨：抢着一回加一、没抢着加 heat_miss，每年剩几成
    public float heat_miss = 0.4f, heat_keep = 0.85f;
    // 积怨到多少记一笔"连年寇边"
    public float heat_notice = 2.5f;

    // ── 合部推汗 ──
    // 中原有共主时每年涨 底数 + 共主占天下几成 × unite_share + 积怨 × unite_heat(至多算 3)，到 100 推大汗；没共主每年退 unite_fade
    public float unite_base = 3f, unite_share = 4f, unite_heat = 0.6f, unite_fade = 4f;
    // 一回至多并几部；推过大汗(或已有这么多城的汗国)几十年内不再推
    public int unite_most = 8, unite_cities = 14, unite_rest_years = 40;
    // 只算离共主几国之内的草原：再远的(里海、黑海那头)不与中原相干
    public int unite_reach = 4;
    // 乱世里(没共主)：接壤的定居之国最大的隙、诸国并立几成，取大的乘它涨；按最大一家的占比(unite_share)涨得更多就用那个
    // 已经领头的部比别家占先几倍
    public float unite_lead = 1.5f;
    public float unite_gap = 7f;
    // 中原一统时弱部投靠强汗国：机会几倍、国力不到汗国几成就肯投
    public float rally_chance = 2f, rally_power = 0.7f;

    // ── 入主中原 ──
    // 雄主的骑兵打定居之国：战力加几成，对方有隙再加 隙 × edge_gap
    public float edge_base = 0.2f, edge_gap = 0.6f;
    // 开关迎降：对方有隙到 gates_from 起，每月 底数 + 隙 × gates_gap；守军到骑兵几成的不降
    public float gates_from = 0.3f, gates_base = 0.01f, gates_gap = 0.1f, gates_garrison = 0.5f;
    // 请和：打了几个月、对方吃了亏，每月几成机会开口；雄主许和 = sue_accept × (1 − 隙)
    public int sue_months = 12;
    // 南下几年没占到便宜就撤兵
    // 对方仍衰、骑兵仍压得过的，多给到 withdraw_most
    public int withdraw_years = 3, withdraw_most = 6;
    public float sue_chance = 0.08f, sue_accept = 0.8f;
    // 已入主的朝廷没有雄主时，几年南下一回
    public int seated_cooldown = 4;
    // 入主后几年拿一回主意；动属地正统、部族正统、法统几点；属地之城稳定加几点、扣几点
    // 坐稳：安抚过、钱给到 root_share 成、属地正统到 root_central。换汗时各部离心的机会打 root_split 折；汗庭管不到的城一次至多走 root_scatter
    public int root_central = 50;
    public float root_split = 0.5f, root_scatter = 0.2f, root_share = 0.5f;
    // 安抚没付足时属地之城减几成税
    public float relief_rate = 0.3f;
    // 破城掠归：劫掠之战的几成、金帛归都城几成(其余归国库)、已入主的每抢一城属地正统降几点
    public float plunder_share = 1f, plunder_court = 0.5f;
    public int plunder_central = 1, plunder_years = 10;
    // 抄世家：几年一回、缺钱时每年几成机会、从俗的与暴君的乘几倍、属地正统降几点
    // 兼用、编旗的入主满几年才动手
    public int purge_years = 5, purge_central = 2, purge_calm = 15;
    public float purge_chance = 0.5f, purge_adopt = 0.4f, purge_tyrant = 1.6f;
    public int govern_years = 10, govern_central = 8, govern_ruling = 5, govern_mandate = 3;
    // 安抚的价钱是年入的 govern_price，付得出几成得几成；强压得可动用国库的 govern_cost
    public float govern_price = 0.1f, govern_cost = 0.1f, govern_calm = 4f, govern_anger = 5f;

    // ── 得着好处 ──
    // 岁币、互市、赏赐、甥舅或质子各降几分草原压力，合计至多 favor_most
    public float favor_tribute = 12f, favor_market = 5f, favor_gift = 5f, favor_kin = 5f, favor_most = 20f;
    // 背约：拿着岁币，对方有隙到 break_gap 起 底数 + 有隙 × break_per_gap；压力过了起兵门槛再加 break_hungry；有甥舅之亲减半
    public float break_gap = 0.35f, break_base = 0.05f, break_per_gap = 0.35f, break_hungry = 0.15f;
    // 岁赐：每年给可动用国库的几成、不超过本国户数的几分之一
    public float subsidy_share = 0.03f, subsidy_households = 0.025f;

    // ── 中原应对 ──
    // 边警 = 草原警报 × alarm_menace + 积怨 × alarm_heat + 近年遭劫 alarm_raided + 骑兵比举国之兵 × alarm_power；不到 alarm_from 不理会
    public float alarm_menace = 0.4f, alarm_heat = 0.3f, alarm_raided = 0.3f, alarm_power = 0.5f, alarm_from = 0.2f;
    public float policy_base = 0.2f, policy_alarm = 0.5f;
    public int policy_years = 4;
    // 出塞：骑兵不到本朝兵力几成、正统至少多少才打
    public float campaign_most = 0.6f, campaign_legit = 50f, campaign_heat = 0.3f;
    // 扶一部打一部：那一部骑兵至少是这一部的几成；给可动用国库几成
    public float divide_power = 0.3f, divide_cost = 0.1f;

    // ── 交融 ──
    // 部众内附：草原压力到多少起、每年机会、带走几成人；整部内附(要羁縻、至多几城)占几成
    public float settle_pressure = 22f, settle_chance = 0.08f, settle_people = 0.15f, settle_whole = 0.3f;
    public int settle_cities = 2;
    public float settle_legit = 45f;
    // 蕃将：边城胡人占几成起、每年机会、一朝至多几位
    public float general_share = 0.12f, general_chance = 0.12f;
    public int general_most = 4;
    // 互市：两边边城每年互迁几成人
    public float market_mingle = 0.004f;
    // 称臣时送质子的机会
    public float hostage_chance = 0.6f;
    // 氏族改汉姓：每年机会 = 底数 × (0.5 + 所在城汉俗几成)；做官的 surname_office 倍，羁縻之主打 surname_jimi 折；一年一朝至多几家
    public float surname_house = 0.012f, surname_office = 1.5f, surname_jimi = 0.4f;
    public int surname_most = 2;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(1f, value));

    // 征兵比例：守着草原的至少两成
    public float Levy(float share, bool steppe) => steppe ? Math.Max(share, levy_share) : share;

    // 能上马的：现有的兵与兵源里能上马的取大者，再按一骑抵几人折算
    public float Riders(float troops, float background) =>
        Math.Max(Math.Max(0f, troops), Math.Max(0f, background) * levy_share * rider_share) * rider_worth;

    // 边境当地的守军：边城里的兵 + 民壮 + 别处赶来的
    public float Border(float here, float background, float elsewhere) =>
        Math.Max(0f, here) + Math.Max(0f, background) * local_militia + Math.Max(0f, elsewhere) * relief_share;

    public float ForayChance(float pressure, float gap, bool favored) =>
        Math.Min(foray_most, foray_base + Clamp(pressure / 100f) * foray_pressure + Clamp(gap) * foray_gap) * (favored ? foray_paid : 1f);

    public float ForayOdds(float riders, float guard, float wall, bool posted)
    {
        float lead = Math.Max(0f, riders) / Math.Max(1f, guard) - 1f;
        return Math.Max(0.1f, Math.Min(0.9f, foray_even + foray_odds * Math.Max(-1f, Math.Min(2f, lead)) -
                                             foray_wall * Clamp(wall) - (posted ? foray_post : 0f)));
    }

    public float Heat(float heat, bool hit) => Math.Max(0f, heat) + (hit ? 1f : heat_miss);

    // 合势：share 共主占天下几成(没共主传 0)
    public float Unite(float now, bool united, float share, float heat) => Math.Max(0f, Math.Min(100f,
        now + (united ? unite_base + unite_share * Clamp(share) + unite_heat * Math.Min(3f, Math.Max(0f, heat)) : -unite_fade)));

    // 乱世合势：open 中原乱到几成，share 最大一家占几成(快一统了，草原一样要抱团)
    public float UniteOpen(float now, float open, float share, float heat) => Math.Max(Unite(now, true, share, heat),
        Math.Max(0f, Math.Min(100f, now + unite_base + unite_gap * Clamp(open) + unite_heat * Math.Min(3f, Math.Max(0f, heat)))));

    public float Favor(bool tribute, bool market, bool gift, bool kin) => Math.Min(favor_most,
        (tribute ? favor_tribute : 0f) + (market ? favor_market : 0f) + (gift ? favor_gift : 0f) + (kin ? favor_kin : 0f));

    public float BreakChance(float gap, bool hungry, bool kin) =>
        ((gap >= break_gap ? break_base + break_per_gap * Clamp(gap) : 0f) + (hungry ? break_hungry : 0f)) * (kin ? 0.5f : 1f);

    public int Subsidy(long funds, int households) =>
        (int)Math.Max(0L, Math.Min((long)(Math.Max(0L, funds) * subsidy_share), (long)(Math.Max(0, households) * subsidy_households)));

    public float Alarm(float menace, float heat, bool raided, float power) => Clamp(alarm_menace * Clamp(menace) +
        alarm_heat * Math.Max(0f, heat) + (raided ? alarm_raided : 0f) + alarm_power * Clamp(power));

    public float PolicyChance(float alarm) => alarm < alarm_from ? 0f : Clamp(policy_base + policy_alarm * alarm);

    // 出得了塞：兵比得过、正统够、真被寇过边
    public bool CanCampaign(float power, float legit, float heat, bool raided) =>
        power < campaign_most && legit >= campaign_legit && (raided || heat >= campaign_heat);

    // 四条路各占多少分(0 = 走不通)：弱则和，强则战
    public float[] Weights(float alarm, float power, float gap, bool heqin, bool market, bool campaign, bool divide, bool hero) => new[]
    {
        heqin ? 0.6f + 1.6f * Clamp(power) + 1.5f * Clamp(gap) + 0.4f * alarm : 0f,
        market ? 0.8f : 0f,
        campaign ? 0.6f + 1.6f * Clamp(1f - power / Math.Max(0.01f, campaign_most)) + (hero ? 1.5f : 0f) : 0f,
        divide ? 0.5f + 1.5f * Clamp(power) : 0f
    };

    // roll 0~1 落在哪条路上；都走不通返回 -1
    public static int Pick(float[] weights, float roll)
    {
        float total = 0f;
        foreach (float weight in weights) total += weight;
        if (total <= 0f) return -1;
        float at = Clamp(roll) * total;
        int last = -1;
        for (int i = 0; i < weights.Length; i++)
        {
            if (weights[i] <= 0f) continue;
            last = i;
            if (at < weights[i]) return i;
            at -= weights[i];
        }
        return last;
    }

    public float SurnameChance(float huaShare, bool office, bool jimi) =>
        surname_house * (0.5f + Clamp(huaShare)) * (office ? surname_office : 1f) * (jimi ? surname_jimi : 1f);

    // 雄主的骑兵打定居之国的战力
    public float RiderEdge(float gap) => 1f + edge_base + edge_gap * Clamp(gap);

    public float GatesChance(float gap) => gap < gates_from ? 0f : Clamp(gates_base + gates_gap * Clamp(gap));

    // 雄主许和的机会：对方越乱越不许
    public float SueAccept(float gap) => Clamp(sue_accept * (1f - Clamp(gap)));

    public int WithdrawYears(bool ahead) => ahead ? Math.Max(withdraw_years, withdraw_most) : withdraw_years;

    public bool Rooted(bool soothed, float share, int central) => soothed && share >= root_share && central >= root_central;

    // route 3 = 从俗
    public float PurgeChance(int route, bool tyrant) => Clamp(purge_chance * (route == 3 ? purge_adopt : 1f) * (tyrant ? purge_tyrant : 1f));

    // 安抚还欠多少钱
    public int SootheDue(int price, float share) => Math.Max(0, (int)Math.Ceiling(price * (double)(1f - Clamp(share)) - 0.001d));

    public int SoothePrice(long income) => (int)Math.Min(int.MaxValue, Math.Max(1d, Math.Max(0L, income) * (double)govern_price));

    // 安抚的钱付到几成
    public float SootheShare(int price, int spent) => Clamp(spent / (float)Math.Max(1, price));

    // route 同 CompositeEmpireService(1 分治、2 兼用、3 从俗)，central、ruling 属地与部族的正统(0~1)
    public float SootheWeight(int route, float central) => 1f + (route == 3 ? 0.8f : route == 2 ? 0.3f : 0f) + Clamp(0.6f - central) * 2f;

    public float PressWeight(int route, float ruling, bool tyrant) => 0.6f + (route == 1 ? 0.4f : 0f) + (tyrant ? 1.2f : 0f) + Clamp(0.6f - ruling) * 2f;

    public const string FileName = "SteppeContestRules.json";
    private static SteppeContestRules _config;

    public static SteppeContestRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<SteppeContestRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][胡汉] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new SteppeContestRules();
        }
    }
}
