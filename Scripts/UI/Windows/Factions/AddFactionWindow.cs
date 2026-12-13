using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 新立派系：理念(各一格，能立的亮着)、本政体的默认派系、派系库(存过的)、在朝(点开详情)。左边挑、右边看清楚再立。
// 立派、入朝的规则见 FactionEditor
public class AddFactionWindow : ShellWindow<AddFactionWindow>, IShellRealm
{
    private const string Ideas = "ideas", Defaults = "defaults", Library = "library", Seated = "seated";

    private Kingdom _kingdom;
    private string _page = Ideas;
    private PartyIdeology? _idea;
    private int _pick;

    public Kingdom ShellRealm => _kingdom;

    private Regime Regime => _kingdom?.data != null && !_kingdom.isRekt() ? _kingdom.GetRegime() : null;
    // 本朝堂的文化：古代学说的叫法与有无按它(见 CultureDoctrines)
    private string Culture => FactionEditor.CultureOf(_kingdom);

    protected override void OnOpen()
    {
        _kingdom = SelectedMetas.selected_kingdom;
        _page = Ideas;
        _idea = null;
        _pick = 0;
    }

    public override void OnNormalDisable()
    {
        base.OnNormalDisable();
        FactionManager.Save();
    }

    private static List<FixedFaction> Stored() => FactionManager.Config?.PlayerFactions?.Where(faction => faction != null).ToList() ?? new List<FixedFaction>();

    protected override void DrawRail()
    {
        if (Regime == null)
        {
            Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("party_affairs"), Nation = ShellArt.DefaultNation, Name = LM.Get("label_none") },
                "", Array.Empty<RailNavItem>());
            return;
        }
        RailNavItem Nav(string id, string key, string icon, int count, bool visible = true) => new()
        {
            Id = id, Label = LM.Get(key), Icon = ShellArt.Icon(icon), Count = count.ToString(), Visible = visible, Open = () =>
            {
                _page = id;
                _pick = 0;
                Refresh();
            }
        };
        int defaults = FactionEditor.Defaults(_kingdom).Count;
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Flag = KingdomFlagSystem.FlagPicture(_kingdom) ?? KingdomFlagSystem.BadgePicture(_kingdom), Nation = ShellArt.Nation(_kingdom), Name = _kingdom.GetKingdomName(),
            Line = LM.Get("faction_court_" + FactionEditor.CourtOf(_kingdom)), Facts = CompositeEmpireService.GetRegimeName(Regime.type) + "\n" + LM.Get("faction_add_hint_" + FactionEditor.CourtOf(_kingdom)),
            Foot = new List<(Sprite, string, UnityAction, string)> { (ShellArt.Icon("calendar"), LM.Get("faction_recover_short"), RecoverDefaults, LM.Get("faction_recover_defaults")) }
        }, _page, new[]
        {
            Nav(Ideas, "faction_ideology_label", "open_book", FactionEditor.Options(_kingdom).Count), Nav(Defaults, "faction_add_nav_default", "seal", defaults, defaults > 0),
            Nav(Library, "faction_add_nav_library", "list", Stored().Count), Nav(Seated, "faction_add_in_court", "party_affairs", FactionEditor.Current(_kingdom).Count)
        });
    }

    protected override void DrawPage(Pane page)
    {
        if (Regime == null)
        {
            page.Empty("party_affairs", LM.Get("faction_add_none"));
            return;
        }
        int seated = FactionEditor.Current(_kingdom).Count, seats = FactionEditor.Seats(_kingdom);
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("party_affairs", string.Format(LM.Get("faction_add_seats"), seated, seats), seated < seats ? ShellColors.Gold : ShellColors.Muted, LM.Get("faction_add_hint_" + FactionEditor.CourtOf(_kingdom))));
        switch (_page)
        {
            case Defaults: DrawFactions(page, top, FactionEditor.Defaults(_kingdom), LM.Get("faction_add_defaults"), "seal"); break;
            case Library: DrawFactions(page, top, Stored(), LM.Get("faction_add_nav_library"), "list"); break;
            case Seated: DrawFactions(page, top, FactionEditor.Current(_kingdom), LM.Get("faction_add_in_court"), "party_affairs"); break;
            default: DrawIdeas(page, top); break;
        }
    }

    // ───────── 按理念新立 ─────────
    private void DrawIdeas(Pane page, float top)
    {
        bool party = FactionEditor.CourtOf(_kingdom) == FactionEditor.Court.Party;
        string culture = Culture;
        var options = FactionEditor.Options(_kingdom).Select(item => (item.ideology, why: FactionEditor.Seated(_kingdom, item.ideology) ? "faction_add_seated" : item.reason)).ToList();
        // 名字照本文化线的叫法(华夏的清流、变法派，西方的王党、骑士派……)
        string Named(PartyIdeology ideology) => party ? PartySystem.GetIdeologyName(ideology, culture)
            : ideology == PartyIdeology.Centrism ? LM.Get("faction_blank_name") : CultureDoctrines.Label(ideology, culture);
        Pane card = page.Card(0f, top, 650f, page.H - top, LM.Get(party ? "faction_add_by_party" : "faction_pick_idea"), "open_book", $"{options.Count(item => item.why == null)} / {options.Count}");
        if (options.Count == 0)
        {
            card.Empty("open_book", LM.Get("label_none"));
            return;
        }
        if (_idea == null || options.All(item => item.ideology != _idea)) _idea = options.OrderByDescending(item => item.why == null).First().ideology;
        const int columns = 4;
        float tall = (card.H + 6f) / 4f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (options.Count + columns - 1) / columns * tall - 6f, "faction_ideas");
        float width = (list.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < options.Count; i++)
        {
            (PartyIdeology ideology, string why) = options[i];
            Pane cell = list.Sub(i % columns * (width + 6f), i / columns * tall, width, tall - 6f);
            cell.Tile(0f, 0f, width, tall - 6f, ShellArt.Emblem(ideology, culture), Named(ideology), why == "faction_add_seated" ? LM.Get(why) : PartySystem.GetIdeologyName(ideology, culture),
                ShellColors.Muted, ideology == _idea, why == null, null, null, 64f);
            // 立不了的也能点开看缘由
            cell.Hit(0f, 0f, width, tall - 6f, () =>
            {
                _idea = ideology;
                Refresh();
            }, Named(ideology), why == null ? FactionDetailWindow.DoctrineTip(ideology, culture) : LM.Get(why));
        }

        PartyIdeology picked = _idea.Value;
        string blocked = options.First(item => item.ideology == picked).why;
        if (blocked == null && !FactionEditor.HasRoom(_kingdom)) blocked = "faction_add_full";
        Pane side = page.Card(658f, top, page.W - 658f, page.H - top, Named(picked), "brush", null, true);
        side.Picture(ShellArt.Emblem(picked, culture), (side.W - 128f) / 2f, 8f, 128f, 128f);
        side.Text(PartySystem.GetIdeologyName(picked, culture), 0f, 146f, side.W, 26f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
        side.Fill(0f, 182f, side.W, 2f, ShellColors.Rule);
        side.Paragraph(0f, 194f, side.W, FactionDetailWindow.DoctrineTip(picked, culture), ShellColors.Text, 15f);
        if (blocked != null) side.Text(LM.Get(blocked), 0f, side.H - 100f, side.W, 52f, ShellColors.Orange, 15f, TextAnchor.MiddleCenter, true);
        side.Button(LM.Get(party ? "faction_add_found" : "faction_found"), 0f, side.H - 38f, side.W, 38f, () =>
        {
            FixedFaction added = FactionEditor.CreateByIdeology(_kingdom, picked, out string reason);
            AfterChange(added != null ? "faction_added" : reason);
        }, false, blocked == null);
    }

    // ───────── 默认派系、派系库、在朝：左边各派，右边看一派的主张与信从 ─────────
    private void DrawFactions(Pane page, float top, List<FixedFaction> factions, string title, string icon)
    {
        Pane card = page.Card(0f, top, 650f, page.H - top, title, icon, factions.Count.ToString());
        Pane side = page.Sub(658f, top, page.W - 658f, page.H - top);
        if (factions.Count == 0)
        {
            card.Empty(icon, LM.Get(_page == Library ? "faction_add_library_empty" : "label_none"));
            side.Card(0f, 0f, side.W, side.H).Text(_page == Library ? LM.Get("faction_add_library_hint") : "", 10f, 0f, side.W - 42f, side.H - 30f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter, true);
            return;
        }
        _pick = Mathf.Clamp(_pick, 0, factions.Count - 1);
        const int columns = 2;
        const float tall = 88f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (factions.Count + columns - 1) / columns * tall, "faction_add:" + _page);
        float width = (list.W - 6f) / columns;
        for (int i = 0; i < factions.Count; i++)
        {
            FixedFaction faction = factions[i];
            int index = i;
            bool taken = _page == Defaults && FactionEditor.DefaultSeated(_kingdom, faction);
            Pane cell = list.Cell(i % columns * (width + 6f), i / columns * tall, width, tall - 6f, i == _pick);
            cell.Picture(ShellArt.Emblem(faction, _kingdom), 10f, 15f, 52f, 52f, taken);
            cell.Text(faction.Name ?? "", 74f, 16f, width - 130f, 24f, taken ? ShellColors.Locked : ShellColors.Text, 17f);
            cell.Text(IdeologyFamilies.FactionLeaning(faction, Culture), 74f, 42f, width - 84f, 20f, ShellColors.Muted, 14f);
            string note = taken ? LM.Get("faction_add_seated") : _page == Seated ? faction.CentralRatio + "%" : "";
            cell.Text(note, width - 70f, 16f, 62f, 24f, ShellColors.Gold, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, width, tall - 6f, () =>
            {
                _pick = index;
                Refresh();
            });
        }

        FixedFaction picked = factions[_pick];
        Empire empire = FactionEditor.EmpireOf(_kingdom);
        Pane hero = side.Card(0f, 0f, side.W, side.H, picked.Name, "brush", _page == Seated ? picked.CentralRatio + "%" : null, true);
        hero.Picture(ShellArt.Emblem(picked, _kingdom), (hero.W - 96f) / 2f, 2f, 96f, 96f);
        hero.Fill(0f, 108f, hero.W, 2f, ShellColors.Rule);
        hero.Text(LM.Get("faction_add_claims"), 0f, 116f, hero.W, 22f, ShellColors.Muted, 14f);
        List<TemporaryFactionType> claims = (picked.TemporaryFactionTypesRecord is { Count: > 0 } own ? own : picked.TemporaryFactionTypes ?? new List<TemporaryFactionType>()).Take(6).ToList();
        float box = (hero.W - 12f) / 3f;
        for (int i = 0; i < claims.Count; i++)
            hero.Tile(i % 3 * (box + 6f), 140f + i / 3 * 68f, box, 62f, IssueArt.Icon(claims[i]), TranslateHelper.GetTemporaryFactionClaimText(claims[i], empire));
        float y = 140f + (claims.Count + 2) / 3 * 68f + 2f;
        hero.Text(LM.Get("faction_add_classes"), 0f, y, hero.W, 22f, ShellColors.Muted, 14f);
        y += 24f;
        foreach (KeyValuePair<SocialClass, float> pair in (picked.ClassAffinities ?? new Dictionary<SocialClass, float>()).Where(pair => Mathf.Abs(pair.Value) >= 1f)
                     .OrderByDescending(pair => pair.Value).Take(4))
        {
            hero.Line(0f, y, hero.W, IssueArt.Icon(pair.Key), pair.Key.ToTranslate(), pair.Value.ToString("+0;-0"), pair.Value > 0f ? ShellColors.Green : ShellColors.Red);
            y += 30f;
        }
        List<string> traits = picked.RequiredTraits ?? new List<string>();
        y += 4f;
        for (int i = 0; i < Mathf.Min(8, traits.Count); i++)
        {
            ActorTrait trait = AssetManager.traits.get(traits[i]);
            if (trait == null) continue;
            hero.Picture(SpriteTextureLoader.getSprite(trait.path_icon), i * 37f, y, 32f, 32f);
            hero.Hit(i * 37f, y, 34f, 32f, null, trait.getTranslatedName(), LM.Get("faction_required_traits"));
        }

        float half = (hero.W - 6f) / 2f, foot = hero.H - 38f;
        void Add(Func<(FixedFaction added, string reason)> act)
        {
            (FixedFaction added, string reason) = act();
            AfterChange(added != null ? "faction_added" : reason);
        }
        switch (_page)
        {
            case Seated:
                hero.Button(LM.Get("faction_open_detail"), 0f, foot, hero.W, 38f, () => UIHelper.OpenFactionDetail(picked, _kingdom));
                break;
            case Library:
                hero.Button(LM.Get("faction_library_drop"), 0f, foot, half, 38f, () =>
                {
                    FactionManager.Config.PlayerFactions.Remove(picked);
                    FactionManager.Save();
                    Refresh();
                }, true);
                hero.Button(LM.Get("faction_add_button"), half + 6f, foot, half, 38f, () => Add(() => (FactionEditor.AddFromLibrary(_kingdom, picked, out string reason), reason)));
                break;
            default:
                bool seated = FactionEditor.DefaultSeated(_kingdom, picked);
                hero.Button(LM.Get(seated ? "faction_add_seated" : "faction_add_button"), 0f, foot, hero.W, 38f,
                    () => Add(() => (FactionEditor.AddDefault(_kingdom, picked, out string reason), reason)), false, !seated, LM.Get("faction_add_button"), LM.Get("faction_add_default_description"));
                break;
        }
    }

    // 恢复默认派系：整套换回本政体的默认派系(在朝的撤下)
    private void RecoverDefaults()
    {
        Regime?.RecoverFactions();
        FactionManager.Save();
        AfterChange("faction_recovered");
    }

    // 添加、恢复之后：提示一句，重画本窗口与帝国主页的派系格局
    private void AfterChange(string tipKey)
    {
        if (!string.IsNullOrEmpty(tipKey)) WorldTip.showNow(LM.Get(tipKey), false, "top", 2.5f);
        UIHelper.RefreshFactionSpace(_kingdom);
        Refresh();
    }
}
