using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 生平与记事(参考稿 c02)：
//   · 生平：左边编年(按年分组，页首图标签按类筛；涉及别人的那条点了换成他，帝国大事那条右边的书打开史书) | 右边列传(BiographySystem.Compose)与功业；
//   · 记事：别人生平里提到此人的记录，新的在上，点了换成记录的主人。
public partial class SpecificClanWindow
{
    // 生平只看哪一类(见 PeopleKit.EventLook)；空 = 全部
    private string _annalsGroup;
    // 列传看史官写的(见 ScribeDesk)还是自动成文的
    private bool _scribed;
    private readonly ScribeDesk _desk = new();
    private static readonly (string group, string key)[] AnnalsGroups =
    {
        ("hu", "clanw_ev_office"), ("swords", "clanw_ev_war"), ("phoenix", "clanw_ev_family"), ("imperial_seal", "clanw_ev_peerage"),
        ("open_book", "clanw_ev_study"), ("chain", "clanw_ev_crime")
    };

    private void SetAnnalsGroup(string group)
    {
        _annalsGroup = _annalsGroup == group ? null : group;
        Pane.ForgetScroll("clan_annals");
        Refresh();
    }

    private void DrawBiography(Pane page)
    {
        PersonalClanIdentity person = _identity;
        person.BackfillCurrentEraNameHistory();
        person.BackfillChildBirthHistoryNames();
        // 连同在位时国史里的大事(见 LifeChronicle)
        List<PersonalHistoryRecord> all = LifeChronicle.Of(person);
        RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get("clan_chronicle_all"), _annalsGroup == null, () => SetAnnalsGroup(null)) },
            ("calendar", Life(person), ShellColors.Text, person.name), ("tablet", all.Count.ToString(), ShellColors.Muted,
                string.Format(LM.Get("clan_annals_count"), all.Count, all.Count(record => record.major))));
        float at = Pane.TextWidth(LM.Get("clan_chronicle_all"), 15f) + 31f;
        foreach ((string group, string key) in AnnalsGroups)
            at += page.IconChip(group, at, 0f, _annalsGroup == group, () => SetAnnalsGroup(group), LM.Get(key)) + 5f;

        List<PersonalHistoryRecord> records = _annalsGroup == null ? all
            : all.Where(record => PeopleKit.EventLook(record.event_key).group == _annalsGroup).ToList();
        Pane card = page.Card(0f, Top, _scribed ? 400f : 606f, BodyH, LM.Get("clan_card_annals"), "tablet", records.Count.ToString());
        if (records.Count == 0) card.Empty("tablet", LM.Get("personal_history_empty"));
        else
        {
            List<IGrouping<string, PersonalHistoryRecord>> years = records.GroupBy(record => HistoryDateFormatter.GetYear(record.timestamp, record.date)).ToList();
            Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, years.Count * PeopleKit.YearStep + records.Count * PeopleKit.TimeStep, "clan_annals");
            float y = 0f;
            foreach (IGrouping<string, PersonalHistoryRecord> year in years)
            {
                list.YearMark(y, list.W, year.Key);
                y += PeopleKit.YearStep;
                foreach (PersonalHistoryRecord record in year)
                {
                    string content = record.content ?? "";
                    if (!string.IsNullOrWhiteSpace(record.kingdom_name)) content += " · " + record.kingdom_name;
                    UnityAction history = HistoryAction(record), other = PersonAction(record);
                    list.TimeRow(y, list.W, HistoryDateFormatter.GetMonthDay(record.timestamp, record.date),
                        ShellArt.Icon(PeopleKit.EventLook(record.event_key).icon), content, record.major ? ShellColors.Text : ShellColors.Muted,
                        other ?? history, extra: other != null ? history : null, extraTip: LM.Get("clanw_open_history"));
                    y += PeopleKit.TimeStep;
                }
            }
        }

        if (_scribed)
        {
            DrawScribed(page, person, all.Count);
            return;
        }
        // 列传：长短不一，最多占到功业卡之上
        const float right = 614f, deedsHeight = 258f;
        float width = page.W - right;
        Pane story = page.Card(right, Top, width, BodyH - deedsHeight - Gap, LM.Get("biography_heading"), "calligraphy");
        string biography = BiographySystem.Compose(person);
        float chips = LifeChips(story);
        if (string.IsNullOrEmpty(biography)) story.Empty("calligraphy", LM.Get("personal_history_empty"));
        else
        {
            // 自动成文的列传也能成书
            Book kept = LibrarySystem.About(ScribeSources.KeyOf(person));
            if (chips + 112f <= story.W)
                story.Button(LM.Get(kept == null ? "scribe_publish" : "library_open_book"), story.W - 104f, 0f, 104f, 30f, () =>
                {
                    if (kept != null) CultureBooksWindow.Read(kept.id);
                    else if (ScribeSources.Publish(person, false) == null) WorldTip.showNow(LM.Get("scribe_publish_failed"), false, "top", 3f);
                    else Refresh();
                }, true, true, LM.Get("scribe_publish"), LM.Get("scribe_publish_tip"), 15f);
            float tall = ShellText.HeightOf(biography, story.W - 10f, 16f);
            Pane text = story.Scroll(0f, 38f, story.W + 6f, story.H - 38f, tall, "clan_biography");
            text.Paragraph(0f, 0f, story.W - 10f, biography, ShellColors.Text, 16f);
        }
        DrawDeeds(page.Card(right, Top + BodyH - deedsHeight, width, deedsHeight, LM.Get("clanw_deeds"), "seal"), person);
    }

    // 「原传 | AI 立传」，返回占的宽
    private float LifeChips(Pane pane) => pane.Chips(0f, 0f, (LM.Get("scribe_life_plain"), !_scribed, () => Scribe(false)), (LM.Get("scribe_life_ai"), _scribed, () => Scribe(true)));

    private void Scribe(bool on)
    {
        if (_scribed == on) return;
        _scribed = on;
        Refresh();
    }

    // 史官立传(参考稿 w02)：年谱收窄，右边整块是史官的案头
    private void DrawScribed(Pane page, PersonalClanIdentity person, int facts)
    {
        const float left = 408f;
        string key = ScribeSources.KeyOf(person);
        Pane card = page.WholeCard(left, Top, page.W - left, BodyH, LM.Get("biography_heading"), "brush", null, true);
        if (ScribeArchive.Get(key) != null) ScribeDesk.Mark(card, card.W - Pane.CardPadX, 8f);
        Pane body = card.Sub(Pane.CardPadX, 45f, card.W - 2f * Pane.CardPadX, BodyH - 45f - Pane.CardPadY, "Desk");
        LifeChips(body);
        // 写好了的文体钮在上头(底下摆不开)，没写过的在底下
        if (ScribeArchive.Get(key) != null)
        {
            float wide = ScribeDesk.Styles.Sum(style => Pane.TextWidth(ScribeDesk.StyleName(style), 15f) + 31f) - 5f;
            ScribeDesk.StyleChips(body, body.W - wide, 0f, Refresh);
        }
        _desk.Key = key;
        _desk.Title = ScribeSources.LifeTitle(person);
        _desk.Facts = facts;
        _desk.Source = () => ScribeSources.Of(person);
        _desk.Publish = () => ScribeSources.Publish(person, true);
        _desk.Subject = key;
        _desk.Culture = ScribeSources.CultureOf(person, PersonView.Of(person).Kingdom);
        _desk.Fallback = LM.Get("scribe_unset_life");
        _desk.Redraw = Refresh;
        _desk.Draw(body, 38f);
    }

    // 功业：几个数一格一格摆，名将名臣占最底下一条
    private void DrawDeeds(Pane card, PersonalClanIdentity person)
    {
        PersonView view = _view;
        bool known = view.Alive || view.Record != null;
        OfficeIdentity office = view.Body != null ? view.Body.GetOrCreate()?.officeIdentity : view.Alive ? PersonExtras.Get(person.actor_id)?.officeIdentity : null;
        TalentRecord talent = person.actor_id > 0 ? FamousTalentSystem.OfActorId(person.actor_id) : null;
        int crimes = EmpireLawSystem.GetConvictions(person).Count, children = ChildrenOf(person).Count();
        float half = (card.W - 6f) / 2f;
        const float tall = 48f, step = 54f;
        card.Stat(0f, 0f, half, tall, "temple", LM.Get("clan_profile_kpi_renown"), known ? view.Renown.ToString() : Dash, ShellColors.Gold);
        card.Stat(half + 6f, 0f, half, tall, "money_bag", LM.Get("clan_profile_kpi_money"), known ? UIHelper.ShortCount(view.Money) : Dash, ShellColors.Green);
        card.Stat(0f, step, half, tall, "seal", LM.Get("clan_profile_merit"), ProfileMerit(person, view, office) + " · " +
            (office != null ? Mathf.RoundToInt((float)office.TotalPerformance).ToString() : Dash), ShellColors.Text);
        card.Stat(half + 6f, step, half, tall, "phoenix", LM.Get("clanw_children"), children.ToString(), ShellColors.Text, action: () => Go(Page.Relatives));
        card.Stat(0f, 2f * step, half, tall, "chain", LM.Get("clan_profile_convictions"), crimes.ToString(),
            crimes > 0 ? ShellColors.Orange : ShellColors.Muted, action: () => Go(Page.Justice));
        string title = talent == null ? null : FamousTalentSystem.TitleText(talent);
        if (string.IsNullOrEmpty(title) && talent != null) title = FamousTalentSystem.RankName(talent.rank);
        card.Stat(half + 6f, 2f * step, half, tall, "flag", talent == null ? LM.Get("clanw_talent") : FamousTalentSystem.KindName(talent.kind), title ?? Dash,
            talent == null ? ShellColors.Muted : PeopleKit.Tone(FamousTalentSystem.RankHex(talent.rank)), talent == null ? null : FamousTalentSystem.EffectLine(talent),
            talent == null ? null : () => ScrollWindow.showWindow(nameof(FamousTalentWindow)));
        card.Traits(BadgeTraits(person, view), 0f, 3f * step, card.W, 38f, 1);
    }

    // 编年一条涉及别人：点了换成他
    private UnityAction PersonAction(PersonalHistoryRecord record)
    {
        PersonalClanIdentity related = record.related_personal_identity_id > 0
            ? SpecificClanManager.getPerson(record.related_personal_identity_id)
            : record.related_actor_id > 0 ? World.world.units.get(record.related_actor_id)?.GetPersonalIdentity() : null;
        return related != null && related != _identity && related._specificClan != null ? () => Focus(related) : null;
    }

    // 编年一条是帝国大事：打开帝国史书
    private static UnityAction HistoryAction(PersonalHistoryRecord record)
    {
        Empire empire = record.empire_id > 0 ? ModClass.EMPIRE_MANAGER.get(record.empire_id) : null;
        if (empire?.data == null || empire.IsArchived()) return null;
        EmpireCraftHistory history = empire.data.currentHistory ?? empire.data.history?.LastOrDefault();
        if (history == null) return null;
        return () => EmpireHistoryWindow.Open(empire, history);
    }

    private void DrawRelated(Pane page)
    {
        _identity.BackfillRelatedHistoryRecords();
        List<PersonalHistoryRecord> records = (_identity.related_history_records ?? new List<PersonalHistoryRecord>())
            .Where(record => record != null).OrderByDescending(record => record.timestamp).ToList();
        Pane card = page.Card(0f, 0f, page.W, page.H, LM.Get("clan_page_related"), "list", string.Format(LM.Get("clan_chronicle_count"), records.Count));
        if (records.Count == 0)
        {
            card.Empty("list", LM.Get("related_history_empty"));
            return;
        }
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, records.Count * PeopleKit.TimeStep, "clan_related");
        for (int i = 0; i < records.Count; i++)
        {
            PersonalHistoryRecord record = records[i];
            PersonalClanIdentity owner = record.owner_personal_identity_id > 0 ? SpecificClanManager.getPerson(record.owner_personal_identity_id) : null;
            string ownerName = string.IsNullOrWhiteSpace(owner?.name) ? LM.Get("related_history_owner_unknown") : owner.name;
            string date = HistoryDateFormatter.GetYear(record.timestamp, record.date) + " " + HistoryDateFormatter.GetMonthDay(record.timestamp, record.date);
            list.TimeRow(i * PeopleKit.TimeStep, list.W, date, ShellArt.Icon(PeopleKit.EventLook(record.event_key).icon),
                string.Format(LM.Get("clan_chronicle_person"), ownerName, record.content ?? ""), ShellColors.Text,
                owner == null ? null : () => Focus(owner, Page.Biography), dateWidth: 150f);
        }
    }
}
