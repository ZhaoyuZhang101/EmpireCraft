using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.UI.Components;

// 兵牌大图 ui/icons/corps/seal_sheet.png 的切图表。由 Tools/IconForge/corps_seal_forge.py --write 生成，不要手改
internal static class CorpsSealSheet
{
    public const string Picture = "ui/icons/corps/seal_sheet";
    public const int Width = 1344, Height = 964;

    // 名字 → 左、上(从图的上沿往下数)、边长、帧数
    public static readonly Dictionary<string, (int x, int y, int side, int frames)> Places = new(StringComparer.Ordinal)
    {
        ["camp_cloth"] = (0, 0, 56, 24),
        ["camp"] = (0, 56, 56, 24),
        ["recruits_cloth"] = (0, 112, 56, 24),
        ["recruits"] = (0, 168, 56, 24),
        ["fire"] = (0, 224, 56, 24),
        ["siege"] = (0, 280, 56, 24),
        ["hull"] = (0, 336, 56, 24),
        ["gun_0"] = (0, 392, 56, 24),
        ["gun_1"] = (0, 448, 56, 24),
        ["gun_2"] = (0, 504, 56, 24),
        ["gun_3"] = (0, 560, 56, 24),
        ["clash"] = (0, 616, 56, 12),
        ["dust"] = (672, 616, 56, 12),
        ["retreat_cloth"] = (0, 672, 56, 12),
        ["retreat"] = (672, 672, 56, 12),
        ["waves"] = (0, 728, 56, 12),
        ["duel"] = (672, 728, 56, 12),
        ["swell"] = (0, 784, 56, 12),
        ["march_cloth"] = (672, 784, 56, 8),
        ["rest"] = (1120, 784, 56, 1),
        ["wall"] = (1176, 784, 56, 1),
        ["march"] = (0, 840, 56, 8),
        ["lance_red"] = (448, 840, 56, 8),
        ["lance_azure"] = (896, 840, 56, 8),
        ["glint"] = (0, 896, 28, 24),
        ["field"] = (672, 896, 28, 1),
        ["ring_bronze"] = (700, 896, 28, 1),
        ["ring_lacquer"] = (728, 896, 28, 1),
        ["ring_azure"] = (756, 896, 28, 1),
        ["ring_ash"] = (784, 896, 28, 1),
        ["ring_sea"] = (812, 896, 28, 1),
        ["ring_gold"] = (840, 896, 28, 1),
        ["arm_infantry"] = (868, 896, 28, 1),
        ["arm_cavalry"] = (896, 896, 28, 1),
        ["arm_archer"] = (924, 896, 28, 1),
        ["arm_chariot"] = (952, 896, 28, 1),
        ["arm_artillery"] = (980, 896, 28, 1),
        ["arm_heavyartillery"] = (1008, 896, 28, 1),
        ["arm_rifle"] = (1036, 896, 28, 1),
        ["arm_tank"] = (1064, 896, 28, 1),
        ["arm_mechanized"] = (1092, 896, 28, 1),
        ["arm_helicopter"] = (1120, 896, 28, 1),
        ["arm_fighter"] = (1148, 896, 28, 1),
        ["arm_bomber"] = (1176, 896, 28, 1),
        ["arm_militia"] = (1204, 896, 28, 1),
        ["arm_musket"] = (1232, 896, 28, 1),
        ["ship_0"] = (1260, 896, 28, 1),
        ["ship_1"] = (1288, 896, 28, 1),
        ["ship_2"] = (1316, 896, 28, 1),
        ["ship_3"] = (0, 924, 28, 1),
        ["side_sword"] = (28, 924, 28, 1),
        ["side_shield"] = (56, 924, 28, 1),
        ["flare"] = (0, 952, 12, 4),
        ["plate_bronze"] = (48, 952, 12, 1),
        ["plate_lacquer"] = (60, 952, 12, 1),
        ["plate_azure"] = (72, 952, 12, 1),
        ["plate_ash"] = (84, 952, 12, 1),
        ["plate_sea"] = (96, 952, 12, 1),
        ["plate_gold"] = (108, 952, 12, 1),
        ["chevron"] = (120, 952, 12, 1),
        ["white"] = (132, 952, 12, 1)
    };
}
