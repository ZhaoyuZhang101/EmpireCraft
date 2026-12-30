using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 诸镇仍是一朝之臣(用户 2026-12-18 "现在的诸侯似乎没有帝国加成""被判断成独立国家了?")：
//   · 军府有自主外交又世袭，随征、求援那几处都按自主之国算(见 EmpirePeacePatch.Obeys)，外敌一镇一镇地打，没有一家来救。
//     这里补上：外敌打任何一镇、打朝廷，相邻的镇唇亡齿寒来援；不相邻的要有人挟制天子，凭他的权威下诏调兵。
//     诸镇自己火并、奉诏讨伐不算；
//   · 打下的城归打下它的镇，不再交给朝廷(见 KeepsConquest)；
//   · 同天下的人称帝，先要掂量各家节度使合起来的兵力(见 Deters)；
//   · 王国法理须请封(用户同日 "他们没法拿法理, 末年初期法理依旧需要请示")：没受封的军府不得自取(见 TitleNeedsGrant)
public static partial class HegemonCourt
{
    // 一场仗一家只问一回，读档后重问
    private static readonly HashSet<(long war, long lord)> Asked = new();
    private static bool _granting;

    private static void Guard(Empire empire, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        var wars = new HashSet<War>();
        // 自立朝堂的国公照旧是一朝之臣：他受外敌攻打也来救，他与别镇火并不算外敌
        foreach (Kingdom member in Realm(empire))
            if (Alive(member))
                foreach (War war in member.getWars())
                    if (war?.data != null && !war.hasEnded() && EmpirePeacePatch.IsForeignAttack(war, member.GetEmpire()) &&
                        CourtOf(war.main_defender) == empire && CourtOf(war.main_attacker) != empire) wars.Add(war);
        if (wars.Count == 0) return;
        Kingdom holder = HolderOf(empire);
        float authority = holder == null ? 0f : empire.data.hegemon_authority;
        foreach (War war in wars)
        {
            Kingdom victim = war.main_defender, foe = war.main_attacker;
            int helping = blocs.Count(entry => entry.bloc.Any(war.isDefender));
            var came = new List<string>();
            foreach (var entry in blocs)
            {
                if (helping >= Rules.guard_max + 1) break;
                if (entry.bloc.Contains(victim))
                {
                    // 一人领的几镇本来就是一方
                    foreach (Kingdom member in entry.bloc) ZhouEraSystem.JoinSide(war, member, false);
                    continue;
                }
                if (entry.bloc.Any(war.hasKingdom) || !Asked.Add((war.data.id, entry.seat.id)) || !entry.seat.hasCapital() ||
                    // 正与被攻的那镇打、自己也正挨外敌打的不来
                    entry.bloc.Any(member => member.isInWarWith(victim) ||
                                             wars.Any(other => other != war && other.main_defender == member))) continue;
                bool near = Borders(entry.bloc, victim) || Borders(entry.bloc, foe), lead = entry.seat == holder;
                if (!near && !WarReach.Reachable(entry.seat, foe)) continue;
                // 当权的不看交情：救得下诸镇，诏令才有人听
                float chance = Rules.GuardChance(near || lead, holder != null, authority,
                    lead || Friendly(entry.seat, holder != null && !near ? holder : victim));
                // 兄弟阋墙，外御其侮：正与别镇火并的也可能来，只是难些
                if (Busy(entry.bloc)) chance *= Rules.guard_busy;
                if (UnityEngine.Random.value >= chance) continue;
                foreach (Kingdom member in entry.bloc) ZhouEraSystem.JoinSide(war, member, false);
                if (!war.isDefender(entry.seat)) continue;
                helping++;
                came.Add(entry.seat.GetKingdomName());
            }
            if (came.Count > 0)
                Say(empire, victim.RulerPerson(), victim, "hegemon_guard_history", true, (FrontSystem.Realm(foe) ?? foe).GetKingdomName(),
                    victim.GetKingdomName(), Join(came));
        }
    }

    // 诸镇打下的城归自己：帝国别处打下的要交中央(见 WartimeCustodySystem、CityPatch.joinAnotherKingdom)
    public static bool KeepsConquest(Kingdom kingdom) => IsLord(kingdom);

    // 时局里想称帝的要掂量别的节度使(用户同日 "他不考虑其他节度使的兵力?""忌惮是其他节度使的实力而不是天子")：
    // 同一天下各朝廷底下的军府，连同篡位后散出去的旧镇，合起来压不住就不敢
    public static bool DetersThrone(Kingdom kingdom)
    {
        if (!Alive(kingdom) || ModClass.EMPIRE_MANAGER == null || World.world?.kingdoms == null) return false;
        double others = OtherLords(kingdom);
        return others > 0d && Rules.Deters(kingdom.GetNationalPower(), others);
    }

    private static double OtherLords(Kingdom kingdom)
    {
        double power = 0d;
        bool era = false;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            if (!Active(empire) || empire == CourtOf(kingdom) || !SameWorld(empire, kingdom)) continue;
            era = true;
            foreach (Kingdom lord in Realm(empire))
                if (lord != kingdom && IsLord(lord)) power += PowerOf(lord);
        }
        if (!era && !kingdom.GetOrCreate().hegemon_exile) return 0d;
        foreach (Kingdom lord in World.world.kingdoms)
            if (lord != kingdom && Alive(lord) && !lord.wild && !lord.IsInEmpire() && lord.cities?.Count > 0 &&
                lord.GetOrCreate().hegemon_exile && UnificationSystem.SameRealm(lord, kingdom)) power += lord.GetNationalPower();
        return power;
    }

    // 朝廷可能没有城，同不同天下拿天子住的那一镇来比
    private static bool SameWorld(Empire empire, Kingdom kingdom)
    {
        Kingdom home = SeatOf(empire)?.kingdom ?? empire.CoreKingdom;
        return Alive(home) && Alive(kingdom) && UnificationSystem.SameRealm(home, kingdom);
    }

    // 还得向朝廷请封，不能自取王国法理：军府，受过封的要再添一块也一样(见 Fiefs)；篡位后散出去的旧镇在时局头些年里也一样
    public static bool TitleNeedsGrant(Kingdom kingdom)
    {
        if (_granting || !Rules.enabled || !Alive(kingdom) || ModClass.EMPIRE_MANAGER == null) return false;
        var data = kingdom.GetOrCreate();
        if (kingdom.IsInEmpire()) return IsLord(kingdom);
        if (!data.hegemon_exile || data.hegemon_rank >= HegemonRules.StageDuke) return false;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (Active(empire) && YearsSince(empire.data.warlord_era_at) < Rules.grant_years && SameWorld(empire, kingdom)) return true;
        return false;
    }
}
