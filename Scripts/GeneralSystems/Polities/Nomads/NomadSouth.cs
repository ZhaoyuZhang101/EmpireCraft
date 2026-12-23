using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 中原衰弱时游牧南下(用户 2026-12-22 问"为什么游牧没有南下的动力"：以前劫掠只看草原压力，中原积弊、正统、内战一概不算；
// 游牧扩张碰帝国非雄主不可，有雄主也只打成员国、比兵力连割据藩镇一起算进对方整个帝国)。数值在根目录 SteppeSouthRules.json：
//   · 中原有隙(EmpireGap)：定居帝国正统低、积弊深、诸王内战、藩镇割据合成 0~1；接壤游牧的草原压力加这一项(Opening，
//     见 NomadRaidSystem.Assess)，劫掠它得手时出雄主的机会加成(GapOf，见 NomadRaidSystem.Hero)；
//   · 南下目标(SouthTarget，雄主的游牧扩张)：比兵力只算肯来救的(ReliefPower：割据的军府、正闹叛乱的、离心的成员不算)；
//     衰到底(正统 < 30 或有隙 ≥ 0.7)时中央直辖的城也能打，打下就占(城照常易手，见 CityPatch)；
//   · 内迁起兵、借兵见 NomadRising、NomadHire。
// 只在主线程调用；有隙按帝国记一个月(年度压力结算、雄主掷骰、挑目标都会问)。诊断日志 [EmpireCraft][游牧南下]。
public static class NomadSouth
{
    public const string LogTag = "[EmpireCraft][游牧南下]";

    private static SteppeSouthRules Rules => SteppeSouthRules.Config;

    private static object _world;
    private static readonly Dictionary<long, (float gap, double at)> GapCache = new();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && kingdom.cities?.Count > 0;

    // 算不算"中原"：活着的定居帝国(统治族群不游牧)，传统君主制正统(近代国家的正统是另一套，不算)
    public static bool Settled(Empire empire) =>
        empire?.data != null && !empire.isRekt() && !empire.IsArchived() && Alive(empire.CoreKingdom) &&
        !ClaimRules.HasTrait(empire, OnomasticsRule.NomadTrait) && MonarchyLegitimacy.UsesTraditionalModel(empire);

    // 一家定居帝国有隙多少(0~1)。开国气象不另算：气象里正统本就高；挂着治世宽限却已内战、正统跌穿的(试跑里见过)照样有隙
    public static float EmpireGap(Empire empire)
    {
        if (!Settled(empire)) return 0f;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            GapCache.Clear();
        }
        double now = World.world.getCurWorldTime();
        if (GapCache.TryGetValue(empire.data.id, out var cached) && now >= cached.at && Date.getMonthsSince(cached.at) < 1)
            return cached.gap;
        float gap = Rules.Gap(empire.Legitimacy, DynasticCycleSystem.GetPressure(empire), InCivilWar(empire), SplitShare(empire),
            PrincesWarYears(empire));
        if (GapCache.Count > 512) GapCache.Clear();
        GapCache[empire.data.id] = (gap, now);
        return gap;
    }

    // 一国所在的定居帝国有隙多少；不在定居帝国里的为 0
    public static float GapOf(Kingdom kingdom) => Alive(kingdom) ? EmpireGap(kingdom.GetEmpire()) : 0f;

    // 接壤的定居帝国里最衰的一家：草原压力加几分、那家的核心编号(没有为 -1)。
    // 汗国之主连麾下各部的边界一起算(试跑里青唐从唐分出、夹在中间，回纥本部不再挨着唐，可麾下吐蕃、契丹仍挨着，有隙一年里从 27 掉到 0)
    public static (float pressure, long realm) Opening(Kingdom nomad)
    {
        if (!Alive(nomad)) return (0f, -1L);
        Empire own = nomad.GetEmpire();
        IEnumerable<Kingdom> realm = own != null && own.CoreKingdom == nomad ? own.kingdoms_list : new[] { nomad };
        (float best, Empire worst) = WorstNeighbour(realm, own);
        return worst == null ? (0f, -1L) : (Rules.Pressure(best), worst.CoreKingdom.id);
    }

    // kingdoms 各城挨着的定居帝国(不算 own)里有隙最大的一家与它的有隙；没有为 (0, 空)
    private static (float gap, Empire worst) WorstNeighbour(IEnumerable<Kingdom> kingdoms, Empire own)
    {
        float best = 0f;
        Empire worst = null;
        var seen = new HashSet<long>();
        foreach (Kingdom member in kingdoms)
        {
            if (!Alive(member)) continue;
            foreach (City city in member.cities)
                foreach (Kingdom neighbour in city?.neighbours_kingdoms ?? new HashSet<Kingdom>())
                {
                    if (!Alive(neighbour) || neighbour.GetEmpire() is not Empire theirs || theirs == own || !seen.Add(theirs.data.id)) continue;
                    float gap = EmpireGap(theirs);
                    if (gap <= best) continue;
                    best = gap;
                    worst = theirs;
                }
        }
        return (best, worst);
    }

    // 游牧扩张的议程紧迫度(见 ClaimAgendaSystem)：雄主在位才急，四邻(各成员挨着的)定居帝国越乱越急；没雄主为 0(平时不大扩张)
    public static float ExpansionUrgency(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!Alive(core) || !RulerTraitSystem.FounderReigns(core)) return 0f;
        return Rules.AgendaUrgency(WorstNeighbour(empire.kingdoms_list, empire).gap);
    }

    // 衰到底：雄主的游牧扩张可打中央直辖的城
    public static bool CoreOpen(Empire empire) => Settled(empire) &&
                                                  Rules.CoreOpen(empire.Legitimacy, EmpireGap(empire));

    // 雄主南下的目标(定居帝国里的一国，power 是本帝国兵力)：边地成员随时可打，中央要衰到底才打；
    // 对这一国强出一半，对它肯来救的兵力也不能不到一半(以前比的是对方整个帝国，割据的藩镇也算在里面)
    public static bool SouthTarget(Empire own, Kingdom kingdom, double power)
    {
        Empire theirs = kingdom?.GetEmpire();
        if (theirs == null || theirs == own || !Settled(theirs)) return false;
        if (theirs.CoreKingdom == kingdom && !CoreOpen(theirs)) return false;
        return Rules.SouthOdds(power, kingdom.GetNationalPower(), ReliefPower(theirs, kingdom));
    }

    // 受攻时肯来救的兵力：中央与听调的成员；割据的军府、正闹叛乱的、离心的成员不算。
    // attacked 是挨打的那国，它自己总算；给了 attacked 时成员只算与它接壤、够得着来救的(试跑里唐的岭南、剑南也算进河西的援兵，
    // 回纥满隙也只有对面的一成几，南下一直打不得)；不给时算全帝国(借兵比的是整场内战)
    public static double ReliefPower(Empire empire, Kingdom attacked = null)
    {
        if (empire?.kingdoms_list == null) return 0d;
        double sum = 0d;
        foreach (Kingdom member in empire.kingdoms_list)
        {
            if (!Alive(member)) continue;
            if (member == attacked || member == empire.CoreKingdom ||
                Relieves(member, empire) && (attacked == null || member.IsNeighbourWith(attacked)))
                sum += member.GetNationalPower();
        }
        return sum;
    }

    // 割据、离心的成员占帝国城数几成
    public static float SplitShare(Empire empire)
    {
        if (empire?.kingdoms_list == null) return 0f;
        int total = 0, split = 0;
        foreach (Kingdom member in empire.kingdoms_list)
        {
            if (!Alive(member)) continue;
            int cities = member.cities.Count;
            total += cities;
            if (member != empire.CoreKingdom && !Relieves(member, empire)) split += cities;
        }
        return total > 0 ? split / (float)total : 0f;
    }

    // 成员肯不肯出兵救中央：听调的(委派的官，见 EmpirePeacePatch.Obeys)肯；世袭的军府、封国对中央有好感的也肯(勤王，
    // 同 MemberWarAid.CenterValid)；正闹叛乱的、离心的(见 SchismSystem.IsBreakaway)不肯
    public static bool Relieves(Kingdom member, Empire empire)
    {
        if (!Alive(member) || member.GetEmpire() != empire) return false;
        Kingdom core = empire.CoreKingdom;
        if (member == core) return true;
        if (member.IsFactionRebelling() || member.IsLocalRebelling() || SchismSystem.IsBreakaway(member)) return false;
        return EmpireCraft.Scripts.GamePatches.EmpirePeacePatch.Obeys(empire, member) || member.isOpinionTowardsKingdomGood(core);
    }

    // 帝国里打着的家事：争位(藩王索取皇位、不奉诏、对立国王、清君侧、诸王之乱)、成员相攻、军阀割据之战算内战；
    // 叛军(叛乱、独立之战)打朝廷要占到帝国一成城才算(零星民变不算)
    private static readonly HashSet<EmpireWarType> Dynastic = new()
    {
        EmpireWarType.藩王索取皇位, EmpireWarType.不奉诏, EmpireWarType.对立国王, EmpireWarType.清君侧
    };
    private const float RebelShare = 0.1f;

    public static bool InCivilWar(Empire empire)
    {
        if (empire?.kingdoms_list == null) return false;
        int cities = empire.kingdoms_list.Where(Alive).Sum(member => member.cities.Count);
        var seen = new HashSet<long>();
        foreach (Kingdom member in empire.kingdoms_list)
        {
            if (!Alive(member)) continue;
            foreach (War war in member.getWars())
                if (war?.data != null && !war.hasEnded() && seen.Add(war.data.id) && CivilWar(war, empire, cities)) return true;
        }
        return false;
    }

    // 诸王之乱打了几年：还在打的争位之战里最久的一场；没有为 0
    public static float PrincesWarYears(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!Alive(core)) return 0f;
        float months = 0f;
        foreach (War war in core.getWars())
            if (war?.data != null && !war.hasEnded() && war.main_defender == core && war.GetOrCreate().war_label == "princes")
                months = UnityEngine.Mathf.Max(months, Date.getMonthsSince(war.data.created_time));
        return months / 12f;
    }

    // 这场仗是不是哪家定居帝国的内战(借兵用，见 NomadHire)
    public static bool IsCivilWar(War war)
    {
        if (war?.data == null || war.hasEnded()) return false;
        foreach (Empire empire in new[] { war.main_defender?.GetEmpire(), war.main_attacker?.GetEmpire() }.Distinct())
        {
            if (!Settled(empire)) continue;
            int cities = empire.kingdoms_list.Where(Alive).Sum(member => member.cities.Count);
            if (CivilWar(war, empire, cities)) return true;
        }
        return false;
    }

    private static bool CivilWar(War war, Empire empire, int cities)
    {
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (!Alive(attacker) || !Alive(defender)) return false;
        bool attackerIn = attacker.GetEmpire() == empire, defenderIn = defender.GetEmpire() == empire;
        if (attackerIn && defenderIn) return true;
        if (!defenderIn && !attackerIn) return false;
        if (Dynastic.Contains(war.GetEmpireWarType()) || war.GetOrCreate().war_label == "princes" || WarlordEraSystem.IsCivilWar(war))
            return true;
        if (!MusterSystem.IsRebellion(war)) return false;
        Kingdom rebel = defenderIn ? attacker : defender;
        int held = (defenderIn ? war.getAttackers() : war.getDefenders()).Where(Alive).Sum(kingdom => kingdom.cities.Count);
        return rebel.GetEmpire() != empire && held >= cities * RebelShare;
    }
}
