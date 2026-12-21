using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 平叛分级调兵的数值与算法(根目录 SuppressionRules.json)。算法只认数，不碰世界对象；用在哪里见 SuppressionSystem
public sealed class SuppressionRules
{
    public const int Local = 0, Neighbour = 1, Central = 2, Major = 3;

    // 派去的兵凑到叛军的几倍就不再添；坐大以后凑到几倍；再小的叛乱也至少派多少人
    public float enough = 2f, major_enough = 3f, least = 300f;
    // 叛军占着的城每座至少派几支军(攻城、占住都要人，只按叛军人数派，一两支军去啃四座城总打不下来)；兵额随时代差得远，按军数算
    public float city_corps = 1.5f;
    // 够得着的兵不到叛军几倍算挡不住
    public float hold = 1f;
    // 附近、邻近各是离叛地多少地块以内：照国土大小折算(各城离都城平均多远的几成)，各有上下限。
    // 小图上一国的城平均离都城才五六块，写死十几块就把全国都算成附近了
    public float local_share = 0.5f, local_least = 3f, local_zones = 12f;
    public float neighbour_share = 1.25f, neighbour_least = 6f, neighbour_zones = 30f;
    // 附近驻军打几个月还没平就叫邻近的；邻近的打几个月还没平就动中央军；中央军打几个月还没平、叛军又有些人数就算坐大
    public int neighbour_months = 2, central_months = 4, major_months = 18;
    // 坐大：叛军兵力到朝廷一方的几成；或占城到全国几成(至少几座)、兵力也到 major_city_share(几百人占着几座空城不算)
    public float major_share = 0.35f, major_cities = 0.15f, major_city_share = 0.12f;
    public int major_least_cities = 4;
    // 集结：离集结地几块以内算到了；到齐几成就开拔；最多等几个月
    public float muster_zones = 2f, muster_share = 0.7f;
    public int muster_months = 3;
    // 边镇入援：每镇抽几成、至多抽几镇、抽不出这么多人的镇不抽
    public float relief_part = 0.4f, relief_least = 300f;
    public int relief_most = 3;
    // 官军打下来的城几个月里不投叛军
    public int pacified_months = 6;

    // spread 各城离都城平均多少地块
    public (float local, float neighbour) Reach(float spread) =>
        (Math.Max(local_least, Math.Min(local_zones, spread * local_share)), Math.Max(neighbour_least, Math.Min(neighbour_zones, spread * neighbour_share)));

    // corps 朝廷一支军平均多少人
    public float Need(float rebels, int cities, float corps, int stage) => Math.Max(Math.Max(least, cities * city_corps * corps), rebels * (stage >= Major ? major_enough : enough));

    // 打一座城的人够不够了：到守着的叛军几倍，也不少于每城该派的军数。sent 已去的，held 守着的叛军，corps 一支军平均多少人
    public bool Filled(float sent, float held, float corps) => sent >= Math.Max(held * enough, city_corps * corps);

    // 坐没坐大：都城告急而附近的兵(near)又压不住；兵力够多；人数不少，还占了许多城，或中央军打了很久(central 个月)也平不掉。
    // 叛军只是碰了一下都城、近处就有几倍的兵，或两三百人占着一座城拖得久，都不惊动边军
    public bool Grown(float rebels, float loyal, float near, int cities, int realm, bool capital, int central) =>
        capital && rebels >= least && near < rebels * enough || rebels >= least && rebels >= loyal * major_share ||
        rebels >= least && rebels >= loyal * major_city_share && (cities >= Math.Max(major_least_cities, (int)Math.Ceiling(realm * major_cities)) || central >= major_months);

    // 下一步到哪一级(一个月至多升一级，坐大了直接到顶；不往回降)。months 这一级打了几个月；near、far 附近与邻近够得着的兵(far 含 near)；
    // gaining 这一级里叛军又添了城
    public int Next(int stage, int months, float near, float far, float rebels, bool gaining, bool grown)
    {
        if (stage >= Major || grown) return Major;
        if (stage <= Local) return near < rebels * hold || gaining || months >= neighbour_months ? Neighbour : Local;
        if (stage == Neighbour) return far < rebels * hold || gaining || months >= central_months ? Central : Neighbour;
        return Central;
    }

    // 集结的大军开不开拔。只有一支的不必等
    public bool Departs(int corps, float arrived, float total, int months) => corps == 1 || arrived >= 1f && (arrived >= total * muster_share || months >= muster_months);

    // 这一镇抽多少人；不够数的不抽
    public float Relief(float strength) => strength * relief_part is var part && part >= relief_least ? part : 0f;

    public const string FileName = "SuppressionRules.json";
    private static SuppressionRules _config;

    public static SuppressionRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<SuppressionRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][平叛] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new SuppressionRules();
        }
    }
}
