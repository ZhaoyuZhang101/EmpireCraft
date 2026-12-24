using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 档案(参考稿 c01)：左边一张身份卡(大头像、官职、品级爵位、生卒、宗族派系籍贯居处、镜头跟随 / 原版人物窗口 / 谋划、当场生效的几件事见 .Edicts)，
// 右边 才具 → 特质 → 志向，底下 仕途(近几件大事) 与 近亲。
// 数据：地图上的人读实体；虚拟族人读人物表与族谱，官身读并回人口时留的精简官身(PersonExtras)；故人读人物表与族谱快照。
// 取不到的写"—"或不写。没有宗族的人也走这一页。
public partial class SpecificClanWindow
{
    private const string Dash = "—";
    private const int CareerMarks = 5;
    // 四项才干：键(PersonView.Stat)、图标与条色
    private static readonly (string key, string icon, Color32 color)[] ProfileStats =
    {
        ("stewardship", "governance", ShellColors.Gold), ("warfare", "sword", ShellColors.Red),
        ("diplomacy", "envoy", ShellColors.Cyan), ("intelligence", "bulb", ShellColors.Purple)
    };
    // 科名由高到低(同 ClanSystem 记的 educationLevel)
    private static readonly string[] ExamTraits = { "jingshi", "gongshi", "juren" };

    private void DrawProfile(Pane page)
    {
        PersonalClanIdentity person = _identity;
        PersonView view = _view;
        bool known = view.Alive || view.Record != null;
        // 名望：地图上的人悬停看年入(RenownSystem.Income)；虚拟族人逐年衰减；故人是人物表记下的
        string renownTip = view.Body != null ? string.Format(LM.Get("clan_profile_kpi_renown_income"), RenownSystem.Income(view.Body))
            : view.Alive ? LM.Get("clan_profile_kpi_renown_decay") : LM.Get("clan_profile_kpi_renown");
        (string state, Color32 tone) = !view.Alive ? (LM.Get("clan_person_dead"), ShellColors.Muted)
            : EmpireLawSystem.IsImprisoned(person) ? (LM.Get("law_person_imprisoned_tag"), ShellColors.Orange)
            : view.OnOffice ? (LM.Get("clan_profile_state_office"), ShellColors.Gold) : (LM.Get("clan_profile_state_idle"), ShellColors.Text);
        var chips = new List<(string, bool, UnityEngine.Events.UnityAction)>();
        foreach ((string text, string _) in ProfileTags(person, view)) chips.Add((text, true, null));
        RealmShell.Head(page, chips.ToArray(),
            ("temple", known ? view.Renown.ToString() : Dash, ShellColors.Gold, renownTip),
            ("money_bag", known ? UIHelper.ShortCount(view.Money) : Dash, ShellColors.Green, LM.Get("clan_profile_kpi_money")),
            ("hu", state, tone, LM.Get("clan_profile_kpi_state")));

        // 封爵的面板要放地图，占到底：仕途、近亲让开
        bool ennoble = OpenEdict(person) == Edict.Ennoble && DirectPeerage.Blocker(view) == null;
        DrawIdentityCard(page.Card(0f, Top, 390f, ennoble ? BodyH : 424f), person, view);
        DrawTalents(page.Card(398f, Top, 600f, 138f, LM.Get("clan_profile_card_talent"), "governance",
            view.Body != null ? LM.Get("clan_profile_source_body") : view.Record != null ? LM.Get("clan_profile_source_record") : null), view);
        // 纳后宫、封爵的面板开着时占特质、志向的位置(见 .Edicts)
        bool edict = DrawEdict(page, 398f, Top + 146f, 600f, 278f, person, view);
        if (!edict) DrawTraits(page.Card(398f, Top + 146f, 600f, 170f, LM.Get("clanw_traits"), "tablet"), person, view);
        if (!edict && PersonTraitWindow.CanEdit(view))
            page.Button(LM.Get("trait_edit"), 998f - 11f - 64f, Top + 152f, 64f, 26f, () => PersonTraitWindow.Open(person), quiet: true, title: LM.Get("trait_edit"),
                body: LM.Get("trait_edit_tip"), size: 14f);
        if (!edict) DrawAmbition(page.Card(398f, Top + 324f, 600f, 100f, LM.Get("clan_tie_ambition"), "flag"), person);
        if (ennoble) return;
        DrawCareer(page.Card(0f, Top + 432f, 590f, 252f, LM.Get("clanw_career"), "hu", Count(person.personal_history?.Count)), person);
        DrawNearKin(page.Card(598f, Top + 432f, 400f, 252f, LM.Get("clan_profile_card_kin"), "phoenix"), person);
    }

    // ───────── 身份卡 ─────────
    private void DrawIdentityCard(Pane card, PersonalClanIdentity person, PersonView view)
    {
        const float face = 124f, left = face + 14f;
        float wide = card.W - left;
        card.Avatar(view, 0f, 2f, face, ShellPeople.Faction(view, Realm));
        string post = Post(person), peerage = ProfilePeerage(person, view);
        // 官身：地图上的人看实体的扩展数据；虚拟族人看并回人口时留下的精简官身；故人没有(看族谱快照)
        OfficeIdentity office = view.Body != null ? view.Body.GetOrCreate()?.officeIdentity
            : view.Alive ? PersonExtras.Get(person.actor_id)?.officeIdentity : null;
        string rank = ProfileRank(person, view.Body, office);
        float y = 0f;
        void Big(string text, float size, Color32 color, string title)
        {
            if (string.IsNullOrWhiteSpace(text) || text == Dash) return;
            card.Text(text, left, y, wide, size + 9f, color, size);
            card.Hit(left, y, wide, size + 9f, null, title, text);
            y += size + 9f;
        }
        Big(post, 20f, OnOffice(person) ? ShellColors.Gold : ShellColors.Text, LM.Get("clan_profile_post"));
        Big(peerage, 18f, ShellColors.Purple, LM.Get("clan_profile_peerage"));
        Big(rank, 15f, ShellColors.Text, LM.Get("clan_profile_rank"));
        Big(Life(person), 14f, ShellColors.Muted, person.name);

        const float tall = 34f;
        float at = face + 12f, foot = card.H - 2f * tall - 6f;
        card.Fill(0f, at - 4f, card.W, 2f, ShellColors.Rule);
        void Row(string icon, string label, string value, Color32 color, UnityEngine.Events.UnityAction action = null, string tip = null)
        {
            if (string.IsNullOrWhiteSpace(value) || value == Dash || at + 28f > foot - 4f) return;
            card.Line(0f, at, card.W, icon, label, value, color, tip ?? value, action);
            at += 30f;
        }
        Row("gentry", LM.Get("clanw_clan"), _sc == null ? LM.Get("clan_person_no_clan")
            : _sc.GetDisplayName() + " · " + string.Format(LM.Get("clan_generation"), GenerationOf(person)), ShellColors.Text,
            _sc == null ? null : () => Go(Page.Overview), _standing.text);
        string faction = ProfileFaction(person, view);
        Row("banners", LM.Get("clan_profile_faction"), faction ?? LM.Get("label_none"), faction != null ? ShellColors.Purple : ShellColors.Muted);
        ActorSex sex = view.Exists ? view.Sex : person.sex;
        string gender = sex == ActorSex.Male ? LM.Get("empirecraft_actor_gender_male")
            : sex == ActorSex.Female ? LM.Get("empirecraft_actor_gender_female") : null;
        string native = string.IsNullOrWhiteSpace(person.birthplace) ? null : string.Format(LM.Get("clan_profile_native"), person.birthplace);
        Row("houses", LM.Get("clanw_native"), string.Join(" · ", new[] { gender, native }.Where(part => !string.IsNullOrWhiteSpace(part))), ShellColors.Text);
        City city = view.Alive ? view.City : null;
        Row("city", LM.Get("clan_profile_kpi_city"), ProfilePlace(view, true), ShellColors.Cyan,
            city?.data == null || city.isRekt() ? null : () => MetaType.City.getAsset().selectAndInspect(city));
        string merit = ProfileMerit(person, view, office), performance = office != null ? Mathf.RoundToInt((float)office.TotalPerformance).ToString() : Dash;
        if (merit != Dash || performance != Dash) Row("seal", LM.Get("clan_profile_merit"), $"{merit} · {performance}", ShellColors.Text);
        Row("open_book", LM.Get("clan_profile_exam"), ExamName(person, view), ShellColors.Orange);

        // 没有实体的人：镜头与原版窗口到不了，灰着
        Actor body = view.Body;
        bool onMap = OnMapNow(body);
        float third = (card.W - 12f) / 3f;
        card.IconButton("compass", 0f, foot, third, tall, () => FollowUnit(body), LM.Get("clan_profile_follow"), enabled: onMap);
        card.IconButton("people", third + 6f, foot, third, tall, () => OpenUnit(body), LM.Get("clan_profile_open_unit"), enabled: onMap);
        card.IconButton("brush", 2f * (third + 6f), foot, third, tall, () => PeopleKit.Scheme(view), LM.Get("scheme_page"), enabled: PeopleKit.CanScheme(view));
        DrawEdictButtons(card, foot + tall + 6f, tall, person, view);
    }

    private static bool OnMapNow(Actor body) => body?.data != null && !body.isRekt() && body.isAlive();

    private static void OpenUnit(Actor body)
    {
        if (OnMapNow(body)) EmpireCraft.Scripts.GamePatches.UnitWindowRedirectPatch.OpenVanilla(body);
    }

    // 镜头跟随(同原版人物窗口的跟随：跟上这个人并关掉窗口)
    private static void FollowUnit(Actor body)
    {
        if (!OnMapNow(body) || World.world == null) return;
        World.world.followUnit(body);
        ScrollWindow.hideAllEvent();
    }

    // 页首的小标：在不在地图上(或已故)、名分(太子、世子、第几皇子、公主……见 RoyalStyle)、储君
    private static List<(string text, string hex)> ProfileTags(PersonalClanIdentity person, PersonView view)
    {
        var tags = new List<(string text, string hex)>
        {
            view.Body != null ? (LM.Get("clan_profile_on_map"), WideKit.Green)
                : view.Alive ? (LM.Get("clan_profile_virtual"), WideKit.Cyan) : (LM.Get("clan_person_dead"), WideKit.Muted)
        };
        // 储君按人认：没有实体的虚拟储君也标(见 KingdomExtension.IsHeir)
        Kingdom realm = view.Kingdom;
        string style = RoyalStyle.Of(person);
        if (style.Length > 0) tags.Add((style, WideKit.Gold));
        // 兼着东宫属官的(见 EasternPalace)
        string palace = EasternPalace.PostOf(view);
        if (palace.Length > 0) tags.Add((palace, WideKit.Gold));
        // 派驻藩国掌兵的(见 SubTianxia)
        string resident = SubTianxia.PostOf(view);
        if (resident.Length > 0) tags.Add((resident, WideKit.Gold));
        // 照继承顺序该他即位、还没正式定名分的另标；秘密立储的不露名。不是君主子女的(兄弟、旁支)照旧写"储君"
        if (realm?.data != null && !realm.isRekt() && realm.IsHeir(person) && RoyalStyle.HeirOf(person).Length == 0 &&
            !LateImperialSystem.SecretSuccession(realm))
            tags.Add((LM.Get(style.Length > 0 ? "clan_profile_heir_next" : "clan_profile_heir"), WideKit.Gold));
        return tags;
    }

    // 名字旁、世系行尾的特质格：名将名臣(按档位)、最高科名。宗族窗各页共用
    internal static List<string> BadgeTraits(PersonalClanIdentity person, PersonView view)
    {
        var traits = new List<string>();
        TalentRecord talent = person != null && person.actor_id > 0 ? FamousTalentSystem.OfActorId(person.actor_id) : null;
        if (talent != null && talent.rank != TalentRank.None) traits.Add(FamousTalentSystem.TraitOf(talent.kind, talent.rank));
        string exam = person != null ? ExamTrait(person, view) : null;
        if (exam != null) traits.Add(exam);
        return traits;
    }

    // 最高科名的特质编号(进士 > 贡士 > 举人)
    private static string ExamTrait(PersonalClanIdentity person, PersonView view)
    {
        foreach (string id in ExamTraits)
        {
            bool has = view.Body != null
                ? view.Body.hasTrait(id)
                : view.HasTrait(id) || (person.educationLevel ?? "").Contains("trait_" + id);
            if (has && AssetManager.traits?.get(id) != null) return id;
        }
        return null;
    }

    // 现在在哪座城(故人、城没了为空)；withKingdom 带上所属国
    private static string ProfilePlace(PersonView view, bool withKingdom)
    {
        if (!view.Alive) return null;
        City city = view.City;
        if (city?.data == null || city.isRekt()) return null;
        string name = city.GetCityName();
        if (!withKingdom) return name;
        Kingdom kingdom = view.Kingdom;
        return kingdom?.data != null && !kingdom.isRekt() ? $"{name}({kingdom.GetKingdomName()})" : name;
    }

    // ───────── 才具、特质、志向 ─────────
    private static void DrawTalents(Pane card, PersonView view)
    {
        bool known = view.Body != null || view.Record != null;
        int[] values = ProfileStats.Select(stat => known ? view.Stat(stat.key) : 0).ToArray();
        float max = Mathf.Max(30f, values.Max()), half = (card.W - 12f) / 2f;
        for (int i = 0; i < ProfileStats.Length; i++)
        {
            (string key, string icon, Color32 color) = ProfileStats[i];
            card.Meter(i % 2 * (half + 12f), 4f + i / 2 * 38f, half, icon, LM.Get("clan_profile_stat_" + key), known ? values[i] / max : 0f, color,
                known ? values[i].ToString() : Dash, 46f, 34f);
        }
    }

    // 名将名臣、科名排在前头，接着是原版特质
    private static void DrawTraits(Pane card, PersonalClanIdentity person, PersonView view)
    {
        List<string> traits = BadgeTraits(person, view);
        foreach (string id in view.Traits())
        {
            ActorTrait asset = string.IsNullOrEmpty(id) ? null : AssetManager.traits?.get(id);
            if (asset != null && asset.group_id != "EmpireExam" && !traits.Contains(id)) traits.Add(id);
        }
        if (traits.Count == 0) card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else card.Traits(traits, 0f, 4f, card.W, 50f, 2);
    }

    private static void DrawAmbition(Pane card, PersonalClanIdentity person)
    {
        if (string.IsNullOrEmpty(person.ambition))
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        bool failed = !person.ambition_done && !person.is_alive;
        card.Icon(person.ambition_done ? "flag" : failed ? "whiteflag" : "compass", 2f, (card.H - 36f) / 2f, 36f);
        card.Text(LM.Get("ambition_" + person.ambition), 48f, 0f, card.W - 150f, card.H, ShellColors.Text, 17f);
        string state = person.ambition_done ? LM.Get("clan_ambition_done") : failed ? LM.Get("clan_ambition_failed") : LM.Get("clanw_ambition_open");
        card.Text(state, card.W - 100f, 0f, 100f, card.H, person.ambition_done ? ShellColors.Green : failed ? ShellColors.Muted : ShellColors.Gold, 15f,
            TextAnchor.MiddleRight);
    }

    // ───────── 仕途、近亲 ─────────
    // 一条横轴，从出生到如今，最近几件大事各一格；点哪都去生平
    private void DrawCareer(Pane card, PersonalClanIdentity person)
    {
        List<PersonalHistoryRecord> all = (person.personal_history ?? new List<PersonalHistoryRecord>())
            .Where(record => record != null && !string.IsNullOrWhiteSpace(record.content)).OrderBy(record => record.timestamp).ToList();
        List<PersonalHistoryRecord> major = all.Where(record => record.major || MajorEvents.Contains(record.event_key ?? "")).ToList();
        List<PersonalHistoryRecord> shown = (major.Count >= CareerMarks ? major : all).ToList();
        shown = shown.Skip(Mathf.Max(0, shown.Count - CareerMarks)).ToList();
        if (shown.Count == 0)
        {
            card.Text(LM.Get("personal_history_empty"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float step = card.W / CareerMarks;
        card.Fill(0f, 62f, card.W, 4f, ShellColors.Rule);
        for (int i = 0; i < shown.Count; i++)
        {
            PersonalHistoryRecord record = shown[i];
            (string _, string icon) = PeopleKit.EventLook(record.event_key);
            float x = i * step, middle = x + step / 2f;
            string year = HistoryDateFormatter.GetYear(record.timestamp, record.date);
            card.Text(year, x, 0f, step, 22f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
            Pane spot = card.Cell(middle - 20f, 44f, 40f, 40f, i == shown.Count - 1);
            spot.Icon(icon, 6f, 6f);
            card.Text(PeopleKit.Fit(record.content, step - 8f, 13f, card.H - 94f), x + 4f, 92f, step - 8f, card.H - 94f, ShellColors.Text, 13f, TextAnchor.UpperCenter, true);
            card.Hit(x, 0f, step, card.H, () => Go(Page.Biography), year + " " + HistoryDateFormatter.GetMonthDay(record.timestamp, record.date), record.content);
        }
    }

    // 父、母、配偶，不足四格用子女补(长幼为序)；点人换成他
    private void DrawNearKin(Pane card, PersonalClanIdentity person)
    {
        var kin = new List<(ClanRelation relation, PersonalClanIdentity other)>
        {
            (ClanRelation.FAT, SpecificClanManager.getPerson(person.father)),
            (ClanRelation.MOM, SpecificClanManager.getPerson(person.mother)),
            (ClanRelation.LOV, person.hasLover() ? SpecificClanManager.getPerson(person.lover.identity) : null)
        };
        kin.RemoveAll(item => item.other == null);
        kin.AddRange(SpecificClanManager.getChildren(person).Select(item => (relation: item.Item1, other: item.Item2))
            .Where(item => item.other != null && kin.All(known => known.other.id != item.other.id))
            .OrderBy(item => Born(item.other)).ToList());
        if (kin.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float width = (card.W - 6f) / 2f, height = (card.H - 6f - 30f) / 2f;
        for (int i = 0; i < Mathf.Min(4, kin.Count); i++)
            KinCell(card, i % 2 * (width + 6f), i / 2 * (height + 6f), width, height, kin[i].relation, kin[i].other);
        card.Button(LM.Get("clanw_nav_relatives"), 0f, card.H - 26f, width, 26f, () => Go(Page.Relatives), quiet: true, size: 14f);
        card.Button(LM.Get("clan_page_tree"), width + 6f, card.H - 26f, width, 26f, () => Go(Page.Tree), quiet: true, size: 14f);
    }

    // ───────── 官爵 ─────────
    // 科名：进士 > 贡士 > 举人。地图上的人看实体特质；没有实体的看人物表记的特质，再看族谱记下的
    private static string ExamName(PersonalClanIdentity person, PersonView view)
    {
        foreach (string id in ExamTraits)
        {
            bool has = view.Body != null
                ? view.Body.hasTrait(id)
                : view.HasTrait(id) || (person.educationLevel ?? "").Contains("trait_" + id);
            if (!has) continue;
            ActorTrait asset = AssetManager.traits?.get(id);
            return asset != null ? PeopleKit.TraitName(id) : LM.Has("trait_" + id) ? LM.Get("trait_" + id) : id;
        }
        return null;
    }

    // 品级：地图上的人按政体文明显示(OfficialRankSystem)；没有实体的用族谱记下的称谓，再不然按官身的档写"几级"
    private static string ProfileRank(PersonalClanIdentity person, Actor body, OfficeIdentity office)
    {
        if (body != null)
        {
            OfficialRank rank = OfficialRankSystem.Of(body);
            return rank.Shown && !string.IsNullOrWhiteSpace(rank.Text) ? rank.Text : Dash;
        }
        if (!string.IsNullOrWhiteSpace(person.honoraryOfficial) && LM.Has(person.honoraryOfficial))
            return LM.Get(person.honoraryOfficial);
        if (office != null && office.honoraryOfficial >= 0 && office.honoraryOfficial < OfficialRankRules.Bottom)
            return string.Format(LM.Get("official_rank_fallback_format"), office.honoraryOfficial + 1);
        return Dash;
    }

    // 勋级(同原版人物窗口：只有用勋级的政体文明才显示)
    private static string ProfileMerit(PersonalClanIdentity person, PersonView view, OfficeIdentity office)
    {
        if (view.Body != null) return office != null && OfficialRankSystem.Of(view.Body).Merit ? MeritName(office) : Dash;
        if (office != null)
        {
            Kingdom kingdom = view.Kingdom;
            bool shows = kingdom == null || OfficialRankRules.ShowsMerit(OfficialRankSystem.Config, OfficialRankSystem.FormOf(kingdom),
                OfficialRankSystem.CivilizationOf(kingdom));
            return shows ? MeritName(office) : Dash;
        }
        // 故人：族谱记下的
        string recorded = !string.IsNullOrWhiteSpace(person.merit) && LM.Has(person.merit) ? LM.Get(person.merit) : null;
        return string.IsNullOrWhiteSpace(recorded) || recorded.Trim() == "-" ? Dash : recorded;
    }

    private static string MeritName(OfficeIdentity office)
    {
        string key = string.Join("_", "Huaxia", "meritlevel", office.peerageType, office.meritLevel);
        string text = LM.Has(key) ? LM.Get(key) : null;
        return string.IsNullOrWhiteSpace(text) || text.Trim() == "-" ? Dash : text;
    }

    // 爵位 · 封号：地图上的人照实体；故人照族谱快照；虚拟族人并回人口时交出了封爵，只剩王号
    private static string ProfilePeerage(PersonalClanIdentity person, PersonView view)
    {
        var parts = new List<string>();
        Actor body = view.Body;
        if (body != null)
        {
            if (body.HasPeerageToShow()) parts.Add(body.GetPeerageDisplayName());
            string title = body.HoldsTitleAsOfficial() ? null : (body.GetOwnedTitle() ?? new List<long>())
                .Select(id => ModClass.KINGDOM_TITLE_MANAGER?.get(id)?.data?.name)
                .FirstOrDefault(titleName => !string.IsNullOrWhiteSpace(titleName));
            if (title != null && !parts.Any(part => part != null && part.Contains(title))) parts.Add(title);
        }
        else if (!view.Alive)
        {
            string key = person.PeeragesLevel;
            if (!string.IsNullOrWhiteSpace(key) && !key.EndsWith(nameof(PeeragesLevel.peerages_6)))
                parts.Add(TranslateHelper.PeerageName(key));
            string title = person.ownedTitleNames?.FirstOrDefault(titleName => !string.IsNullOrWhiteSpace(titleName));
            if (title != null && !parts.Any(part => part != null && part.Contains(title))) parts.Add(title);
        }
        // 世家的世爵、以城为食邑的侯王(见 HeldPeerages)
        string house = GeneralSystems.Succession.HeldPeerages.NameOf(person);
        if (house.Length > 0 && !parts.Contains(house)) parts.Insert(0, house);
        if (!string.IsNullOrWhiteSpace(person.prince_title) && !parts.Any(part => part != null && part.Contains(person.prince_title)))
            parts.Add(person.prince_title);
        parts.Add(RoyalStyle.PrincessTitle(person));
        parts = parts.Where(part => !string.IsNullOrWhiteSpace(part)).Distinct().ToList();
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    // 派系：地图上的人照实体；故人照族谱快照；虚拟族人并回人口时离派
    private static string ProfileFaction(PersonalClanIdentity person, PersonView view)
    {
        if (view.Body != null)
        {
            string name = view.Body.GetFaction()?.Name;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        return !view.Alive && !string.IsNullOrWhiteSpace(person.factionName) ? person.factionName : null;
    }
}
