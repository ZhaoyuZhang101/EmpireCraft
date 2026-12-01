using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using NCMS.Extensions;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

public class TempFac_索取皇位 : TemporaryFaction
{
    public override TemporaryFaction Clone(FixedFaction faction)
    {
        var res = new TempFac_索取皇位();
        res.Init(faction);
        res.ShowAsPlot = ShowAsPlot;
        res.Hide = Hide;
        res.Active = Active;
        res.canBePushByLocal = canBePushByLocal;
        return res;
    }
    public override void Init(FixedFaction faction)
    {
        base.Init(faction);
        base.Hide = true;
    }

    public override void Execute()
    {
        Empire constitutionalEmpire = GetEmpire();
        if (ConstitutionalSuccessionSystem.ThroneBound(constitutionalEmpire))
        {
            ConstitutionalSuccessionSystem.TryHandleVacancy(constitutionalEmpire.CoreKingdom);
            End();
            return;
        }
        LogService.LogInfo($"执行{this.type}");
        var target = GetActorTarget();
        Actor newEmperor = null;
        if (target != null)
        {
            var empire = GetEmpire();
            // 帝国或核心王国可能刚被革命、叛乱抹掉
            if (empire?.CoreKingdom == null || !empire.CoreKingdom.isAlive())
            {
                End();
                return;
            }
            if (empire.Mandate >= 70)
            {
                if (empire.EmpireSpecificClan != null)
                {
                    var kingCandidate = empire.EmpireSpecificClan.all_valid_members.FindAll(v=>v._actor?.isKing() == true);
                    var normalCandidate = empire.EmpireSpecificClan.all_valid_members.FindAll(v=>v._actor?.isKing() != true);
                    if (kingCandidate.Count > 0)
                    {
                        newEmperor = kingCandidate.OrderByDescending(k=>k._actor.kingdom.countTotalWarriors()).FirstOrDefault()?._actor;
                        if (newEmperor != null) TranslateHelper.LogMinisterSelectEmpire(empire, newEmperor.GetOffice(), newEmperor.kingdom, newEmperor);
                        
                    }
                    if (newEmperor == null)
                    {
                        if (normalCandidate.Count > 0)
                        {
                            // 宗室按族谱排先后，列候选不落成：荣衔高的在前(没有实体的按并回人口时留下的官身算，见 PersonExtras)，
                            // 同等的地图上的在前、虚拟族人年长的在前(只算成年的)；这就即位，排头的是虚拟族人才落成他一位，
                            // 落成后复核不过的当场并回人口、换下一位(以前虚拟族人一律排 999，排在前头的随便哪一个都会被落成，落成后也不复核)
                            newEmperor = KinRoster.RealizeFirst(normalCandidate
                                    .Where(person => KinRoster.OnMap(person) || KinRoster.Virtual(person) && person.age >= KinRoster.AdultAge)
                                    .OrderBy(HonoraryRank)
                                    .ThenBy(person => KinRoster.Virtual(person) ? 1 : 0)
                                    .ThenBy(person => KinRoster.Virtual(person) ? -person.age : 0),
                                actor => actor.isAlive() && !actor.isKing(), 2);
                            if (newEmperor != null) TranslateHelper.LogMinisterSelectEmpire(empire, newEmperor.GetOffice(), null, newEmperor);
                        }
                    }

                    if (newEmperor != null)
                    {
                        empire.CoreKingdom.GetOffice().meta_object = empire.CoreKingdom;
                        empire.CoreKingdom.GetOffice().SetActor(newEmperor);
                        End();
                        return;
                    }
                }
            }
            // 周制春秋战国：天子绝嗣由朝廷另立新王，不让诸侯群起合攻王畿(春秋不得攻王畿；战国取周而代之另有规则，见 ZhouEraSystem)
            else if (empire.Mandate >= 30 && !EmpireCraft.Scripts.GeneralSystems.ZhouEraSystem.RoyalReclaimBlocked(empire) &&
                     (empire.CoreKingdom.GetRegime()?.type == RegimeType.LvLing || empire.CoreKingdom.GetRegime()?.type == RegimeType.ZhouFeudalism))
            {
                War war = null;
                // StartLocalRebelling 会改动帝国成员，先拷一份
                foreach (var kingdom in empire.kingdoms_list.ToList())
                {
                    if (kingdom == null || !kingdom.isAlive() || kingdom == empire.CoreKingdom) continue;
                    if (!kingdom.StartLocalRebelling(EmpireWarType.藩王索取皇位)) continue;
                    if (war == null)
                    {
                        war = DiplomacyHelpers.diplomacy.startWar(kingdom, empire.CoreKingdom, WarTypeLibrary.normal);
                        war?.SetEmpireWarType(EmpireWarType.藩王索取皇位);
                    }
                    else
                    {
                        war.joinAttackers(kingdom);
                    }
                }

                if (war != null)
                {
                    // 两家以上藩王一同起兵：诸王之乱(只作标签，见 WarCatalog)
                    if (war._list_attackers.Count >= 2) war.GetOrCreate().war_label = "princes";
                    End();
                    return;
                }
            }
            empire.CoreKingdom.GetOffice().meta_object = empire.CoreKingdom;
            empire.CoreKingdom.GetOffice().SetActor(target);
            if (empire.Mandate<30)
            {
                War war = null;
                foreach (var kingdom in empire.kingdoms_hashset.ToList())
                {
                    if (kingdom == null || !kingdom.isAlive() || kingdom.IsEmpire()) continue;
                    if (kingdom?.king?.GetFaction()==target.GetFaction() && war == null) continue;
                    if (war == null)
                    {
                        war = DiplomacyHelpers.wars.newWar(kingdom, empire.CoreKingdom, WarTypeLibrary.normal);
                        war?.SetEmpireWarType(EmpireWarType.清君侧);
                    }
                    else
                    {
                        if (kingdom?.king?.GetFaction() == target.GetFaction())
                        {
                            war.joinDefenders(kingdom);
                        }
                        else
                        {
                            war.joinAttackers(kingdom);
                        }
                    }
                }
            }
        }
        End();
    }
    // 荣衔先后(小的在前)：地图上的看官身；虚拟族人看并回人口时留下的精简官身(见 PersonExtras.Slim)；没有的排 999
    private static int HonoraryRank(PersonalClanIdentity person) =>
        KinRoster.OnMap(person) ? person._actor.GetIdentity()?.honoraryOfficial ?? 999
            : PersonExtras.Get(person.actor_id)?.officeIdentity?.honoraryOfficial ?? 999;

    public override bool CheckContinue()
    {
        Empire empire = GetEmpire();
        if (ConstitutionalSuccessionSystem.ThroneBound(empire)) return false;
        return empire?.Emperor == null;
    }
    public override bool CheckCondition()
    {
        Empire empire = GetEmpire();
        if (ConstitutionalSuccessionSystem.ThroneBound(empire)) return false;
        if (empire != null)
        {
            if (empire.getWars().Any(w=>w.GetEmpireWarType()== EmpireWarType.藩王索取皇位)) return false;
            if (!empire.CoreKingdom.GetRegime().has_cabinet)
            {
                if (!empire.HasEmperor()&&!empire.CoreKingdom.HasHeir())
                {
                    var leader = empire.CoreKingdom?.GetRegime()?.GetDominateFaction()?.GetLeader();
                    if (empire.CoreKingdom.GetRegime().type == RegimeType.Feudalism)
                    {
                        var id = empire.CoreKingdom?.GetRegime()?.GetDominateFaction()?.Members?.Take(3)
                            .FirstOrDefault()??-1L;
                        leader = World.world.units.get(id);
                    }
                    
                    if (leader != null)
                    {
                        SetActorTarget(leader);
                        return true;
                    }
                }
            }
            else
            {
                if (!empire.HasEmperor()&&!empire.CoreKingdom.HasHeir())
                {
                    var target = empire.CoreKingdom?.GetRegime()?.type== RegimeType.Feudalism?empire.CoreKingdom?.GetRegime()?.GetDominateFaction()?.GetLeader():GeneralSystems.ParliamentSystem.GetHeadOfGovernment(empire);
                    if (target == null) return false;
                    if (target.GetFaction() == empire.CoreKingdom?.GetRegime()?.GetDominateFaction())
                    {
                        SetActorTarget(target);
                        return true;
                    }
                }
            }
        }
        return false;
    }
}
