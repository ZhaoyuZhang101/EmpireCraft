using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 功高震主(用户 2026-10-19 选"功高震主与野心")：成名(名、国柱)的名将名臣，君主的猜忌每年累积(见 FamousTalentSystem.Assess)——
//   国柱多、名少；名望压过君主越多越快；暴君翻倍、昏君荒淫多三成、贤君只剩四成；君主多疑再乘一倍半；手握军团的名将再多三成。
//   换了君主猜忌减半。满一百时有个了断(之后从零算起)：
//     · 贤君：功成身退六成、罢官四成；
//     · 寻常、庸弱：身退三成、罢官五成、赐死一成、拥兵自立一成；
//     · 昏君、荒淫：罢官五成、赐死三成、自立两成；暴君：赐死六成、自立三成、罢官一成；
//     志在篡位或有野心(ambitious)的，自立的分量加倍；自立只给手握军团、驻地不是都城的名将，做不到改为罢官。
//   赐死的记"伏诛"，子与兄弟与君主结下杀亲之仇(见 PersonalTieSystem)；罢官的与君主结怨；自立的以驻地据城称王，带走所统之军，与旧主开战。
// 按人认(人物视图)：挂名的统领(没有实体，见 CorpsSystem.Generals)同样累积猜忌、同样了断——赐死按族谱处死，
// 自立要当王的那一刻才落成，按实体复核，不合格当场并回人口、改为罢官。
public static class ThroneSuspicion
{
    private const float Full = 100f;
    // 告老、罢官以后几年内不再起用为军团统领(挂名统领按名将优先挑人，不然转头又被挂回去，见 CorpsSystem.Generals)
    private const int RetireBarYears = 30, DismissBarYears = 10;

    public static void Yearly(TalentRecord record, Actor actor)
    {
        if (actor?.data == null) return;
        Yearly(record, PersonView.Of(actor));
    }

    public static void Yearly(TalentRecord record, PersonView actor)
    {
        if (record == null || !actor.Alive || record.rank < TalentRank.Famous || actor.IsKing) return;
        Kingdom kingdom = actor.Kingdom;
        Empire empire = kingdom?.GetEmpire();
        // 君上按人认(纯数据君主没有实体，名望、性情读人物视图)
        PersonView ruler = empire != null && empire.HasEmperorPerson() ? empire.EmperorPerson : kingdom.RulerPerson();
        if (!ruler.Alive || ruler.Id == actor.Id || IsHeir(kingdom, actor)) return;
        if (record.suspicion_ruler_id != ruler.Id)
        {
            record.suspicion *= 0.5f;
            record.suspicion_ruler_id = ruler.Id;
        }
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(ruler);
        float gain = (record.rank == TalentRank.Pillar ? 8f : 4f) *
                     Mathf.Clamp(actor.Renown / Mathf.Max(1f, ruler.Renown), 0.5f, 3f) *
                     grade switch
                     {
                         RulerQualitySystem.Grade.Wise => 0.4f,
                         RulerQualitySystem.Grade.Weak => 0.8f,
                         RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute => 1.3f,
                         RulerQualitySystem.Grade.Tyrant => 2f,
                         _ => 1f
                     } *
                     (ruler.HasTrait("paranoid") ? 1.5f : 1f) * (CorpsSystem.IsGeneral(actor) ? 1.3f : 1f) *
                     // 带久了兵只认将(见 CorpsSystem.Bond)
                     PrivateArmy(actor) *
                     // 姓应了谶语(见 ProphecySystem)
                     ProphecySystem.SuspicionFactor(empire, actor);
        record.suspicion += gain;
        if (record.suspicion < Full) return;
        record.suspicion = 0f;
        try
        {
            // 要君上本人出面处置(劝退、罢黜、问斩、逼反)：纯数据君主这时落成，办完并回(见 KingdomRulerSummon)
            bool freshLord;
            Actor lordBody = empire != null && empire.HasEmperorPerson()
                ? KingdomRulerSummon.Take(empire, null, out freshLord)
                : KingdomRulerSummon.Take(kingdom, null, out freshLord);
            if (lordBody == null) return;
            try
            {
                Resolve(record, actor, lordBody, kingdom, empire, grade);
            }
            finally
            {
                if (lordBody.isAlive()) KingdomRulerSummon.Release(lordBody, freshLord);
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][功高震主] {actor.Name} 结算失败: {exception.Message}");
        }
    }

    private static bool IsHeir(Kingdom kingdom, PersonView person) =>
        person.Body != null ? kingdom.HasHeir() && kingdom.GetHeir() == person.Body : kingdom.IsHeir(person.Identity);

    private static void Resolve(TalentRecord record, PersonView actor, Actor ruler, Kingdom kingdom, Empire empire,
        RulerQualitySystem.Grade grade)
    {
        (float retire, float dismiss, float execute, float rebel) = grade switch
        {
            RulerQualitySystem.Grade.Wise => (0.6f, 0.4f, 0f, 0f),
            RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute => (0f, 0.5f, 0.3f, 0.2f),
            RulerQualitySystem.Grade.Tyrant => (0f, 0.1f, 0.6f, 0.3f),
            _ => (0.3f, 0.5f, 0.1f, 0.1f)
        };
        if (Wants(actor, AmbitionSystem.Throne) || actor.HasTrait("ambitious")) rebel *= 2f;
        rebel *= PrivateArmy(actor);
        float roll = UnityEngine.Random.value * (retire + dismiss + execute + rebel);
        string name = actor.Name, rulerName = ruler.getName();
        PersonView lord = PersonView.Of(ruler);
        if (roll < retire)
        {
            Step(record, actor, RetireBarYears);
            Report(kingdom, empire, string.Format(LM.Get("overshadow_retire_history"), name, rulerName), actor.Body);
            Note(actor, string.Format(LM.Get("bio_overshadow_retire"), rulerName), ruler);
            return;
        }
        roll -= retire;
        if (roll < dismiss || roll >= dismiss + execute && !Rebel(actor, ruler, kingdom, empire))
        {
            Step(record, actor, DismissBarYears);
            Report(kingdom, empire, string.Format(LM.Get("overshadow_dismissed_history"), name, rulerName), actor.Body);
            Note(actor, string.Format(LM.Get("bio_overshadow_dismissed"), rulerName), ruler);
            PersonalTieSystem.MakeRivals(actor, lord, PersonalTieSystem.CauseDismissed);
            return;
        }
        if (roll < dismiss + execute)
        {
            Report(kingdom, empire, string.Format(LM.Get("overshadow_executed_history"), name, rulerName), actor.Body);
            string order = string.Format(LM.Get("bio_overshadow_ordered_death"), name);
            if (actor.Body != null) BiographySystem.Note(ruler, order, actor.Body);
            else if (ruler.GetPersonalIdentity() != null)
                ruler.RecordPersonalHistory(order, relatedActorId: actor.Id, relatedPersonalIdentityId: actor.Identity?.id ?? -1L, major: true);
            string cause = string.Format(LM.Get("death_cause_overshadow"), rulerName);
            if (actor.Body != null) BiographySystem.Kill(actor.Body, cause, ruler, executed: true);
            else if (actor.Identity != null)
            {
                // 没有实体的(挂名的统领)：按族谱赐死，监斩的君主记在死因上，名册记"伏诛"；统领出缺同阵亡收尾(见 CorpsSystem.Generals)
                VirtualGenealogySystem.Kill(actor.Identity, cause, violent: true, killer: lord, executed: true);
            }
        }
    }

    private static float PrivateArmy(PersonView person) =>
        CorpsSystem.CorpsOf(person) is { } corps ? TroopRules.Config.Private(CorpsSystem.Bond(corps)) : 1f;

    private static bool Wants(PersonView person, string ambition) =>
        person.Body != null ? AmbitionSystem.Wants(person.Body, ambition)
            : person.Identity is { ambition_done: false } identity && identity.ambition == ambition;

    // 一句生平(大事)，相关的人是君主
    private static void Note(PersonView person, string text, Actor ruler)
    {
        if (person.Body != null)
        {
            BiographySystem.Note(person.Body, text, ruler);
            return;
        }
        if (person.Identity != null) person.Note(text, relatedActorId: ruler?.data != null ? ruler.id : -1L, major: true);
    }

    // 卸去官职与兵权；几年内不再起用为统领(冷却记在名册条目上，随名册存档)
    private static void Step(TalentRecord record, PersonView actor, int barYears)
    {
        CorpsSystem.LoseGeneral(actor);
        actor.Body?.GetOffice()?.RemoveActor();
        if (record != null && World.world != null)
            record.command_barred_until = Math.Max(record.command_barred_until, World.world.getCurWorldTime() + barYears * 60d);
    }

    // 没有实体的按人卸(官职按人物编号认，见 PersonView.CurrentOffice)
    private static void Leave(PersonView person, City seat)
    {
        if (person.Body != null)
        {
            Leave(person.Body, seat);
            return;
        }
        person.CurrentOffice?.RemoveActor();
        City led = CityLeaders.CityOf(person);
        if (led != null && led != seat) led.removeLeader();
        if (person.City != seat) person.MoveTo(seat);
    }

    // 据城自立前卸去本国官职、城主之位，入驻地(同剧本起兵，见 ScenarioEventSystem.Leave)
    private static void Leave(Actor actor, City seat)
    {

        if (actor.IsOnOffice())
        {
            actor.GetOffice()?.RemoveActor();
            actor.EndOffice();
        }
        // 别城的城主之位(纯净地图下按城官职认，见 CityLeaders)；驻地的城主之位立国时一并空出
        City led = CityLeaders.CityOf(actor);
        if (led != null && led != seat) led.removeLeader();
        if (actor.city != seat) actor.joinCity(seat);
    }

    // 拥兵自立：以所统之军的驻地据城称王，带走这支军，与旧主开战；驻地是都城、不在本国、没有兵权的做不到。
    // 没有实体的(挂名的统领)：纯数据君主的世界里按人称王不落成(见 KingdomFounding.Found)；别的要当王的那一刻才落成，
    // 按实体复核(能建国、仍在本国)，不合格当场并回人口、作罢
    private static bool Rebel(PersonView person, Actor ruler, Kingdom kingdom, Empire empire)
    {
        CorpsData corps = CorpsSystem.CorpsOf(person);
        City seat = corps == null ? null : CorpsSystem.Home(corps);
        if (seat == null || seat.kingdom != kingdom || seat == kingdom.capital) return false;
        Kingdom rebel = Secede(person, corps, seat, kingdom);
        if (rebel == null) return false;
        // 为称王刚落成的(没启用纯数据君主的世界)换了编号：按新君认
        PersonView king = rebel.RulerPerson();
        if (!king.Exists || king.Identity != person.Identity) king = person;
        Report(kingdom, empire, string.Format(LM.Get("overshadow_rebel_history"), king.Name, ruler.getName(), seat.GetCityName()), king);
        Note(king, string.Format(LM.Get("bio_overshadow_rebel"), ruler.getName(), seat.GetCityName()), ruler);
        return true;
    }

    // 统领以 seat 为都自成一国，带走所统之军(与跟着走的城)，与旧主开战；做不到为空。边将据镇起兵也走这里(见 BorderPostSystem)
    internal static Kingdom Secede(PersonView person, CorpsData corps, City seat, Kingdom kingdom, IEnumerable<City> followers = null)
    {
        if (person.Body != null ? !person.Body.CanFoundCivKingdom()
                : person.Identity == null || !person.Alive || KingdomRulers.IsRuler(person) || person.Kingdom != kingdom) return null;
        Kingdom target = kingdom.GetEmpire()?.CoreKingdom ?? kingdom;
        // 兼着本城长官的以官称相称，立国后就查不到了，先取
        string official = FactionRebelNaming.CityOfficialName(seat, person);
        Leave(person, seat);
        Kingdom rebel = KingdomFounding.Found(seat, person,
            fit: candidate => candidate.CanFoundCivKingdom() && !candidate.IsRulerPerson() && candidate.kingdom == kingdom);
        if (rebel == null) return null;

        CultureService.ApplyLocalCulture(rebel, seat);
        rebel.ClearAdministrativeTitle();
        rebel.SetKingdomType(KingdomType.default_country_post);
        rebel.GetRegime()?.SetAllowDiplomacy(true);
        rebel.GetRegime()?.SetAllowArmy(true);
        CorpsSystem.Transfer(corps, kingdom, rebel, seat);
        if (followers != null)
            foreach (City city in followers) city.joinAnotherKingdom(rebel, pRebellion: true);
        // 名号从起兵管到停战：某州刺史，或"某城起义军"(见 FactionRebelNaming)
        rebel.StartLocalRebelling(EmpireWarType.地方独立, official: official);
        War war = DiplomacyHelpers.wars.newWar(rebel, target, WarTypeLibrary.normal);
        war?.SetEmpireWarType(EmpireWarType.地方独立);
        return rebel;
    }

    private static void Report(Kingdom kingdom, Empire empire, string text, PersonView person)
    {
        if (empire != null && !empire.isRekt()) EventRecorder.Record(empire, text, person, kingdom);
        else EventRecorder.Record(kingdom, text, person);
    }

    private static void Report(Kingdom kingdom, Empire empire, string text, Actor actor)
    {

        if (empire != null && !empire.isRekt()) EventRecorder.Record(empire, text, actor, kingdom);
        else EventRecorder.Record(kingdom, text, actor);
    }
}
