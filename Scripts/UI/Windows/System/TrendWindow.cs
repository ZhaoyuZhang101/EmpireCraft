using System;
using System.Collections.Generic;
using System.Linq;
using db;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 走势窗口(参考稿 Tasks/ui-mockups/trend-window.png)：接管原版的图表对比(chart_comparer，见 TrendRedirectPatch)。
//   左栏 → 换类别：天下、王国、城市、同盟、宗族、文化、宗教、语言、族群
//   中间 → 一张折线图，至多三者并看同一项指标；移上去读那一年的数，点一下把读数线钉住；底下三格是已选的三者
//   右边 → 指标格子(原版给这一类记了哪些就列哪些)、候选名单(点一行加进来或拿掉)
// 数是原版按年记下的历史(db.DBGetter)，这里只读出来画，不另记账；原版关了历史记录(Config.disable_db)就只有眼下这一个点。
public class TrendWindow : ShellWindow<TrendWindow>
{
    private const float Side = 326f, Slot = 58f;
    private const int Most = 3;

    private sealed class Kind
    {
        public string Id, Icon, Type;
        public Func<IEnumerable<NanoObject>> Items;
        public Func<NanoObject, string> Name;
        public Func<NanoObject, float> Size;
    }

    private sealed class Row
    {
        public long Year;
        public Dictionary<string, long> Values;
    }

    private static IEnumerable<T> Live<T>(List<T> list) where T : NanoObject => (list ?? new List<T>()).Where(item => item != null && !item.isRekt());

    private static readonly Kind[] All =
    {
        new() { Id = "trend_world", Icon = "compass", Type = "world" },
        new()
        {
            Id = "registry_kingdoms", Icon = "banners", Type = "kingdom",
            Items = () => Live(World.world?.kingdoms?.list).Where(kingdom => kingdom.data != null && !kingdom.isNeutral()),
            Name = item => ((Kingdom)item).GetKingdomName(), Size = item => ((Kingdom)item).getPopulationPeople()
        },
        new()
        {
            Id = "registry_cities", Icon = "city", Type = "city",
            Items = () => (World.world?.cities ?? Enumerable.Empty<City>()).Where(city => city?.data != null && !city.isRekt()),
            Name = item => ((City)item).GetCityName(), Size = item => ((City)item).getPopulationPeople()
        },
        new()
        {
            Id = "registry_alliances", Icon = "chain", Type = "alliance", Items = () => Live(World.world?.alliances?.list),
            Name = item => ((Alliance)item).data?.name, Size = item => ((Alliance)item).countPopulation()
        },
        new()
        {
            Id = "registry_clans", Icon = "gentry", Type = "clan", Items = () => Live(World.world?.clans?.list),
            Name = item => ((Clan)item).data?.name, Size = item => ((Clan)item).countUnits()
        },
        new()
        {
            Id = "registry_cultures", Icon = "open_book", Type = "culture", Items = () => Live(World.world?.cultures?.list),
            Name = item => ((Culture)item).data?.name, Size = item => ((Culture)item).countUnits()
        },
        new()
        {
            Id = "registry_religions", Icon = "temple", Type = "religion", Items = () => Live(World.world?.religions?.list),
            Name = item => ((Religion)item).data?.name, Size = item => ((Religion)item).countUnits()
        },
        new()
        {
            Id = "registry_languages", Icon = "brush", Type = "language", Items = () => Live(World.world?.languages?.list),
            Name = item => ((Language)item).data?.name, Size = item => ((Language)item).countUnits()
        },
        new()
        {
            Id = "registry_subspecies", Icon = "people", Type = "subspecies", Items = () => Live(World.world?.subspecies?.list),
            Name = item => ((Subspecies)item).data?.name, Size = item => ((Subspecies)item).countUnits()
        }
    };

    private static readonly Color32[] Tones = { ShellColors.Gold, ShellColors.Cyan, ShellColors.Red };

    private static string _pendingKind = "registry_kingdoms";
    private static List<long> _pendingPicks;
    // 读出来的历史：类别|编号|间隔 → 各年的数。开窗口时清掉重读
    private static readonly Dictionary<string, List<Row>> Loaded = new();
    private static List<NanoObject> _items;
    private static string _itemsOf;
    private static bool _warned;

    private string _kind = "registry_kingdoms", _metric = "", _word = "";
    private int _scale = 2, _metricPage, _listPage;
    private long _pin = long.MinValue;
    private List<long> _picks = new();

    // 原版「图表对比」带着选好的几个对象进来(Config.selected_objects_graph)：照着选；没有就进上次那一类
    public static bool Open()
    {
        var chosen = new List<NanoObject>();
        for (int i = 0; i < Most; i++)
            if (Config.selected_objects_graph[i] is NanoObject item && !item.isRekt()) chosen.Add(item);
        Kind kind = chosen.Count == 0 ? null : All.FirstOrDefault(found => found.Type == chosen[0].getType());
        if (kind != null)
        {
            _pendingKind = kind.Id;
            _pendingPicks = chosen.Where(item => item.getType() == kind.Type).Select(item => item.getID()).Distinct().ToList();
        }
        ScrollWindow.showWindow(nameof(TrendWindow));
        return true;
    }

    protected override void OnOpen()
    {
        Loaded.Clear();
        _items = null;
        if (_kind != _pendingKind || _pendingPicks != null)
        {
            _kind = _pendingKind;
            _picks = _pendingPicks ?? new List<long>();
            _metricPage = _listPage = 0;
            _word = "";
            _pin = long.MinValue;
        }
        _pendingPicks = null;
    }

    private Kind Current => All.FirstOrDefault(item => item.Id == _kind) ?? All[1];

    // ───────── 取数 ─────────
    private static List<NanoObject> Items(Kind kind)
    {
        if (kind.Items == null) return new List<NanoObject>();
        if (_items == null || _itemsOf != kind.Id)
        {
            _items = kind.Items().OrderByDescending(kind.Size).ToList();
            _itemsOf = kind.Id;
        }
        return _items;
    }

    private static List<GraphTimeAsset> Scales() => (AssetManager.graph_time_library?.list ?? new List<GraphTimeAsset>()).Take(5).ToList();

    private static List<HistoryDataAsset> Metrics(Kind kind)
    {
        try
        {
            return AssetManager.history_meta_data_library.get(kind.Type).categories.Where(asset => asset != null).ToList();
        }
        catch (Exception)
        {
            return new List<HistoryDataAsset>();
        }
    }

    // 一个对象在这个间隔下各年的数，末尾补上眼下这一笔(原版的图也这样补)
    private static List<Row> Load(Kind kind, NanoObject item, HistoryInterval interval)
    {
        long id = item?.getID() ?? 1L;
        string key = kind.Type + "|" + id + "|" + (int)interval;
        if (Loaded.TryGetValue(key, out List<Row> rows)) return rows;
        Loaded[key] = rows = new List<Row>();
        try
        {
            HistoryMetaDataAsset meta = AssetManager.history_meta_data_library.get(kind.Type);
            // 历史表的类型在 db.tables 程序集里，工程和手机版加载器都不直接引用它：眼下这一笔、读库都走反射
            object now = (typeof(HistoryMetaDataAsset).GetField("collector")?.GetValue(meta) as Delegate)?.DynamicInvoke(item);
            if (now == null) return rows;
            long year = Date.getCurrentYear();
            SetMember(now, "timestamp", year);
            if (Config.disable_db)
            {
                // 历史记录关着：只有眼下这一笔
                var only = new Dictionary<string, long> { ["timestamp"] = year };
                foreach (HistoryDataAsset asset in meta.categories.Where(asset => asset != null))
                    if (GetMember(now, asset.id) is object value) only[asset.id] = Convert.ToInt64(value);
                rows.Add(new Row { Year = year, Values = only });
                return rows;
            }
            using var data = new CategoryData();
            GetData ??= typeof(DBGetter).GetMethods().FirstOrDefault(method => method.Name == "getData" && method.GetParameters().Length == 5);
            GetData?.Invoke(null, new[] { data, id, kind.Type, interval, now });
            for (LinkedListNode<Dictionary<string, long>> node = data.Last; node != null; node = node.Previous)
                if (node.Value.TryGetValue("timestamp", out long at)) rows.Add(new Row { Year = at, Values = new Dictionary<string, long>(node.Value) });
            rows.Reverse();
        }
        catch (Exception exception)
        {
            if (!_warned) LogService.LogWarning($"[EmpireCraft][走势] 读历史失败: {exception.Message}");
            _warned = true;
        }
        return rows;
    }

    private static global::System.Reflection.MethodInfo GetData;

    private static object GetMember(object target, string name)
    {
        Type type = target.GetType();
        return type.GetProperty(name) is { } property ? property.GetValue(target) : type.GetField(name)?.GetValue(target);
    }

    private static void SetMember(object target, string name, long value)
    {
        Type type = target.GetType();
        if (type.GetProperty(name) is { } property) property.SetValue(target, Convert.ChangeType(value, Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType));
        else if (type.GetField(name) is { } field) field.SetValue(target, Convert.ChangeType(value, Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType));
    }

    // 到某一年为止最后记下的数
    private static long? At(List<Row> rows, string metric, long year)
    {
        long? found = null;
        foreach (Row row in rows)
        {
            if (row.Year > year) break;
            if (row.Values.TryGetValue(metric, out long value)) found = value;
        }
        return found;
    }

    private static string Short(float value) => UIHelper.ShortCount(value);

    private static string NameOf(HistoryDataAsset asset) => asset == null ? "" : LM.Get(asset.getLocaleID());

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        var head = new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("tablet"), Nation = ShellArt.DefaultNation, Name = LM.Get("TrendWindow Title"), Line = LM.Get("trend_hint"),
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), (UnityAction)(() => TrendRedirectPatch.OpenVanilla()), null)
            }
        };
        Shell.DrawRail(head, _kind, All.Select(kind =>
        {
            int count = kind.Items?.Invoke().Count() ?? 0;
            return new RailNavItem { Id = kind.Id, Label = LM.Get(kind.Id), Icon = ShellArt.Icon(kind.Icon), Open = () => Go(kind.Id), Count = count > 0 ? count.ToString() : null };
        }));
    }

    private void Go(string kind)
    {
        if (kind == _kind) return;
        _pendingKind = _kind = kind;
        _picks = new List<long>();
        _metricPage = _listPage = 0;
        _word = "";
        _pin = long.MinValue;
        _items = null;
        Refresh();
    }

    // ───────── 页面 ─────────
    protected override void DrawPage(Pane page)
    {
        Kind kind = Current;
        List<GraphTimeAsset> scales = Scales();
        _scale = Mathf.Clamp(_scale, 0, Mathf.Max(0, scales.Count - 1));
        GraphTimeAsset scale = scales.Count == 0 ? null : scales[_scale];
        List<HistoryDataAsset> metrics = Metrics(kind);
        HistoryDataAsset metric = metrics.FirstOrDefault(asset => asset.id == _metric) ?? metrics.FirstOrDefault(asset => asset.id == "population") ?? metrics.FirstOrDefault();
        _metric = metric?.id ?? "";

        // 已选的：对象还在的留着；一个都没有就先放上最大的三个
        List<NanoObject> items = Items(kind);
        bool world = kind.Items == null;
        List<NanoObject> picks = _picks.Select(id => items.FirstOrDefault(item => item.getID() == id)).Where(item => item != null).Take(Most).ToList();
        if (!world && picks.Count == 0) picks = items.Take(Most).ToList();
        _picks = picks.Select(item => item.getID()).ToList();
        var lines = new List<(NanoObject item, string name, List<Row> rows, Color32 tone)>();
        HistoryInterval interval = scale?.interval ?? HistoryInterval.Yearly1;
        if (world) lines.Add((null, LM.Get("trend_world"), Load(kind, null, interval), Tones[0]));
        else
            for (int i = 0; i < picks.Count; i++) lines.Add((picks[i], kind.Name(picks[i]) ?? "", Load(kind, picks[i], interval), Tones[i]));

        long last = Date.getCurrentYear(), first = last - (scale?.max_time_frame ?? 10);
        (string, bool, UnityAction)[] chips = scales.Select((asset, index) => (string.Format(LM.Get("trend_years"), asset.max_time_frame), index == _scale, (UnityAction)(() =>
        {
            _scale = index;
            _pin = long.MinValue;
            Refresh();
        }))).ToArray();
        float top = RealmShell.Head(page, chips, (kind.Icon, NameOf(metric), ShellColors.Gold, LM.Get(kind.Id)));

        float wide = page.W - Side - 8f, tall = page.H - top, low = world ? 0f : Slot + 8f;
        Pane card = page.Card(0f, top, wide, tall - low, NameOf(metric), metric == null ? null : SpriteTextureLoader.getSprite(metric.path_icon),
            string.Format(LM.Get("trend_span"), first, last));
        if (metric == null || lines.Count == 0) card.Empty(kind.Icon, LM.Get("label_none"));
        else DrawChart(card, lines, metric, first, last);
        if (!world) DrawSlots(page, top + tall - Slot, wide, lines, metric, first, last);

        float grid = world ? tall : 300f;
        DrawMetrics(page.Card(page.W - Side, top, Side, grid, LM.Get("trend_metrics"), "list"), metrics, metric);
        if (!world) DrawList(page.Card(page.W - Side, top + grid + 8f, Side, tall - grid - 8f, LM.Get(kind.Id), kind.Icon), kind, items);
    }

    // 纵轴取整到 1、2、5 开头的数
    private static float Ceil(float value)
    {
        if (value <= 4f) return 4f;
        float unit = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(value)));
        foreach (float step in new[] { 1f, 2f, 4f, 5f, 8f, 10f })
            if (value <= step * unit) return step * unit;
        return 10f * unit;
    }

    private void DrawChart(Pane card, List<(NanoObject item, string name, List<Row> rows, Color32 tone)> lines, HistoryDataAsset metric, long first, long last)
    {
        const float left = 54f, right = 10f, head = 10f, foot = 24f, read = 26f;
        float height = card.H - read, plotW = card.W - left - right, plotH = height - head - foot;
        long span = Math.Max(1L, last - first);
        // 画进图里的点：窗口里的各年，加上窗口左边缘接上的那一笔
        var series = lines.Select(line =>
        {
            var points = new List<(long year, long value)>();
            if (At(line.rows, metric.id, first) is long start) points.Add((first, start));
            foreach (Row row in line.rows)
                if (row.Year > first && row.Year <= last && row.Values.TryGetValue(metric.id, out long value)) points.Add((row.Year, value));
            return points;
        }).ToList();
        float most = Ceil(Mathf.Max(1f, series.SelectMany(points => points).Select(point => (float)point.value).DefaultIfEmpty(1f).Max()));

        var canvas = new SceneCanvas(card.W, height, new Color32(23, 24, 15, 255));
        float X(long year) => (left + plotW * (year - first) / span) / 2f;
        float Y(float value) => (head + plotH * (1f - Mathf.Clamp01(value / most))) / 2f;
        Color32 rule = new(58, 62, 50, 255);
        for (int i = 0; i <= 4; i++) canvas.Across(Mathf.RoundToInt(left / 2f), Mathf.RoundToInt((left + plotW) / 2f), Mathf.RoundToInt(Y(most * i / 4f)), rule);
        for (int index = 0; index < series.Count; index++)
        {
            List<(long year, long value)> points = series[index];
            for (int pass = 0; pass < 2; pass++)
            {
                Color32 tone = pass == 0 ? SceneCanvas.Ink : lines[index].tone;
                int thick = pass == 0 ? 4 : 2;
                if (points.Count == 1) canvas.Box(Mathf.RoundToInt(X(points[0].year)) - thick, Mathf.RoundToInt(Y(points[0].value)) - thick,
                    Mathf.RoundToInt(X(points[0].year)) + thick, Mathf.RoundToInt(Y(points[0].value)) + thick, tone);
                for (int i = 1; i < points.Count; i++) canvas.Line(X(points[i - 1].year), Y(points[i - 1].value), X(points[i].year), Y(points[i].value), tone, thick);
            }
        }
        long pin = _pin < first || _pin > last ? long.MinValue : _pin;
        if (pin != long.MinValue)
        {
            canvas.Dashes(X(pin), head / 2f, X(pin), (head + plotH) / 2f, new Color32(255, 239, 196, 255));
            for (int index = 0; index < lines.Count; index++)
                if (At(lines[index].rows, metric.id, pin) is long value)
                {
                    int x = Mathf.RoundToInt(X(pin)), y = Mathf.RoundToInt(Y(value));
                    canvas.Box(x - 3, y - 3, x + 3, y + 3, SceneCanvas.Ink);
                    canvas.Box(x - 2, y - 2, x + 2, y + 2, lines[index].tone);
                }
        }
        Pane over = canvas.Place(card, 0f, 0f, card.W, height);
        for (int i = 0; i <= 4; i++)
            over.Text(Short(most * i / 4f), 0f, Y(most * i / 4f) * 2f - 10f, left - 6f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        for (int i = 0; i <= 4; i++)
        {
            long year = first + span * i / 4;
            float x = X(year) * 2f;
            over.Text(year.ToString(), Mathf.Clamp(x - 30f, 0f, card.W - 60f), height - foot + 2f, 60f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        }
        // 读数：整张图切成竖条，移上去看那一年各自的数，点一下把读数线钉在那一年(再点同一年放开)
        const int strips = 48;
        for (int i = 0; i < strips; i++)
        {
            long year = first + (long)Math.Round(span * (i + 0.5) / strips);
            string body = string.Join("\n", lines.Select(line => line.name + "  " + (At(line.rows, metric.id, year) is long value ? Short(value) : "—")));
            over.Hit(left + plotW * i / strips, head, plotW / strips, plotH, () =>
            {
                _pin = _pin == year ? long.MinValue : year;
                Refresh();
            }, string.Format(LM.Get("trend_year"), year), body);
        }
        // 图底下一行：钉住的那一年(没钉是眼下)各自的数
        long shown = pin == long.MinValue ? last : pin;
        string when = string.Format(LM.Get("trend_year"), shown);
        float at = Pane.TextWidth(when, 14f) + 16f;
        card.Text(when, 0f, height + 4f, at, 20f, ShellColors.Muted, 14f);
        foreach ((NanoObject _, string name, List<Row> rows, Color32 tone) in lines)
        {
            string text = name + " " + (At(rows, metric.id, shown) is long value ? Short(value) : "—");
            float width = Pane.TextWidth(text, 14f) + 6f;
            if (at + width > card.W) break;
            card.Text(text, at, height + 4f, width, 20f, tone, 14f);
            at += width + 12f;
        }
    }

    // 底下三格：已选的三者，眼下的数、这段年代里的涨跌，× 拿掉
    private void DrawSlots(Pane page, float y, float wide, List<(NanoObject item, string name, List<Row> rows, Color32 tone)> lines, HistoryDataAsset metric, long first, long last)
    {
        float each = (wide - 6f * (Most - 1)) / Most;
        for (int i = 0; i < Most; i++)
        {
            Pane cell = page.Cell(i * (each + 6f), y, each, Slot);
            if (i >= lines.Count)
            {
                cell.Text(LM.Get("trend_slot_empty"), 0f, 0f, each, Slot - 4f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
                continue;
            }
            (NanoObject item, string name, List<Row> rows, Color32 tone) = lines[i];
            cell.Fill(0f, Slot - 4f, each, 4f, tone);
            DrawBadge(cell, item, 6f, 8f, 40f);
            long? now = metric == null ? null : At(rows, metric.id, last), then = metric == null ? null : At(rows, metric.id, first);
            float room = each - 54f - 30f;
            cell.Text(name, 54f, 4f, room * 0.55f, 24f, ShellColors.Text, 16f);
            cell.Text(now is long value ? Short(value) : "—", 54f + room * 0.55f, 2f, room * 0.45f, 26f, tone, 18f, TextAnchor.MiddleRight);
            if (now is long end && then is long start && start != 0)
            {
                float change = (end - start) / (float)Math.Abs(start) * 100f;
                cell.Text((change >= 0f ? "+" : "") + Mathf.RoundToInt(change) + "%", 54f, 28f, room, 20f, change >= 0f ? ShellColors.Green : ShellColors.Red, 13f, TextAnchor.MiddleRight);
            }
            cell.Text("×", each - 26f, 14f, 22f, 24f, ShellColors.Muted, 18f, TextAnchor.MiddleCenter);
            cell.Hit(each - 30f, 0f, 30f, Slot, () => Toggle(item), LM.Get("trend_remove"));
        }
    }

    // 王国、城市画国旗；别的画各自的徽记(见 EmblemWindow)；都没有就一块本色
    private static void DrawBadge(Pane cell, NanoObject item, float x, float y, float size)
    {
        Kingdom realm = item as Kingdom ?? (item as City)?.kingdom;
        if (realm?.data != null && !realm.isRekt()) cell.Flag(realm, x, y + size * 0.14f, size);
        else if (item == null || !EmblemWindow.Draw(cell, item, x, y, size))
            cell.Fill(x, y, size, size, item?.getColor() == null ? ShellColors.Blank : (Color32)item.getColor().getColorMain());
    }

    private void DrawMetrics(Pane card, List<HistoryDataAsset> metrics, HistoryDataAsset chosen)
    {
        if (metrics.Count == 0)
        {
            card.Empty("list", LM.Get("label_none"));
            return;
        }
        const int columns = 4;
        const float tall = 74f, gap = 5f;
        int rows = Mathf.Max(1, (int)((card.H - 30f + gap) / (tall + gap))), per = columns * rows, pages = (metrics.Count + per - 1) / per;
        _metricPage = Mathf.Clamp(_metricPage, 0, pages - 1);
        float each = (card.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < per && _metricPage * per + i < metrics.Count; i++)
        {
            HistoryDataAsset asset = metrics[_metricPage * per + i];
            Pane cell = card.Cell(i % columns * (each + gap), i / columns * (tall + gap), each, tall, asset == chosen);
            Sprite icon = SpriteTextureLoader.getSprite(asset.path_icon);
            if (icon != null) cell.Picture(icon, (each - 32f) / 2f, 8f, 32f, 32f);
            string name = NameOf(asset);
            cell.Text(name, 2f, 46f, each - 4f, 22f, asset == chosen ? ShellColors.Gold : ShellColors.Text, 13f, TextAnchor.MiddleCenter);
            string tip = LM.Get(asset.getDescriptionID());
            cell.Hit(0f, 0f, each, tall, () =>
            {
                _metric = asset.id;
                Refresh();
            }, name, tip == asset.getDescriptionID() ? null : tip);
        }
        card.Pager(card.W, card.H - 26f, _metricPage, pages, turn =>
        {
            _metricPage = turn;
            Refresh();
        });
    }

    private void DrawList(Pane card, Kind kind, List<NanoObject> items)
    {
        card.Search(0f, 0f, card.W, _word, LM.Get("registry_search"), word =>
        {
            _word = word ?? "";
            _listPage = 0;
            Refresh();
        });
        List<NanoObject> shown = string.IsNullOrWhiteSpace(_word)
            ? items : items.Where(item => (kind.Name(item) ?? "").IndexOf(_word, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        if (shown.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 40f, card.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        const float tall = 36f, gap = 4f, top = 36f;
        int per = Mathf.Max(1, (int)((card.H - top - 30f + gap) / (tall + gap))), pages = (shown.Count + per - 1) / per;
        _listPage = Mathf.Clamp(_listPage, 0, pages - 1);
        for (int i = 0; i < per && _listPage * per + i < shown.Count; i++)
        {
            NanoObject item = shown[_listPage * per + i];
            int slot = _picks.IndexOf(item.getID());
            Pane cell = card.Cell(0f, top + i * (tall + gap), card.W, tall, slot >= 0);
            DrawBadge(cell, item, 6f, 4f, 28f);
            string name = kind.Name(item) ?? "";
            cell.Text(name, 42f, 0f, card.W - 42f - 70f, tall - 4f, slot >= 0 ? Tones[Mathf.Min(slot, Tones.Length - 1)] : ShellColors.Text, 15f);
            cell.Text(Short(kind.Size(item)), card.W - 70f, 0f, 62f, tall - 4f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, card.W, tall, () => Toggle(item), name, LM.Get(slot >= 0 ? "trend_remove" : _picks.Count >= Most ? "trend_full" : "trend_add"));
        }
        card.Pager(card.W, card.H - 26f, _listPage, pages, turn =>
        {
            _listPage = turn;
            Refresh();
        });
    }

    // 点一行：在里头的拿掉，不在的加进来；满了三个就不加
    private void Toggle(NanoObject item)
    {
        if (item == null) return;
        long id = item.getID();
        if (_picks.Remove(id))
        {
            // 拿空了下回会自动补上最大的三个，所以至少留一个
            if (_picks.Count == 0) _picks.Add(id);
        }
        else if (_picks.Count < Most) _picks.Add(id);
        else
        {
            WorldTip.showNow(LM.Get("trend_full"), false, "top", 3f);
            return;
        }
        Refresh();
    }
}
