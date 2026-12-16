using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 军事页「都督」签(见 CommandAreaSystem；参考稿 Tasks/ui-mockups/command-area.png)：
//   · 看一区：左图标出所统各镇与大营，右边都督本人、跋扈、同中央的兵力对比，底下各镇与都督诸军；
//   · 加授：右边挑人，图上点相邻的镇加进来，底下列在任的
public sealed partial class MilitaryPage
{
    private enum CommandMode { View, Join, Leave, Grant }

    private static readonly Color32 CampTone = ShellColors.Hex(0xC08A35), AreaTone = ShellColors.Hex(0xA3722F), OpenTone = ShellColors.Hex(0x5F6B45);

    private CommandMode _command;
    // 正看着的那一区(认所在本镇)；加授时选中的人的本镇、点进来的镇
    private long _commandSeat = -1L, _grantSeat = -1L;
    // 右边正看着哪一镇(-1 = 主镇)
    private long _commandLook = -1L;
    private readonly List<long> _grantPick = new();

    private void ResetCommand()
    {
        _command = CommandMode.View;
        _commandSeat = _grantSeat = _commandLook = -1L;
        _grantPick.Clear();
    }

    private bool HasCommand => CommandAreaSystem.Available(_core);

    private int CommandCount => HasCommand ? _core.GetEmpire().data.command_areas?.Count ?? 0 : 0;

    private void Command(CommandMode mode)
    {
        _command = _command == mode ? CommandMode.View : mode;
        _grantPick.Clear();
        _grantSeat = -1L;
        _redraw();
    }

    private void DrawCommand(Pane page, float top)
    {
        if (!HasCommand)
        {
            page.Card(0f, top, page.W, page.H - top, LM.Get("command_tab"), "military").Empty("military", LM.Get("command_none"));
            return;
        }
        Empire empire = _core.GetEmpire();
        List<CommandAreaData> areas = CommandAreaSystem.RegionalOf(empire);
        CommandAreaData area = areas.FirstOrDefault(entry => entry.seat_kingdom_id == _commandSeat) ?? areas.FirstOrDefault();
        _commandSeat = area?.seat_kingdom_id ?? -1L;
        if (_command == CommandMode.Grant) DrawGrant(page, top, empire, areas);
        else DrawArea(page, top, empire, areas, area);
    }

    // ───────── 看一区 ─────────
    private void DrawArea(Pane page, float top, Empire empire, List<CommandAreaData> areas, CommandAreaData area)
    {
        const float upper = 432f, left = 626f;
        List<Kingdom> members = area == null ? new List<Kingdom>() : CommandAreaSystem.MembersOf(empire, area);
        Kingdom seat = area == null ? null : KingdomOf(area.seat_kingdom_id);
        List<Kingdom> open = _command == CommandMode.Join && area != null ? CommandAreaSystem.Joinable(empire, members) : new List<Kingdom>();

        Pane map = page.Card(0f, top, left, upper, LM.Get("command_area"), "title", areas.Count > 1 ? null : members.Count == 0 ? null : TextOf("command_members", members.Count));
        if (areas.Count > 1)
            page.Pager(left - 11f, top + 7f, areas.IndexOf(area), areas.Count, turn =>
            {
                _commandSeat = areas[turn].seat_kingdom_id;
                _commandLook = -1L;
                _command = CommandMode.View;
                _redraw();
            });
        DrawCommandMap(map, seat, members, open, _command switch
        {
            CommandMode.Join => LM.Get("command_join_hint"),
            CommandMode.Leave => LM.Get("command_leave_hint"),
            _ => ""
        }, kingdom =>
        {
            if (_command == CommandMode.Join && open.Contains(kingdom)) CommandAreaSystem.Join(empire, area, kingdom);
            else if (_command == CommandMode.Leave && CommandAreaSystem.CanLeave(area, kingdom)) CommandAreaSystem.Leave(empire, area, kingdom);
            else if (_command == CommandMode.View && members.Contains(kingdom)) _commandLook = kingdom.id;
            else return;
            _command = CommandMode.View;
            _redraw();
        });

        float x = left + 8f, width = page.W - x;
        if (area == null || seat == null) page.Card(x, top, width, upper, LM.Get("command_tab"), "military").Empty("military", LM.Get("command_none"));
        else if (members.FirstOrDefault(kingdom => kingdom.id == _commandLook && kingdom != seat) is Kingdom deputy)
            DrawDeputy(page, x, top, width, upper, empire, area, deputy);
        else DrawCommander(page, x, top, width, upper, empire, area, seat, members);

        float y = top + upper + 8f, low = page.H - y;
        CommandAreaData supreme = CommandAreaSystem.SupremeOf(empire);
        float side = supreme == null ? 0f : 336f, wide = page.W - (side > 0f ? side + 8f : 0f);
        Pane card = page.Card(0f, y, wide, low, LM.Get("command_troops"), "banners");
        string grant = "+ " + LM.Get("command_grant");
        float button = Pane.TextWidth(grant, 15f) + 26f;
        bool any = CommandAreaSystem.Candidates(empire).Count > 0;
        page.Button(grant, wide - 11f - button, y + 7f, button, 26f, () => Command(CommandMode.Grant), true, any, LM.Get("command_grant"),
            LM.Get(any ? "command_grant_tip" : "command_grant_unavailable"), 15f);
        if (members.Count == 0) card.Empty("banners", LM.Get("command_none"));
        else
        {
            int columns = Mathf.Max(3, members.Count);
            float cell = (card.W - 8f * (columns - 1)) / columns;
            for (int i = 0; i < members.Count; i++) DrawMember(card, i * (cell + 8f), cell, area, members[i]);
        }
        if (supreme != null) DrawSupreme(page.Card(page.W - side, y, side, low, CommandAreaSystem.TitleOf(empire, supreme), "palace"), empire, supreme);
    }

    private void DrawCommander(Pane page, float x, float y, float width, float height, Empire empire, CommandAreaData area, Kingdom seat, List<Kingdom> members)
    {
        CommandRules rules = CommandRules.Config;
        PersonView holder = CommandAreaSystem.HolderOf(area);
        string name = holder.Exists ? holder.Name : LM.Get("label_none");
        Pane card = page.Card(x, y, width, height, name, "military", LM.Get("command_regional"), true);
        card.Avatar(holder, 0f, 0f, 84f, ShellPeople.Faction(holder, empire), holder.Exists ? () => ShellPeople.Open(holder) : null, seat);
        float left = 98f, room = card.W - left;
        card.Text(name, left, 4f, room, 26f, ShellColors.Text, 18f);
        card.Text(CommandAreaSystem.TitleOf(empire, area), left, 32f, room, 20f, ShellColors.Gold, 14f);
        card.Text(TextOf("command_years", CommandAreaSystem.YearsOf(area)), left, 54f, room, 20f, ShellColors.Muted, 14f);

        float at = 96f;
        card.Line(0f, at, card.W, "sun", LM.Get("command_warfare"),
            (holder.Exists ? holder.Stat("warfare") : 0) + " · +" + Percent(CommandAreaSystem.Factor(seat) - 1f), ShellColors.Green, LM.Get("command_warfare_tip"));
        at += 32f;
        // 跋扈：条上三道刻度是朝廷想削、不奉诏、起兵
        Color32 tone = DefianceColor(area.defiance);
        card.Meter(0f, at, card.W, "swords", LM.Get("command_defiance"), area.defiance / 100f, tone, Mathf.RoundToInt(area.defiance).ToString(), 62f, 40f,
            TextOf("command_defiance_tip", rules.trim_from, rules.refuse_from, rules.rebel_from));
        float barLeft = 33f + 62f + 6f, bar = card.W - 40f - 6f - barLeft;
        foreach (float mark in new[] { rules.trim_from, rules.refuse_from, rules.rebel_from })
            card.Fill(barLeft + bar * mark / 100f - 1f, at + 6f, 2f, 16f, ShellColors.Cream);
        at += 38f;
        card.Fill(0f, at, card.W, 2f, ShellColors.Rule);
        at += 8f;
        float own = CommandAreaSystem.Troops(members), centre = CommandAreaSystem.Troops(new[] { empire.CoreKingdom });
        card.Text(LM.Get("command_own") + " " + CorpsSystem.ShortStrength(own), 0f, at, card.W / 2f, 24f, ShellColors.Gold, 14f);
        card.Text(LM.Get("command_centre") + " " + CorpsSystem.ShortStrength(centre), card.W / 2f, at, card.W / 2f, 24f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
        float all = Mathf.Max(1f, own + centre);
        card.Bar(0f, at + 28f, card.W, 16f, (own / all, CampTone), (centre / all, ShellArt.Nation(empire.CoreKingdom)));
        at += 52f;
        float shortfall = Mathf.Clamp01(seat.GetOrCreate().corps_pay_shortfall);
        card.Line(0f, at, card.W, "cash_coins", LM.Get("command_pay"), shortfall < 0.01f ? LM.Get("command_pay_full") : TextOf("command_pay_short", Percent(shortfall)),
            shortfall < 0.01f ? ShellColors.Green : ShellColors.Red);

        const float tall = 34f, gap = 6f;
        float half = (card.W - gap) / 2f, low = card.H - tall * 2f - gap;
        bool joinable = CommandAreaSystem.Joinable(empire, members).Count > 0, removable = members.Any(kingdom => CommandAreaSystem.CanLeave(area, kingdom));
        card.Button(LM.Get("command_join"), 0f, low, half, tall, () => Command(CommandMode.Join), _command != CommandMode.Join, joinable, LM.Get("command_join"),
            LM.Get(joinable ? "command_join_tip" : "command_join_none"), 15f);
        card.Button(LM.Get("command_leave"), half + gap, low, half, tall, () => Command(CommandMode.Leave), _command != CommandMode.Leave, removable, LM.Get("command_leave"),
            removable ? TextOf("command_leave_tip", rules.trim_anger) : LM.Get("command_leave_none"), 15f);
        CorpsData camp = CampOf(seat);
        card.Button(LM.Get("corps_locate"), 0f, low + tall + gap, half, tall, () =>
        {
            if (!CorpsMapRenderer.Locate(camp)) Say("corps_locate_unavailable");
        }, true, camp != null, LM.Get("corps_locate"), LM.Get("corps_locate_description"), 15f);
        card.Button(LM.Get("command_relieve"), half + gap, low + tall + gap, half, tall, () =>
        {
            bool rebelled = CommandAreaSystem.Relieve(empire, area);
            WorldTip.showNow(TextOf(rebelled ? "command_relieve_rebelled" : "command_relieve_done", name), false, "top", 4f);
            _command = CommandMode.View;
            _redraw();
        }, false, true, LM.Get("command_relieve"), TextOf("command_relieve_tip", Percent(CommandAreaSystem.ResistChance(empire, area))), 15f);
    }

    // 所统的别镇：那一镇的国君、兵力、军饷、肯不肯跟着反
    private void DrawDeputy(Pane page, float x, float y, float width, float height, Empire empire, CommandAreaData area, Kingdom kingdom)
    {
        PersonView ruler = kingdom.RulerPerson();
        string name = ruler.Exists ? ruler.Name : LM.Get("label_none");
        Pane card = page.Card(x, y, width, height, name, "military", kingdom.GetKingdomName(), true);
        card.Avatar(ruler, 0f, 0f, 84f, ShellPeople.Faction(ruler, empire), ruler.Exists ? () => ShellPeople.Open(ruler) : null, kingdom);
        float left = 98f, room = card.W - left;
        card.Text(name, left, 4f, room, 26f, ShellColors.Text, 18f);
        card.Text(kingdom.GetKingdomName(), left, 32f, room, 20f, ShellColors.Gold, 14f);
        card.Text(TextOf("command_deputy_of", CommandAreaSystem.HolderOf(area) is { Exists: true } holder ? holder.Name : LM.Get("label_none")),
            left, 54f, room, 20f, ShellColors.Muted, 14f);

        float at = 96f, follow = CommandRules.Config.Follow(area.defiance);
        card.Line(0f, at, card.W, "sun", LM.Get("command_warfare"), (ruler.Exists ? ruler.Stat("warfare") : 0).ToString(), ShellColors.Green);
        card.Line(0f, at += 32f, card.W, "crown", LM.Get("command_renown"), (ruler.Exists ? ruler.Renown : 0).ToString());
        card.Line(0f, at += 32f, card.W, "helmet", LM.Get("corps_col_strength"),
            CorpsSystem.ShortStrength(CommandAreaSystem.Troops(new[] { kingdom })) + " · " +
            TextOf("corps_chip_count", CorpsSystem.Of(kingdom).Count(corps => !corps.militia && corps.strength >= 1f)));
        float shortfall = Mathf.Clamp01(kingdom.GetOrCreate().corps_pay_shortfall);
        card.Line(0f, at += 32f, card.W, "cash_coins", LM.Get("command_pay"), shortfall < 0.01f ? LM.Get("command_pay_full") : TextOf("command_pay_short", Percent(shortfall)),
            shortfall < 0.01f ? ShellColors.Green : ShellColors.Red);
        card.Meter(0f, at + 34f, card.W, "broken_chain", LM.Get("command_follow"), follow, ShellColors.Against, Percent(follow), 62f, 44f,
            TextOf("command_follow_tip", Percent(follow)));

        const float tall = 34f, gap = 6f;
        float half = (card.W - gap) / 2f, low = card.H - tall;
        CorpsData camp = CampOf(kingdom);
        card.Button(LM.Get("corps_locate"), 0f, low, half, tall, () =>
        {
            if (!CorpsMapRenderer.Locate(camp)) Say("corps_locate_unavailable");
        }, true, camp != null, LM.Get("corps_locate"), LM.Get("corps_locate_description"), 15f);
        card.Button(LM.Get("command_back_seat"), half + gap, low, half, tall, () =>
        {
            _commandLook = -1L;
            _redraw();
        }, true, size: 15f);
    }

    private void DrawMember(Pane card, float x, float width, CommandAreaData area, Kingdom kingdom)
    {
        bool camp = kingdom.id == area.seat_kingdom_id;
        Pane cell = card.Cell(x, 0f, width, card.H, _commandLook < 0L || !area.members.Contains(_commandLook) ? camp : kingdom.id == _commandLook);
        PersonView ruler = kingdom.RulerPerson();
        List<CorpsData> corps = CorpsSystem.Of(kingdom).Where(entry => !entry.militia && entry.strength >= 1f).ToList();
        float men = CommandAreaSystem.Troops(new[] { kingdom });
        cell.Avatar(ruler, 8f, 8f, 56f, null, null, kingdom);
        cell.Text(kingdom.GetKingdomName(), 74f, 12f, width - 74f - 56f, 22f, ShellColors.Gold);
        cell.Text(ruler.Exists ? ruler.Name : LM.Get("label_none"), 74f, 36f, width - 74f - 8f, 22f, ShellColors.Text, 15f);
        cell.Flag(kingdom, width - 52f, 10f, 44f);
        float middle = 64f + Mathf.Max(0f, (card.H - 64f - 72f) / 3f);
        float used = cell.IconText("helmet", CorpsSystem.ShortStrength(men), 8f, middle, ShellColors.Text, 15f, 80f);
        // 各支一枚兵种图标，摆不下的写个数
        int fit = Mathf.Max(1, Mathf.FloorToInt((width - 24f - used) / 22f)), shown = corps.Count <= fit ? corps.Count : fit - 1;
        for (int i = 0; i < shown; i++) cell.Picture(ArmIcon(corps[i]), width - 8f - (i + 1) * 22f, middle + 4f, 20f, 20f);
        if (shown < corps.Count) cell.Text("+" + (corps.Count - shown), width - 8f - (shown + 1) * 22f, middle + 4f, 22f, 20f, ShellColors.Muted, 13f);
        float low = card.H - 36f;
        float follow = CommandRules.Config.Follow(area.defiance);
        if (camp) cell.IconText("palace", LM.Get("command_camp"), 8f, low, ShellColors.Text, 14f, width - 50f);
        else cell.Meter(8f, low, width - 16f, "broken_chain", LM.Get("command_follow"), follow, ShellColors.Against, Percent(follow), 34f, 40f);
        // 点哪一镇，右边就看哪一镇；本人的窗口从右边的头像进
        cell.Hit(0f, 0f, width, card.H, () =>
        {
            _commandLook = camp ? -1L : kingdom.id;
            _redraw();
        }, kingdom.GetKingdomName(), string.Join("\n", new[]
        {
            LM.Get("corps_col_strength") + " " + CorpsSystem.ShortStrength(men) + " · " + TextOf("corps_chip_count", corps.Count),
            camp ? LM.Get("command_camp_tip") : TextOf("command_follow_tip", Percent(follow))
        }));
    }

    private void DrawSupreme(Pane card, Empire empire, CommandAreaData supreme)
    {
        PersonView holder = CommandAreaSystem.HolderOf(supreme);
        List<Kingdom> members = CommandAreaSystem.MembersOf(empire, supreme);
        card.Avatar(holder, 0f, 0f, 60f, ShellPeople.Faction(holder, empire), holder.Exists ? () => ShellPeople.Open(holder) : null, empire.CoreKingdom);
        card.Text(holder.Exists ? holder.Name : LM.Get("label_none"), 72f, 6f, card.W - 72f, 24f);
        card.Text(LM.Get(supreme.wartime ? "command_supreme_wartime" : "command_supreme_minister"), 72f, 32f, card.W - 72f, 20f, ShellColors.Muted, 14f);
        float step = Mathf.Clamp((card.H - 64f) / 3f, 24f, 32f), at = 66f;
        card.Line(0f, at, card.W, "helmet", LM.Get("corps_col_strength"), CorpsSystem.ShortStrength(CommandAreaSystem.Troops(members)));
        if (!supreme.wartime)
        {
            int grip = Mathf.Clamp(empire.data.powerful_minister_progress, 0, 100);
            card.Meter(0f, at += step, card.W, "seal", LM.Get("command_grip"), grip / 100f, ShellColors.Against, grip.ToString(), 62f, 40f, LM.Get("command_grip_tip"));
        }
        card.Line(0f, at + step, card.W, "banners", LM.Get("command_under"),
            TextOf("command_members", members.Count) + " · " + TextOf("command_years_short", CommandAreaSystem.YearsOf(supreme)));
    }

    // ───────── 加授 ─────────
    private void DrawGrant(Pane page, float top, Empire empire, List<CommandAreaData> areas)
    {
        const float upper = 482f, left = 626f, step = 76f;
        List<(Kingdom kingdom, PersonView ruler, float danger)> people = CommandAreaSystem.Candidates(empire);
        (Kingdom kingdom, PersonView ruler, float danger) chosen = people.FirstOrDefault(entry => entry.kingdom.id == _grantSeat);
        if (chosen.kingdom == null && people.Count > 0)
        {
            chosen = people[0];
            _grantPick.Clear();
        }
        _grantSeat = chosen.kingdom?.id ?? -1L;
        var members = new List<Kingdom>();
        if (chosen.kingdom != null) members.Add(chosen.kingdom);
        members.AddRange(_grantPick.Select(KingdomOf).Where(kingdom => kingdom != null && kingdom.GetEmpire() == empire && !members.Contains(kingdom)));
        List<Kingdom> open = members.Count == 0 ? new List<Kingdom>() : CommandAreaSystem.Joinable(empire, members);

        Pane map = page.Card(0f, top, left, upper, LM.Get("command_grant_pick"), "title", TextOf("command_members_of", members.Count, CommandRules.Config.area_max_members));
        Pane legend = map.Sub(0f, map.H - 28f, map.W, 28f, "Legend");
        float at = 0f;
        foreach ((Color32 color, string key) in new[] { (CampTone, "command_camp"), (AreaTone, "command_legend_chosen"), (OpenTone, "command_legend_open") })
        {
            legend.Fill(at, 6f, 14f, 14f, color);
            string text = LM.Get(key);
            float wide = Pane.TextWidth(text, 14f) + 4f;
            legend.Text(text, at + 20f, 0f, wide, 26f, ShellColors.Text, 14f);
            at += wide + 38f;
        }
        DrawCommandMap(map, chosen.kingdom, members, open, "", kingdom =>
        {
            if (open.Contains(kingdom)) _grantPick.Add(kingdom.id);
            else if (_grantPick.Contains(kingdom.id))
            {
                // 去掉一镇，连带去掉因此挨不上的
                _grantPick.Remove(kingdom.id);
                var kept = new List<Kingdom> { chosen.kingdom };
                foreach (long id in _grantPick.ToList())
                    if (KingdomOf(id) is { } other && CommandAreaSystem.Joinable(empire, kept).Contains(other)) kept.Add(other);
                    else _grantPick.Remove(id);
            }
            else return;
            _redraw();
        }, 32f);

        float x = left + 8f, width = page.W - x;
        Pane card = page.Card(x, top, width, upper, LM.Get("command_grant"), "military", null, true);
        page.Square(x + width - 37f, top + 8f, "×", () => Command(CommandMode.View));
        const float tail = 150f;
        if (people.Count == 0) card.Empty("people", LM.Get("command_grant_unavailable"));
        else
        {
            Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H - tail, people.Count * step, "command_grant");
            for (int i = 0; i < people.Count; i++)
            {
                (Kingdom kingdom, PersonView ruler, float danger) = people[i];
                string level = LM.Get(danger >= 2.5f ? "command_danger_high" : danger >= 1f ? "command_danger_mid" : "command_danger_low");
                Pane row = list.Person(0f, i * step, list.W, step - 6f, ruler, ruler.Name, kingdom.GetKingdomName(),
                    LM.Get("command_warfare") + " " + ruler.Stat("warfare") + " · " + LM.Get("command_renown") + " " + ruler.Renown, kingdom == chosen.kingdom,
                    ShellPeople.Faction(ruler, empire), kingdom, () =>
                    {
                        if (_grantSeat != kingdom.id) _grantPick.Clear();
                        _grantSeat = kingdom.id;
                        _redraw();
                    }, textWidth: list.W - 170f);
                row.Text(level, list.W - 88f, 0f, 80f, step - 6f, danger >= 1f ? ShellColors.Orange : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            }
            float own = CommandAreaSystem.Troops(members), all = CommandAreaSystem.Troops(empire.kingdoms_list.Where(Alive));
            float y = card.H - tail + 8f, share = all <= 0f ? 0f : own / all;
            card.Fill(0f, y - 4f, card.W, 2f, ShellColors.Rule);
            card.Line(0f, y, card.W, "helmet", LM.Get("command_joint"), CorpsSystem.ShortStrength(own), ShellColors.Gold);
            card.Meter(0f, y + 30f, card.W, "swords", LM.Get("command_share"), share, ShellColors.Orange, Percent(share), 62f, 44f, LM.Get("command_share_tip"));
            card.Line(0f, y + 60f, card.W, "sun", LM.Get("command_bonus"), "+" + Percent(WarCommandSystem.BonusOf(chosen.ruler) - 1f), ShellColors.Green, LM.Get("command_warfare_tip"));
            float half = (card.W - 6f) / 2f;
            bool ready = members.Count >= CommandRules.Config.area_min_members;
            card.Button(LM.Get("command_grant_do"), 0f, card.H - 34f, half, 34f, () =>
            {
                CommandAreaSystem.Grant(empire, chosen.kingdom, chosen.ruler, members.Skip(1).ToList());
                _commandSeat = chosen.kingdom.id;
                Command(CommandMode.View);
            }, false, ready, LM.Get("command_grant_do"), LM.Get(ready ? "command_grant_tip" : "command_grant_more"), 15f);
            card.Button(LM.Get("command_cancel"), half + 6f, card.H - 34f, half, 34f, () => Command(CommandMode.View), true, size: 15f);
        }

        float low = top + upper + 8f;
        CommandAreaData supreme = CommandAreaSystem.SupremeOf(empire);
        var posts = new List<CommandAreaData>(areas);
        if (supreme != null) posts.Add(supreme);
        Pane bottom = page.Card(0f, low, page.W, page.H - low, LM.Get("command_in_post"), "banners", posts.Count.ToString());
        if (posts.Count == 0)
        {
            bottom.Empty("banners", LM.Get("command_none"));
            return;
        }
        int columns = Mathf.Max(3, posts.Count);
        float cell = (bottom.W - 8f * (columns - 1)) / columns, tall = Mathf.Min(bottom.H, 84f);
        for (int i = 0; i < posts.Count; i++)
        {
            CommandAreaData post = posts[i];
            PersonView holder = CommandAreaSystem.HolderOf(post);
            string lands = post.supreme ? LM.Get(post.wartime ? "command_supreme_wartime" : "command_supreme_minister")
                : string.Join(LM.Get("command_list_separator"), CommandAreaSystem.MembersOf(empire, post).Select(kingdom => kingdom.GetKingdomName()));
            Pane row = bottom.Person(i * (cell + 8f), (bottom.H - tall) / 2f, cell, tall, holder, holder.Exists ? holder.Name : LM.Get("label_none"),
                CommandAreaSystem.TitleOf(empire, post), lands, false, ShellPeople.Faction(holder, empire), post.supreme ? empire.CoreKingdom : KingdomOf(post.seat_kingdom_id), () =>
                {
                    if (!post.supreme) _commandSeat = post.seat_kingdom_id;
                    Command(CommandMode.View);
                }, textWidth: cell - 160f);
            float value = post.supreme ? empire.data.powerful_minister_progress : post.defiance;
            if (!post.supreme || !post.wartime)
                row.Text(LM.Get(post.supreme ? "command_grip" : "command_defiance") + " " + Mathf.RoundToInt(value), cell - 88f, 0f, 80f, tall,
                    DefianceColor(value), 14f, TextAnchor.MiddleRight);
        }
    }

    // ───────── 图 ─────────
    // 所统各镇金色、可加的绿色、帝国其余各国压暗的国色；各镇的军连虚线到大营
    private void DrawCommandMap(Pane card, Kingdom seat, List<Kingdom> members, List<Kingdom> open, string legend, Action<Kingdom> pick, float below = 0f)
    {
        var marks = new List<WarMap.Mark>();
        var links = new List<(Vector2 from, Vector2 to)>();
        CorpsData camp = seat == null ? null : CampOf(seat);
        Vector2 home = Vector2.zero;
        bool settled = seat != null && (WarMap.TryTile(camp == null ? null : CorpsSystem.Zone(camp), out home) || WarMap.TryTile(seat.capital, out home));
        if (WarMap.TryTile(_core.capital, out Vector2 court))
            marks.Add(new WarMap.Mark { Tile = court, Picture = ShellArt.Icon("palace"), Size = 28f, Label = _core.capital.GetCityName(), Text = _core.GetKingdomName() });
        foreach (Kingdom kingdom in members.Concat(open))
        {
            if (kingdom == seat || !WarMap.TryTile(kingdom.capital, out Vector2 at)) continue;
            bool joined = members.Contains(kingdom);
            if (joined && settled) links.Add((at, home));
            Kingdom target = kingdom;
            marks.Add(new WarMap.Mark
            {
                Tile = at, Picture = ShellArt.Icon(joined ? "helmet" : "banners"), Size = 24f, Label = (joined ? "" : "+ ") + kingdom.GetKingdomName(), Action = () => pick(target),
                Text = kingdom.GetKingdomName() + " · " + CorpsSystem.ShortStrength(CommandAreaSystem.Troops(new[] { kingdom }))
            });
        }
        if (settled)
            marks.Add(new WarMap.Mark
            {
                Tile = home, Picture = ShellArt.Icon("military"), Size = 34f, Action = () => pick(seat), Label = seat.GetKingdomName() + LM.Get("command_camp"),
                Text = seat.GetKingdomName() + " · " + CorpsSystem.ShortStrength(CommandAreaSystem.Troops(new[] { seat }))
            });
        Empire empire = _core.GetEmpire();
        // 镜头对着这一区，没有就看全国
        List<Kingdom> focus = members.Count > 0 ? members.Concat(open).Append(_core).ToList() : _realms;
        WarMap.Draw(card, 0f, 0f, card.W, card.H - below, "command", new WarMap.Look
        {
            Focus = focus, Marks = marks, Links = links, Legend = legend, Pick = pick, Ring = kingdom => kingdom.GetEmpire() == empire,
            Tone = kingdom => kingdom == seat ? CampTone : members.Contains(kingdom) ? AreaTone : open.Contains(kingdom) ? OpenTone
                : kingdom.GetEmpire() == empire ? ShellColors.Shade(ShellArt.Nation(_core), 0.72f) : (Color32?)null,
            Tell = (kingdom, city) => kingdom.GetKingdomName() + (city == null ? "" : " · " + city.GetCityName())
        });
    }

    // 大营：本镇兵最多的那一支
    private static CorpsData CampOf(Kingdom seat) =>
        CorpsSystem.Of(seat).Where(corps => !corps.militia && corps.strength >= 1f).OrderByDescending(corps => corps.strength).FirstOrDefault();

    private static Color32 DefianceColor(float value) =>
        value >= CommandRules.Config.refuse_from ? ShellColors.Red : value >= CommandRules.Config.trim_from ? ShellColors.Orange : ShellColors.Green;

    private static string Percent(float share) => Mathf.RoundToInt(share * 100f) + "%";
}
