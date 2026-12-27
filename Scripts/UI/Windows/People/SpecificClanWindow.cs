using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 宗族与人物(用户 2026-10-22 定"宗族与人物合成一个宽窗口"，2026-12-13 换统一外壳，参考稿 Tasks/ui-mockups/full/c01~c05)。
// 左栏两副面孔：
//   · 本人：大头像、姓名、官职 → 档案、生平、亲属、恩怨、刑狱、家族树、记事，末尾「本族」换到宗族那一副；
//   · 本族：族名、等第 → 门第、族人、家族树、房支、田产、族史、历朝、世系表，底下点回当前人物。
// 各页在分部文件：.Profile(档案)、.Biography(生平、记事)、.Grudge(恩怨)、.Justice(刑狱)、.Relatives(亲属)、.Tree(家族树)、
//   .Overview 与 .House(门第)、.Members(族人)、.Branches(房支)、.Land(田产)、.Chronicle(族史)、.Dynasties(历朝)。
// 没入哪一族的人(2026-12-01 起)也能打开：只有本人一副，宗族的页到不了。
// 点任何一个人都是"换成这个人"：人在别的宗族就连宗族一起换。
// 入口：人物窗口的宗族页签(选中的人，默认亲属页)、ShowFor(族谱身份, 页)、ShowClan(宗族, 页)；OpenIdentity 是旧入口，照旧可用。
public partial class SpecificClanWindow : ShellWindow<SpecificClanWindow>, IShellRealm
{
    // 编号别处存着、传着：新页只往末尾加。Overview 是门第，Profile 是档案，Related 是记事，Dynasties 是历朝
    public enum Page { Overview, Members, Branches, Chronicle, Relatives, Tree, Biography, Related, Profile, Dynasties, Grudge, Justice, Land, Audience, Descent, Claims }

    private const float Top = 38f, BodyH = 684f, Gap = 8f;

    // 下次打开时按这个族谱身份显示(整族虚拟的宗族没有实体可选)
    public static PersonalClanIdentity OpenIdentity;
    private static Page? _pendingPage;
    // ShowFor 打开的才重置；从史书、名册等窗口返回时 OnOpen 也会跑，那时保持原来的人、页和筛选
    private static bool _pendingOpen;

    private Page _page = Page.Relatives;
    // 左栏眼下是本族那一副(家族树两副都有，光看页认不出)
    private bool _clanRail;
    private SpecificClan _sc;
    // 当前人物；_home 是打开窗口时的那个人
    private PersonalClanIdentity _identity, _home;
    private PersonView _view;
    private Kingdom _realm;
    // 每次重画前取一遍：全族(历代)与在世族人、门第名牌、本宗往下的支数(后两样要扫全部宗族，不在画的时候各算一遍)
    private List<PersonalClanIdentity> _people = new(), _living = new();
    private (string text, string hex) _standing;
    // 这一族所属的在位皇室的帝国(皇族不评门第)
    private Empire _ruling;
    private int _branchCount;

    public Kingdom ShellRealm => _realm;

    // identity 为空(这人没有族谱)也打开，显示空状态，不留上一次的宗族
    public static void ShowFor(PersonalClanIdentity identity, Page page = Page.Relatives)
    {
        OpenIdentity = identity;
        _pendingPage = page;
        _pendingOpen = true;
        ScrollWindow.showWindow(nameof(SpecificClanWindow));
    }

    // 按宗族打开：当前人物取宗子(族长)，没有就取开族始祖
    public static void ShowClan(SpecificClan clan, Page page = Page.Overview)
    {
        if (clan == null) return;
        ShowFor(Heir(clan) ?? SpecificClanManager.getPerson(clan.founder), page);
    }

    protected override void OnOpen()
    {
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
        PersonalClanIdentity identity = OpenIdentity;
        bool fresh = _pendingOpen || identity != null || _identity == null;
        OpenIdentity = null;
        _pendingOpen = false;
        if (!fresh)
        {
            _pendingPage = null;
            return;
        }
        // 没走 ShowFor 的旧入口：按选中的人
        if (identity == null && SelectedUnit.unit is Actor actor && actor.HasSpecificClan()) identity = actor.GetPersonalIdentity();
        _home = _identity = identity;
        _talk?.Reset();
        _sc = identity?._specificClan;
        _page = _pendingPage ?? Page.Relatives;
        _pendingPage = null;
        // 没有宗族的人：默认(亲属)与宗族一组的页都改停在档案
        if (_sc == null && (_page == Page.Relatives || IsClanPage(_page))) _page = Page.Profile;
        _clanRail = IsClanPage(_page);
        ResetClanState();
        _treeScope = _sc == null || !_clanRail && _page == Page.Tree ? TreeScope.Self : TreeScope.Main;
        _picked = null;
        ForgetScrolls();
    }

    // 换了宗族：各页的筛选、翻页、选中的支都回到初始
    private void ResetClanState()
    {
        _memberFilter = MemberFilter.Living;
        _memberSort = MemberSort.Renown;
        _memberSearch = "";
        _memberPage = 0;
        _branch = null;
        _chronicleFilter = ChronicleFilter.All;
        _side = Side.Home;
        _relativeSearch = "";
        _landCity = -1L;
        _treeSearch = "";
        _treeKey = null;
    }

    private static void ForgetScrolls()
    {
        foreach (string keep in new[]
                 {
                     "clan_annals", "clan_biography", "clan_related", "clan_relatives", "clan_grudge", "clan_standing", "clan_branches", "clan_line",
                     "clan_land", "clan_chronicle", "clan_dynasties", "clan_crimes", "clan_divine", "clan_descent", "clan_convictions", "clanw_regard", "clan_claims", "clan_heirs", "clan_pick", "clan_links", "clan_spread"
                 }) Pane.ForgetScroll(keep);
    }

    // 宗族一组的页(没有宗族的人到不了)
    private static bool IsClanPage(Page page) =>
        page is Page.Overview or Page.Members or Page.Branches or Page.Chronicle or Page.Dynasties or Page.Land;

    private void Prepare()
    {
        KeepTreeView();
        if (_sc == null && IsClanPage(_page)) _page = Page.Profile;
        if (_sc == null) _clanRail = false;
        _view = _identity == null ? default : PersonView.Of(_identity);
        _people = _sc?.SnapshotPeople().Where(person => person != null).ToList() ?? new List<PersonalClanIdentity>();
        _living = _sc?.LivingPeople ?? new List<PersonalClanIdentity>();
        _ruling = RulingEmpire(_sc);
        _standing = _sc == null ? ("", WideKit.Muted) : Standing(_sc, _ruling);
        _branchCount = BranchCount();
        Kingdom own = _view.Alive ? _view.Kingdom : null, house = _sc == null ? null : _ruling?.CoreKingdom ?? GentrySystem.RealmOf(_sc)?.Core;
        _realm = Usable(_clanRail ? house : own) ?? Usable(_clanRail ? own : house);
        if (_page == Page.Branches) PrepareBranches();
    }

    private static Kingdom Usable(Kingdom kingdom) => kingdom?.data == null || kingdom.isRekt() ? null : kingdom;

    private Empire Realm => _realm?.GetEmpire();

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Prepare();
        if (_identity == null)
        {
            Shell.DrawRail(new RealmShell.RailHead
            {
                Centered = true, Icon = ShellArt.Icon("gentry"), Nation = ShellArt.DefaultNation, Name = LM.Get("SpecificClanWindow Title"), Line = ""
            }, null, new List<RailNavItem>());
            return;
        }
        if (_clanRail) DrawClanRail();
        else DrawPersonRail();
    }

    private RailNavItem Nav(string icon, string labelKey, Page page, string count = null, string tip = null, bool visible = true) => new()
    {
        Id = page.ToString(), Icon = ShellArt.Icon(icon), Label = LM.Get(labelKey), Count = count, Tip = tip, Visible = visible, Open = () => Go(page)
    };

    private void DrawPersonRail()
    {
        PersonalClanIdentity person = _identity;
        bool leads = _sc != null && GentrySystem.HeadOf(GentrySystem.GreatHouse(_sc) ?? _sc)?.identity == person.id;
        string line = (leads ? LM.Get("clan_pedigree_head") + " · " : "") + Post(person);
        if (person.is_alive) line += " · " + string.Format(LM.Get("realm_age"), person.age);
        var foot = new List<(Sprite, string, global::UnityEngine.Events.UnityAction, string)>();
        if (_home != null && _home != person)
        {
            PersonalClanIdentity home = _home;
            foot.Add((null, string.Format(LM.Get("clan_rail_back_home"), home.name), () => Focus(home), null));
        }
        AddRealmFoot(foot);
        int books = LibrarySystem.By(_view).Count;
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Portrait = true, Person = _view, Faction = ShellPeople.Faction(_view, Realm),
            Nation = _realm != null ? ShellArt.Nation(_realm) : ShellArt.DefaultNation, Name = person.name, Line = line,
            Title = person.name, Facts = Caption(person) + "\n" + Life(person), Open = () => Go(Page.Profile), Foot = foot,
            Rename = text => RenamePerson(person, text)
        }, _page.ToString(), new List<RailNavItem>
        {
            Nav("minister", "clanw_nav_profile", Page.Profile),
            Nav("hu", "audience_nav", Page.Audience, visible: _identity.is_alive || AudienceBook.Of(person.id) != null),
            Nav("tablet", "clanw_nav_biography", Page.Biography, Count(person.personal_history?.Count)),
            Nav("phoenix", "clanw_nav_relatives", Page.Relatives),
            Nav("gentry", "clanw_nav_descent", Page.Descent, visible: _sc != null),
            // 在各国排第几、子女的指望、与外国王室的婚事(见 HeirLine)
            Nav("west_crown", "clanw_nav_claims", Page.Claims, visible: ClaimsShown()),
            Nav("swords", "clanw_nav_grudge", Page.Grudge, Count(person.ties?.Count)),
            Nav("chain", "clanw_nav_justice", Page.Justice, Count(person.law_convictions?.Count)),
            Nav("houses", "clan_page_tree", Page.Tree),
            Nav("list", "clanw_nav_related", Page.Related, Count(person.related_history_records?.Count)),
            // 写过的书、写他的传：去书库看
            new RailNavItem
            {
                Id = "books", Label = LM.Get("library_works"), Icon = ShellArt.Icon("open_book"), Count = books.ToString(), Leaves = true, Visible = books > 0,
                Open = () => CultureBooksWindow.Open(_view)
            },
            Nav("gentry", "clanw_nav_clan", Page.Overview, tip: _sc?.GetDisplayName(), visible: _sc != null)
        });
    }

    private void DrawClanRail()
    {
        bool landed = _ruling == null && GentrySystem.IsLanded(_sc);
        SpecificClan house = GentrySystem.GreatHouse(_sc) ?? _sc;
        bool headed = GentrySystem.HeadOf(house) != null;
        var facts = new List<string> { _sc.GetDisplayName(), string.Format(LM.Get("clan_rail_summary"), Year(_sc.established_timestamp), Generations()) };
        if (landed && GentrySystem.HoldsPeerage(_sc))
            facts.Add(GentrySystem.OverPeerage(_sc) is { Length: > 0 } over ? over
                : string.Format(LM.Get("clan_rail_peerage"), GentrySystem.PeerageName(_sc), _sc.house.peerage.generation));
        var foot = new List<(Sprite, string, global::UnityEngine.Events.UnityAction, string)>
        {
            (ShellArt.Icon("minister"), _identity.name, () => Go(Page.Profile), Post(_identity))
        };
        AddRealmFoot(foot);
        // 对得上原版氏族的(有族人在地图上)留一个进原版窗口的口子(见 ClanWindowRedirectPatch)
        Clan vanilla = EmpireCraft.Scripts.GamePatches.ClanWindowRedirectPatch.VanillaOf(_sc);
        if (vanilla != null) foot.Add((ShellArt.Icon("seal"), LM.Get("language_traits"), () => ClanTraitWindow.Open(vanilla), LM.Get("trait_edit_tip")));
        if (vanilla != null)
            foot.Add((ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => EmpireCraft.Scripts.GamePatches.ClanWindowRedirectPatch.OpenVanilla(vanilla), null));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon(_ruling != null ? "crown" : "gentry"), Nation = PeopleKit.Tone(ClanHex(_sc)),
            Name = landed ? GentrySystem.JunWang(_sc) : _sc.GetDisplayName(), Line = _standing.text,
            Title = _sc.GetDisplayName(), Facts = string.Join("\n", facts), Open = () => Go(Page.Overview), Foot = foot, Rename = RenameClan
        }, _page.ToString(), new List<RailNavItem>
        {
            Nav("gentry", "clanw_nav_overview", Page.Overview),
            Nav("people", "clanw_nav_members", Page.Members, UIHelper.ShortCount(_living.Count)),
            Nav("phoenix", "clan_page_tree", Page.Tree),
            Nav("houses", "clanw_nav_branches", Page.Branches, _branchCount.ToString()),
            Nav("farmland", "clanw_nav_land", Page.Land),
            Nav("book", "clanw_nav_chronicle", Page.Chronicle, Count(Deeds().Count)),
            Nav("calendar", "clanw_nav_dynasties", Page.Dynasties, Count(_sc.bonds?.Count),
                visible: _sc.bonds is { Count: > 0 } || GentrySystem.IsLanded(_sc)),
            new()
            {
                Id = "lineage", Icon = ShellArt.Icon("tablet"), Label = LM.Get("clan_page_lineage"), Leaves = true, Visible = headed,
                Count = headed ? house.house.heads.Count.ToString() : null, Open = () => GentryLineageWindow.Open(house)
            }
        });
    }

    private void AddRealmFoot(List<(Sprite, string, global::UnityEngine.Events.UnityAction, string)> foot)
    {
        Kingdom realm = _realm;
        if (realm == null) return;
        foot.Add((KingdomFlagSystem.FlagPicture(realm) ?? KingdomFlagSystem.BadgePicture(realm), realm.GetKingdomName(),
            () => KingdomOverviewWindow.Open(realm), realm.GetKingdomFullName()));
    }

    private static string Count(int? count) => count is > 0 ? UIHelper.ShortCount(count.Value) : null;

    // 概况页页首的改族名框(填的是姓)：没改不动，改了同抬头一样问改法
    private void Rename(string text)
    {
        text = text?.Trim();
        if (_sc == null || string.IsNullOrEmpty(text) || text == _sc.name) return;
        RenameClan(text);
    }

    // 改宗族名：打的里拆得出新姓的，问只改称呼、还是族人一起改姓(用户 2026-12-22：改的时候自己选)；拆不出的只改称呼(见 ClanRename)
    private void RenameClan(string text)
    {
        SpecificClan clan = _sc;
        if (clan == null) return;
        string before = ClanRename.Shown(clan), surname = ClanRename.NewSurname(clan, text);
        void Title()
        {
            if (ClanRename.Title(clan, text)) LogService.LogInfo($"[EmpireCraft][宗族] 改称呼: {before} → {text}");
            this.Later(Refresh);
        }
        if (surname.Length == 0)
        {
            Title();
            return;
        }
        int bearers = ClanRename.Bearers(clan).Count;
        Shell.Ask(string.Format(LM.Get("clan_rename_ask"), text), LM.Get("clan_rename_ask_body"),
            (LM.Get("clan_rename_title_only"), LM.Get("clan_rename_title_only_tip"), Title),
            (string.Format(LM.Get("clan_rename_surname"), surname), string.Format(LM.Get("clan_rename_surname_tip"), bearers, surname), () =>
            {
                int changed = ClanRename.Surname(clan, text);
                if (changed >= 0) LogService.LogInfo($"[EmpireCraft][宗族] 改姓: {before} → {surname}，{changed} 人");
                this.Later(Refresh);
            }));
    }

    // 改这个人的姓名(没有实体的也能改)
    private void RenamePerson(PersonalClanIdentity person, string text)
    {
        string before = person.name;
        if (PersonRename.Apply(PersonView.Of(person), text)) LogService.LogInfo($"[EmpireCraft][人物] 改名: {before} → {person.name}");
        this.Later(Refresh);
    }

    // ───────── 右栏 ─────────
    protected override void DrawPage(Pane page)
    {
        if (_identity == null)
        {
            page.Empty("gentry", LM.Get("clan_window_empty"));
            return;
        }
        switch (_page)
        {
            case Page.Overview: DrawOverview(page); break;
            case Page.Members: DrawMembers(page); break;
            case Page.Branches: DrawBranches(page); break;
            case Page.Chronicle: DrawChronicle(page); break;
            case Page.Relatives: DrawRelatives(page); break;
            case Page.Tree: DrawTree(page); break;
            case Page.Biography: DrawBiography(page); break;
            case Page.Related: DrawRelated(page); break;
            case Page.Profile: DrawProfile(page); break;
            case Page.Dynasties: DrawDynasties(page); break;
            case Page.Grudge: DrawGrudge(page); break;
            case Page.Justice: DrawJustice(page); break;
            case Page.Land: DrawLand(page); break;
            case Page.Audience: DrawAudience(page); break;
            case Page.Descent: DrawDescent(page); break;
            case Page.Claims: DrawClaims(page); break;
        }
    }

    private void Go(Page page)
    {
        bool clan = IsClanPage(page) || page == Page.Tree && _clanRail;
        if (_page == page && clan == _clanRail) return;
        // 从本人那副进家族树看他的近亲，从本族那副进看宗子一线
        if (page == Page.Tree && _page != Page.Tree)
        {
            _treeScope = clan ? TreeScope.Main : TreeScope.Self;
            _picked = null;
        }
        _page = page;
        _clanRail = clan;
        Refresh();
    }

    // 换成这个人(人在别的宗族就连宗族一起换；没有宗族的人也换，宗族一组的页改到档案)；page 为空则留在当前页
    private void Focus(PersonalClanIdentity person, Page? page = null)
    {
        if (person == null) return;
        SpecificClan clan = person._specificClan;
        _identity = person;
        if (clan != _sc)
        {
            _sc = clan;
            ResetClanState();
        }
        if (page.HasValue) _page = page.Value;
        if (_sc == null && IsClanPage(_page)) _page = Page.Profile;
        _clanRail = IsClanPage(_page) || _page == Page.Tree && _clanRail && _sc != null;
        _picked = null;
        ForgetScrolls();
        Refresh();
    }

    // 人物格：头像、称谓·姓名、官职、生卒；点一下换成这个人(留在当前页)
    private void KinCell(Pane pane, float x, float y, float width, float height, ClanRelation relation, PersonalClanIdentity person, Page? page = null)
    {
        string tag = RelationTag(relation, person), post = Post(person);
        PersonView view = PersonView.Of(person);
        Pane cell = pane.Cell(x, y, width, height, person == _identity);
        float size = Mathf.Min(64f, height - 12f), left = size + 16f, wide = width - left - 8f;
        float tagWidth = string.IsNullOrEmpty(tag) ? 0f : Pane.TextWidth(tag, 14f) + 4f;
        cell.Avatar(view, 7f, (height - size) / 2f, size, ShellPeople.Faction(view, Realm));
        float top = (height - 58f) / 2f;
        cell.Text(person.name, left, top, wide - tagWidth, 20f, person.is_alive ? ShellColors.Text : ShellColors.Muted);
        if (tagWidth > 0f) cell.Text(tag, left + wide - tagWidth, top, tagWidth, 20f, PeopleKit.Tone(RelationHex(relation)), 14f, TextAnchor.MiddleRight);
        cell.Text(post, left, top + 20f, wide, 19f, OnOffice(person) ? ShellColors.Gold : ShellColors.Muted, 14f);
        cell.Text(Life(person), left, top + 39f, wide, 19f, ShellColors.Muted, 13f);
        cell.Hit(0f, 0f, width, height, () => Focus(person, page), $"{tag} {person.name}".Trim(), post + "\n" + Life(person));
    }

    // ───────── 人物文字 ─────────
    private static string Year(double time) =>
        time < 0d ? "?" : string.Format(LM.Get("clan_lineage_year"), Date.getYear(time));

    // 生卒(只写年，格子里放得下)："11289年生 · 今年68岁" / "11245年—11301年 · 享年56"
    private static string Life(PersonalClanIdentity person) => person.is_alive
        ? string.Format(LM.Get("clan_lineage_life_alive"), YearOf(person.birthday), person.age)
        : string.Format(LM.Get("clan_lineage_life_dead"), YearOf(person.birthday), YearOf(person.deathday),
            person.recordedAge >= 0 ? person.recordedAge.ToString() : person.age >= 0 ? person.age.ToString() : "?");

    private static string YearOf(string date)
    {
        if (string.IsNullOrWhiteSpace(date)) return "?";
        string year = HistoryDateFormatter.GetYear(-1d, date);
        return string.IsNullOrWhiteSpace(year) ? date : year.Replace(",", "");
    }

    internal static bool OnOffice(PersonalClanIdentity person) => person != null && PersonView.Of(person).OnOffice;

    // 排序用的名望：在世的(虚拟族人按衰减后的名望)；故人排最后
    private static int Renown(PersonalClanIdentity person) =>
        person == null || !person.is_alive ? -1 : PersonView.Of(person).Renown;

    // 第几世：按与开族始祖的辈分差
    private int GenerationOf(PersonalClanIdentity person)
    {
        PersonalClanIdentity founder = SpecificClanManager.getPerson(_sc?.founder ?? -1L);
        if (founder != null && founder.generation > 0 && person.generation >= founder.generation)
            return person.generation - founder.generation + 1;
        return Mathf.Max(1, person.generation);
    }

    private int Generations() => _people.Count == 0 ? 0 : _people.Max(GenerationOf);

    // 左栏人物上方的小字：第几世(没有宗族写"无宗族") · 在世/已故
    private string Caption(PersonalClanIdentity person) =>
        (_sc == null ? LM.Get("clan_person_no_clan") : string.Format(LM.Get("clan_generation"), GenerationOf(person))) + " · " +
        LM.Get(person.is_alive ? person.is_virtual ? "clan_person_virtual" : "clan_person_alive" : "clan_person_dead");

    // 族色(宗族的颜色存的是十六进制)
    internal static string ClanHex(SpecificClan clan)
    {
        string hex = clan?.color ?? "";
        return hex.StartsWith("#") ? hex : "#" + hex;
    }

    // 宗族名牌第二行：皇族 / 甲等世家 · 门第 78 / 寒门 · 门第 23 / 不评门第
    // ruling = 这一族所属的在位皇室的帝国(名册一次算好传进来，免得每族都把各帝国宗室查一遍)
    internal static (string text, string hex) Standing(SpecificClan clan, Empire ruling)
    {
        if (ruling is Empire empire)
            return (string.Format(LM.Get("clan_standing_imperial"), empire.GetEmpireName()), WideKit.Red);
        if (!clan.gentry_assessed) return (LM.Get("clan_standing_unassessed"), WideKit.Muted);
        int pedigree = Mathf.RoundToInt(GentrySystem.Pedigree(clan));
        return GentrySystem.IsGentry(clan)
            ? (string.Format(GentrySystem.Term("clan_standing_gentry", clan), GentrySystem.GradeName(clan), pedigree), WideKit.Orange)
            : clan.gentry_local ? (clan.noble_title == NobilityRules.Knight
                ? string.Format(GentrySystem.Term("clan_standing_gentry", clan), GentrySystem.GradeName(clan), pedigree)
                : string.Format(GentrySystem.Term("clan_standing_local", clan), pedigree), WideKit.Gold)
            : (string.Format(GentrySystem.Term("clan_standing_commoner", clan), pedigree), WideKit.Soft);
    }

    // 在位皇帝的宗室(连同分出去的各支)
    // (与 SpecificClanManager.LineageClans 同一口径：同一个始祖宗族，只比始祖、不把各族都列一遍)
    internal static Empire RulingEmpire(SpecificClan clan)
    {
        if (clan == null || ModClass.EMPIRE_MANAGER == null) return null;
        SpecificClan root = clan.GetRootClan();
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            SpecificClan imperial = empire?.EmpireSpecificClan;
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || imperial == null) continue;
            if (imperial == clan || imperial.GetRootClan() == root) return empire;
        }
        return null;
    }

    // 称谓(人物格上的小字)：兄弟姐妹按长幼称，配偶按性别称，其余用原来的亲属称谓
    private string RelationTag(ClanRelation relation, PersonalClanIdentity person)
    {
        bool male = person.sex == ActorSex.Male;
        switch (relation)
        {
            case ClanRelation.SELF: return LM.Get("clan_rel_self");
            case ClanRelation.SFSM:
            case ClanRelation.SFDM:
            case ClanRelation.DFSM:
                bool elder = _identity != null && Born(person) < Born(_identity);
                string word = LM.Get(male ? elder ? "clan_rel_elder_brother" : "clan_rel_younger_brother"
                    : elder ? "clan_rel_elder_sister" : "clan_rel_younger_sister");
                return relation == ClanRelation.SFSM ? word
                    : LM.Get(relation == ClanRelation.SFDM ? "clan_rel_half_mother" : "clan_rel_half_father") + word;
            case ClanRelation.CHILDS: return LM.Get("clan_rel_son");
            case ClanRelation.CHILDD: return LM.Get("clan_rel_daughter");
            case ClanRelation.CHILD: return LM.Get(male ? "clan_rel_son" : "clan_rel_daughter");
            case ClanRelation.LOV: return LM.Get(male ? "clan_rel_husband" : "clan_rel_wife");
            case ClanRelation.COB: return LM.Get("clan_rel_consort");
            case ClanRelation.FIL: return LM.Get("clan_rel_fil");
            case ClanRelation.MIL: return LM.Get("clan_rel_mil");
            case ClanRelation.NONE: return "";
            default:
                string key = "relation_" + relation;
                return LM.Has(key) ? LM.Get(key) : "";
        }
    }

    // 出生时间：按生日换回世界时间(已故者的年龄是享年，不能拿来比长幼)，认不出生日就按年龄倒推
    private static double Born(PersonalClanIdentity person) =>
        HistoryDateFormatter.TryParseTime(person.birthday, out double time) ? time
            : World.world.getCurWorldTime() - person.age * 60d;

    private static string RelationHex(ClanRelation relation) => relation switch
    {
        ClanRelation.SELF => WideKit.Gold,
        ClanRelation.FAT or ClanRelation.MOM or ClanRelation.FIL or ClanRelation.MIL => WideKit.Cyan,
        ClanRelation.LOV or ClanRelation.COB => "#C9A7E8",
        ClanRelation.CHILD or ClanRelation.CHILDS or ClanRelation.CHILDD or ClanRelation.SSGB or ClanRelation.SSGG or
            ClanRelation.SDGB or ClanRelation.SDGG => WideKit.Green,
        _ => WideKit.Soft
    };

    // 官职栏：当过皇帝的换成帝号——在位的"国号+年号+皇帝"(明永乐皇帝)，已故有庙号的"国号+庙号(年号)"(明成祖(永乐))，
    // 只有谥号的用"国号+谥号+帝"；已故有谥号的封君、藩王显示谥号(湘文侯、湘献王，见 FeudalPosthumousSystem、PrinceLineage)；
    // 太子世子、藩王王号、公主封号在官职之前，没有官职的皇子公主写名分(见 RoyalStyle.PostOf)，都没有写"白身"
    internal static string Post(PersonalClanIdentity identity)
    {
        string fallback = RoyalStyle.PostOf(identity);
        if (identity == null || identity.actor_id <= 0 || ModClass.EMPIRE_MANAGER == null) return fallback;

        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            EmpireCraftHistory current = empire?.data?.currentHistory;
            if (identity.is_alive && current != null && current.id == identity.actor_id)
            {
                string yearName = empire.data.has_year_name ? current.year_name : "";
                return WithCoTitles(string.IsNullOrWhiteSpace(yearName)
                    ? fallback
                    : $"{current.empire_name}{yearName}{PosthumousNameGenerator.RulerWord(current)}", identity.actor_id);
            }
        }
        if (identity.is_alive) return fallback;

        // 跟帝国核心窗口同一个来源：在世帝国的历代记录 + 已灭亡帝国归档在 ALL_HISTORY_DATA 里的记录
        IEnumerable<EmpireCraftHistory> liveHistories = ModClass.EMPIRE_MANAGER
            .Where(empire => empire?.data?.history != null)
            .SelectMany(empire => empire.data.history);
        IEnumerable<EmpireCraftHistory> archivedHistories = (ModClass.ALL_HISTORY_DATA ??
                                                             new Dictionary<long, List<EmpireCraftHistory>>())
            .Values.Where(list => list != null).SelectMany(list => list);
        EmpireCraftHistory history = liveHistories.Concat(archivedHistories)
            .LastOrDefault(record => record != null && record.id == identity.actor_id);
        if (history == null) return fallback;

        string era = string.IsNullOrWhiteSpace(history.year_name) ? "" : $"({history.year_name})";
        if (!string.IsNullOrEmpty(history.miaohao_name))
            return WithCoTitles($"{history.empire_name}{LM.Get(history.miaohao_name)}{LM.Get(history.miaohao_suffix)}{era}", history);
        if (!string.IsNullOrEmpty(history.shihao_name))
            return WithCoTitles($"{PosthumousNameGenerator.ShiTitle(history)}{era}", history);
        return WithCoTitles(string.IsNullOrWhiteSpace(history.year_name)
            ? fallback
            : $"{history.empire_name}{history.year_name}{PosthumousNameGenerator.RulerWord(history)}", history);
    }

    // 兼领的称号跟在本号后面(见 CoTitleSystem)：人物页、世系表上都照这里
    private static string WithCoTitles(string text, long personId) => WithCoTitles(text, CoTitleSystem.NamesOfPerson(personId));

    private static string WithCoTitles(string text, EmpireCraftHistory history) => WithCoTitles(text, CoTitleSystem.Names(history));

    private static string WithCoTitles(string text, string names) =>
        string.IsNullOrEmpty(names) ? text : text + LM.Get("co_title_separator") + names;
}
