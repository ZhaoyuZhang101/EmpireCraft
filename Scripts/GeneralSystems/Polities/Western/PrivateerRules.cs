using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 私掠与海上争霸的规则(根目录 PrivateerRules.json)。只认数，不碰世界对象；用在哪里见 PrivateerSystem
public sealed class PrivateerRules
{
    public bool enabled = true;
    // 打着仗一季几成发私掠状、水师不如对方时乘几；每座港口出几条船、至多几条；每条船本地商人凑多少钱
    public float licence = 0.35f, licence_weak = 2f, ships_per_port = 3f, most_ships = 24f;
    public int outfit = 12;
    // 几个月出海一回；没人护航时几成得手、对方每条战船减几分胜算(折成一百分)、失手折几成船；抢走港城民间几成现钱、几成归国库
    public int raid_months = 3, raided_months = 12;
    public float odds = 0.6f, guard = 0.35f, loss = 0.25f, loot = 0.03f, crown_share = 0.4f, raided_trade = 0.6f;
    // 议和后几成不肯收手当海盗；海盗一季自己散几成、本国每条战船再剿几成；被抢的国好感减几、记几年
    // 离本国港口多远以内才去抢(占世界宽的几成)；抢不到这么多就不值得出手
    public float raid_range = 0.15f;
    // 船不到这么多就散伙，当不成海盗
    public int least_loot = 20, pirate_least = 6;
    public float stay = 0.35f, pirate_fade = 0.15f, pirate_hunt = 0.08f;
    public int opinion = 25, opinion_years = 10;
    // 争商路：两国的港口都往同一国跑，一年涨几分、不争了退几分；到几分、水师强过对方几倍，一年几成开战；两回隔几年；好感减几；各要有几条战船
    public float rival_gain = 12f, rival_fade = 6f, rival_at = 60f, rival_war = 0.25f, rival_edge = 1.2f;
    // 弱的一方战船不到强的几成，算不上对手
    public float rival_peer = 0.4f;
    public int rival_rest = 20, rival_opinion = 20, rival_warships = 3;

    private static float Unit(float value) => Math.Max(0f, Math.Min(1f, value));

    public float Licence(float mine, float theirs) => Unit(licence * (mine < theirs ? licence_weak : 1f));
    public float Ships(int ports) => Math.Min(most_ships, ports * ships_per_port);
    // 得手几成：船多好下手，对方战船多难下手
    public float Odds(float ships, int warships) => ships < 1f ? 0f : Unit(odds * ships / (ships + warships * guard * 4f));
    public float Lost(float ships) => Math.Max(0f, ships - Math.Max(1f, ships * loss));
    public long Loot(long cash, float ships) => (long)(Math.Max(0L, cash) * (double)loot * Math.Min(2f, 0.5f + ships / 12f));
    public float Fade(float ships, int warships) => Math.Max(0f, ships * (1f - Unit(pirate_fade + warships * pirate_hunt)) - 0.2f);
    public float Rivalry(float now, bool same) => Math.Max(0f, Math.Min(100f, now + (same ? rival_gain : -rival_fade)));
    public bool Peers(int mine, int theirs) => Math.Min(mine, theirs) >= Math.Max(mine, theirs) * rival_peer;
    public float RivalWar(float rivalry, float mine, float theirs, int rested) => rivalry < rival_at || mine < theirs * rival_edge || rested < rival_rest ? 0f : Unit(rival_war * rivalry / 100f);

    public const string FileName = "PrivateerRules.json";
    private static PrivateerRules _config;

    public static PrivateerRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<PrivateerRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][私掠] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new PrivateerRules();
        }
    }
}
