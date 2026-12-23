using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.UI.Components;

// 兵牌大图 ui/icons/corps/seal_sheet.png 的切图表。由 Tools/IconForge/corps_seal_forge.py --write 生成，不要手改
internal static class CorpsSealSheet
{
    public const string Picture = "ui/icons/corps/seal_sheet";
    public const int Width = 1344, Height = 1895;

    // 名字 → 左、上(从图的上沿往下数)、边长、帧数
    public static readonly Dictionary<string, (int x, int y, int side, int frames)> Places = new(StringComparer.Ordinal)
    {
        ["crest_huaxia"] = (0, 0, 101, 12),
        ["crest_west"] = (0, 101, 101, 12),
        ["crest_other"] = (0, 202, 101, 12),
        ["crest_crusade"] = (0, 303, 101, 12),
        ["crest_order"] = (0, 404, 101, 12),
        ["crest_papal"] = (0, 505, 101, 12),
        ["crest_islam"] = (0, 606, 101, 12),
        ["camp_cloth"] = (0, 707, 56, 24),
        ["camp"] = (0, 763, 56, 24),
        ["recruits_cloth"] = (0, 819, 56, 24),
        ["recruits"] = (0, 875, 56, 24),
        ["fire"] = (0, 931, 56, 24),
        ["gather_cloth"] = (0, 987, 56, 24),
        ["gather"] = (0, 1043, 56, 24),
        ["siege"] = (0, 1099, 56, 24),
        ["hull"] = (0, 1155, 56, 24),
        ["gun_0"] = (0, 1211, 56, 24),
        ["gun_1"] = (0, 1267, 56, 24),
        ["gun_2"] = (0, 1323, 56, 24),
        ["gun_3"] = (0, 1379, 56, 24),
        ["clash"] = (0, 1435, 56, 12),
        ["dust"] = (672, 1435, 56, 12),
        ["retreat_cloth"] = (0, 1491, 56, 12),
        ["retreat"] = (672, 1491, 56, 12),
        ["waves"] = (0, 1547, 56, 12),
        ["summon"] = (672, 1547, 56, 12),
        ["duel"] = (0, 1603, 56, 12),
        ["swell"] = (672, 1603, 56, 12),
        ["march_cloth"] = (0, 1659, 56, 8),
        ["march"] = (448, 1659, 56, 8),
        ["lance_red"] = (896, 1659, 56, 8),
        ["lance_azure"] = (0, 1715, 56, 8),
        ["host_cloth"] = (448, 1715, 56, 8),
        ["host"] = (896, 1715, 56, 8),
        ["rest"] = (0, 1771, 56, 1),
        ["wall"] = (56, 1771, 56, 1),
        ["glint"] = (0, 1827, 28, 24),
        ["field"] = (672, 1827, 28, 1),
        ["ring_bronze"] = (700, 1827, 28, 1),
        ["ring_lacquer"] = (728, 1827, 28, 1),
        ["ring_azure"] = (756, 1827, 28, 1),
        ["ring_ash"] = (784, 1827, 28, 1),
        ["ring_sea"] = (812, 1827, 28, 1),
        ["ring_gold"] = (840, 1827, 28, 1),
        ["arm_infantry"] = (868, 1827, 28, 1),
        ["arm_cavalry"] = (896, 1827, 28, 1),
        ["arm_archer"] = (924, 1827, 28, 1),
        ["arm_chariot"] = (952, 1827, 28, 1),
        ["arm_artillery"] = (980, 1827, 28, 1),
        ["arm_heavyartillery"] = (1008, 1827, 28, 1),
        ["arm_rifle"] = (1036, 1827, 28, 1),
        ["arm_tank"] = (1064, 1827, 28, 1),
        ["arm_mechanized"] = (1092, 1827, 28, 1),
        ["arm_helicopter"] = (1120, 1827, 28, 1),
        ["arm_fighter"] = (1148, 1827, 28, 1),
        ["arm_bomber"] = (1176, 1827, 28, 1),
        ["arm_militia"] = (1204, 1827, 28, 1),
        ["arm_musket"] = (1232, 1827, 28, 1),
        ["ship_0"] = (1260, 1827, 28, 1),
        ["ship_1"] = (1288, 1827, 28, 1),
        ["ship_2"] = (1316, 1827, 28, 1),
        ["ship_3"] = (0, 1855, 28, 1),
        ["side_sword"] = (28, 1855, 28, 1),
        ["side_shield"] = (56, 1855, 28, 1),
        ["flare"] = (0, 1883, 12, 4),
        ["plate_bronze"] = (48, 1883, 12, 1),
        ["plate_lacquer"] = (60, 1883, 12, 1),
        ["plate_azure"] = (72, 1883, 12, 1),
        ["plate_ash"] = (84, 1883, 12, 1),
        ["plate_sea"] = (96, 1883, 12, 1),
        ["plate_gold"] = (108, 1883, 12, 1),
        ["chevron"] = (120, 1883, 12, 1),
        ["white"] = (132, 1883, 12, 1)
    };
}
