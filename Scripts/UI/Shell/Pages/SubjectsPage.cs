using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 属国：朝贡国、封建附庸(陪臣缩进一层)、傀儡与属地、周室诸侯，本国自己有宗主的也列出。
// 左边藩属图(名分、岁贡两种上色)与名单，右边选中的一国：恭顺、控制、离心，与能对它做的事(见 DiplomacyActions 的宗属一组)
public sealed class SubjectsPage : RealmListPage
{
    private enum Bond { Overlord, Puppet, Colony, Zhou, Tributary, Vassal }

    private sealed class Subject
    {
        public Kingdom Kingdom;
        public Bond Bond;
        public long Tribute;
        public string Detail;
        public int Depth;
    }

    private const float Left = 586f, MapHeight = 372f, Row = 45f;

    // 对属国能做的事，做不到的灰着、缘由在悬停里
    private static readonly (string key, string icon)[] Deeds =
    {
        ("diplomacy_act_opinion_up", "token"), ("diplomacy_act_marry", "wine"), ("diplomacy_act_rotate_governor", "hu"),
        ("diplomacy_act_nationalize", "seal"), ("diplomacy_act_end_tribute", "envoy"), ("diplomacy_act_release_vassal", "broken_chain"),
        ("diplomacy_act_free_colony", "whiteflag"), ("diplomacy_act_vassalize", "chain")
    };

    private string _failed;

    public SubjectsPage(Action redraw, Action<PersonView> scheme) : base(redraw, scheme)
    {
    }

    private static (string key, string icon, Color32 color) Style(Bond bond) => bond switch
    {
        Bond.Overlord => ("empire_overlord", "crown", ShellColors.Hex(0xA5432F)),
        Bond.Puppet => ("dependency_kind_puppet", "staff", ShellColors.Hex(0xA25468)),
        Bond.Colony => ("diplomacy_role_colony", "sailboat", ShellColors.Hex(0x6D4A7C)),
        Bond.Zhou => ("zhou_vassal_states", "ding", ShellColors.Hex(0x8A6238)),
        Bond.Tributary => ("diplomacy_role_tributary", "envoy", ShellColors.Hex(0xB08A3E)),
        _ => ("empire_feudal_vassals", "chain", ShellColors.Hex(0x4A7F86))
    };

    // 朝贡年贡估计(与 StartToTaken 同口径：户数的一半；财政下实缴受国库限制，这里是名义值)
    private static long TributeEstimate(Kingdom k) => (CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Households(k) : k.units?.Count ?? 0) / 2;

    private List<Subject> Subjects()
    {
        var result = new List<Subject>();
        var listed = new HashSet<Kingdom>();
        void Add(Kingdom kingdom, Bond bond, long tribute, string detail, int depth = 0)
        {
            if (PageBits.Alive(kingdom) && listed.Add(kingdom)) result.Add(new Subject { Kingdom = kingdom, Bond = bond, Tribute = tribute, Detail = detail, Depth = depth });
        }
        // 陪臣缩进；层级上限与 FeudalVassalService 的三层一致
        void AddVassal(Kingdom vassal, int depth)
        {
            if (!PageBits.Alive(vassal) || depth > 2) return;
            long tribute = FeudalVassalService.YearlyTribute(vassal);
            Add(vassal, Bond.Vassal, tribute, string.Format(LM.Get("dependency_vassal_value"),
                Math.Min(3, Math.Max(1, vassal.GetOrCreate().feudal_vassal_level)), MoneyDisplay.Format(tribute)), depth);
            foreach (Kingdom sub in FeudalVassalService.GetDirectVassals(vassal)) AddVassal(sub, depth + 1);
        }
        static string ColonyKind(Kingdom colony) => LM.Get("kov_colony_kind_" + (ColonySystem.Of(colony)?.kind ?? ColonyState.Governorate));

        // 本国自己是傀儡、属地的，最上面写宗主
        if ((PuppetStateSystem.Master(Core) ?? ColonySystem.MetropoleOf(Core)) is { } overlord)
            Add(overlord, Bond.Overlord, 0L, PuppetStateSystem.IsPuppet(Core) ? string.Format(LM.Get("dependency_overlord_puppet"), PuppetStateSystem.Years(Core)) : ColonyKind(Core));
        // 称藩的，写所奉的朝廷
        else if (VassalCourt.LordOf(Core)?.CoreKingdom is { } lord && lord != Core)
            Add(lord, Bond.Overlord, 0L, string.Format(LM.Get("dependency_tribute_value"), MoneyDisplay.Format(TributeEstimate(Core))));
        foreach (Kingdom puppet in PuppetStateSystem.PuppetsOf(Core).Where(PageBits.Alive).OrderByDescending(kingdom => kingdom.countCities()))
            Add(puppet, Bond.Puppet, 0L, string.Format(LM.Get("dependency_overlord_puppet"), PuppetStateSystem.Years(puppet)));
        foreach (Kingdom colony in ColonySystem.ColoniesOf(Core).Where(PageBits.Alive).OrderByDescending(kingdom => kingdom.countCities()))
            Add(colony, Bond.Colony, 0L, ColonyKind(colony));
        // 春秋战国：周室诸侯(战国时已离开帝国、仍奉王室)，按国力排
        if (ZhouEraSystem.Era(Empire) >= ZhouEraSystem.Spring)
            foreach (Kingdom state in ZhouEraSystem.Vassals(Empire).OrderByDescending(ZhouEraSystem.Power))
                Add(state, Bond.Zhou, 0L, EmpireSummaryPage.ZhouRank(state) + (ZhouEraSystem.IsKing(state) ? " · " + LM.Get("zhou_tag_king") : "") +
                                          (ZhouEraSystem.IsReformed(state) ? " · " + LM.Get("zhou_tag_reform") : ""));
        foreach (Kingdom tributary in World.world.kingdoms.list.Where(kingdom => PageBits.Alive(kingdom) && kingdom.GetTakenAllianceEmpire() == Empire).OrderByDescending(TributeEstimate))
            Add(tributary, Bond.Tributary, TributeEstimate(tributary), string.Format(LM.Get("dependency_tribute_value"), MoneyDisplay.Format(TributeEstimate(tributary))));
        foreach (Kingdom vassal in FeudalVassalService.GetDirectVassals(Core)) AddVassal(vassal, 0);
        return result;
    }

    protected override void Draw(Pane page)
    {
        List<Subject> all = Subjects();
        List<Bond> kinds = all.Select(item => item.Bond).Distinct().OrderBy(bond => bond).ToList();
        Filter = Mathf.Clamp(Filter, 0, kinds.Count);
        var chips = new List<(string, bool, UnityAction)> { (LM.Get("religion_filter_all"), Filter == 0, () => Sift(0)) };
        for (int i = 0; i < kinds.Count; i++)
        {
            int filter = i + 1;
            chips.Add((LM.Get(Style(kinds[i]).key), Filter == filter, () => Sift(filter)));
        }
        // 岁贡合计只数直接交给本朝的(陪臣的贡交给它的主君)
        long total = all.Where(item => item.Depth == 0).Sum(item => item.Tribute), best = Math.Max(1L, all.Select(item => item.Tribute).DefaultIfEmpty(0L).Max());
        float top = RealmShell.Head(page, chips.ToArray(),
            ("envoy", all.Count(item => item.Bond != Bond.Overlord).ToString(), ShellColors.Text, LM.Get("empire_dependencies")),
            ("ingots", MoneyDisplay.Format(total), ShellColors.Gold, string.Format(LM.Get("dependency_chip_total"), MoneyDisplay.Format(total))));
        if (all.Count == 0)
        {
            Pane none = page.Card(0f, top, page.W, page.H - top, LM.Get("dependency_map"), "envoy");
            none.Empty("envoy", LM.Get("dependency_empty"));
            none.Text(LM.Get("dependency_empty_hint"), 0f, none.H / 2f + 46f, none.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        bool byTribute = Mode == 1;
        List<Subject> items = all.Where(item => Filter == 0 || item.Bond == kinds[Filter - 1]).ToList();
        if (byTribute) items = items.OrderByDescending(item => item.Tribute).ToList();
        List<Kingdom> shown = items.Select(item => item.Kingdom).ToList();
        Dictionary<Kingdom, Subject> known = all.ToDictionary(item => item.Kingdom);
        Subject current = items[Chosen(shown)];
        float y = top + MapHeight + 8f, height = page.H - y;
        int size = Mathf.Max(1, Mathf.FloorToInt((height - 50f) / (Row + 5f)));

        Pane map = page.Card(0f, top, Left, MapHeight, LM.Get("dependency_map"), "compass");
        page.Choice(Left - 10f, top + 6f, (LM.Get("dependency_map_bond"), !byTribute, () => Shade(0)), (LM.Get("dependency_map_by_tribute"), byTribute, () => Shade(1)));
        var ours = new HashSet<Kingdom>(Empire.kingdoms_list.Where(PageBits.Alive)) { Core };
        string Named(string key, Color32 color) => ("■" + LM.Get(key)).ColorString(ShellColors.Tag(ShellColors.Shade(color, 1.35f)));
        string legend = Named("dependency_map_self", RealmMiniMap.OwnGold) + "  " + (byTribute ? Named("dependency_map_tribute", ShellColors.Cyan)
            : string.Join("  ", kinds.Select(bond => Named(Style(bond).key, Style(bond).color))));
        var focus = new HashSet<Kingdom>(ours.Concat(known.Keys));
        Map(map, "empire:subjects:" + Empire.id, focus, legend,
            kingdom => known.TryGetValue(kingdom, out Subject item) ? byTribute ? Tint(ShellColors.Cyan, item.Tribute / (float)best) : Style(item.Bond).color
                : ours.Contains(kingdom) ? RealmMiniMap.OwnGold : null,
            current.Kingdom, new HashSet<Kingdom>(known.Keys) { Core },
            kingdom => known.TryGetValue(kingdom, out Subject item) ? $"{kingdom.GetKingdomFullName()}  {LM.Get(Style(item.Bond).key)} · {item.Detail}"
                : ours.Contains(kingdom) ? Empire.GetEmpireName() : kingdom.GetKingdomFullName(),
            kingdom =>
            {
                if (shown.Contains(kingdom)) Pick(kingdom, shown, size);
                else if (!known.ContainsKey(kingdom)) KingdomOverviewWindow.Open(kingdom);
            });

        Pane list = page.Card(0f, y, Left, height, LM.Get("treasury_roster"), "list");
        int pages = Mathf.Max(1, Mathf.CeilToInt(items.Count / (float)size));
        At = Mathf.Clamp(At, 0, pages - 1);
        page.Pager(Left - 11f, y + 7f, At, pages, turn =>
        {
            At = turn;
            Redraw();
        });
        for (int i = 0; i < size && At * size + i < items.Count; i++)
        {
            Subject item = items[At * size + i];
            (string key, string icon, Color32 color) = Style(item.Bond);
            float indent = byTribute ? 0f : item.Depth * 18f;
            Pane row = list.Cell(indent, i * (Row + 5f), list.W - indent, Row, item == current);
            row.Fill(2f, 2f, 3f, Row - 4f, color);
            row.Flag(item.Kingdom, 11f, 7f, 44f);
            row.Text(item.Kingdom.GetKingdomName(), 64f, 0f, 96f, Row);
            row.Icon(icon, 164f, 8f);
            row.Text(LM.Get(key), 196f, 0f, 76f, Row, ShellColors.Shade(color, 1.5f), 14f);
            int opinion = Opinion(item.Kingdom);
            float bar = row.W - 276f - 92f;
            row.Bar(276f, 18f, bar, 9f, ((Mathf.Clamp(opinion, -100, 100) + 100f) / 200f, opinion >= 20 ? ShellColors.For : opinion <= -20 ? ShellColors.Against : ShellColors.Hex(0xB08A3E)));
            row.Text(item.Tribute > 0L ? MoneyDisplay.Format(item.Tribute) : "—", row.W - 84f, 0f, 76f, Row, item.Tribute > 0L ? ShellColors.Gold : ShellColors.Muted, 16f, TextAnchor.MiddleRight);
            string wars = Wars(item.Kingdom);
            row.Hit(0f, 0f, row.W, Row, () => Pick(item.Kingdom, shown, size), item.Kingdom.GetKingdomFullName(),
                $"{item.Detail}\n{LM.Get("diplomacy_group_opinion")} {opinion}" + (wars == null ? "" : "\n" + wars));
        }
        DrawCurrent(page, Left + 8f, top, page.W - Left - 8f, page.H - top, current);
    }

    private void DrawCurrent(Pane page, float x, float y, float width, float height, Subject subject)
    {
        Kingdom kingdom = subject.Kingdom;
        (string key, string icon, Color32 color) = Style(subject.Bond);
        Pane card = page.Card(x, y, width, height, kingdom.GetKingdomName(), icon, LM.Get(key), true);
        float at = Identity(card, kingdom, subject.Detail, ShellColors.Shade(color, 1.5f)), half = (card.W - 6f) / 2f;
        card.Stat(0f, at, half, 56f, "city", LM.Get("kov_kpi_cities"), kingdom.countCities().ToString());
        card.Stat(half + 6f, at, half, 56f, "helmet", LM.Get("kov_kpi_army"), UIHelper.ShortCount(kingdom.countTotalWarriors()));
        card.Stat(0f, at + 62f, half, 56f, "people", LM.Get("kov_kpi_population"), UIHelper.ShortCount(kingdom.getPopulationPeople()));
        card.Stat(half + 6f, at + 62f, half, 56f, "ingots", LM.Get("dependency_map_by_tribute"), subject.Tribute > 0L ? MoneyDisplay.Format(subject.Tribute) : "—", ShellColors.Gold);
        at += 128f;
        at = Feeling(card, at, kingdom, LM.Get("diplomacy_group_opinion"));
        void Meter(string mark, string label, float share, Color32 tone, string value, string tip = null)
        {
            card.Meter(0f, at, card.W, mark, label, share, tone, value, 76f, 44f, tip);
            at += 33f;
        }
        if (subject.Bond == Bond.Vassal)
        {
            var data = kingdom.GetOrCreate();
            int level = Mathf.Clamp(data.feudal_vassal_level, 1, 3);
            Meter("chain", LM.Get("subject_control"), level / 3f, ShellColors.Hex(0x4A7F86), level + "/3", subject.Detail);
            (string mood, string hex) = VassalLoyalty.MoodText(kingdom);
            if (mood != null)
            {
                float grudge = VassalLoyalty.Grudge(kingdom);
                Meter("broken_chain", LM.Get("empire_member_wavering"), grudge / 100f, PageBits.WorryBar(grudge), $"{grudge:0}", mood.ColorString(hex));
            }
            float chance = FeudalVassalService.AnnexChance(Core, kingdom);
            if (subject.Depth == 0 && FeudalVassalService.CanAnnex(Core, kingdom)) Meter("banners", LM.Get("subject_annex"), chance, ShellColors.For, $"{chance:P0}");
        }
        else if (ColonySystem.Of(kingdom) is { } colony && subject.Bond == Bond.Colony)
        {
            Meter("broken_chain", LM.Get("kov_colony_autonomy"), colony.autonomy / 100f, PageBits.WorryBar(colony.autonomy), $"{colony.autonomy:0}");
            card.Line(0f, at, card.W, "calendar", LM.Get("kov_colony_kind"), $"{subject.Detail}{(colony.founded_at < 0d ? "" : " · " + PageBits.Ago(colony.founded_at))}");
            at += 33f;
        }
        else if (subject.Bond == Bond.Zhou) Meter("crown", LM.Get("kov_kpi_power"), ZhouEraSystem.Power(kingdom) / (float)Mathf.Max(1, ZhouEraSystem.Power(Core) + ZhouEraSystem.Power(kingdom)),
            ShellColors.Gold, UIHelper.ShortCount(ZhouEraSystem.Power(kingdom)));
        string wars = Wars(kingdom);
        if (wars != null)
        {
            card.IconText("swords", wars.Replace("\n", " "), 0f, at, ShellColors.Red, 14f, card.W - 34f);
            at += 33f;
        }

        // 能做的事：两行小格，眼下做不到的灰着；下面国情、谋划、外交三个去处
        var deeds = new List<(DiplomacyActions.Action action, string icon, string failed)>();
        foreach ((string name, string mark) in Deeds)
        {
            DiplomacyActions.Action action = DiplomacyActions.Groups.SelectMany(group => group.actions).FirstOrDefault(item => item.key == name);
            if (action != null) deeds.Add((action, mark, DiplomacyActions.Check(action, Core, kingdom)));
        }
        deeds = deeds.OrderBy(item => item.failed != null).Take(6).ToList();
        float wide = (card.W - 12f) / 3f, tall = 60f, below = card.H - 2f * tall - 6f - 42f;
        if (_failed != null && at + 24f <= below) card.Text(LM.Get(_failed), 0f, below - 26f, card.W, 22f, ShellColors.Orange, 14f);
        _failed = null;
        for (int i = 0; i < deeds.Count; i++)
        {
            (DiplomacyActions.Action action, string mark, string failed) = deeds[i];
            Pane tile = card.Cell(i % 3 * (wide + 6f), below + i / 3 * (tall + 6f), wide, tall);
            tile.Icon(mark, (wide - 28f) / 2f, 6f, 28f, failed != null);
            tile.Text(LM.Get(action.key), 2f, 35f, wide - 4f, 20f, failed == null ? ShellColors.Text : ShellColors.Locked, 13f, TextAnchor.MiddleCenter);
            tile.Hit(0f, 0f, wide, tall, failed != null ? null : () =>
            {
                _failed = DiplomacyActions.Do(action, Core, kingdom, WarGoal.夺城);
                Redraw();
            }, LM.Get(action.key), LM.Get(action.key + "_desc") + (failed == null ? "" : "\n" + LM.Get(failed).ColorString(ShellColors.Tag(ShellColors.Orange))));
        }
        PersonView ruler = kingdom.RulerPerson();
        card.Button(LM.Get("kov_page"), 0f, card.H - 34f, wide, 32f, () => KingdomOverviewWindow.Open(kingdom));
        card.Button(LM.Get("scheme_page"), wide + 6f, card.H - 34f, wide, 32f, () => Scheme(ruler), true, ruler.Alive);
        card.Button(LM.Get("empire_diplomacy"), 2f * (wide + 6f), card.H - 34f, wide, 32f, () => DiplomacyWindow.Open(Core, kingdom), true);
    }
}
