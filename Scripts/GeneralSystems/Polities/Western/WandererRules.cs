using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 蛮族迁徙与同盟军(根目录 WandererRules.json)：几年熬不住、收不收、给多少饷、几时翻脸。只认数，不碰世界对象；用在哪里见 WandererSystem
public sealed class WandererRules
{
    public bool enabled = true;
    // 哪些文化的部族会迁、哪些文化的大国是去处；几座城以内的部族才走得动，去处至少几座城
    public string[] peoples = { "Germanic", "Slavonic" }, hosts = { "Roma", "Hellenic" };
    public int cities_most = 3, host_cities = 15;
    // 每年熬多少：平时、被强邻压着(国力几倍算强)、挨着游牧、苦寒荒年、去处自己乱着
    public float yearly_strain = 0.3f, rival_ratio = 1.5f, rival_strain = 0.4f, nomad_strain = 0.6f, hard_strain = 0.5f, crisis_strain = 0.5f;
    // 熬到多少起每年有多大机会动身；一族隔几年才再走，同时至多几族在路上，至多走多远(区块)、一个月走几块、去处没了至多另找几回，带走几成兵
    public float leave_strain = 3f, leave_chance = 0.3f, men_share = 0.75f, speed = 1.2f;
    public int pause_years = 30, marches_most = 2, reach = 90, tries = 3;
    // 收下的机会：底数、正缺兵时另加、同盟军的城每占一成少几成；至多收几族
    public float admit_base = 0.5f, admit_need = 0.3f, admit_crowd = 2f;
    public int bands_most = 5;
    // 城里没有驻军也按多少守城的人算；硬闯不成折几成人；旧地的人跟走几成
    public float least_guard = 60f, force_loss = 0.25f, people_share = 0.6f;
    // 年饷：国库的几成，至少、至多多少
    public float pay_share = 0.03f;
    public int pay_least = 20, pay_most = 400;
    // 几年要一回地；给不给；至多给到几座城
    public int ask_years = 8, cities_cap = 6;
    public float grant_base = 0.3f, grant_need = 0.3f;
    // 怨气：饷发足消多少，欠饷、要地不给、宿主内乱各添多少
    public float grudge_paid = 0.4f, grudge_unpaid = 1.2f, grudge_refused = 1.5f, grudge_crisis = 0.6f;
    // 怨到几分、国力到宿主几成(或宿主正乱着)起，每年有多大机会翻脸
    public float rise_grudge = 4f, rise_chance = 0.4f, rise_ratio = 0.15f;
    // 落脚几年后改奉当地的教、随当地文化
    public int faith_years = 25, blend_years = 80;
    public float faith_chance = 0.1f, blend_chance = 0.08f;

    public bool Wanders(string culture) => Array.IndexOf(peoples, culture) >= 0;
    public bool Hosts(string culture) => Array.IndexOf(hosts, culture) >= 0;

    public float Strain(float strain, float rival, bool nomad, bool hard, bool crisis) => strain + yearly_strain + (rival >= rival_ratio ? rival_strain : 0f) +
        (nomad ? nomad_strain : 0f) + (hard ? hard_strain : 0f) + (crisis ? crisis_strain : 0f);

    public bool Leaves(float strain, int cities, float yearsSince, int marching, float roll) =>
        strain >= leave_strain && cities <= cities_most && yearsSince >= pause_years && marching < marches_most && roll < leave_chance;

    // crowd：同盟军的城占全国几成
    public bool Admits(bool need, float crowd, int bands, float roll) => bands < bands_most &&
        roll < Math.Max(0.05f, Math.Min(0.95f, admit_base + (need ? admit_need : 0f) - Math.Max(0f, crowd) * admit_crowd));

    public float Odds(float men, float guard) => men <= 0f ? 0f : men / (men + Math.Max(least_guard, guard));
    public int Pay(int treasury) => (int)Math.Max(pay_least, Math.Min(pay_most, treasury * pay_share));
    public bool Grants(bool need, int cities, float roll) => cities < cities_cap && roll < grant_base + (need ? grant_need : 0f);
    public float Grudge(float grudge, bool paid, bool crisis) => Math.Max(0f, grudge + (paid ? -grudge_paid : grudge_unpaid) + (crisis ? grudge_crisis : 0f));
    public bool Rises(float grudge, float ratio, bool crisis, float roll) => grudge >= rise_grudge && (crisis || ratio >= rise_ratio) && roll < rise_chance;
    public bool Converts(float years, float roll) => years >= faith_years && roll < faith_chance;
    public bool Blends(float years, float roll) => years >= blend_years && roll < blend_chance;

    public const string FileName = "WandererRules.json";
    private static WandererRules _config;

    public static WandererRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                // 名单整份换掉，不接在默认的后面
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<WandererRules>(File.ReadAllText(path), new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][蛮族迁徙] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new WandererRules();
        }
    }
}
