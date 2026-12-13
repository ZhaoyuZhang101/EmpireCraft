using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 律法各处共用的图：罪名按门类、刑罚各一个外壳图标；刑罚的轻重按五格画
public static class LawArt
{
    public static string CrimeIcon(LawType crime, IEnumerable<EffectiveLawInfo> laws)
    {
        EffectiveLawInfo law = laws?.FirstOrDefault(item => item.Type == crime);
        return law != null ? CategoryIcon(law.Category) : "tablet";
    }

    public static string CategoryIcon(LawCategory category) => category switch
    {
        LawCategory.王权与国家安全 => "crown",
        LawCategory.官制与行政 => "hu",
        LawCategory.刑法 => "axe",
        LawCategory.财产与经济 => "money_bag",
        LawCategory.土地与农业 => "farmland",
        LawCategory.军事 => "swords",
        LawCategory.婚姻与家族 => "gentry",
        LawCategory.宗教与礼制 => "ding",
        LawCategory.商贸与契约 => "market",
        LawCategory.城市与公共秩序 => "city",
        _ => "tablet"
    };

    public static Color32 CategoryColor(LawCategory category) => category switch
    {
        LawCategory.王权与国家安全 => ShellColors.Hex(0x9C2C1D),
        LawCategory.官制与行政 => ShellColors.Hex(0x6B7280),
        LawCategory.刑法 => ShellColors.Hex(0x7A4030),
        LawCategory.财产与经济 => ShellColors.Hex(0xB08A3E),
        LawCategory.土地与农业 => ShellColors.Hex(0x5F8F50),
        LawCategory.军事 => ShellColors.Hex(0x3F5F9A),
        LawCategory.婚姻与家族 => ShellColors.Hex(0xA06A8C),
        LawCategory.宗教与礼制 => ShellColors.Hex(0x6C4E86),
        LawCategory.商贸与契约 => ShellColors.Hex(0x4B8289),
        _ => ShellColors.Hex(0x8A7A5A)
    };

    public static string PunishmentIcon(PunishmentLevel punishment) => punishment switch
    {
        PunishmentLevel.罚金 => "cash_coins",
        PunishmentLevel.笞刑 => "staff",
        PunishmentLevel.杖刑 => "staff",
        PunishmentLevel.监禁 => "lock",
        PunishmentLevel.流放 => "peaks",
        PunishmentLevel.没收财产 => "houses",
        PunishmentLevel.剥夺爵位 => "broken_chain",
        PunishmentLevel.剥夺官职 => "hu",
        PunishmentLevel.死刑 => "axe",
        PunishmentLevel.夷三族 => "axe",
        _ => "whiteflag"
    };

    // 一案最重的那条刑罚
    public static PunishmentLevel Heaviest(IEnumerable<PunishmentLevel> punishments) =>
        punishments == null ? PunishmentLevel.无罪 : punishments.DefaultIfEmpty(PunishmentLevel.无罪).OrderByDescending(Weight).First();

    // 轻重 0~5 格
    public static int Weight(PunishmentLevel punishment) => punishment switch
    {
        PunishmentLevel.无罪 => 0,
        PunishmentLevel.罚金 => 1,
        PunishmentLevel.笞刑 => 1,
        PunishmentLevel.杖刑 => 2,
        PunishmentLevel.剥夺官职 => 2,
        PunishmentLevel.剥夺爵位 => 3,
        PunishmentLevel.没收财产 => 3,
        PunishmentLevel.监禁 => 3,
        PunishmentLevel.流放 => 4,
        _ => 5
    };

    public static void Pips(Pane pane, float x, float y, int weight)
    {
        Color32 color = weight >= 5 ? ShellColors.Against : ShellColors.RingOn;
        for (int i = 0; i < 5; i++) pane.Fill(x + i * 15f, y, 12f, 13f, i < weight ? color : ShellColors.Blank);
    }
}
