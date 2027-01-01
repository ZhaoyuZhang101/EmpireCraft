using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.services;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Regimes;
namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 游牧扩张(朝堂诉求)。游牧高扩张(用户 2026-10-20 定的游牧基调"高扩张，低控制")：雄主(开国雄主、中兴雄主)在位时势头更猛——
// 冷却 HeroCooldownYears 年，手上的游牧扩张之战不到 HeroMaxWars 场就能再开，不看过度扩张(打下来管不住的交给低控制
// 转间接统治，见 AdministrativeControlSystem)，可南下打定居帝国的边地；中原衰到底时连中央直辖的城也打(见 NomadSouth.SouthTarget)。
// 已入主中原的朝廷没有雄主时，seated_cooldown 年一次，照样可南下(见 SteppeContest.Seated)。
// 平时不大扩张(用户 2026-10-20 定的草原常态，见 SteppeOrderSystem)：没有雄主在位，NormalCooldownYears 年一次、
// 一场仗都没在打才提，只打 PeaceMaxCities 城以内、不在任何帝国里、兵力不到本国一半的小国——至多小打小闹。
// 这是诉求里的扩张，与天下大势的统一战争(只有雄主能打，见 UnificationSystem)是两回事
public class TempFac_游牧扩张 : TemporaryFaction
{
    private const int NormalCooldownYears = 8, HeroCooldownYears = 2, HeroMaxWars = 2;
    private const double PeacePowerLead = 2d, FriendlyPowerLead = 2d;

    public override TemporaryFaction Clone(FixedFaction faction)
    {
        var res = new TempFac_游牧扩张();
        res.Init(faction);
        res.ShowAsPlot = ShowAsPlot;
        res.Hide = Hide;
        res.Active = Active;
        res.canBePushByLocal = canBePushByLocal;
        return res;
    }
    
    public override void Execute()
    {
        LogService.LogInfo($"执行{this.type}");
        Empire empire = GetEmpire();
        var target = GetKingdomTarget();
        if (target != null)
        {
            // 定了策先集结，大军陈兵边境再宣战(见 WarMuster)。南下的兵力定策时已按肯来救的比过，集结期间不再拿整个帝国比
            // (以前走 Gate.Full，每月复核都拿整个帝国比，南下的集结一律被取消)
            WarMuster.Declare(empire.CoreKingdom, target, EmpireWarType.游牧扩张, announce: false, gate: Gate(target));
        }
        // 平时八年一次(用户 2026-10-17 选"游牧扩张加冷却比兵力"时是五年，2026-10-20 定平时不大扩张)；雄主在位两年一次
        CountDown = empire?.CoreKingdom != null && RulerTraitSystem.FounderReigns(empire.CoreKingdom) ? HeroCooldownYears
            : SteppeContest.Seated(empire) ? SteppeContestRules.Config.seated_cooldown : NormalCooldownYears;
        End();
    }

    // 目标：过得了 BuiltinCandidates 里各条的邻国，照邻国的先后，第一家就是朝堂自己会挑的
    public override bool CheckCondition() => TargetReady() && PickRuleTarget();

    protected override bool TargetReady()
    {
        Empire empire = GetEmpire();
        if (empire?.CoreKingdom == null || empire.CoreKingdom.isRekt()) return false;
        // 游牧文化才有：按文化特性不按政体(阿兹特克、林地部族同走游牧政体却不游牧；元、清式复合帝国看统治族群)
        if (!ClaimRules.HasTrait(empire, EmpireCraft.Scripts.Data.OnomasticsRule.NomadTrait)) return false;
        Kingdom core = empire.CoreKingdom;
        // 雄主在位：手上的游牧扩张之战不到两场、没被全面侵略、出得起军费就能再开，不看过度扩张
        if (RulerTraitSystem.FounderReigns(core)) return HeroFree(core, HeroMaxWars);
        if (core.hasEnemies()) return false;
        // 同对外扩张(用户 2026-10-17 "游牧太强了")：打仗太多、发不出军饷不开新仗；只打不在任何帝国里的邻国，
        // 自己给出去、收进来的不打，对方有核自己没有不敢碰，兵力(战力)要占优
        if (WarSituation.TooBusyForWar(core) || CorpsSystem.CannotFundWar(core)) return false;
        // 已过度扩张(直辖城数超出容量，见 AdministrativeControlSystem)不再兴兵扩张(用户 2026-10-20 选"游牧来得快去得快")
        return core.GetOrCreate().admin_overextension <= 0f;
    }

    // 候选照朝廷自己挑的先后排(取第一个)：衰弱帝国的南邻按有隙从大到小排前头，其余照邻国的先后(试跑里雄主回纥南邻北庭可打，
    // 列表里可萨排在前，打了可萨)
    public override List<ClaimTargetOption> BuiltinCandidates() =>
        Candidates(GetEmpire()).Select(entry => ClaimTargetOption.Of(entry.kingdom)).ToList();

    // 施行时集结走哪道闸：南下(目标在帝国里)的兵力定策时已比过
    public static WarMuster.Gate Gate(Kingdom target) => target.IsInEmpire() || NomadSouth.Ripe(target) ? WarMuster.Gate.PowerChecked : WarMuster.Gate.Full;

    // 雄主腾得出手：手上的游牧扩张之战不到 most 场、仗不超过两场、没被全面侵略、出得起军费(雄主亲征见 NomadCampaign，至多一场)
    public static bool HeroFree(Kingdom core, int most) =>
        !(ExpansionWars(core) >= most || WarGoalSystem.FightingForSurvival(core) || CorpsSystem.CannotFundWar(core) ||
          core.getWars().Count(war => war?.data != null && !war.hasEnded()) > HeroMaxWars);

    // 游牧扩张打得了的邻国与它的有隙(定居各家照 NomadSouth.GapOf，草原邻国为 0)，已排好先后(见 BuiltinCandidates)
    public static List<(Kingdom kingdom, float gap)> Candidates(Empire empire)
    {
        var result = new List<(Kingdom kingdom, float gap)>();
        Kingdom core = empire?.CoreKingdom;
        if (core == null || core.isRekt()) return result;
        bool hero = RulerTraitSystem.FounderReigns(core);
        // 已入主的朝廷，后来的汗也接着打中原(草原邻国仍照平时的规矩)
        bool seated = !hero && SteppeContest.Seated(empire);
        // 国力里的兵力已按武备废弛打折(见 MaladySystem.LevyFactor、CityPopulationSystem.WarPotential)
        double power = WarSituation.Power(empire);
        foreach (Kingdom kingdom in empire.GetKingdomNeighbours())
        {
            if (kingdom == null || kingdom.isRekt() || empire.given_Kingdoms.Contains(kingdom) ||
                empire.taken_Kingdoms.Contains(kingdom) || core.isInWarWith(kingdom)) continue;
            // 平时只打两城以内、不在帝国里、兵力不到本国一半的小国
            bool southward = seated && !NomadRaidSystem.IsNomad(kingdom.GetEmpire()?.CoreKingdom ?? kingdom);
            if (!hero && !southward && (kingdom.IsInEmpire() || kingdom.IsEmpire() || (kingdom.cities?.Count ?? 0) > SteppeOrderSystem.PeaceMaxCities ||
                          power < WarSituation.Power(kingdom) * PeacePowerLead)) continue;
            // 南下(雄主，或已入主的朝廷)：兵力已按肯来救的比过，开战闸只看名分
            bool south = kingdom.IsInEmpire() || (hero || southward) && NomadSouth.Ripe(kingdom);
            if (south && !NomadSouth.SouthTarget(empire, kingdom, power)) continue;
            if (EmpireCraft.Scripts.Compatibility.NuclearDoctrineSystem.IsDeterred(core, kingdom)) continue;
            if (!south && power <= WarSituation.Power(kingdom)) continue;
            // 好感不差的邻国(原版的"好"是好感 >= 0，没结仇就算)：平时不打；雄主照原版宣战挑目标的规矩(见 WarTargetPatch)，
            // 兵力是它两倍以上才打——以前雄主也一概不打，南邻几乎都没结过仇，试跑里雄主汗国的候选一直是 0。好感每问都重算，放在后头
            // 南下不看好感(兵力、有隙已比过)
            if (!south && core.isOpinionTowardsKingdomGood(kingdom) && (!hero || power < kingdom.GetNationalPower() * FriendlyPowerLead)) continue;
            if (!WarGate.CanDeclare(core, kingdom, powerChecked: south)) continue;
            result.Add((kingdom, NomadSouth.GapOf(kingdom)));
        }
        // 有隙一样的先打中原，再先打城多的
        return result.OrderByDescending(entry => entry.gap).ThenByDescending(entry => NomadSouth.Heartland(entry.kingdom))
            .ThenByDescending(entry => entry.kingdom.cities?.Count ?? 0).ToList();
    }

    // 本国手上的游牧扩张之战(攻方)
    public static int ExpansionWars(Kingdom core) =>
        core.getWars().Count(war => war?.data != null && !war.hasEnded() && war.isAttacker(core) &&
                                    war.GetEmpireWarType() == EmpireWarType.游牧扩张);
}
