using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战场个人戏(用户 2026-10-19 选"战场个人戏")：军团交战的胜负落到统领身上，写进生平、军报，名人与君主还进史书与世界日志。
//   · 每月战线结算(见 FrontSystem.ResolveCity)：一方大败(战况三比七以上)、或自己的军溃散(组织度见底)，这一方各军统领
//     各有几率阵亡(为胜方统领所斩)、被俘、突围；
//   · 被俘：君主、储君、有官爵封地的不降——赎回或遇害；其余的三成五归降敌国(换了国家，留在对方都城)、四成由本国出金赎回
//     (国库付不起就被杀或放归)、其余不屈而死；
//   · 城破(主城池陷落，见 FrontSystem.Surrender)：守在城里的统领三成殉国、三成被俘，其余趁乱出走；
//   · 大败溃散而生还、城破出走的统领，本国有机会按律追究(临阵脱逃、违抗军令，见 LawEvents)。
// 统领按人认(见 CorpsSystem.GeneralView)：有统领实体的(开着「军团统领实体」)照旧；关着时统领是挂名的人(纯净地图下多半没有实体，
// 见 CorpsSystem.Generals)，同样按数据结算——阵亡按族谱处死(为胜方统领所斩，记在死因上)、被俘照样归降赎回遇害，
// 双方生平照写；另有负伤一项(只写生平与军报)，几率与突围同量级。
public static class BattleDrama
{
    private const float RoutRatio = 0.7f, SlainChance = 0.06f, CapturedChance = 0.05f, BreakoutChance = 0.05f;
    // 挂名的统领负伤(只写生平与军报)
    private const float WoundedChance = 0.05f;
    private const float RoutBonus = 1.5f;
    private const float DefectShare = 0.35f, RansomShare = 0.4f;
    private const float MartyrChance = 0.3f, FallCaptureChance = 0.3f;

    // 这支军在世的统领(统领实体，或挂名的人)；没有为 default
    private static PersonView General(CorpsData corps)
    {
        if (corps == null || World.world == null) return default;
        PersonView general = CorpsSystem.GeneralView(corps);
        return general.Alive ? general : default;
    }

    // 敌方兵最多、有统领的那支军的统领(斩将、擒将的人)
    private static PersonView Victor(List<(Kingdom kingdom, CorpsData corps)> enemy) =>
        enemy == null ? default
            : enemy.OrderByDescending(entry => entry.corps.strength).Select(entry => General(entry.corps))
                .FirstOrDefault(general => general.Alive);

    // 每月一处战场结算后：输的一方(attackersLost)各军统领的下场
    public static void AfterBattle(City city, List<(Kingdom kingdom, CorpsData corps)> attackers,
        List<(Kingdom kingdom, CorpsData corps)> holders, float ratio)
    {
        if (city?.data == null) return;
        bool attackersLost = ratio <= 1f - RoutRatio, holdersLost = ratio >= RoutRatio;
        try
        {
            Settle(city, attackers, holders, attackersLost, true);
            Settle(city, holders, attackers, holdersLost, false);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][战场] {city.data.name} 结算统领下场失败: {exception.Message}");
        }
    }

    private static void Settle(City city, List<(Kingdom kingdom, CorpsData corps)> side,
        List<(Kingdom kingdom, CorpsData corps)> enemy, bool beaten, bool attacking)
    {
        PersonView victor = Victor(enemy);
        Kingdom victorKingdom = enemy.OrderByDescending(entry => entry.corps.strength).Select(entry => entry.kingdom).FirstOrDefault();
        // 挂名的统领多一项负伤；统领实体照旧
        float wounded = CorpsSystem.GeneralUnits ? 0f : WoundedChance;
        foreach ((Kingdom kingdom, CorpsData corps) in side.ToList())
        {
            PersonView general = General(corps);
            if (!general.Alive) continue;
            bool routed = corps.org <= 10f || corps.strength < 1f;
            if (!beaten && !routed) continue;
            float scale = beaten && routed ? RoutBonus : 1f;
            float roll = UnityEngine.Random.value;
            if (roll < SlainChance * scale)
            {
                // 西方的贵族活着才值钱：一半不杀，留着索赎
                if (!ChivalrySystem.Spare(kingdom, general, victorKingdom, city, victor)) Slain(city, kingdom, general, victor);
            }
            else if (roll < (SlainChance + CapturedChance) * scale && victorKingdom != null) Captured(city, kingdom, general, victorKingdom, victor);
            else if (roll < (SlainChance + CapturedChance + BreakoutChance) * scale)
                Announce(kingdom, general, string.Format(LM.Get("battle_breakout"), city.GetCityName()));
            else if (roll < (SlainChance + CapturedChance + BreakoutChance + wounded) * scale) Wounded(city, kingdom, general);
            // 大败又溃散而统领生还：按律追究败将(临阵脱逃、违抗军令，见 LawEvents)
            else
            {
                if (beaten) LifeEvents.Battle(general, city.GetCityName(), "defeat");
                if (beaten && routed) LawEvents.Routed(kingdom, general, corps, attacking);
            }
        }
    }

    // 阵亡：为胜方统领所斩
    private static void Slain(City city, Kingdom kingdom, PersonView general, PersonView victor)
    {
        string place = city.GetCityName(), name = general.Name;
        string cause = victor.Alive
            ? string.Format(LM.Get("death_cause_battle_slain_by"), place, victor.Name)
            : string.Format(LM.Get("death_cause_battle_slain"), place);
        if (victor.Alive) Note(victor, string.Format(LM.Get("bio_battle_slew"), place, name), general);
        Report(kingdom, general, string.Format(LM.Get("battle_general_slain_log"), place, name,
            victor.Alive ? victor.Name : LM.Get("battle_enemy")));
        CorpsSystem.KillGeneral(general, cause, victor);
    }

    // 负伤(挂名的统领)：只写生平与军报
    private static void Wounded(City city, Kingdom kingdom, PersonView general)
    {
        string text = string.Format(LM.Get("battle_wounded"), city.GetCityName());
        if (general.Identity != null) general.Note(text, "battle");
        FrontSystem.Log(kingdom, $"{general.Name}：{text}");
    }

    // 被俘：归降、赎回、不屈而死
    private static void Captured(City city, Kingdom kingdom, PersonView general, Kingdom captor, PersonView victor)
    {
        // 西方封建诸国的贵族、国君：关在对方城里议赎，不当场了结
        if (ChivalrySystem.Capture(kingdom, general, captor, city, victor)) return;
        string place = city.GetCityName(), name = general.Name;
        bool sovereign = general.IsKing || Heir(kingdom, general);
        // 有城的领主不会弃了封地投敌，只等着赎
        bool loyal = sovereign || general.IsCityLeader || InOffice(general) || Titles(general) > 0;
        float roll = UnityEngine.Random.value;
        if (!loyal && roll < DefectShare && captor.capital?.data != null && !captor.isRekt())
        {
            CorpsSystem.LoseGeneral(general);
            Note(general, string.Format(LM.Get("bio_captured_defected"), place, captor.GetKingdomName()), victor);
            Report(kingdom, general, string.Format(LM.Get("battle_general_defected_log"), place, name, captor.GetKingdomName()));
            if (general.Body != null)
            {
                general.Body.joinCity(captor.capital);
                general.Body.setKingdom(captor);
            }
            // 没有实体的：住到对方都城(所在城的主人就是他效力的国)
            else general.MoveTo(captor.capital);
            return;
        }
        if (loyal || roll < DefectShare + RansomShare)
        {
            int price = Mathf.Max(30, Mathf.RoundToInt(general.Renown * 2f)) * (sovereign ? 10 : 1);
            if (TreasurySystem.TrySpend(kingdom, price, TreasuryCategory.Reparations, discretionary: false))
            {
                captor.AddMoney(price, TreasuryCategory.Reparations);
                Note(general, string.Format(LM.Get("bio_captured_ransomed"), place, captor.GetKingdomName(), price), victor);
                if (victor.Alive) PersonalTieSystem.MakeRivals(general, victor, PersonalTieSystem.CauseCaptured);
                Report(kingdom, general, string.Format(LM.Get("battle_general_ransomed_log"), place, name, price), sovereign);
                return;
            }
            if (UnityEngine.Random.value < 0.5f)
            {
                Note(general, string.Format(LM.Get("bio_captured_released"), place, captor.GetKingdomName()), victor);
                if (victor.Alive) PersonalTieSystem.MakeRivals(general, victor, PersonalTieSystem.CauseCaptured);
                Report(kingdom, general, string.Format(LM.Get("battle_general_released_log"), place, name), sovereign);
                return;
            }
        }
        Report(kingdom, general, string.Format(LM.Get("battle_general_executed_log"), place, name, captor.GetKingdomName()), sovereign);
        CorpsSystem.KillGeneral(general, string.Format(LM.Get("death_cause_captive"), place, captor.GetKingdomName()),
            captor.RulerPerson(), executed: true);
    }

    // 被围投降(见 EncirclementSystem)：统领按被俘处理
    public static void Surrendered(City city, Kingdom kingdom, CorpsData corps, Kingdom captor, List<(Kingdom kingdom, CorpsData corps)> besiegers)
    {
        if (city?.data == null || captor?.data == null) return;
        PersonView general = General(corps);
        if (!general.Alive) return;
        try
        {
            Captured(city, kingdom, general, captor, Victor(besiegers));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][战场] {city.data.name} 结算投降统领失败: {exception.Message}");
        }
    }

    // 城破：守城统领殉国、被俘或出走
    public static void CityFell(City city, Kingdom attacker, Kingdom owner)
    {
        if (city?.data == null || owner == null) return;
        try
        {
            PersonView victor = default;
            foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All().ToList())
            {
                if (corps.sector_city_id != city.id) continue;
                PersonView general = General(corps);
                if (!general.Alive) continue;
                if (!victor.Alive && FrontSystem.Hostile(kingdom, owner) && corps.task == "attack") victor = general;
            }
            foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All().ToList())
            {
                if (corps.sector_city_id != city.id || corps.task != "defend" || FrontSystem.Hostile(kingdom, owner)) continue;
                PersonView general = General(corps);
                if (!general.Alive) continue;
                float roll = UnityEngine.Random.value;
                if (roll < MartyrChance)
                {
                    string place = city.GetCityName();
                    Report(kingdom, general, string.Format(LM.Get("battle_general_martyr_log"), place, general.Name));
                    CorpsSystem.KillGeneral(general, string.Format(LM.Get("death_cause_martyr"), place), victor);
                }
                else if (roll < MartyrChance + FallCaptureChance && attacker != null)
                    Captured(city, kingdom, general, attacker, victor);
                // 趁乱出走：弃城之罪(临阵脱逃，见 LawEvents)
                else LawEvents.CityFled(kingdom, general, corps);
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][战场] {city.data.name} 城破结算统领失败: {exception.Message}");
        }
    }

    #region 人

    private static bool Heir(Kingdom kingdom, PersonView person) =>
        person.Body != null ? kingdom.HasHeir() && kingdom.GetHeir() == person.Body : kingdom.IsHeir(person.Identity);

    // 在任(官员)：地图上的看实体；没有实体的看族谱记下的官名
    private static bool InOffice(PersonView person) =>
        person.Body != null ? person.Body.IsOnOffice() : !string.IsNullOrWhiteSpace(person.Identity?.officeName);

    private static int Titles(PersonView person) =>
        person.Body != null ? person.Body.GetOwnedTitle()?.Count ?? 0 : person.Identity?.ownedTitleNames?.Count ?? 0;

    // 一句生平(大事)：统领实体照旧(BiographySystem.Note，没族谱身份的跳过)；没有实体的记进族谱
    private static void Note(PersonView who, string text, PersonView related = default)
    {
        if (!who.Exists || string.IsNullOrEmpty(text)) return;
        if (who.Body != null)
        {
            if (related.Body != null || !related.Exists) BiographySystem.Note(who.Body, text, related.Body);
            else if (who.Body.GetPersonalIdentity() != null)
                who.Body.RecordPersonalHistory(text, relatedActorId: related.Id, relatedPersonalIdentityId: related.Identity?.id ?? -1L,
                    major: true);
            return;
        }
        if (who.Identity == null) return;
        who.Note(text, relatedActorId: related.Exists ? related.Id : -1L, relatedIdentityId: related.Identity?.id ?? -1L, major: true);
    }

    #endregion

    private static void Announce(Kingdom kingdom, PersonView general, string text)
    {
        Note(general, text);
        FrontSystem.Log(kingdom, $"{general.Name}：{text}");
    }

    // 军报都记；名将名臣、君主、储君还进史书与世界日志
    private static void Report(Kingdom kingdom, PersonView general, string text, bool force = false)
    {
        FrontSystem.Log(kingdom, text);
        WarChronicle.RecordFor(kingdom, WarChronicle.Commander, text);
        bool notable = force || general.IsKing || FamousTalentSystem.IsFamous(general) || Heir(kingdom, general);
        if (!notable) return;
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.isRekt()) EventRecorder.Record(empire, text, general.Body, kingdom);
        else EventRecorder.Record(kingdom, text, general.Body);
    }
}
