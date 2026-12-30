using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 游牧转场与举国西迁的数值和算式(规则在根目录 NomadCampRules.json，用法见 NomadCampSystem)
public sealed class NomadCampRules
{
    public bool enabled = true;
    // 转场：几月往夏营走、几月往冬营走；牙帐一个月走几块
    public int spring_month = 4, autumn_month = 10;
    public float court_speed = 5f;
    // 国土折成一个圆，半径的几成：离都城至多走多远、牙帐管多远，各有上下限(块)
    public float roam_share = 1.2f, circle_share = 0.7f;
    public int roam_least = 8, roam_most = 40, circle_least = 5, circle_most = 22;
    // 挑营地：夏天看重往北、冬天看重往南；冬天北面有山挡风另加；离都城近的稍好
    public float north_weight = 0.45f, shelter_weight = 0.5f, near_weight = 0.25f;
    // 散在四周的牧群几群、离牙帐至多几块
    public int flocks = 3, flock_reach = 5;
    // 旧都城当治所时比牙帐远几块；圈外的城安定至多扣多少；圈里本国军队走得快几成
    public float capital_offset = 3f, far_stability = 5f, march_bonus = 0.2f;
    // 草场(每月，百分点)：牙帐、牧群、各城四周各啃多少；平时、冬月、苦寒纪元各长回多少；啃秃时牲畜容量少几成
    public float graze_court = 7f, graze_flock = 5f, graze_city = 3f;
    public float regrow = 3.5f, regrow_winter = 1f, regrow_hard = 0.5f, wear_weight = 0.6f;
    // 牙帐遭袭：敌军离多近、每月几成机会、几年内不再遭袭；没有军队在旁时护帐的人占全国兵力几成
    public int strike_reach = 4, strike_pause_years = 3;
    public float strike_chance = 0.35f, guard_share = 0.12f;
    // 得手后丢多少牲畜、国库；各城安定扣多少、几年里逐渐消掉；火烧几个月
    public float strike_herd = 0.4f, strike_treasury = 0.35f, strike_stability = 10f;
    public int strike_years = 4, strike_burn_months = 6;
    // 举国西迁：草原压力多大、强邻国力几倍才算熬不住，熬几年、每年几成机会，草剩不到几成时熬得快一半；至多几座城的国才走得动；几十年内只走一回
    public float trek_pressure = 40f, trek_rival = 1.5f, trek_years = 3f, trek_chance = 0.35f, trek_bare = 0.7f;
    public int trek_cities_most = 10, trek_pause_years = 40;
    // 去处：至少、至多多远，一个月走几块；带走几成兵；对方国力至多是本国几倍；草场至少几成
    public int trek_least = 6, trek_reach = 130, trek_tries = 3;
    public float trek_speed = 4f, trek_men = 0.75f, trek_foe = 1.3f, trek_pasture = 0.35f;
    // 打输一回折几成；夺城时把握至少几成才去；夺下以后再占邻近几座(按旧城数的几成，至多几座)
    public float trek_loss = 0.25f, trek_edge = 0.6f, trek_take_share = 0.5f;
    public int trek_take_most = 3;
    // 旧地的人、牲畜跟走几成；废营的痕迹留几年
    public float trek_people = 0.75f, trek_herd = 0.8f;
    public int ruin_years = 15;
    // 留部：守着旧地至多几座城，几年里不主动开战、不迁走，草只啃平常的几成；别的部落迁来，挑去处时多看重几分
    public int remnant_cities = 6, remnant_years = 30;
    public float remnant_graze = 0.3f, remnant_lure = 0.35f;

    public const int Winter = 1, Summer = 2;

    private static float Radius(int zones) => (float)Math.Sqrt(Math.Max(1, zones) / Math.PI);
    public int Roam(int zones) => (int)Math.Max(roam_least, Math.Min(roam_most, Radius(zones) * roam_share));
    public float Circle(int zones) => Math.Max(circle_least, Math.Min(circle_most, Radius(zones) * circle_share));

    public int Season(int month) => month >= spring_month && month < autumn_month ? Summer : Winter;

    // 挑营地：草好不好为主。north：-1(最南)~1(最北)；shelter：北面有没有山(0~1)；far：离都城多远占能走的几成
    public float Site(int season, float grass, float north, float shelter, float far) => grass <= 0.05f ? 0f :
        Math.Max(0.01f, grass + (season == Summer ? north : -north) * north_weight + (season == Winter ? shelter * shelter_weight : 0f) - far * near_weight);

    public float Wear(float worn, float eaten) => Math.Max(0f, Math.Min(100f, worn + eaten));
    public float Regrow(int season, bool hard) => hard ? regrow_hard : season == Winter ? regrow_winter : regrow;
    // 这块地还养得起几成牲畜
    public float Keep(float worn) => 1f - Math.Max(0f, Math.Min(100f, worn)) / 100f * wear_weight;

    // 圈外越远越离心，两倍半径外扣满
    public float FarLoss(float distance, float circle) => distance <= circle ? 0f : far_stability * Math.Min(1f, (distance - circle) / Math.Max(1f, circle));
    public float StruckLoss(float years) => years < 0f || years >= strike_years ? 0f : strike_stability * (1f - years / strike_years);

    // 两边人数：近旁的军加上护帐的人，对来袭的军
    public float Odds(float men, float guard) => men <= 0f ? 0f : men / (men + Math.Max(0f, guard));

    // 熬了几年：压力大又被强邻压着才加，草场秃了加得快；缓过来就往下减
    public float Strain(float strain, float pressure, float rival, float grass) =>
        pressure >= trek_pressure && rival >= trek_rival ? strain + (grass < trek_bare ? 1.5f : 1f) : Math.Max(0f, strain - 1f);
    public bool Leaves(float strain, int cities, float yearsSince, float roll) =>
        strain >= trek_years && cities <= trek_cities_most && yearsSince >= trek_pause_years && roll < trek_chance;

    // 去处好不好：草场、把握、离强邻越远越好，路远稍减；空地没有现成的城，打个折
    public float Goal(float pasture, float odds, float away, int far, bool empty) =>
        pasture < trek_pasture || !empty && odds < trek_edge ? 0f :
        Math.Max(0.01f, pasture + odds * 0.5f + away - far / (float)Math.Max(1, trek_reach) * 0.4f) * (empty ? 0.75f : 1f);
    public float Lure(float goal, bool remnant) => goal > 0f && remnant ? goal + remnant_lure : goal;
    public bool Remains(float years) => years >= 0f && years < remnant_years;
    public int Takes(int cities) => Math.Max(0, Math.Min(trek_take_most, (int)Math.Ceiling(cities * trek_take_share) - 1));

    public const string FileName = "NomadCampRules.json";
    private static NomadCampRules _config;

    public static NomadCampRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<NomadCampRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][游牧转场] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new NomadCampRules();
        }
    }
}
