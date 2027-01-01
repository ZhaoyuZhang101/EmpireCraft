using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 希腊城邦的盟会、赛会、内争、殖民城的规则(根目录 PolisRules.json)。只认数，不碰世界对象；用在哪里见 PolisSystem
public sealed class PolisRules
{
    // 谁当家：寡头、平民、僭主
    public const int Few = 0, People = 1, Tyrant = 2;

    public bool enabled = true;
    // 贡金：起头、最低、最高各抽盟邦国库几成，一回加减几成，盟主一年几成加；过 resent_from 才积怨，超出部分乘 resent，不过的一年消几分；到几分、几成退盟
    public float tribute = 0.04f, tribute_low = 0.02f, tribute_high = 0.12f, tribute_step = 0.02f, raise = 0.12f, resent_from = 0.05f, resent = 120f, resent_fade = 4f, leave_at = 60f, leave = 0.3f;
    // 结盟：强邻的城多过自己几倍算受威胁、一年几成去投；一盟至多几邦
    public float league = 0.12f, threat = 2f;
    public int league_most = 6;
    // 赛会：几年一届、停战几个月、至少几邦；夺冠者名望；冠军之城几年里安定加几分
    public int games_years = 4, games_truce_months = 6, games_least = 3, games_renown = 60, glory_years = 4;
    public float glory_calm = 4f;
    // 内争：每年平白涨几分、城里不安另涨、打仗另涨、僭主过了头几年另涨；到几分、几成翻盘；翻盘时几成出僭主；内争满时安定减几分；僭主头几年安定加几分；平民、僭主当家各出几成兵
    public float strife_base = 1.5f, strife_unrest = 4f, strife_war = 2f, strife_tyrant = 3f, strife_at = 60f, strife = 0.2f, tyrant = 0.4f, strife_loss = 6f, tyrant_calm = 5f, levy_people = 1.1f, levy_tyrant = 1.15f;
    public int tyrant_grace = 12;
    // 殖民：人口到几口、一年几成、带走几口、花多少、至少隔几个地块、几年一回；母子城的情分管几年、好感几分
    public float colony = 0.06f;
    public int colony_people = 1200, colony_settlers = 200, colony_distance = 10, colony_rest = 15, colony_cost = 100, kin_years = 100, kin_opinion = 30;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(100f, value));

    public float Resent(float now, float rate) => Clamp(rate > resent_from ? now + (rate - resent_from) * resent : now - resent_fade);
    public float Rate(float rate, bool up) => Math.Max(tribute_low, Math.Min(tribute_high, rate + (up ? tribute_step : -tribute_step)));

    // unrest：城里安定差几成(0～1)；reign：现在这伙人当家几年了
    public float Strife(float now, float unrest, bool war, int form, int reign) => Clamp(now + (form == Tyrant && reign < tyrant_grace ? 0f
        : strife_base + Math.Max(0f, Math.Min(1f, unrest)) * strife_unrest + (war ? strife_war : 0f) + (form == Tyrant ? strife_tyrant : 0f)));

    // 翻盘之后谁当家：赶走僭主以后平民或寡头各半；平时翻盘有几成出僭主，不然两边倒一倒
    public int Turn(int form, float roll) => form == Tyrant ? roll < 0.5f ? People : Few : roll < tyrant ? Tyrant : form == Few ? People : Few;

    public float Levy(int form) => form == People ? levy_people : form == Tyrant ? levy_tyrant : 1f;
    public float Calm(int form, int reign, float strife, bool glory) => (form == Tyrant && reign < tyrant_grace ? tyrant_calm : 0f) + (glory ? glory_calm : 0f) - strife_loss * Clamp(strife) / 100f;

    public const string FileName = "PolisRules.json";
    private static PolisRules _config;

    public static PolisRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<PolisRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][城邦] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new PolisRules();
        }
    }
}
