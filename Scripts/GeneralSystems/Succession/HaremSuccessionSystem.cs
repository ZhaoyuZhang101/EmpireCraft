using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 后宫争储(华夏：律令制、分封制)：荒淫或昏聩之君膝下有两个以上皇子、且诸子不同母时，
//   宠妃每年有一成二(荒淫)或六分(昏聩)的可能让皇帝废长立幼，改立她的儿子为储君(册立储君，ResolveHeir 优先)；
//   被废的皇子有三成可能"暴毙"(夺嫡之祸)。
public static class HaremSuccessionSystem
{
    private const float DissoluteChance = 0.12f, FatuousChance = 0.06f, MurderChance = 0.3f;

    public static void Yearly(Empire empire)
    {
        // 世界法则关了后宫：宠妃争储也不起(2026-12-08 用户：世界法则不生效)
        if (!OfficeSelector.HaremAllowed) return;
        try
        {
            Kingdom core = empire?.CoreKingdom;
            // 皇帝按人认(纯数据皇帝没有实体，见 KingdomRulers)
            PersonView emperor = empire == null ? default : empire.EmperorPerson;
            if (core?.data == null || !emperor.Alive ||
                core.GetRegime()?.type is not (RegimeType.LvLing or RegimeType.ZhouFeudalism)) return;
            // 秘密立储：后宫也不知道储君是谁(见 LateImperialSystem)
            if (LateImperialSystem.SecretSuccession(core)) return;
            float chance = RulerQualitySystem.Of(emperor) switch
            {
                RulerQualitySystem.Grade.Dissolute => DissoluteChance,
                RulerQualitySystem.Grade.Fatuous => FatuousChance,
                _ => 0f
            };
            if (chance <= 0f || UnityEngine.Random.value >= chance) return;
            bool Fit(Actor child) => child?.data != null && !child.isRekt() && child.isAlive() && child.isSexMale() &&
                                     !child.IsRulerPerson() && child.kingdom?.GetEmpire() == empire;
            // 皇子、生母连族谱里的虚拟族人一起算(纯净地图下多不在地图上；以前只数地图上的儿子，几乎永远凑不够两个)。
            // 掷中了也不落成(2026-12-01)：皇子、生母都按人物视图认——改立的储君没有实体也立得上(立储不落成，即位才落成)，
            // 生平记进族谱，被废的"暴毙"按族谱处死(以前掷中就把皇子全部、连同得势的妃嫔落成，之后都留在地图上)
            List<PersonView> sons = KinRoster.Children(emperor.Identity, emperor.Body).Where(person => KinRoster.Counts(person,
                    virtualSon => virtualSon.sex == ActorSex.Male && KinRoster.KingdomOf(virtualSon)?.GetEmpire() == empire, Fit))
                .Select(person => PersonView.Of(person)).Where(son => son.Alive).ToList();
            if (sons.Count < 2) return;
            PersonView heir = core.GetHeirPerson();
            PersonView passedOver = heir.Alive && sons.Any(son => Same(son, heir)) ? sons.First(son => Same(son, heir))
                : sons.OrderByDescending(son => son.Age).First();
            long rivalMother = MotherOf(passedOver.Identity)?.id ?? -1L;
            PersonView favourite = sons.Where(son => !Same(son, passedOver) && MotherOf(son.Identity) is PersonalClanIdentity mother &&
                                                     mother.id != rivalMother)
                .OrderBy(son => son.Age).FirstOrDefault();
            if (!favourite.Alive) return;
            // 得势的妃嫔：地图上的照原版父母取，转成虚拟族人的按族谱认(不落成)
            Actor mapMother = favourite.Body != null ? Mother(favourite.Body) : null;
            PersonalClanIdentity motherPerson = mapMother == null ? MotherOf(favourite.Identity) : null;
            PersonView consort = mapMother != null ? PersonView.Of(mapMother)
                : KinRoster.OnMap(motherPerson) || KinRoster.Virtual(motherPerson) ? PersonView.Of(motherPerson) : default;
            if (!consort.Alive) return;
            core.DesignateHeir(favourite);
            core.SetHeir(favourite);
            PrinceStruggleSystem.Note(core, favourite, PrinceStruggleSystem.NoteDeposed);
            string text = string.Format(LM.Get("harem_heir_history"), consort.Name, emperor.Name,
                favourite.Name, passedOver.Name);
            Record(empire, emperor, text);
            Note(passedOver, BiographySystem.Format("bio_heir_passed_over", consort.Name, favourite.Name), favourite);
            Note(consort, BiographySystem.Format("bio_consort_won_heir", favourite.Name, passedOver.Name), favourite);
            Note(favourite, BiographySystem.Format("bio_became_heir", passedOver.Name), passedOver);
            if (UnityEngine.Random.value >= MurderChance) return;
            string name = passedOver.Name;
            if (passedOver.Body != null) BiographySystem.Kill(passedOver.Body, LM.Get("death_cause_suspicious"));
            else if (KinRoster.Virtual(passedOver.Identity)) VirtualGenealogySystem.Kill(passedOver.Identity, LM.Get("death_cause_suspicious"));
            Record(empire, emperor, string.Format(LM.Get("harem_heir_death_history"), name));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][后宫] 争储失败: {exception.Message}");
        }
    }

    // 同一个人：都有族谱身份的比身份(实体落成会换编号)，否则比实体
    private static bool Same(PersonView a, PersonView b) =>
        a.Identity != null && b.Identity != null ? a.Identity.id == b.Identity.id : a.Body != null && a.Body == b.Body;

    // 一句生平(大事)：地图上的照 BiographySystem.Note；没有实体的记进族谱(相关的人记族谱身份)
    private static void Note(PersonView who, string text, PersonView related)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (who.Body != null)
        {
            if (related.Body != null || related.Identity == null) BiographySystem.Note(who.Body, text, related.Body);
            else if (who.Identity != null)
                who.Note(text, relatedActorId: -1L, relatedIdentityId: related.Identity.id, major: true);
            return;
        }
        if (who.Identity != null)
            who.Note(text, relatedActorId: related.Body?.id ?? -1L, relatedIdentityId: related.Identity?.id ?? -1L, major: true);
    }

    private static Actor Mother(Actor child) =>
        child?.getParents()?.FirstOrDefault(parent => parent?.data != null && !parent.isRekt() && parent.isSexFemale());

    // 族谱里的生母(在世的，含虚拟族人)
    private static PersonalClanIdentity MotherOf(PersonalClanIdentity child)
    {
        PersonalClanIdentity mother = child != null && child.mother > 0 ? SpecificClanManager.getPerson(child.mother) : null;
        return mother != null && mother.is_alive ? mother : null;
    }

    private static void Record(Empire empire, PersonView emperor, string text)
    {
        empire.RecordHistory(directContent: text, actorId: emperor.Id, kingdomId: empire.CoreKingdom.id);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
    }
}
