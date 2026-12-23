using System;
using System.Collections.Generic;
using System.Linq;
using ai.behaviours;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.AI.EmpireAI;

public class EmpireCraftEmpireBehCheckCabinet : GameAIEmpireBase
{
    public override Type OriginalBeh => GetType();
    
    public override BehResult execute(Kingdom pKingdom)
    {
        if (pKingdom?.data == null || pKingdom.isRekt()) return BehResult.Continue;
        pKingdom.CheckEmpire();
        if (!pKingdom.IsEmpire()) return BehResult.Continue;
        Empire empire = pKingdom.GetEmpire();
        // 义帝的朝廷没有朝堂派系、内阁(见 RighteousEmperor)
        if (EmpireCraft.Scripts.GeneralSystems.RighteousEmperor.Active(empire)) return BehResult.Continue;
        Regime regime = empire?.CoreKingdom?.GetRegime();
        if (regime == null) return BehResult.Continue;
        List<FixedFaction> factions = regime.GetPlayerFactions();
        foreach (var ff in factions)
        {
            ff.FixMissedTemporaryFactions();
            ff.Update();
        }
        pKingdom.ApplyAnnualFactionLeaderGrowth(factions);
        bool parliament = ParliamentSystem.HasParliament(empire);
        // 议会召开后普通内阁撤销，由议会与总理大臣取代；选帝侯团性质的内阁(如西方封建)照常维护
        if (parliament && !ParliamentSystem.KeepsCabinet(empire))
        {
            ParliamentSystem.RetireCabinet(empire);
        }
        else switch (regime.type)
        {
            case RegimeType.LvLing:
                if (CourtSystem.Applies(empire)) CourtSystem.MaintainCabinet(empire);
                else SetCabinetForLvLing(empire);
                break;
            case RegimeType.Feudalism:
                SetCabinetForFeudalism(empire);
                break;
            case RegimeType.ZhouFeudalism:
                break;
            case RegimeType.Republic:
                break;
            case RegimeType.Arabic:
                break;
            case RegimeType.ClassicalRepublic:
                // 施行「元老院」后维护元老名单(执政官出缺时按派系投票)
                SenateSystem.Maintain(empire);
                break;
            case RegimeType.Bakufu:
                // 幕府的三席(老中)：同律令按主导派系维护(以前没有这一支，每次都抛异常)
                SetCabinetForLvLing(empire);
                break;
            case RegimeType.YouMu:
            case RegimeType.Modern:
            case RegimeType.Origin:
            case RegimeType.HuaxiaOrigin:
                break;
            default:
                // 新政体没登记内阁规则：不维护，不抛异常
                break;
        }

        if (parliament)
        {
            empire.Additions.cabinet_acc = ParliamentSystem.HasWorkingMajority(empire)
                ? InstitutionDefinitionRegistry.Global.constitution.government_majority_acceleration
                : 0;
        }
        else if (regime.has_cabinet)
        {
            // 朝堂模式下施行速度由 CourtSystem.ProgressMultiplier 按阁臣支持度算
            empire.Additions.cabinet_acc = CourtSystem.Applies(empire) ? 0 : IsCabinetControlEmpire(pKingdom) ? 30 : 0;
        }
        return base.execute(pKingdom);
    }

    public static bool IsCabinetControlEmpire(Kingdom pKingdom)
    {
        //todo: 派系完全控制内閣
        Regime regime = pKingdom?.GetRegime();
        Empire empire = pKingdom?.GetEmpire();
        if (regime == null || empire == null) return false;
        if (ParliamentSystem.HasParliament(empire)) return ParliamentSystem.HasWorkingMajority(empire);
        var dominate = regime.GetDominateFaction();
        // 阁员按人认(纯净地图下多半没有实体，见 Empire.GetCabinetPeople)
        List<PersonView> members = empire.GetCabinetPeople();
        return members.All(m => CourtSystem.FactionOf(empire, m)?.GetID() == dominate?.GetID());
    }

    // 主导派系的人入阁(朝堂博弈不适用时：幕府三席、旧式律令)。派系成员按人物编号取人，纯净地图下没有实体的也能入阁
    public void SetCabinetForLvLing(Empire empire)
    {
        Regime regime = empire.CoreKingdom.GetRegime();
        var dominateFaction = regime.GetDominateFaction();
        if (dominateFaction==null) return;
        if (dominateFaction.Members.Count<=0) return;
        // —— 1) 计算内阁规模：0~15 → 1~5 ——
        int S = empire.EmperorPerson.Stat("stewardship");        // 组织能力(皇帝按人认，没有实体的读人物表)
        if (S < 3) S = 0; if (S > 15) S = 15;      // 手动 clamp
        int cabinetSize = 1 + (S * regime.cabinet_number-1) / 15;        // 线性映射到 1..5，最多 5 个

        PersonView cabinetLeader = dominateFaction.Members.ToList()
            .Select(id => PersonView.Of(id, -1L))
            .Where(person => CourtSystem.Present(person) && person.GetIdentity() != null && !OfficeSelector.InnerPalace(person))
            .OrderByDescending(person => FactionPeople.Preferred(person, empire.CoreKingdom))
            .ThenByDescending(person => person.GetIdentity()?.TotalPerformance ?? double.MinValue)
            .FirstOrDefault();
        if (cabinetLeader.Alive && cabinetLeader.Id != empire.GetCabinetLeaderPerson().Id)
        {
            empire.SetCabinetLeader(cabinetLeader);
        }

        if (empire.data.CabinetMembers.Count > cabinetSize)
        {
            empire.RemoveCabinetMember(empire.data.CabinetMembers.Last());
        }
        else if  (empire.data.CabinetMembers.Count < cabinetSize)
        {
            PersonView newFactionMember = regime.GetPlayerFactions()
                .Where(faction => faction?.Members != null)
                .SelectMany(faction => faction.Members.ToList())
                .Select(id => PersonView.Of(id, -1L))
                .Where(person => CourtSystem.Present(person) && person.GetIdentity() != null && !OfficeSelector.InnerPalace(person) &&
                                 !empire.data.CabinetMembers.Contains(person.Id))
                .OrderByDescending(person => FactionPeople.Preferred(person, empire.CoreKingdom))
                .ThenByDescending(person => person.GetIdentity()?.TotalPerformance ?? double.MinValue)
                .FirstOrDefault();
            if (newFactionMember.Alive) empire.AddCabinetMember(newFactionMember);
        }

    }

    public void SetCabinetForFeudalism(Empire empire)
    {
        if (empire?.data == null || empire.kingdoms_list == null) return;
        List<long> previousElectors = empire.data.CabinetMembers?.ToList() ?? new List<long>();
        long previousChiefElector = previousElectors.FirstOrDefault(id => id > 0);
        List<long> religionLeaderList = new();
        List<Kingdom> activeKingdoms = empire.kingdoms_list
            .Where(k => k?.data != null && !k.isRekt())
            .ToList();
        // 被帝国禁令放逐的、自由城市、主教领不占世俗选帝侯席位(主教领占教会席位，见下)；
        // 有帝国议会的帝国，世俗四席绑定领国、可授可夺(见 HolyRomanSystem.Electors)，不再每次按兵力重排
        List<long> normalKingList = HolyRomanSystem.HasDiet(empire)
            ? HolyRomanSystem.SecularElectorKings(empire)
            // 国君按人认、席位记人物编号(=单位编号)；君主改纯数据后没有实体的国君也占席、照样投票
            : activeKingdoms.FindAll(k => k.RulerPerson().Id > 0 && !k.IsEmpire()
                    && k.GetRegime()?.GetReligionLevel() != ReligionLevel.High && !HolyRomanSystem.IsBanned(k) &&
                    HolyRomanSystem.Estate(k) == HolyRomanSystem.EstateNone)
                .OrderByDescending(k => k.countTotalWarriors()).Select(k => k.RulerPerson().Id).Take(4).ToList();
        // 教会席位：主教领的主教优先(见 HolyRomanSystem.ChurchElectors)
        religionLeaderList.AddRange(HolyRomanSystem.ChurchElectors(empire));
        if (empire.Religion != null && !empire.Religion.isRekt())
        {
            foreach (var kingdom in activeKingdoms)
            {
                if (kingdom.IsEmpire()) continue;
                var regime = kingdom.GetRegime();
                if (regime == null || regime.GetReligionLevel() != ReligionLevel.High) continue;
                if (religionLeaderList.Count >= 3) continue;
                var religionAreas = kingdom.cities
                    .Where(c => c?.data != null && !c.isRekt())
                    .OrderByDescending(c => c.countWarriors());
                // 城主按人收(纯净地图下城主多是纯数据人，见 CityLeaders)：选帝侯会选、帝国议会、席位授夺都已按人算票
                // (见 HolyRomanSystem.ElectorPrinces)，没有实体的城主照样列席投票
                religionLeaderList.AddRange(from area in religionAreas
                    let leader = area.LeaderPerson()
                    where leader.Alive && leader.Id > 0
                    select leader.Id);
            }
        }
        religionLeaderList = religionLeaderList.Distinct().Take(3).ToList();
        while (religionLeaderList.Count < 3)
        {
            religionLeaderList.Add(-1L);
        }

        while (normalKingList.Count < 4)
        {
            normalKingList.Add(-1L);
        }
        religionLeaderList.AddRange(normalKingList);
        empire.data.CabinetMembers = religionLeaderList;

        // 生平按人记(教会席位的城主可以没有实体)
        foreach (long electorId in religionLeaderList.Where(id => id > 0 && !previousElectors.Contains(id)))
        {
            PersonView.Of(electorId, -1L).Note(LM.Get("personal_history_became_elector"));
        }

        long chiefElector = religionLeaderList.FirstOrDefault(id => id > 0);
        if (chiefElector > 0 && chiefElector != previousChiefElector)
        {
            PersonView.Of(chiefElector, -1L).Note(LM.Get("personal_history_became_chief_elector"));
        }
    }
}
