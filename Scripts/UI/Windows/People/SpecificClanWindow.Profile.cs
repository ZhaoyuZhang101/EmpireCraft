using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 本人 · 概览(用户 2026-12-01 定，示意图 Tasks/ui-mockups/person-overview.png)：
//   人物卡(头像、姓名、小标：在地图上/族谱在世不在地图上/已故，储君、名将名臣、科名；生卒 · 性别 · 籍贯 · 现居；
//   右侧「原版人物窗口」「镜头跟随」只有地图上的人能点) → 主指标(名望(地图上的人带年入)、家资、所在、境况)
//   → 才干 | 官爵 → 至亲 | 恩怨与刑狱。
// 数据：地图上的人读实体；虚拟族人读人物表与族谱，官身读并回人口时留的精简官身(PersonExtras)；故人读人物表与族谱快照。
// 取不到的写"—"或"无"。没有宗族的人也走这一页(左栏只有本人一组)。
public partial class SpecificClanWindow
{
    private const string Dash = "—", ProfilePurple = "#C9A7E8", BarTrack = "#1B1E17";
    private const int ProfileTraitRows = 3, ProfileKinRows = 3;
    private const float ProfileTraitTile = 16f, ProfileTraitGap = 2f;
    // 四项才干：键(PersonView.Stat)与条色
    private static readonly (string key, string hex)[] ProfileStats =
    {
        ("stewardship", WideKit.Gold), ("warfare", WideKit.Red), ("diplomacy", WideKit.Cyan), ("intelligence", ProfilePurple)
    };
    // 科名由高到低(同 ClanSystem 记的 educationLevel)
    private static readonly string[] ExamTraits = { "jingshi", "gongshi", "juren" };

    // 宗族一组的页(没有宗族的人到不了)
    private static bool IsClanPage(Page page) => page is Page.Overview or Page.Members or Page.Branches or Page.Chronicle or Page.Dynasties;

    private void DrawProfile(AutoVertLayoutGroup page)
    {
        PersonalClanIdentity person = _identity;
        PersonView view = PersonView.Of(person);
        DrawProfileHead(page, person, view);
        DrawProfileKpis(page, person, view);

        float width = UIHelper.PageColumnWidth;
        var top = page.BeginColumns(PageWidth);
        bool known = view.Body != null || view.Record != null;
        DrawProfileTalents(top.BeginColumnCard(width, LM.Get("clan_profile_card_talent"), WideKit.Gold,
            view.Body != null ? LM.Get("clan_profile_source_body") : known ? LM.Get("clan_profile_source_record") : null,
            "ui/icons/iconStewardship", "ui/icons/iconKingdom"), view, known);
        DrawProfileOffice(top.BeginColumnCard(width, LM.Get("clan_profile_card_office"), WideKit.Gold,
            view.Virtual ? LM.Get("clan_profile_office_note_virtual") : null, "ui/icons/iconKings"), person, view);

        var bottom = page.BeginColumns(PageWidth);
        DrawProfileKin(bottom.BeginColumnCard(width, LM.Get("clan_profile_card_kin"), WideKit.Gold,
            LM.Get("clan_profile_kin_more"), "ui/icons/iconFamily"), person);
        DrawProfileJustice(bottom.BeginColumnCard(width, LM.Get("clan_profile_card_ties"), WideKit.Gold, null,
            "ui/icons/iconWorldLaws"), person);
    }

    // ───────── 人物卡 ─────────
    private void DrawProfileHead(AutoVertLayoutGroup page, PersonalClanIdentity person, PersonView view)
    {
        Actor body = view.Body;
        var card = page.BeginCard(PageWidth);
        float inner = PageWidth - 12f;
        const float avatar = 34f, height = 36f, gap = 5f;
        string openLabel = LM.Get("clan_profile_open_unit"), followLabel = LM.Get("clan_profile_follow");
        float actsWidth = Mathf.Ceil(Mathf.Max(UIHelper.EstimateTextWidth(openLabel, 6), UIHelper.EstimateTextWidth(followLabel, 6))) + 10f;
        var row = card.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, (int)gap, new RectOffset(0, 0, 0, 0));
        // 头像：地图上的人点了开原版人物窗口；没有实体的不跳(已经在他的概览页上)
        row.AddIdentityAvatar(person, () => OpenUnit(body), avatar);

        float textWidth = inner - avatar - actsWidth - gap * 2f;
        var lines = row.BeginVertGroup(new Vector2(textWidth, height), pSpacing: 2, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        var head = lines.BeginHoriGroup(new Vector2(textWidth, 15f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        string name = string.IsNullOrWhiteSpace(person.name) ? view.Name : person.name;
        float nameWidth = Mathf.Min(UIHelper.EstimateTextWidth(name ?? "", 11) + 4f, textWidth * 0.55f);
        var nameText = head.AddTextIntoHoriLayout((name ?? "?").ColorString(view.Alive ? WideKit.Gold : WideKit.Soft), true,
            TextAnchor.MiddleLeft, new Vector2(nameWidth, 15f));
        nameText.UseFixedFontSize(11, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(nameText);
        // 小标按要紧的先后放，放不下的跳过
        float room = textWidth - nameWidth;
        foreach ((string text, string hex) in ProfileTags(person, view))
        {
            float width = WideKit.TagWidth(text) + 3f;
            if (width > room) continue;
            room -= width;
            head.AddTag(text, hex);
        }
        // 名将名臣、科名用特质格(悬停出原版说明)，放在小标后面
        foreach (string trait in BadgeTraits(person, view))
        {
            float width = WideKit.InlineTraitTile + 3f;
            if (width > room) break;
            room -= width;
            head.AddTraitTile(trait, WideKit.InlineTraitTile);
        }
        var detail = lines.AddTextIntoVertLayout(ProfileLine(person, view).ColorString(WideKit.Soft), true, TextAnchor.MiddleLeft,
            new Vector2(textWidth, 10f));
        detail.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(detail);

        // 去处：只有地图上的人可点，没有实体的置灰
        bool onMap = body != null;
        var acts = row.BeginVertGroup(new Vector2(actsWidth, height), pSpacing: 3, pAlignment: TextAnchor.MiddleRight,
            pPadding: new RectOffset(0, 0, 0, 0));
        acts.BeginHoriGroup(new Vector2(actsWidth, 13f), TextAnchor.MiddleRight, 0, new RectOffset(0, 0, 0, 0))
            .AddPixelButton(openLabel, WideKit.ButtonTone.Plain, () => OpenUnit(body), onMap);
        acts.BeginHoriGroup(new Vector2(actsWidth, 13f), TextAnchor.MiddleRight, 0, new RectOffset(0, 0, 0, 0))
            .AddPixelButton(followLabel, WideKit.ButtonTone.Plain, () => FollowUnit(body), onMap);
    }

    private static bool OnMapNow(Actor body) => body?.data != null && !body.isRekt() && body.isAlive();

    private static void OpenUnit(Actor body)
    {
        if (OnMapNow(body)) UIHelper.actorClick(body);
    }

    // 镜头跟随(同原版人物窗口的跟随：跟上这个人并关掉窗口)
    private static void FollowUnit(Actor body)
    {
        if (!OnMapNow(body) || World.world == null) return;
        World.world.followUnit(body);
        ScrollWindow.hideAllEvent();
    }

    // 名字后的小标：在不在地图上(或已故)、储君、名将名臣、科名
    private static List<(string text, string hex)> ProfileTags(PersonalClanIdentity person, PersonView view)
    {
        var tags = new List<(string text, string hex)>();
        Actor body = view.Body;
        if (body != null) tags.Add((LM.Get("clan_profile_on_map"), WideKit.Green));
        else if (view.Alive) tags.Add((LM.Get("clan_profile_virtual"), WideKit.Cyan));
        else tags.Add((LM.Get("clan_person_dead"), WideKit.Muted));
        // 储君按人认：没有实体的虚拟储君也标(见 KingdomExtension.IsHeir)
        Kingdom realm = view.Kingdom;
        if (realm?.data != null && !realm.isRekt() && realm.IsHeir(person))
            tags.Add((LM.Get("clan_profile_heir"), WideKit.Gold));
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

    // 一行身份：生卒 · 性别 · 籍贯 · 现居某城(某国)
    private static string ProfileLine(PersonalClanIdentity person, PersonView view)
    {
        var parts = new List<string> { Life(person) };
        ActorSex sex = view.Exists ? view.Sex : person.sex;
        if (sex == ActorSex.Male) parts.Add(LM.Get("empirecraft_actor_gender_male"));
        else if (sex == ActorSex.Female) parts.Add(LM.Get("empirecraft_actor_gender_female"));
        if (!string.IsNullOrWhiteSpace(person.birthplace))
            parts.Add(string.Format(LM.Get("clan_profile_native"), person.birthplace));
        string where = ProfilePlace(view, true);
        if (where != null) parts.Add(string.Format(LM.Get("clan_profile_lives"), where));
        return string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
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

    // ───────── 主指标 ─────────
    private void DrawProfileKpis(AutoVertLayoutGroup page, PersonalClanIdentity person, PersonView view)
    {
        Actor body = view.Body;
        // 名望：地图上的人带身份年入(RenownSystem.Income)；虚拟族人按并回人口时的名望逐年衰减；故人是人物表记下的
        string renownLabel = body != null ? string.Format(LM.Get("clan_profile_kpi_renown_income"), RenownSystem.Income(body))
            : view.Alive ? LM.Get("clan_profile_kpi_renown_decay") : LM.Get("clan_profile_kpi_renown");
        bool recorded = view.Alive || view.Record != null;
        string city = ProfilePlace(view, false);
        (string state, string stateHex) = !view.Alive ? (LM.Get("clan_person_dead"), WideKit.Muted)
            : EmpireLawSystem.IsImprisoned(person) ? (LM.Get("law_person_imprisoned_tag"), WideKit.Orange)
            : view.OnOffice ? (LM.Get("clan_profile_state_office"), WideKit.Gold)
            : (LM.Get("clan_profile_state_idle"), WideKit.Soft);
        page.AddKpiRow(PageWidth,
            (renownLabel, recorded ? view.Renown.ToString() : Dash, WideKit.Gold),
            (LM.Get("clan_profile_kpi_money"), recorded ? UIHelper.ShortCount(view.Money) : Dash, WideKit.Green),
            (LM.Get("clan_profile_kpi_city"), city ?? Dash, city != null ? WideKit.Cyan : WideKit.Muted),
            (LM.Get("clan_profile_kpi_state"), state, stateHex));
    }

    // ───────── 才干 ─────────
    private static void DrawProfileTalents(AutoVertLayoutGroup card, PersonView view, bool known)
    {
        float width = UIHelper.PageColumnWidth;
        int[] values = ProfileStats.Select(stat => known ? view.Stat(stat.key) : 0).ToArray();
        float max = Mathf.Max(30f, values.Max());
        string[] labels = ProfileStats.Select(stat => LM.Get("clan_profile_stat_" + stat.key)).ToArray();
        // 名称按最长的定宽，数值留 18，其余给条(AddBarRow：内宽 = 卡宽 - 12，行内左右边距 3、间距 3)
        float labelWidth = Mathf.Clamp(labels.Max(label => UIHelper.EstimateTextWidth(label, 7)) + 2f, 20f, 50f);
        float barWidth = width - 12f - 12f - labelWidth - 18f;
        for (int i = 0; i < ProfileStats.Length; i++)
        {
            string hex = ProfileStats[i].hex;
            // index 取奇数：不垫隔行底，条子更清楚
            card.AddBarRow(width, i * 2 + 1, labels[i], known ? values[i] / max : 0f, known ? values[i].ToString() : Dash,
                known ? hex : WideKit.Muted, hex, BarTrack, null, labelWidth, barWidth);
        }

        // 特质：原版特质格(图标、悬停说明照原版人物窗口；没有实体的照人物表的特质)，科名另在小标和官爵里写。一行摆满换行，至多三行
        var traits = new List<string>();
        foreach (string id in view.Traits())
        {
            ActorTrait asset = string.IsNullOrEmpty(id) ? null : AssetManager.traits?.get(id);
            if (asset == null || asset.group_id == "EmpireExam" || traits.Contains(id)) continue;
            traits.Add(id);
        }
        float inner = width - 12f;
        int perRow = Mathf.Max(1, Mathf.FloorToInt((inner + ProfileTraitGap) / (ProfileTraitTile + ProfileTraitGap)));
        for (int i = 0; i < traits.Count && i < perRow * ProfileTraitRows; i += perRow)
        {
            var line = card.BeginHoriGroup(new Vector2(inner, ProfileTraitTile + 2f), TextAnchor.MiddleLeft, (int)ProfileTraitGap,
                new RectOffset(0, 0, 1, 1));
            for (int j = i; j < i + perRow && j < traits.Count; j++) line.AddTraitTile(traits[j], ProfileTraitTile);
        }
    }

    private static string TraitName(ActorTrait asset)
    {
        string key = asset?.getLocaleID();
        if (string.IsNullOrEmpty(key)) key = "trait_" + asset?.id;
        return LM.Has(key) ? LM.Get(key) : null;
    }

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
            return (asset != null ? TraitName(asset) : null) ?? (LM.Has("trait_" + id) ? LM.Get("trait_" + id) : id);
        }
        return null;
    }

    // ───────── 官爵 ─────────
    private void DrawProfileOffice(AutoVertLayoutGroup card, PersonalClanIdentity person, PersonView view)
    {
        float width = UIHelper.PageColumnWidth;
        Actor body = view.Body;
        // 官身：地图上的人看实体的扩展数据；虚拟族人看并回人口时留下的精简官身；故人没有(看族谱快照)
        OfficeIdentity office = body != null ? body.GetOrCreate()?.officeIdentity
            : view.Alive ? PersonExtras.Get(person.actor_id)?.officeIdentity : null;
        int index = 0;
        card.AddValueRow(width, index++, LM.Get("clan_profile_post"), Post(person), OnOffice(person) ? WideKit.Gold : WideKit.Muted);
        string rank = ProfileRank(person, body, office);
        card.AddValueRow(width, index++, LM.Get("clan_profile_rank"), rank, rank == Dash ? WideKit.Muted : WideKit.Value);
        string merit = ProfileMerit(person, view, office);
        string performance = office != null ? Mathf.RoundToInt((float)office.TotalPerformance).ToString() : Dash;
        card.AddValueRow(width, index++, LM.Get("clan_profile_merit"), $"{merit} · {performance}",
            merit == Dash && performance == Dash ? WideKit.Muted : WideKit.Soft);
        string exam = ExamName(person, view);
        card.AddValueRow(width, index++, LM.Get("clan_profile_exam"), exam ?? Dash, exam != null ? WideKit.Orange : WideKit.Muted);
        string peerage = ProfilePeerage(person, view);
        card.AddValueRow(width, index++, LM.Get("clan_profile_peerage"), peerage ?? LM.Get("label_none"),
            peerage != null ? WideKit.Gold : WideKit.Muted);
        string faction = ProfileFaction(person, view);
        card.AddValueRow(width, index, LM.Get("clan_profile_faction"), faction ?? LM.Get("label_none"),
            faction != null ? ProfilePurple : WideKit.Muted);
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
            if (body.GetPeeragesLevel() != PeeragesLevel.peerages_6 || body.HasTitle()) parts.Add(body.GetPeerageDisplayName());
            string title = (body.GetOwnedTitle() ?? new List<long>())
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

    // ───────── 至亲 ─────────
    // 父、母、配偶，不足三行用子女补(长幼为序)；点人换成他，点卡去亲属页
    private void DrawProfileKin(AutoVertLayoutGroup card, PersonalClanIdentity person)
    {
        float width = UIHelper.PageColumnWidth;
        var kin = new List<(ClanRelation relation, PersonalClanIdentity other)>
        {
            (ClanRelation.FAT, SpecificClanManager.getPerson(person.father)),
            (ClanRelation.MOM, SpecificClanManager.getPerson(person.mother)),
            (ClanRelation.LOV, person.hasLover() ? SpecificClanManager.getPerson(person.lover.identity) : null)
        };
        kin.RemoveAll(item => item.other == null);
        if (kin.Count < ProfileKinRows)
            kin.AddRange(SpecificClanManager.getChildren(person)
                .Select(item => (relation: item.Item1, other: item.Item2))
                .Where(item => item.other != null && kin.All(known => known.other.id != item.other.id))
                .OrderBy(item => Born(item.other)).Take(ProfileKinRows - kin.Count).ToList());
        if (kin.Count == 0) card.AddParagraph(width, LM.Get("label_none"), 7, WideKit.Muted);
        int index = 0;
        foreach ((ClanRelation relation, PersonalClanIdentity other) in kin.Take(ProfileKinRows))
            KinRow(card, width, index++, relation, other);
        UIHelper.MakeClickable(card.gameObject, () => Go(Page.Relatives));
    }

    // 至亲一行：头像 + 称谓·姓名 | 官职；整行点了换成这个人
    private void KinRow(AutoVertLayoutGroup card, float cardWidth, int index, ClanRelation relation, PersonalClanIdentity other)
    {
        float inner = cardWidth - 12f;
        const float height = 26f, avatar = 24f;
        var row = card.BeginHoriGroup(new Vector2(inner, height), TextAnchor.MiddleLeft, 3, new RectOffset(2, 2, 0, 0));
        if (index % 2 == 0) UIHelper.AddInsetBackground(row, new Vector2(inner, height));
        UnityAction focus = () => Focus(other);
        row.AddIdentityAvatar(other, focus, avatar);
        string post = Post(other);
        float postWidth = Mathf.Min(UIHelper.EstimateTextWidth(post, 6) + 2f, (inner - avatar - 10f) * 0.45f);
        float nameWidth = Mathf.Max(10f, inner - 4f - avatar - postWidth - 6f);
        string tag = RelationTag(relation, other);
        string text = (string.IsNullOrEmpty(tag) ? "" : tag.ColorString(WideKit.Muted) + " ") +
                      (other.name ?? "?").ColorString(other.is_alive ? WideKit.Value : WideKit.Soft);
        var name = row.AddTextIntoHoriLayout(text, true, TextAnchor.MiddleLeft, new Vector2(nameWidth, 12f));
        name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        var postText = row.AddTextIntoHoriLayout(post.ColorString(OnOffice(other) ? WideKit.Gold : WideKit.Muted), true,
            TextAnchor.MiddleRight, new Vector2(postWidth, 12f));
        postText.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(postText);
        UIHelper.MakeClickable(row.gameObject, focus);
    }

    // ───────── 恩怨与刑狱 ─────────
    // 宿敌(点了换成他)、志向、前科(点了去生平列传看刑狱)、在押
    private void DrawProfileJustice(AutoVertLayoutGroup card, PersonalClanIdentity person)
    {
        float width = UIHelper.PageColumnWidth;
        int index = 0;
        List<(PersonalTie tie, PersonalClanIdentity other)> rivals = (person.ties ?? new List<PersonalTie>())
            .Where(tie => tie != null && tie.kind == PersonalTieSystem.Rival)
            .Select(tie => (tie, other: SpecificClanManager.getPerson(tie.other)))
            .Where(item => item.other != null).ToList();
        if (rivals.Count > 0)
        {
            (PersonalTie tie, PersonalClanIdentity rival) = rivals[0];
            string value = rival.name + (string.IsNullOrEmpty(tie.cause) ? "" : $"({LM.Get("tie_cause_" + tie.cause)})");
            if (rivals.Count > 1) value += $" +{rivals.Count - 1}";
            card.AddValueRow(width, index++, LM.Get("clan_tie_rival"), value, WideKit.Red, () => Focus(rival));
        }
        else card.AddValueRow(width, index++, LM.Get("clan_tie_rival"), Dash, WideKit.Muted);

        if (string.IsNullOrEmpty(person.ambition))
            card.AddValueRow(width, index++, LM.Get("clan_tie_ambition"), Dash, WideKit.Muted);
        else
            card.AddValueRow(width, index++, LM.Get("clan_tie_ambition"),
                LM.Get("ambition_" + person.ambition) + (person.ambition_done ? " · " + LM.Get("clan_ambition_done")
                    : person.is_alive ? "" : " · " + LM.Get("clan_ambition_failed")),
                person.ambition_done ? WideKit.Green : person.is_alive ? WideKit.Gold : WideKit.Muted);

        int convictions = EmpireLawSystem.GetConvictions(person).Count;
        card.AddValueRow(width, index++, LM.Get("clan_profile_convictions"),
            convictions > 0 ? string.Format(LM.Get("clan_profile_conviction_count"), convictions) : LM.Get("label_none"),
            convictions > 0 ? WideKit.Orange : WideKit.Muted, convictions > 0 ? () => Go(Page.Biography) : null);

        LawImprisonment prison = person.is_alive && EmpireLawSystem.IsImprisoned(person) ? person.law_imprisonment : null;
        card.AddValueRow(width, index, LM.Get("law_person_imprisoned_tag"),
            prison != null ? string.Format(LM.Get("clan_profile_prison_years"), Math.Max(1, prison.years - Date.getYearsSince(prison.since)))
                : LM.Get("clan_profile_no"),
            prison != null ? WideKit.Orange : WideKit.Muted, prison != null ? () => Go(Page.Biography) : null);
    }
}
