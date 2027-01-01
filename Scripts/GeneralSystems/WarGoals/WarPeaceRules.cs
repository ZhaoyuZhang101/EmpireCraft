using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 最短战期(玩家 2026-11-08"想要和平和不成"；华章 11-09"天下统一战争一开打就收岁币强制和平，然后代码限制接着开打，
// 又接着白和了"、"春秋的战争谈判系统限定开战几年后才能谈判和平，这个我觉得挺好"；用户 11-09 选"最短 3 年·保护 5 年")：
// 开战不满 MinWarYears 年不得以"议和"收场。
//   · 只拦议和(WarWinner.Peace)这一种结局。分出胜负、一方亡国、同盟并战(Merged)照旧立刻结束——
//     这条闸不会把任何一场该结束的仗卡死，最多拖到三年；
//   · 玩家强制停战(外交面板 DiplomacyActions、各神力，都在 MembershipCooldown.ByGod 作用域里)不受此限：
//     硬限制只约束 AI；
//   · 劫掠之战本就是抢够就退，剧本按史实定下的仗也照旧；
//   · 一方已经没有城了，再拖没有意义，放行；
//   · 开盘模式有人领着的国打的仗，别的系统一律不替它议和(见 TerminalHost.OpenHoldsPeace)；
//   · 受抚、改设行政区、同奉一个朝廷(见 Reconcile)：已是一家，不必等满三年。
// 闸设在 WarPatch.end_war(模组本来就在那儿拦过"索取法理未达成""去帝号未达门槛")，一处覆盖所有议和路径。
public static class WarPeaceRules
{
    public const int MinWarYears = 3;

    public static bool MayNegotiate(War war)
    {
        if (war?.data == null || war.hasEnded()) return true;
        // 玩家强制的一律放行
        if (MembershipCooldown.GodActing) return true;
        // 打不下去了请降的，不必等满三年(见 SurrenderSystem)
        if (SurrenderSystem.Yielding || ReferenceEquals(war, _submitting)) return true;
        // 开盘模式有人领着的国：停不停由人在结算上谈(那条路走 ByGod)
        if (EmpireCraft.Scripts.Terminal.TerminalHost.OpenHoldsPeace(war)) return false;
        if (war.GetOrCreate().scripted_war) return true;
        if (war.GetEmpireWarType() == EmpireWarType.劫掠) return true;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return true;
        // 一方已经没城了：不是议和该管的事，放给胜负结算
        if (WarSituation.SideCities(attacker) <= 0 || WarSituation.SideCities(defender) <= 0) return true;
        return WarSituation.WarYears(war) >= MinWarYears;
    }

    // 正因归顺停战的那一场(只放行这一场，结算里牵出的别的仗照旧)
    private static War _submitting;

    private static bool Live(War war) => war?.data != null && !war.hasEnded();

    // subject 归了 realm(及其帝国)一家：停掉它与这一家敌对的仗，返回是不是都停了。
    // 两边主将都在场的整场判和；有一方只是助战的，助战的退出，别家接着打。它与第三国的仗、与这一家并肩打的仗都不动
    public static bool Reconcile(Kingdom subject, Kingdom realm, Empire empire)
    {
        if (subject?.data == null) return false;
        bool Family(Kingdom kingdom) => kingdom?.data != null && kingdom != subject &&
            (kingdom == realm || empire != null && kingdom.GetEmpire() == empire || realm != null && FrontSystem.Realm(kingdom) == realm);
        List<Kingdom> Foes(War war)
        {
            bool attacking = war.isAttacker(subject);
            return (attacking ? war._list_defenders : war._list_attackers)
                .Where(foe => Family(foe) && (attacking ? war.isDefender(foe) : war.isAttacker(foe))).ToList();
        }
        foreach (War war in subject.getWars().ToList())
        {
            if (!Live(war)) continue;
            List<Kingdom> foes = Foes(war);
            if (foes.Count == 0) continue;
            bool leads = war.main_attacker == subject || war.main_defender == subject;
            if (!leads) war.leaveWar(subject);
            else if (Family(war.main_attacker == subject ? war.main_defender : war.main_attacker))
            {
                War before = _submitting;
                _submitting = war;
                try { World.world.wars.endWar(war, WarWinner.Peace); }
                finally { _submitting = before; }
            }
            // 前一国退出时，听命的成员已跟着退了(见 EmpirePeacePatch)
            else foreach (Kingdom foe in foes)
                if (Live(war) && (war.isAttacker(foe) || war.isDefender(foe))) war.leaveWar(foe);
        }
        return !subject.getWars().Any(war => Live(war) && Foes(war).Count > 0);
    }
}
