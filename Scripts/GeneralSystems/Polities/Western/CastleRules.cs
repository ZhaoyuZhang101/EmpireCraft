using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 城堡的算术(根目录 CastleRules.json)，只认数，不碰世界对象。用在 CastleSystem
public sealed class CastleRules
{
    public const int Wood = 1, Stone = 2, Great = 3;
    // 堡外的情形：没人管、留兵看住、围死
    public const int Loose = 0, Watched = 1, Invested = 2;
    // 这个月守堡的结局：接着守、粮尽开门、见援军无望献堡、被强攻打下
    public const int Holds = 0, Starved = 1, Yielded = 2, Stormed = 3;

    public bool enabled = true;
    // 一城至多几座；头一回铺开时边境、内地的城有城堡的机会；此后每年新筑的机会
    public int most = 2;
    public float seed_border = 0.6f, seed_inner = 0.15f, build_border = 0.08f, build_inner = 0.02f;
    // 每年加固一级的机会，离上回动工至少几年；三级各要多少钱，在废堡上重起打几折；废堡几年后湮没
    public float raise_chance = 0.05f, raise_years = 10f;
    public int[] costs = { 40, 120, 300 };
    public float ruin_discount = 0.5f, ruin_years = 30f;
    // 王权低于这里，领主另有机会私筑；高过 raze_power，国王每年有机会勒令拆一座
    public float private_power = 45f, private_chance = 0.05f, raze_power = 65f, raze_chance = 0.4f;
    // 三级各驻多少人、存几个月的粮
    public int[] garrisons = { 60, 120, 220 }, stores = { 6, 12, 18 };
    // 罩着几块地以内；罩着的地少收几成税和兵；运粮经过的折损(看住的、没人看的)
    public int reach = 2;
    public float yield_loss = 0.5f, supply_watched = 0.06f, supply_loose = 0.2f;
    // 过路的军至多分出几成人；留的兵是守军的几倍才算看住、围死；援军是堡外兵的几倍就解围
    public float give_share = 0.2f, watch_ratio = 0.4f, siege_ratio = 1.5f, relief_ratio = 1.5f;
    // 有破城的重炮，守势剩几成
    public float gun_factor = 0.5f;
    // 强攻：在场的兵是守军的几倍、围了几个月以后、每月的机会；折损按守军的几倍；打烂的机会
    public float storm_ratio = 8f, storm_chance = 0.3f, storm_loss = 1f, storm_ruin = 0.35f;
    public int storm_after = 2;
    // 围了几个月、四近没有援军，守将开始动摇，每月加几分，至多
    public int yield_from = 3;
    public float yield_step = 0.05f, yield_most = 0.4f;
    // 议和时每座还在守的城堡把这座城的要价抬高几成
    public float price = 0.25f;

    private static int At(int[] table, int level) => table == null || table.Length == 0 ? 0 : table[Math.Max(0, Math.Min(table.Length - 1, level - 1))];

    public int Garrison(int level) => At(garrisons, level);
    public int Stores(int level) => At(stores, level);
    public int Cost(int level, bool onRuin) => (int)Math.Round(At(costs, level) * (onRuin ? ruin_discount : 1f));

    // 今年新筑几成机会。obsolete：军事革命以后不再新筑
    public float BuildChance(bool border, int standing, bool obsolete) =>
        obsolete || standing >= most ? 0f : border ? build_border : build_inner;

    public float PrivateChance(float power, int standing, bool obsolete) =>
        obsolete || standing >= most || power >= private_power ? 0f : private_chance * (1f - Math.Max(0f, power) / private_power) * 2f;

    // 三级里眼下修得起哪一级的样式：会砌石才有石堡，懂几何才有大堡
    public static int Best(bool masonry, bool mathematics) => !masonry ? Wood : mathematics ? Great : Stone;

    // 在场的军一共能分多少人出来，够不够看住；不够就索性不留
    public float Detach(float garrison, float watch, float present)
    {
        float need = garrison * siege_ratio - watch, can = present * give_share;
        if (need <= 0f || can <= 0f) return 0f;
        float give = Math.Min(need, can);
        return watch + give >= garrison * watch_ratio ? give : 0f;
    }

    public int State(float garrison, float watch) =>
        watch <= 0f || watch < garrison * watch_ratio ? Loose : watch >= garrison * siege_ratio * 0.95f ? Invested : Watched;

    // 援军在场、压得过堡外的兵：解围
    public bool Relieved(float watch, float besiegers, float relief) => relief > 0f && relief >= (watch + besiegers) * relief_ratio;

    // 一个月以后的存粮：围死了只出不进，没围死慢慢补
    public float Supplies(float left, int state, int level) =>
        state == Invested ? Math.Max(0f, left - 1f) : Math.Min(Stores(level), left + (state == Loose ? 1f : 0f));

    // months 围了几个月；present 在场攻方的兵；hope 四近有自己人；rollStorm、rollYield 都是 0~1
    public int Month(int state, float left, int months, float garrison, float present, bool guns, bool hope, float rollStorm, float rollYield)
    {
        if (state != Invested) return Holds;
        if (left <= 0f) return Starved;
        float held = garrison * (guns ? gun_factor : 1f);
        if (months >= storm_after && present >= held * storm_ratio && rollStorm < storm_chance) return Stormed;
        if (!hope && months >= yield_from && rollYield < Math.Min(yield_most, (months - yield_from + 1) * yield_step)) return Yielded;
        return Holds;
    }

    public float StormLoss(float garrison, bool guns) => garrison * storm_loss * (guns ? gun_factor : 1f);

    // 罩着这座城几成地，税和兵收得到几成
    public float Yield(float covered) => 1f - yield_loss * Math.Max(0f, Math.Min(1f, covered));

    public float Supply(int state) => state == Loose ? supply_loose : supply_watched;

    public const string FileName = "CastleRules.json";
    private static CastleRules _config;

    public static CastleRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<CastleRules>(File.ReadAllText(path), new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][城堡] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new CastleRules();
        }
    }
}
