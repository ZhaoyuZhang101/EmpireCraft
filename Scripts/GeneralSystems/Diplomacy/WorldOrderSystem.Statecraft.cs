using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世界格局里一国能自己拿主意的几件事(用户 2026-12-13)：单方面制裁与解除、入盟退盟、峰会缓和。
// 国情页与外交窗口照着按，当局每年也照同一套斟酌。办不成的返回原因键
public static partial class WorldOrderSystem
{
    private static StatecraftRules Craft => ModernRules.Statecraft;

    // 近代的主权国家(见 States)：这几件事只有它们办得了
    public static bool Sovereign(Empire empire) => empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom?.data != null &&
        !empire.CoreKingdom.isRekt() && StateModernization.IsModernPower(empire.CoreKingdom) && !WarlordEraSystem.Dependent(empire.CoreKingdom) &&
        FeudalVassalService.GetOverlord(empire.CoreKingdom) == null;

    public static List<Empire> Sovereigns() => States();

    private static string Pair(Empire a, Empire b) => a == null || b == null || a == b ? "diplomacy_reason_invalid"
        : !Sovereign(a) || !Sovereign(b) ? "statecraft_reason_not_modern" : null;

    #region 制裁

    private static bool OfLeague(SanctionData sanction) => sanction.by_bloc < 0 && sanction.by_empire < 0;

    public static SanctionData SanctionBy(Empire from, Empire target) => from == null || target == null ? null
        : _data.sanctions.FirstOrDefault(sanction => sanction.by_empire == from.id && sanction.target_id == target.id);

    public static string CanSanction(Empire from, Empire target)
    {
        string reason = Pair(from, target);
        if (reason != null) return reason;
        if (SanctionBy(from, target) != null) return "statecraft_reason_sanctioned";
        return SameBloc(from.CoreKingdom, target.CoreKingdom) ? "statecraft_reason_same_bloc" : null;
    }

    // 单方面制裁：对方记恨；到年限自行解除。种类(见 SanctionEffects)：全面禁运两国断绝通商，其余按对方对外贸易依存折算损失
    public static string ImposeSanction(Empire from, Empire target, int kind = SanctionEffects.Full, string why = "decree")
    {
        string reason = CanSanction(from, target);
        if (reason != null) return reason;
        kind = Mathf.Clamp(kind, SanctionEffects.Full, SanctionEffects.Assets);
        _data.sanctions.Add(new SanctionData
        {
            target_id = target.id, by_empire = from.id, since = World.world.getCurWorldTime(), years = Craft.sanction_years, reason = why, kind = kind
        });
        string text = kind == SanctionEffects.Full
            ? string.Format(LM.Get("statecraft_sanction_history"), from.GetEmpireFullName(), target.GetEmpireFullName())
            : string.Format(LM.Get("statecraft_sanction_kind_history"), from.GetEmpireFullName(), target.GetEmpireFullName(),
                SanctionEffects.KindName(kind));
        Record(text, from, new[] { target });
        SanctionEffects.Invalidate(target);
        return null;
    }

    // 对某国的各项制裁(见 SanctionEffects)
    public static List<SanctionData> SanctionsOn(Empire target) =>
        target == null ? new List<SanctionData>() : _data.sanctions.Where(sanction => sanction.target_id == target.id).ToList();

    public static bool AnySanctions => _data?.sanctions?.Count > 0;

    // 一项制裁由哪些国家执行：单方面的是那一国，阵营的是阵营各国，公会的是各会员
    public static List<Empire> Sanctioners(SanctionData sanction)
    {
        var list = new List<Empire>();
        if (sanction == null) return list;
        if (sanction.by_empire >= 0)
        {
            if (Living(sanction.by_empire) is { } one) list.Add(one);
            return list;
        }
        IEnumerable<long> ids = sanction.by_bloc >= 0 ? Bloc(sanction.by_bloc)?.members ?? new List<long>()
            : _data.league?.members ?? new List<long>();
        foreach (long id in ids)
            if (id != sanction.target_id && Living(id) is { } member) list.Add(member);
        return list;
    }

    public static string LiftSanction(Empire from, Empire target)
    {
        SanctionData sanction = SanctionBy(from, target);
        if (sanction == null) return "statecraft_reason_no_sanction";
        _data.sanctions.Remove(sanction);
        SanctionEffects.Invalidate(target);
        Record(string.Format(LM.Get("statecraft_sanction_lifted_history"), from.GetEmpireFullName(), target.GetEmpireFullName()), from, new[] { target });
        return null;
    }

    private static int SanctionGrudge(Empire main, Empire target) => SanctionBy(target, main) != null ? Craft.sanction_opinion : 0;

    #endregion

    #region 入盟退盟

    // 入一个阵营：理念合得来、没同盟主打着仗
    public static string CanJoin(Empire empire, BlocData bloc)
    {
        Empire leader = LeaderOf(bloc);
        if (bloc == null || leader == null) return "statecraft_reason_no_bloc";
        if (!Sovereign(empire)) return "statecraft_reason_not_modern";
        BlocData own = BlocOf(empire);
        if (own == bloc) return "diplomacy_reason_already";
        if (own != null) return LeaderOf(own) == empire ? "statecraft_reason_leader" : "statecraft_reason_in_bloc";
        if (empire.CoreKingdom.isInWarWith(leader.CoreKingdom)) return "diplomacy_reason_at_war";
        return Fits(empire, bloc) ? null : "statecraft_reason_ideology";
    }

    public static string JoinBloc(Empire empire, BlocData bloc)
    {
        string reason = CanJoin(empire, bloc);
        if (reason != null) return reason;
        bloc.members.Add(empire.id);
        _data.bloc_left.Remove(empire.id);
        _indexDirty = true;
        Record(string.Format(LM.Get("world_bloc_joined_history"), empire.GetEmpireFullName(), BlocName(bloc)), empire, new[] { LeaderOf(bloc) });
        return null;
    }

    // 自己退出来的，几年内不再入盟、也不另立阵营
    private static bool Aloof(Empire empire) => _data.bloc_left.TryGetValue(empire.id, out double at) && Date.getYearsSince(at) < Craft.aloof_years;

    public static string LeaveBloc(Empire empire)
    {
        BlocData bloc = BlocOf(empire);
        if (bloc == null) return "statecraft_reason_no_bloc";
        if (bloc.leader_id == empire.id) return "statecraft_reason_leader";
        bloc.members.Remove(empire.id);
        bloc.wartime?.Remove(empire.id);
        _data.bloc_left[empire.id] = World.world.getCurWorldTime();
        _indexDirty = true;
        Record(string.Format(LM.Get("world_bloc_left_history"), empire.GetEmpireFullName(), BlocName(bloc)), empire, new[] { LeaderOf(bloc) });
        return null;
    }

    #endregion

    #region 峰会

    // 两国所在阵营之间的冷战，由两边盟主坐下来谈
    public static string CanSummit(Empire empire, Empire other)
    {
        string reason = Pair(empire, other);
        if (reason != null) return reason;
        BlocData x = BlocOf(empire), y = BlocOf(other);
        ColdWarData war = ColdWarBetween(x, y);
        if (war == null) return "statecraft_reason_no_cold_war";
        if (LeaderOf(x) != empire || LeaderOf(y) != other) return "statecraft_reason_not_leaders";
        if (empire.CoreKingdom.isInWarWith(other.CoreKingdom)) return "diplomacy_reason_at_war";
        if (war.last_summit >= 0d && Date.getYearsSince(war.last_summit) < Craft.summit_gap_years) return "statecraft_reason_summit_recent";
        return war.tension < Craft.summit_min_tension ? "statecraft_reason_calm" : null;
    }

    public static string Summit(Empire empire, Empire other)
    {
        string reason = CanSummit(empire, other);
        if (reason != null) return reason;
        ColdWarData war = ColdWarBetween(BlocOf(empire), BlocOf(other));
        double now = World.world.getCurWorldTime();
        war.last_summit = now;
        war.tension = Mathf.Max(10f, war.tension - (war.tension >= 80f ? Craft.summit_relief_hot : Craft.summit_relief));
        Record(string.Format(LM.Get("statecraft_summit_history"), empire.GetEmpireFullName(), other.GetEmpireFullName()), empire, new[] { other });
        return null;
    }

    #endregion

    // 当局每年斟酌(Scan)：制裁死对头、过得去了就撤，紧张高了开峰会
    private static void Deliberate(List<Empire> states, double now)
    {
        foreach (Empire empire in states)
        {
            foreach (SanctionData sanction in _data.sanctions.Where(item => item.by_empire == empire.id).ToList())
                if (Living(sanction.target_id) is { } old && DiplomacyLedger.Opinion(empire.CoreKingdom, old.CoreKingdom) > 0) LiftSanction(empire, old);
            if (_data.sanctions.Any(item => item.by_empire == empire.id) || UnityEngine.Random.value >= Craft.ai_sanction_chance) continue;
            // 只制裁够得上分量的：对面阵营的，或正欺负自己盟友的
            Empire foe = states.Where(other => other != empire && CanSanction(empire, other) == null && Contact(empire, other) &&
                                               (ColdWarBetween(empire.CoreKingdom, other.CoreKingdom) != null || IsGreatPower(empire)))
                .Select(other => (other, opinion: DiplomacyLedger.Opinion(empire.CoreKingdom, other.CoreKingdom)))
                .Where(item => item.opinion <= Craft.ai_sanction_opinion).OrderBy(item => item.opinion).Select(item => item.other).FirstOrDefault();
            // 冷战对头全面禁运；军管的政府先禁武器
            if (foe != null)
                ImposeSanction(empire, foe, ColdWarBetween(empire.CoreKingdom, foe.CoreKingdom) == null && JuntaSystem.Active(foe)
                    ? SanctionEffects.Arms : SanctionEffects.Full);
        }
        foreach (ColdWarData war in _data.cold_wars.ToList())
        {
            Empire x = LeaderOf(Bloc(war.a)), y = LeaderOf(Bloc(war.b));
            if (x == null || y == null || war.tension < IronCurtainAt || UnityEngine.Random.value >= Craft.ai_summit_chance) continue;
            Summit(x, y);
        }
        ForeignAidSystem.Yearly(states, now);
    }
}
