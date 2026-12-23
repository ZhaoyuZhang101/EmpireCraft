using System;
using System.Collections.Generic;
using System.Linq;
using ai.behaviours;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.AI.EmpireAI;
public class EmpireCraftEmpireBehCheckInnerOffice: GameAIEmpireBase
{
    public override Type OriginalBeh => GetType();
    public override BehResult execute(Kingdom pKingdom)
    {
        pKingdom.CheckEmpire();
        if (!pKingdom.IsEmpire()) return BehResult.Continue;
        Empire empire = pKingdom.GetEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived()) return BehResult.Continue;
        // 义帝的朝廷不设百官(见 RighteousEmperor)
        if (EmpireCraft.Scripts.GeneralSystems.RighteousEmperor.Active(empire)) return BehResult.Continue;
        if (empire.data.centerOffice == null)
        {
            var core = empire.CoreKingdom;
            if (core == null) return BehResult.Continue;
            empire.data.centerOffice = new CenterOffice();
            empire.data.centerOffice.Init(core);
        }
        SelectOfficer(empire);
        StartCalcOfficePerformance(empire);
        CheckOfficePower(empire);
        return base.execute(pKingdom);
    }

    public void CheckOfficePower(Empire empire)
    {
        if (empire == null || empire.isRekt() || empire.IsArchived()) return;
        var center = empire.data.centerOffice;
        if (center == null) return;
        empire.data.additions = new EmpireAddition();
        var offices = center.GetAllOffices(empire);
        if (offices == null) return;
        offices.Shuffle();
        for (int i = 0; i < offices.Count; i++)
        {
            offices[i]?.DetectPower(empire);
        }
    }
    private void StartCalcOfficePerformance(Empire pEmpire)
    {
        if (pEmpire == null || pEmpire.isRekt() || pEmpire.IsArchived()) return;
        var center = pEmpire.data.centerOffice;
        if (center == null) return;
        if (pEmpire.IsNeedToOfficeExam() && GeneralSystems.PureMapMode.Enabled)
        {
            pEmpire.AddRenown(-(int)(pEmpire.CoreKingdom.getRenown() * 0.07));
            CalcPerformanceByPerson(pEmpire, center);
            pEmpire.data.last_office_exam_timestamp = World.world.getCurWorldTime();
        }
        else if (pEmpire.IsNeedToOfficeExam())
        {
            pEmpire.AddRenown(-(int)(pEmpire.CoreKingdom.getRenown() * 0.07));

            Dictionary<Actor, double> pData = new Dictionary<Actor, double>();
            List<Actor> officers = center.GetAllOfficers(pEmpire);
            if (officers.Count > 0)
            {
                double sumPerformance = 0;
                double sumSquares = 0;
                foreach (Actor actor in officers)
                {
                    OfficeIdentity identity = actor.GetIdentity();
                    if (identity == null) continue;
                    if (identity.performanceEvents == null) continue;
                    (PerformanceEvent pEvent, double pValue) performance = identity.performanceEvents.TriggerEvent(actor);
                    actor.editRenown(ActorExtension.CalculateAnnualInfluenceGain(performance.pValue));
                    //记录事件
                    pData[actor] = performance.pValue;
                    identity.TotalPerformance += performance.pValue;
                    sumPerformance += performance.pValue;
                    sumSquares += performance.pValue * performance.pValue;
                    // LogService.LogInfo($"{actor.name}{performance.pEvent.is_good}{performance.pEvent.eventType}绩效增加{performance.pValue},当前绩效{actor.GetIdentity().TotalPerformance}");
                    actor.ResetPerformance();
                }
                if (pData.Count > 0)
                {
                    double averagePerformance = sumPerformance / pData.Count;
                    double variancePerformance = (sumSquares / pData.Count) - averagePerformance * averagePerformance;
                    if (variancePerformance < 0)
                    {
                        variancePerformance = 0;
                    }
                    double standardDeviationPerformance = Math.Sqrt(variancePerformance); // 计算标准方差
                    foreach (var item in pData)
                    {
                        Actor actor = item.Key;
                        double mark = item.Value;
                        if (mark >= averagePerformance + standardDeviationPerformance)
                        {
                            actor.AddOfficeExamLevel(EmpireExamLevel.HD);
                        }
                        else if (mark >= averagePerformance)
                        {
                            actor.AddOfficeExamLevel(EmpireExamLevel.CR);
                        }
                        else if (mark >= averagePerformance - standardDeviationPerformance)
                        {
                            actor.AddOfficeExamLevel(EmpireExamLevel.P);
                        }
                        else
                        {
                            actor.AddOfficeExamLevel(EmpireExamLevel.F);
                        }
                    }
                }
            }
            pEmpire.data.last_office_exam_timestamp = World.world.getCurWorldTime();
        }
    }

    // 纯净地图的年终考评(2026-12-01 朝堂人物纯数据化第 7 期)：名单是地图上的官员加官职表里任上的纯数据官员(GetAllHolders)，
    // 规矩同上——各人掷一件政绩事件、政绩折名望、记入总政绩、本年政绩归 50，再按全体的均值与标准差定等第(定等第后官阶照政绩升降)
    private static void CalcPerformanceByPerson(Empire pEmpire, CenterOffice center)
    {
        var marks = new List<(GeneralSystems.PersonView person, double mark)>();
        double sumPerformance = 0;
        double sumSquares = 0;
        foreach (GeneralSystems.PersonView person in center.GetAllHolders(pEmpire))
        {
            OfficeIdentity identity = person.GetIdentity();
            // 没有实体的在任官员：绩效事件没备上的(旧档)按人补上(同 actor.GetIdentity 给在任者补的那份)
            if (identity != null && identity.performanceEvents == null && person.Body == null && identity.HasOffice())
            {
                identity.performanceEvents = new PerformanceEvents();
                identity.performanceEvents.init(person);
            }
            if (identity?.performanceEvents == null) continue;
            (PerformanceEvent pEvent, double pValue) performance = person.Body != null
                ? identity.performanceEvents.TriggerEvent(person.Body)
                : identity.performanceEvents.TriggerEvent(person);
            person.AddRenown(ActorExtension.CalculateAnnualInfluenceGain(performance.pValue));
            marks.Add((person, performance.pValue));
            identity.TotalPerformance += performance.pValue;
            sumPerformance += performance.pValue;
            sumSquares += performance.pValue * performance.pValue;
            identity.OfficePerformance = 50;
        }
        if (marks.Count == 0) return;
        double averagePerformance = sumPerformance / marks.Count;
        double standardDeviationPerformance = Math.Sqrt(Math.Max(0d, sumSquares / marks.Count - averagePerformance * averagePerformance));
        foreach ((GeneralSystems.PersonView person, double mark) in marks)
        {
            EmpireExamLevel level = mark >= averagePerformance + standardDeviationPerformance ? EmpireExamLevel.HD
                : mark >= averagePerformance ? EmpireExamLevel.CR
                : mark >= averagePerformance - standardDeviationPerformance ? EmpireExamLevel.P
                : EmpireExamLevel.F;
            OfficePeople.AddExamLevel(person, level);
        }
    }
    //三省六部官员选拔机制
    public void SelectOfficer(Empire pEmpire)
    {
        if (pEmpire == null || pEmpire.isRekt() || pEmpire.IsArchived()) return;
        var coreKingdom = pEmpire.CoreKingdom;
        if (coreKingdom == null) return;
        var center = pEmpire.data.centerOffice;
        if (center == null) return;
        // 皇帝按人认：君主改纯数据后皇帝多半没有实体(Empire.Emperor 为空)，后宫照样要选、不能当成没有皇帝清空
        GeneralSystems.PersonView emperor = pEmpire.EmperorPerson;
        // 责任政府下由执政联盟任命的官职(见 ParliamentSystem.AssignMinisters)不再按任期轮换
        bool partyCabinet = GeneralSystems.ParliamentSystem.PartyAppointsMinisters(pEmpire);
        if (partyCabinet && center.CoreOffices.Concat(center.Divisions)
                .Where(id => GeneralSystems.ParliamentSystem.PartyAppointsOffice(pEmpire, id))
                .Any(id => OfficeManager.Offices.TryGetValue(id, out OfficeObject office) && office.GetActor() == null &&
                           !office.GetHolder().Virtual))
            GeneralSystems.ParliamentSystem.FillVacantMinistries(pEmpire);
        foreach (var core in center.CoreOffices)
        {
            if (GeneralSystems.ParliamentSystem.PartyAppointsOffice(pEmpire, core)) continue;
            if (OfficeManager.Offices.TryGetValue(core, out var value))
            {
                int onTime = value.GetOnTime();
                if (onTime < 0 || onTime > 3 &&
                    !GeneralSystems.ParliamentSystem.IsCareerCivilServiceOffice(pEmpire, core))
                {
                    value.Select(coreKingdom);
                }
            }
        }
        foreach (var division in center.Divisions)
        {
            if (GeneralSystems.ParliamentSystem.PartyAppointsOffice(pEmpire, division)) continue;
            if (OfficeManager.Offices.TryGetValue(division, out var value))
            {
                int onTime = value.GetOnTime();
                if (onTime < 0 || onTime > 3 &&
                    !GeneralSystems.ParliamentSystem.IsCareerCivilServiceOffice(pEmpire, division))
                {
                    value.Select(coreKingdom);
                }
            }
        }
        foreach (var harem in center.Harems)
        {
            if (OfficeManager.Offices.TryGetValue(harem, out var value))
            {
                // 世界法则中途关了后宫：在位妃嫔出缺(皇后是正妻，不动)，Select 关着法则时不会换人(2026-12-08 用户：世界法则不生效)
                if (!OfficeSelector.HaremAllowed)
                {
                    if (value.officeType != 13 && value.GetHolder().Exists) value.RemoveActor();
                    continue;
                }
                if (emperor.Alive)
                {
                    // 不是当今皇帝后妃的(先帝的后妃、男女不合的)先出缺，下面就给他另选
                    GeneralSystems.PersonView sitting = value.GetHolder();
                    if (sitting.Exists && !OfficeSelector.BelongsInHarem(sitting, emperor)) value.RemoveActor();
                    Actor emperorBody = emperor.Body;
                    if (value.officeType == 13)
                    {
                        // 纯净地图：皇后是皇帝族谱上没有实体的正室(纯数据)也算在位
                        bool empressSeated = emperorBody != null && emperorBody.hasLover() && value.GetActor() == emperorBody.lover;
                        if (!empressSeated && !VirtualEmpress(value, emperor))
                        {
                            value.Select(coreKingdom);
                        }
                    }
                    else
                    {
                        var actor = value.GetActor();
                        int onTime = value.GetOnTime();
                        // 纯数据的妃嫔(纯净地图)按族谱的岁数
                        GeneralSystems.PersonView data = actor == null ? value.GetHolder() : default;
                        if (onTime < 0 || (actor != null && actor.age > OfficeSelector.ConsortSeatAge) || (data.Virtual && data.Age > OfficeSelector.ConsortSeatAge))
                        {
                            value.Select(coreKingdom);
                        }
                    }
                }
                else
                {
                    value.RemoveActor();
                }
            }
        }
    }

    // 后位上是皇帝族谱上的正室，她没有实体(纯净地图下纯数据的皇后，见 OfficeSelector.HaremPerson)
    // 皇帝自己没有实体时(君主改纯数据)皇后有没有实体都按族谱上的正室认
    private static bool VirtualEmpress(OfficeObject office, GeneralSystems.PersonView emperor)
    {
        GeneralSystems.PersonView holder = office.GetHolder();
        if (holder.Identity == null || !holder.Alive) return false;
        if (!holder.Virtual && emperor.Body != null) return false;
        PersonalClanIdentity self = emperor.Body != null ? emperor.Body.GetPersonalIdentity() : emperor.Identity;
        return self != null && self.hasLover() && self.lover.identity == holder.Identity.id;
    }
}
