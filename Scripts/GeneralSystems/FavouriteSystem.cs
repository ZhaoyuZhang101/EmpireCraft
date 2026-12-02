using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 宠臣(用户 2026-10-19 选"功高震主与野心"：皇帝的宠臣专权招人怨，成为清君侧的靶子)。每年(RoyalHouseSystem 年度，每个君主国帝国)：
//   · 皇帝没有宠臣时有几率宠信一名在任官员(庸弱、昏、荒淫三成，暴君一成五，寻常八分，贤君不会)——贪婪、有野心、名望低的更易得宠；
//     得宠时与当朝首辅结怨；
//   · 宠臣在：他的派系每年权势 +2，所在城腐败上升，其余派系怨望 +3(怨望够了就会清君侧，见 FactionPurgeSystem)；
//   · 清君侧得手：宠臣一并被诛；
//   · 换了皇帝：新君半数诛杀先帝宠臣，否则罢黜。
// 纯净地图(2026-12-01 第 7 期 7.1)：宠臣按人认——favourite_id 记人物编号，人选从任上者里挑(官职表上没有实体的也算，见 FactionPeople)，
// 判条件、显示、处死罢黜都按人物视图，没有实体的不落成。有小人的模式只认地图上的人，同以前
public static class FavouriteSystem
{
    private const int FactionGain = 2;
    private const float GrievanceGain = 3f, Corruption = 0.02f;

    // 宠臣的实体(没有实体的宠臣为空)：要他本人做事的地方用；读名字、判是不是宠臣用 Person / Is
    public static Actor Of(Empire empire) => Person(empire).Body;

    // 宠臣(人物视图)：纯净地图下可以没有实体(族谱里在世的虚拟族人)；有小人的模式只认地图上的
    public static PersonView Person(Empire empire)
    {
        if (empire?.data == null || empire.data.favourite_id < 0 || World.world == null) return default;
        PersonView person = FactionPeople.Of(empire.data.favourite_id);
        if (person.Body != null) return person;
        return PureMapMode.Enabled && person.Id == empire.data.favourite_id && FactionPeople.Living(person) ? person : default;
    }

    // 这人是不是当朝宠臣
    public static bool Is(Empire empire, PersonView person)
    {
        if (!person.Exists) return false;
        PersonView favourite = Person(empire);
        return favourite.Exists && favourite.Id == person.Id;
    }

    public static void Yearly(Empire empire)
    {
        // 皇帝按人认(纯数据皇帝没有实体，见 KingdomRulers)；宠臣是哪位皇帝的记 RulerKeys 的号
        PersonView emperor = empire == null ? default : empire.EmperorPerson;
        Kingdom core = empire?.CoreKingdom;
        if (!emperor.Alive || core?.data == null) return;
        try
        {
            PersonView favourite = Person(empire);
            if (favourite.Exists && !RulerKeys.Is(core, emperor, empire.data.favourite_emperor_id))
            {
                Fall(empire, favourite, emperor);
                return;
            }
            if (!favourite.Exists)
            {
                empire.data.favourite_id = -1L;
                TryPick(empire, emperor, core);
                return;
            }
            Sway(empire, favourite, core);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][宠臣] {empire.GetEmpireName()} 结算失败: {exception.Message}");
        }
    }

    // 人选：本国在任的人(储君、皇帝除外)。地图上的照旧；纯净地图下另加官职表上没有实体、算在本国的任上者
    private static List<PersonView> Candidates(Empire empire, PersonView emperor, Kingdom core)
    {
        List<PersonView> result = core.units.Where(actor => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor != emperor.Body &&
                                                            actor.IsOnOffice() && !(core.HasHeir() && core.GetHeir() == actor))
            .Select(PersonView.Of).ToList();
        if (!PureMapMode.Enabled) return result;
        PersonView heir = core.GetHeirPerson();
        long emperorId = emperor.Id;
        result.AddRange(FactionPeople.VirtualHolders(empire).Where(person =>
            person.Adult && person.Id != emperorId && (!heir.Exists || heir.Id != person.Id) &&
            FactionPeople.KingdomOf(person) == core));
        return result;
    }

    private static void TryPick(Empire empire, PersonView emperor, Kingdom core)
    {
        float chance = RulerQualitySystem.Of(emperor) switch
        {
            RulerQualitySystem.Grade.Wise => 0f,
            RulerQualitySystem.Grade.Weak or RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute => 0.3f,
            RulerQualitySystem.Grade.Tyrant => 0.15f,
            _ => 0.08f
        };
        if (UnityEngine.Random.value >= chance) return;
        PersonView favourite = Candidates(empire, emperor, core)
            .OrderByDescending(person => (person.HasTrait("greedy") ? 2f : 0f) + (person.HasTrait("ambitious") ? 1f : 0f) +
                                         UnityEngine.Random.value * 2f - Mathf.Min(person.Renown, 100f) / 100f)
            .FirstOrDefault();
        if (!favourite.Exists) return;
        empire.data.favourite_id = favourite.Id;
        empire.data.favourite_emperor_id = RulerKeys.Of(core, emperor);
        string text = string.Format(LM.Get("favourite_rise_history"), emperor.Name, favourite.Name);
        EventRecorder.Record(empire, text, emperor);
        Note(favourite, string.Format(LM.Get("bio_favourite_rise"), emperor.Name), emperor);
        PersonView leader = FactionPeople.CabinetLeader(empire);
        if (leader.Exists && leader.Id != favourite.Id && leader.Alive)
            PersonalTieSystem.MakeRivals(favourite, leader, PersonalTieSystem.CauseFavourite);
    }

    private static void Sway(Empire empire, PersonView favourite, Kingdom core)
    {
        FixedFaction faction = FactionPeople.FactionOf(favourite);
        if (faction != null) core.TryIncreaseFactionRatio(faction, FactionGain);
        favourite.City?.AddCorruptionRate(Corruption);
        foreach (FixedFaction other in core.GetRegime()?.GetPlayerFactions() ?? Enumerable.Empty<FixedFaction>())
        {
            if (other == null || other == faction) continue;
            var state = CourtSystem.FactionState(empire, other);
            state.grievance = Mathf.Min(100f, state.grievance + GrievanceGain);
        }
    }

    // 新君即位：半数诛杀先帝宠臣，否则罢黜
    private static void Fall(Empire empire, PersonView favourite, PersonView emperor)
    {
        empire.data.favourite_id = -1L;
        string name = favourite.Name;
        if (UnityEngine.Random.value < 0.5f)
        {
            EventRecorder.Record(empire, string.Format(LM.Get("favourite_executed_history"), emperor.Name, name), emperor);
            Kill(favourite, string.Format(LM.Get("death_cause_favourite"), emperor.Name), emperor);
            return;
        }
        FactionPeople.Dismiss(favourite);
        EventRecorder.Record(empire, string.Format(LM.Get("favourite_dismissed_history"), emperor.Name, name), emperor);
        Note(favourite, string.Format(LM.Get("bio_favourite_dismissed"), emperor.Name), emperor);
    }

    // 清君侧得手(见 FactionPurgeSystem)：宠臣一并被诛
    public static void OnPurge(Empire empire, Actor avenger) => OnPurge(empire, PersonView.Of(avenger));

    public static void OnPurge(Empire empire, PersonView avenger)
    {
        PersonView favourite = Person(empire);
        if (!favourite.Exists) return;
        empire.data.favourite_id = -1L;
        EventRecorder.Record(empire, string.Format(LM.Get("favourite_purged_history"), favourite.Name), favourite.Body);
        Kill(favourite, LM.Get("death_cause_favourite_purged"), avenger);
    }

    // 处死、生平：地图上的照 BiographySystem；没有实体的按族谱(不落成，见 FactionPeople.Execute / Bio)
    private static void Kill(PersonView victim, string cause, Actor killer) => Kill(victim, cause, PersonView.Of(killer));

    private static void Kill(PersonView victim, string cause, PersonView killer) => FactionPeople.Execute(victim, cause, killer);

    private static void Note(PersonView who, string text, Actor related) => FactionPeople.Bio(who, text, PersonView.Of(related));

    private static void Note(PersonView who, string text, PersonView related) => FactionPeople.Bio(who, text, related);
}
