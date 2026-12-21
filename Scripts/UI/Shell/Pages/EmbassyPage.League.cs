using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 近代外交的公会一页：会场里五个常任席在前、会员坐四排，旗框的颜色就是票；右边是正在表决的议案与六种提案
public sealed partial class EmbassyPage
{
    private int _hallTab, _motion = -1;

    private static string MotionIcon(int kind) => kind switch
    {
        WorldOrderSystem.Condemn => "edict", WorldOrderSystem.Embargo => "chain", WorldOrderSystem.Ceasefire => "whiteflag", WorldOrderSystem.Peacekeeping => "helmet",
        WorldOrderSystem.Admission => "embassy", _ => "seal"
    };

    private static Color32 VoteColor(int vote) => vote > 0 ? ShellColors.Hex(0x5E9654) : vote < 0 ? ShellColors.Hex(0xB84032) : ShellColors.Hex(0x787664);

    private static string VoteName(int vote) => L(vote > 0 ? "claim_scale_vote_yes" : vote < 0 ? "claim_scale_vote_no" : "claim_scale_vote_abstain");

    public void DrawLeague(Pane page)
    {
        LeagueData league = WorldOrderSystem.League;
        List<Empire> members = league == null ? new List<Empire>()
            : league.members.Select(Alive).Where(empire => empire != null).OrderByDescending(empire => empire == _empire).ThenByDescending(empire => empire.GetNationalPower()).ToList();
        int sanctioned = WorldOrderSystem.Sanctions.Select(sanction => sanction.target_id).Distinct().Count();
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
            {
                (L("embassy_tab_hall"), _hallTab == 0, Do(() => _hallTab = 0)), (L("market_page_members"), _hallTab == 1, Do(() => _hallTab = 1))
            },
            ("globe", members.Count.ToString(), ShellColors.Text, L("embassy_kpi_members")),
            ("chain", sanctioned.ToString(), sanctioned > 0 ? ShellColors.Red : ShellColors.Muted, L("embassy_kpi_sanctioned")));
        List<MotionData> open = WorldOrderSystem.OpenMotions.ToList();
        MotionData motion = open.FirstOrDefault(item => item.id == _motion) ?? open.FirstOrDefault() ?? (league == null ? null : WorldOrderSystem.PastMotions.FirstOrDefault());
        List<Empire> seats = WorldOrderSystem.PermanentSeats();
        if (_hallTab == 0) DrawHall(page, top, members, seats, motion);
        else DrawMembers(page, top, members, seats, motion);

        float width = page.W - Side;
        const float tall = 340f;
        DrawMotion(page, Side, top, width, tall, motion, open);
        Pane card = page.Card(Side, top + tall + Gap, width, page.H - top - tall - Gap, L("claim_scale_bill_pause"), "edict", _other == null ? null : _other.CoreKingdom.GetKingdomName());
        if (_other == null)
        {
            card.Empty("globe", L("condition_no_other"));
            return;
        }
        float half = (card.W - 6f) / 2f, step = (card.H + 6f) / 3f;
        for (int kind = 0; kind < WorldOrderSystem.MotionKinds; kind++) DrawProposal(card, kind, kind % 2 * (half + 6f), kind / 2 * step, half, step - 6f);
    }

    private static int VoteOf(MotionData motion, Empire member) => motion != null && motion.votes.TryGetValue(member.id, out int vote) ? vote : 0;

    private void DrawHall(Pane page, float top, List<Empire> members, List<Empire> seats, MotionData motion)
    {
        Pane stage = ModernScenes.Assembly(Stage, page.H - top).Place(page, 0f, top, Stage, page.H - top);
        if (members.Count == 0)
        {
            stage.Text(L("motion_reason_no_league"), 0f, 280f, stage.W, 40f, ShellColors.Cream, 18f, TextAnchor.MiddleCenter);
            return;
        }
        Empire veto = motion == null ? null : WorldOrderSystem.VetoBy(motion);
        // 常任席
        float wide = seats.Count * 100f + 12f;
        Pane front = stage.Sub(stage.W / 2f - wide / 2f, 264f, wide, 76f, "Seats");
        front.Fill(0f, 0f, wide, 76f, ShellColors.Edge);
        front.Fill(2f, 2f, wide - 4f, 72f, ShellColors.Hex(0x1C1A14));
        for (int i = 0; i < seats.Count; i++)
        {
            float x = 6f + i * 100f + 21f;
            int vote = VoteOf(motion, seats[i]);
            Ensign(front, seats[i], x, 9f, 54f, L("embassy_permanent") + (motion == null ? "" : " · " + VoteName(vote)), seats[i] == _other ? SceneCanvas.Picked : null);
            front.Fill(x, 60f, 58f, 7f, motion == null ? ShellColors.Blank : VoteColor(vote));
            if (seats[i] == veto || vote < 0 && motion != null && WorldOrderSystem.CanVeto(motion.kind)) front.Icon("veto", x + 40f, 0f, 26f);
        }
        // 其余会员坐四排：先把位子匀到各排
        List<Empire> rest = members.Where(member => !seats.Contains(member)).ToList();
        const int rows = 4;
        int most = rows * 12, shown = Mathf.Min(most, rest.Count), taken = 0;
        for (int row = 0; row < rows; row++)
        {
            int count = Mathf.Min(shown - taken, Mathf.CeilToInt((shown - taken) / (float)(rows - row)));
            float size = count > 9 ? 32f : 38f, tall = size * 86f / 120f + 4f, reach = 600f;
            for (int i = 0; i < count; i++)
            {
                Empire member = rest[taken + i];
                // 人少的排往中间坐
                float spread = count == 1 ? 0f : (i / (float)(count - 1) * 2f - 1f) * Mathf.Min(1f, count / 8f) * 0.94f;
                float centre = stage.W / 2f + spread * reach / 2f, desk = ModernScenes.HallRow(row, spread) * 2f;
                stage.Fill(centre - 1f, desk - 10f, 2f, 14f, ShellColors.Hex(0x3C3022));
                int vote = VoteOf(motion, member);
                Ensign(stage, member, centre - size / 2f - 2f, desk - tall - 2f, size, motion == null ? null : VoteName(vote),
                    member == _other ? SceneCanvas.Picked : motion == null ? null : VoteColor(vote));
            }
            taken += count;
        }
        if (motion == null) return;
        // 票箱：赞成对反对，过了线才算通过；弃权的不算
        int yes = WorldOrderSystem.Count(motion, 1), no = WorldOrderSystem.Count(motion, -1), idle = WorldOrderSystem.Count(motion, 0);
        Pane band = Band(stage, stage.H - 56f, 46f);
        band.Icon("list", 14f, 9f);
        float room = band.W - 168f, share = yes + no == 0 ? 0f : yes / (float)(yes + no);
        band.Bar(56f, 14f, room, 18f, (share, VoteColor(1)), (yes + no == 0 ? 0f : 1f - share, VoteColor(-1)));
        if (yes > 0) band.Text(yes.ToString(), 56f, 13f, Mathf.Max(24f, room * share), 20f, ShellColors.Cream, 14f, TextAnchor.MiddleCenter);
        if (no > 0) band.Text(no.ToString(), 56f + room * Mathf.Min(share, 1f - 24f / room), 13f, Mathf.Max(24f, room * (1f - share)), 20f, ShellColors.Cream, 14f, TextAnchor.MiddleCenter);
        float line = 56f + room * WorldOrderSystem.Majority;
        band.Fill(line - 1f, 7f, 3f, 32f, ShellColors.Cream);
        band.Fill(band.W - 96f, 17f, 12f, 12f, VoteColor(0));
        band.Text(VoteName(0) + " " + idle, band.W - 80f, 9f, 74f, 28f, ShellColors.Muted, 14f);
        band.Hit(52f, 4f, room + 8f, 38f, null, WorldOrderSystem.MotionText(motion), F("embassy_vote_tip", yes, no, idle, Pct(WorldOrderSystem.Majority)));
    }

    private void DrawMembers(Pane page, float top, List<Empire> members, List<Empire> seats, MotionData motion)
    {
        Pane card = page.Card(0f, top, Stage, page.H - top, L("embassy_kpi_members"), "globe", members.Count.ToString());
        if (members.Count == 0)
        {
            card.Empty("globe", L("motion_reason_no_league"));
            return;
        }
        const float step = 48f;
        Pane rows = card.Scroll(0f, 0f, card.W + 6f, card.H, Mathf.Ceil(members.Count / 2f) * step, "embassy_members");
        float half = (rows.W - 8f) / 2f;
        for (int i = 0; i < members.Count; i++)
        {
            Empire member = members[i];
            Pane row = rows.Cell(i % 2 * (half + 8f), i / 2 * step, half, step - 6f, member == _other);
            row.Flag(member.CoreKingdom, 8f, 6f, 42f);
            float right = half - 8f;
            if (member != _empire)
            {
                int opinion = Opinion(member);
                row.Text(PageBits.Signed((float)opinion), right - 44f, 0f, 44f, step - 6f, Tint(opinion), 15f, TextAnchor.MiddleRight);
                right -= 50f;
            }
            if (motion != null)
            {
                row.Fill(right - 12f, 15f, 12f, 12f, VoteColor(VoteOf(motion, member)));
                right -= 20f;
            }
            if (WorldOrderSystem.IsSanctioned(member))
            {
                row.Icon("chain", right - 26f, 8f, 26f);
                right -= 30f;
            }
            if (seats.Contains(member))
            {
                row.Icon("seal", right - 26f, 8f, 26f);
                right -= 30f;
            }
            row.Text(NameOf(member), 58f, 0f, right - 60f, step - 6f, member == _empire ? ShellColors.Gold : ShellColors.Text, 15f);
            row.Hit(0f, 0f, half, step - 6f, member == _empire ? null : () => Pick(member), NameOf(member), seats.Contains(member) ? L("embassy_permanent") : null);
        }
    }

    private void DrawMotion(Pane page, float x, float y, float width, float tall, MotionData motion, List<MotionData> open)
    {
        if (motion == null)
        {
            page.Card(x, y, width, tall, L("embassy_motion"), "list").Empty("list", L(WorldOrderSystem.League == null ? "motion_reason_no_league" : "embassy_no_motion"));
            return;
        }
        bool pending = motion.outcome == WorldOrderSystem.Pending;
        int months = Mathf.Max(0, Mathf.CeilToInt((float)((motion.due - ModernDiplomacySystem.Now) / WorldPace.MonthSeconds)));
        bool several = pending && open.Count > 1;
        Pane card = page.Card(x, y, width, tall, WorldOrderSystem.MotionName(motion.kind), MotionIcon(motion.kind),
            several ? null : pending ? Months(months) : L("embassy_motion_" + motion.outcome), pending);
        if (several)
        {
            int at = open.IndexOf(motion);
            page.Pager(x + width - 11f, y + 6f, at, open.Count, turn => Do(() => _motion = open[turn].id)());
        }
        Empire target = Alive(motion.target), other = Alive(motion.other);
        if (other != null)
        {
            Ensign(card, target, 8f, 4f, 70f);
            Ensign(card, other, card.W - 82f, 4f, 70f);
            card.Icon(MotionIcon(motion.kind), card.W / 2f - 18f, 12f, 36f);
        }
        else Ensign(card, target, card.W / 2f - 37f, 4f, 70f);
        card.Text(WorldOrderSystem.MotionText(motion), 0f, 62f, card.W, 26f, ShellColors.Cream, 16f, TextAnchor.MiddleCenter);
        float line = 94f;
        line += Mathf.Max(26f, card.Paragraph(2f, line, card.W - 4f, L("motion_" + motion.kind + "_tip"), ShellColors.Text, 15f)) + 2f;
        Empire proposer = Alive(motion.proposer);
        card.Icon("calligraphy", 0f, line);
        card.Text(L("embassy_proposer"), 34f, line, 80f, 28f, ShellColors.Muted, 15f);
        if (proposer != null) card.Flag(proposer.CoreKingdom, card.W - 42f, line, 38f);
        card.Text(proposer?.CoreKingdom.GetKingdomName() ?? motion.name_proposer, 110f, line, card.W - 158f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        if (!pending)
        {
            Empire veto = motion.vetoed_by >= 0 ? Alive(motion.vetoed_by) : null;
            if (veto != null)
            {
                card.Icon("veto", 0f, line + 34f);
                card.Text(L("embassy_motion_3"), 34f, line + 34f, 80f, 28f, ShellColors.Red, 15f);
                card.Flag(veto.CoreKingdom, card.W - 42f, line + 34f, 38f);
            }
            return;
        }
        bool member = WorldOrderSystem.IsLeagueMember(_empire), cast = motion.votes.TryGetValue(_empire.id, out int vote);
        string why = member ? null : "motion_reason_not_member";
        float half = (card.W - Gap) / 2f, foot = card.H - 82f;
        bool seat = WorldOrderSystem.CanVeto(motion.kind) && WorldOrderSystem.PermanentSeats().Contains(_empire);
        Deed(card, 0f, foot, half, 38f, "hands", VoteName(1), null, why, () => WorldOrderSystem.Vote(motion, _empire, 1), !cast || vote <= 0);
        Deed(card, half + Gap, foot, half, 38f, "veto", seat ? L("embassy_veto") : VoteName(-1), seat ? L("embassy_veto_tip") : null, why, () => WorldOrderSystem.Vote(motion, _empire, -1), !cast || vote >= 0);
        Deed(card, 0f, foot + 44f, half, 38f, "list", VoteName(0), null, why, () => WorldOrderSystem.Vote(motion, _empire, 0), !cast || vote != 0);
        int toward = cast && vote < 0 ? -1 : 1;
        Deed(card, half + Gap, foot + 44f, half, 38f, "cash_coins", L("embassy_canvass"), F("embassy_canvass_tip", Money(WorldOrderSystem.CanvassCost(_empire)), VoteName(toward)), why,
            () => WorldOrderSystem.Canvass(motion, _empire, toward));
    }

    // 一类提案：对着眼下选中的国家提，条是照各国眼下的倾向有几成赞成
    private void DrawProposal(Pane card, int kind, float x, float y, float width, float height)
    {
        (Empire target, Empire other) = WorldOrderSystem.Arrange(kind, _empire, _other);
        string why = WorldOrderSystem.CanMove(kind, _empire, target, other);
        float share = why == null ? WorldOrderSystem.Forecast(kind, _empire, target, other) : 0f;
        Pane cell = card.Cell(x, y, width, height);
        float middle = height / 2f;
        cell.Icon(MotionIcon(kind), 10f, middle - 32f, 28f, why != null);
        cell.Text(WorldOrderSystem.MotionName(kind), 44f, middle - 32f, width - 50f, 28f, why != null ? ShellColors.Locked : ShellColors.Text);
        Color32 color = share >= WorldOrderSystem.Majority ? ShellColors.Green : ShellColors.Orange;
        cell.Bar(12f, middle + 10f, width - 70f, 12f, (share, color));
        if (why == null) cell.Fill(12f + (width - 70f) * WorldOrderSystem.Majority, middle + 7f, 2f, 18f, ShellColors.Cream);
        cell.Text(why == null ? Pct(share) : "—", width - 54f, middle + 4f, 46f, 24f, why == null ? ShellColors.Text : ShellColors.Locked, 14f, TextAnchor.MiddleRight);
        string subject = target == null ? WorldOrderSystem.MotionName(kind)
            : string.Format(L("motion_" + kind + "_text"), NameOf(target), other == null ? "—" : NameOf(other));
        cell.Hit(0f, 0f, width, height, why != null ? null : () => Act(WorldOrderSystem.Move(kind, _empire, target, other)), why == null ? subject : WorldOrderSystem.MotionName(kind),
            L("motion_" + kind + "_tip") + (why == null ? "" : "\n" + L(why).ColorString("#D98C8C")));
    }
}
