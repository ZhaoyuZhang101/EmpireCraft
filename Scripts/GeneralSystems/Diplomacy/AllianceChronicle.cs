using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 同盟的盟事与处置(外交窗口「同盟」页用，见 DiplomacyWindow.Alliance)：
//   · 盟主：盟里国力最强的一国，只是个标记，没有额外的权；
//   · 盟事：立盟、现有各国入盟的年份从原版数据读；退盟、逐出原版不留痕，从改动起记在同盟自己的附加数据里(随存档走，旧档没有就只有立盟与入盟)；
//   · 邀入、逐出、解散：都算神力，帝国与帝国成员照旧不入同盟。
//   独立服务器的替身没有同盟附加数据，那边只留个空的 OnLeft(不记盟事，界面也不在那边)。
public static class AllianceChronicle
{
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    public static bool Alive(Alliance alliance) => alliance?.data != null && alliance.isAlive();

    public static List<Kingdom> Members(Alliance alliance) =>
        !Alive(alliance) ? new List<Kingdom>()
            : alliance.kingdoms_list.Where(Alive).OrderByDescending(kingdom => kingdom.GetNationalPower()).ToList();

    public static Kingdom Leader(Alliance alliance) => Members(alliance).FirstOrDefault();

#if EC_SERVER
    public static void OnLeft(Alliance alliance, Kingdom kingdom) { }
#else
    private const string LogKey = "ec_alliance_log";
    private const int MostEntries = 40;
    // 逐出时由这里自己记，Alliance.leave 的补丁不再记一条退盟
    private static bool _expelling;

    // 原版 Alliance.leave 之后(见 AlliancePatch)
    public static void OnLeft(Alliance alliance, Kingdom kingdom)
    {
        if (_expelling || alliance?.data == null || kingdom?.data == null) return;
        Append(alliance, "leave", kingdom.GetKingdomName());
    }

    private static void Append(Alliance alliance, string kind, string name)
    {
        if (World.world == null || string.IsNullOrEmpty(name)) return;
        alliance.data.get(LogKey, out string log, "");
        List<string> lines = string.IsNullOrEmpty(log) ? new List<string>() : log.Split('\n').ToList();
        lines.Add($"{World.world.getCurWorldTime():0.##}|{kind}|{name.Replace('|', ' ').Replace('\n', ' ')}");
        if (lines.Count > MostEntries) lines.RemoveRange(0, lines.Count - MostEntries);
        alliance.data.set(LogKey, string.Join("\n", lines));
    }

    // 新的在上
    public static List<(double at, string text)> Events(Alliance alliance)
    {
        var events = new List<(double at, string text)>();
        if (!Alive(alliance)) return events;
        List<Kingdom> members = Members(alliance);
        string founders = alliance.data.founder_kingdom_name;
        events.Add((alliance.data.created_time, string.Format(LM.Get("dip_ally_log_found"),
            string.IsNullOrEmpty(founders) ? alliance.data.name : founders)));
        foreach (Kingdom member in members)
        {
            double joined = member.data.timestamp_alliance;
            // 立盟当年入盟的就是发起的几国，不另写一条
            if (joined > 0d && Date.getYearsSince(alliance.data.created_time) - Date.getYearsSince(joined) >= 1)
                events.Add((joined, string.Format(LM.Get("dip_ally_log_join"), member.GetKingdomName())));
        }
        alliance.data.get(LogKey, out string log, "");
        if (!string.IsNullOrEmpty(log))
            foreach (string line in log.Split('\n'))
            {
                string[] parts = line.Split('|');
                if (parts.Length < 3 || !double.TryParse(parts[0], out double at)) continue;
                events.Add((at, string.Format(LM.Get(parts[1] == "expel" ? "dip_ally_log_expel" : "dip_ally_log_leave"), parts[2])));
            }
        return events.OrderByDescending(entry => entry.at).ToList();
    }

    // ───────── 处置：能做返回 null，不能做返回原因的本地化键 ─────────
    public static string CanInvite(Alliance alliance, Kingdom kingdom)
    {
        if (!Alive(alliance) || !Alive(kingdom)) return "dip_ally_reason_pick";
        if (alliance.hasKingdom(kingdom)) return "dip_ally_reason_member";
        if (kingdom.hasAlliance()) return "dip_ally_reason_other_alliance";
        if (kingdom.IsEmpire() || kingdom.IsInEmpire()) return "diplomacy_reason_empire_alliance";
        return alliance.kingdoms_list.Any(member => Alive(member) && member.isInWarWith(kingdom)) ? "diplomacy_reason_at_war" : null;
    }

    public static string CanExpel(Alliance alliance, Kingdom kingdom)
    {
        if (!Alive(alliance) || !Alive(kingdom)) return "dip_ally_reason_pick";
        return alliance.hasKingdom(kingdom) ? null : "dip_ally_reason_not_member";
    }

    public static bool Invite(Alliance alliance, Kingdom kingdom)
    {
        if (CanInvite(alliance, kingdom) != null) return false;
        return MembershipCooldown.ByGod(() => alliance.join(kingdom, true, true));
    }

    public static bool Expel(Alliance alliance, Kingdom kingdom)
    {
        if (CanExpel(alliance, kingdom) != null) return false;
        string name = kingdom.GetKingdomName();
        _expelling = true;
        try
        {
            alliance.leave(kingdom);
        }
        finally
        {
            _expelling = false;
        }
        if (Alive(alliance)) Append(alliance, "expel", name);
        // 只剩一国：同盟散了
        if (Alive(alliance) && alliance.kingdoms_list.Count(Alive) < 2) World.world.alliances.dissolveAlliance(alliance);
        return true;
    }

    public static bool Dissolve(Alliance alliance)
    {
        if (!Alive(alliance)) return false;
        World.world.alliances.dissolveAlliance(alliance);
        return true;
    }
#endif
}
