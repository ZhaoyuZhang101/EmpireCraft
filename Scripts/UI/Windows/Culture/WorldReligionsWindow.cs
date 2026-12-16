using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 天下诸教(参考稿 Tasks/ui-mockups/full/d12.png，主栏"文化与理念"组的按钮打开)：
//   左栏筛选(全部、有教廷、分出、有融合、按类型)；上面天下图各城着所奉之教的颜色、圣地插徽，右边饼图(信众/城/国三种算法)；
//   下面名目一片格子，点开宗教窗口；教首、圣地、对立教宗、教义几条都在悬停里
public class WorldReligionsWindow : ShellWindow<WorldReligionsWindow>
{
    private const int People = 0, Cities = 1, States = 2;

    private int _filter, _measure;
    private FaithType? _type;
    private Dictionary<Religion, ReligionDisplay.Stat> _stats = new();
    private float _worldPeople;
    private List<Religion> _all = new(), _shown = new();

    protected override void OnOpen()
    {
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    private bool Matches(Religion religion)
    {
        if (_type != null && ReligionFaith.Of(religion) != _type) return false;
        return _filter switch
        {
            1 => PapacySystem.HasSee(religion),
            2 => religion.GetOrCreate().ParentReligionId >= 0,
            3 => ReligionTenets.Absorbed(religion).Count > 0,
            _ => true
        };
    }

    private float Value(Religion religion) => _measure switch { Cities => _stats[religion].Cities, States => _stats[religion].States, _ => _stats[religion].People };

    protected override void DrawRail()
    {
        _stats = ReligionDisplay.Stats(out _worldPeople);
        _all = _stats.Keys.OrderByDescending(Value).ThenByDescending(religion => _stats[religion].People).ToList();
        _shown = _all.Where(Matches).ToList();
        RailNavItem Item(string id, string label, Sprite icon, int count, int filter, FaithType? type) => new()
        {
            Id = id, Label = label, Icon = icon, Count = count.ToString(), Open = () =>
            {
                _filter = filter;
                _type = type;
                Refresh();
            }
        };
        var items = new List<RailNavItem>
        {
            Item("f0", LM.Get("religion_filter_all"), ShellArt.Icon("temple"), _all.Count, 0, null),
            Item("f1", LM.Get("world_religions_hierarchy"), ShellArt.Icon("staff"), _all.Count(PapacySystem.HasSee), 1, null),
            Item("f2", LM.Get("religion_tip_children"), ShellArt.Icon("broken_chain"), _all.Count(religion => religion.GetOrCreate().ParentReligionId >= 0), 2, null),
            Item("f3", LM.Get("world_religions_syncretic"), ShellArt.Icon("ding"), _all.Count(religion => ReligionTenets.Absorbed(religion).Count > 0), 3, null)
        };
        items.AddRange(_all.GroupBy(ReligionFaith.Of).OrderByDescending(group => group.Count())
            .Select(group => Item("t" + group.Key, ReligionDisplay.FaithName(group.Key), ReligionBadge.OfType(group.Key), group.Count(), 0, group.Key)));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("temple"), Nation = ShellArt.DefaultNation, Name = LM.Get("WorldReligionsWindow Title"),
            Line = string.Format(LM.Get("world_religions_line"), _all.Count, _all.Sum(religion => _stats[religion].Cities))
        }, _type != null ? "t" + _type.Value : "f" + _filter, items);
    }

    protected override void DrawPage(Pane page)
    {
        if (_all.Count == 0)
        {
            page.Empty("temple", LM.Get("world_religions_none"));
            return;
        }
        (string, bool, UnityAction) Measure(string key, int measure) => (LM.Get(key), _measure == measure, () =>
        {
            _measure = measure;
            Refresh();
        });
        (Religion owner, ReligionExtension.ReligionEventData latest) = Latest();
        var facts = new List<(string, string, Color32, string)> { ("people", UIHelper.ShortCount(_all.Sum(religion => _stats[religion].People)), ShellColors.Text, LM.Get("world_religions_people")) };
        if (latest != null) facts.Insert(0, ("book", $"{owner.name} · {ReligionDisplay.KindName(latest.kind)}", ShellColors.Gold, $"{LM.Get("world_religions_latest")} · {latest.text}"));
        float top = RealmShell.Head(page, new[]
            { Measure("world_religions_measure_people", People), Measure("world_religions_measure_cities", Cities), Measure("world_religions_measure_states", States) }, facts.ToArray());

        const float upper = 478f, left = 626f;
        Pane map = page.Card(0f, top, left, upper, LM.Get("world_religions_map"), "title");
        var shown = new HashSet<Religion>(_shown);
        var holy = new Dictionary<City, Religion>();
        foreach (Religion religion in _shown)
            if (ReligionSphere.HolySite(religion) is City site && !holy.ContainsKey(site)) holy[site] = religion;
        ShellMap.Cities(map, 0f, 0f, map.W, map.H, "religions", World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.cities.Count > 0).ToList(),
            LM.Get("mini_map_zoom_hint"), city => city.hasReligion() && shown.Contains(city.religion) ? (Color32?)ReligionDisplay.MainColor(city.religion) : null,
            city => city.hasReligion() ? city.religion : "none", null, city => holy.TryGetValue(city, out Religion religion) ? ReligionBadge.Of(religion) : null,
            city => $"{city.kingdom?.GetKingdomName()} · {city.name}  {(city.hasReligion() ? city.religion.name : LM.Get("religion_tip_no_faith"))}",
            city =>
            {
                if (city.hasReligion()) ReligionInfoWindow.Open(city.religion);
            });
        DrawShares(page.Card(left + 8f, top, page.W - left - 8f, upper,
            LM.Get(_measure == Cities ? "world_religions_measure_cities" : _measure == States ? "world_religions_measure_states" : "world_religions_measure_people"),
            _measure == Cities ? "city" : _measure == States ? "banners" : "people"));
        DrawRoll(page.Card(0f, top + upper + 8f, page.W, page.H - top - upper - 8f, _type != null ? ReligionDisplay.FaithName(_type.Value) : LM.Get("world_religions_roll"), "list",
            _shown.Count.ToString()));
    }

    private void DrawShares(Pane card)
    {
        // 信众按天下总人口算，不信教的留灰
        float listed = _shown.Sum(Value), total = _measure == People ? Mathf.Max(listed, _worldPeople) : _all.Sum(Value);
        if (listed <= 0f)
        {
            card.Empty("temple", LM.Get("world_religions_filtered_none"));
            return;
        }
        const int most = 12;
        List<Religion> top = _shown.OrderByDescending(Value).Where(religion => Value(religion) > 0f).Take(most).ToList();
        var parts = top.Select(religion => (Value(religion), (Color32)ReligionDisplay.MainColor(religion), ReligionBadge.Of(religion))).ToList();
        float rest = total - top.Sum(Value);
        if (rest > 0.5f) parts.Add((rest, ShellColors.Blank, null));
        const float side = 212f, row = 32f;
        card.Pie(parts, (card.W - side) / 2f, 0f, 50, 24, ShellArt.Icon("temple"));
        Pane list = card.Scroll(0f, side + 12f, card.W, card.H - side - 12f, (top.Count + 1) / 2 * row, "religions:shares");
        float half = (list.W - 10f) / 2f;
        for (int i = 0; i < top.Count; i++)
        {
            Religion religion = top[i];
            float x = i % 2 * (half + 10f), y = i / 2 * row;
            list.Fill(x, y + 1f, 3f, 26f, ReligionDisplay.MainColor(religion));
            list.Picture(ReligionBadge.Of(religion), x + 8f, y, 28f, 28f);
            list.Text(religion.name, x + 41f, y, half - 86f, 28f, ShellColors.Text, 15f);
            list.Text($"{Value(religion) / total:P0}", x + half - 44f, y, 44f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            list.Hit(x, y, half, 28f, () => ReligionInfoWindow.Open(religion), religion.name, Detail(religion));
        }
    }

    private void DrawRoll(Pane card)
    {
        if (_shown.Count == 0)
        {
            card.Empty("temple", LM.Get("world_religions_filtered_none"));
            return;
        }
        const int columns = 4;
        const float tall = 64f, gap = 6f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (_shown.Count + columns - 1) / columns * (tall + gap) - gap, "religions:roll");
        float width = (list.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < _shown.Count; i++)
        {
            Religion religion = _shown[i];
            ReligionDisplay.Stat stat = _stats[religion];
            bool rift = PapacySystem.ActiveSchism(religion) != null;
            Pane cell = list.Cell(i % columns * (width + gap), i / columns * (tall + gap), width, tall);
            cell.Fill(2f, 2f, 5f, tall - 4f, ReligionDisplay.MainColor(religion));
            cell.Picture(ReligionBadge.Of(religion), 13f, (tall - 36f) / 2f, 36f, 36f);
            cell.Text(religion.name, 56f, 8f, width - 130f, 24f, ShellColors.Text);
            cell.Text(ReligionDisplay.Standing(religion).text, 56f, 32f, width - 130f, 22f, rift ? ShellColors.Red : ShellColors.Muted, 13f);
            cell.IconText(_measure == States ? "banners" : "city", (_measure == States ? stat.States : stat.Cities).ToString(), width - 72f, 18f, null, 16f, 38f);
            cell.Hit(0f, 0f, width, tall, () => ReligionInfoWindow.Open(religion), religion.name, Detail(religion));
        }
    }

    // 悬停：类型与圣地、教首、对立教宗、教义几条、城与信众与国与教权
    private string Detail(Religion religion)
    {
        ReligionDisplay.Stat stat = _stats[religion];
        // 圣地一个天下一处：教派随本宗，地方教会没有
        City holy = ReligionSphere.HolySite(religion);
        PersonView leader = PapacySystem.PopePerson(religion);
        var lines = new List<string>
        {
            string.Format(LM.Get("world_religions_caption"), ReligionDisplay.FaithName(religion),
                holy != null ? holy.GetCityName() : LM.Get(ReligionSphere.IsLocalChurch(religion) ? "label_none" : "papacy_see_lost")),
            leader.Exists ? $"{leader.Name} · {ReligionDisplay.HeadCaption(religion, leader)}" : JapanCourt.HighPriest(religion) is { Exists: true } tenno ? $"{tenno.Name} · {ReligionDisplay.HeadTitle(religion)}"
                : ReligionDisplay.HierarchyValue(religion)
        };
        var schism = PapacySystem.ActiveSchism(religion);
        if (schism != null)
            lines.Add(LM.Get("religion_row_antipope") + " " + string.Format(LM.Get("world_religions_antipope"), PapacySystem.AntipopeName(religion), schism.see_city_name,
                $"{PapacySystem.AntipopeShare(religion):P0}"));
        int absorbed = ReligionTenets.Absorbed(religion).Count;
        if (absorbed > 0) lines.Add(LM.Get("religion_card_tenets") + " " + string.Format(LM.Get("world_religions_tenets_value"), ReligionTenets.Innate(religion).Count, absorbed));
        lines.Add($"{LM.Get("world_religions_people")} {UIHelper.ShortCount(stat.People)} · {LM.Get("empire_list_metric_cities")} {stat.Cities} · {LM.Get("world_religions_states")} {stat.States}" +
                  (PapacySystem.HasSee(religion) ? $" · {LM.Get("papacy_authority")} {PapacySystem.Authority(religion):0}" : ""));
        return string.Join("\n", lines);
    }

    // 各宗教大事记里最新的一条
    private (Religion, ReligionExtension.ReligionEventData) Latest()
    {
        Religion owner = null;
        ReligionExtension.ReligionEventData latest = null;
        foreach (Religion religion in _all)
        {
            ReligionExtension.ReligionEventData last = ReligionChronicle.Events(religion).LastOrDefault();
            if (last == null || latest != null && last.at <= latest.at) continue;
            latest = last;
            owner = religion;
        }
        return (owner, latest);
    }
}
