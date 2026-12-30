using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 婚姻无效与私生子(用户 2026-12-31 选定)，只在奉教会的西方世袭之国：
//   · 不是正室所出的是私生子，和他的后人都不在继承次序里；先君没有嫡出的成年儿子时，成年的私生子可以来争位(见 ThroneWarSystem)；
//   · 正室年长而没有儿子，君主求判婚姻无效：有教廷的由教廷判，看近亲与否、交情、谢仪、娘家强不强、教廷在不在娘家手里；
//     没有教廷管着的(正教、新教)本国教会自己判，原先的女儿一并失了名分；
//   · 准了，两人不再是夫妻，前妻入修道院，两国姻盟作废，娘家记恨；不准，过几年再求，宗教改革已成气候的索性与教廷决裂；
//   · 君主老来没有嫡出子女，替私生子求准正；准了入次序，排在嫡出之后。即了位的私生子当即准正。
// 数值在 WedlockRules.json。每年一次，跟着宗室年结(RoyalHouseSystem.YearStages)分帧逐国做，只在主线程
public static class WedlockSystem
{
    private static WedlockRules Rules => WedlockRules.Config;
    private static double Now => World.world.getCurWorldTime();

    #region 查询

    // 奉教会的西方之国
    public static bool Applies(Kingdom kingdom) => Rules.enabled && WesternRealm.Applies(kingdom) && kingdom.hasReligion() && ReligionFaith.IsPapal(kingdom.religion) &&
        !PapacySystem.ElectsRuler(kingdom);

    // 判这种官司的教廷；没有教廷管着的为空，由本国教会自己判
    public static Kingdom See(Kingdom kingdom)
    {
        Religion faith = kingdom?.religion;
        return faith?.data == null || ReligionSphere.IsLocalChurch(faith) || PapacySystem.IsProtestant(faith) ? null : PapacySystem.Papacy(faith);
    }

    // 只有他主持的那一国(兼领几国的只算本国，附庸跟着自己的君主，都各算各的)
    private static bool Seat(Kingdom kingdom, PersonView ruler) => ruler.Exists && KingdomRulers.RealmOf(ruler) == kingdom;

    private static List<PersonalClanIdentity> Children(PersonalClanIdentity person) => SpecificClanManager.getChildren(person).Select(pair => pair.Item2)
        .Where(child => child is { is_alive: true }).Distinct().ToList();

    private static PersonalClanIdentity Wife(PersonalClanIdentity ruler) => ruler != null && ruler.sex == ActorSex.Male && ruler.hasLover() &&
        SpecificClanManager.getPerson(ruler.lover.identity) is { is_alive: true } wife ? wife : null;

    // 替谁求准正：最年长的私生子，没有儿子才轮到女儿
    private static PersonalClanIdentity Favourite(PersonalClanIdentity ruler)
    {
        List<PersonalClanIdentity> children = Children(ruler);
        return children.Any(child => !child.disinherited) ? null : children.Where(child => child.Natural)
            .OrderByDescending(child => child.sex == ActorSex.Male).ThenByDescending(child => child.age).ThenBy(child => child.id).FirstOrDefault();
    }

    public static WedlockCase Pending(Kingdom kingdom) => kingdom?.data != null && kingdom.GetOrCreate().wedlock is { asked_at: >= 0d } open ? open : null;

    // 娘家记恨(见 EmpireCraftOpinionAddition)：main 对 target
    public static int Opinion(Kingdom main, Kingdom target) => main?.data != null && target != null && main.GetOrCreate().wedlock_grievance is { Count: > 0 } book &&
        book.TryGetValue(target.id, out double at) && at <= Now && Date.getYearsSince(at) < Rules.grievance_years ? Rules.grievance_opinion : 0;

    #endregion

    #region 私生子

    // 这一胎算不算私生：父母一方是西方之国的王室，另一方不是正室(正夫)；私生子的后人照旧不在次序里
    internal static bool Illegitimate(PersonalClanIdentity parent, PersonalClanIdentity other, City city)
    {
        if (parent.Natural) return true;
        return Applies(city?.kingdom) && (other == null || parent.lover.identity != other.id && other.lover.identity != parent.id);
    }

    public static bool Enough(Kingdom kingdom, PersonalClanIdentity royal) =>
        Applies(kingdom) && Children(royal).Count(child => child.Natural) >= Rules.affair_most;

    // 君主今年有没有外遇所出(夭折另算，见 RoyalHouseSystem)
    internal static bool Strays(Kingdom kingdom, PersonView ruler) => Applies(kingdom) && Seat(kingdom, ruler) && ruler.Male && ruler.Identity != null &&
        Rules.Strays(ruler.Age, Children(ruler.Identity).Count(child => child.Natural), RulerQualitySystem.Of(ruler) == RulerQualitySystem.Grade.Dissolute,
            UnityEngine.Random.value);

    // 准正：本人与后人都入次序
    public static void Legitimate(PersonalClanIdentity person)
    {
        if (person is not { Natural: true }) return;
        person.birth_status = PersonalClanIdentity.Legitimated;
        person.disinherited = false;
        foreach (PersonalClanIdentity child in SpecificClanManager.getChildren(person).Select(pair => pair.Item2))
        {
            if (child is not { Natural: true }) continue;
            Legitimate(child);
            child.birth_status = PersonalClanIdentity.Lawful;
        }
    }

    private static void Bar(PersonalClanIdentity person)
    {
        if (person == null || person.Natural) return;
        person.birth_status = PersonalClanIdentity.NaturalBorn;
        person.disinherited = true;
    }

    // 来争位的私生子：先君的成年私生子，年长的在前
    public static PersonalClanIdentity Pretender(PersonalClanIdentity dead, int adult) => !Rules.enabled ? null : Children(dead)
        .Where(child => child.Natural && child.sex == ActorSex.Male && child.age >= adult && !EmpireCraftKingdomBehCheckHeir.InJail(child))
        .OrderByDescending(child => child.age).ThenBy(child => child.id).FirstOrDefault();

    #endregion

    #region 官司

    public static void Yearly(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return;
        PersonView ruler = kingdom.RulerPerson();
        PersonalClanIdentity self = ruler.Identity;
        if (self == null || !Seat(kingdom, ruler)) return;
        // 即了位的不论怎么来的，都算正统
        Legitimate(self);
        WedlockCase docket = kingdom.GetOrCreate().wedlock;
        if (docket is { asked_at: >= 0d })
        {
            if (docket.ruler != self.id) docket.asked_at = -1d;
            else if (Date.getYearsSince(docket.asked_at) >= Rules.verdict_years) Judge(kingdom, docket, ruler);
            return;
        }
        if (Terminal.TerminalHost.Governs(kingdom)) return;
        if (Blocker(kingdom, WedlockCase.Annul) == null && Rules.Asks(Children(self).Any(child => !child.disinherited), UnityEngine.Random.value)) Ask(kingdom, WedlockCase.Annul);
        else if (Blocker(kingdom, WedlockCase.Legitimate) == null && Rules.AsksLegit(ruler.Age, UnityEngine.Random.value)) Ask(kingdom, WedlockCase.Legitimate);
    }

    // 递不上去的缘由(文案键)，能递为空
    public static string Blocker(Kingdom kingdom, int kind)
    {
        if (!Applies(kingdom)) return "wedlock_blocked_faith";
        PersonView ruler = kingdom.RulerPerson();
        PersonalClanIdentity self = ruler.Identity;
        if (self == null || !Seat(kingdom, ruler)) return "wedlock_blocked_ruler";
        if (Pending(kingdom) != null) return "wedlock_blocked_pending";
        if (kind == WedlockCase.Annul)
        {
            PersonalClanIdentity wife = Wife(self);
            if (wife == null) return "wedlock_blocked_wife";
            if (!Rules.Grounds(wife.age, ruler.Age, Children(self).Count(child => child.sex == ActorSex.Male && !child.disinherited))) return "wedlock_blocked_grounds";
        }
        else if (Favourite(self) == null) return "wedlock_blocked_child";
        if (See(kingdom) != null && kingdom.GetEmpire() is { } empire && PapacySystem.Applies(empire) && PapacySystem.IsExcommunicated(empire)) return "wedlock_blocked_banned";
        return kingdom.GetOrCreate().wedlock is { denied_at: >= 0d } last && last.denied_kind == kind && last.denied_ruler == self.id &&
               Date.getYearsSince(last.denied_at) < Rules.retry_years ? "wedlock_blocked_denied" : null;
    }

    public static bool Ask(Kingdom kingdom, int kind)
    {
        if (Blocker(kingdom, kind) != null) return false;
        PersonView ruler = kingdom.RulerPerson();
        PersonalClanIdentity person = kind == WedlockCase.Annul ? Wife(ruler.Identity) : Favourite(ruler.Identity);
        WedlockCase docket = kingdom.GetOrCreate().wedlock ??= new WedlockCase();
        docket.kind = kind;
        docket.ruler = ruler.Identity.id;
        docket.person = person.id;
        docket.asked_at = Now;
        docket.paid = Pay(kingdom, See(kingdom), kind);
        Tell(kingdom, ruler, kind == WedlockCase.Annul ? "wedlock_annul_asked" : "wedlock_legit_asked", ruler.Name, person.name, Court(kingdom));
        return true;
    }

    // 谁来判
    public static string Court(Kingdom kingdom) => See(kingdom)?.GetKingdomName() ?? kingdom.religion?.name ?? "";

    // 谢仪：凑得齐才算交了；没有教廷的不用交
    private static bool Pay(Kingdom kingdom, Kingdom see, int kind)
    {
        if (see == null || see == kingdom) return true;
        long gift = (long)(StateDebtSystem.AnnualStableIncome(kingdom) * (kind == WedlockCase.Annul ? Rules.gift_share : Rules.legit_gift));
        if (gift <= 0L) return true;
        if (kingdom.GetMoney() < gift) return false;
        int paid = (int)Math.Min(int.MaxValue, gift);
        kingdom.AddMoney(-paid, TreasuryCategory.Gift);
        see.AddMoney(paid, TreasuryCategory.Gift);
        return true;
    }

    // 正室娘家的国
    private static Kingdom InLaws(Kingdom kingdom, PersonalClanIdentity ruler, PersonalClanIdentity wife) =>
        HeirLine.Couples(kingdom).FirstOrDefault(couple => couple.Ours.id == ruler.id && couple.Theirs.id == wife.id)?.Realm;

    // 眼下几成准(按钮悬停与判决同一个数)
    public static float Odds(Kingdom kingdom, int kind, bool paid)
    {
        Kingdom see = See(kingdom);
        PersonalClanIdentity self = kingdom.RulerPerson().Identity, wife = Wife(self);
        Kingdom home = kind == WedlockCase.Annul && wife != null ? InLaws(kingdom, self, wife) : null, captor = see == null ? null : PapacySystem.Realm(see);
        return Rules.Odds(kind == WedlockCase.Legitimate, see == null || captor == PapacySystem.Realm(kingdom), wife != null && KinshipRules.AreCloseKin(self, wife),
            see == null ? 0f : World.world.diplomacy?.getOpinion(see, kingdom)?.total ?? 0, see == null ? 0f : PapacySystem.Authority(kingdom.religion),
            home != null && WarSituation.SideWarriors(home) > WarSituation.SideWarriors(kingdom), home != null && captor == PapacySystem.Realm(home), paid);
    }

    private static void Judge(Kingdom kingdom, WedlockCase docket, PersonView ruler)
    {
        docket.asked_at = -1d;
        PersonalClanIdentity self = ruler.Identity, person = SpecificClanManager.getPerson(docket.person);
        bool annul = docket.kind == WedlockCase.Annul;
        // 等着判的工夫里人没了、又得了儿子的，这案子不了了之
        if (person is not { is_alive: true } || (annul ? Wife(self) != person || Children(self).Any(child => child.sex == ActorSex.Male && !child.disinherited) : !person.Natural)) return;
        if (UnityEngine.Random.value < Odds(kingdom, docket.kind, docket.paid))
        {
            if (annul) Dissolve(kingdom, ruler, person);
            else
            {
                Legitimate(person);
                Tell(kingdom, PersonView.Of(person), "wedlock_legit_granted", Court(kingdom), person.name, ruler.Name);
            }
            return;
        }
        docket.denied_kind = docket.kind;
        docket.denied_at = Now;
        docket.denied_ruler = self.id;
        Tell(kingdom, ruler, annul ? "wedlock_annul_denied" : "wedlock_legit_denied", Court(kingdom), ruler.Name, person.name);
        if (annul && Defies(kingdom, ruler)) Break(kingdom, ruler, person);
    }

    // 夫妻名分作废
    private static void Dissolve(Kingdom kingdom, PersonView ruler, PersonalClanIdentity wife)
    {
        PersonalClanIdentity self = ruler.Identity;
        bool own = See(kingdom) == null;
        Kingdom home = InLaws(kingdom, self, wife);
        Actor husband = ruler.Body, body = PersonView.Of(wife).Body;
        self.lover = (-1L, -1L);
        wife.lover = (-1L, -1L);
        wife.cloistered = true;
        if (husband?.data != null) husband.lover = null;
        if (body?.data != null) body.lover = null;
        // 本国教会判的，这桩婚事从头不算，女儿也就没了名分；教廷判的照旧算嫡出
        if (own)
            foreach (PersonalClanIdentity child in Children(self).Where(child => child.mother == wife.id && !child.disinherited)) Bar(child);
        Tell(kingdom, ruler, "wedlock_annul_granted", Court(kingdom), ruler.Name, wife.name);
        PersonView.Of(wife).Note(string.Format(LM.Get("wedlock_wife_note"), ruler.Name));
        if (home == null) return;
        kingdom.GetOrCreate().marriage_pacts?.Remove(home.id);
        home.GetOrCreate().marriage_pacts?.Remove(kingdom.id);
        (home.GetOrCreate().wedlock_grievance ??= new Dictionary<long, double>())[kingdom.id] = Now;
        Tell(home, default, "wedlock_grievance_log", home.GetKingdomName(), wife.name, kingdom.GetKingdomName());
    }

    // 敢不敢与教廷决裂：宗教改革已经起来、或本国施行了、或异端传成了气候，君主又不虔诚
    private static bool Defies(Kingdom kingdom, PersonView ruler)
    {
        Religion faith = kingdom.religion;
        if (See(kingdom) == null || PapacySystem.Realm(kingdom) != kingdom || !PapacySystem.ReformableRealm(kingdom) || ruler.HasTrait("pious") || ruler.HasTrait("devout")) return false;
        Empire empire = kingdom.GetEmpire();
        bool ripe = PapacySystem.Reformations(faith).Count > 0 || HeresySystem.Ripe(faith) || empire != null && InstitutionSystem.IsEnacted(empire, PapacySystem.NodeReformation);
        return ripe && UnityEngine.Random.value < Rules.defy_chance;
    }

    private static void Break(Kingdom kingdom, PersonView ruler, PersonalClanIdentity wife)
    {
        Religion old = kingdom.religion;
        Empire empire = kingdom.GetEmpire();
        if (empire != null) PapacySystem.BreakWithRome(empire);
        else if (kingdom.capital != null && KingdomRulerSummon.Take(kingdom, null, out bool fresh) is { } founder)
        {
            try
            {
                PapacySystem.FoundReformedChurch(old, kingdom.capital, founder, PapacySystem.OriginPrince);
            }
            finally
            {
                KingdomRulerSummon.Release(founder, fresh);
            }
        }
        if (kingdom.religion == old || See(kingdom) != null) return;
        ruler = kingdom.RulerPerson();
        if (ruler.Identity == null) return;
        Tell(kingdom, ruler, "wedlock_defied", ruler.Name, kingdom.GetKingdomName(), kingdom.religion.name);
        Dissolve(kingdom, ruler, wife);
    }

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][婚姻] {kingdom.GetKingdomName()}：{text}");
    }

    #endregion
}
