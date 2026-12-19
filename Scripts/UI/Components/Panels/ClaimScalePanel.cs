using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 诉求天平的文字(页面见 Shell/Pages/ClaimsScaleBoard)：立场的来由、筹码、砝码、读数、往期的悬停；派系窗口也用
public static class ClaimScalePanel
{
    // 这回画的是哪一国：近代政权的文本照 "<键>_modern"(议案、审议、元首裁决……见 ModernWording)
    [ThreadStatic] private static Empire _words;

    internal static void Use(Empire empire) => _words = empire;

    internal static string L(string key) => CourtCustoms.Text(key, _words);

    internal static string DealTerms(CourtDeal deal)
    {
        if (deal.kind is "repay" or "reneged" or "divine") return L("claim_scale_deal_kind_" + deal.kind);
        return deal.terms.Count == 0 ? L("claim_scale_deal_free") : string.Join(LM.Get("list_separator"), deal.terms.Select(TermLabel));
    }

    // 一派表态的主因与全部来由
    internal static (string reason, string tip) StanceReason(Empire empire, CourtMemorial memorial, TemporaryFaction claim, FixedFaction proposer,
        FixedFaction faction, int stance)
    {
        if (faction == null) return ("", "");
        List<(string key, string arg, float value)> parts = CourtIssues.Explain(faction, claim);
        float score = CourtIssues.Stance(faction, claim);
        var lines = parts.Select(part => $"{PartLabel(part)} {SignedValue(part.value)}").ToList();
        lines.Add(string.Format(L("stance_total"), Mathf.RoundToInt(score)));
        CourtDeal deal = CourtSystem.DealOf(memorial, faction);
        if (deal != null)
            lines.Add(string.Format(L("claim_scale_deal_line"), deal.partner_name, CourtSystem.StanceName(deal.before),
                CourtSystem.StanceName(deal.after), DealTerms(deal)));
        int natural = CourtIssues.StanceLevel(score);
        string reason;
        if (faction == proposer) reason = L("stance_reason_proposer");
        else if (CourtSystem.StanceOverridden(memorial, faction.GetID())) reason = L("stance_reason_divine");
        else if (deal != null && deal.kind != "reneged" && stance == deal.after && deal.after > natural)
            reason = deal.kind == "repay" ? L("stance_reason_repay") : string.Format(L("stance_reason_deal"), DealTerms(deal));
        else if (CourtSystem.IsBoycotting(CourtSystem.FactionState(empire, faction))) reason = L("stance_reason_boycott");
        else if (natural == 0 && stance > 0 && CourtSystem.FactionState(empire, proposer).ally == faction.GetID()) reason = L("stance_reason_ally");
        else if (natural == 0 && stance > 0 && CliqueSystem.Patronage(empire, faction, proposer)) reason = L("stance_reason_patron");
        else
        {
            (string key, string arg, float value) main = parts.FirstOrDefault(part => stance == 0 || Math.Sign(part.value) == Math.Sign(stance));
            reason = main.key == null ? L("stance_reason_indifferent") : PartLabel(main);
        }
        return (reason, string.Join("\n", lines));
    }

    internal static string PartLabel((string key, string arg, float value) part)
    {
        string format = LM.Get(part.key);
        try
        {
            return string.IsNullOrEmpty(part.arg) ? format : string.Format(format, part.arg);
        }
        catch (FormatException)
        {
            return format;
        }
    }

    internal static string SignedValue(float value) => value >= 0f ? $"+{value:0.#}" : $"{value:0.#}";

    internal static string TermLabel(CourtTerm term) => term.kind switch
    {
        "withdraw" => string.Format(L("claim_scale_term_withdraw"),
            EmpireCraft.Scripts.HelperFunc.TranslateHelper.GetTemporaryFactionClaimText((TemporaryFactionType)term.amount), CourtSystem.WithdrawYears),
        "office" => string.Format(L("claim_scale_term_office"),
            OfficeManager.Offices.TryGetValue(term.office, out OfficeObject office) ? office.GetName() : ""),
        _ => string.Format(L("claim_scale_term_" + term.kind), term.amount)
    };

    internal static string DealItemLabel(string key, string arg)
    {
        string format = L(key);
        if (string.IsNullOrEmpty(arg)) return format;
        try
        {
            return string.Format(format, arg.Split('|').Cast<object>().ToArray());
        }
        catch (FormatException)
        {
            return format;
        }
    }

    internal static float Share(List<(string name, int stance, float weight)> stances)
    {
        float support = stances.Where(item => item.stance > 0).Sum(item => item.weight);
        float opposition = stances.Where(item => item.stance < 0).Sum(item => item.weight);
        return support + opposition <= 0f ? 50f : 100f * support / (support + opposition);
    }

    internal static bool Succeeded(CourtMemorialRecord record) => record.outcome is "court_log_completed" or "court_log_completed_outcome";

    internal static string OutcomeKind(string logKey) => logKey switch
    {
        "court_log_completed" or "court_log_completed_outcome" => "done",
        "court_log_aborted" => "aborted",
        "court_log_rejected" => "rejected",
        "court_log_debate_failed" => "debate",
        "court_log_unheard" => "unheard",
        "court_log_blocked" => "blocked",
        "court_log_no_funds_dropped" => "funds",
        "court_log_start_failed" => "failed",
        _ => "void"
    };

    // 悬停：纪事原文、各派表态与权重、批红的各项砝码
    internal static string RecordTip(CourtMemorialRecord record)
    {
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(record.text)) lines.Add(record.text);
        if (record.proposed >= 0d)
            lines.Add(string.Format(L("claim_scale_tip_span"), Date.getYearsSince(record.proposed) - Date.getYearsSince(record.closed)));
        if (record.stances.Count > 0)
        {
            lines.Add(L("claim_scale_tip_debate").ColorString(WideKit.Gold));
            foreach (KeyValuePair<string, int> pair in record.stances.OrderByDescending(pair => pair.Value))
            {
                string name = record.names.TryGetValue(pair.Key, out string found) ? found : pair.Key;
                float weight = record.weights.TryGetValue(pair.Key, out float value) ? value : 0f;
                string mark = L(pair.Value > 0 ? "court_stance_support" : pair.Value < 0 ? "court_stance_oppose" : "court_stance_neutral");
                lines.Add($"  {name} {mark} {weight:0.#}");
            }
        }
        if (record.deals != null && record.deals.Count > 0)
        {
            lines.Add(L("claim_scale_deals").ColorString(WideKit.Gold));
            foreach (CourtDeal deal in record.deals)
                lines.Add("  " + string.Format(L("claim_scale_deal_line"), deal.partner_name, CourtSystem.StanceName(deal.before),
                    CourtSystem.StanceName(deal.after), DealTerms(deal)));
        }
        if (record.factors.Count > 0)
        {
            lines.Add(L("claim_scale_tip_decide").ColorString(WideKit.Gold));
            foreach (CourtScaleFactor factor in record.factors.Where(factor => Mathf.Abs(factor.value) >= 0.005f || factor.key == "court_scale_base"))
                lines.Add($"  {FactorLabel(factor)} {Points(factor.value)}");
            if (record.roll >= 0f) lines.Add(RollText(record.approval, record.roll, record.decision));
            if (!string.IsNullOrEmpty(record.decider_name)) lines.Add(string.Format(L("claim_scale_tip_decider"), record.decider_name));
        }
        return string.Join("\n", lines);
    }

    internal static string FactorLabel(CourtScaleFactor factor)
    {
        string format = L(factor.key);
        if (string.IsNullOrEmpty(factor.arg)) return format;
        try
        {
            return string.Format(format, factor.arg.Split('|').Cast<object>().ToArray());
        }
        catch (FormatException)
        {
            return format;
        }
    }

    internal static string RollText(float approval, float roll, string decision) =>
        string.Format(L("claim_scale_roll"), Percent(approval), Mathf.RoundToInt(roll * 100f),
            L("claim_scale_decision_" + (string.IsNullOrEmpty(decision) ? "reject" : decision)));

    // 上奏不成的缘由
    internal static string BlockedText(string key) => LM.Has(key) ? LM.Get(key) : key;

    internal static string Percent(float share) => $"{Mathf.RoundToInt(share * 100f)}%";

    internal static string Points(float value)
    {
        int points = Mathf.RoundToInt(value * 100f);
        return points > 0 ? $"+{points}" : points.ToString();
    }

}
