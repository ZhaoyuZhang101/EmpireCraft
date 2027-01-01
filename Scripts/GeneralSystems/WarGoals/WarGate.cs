using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 诉求开战的统一闸门(复查 2026-10-17：对外扩张、游牧扩张、劫掠、迫使朝贡、扩张地盘以前直接 newWar/startWar，
// 不看停战年限、岁币、朝贡、同盟——收岁币的帝国能立刻打送岁币的、劫掠能打到自己的朝贡国与盟友)：
//   · 民族统一战线、分治的兄弟之国、共主与共事部落互不征伐(同计划里的 IsValidModWarTarget)；
//   · 停战未满年限不打；
//   · 岁币、朝贡两头都不打(送的不打收的，收的也不打送的)——只有天下共主平定天下里自己的朝贡国例外(用户 2026-11-07 选
//     「共主可以打朝贡国」，只由 UnificationSystem.Pacify 传 ownTributary；别家、原版谋划、朝堂照旧不打)；
//   · 同一同盟不打；
//   · 最后看封建附庸能否对外开战、国力与宣称够不够(FeudalVassalService.CanDeclareExternalWar)；劫掠只看前一半(BarredFromWar)。
// 独立王国走原版挑宣战对象(见 WarTargetPatch)，兵力自有比较，只用 Forbidden 避开这些不该打的关系。
public static class WarGate
{
    // raid：劫掠只抢不占，不看国力与宣称(征服战要压过对方整个帝国，草原诸部对大国永远开不了战)，
    // 强弱由劫掠自己按全盟的兵力比(见 NomadRaidSystem.RankTargets)；
    // powerChecked：调用方已按自己的规矩比过兵力(雄主南下只比肯来救的兵力，见 NomadSouth.SouthTarget)，同样只看名分；
    // ignoreTruce：停战未满也打(内里压不住、转移矛盾的，见 UnificationSystem.Diversion)
    public static bool CanDeclare(Kingdom attacker, Kingdom target, bool ownTributary = false, bool raid = false,
        bool powerChecked = false, bool ignoreTruce = false)
    {
        if (attacker?.data == null || target?.data == null || attacker == target || attacker.isRekt() || !target.isAlive())
            return false;
        // 世界法则「禁止AI宣战」(见 DiplomacyLaws)：玩家强制的不经这里，不受此限
        if (DiplomacyLaws.WarBlocked) return false;
        // 交给 AI 执政的国：只打它自己点过头的(见 AiRulerBook)
        if (AiRulerBook.Forbids(attacker, target)) return false;
        // 开盘模式有人领着的国、立了盟约停战约的(见 TerminalHost.OpenForbids)
        if (EmpireCraft.Scripts.Terminal.TerminalHost.OpenForbids(attacker, target)) return false;
        // 核恐怖平衡：冷战双方的盟主都有核，彼此不直接开战(见 WorldOrderSystem)
        if (WorldOrderSystem.MutuallyDeterred(attacker, target)) return false;
        // 关键行业有三成以上操在对方资本手里：受制于人，不向它开战(见 CompanySystem)
        if (CompanySystem.Beholden(attacker, target)) return false;
        // 傀儡不自行宣战，随主国参战(见 PuppetStateSystem)；流亡政府没有城，不开新仗；保护国、托管地、租借地外交归宗主(见 ColonySystem)
        if (PuppetStateSystem.IsPuppet(attacker) || ExileGovernmentSystem.IsExiled(attacker) ||
            ColonySystem.ForeignAffairsByMetropole(attacker)) return false;
        // 举国迁走后留在旧地的老弱，几十年里自守(见 NomadCampSystem.Remain)
        if (NomadCampSystem.IsRemnant(attacker)) return false;
        // 宗主国不在图上的属地有宗主撑腰，只有大国敢碰(见 ColonySystem.AbsentMetropole)
        if (ColonySystem.AbsentMetropole(target) && !WorldOrderSystem.IsGreatPower(attacker.GetEmpire())) return false;
        // 两国正闹着外交危机：打不打等危机走到头(见 CrisisSystem)
        if (ModernDiplomacySystem.InCrisis(attacker, target)) return false;
        // 现代开战要过舆论这一关(见 ModernWarRestraint)
        if (ModernWarRestraint(attacker, target)) return false;
        if (Forbidden(attacker, target, ownTributary)) return false;
        // 中原王朝不征服子天下、有驻官的藩国不得自行开战(见 SubTianxia.Bars)
        if (SubTianxia.Bars(attacker, target)) return false;
        // 种姓文明里一家合到认可撑得起的份额，就不再伐本文明各邦(见 CasteSystem.Sated)
        if (CasteSystem.Sated(attacker, target)) return false;
        double lastWarEnded = World.world?.diplomacy?.getRelation(attacker, target)?.data?.timestamp_last_war_ended ?? -1d;
        if (!ignoreTruce && lastWarEnded >= 0d && Date.getYearsSince(lastWarEnded) < SimGlobals.m.minimum_years_between_wars) return false;
        if (raid || powerChecked) return !FeudalVassalService.BarredFromWar(attacker, target);
        return FeudalVassalService.CanDeclareExternalWar(attacker, target, includeImperialMembers: attacker.IsEmpire());
    }

    // 现代开战的约束(用户 2026-12-20 "现代外交还是有问题"；以前现代 AI 只挑比自己弱的近邻打)：
    //   · 两个都是多党竞选的国家互不开战(民主和平)；
    //   · 多党竞选的政府支持率不到 MinWarApproval，不敢再开新仗；
    //   · 举国厌战(见 PostwarSystem.TooWeary)
    public const float MinWarApproval = 35f;

    public static bool ModernWarRestraint(Kingdom attacker, Kingdom target)
    {
        if (PostwarSystem.TooWeary(attacker)) return true;
        Empire own = attacker?.GetEmpire(), theirs = target?.GetEmpire();
        if (own?.CoreKingdom != attacker || !PublicOpinionSystem.HasCompetitiveElections(own)) return false;
        if (theirs?.CoreKingdom == target && PublicOpinionSystem.HasCompetitiveElections(theirs)) return true;
        return PartyFinanceSystem.Approval(own) < MinWarApproval;
    }

    // 不论强弱都不打的关系：统一战线、兄弟之国、共主与共事部落、跨文明通好、扶立、同一帝国、岁币与朝贡、同盟、
    // 姻亲、封建上下级、保护约、同一位君主。ownTributary：攻方打自己帝国的朝贡国不算"朝贡两头都不打"(只给共主平定，见类头)
    public static bool Forbidden(Kingdom attacker, Kingdom target, bool ownTributary = false)
    {
        if (attacker == null || target == null || attacker == target) return true;
        if (NationalSentimentSystem.InSameUnitedFront(attacker, target)) return true;
        if (EmpirePartitionSystem.InAmity(attacker, target)) return true;
        if (TribalFissionService.Bound(attacker, target)) return true;
        // 跨文明通好之国互不侵犯(见 GreatPowerDiplomacy)；扶立之君与扶立者二十年互不开战(见 WarGoalSystem)
        if (GreatPowerDiplomacy.Bound(attacker, target) || WarGoalSystem.Installed(attacker, target)) return true;
        if (attacker.IsInSameEmpire(target)) return true;
        // 同一阵营的国互不开战(见 WorldOrderSystem)
        if (WorldOrderSystem.SameBloc(attacker, target)) return true;
        // 互不侵犯、共同防御、驻军、公会维和(见 TreatySystem)
        if (ModernDiplomacySystem.Bound(attacker, target)) return true;
        Empire own = attacker.GetEmpire(), theirs = target.GetEmpire();
        if (own != null && (target.GetGivenAllianceEmpire() == own || target.GetTakenAllianceEmpire() == own && !ownTributary)) return true;
        if (theirs != null && (attacker.GetGivenAllianceEmpire() == theirs || attacker.GetTakenAllianceEmpire() == theirs)) return true;
        if (attacker.hasAlliance() && target.hasAlliance() && attacker.getAlliance() == target.getAlliance()) return true;
        if (RoyalMarriageSystem.Allied(attacker, target)) return true;
        // 希腊各国赛会期间停战；母邦与子邦不相攻(见 PolisSystem)
        if (PolisSystem.Truce(attacker, target) || PolisSystem.Kin(attacker, target)) return true;
        if (FeudalVassalService.IsInChain(attacker, target) || FeudalVassalService.IsInChain(target, attacker)) return true;
        // 宗主与殖民地、同一宗主的殖民地(见 ColonySystem)
        if (ColonySystem.Bound(attacker, target)) return true;
        // 主国与傀儡、同一主国的傀儡(见 PuppetStateSystem)
        if (PuppetStateSystem.Bound(attacker, target)) return true;
        // 穿越政权伪装成属国期间：朝廷与各省不来开战，穿越政权也不碰朝廷本部(见 TransmigrantSystem.DisguiseForbids)
        if (TransmigrantSystem.DisguiseForbids(attacker, target)) return true;
        // 保护约三十年：保护人与被保护者互不攻伐(见 HolyRomanSystem.Decline)
        if (HolyRomanSystem.ProtectedBy(attacker, target) || HolyRomanSystem.ProtectedBy(target, attacker)) return true;
        // 神力放出的国十年内原帝国、原宗主不打它(它去打原主不拦，见 MembershipCooldown.TruceForbids)
        if (MembershipCooldown.TruceForbids(attacker, target)) return true;
        // 来使面前立过约、还没到期的(见 AudiencePacts)
        if (AudiencePacts.Binds(attacker, target)) return true;
        return attacker.HasRulerPerson() && RulerPersonText.SameRuler(attacker, target);
    }
}
