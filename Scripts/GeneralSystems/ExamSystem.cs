using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NCMS.Extensions;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;
public static class ExamSystem
{
    public enum ExamType
    {
        City, //乡试
        Province, //会试
        Empire, //殿试
        Office //官员晋级
    }
    // 个人经历：现代国家的科举就是公务员考试，记作"通过某级公务员考试"
    private static string PassedText(Actor actor, string level)
    {
        bool modern = actor?.kingdom?.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Modern;
        return LM.Get(modern ? $"personal_history_civil_exam_{level}_passed" : $"personal_history_exam_{level}_passed");
    }

    public static void startExam(ExamType type, NanoObject nano)
    {
        switch (type) 
        {
            case ExamType.City:
                cityExamPrepare(nano);
                break;
            case ExamType.Province:
                provinceExamPrepare(nano);
                break;
            case ExamType.Empire:
                empireExamPrepare(nano);
                break;
        }
    }
    public static void cityExamPrepare(NanoObject nano)
    {
        City city = (City)nano;
        Dictionary<Actor, double> MarksData = new Dictionary<Actor, double>();
        // 无小人模式：城里几乎没有平民实体，从人口里召集几位读书人赴考(识字人口越多、有藏书处的城越多)。
        // 考生只在数据里应考，不现造实体(2026-12-01 朝堂人物纯数据化第 3 期)：智力照同城同种族的人取样，
        // 与城里原有的人一起排名，中了举的才落成实体(CityPopulationSystem.RealizeScholar)，落第的照旧是背景人口
        var scholars = new List<(PopGroup group, double mark)>();
        if (CityPopulationSystem.AbstractPopulationEnabled)
        {
            int examinees = UnityEngine.Mathf.Clamp(1 + CityPopulationSystem.LiterateHouseholds(city) / 3 +
                                                    (city.hasBookSlots() ? 1 : 0), 1, 6);
            // 抽组不扣人口：同一组抽到的人数不超过它的背景人口(中举的才从里面落成)
            var drawn = new Dictionary<PopGroup, int>();
            for (int attempt = 0; attempt < examinees * 3 && scholars.Count < examinees; attempt++)
            {
                PopGroup group = CityPopulationSystem.DrawScholarGroup(city);
                if (group == null) break;
                drawn.TryGetValue(group, out int used);
                if (group.Background < used + 1) continue;
                drawn[group] = used + 1;
                scholars.Add((group, ScholarMark(city, group.species)));
            }
        }
        foreach(Actor actor in city.units.ToList())
        {
            double mark = 0;
            if (!actor.isAdult()) continue;
            if (actor.isOfficer()) continue;
            if (actor.isCityLeader()) continue;
            if (actor.isKing()) continue;
            if (actor.hasTrait("jingshi")) continue;
            if (actor.hasTrait("juren")) continue;
            if (actor.hasTrait("gongshi")) continue;
            // 只记中榜，不记每次赴考：屡试不第的考生每次都记一条，存档会膨胀到几百 MB
            mark = actor.startCityExam();
            if (mark > 0)
            {
                MarksData.Add(actor, mark);
            }
        }
        // 城里原有的人与数据考生一起按分排名
        var sorted = MarksData.Select(kv => (actor: kv.Key, group: (PopGroup)null, mark: kv.Value))
            .Concat(scholars.Where(scholar => scholar.mark > 0)
                .Select(scholar => (actor: (Actor)null, group: scholar.group, mark: scholar.mark)))
            .OrderByDescending(entry => entry.mark).ToList();
        int takeNum = 3;
        if (city.GetExamPassPersonIDs().Count()< takeNum)
        {
            takeNum -= city.GetExamPassPersonIDs().Count();
        } else
        {
            takeNum = 1;
        }
        int admitted = 0;
        foreach (var entry in sorted)
        {
            if (admitted >= takeNum) break;
            // 中举的数据考生这才落成实体；落成不了的名额照名次往下补
            Actor passed = entry.actor ?? CityPopulationSystem.RealizeScholar(city, entry.group);
            if (passed?.data == null) continue;
            admitted++;
            passed.addTrait("juren");
            passed.RecordPersonalHistory(PassedText(passed, "city"));
            OfficeIdentity identity = new OfficeIdentity
            {
                actor_id = passed.getID()
            };
            passed.SetIdentity(identity, true);
            identity.TotalPerformance += 100;
        }
    }

    // 数据考生的分(乡试按智力，同实体考生 startCityExam)：照同种族在世成年人里随机挑一位的分，上下浮一成五
    // (同一地方人的才智大致这个范围)。先看本城，再看本国；同种族的没有看随便哪个人的；全国都没有人的给保底分，
    // 免得整城无人中举(以前现造的考生总有智力)
    private const double ScholarFloorMark = 1d;

    private static double ScholarMark(City city, string species)
    {
        double basis = SampleMark(city.units, species);
        if (basis <= 0d && city.kingdom?.units != null) basis = SampleMark(city.kingdom.units, species);
        if (basis <= 0d) basis = ScholarFloorMark;
        return basis * UnityEngine.Random.Range(0.85f, 1.15f);
    }

    private static double SampleMark(IEnumerable<Actor> units, string species)
    {
        var same = new List<Actor>();
        var any = new List<Actor>();
        foreach (Actor actor in units)
        {
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult()) continue;
            any.Add(actor);
            if (actor.asset?.id == species) same.Add(actor);
        }
        List<Actor> pool = same.Count > 0 ? same : any;
        return pool.Count == 0 ? 0d : pool[UnityEngine.Random.Range(0, pool.Count)].startCityExam();
    }
    public static void provinceExamPrepare(NanoObject nano)
    {
        Kingdom province = (Kingdom)nano;
        Dictionary<Actor, double> MarksData = new Dictionary<Actor, double>();
        foreach(City city in province.cities)
        {
            foreach (Actor actor in city.units.FindAll(a => a != null && !a.isRekt() && a.hasTrait("juren")))
            {
                // 只记中榜，不记每次赴考：屡试不第的考生每次都记一条，存档会膨胀到几百 MB
                double mark = actor.startProvinceExam();
                MarksData[actor] = mark;
            }
        }
        var sorted = MarksData.OrderByDescending(kv => kv.Value).ToList();
        int takeNum = 1;
        if (sorted.Count() > takeNum)
        {
            sorted.Take(takeNum).ForEach(item =>
            {
                bool newlyPassed = !item.Key.hasTrait("gongshi");
                item.Key.addTrait("gongshi");
                if (newlyPassed)
                {
                    item.Key.RecordPersonalHistory(PassedText(item.Key, "province"));
                    GentrySystem.OnExamPassed(item.Key, false);
                }
                OfficeIdentity identity = EnsureExamIdentity(item.Key);
                identity.TotalPerformance += 200;
            });
        }
        else
        {
            sorted.ForEach(item =>
            {
                bool newlyPassed = !item.Key.hasTrait("gongshi");
                item.Key.addTrait("gongshi");
                if (newlyPassed)
                {
                    item.Key.RecordPersonalHistory(PassedText(item.Key, "province"));
                    GentrySystem.OnExamPassed(item.Key, false);
                }
                OfficeIdentity identity = EnsureExamIdentity(item.Key);
                identity.TotalPerformance += 200;
            });
        }

    }

    public static void empireExamPrepare(NanoObject nano)
    {
        Empire empire = (Empire)nano;
        Dictionary<Actor, double> MarksData = new Dictionary<Actor, double>();
        if (empire == null || empire.isRekt()) return;
        // 殿试及第者以当朝首辅为座主(见 PersonalTieSystem)
        Actor examiner = empire.GetCabinetLeader();
        foreach (Kingdom province in empire.kingdoms_hashset.Where(province => province != null && !province.isRekt()))
        {
            foreach (Actor actor in province.AllGongshi().Where(actor => actor != null && !actor.isRekt()))
            {
                if (!MarksData.TryGetValue(actor, out double m))
                {
                    // 只记中榜，不记每次赴考：屡试不第的考生每次都记一条，存档会膨胀到几百 MB
                    double mark = actor.startEmpireExam();
                    MarksData.Add(actor, mark);
                }
            }
        }
        var sorted = MarksData.OrderByDescending(kv => kv.Value).ToList();
        int takeNum = 1;
        if (sorted.Count() > takeNum)
        {
            sorted.Take(takeNum).ForEach(item => { 
                bool newlyPassed = !item.Key.hasTrait("jingshi");
                item.Key.addTrait("jingshi");
                if (newlyPassed)
                {
                    item.Key.RecordPersonalHistory(PassedText(item.Key, "empire"));
                    GentrySystem.OnExamPassed(item.Key, true);
                    if (examiner != null && examiner.isAlive() && examiner != item.Key)
                        PersonalTieSystem.MakePatron(item.Key, examiner, PersonalTieSystem.CauseExam);
                }
                OfficeIdentity identity = EnsureExamIdentity(item.Key);
                identity.TotalPerformance += 300;
            });
        }
        else
        {
            sorted.ForEach(item => {
                bool newlyPassed = !item.Key.hasTrait("jingshi");
                item.Key.addTrait("jingshi");
                if (newlyPassed)
                {
                    item.Key.RecordPersonalHistory(PassedText(item.Key, "empire"));
                    GentrySystem.OnExamPassed(item.Key, true);
                    if (examiner != null && examiner.isAlive() && examiner != item.Key)
                        PersonalTieSystem.MakePatron(item.Key, examiner, PersonalTieSystem.CauseExam);
                }
                OfficeIdentity identity = EnsureExamIdentity(item.Key);
                identity.TotalPerformance += 300;
            });
        }
    }

    private static OfficeIdentity EnsureExamIdentity(Actor actor)
    {
        OfficeIdentity identity = actor.GetIdentity();
        if (identity != null) return identity;
        identity = new OfficeIdentity { actor_id = actor.getID() };
        actor.SetIdentity(identity, true);
        return identity;
    }

    public static double startCityExam(this Actor actor) 
    {
        double mark = 0;
        //乡试
        ActorAbility ability = new ActorAbility(actor);
        mark = ability.intelligence;
        return mark;
    }

    public static double startProvinceExam(this Actor actor) 
    {
        double mark = 0;
        //会试
        ActorAbility ability = new ActorAbility(actor);
        mark = ability.intelligence + ability.diplomacy;
        return mark;
    }

    public static double startEmpireExam(this Actor actor) 
    {
        double mark = 0;
        //殿试
        ActorAbility ability = new ActorAbility(actor);
        mark = ability.intelligence + ability.diplomacy + ability.stewardship;
        return mark;
    }
}

public class ActorAbility
{
    public double intelligence;
    public double stewardship;
    public double diplomacy;
    public ActorAbility(Actor a)
    {
        diplomacy = a.stats["diplomacy"];
        stewardship = a.stats["stewardship"];
        intelligence = a.stats["intelligence"];
        //double warfare = a.stats["warfare"];
        //double mana = a.stats["mana"];
        //double stamina = a.stats["stamina"];
        //double skill_spell = a.stats["skill_spell"];
        //double skill_combat = a.stats["skill_combat"];
        //double range = a.stats["range"];
        //double damage = a.stats["damage"];
        //double scale = a.stats["scale"];
        //double offspring = a.stats["offspring"];
        //double mass = a.stats["mass"];
        //double throwing_range = a.stats["throwing_range"];
        //double lifespan = a.stats["lifespan"];
        //double mass_2 = a.stats["mass_2"];
        //double armor = a.stats["armor"];
        //double attack_speed = a.stats["attack_speed"];
    }
}
