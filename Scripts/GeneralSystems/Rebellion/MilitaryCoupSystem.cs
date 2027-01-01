using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 兵变：武官势大而正统低落时，众将拥立大将，旧君退位；元首制同样受军队拥立影响。
//   · 兵权：本国(帝国按中央)各军团兵力里，某员大将(成年、非宗室、不是君主)统领的占比；身为战时统帅的至少按四成五算；
//   · 每年检定：正统不到 50、兵权四成以上，且由头(幼主在位、军饷欠发、大将威望高过君主)至少占两条时，
//     概率 = (50 − 正统)/50 × (兵权 − 0.4)/0.6 × BaseChance，幼主在位加倍，大将有野心或奸恶再加五成；
//     开国雄主登基头 15 年、上次兵变后 20 年内不发生。
//     以前没有由头也行、基数大：两三座城的小国一员大将统领全军(兵权 1)，正统 30 就每年四成概率兵变；
//   · 发动：大将入主都城登基(照常走易姓的后果：旧宗室诸侯起兵、新朝开国)，
//     以大将驻地(所统最大军团的驻城)的法理名号为新国号，没有就沿用旧号；
//     王朝积弊、六弊减半(改朝换代三档之"减半"，用户 2026-10-26，见 DynasticCycleSystem)。
// 大将按人认(人物视图)：挂名的统领(没有实体，见 CorpsSystem.Generals)照样算兵权、照样拥立；要登基的那一刻才落成，
// 按实体复核(成年、在本国、不是宗室)，不合格当场并回人口、作罢。
public static class MilitaryCoupSystem
{
    private const int LegitimacyLine = 50;
    private const float PowerLine = 0.4f;
    private const float CommanderShare = 0.45f;
    private const int CooldownYears = 20;
    private const float BaseChance = 0.25f;

    internal static bool Applies(Empire empire)
    {
        RegimeType? regime = empire?.CoreKingdom?.GetRegime()?.type;
        return empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom != null &&
               !empire.CoreKingdom.isRekt() && !RepublicSystem.IsRepublic(empire) && !TransmigrantSystem.Governs(empire) &&
               !ModernLegitimacy.Applies(empire) &&
               (RegimeManager.IsMonarchy(regime) || empire.IsPrincipate()) &&
               regime != RegimeType.Modern;
    }

    public static void Yearly(Empire empire)
    {
        try
        {
            if (!Applies(empire)) return;
            ConstitutionalEconomyState state = empire.data.constitutional_economy;
            if (state == null || World.world == null) return;
            double now = World.world.getCurWorldTime();
            if (state.last_coup_at >= 0d && now >= state.last_coup_at && Date.getYearsSince(state.last_coup_at) < CooldownYears)
                return;
            int legitimacy = empire.Legitimacy;
            if (legitimacy >= LegitimacyLine || !RebellionSystem.CanAttempt(empire.CoreKingdom)) return;
            (PersonView general, float share, City seat) = Strongest(empire);
            if (!general.Alive || share < PowerLine) return;
            PersonView emperor = empire.EmperorPerson;
            bool minor = RulerQualitySystem.IsMinor(emperor);
            // 由头：主少国疑、欠饷军心浮动、将领功高震主，至少占两条
            int pretexts = (minor ? 1 : 0) + (!CorpsSystem.WellPaid(empire.CoreKingdom) ? 1 : 0) +
                           (!emperor.Exists || general.Renown > emperor.Renown ? 1 : 0);
            if (pretexts < 2) return;
            float chance = (LegitimacyLine - legitimacy) / (float)LegitimacyLine * (share - PowerLine) / (1f - PowerLine) * BaseChance;
            if (minor) chance *= 2f;
            if (general.HasTrait("ambitious") || general.HasTrait("evil")) chance *= 1.5f;
            // 刚办过凯旋式的，军民归心(见 CivicSystem)；替朝廷给老兵分过田的，老兵只认他(见 AgrarianSystem)
            chance *= CivicSystem.CoupFactor(empire.CoreKingdom, general) * AgrarianSystem.CoupFactor(empire.CoreKingdom, general);
            if (UnityEngine.Random.value >= chance) return;
            Seize(empire, state, general, seat);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][兵变] 失败: {exception.Message}");
        }
    }

    // 宫廷政变而宗室无人可立：禁军统领自立(见 PalaceArmySystem)
    internal static void PalaceSeize(Empire empire, ConstitutionalEconomyState state, PersonView general, City seat)
    {
        if (!Applies(empire) || !Eligible(empire, general)) return;
        Seize(empire, state, general, seat);
    }

    // 登基：地图上的直接拥立；没有实体的(挂名的统领)这时才落成，按实体复核，不合格当场并回人口、作罢；
    // 落成了而易姓没成(没当上君主)的也并回
    private static void Seize(Empire empire, ConstitutionalEconomyState state, PersonView general, City seat)
    {
        Actor actor = general.Body;
        if (actor != null)
        {
            if (Eligible(empire, actor)) Execute(empire, state, actor, seat);
            return;
        }
        if (general.Identity == null) return;
        actor = KinRoster.RealizeFirst(new[] { general.Identity }, candidate => Eligible(empire, candidate), 1);
        if (actor == null) return;
        Execute(empire, state, actor, seat);
        if (!actor.IsRulerPerson()) VirtualGenealogySystem.Unrealize(actor);
    }

    private static bool Eligible(Empire empire, Actor actor) =>
        actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() && !actor.IsRulerPerson() &&
        actor.kingdom == empire.CoreKingdom &&
        !SpecificClanManager.SameLineage(actor.GetSpecificClan(), empire.EmpireSpecificClan);

    // 按人(没有实体的按族谱)：成年、不是君主、在中央、不是皇族世系
    private static bool Eligible(Empire empire, PersonView person)
    {
        if (person.Body != null) return Eligible(empire, person.Body);
        return person.Alive && person.Identity != null && person.Adult && person.Kingdom == empire.CoreKingdom &&
               !SpecificClanManager.SameLineage(person.Identity._specificClan, empire.EmpireSpecificClan);
    }

    // 兵权最重的大将、他的兵权占比、驻地。大将按人认(统领实体，或挂名的人)
    private static (PersonView general, float share, City seat) Strongest(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        Dictionary<long, (float strength, CorpsData biggest, PersonView person)> commanded = Commanded(core, out float total);
        PersonView best = default;
        float bestShare = 0f;
        City seat = null;
        foreach (var pair in commanded)
        {
            if (!Eligible(empire, pair.Value.person) || total <= 0f) continue;
            float share = pair.Value.strength / total;
            if (share <= bestShare) continue;
            best = pair.Value.person;
            bestShare = share;
            seat = CorpsSystem.Home(pair.Value.biggest);
        }
        // 战时统帅节制诸军
        // 纯净地图下统帅多是纯数据人(见 WarCommandSystem.CommanderPerson)：按人认、按人比
        PersonView commander = WarCommandSystem.CommanderPerson(core);
        if (commander.Alive && Eligible(empire, commander))
        {
            (float strength, CorpsData biggest, PersonView person) own = default;
            foreach (var entry in commanded.Values)
                if (entry.person.Id == commander.Id) own = entry;
            float share = own.biggest != null && total > 0f ? own.strength / total : 0f;
            share = Mathf.Max(share, CommanderShare);
            if (share > bestShare)
            {
                best = commander;
                bestShare = share;
                seat = own.biggest != null ? CorpsSystem.Home(own.biggest) : commander.City;
            }
        }
        return (best, bestShare, seat);
    }

    // 各员大将统领的兵力(按人归并：兵力合计、所统最大的军团、人)与全国总兵力
    private static Dictionary<long, (float strength, CorpsData biggest, PersonView person)> Commanded(Kingdom core, out float total)
    {
        List<CorpsData> corps = CorpsSystem.Of(core);
        total = corps.Sum(item => Mathf.Max(0f, item.strength));
        var commanded = new Dictionary<long, (float strength, CorpsData biggest, PersonView person)>();
        foreach (CorpsData item in corps)
        {
            PersonView general = CorpsSystem.GeneralView(item);
            long key = CorpsSystem.GeneralKey(item);
            if (!general.Alive || key < 0) continue;
            commanded.TryGetValue(key, out var entry);
            float strength = Mathf.Max(0f, item.strength);
            commanded[key] = (entry.strength + strength,
                entry.biggest == null || strength > entry.biggest.strength ? item : entry.biggest, general);
        }
        return commanded;
    }

    // 有资格的大将按兵权从高到低(战时统帅至少按 CommanderShare 算)：共和国的军管也照这个排(见 JuntaSystem)
    internal static List<(PersonView general, float share, City seat)> Generals(Empire empire)
    {
        var list = new List<(PersonView general, float share, City seat)>();
        Kingdom core = empire?.CoreKingdom;
        if (core == null) return list;
        Dictionary<long, (float strength, CorpsData biggest, PersonView person)> commanded = Commanded(core, out float total);
        if (total > 0f)
            foreach (var pair in commanded)
                if (Eligible(empire, pair.Value.person))
                    list.Add((pair.Value.person, pair.Value.strength / total, CorpsSystem.Home(pair.Value.biggest)));
        PersonView commander = WarCommandSystem.CommanderPerson(core);
        if (commander.Alive && Eligible(empire, commander))
        {
            int at = list.FindIndex(entry => entry.general.Id == commander.Id);
            float share = Mathf.Max(at >= 0 ? list[at].share : 0f, CommanderShare);
            City seat = at >= 0 ? list[at].seat : commander.City;
            if (at >= 0) list[at] = (commander, share, seat);
            else list.Add((commander, share, seat));
        }
        return list.OrderByDescending(entry => entry.share).ToList();
    }

    private static void Execute(Empire empire, ConstitutionalEconomyState state, Actor general, City seat)
    {
        Kingdom core = empire.CoreKingdom;
        City capital = core.capital;
        if (capital == null) return;
        PersonView former = empire.EmperorPerson;
        string oldName = empire.GetEmpireName();
        // 元首更替沿用帝国国号，不把军队拥立写成以驻地法理命名的新王朝。
        bool principate = empire.IsPrincipate();
        string newName = principate ? oldName : seat != null && seat.hasTitle() ? seat.GetTitle()?.data?.name : null;
        // 华夏：照地名起的法理不当帝国号(用户 2026-11-08)，留给篡位定号(封国名，没有就美号，见 RealmNamingSystem.NameUsurper)
        if (!principate && seat != null && RealmNamingSystem.IsHuaxia(empire) && RealmNamingSystem.PlaceTitle(seat.GetTitle()))
            newName = null;
        string place = (seat ?? general.city ?? capital).GetCityName();
        state.last_coup_at = World.world.getCurWorldTime();
        PrinceStruggleSystem.Note(core, general, PrinceStruggleSystem.NoteMilitaryCoup);
        if (former.Exists && former.Id != general.id) KingdomRulers.Vacate(core);
        general.joinCity(capital);
        general.setKingdom(core);
        // 军阀兵变禅让上位(赵匡胤式)：改朝换代按"减半"一档，王朝积弊、六弊减半，另加篡位的一笔
        // (用户 2026-10-26，见 DynasticCycleSystem.OnDynastyChanged)
        // 旧君禅位：照受禅处置前朝宗室(见 FallenDynastySystem)
        DynasticCycleSystem.Expect(empire, DynasticCycleSystem.Transition.Halve,
            () => FallenDynastySystem.Expect(empire, FallenDynastySystem.Mode.Abdication, () => KingdomRulers.Appoint(core, general)));
        if (!KingdomRulers.IsRulerOf(PersonView.Of(general), core)) return;
        if (!string.IsNullOrWhiteSpace(newName) && newName != empire.GetEmpireName())
        {
            empire.SetEmpireName(newName);
            if (empire.data.currentHistory != null)
            {
                empire.data.currentHistory.empire_name = newName;
                empire.data.currentHistory.dynasty_name = newName;
            }
        }
        string text = string.Format(LM.Get(principate ? "coup_history_principate" : "coup_history"), place, general.getName(),
            RulerPersonText.NameOr(former, LM.Get("label_none")), empire.GetEmpireName());
        empire.RecordHistory(directContent: text, actorId: general.id, kingdomId: core.id);
        TranslateHelper.LogEventMessage(text, core);
        general.RecordPersonalHistory(string.Format(LM.Get("personal_history_coup_leader"), place, oldName),
            relatedActorId: former.Id);
        // (废帝离位后多已并回人口：照族谱身份记)
        if (former.Identity != null) PersonView.Of(former.Identity).Note(string.Format(LM.Get("personal_history_coup_deposed"), general.getName()),
            relatedActorId: general.id);
        else if (former.Exists) former.Note(string.Format(LM.Get("personal_history_coup_deposed"), general.getName()),
            relatedActorId: general.id);
    }
}
