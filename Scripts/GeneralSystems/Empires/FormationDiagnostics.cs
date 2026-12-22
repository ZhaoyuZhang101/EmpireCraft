using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 诊断(玩家反馈 2026-10-16"游牧不称帝，也不打仗")：每年给日志记几行，查是哪一关卡住了——
//   · [称帝诊断] 二十年以上没有帝国的文化：最强的独立王国卡在称帝的哪一关；
//   · [开战诊断] 整个文化二十年没有一个独立王国打过仗：最强的两家卡在"宣战"谋划(kingdom_declare_war，见 DiplomacySchemes)的哪一关。
// 只记录，不改任何东西
public static class FormationDiagnostics
{
    private const float QuietYears = 20f;

    // 只写日志，却是天下大势年结里最重的一步(挑开战对象要逐国量走不走得到)，分到多帧：一个文化的排名逐家量国力
    // (连同盟、共主、附庸，一段做满时限就停)，最强那家卡在哪一关、一家宣战门槛各算一段
    private static readonly YearlySlices Slices = new("天下大势·称帝诊断");
    // 还没做的；返回 true 的是这一件还没做完，留在队首下一段接着做
    private static readonly Queue<Func<bool>> Left = new();

    public static void Yearly()
    {
        if (World.world?.kingdoms == null || ModClass.EMPIRE_MANAGER == null) return;
        Slices.Start(Prepare, Step);
    }

    private static bool Independent(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && kingdom.HasRulerPerson() && !kingdom.IsEmpire() && !kingdom.IsInEmpire();

    private static void Prepare()
    {
        Left.Clear();
        foreach (var group in World.world.kingdoms.list.Where(Independent).GroupBy(kingdom => CultureService.GetRealmCulture(kingdom))
                     .Where(group => CultureService.IsValidCulture(group.Key)))
        {
            var ranking = new Ranking(group.Key, group.ToList());
            Left.Enqueue(() => Rank(ranking));
        }
    }

    private static bool Step()
    {
        if (Left.Count == 0) return false;
        bool more;
        try
        {
            more = Left.Peek()();
        }
        catch (Exception exception)
        {
            more = false;
            LogService.LogWarning($"[EmpireCraft][称帝诊断] 失败: {exception.Message}");
        }
        // 做着的这件新排进来的活都在它后面，队首还是它
        if (!more) Left.Dequeue();
        return Left.Count > 0;
    }

    // 一个文化的排名：独立王国逐家量国力
    private sealed class Ranking
    {
        public readonly string culture;
        public readonly List<Kingdom> kingdoms;
        public readonly Dictionary<Kingdom, double> power = new();
        public int next;

        public Ranking(string culture, List<Kingdom> kingdoms)
        {
            this.culture = culture;
            this.kingdoms = kingdoms;
        }
    }

    // 量一段，没量完返回 true；量完就排名、把要报的排进去
    private static bool Rank(Ranking ranking)
    {
        while (ranking.next < ranking.kingdoms.Count)
        {
            Kingdom kingdom = ranking.kingdoms[ranking.next++];
            if (Independent(kingdom)) ranking.power[kingdom] = EmpireFormationService.GetBlocPower(kingdom);
            if (ranking.next < ranking.kingdoms.Count && YearlySlices.StepDue()) return true;
        }
        Report(ranking);
        return false;
    }

    private static void Report(Ranking ranking)
    {
        string culture = ranking.culture;
        // 前几段里亡了、成了别国从属的不排；国力一样的照名单先后
        List<Kingdom> ranked = ranking.kingdoms.Where(kingdom => ranking.power.ContainsKey(kingdom) && Independent(kingdom))
            .OrderByDescending(kingdom => ranking.power[kingdom]).ToList();
        if (ranked.Count == 0) return;
        float noEmpire = EmpireFormationService.GetYearsWithoutEmpire(culture);
        if (noEmpire >= QuietYears && !HasEmpire(culture))
        {
            Kingdom best = ranked[0];
            Left.Enqueue(() =>
            {
                if (!Independent(best)) return false;
                LogService.LogInfo($"[EmpireCraft][称帝诊断] {culture} 无帝国 {noEmpire:0} 年，最强 {best.GetKingdomName()}" +
                                   $"(城{best.cities?.Count ?? 0} 人口{EmpireFormationService.Population(best)} 国库{best.GetMoney()})：" +
                                   EmpireFormationService.Diagnose(best));
                return false;
            });
        }
        if (ranked.Any(kingdom => kingdom.hasEnemies() || YearsSinceWar(kingdom) < QuietYears)) return;
        foreach (Kingdom kingdom in ranked.Take(2))
            Left.Enqueue(() =>
            {
                if (!Independent(kingdom)) return false;
                LogService.LogInfo($"[EmpireCraft][开战诊断] {culture} {kingdom.GetKingdomName()} {YearsSinceWar(kingdom):0} 年没打仗：" +
                                   WarGate(kingdom));
                return false;
            });
    }

    private static bool HasEmpire(string culture) => ModClass.EMPIRE_MANAGER.Any(empire =>
        empire != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom != null &&
        string.Equals(CultureService.GetRealmCulture(empire.CoreKingdom), culture, StringComparison.Ordinal));

    // 上次打仗至今几年；从没打过的按建国至今算
    private static float YearsSinceWar(Kingdom kingdom)
    {
        double last = kingdom.data.timestamp_last_war;
        return last >= 0d ? Date.getYearsSince(last) : kingdom.getAge();
    }

    // 独立王国的"宣战"谋划(DiplomacySchemes.DeclareWar；原版 new_war 已关)：门槛、要不要打(isWarNeeded)、找不找得到对象，
    // 都过了再看君主上回议事(决议天平)时这一项的结局
    private static string WarGate(Kingdom kingdom)
    {
        // 君主按人认(纯数据君主原版 king 是空的，见 KingdomRulers)
        PersonView person = kingdom.RulerPerson();
        Actor king = person.Body;
        PlotAsset war = Decisions.DecisionSystem.Def(EmpireCraft.Scripts.AI.DiplomacySchemes.DeclareWar);
        if (!person.Exists) return "没有君主";
        if (war == null) return "宣战谋划不存在";
        if (Decisions.Schemes.Busy(person)) return $"君主正忙别的谋划({Decisions.Schemes.Doing(person)})";
        // 无小人模式下不看君主本人的资望、武略与国家声望(见 DiplomacySchemes.RulerFit)
        if (!EmpireCraft.Scripts.AI.DiplomacySchemes.SkipsRulerGate(person))
        {
            int standing = Decisions.DecisionSystem.Standing(person);
            if (standing < EmpireCraft.Scripts.AI.DiplomacySchemes.WarStanding)
                return $"君主资望 {standing} 档 < {EmpireCraft.Scripts.AI.DiplomacySchemes.WarStanding}";
            if (kingdom.getRenown() < EmpireCraft.Scripts.AI.DiplomacySchemes.WarRealmRenown)
                return $"国家声望 {kingdom.getRenown()} < {EmpireCraft.Scripts.AI.DiplomacySchemes.WarRealmRenown}";
            if (person.Stat("warfare") < EmpireCraft.Scripts.AI.DiplomacySchemes.WarWarfare)
                return $"君主武略 {person.Stat("warfare")} < {EmpireCraft.Scripts.AI.DiplomacySchemes.WarWarfare}";
        }
        if (!war.isAllowedByWorldLaws()) return "世界法则关了外交";
        if (DiplomacyLaws.WarBlocked) return "世界法则禁止AI宣战";
        if (person.HasTrait("pacifist") || king != null && king.hasCulture() && king.culture.hasTrait("serenity_now")) return "君主或文化好和平";
        Kingdom target;
        CityPopulationSystem.EnterVanillaScale();
        try
        {
            if (!DiplomacyHelpers.isWarNeeded(kingdom))
            {
                int warriors = kingdom.countTotalWarriors();
                // 人口与 isWarNeeded 同一口径(古代每户 100 人，见 NoCommonersPatch.WarNeedPopulation)
                float people = CityPopulationSystem.AbstractPopulationEnabled
                    ? EmpireCraft.Scripts.GamePatches.NoCommonersPatch.WarNeedPopulation(kingdom)
                    : kingdom.getPopulationPeople();
                float possible = kingdom.getPopulationTotalPossible();
                return $"原版判定不需要打仗(兵{warriors}、人口{people:0}/{possible:0}、城{kingdom.countCities()}；" +
                       $"兵太少，或不到四城且没住满{BattleRules.Config.small_war_fill:P0})";
            }
            // 选对象前先看打不打得起(WarTargetPatch 打不起就不给对象)，免得记成"找不到开战对象"
            if (CorpsSystem.CannotFundWar(kingdom)) return "打不起仗(欠饷，或国库不到安全储备四分之一且连月亏损)";
            target = DiplomacyHelpers.getWarTarget(kingdom);
            if (target == null)
                return $"找不到开战对象(兵{kingdom.countTotalWarriors()}；对象要兵不比自己多、走得到、关系不好、上次停战已满年限)";
        }
        finally
        {
            CityPopulationSystem.ExitVanillaScale();
        }
        return $"条件都满足(对象 {target.GetKingdomName()})；" + LastCouncil(kingdom, person);
    }

    // 君主上回议事时宣战这一项的结局(本国的议事记录只留最近一回，可能是城主等别人的)
    private static string LastCouncil(Kingdom kingdom, PersonView king)
    {
        Decisions.DecisionSystem.Council council = Decisions.DecisionSystem.LastCouncilOf(kingdom);
        if (council == null) return "本国还没有议事记录";
        string when = $"{Date.getYearsSince(council.at):0} 年前";
        if (council.actor != king.Id) return $"本国最近一回议事是 {council.name}({when})，君主的没记下";
        foreach ((string def, float ratio, List<Decisions.ScaleWeight> _, string outcome) in council.options)
        {
            if (def != EmpireCraft.Scripts.AI.DiplomacySchemes.DeclareWar) continue;
            string result = outcome switch
            {
                "decision_outcome_started" => "已发起",
                "decision_outcome_unfit" => "验条件不合",
                "decision_outcome_cost" => "付不起花费",
                "decision_outcome_skipped" => "排在已发起的一项后面",
                _ => outcome
            };
            return $"君主上回议事({when})宣战读数 {ratio:0.00}，{result}";
        }
        return $"君主上回议事({when})宣战没上候选(读数不够或门槛不过)";
    }
}
