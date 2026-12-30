using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战功履历(用户 2026-12-30)：每支军记着自己打过的大仗——破城、守住、野战得胜、突围，留分量最重的几场。
//   · 攒够了得号，番号后面缀上最重的那一仗("某军·破某城")；自己改过番号的、家族旗号、义军、骑士团与佣兵不缀；
//   · 有号的军老底子厚：太平时老兵落得慢，补新兵冲得淡；
//   · 有号的军太平时被裁，同国各军寒心，掉组织度；并进别的军，战功带过去，那支军也要磨合；
//   · 投降敌国的，旧日战功一笔勾销。
// 各役的详细经过另在战役档案里(见 WarCampaigns)，这里只记这支军自己的。数值在 TroopRules.json
public static partial class CorpsSystem
{
    public static bool Honored(CorpsData corps) => corps != null && !string.IsNullOrEmpty(corps.honor_kind);

    // 番号后面缀的号；没有的返回原样
    private static string Styled(CorpsData corps, string name) =>
        Honored(corps) ? string.Format(LM.Get("corps_name_honor"), name, string.Format(LM.Get("corps_honor_" + corps.honor_kind), corps.honor_place)) : name;

    internal static void AddFeat(Kingdom kingdom, CorpsData corps, string kind, string place, string foe, int men, int foes)
    {
        TroopRules rules = TroopRules.Config;
        if (corps == null || corps.militia || corps.strength < 1f || string.IsNullOrEmpty(place)) return;
        float score = rules.FeatScore(kind, men, foes);
        List<CorpsFeat> feats = corps.feats ??= new List<CorpsFeat>();
        double now = World.world.getCurWorldTime();
        // 一年之内同一处的同一种仗算一场，留重的
        CorpsFeat same = feats.Find(feat => feat.kind == kind && feat.place == place && now >= feat.at && Date.getMonthsSince(feat.at) < 12);
        if (same != null)
        {
            if (same.score >= score) return;
            feats.Remove(same);
        }
        feats.Add(new CorpsFeat { kind = kind, place = place, foe = foe, at = now, men = men, foes = foes, score = score });
        Trim(feats, rules.feat_most);
        if (Honored(corps) || corps.order_id >= 0 || !rules.Honored(feats.Sum(feat => feat.score))) return;
        string former = Name(corps);
        CorpsFeat best = feats.OrderByDescending(feat => feat.score).First();
        corps.honor_kind = best.kind;
        corps.honor_place = best.place;
        // 自己取过名的不改名，号照样有
        string text = string.Format(LM.Get("corps_log_honored"), former, string.Format(LM.Get("corps_honor_" + best.kind), best.place));
        FrontSystem.Log(kingdom, text);
        WarChronicle.RecordFor(kingdom, WarChronicle.Commander, text);
    }

    private static void Trim(List<CorpsFeat> feats, int most)
    {
        while (feats.Count > Math.Max(1, most)) feats.Remove(feats.OrderBy(feat => feat.score).ThenBy(feat => feat.at).First());
        feats.Sort((a, b) => a.at.CompareTo(b.at));
    }

    // 一场会战了结：赢的一边各军记功。foes 对面到场多少人
    internal static void BattleFeats(List<(Kingdom kingdom, CorpsData corps)> won, string kind, City city, Kingdom foe, float men, float foes)
    {
        TroopRules rules = TroopRules.Config;
        string place = city?.GetCityName(), name = foe?.GetKingdomName() ?? "";
        float all = Mathf.Max(1f, won.Sum(entry => Mathf.Max(0f, entry.corps.strength)));
        foreach ((Kingdom kingdom, CorpsData corps) in won)
            if (rules.Notable(Mathf.RoundToInt(foes), corps.strength / all)) AddFeat(kingdom, corps, kind, place, name, Mathf.RoundToInt(men), Mathf.RoundToInt(foes));
    }

    private static void MergeFeats(CorpsData into, CorpsData part)
    {
        // 先遣军、先锋营归队的不算被并
        if (Honored(part) && part.parent_id != into.id) into.org = Mathf.Max(0f, into.org - TroopRules.Config.honor_merge);
        if (part.feats is not { Count: > 0 }) return;
        List<CorpsFeat> feats = into.feats ??= new List<CorpsFeat>();
        foreach (CorpsFeat feat in part.feats)
            if (!feats.Exists(own => own.kind == feat.kind && own.place == feat.place && Math.Abs(own.at - feat.at) < 1d)) feats.Add(feat);
        Trim(feats, TroopRules.Config.feat_most);
        part.feats = null;
    }

    // 有号的军被裁(不是打没的)：同国各军寒心
    private static void MournDisbanded(Kingdom kingdom, CorpsData corps)
    {
        if (!Honored(corps) || corps.strength < 1f || corps.pocket_months > 0 || kingdom?.data == null || kingdom.isRekt()) return;
        bool any = false;
        foreach (CorpsData other in Of(kingdom))
        {
            if (other == corps || other.militia || other.order_id >= 0) continue;
            other.org = Mathf.Max(0f, other.org - TroopRules.Config.honor_disband);
            any = true;
        }
        if (any) FrontSystem.Log(kingdom, string.Format(LM.Get("corps_log_honor_disbanded"), Name(corps)));
    }

    private static void ClearFeats(CorpsData corps)
    {
        corps.feats = null;
        corps.honor_kind = corps.honor_place = null;
    }

    // 悬停里一行一场，新的在前
    public static IEnumerable<string> FeatLines(CorpsData corps) => corps?.feats is not { Count: > 0 } ? Enumerable.Empty<string>()
        : corps.feats.OrderByDescending(feat => feat.at).Select(feat => string.Format(LM.Get("corps_feat_" + feat.kind),
            TechnologySystem.CalendarYearText(Date.getYear(Math.Max(0d, feat.at))), feat.place, feat.foe, ShortStrength(feat.men), ShortStrength(feat.foes)));
}
