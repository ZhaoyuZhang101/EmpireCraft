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
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 野心(用户 2026-10-19 选"功高震主与野心")：要人(在任官员、统领、城主、名将名臣、有爵有封地的)各有一个志向，记在族谱身份上：
//   封侯(peerage) · 拜相(chancellor) · 敛财(wealth) · 扬名(fame) · 篡位(throne)；有野心(ambitious)的多想拜相篡位，贪婪(greedy)的多想敛财。
//   每年(RoyalHouseSystem 年度)：
//     · 达成的记一笔"得偿所愿"(封了爵、当上首辅、家资过五百、成了名将名臣、登上君位)，死时没达成的列传里写"抱憾"；
//     · 想拜相的在朝官员，一成机会与当朝首辅结怨(引出构陷，见 PersonalTieSystem)；
//     · 想敛财的在任官员每年侵吞一笔，所在城腐败上升；
//     · 想篡位的：功高震主时自立的分量加倍(见 ThroneSuspicion)，与君主结仇后投敌的机会加倍(见 PersonalTieSystem)。
// 纯净地图(2026-12-01 第 7 期 7.1)：官员、派系成员多半没有实体。年结照旧过一遍地图上的人，再过一遍没有实体的朝堂人物
// (官职表上的任上者、派系成员，见 FactionPeople)，按人物视图判要人、达成与追求；没有实体的不落成。有小人的模式只过地图上的人，同以前
public static class AmbitionSystem
{
    public const string Peerage = "peerage", Chancellor = "chancellor", Wealth = "wealth", Fame = "fame", Throne = "throne";
    private const int WealthGoal = 500, Skim = 12;
    private const float ChancellorRivalChance = 0.1f, SkimCorruption = 0.01f;

    public static bool Wants(Actor actor, string ambition)
    {
        PersonalClanIdentity identity = actor?.GetPersonalIdentity();
        return identity != null && !identity.ambition_done && identity.ambition == ambition;
    }

    // 同上，按人物视图(志向记在族谱上，有没有实体都一样)
    public static bool Wants(PersonView person, string ambition) =>
        person.Body != null ? Wants(person.Body, ambition)
            : person.Identity is { ambition_done: false } identity && identity.ambition == ambition;

    // 城主按人认(纯净地图下落成的城主原版 City.leader 是空的，按城官职认，见 CityLeaders)
    private static bool Notable(Actor actor) =>
        actor.IsOnOffice() || CorpsSystem.IsGeneral(actor) || CityLeaders.CityOf(actor) != null || FamousTalentSystem.IsFamous(actor) ||
        (actor.GetOwnedTitle()?.Count ?? 0) > 0;

    // 一年过一遍各人的志向。宗室年结分帧逐人过(见 RoyalHouseSystem.YearStages：以前一帧过完全世界的人，明清二十多毫秒)，这里一口气过完
    public static void Yearly()
    {
        if (World.world?.units == null) return;
        foreach (Actor actor in Units()) YearlyOne(actor);
        var seen = new HashSet<long>();
        foreach (PersonView person in VirtualPeople()) YearlyVirtualOne(person, seen);
    }

    // 开轮时点好的人(分帧逐人过，半路没了的 YearlyOne 照旧跳过)
    internal static List<Actor> Units() => World.world?.units?.ToList() ?? new List<Actor>();

    internal static void YearlyOne(Actor actor)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || actor.asset?.civ != true) return;
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        if (identity == null) return;
        try
        {
            if (string.IsNullOrEmpty(identity.ambition))
            {
                if (Notable(actor) && !actor.IsRulerPerson()) Assign(actor, identity);
                return;
            }
            if (identity.ambition_done) return;
            if (Fulfilled(actor, identity.ambition))
            {
                identity.ambition_done = true;
                BiographySystem.Note(actor, string.Format(LM.Get("bio_ambition_done"), LM.Get("ambition_" + identity.ambition)));
                return;
            }
            Pursue(actor, identity.ambition);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][野心] {actor.getName()} 结算失败: {exception.Message}");
        }
    }

    // 纯净地图：没有实体的朝堂人物(官职表上的任上者、派系成员)按人物视图走志向；别的模式没有
    internal static List<PersonView> VirtualPeople() =>
        World.world?.units != null && PureMapMode.Enabled
            ? FactionPeople.AllVirtualHolders().Concat(FactionPeople.AllVirtualMembers()).ToList()
            : new List<PersonView>();

    // seen：这一轮过过的人(兼任官职又在派系里的只过一遍)
    internal static void YearlyVirtualOne(PersonView person, HashSet<long> seen)
    {
        if (person.Body != null || !seen.Add(person.Id) || !FactionPeople.Living(person) || !person.Adult) return;
        PersonalClanIdentity identity = person.Identity;
        if (identity == null) return;
        try
        {
            if (string.IsNullOrEmpty(identity.ambition))
            {
                if (Notable(person)) Assign(person, identity);
                return;
            }
            if (identity.ambition_done) return;
            if (Fulfilled(person, identity.ambition))
            {
                identity.ambition_done = true;
                person.Note(string.Format(LM.Get("bio_ambition_done"), LM.Get("ambition_" + identity.ambition)), major: true);
                return;
            }
            Pursue(person, identity.ambition);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][野心] {person.Name} 结算失败: {exception.Message}");
        }
    }

    // 要人(没有实体的)：在任官员、挂名统领、名将名臣、有封地的
    private static bool Notable(PersonView person) =>
        person.IsOnOffice() || CorpsSystem.IsGeneral(person) || FamousTalentSystem.IsFamous(person) ||
        FactionPeople.HasFief(person);

    private static void Assign(PersonView person, PersonalClanIdentity identity)
    {
        identity.ambition = Roll(person.HasTrait("ambitious"), person.HasTrait("greedy"));
        identity.ambition_done = Fulfilled(person, identity.ambition);
    }

    private static bool Fulfilled(PersonView person, string ambition) => ambition switch
    {
        Peerage => FactionPeople.HoldsPeerage(person),
        Chancellor => FactionPeople.CabinetLeader(FactionPeople.EmpireOf(person)) is { Exists: true } leader && leader.Id == person.Id,
        Wealth => person.Money >= WealthGoal,
        Fame => FamousTalentSystem.IsFamous(person),
        Throne => person.IsKing,
        _ => true
    };

    private static void Pursue(PersonView person, string ambition)
    {
        switch (ambition)
        {
            case Chancellor:
                PersonView leader = FactionPeople.CabinetLeader(FactionPeople.EmpireOf(person));
                if (leader.Exists && leader.Id != person.Id && leader.Alive && person.IsOnOffice() &&
                    UnityEngine.Random.value < ChancellorRivalChance)
                    PersonalTieSystem.MakeRivals(person, leader, PersonalTieSystem.CauseRank);
                break;
            case Wealth:
                City city = person.City;
                if (!person.IsOnOffice() || city?.data == null) break;
                person.AddMoney(Skim);
                city.AddCorruptionRate(SkimCorruption);
                break;
        }
    }

    private static void Assign(Actor actor, PersonalClanIdentity identity)
    {
        string chosen = Roll(actor.hasTrait("ambitious"), actor.hasTrait("greedy"));
        identity.ambition = chosen;
        identity.ambition_done = Fulfilled(actor, chosen);
    }

    // 有野心的多想拜相篡位，贪婪的多想敛财
    private static string Roll(bool ambitious, bool greedy)
    {
        (string key, float weight)[] options = ambitious
            ? new[] { (Throne, 0.3f), (Chancellor, 0.4f), (Peerage, 0.3f) }
            : greedy
                ? new[] { (Wealth, 0.7f), (Peerage, 0.2f), (Chancellor, 0.1f) }
                : new[] { (Peerage, 0.35f), (Chancellor, 0.25f), (Fame, 0.3f), (Wealth, 0.1f) };
        float roll = UnityEngine.Random.value * options.Sum(option => option.weight);
        string chosen = options[options.Length - 1].key;
        foreach ((string key, float weight) in options)
        {
            if (roll < weight)
            {
                chosen = key;
                break;
            }
            roll -= weight;
        }
        return chosen;
    }

    private static bool Fulfilled(Actor actor, string ambition) => ambition switch
    {
        Peerage => FactionPeople.HoldsPeerage(PersonView.Of(actor)),
        Chancellor => FactionPeople.CabinetLeader(actor.kingdom?.GetEmpire()).Id == actor.id,
        Wealth => actor.money >= WealthGoal,
        Fame => FamousTalentSystem.IsFamous(actor),
        Throne => actor.IsRulerPerson(),
        _ => true
    };

    private static void Pursue(Actor actor, string ambition)
    {
        switch (ambition)
        {
            case Chancellor:
                // 首辅按人认(纯净地图下多半没有实体)
                PersonView leader = FactionPeople.CabinetLeader(actor.kingdom?.GetEmpire());
                if (leader.Alive && leader.Id != actor.id && actor.IsOnOffice() &&
                    UnityEngine.Random.value < ChancellorRivalChance)
                    PersonalTieSystem.MakeRivals(PersonView.Of(actor), leader, PersonalTieSystem.CauseRank);
                break;
            case Wealth:
                if (!actor.IsOnOffice() || actor.city?.data == null) break;
                actor.data.money += Skim;
                actor.city.AddCorruptionRate(SkimCorruption);
                break;
        }
    }

    // 列传里的一句：志在什么、得偿所愿或抱憾
    public static string Describe(PersonalClanIdentity person)
    {
        if (person == null || string.IsNullOrEmpty(person.ambition)) return "";
        string goal = LM.Get("ambition_" + person.ambition);
        if (person.ambition_done) return string.Format(LM.Get("biography_ambition_done"), goal);
        return string.Format(LM.Get(person.is_alive ? "biography_ambition" : "biography_ambition_failed"), goal);
    }
}
