using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 教廷与帝国(西方，见 PapacySystem)：
//   教廷：教权对皇权、加冕叙任绝罚，下面两党地图与能做的事；本国：教廷的底细、本国与教廷的往来(大分裂、国教会、宗教改革、普世之名)；
//   圣战：进行中的圣战、骑士团。阿拉伯一线(见 PapacySystem.Caliphate)另画：所奉的哈里发、册封、对立哈里发
public sealed class PapacyPage
{
    private const int See = 0, Realm = 1, Crusade = 2;
    private const float Gap = 8f;

    private readonly Action _redraw;
    private Empire _empire;
    private Kingdom _core;
    private int _tab;

    public PapacyPage(Action redraw) => _redraw = redraw;

    public void Reset() => _tab = See;

    private static string L(string key) => LM.Get(key);
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _core = realm;
        _empire = realm.GetEmpire();
        Pane page = shell.OpenPage();
        Religion own = PapacySystem.ReligionOf(_empire);
        bool western = PapacySystem.IsWestern(_empire);
        if (!western && PapacySystem.AppliesCaliphal(_empire))
        {
            DrawCaliphate(page, own);
            return;
        }
        // 奉教派的帝国：教派没有教廷，这页看号召力所在的本宗(见 ReligionSphere"教派与圣地")；据着圣地的教派看自家教廷
        Religion religion = PapacySystem.HoldsHolySite(own) ? own : ReligionSphere.Root(own);
        if (!western || religion == null || PapacySystem.HolyCity(religion) == null)
        {
            float at = RealmShell.Head(page, null);
            Pane none = page.Card(0f, at, page.W, page.H - at, L("empire_papacy"), "temple");
            none.Empty("temple", L("papacy_none_title"));
            none.Paragraph((none.W - 620f) / 2f, none.H / 2f + 48f, 620f, L("papacy_none_hint"), ShellColors.Muted, 14f);
            return;
        }
        float authority = PapacySystem.Authority(religion), crown = Crown();
        void Turn(int tab)
        {
            _tab = tab;
            _redraw();
        }
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
            {
                (L("papacy_see_title"), _tab == See, () => Turn(See)), (L("papacy_tab_realm"), _tab == Realm, () => Turn(Realm)), (L("papacy_crusade_title"), _tab == Crusade, () => Turn(Crusade))
            },
            ("book", religion.name, ShellColors.Text, Status(religion)), ("temple", $"{authority:0}", ShellColors.Gold, L("papacy_authority")),
            ("crown", $"{crown:0}", ShellColors.Cyan, L(HolyRomanSystem.HasDiet(_empire) ? "diet_authority" : _empire.LegitimacyLabelKey)));
        switch (_tab)
        {
            case Realm: DrawRealm(page, top, religion, own); break;
            case Crusade: DrawCrusade(page, top, religion); break;
            default: DrawSee(page, top, religion, authority, crown); break;
        }
    }

    // 皇权：有帝国议会的看帝国权威，别的看正统
    private float Crown() => HolyRomanSystem.HasDiet(_empire) ? HolyRomanSystem.Authority(_empire) : Mathf.Clamp(_empire.Legitimacy, 0, 100);

    private static string Status(Religion religion)
    {
        if (religion.GetOrCreate().Schism) return L("papacy_state_schism");
        if (PapacySystem.ExileCity(religion) is { } exile) return F("papacy_state_exile", exile.GetCityName());
        if (PapacySystem.IsCaptive(religion)) return L("papacy_state_captive");
        return L(PapacySystem.Papacy(religion) == null ? "papacy_see_lost" : "papacy_state_free");
    }

    // 加冕：非君主政体(古典共和等)不在教廷加冕之列，不显示"未加冕"，免得像是缺了什么
    private (string text, Color32 color) Coronation()
    {
        PapalRelationState state = PapacySystem.State(_empire);
        if (!PapacySystem.Applies(_empire)) return (L("papacy_crown_na"), ShellColors.Muted);
        if (PapacySystem.IsHolySee(_empire)) return (L("papacy_crown_holy_see"), ShellColors.Green);
        if (PapacySystem.IsExcommunicated(_empire)) return (L("papacy_crown_banned"), ShellColors.Red);
        if (PapacySystem.IsCrowned(_empire))
            return (L(state.self_crowned ? "papacy_crown_self" : state.crowned_by_rival ? "papacy_crown_antipope" : "papacy_crown_pope"), ShellColors.Green);
        return (L("papacy_crown_none"), ShellColors.Orange);
    }

    private (string text, Color32 color) Ban()
    {
        PapalRelationState state = PapacySystem.State(_empire);
        return PapacySystem.IsExcommunicated(_empire)
            ? (F("papacy_ban_detail", L(state.excommunication_reason), Date.getYearsSince(state.excommunicated_at)), ShellColors.Red) : (L("label_none"), ShellColors.Muted);
    }

    // ───────── 教廷 ─────────
    private void DrawSee(Pane page, float top, Religion religion, float authority, float crown)
    {
        const float upper = 236f, left = 586f;
        PapalRelationState state = PapacySystem.State(_empire);
        // 西方大分裂：本国奉对立教宗的显示那一位(见 PapacySystem.Antipope)；教宗按人认，多半没有实体
        bool rival = PapacySystem.ActiveSchism(religion) != null && PapacySystem.FollowsAntipope(_empire);
        PersonView pope = rival ? PapacySystem.AntipopePerson(religion) : PapacySystem.PopePerson(religion), emperor = _empire.EmperorPerson;
        Kingdom seat = rival ? PapacySystem.AntipopeSee(religion) : PapacySystem.Papacy(religion);
        Pane card = page.Card(0f, top, page.W, upper, L("papacy_balance"), "temple", Status(religion));
        const float face = 100f, from = face + 20f;
        float span = card.W - 2f * from;
        void Person(float x, PersonView who, Kingdom realm, string post, string name)
        {
            card.Avatar(who, x, 4f, face, null, who.Exists ? () => ShellPeople.Open(who) : null, realm);
            card.Text(post, x - 10f, 108f, face + 20f, 22f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
            card.Text(name, x - 10f, 130f, face + 20f, 22f, ShellColors.Text, 15f, TextAnchor.MiddleCenter);
        }
        Person(4f, pope, seat, L(rival ? "papacy_antipope" : "papacy_pope"), pope.Exists ? pope.Name : L("label_none"));
        Person(card.W - face - 4f, emperor, _core, L("papacy_crown_side"), emperor.Alive ? emperor.Name : L("office_vacant"));
        float total = Mathf.Max(1f, authority + crown);
        card.Bar(from, 4f, span, 20f, (authority / total, ShellColors.Gold), (crown / total, ShellColors.Hex(0x3D5590)));
        card.Text($"{authority:0}", from, 27f, 80f, 24f, ShellColors.Gold, 18f);
        card.Text($"{crown:0}", from + span - 80f, 27f, 80f, 24f, ShellColors.Cyan, 18f, TextAnchor.MiddleRight);
        (string crowned, Color32 tone) = Coronation();
        (string ban, Color32 banned) = Ban();
        int investiture = PapacySystem.Investiture(_empire);
        bool contest = PapacySystem.InContest(_empire);
        card.Line(from, 56f, span, "edict", L("papacy_investiture"), L("papacy_investiture_" + investiture) + (contest ? " · " + F("papacy_contest_years", Date.getYearsSince(state.investiture_contest_at)) : ""),
            contest ? ShellColors.Red : investiture == 0 ? ShellColors.Gold : ShellColors.Cyan, contest ? L("papacy_contest") : null);
        card.Line(from, 87f, span, "crown", L("papacy_coronation"), crowned, tone);
        card.Line(from, 118f, span, "furnace", L("papacy_ban"), ban, banned);
        card.Line(from, 149f, span, "ingots", L("papacy_tithe"), MoneyDisplay.Format(state.tithe_paid), ShellColors.Gold);

        // 两党：教皇党金、皇帝党蓝，中央暗金
        float below = top + upper + Gap, lower = page.H - below;
        List<Kingdom> popes = PapacySystem.PartyMembers(_empire, PapacySystem.PartyPope), emperors = PapacySystem.PartyMembers(_empire, PapacySystem.PartyEmperor);
        Pane map = page.Card(0f, below, left, lower, L("papacy_parties"), "compass");
        Color32 blue = ShellColors.Hex(0x3D5590);
        float x = left - 11f;
        foreach ((string key, int count, Color32 color) in new[] { ("papacy_party_emperor", emperors.Count, blue), ("papacy_party_pope", popes.Count, ShellColors.Gold) })
        {
            string text = $"{L(key)} {count}";
            float width = Pane.TextWidth(text, 15f) + 4f;
            page.Text(text, x - width, below + 8f, width, 24f, ShellColors.Text, 15f);
            page.Fill(x - width - 20f, below + 13f, 14f, 14f, color);
            x -= width + 32f;
        }
        var members = new HashSet<Kingdom>(_empire.kingdoms_list.Where(PageBits.Alive)) { _core };
        var sides = members.ToDictionary(member => member, member => popes.Contains(member) ? 1 : emperors.Contains(member) ? 2 : 0);
        ShellMap.Place(map, 0f, 0f, map.W, map.H, "empire:papacy:" + _empire.id, members, L("mini_map_zoom_hint"), (data, say) =>
        {
            Color32[] tones = data.Kingdoms.Select(kingdom => !sides.TryGetValue(kingdom, out int side) ? kingdom == seat ? ShellColors.Hex(0xC9B98A) : RealmMiniMap.QuietColor
                : side == 1 ? ShellColors.Gold : side == 2 || kingdom == _core ? blue : ShellColors.Neutral).ToArray();
            var pixels = new Color32[data.Owner.Length];
            for (int at = 0; at < pixels.Length; at++)
            {
                int owner = data.Owner[at];
                pixels[at] = owner >= 0 ? tones[owner] : owner == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
            }
            RealmMiniMap.Outline(data, pixels, data.Owner, owner => owner >= 0 && data.Kingdoms[owner] == _core, ShellColors.Cream);
            var frame = new ClaimTargetMap.Frame
            {
                Width = data.Width, Height = data.Height, Pixels = pixels,
                OnClick = (px, py) =>
                {
                    int owner = data.Owner[py * data.Width + px];
                    if (owner >= 0) KingdomOverviewWindow.Open(data.Kingdoms[owner]);
                },
                OnHover = (px, py) =>
                {
                    int owner = px < 0 ? -1 : data.Owner[py * data.Width + px];
                    Kingdom kingdom = owner < 0 ? null : data.Kingdoms[owner];
                    say(kingdom == null ? null : kingdom.GetKingdomFullName() + (sides.TryGetValue(kingdom, out int side) && side > 0 ? "  " + L(side == 1 ? "papacy_party_pope" : "papacy_party_emperor") : ""));
                }
            };
            ShellMap.PlantFlags(frame, data, members, 0);
            return frame;
        });
        DrawDeeds(page, left + Gap, below, page.W - left - Gap, lower, religion);
    }

    // 能做的事：做不成的灰着，缘由在悬停里；缘由随时会变的(圣战、骑士团)点了再说
    private void DrawDeeds(Pane page, float x, float y, float width, float height, Religion religion)
    {
        string Blocked(string key) => string.IsNullOrEmpty(key) ? null : F(key, _empire.GetEmpireFullName());
        bool holy = PapacySystem.HasHolyName(_empire), banned = PapacySystem.IsExcommunicated(_empire), named = RealmNamingSystem.Holder(_empire) != null;
        var deeds = new List<(string key, string icon, string blocked, Func<string> act)>
        {
            ("papacy_act_crown", "crown", Blocked(PapacySystem.CrownBlocker(_empire)), () => PapacySystem.ActCrown(_empire) ? WesternTitles.CrownShortfall(_empire) : Blocked(PapacySystem.CrownBlocker(_empire)) ?? L("diet_act_failed")),
            (banned ? "papacy_act_lift" : "papacy_act_ban", "furnace", Blocked(PapacySystem.BanBlocker(_empire)),
                () => PapacySystem.ActToggleBan(_empire) ? null : Blocked(PapacySystem.BanBlocker(_empire)) ?? L("diet_act_failed")),
            ("papacy_act_crusade", "swords", PapacySystem.ActiveCrusade(religion) != null ? L("papacy_crusade_running") : null, () => PapacySystem.ActCrusade(_empire) ? null : L("papacy_no_target")),
            ("papacy_act_order", "helmet", null, () => PapacySystem.ActFoundOrder(_empire) ? null : L("papacy_orders_full")),
            (holy ? "papacy_act_holy_revoke" : "papacy_act_holy", "phoenix", Blocked(PapacySystem.HolyBlocker(_empire)),
                () => PapacySystem.ActHoly(_empire) ? null : Blocked(PapacySystem.HolyBlocker(_empire)) ?? L("diet_act_failed")),
            // 普世之名：直接授(天下已有别的普世皇帝时转授，从那家收回)、收回
            (named ? "papacy_act_universal_transfer" : "papacy_act_universal", "title", null, () => RealmNamingSystem.DecreeUniversal(_empire) ? null : Blocked("papacy_universal_blocked")),
            ("papacy_act_universal_revoke", "broken_chain", null, () =>
            {
                RealmNamingSystem.DecreeRevoke(_empire);
                return null;
            }),
            // 宗教裁判：设、撤(见 HeresySystem)
            (HeresySystem.Stance(_core) == HeresyRealm.Trial ? "heresy_act_close" : "heresy_act_open", "sentencing", Blocked(HeresySystem.DecreeBlocker(_core)),
                () => HeresySystem.Decree(_core) ? null : Blocked(HeresySystem.DecreeBlocker(_core)))
        };
        Pane card = page.Card(x, y, width, height, L("papacy_actions_title"), "edict", $"{deeds.Count(deed => deed.blocked == null)} / {deeds.Count}", true);
        float wide = (card.W - 6f) / 2f, tall = (card.H - 18f) / 4f;
        for (int i = 0; i < deeds.Count; i++)
        {
            (string key, string icon, string blocked, Func<string> act) = deeds[i];
            bool last = i == deeds.Count - 1 && i % 2 == 0;
            card.Tile(i % 2 * (wide + 6f), i / 2 * (tall + 6f), last ? card.W : wide, tall, icon, L(key), null, null, false, blocked == null, () =>
            {
                string said = act();
                if (!string.IsNullOrEmpty(said)) WorldTip.showNow(said, false, "top", 3f);
                _redraw();
            }, blocked ?? (key == "papacy_act_crown" ? WesternTitles.CrownShortfall(_empire) : null));
        }
    }

    // ───────── 本国与教廷 ─────────
    private void DrawRealm(Pane page, float top, Religion religion, Religion own)
    {
        float half = (page.W - Gap) / 2f, height = page.H - top, x = half + Gap;
        PapalRelationState state = PapacySystem.State(_empire);
        PapalSchismData schism = PapacySystem.ActiveSchism(religion);
        bool antipope = schism != null && PapacySystem.FollowsAntipope(_empire);
        Kingdom papacy = PapacySystem.Papacy(religion);

        // 教廷：两位教宗(大分裂时)、圣地、国库、教宗本人的正统
        Pane see = page.Card(0f, top, half, height, L("papacy_see_title"), "temple", Status(religion));
        float y = 0f;
        void Pope(PersonView who, string name, Kingdom seat, string post, string place, bool ours)
        {
            see.Person(0f, y, see.W, 78f, who, name, post, (seat != null ? seat.GetKingdomName() : L("papacy_see_lost")) + (string.IsNullOrEmpty(place) ? "" : " · " + place), ours, null, seat);
            if (seat != null) see.Flag(seat, see.W - 70f, y + 22f, 56f, () => KingdomOverviewWindow.Open(seat));
            y += 84f;
        }
        PersonView pope = PapacySystem.PopePerson(religion);
        string holy = PapacySystem.SeeCity(religion)?.GetCityName() ?? "";
        Pope(pope, pope.Exists ? pope.Name : L("label_none"), papacy, L("papacy_pope"), holy, !antipope);
        if (schism != null)
        {
            PersonView other = PapacySystem.AntipopePerson(religion);
            Pope(other, PapacySystem.AntipopeName(religion), PapacySystem.AntipopeSee(religion), L("papacy_antipope"), schism.see_city_name, antipope);
        }
        y += 6f;
        void Line(string icon, string label, string value, Color32 color, string tip = null)
        {
            see.Line(0f, y, see.W, icon, label, value, color, tip);
            y += 33f;
        }
        Line("sun", L("papacy_holy_city"), holy, ShellColors.Text);
        if (papacy != null) Line("ingots", L("papacy_see_treasury"), MoneyDisplay.Format(papacy.GetMoney()), ShellColors.Gold);
        if (PopeLegitimacy.Applies(religion))
        {
            int legitimacy = PopeLegitimacy.Get(religion);
            see.Meter(0f, y, see.W, "seal", L("religion_pope_legitimacy"), legitimacy / 100f, ShellColors.Gold, legitimacy.ToString(), 80f);
            y += 33f;
        }
        if (schism != null)
            Line("broken_chain", L("papacy_obedience"), F(antipope ? "papacy_obedience_2" : "papacy_obedience_1", antipope ? schism.see_city_name : holy), ShellColors.Orange);
        float mapTop = y + 4f;
        if (papacy != null && see.H - mapTop >= 120f)
            ShellMap.Realms(see, 0f, mapTop, see.W, see.H - mapTop, "papacy:see:" + religion.id, new HashSet<Kingdom> { papacy, _core }, L("mini_map_zoom_hint"), kingdom => kingdom.GetKingdomFullName(),
                kingdom => KingdomOverviewWindow.Open(kingdom));

        // 本国：叙任权之争、绝罚、两党、国教会、普世之名、宗教改革(本国奉新教会的城占比与最大一支)
        Pane realm = page.Card(x, top, half, height, L("papacy_realm_title"), "crown", own.name);
        (string ban, Color32 banned) = Ban();
        (string crowned, Color32 tone) = Coronation();
        (Religion reformed, float share) = PapacySystem.ReformedShare(_empire, religion);
        var rows = new List<(string icon, string label, string value, Color32 color, string tip)>
        {
            ("crown", L("papacy_coronation"), crowned, tone, null),
            ("edict", L("papacy_investiture"), L("papacy_investiture_" + PapacySystem.Investiture(_empire)), ShellColors.Text, null),
            ("sentencing", L("papacy_contest"), PapacySystem.InContest(_empire) ? F("papacy_contest_years", Date.getYearsSince(state.investiture_contest_at)) : L("label_none"),
                PapacySystem.InContest(_empire) ? ShellColors.Red : ShellColors.Muted, null),
            ("furnace", L("papacy_ban"), ban, banned, null), ("ingots", L("papacy_tithe"), MoneyDisplay.Format(state.tithe_paid), ShellColors.Gold, null),
            ("title", L("papacy_universal_name"), RealmNamingSystem.UniversalStatus(_empire), ShellColors.Text, RealmNamingSystem.UniversalStatus(_empire))
        };
        // 异端：境内占几成、本国怎么对待(见 HeresySystem)
        float heresy = HeresySystem.Share(_core);
        int stance = HeresySystem.Stance(_core);
        if (heresy > 0f || stance != HeresyRealm.None)
            rows.Add(("furnace", L("heresy_tip"), $"{heresy:P0} · {L("heresy_stance_" + stance)}", stance == HeresyRealm.Trial ? ShellColors.Red : ShellColors.Orange, L("heresy_stance_hint_" + stance)));
        if (state.national_church_id >= 0 || own != religion) rows.Add(("temple", L("papacy_national_church"), own.name, ShellColors.Cyan, null));
        for (int i = 0; i < rows.Count; i++) realm.Line(0f, i * 33f, realm.W, rows[i].icon, rows[i].label, rows[i].value, rows[i].color, rows[i].tip);
        float at = rows.Count * 33f;
        realm.Meter(0f, at, realm.W, "open_book", L("papacy_reformation"), share, ShellColors.Cyan, reformed == null ? "—" : $"{share:P0}", 80f, 44f,
            reformed == null ? null : F("papacy_reformation_value", $"{share:P0}", reformed.name));
        at += 42f;
        realm.Fill(0f, at - 5f, realm.W, 2f, ShellColors.Rule);
        // 两党：左教皇党右皇帝党，一国一面旗
        float side = (realm.W - 12f) / 2f;
        for (int party = 0; party < 2; party++)
        {
            List<Kingdom> members = PapacySystem.PartyMembers(_empire, party == 0 ? PapacySystem.PartyPope : PapacySystem.PartyEmperor);
            float from = party * (side + 12f);
            realm.Text($"{L(party == 0 ? "papacy_party_pope" : "papacy_party_emperor")} {members.Count}", from, at, side, 24f, party == 0 ? ShellColors.Gold : ShellColors.Cyan);
            Pane list = realm.Scroll(from, at + 28f, side, realm.H - at - 28f, members.Count * 40f, "papacy_party_" + party);
            for (int i = 0; i < members.Count; i++)
            {
                Kingdom member = members[i];
                Pane row = list.Cell(0f, i * 40f, list.W, 36f);
                row.Flag(member, 6f, 5f, 38f);
                row.Text(member.GetKingdomName(), 52f, 0f, row.W - 56f, 36f, ShellColors.Text, 15f);
                row.Hit(0f, 0f, row.W, 36f, () => KingdomOverviewWindow.Open(member), null);
            }
        }
    }

    // ───────── 圣战与骑士团 ─────────
    private void DrawCrusade(Pane page, float top, Religion religion)
    {
        const float left = 470f;
        float height = page.H - top, x = left + Gap;
        var data = religion.GetOrCreate();
        War war = PapacySystem.ActiveCrusade(religion);
        Pane card = page.Card(0f, top, left, height, L("papacy_crusade_title"), "swords", F("papacy_crusade_record", data.CrusadeCount, data.CrusadeLosses), war != null);
        if (war == null)
        {
            double wait = PapacySystem.CrusadeReadyAt(religion) - World.world.getCurWorldTime();
            card.Empty("swords", wait > 0d ? F("papacy_crusade_cooldown", Mathf.CeilToInt((float)(wait / 60d))) : L("papacy_crusade_idle"));
        }
        else
        {
            card.Text(war.data.name, 0f, 0f, card.W, 26f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
            float half = (card.W - 12f) / 2f;
            for (int side = 0; side < 2; side++)
            {
                bool attacking = side == 0;
                Kingdom main = attacking ? war.main_attacker : war.main_defender;
                List<Kingdom> allies = (attacking ? war.getAttackers() : war.getDefenders()).Where(PageBits.Alive).OrderByDescending(kingdom => kingdom == main).ToList();
                float from = side * (half + 12f);
                if (PageBits.Alive(main)) card.Flag(main, from + (half - 96f) / 2f, 34f, 96f, () => KingdomOverviewWindow.Open(main));
                card.Text(main?.GetKingdomName() ?? "—", from, 102f, half, 24f, ShellColors.Text, 17f, TextAnchor.MiddleCenter);
                card.Text(UIHelper.ShortCount(allies.Sum(kingdom => kingdom.countTotalWarriors())), from, 126f, half, 22f, attacking ? ShellColors.Gold : ShellColors.Red, 15f, TextAnchor.MiddleCenter);
                Pane list = card.Scroll(from, 156f, half, card.H - 156f, allies.Count * 42f, "papacy_war_" + side);
                for (int i = 0; i < allies.Count; i++)
                {
                    Kingdom ally = allies[i];
                    Pane row = list.Cell(0f, i * 42f, list.W, 38f);
                    row.Flag(ally, 6f, 6f, 38f);
                    row.Text(ally.GetKingdomName(), 52f, 0f, row.W - 112f, 38f, ShellColors.Text, 15f);
                    row.Text(UIHelper.ShortCount(ally.countTotalWarriors()), row.W - 62f, 0f, 54f, 38f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
                    row.Hit(0f, 0f, row.W, 38f, () => KingdomOverviewWindow.Open(ally), null);
                }
            }
            card.Icon("swords", (card.W - 42f) / 2f, 46f, 42f);
        }

        List<KnightOrderData> orders = PapacySystem.Orders(religion).ToList();
        Pane board = page.Card(x, top, page.W - x, height, L("papacy_orders_title"), "helmet", orders.Count.ToString());
        if (orders.Count == 0) board.Empty("helmet", L("papacy_orders_hint"));
        Pane rows = board.Scroll(0f, 0f, board.W, board.H, orders.Count * 98f, "papacy_orders");
        for (int i = 0; i < orders.Count; i++)
        {
            KnightOrderData order = orders[i];
            List<CorpsData> corps = PapacySystem.OrderCorps(order);
            Kingdom host = PapacySystem.Host(order), state = order.state_kingdom_id >= 0 ? World.world.kingdoms.get(order.state_kingdom_id) : null;
            Pane row = rows.Cell(0f, i * 98f, rows.W, 92f, PageBits.Alive(state));
            row.Icon("helmet", 10f, 25f, 42f);
            row.Text(order.name, 64f, 8f, row.W - 150f, 24f, ShellColors.Gold, 16f);
            row.Text($"{PapacySystem.GrandMasterName(order)} · {(host == null ? L("label_none") : host.GetKingdomName())}", 64f, 32f, row.W - 150f, 22f, ShellColors.Muted, 14f);
            row.IconText("flag", corps.Count.ToString(), 62f, 58f, ShellColors.Text, 15f, 34f);
            row.IconText("people", UIHelper.ShortCount(corps.Sum(item => item.strength)), 146f, 58f, ShellColors.Text, 15f, 60f);
            row.IconText("ingots", MoneyDisplay.Format(order.treasury), 256f, 58f, ShellColors.Text, 15f, 90f);
            if (PageBits.Alive(host)) row.Flag(host, row.W - 70f, 24f, 58f);
            row.Hit(0f, 0f, row.W, 92f, PageBits.Alive(host) ? () => KingdomOverviewWindow.Open(host) : null, order.name,
                F("papacy_order_detail", PapacySystem.GrandMasterName(order), host?.GetKingdomName() ?? L("label_none"), corps.Count, UIHelper.ShortCount(corps.Sum(item => item.strength)), MoneyDisplay.Format(order.treasury)));
        }
    }

    // ───────── 哈里发座 ─────────
    private void DrawCaliphate(Pane page, Religion religion)
    {
        PapalRelationState state = PapacySystem.State(_empire);
        Kingdom seat = IslamicSchismSystem.SeatFor(_empire, religion);
        List<RivalCaliphateData> rivals = IslamicSchismSystem.ActiveRivals(religion);
        string obedience = IslamicSchismSystem.ObedienceLabel(_empire), branch = IslamicSchismSystem.BranchLabel(religion);
        if (obedience.Length == 0) obedience = L("caliph_obedience_orthodox");
        float authority = PapacySystem.Authority(religion);
        bool invested = PapacySystem.IsCrowned(_empire);
        float top = RealmShell.Head(page, null, ("book", religion.name, ShellColors.Text, branch.Length > 0 ? branch : null), ("temple", $"{authority:0}", ShellColors.Gold, L("papacy_authority")));
        const float left = 470f;
        float x = left + Gap, height = page.H - top;
        // 哈里发按人认(君主改纯数据后多半没有实体，见 KingdomRulers)
        PersonView caliph = seat == null ? default : seat.RulerPerson();
        Pane see = page.Card(0f, top, left, height, L("religion_hierarchy_caliphate"), "temple", null, true);
        see.Person(0f, 0f, see.W, 90f, caliph, caliph.Alive ? caliph.Name : L("label_none"), L("religion_head_caliph"), seat != null ? seat.GetKingdomName() : L("papacy_see_lost"), false, null, seat);
        if (seat != null) see.Flag(seat, see.W - 84f, 24f, 70f, () => KingdomOverviewWindow.Open(seat));
        see.Meter(0f, 102f, see.W, "temple", L("papacy_authority"), authority / 100f, ShellColors.Gold, $"{authority:0}", 80f);
        see.Line(0f, 135f, see.W, "crown", L("papacy_caliph_investiture"), L(invested ? "mandate_caliphal_investiture" : "mandate_uncrowned_caliphal"), invested ? ShellColors.Green : ShellColors.Orange);
        see.Line(0f, 168f, see.W, "chain", L("religion_row_obedience"), obedience);
        see.Line(0f, 201f, see.W, "sun", L("papacy_holy_city"), PapacySystem.HolyCity(religion)?.GetCityName() ?? L("papacy_see_lost"));
        see.Line(0f, 234f, see.W, "ingots", L("papacy_zakat"), MoneyDisplay.Format(state.tithe_paid), ShellColors.Gold);
        if (branch.Length > 0) see.Line(0f, 267f, see.W, "book", L("religion_row_branch"), branch);
        var focus = new HashSet<Kingdom> { _core };
        if (seat != null) focus.Add(seat);
        ShellMap.Realms(see, 0f, 306f, see.W, see.H - 306f, "papacy:caliph:" + religion.id, focus, L("mini_map_zoom_hint"), kingdom => kingdom.GetKingdomFullName(), kingdom => KingdomOverviewWindow.Open(kingdom));

        Pane card = page.Card(x, top, page.W - x, height, L("religion_card_rival_caliphs"), "broken_chain", rivals.Count.ToString());
        if (rivals.Count == 0) card.Empty("shield", L("religion_rival_caliphs_none"));
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rivals.Count * 78f, "papacy_rivals");
        for (int i = 0; i < rivals.Count; i++)
        {
            Kingdom rival = IslamicSchismSystem.Seat(rivals[i]);
            Pane row = list.Cell(0f, i * 78f, list.W, 72f);
            if (rival != null) row.Flag(rival, 10f, 16f, 60f);
            else row.Icon("flag", 26f, 22f, 28f, true);
            row.Text(IslamicSchismSystem.RivalSummary(rivals[i]), 82f, 0f, row.W - 90f, 72f, ShellColors.Text, 15f, TextAnchor.MiddleLeft, true);
            row.Hit(0f, 0f, row.W, 72f, rival == null ? null : () => KingdomOverviewWindow.Open(rival), rivals[i].realm_name, IslamicSchismSystem.RivalSummary(rivals[i]));
        }
    }
}
