using EmpireCraft.Scripts.System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General.Game.extensions;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

public class TempFac_转周制 : TemporaryFaction
{
    public override TemporaryFaction Clone(FixedFaction faction)
    {
        var res = new TempFac_转周制();
        res.Init(faction);
        res.ShowAsPlot = ShowAsPlot;
        res.Hide = Hide;
        res.Active = Active;
        res.canBePushByLocal = canBePushByLocal;
        return res;
    }

    public override void Execute()
    {
        //转周制后分封子嗣与功臣
        LogService.LogInfo($"执行{this.type}");
        Empire empire = GetEmpire();
        var members = GetFaction().Members.ToList();
        // 分封的皇子连族谱里的虚拟族人一起算(纯净地图下皇子多不在地图上，以前一个也封不出去)：
        // 地图上的在前，虚拟族人(成年的)按长幼排在后面、不落成，真封到哪一国时才落成复核，不合格的当场并回人口、换下一位
        // (2026-12-01 第 5 期：以前按封国数先落成一批，封国之君本是宗室的用不上，都留在地图上)
        // 皇帝按人认(没有实体的皇帝照族谱数皇子，见 KingdomRulers)
        PersonView emperor = empire.EmperorPerson;
        var princes = new Queue<PersonView>((emperor.Body?.getChildren() ?? Enumerable.Empty<Actor>())
            .Where(child => child != null && !child.isRekt() && child.isAlive() && !child.IsRulerPerson()).Select(PersonView.Of)
            .Concat(KinRoster.Children(emperor.Identity, emperor.Body).Where(person => KinRoster.Available(person) && person.age >= KinRoster.AdultAge)
                .OrderBy(person => person.rank).Select(PersonView.Of)));
        foreach (Kingdom kingdom in empire.kingdoms_list)
        {
            kingdom.SetRegimeType(RegimeType.ZhouFeudalism);
            if (!kingdom.IsEmpire())
            {
                kingdom.LoadRegime();
                kingdom.GetRegime().SetAllowArmy(true);
                kingdom.GetRegime().SetAllowDiplomacy(false);
            }
            else
            {
                kingdom.LoadRegime();
                kingdom.GetRegime().SetAllowArmy(true);
                kingdom.GetRegime().SetAllowDiplomacy(true);
            }
            if (kingdom.IsEmpire()) continue;
            var flag1 = false;
            if (princes.Count > 0 &&
                (!kingdom.HasRulerPerson() || !SpecificClanManager.SameLineage(kingdom.RulerPerson().Identity?._specificClan, empire.EmpireSpecificClan)))
            {
                Actor child = NextPrince(princes);
                if (child != null)
                {
                    KingdomRulers.Appoint(kingdom, child);
                    child.setCity(kingdom.capital);
                    flag1 = true;
                }
            }
            if (!flag1)
            {
                if (members.Any())
                {
                    PersonView seated = kingdom.RulerPerson();
                    if (seated.Exists)
                    {
                        if (!members.Contains(seated.Id))
                        {
                            Actor a = World.world.units.get(members.First());
                            if (a != null)
                            {
                                KingdomRulers.Appoint(kingdom, a);
                                a.setCity(kingdom.capital); 
                                members.Remove(a.getID());
                            }
                        }
                    }
                    else
                    {
                        Actor a = World.world.units.get(members.First());
                        if (a != null)
                        {
                            KingdomRulers.Appoint(kingdom, a);
                            a.setCity(kingdom.capital); 
                            members.Remove(a.getID());
                        }
                        
                    } 
                }
            }
        }
        empire.data.centerOffice.Init(empire.CoreKingdom);
        empire.CoreKingdom.SystemChange();
        // 同样的道理：这条诉求直接把政体改成分封制，补记一下对应节点的施行状态，
        // 免得科技树跟实际政体对不上。
        InstitutionSystem.SyncEnactedNodeForRegime(empire, RegimeType.ZhouFeudalism);
        End();
    }

    // 轮到受封的皇子：地图上的还不是君主就用；虚拟族人这时落成复核(在世、成年)，不合格的当场并回人口、换下一位
    private static Actor NextPrince(Queue<PersonView> princes)
    {
        while (princes.Count > 0)
        {
            PersonView next = princes.Dequeue();
            if (next.Body != null)
            {
                if (!next.Body.isRekt() && next.Body.isAlive() && !next.Body.IsRulerPerson()) return next.Body;
                continue;
            }
            Actor child = PersonRef.Take(next.Identity, actor => actor.isAlive() && actor.isAdult(), out _);
            if (child != null) return child;
        }
        return null;
    }

    public override bool CheckCondition()
    {
        Empire empire = GetEmpire();
        if (empire.Mandate<70) return false;
        if (empire.CoreKingdom.GetSystemChangeYear() < 50)
        {
            return false;
        }
        if (empire.kingdoms_list.ToList().All(k => k.IsEmpire()||(k.GetKingdomType() == KingdomType.LvLing_jiedushi||k.GetKingdomType() == KingdomType.LvLing_kingdom||k.GetKingdomType() == KingdomType.LvLing_jimizhou)))
        {
            return true;
        }
        return false;
    }
}
