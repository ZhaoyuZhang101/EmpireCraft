using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using Random = UnityEngine.Random;

namespace EmpireCraft.Scripts.GeneralSystems;

// 清议、丁忧、死谏(用户 2026-12-11 "先做清议丁忧死谏")：只在华夏的朝廷(有朝议、没有议会、不是近代政权)。
//   · 清议：士林舆论 0~100，存在 CourtState.qingyi。每年回落一成向 50；高则正统渐长、各派怨望渐消，低则正统渐失、各派怨望渐起；
//     清议越高，皇帝驳回众望所归的奏议时越容易有人死谏。下面两件事都改它。
//   · 丁忧：在朝的官员父母亡故，依礼去官守制二十七月(族谱身份 mourning_until，守制期间不出仕)，服阕起复原职，原职有人就候补。
//     皇帝可以夺情留任(清议大跌、本人名望受损、各派攒下弹劾的本钱)，或夺情并赐祭葬(花钱，清议跌得少些)。
//   · 死谏、伏阙：皇帝亲批驳回廷议赞成六成以上的奏议，提议一派可能有人以死相争；赞成八成以上是率群臣伏阙。
//     皇帝收回成命(准奏，正统受损，清议涨)、廷杖(打死人清议大跌、谏者名动天下，一派怨望大涨)，或留中不发(清议跌，奏议作罢)。
// 2026-12-12 起各文化都有(见 CourtCustoms.Qingyi)：公论各有叫法，各项只开对得上的，文字按本朝文化取。
// 两件事都是"待定夺"：手机终端上领着这位皇帝的席位在终端里定(见 TerminalHost.HoldsAffair)；没人领的一个月后照皇帝性情自定；
// 神力可在朝局页直接定。半年不定按最后一项(丁忧准其守制、死谏留中不发)。
public static partial class QingyiSystem
{
    public const float Neutral = 50f;
    private const float Drift = 0.1f;
    public const int MourningMonths = 27, AffairMonths = 6;
    private const float SijianSupport = 60f, FuqueSupport = 80f;
    private const int RitesPerCity = 60;

    public static readonly string[] MourningOptions = { "duoqing", "duoqing_rites", "grant" };
    public static readonly string[] RemonstranceOptions = { "yield", "flog", "shelve" };

    // 有朝议、不是近代政权，且本朝文化开了清议(见 CourtCustoms.Qingyi)
    public static bool Applies(Empire empire) =>
        CourtSystem.Applies(empire) && !ModernWording.Applies(empire) && CourtCustoms.Of(empire).Qingyi.Length > 0;

    // 本朝开了这一项没有：mourning、remon、diary、wenziyu、elders、mizhe
    public static bool Has(Empire empire, string item) => Applies(empire) && Array.IndexOf(CourtCustoms.Of(empire).Qingyi, item) >= 0;

    public static float Get(Empire empire)
    {
        CourtState state = CourtSystem.State(empire);
        if (state == null) return Neutral;
        if (state.qingyi < 0f) state.qingyi = Neutral;
        return state.qingyi;
    }

    public static void Change(Empire empire, float delta)
    {
        CourtState state = CourtSystem.State(empire);
        if (state == null || delta == 0f) return;
        state.qingyi = Mathf.Clamp(Get(empire) + delta, 0f, 100f);
    }

    // 清议的档：士林归心 / 清议平和 / 清议汹汹
    public static string LevelKey(float value) => value >= 70f ? "court_qingyi_high" : value <= 30f ? "court_qingyi_low" : "court_qingyi_mid";

    public static string[] OptionsOf(CourtAffair affair) => affair?.kind switch
    {
        "mourning" => MourningOptions,
        "diary" => DiaryOptions,
        "wenziyu" => WenziyuOptions,
        "zhishi" => ZhishiOptions,
        "qifu" => QifuOptions,
        "mizhe_open" => MizheOpenOptions,
        "mizhe_leak" => MizheLeakOptions,
        _ => RemonstranceOptions
    };

    public static CourtAffair Pending(Empire empire) => Applies(empire) ? CourtSystem.State(empire)?.affair : null;

    // 守制期间不出仕(ActorExtension.CanServeOffice 问这里)
    public static bool InMourning(PersonalClanIdentity identity) =>
        identity != null && identity.mourning_until > 0d && World.world != null && World.world.getCurWorldTime() < identity.mourning_until;

    #region 每月、每年

    // 朝议每月推进时调(CourtSystem.Tick)：服阕起复、待定的事到时自定
    public static void Tick(Empire empire, CourtState state, double now)
    {
        if (!Applies(empire)) return;
        if (state.qingyi < 0f) state.qingyi = Neutral;
        state.mourners ??= new List<CourtMourner>();
        for (int i = state.mourners.Count - 1; i >= 0; i--)
        {
            CourtMourner mourner = state.mourners[i];
            if (mourner == null || now < mourner.until) continue;
            state.mourners.RemoveAt(i);
            Return(empire, state, mourner);
        }
        TrackEmperor(empire, state);
        CourtAffair affair = state.affair;
        if (affair == null) return;
        if (!Valid(empire, affair))
        {
            state.affair = null;
            return;
        }
        int months = Date.getMonthsSince(affair.since);
        string[] options = OptionsOf(affair);
        if (months >= AffairMonths) Resolve(empire, options[options.Length - 1], false);
        else if (months >= 1 && !TerminalHost.HoldsAffair(empire) && !AiRulerBook.HoldsAffair(empire, affair)) Resolve(empire, AiChoice(empire, affair), false);
    }

    // 朝议的年度结算调(CourtSystem.YearlyIfDue)
    public static void Yearly(Empire empire, CourtState state, List<FixedFaction> factions)
    {
        if (!Applies(empire)) return;
        float value = Get(empire);
        // 君主的性情：暴君年年失士林之心，明君年年得之
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(empire);
        float lean = grade == RulerQualitySystem.Grade.Tyrant ? -3f : grade == RulerQualitySystem.Grade.Wise ? 2f : 0f;
        // 台谏合一：言路开，清议回落到的中线抬高(见 SongStatecraft)
        state.qingyi = Mathf.Clamp(value + (SongStatecraft.QingyiCenter(empire) - value) * Drift + lean, 0f, 100f);
        value = state.qingyi;
        if (value >= 70f) empire.AddMandate(1);
        else if (value <= 15f) empire.AddMandate(-2);
        else if (value <= 30f) empire.AddMandate(-1);
        // 文字狱之后士林寒心：清议年年再跌、各派怨望再涨
        bool chilled = state.chill_until > 0d && World.world.getCurWorldTime() < state.chill_until;
        if (chilled) state.qingyi = value = Mathf.Max(0f, value - 3f);
        float grievance = (value <= 30f ? 3f : value >= 70f ? -2f : 0f) + (chilled ? 2f : 0f);
        if (grievance != 0f)
            foreach (FixedFaction faction in factions)
            {
                CourtFactionState data = CourtSystem.FactionState(empire, faction);
                data.grievance = Mathf.Clamp(data.grievance + grievance, 0f, 100f);
            }
        // 皇帝要观起居注、有人告发文字之过(一年至多起一件)
        if (state.affair == null && Has(empire, "diary")) TryDiary(empire, state);
        if (state.affair == null && Has(empire, "wenziyu")) TryWenziyu(empire, state, factions);
        // 老臣乞骸骨、起复致仕之臣、密折
        ElderYearly(empire, state, factions);
    }

    #endregion

    #region 丁忧

    // 人物身故时调(PersonDeath)：亡者在朝为官的子女丁忧
    public static void OnDeath(PersonView dead, PersonalClanIdentity identity)
    {
        if (identity?.children == null || identity.children.Count == 0 || World.world == null) return;
        bool mother = dead.Sex == ActorSex.Female;
        foreach (long childId in identity.children.ToList())
        {
            PersonView child = PersonView.Of(SpecificClanManager.getPerson(childId));
            if (!child.Alive) continue;
            OfficeObject office = child.GetOffice();
            Empire empire = CourtEmpire(office);
            if (empire == null || !Has(empire, "mourning")) continue;
            // 皇帝本人不丁忧(在位君主的丧礼另是一回事)
            if (empire.EmperorPerson.Alive && empire.EmperorPerson.Identity?.id == child.Identity?.id) continue;
            CourtState state = CourtSystem.State(empire);
            var affair = new CourtAffair
            {
                kind = "mourning", since = World.world.getCurWorldTime(), actor = child.Id, kin = child.Identity?.id ?? -1L,
                name = child.Name, office = office.OfficeID, mother = mother
            };
            CourtSystem.Log(state, "court_log_mourning_ask", OfficeName(office), child.Name, CourtCustoms.Text(mother ? "court_parent_mother" : "court_parent_father", empire));
            LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} {child.Name} 丁忧，清议 {Get(empire):0}");
            // 已有一件待定的：这件不再请旨，照礼去官守制
            if (state.affair != null) Mourn(empire, state, affair, child, office);
            else state.affair = affair;
        }
    }

    // 官职是哪个华夏朝廷的中枢官(核心国的中枢与各部，不含后宫、君位)
    private static Empire CourtEmpire(OfficeObject office)
    {
        if (office == null || office.ThroneRealm != null || office.meta_object is not Kingdom realm) return null;
        Empire empire = realm.GetEmpire();
        if (empire?.data?.centerOffice == null || empire.CoreKingdom != realm) return null;
        var center = empire.data.centerOffice;
        bool central = (center.CoreOffices?.Contains(office.OfficeID) ?? false) || (center.Divisions?.Contains(office.OfficeID) ?? false);
        return central ? empire : null;
    }

    private static string OfficeName(OfficeObject office)
    {
        try
        {
            return office?.GetName() ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    // 准其守制：去官，记下守制到何时
    private static string Mourn(Empire empire, CourtState state, CourtAffair affair, PersonView person, OfficeObject office)
    {
        double until = World.world.getCurWorldTime() + MourningMonths * 5d;
        if (person.Identity != null) person.Identity.mourning_until = until;
        string officeName = OfficeName(office);
        if (office != null && office.GetHolder().Id == person.Id) office.RemoveActor();
        state.mourners ??= new List<CourtMourner>();
        state.mourners.Add(new CourtMourner { actor = person.Id, kin = person.Identity?.id ?? -1L, name = person.Name, office = affair.office, until = until });
        Change(empire, 2f);
        return CourtSystem.Log(state, "court_log_mourning_grant", person.Name, officeName);
    }

    // 服阕：原职空着就起复原职，不然候补
    private static void Return(Empire empire, CourtState state, CourtMourner mourner)
    {
        PersonView person = PersonView.Of(mourner.actor, mourner.kin);
        if (person.Identity != null) person.Identity.mourning_until = -1d;
        if (!person.Alive || person.IsOnOffice()) return;
        if (OfficeManager.Offices.TryGetValue(mourner.office, out OfficeObject office) && office != null && office.actor_id <= 0 &&
            office.Accepts(person))
        {
            office.SetPerson(person);
            if (office.GetHolder().Id == person.Id)
            {
                CourtSystem.Log(state, "court_log_mourning_return_office", person.Name, OfficeName(office));
                return;
            }
        }
        if (person.Virtual) EmpireCraft.Scripts.HelperFunc.OfficeCandidateRoster.Remember(person);
        CourtSystem.Log(state, "court_log_mourning_return_pool", person.Name);
    }

    #endregion

    #region 死谏、伏阙

    // 皇帝亲批要驳回时问这里(CourtSystem.Decide)：众望所归的奏议，提议一派有人以死相争。起了就返回 true，奏议先压着等定夺
    public static bool TryRemonstrate(Empire empire, CourtState state, CourtMemorial memorial, FixedFaction proposer)
    {
        if (!Has(empire, "remon") || state.affair != null || proposer == null || memorial == null) return false;
        float support = memorial.support < 0f ? 0f : memorial.support;
        if (support < SijianSupport) return false;
        float chance = Mathf.Clamp(0.2f + (support - SijianSupport) / 80f + (Get(empire) - Neutral) / 200f, 0f, 0.7f);
        if (Random.value >= chance) return false;
        PersonView speaker = proposer.MemberViews.Where(person => person.Alive && person.IsOnOffice() &&
                                                                  person.Id != empire.EmperorPerson.Id)
            .OrderByDescending(person => CourtSystem.Competence(person) + Random.value * 10f).FirstOrDefault();
        if (!speaker.Alive) return false;
        string kind = support >= FuqueSupport ? "fuque" : "sijian";
        state.affair = new CourtAffair
        {
            kind = kind, since = World.world.getCurWorldTime(), actor = speaker.Id, kin = speaker.Identity?.id ?? -1L, name = speaker.Name,
            claim = memorial.claim, faction = proposer.GetID()
        };
        memorial.decision = "remonstrance";
        memorial.stage = 3;
        memorial.shelved_once = true;
        memorial.stage_time = World.world.getCurWorldTime();
        CourtSystem.Log(state, "court_log_" + kind, speaker.Name, proposer.Name, IssueName(empire, memorial.claim));
        LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} {speaker.Name} {kind}，赞成 {support:0}，清议 {Get(empire):0}");
        return true;
    }

    private static string IssueName(Empire empire, string claim) =>
        Enum.TryParse(claim, out TemporaryFactionType type) ? CourtSystem.IssueName(type, empire) : claim ?? "";

    #endregion

    #region 定夺

    private static bool Valid(Empire empire, CourtAffair affair)
    {
        if (affair.kind == "mourning")
        {
            PersonView person = PersonView.Of(affair.actor, affair.kin);
            return person.Alive && OfficeManager.Offices.TryGetValue(affair.office, out OfficeObject office) && office.GetHolder().Id == person.Id;
        }
        if (affair.kind is "diary" or "wenziyu") return ValidMore(empire, affair);
        if (ElderKind(affair.kind)) return ValidElder(empire, affair);
        CourtMemorial memorial = CourtSystem.State(empire)?.memorial;
        return memorial != null && memorial.decision == "remonstrance" && memorial.claim == affair.claim;
    }

    // 待定之事的说明(朝局页、手机终端)
    public static string Describe(Empire empire, CourtAffair affair)
    {
        if (affair == null) return "";
        if (affair.kind == "mourning")
        {
            OfficeManager.Offices.TryGetValue(affair.office, out OfficeObject office);
            return string.Format(CourtCustoms.Text("court_affair_mourning", empire), OfficeName(office), affair.name,
                CourtCustoms.Text(affair.mother ? "court_parent_mother" : "court_parent_father", empire), MourningMonths);
        }
        if (affair.kind is "diary" or "wenziyu") return DescribeMore(empire, affair);
        if (ElderKind(affair.kind)) return DescribeElder(empire, affair);
        string faction = CourtSystem.FindFaction(empire, affair.faction)?.Name ?? "";
        return string.Format(CourtCustoms.Text("court_affair_" + affair.kind, empire), affair.name, faction, IssueName(empire, affair.claim));
    }

    public static int Cost(Empire empire, string option) =>
        option is "duoqing_rites" or "grant_gold" ? RitesPerCity * Math.Max(1, empire?.CoreKingdom?.cities?.Count ?? 1) : 0;

    // 照皇帝性情、事情轻重自定
    private static string AiChoice(Empire empire, CourtAffair affair)
    {
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(empire);
        if (affair.kind is "diary" or "wenziyu") return AiChoiceMore(empire, affair, grade);
        if (ElderKind(affair.kind)) return AiChoiceElder(empire, affair, grade);
        if (affair.kind == "mourning")
        {
            PersonView person = PersonView.Of(affair.actor, affair.kin);
            bool key = CourtSystem.CouncilPeople(empire).Any(other => other.Id == person.Id) ||
                       CourtSystem.AgendaSetterPerson(empire).Id == person.Id || CourtSystem.MinisterPerson(empire).Id == person.Id;
            float retain = (key ? 0.45f : 0.08f) + (CorpsSystem.IsAtWar(empire.CoreKingdom) ? 0.15f : 0f) +
                           (grade == RulerQualitySystem.Grade.Tyrant ? 0.2f : 0f);
            if (Random.value >= retain) return "grant";
            return empire.CoreKingdom.GetMoney() >= Cost(empire, "duoqing_rites") && Random.value < 0.5f ? "duoqing_rites" : "duoqing";
        }
        float yield = 0.3f, flog = 0.2f;
        if (grade == RulerQualitySystem.Grade.Tyrant) (yield, flog) = (0.1f, 0.6f);
        else if (grade == RulerQualitySystem.Grade.Wise) (yield, flog) = (0.55f, 0.1f);
        if (empire.Legitimacy < 40) yield += 0.15f;
        yield += (Get(empire) - Neutral) / 200f;
        float roll = Random.value;
        return roll < yield ? "yield" : roll < yield + flog ? "flog" : "shelve";
    }

    // 定夺(神力、手机终端、自定都走这里)；paid：费用已由调用方付过(手机终端)。返回纪事
    public static string Resolve(Empire empire, string option, bool paid)
    {
        CourtState state = CourtSystem.State(empire);
        CourtAffair affair = state?.affair;
        if (affair == null || !OptionsOf(affair).Contains(option)) return null;
        state.affair = null;
        if (!Valid(empire, affair)) return null;
        LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} {affair.kind} {affair.name} → {option}");
        PersonView person = PersonView.Of(affair.actor, affair.kin);
        if (affair.kind is "diary" or "wenziyu") return ResolveMore(empire, state, affair, person, option);
        if (ElderKind(affair.kind)) return ResolveElder(empire, state, affair, person, option, paid);
        if (affair.kind == "mourning")
        {
            OfficeManager.Offices.TryGetValue(affair.office, out OfficeObject office);
            switch (option)
            {
                case "duoqing_rites":
                    int cost = Cost(empire, option);
                    if (!paid && empire.CoreKingdom.GetMoney() < cost) goto case "duoqing";
                    if (!paid) empire.CoreKingdom.SubMoney(cost, TreasuryCategory.Rites);
                    Change(empire, -4f);
                    person.AddRenown(-10);
                    return CourtSystem.Log(state, "court_log_duoqing_rites", person.Name, OfficeName(office));
                case "duoqing":
                    Change(empire, -8f);
                    Record(empire, "court_diary_duoqing", person.Name);
                    person.AddRenown(-20);
                    // 夺情授人以柄：别派攒下弹劾的本钱
                    FixedFaction own = CourtSystem.FactionOf(empire, person);
                    foreach (FixedFaction faction in CourtSystem.Factions(empire))
                        if (faction != own)
                        {
                            CourtFactionState data = CourtSystem.FactionState(empire, faction);
                            data.capital = Mathf.Min(100f, data.capital + 4f);
                        }
                    return CourtSystem.Log(state, "court_log_duoqing", person.Name, OfficeName(office));
                default:
                    return Mourn(empire, state, affair, person, office);
            }
        }
        string emperor = empire.EmperorPerson.Alive ? empire.EmperorPerson.Name : "";
        switch (option)
        {
            case "yield":
                Change(empire, 6f);
                empire.AddMandate(-2);
                person.AddRenown(30);
                CourtSystem.Log(state, "court_log_remon_yield", emperor, person.Name);
                CourtSystem.YieldToRemonstrance(empire);
                return state.log.FirstOrDefault()?.text;
            case "flog":
            {
                // 伏阙是一群人挨打，打死一人的机会大些
                bool dies = Random.value < (affair.kind == "fuque" ? 0.5f : 0.35f);
                person.AddRenown(dies ? 80 : 40);
                Change(empire, dies ? -20f : -12f);
                Record(empire, dies ? "court_diary_flog_dead" : "court_diary_flog", person.Name);
                if (dies) Flog(empire, person);
                return CourtSystem.RejectAfterRemonstrance(empire, dies ? "court_log_remon_flog_dead" : "court_log_remon_flog", 15f, person.Name);
            }
            default:
                Change(empire, -5f);
                return CourtSystem.RejectAfterRemonstrance(empire, "court_log_remon_shelve", 8f, person.Name);
        }
    }

    private static void Flog(Empire empire, PersonView victim)
    {
        string cause = CourtCustoms.Text("court_death_flogged", empire);
        PersonView killer = empire.EmperorPerson;
        if (victim.Body != null) BiographySystem.Kill(victim.Body, cause, killer, kind: DeathKind.Killed);
        else if (victim.Identity != null) VirtualGenealogySystem.Kill(victim.Identity, cause, true, killer, kind: DeathKind.Killed);
    }

    #endregion
}
