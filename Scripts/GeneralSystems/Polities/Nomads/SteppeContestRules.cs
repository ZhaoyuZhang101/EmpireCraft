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
    public float unite_base = 2f, unite_share = 4f, unite_heat = 0.6f, unite_fade = 4f;
    // 一回至多并几部；推过大汗(或已有这么多城的汗国)几十年内不再推
    public int unite_most = 8, unite_cities = 14, unite_rest_years = 40;
    // 只算离共主几国之内的草原：再远的(里海、黑海那头)不与中原相干
    public int unite_reach = 4;
    // 中原一统时弱部投靠强汗国：机会几倍、国力不到汗国几成就肯投
    public float rally_chance = 2f, rally_power = 0.7f;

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
