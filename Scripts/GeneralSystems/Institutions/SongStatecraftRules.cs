using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 宋制七项的数(见 SongStatecraft)：根目录 SongStatecraftRules.json。算法只认数，不碰世界对象
public sealed class SongStatecraftRules
{
    public bool enabled = true;

    // ── 二府三司：中书门下理政、枢密院掌兵、三司理财，相权一分为三 ──
    // 成年皇帝亲政时权臣每月坐大乘这么多(至少 1)；冗费积弊每年多长
    public float bureaus_minister = 0.6f, bureaus_bloat = 0.5f;

    // ── 台谏合一：御史台与谏院合流，言官风闻言事 ──
    // 吏治积弊每年少长、党争积弊每年多长；清议每年回落到的中线(本来 50)
    public float censor_graft = 1.5f, censor_faction = 1f, censor_qingyi = 55f;

    // ── 分路监司：路设转运、提刑、提举常平，州设通判 ──
    // 各行政区与各城的腐败每年降几分(腐败按 0~1 记)
    public float circuit_corruption = 0.006f;

    // ── 禁厢更戍：禁军厢军、更戍法、以文驭武 ──
    // 禁军忠诚目标加多少；同一统领掌军多年不再算私兵化；武人一派独大使禁军跋扈的扣分乘这么多；
    // 武备、冗费积弊每年各多长
    public float rotation_loyalty = 10f, rotation_unrest = 0.5f, rotation_military = 1f, rotation_bloat = 1f;
    public bool rotation_no_private_army = true;

    // ── 殿试糊名：殿试定名次、弥封誊录 ──
    // 开了科举以后世家靠恩荫、家学占官位的机会再乘这么多；科场舞弊的机会乘这么多；每次常科天命多加
    public float sealed_gentry = 0.6f, sealed_fraud = 0.4f;
    public int sealed_mandate = 1;

    // ── 交子会子：官印纸币 ──
    // 每年多进经常收入的几成(钞引之利)；亏空时滥发会子，铸劣钱、滥发钞多进的钱乘这么多，钱法也败坏得快这么多倍
    public float paper_income = 0.03f, paper_debase_gain = 1.5f, paper_debase_speed = 1.5f;

    // ── 市舶司：港口抽解 ──
    // 本国港口海上商路的关税乘这么多，抽解后的税率至多
    public float maritime_tariff = 1.6f, maritime_rate_cap = 0.5f;

    // 权臣每月坐大的点数(只管正数；乘完至少 1，不让二府三司把权臣一笔勾掉)
    public int MinisterGrowth(int monthlyChange) =>
        monthlyChange <= 0 ? monthlyChange : Math.Max(1, (int)Math.Round(monthlyChange * Math.Max(0f, bureaus_minister), MidpointRounding.AwayFromZero));

    // 滥发纸币后钱法败坏到几成：本来从 before 败坏到 after，纸币快 paper_debase_speed 倍
    public float PaperDebase(float before, float after) =>
        Clamp01(before + Math.Max(0f, after - before) * Math.Max(1f, paper_debase_speed));

    // 港口抽解后的关税税率
    public double MaritimeRate(double rate) => Math.Min(Math.Max(rate, maritime_rate_cap), rate * Math.Max(1f, maritime_tariff));

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    public const string FileName = "SongStatecraftRules.json";
    private static SongStatecraftRules _config;

    public static SongStatecraftRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<SongStatecraftRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][宋制] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new SongStatecraftRules();
        }
    }
}
