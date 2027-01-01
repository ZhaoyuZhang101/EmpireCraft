using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方封建王国的王室司法：审案的权本在各地领主手里，国王派法官巡回去抢。
//   · 每座伯爵领记王室审案的份额(0～100)：王权够就一年年推开，领主的私兵越多越推不动，王权一垮就退回去；
//   · 份额大了领主会抗命：国王压得住就罚钱，压不住就丢份额、丢王权；
//   · 份额换来诉讼费、王权和地方安定；
//   · 王权够、法官走得开的国王可以编一部通行全国的法典，编几年；编成后安定、增王权，编者留名，邻国会照抄；年深日久慢慢过时。
public static class JusticeSystem
{
    private static JusticeRules Rules => JusticeRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static float Roll => UnityEngine.Random.value;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    public static bool Applies(Kingdom kingdom) => Rules.enabled && RoyalPower.Applies(kingdom) && WesternRealm.Applies(kingdom);

    private static IEnumerable<City> Fiefs(Kingdom kingdom) => kingdom.cities.Where(city => Alive(city) && city != kingdom.capital);

    // 王室审几分的案：都城全归国王，伯爵领看法官走到哪一步
    public static float Court(City city) => !Alive(city) || !Applies(city.kingdom) ? 0f : city == city.kingdom.capital ? 100f : city.GetOrCreate().crown_court;

    public static float Average(Kingdom kingdom) => Applies(kingdom) ? Fiefs(kingdom).Select(Court).DefaultIfEmpty(0f).Average() : 0f;

    // 法典顶几成用(0 = 没有)
    public static float Code(Kingdom kingdom) => Applies(kingdom) && kingdom.GetOrCreate().law_code is { } code ? Rules.Code(Date.getYearsSince(code.since), code.from >= 0L) : 0f;

    // 王权另加几分(见 RoyalPower.Target)
    public static float PowerShift(Kingdom kingdom) => Applies(kingdom) ? Rules.Power(Average(kingdom), Code(kingdom)) : 0f;

    // 城里安定度另加几分(见 CityStabilitySystem.LocalPressures)
    public static float StabilityGain(City city) => Alive(city) && Applies(city.kingdom) ? Rules.Calm(city == city.kingdom.capital ? 0f : Court(city), Code(city.kingdom)) : 0f;

    #region 每年：巡回、抗命、诉讼费

    public static void Yearly(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (!Applies(kingdom))
        {
            data.law_draft = null;
            return;
        }
        float power = RoyalPower.Of(kingdom), code = Code(kingdom);
        bool seated = Presides(kingdom);
        long fees = 0L;
        foreach (City city in Fiefs(kingdom).ToList())
        {
            CityExtension.CityExtraData fief = city.GetOrCreate();
            float held = RoyalPower.PrivateShare(city);
            // 没有国王坐镇，法官派不出去
            fief.crown_court = Rules.Court(fief.crown_court, seated ? power : 0f, held, code);
            if (seated && Roll < Rules.Defy(fief.crown_court, held)) Defy(kingdom, city, power);
            fees += Merchants.Take(city, Rules.Fines(CityPopulationSystem.Households(city), fief.crown_court));
        }
        if (fees > 0L) kingdom.AddMoney(Merchants.Int(fees), TreasuryCategory.CourtFees);
        Draft(kingdom, data);
        if (data.law_code == null && data.law_draft == null && Roll < Rules.borrow_chance) Borrow(kingdom);
    }

    private static bool Presides(Kingdom kingdom) => kingdom.HasRulerPerson() && kingdom.RulerPerson().Alive && !RoyalCaptivity.IsCaptive(kingdom) &&
        !RulerQualitySystem.IsMinor(kingdom.RulerPerson()) && RelicSystem.Trip(kingdom) == null;

    // 领主把国王的法官赶出去
    private static void Defy(Kingdom kingdom, City city, float power)
    {
        PersonView lord = RoyalPower.SeatOf(city).LeaderPerson();
        if (!lord.Alive) return;
        if (Roll < power / 100f)
        {
            long fine = Merchants.Take(city, (long)(Merchants.Cash(city) * (double)Rules.defy_fine));
            if (fine > 0L) kingdom.AddMoney(Merchants.Int(fine), TreasuryCategory.CourtFees);
            Tell(kingdom, lord, "justice_defy_fined", lord.Name, city.GetCityName(), MoneyDisplay.Format(fine));
            return;
        }
        CityExtension.CityExtraData fief = city.GetOrCreate();
        fief.crown_court = global::System.Math.Max(0f, fief.crown_court - Rules.defy_lost);
        RoyalPower.Shift(kingdom, -Rules.defy_power);
        Tell(kingdom, lord, "justice_defied", lord.Name, city.GetCityName());
    }

    #endregion

    #region 法典

    public static int DraftCost(Kingdom kingdom) => Rules.DraftCost(StateDebtSystem.AnnualStableIncome(kingdom));

    // 不能编的缘由(文案键)，能编为空
    public static string DraftBlocker(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return "justice_blocked_realm";
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (data.law_draft != null) return "justice_blocked_drafting";
        if (!Presides(kingdom)) return "justice_blocked_ruler";
        // 抄来的随时可以换成自己的
        if (data.law_code is { from: < 0L } code && Date.getYearsSince(code.since) < Rules.renew_years) return "justice_blocked_recent";
        if (RoyalPower.Of(kingdom) < Rules.draft_power) return "justice_blocked_power";
        if (Average(kingdom) < Rules.draft_court) return "justice_blocked_court";
        return kingdom.GetMoney() < DraftCost(kingdom) * (double)Rules.draft_reserve ? "justice_blocked_money" : null;
    }

    public static bool Begin(Kingdom kingdom)
    {
        if (DraftBlocker(kingdom) != null) return false;
        PersonView ruler = kingdom.RulerPerson();
        int cost = DraftCost(kingdom);
        kingdom.SubMoney(cost, TreasuryCategory.Administration);
        kingdom.capital.AddMoney(cost);
        kingdom.GetOrCreate().law_draft = new LawDraft { ruler = ruler.Identity?.id ?? -1L, since = Now };
        Tell(kingdom, ruler, "justice_draft_begun", ruler.Name, kingdom.GetKingdomName());
        return true;
    }

    private static void Draft(Kingdom kingdom, KingdomExtension.KingdomExtraData data)
    {
        if (data.law_draft is not { } draft)
        {
            if (!Terminal.TerminalHost.Governs(kingdom) && Roll < Rules.draft_chance * (RulerQualitySystem.Of(kingdom) == RulerQualitySystem.Grade.Wise ? 2f : 1f)) Begin(kingdom);
            return;
        }
        if (!Presides(kingdom)) return;
        PersonView ruler = kingdom.RulerPerson();
        long id = ruler.Identity?.id ?? -1L;
        if (draft.ruler != id)
        {
            // 新王未必接着编
            if (Roll < Rules.draft_drop)
            {
                data.law_draft = null;
                Tell(kingdom, ruler, "justice_draft_dropped", ruler.Name, kingdom.GetKingdomName());
                return;
            }
            draft.ruler = id;
        }
        if (Date.getYearsSince(draft.since) < Rules.draft_years) return;
        data.law_draft = null;
        data.law_code = new LawCode { maker = id, maker_name = ruler.Name, since = Now };
        ruler.AddRenown(Rules.maker_renown);
        Tell(kingdom, ruler, "justice_code_done", ruler.Name, Title(kingdom), kingdom.GetKingdomName());
    }

    // 没有法典的国照抄邻国的
    private static void Borrow(Kingdom kingdom)
    {
        if (!Presides(kingdom)) return;
        Kingdom source = World.world.kingdoms.list.Where(other => other != kingdom && Applies(other) && other.GetOrCreate().law_code is { from: < 0L } && !other.isEnemy(kingdom) &&
            RoyalMarriageSystem.Nearby(kingdom, other)).OrderByDescending(Code).ThenBy(other => other.id).FirstOrDefault();
        if (source == null) return;
        LawCode code = source.GetOrCreate().law_code;
        kingdom.GetOrCreate().law_code = new LawCode { maker = code.maker, maker_name = code.maker_name, since = Now, from = source.id };
        PersonView maker = PersonView.Of(SpecificClanManager.getPerson(code.maker));
        if (maker.Exists) maker.AddRenown(Rules.borrow_renown);
        Tell(kingdom, maker, "justice_code_borrowed", kingdom.GetKingdomName(), source.GetKingdomName(), Title(kingdom));
    }

    public static string Title(Kingdom kingdom) => kingdom?.data != null && kingdom.GetOrCreate().law_code is { } code ? string.Format(LM.Get("justice_code_name"), code.maker_name) : null;

    #endregion

    #region 界面用

    public static string Text(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return null;
        string text = string.Format(LM.Get("justice_text"), Average(kingdom).ToString("0"));
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (data.law_code is { } code) text += LM.Get("list_separator") + string.Format(LM.Get("justice_text_code"), Title(kingdom), Date.getYearsSince(code.since), (Code(kingdom) * 100f).ToString("0"));
        if (data.law_draft is { } draft) text += LM.Get("list_separator") + string.Format(LM.Get("justice_text_draft"), Date.getYearsSince(draft.since), Rules.draft_years);
        return text;
    }

    #endregion

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][司法] {kingdom.GetKingdomName()}：{text}");
    }
}
