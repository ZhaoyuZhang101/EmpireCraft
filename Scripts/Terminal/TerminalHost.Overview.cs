using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 国势总览(手机竖屏)：一屏看完一国——国号卡(国旗、宗主关系、天下、政体文化宗教、君主与储君、都城)、
// 国力四格(城池、丁口、兵额、库银，数照吏治虚实走 state.figures)、吏治、国中要事、国运。
// 国力排名要扫全图各国，几秒算一回存在席位上；别的都便宜，随国势一起给
public static partial class TerminalHost
{
    private const float OverviewRankSeconds = 5f;

    private static JObject OverviewJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        if (realm?.data == null) return null;
        string culture = CultureService.GetRealmCulture(realm);
        var json = new JObject
        {
            ["kind"] = LM.Get(realm.GetKingdomTypeDisplayKey()),
            ["line"] = string.Join(" · ", new[] { RegimeLine(realm), CultureLine(culture), ReligionLine(realm) }.Where(part => !string.IsNullOrEmpty(part))),
            ["capital"] = realm.hasCapital() ? TerminalIntel.Strip(realm.capital.GetCityName()) : null
        };
        (string standing, string tone) = OverviewStanding(realm);
        json["standing"] = new JObject { ["t"] = standing, ["tone"] = tone };
        Empire empire = realm.GetEmpire();
        City heart = (empire?.CoreKingdom ?? realm).capital;
        EmpireCore lead = heart == null ? null : TianxiaSystem.LeadOf(heart);
        if (lead != null) json["tianxia"] = TerminalIntel.Strip(TianxiaSystem.Name(lead) ?? "");

        // 君主：资质、在位年数、名望
        PersonView ruler = seat.Who;
        if (ruler.Exists)
        {
            JArray grade = GradeRow(ruler, culture);
            json["ruler"] = new JObject
            {
                ["grade"] = grade[1], ["gradeTone"] = grade[2],
                ["reign"] = realm.data.timestamp_king_rule >= 0d ? Date.getYearsSince(realm.data.timestamp_king_rule) : -1,
                ["renown"] = ruler.Renown,
                // 特质格(见 TerminalHost.Traits)：资质在前
                ["traits"] = TraitIds(ruler, new[] { GradeTrait(ruler) })
            };
        }
        // 储君：世袭的才谈立储；没立而有人可立的记进要事
        var alerts = new JArray();
        if (Hereditary(realm))
        {
            PersonView heir = realm.GetHeirPerson();
            if (heir.Alive)
                json["heir"] = new JObject { ["name"] = heir.Name, ["age"] = Math.Max(0, heir.Age), ["look"] = Look(heir, realm), ["pid"] = Pid(heir), ["traits"] = TraitIds(heir) };
            else
            {
                int can = (EmpireCraftKingdomBehCheckHeir.HeirCandidates(realm)?.Count(actor => actor != null && actor.isAlive()) ?? 0) +
                          EmpireCraftKingdomBehCheckHeir.VirtualHeirCandidates(realm).Count();
                json["heir"] = new JObject { ["none"] = true, ["can"] = can };
                if (can > 0)
                    alerts.Add(OverviewAlert("i_heir", LM.Get("terminal_ov_heir_vacant"), string.Format(LM.Get("terminal_ov_heir_can"), can),
                        LM.Get("terminal_ov_heir_go"), "a", "decrees/palace"));
            }
        }
        // 半年财报亏空：还撑几年(报上来的数)
        if (seat.Fiscals.Count > 0 && seat.Fiscals[0]["balance"] is JToken balanceToken)
        {
            long balance = balanceToken.Value<long>();
            if (balance < 0)
            {
                long treasury = Figure(seat, realm.GetTreasuryBalance(), 1, 1, out _);
                double years = treasury <= 0 ? 0d : treasury / (-balance * 2d);
                alerts.Add(OverviewAlert("k_treasury", LM.Get("terminal_ov_deficit"),
                    treasury <= 0 ? string.Format(LM.Get("terminal_ov_deficit_empty"), -balance)
                        : string.Format(LM.Get("terminal_ov_deficit_sub"), -balance, years >= 10d ? "10+" : years.ToString("0.#")),
                    LM.Get("terminal_ov_fiscal_go"), "b", "realm/fiscal"));
            }
        }
        json["alerts"] = alerts;
        // 岁初报上来的数(每年岁计记一回，见 Ledger)：手机上算"比岁初"增减
        if (seat.LedgerYear != int.MinValue)
            json["since"] = new JObject { ["treasury"] = seat.LedgerTreasury, ["people"] = seat.LedgerPeople, ["army"] = seat.LedgerArmy };

        // 国运：时代轨道、在研的头一项
        if (!string.IsNullOrEmpty(culture) && TechnologySystem.IsActiveFor(culture))
        {
            int tier = TechnologySystem.GetEraTier(culture), top = TechnologySystem.MaxEraTier;
            int from = Math.Max(0, Math.Min(tier - 2, top - 4));
            var steps = new JArray();
            for (int step = from; step <= Math.Min(top, from + 4); step++) steps.Add(TechnologySystem.EraName(step));
            var era = new JObject { ["steps"] = steps, ["now"] = tier - from, ["name"] = TechnologySystem.EraName(tier) };
            CultureTechState techs = TechnologySystem.GetState(culture);
            string current = techs?.current_techs?.FirstOrDefault();
            TechNodeConfig tech = current == null ? null : TechnologySystem.GetResearchTargets(culture).FirstOrDefault(node => node.id == current);
            if (tech != null)
            {
                float cost = Math.Max(1f, TechnologySystem.GetCost(culture, tech));
                era["tech"] = TechnologySystem.GetTechName(tech.id);
                era["pct"] = Mathf.RoundToInt(Mathf.Clamp01(TechnologySystem.GetProgress(culture, tech.id) / cost) * 100f);
            }
            json["era"] = era;
        }
        // 往来：同盟、直属附庸
        Alliance alliance = realm.getAlliance();
        int vassals = FeudalVassalService.GetDirectVassals(realm).Count(vassal => vassal?.data != null && vassal.isAlive());
        json["ties"] = string.Format(LM.Get("terminal_ov_ties"), alliance?.name != null ? TerminalIntel.Strip(alliance.name) : LM.Get("label_none"), vassals);

        // 国力排名：天下第几、本天下第几(几秒算一回)
        if (seat.OverviewRank == null || Time.realtimeSinceStartup >= seat.NextOverviewRank)
        {
            seat.NextOverviewRank = Time.realtimeSinceStartup + OverviewRankSeconds;
            seat.OverviewRank = OverviewRank(realm, lead);
        }
        json["rank"] = seat.OverviewRank;
        return json;
    }

    private static JObject OverviewRank(Kingdom realm, EmpireCore lead)
    {
        double power = realm.GetNationalPower();
        int world = 1, local = 1;
        foreach (Kingdom other in World.world.kingdoms.list)
        {
            if (other == realm || other?.data == null || !other.isAlive() || other.isNeutral() || other.GetNationalPower() <= power) continue;
            world++;
            if (lead == null) continue;
            City capital = (other.GetEmpire()?.CoreKingdom ?? other).capital;
            if (capital != null && TianxiaSystem.LeadOf(capital) == lead) local++;
        }
        var rank = new JObject { ["world"] = world };
        if (lead != null) rank["local"] = local;
        return rank;
    }

    private static JObject OverviewAlert(string icon, string title, string sub, string tag, string tone, string go) => new()
    {
        ["icon"] = icon, ["t"] = title, ["sub"] = sub, ["tag"] = tag, ["tone"] = tone, ["go"] = go
    };

    // 宗主关系一句(同国家概览窗口的身份，手机上只要短的)：傀儡、周室诸侯、帝国之主/治下、朝贡、殖民地、附庸、独立
    private static (string text, string tone) OverviewStanding(Kingdom kingdom)
    {
        if (PuppetStateSystem.StandingLine(kingdom) is string puppet) return (puppet, "b");
        Empire sphere = ZhouEraSystem.SphereOf(kingdom);
        if (sphere != null) return (string.Format(LM.Get("kov_standing_zhou"), sphere.GetEmpireName()), "o");
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.isRekt() && !empire.IsArchived())
            return (string.Format(LM.Get(empire.CoreKingdom == kingdom ? "kov_standing_empire_core" : "kov_standing_empire_member"),
                empire.GetEmpireName()), empire.CoreKingdom == kingdom ? "o" : "i");
        Empire suzerain = kingdom.HasTakenAlliance() ? kingdom.GetTakenAllianceEmpire() : null;
        if (suzerain != null && !suzerain.isRekt()) return (string.Format(LM.Get("kov_standing_tributary"), suzerain.GetEmpireName()), "a");
        Kingdom metropole = ColonySystem.MetropoleOf(kingdom);
        if (metropole?.data != null && metropole.isAlive())
            return (string.Format(LM.Get(ColonySystem.Of(kingdom)?.kind == ColonyState.Company ? "kov_standing_company" : "kov_standing_colony"),
                metropole.GetKingdomName()), "a");
        Kingdom lord = FeudalVassalService.GetOverlord(kingdom);
        if (lord?.data != null && lord.isAlive()) return (string.Format(LM.Get("kov_standing_vassal"), lord.GetKingdomName()), "a");
        return (LM.Get("kov_standing_independent"), "g");
    }

    private static string RegimeLine(Kingdom kingdom)
    {
        var regime = kingdom.GetRegime();
        return regime == null ? null : TerminalIntel.Strip(BannerSystem.RegimeName(kingdom, LM.Get("regime_type_" + regime.type)));
    }

    private static string CultureLine(string culture)
    {
        if (string.IsNullOrWhiteSpace(culture)) return null;
        return OnomasticsRule.ALL_CULTURE_TRANSLATE.ContainsKey(culture) ? culture.GetCultureTranslate() : culture;
    }

    private static string ReligionLine(Kingdom kingdom) =>
        kingdom.religion != null && !kingdom.religion.isRekt() ? TerminalIntel.Strip(kingdom.religion.name) : null;
}
