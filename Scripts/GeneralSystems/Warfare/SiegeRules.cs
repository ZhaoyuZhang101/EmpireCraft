using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 围城耗粮的数值与算法(根目录 SiegeRules.json，见 FrontSystem.Siege)。算法只认数，不碰世界对象
public sealed class SiegeRules
{
    // 一座城至少够吃几个月(户有余粮)；仓里的存粮另加，至多加这么多个月
    public float base_months = 6f;
    public float stock_months_max = 24f;
    // 围得松时(城外的地、通往别城的路都在)一个月只算耗这么多，围死了耗满一个月
    public float open_burn = 0.35f;
    // 守军也要吃饭：守军与百姓一样多时，耗粮至多再加这么多倍
    public float garrison_mouths_max = 1f;
    // 断了陆路、港口还通着的城，算围住几成
    public float port_tightness = 0.5f;
    // 解围满几个月，城里重新备粮
    public int lift_months = 3;
    // 粮尽之后：守军每月多掉的组织度、逃散的比例，守城战力每月减几成、最低剩几成
    public float starve_org = 6f;
    public float starve_desert = 0.04f;
    public float weaken_per_month = 0.08f;
    public float weaken_floor = 0.35f;
    // 粮尽第几个月起可能开城，每多一个月加多少，至多多少
    public int yield_from_month = 3;
    public float yield_step = 0.1f;
    public float yield_max = 0.6f;

    // 强攻：守方靠城防战力乘多少
    public float storm_defence = 1.25f;
    // 城墙(用户 2026-12-23 选定；use_walls 关掉时城防一律按 storm_defence)：城防 = 1 + 墙厚 × 还剩几成。墙厚按城的规模五档(赤贫到富庶主城)，
    // 都城至少 wall_capital。攻方每月毁掉几成，看器械：没有器械、冲车云梯(石工)、投石机(算学)、火炮(火药且有炮兵)、重炮营；解围后每月修回 wall_repair
    public bool use_walls = true;
    public float[] wall_thick = { 0.05f, 0.1f, 0.25f, 0.4f, 0.65f };
    public float wall_capital = 0.5f;
    public float wall_bare = 0.08f;
    public float wall_ram = 0.16f;
    public float wall_stone = 0.25f;
    public float wall_cannon = 0.35f;
    public float wall_heavy = 0.5f;
    public float wall_repair = 0.1f;

    // damage 是毁掉的几成(0~1)
    public float Wall(int tier, bool capital, float damage)
    {
        if (!use_walls || wall_thick == null || wall_thick.Length == 0) return storm_defence;
        float thick = wall_thick[Math.Max(0, Math.Min(wall_thick.Length - 1, tier))];
        if (capital) thick = Math.Max(thick, wall_capital);
        return 1f + thick * (1f - Math.Max(0f, Math.Min(1f, damage)));
    }

    public float Batter(bool masonry, bool mathematics, bool cannon, bool heavy) =>
        heavy ? wall_heavy : cannon ? wall_cannon : mathematics ? wall_stone : masonry ? wall_ram : wall_bare;

    // 强攻的胜算(攻方占几成)到这里就强攻；不到 storm_min 不强攻。两者之间看存粮
    public float storm_sure = 0.7f;
    public float storm_min = 0.5f;
    // 野战的胜算不到这里围不住城
    public float invest_min = 0.4f;
    // 城里的粮还够吃这么多个月以上就不等了；攻方自己的补给低于几成也等不起
    public float patience_months = 4f;
    public float hungry_supply = 0.5f;
    // 围困时伤亡、掉组织度是强攻的几成，城外的路断了几成
    public float invest_loss = 0.2f;
    public float invest_org = 0.15f;
    public float invest_tightness = 0.7f;

    // 与本土隔开、四面都是敌境的孤城(见 FrontSystem.CutOff)：断补给满几个月开城，城里有军的守到第几个月；一片超过几座城的不算
    public int pocket_months = 1;
    public int pocket_garrison_months = 3;
    public int pocket_cities = 5;

    // 打到城下围不围(真 = 围困，假 = 强攻)。storm/field 强攻与野战时攻方占几成；foodMonths 照围困的耗法城里还能吃几个月；
    // supply 攻方补给；guns 有破城的火炮；storming 上个月已在强攻
    public bool Choose(float storm, float field, float foodMonths, float supply, bool guns, bool storming)
    {
        if (storm >= storm_sure || field < invest_min) return false;
        if (storm < storm_min) return true;
        return !storming && !guns && supply >= hungry_supply && foodMonths <= patience_months;
    }

    // 被围之初存粮够吃几个月：need 是全城一个月的口粮
    public float Stores(float stock, float need) =>
        base_months + (need <= 0f ? 0f : Math.Max(0f, Math.Min(stock_months_max, stock / need)));

    // 围得多紧(0~1)：城外的地丢了几成；四邻没有一座自己人的城就是断了外援，港口还通着的打折
    public float Tightness(float lostShare, bool cutOff, bool portOpen)
    {
        float tight = Math.Max(0f, Math.Min(1f, lostShare));
        if (cutOff) tight = Math.Max(tight, portOpen ? port_tightness : 1f);
        return tight;
    }

    // 一个月耗掉几个月的粮
    public float Burn(float tightness, float garrison, float people) =>
        (open_burn + (1f - open_burn) * Math.Max(0f, Math.Min(1f, tightness))) *
        (1f + garrison_mouths_max * (people <= 0f ? 1f : Math.Max(0f, Math.Min(1f, garrison / people))));

    // 粮尽第 months 个月，守城战力剩几成
    public float Defence(int months) => months <= 0 ? 1f : Math.Max(weaken_floor, 1f - weaken_per_month * months);

    // 粮尽第 months 个月，这个月开城的概率
    public float YieldChance(int months) =>
        months < yield_from_month ? 0f : Math.Min(yield_max, yield_step * (months - yield_from_month + 1));

    public const string FileName = "SiegeRules.json";
    private static SiegeRules _config;

    public static SiegeRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<SiegeRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][围城] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new SiegeRules();
        }
    }
}
