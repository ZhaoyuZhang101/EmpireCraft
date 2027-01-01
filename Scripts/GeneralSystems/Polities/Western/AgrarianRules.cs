using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 罗马的大地产、公地改革、老兵授田与奴隶起义的规则(根目录 AgrarianRules.json)。只认数，不碰世界对象；用在哪里见 AgrarianSystem
public sealed class AgrarianRules
{
    public bool enabled = true;
    // 大地产占几分：起初几分；打一年仗涨几分、奴隶占人口每一成涨几分的一成、太平一年退几分；满了少出几成兵，改募无地者以后只剩几成影响
    public float start_estate = 20f, war_gain = 2f, slave_gain = 8f, peace_fade = 0.8f, levy_loss = 0.25f, enlist_keep = 0.3f;
    // 平民怨气：大地产过了 anger_from 才涨，一年至多几分；不到就消几分；满了安定度减几分
    public float anger_most = 7f, anger_from = 30f, anger_fade = 3f, calm_loss = 7f;
    // 公地改革：大地产几分起有人提、一年几成(怨气越高越多)、两回隔几年；通过几成、君主当政加几成、明君再加几成；成了大地产、怨气各减几分
    public float reform_at = 45f, reform = 0.08f, pass = 0.3f, pass_throne = 0.25f, pass_wise = 0.2f, reform_cut = 30f, reform_calm = 40f;
    public int reform_rest = 8, tribune_renown = 60;
    // 没成：怨气到几分、几成把提案的人打死；打死、搁置各添几分怨气
    public float kill = 0.5f, kill_at = 50f, kill_anger = 15f, shelve_anger = 6f;
    // 打着仗、大地产到几分，一年几成改募无地者当兵
    public float enlist_at = 55f, enlist = 0.15f;
    // 老兵：仗打满几年的收场后要授田；朝廷一年几成肯给、花几成岁入、国库要有几倍；拖过几年由最有兵的将军来给
    public int war_years = 2, grant_wait = 3, patron_renown = 40, patron_years = 12;
    public float grant = 0.45f, grant_cost = 0.08f, grant_reserve = 3f, grant_calm = 10f, patron_bond = 20f, patron_coup = 1.6f;
    // 奴隶：占到城里几成才闹得起来、一年几成、两回隔几年、声势；平定后大地产减几分；都城的奴隶过几成就转卖去各地庄园，一年卖掉多出来的几成
    public float slaves_at = 0.15f, slave_rise = 0.05f, slave_fervor = 0.35f, slave_cut = 8f, market_at = 0.15f, market = 0.3f;
    public int slave_rest = 15;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(100f, value));
    private static float Unit(float value) => Math.Max(0f, Math.Min(1f, value));

    public float Estate(float now, bool war, float slaves) => Clamp(now + (war ? war_gain : -peace_fade) + Unit(slaves) * slave_gain);
    public float Anger(float now, float estate) => Clamp(now + (estate <= anger_from ? -anger_fade : (estate - anger_from) / (100f - anger_from) * anger_most));
    public float Levy(float estate, bool enlisted) => 1f - levy_loss * Clamp(estate) / 100f * (enlisted ? enlist_keep : 1f);
    public float Calm(float anger) => -calm_loss * Clamp(anger) / 100f;
    public float Propose(float estate, float anger, int rested) => estate < reform_at || rested < reform_rest ? 0f : reform * (1f + Clamp(anger) / 100f);
    public float Pass(float estate, float anger, bool throne, bool wise) =>
        Math.Max(0.05f, Math.Min(0.9f, pass + Clamp(anger) / 250f - Clamp(estate) / 400f + (throne ? pass_throne : 0f) + (wise ? pass_wise : 0f)));
    public float Kill(float anger, bool throne) => anger < kill_at ? 0f : kill * (throne ? 0.4f : 1f);
    public float Enlist(float estate, bool war) => war && estate >= enlist_at ? enlist : 0f;
    public float SlaveRise(float share, int rested) => share < slaves_at || rested < slave_rest ? 0f : Unit(slave_rise * share / slaves_at);
    public int Cost(double income) => (int)Math.Max(30d, Math.Min(int.MaxValue, Math.Round(Math.Max(0d, income) * grant_cost)));

    public const string FileName = "AgrarianRules.json";
    private static AgrarianRules _config;

    public static AgrarianRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<AgrarianRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][公地] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new AgrarianRules();
        }
    }
}
