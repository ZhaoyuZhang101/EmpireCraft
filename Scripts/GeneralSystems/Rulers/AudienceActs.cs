#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell.Pages;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 问完之后的一种处置。Why 是眼下办不成的缘由(本地化键，空 = 办得成)
public sealed class AudienceDeed
{
    public string Icon = "", Name = "", Effect = "", Why;
    // 办了是好是坏：1 好、-1 坏、0 平
    public int Tone;
    // 记进旧录；去别处谈的(议和台、对质)不记
    public bool Keeps = true;
    public Action Run;
}

// 处置：话说得再好听也不作数，这里办的才作数。后果走现成的各系统——派系圣眷与怨望、名望、刑狱、恩怨、军饷、外交
public static class AudienceActs
{
    private const double Year = 60d;
    private static AudienceRules Rules => AudienceBook.Rules;
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static string Signed(int value) => value > 0 ? "+" + value : value.ToString();

    private static bool Within(double at, double years) => at >= 0d && World.world.getCurWorldTime() - at < years * Year;
    private static bool Judged(PersonView who) => AudienceBook.Of(who.Identity.id) is { } record && Within(record.judged, Rules.judge_gap_years);
    public static bool Feasted(AudienceGuest guest) => AudienceBook.Of(guest.Who.Identity.id) is { } record && Within(record.feasted, 1d);

    // 赏罚落在他那一派的圣眷上；没有派系的只动名望
    private static string Weigh(AudienceGuest guest, int favor, int renown) =>
        guest.Faction != null && favor != 0 ? F("audience_fx_favor", Signed(favor)) : F("audience_fx_renown", Signed(renown));

    private static void Sway(AudienceGuest guest, int favor, int renown, int grievance = 0)
    {
        if (guest.Faction is { } faction)
        {
            Empire empire = guest.Host.GetEmpire();
            if (favor != 0) CourtSystem.AdjustFaction(empire, faction, "favor", favor);
            if (grievance != 0) CourtSystem.AdjustFaction(empire, faction, "grievance", grievance);
        }
        if (renown != 0) guest.Who.AddRenown(renown);
    }

    private static void Judge(params AudienceGuest[] guests)
    {
        foreach (AudienceGuest guest in guests) AudienceBook.Open(guest.Who.Identity.id).judged = World.world.getCurWorldTime();
    }

    // 办一件：记在最近一回问答上
    public static void Do(AudienceDeed deed, params AudienceGuest[] guests)
    {
        if (deed.Why != null) return;
        deed.Run();
        if (deed.Keeps)
            foreach (AudienceGuest guest in guests)
                if (AudienceBook.Of(guest.Who.Identity.id)?.turns.LastOrDefault() is { } turn) turn.deal = deed.Name;
        AudienceBook.Touch();
    }

    // ───────── 单问 ─────────
    public static List<AudienceDeed> Of(AudienceGuest guest)
    {
        if (guest.Envoy) return OfEnvoy(guest);
        if (guest.Scribe) return new List<AudienceDeed>();
        string judged = Judged(guest.Who) ? "audience_why_judged" : null;
        int crimes = AudienceFacts.CrimesOf(guest.Who);
        PersonView against = Against(guest);
        return new List<AudienceDeed>
        {
            new()
            {
                Icon = "wine", Name = LM.Get("audience_praise"), Effect = Weigh(guest, Rules.praise_favor, Rules.praise_renown), Tone = 1, Why = judged, Run = () =>
                {
                    Sway(guest, Rules.praise_favor, Rules.praise_renown);
                    Judge(guest);
                }
            },
            new()
            {
                Icon = "veto", Name = LM.Get("audience_rebuke"), Effect = Weigh(guest, Rules.rebuke_favor, Rules.rebuke_renown), Tone = -1, Why = judged, Run = () =>
                {
                    Sway(guest, Rules.rebuke_favor, Rules.rebuke_renown);
                    Judge(guest);
                }
            },
            new()
            {
                Icon = "sentencing", Name = LM.Get("audience_trial"), Effect = F("audience_fx_crimes", crimes), Tone = crimes > 0 ? -1 : 0, Why = crimes == 0 ? "audience_why_no_crime" : null,
                Run = () => EmpireLawSystem.GodTrial(guest.Who)
            },
            new()
            {
                Icon = "hu", Name = against.Alive ? F("audience_face_with", against.Name) : LM.Get("audience_face"), Effect = LM.Get("audience_fx_face"), Keeps = false,
                Why = against.Alive ? null : "audience_why_no_rival", Run = () => AudiencePage.OpenFace(guest.Host, guest.Who, against)
            }
        };
    }

    // 跟谁对质：他话里推到头上的那位，没有就是同朝的仇家
    private static PersonView Against(AudienceGuest guest)
    {
        long accused = AudienceBook.Of(guest.Who.Identity.id)?.turns.LastOrDefault()?.accuse ?? -1L;
        IEnumerable<long> rivals = (guest.Who.Identity.ties ?? new List<PersonalTie>()).Where(tie => tie is { kind: PersonalTieSystem.Rival }).Select(tie => tie.other);
        foreach (long id in new[] { accused }.Concat(rivals))
            if (id >= 0 && id != guest.Who.Identity.id && Audience.GuestOf(SpecificClanManager.getPerson(id)) is { Envoy: false, Scribe: false } other && other.Host == guest.Host &&
                Audience.Why(other) == null) return other.Who;
        return default;
    }

    // ───────── 对质 ─────────
    public static List<AudienceDeed> OfPair(AudienceGuest a, AudienceGuest b)
    {
        string judged = Judged(a.Who) || Judged(b.Who) ? "audience_why_judged" : null;
        AudienceDeed Believe(AudienceGuest right, AudienceGuest wrong) => new()
        {
            Icon = "hands", Name = F("audience_believe", right.Who.Name), Effect = wrong.Who.Name + " " + Weigh(wrong, Rules.doubt_favor, -Rules.believe_renown), Tone = -1, Why = judged, Run = () =>
            {
                Sway(wrong, Rules.doubt_favor, -Rules.believe_renown, Rules.doubt_grievance);
                Sway(right, 0, Rules.believe_renown);
                PersonalTieSystem.MakeRivals(right.Who, wrong.Who, "audience");
                Judge(a, b);
            }
        };
        var deeds = new List<AudienceDeed> { Believe(a, b), Believe(b, a) };
        Kingdom owed = new[] { a, b }.Select(guest => AudienceFacts.ArmyOf(guest.Who).realm).FirstOrDefault(realm => realm != null && CorpsSystem.Unpaid(realm));
        if (owed != null)
        {
            int cost = Arrears(owed);
            deeds.Add(new AudienceDeed
            {
                Icon = "cash_coins", Name = LM.Get("audience_pay"), Effect = F("audience_fx_money", -cost), Why = a.Host.GetMoney() < cost ? "statecraft_reason_no_money" : null,
                Run = () => PayArrears(a.Host, owed, cost)
            });
        }
        else
        {
            bool feud = PersonalTieSystem.TieOf(a.Who.Identity, b.Who.Identity.id)?.kind == PersonalTieSystem.Rival;
            deeds.Add(new AudienceDeed
            {
                Icon = "wine", Name = LM.Get("audience_reconcile"), Effect = LM.Get("audience_fx_reconcile"), Tone = 1, Why = judged ?? (feud ? null : "audience_why_no_feud"), Run = () =>
                {
                    PersonalTieSystem.Reconcile(a.Who.Identity, b.Who.Identity);
                    Judge(a, b);
                }
            });
        }
        deeds.Add(new AudienceDeed
        {
            Icon = "veto", Name = LM.Get("audience_both"), Effect = Weigh(a, Rules.both_favor, Rules.both_favor), Tone = -1, Why = judged, Run = () =>
            {
                // 同一派的只扣一回圣眷
                bool same = a.Faction != null && b.Faction == a.Faction;
                Sway(a, Rules.both_favor, Rules.both_favor);
                Sway(b, same ? 0 : Rules.both_favor, Rules.both_favor);
                Judge(a, b);
            }
        });
        return deeds;
    }

    // 补发欠饷要多少：照月结的军费算，欠几个月补几个月，至多一年
    private static int Arrears(Kingdom realm)
    {
        var data = realm.GetOrCreate();
        float soldiers = CorpsSystem.Of(realm).Sum(corps => Math.Max(0f, corps.strength) * CorpsArmSystem.Upkeep(CorpsArmSystem.Of(corps)));
        return Math.Max(1, (int)Math.Ceiling(CityStabilityRules.CorpsAnnual(soldiers, CorpsSystem.IsAtWar(realm)) / 12d * Math.Min(12, Math.Max(1, data.corps_unpaid_months)) *
                                             data.corps_pay_shortfall));
    }

    private static void PayArrears(Kingdom host, Kingdom realm, int cost)
    {
        host.SubMoney(cost, TreasuryCategory.Military);
        List<CorpsData> all = CorpsSystem.Of(realm);
        float strength = Math.Max(1f, all.Sum(corps => Math.Max(0f, corps.strength)));
        // 饷银落到各军的驻地，同每月发饷
        foreach (CorpsData corps in all)
        {
            int share = (int)(cost * Math.Max(0f, corps.strength) / strength);
            if (share > 0 && CorpsSystem.Home(corps) is { } home) EnterpriseSystem.ReturnToLocal(home, share);
        }
        var data = realm.GetOrCreate();
        data.corps_pay_shortfall = 0f;
        data.corps_unpaid_months = 0;
    }

    // ───────── 来使 ─────────
    private static int Cities(Kingdom realm) => Math.Max(1, realm.cities?.Count ?? 1);
    public static int AidCost(Kingdom host, Kingdom from) => Rules.aid_per_city * Math.Min(Cities(host), Cities(from));

    private static List<AudienceDeed> OfEnvoy(AudienceGuest guest)
    {
        Kingdom host = guest.Host, from = guest.From;
        string gone = AudienceBook.SentHome(host, from) ? "audience_why_sent_home" : null;
        var deeds = new List<AudienceDeed>();
        if (guest.Purpose != "peace")
        {
            bool aid = guest.Purpose == "aid";
            int cost = aid ? AidCost(host, from) : 0;
            deeds.Add(new AudienceDeed
            {
                Icon = aid ? "cash_coins" : "hands", Name = LM.Get("audience_grant_" + guest.Purpose), Tone = aid ? -1 : 1,
                Why = gone ?? (aid ? host.GetMoney() < cost ? "statecraft_reason_no_money" : null : AudienceRoster.Blocked(guest.Purpose, host, from)),
                Effect = aid ? F("audience_fx_money", -cost) : LM.Get("audience_fx_grant"), Run = () =>
                {
                    if (aid)
                    {
                        host.SubMoney(cost, TreasuryCategory.Diplomacy);
                        from.AddMoney(cost, TreasuryCategory.Diplomacy);
                        AudienceBook.Shift(host, from, Rules.aid_opinion);
                    }
                    // 借道是来使一方借我们的道
                    else if (guest.Purpose == "access") DiplomacyActions.Do(AiRulerActs.Diplomacy("access_short"), from, host, WarGoal.None);
                    else DiplomacyActions.Do(AiRulerActs.Diplomacy(guest.Purpose), host, from, WarGoal.None);
                    AudienceBook.SendHome(host, from);
                }
            });
        }
        War war = AiRulerActs.WarBetween(host, from);
        deeds.Add(new AudienceDeed
        {
            Icon = "envoy", Name = LM.Get("audience_table"), Effect = LM.Get(war != null ? "audience_fx_table" : "audience_fx_diplomacy"), Keeps = false, Run = () =>
            {
                if (war != null) WarInfoWindow.Open(war, WarInfoWindow.Page.Peace);
                else DiplomacyWindow.Open(host, from);
            }
        });
        deeds.Add(new AudienceDeed
        {
            Icon = "broken_chain", Name = LM.Get("audience_decline"), Effect = F("audience_fx_opinion", Signed(Rules.decline_opinion)), Tone = -1, Why = gone, Run = () =>
            {
                AudienceBook.Shift(host, from, Rules.decline_opinion);
                AudienceBook.SendHome(host, from);
            }
        });
        int feast = Rules.feast_per_city * Cities(host);
        deeds.Add(new AudienceDeed
        {
            Icon = "wine", Name = LM.Get("audience_feast"), Effect = F("audience_fx_feast", -feast, Signed(Rules.feast_opinion)), Tone = 1,
            Why = gone ?? (Feasted(guest) ? "audience_why_feasted" : host.GetMoney() < feast ? "statecraft_reason_no_money" : null), Run = () =>
            {
                host.SubMoney(feast, TreasuryCategory.Diplomacy);
                AudienceBook.Shift(host, from, Rules.feast_opinion);
                AudienceBook.Open(guest.Who.Identity.id).feasted = World.world.getCurWorldTime();
            }
        });
        return deeds;
    }
}
#endif
