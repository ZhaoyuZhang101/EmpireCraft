using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 族谱年结的数值与算法(根目录 GenealogyRules.json，见 VirtualGenealogySystem.Year、FamilyRoots)。
// 算法只认数、只读快照，不碰世界对象也不碰懒加载的缓存：几个核同时算(见 ParallelWork)
public sealed class GenealogyRules
{
    // 一类人家怎么添丁
    public sealed class House
    {
        // 每年的机会、在世子女上限、生育到几岁、一家在谱在世的上限、只剩一个能承嗣的人时机会乘多少
        public float chance = 0.09f;
        public int children = 4, until = 40, alive = 8;
        public float lone = 1.3f;
    }

    public enum Rank
    {
        Common,
        Local,
        Great,
        Royal
    }

    public House royal = new() { chance = 0.16f, children = 8, until = 50, alive = 80, lone = 1.5f };
    public House great = new() { chance = 0.14f, children = 6, until = 48, alive = 40, lone = 2.5f };
    public House local = new() { chance = 0.12f, children = 5, until = 45, alive = 16, lone = 2.2f };
    public House common = new();

    public int birth_from = 18;
    // 一轮跨了几年的，生育补算这几年，至多补这么多年
    public int catch_up_years = 40;
    // 过了天年的：头一年必死，再往后每年这么大机会；过了 backlog_after 年的是以前攒下的，按人错开在 backlog_years 年里寿终
    public float overdue_chance = 0.35f;
    public int backlog_after = 10, backlog_years = 8;

    // 接父祖(见 FamilyRoots)：父亲生他时的年纪，一代隔几年，中间至多补记几代，新立的人家补记几代先人
    public int parent_min = 17, parent_max = 55, generation_years = 27, fillers_max = 3, new_house_ancestors = 2;
    // 补官、募兵、选宦官时先从当地在谱的人家里找现成的人；找不到再按 join_family 的机会记作某家没上谱的族人，再不然自立一户
    public float scholar_kin = 0.75f, soldier_kin = 0.55f, eunuch_kin = 0.3f, join_family = 0.6f;
    // 挑哪一家：世家、豪族、败落的旧族、平民
    public float weight_great = 6f, weight_local = 3f, weight_fallen = 2.5f, weight_common = 1f;

    // 皇帝自己册立储君(见 HeirNamingSystem)：有皇子的几岁起、每年多大机会，太小的皇子不立；没有子嗣的几岁起从宗室诸王里立；
    // 舍长立贤的机会(明君另算)
    public int heir_from = 30, heir_youngest = 6, heir_kinsman_from = 48;
    public float heir_chance = 0.25f, heir_kinsman_chance = 0.3f, heir_by_merit = 0.12f, heir_by_merit_wise = 0.35f;

    public bool NamesHeir(int age, bool children, double roll) =>
        age >= (children ? heir_from : heir_kinsman_from) && roll < (children ? heir_chance : heir_kinsman_chance);

    // 在谱在世的族人超过这么多，各家都生得慢些、一家的人数上限也按比例收：家数年年在涨，单靠每家封顶压不住总数，
    // 存档几百年下来越滚越大。0 = 不限
    public int crowd = 16000;

    // 全世界在谱在世 living 人时的松紧(1 = 不收)
    public double Slack(int living) => crowd <= 0 || living <= crowd ? 1d : (double)crowd / living;

    public House Of(Rank rank) => rank switch
    {
        Rank.Royal => royal,
        Rank.Great => great,
        Rank.Local => local,
        _ => common
    };

    #region 掷数

    // 按人、按年取的 0~1：各个核各算各的，结果同先后无关(原版的随机数只能在主线程掷)
    public static double Roll(long seed, long year, int salt)
    {
        ulong x = (ulong)seed * 0x9E3779B97F4A7C15UL ^ (ulong)year * 0xD1B54A32D192ED03UL ^ (ulong)salt * 0x94D049BB133111EBUL;
        x ^= x >> 30;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 27;
        x *= 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return (x >> 11) * (1d / (1UL << 53));
    }

    #endregion

    #region 寿终

    // age 现在几岁，limit 天年，elapsed 离上一轮几年
    public bool Dies(long id, int age, int limit, int year, int elapsed)
    {
        int over = age - limit;
        if (over < 0) return false;
        elapsed = Math.Max(1, elapsed);
        // 这一轮里才到天年的(含刚过一年)：寿终
        if (over <= Math.Max(1, elapsed)) return true;
        if (over > backlog_after)
        {
            int span = Math.Max(1, backlog_years);
            int slot = (int)((ulong)id % (ulong)span);
            for (int step = 0; step < Math.Min(elapsed, span); step++)
                if (((year - step) % span + span) % span == slot) return true;
            return false;
        }
        return Roll(id, year, 1) < 1d - Math.Pow(1d - overdue_chance, elapsed);
    }

    // 关着真实年龄：原版寿命曲线给的每年机会，跨了几年按年数复合
    public static bool DiesNative(long id, double yearly, int year, int elapsed) =>
        yearly > 0d && Roll(id, year, 2) < 1d - Math.Pow(1d - Math.Min(0.95d, yearly), Math.Max(1, elapsed));

    #endregion

    #region 添丁

    // 能生养的族人(快照)
    public struct Parent
    {
        public long Id;
        // 出生在哪年(带小数)；在世子女
        public double Born;
        public int Children;
        // 这一年要到天年的：那以后不再生
        public double Until;
    }

    public struct Birth
    {
        public long Parent;
        public double Year;
        public bool Son;
    }

    // 一家这一轮添哪些丁。heirs：能承嗣、还不到四十的在世族人；alive：在谱在世的人数；slack 见 Slack——
    // 只剩一两个能承嗣的人家不收，免得人一多就把谁家生断了
    public List<Birth> Births(long clan, Rank rank, IReadOnlyList<Parent> parents, int alive, int heirs, double now, int elapsed, bool maleLine = true, double slack = 1d)
    {
        var born = new List<Birth>();
        House house = Of(rank);
        int years = Math.Min(Math.Max(1, elapsed), catch_up_years);
        var children = parents.Select(parent => parent.Children).ToArray();
        for (int back = years - 1; back >= 0; back--)
        {
            double at = now - back;
            int year = (int)Math.Floor(at);
            // 先长后幼轮着来，年年换个起头，满额时不总是同一房占着
            for (int i = 0; i < parents.Count; i++)
            {
                int index = (i + (year & 0x7fff)) % parents.Count;
                Parent parent = parents[index];
                double age = at - parent.Born;
                if (age < birth_from || age >= house.until + 1 || at > parent.Until || children[index] >= house.children) continue;
                double tight = heirs <= 2 ? 1d : slack;
                if (alive >= house.alive * tight) continue;
                double chance = house.chance * tight * (heirs <= 1 ? house.lone : 1f);
                if (Roll(parent.Id, year, 3) >= chance) continue;
                double when = at - Roll(parent.Id, year, 4);
                bool son = Roll(parent.Id, year, 5) < 0.5d;
                born.Add(new Birth { Parent = parent.Id, Year = Math.Max(now - years, when), Son = son });
                children[index]++;
                alive++;
                if (son == maleLine) heirs++;
            }
        }
        return born;
    }

    #endregion

    #region 接父祖

    // 谱上隔了多少代：祖先 ancestor 年生、本人 child 年生，中间补记几代，各生在哪年(从近祖到父)。
    // 隔得太久(补满了一代还要隔过 parent_max 岁)的返回 null：谱牒失考，只补父辈不接那位祖先
    public List<double> Between(double ancestor, double child)
    {
        double gap = child - ancestor;
        if (gap < parent_min) return null;
        if (gap <= parent_max) return new List<double>();
        int count = Math.Max(1, (int)Math.Round(gap / Math.Max(1, generation_years)) - 1);
        count = Math.Min(count, fillers_max);
        double step = gap / (count + 1);
        if (step > parent_max) return null;
        var born = new List<double>();
        for (int i = 1; i <= count; i++) born.Add(ancestor + step * i);
        return born;
    }

    // 做不做得了他的父亲：生他时的年纪合适，那时(至多早一年)还在世。died 为空 = 没有卒年(在世，或只是销了户)
    public bool CanFather(double born, double? died, double child)
    {
        double age = child - born;
        return age >= parent_min && age <= parent_max && (!died.HasValue || died.Value >= child - 1d);
    }

    #endregion

    public const string FileName = "GenealogyRules.json";
    private static GenealogyRules _config;

    public static GenealogyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<GenealogyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][族谱] {FileName} 读取失败，改用内置值: {exception.Message}");
            }
            return _config ??= new GenealogyRules();
        }
    }
}
