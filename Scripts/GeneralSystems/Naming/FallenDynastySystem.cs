using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 前朝宗室的处置(用户 2026-12-11：亡国皇族要保留——"当然要""由现在的帝国决定怎么做"；
// 又改"篡位更应该封爵""打下来的也看是不是异族""看看怎么做比较符合历史")。都是先封宗长、奉其宗祀，再看情形会不会清除：
//   · 篡位(多是禅让，同一帝国换了姓，见 Empire.NewEmperor)：封旧君宗长为公为王(汉献帝山阳公、魏元帝陈留王、晋恭帝零陵王、
//     宋顺帝汝阴王、北宋待柴氏崇义公)；三成过后仍嫌忌、诛除宗室(刘裕弑零陵王、萧道成诛刘宋宗室、朱温弑唐昭宣帝)；
//   · 同族打下来的(帝国解散时旧都已在别国手里，征服者与前朝同一文化线，见 EmpireManager.dissolveEmpire)：
//     多半善待(蜀汉后主安乐公、孙皓归命侯、陈后主长城公)，一成清除；
//   · 异族打下来的：封号带羞辱、宗室多被掳(金封宋徽宗昏德公、钦宗重昏侯，元封宋恭帝瀛国公)，四成清除(蒙古灭金尽诛完颜)；
//   · 清除时本朝境内的男丁见诛，每人约一成五逃脱；在别国为君的、流落境外的不受牵连，复国、拥立前朝宗室照旧有人；
//   · 留下来的前朝宗室不整族销户(见 SpecificClan.royal_lineage)。
// 只给做过天下共主的(受过天命，见 MandateLedger；用户 2026-12-20 "凭什么封安乐公""就是个割据叛乱的""都没有成为天下共主过")：
// 割据称帝、叛乱自立的亡了、被篡了都不封爵奉祀，也不记作安乐公人选。
// 封爵复用现成的：宗子按宗族分支认(ClanBranchSystem.GetChief)，有恩赏爵位的帝国真封安乐公(ForceGrantAnlePeerage)，
// 异族按 CultureService.SameKin 判；上面那些历代封号只在不施行恩赏爵位时记名，单字国名照 JoinRealmRank 补"国"。
public static class FallenDynastySystem
{
    private enum Fate { Usurped, ConqueredKin, ConqueredForeign }

    private const string AnlePeerageKey = "tang_honorary_anle_gong";
    private const float UsurpedPurgeChance = 0.3f, KinPurgeChance = 0.1f, ForeignPurgeChance = 0.4f, EscapeChance = 0.15f;

    // 篡位：fallen 前朝皇族，usurper 篡位者(新皇)
    public static void OnUsurped(Empire empire, SpecificClan fallen, Actor usurper)
    {
        if (empire?.data == null || fallen == null || World.world == null || usurper?.data == null) return;
        if (SpecificClanManager.SameLineage(fallen, usurper.GetSpecificClan())) return;
        if (!Sovereign(empire, fallen)) return;
        Settle(fallen, empire.CoreKingdom, empire, PersonView.Of(usurper), empire.GetEmpireName(), Fate.Usurped, CultureOf(empire));
    }

    // 帝国解散：旧都落在别国手里的算打下来的，由那一国(在帝国里的看帝国核心)处置；自己散了的不处置
    public static void OnDissolving(Empire empire)
    {
        SpecificClan fallen = empire?.EmpireSpecificClan;
        if (fallen == null || World.world == null) return;
        Kingdom conqueror = Conqueror(empire, fallen);
        if (conqueror?.data == null) return;
        Empire victorEmpire = conqueror.IsInEmpire() ? conqueror.GetEmpire() : null;
        Kingdom victor = victorEmpire?.CoreKingdom ?? conqueror;
        PersonView ruler = victor.RulerPerson();
        if (SpecificClanManager.SameLineage(fallen, ruler.Identity?._specificClan)) return;
        if (!Sovereign(empire, fallen)) return;
        string fallenCulture = CultureOf(empire);
        Fate fate = Foreign(fallenCulture, victor, victorEmpire) ? Fate.ConqueredForeign : Fate.ConqueredKin;
        // 记下灭掉的皇族：宗子日后落成、或封爵没当场落下的，年结时照旧按安乐公人选排上(见 Empire.GetAnlePeeragePriority)
        victorEmpire?.RememberDefeatedEmpireHouse(new DefeatedEmpireHouse
        {
            empire_id = empire.id, emperor_id = empire.EmperorPerson.Id, royal_clan_id = fallen.id
        });
        Settle(fallen, victor, victorEmpire, ruler, empire.GetEmpireName(), fate, fallenCulture);
    }

    // 做过天下共主才存亡继绝；没做过的记一笔日志(查"凭什么封"、"怎么没封")
    private static bool Sovereign(Empire empire, SpecificClan fallen)
    {
        if (TianxiaSystem.WasSovereign(empire, fallen)) return true;
        LogService.LogInfo($"[EmpireCraft][前朝宗室] {empire.GetEmpireName()}({fallen.GetRootClan()?.name ?? fallen.name})未曾为天下共主，宗室不封爵奉祀");
        return false;
    }

    // 前朝的文化：帝国解散时核心国多已残破，取不到的看帝国法理记的文化(核心实测"完颜亮灭宋"被当成同族、封号成了"宋公")
    private static string CultureOf(Empire empire)
    {
        string culture = empire?.CoreKingdom?.data == null || empire.CoreKingdom.isRekt() ? empire?.data?.ruling_culture : CompositeEmpireService.GetRulingCulture(empire);
        return CultureService.IsValidCulture(culture) ? culture : CultureService.GetEmpireDefaultCulture(empire) ?? "";
    }

    // 异族：与"受异族统治""夷狄"同一个判法(CultureService.SameKin，同天下的文化算同族)
    private static bool Foreign(string fallenCulture, Kingdom victor, Empire victorEmpire)
    {
        string culture = victorEmpire != null ? CompositeEmpireService.GetRulingCulture(victorEmpire) : CultureService.GetRealmCulture(victor);
        return CultureService.IsValidCulture(fallenCulture) && CultureService.IsValidCulture(culture) &&
               !CultureService.SameKin(fallenCulture, culture);
    }

    private static Kingdom Conqueror(Empire empire, SpecificClan fallen)
    {
        City capital = empire.CoreKingdom?.capital;
        if (capital?.data == null && fallen.capital_city_id > 0) capital = World.world.cities.get(fallen.capital_city_id);
        Kingdom holder = capital?.data == null || capital.isRekt() ? null : capital.kingdom;
        if (holder?.data == null || holder.isRekt() || holder.wild || holder == empire.CoreKingdom ||
            empire.kingdoms_list.Contains(holder)) return null;
        return holder;
    }

    private static void Settle(SpecificClan fallen, Kingdom realm, Empire empire, PersonView victor, string dynasty, Fate fate, string fallenCulture)
    {
        if (realm?.data == null) return;
        List<PersonalClanIdentity> people = SpecificClanManager.LineageClans(fallen)
            .SelectMany(clan => clan.LivingPeople)
            .Where(person => person != null && person.is_alive && !person.is_concubine && !KingdomRulers.IsRuler(PersonView.Of(person)))
            .Distinct().ToList();
        if (people.Count == 0) return;
        string victorName = victor.Name ?? realm.GetKingdomName();
        string house = fallen.GetRootClan()?.name ?? fallen.name;
        // 先封宗子(同宗族分支认的宗子，见 ClanBranchSystem.GetChief)，奉其宗祀；宗子在别国为君或已不在的，取余下辈分最高、最年长的
        SpecificClan root = fallen.GetRootClan() ?? fallen;
        PersonalClanIdentity head = ClanBranchSystem.GetChief(root, ClanBranchSystem.LivingMembers(root));
        if (head == null || !people.Contains(head))
            head = people.Where(person => person.IsHeirPriority()).OrderBy(person => person.generation)
                       .ThenByDescending(person => person.age).FirstOrDefault() ?? people.OrderByDescending(person => person.age).First();
        PersonView headView = PersonView.Of(head);
        string key = fate switch
        {
            Fate.Usurped => "fallen_dynasty_enfeoffed_usurp",
            Fate.ConqueredForeign => "fallen_dynasty_enfeoffed_foreign",
            _ => "fallen_dynasty_enfeoffed_conquest"
        };
        // 有恩赏爵位的帝国真封安乐公(同废帝受封，见 ImperialLegitimacyChallengeService.ForceGrantAnlePeerage，爵位挂在人身上、可承袭)；
        // 没有的(王国、不施行恩赏爵位的政体)只记封号
        bool granted = empire != null && ImperialLegitimacyChallengeService.ForceGrantAnlePeerage(headView, empire);
        string title = granted ? LM.Get(AnlePeerageKey) : Title(realm, dynasty, fate, fallenCulture);
        string text = string.Format(LM.Get(key), victorName, dynasty, headView.Name, title);
        if (!granted) headView.Note(text);
        Record(realm, empire, text, headView);
        // 再看会不会清除
        float chance = fate switch
        {
            Fate.Usurped => UsurpedPurgeChance,
            Fate.ConqueredForeign => ForeignPurgeChance,
            _ => KinPurgeChance
        };
        if (UnityEngine.Random.value >= chance) return;
        string cause = string.Format(LM.Get(fate == Fate.Usurped ? "fallen_dynasty_cause_usurp" : "fallen_dynasty_cause_conquest"),
            victorName);
        int killed = 0;
        foreach (PersonalClanIdentity person in people.Where(person => person.IsHeirPriority() && Within(person, realm, empire)))
        {
            if (person != head && UnityEngine.Random.value < EscapeChance) continue;
            PersonView view = PersonView.Of(person);
            if (!view.Alive) continue;
            FactionPeople.Execute(view, cause, victor);
            killed++;
        }
        if (killed == 0) return;
        Record(realm, empire, string.Format(LM.Get(fate == Fate.Usurped ? "fallen_dynasty_purged_usurp" : "fallen_dynasty_purged_conquest"),
            victorName, dynasty, house, killed), default);
    }

    private static void Record(Kingdom realm, Empire empire, string text, PersonView person)
    {
        if (empire != null) EventRecorder.Record(empire, text, person);
        else EventRecorder.Record(realm, text);
        LogService.LogInfo($"[EmpireCraft][前朝宗室] {text}");
    }

    // 在处置者境内(本国或它帝国里的国)：流落境外的不受牵连
    private static bool Within(PersonalClanIdentity person, Kingdom realm, Empire empire)
    {
        Kingdom kingdom = PersonView.Of(person).Kingdom;
        return kingdom != null && (kingdom == realm || empire != null && empire.kingdoms_list.Contains(kingdom));
    }

    // 封号：华夏照历代封前朝之后的美号——禅让的封公封王，同族打下来的安乐公、归命侯之类，异族打下来的带羞辱(昏德公、重昏侯)；
    // 别的文化称"某某公"。征服者或前朝有一方是华夏就照华夏封号(金封宋徽宗昏德公、元封宋恭帝瀛国公)
    private static string Title(Kingdom realm, string dynasty, Fate fate, string fallenCulture)
    {
        string line = InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(realm));
        string fallenLine = CultureService.IsValidCulture(fallenCulture) ? InstitutionSystem.GetCultureLine(fallenCulture) : "";
        if (line == "Huaxia" || fallenLine == "Huaxia")
        {
            string key = fate switch
            {
                Fate.Usurped => "fallen_dynasty_titles_usurp",
                Fate.ConqueredForeign => "fallen_dynasty_titles_foreign",
                _ => "fallen_dynasty_titles_conquest"
            };
            string[] titles = LM.Get(key).Split(',');
            if (titles.Length > 0) return titles[UnityEngine.Random.Range(0, titles.Length)].Trim();
        }
        // 单字国名补"国"(宋国公)，同爵称显示的规矩(见 ActorExtension.JoinRealmRank)
        return LM.Has("fallen_dynasty_title_generic_rank")
            ? ActorExtension.JoinRealmRank(dynasty, LM.Get("fallen_dynasty_title_generic_rank"))
            : string.Format(LM.Get("fallen_dynasty_title_generic"), dynasty);
    }
}
