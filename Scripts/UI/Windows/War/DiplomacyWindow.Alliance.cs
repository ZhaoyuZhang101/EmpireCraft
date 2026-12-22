using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 同盟页(参考稿 Tasks/ui-mockups/alliance-page.png；原版同盟窗口改道到这里，见 AllianceWindowRedirectPatch)：
//   · 左上盟土：同盟各国金色(盟主最亮)，同它们交战的标红；点一国选为对方；
//   · 左下成员：国旗、盟主或成员、国力条、入盟年数；点一行选为对方；
//   · 右上合力：同盟合计对眼下交战的对头(没在打仗就对盟外最强的一系)；
//   · 右中战事：同盟卷入的仗，点了进战争窗口；
//   · 右下盟事：立盟、入盟、退盟、逐出(见 AllianceChronicle)，底下邀入、逐出(都对选中的对方)、解散。
// 焦点国没有同盟时左栏不列这一页
public partial class DiplomacyWindow
{
    private static bool _pendingAlliance;

    public static void OpenAlliance(Alliance alliance)
    {
        Kingdom leader = AllianceChronicle.Leader(alliance);
        if (!Alive(leader)) return;
        _pendingAlliance = true;
        Open(leader);
    }

    private void DrawAlliance(Pane page)
    {
        Alliance alliance = _focus.getAlliance();
        if (!AllianceChronicle.Alive(alliance))
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get(PageKey(Page.Alliance)), "banners").Empty("banners", LM.Get("dip_ally_none"));
            return;
        }
        List<Kingdom> members = AllianceChronicle.Members(alliance);
        var inside = new HashSet<Kingdom>(members);
        Kingdom leader = members.FirstOrDefault();
        var foes = new HashSet<Kingdom>(DiplomacyLedger.Realms().Where(kingdom => !inside.Contains(kingdom) && members.Any(member => member.isEnemy(kingdom))));
        List<War> wars = alliance.getWars().Where(war => war?.data != null && war.isAlive() && !war.hasEnded()).Distinct().ToList();
        int years = Date.getYearsSince(alliance.data.created_time);
        float top = RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[0],
            ("banners", TextOf("dip_ally_count", members.Count), ShellColors.Gold, LM.Get("dip_ally_members")),
            ("calendar", TextOf("dip_ally_years", years), ShellColors.Text, LM.Get("dip_ally_kpi_age")),
            ("swords", wars.Count.ToString(), wars.Count > 0 ? ShellColors.Red : ShellColors.Muted, LM.Get("dip_ally_wars")));
        // 同盟名能就地改(原版同盟窗口能改，这里是它的去处，见 AllianceWindowRedirectPatch)
        page.NameText(alliance.data.name, 2f, 0f, 520f, 30f, ShellColors.Gold, 18f, text =>
        {
            if (MetaRename.Apply(alliance, text)) Refresh();
        });

        // ── 盟土 ──
        const float map = 400f;
        Color32 side = RealmMiniMap.Mix(RealmMiniMap.OwnGold, RealmMiniMap.Ink, 0.22f);
        Pane land = page.Card(0f, top, Left, map, LM.Get("dip_ally_land"), "title");
        WarMap.Draw(land, 0f, 0f, land.W, land.H, "diplomacy:alliance:" + alliance.id, new WarMap.Look
        {
            Focus = members,
            Legend = LegendOf("diplomacy_map_ally", RealmMiniMap.OwnGold) + "   " + LegendOf("diplomacy_map_war", RelWar),
            Tone = kingdom => kingdom == leader ? RealmMiniMap.OwnGold : inside.Contains(kingdom) ? side : foes.Contains(kingdom) ? RelWar : (Color32?)null,
            Ring = kingdom => kingdom == _focus || kingdom == _other, Flags = members.Take(6).ToList(), MoreFlags = 6,
            Tell = (kingdom, _) => Tell(kingdom, inside.Contains(kingdom) ? LM.Get(kingdom == leader ? "dip_ally_leader" : "dip_ally_member") : null),
            Pick = Choose
        });

        // ── 成员 ──
        float y = top + map + Gap;
        Pane card = page.Card(0f, y, Left, page.H - y, LM.Get("dip_ally_members"), "banners", LM.Get("national_power"));
        const float step = 40f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, members.Count * step, "diplomacy_alliance_members");
        float most = Mathf.Max(1f, (float)members.Max(member => member.GetNationalPower()));
        for (int i = 0; i < members.Count; i++)
        {
            Kingdom member = members[i];
            Pane row = list.Cell(0f, i * step, list.W, step - 4f, member == _focus || member == _other);
            row.Flag(member, 6f, 3f, 42f);
            row.Text(member.GetKingdomName(), 58f, 0f, 130f, step - 4f);
            row.Text(LM.Get(member == leader ? "dip_ally_leader" : "dip_ally_member"), 190f, 0f, 44f, step - 4f, member == leader ? ShellColors.Gold : ShellColors.Muted, 14f);
            float bar = list.W - 240f - 70f;
            row.Bar(240f, (step - 4f) / 2f - 5f, bar, 10f, ((float)member.GetNationalPower() / most, ShellColors.RingOn));
            int since = member.data.timestamp_alliance > 0d ? Date.getYearsSince(member.data.timestamp_alliance) : years;
            row.Text(TextOf("dip_ally_years", Mathf.Min(since, years)), list.W - 64f, 0f, 56f, step - 4f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, list.W, step - 4f, member == _focus ? null : () => Choose(member), member.GetKingdomFullName(),
                LM.Get("national_power") + "  " + UIHelper.ShortCount((long)member.GetNationalPower()));
        }

        // ── 合力 ──
        float x = Left + Gap, width = page.W - x;
        // 没在打仗：对盟外最强的一系
        List<Kingdom> rivals = foes.ToList();
        if (rivals.Count == 0)
        {
            Kingdom strongest = DiplomacyLedger.Realms().Where(kingdom => !inside.Contains(kingdom))
                .Select(kingdom => DiplomacyLedger.TopOf(kingdom) ?? kingdom).Where(kingdom => !inside.Contains(kingdom)).Distinct()
                .OrderByDescending(kingdom => DiplomacyLedger.StrengthOf(kingdom, true).power).FirstOrDefault();
            if (strongest != null) rivals.Add(strongest);
        }
        bool blocRival = foes.Count == 0;
        const float force = 260f;
        Pane versus = page.Card(x, top, width, force, LM.Get("dip_ally_strength"), "military",
            rivals.Count == 0 ? null : string.Join(" · ", rivals.Take(3).Select(kingdom => kingdom.GetKingdomName())));
        for (int i = 0; i < Mathf.Min(4, members.Count); i++) versus.Flag(members[i], i * 40f, 0f, 36f);
        versus.Text(LM.Get("dip_ally_versus"), 0f, 0f, versus.W, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        for (int i = 0; i < Mathf.Min(3, rivals.Count); i++) versus.Flag(rivals[i], versus.W - 36f - i * 40f, 0f, 36f);
        DiplomacyLedger.Strength ours = Sum(members, false), theirs = Sum(rivals, blocRival);
        float at = 36f;
        foreach ((string icon, string key, float left, float right) in new[]
                 {
                     ("crown", "national_power", ours.power, theirs.power), ("helmet", "diplomacy_power_army", ours.army, theirs.army),
                     ("anchor", "diplomacy_power_navy", ours.navy, theirs.navy), ("city", "diplomacy_power_cities", ours.cities, theirs.cities),
                     ("people", "i_population", ours.population, theirs.population), ("cash_coins", "diplomacy_power_money", ours.money, theirs.money)
                 })
        {
            (float one, float two) = WarMap.Shares(left, right);
            WarMap.Versus(versus, 0f, at, versus.W, icon, UIHelper.ShortCount((long)left), one, UIHelper.ShortCount((long)right), two,
                ShellColors.RingOn, ShellColors.Against, LM.Get(key));
            at += 30f;
        }

        // ── 战事 ──
        y = top + force + Gap;
        const float fights = 132f;
        Pane battle = page.Card(x, y, width, fights, LM.Get("dip_ally_wars"), "swords", wars.Count > 0 ? wars.Count.ToString() : null);
        if (wars.Count == 0) battle.Empty("bamboo", LM.Get("diplomacy_chip_peace"));
        else
        {
            Pane rows = battle.Scroll(0f, 0f, battle.W + 6f, battle.H, wars.Count * step, "diplomacy_alliance_wars");
            for (int i = 0; i < wars.Count; i++)
            {
                War war = wars[i];
                Pane row = rows.Cell(0f, i * step, rows.W, step - 4f);
                if (Alive(war.main_attacker)) row.Flag(war.main_attacker, 6f, 3f, 38f);
                row.Icon("swords", 50f, 4f);
                if (Alive(war.main_defender)) row.Flag(war.main_defender, 84f, 3f, 38f);
                row.Text(war.data.name, 132f, 0f, rows.W - 140f, step - 4f, ShellColors.Text, 15f);
                row.Hit(0f, 0f, rows.W, step - 4f, () => WarInfoWindow.Open(war), war.data.name);
            }
        }

        // ── 盟事 ──
        y += fights + Gap;
        List<(double at, string text)> events = AllianceChronicle.Events(alliance);
        Pane log = page.Card(x, y, width, page.H - y, LM.Get("dip_ally_log"), "book", events.Count.ToString());
        const float foot = 40f;
        Pane lines = log.Scroll(0f, 0f, log.W + 6f, log.H - foot, events.Count * 26f, "diplomacy_alliance_log");
        for (int i = 0; i < events.Count; i++)
        {
            lines.Text(HistoryDateFormatter.GetYear(events[i].at), 0f, i * 26f, 56f, 26f, ShellColors.Gold, 14f);
            lines.Text(events[i].text, 60f, i * 26f, lines.W - 62f, 26f, ShellColors.Text, 14f);
        }
        Kingdom picked = _other;
        string invite = AllianceChronicle.CanInvite(alliance, picked), expel = AllianceChronicle.CanExpel(alliance, picked);
        float third = (log.W - 12f) / 3f, by = log.H - 34f;
        string who = Alive(picked) ? picked.GetKingdomName() : "";
        log.Button(LM.Get("dip_ally_invite"), 0f, by, third, 34f, () => Act(AllianceChronicle.Invite(alliance, picked)), quiet: true, enabled: invite == null,
            title: TextOf("dip_ally_invite_tip", who), body: invite == null ? null : LM.Get(invite), size: 15f);
        log.Button(LM.Get("dip_ally_expel"), third + 6f, by, third, 34f, () => Act(AllianceChronicle.Expel(alliance, picked)), quiet: true, enabled: expel == null,
            title: TextOf("dip_ally_expel_tip", who), body: expel == null ? null : LM.Get(expel), size: 15f);
        log.Button(LM.Get("dip_ally_dissolve"), 2f * (third + 6f), by, third, 34f, () => Act(AllianceChronicle.Dissolve(alliance)),
            title: TextOf("dip_ally_dissolve_tip", alliance.data.name), size: 15f);
    }

    private void Act(bool done)
    {
        if (!done) return;
        // 同盟散了或焦点国已不在盟里：回总览
        if (!Alive(_focus) || !AllianceChronicle.Alive(_focus.getAlliance())) _page = Page.Overview;
        Refresh();
    }

    private static DiplomacyLedger.Strength Sum(IEnumerable<Kingdom> kingdoms, bool bloc)
    {
        var total = new DiplomacyLedger.Strength();
        foreach (Kingdom kingdom in kingdoms)
        {
            DiplomacyLedger.Strength one = DiplomacyLedger.StrengthOf(kingdom, bloc);
            total.power += one.power;
            total.army += one.army;
            total.navy += one.navy;
            total.cities += one.cities;
            total.population += one.population;
            total.money += one.money;
        }
        return total;
    }
}
