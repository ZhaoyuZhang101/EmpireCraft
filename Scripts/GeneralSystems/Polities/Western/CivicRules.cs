using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 罗马的公民权、凯旋式与竞技的规则(根目录 CivicRules.json)。只认数，不碰世界对象；用在哪里见 CivicSystem
public sealed class CivicRules
{
    public const int Ally = 0, Latin = 1, Citizen = 2;

    public bool enabled = true;
    // 外族城归附以后：同盟满几年可得拉丁权、拉丁权满几年可得公民权、一年几成给；超过期限再等 impatience_years 年怨气才满
    public int ally_years = 12, latin_years = 25, impatience_years = 20;
    public float grant = 0.04f;
    // 三等城各出几成兵；城里安定度：拉丁权、公民权各加几分，等不到公民权的按怨气至多减几分
    public float levy_ally = 0.85f, levy_latin = 0.95f, levy_citizen = 1.1f, calm_latin = 1.5f, calm_citizen = 4f, calm_loss = 6f;
    // 怨气：一年至多涨几分、消几分；到几分、几成起兵；至少几城；到几分朝廷几成主动让步；打完落到几分
    public float anger_most = 9f, anger_fade = 3f, rise_at = 60f, rise = 0.2f, yield_at = 50f, yield = 0.1f, after_war = 15f;
    public int least_cities = 2;
    // 凯旋式：战功至少几分；得名望；花几成岁入；都城欢悦加几分；余威几年、其间兵变机会乘几；所部与他的情分加几分
    public float triumph_merit = 25f, triumph_cost = 0.05f, triumph_joy = 35f, triumph_coup = 1.5f, triumph_bond = 15f;
    public int triumph_renown = 80, triumph_years = 10;
    // 竞技：花几成岁入、国库要有几倍；平时一年几成办、民心不稳时几成办；欢悦加几分、一年消几分；满了都城安定加几分(别处减半)
    // 有几座城的国家才办得起像样的竞技
    public int games_cities = 3;
    public float games_cost = 0.05f, games_reserve = 3f, games = 0.12f, games_need = 0.35f, games_joy = 25f, joy_fade = 12f, joy_calm = 6f;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(100f, value));

    public int Wait(int rank) => rank == Ally ? ally_years : latin_years;
    public float Grant(int rank, int years, bool wise) => rank >= Citizen || years < Wait(rank) ? 0f : grant * (wise ? 2f : 1f);
    // 一座城等得有多不耐烦(0～1)
    public float Impatience(int rank, int years) => rank >= Citizen ? 0f : Math.Max(0f, Math.Min(1f, (years - Wait(rank)) / (float)Math.Max(1, impatience_years)));
    // waiting：等不及的城合起来占全国几成(0～1)
    public float Anger(float now, float waiting) => Clamp(now + Math.Min(1f, waiting * 3f) * anger_most - (waiting <= 0.02f ? anger_fade : 0f));
    public float Levy(int rank) => rank == Ally ? levy_ally : rank == Latin ? levy_latin : levy_citizen;
    public float Calm(int rank, float anger) => rank == Citizen ? calm_citizen : (rank == Latin ? calm_latin : 0f) - calm_loss * Clamp(anger) / 100f;
    public float Joy(float joy, bool capital) => Clamp(joy) / 100f * joy_calm * (capital ? 1f : 0.5f);
    public int Cost(double income, float share) => (int)Math.Max(30d, Math.Min(int.MaxValue, Math.Round(Math.Max(0d, income) * share)));

    public const string FileName = "CivicRules.json";
    private static CivicRules _config;

    public static CivicRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<CivicRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][公民] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new CivicRules();
        }
    }
}
