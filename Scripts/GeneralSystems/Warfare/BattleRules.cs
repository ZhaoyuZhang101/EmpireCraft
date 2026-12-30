using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 会战的数值与算法(根目录 BattleRules.json，见 FrontSystem.Engagements)。算法只认数，不碰世界对象
public sealed class BattleRules
{
    // 陆上行军快几倍(1 时步兵一个月走半块地，八块外的城要走一年半，仗大半耗在路上)
    public float march_pace = 3f;
    // 攻方先到的军等后队几个月再打
    public int mass_months = 1;
    // 多少块地以内、腾得出手的军都赶来
    public float join_zones = 8f;
    // 打满这么多个月还没分出胜负，按当时的战况判；哪一边占到这么多成当月就分胜负
    public int max_months = 6;
    public float decisive = 0.65f;
    // 敌军退了，守军在原处再守几个月(免得来一回撤一回)
    public int post_months = 2;
    // 攻方打赢会战后趁胜追击：这么多个月里在那座城推进快几倍
    public int pursuit_months = 3;
    public float pursuit_pace = 3f;
    // 没有军队守着的城，推进快几倍(与追击取大)
    public float open_pace = 2f;
    // 抽军守城时，正在进攻的军算多远这么多块地
    public float committed_zones = 16f;
    // 打赢会战，胜方各军士气回升多少(好接着打下一仗)
    public float win_org = 35f;
    // 统领的才能：每点武略加多少战力、至多加多少
    public float general_per_warfare = 0.012f;
    public float general_max = 0.25f;
    // 不到四城的小国，住满了几成才谋划对外开战(原版六成，见 NoCommonersPatch.WarNeedScaled)
    public float small_war_fill = 0.35f;

    // 接战正面(用户 2026-12-23 选定)：人多的一边至多上到人少一边的几倍，按地形；其余是后备，战力只算 front_reserve 成、不受折损，
    // 轮换着上，全军组织度掉得慢。各场仗大小差几十倍，所以按倍数定，不定死人数
    public bool use_front = true;
    public float front_reserve = 0.25f;
    public Dictionary<string, float> front_width = new()
    {
        ["Plains"] = 2.5f, ["Desert"] = 2.5f, ["Plateau"] = 2.2f, ["Snow"] = 2f, ["Forest"] = 1.8f, ["Hills"] = 1.8f, ["Urban"] = 1.8f,
        ["River"] = 1.6f, ["Jungle"] = 1.5f, ["Swamp"] = 1.5f, ["Mountain"] = 1.3f
    };
    // 兵种合不合地形(没写的按 1)：mounted 骑兵、战车、装甲，foot 步兵、火枪、步枪，missile 弓兵；民兵、火炮、飞机不分地形
    public bool use_match = true;
    public Dictionary<string, Dictionary<string, float>> match = new()
    {
        ["mounted"] = new()
        {
            ["Plains"] = 1.15f, ["Desert"] = 1.15f, ["Plateau"] = 1.05f, ["Snow"] = 0.95f, ["Hills"] = 0.9f, ["River"] = 0.85f, ["Forest"] = 0.8f,
            ["Mountain"] = 0.7f, ["Urban"] = 0.7f, ["Jungle"] = 0.65f, ["Swamp"] = 0.65f
        },
        ["foot"] = new() { ["Mountain"] = 1.1f, ["Hills"] = 1.05f, ["Forest"] = 1.05f, ["Urban"] = 1.05f },
        ["missile"] = new() { ["River"] = 1.1f, ["Hills"] = 1.05f, ["Mountain"] = 1.05f, ["Forest"] = 0.9f, ["Jungle"] = 0.9f }
    };
    // 追击：溃退的一边再折 chase_base，胜方骑兵(抵掉败方骑兵 chase_cover 成)与败兵一样多时再加 chase_mounted；地越崎岖折得越少(没写的按 1)
    public bool use_chase = true;
    public float chase_base = 0.08f, chase_mounted = 0.22f, chase_cover = 0.7f;
    public Dictionary<string, float> chase_open = new()
    {
        ["Plateau"] = 0.9f, ["Snow"] = 0.7f, ["Hills"] = 0.7f, ["River"] = 0.7f, ["Forest"] = 0.6f, ["Urban"] = 0.5f, ["Mountain"] = 0.4f,
        ["Jungle"] = 0.4f, ["Swamp"] = 0.4f
    };
    // 守军与援军分开：城外打输、还站得住的军退进城里守着，不跟着溃退；城里装得下百姓的 garrison_room 成，离城心 garrison_reach 块地以内的才退得进。
    // 打到城下时城外还有援军，先在野外分胜负(没有城防)，城里的不动；援军退了才轮到攻城
    public bool use_garrison = true;
    public float garrison_room = 0.15f, garrison_reach = 3f;

    // 被围要有敌军围着：pocket_enemy_reach 块地以内的敌军不到围内各军合计的 pocket_enemy_share 成，四周只是没人守的敌占地，不算被围，
    // 照常往前打，就地征粮(补给至少 pocket_forage)
    public float pocket_enemy_reach = 5f, pocket_enemy_share = 0.5f, pocket_forage = 0.4f;

    public bool Pinned(float men, float foes) => foes >= 1f && foes >= men * pocket_enemy_share;

    // 渡海：各路登陆合计至多能上阵兵力的 landing_share 成；兵少的国家按 landing_small_share 成算，至多到一支先遣军(landing_vanguard 人)。
    // 已有兵在岸上、在途的一路，不到一支先遣军也添兵，每次至少 landing_reinforce 人
    public float landing_share = 0.35f, landing_small_share = 0.5f, landing_vanguard = 1000f, landing_reinforce = 200f;

    // 各路登陆合计至多派多少人
    public float LandingTotal(float ready) => Math.Max(ready * landing_share, Math.Min(landing_vanguard, ready * landing_small_share));

    // 其中一路至多多少人：平分，平分下来不够一支先遣军的先凑够一支
    public float LandingEach(float total, int ways) => Math.Max(total / Math.Max(1, ways), Math.Min(landing_vanguard, total));

    // 从一支军里分兵渡海，至少要分出多少人
    public float LandingDetach(float strength, bool reinforcing) =>
        Math.Min(reinforcing ? landing_reinforce : landing_vanguard, strength * landing_small_share);

    private static float Of(Dictionary<string, float> table, string key, float other) =>
        table != null && key != null && table.TryGetValue(key, out float value) ? value : other;

    // 这一边上得了几成人(0~1)
    public float Front(float men, float foes, string terrain) =>
        !use_front || men <= 0f || foes <= 0f ? 1f : Math.Min(1f, Of(front_width, terrain, 2f) * Math.Min(men, foes) / men);

    // 上得了 share 成时战力剩几成
    public float FrontPower(float share) => share + front_reserve * (1f - share);

    // 上得了 share 成时全军组织度掉得多快：后备轮换
    public static float FrontTire(float share) => 0.5f + 0.5f * share;

    public float Match(string arm, string terrain) =>
        use_match && arm != null && match != null && match.TryGetValue(arm, out Dictionary<string, float> table) ? Of(table, terrain, 1f) : 1f;

    // 溃退的一边被追上再折几成
    public float Chase(float mounted, float foeMounted, float beaten, string terrain)
    {
        if (!use_chase || beaten <= 0f) return 0f;
        float riders = Math.Max(0f, mounted - foeMounted * chase_cover);
        return (chase_base + chase_mounted * Math.Min(1f, riders / beaten)) * Of(chase_open, terrain, 1f);
    }

    // 这一仗打成什么样：1 攻方胜、-1 守方胜、0 接着打。ratio 攻方占几成
    public int Verdict(float ratio, bool attackersStand, bool holdersStand, int months)
    {
        if (attackersStand != holdersStand) return attackersStand ? 1 : -1;
        if (!attackersStand || months >= max_months) return ratio >= 0.5f ? 1 : -1;
        return ratio >= decisive ? 1 : ratio <= 1f - decisive ? -1 : 0;
    }

    public float General(int warfare) => 1f + Math.Min(general_max, Math.Max(0, warfare) * general_per_warfare);

    // 战役档案(见 WarCampaigns)：歇了几个月没打算收场；逐月兵力至多几格；双方合起来不到多少人的小仗只留摘要；
    // 赢的一边不到对面几成算以少胜多；一场仗至多几役、天下至多几场仗、几役留逐月兵力；战报摘几条
    public int campaign_gap = 3, campaign_months = 36, campaign_detail_men = 1500;
    public float campaign_few = 0.67f;
    public int campaign_per_war = 60, campaign_wars = 160, campaign_details = 240, campaign_log = 24;

    public const string FileName = "BattleRules.json";
    private static BattleRules _config;

    public static BattleRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<BattleRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][会战] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new BattleRules();
        }
    }
}
