using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 王室司法与法典的规则(根目录 JusticeRules.json)。只认数，不碰世界对象；用在哪里见 JusticeSystem
public sealed class JusticeRules
{
    public bool enabled = true;
    // 巡回法官：王权过 firm 才推得开，满王权一年进 grow 分、王权扫地一年退 shrink 分；城主私兵占满时一年拖后 lord_drag 分；有法典的每年多进 code_push 分
    public float firm = 45f, grow = 6f, shrink = 5f, lord_drag = 6f, code_push = 1.5f;
    // 王室审案的份额到几分领主才计较；几成会抗命(乘私兵占比)；国王压不住：份额退几分、王权跌几分；压得住：罚领主那城民间几成现钱
    public float defy_from = 25f, defy = 0.35f, defy_lost = 14f, defy_power = 2f, defy_fine = 0.05f;
    // 各城都归王室审时王权加几分、有法典加几分；城里安定度各加几分；每户一年的诉讼费与罚金
    public float power_most = 9f, code_power = 5f, calm_most = 3f, code_calm = 4f, fine_per_house = 0.004f;
    // 编法典：王权、各城平均份额至少几分；编几年、花几成岁入、国库要有几倍；够格的一年几成动手；换了国王几成作罢；多少年后可以重编；编成得名望
    public float draft_power = 55f, draft_court = 35f, draft_cost = 0.3f, draft_reserve = 2f, draft_chance = 0.025f, draft_drop = 0.5f;
    public int draft_years = 5, renew_years = 80, maker_renown = 80;
    // 法典多少年里慢慢过时、最少剩几成；没有法典的邻国一年几成照抄、抄来的顶几成用、原编者得名望
    public int fade_years = 150, borrow_renown = 15;
    public float fade_floor = 0.3f, borrow_chance = 0.01f, borrow_share = 0.5f;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(100f, value));

    // held：城主私兵占比 0～1；code：法典顶几成用
    public float Court(float now, float power, float held, float code) => Clamp(now +
        (power >= firm ? (power - firm) / Math.Max(1f, 100f - firm) * grow + code * code_push : -(firm - power) / Math.Max(1f, firm) * shrink) - held * lord_drag);

    public float Defy(float court, float held) => court < defy_from ? 0f : Math.Max(0f, Math.Min(1f, held * defy * court / 50f));
    public float Power(float averageCourt, float code) => averageCourt / 100f * power_most + code * code_power;
    public float Calm(float court, float code) => court / 100f * calm_most + code * code_calm;
    public long Fines(int households, float court) => (long)Math.Round(Math.Max(0, households) * (double)fine_per_house * Clamp(court) / 100d);
    public int DraftCost(double income) => (int)Math.Max(50d, Math.Min(int.MaxValue, Math.Round(Math.Max(0d, income) * draft_cost)));
    public float Code(int years, bool borrowed) => (borrowed ? borrow_share : 1f) * Math.Max(fade_floor, 1f - Math.Max(0, years) / (float)Math.Max(1, fade_years) * (1f - fade_floor));

    public const string FileName = "JusticeRules.json";
    private static JusticeRules _config;

    public static JusticeRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<JusticeRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][司法] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new JusticeRules();
        }
    }
}
