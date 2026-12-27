using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 民间选秀(用户 2026-12-26："没有民间选秀吗""做民间选秀")：后宫人选原来只有地图上的人与各城大族的族人，百姓只是人口数，挑不到。
//   · 任命窗口的后宫官位、人物档案的"纳后宫"各有一个按钮，点一次列进几位(GenealogyRules.json 的 maiden_*)；
//   · 先用谱上平民人家里现成的适龄未婚者，不够的从本国各城的背景人口里记新人入谱(见 PersonRecruit)；奴隶、别的种族不选；
//   · 待选的只记在内存里，满了 maiden_waiting 位就不再选；读档后不再列出，没入宫的随族谱沉寂销户；
//   · 自动补后妃时各城没有合宜的大族，也从民间补一位(见 OfficeSelector.VirtualBride)。
// 女君选男子，走同一套
public static class MaidenSelection
{
    private static readonly HashSet<long> Called = new();

    public static void ResetWorldState() => Called.Clear();

    // 已经选出来、还没入宫的，挑得上的
    public static List<PersonView> Waiting(PersonView lord) =>
        lord.Identity == null || lord.Kingdom == null ? new List<PersonView>()
            : Called.Select(SpecificClanManager.getPerson).Where(one => one != null && KinRoster.Virtual(one)).Select(PersonView.Of)
                .Where(one => one.City?.kingdom == lord.Kingdom && DirectHarem.Fits(lord, one)).ToList();

    // 不能选的原因(本地化键)，能选返回空
    public static string Blocker(PersonView lord) =>
        DirectHarem.Blocker(lord) ?? (Waiting(lord).Count >= GenealogyRules.Config.maiden_waiting ? "harem_muster_full" : null);

    // 选一轮，返回这次选出来的
    public static List<PersonView> Muster(PersonView lord)
    {
        var chosen = new List<PersonView>();
        if (Blocker(lord) != null) return chosen;
        GenealogyRules rules = GenealogyRules.Config;
        int want = rules.MaidensToCall(Waiting(lord).Count);
        foreach (PersonalClanIdentity one in Listed(lord).Take(want))
        {
            // 谱上生的人可能还没有人物编号，任命窗口按编号认人
            if (one.actor_id <= 0) one.actor_id = People.NewId();
            SpecificClanManager._actorToPersonLookup[one.actor_id] = one;
            People.Track(one);
            chosen.Add(PersonView.Of(one));
        }
        for (int miss = 0; chosen.Count < want && miss < 3;)
        {
            PersonView fresh = Recruit(lord, lord.Kingdom);
            if (fresh.Exists && DirectHarem.Fits(lord, fresh)) chosen.Add(fresh);
            else miss++;
        }
        foreach (PersonView one in chosen) Called.Add(one.Identity.id);
        return chosen;
    }

    // 谱上平民人家里合适的，打乱了给
    private static List<PersonalClanIdentity> Listed(PersonView lord)
    {
        GenealogyRules rules = GenealogyRules.Config;
        var found = new List<PersonalClanIdentity>();
        ActorSex wanted = OfficeSelector.ConsortSex(lord.Sex);
        foreach (PersonalClanIdentity one in SpecificClanManager._globalPersonLookup.Values)
        {
            if (one == null || one.sex != wanted || !KinRoster.Virtual(one) || one.is_concubine || Called.Contains(one.id) ||
                one.species != lord.Identity.species || !rules.MaidenAge(one.age)) continue;
            SpecificClan clan = one._specificClan;
            if (clan == null || clan.royal_lineage || GentrySystem.IsLanded(clan) || VirtualGenealogySystem.RankOf(clan) != GenealogyRules.Rank.Common) continue;
            PersonView view = PersonView.Of(one);
            if (view.InOffice || view.City?.kingdom != lord.Kingdom || PersonDeath.Serving(one) || !DirectHarem.Fits(lord, view)) continue;
            found.Add(one);
        }
        return found.OrderBy(_ => UnityEngine.Random.value).ToList();
    }

    // 从 realm 各城的百姓里记一位新人入谱；没有同种族的百姓返回空
    public static PersonView Recruit(PersonView lord, Kingdom realm)
    {
        if (lord.Identity == null || realm?.cities == null) return default;
        foreach (City city in realm.cities.Where(city => city?.data != null && !city.isRekt()).OrderBy(_ => UnityEngine.Random.value).ToList())
        {
            PopGroup group = CityPopulationSystem.DrawBackground(city, candidate => SlaverySystem.CanRecruit(candidate) &&
                                                                                    candidate.species == lord.Identity.species);
            if (group == null) continue;
            PersonalClanIdentity one = PersonRecruit.Record(city, PersonRecruit.Kind.Maiden, group, sex: OfficeSelector.ConsortSex(lord.Sex));
            if (one != null) return PersonView.Of(one);
        }
        return default;
    }
}
