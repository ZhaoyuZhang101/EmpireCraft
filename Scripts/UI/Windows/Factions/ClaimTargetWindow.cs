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
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 发起诉求时选目标(用户 2026-11-11 "这里在发起诉求时应该给个目标")。从派系窗口诉求页的「发起」打开；
// 谁能当目标、不可选的原因、朝廷自己会挑谁都来自 ClaimRules.json 的 target(见 ClaimTargetRules，政体编辑器可改)。
//   · 左栏：诉求 → 目标层级(帝国、国家、城、人物、法理、宗教，只列有候选的)；
//   · 帝国、国家、城、法理：点图选，右边名单；宗教只有名单；人物：按身份/官职/氏族/派系分组的人物卡，右边看这一位；
//   · 底下：所选、准奏率、所费、各派赞反 → 上奏，或让朝廷自己挑。
// 选帝国 = 以它的朝廷(核心国)为目标
public class ClaimTargetWindow : ShellWindow<ClaimTargetWindow>, IShellRealm
{
    private enum Level
    {
        Empire,
        Kingdom,
        City,
        Actor,
        Title,
        Religion
    }

    private const int PerPage = 8;
    private const float FootHeight = 124f;
    private static long _pendingEmpire = -1L;
    private static string _pendingFaction = "";
    private static TemporaryFactionType _pendingClaim;

    // 状态(返回时还原)
    private long _empireId = -1L;
    private string _factionId = "";
    private TemporaryFactionType _claimType;
    private Level _level = Level.Kingdom;
    private long _selected = -1L;
    private int _grouping, _turn, _filter;
    private string _search = "";
    private List<ClaimTargetOption> _options;
    private long _autoId = -1L;
    private MetaType _autoType = MetaType.None;

    // 每次重画前(Prepare)
    private Empire _empire;
    private FixedFaction _faction;
    private TemporaryFaction _claim;
    private string _blocked;

    public Kingdom ShellRealm => _empire?.CoreKingdom;

    public static void Open(Empire empire, FixedFaction faction, TemporaryFaction claim)
    {
        if (empire == null || faction == null || claim == null) return;
        _pendingEmpire = empire.getID();
        _pendingFaction = faction.GetID();
        _pendingClaim = claim.type;
        ScrollWindow.showWindow(nameof(ClaimTargetWindow));
    }

    protected override void OnOpen()
    {
        _empireId = _pendingEmpire;
        _factionId = _pendingFaction;
        _claimType = _pendingClaim;
        _options = null;
        _selected = -1L;
        _grouping = _turn = _filter = 0;
        _search = "";
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
        Resolve();
        if (_claim == null) return;
        _options = _claim.TargetOptions() ?? new List<ClaimTargetOption>();
        // 只是标出朝廷会挑谁：挑中的是还没落成的族谱人也不落成(见 ClaimTargetRules.Preview)
        ClaimTargetOption auto = ClaimTargetRules.Preview(() => _claim.AutoTarget());
        _autoId = auto?.Id ?? -1L;
        _autoType = auto?.Type ?? MetaType.None;
        MetaType type = auto?.Type ?? _options.FirstOrDefault(option => option.Selectable)?.Type ?? _options.FirstOrDefault()?.Type ?? MetaType.Kingdom;
        _level = type == MetaType.City ? Level.City : type == MetaType.Unit ? Level.Actor : type == MetaType.Religion ? Level.Religion
            : type == MetaTypeExtension.KingdomTitle ? Level.Title : Level.Kingdom;
        ClaimTargetOption first = auto != null ? Find(auto.Type, auto.Id) : null;
        first ??= Listed(_level).FirstOrDefault(option => option.Selectable);
        _selected = first?.Id ?? -1L;
    }

    private void Resolve()
    {
        _empire = ModClass.EMPIRE_MANAGER?.get(_empireId);
        if (_empire != null && (_empire.isRekt() || _empire.CoreKingdom == null)) _empire = null;
        _faction = _empire == null ? null : CourtSystem.FindFaction(_empire, _factionId)
                                             ?? _empire.CoreKingdom.GetRegime()?.GetPlayerFactions()?.Find(faction => faction.GetID() == _factionId);
        _claim = _faction?.TemporaryFactions?.FirstOrDefault(claim => claim != null && claim.type == _claimType);
    }

    private void Prepare()
    {
        Resolve();
        _options ??= _claim?.TargetOptions() ?? new List<ClaimTargetOption>();
        // 判能不能递上去会让朝廷自己挑一遍目标：只是看看，挑中还没落成的族谱人也不落成(见 ClaimTargetRules.Preview)
        _blocked = _claim == null ? "court_god_propose_invalid" : ClaimTargetRules.Preview(() => CourtSystem.CannotGodPropose(_empire, _faction, _claim));
        // 朝廷自己挑不出、而神力能指定的不算拦着
        if (_blocked == "court_god_propose_condition" && _options.Any(option => option.Selectable)) _blocked = null;
    }

    #region 候选

    private static MetaType TypeOf(Level level) => level == Level.City ? MetaType.City : level == Level.Actor ? MetaType.Unit
        : level == Level.Religion ? MetaType.Religion : level == Level.Title ? MetaTypeExtension.KingdomTitle : MetaType.Kingdom;

    private ClaimTargetOption Find(MetaType type, long id) => id < 0 ? null : _options?.FirstOrDefault(option => option.Type == type && option.Id == id);

    // 别的帝国的朝廷(核心国)
    private bool IsForeignCourt(Kingdom kingdom)
    {
        Empire empire = kingdom?.GetEmpire();
        return empire != null && !empire.isRekt() && empire != _empire && empire.CoreKingdom == kingdom;
    }

    // 这一层级的候选：帝国层级只列别的帝国的朝廷
    private List<ClaimTargetOption> Listed(Level level)
    {
        MetaType type = TypeOf(level);
        IEnumerable<ClaimTargetOption> list = (_options ?? new List<ClaimTargetOption>()).Where(option => option.Type == type);
        if (level == Level.Empire) list = list.Where(option => IsForeignCourt(option.Kingdom));
        return list.OrderByDescending(option => option.Selectable).ThenByDescending(IsAuto).ThenByDescending(option => option.Score).ToList();
    }

    private bool IsAuto(ClaimTargetOption option) => option != null && option.Type == _autoType && option.Id == _autoId;

    private ClaimTargetOption Selected => Find(TypeOf(_level), _selected);

    private string NameAt(Level level, ClaimTargetOption option) => level == Level.Empire ? option.Kingdom?.GetEmpire()?.GetEmpireName() ?? option.Name : option.Name;

    // 候选的国家都在本朝之内(文化同化的行政区)：层级叫"成员国"
    private bool KingdomsAreMembers() => _options != null && _options.Any(option => option.Type == MetaType.Kingdom) &&
        _options.Where(option => option.Type == MetaType.Kingdom).All(option => option.Kingdom?.GetEmpire() == _empire);

    private string LevelName(Level level) => LM.Get(level switch
    {
        Level.Empire => "claim_target_level_empire",
        Level.Kingdom => KingdomsAreMembers() ? "claim_target_level_member" : "claim_target_level_kingdom",
        Level.City => "claim_target_level_city",
        Level.Title => "claim_target_level_title",
        Level.Religion => "claim_target_level_religion",
        _ => "claim_target_level_actor"
    });

    private static string LevelIcon(Level level) => level switch
    {
        Level.Empire => "crown", Level.Kingdom => "banners", Level.City => "city", Level.Title => "title", Level.Religion => "temple", _ => "people"
    };

    private string FigureKey(Level level) => level switch
    {
        Level.City => "claim_target_col_population",
        Level.Actor => "claim_target_col_age",
        Level.Title => "claim_target_col_cities",
        Level.Religion => "claim_target_col_share",
        _ => KingdomsAreMembers() ? "claim_target_col_cities" : "claim_target_col_power"
    };

    private void Select(long id)
    {
        _selected = id;
        Refresh();
    }

    // 把目标临时换成这个候选，估各派表态与准奏率(册立储君这类各派因人而异，见 TemporaryFaction.TargetStance)
    private (float chance, int pro, int con) Outlook(ClaimTargetOption option)
    {
        if (option == null || _claim == null || _empire == null || !CourtSystem.Applies(_empire)) return (-1f, 0, 0);
        (long id, MetaType type) old = _claim.SwapTarget(option);
        try
        {
            List<(FixedFaction faction, int stance, float weight)> stances = CourtSystem.DebateStances(_empire, _claim, _faction);
            var memorial = new CourtMemorial { claim = _claim.type.ToString(), proposer = _faction.GetID(), support = CourtSystem.SupportShare(stances) };
            float chance = CourtSystem.Chance(CourtSystem.ApprovalFactors(_empire, memorial, _claim.type, _faction));
            return (chance, stances.Count(item => item.faction != _faction && item.stance > 0), stances.Count(item => item.stance < 0));
        }
        catch (Exception)
        {
            return (-1f, 0, 0);
        }
        finally
        {
            _claim.RestoreTarget(old);
        }
    }

    private static Color32 ChanceColor(float chance) => chance >= 0.6f ? ShellColors.Green : chance >= 0.3f ? ShellColors.Gold : ShellColors.Red;

    // 悬停一个候选：所属、缘由(或不可选的原因)、是否朝廷会挑
    private string Tell(ClaimTargetOption option)
    {
        var lines = new List<string>();
        Kingdom lord = option.City?.kingdom ?? (option.Title?.title_capital is City seat && !seat.isRekt() ? seat.kingdom : null);
        if (lord != null) lines.Add(LM.Get("claim_target_row_belongs") + " " + lord.GetKingdomName());
        if (option.Title?.title_capital is City capital && !capital.isRekt()) lines.Add(LM.Get("claim_target_row_seat") + " " + capital.GetCityName());
        if (option.Type == MetaType.Kingdom && option.Kingdom != null)
        {
            Empire empire = option.Kingdom.GetEmpire();
            bool member = empire != null && !empire.isRekt();
            if (_level == Level.Empire)
            {
                lines.Add(LM.Get("claim_target_row_court") + " " + option.Name);
                lines.Add(LM.Get("claim_target_row_members") + " " + Math.Max(0, (empire?.kingdoms_list?.Count ?? 1) - 1));
            }
            else lines.Add(LM.Get("claim_target_row_belongs") + " " + (member ? empire.GetEmpireName() : LM.Get("claim_target_independent")));
        }
        if (!string.IsNullOrEmpty(option.Figure)) lines.Add(LM.Get(FigureKey(_level)) + " " + option.Figure);
        if (!option.Selectable) lines.Add(LM.Get("claim_target_hover_closed") + option.Why);
        else if (!string.IsNullOrEmpty(option.Why)) lines.Add(LM.Get("claim_target_row_why") + " " + option.Why);
        if (IsAuto(option)) lines.Add(LM.Get("claim_target_row_auto") + " " + LM.Get("claim_target_auto_pick"));
        return string.Join("\n", lines);
    }

    #endregion

    protected override void DrawRail()
    {
        Prepare();
        if (_claim == null)
        {
            Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("edict"), Nation = ShellArt.DefaultNation, Name = LM.Get("claim_target_title") },
                "", Array.Empty<RailNavItem>());
            return;
        }
        // 只列有候选的层级
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = IssueArtIcon(), Nation = ShellArt.Nation(ShellRealm), Name = TranslateHelper.GetTemporaryFactionClaimText(_claim.type, _empire),
            Line = string.Format(LM.Get("claim_target_rail_sub"), _faction.Name),
            Foot = new List<(Sprite, string, UnityAction, string)> { (ShellArt.Emblem(_faction, ShellRealm), _faction.Name, () => UIHelper.OpenFactionDetail(_faction, ShellRealm), null) }
        }, _level.ToString(), new[] { Level.City, Level.Kingdom, Level.Empire, Level.Actor, Level.Title, Level.Religion }.Select(level =>
        {
            List<ClaimTargetOption> listed = Listed(level);
            return new RailNavItem
            {
                Id = level.ToString(), Label = LevelName(level), Icon = ShellArt.Icon(LevelIcon(level)), Count = listed.Count(option => option.Selectable).ToString(), Visible = listed.Count > 0,
                Open = () =>
                {
                    if (level == _level) return;
                    _level = level;
                    _turn = _filter = 0;
                    _search = "";
                    if (listed.All(option => option.Id != _selected)) _selected = listed.FirstOrDefault(option => option.Selectable)?.Id ?? -1L;
                    Refresh();
                }
            };
        }));
    }

    private Sprite IssueArtIcon() => ShellArt.Icon(IssueArt.Icon(_claim.type));

    protected override void DrawPage(Pane page)
    {
        Prepare();
        if (_claim == null)
        {
            page.Empty("edict", LM.Get("claim_target_gone"));
            return;
        }
        List<ClaimTargetOption> listed = Listed(_level);
        int open = listed.Count(option => option.Selectable);
        (string, bool, UnityAction)[] chips;
        if (_level == Level.Actor)
            chips = new[] { "claim_target_group_identity", "claim_target_group_office", "claim_target_group_clan", "claim_target_group_faction" }.Select((key, index) =>
                (LM.Get(key), index == _grouping, (UnityAction)(() =>
                {
                    _grouping = index;
                    Refresh();
                }))).ToArray();
        else
            chips = new[] { "faction_filter_all", "claim_target_hover_open", "claim_target_row_blocked" }.Select((key, index) => (LM.Get(key), index == _filter, (UnityAction)(() =>
            {
                _filter = index;
                _turn = 0;
                Refresh();
            }))).ToArray();
        float top = RealmShell.Head(page, chips, ("token", $"{open} / {listed.Count}", open > 0 ? ShellColors.Gold : ShellColors.Orange, string.Format(LM.Get("claim_target_counts"), open, listed.Count - open)));
        page.Search(330f, 0f, 190f, _search, LM.Get("claim_target_search"), value =>
        {
            _search = value ?? "";
            _turn = 0;
            Refresh();
        });
        float height = page.H - top - FootHeight - 8f;
        List<ClaimTargetOption> shown = listed.Where(option => string.IsNullOrWhiteSpace(_search) || NameAt(_level, option).IndexOf(_search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        if (_level == Level.Actor) DrawActors(page, top, height, shown);
        else
        {
            shown = shown.Where(option => _filter == 0 || option.Selectable == (_filter == 1)).ToList();
            float left = _level == Level.Religion ? 0f : 630f;
            if (left > 0f) DrawMap(page.Card(0f, top, left - 8f, height, LM.Get("claim_target_map"), "title", LM.Get("claim_target_map_key")), listed);
            DrawList(page.Card(left, top, page.W - left, height, LevelName(_level), LevelIcon(_level)), shown, left > 0f ? 1 : 2);
        }
        DrawFoot(page.Card(0f, page.H - FootHeight, page.W, FootHeight, LM.Get("claim_target_picked"), "token", null, true));
    }

    // ───────── 名单 ─────────
    private void DrawList(Pane card, List<ClaimTargetOption> shown, int columns)
    {
        int per = PerPage * columns, pages = Mathf.Max(1, (shown.Count + per - 1) / per);
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        card.Pager(card.W, -36f, _turn, pages, turn =>
        {
            _turn = turn;
            Refresh();
        });
        if (shown.Count == 0)
        {
            card.Empty(LevelIcon(_level), LM.Get("claim_target_list_none"));
            return;
        }
        float wide = (card.W - 6f * (columns - 1)) / columns, tall = (card.H - 6f * (PerPage - 1)) / PerPage, most = Mathf.Max(0.01f, shown.Max(option => option.Score));
        for (int i = 0; i < per && _turn * per + i < shown.Count; i++)
        {
            ClaimTargetOption option = shown[_turn * per + i];
            bool on = option.Id == _selected;
            Pane row = card.Cell(i / PerPage * (wide + 6f), i % PerPage * (tall + 6f), wide, tall, on);
            Kingdom flag = option.Kingdom ?? option.City?.kingdom ?? (option.Title?.title_capital is City seat && !seat.isRekt() ? seat.kingdom : null);
            if (flag != null && !flag.isRekt()) row.Flag(flag, 8f, (tall - 26f) / 2f, 36f, null);
            else row.Icon(LevelIcon(_level), 10f, (tall - 28f) / 2f);
            float name = wide * 0.36f;
            row.Text(NameAt(_level, option), 52f, 0f, name - 4f, tall, option.Selectable ? ShellColors.Text : ShellColors.Locked);
            float at = 52f + name, figure = Mathf.Min(86f, Pane.TextWidth(option.Figure ?? "", 14f) + 6f);
            if (option.Selectable) row.Bar(at, (tall - 8f) / 2f, wide - at - figure - 38f, 8f, (Mathf.Clamp01(option.Score / most), ShellColors.RingOn));
            else row.Text(option.Why, at, 0f, wide - at - figure - 14f, tall, ShellColors.Red, 13f);
            row.Text(option.Figure ?? "", wide - figure - 34f, 0f, figure, tall, HexOf(option.FigureHex), 14f, TextAnchor.MiddleRight);
            if (on) row.Text("✓", wide - 28f, 0f, 22f, tall, ShellColors.Green, 16f, TextAnchor.MiddleCenter);
            else if (IsAuto(option)) row.Icon("crown", wide - 30f, (tall - 22f) / 2f, 22f);
            row.Hit(0f, 0f, wide, tall, () => Select(option.Id), NameAt(_level, option), Tell(option));
        }
    }

    private static Color32 HexOf(string html) => ColorUtility.TryParseHtmlString(html ?? "", out Color color) ? color : ShellColors.Text;

    // ───────── 图：可选的亮着(帝国、国家用国色，城、法理用青)，本朝暗金，选不了的灰；已选亮金描边 ─────────
    private void DrawMap(Pane card, List<ClaimTargetOption> listed)
    {
        var byKingdom = new Dictionary<long, ClaimTargetOption>();
        var byCity = new Dictionary<long, ClaimTargetOption>();
        foreach (ClaimTargetOption option in listed)
        {
            if (option.Type == MetaType.Kingdom && option.Kingdom != null) byKingdom[option.Kingdom.id] = option;
            if (option.City != null) byCity[option.City.id] = option;
            if (option.Title?.city_list == null) continue;
            foreach (City city in option.Title.city_list)
                if (city != null) byCity[city.id] = option;
        }
        bool cities = _level is Level.City or Level.Title;
        ClaimTargetOption At(City city)
        {
            ClaimTargetOption option;
            if (cities) return byCity.TryGetValue(city.id, out option) ? option : null;
            Kingdom kingdom = city.kingdom;
            if (kingdom == null) return null;
            if (_level == Level.Empire)
            {
                Empire empire = kingdom.GetEmpire();
                kingdom = empire != null && !empire.isRekt() && empire != _empire ? empire.CoreKingdom : null;
            }
            return kingdom != null && byKingdom.TryGetValue(kingdom.id, out option) ? option : null;
        }
        bool Own(City city) => city.kingdom != null && (city.kingdom == _empire.CoreKingdom || city.kingdom.GetEmpire() == _empire);
        ClaimTargetOption selected = Selected;
        Color32 lit = ShellColors.Hex(0xE8BD55);
        Color32 Tone(City city)
        {
            ClaimTargetOption option = At(city);
            if (option != null && option == selected) return lit;
            if (option?.Selectable == true) return cities ? RealmMiniMap.Mix(RealmMiniMap.QuietColor, ShellColors.Cyan, 0.55f) : RealmMiniMap.KingdomColor(_level == Level.Empire ? option.Kingdom : city.kingdom);
            return Own(city) ? RealmMiniMap.Mix(ShellColors.RingOn, RealmMiniMap.Wild, 0.6f) : RealmMiniMap.QuietColor;
        }
        // 只画所选这一层的界：城各成一块，法理、国、帝国各按自己的范围；不是候选的按国
        object Block(City city)
        {
            ClaimTargetOption option = At(city);
            return option != null ? option : Own(city) ? _empire : city.kingdom;
        }
        // 候选国插旗在都城、法理插在首府
        Sprite Mark(City city)
        {
            ClaimTargetOption option = At(city);
            if (option == null || !option.Selectable && option != selected) return null;
            if (_level == Level.City) return option == selected ? ShellArt.Icon("city") : null;
            if (_level == Level.Title) return option == selected && city == option.Title.title_capital ? ShellArt.Icon("city") : null;
            return option.Kingdom.capital == city ? KingdomFlagSystem.FlagPicture(option.Kingdom) : null;
        }
        ShellMap.Cities(card, 0f, 0f, card.W, card.H, $"claim:{_empireId}:{_claimType}:{_level}", FocusKingdoms(listed), LM.Get("claim_target_legend_click"), city => Tone(city), Block,
            city => selected != null && At(city) == selected, Mark, city =>
            {
                ClaimTargetOption option = At(city);
                string place = $"{city.GetCityName()}({city.kingdom?.GetKingdomName()})";
                if (option == null) return place + " · " + LM.Get(Own(city) ? "claim_target_hover_own" : "claim_target_hover_none");
                string name = _level == Level.City ? place : NameAt(_level, option);
                return name + " · " + (option.Selectable ? LM.Get("claim_target_hover_open") + (string.IsNullOrEmpty(option.Why) ? "" : " · " + option.Why) : LM.Get("claim_target_hover_closed") + option.Why);
            }, city =>
            {
                if (At(city) is { } option) Select(option.Id);
            });
    }

    // 图一开始对准哪些国家：本朝各国，连同可选的目标(帝国层级连它的成员)；城、法理头衔只看本朝
    private IEnumerable<Kingdom> FocusKingdoms(List<ClaimTargetOption> listed)
    {
        var focus = new HashSet<Kingdom>();
        void AddAll(IEnumerable<Kingdom> kingdoms)
        {
            if (kingdoms == null) return;
            foreach (Kingdom kingdom in kingdoms)
                if (kingdom != null) focus.Add(kingdom);
        }
        if (_empire.CoreKingdom != null) focus.Add(_empire.CoreKingdom);
        AddAll(_empire.kingdoms_list);
        foreach (ClaimTargetOption option in listed)
        {
            if (!option.Selectable) continue;
            // 城不在本朝境内的(索地、割地)也要看得见
            if (option.City?.kingdom != null) focus.Add(option.City.kingdom);
            if (option.Kingdom == null) continue;
            focus.Add(option.Kingdom);
            if (_level == Level.Empire) AddAll(option.Kingdom.GetEmpire()?.kingdoms_list);
        }
        return focus;
    }

    // ───────── 所选与上奏 ─────────
    private void DrawFoot(Pane card)
    {
        ClaimTargetOption selected = Selected;
        bool ready = _blocked == null && selected != null && selected.Selectable;
        Pane cell = card.Cell(0f, 0f, 220f, card.H, selected != null);
        if (selected == null) cell.Text(LM.Get("claim_target_picked_none"), 0f, 0f, 220f, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
        else
        {
            if (_level == Level.Actor) cell.Avatar(ViewOf(selected), 8f, (card.H - 50f) / 2f, 50f, null, null, ShellRealm);
            else cell.Icon(LevelIcon(_level), 14f, (card.H - 34f) / 2f, 34f);
            cell.Text(NameAt(_level, selected), 68f, 4f, 144f, card.H / 2f - 2f, ShellColors.Text, 18f);
            cell.Text(selected.Figure ?? "", 68f, card.H / 2f, 144f, card.H / 2f - 6f, ShellColors.Muted, 14f);
            cell.Hit(0f, 0f, 220f, card.H, null, NameAt(_level, selected), Tell(selected));
        }
        const float x = 236f, buttons = 150f;
        float room = card.W - x - 2f * buttons - 22f, half = card.H / 2f;
        if (_blocked != null || selected is { Selectable: false })
        {
            string why = _blocked != null ? LM.Has(_blocked) ? LM.Get(_blocked) : _blocked : selected.Why;
            card.Icon("lock", x, (card.H - 28f) / 2f);
            card.Text(why, x + 36f, 0f, room - 36f, card.H, ShellColors.Orange, 15f, TextAnchor.MiddleLeft, true);
        }
        else
        {
            (float chance, int pro, int con) = selected == null ? (-1f, 0, 0) : Outlook(selected);
            if (chance >= 0f)
            {
                card.IconText("edict", string.Format(LM.Get("claim_target_chance"), Mathf.RoundToInt(chance * 100f)), x, 2f, ChanceColor(chance));
                card.IconText("flag", string.Format(LM.Get("claim_target_sides"), pro, con), x + room * 0.36f, 2f, pro >= con ? ShellColors.Green : ShellColors.Red);
                card.Bar(x, half + 10f, room, 12f, (chance, ShellColors.For), (1f - chance, ShellColors.Against));
                card.Hit(x, half, room, half, null, LM.Get("claim_target_row_chance"), $"{Mathf.RoundToInt(chance * 100f)}%");
            }
            card.IconText("cash_coins", $"{LM.Get("claim_target_cost")} {_claim.Budget}", x + room * 0.7f, 2f, ShellColors.Orange);
        }
        void Propose(ClaimTargetOption target, bool named)
        {
            if ((!named || target != null) && CourtSystem.GodPropose(_empire, _faction, _claim, target)) ScrollWindow.getCurrentWindow()?.clickBack();
            else
            {
                ActionLibrary.showWhisperTip("claim_target_failed");
                _options = null;
                Refresh();
            }
        }
        card.Button(LM.Get("claim_target_auto_short"), card.W - 2f * buttons - 8f, 0f, buttons, card.H, () => Propose(null, false), true, _blocked == null && _autoId >= 0, LM.Get("claim_target_auto"),
            Find(_autoType, _autoId) is { } auto ? auto.Name : "");
        // 选的是还没落成的族谱人：这时才落成他一位(复核不过的并回人口)；地图上的人原样
        card.Button(LM.Get("claim_target_submit"), card.W - buttons, 0f, buttons, card.H, () => Propose(selected.Unrealized ? RealizeSelected(selected) : selected, true), false, ready,
            LM.Get("claim_target_submit"), ready ? string.Format(LM.Get("claim_target_confirm"), NameAt(_level, selected)) : LM.Get("claim_target_confirm_none"), 18f);
    }

    // 落成选中的族谱人(点上奏时)：经费不够递不上去的不落成；名单可能是一阵子前列的，重列一遍(列名单不落成)。
    // 点名的就是这一位：复核不过的并回人口、不换人(返回 null，提示递不上去)
    private ClaimTargetOption RealizeSelected(ClaimTargetOption selected)
    {
        if (_claim == null || !_claim.CanAffordBudget()) return null;
        _options = _claim.TargetOptions() ?? new List<ClaimTargetOption>();
        ClaimTargetOption fresh = Find(MetaType.Unit, selected.Id);
        if (fresh == null || !fresh.Selectable) return null;
        // 施行时才落成的决议(分封)：这时不落成，记族谱人的编号
        if (_claim.DefersUnitTarget) return fresh;
        return ClaimTargetRules.Deliver(fresh, null);
    }

    #region 人物

    private static PersonView ViewOf(ClaimTargetOption option) => option.Unrealized ? PersonView.Of(option.Identity) : PersonView.Of(option.Actor);

    private string OfficeOf(Actor actor) => actor != null && actor.IsOnOffice() ? actor.GetOffice().GetOfficeName() : LM.Get("claim_target_no_office");

    private string FactionOf(Actor actor) => actor?.GetFaction()?.Name ?? LM.Get("claim_target_no_faction");

    private static string ClanOf(Actor actor) => actor?.GetPersonalIdentity()?._specificClan?.name ?? actor?.clan?.name ?? LM.Get("claim_target_no_clan");

    // 身份：储君、皇帝的子女、皇帝的兄弟、宗室(与皇帝同族)、朝臣、其余
    private string IdentityOf(Actor actor)
    {
        Actor emperor = _empire.EmperorBody;
        if (actor == _empire.CoreKingdom.GetHeir()) return LM.Get("claim_target_identity_heir");
        // 皇帝没有实体(君主改纯数据，见 KingdomRulers)：按族谱父母认亲，同下面族谱人那一套
        if (emperor == null && actor.GetPersonalIdentity() is PersonalClanIdentity self)
        {
            if (KinOfEmperor(self, !actor.isSexFemale(), ClanOf(actor)) is string kin) return kin;
        }
        else if (emperor?.data != null && actor.data != null)
        {
            long id = emperor.data.id;
            if (actor.data.parent_id_1 == id || actor.data.parent_id_2 == id)
                return LM.Get(actor.isSexFemale() ? "claim_target_identity_princess" : "claim_target_identity_prince");
            long father = emperor.data.parent_id_1, mother = emperor.data.parent_id_2;
            if (father >= 0 && (actor.data.parent_id_1 == father || actor.data.parent_id_2 == father) ||
                mother >= 0 && (actor.data.parent_id_1 == mother || actor.data.parent_id_2 == mother))
                return LM.Get("claim_target_identity_sibling");
            if (ClanOf(actor) == ClanOf(emperor)) return LM.Get("claim_target_identity_royal");
        }
        return LM.Get(actor.IsOnOffice() ? "claim_target_identity_official" : "claim_target_identity_other");
    }

    private string GroupOf(Actor actor) => _grouping switch
    {
        1 => actor.IsOnOffice() ? OfficialRankSystem.PanelLabel(actor) : LM.Get("claim_target_no_office"),
        2 => ClanOf(actor),
        3 => FactionOf(actor),
        _ => IdentityOf(actor)
    };

    // 候选人物：地图上的照旧读实体；还没落成的族谱人(虚拟族人)读族谱与人物表(PersonView)，不落成
    private string OfficeOf(ClaimTargetOption option)
    {
        if (!option.Unrealized) return OfficeOf(option.Actor);
        PersonalClanIdentity person = option.Identity;
        return PersonView.Of(person).OnOffice ? person.officeName : LM.Get("claim_target_no_office");
    }

    // 族谱人并回人口时离了派系
    private string FactionOf(ClaimTargetOption option) => option.Unrealized ? LM.Get("claim_target_no_faction") : FactionOf(option.Actor);

    private static string ClanOf(ClaimTargetOption option) => option.Unrealized ? option.Identity._specificClan?.name ?? LM.Get("claim_target_no_clan") : ClanOf(option.Actor);

    // 族谱人的身份按族谱父母认亲；储君按人认(立储不落成，族谱人也可能是储君)
    private string IdentityOf(ClaimTargetOption option)
    {
        if (!option.Unrealized) return IdentityOf(option.Actor);
        PersonalClanIdentity person = option.Identity;
        if (_empire.CoreKingdom.IsHeir(person)) return LM.Get("claim_target_identity_heir");
        PersonView view = PersonView.Of(person);
        if (KinOfEmperor(person, view.Male, ClanOf(option)) is string kin) return kin;
        return LM.Get(view.OnOffice ? "claim_target_identity_official" : "claim_target_identity_other");
    }

    // 按族谱认皇帝的亲：子女、兄弟、同族；都不是为空。皇帝按人认(没有实体也有族谱身份，见 KingdomRulers)
    private string KinOfEmperor(PersonalClanIdentity person, bool male, string clan)
    {
        PersonView lord = _empire.EmperorPerson;
        PersonalClanIdentity emperor = lord.Identity;
        if (emperor == null) return null;
        if (person.father == emperor.id || person.mother == emperor.id) return LM.Get(male ? "claim_target_identity_prince" : "claim_target_identity_princess");
        long father = emperor.father, mother = emperor.mother;
        if (father > 0 && (person.father == father || person.mother == father) || mother > 0 && (person.father == mother || person.mother == mother))
            return LM.Get("claim_target_identity_sibling");
        string royal = lord.Body != null ? ClanOf(lord.Body) : emperor._specificClan?.name ?? LM.Get("claim_target_no_clan");
        return clan == royal ? LM.Get("claim_target_identity_royal") : null;
    }

    private string GroupOf(ClaimTargetOption option)
    {
        if (!option.Unrealized) return GroupOf(option.Actor);
        return _grouping switch
        {
            1 => OfficeOf(option),
            2 => ClanOf(option),
            3 => FactionOf(option),
            _ => IdentityOf(option)
        };
    }

    // 左：一组一段，每段两列人物卡；右：所选的这一位
    private void DrawActors(Pane page, float top, float height, List<ClaimTargetOption> shown)
    {
        // 还没落成的族谱人照常列(看族谱：别处落成了或已故的不列，等下回重列)
        List<ClaimTargetOption> people = shown.Where(option => option.Unrealized ? KinRoster.Virtual(option.Identity) : option.Actor?.data != null && !option.Actor.isRekt()).ToList();
        List<IGrouping<string, ClaimTargetOption>> groups = people.GroupBy(GroupOf).ToList();
        Pane card = page.Card(0f, top, 650f, height, LevelName(Level.Actor), "people", people.Count.ToString());
        if (people.Count == 0) card.Empty("people", LM.Get("claim_target_list_none"));
        const float title = 30f, tall = 74f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, groups.Sum(group => title + (group.Count() + 1) / 2 * tall), "claim_people:" + _grouping);
        float wide = (list.W - 6f) / 2f, y = 0f;
        foreach (IGrouping<string, ClaimTargetOption> group in groups)
        {
            list.Text(group.Key, 2f, y, list.W - 60f, title - 4f, ShellColors.Gold, 15f);
            list.Text(group.Count().ToString(), list.W - 56f, y, 52f, title - 4f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            y += title;
            int index = 0;
            foreach (ClaimTargetOption option in group)
            {
                PersonView person = ViewOf(option);
                string note = option.Selectable ? $"{string.Format(LM.Get("claim_target_age"), person.Age)} · {FactionOf(option)}" : option.Why;
                Pane row = list.Person(index % 2 * (wide + 6f), y + index / 2 * tall, wide, tall - 6f, person, option.Name, OfficeOf(option), note, option.Id == _selected,
                    option.Unrealized ? null : option.Actor.GetFaction(), ShellRealm, () => Select(option.Id), Tell(option), wide - 78f - 52f);
                if (!option.Selectable) row.Icon("lock", wide - 34f, 20f, 26f);
                else
                {
                    float chance = Outlook(option).chance;
                    if (chance >= 0f) row.Text($"{Mathf.RoundToInt(chance * 100f)}%", wide - 54f, 0f, 46f, tall - 6f, ChanceColor(chance), 15f, TextAnchor.MiddleRight);
                    if (IsAuto(option)) row.Icon("crown", wide - 28f, 2f, 22f);
                }
                index++;
            }
            y += (group.Count() + 1) / 2 * tall;
        }

        ClaimTargetOption selected = Selected;
        Pane side = page.Card(658f, top, page.W - 658f, height, selected?.Name ?? LM.Get("claim_target_picked_none"), "minister", null, true);
        if (selected == null)
        {
            side.Empty("people", LM.Get("claim_target_picked_none"));
            return;
        }
        PersonView view = ViewOf(selected);
        side.Avatar(view, (side.W - 120f) / 2f, 0f, 120f, selected.Unrealized ? null : selected.Actor.GetFaction(), () => ShellPeople.Open(view), ShellRealm);
        side.Text(IdentityOf(selected), 0f, 126f, side.W, 26f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
        side.Text(ShellPeople.Peerage(view), 0f, 152f, side.W, 20f, ShellColors.Purple, 14f, TextAnchor.MiddleCenter);
        side.Line(0f, 180f, side.W, "hu", LM.Get("claim_target_group_office"), OfficeOf(selected));
        side.Line(0f, 212f, side.W, "gentry", LM.Get("claim_target_group_clan"), ClanOf(selected));
        side.Line(0f, 244f, side.W, "party_affairs", LM.Get("claim_target_group_faction"), FactionOf(selected),
            !selected.Unrealized && selected.Actor.GetFaction() == _faction ? ShellColors.Green : ShellColors.Text);
        side.Line(0f, 276f, side.W, "calendar", LM.Get("claim_target_col_age"), view.Age.ToString());
        side.Line(0f, 308f, side.W, "shield", LM.Get("faction_order_renown"), view.Renown.ToString());
        if (!string.IsNullOrEmpty(selected.Why))
            side.Line(0f, 340f, side.W, selected.Selectable ? "bulb" : "lock", LM.Get(selected.Selectable ? "claim_target_row_why" : "claim_target_row_blocked"), selected.Why,
                selected.Selectable ? ShellColors.Green : ShellColors.Red, selected.Why);
        side.Button(LM.Get("court_page_view"), 0f, side.H - 36f, side.W, 36f, () => ShellPeople.Open(view), true);
    }

    #endregion
}
