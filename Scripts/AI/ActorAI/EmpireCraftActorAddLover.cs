using EmpireCraft.Scripts.GeneralSystems;
using System;
using ai.behaviours;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.AI.ActorAI;

public class EmpireCraftActorAddLover:GameAIActorBase
{
    public override Type OriginalBeh => GetType();

    public override BehResult execute(Actor pActor)
    {
        // 世界法则关了后宫：不纳妾、不与妾室生子(2026-12-08 用户：世界法则不生效)
        if (!OfficeSelector.HaremAllowed) return BehResult.Continue;
        // 纯净地图(2026-12-03 7.6 收尾)：纳妾生育只走族谱(见 RoyalHouseSystem)，不按落成着的实体纳妾、与实体妃嫔生子
        // 古战接管的国照旧(君主还是原版实体)
        if (PureMapMode.Enabled && !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pActor)) return BehResult.Continue;
        if (!pActor.isUnitFitToRule()) return BehResult.Continue;
        // 原版几岁就算成年：到了生养的年纪才纳妾、娶妻(见 RealisticAgeSystem.MinParentAge)
        if (!pActor.isAdult() || !GeneralSystems.RealisticAgeSystem.OldEnoughToParent(pActor)) return BehResult.Continue;
        if (!pActor.hasKingdom()) return BehResult.Continue;
        if (pActor.IsEmperorPerson()) return BehResult.Continue;
        var culture = pActor.culture;
        if (culture==null) return BehResult.Continue;
        if (!culture.hasTrait("patriarchy")&&!culture.hasTrait("matriarchy")) return BehResult.Continue;
        var loverSex = culture.hasTrait("patriarchy") ? ActorSex.Female : ActorSex.Male;
        // 父系只有男子纳妾，母系只有女子纳妾(以前不看本人，母系文化的男子会纳男妾，日后称帝带进后宫)
        if (pActor.data.sex == loverSex) return BehResult.Continue;
        var identity = pActor.GetPersonalIdentity();
        if ( identity == null) return BehResult.Continue;
        if (pActor.age>70) return BehResult.Continue;
        var cus = identity.concubines;
        if (cus.Count > 0)
        {
            cus.ForEach(c =>
            {
                var id = c.identity;
                var cIdentity = SpecificClanManager.getPerson(id);
                var cActor = cIdentity._actor;
                if (cActor != null)
                {
                    if (GeneralSystems.RealisticAgeSystem.OldEnoughToParent(cActor) &&
                        OverallHelperFunc.HasChangeToGiveBirth(cActor, pActor)&&cActor.IsNeedToGiveBirth()&&
                        EmpireCraft.Scripts.GeneralSystems.RoyalHouseSystem.CanBirth(pActor))
                    {
                        BabyMaker.makeBaby(pActor, cActor); 
                        cActor.RecordGiveBirthTime();
                    }
                }
            });
        }
        if (pActor.money > 25&&pActor.IsNeedToAddLover())
        {
            Random random = new Random();
            var possibility = random.NextDouble();
            if (possibility < 0.3f)
            {
                pActor.addMoney(-25);
                // 原版的恋人与模组家族里的配偶/妾都要空着(只看原版会把别人的妻妾挑走)
                var actor = pActor.kingdom.units.Find(a => a.data.sex == loverSex
                                                              && a.age <= 35 && a.isAdult()
                                                              && GeneralSystems.RealisticAgeSystem.OldEnoughToParent(a)
                                                              && !a.hasLover()
                                                              && a.GetPersonalIdentity()?.IsFreeToMarry(identity.id) != false
                                                              && !GeneralSystems.KinshipRules.AreCloseKin(pActor, a));
                if (actor == null) return BehResult.Continue;
                identity.setLover(actor, true);
            }
        }
        return BehResult.Continue;
    }
}
