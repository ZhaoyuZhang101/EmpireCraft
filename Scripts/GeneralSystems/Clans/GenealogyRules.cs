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

    // 民间选秀(见 MaidenSelection)：选几岁到几岁的，一次选几位，待选的至多攒几位
    public int maiden_from = 16, maiden_to = 22, maiden_batch = 6, maiden_waiting = 12;

    public bool MaidenAge(int age) => age >= maiden_from && age <= maiden_to;

    public int MaidensToCall(int waiting) => Math.Max(0, Math.Min(maiden_batch, maiden_waiting - waiting));

    // 公主几岁起有封号(见 PrinceLineage.GrantPrincesses)
    public int princess_from = 15;

    // 封国请立世子(见 FiefHeirSystem)
    public sealed class FiefHeir
    {
        // 国君几岁起请、嗣子至少几岁、每年多大机会；驳回以后隔几年再请
        public int from = 28, youngest = 6, retry_years = 5;
        public float chance = 0.3f;
        // 驳回的机会：平时、正行推恩令另加、积怨最深时另加、合起来封顶；天命低于 weak_mandate 的朝廷只按几成
        public float refuse = 0.06f, refuse_edict = 0.12f, refuse_grudge = 0.3f, refuse_max = 0.45f, weak_factor = 0.3f;
        public int weak_mandate = 35;
        // 驳回一次，封国对朝廷添多少不满(会淡去)
        public int refuse_resent = 8;
        // 没册过世子国君就死了：推恩至多分出都城以外的几成；直接除国、嗣子只留食邑的机会
        public float cut_share = 0.67f, revert = 0.12f;

        public bool Asks(int age, int yearsSinceRefused, double roll) => age >= from && yearsSinceRefused >= retry_years && roll < chance;

        public float RefuseChance(int opinion, bool edict, int mandate)
        {
            float grudge = Math.Max(0f, Math.Min(1f, -opinion / 100f));
            float value = Math.Min(refuse_max, refuse + (edict ? refuse_edict : 0f) + grudge * refuse_grudge);
            return mandate < weak_mandate ? value * weak_factor : value;
        }

        // 每位没有承国的子孙一城，至多都城以外的 cut_share(零头进一，不到半成的抹掉)
        public int Cuts(int otherCities, int youngerSons) => otherCities <= 0 || youngerSons <= 0 ? 0
            : Math.Min(youngerSons, Math.Min(otherCities, (int)Math.Ceiling(otherCities * cut_share - 0.05f)));
    }

    public FiefHeir fief_heir = new();

    // 东宫属官与太子监国(见 EasternPalace)
    public sealed class EastPalace
    {
        // 太子几岁起有属官、几岁起可以监国；皇帝几岁起算年迈
        public int staff_from = 8, regent_from = 18, old_from = 58;
        // 年迈、怠政的皇帝每年命太子监国的机会；收回大政后隔几年再说
        public float old_chance = 0.2f, idle_chance = 0.35f;
        public int retry_years = 5;
        // 太子每年长的名望：每位属官、监国
        public int staff_renown = 1, regent_renown = 4;
        // 收回大政的机会：平时、太子名望盖过皇帝、每位属官、皇帝多疑；明君乘多少；收回时属官坐罪一人的机会
        public float revoke = 0.03f, revoke_outshone = 0.12f, revoke_staff = 0.01f, revoke_paranoid = 0.12f, revoke_wise = 0.4f, revoke_blame = 0.4f;
        // 监国的太子批奏议，偏着属官所在派系的一份
        public float side = 0.15f;
        // 即位：属官各得的名望、政绩，所在派系的占比、圣眷
        public int accede_renown = 40, accede_performance = 300, accede_faction = 4;
        public float accede_favor = 20f;
        // 被废：所在派系减圣眷、添怨望，属官各自罢官的机会
        public float disgrace_favor = 15f, disgrace_grievance = 10f, disgrace_oust = 0.5f;

        // 该不该命太子监国：怠政的、年迈的；不该为空
        public string Entrusts(int crownAge, int emperorAge, bool neglects, int yearsSinceRevoked, double roll)
        {
            if (crownAge < regent_from || yearsSinceRevoked < retry_years) return "";
            if (neglects) return roll < idle_chance ? "idle" : "";
            return emperorAge >= old_from && roll < old_chance ? "old" : "";
        }

        public float RevokeChance(bool outshone, int staff, bool paranoid, bool wise) =>
            (revoke + (outshone ? revoke_outshone : 0f) + staff * revoke_staff + (paranoid ? revoke_paranoid : 0f)) * (wise ? revoke_wise : 1f);
    }

    public EastPalace east_palace = new();

    // 藩国自有朝堂(见 VassalCourt)
    public sealed class VassalCourts
    {
        // 设朝堂：至少几城、多少人口，每月多大机会；不再有宗主的每月多大机会称帝
        public int found_cities = 3, found_population = 200;
        public float found_chance = 0.05f, proclaim_chance = 0.02f;
        // 列强扶外藩称帝(见 SubTianxia.Severance)：每月几成、国力要是它几倍，称帝几年后立为傀儡、再几年合并
        public float sever_chance = 0.03f, sever_power = 2f;
        public int puppet_years = 6, merge_years = 6;
        // "有某"的尊称：称藩满几年、离心低于多少才有，高过多少去掉
        public int bound_years = 10;
        public float bound_loyal = 0.2f, bound_break = 0.5f;
        // 述职：隔几年、到年头以后每月多大机会；有驻官的隔几年；每次离心减多少
        public int audience_years = 6, audience_years_commanded = 3;
        public float audience_chance = 0.06f, audience_ease = 0.3f;
        // 请立世子被驳回：离心加多少
        public float refuse_leaving = 0.1f;
        // 子天下的人入朝：中枢每次出缺多大机会到外藩挑，朝中至多几人(见 GuestOfficials)
        public float guest_chance = 0.12f;
        public int guest_most = 3;
        // 宗藩之谊：毫无离心时的好感
        public int tie_opinion = 40;

        // leaving：离心(0~1)，不是宗藩为负
        public int Tie(float leaving) => leaving < 0f ? 0 : (int)Math.Round(tie_opinion * (1f - leaving));

        public bool Roomy(int cities, int population) => cities >= found_cities && population >= found_population;

        public bool Bound(bool already, int years, float leaving) => already ? leaving <= bound_break : years >= bound_years && leaving < bound_loyal;

        public bool Attends(int years, bool commanded, double roll) =>
            years >= (commanded ? audience_years_commanded : audience_years) && roll < audience_chance;
    }

    public VassalCourts vassal_court = new();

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

    #region 谱牒：本姓、复姓、修谱、假托(见 LineageBook)

    // 用户 2026-12-22："未来可能还会有人把姓氏改回来或者有人假托""不要忘干净，参考历史上的族谱"。
    // 史上宋以后私家修谱，明清讲"三十年一修"；改姓的缘由、本姓都写在谱上，风头过了后人凭谱复姓、认祖归宗；
    // 开国之君自称前朝或古贤之后、起事的冒称前朝皇子、新起的人家修谱攀附名门郡望，修谱联宗时能查出一部分
    public sealed class Register
    {
        // 几年一修谱(世家、豪族；按宗族错开)
        public int revise_years = 30;
        // 清算之后留在新朝境内的前朝宗室，每一支整支改姓避祸的机会
        public float flee_rename = 0.5f;
        // 缘由没了(逼他改姓的那一朝亡了、换了姓)每年复本姓的机会：避祸改的、易俗改的；修谱那一年乘 revise_factor；
        // 离改姓每过 restore_half_life 年减半(几代以后新姓也成了自家的姓：避祸的终究多半复了，易俗的大多沿用，史上北魏所改汉姓多传下来)
        public float restore_flee = 0.1f, restore_reform = 0.005f, revise_factor = 2f, restore_half_life = 60f;
        // 赐姓(见 SurnameGrantSystem)：战功首功、次功的将领，外族出身的再乘 grant_foreign_factor；赐姓那一朝亡了以后每年复本姓的机会
        public float grant_first = 0.1f, grant_second = 0.03f, grant_foreign_factor = 2.5f, restore_grant = 0.01f;
        // 每年赐给来附的外族国君、本族的藩镇国君的机会；朝廷到了末世，拉拢人心更勤，乘 grant_crisis_factor
        public float grant_ally = 0.03f, grant_vassal = 0.004f, grant_crisis_factor = 2f;
        // 受赐之家立国，接着打赐姓那一朝国号的机会(后唐)；那一朝亡了几年以内；打着时的正统
        public float grant_name = 0.7f;
        public int grant_name_years = 100, grant_legitimacy = 4;
        // 外族王朝改从汉姓：融合完成时王族、各家的机会；从俗、兼用期间每年王族、各家的机会(兼用的守本俗，多半沿用本姓)；易俗改制时各家的机会
        public float sinicize_royal = 0.8f, sinicize_house = 0.6f, sinicize_adopt_royal = 0.05f, sinicize_adopt_house = 0.03f,
            sinicize_joint_royal = 0.001f, sinicize_joint_house = 0.004f, reform_house = 0.75f;
        // 开国之君假托：同姓的前朝(做过一朝之君的皇族)、同姓的先师之后；前朝亡了至多 claim_years 年还托得上
        public float claim_dynasty = 0.6f, claim_sage = 0.3f;
        public int claim_years = 500, claim_window = 5;
        // 假托的正统加减：托着的时候 +claim_bonus；被揭穿以后 exposed_years 年里 exposed_penalty
        public int claim_bonus = 6, exposed_penalty = -6, exposed_years = 30;
        // 假托每年被揭穿的机会；被托的那一族谱牒可考(还有族人在世、近年修过谱)乘 kept_factor
        public float claim_expose = 0.01f, kept_factor = 2f;
        // 豪族修谱攀附同姓名门：机会、门第(先世官爵一项)加多少；名门头一回修谱时查出冒认的机会(没查出就认作同宗)
        public float attach_chance = 0.25f, attach_bonus = 8f, attach_expose = 0.3f;
        // 起事冒名前朝之后(见 PretenderSystem)：前朝谱牒可考的，揭穿机会乘这么多
        public float pretender_kept = 1.5f;

        // 这一年修不修谱：上回修谱满 revise_years 年；从没修过的按宗族 id 错开
        public bool Revises(int yearsSince, long clanId, int year) =>
            yearsSince < 0 ? (year + clanId) % Math.Max(1, revise_years) == 0 : yearsSince >= revise_years;

        // 复本姓的机会：缘由没了才复；手改的、缘由还在的不复。yearsSinceChange：离改姓几年
        public float RestoreChance(string reason, bool causeGone, bool revising, float yearsSinceChange)
        {
            if (!causeGone) return 0f;
            float chance = reason == "flee" ? restore_flee : reason == "reform" ? restore_reform : reason == "grant" ? restore_grant : 0f;
            float fade = restore_half_life > 0f ? (float)Math.Pow(0.5d, Math.Max(0f, yearsSinceChange) / restore_half_life) : 1f;
            return Math.Min(1f, chance * fade * (revising ? revise_factor : 1f));
        }

        // 战功赐姓的机会：grade 1 首功、2 次功
        public float GrantChance(int grade, bool foreign, bool crisis) =>
            Math.Min(1f, (grade == 1 ? grant_first : grade == 2 ? grant_second : 0f) * (foreign ? grant_foreign_factor : 1f) * (crisis ? grant_crisis_factor : 1f));

        // 每年赐给国君的机会
        public float GrantRulerChance(bool foreign, bool crisis) => Math.Min(1f, (foreign ? grant_ally : grant_vassal) * (crisis ? grant_crisis_factor : 1f));

        // 改从汉姓的机会：完成融合的一次，从俗、兼用的每年
        public float SinicizeChance(bool royal, bool adopt, bool finished) =>
            finished ? royal ? sinicize_royal : sinicize_house
            : adopt ? royal ? sinicize_adopt_royal : sinicize_adopt_house
            : royal ? sinicize_joint_royal : sinicize_joint_house;

        // 假托被揭穿的机会
        public float ExposeChance(bool kept) => Math.Min(1f, claim_expose * (kept ? kept_factor : 1f));

        // 假托的正统：托着的 +claim_bonus，揭穿后 exposed_years 年里 exposed_penalty，再往后不计
        public int ClaimLegitimacy(bool claimed, double exposedYears) =>
            !claimed ? 0 : exposedYears < 0d ? claim_bonus : exposedYears < exposed_years ? exposed_penalty : 0;
    }

    public Register register = new();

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
