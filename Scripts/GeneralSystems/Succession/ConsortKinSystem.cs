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

// 外戚干政(律令制，原型两汉外戚——霍、窦、梁、何，王莽代汉)：
//   · 外戚宗族：太后(先帝皇后或皇帝生母)在世时为太后的娘家，否则为皇后(皇帝的配偶)的娘家；皇族本家不算；
//   · 外戚首领：外戚宗族里在本帝国、成年、名望最高的人(太后、皇后本人除外)，即"大将军"；
//   · 幼主即位：外戚首领名望不低于朝中辅政人选的一半时，以大将军辅政，优先于朝臣与太后本人；
//     皇帝成年后外戚照样专权(不必身居中枢)，靠太后撑腰或皇帝庸弱、昏聩、荒淫；
//   · 成年的庸弱、昏聩、荒淫之君在位：外戚首领名望够了(入场门槛同权臣)也能专权；
//   · 此后照权臣流程推进：控制朝政 → 封公 → 加九锡 → 篡位(王莽代汉)；
//   · 诛外戚：外戚专权时，成年、不昏聩荒淫的皇帝每年有机会联合近臣发难——
//     成：外戚首领去职、永不录用、家财充公；败：事泄，皇帝反被挟制(控制度大涨、正统 -10)。
// 不落成(2026-12-01)：太后、外戚首领都按人物视图认(ChiefPerson、Empire.EmpressDowagerPerson)，名望、娘家、在不在世照族谱读；
// 只在真要外戚本人做事(辅政、专权、领后党、受封)时才落成(Chief)，落成后复核不过的当场并回人口。
public static class ConsortKinSystem
{
    private const float RegentShare = 0.5f;
    private const float PurgeBase = 0.06f;

    public static SpecificClan ConsortClan(Empire empire)
    {
        // 皇帝按人认(纯数据皇帝没有实体：皇后只看族谱上的正室，见 KingdomRulers)
        PersonView emperor = empire == null ? default : empire.EmperorPerson;
        if (!emperor.Exists) return null;
        SpecificClan royal = empire.EmpireSpecificClan;
        // 太后、皇后没有实体的看族谱上的宗族(不落成)：皇后先看原版配偶，没有再看族谱上在世的正室
        // (没有实体的储君按族谱娶的，即位后还没落成)
        PersonView dowager = empire.EmpressDowagerPerson();
        Actor empress = emperor.Body?.lover;
        PersonalClanIdentity self = emperor.Identity;
        PersonalClanIdentity wife = empress?.data == null && self != null && self.hasLover()
            ? SpecificClanManager.getPerson(self.lover.identity) : null;
        foreach (SpecificClan clan in new[]
                 {
                     dowager.Body != null ? dowager.Body.GetSpecificClan() : dowager.Identity?._specificClan,
                     empress?.data != null ? empress.GetSpecificClan() : wife != null && wife.is_alive ? wife._specificClan : null
                 })
            if (clan != null && (royal == null || !SpecificClanManager.SameLineage(clan, royal))) return clan;
        return null;
    }

    public static bool IsConsortKin(Empire empire, Actor actor)
    {
        SpecificClan clan = ConsortClan(empire);
        SpecificClan own = actor?.data == null ? null : actor.GetSpecificClan();
        return clan != null && own != null && SpecificClanManager.SameLineage(own, clan);
    }

    // 外戚首领(大将军)的人选，不落成：地图上的照实体判(Fit)；纯净地图下外戚宗族多是虚拟族人(以前只在地图上的人里挑，
    // 大将军常年没人)，族谱里名望(并回人口时记下、逐年折算)高过地图上的才轮到他，按族谱判(成年、在本帝国、不是太后皇后)
    // 只是查询(诉求判条件、加名望)：不动记下的外戚首领(见 Remember)
    public static PersonView ChiefPerson(Empire empire) => PickChief(empire, out _, remember: false);

    // 外戚首领本人：要他做事(辅政、专权、领后党、受封)时才落成，之后作外戚首领留在地图上(见 PersonRef.Keeps)；
    // 落成后复核不过的当场并回人口，照旧用地图上的人选
    public static Actor Chief(Empire empire) => Present(empire, PickChief(empire, out Actor onMap), onMap);

    // remember：要用人的路子(Chief、辅政、专权)顺带记下地图上的首领；人选是虚拟族人的不动，等落成了(Present)再记
    private static PersonView PickChief(Empire empire, out Actor onMap, bool remember = true)
    {
        onMap = null;
        SpecificClan clan = ConsortClan(empire);
        if (clan == null)
        {
            if (remember) Remember(empire, null);
            return default;
        }
        PersonView dowager = empire.EmpressDowagerPerson();
        long empressIdentity = empire.EmperorPerson.Identity?.lover.identity ?? -1L;
        onMap = clan.AllAliveMembers?.Where(actor => Fit(empire, actor, dowager.Body)).OrderByDescending(actor => actor.renown)
            .FirstOrDefault();
        // 族谱先筛与落成后复核(Fit 里的 CanServeOffice)同口径：在押、本人或祖上被禁锢的不算，免得每月落成又并回
        long empireId = empire.data != null ? empire.data.id : -1L;
        PersonalClanIdentity best = clan.LivingPeople
            .Where(person => KinRoster.Virtual(person) && person.age >= KinRoster.AdultAge && !person.is_concubine &&
                             person.id != dowager.Identity?.id && person.id != empressIdentity &&
                             !EmpireLaw.EmpireLawSystem.IsImprisoned(person) && !OfficeBans.Banned(person, empireId, kingdom: false) &&
                             KinRoster.KingdomOf(person)?.GetEmpire() == empire)
            .OrderByDescending(VirtualGenealogySystem.VirtualRenown).ThenByDescending(person => person.age).FirstOrDefault();
        bool virtualFirst = best != null && (onMap == null || VirtualGenealogySystem.VirtualRenown(best) > onMap.renown);
        // 记下的外戚首领(留在地图上不并回人口)只记地图上的；人选是虚拟族人的等落成了再记
        if (remember && !virtualFirst) Remember(empire, onMap);
        return virtualFirst ? PersonView.Of(best) : PersonView.Of(onMap);
    }

    private static Actor Present(Empire empire, PersonView chief, Actor onMap)
    {
        Actor actor = chief.Body;
        if (actor == null && chief.Virtual && chief.Identity != null)
        {
            Actor dowager = empire.EmpressDowagerPerson().Body;
            actor = KinRoster.RealizeFirst(new[] { chief.Identity }, candidate => Fit(empire, candidate, dowager), 1) ?? onMap;
        }
        Remember(empire, actor);
        return actor;
    }

    private static bool Fit(Empire empire, Actor actor, Actor dowager)
    {
        Actor emperor = empire.EmperorBody;
        return actor?.data != null && !actor.isRekt() && actor.isAlive() &&
               actor.isAdult() && actor != dowager && actor != emperor?.lover &&
               actor != emperor && !actor.IsRulerPerson() &&
               actor.kingdom?.GetEmpire() == empire &&
               actor.CanServeOffice(empire.CoreKingdom);
    }

    private static void Remember(Empire empire, Actor chief)
    {
        if (empire?.data == null) return;
        if (chief != null) Chiefs[empire.data.id] = chief.id;
        else Chiefs.Remove(empire.data.id);
    }

    // 各帝国眼下的外戚首领(单位编号；不存档，读档后头一回挑首领时补上)：留在地图上不并回人口
    private static readonly Dictionary<long, long> Chiefs = new();

    public static bool IsChief(Actor actor)
    {
        Empire empire = actor?.kingdom?.GetEmpire();
        return empire?.data != null && Chiefs.TryGetValue(empire.data.id, out long id) && id == actor.id;
    }

    // 幼主：外戚首领以大将军辅政(名望不低于朝中辅政人选的一半)。先按人物视图比名望，够了才落成
    public static Actor RegentFor(Empire empire, Actor courtCandidate)
    {
        float need = (courtCandidate?.renown ?? 0) * RegentShare;
        PersonView chief = PickChief(empire, out Actor onMap);
        if (!chief.Alive || chief.Renown < need) return null;
        Actor actor = Present(empire, chief, onMap);
        return actor != null && actor.renown >= need ? actor : null;
    }

    // 成年皇帝庸弱、昏聩、荒淫，或年轻皇帝(不满 25 岁)有太后撑腰：外戚首领名望够了就专权(够了才落成)
    public static Actor DominantFor(Empire empire, int entryInfluence)
    {
        if (!Backed(empire)) return null;
        PersonView chief = PickChief(empire, out Actor onMap);
        if (!chief.Alive || chief.Renown < entryInfluence) return null;
        Actor actor = Present(empire, chief, onMap);
        return actor != null && actor.renown >= entryInfluence ? actor : null;
    }

    public static bool Backed(Empire empire)
    {
        PersonView emperor = empire == null ? default : empire.EmperorPerson;
        if (!emperor.Exists) return false;
        // 宗室外戚一派独大时外戚随时有撑腰(见 FactionBalanceSystem)
        return RulerQualitySystem.IsBad(emperor) || emperor.Age < YoungEmperor && empire.EmpressDowagerPerson().Alive ||
               FactionBalanceSystem.BacksConsortKin(empire);
    }

    private const int YoungEmperor = 25;

    #region 诛外戚

    // 每年(ConstitutionalEconomySystem 年度结算)
    public static void Yearly(Empire empire)
    {
        try
        {
            if (empire?.data == null || !empire.data.powerful_minister_is_consort_kin) return;
            // 外戚权臣按人认(纯净地图下多半没有实体，不落成)
            PersonView emperor = empire.EmperorPerson;
            PersonView kin = CourtSystem.MinisterPerson(empire);
            if (!emperor.Alive || !emperor.Adult || !kin.Alive ||
                RulerQualitySystem.Indulgent(emperor)) return;
            float chance = PurgeBase + Mathf.Clamp(((emperor.Body != null ? emperor.Body.stats["stewardship"] : emperor.Stat("stewardship")) - 10f) * 0.01f, -0.04f, 0.1f);
            if (RulerQualitySystem.Of(emperor) == RulerQualitySystem.Grade.Weak) chance *= 0.5f;
            if (UnityEngine.Random.value >= chance) return;
            float success = Mathf.Clamp(0.35f + empire.Mandate / 200f - empire.data.powerful_minister_progress / 300f +
                                        (emperor.Renown - kin.Renown) / 2000f, 0.1f, 0.85f);
            if (UnityEngine.Random.value < success) Purge(empire, emperor, kin);
            else Backfire(empire, emperor, kin);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][外戚] 年度结算失败: {exception.Message}");
        }
    }

    private static void Purge(Empire empire, PersonView emperor, PersonView kin)
    {
        string kinName = kin.Name;
        Kingdom core = empire.CoreKingdom;
        int fortune = FactionPeople.Confiscate(kin);
        if (fortune > 0) core.AddMoney(fortune, TreasuryCategory.RecoveredFunds);
        FactionPeople.HalveRenown(kin);
        kin.BanFromOffice(empire.id);
        empire.ResetPowerfulMinister();
        empire.AddMandate(5);
        string text = string.Format(LM.Get("history_consort_purged"), emperor.Name, kinName, MoneyDisplay.Format(fortune));
        empire.RecordHistory(directContent: text, actorId: emperor.Id);
        emperor.Note(text, relatedActorId: kin.Id);
        kin.Note(text, relatedActorId: emperor.Id);
        TranslateHelper.LogEventMessage(text, core);
    }

    private static void Backfire(Empire empire, PersonView emperor, PersonView kin)
    {
        empire.data.powerful_minister_progress = Math.Min(100, empire.data.powerful_minister_progress + 25);
        empire.AddMandate(-10);
        string text = string.Format(LM.Get("history_consort_purge_failed"), emperor.Name, kin.Name);
        empire.RecordHistory(directContent: text, actorId: emperor.Id);
        emperor.Note(text, relatedActorId: kin.Id);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
    }

    #endregion
}
