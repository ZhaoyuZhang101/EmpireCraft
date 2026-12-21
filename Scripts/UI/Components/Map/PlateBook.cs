using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;

namespace EmpireCraft.Scripts.UI.Components;

// 一处的军(同一地块同一国的几支，或途中同行的几支)，归到地图上的哪一块牌子(见 PlateBook)
public class PlateItem
{
    // 领头那支的编号：牌子认它。Members 是这一处的全部军，并过以后是整块牌子的
    public long Key = -1L;
    public readonly List<long> Members = new();
    // 屏幕上的位置(像素；镜头平移不影响相互距离)、兵力(舰队按船数)
    public float X, Y, Weight;
    // 还在路上；定位着的(不并、不藏)
    public bool Moving, Pinned;
    internal float KeyWeight = -1f;
    internal bool KeyKept;
    internal long From;
    internal bool Kept;
    internal bool Placed;
    internal int Order;
}

// 兵牌怎么归并、露不露面。记着上一回的样子：以前每 0.25 秒从头排一遍，两支军的距离在折叠范围边上来回、兵力排名换个先后、
// 差事在待命和进攻之间翻，牌子就一下消失一下又冒出来(用户 2026-12-22 "为什么这些兵牌依旧闪来闪去的""一下子消失一下子出现"；
// 三国开局量的：拉到一半远，屏上十七块牌子一分钟消失二百七十次，六成五秒内又冒出来)。现在：
//   · 已经是一块牌子的先占位，别的往它们身上并；两块牌子要挨得更近才并成一块，并进去的要离得更远才分出来；
//   · 领头的那支不随兵力排名换，弱到不及同一块里最大一处的 HandOver 才让位；
//   · 露着的要弱得更多才藏，藏着的照原来的门槛才露。
// 只认数，不碰世界对象。陆军、舰队各用一本
public sealed class PlateBook
{
    // 两块牌子近到折叠范围的几成才并；并进去的远到几倍才分出来(镜头刚缩放过的照原范围，免得放大了还粘着)
    public const float Enter = 0.7f, Leave = 1.6f;
    // 刚并进去、刚分出来的，这么久(真实秒)里不再改主意：并进去的走出 Stray 倍才提前分，刚分出来的不再并
    public const float Hold = 1.5f;
    public const float Stray = 3f;
    // 领头的不及同一块里最大一处的几成就让位
    public const float HandOver = 0.35f;
    // 露着的牌子按兵力的几倍比门槛、排名次
    public const float Shown = 1.6f;
    // 打过仗的多久以内(真实秒)还按交战的算
    public const float WarLinger = 4f;

    // 上一回：各军在谁的牌子里；露着的；最近一次交战是什么时候
    private Dictionary<long, long> _host = new(), _next = new();
    private HashSet<long> _shown = new(), _nextShown = new();
    private Dictionary<long, float> _war = new(), _nextWar = new();
    // 各军是什么时候换到眼下这块牌子的；各块牌子是什么时候露出来、藏起来的
    private Dictionary<long, float> _since = new(), _nextSince = new(), _turned = new(), _nextTurned = new();
    private readonly Dictionary<long, (PlateItem best, PlateItem lead)> _heads = new();
    private readonly List<PlateItem> _plates = new(), _rank = new();
    private readonly HashSet<PlateItem> _drop = new();

    public void Clear()
    {
        _host.Clear();
        _shown.Clear();
        _war.Clear();
        _since.Clear();
        _turned.Clear();
    }

    // 上一回这支军在谁的牌子里；没有为 -1
    public long HostOf(long id) => _host.TryGetValue(id, out long host) ? host : -1L;

    // 往一处加一支军：领头的先取上一回就领头的，再取兵多的。答 true 是它领头
    public bool Note(PlateItem item, long id, float weight)
    {
        item.Members.Add(id);
        item.Weight += weight;
        bool kept = _host.TryGetValue(id, out long host) && host == id;
        if (item.Key >= 0L && (item.KeyKept && !kept || item.KeyKept == kept && item.KeyWeight >= weight)) return false;
        item.Key = id;
        item.KeyKept = kept;
        item.KeyWeight = weight;
        return true;
    }

    // 归并：返回各块牌子(先后同传进来的不同，占位的在前)。mergeable 问两处能不能并，join(并进谁, 哪一处) 由调用方加总别的；
    // free：途中的各走各的，自己成了一块的不往别人身上并。loose：镜头刚缩放过
    public List<PlateItem> Fold(List<PlateItem> items, float width, float height, bool free, bool loose, float now,
        Func<PlateItem, PlateItem, bool> mergeable, Action<PlateItem, PlateItem> join)
    {
        float leave = loose ? 1f : Leave;
        _heads.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            PlateItem item = items[i];
            item.Order = i;
            item.Kept = item.Placed = false;
            item.From = HostOf(item.Key);
            if (item.From < 0L) continue;
            _heads.TryGetValue(item.From, out var head);
            if (head.best == null || item.Weight > head.best.Weight) head.best = item;
            if (item.Key == item.From) head.lead = item;
            _heads[item.From] = head;
        }
        // 各块牌子这回由谁领头：照旧；领头的没了、太弱的让给同一块里最大的一处
        foreach (var head in _heads.Values)
            (head.lead != null && head.lead.Weight >= head.best.Weight * HandOver ? head.lead : head.best).Kept = true;
        items.Sort(ByPlace);
        _plates.Clear();
        _next.Clear();
        _nextSince.Clear();
        foreach (PlateItem item in items)
        {
            PlateItem into = null;
            bool fresh = !loose && _since.TryGetValue(item.Key, out float since) && now >= since && now - since < Hold;
            float reach = fresh ? Stray : leave;
            if (!item.Pinned)
            {
                // 上一回在谁的牌子里，没走远就还在那里
                PlateItem home = item.Kept || item.From < 0L || !_heads.TryGetValue(item.From, out var head) ? null
                    : head.lead != null && head.lead.Kept ? head.lead : head.best;
                if (home != null && home != item && home.Placed && !home.Pinned && Near(home, item, width * reach, height * reach) && mergeable(home, item))
                    into = home;
                else if (!(item.Kept && (fresh || free && item.Moving)))
                {
                    float range = item.Kept ? Enter : 1f;
                    foreach (PlateItem plate in _plates)
                        if (!plate.Pinned && !(free && plate.Moving) && Near(plate, item, width * range, height * range) && mergeable(plate, item))
                        {
                            into = plate;
                            break;
                        }
                }
            }
            if (into == null)
            {
                item.Placed = true;
                _plates.Add(item);
            }
            long host = (into ?? item).Key;
            foreach (long id in item.Members)
            {
                _next[id] = host;
                // 头一回见到的不算刚换(开局、刚进镜头)
                _nextSince[id] = !_host.TryGetValue(id, out long was) ? float.NegativeInfinity : was != host || !_since.TryGetValue(id, out float at) ? now : at;
            }
            if (into == null) continue;
            into.Weight += item.Weight;
            into.Members.AddRange(item.Members);
            join(into, item);
        }
        (_host, _next) = (_next, _host);
        (_since, _nextSince) = (_nextSince, _since);
        return _plates;
    }

    // 远看藏小、封顶(门槛见 CommandRules)。fighting：在攻在守；exempt：照画不误的(海上的、定位的)
    public void Cull(List<PlateItem> plates, float far, float now, CommandRules rules, Func<PlateItem, bool> fighting, Func<PlateItem, bool> exempt)
    {
        _nextShown.Clear();
        _nextTurned.Clear();
        _nextWar.Clear();
        float strongest = 0f;
        foreach (PlateItem plate in plates)
        {
            strongest = Math.Max(strongest, plate.Weight);
            if (fighting(plate)) _nextWar[plate.Key] = now;
            else if (_war.TryGetValue(plate.Key, out float at) && now - at < WarLinger && now >= at) _nextWar[plate.Key] = at;
        }
        if (far > 0f && plates.Count > 1)
        {
            _drop.Clear();
            foreach (PlateItem plate in plates)
            {
                if (plate.Pinned) continue;
                // 刚露出来的先留着，刚藏起来的先藏着
                if (_turned.TryGetValue(plate.Key, out float turned) && now >= turned && now - turned < Hold)
                {
                    if (!_shown.Contains(plate.Key)) _drop.Add(plate);
                    continue;
                }
                float weight = Standing(plate);
                if (_nextWar.ContainsKey(plate.Key) ? rules.HidesAtWar(weight, strongest, far) : !exempt(plate) && rules.Hides(weight, strongest, far))
                    _drop.Add(plate);
            }
            int most = rules.FarMost(far);
            if (plates.Count - _drop.Count > most)
            {
                _rank.Clear();
                foreach (PlateItem plate in plates)
                    if (!_drop.Contains(plate)) _rank.Add(plate);
                _rank.Sort((a, b) =>
                {
                    int order = Standing(b).CompareTo(Standing(a));
                    return order != 0 ? order : a.Key.CompareTo(b.Key);
                });
                for (int i = most; i < _rank.Count; i++)
                    if (!_rank[i].Pinned) _drop.Add(_rank[i]);
            }
            foreach (PlateItem plate in plates)
            {
                bool shown = !_drop.Contains(plate), known = _turned.TryGetValue(plate.Key, out float turned);
                if (known && shown == _shown.Contains(plate.Key)) _nextTurned[plate.Key] = turned;
                else _nextTurned[plate.Key] = known ? now : float.NegativeInfinity;
            }
            plates.RemoveAll(_drop.Contains);
        }
        foreach (PlateItem plate in plates) _nextShown.Add(plate.Key);
        (_turned, _nextTurned) = (_nextTurned, _turned);
        (_shown, _nextShown) = (_nextShown, _shown);
        (_war, _nextWar) = (_nextWar, _war);
    }

    private float Standing(PlateItem plate) => _shown.Contains(plate.Key) ? plate.Weight * Shown : plate.Weight;

    private static bool Near(PlateItem a, PlateItem b, float width, float height) => Math.Abs(a.X - b.X) < width && Math.Abs(a.Y - b.Y) < height;

    // 占位的在前，再按兵力
    private static readonly Comparison<PlateItem> ByPlace = (a, b) =>
    {
        if (a.Pinned != b.Pinned) return a.Pinned ? -1 : 1;
        if (a.Kept != b.Kept) return a.Kept ? -1 : 1;
        int order = b.Weight.CompareTo(a.Weight);
        return order != 0 ? order : a.Order.CompareTo(b.Order);
    };
}
