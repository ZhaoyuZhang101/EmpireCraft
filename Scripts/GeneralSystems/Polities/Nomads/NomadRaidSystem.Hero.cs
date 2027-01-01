using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 出雄主与失败内讧：
//   · 盟主威望(SteppeState.prestige)：率众劫掠得手(抢到过、或被买和)一回 +1；被打退减一，首领本人威望 −RepulsedRenown；
//     换了首领从零算。单国劫掠也记威望，只有联盟得手后才掷成雄主——机会见 SteppeSouthRules.HeroBase(头一胜 25%，每多一胜 +15%，至多 70%)；
//     劫的是衰弱的中原，机会再加 有隙 × 0.25，有隙到三成时单国得手也掷(打七折，见 SteppeSouthRules.HeroChance)；
//   · 成雄主(下个月办，不在战争收尾那一帧里改帝国)：盟主还不是帝国的，称汗建国(EmpireManager.NewEmpire + 称帝收尾，按武力霸权)，
//     首领即开国雄主(RulerTraitSystem.Founder)；已是汗国核心的，大汗得开国雄主之号。这一回出过兵的各部(独立的游牧政权，
//     原始部落、别家帝国里的不算)并入汗国为兀鲁思。之后照游牧难一统的规矩走：只有雄主在位能发动统一战争、可南下入主，
//     雄主一死第一回换汗必乱(成雄主时就记下，见 NomadCycleSystem.RememberHero；以前要发动统一战争才记，袭掠出的雄主死了照常换汗)；
//     部落阶段(原始政体)的盟主只攒威望，不称汗；
//   · 失败内讧：联盟被打退，各部每家 InfightChance 的机会反目——本汗国的兀鲁思离心而去(退出汗国)，独立的部与盟主兵戎相见
//     (一场争草场的小仗，见 SteppeOrderSystem.Rift；同一回至多一场)，同样下个月办。
public static partial class NomadRaidSystem
{
    private const int RepulsedRenown = 30;
    private const float InfightChance = 0.3f;

    static partial void AfterRaid(War war, RaidWarState state, Kingdom leader, List<Kingdom> members, bool success)
    {
        if (leader == null) return;
        SteppeState steppe = State(leader);
        long ruler = leader.RulerPerson().Id;
        if (steppe.prestige_ruler_id != ruler)
        {
            steppe.prestige = 0;
            steppe.prestige_ruler_id = ruler;
        }
        bool league = state.members.Count > 1;
        if (!success)
        {
            int before = steppe.prestige;
            steppe.prestige = SteppeRules.PrestigeAfterDefeat(before);
            if (leader.RulerPerson() is { Alive: true } chief) chief.AddRenown(-RepulsedRenown);
            if (league)
                steppe.rift_members = members.Where(member => member != leader && UnityEngine.Random.value < (state.diversion ? SteppeSouthRules.Config.diversion_infight : InfightChance))
                    .Select(member => member.id).ToList();
            LogService.LogInfo($"{LogTag} 盟主{state.leader_name} 劫掠被打退，威望{before}→{steppe.prestige}" +
                               (steppe.rift_members?.Count > 0 ? $"，{steppe.rift_members.Count}部将反目" : ""));
            if (state.diversion) Backfire(leader, state);
            return;
        }
        steppe.prestige++;
        // 劫的是衰弱的中原(见 NomadSouth.GapOf)：机会加成，单国得手也掷(用户 2026-12-22 选"中原衰弱时多出雄主")
        float gap = NomadSouth.GapOf(war?.main_defender);
        float chance = HeroEligible(leader)
            ? SteppeSouthRules.Config.HeroChance(SteppeSouthRules.Config.HeroBase(steppe.prestige), gap, league)
            : 0f;
        bool hero = chance > 0f && UnityEngine.Random.value < chance;
        if (hero)
        {
            steppe.hero_pending = true;
            steppe.hero_members = members.Where(member => member != leader).Select(member => member.id).ToList();
        }
        LogService.LogInfo($"{LogTag} 盟主{state.leader_name} 劫掠得手，威望{steppe.prestige}，" +
                           (league || chance > 0f ? $"雄主机会{chance:0.00}{(gap > 0f ? $"(中原有隙{gap:0.00})" : "")}{(hero ? "，成雄主" : "")}"
                               : "单国劫掠不掷雄主"));
    }

    // 以战养乱打输了：朝廷威信扫地，积弊、法统各受一击(离心、土崩瓦解都看这两样)
    private static void Backfire(Kingdom leader, RaidWarState state)
    {
        if (leader.GetEmpire() is not Empire empire || empire.CoreKingdom != leader) return;
        SteppeSouthRules rules = SteppeSouthRules.Config;
        DynasticCycleSystem.AddStrain(empire, rules.diversion_strain);
        empire.AddMandate(-rules.diversion_mandate);
        Chronicle(string.Format(LM.Get("nomad_raid_backfire_history"), state.leader_name, state.target_name), new[] { leader });
        LogService.LogInfo($"{LogTag} {state.leader_name} 以战养乱失利：积弊+{rules.diversion_strain:0}，法统-{rules.diversion_mandate}，" +
                           $"现积弊{DynasticCycleSystem.GetPressure(empire):0} 正统{empire.Legitimacy}");
    }

    // 能成雄主：游牧、已走出部落阶段、一方之主、君主制，首领成年在位，还不是雄主
    internal static bool HeroEligible(Kingdom leader)
    {
        if (!IsRealm(leader) || !IsNomad(leader) || TribalFissionService.IsTribal(leader)) return false;
        // 别国的从属不称汗建国(见 EmpireFormationService.IsSubject)；已是汗国的大汗照旧能得雄主之号
        if (!leader.IsEmpire() && EmpireFormationService.IsSubject(leader)) return false;
        // 禁止帝国：还不是汗国的不称汗建国(用户 2026-12-08 "世界法则不生效")
        if (!leader.IsEmpire() && EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled())
            return false;
        PersonView khan = leader.RulerPerson();
        if (!khan.Alive || !khan.Adult || RulerTraitSystem.FounderReigns(leader)) return false;
        if (!RegimeManager.IsMonarchy(leader.GetRegime()?.type)) return false;
        Empire empire = leader.GetEmpire();
        return empire == null || !RepublicSystem.IsRepublic(empire);
    }

    // 每月：待办的成雄主、内讧
    private static void Aftermath()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            SteppeState steppe = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetOrCreate().steppe;
            if (steppe == null) continue;
            try
            {
                if (steppe.hero_pending) PromoteHero(kingdom, steppe);
                if (steppe.rift_members?.Count > 0) Rift(kingdom, steppe);
            }
            catch (Exception exception)
            {
                steppe.hero_pending = false;
                steppe.rift_members = null;
                LogService.LogWarning($"{LogTag} {kingdom.GetKingdomName()} 劫掠善后失败: {exception.Message}");
            }
        }
    }

    public const string HeroCauseRising = "rising";
    // 中原一统，草原诸部共推(见 SteppeContest.Confederate)
    public const string HeroCauseUnity = "unity";

    // 别的缘由出的雄主(内迁起兵，见 NomadRising)：下个月称汗建国，followers 并入为兀鲁思
    // region：共推时相连的那一片草原，称汗成了一起记冷却(见 SteppeContest.Confederate)
    public static void QueueHero(Kingdom leader, IEnumerable<Kingdom> followers, string cause, IEnumerable<Kingdom> region = null)
    {
        if (!Alive(leader)) return;
        SteppeState steppe = State(leader);
        steppe.hero_pending = true;
        steppe.hero_members = followers?.Where(member => member != null && member != leader).Select(member => member.id).ToList() ??
                              new List<long>();
        steppe.hero_cause = cause;
        steppe.hero_region = region?.Select(member => member.id).ToList();
    }

    // 盟主成雄主：称汗建国(或大汗得雄主之号)，这回出兵的各部并入为兀鲁思
    private static void PromoteHero(Kingdom leader, SteppeState steppe)
    {
        steppe.hero_pending = false;
        List<long> followers = steppe.hero_members ?? new List<long>();
        steppe.hero_members = null;
        bool rising = steppe.hero_cause == HeroCauseRising, unity = steppe.hero_cause == HeroCauseUnity;
        steppe.hero_cause = null;
        List<long> region = steppe.hero_region;
        steppe.hero_region = null;
        if (!HeroEligible(leader) || ModClass.EMPIRE_MANAGER == null)
        {
            if (rising) LogService.LogInfo($"{LogTag} {leader.GetKingdomName()} 内迁起兵的首领该成雄主，不够格(部落阶段、非君主制或首领不在)");
            return;
        }
        // 盟主按人认：雄主之号记在人身上(纯数据君主记进人物表，见 PersonView.AddTrait)
        PersonView khan = leader.RulerPerson();
        Empire empire = leader.GetEmpire();
        bool founded = empire == null;
        if (founded)
        {
            empire = ModClass.EMPIRE_MANAGER.NewEmpire(leader, allowCultureRival: true);
            if (empire == null)
            {
                LogService.LogInfo($"{LogTag} {leader.GetKingdomName()} 盟主{khan.Name} 该成雄主，称汗不成(建帝国失败)");
                return;
            }
            EmpireFormationService.CompleteFormation(empire, leader, EmpireFormationRoute.Hegemony);
        }
        else if (empire.CoreKingdom != leader) return;
        if (khan.Alive && !khan.HasTrait(RulerTraitSystem.Founder)) khan.AddTrait(RulerTraitSystem.Founder);
        // 记为雄主：他一不在位，第一回换汗先分兀鲁思、再必乱(用户 2026-10-21 选"游牧雄主死后真分裂")
        if (unity) SteppeContest.MarkUnited(leader, region);
        NomadCycleSystem.RememberHero(empire, rising ? "内迁起兵成雄主" : unity ? "诸部共推" : "袭掠成雄主");
        var joined = new List<string>();
        foreach (long id in followers)
        {
            Kingdom member = LiveKingdom(id);
            if (!Alive(member) || member == leader || member.GetEmpire() == empire || member.IsEmpire() || member.IsInEmpire() ||
                !IsNomad(member) || TribalFissionService.IsTribal(member) || MembershipCooldown.BlocksJoin(member, empire)) continue;
            if (member.HasTakenAlliance()) member.RemoveTakenAlliance();
            if (member.hasAlliance()) member.getAlliance().leave(member);
            empire.join(member, true, pForce: true);
            if (member.GetEmpire() != empire) continue;
            EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(member);
            joined.Add(member.GetKingdomName());
        }
        steppe.prestige = 0;
        string text = founded
            ? string.Format(LM.Get(rising ? "nomad_rising_khanate_history" : unity ? "steppe_unite_khanate_history" : "nomad_raid_hero_khanate_history"), leader.GetKingdomName(),
                khan.Name, empire.GetEmpireName())
            : string.Format(LM.Get(unity ? "steppe_unite_hero_history" : "nomad_raid_hero_history"), khan.Name, empire.GetEmpireName());
        if (joined.Count > 0) text += string.Format(LM.Get("nomad_raid_hero_followers"), string.Join(LM.Get("list_separator"), joined));
        Chronicle(text, new[] { leader });
        LogService.LogInfo($"{LogTag} 雄主出{(rising ? "(内迁起兵)" : "")}：{khan.Name}({leader.GetKingdomName()}){(founded ? "称汗建国" : "得雄主之号")}" +
                           $"{empire.GetEmpireName()}，并入{joined.Count}部");
    }

    // 失败内讧：兀鲁思离心而去，独立的部与盟主兵戎相见(至多一场)
    private static void Rift(Kingdom leader, SteppeState steppe)
    {
        List<long> rivals = steppe.rift_members;
        steppe.rift_members = null;
        Empire own = leader.GetEmpire();
        bool fought = false;
        foreach (long id in rivals)
        {
            Kingdom member = LiveKingdom(id);
            if (!Alive(member) || member == leader) continue;
            if (own != null && member.GetEmpire() == own && own.CoreKingdom == leader)
            {
                if (member.IsFactionRebelling() || member.IsLocalRebelling() || !RebellionSystem.CanAttempt(member)) continue;
                own.leave(member, true, true);
                if (member.GetEmpire() == own) continue;
                // 劫掠失利、离盟而去记在各国之主身上(量刑天平的叛逆砝码)
                EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.NoteSecession(member);
                Chronicle(string.Format(LM.Get("nomad_raid_rift_leave_history"), member.GetKingdomName(), own.GetEmpireName()),
                    new[] { member, leader });
                continue;
            }
            if (fought || !SteppeOrderSystem.Rift(member, leader)) continue;
            fought = true;
        }
    }
}
