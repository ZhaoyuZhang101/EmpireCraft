using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GamePatches;

// 宣战只能就近：原版给独立王国挑宣战目标(DiplomacyHelpers.getWarTarget)只找"最近的、比自己弱的、可达的"国家，
// 不要求接壤，近处没有合适目标时就会远距离宣战。这里要求目标与本国(或本国所在帝国)法理相连且走得通，或隔海相望(见 WarReach.WarNear)：
// 原版挑中的目标不近、或原版没挑出目标(隔海的小岛陆路不可达，原版不挑)时，按原版同样的条件改从近邻里挑；没有合适的就不宣战。
// (帝国与帝国成员的宣战走 EmpireCraftPlotsAddition.GetWarTarget，本来就要求接壤)
// 原版那一遍整个跳过(2026-12-17)：它对全天下走得到的弱国逐个重算一回好感，挑出来的又多半不近、用不上；
// 大图一次两三毫秒、偶尔上百，倍速一高君主议事的时间全耗在这上头。"直线最近、不友好的"那一样改在近邻里顺带记
// 先收法理(世界法则，见 DeJureAgenda)：同样条件下，占着本国法理城的邻国优先于原版挑的目标，
// 其次是占着本国所在帝国法理里城的邻国。
public class WarTargetPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(WarTargetPatch)).Patch(
            AccessTools.Method(typeof(DiplomacyHelpers), nameof(DiplomacyHelpers.getWarTarget)),
            prefix: new HarmonyMethod(GetType(), nameof(skip_vanilla)),
            postfix: new HarmonyMethod(GetType(), nameof(only_neighbours)));
    }

    // 古战争兼容模组接管的国家照走原版；帝国、成员、附庸由 DiplomacyManagerPatch 接手
    private static bool skip_vanilla(Kingdom pInitiatorKingdom, ref Kingdom __result)
    {
        if (pInitiatorKingdom?.data == null || EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(pInitiatorKingdom) ||
            !EmpireCraft.Scripts.AI.EmpireCraftPlotsAddition.UsesVanillaWarPlot(pInitiatorKingdom.IsEmpire(), pInitiatorKingdom.IsInEmpire(),
                GeneralSystems.FeudalVassalService.GetOverlord(pInitiatorKingdom) != null)) return true;
        __result = null;
        return false;
    }

    private static void only_neighbours(Kingdom pInitiatorKingdom, ref Kingdom __result)
    {
        if (pInitiatorKingdom == null) return;
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(pInitiatorKingdom)) return;
        // 世界法则「禁止AI宣战」(见 DiplomacyLaws)：原版 AI 挑不出宣战目标；玩家在外交面板宣战不经这里
        if (GeneralSystems.DiplomacyLaws.WarBlocked)
        {
            __result = null;
            return;
        }
        // 傀儡不自行宣战、流亡政府不开新仗(见 PuppetStateSystem、ExileGovernmentSystem)
        // 宗主国不在图上的剧本属地(东亚半幅的葡属澳门、英属香港、荷属东印度)也不自行宣战：以前澳门打下广州、台北，收闽系军阀作附庸
        if (GeneralSystems.PuppetStateSystem.IsPuppet(pInitiatorKingdom) || GeneralSystems.ExileGovernmentSystem.IsExiled(pInitiatorKingdom) ||
            GeneralSystems.ColonySystem.ForeignAffairsByMetropole(pInitiatorKingdom) || GeneralSystems.NomadCampSystem.IsRemnant(pInitiatorKingdom))
        {
            __result = null;
            return;
        }
        // 帝国、帝国成员、附庸已由 DiplomacyManagerPatch 的前缀改走 EmpireCraftPlotsAddition.GetWarTarget(有自己的校验与先收法理)；
        // 前缀跳过原版后这里照样会跑，以前没目标时会改从近邻里挑，绕过分治兄弟之国、统一战线等不得互攻的规矩
        if (!EmpireCraft.Scripts.AI.EmpireCraftPlotsAddition.UsesVanillaWarPlot(pInitiatorKingdom.IsEmpire(), pInitiatorKingdom.IsInEmpire(),
                GeneralSystems.FeudalVassalService.GetOverlord(pInitiatorKingdom) != null)) return;
        // 打不起仗的不主动开战(见 CorpsSystem.CannotFundWar)
        if (GeneralSystems.CorpsSystem.CannotFundWar(pInitiatorKingdom))
        {
            __result = null;
            return;
        }
        // AI 执政的方略里先打的那国：够得着、打得过就打它(见 AiRulerBook.Aim)
        if (GeneralSystems.AiRulerBook.Aim(pInitiatorKingdom) is { } aim && IsNeighbour(pInitiatorKingdom, aim) && !pInitiatorKingdom.isInWarWith(aim) &&
            GeneralSystems.WarSituation.Power(pInitiatorKingdom) > GeneralSystems.WarSituation.Power(aim) && GeneralSystems.WarGate.CanDeclare(pInitiatorKingdom, aim))
        {
            __result = aim;
            return;
        }
        // 近邻里合条件的各国只筛一遍，四样挑法(占着本国法理城的、占着帝国法理里城的、同一天下的、照常就近)各记最近的一个。
        // 以前四样各筛一遍、每遍逐国重量一回"挨不挨着"(逐城翻邻城、量水师辐射)，独立王国的君主想一回开战要三五十毫秒
        // (性能诊断日志 [决议·慢] kingdom_declare_war 30~85 ms，2026-12-05)
        // 西方之国开战要宣称(见 WesternRealm)：只挑占着本方法理城的、或君主有血亲宣称的邻国，没有就不宣战
        bool western = GeneralSystems.WesternRealm.Applies(pInitiatorKingdom);
        bool claims = GeneralSystems.DeJureAgenda.Enabled || western;
        bool unifies = !western && GeneralSystems.UnificationDrive.Of(pInitiatorKingdom) > 0f;
        NearestNeighbourTargets(pInitiatorKingdom, claims, unifies, western, out Kingdom claim, out Kingdom core, out Kingdom kin, out Kingdom any,
            out Kingdom blood, out Kingdom hostile);
        if (western)
        {
            // 雄主在位：没有宣称的邻国也挑
            Kingdom force = GeneralSystems.WesternRealm.Conqueror(pInitiatorKingdom) ? any : null;
            __result = new[] { claim, blood, force }.FirstOrDefault(target => target != null &&
                                                                       GeneralSystems.WesternRealm.MayDeclare(pInitiatorKingdom, target));
            return;
        }
        if (claims && (claim ?? core) != null)
        {
            __result = claim ?? core;
            return;
        }
        // 有统一倾向的文化：同样的条件下先打同一天下的邻国(见 UnificationDrive)，没有合适的再照常挑
        if (unifies && kin != null)
        {
            __result = kin;
            return;
        }
        // 姻亲、通好、扶立、共事部落、统一战线、兄弟之国、岁币朝贡、封建上下级等不打(见 WarGate.Forbidden)；
        // 没有雄主在位的游牧政权平时只打两城以内的小国(见 SteppeOrderSystem)
        __result = hostile ?? any;
    }

    private static bool IsNeighbour(Kingdom initiator, Kingdom target) => GeneralSystems.WarReach.WarNear(initiator, target);

    // 与原版 getWarTarget 相同的条件，只是限定挨着(法理相连且走得通，或隔海相望，同 WarReach.WarNear)。一遍筛出四样各自最近的：
    // claim：占着本国法理城的；core：占着本国所在帝国法理里城的(这两样 claims 为真才挑)；kin：同一天下的(unifies 为真才挑)；any：不限；
    // hostile：陆路走得到、好感不好的里头直线最近的(原版的挑法)
    private static void NearestNeighbourTargets(Kingdom initiator, bool claims, bool unifies, bool western,
        out Kingdom claim, out Kingdom core, out Kingdom kin, out Kingdom any, out Kingdom blood, out Kingdom hostile)
    {
        claim = core = kin = any = blood = hostile = null;
        float bloodDistance = float.MaxValue, hostileDistance = float.MaxValue;
        if (initiator.capital == null) return;
        int ours = initiator.hasAlliance() ? initiator.getAlliance().countWarriors() : initiator.countTotalWarriors();
        float claimDistance = float.MaxValue, coreDistance = float.MaxValue, kinDistance = float.MaxValue, anyDistance = float.MaxValue;
        // 陆上挨着的各国一次算好(逐城翻一遍邻城)，下面逐国只查表；不在表里的再看隔海够不够得着
        global::System.Collections.Generic.HashSet<Kingdom> walkable = GeneralSystems.WarReach.WalkableNeighbourKingdoms(initiator);
        using ListPool<Kingdom> neutral = DiplomacyHelpers.wars.getNeutralKingdoms(initiator);
        foreach (Kingdom target in neutral)
        {
            if (target == null || !target.hasCities() || !target.hasCapital() ||
                target.getAge() < SimGlobals.m.minimum_kingdom_age_for_attack) continue;
            bool land = walkable.Contains(target);
            bool strait = !land && GeneralSystems.StraitReach.Across(initiator, target);
            if (!land && !strait) continue;
            int theirs = target.hasAlliance() ? target.getAlliance().countWarriors() : target.countTotalWarriors();
            // 主力在外、边境空着的看低几成(见 WarOpening)
            if (ours < theirs && !GeneralSystems.WarOpening.Stronger(initiator, target, ours, theirs)) continue;
            bool walks = initiator.capital.reachableFrom(target.capital);
            if (!walks && !(land ? GeneralSystems.StraitReach.Across(initiator, target) : strait) ||
                Date.getYearsSince(DiplomacyHelpers.diplomacy.getRelation(initiator, target).data.timestamp_last_war_ended) <
                SimGlobals.m.minimum_years_between_wars ||
                GeneralSystems.WarGate.Forbidden(initiator, target) || GeneralSystems.SubTianxia.Bars(initiator, target) ||
                !GeneralSystems.SteppeOrderSystem.PeacetimeWarAllowed(initiator, target)) continue;
            // 好感好的邻国：有继承宣称、或兵力是对方两倍以上才打；姻亲之国等不打(见 WarGate.Forbidden)。
            // 好感每问一回都整个重算，放在最后
            bool friendly = initiator.isOpinionTowardsKingdomGood(target);
            if (friendly && ours < theirs * 2f * GeneralSystems.WarOpening.Weakened(initiator, target) && !GeneralSystems.RoyalMarriageSystem.HasClaim(initiator, target)) continue;
            // 远近：通达层算好后(用户 2026-11-06 同意，见 ConnectivitySystem)按人员走过去的成本，翻山越岭的算远；没算好时照旧量直线
            float straight = Kingdom.distanceBetweenKingdom(initiator, target);
            // 主力在外、边境空着的看着近些(见 WarOpening)
            float distance = GeneralSystems.WarOpening.Order(initiator, target, GeneralSystems.ConnectivitySystem.WarTargetOrder(initiator, target, straight));
            straight = GeneralSystems.WarOpening.Order(initiator, target, straight);
            if (walks && !friendly && straight < hostileDistance)
            {
                hostileDistance = straight;
                hostile = target;
            }
            if (distance < anyDistance)
            {
                anyDistance = distance;
                any = target;
            }
            if (western && distance < bloodDistance && GeneralSystems.RoyalMarriageSystem.HasClaim(initiator, target))
            {
                bloodDistance = distance;
                blood = target;
            }
            if (claims && distance < claimDistance && (western
                    ? GeneralSystems.WesternRealm.HasDeJureClaim(initiator, target)
                    : GeneralSystems.DeJureAgenda.HasClaimOn(initiator, target)))
            {
                claimDistance = distance;
                claim = target;
            }
            if (claims && distance < coreDistance && GeneralSystems.DeJureAgenda.HoldsCoreOf(initiator, target))
            {
                coreDistance = distance;
                core = target;
            }
            if (unifies && distance < kinDistance && GeneralSystems.UnificationSystem.SameRealm(initiator, target))
            {
                kinDistance = distance;
                kin = target;
            }
        }
    }
}
