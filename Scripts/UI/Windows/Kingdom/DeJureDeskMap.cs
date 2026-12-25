using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 法理台中间那张图：一张按格取样的小图(地形只在打开时取一次，归属变了才重铺)，上面浮着名字、亲疏连线、首府与城点。
// 每个像素记着是哪一"格"(一座城，或一处挂了法理的无人区)，格再按眼下这一层归到块、片(见 DeJureEditing)
internal sealed class DeJureDeskMap
{
    private const int MaxPixels = 600000;
    // 地块是八格见方的，取样时挪一点，边线才不是直角锯齿；窄水面(河)、小池塘不断开陆地
    private const float Wobble = 10f;
    private const int RiverReach = 3, PondTiles = 60;
    private const int Water = -2, None = -1;

    private static readonly Color32 Sea = new(34, 52, 62, 255), Wild = new(40, 42, 36, 255), Loose = new(88, 90, 80, 255), Border = new(28, 30, 25, 255),
        Gold = new(232, 188, 85, 255), Cream = new(255, 239, 196, 255), Ink = new(24, 22, 18, 255);

    private struct Cell
    {
        public City City;
        public object Unit;
        public int Group;
    }

    private sealed class Info
    {
        public object Group;
        public float SumX, SumY, Best = float.MaxValue;
        public int Count, MinX = int.MaxValue, MinY = int.MaxValue, MaxX = -1, MaxY = -1;
        public Vector2 Centre;
    }

    private readonly RectTransform _lines, _names, _pills;
    private readonly RawImage _image;
    private readonly List<Image> _linePool = new(), _boxPool = new(), _iconPool = new();
    private readonly List<PixelLabel> _namePool = new();
    private int _lineCount, _nameCount, _iconCount, _boxCount;

    private Texture2D _texture;
    private Color32[] _pixels;
    private int _w, _h, _step, _zoneWidth;
    private int[] _warped, _own, _cell;
    private TileZone[] _zones;
    private List<Cell> _cells = new();
    private readonly List<Info> _groups = new();
    private readonly Dictionary<object, int> _groupIndex = new();
    private int _hash;

    public DeJureDeskMap(RawImage image, RectTransform lines, RectTransform names, RectTransform pills)
    {
        _image = image;
        _lines = lines;
        _names = names;
        _pills = pills;
    }

    public int Width => _w * _step;
    public int Height => _h * _step;

    public void Dispose()
    {
        if (_texture != null) Object.Destroy(_texture);
        _texture = null;
    }

    #region 取样

    public void Survey()
    {
        int width = MapBox.width, height = MapBox.height;
        _step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(width * (float)height / MaxPixels)));
        _w = width / _step;
        _h = height / _step;
        _zoneWidth = (width + 7) / 8;
        _zones = new TileZone[_zoneWidth * ((height + 7) / 8)];
        foreach (TileZone zone in World.world.zone_calculator.zones)
        {
            int at = zone.y * _zoneWidth + zone.x;
            if (at >= 0 && at < _zones.Length) _zones[at] = zone;
        }
        int length = _w * _h;
        var land = new bool[length];
        for (int at = 0; at < length; at++)
        {
            TileTypeBase type = World.world.GetTile(at % _w * _step + _step / 2, at / _w * _step + _step / 2)?.Type;
            land[at] = type != null && !type.liquid;
        }
        // 先把窄河归岸，宽处断成的孤点再当池塘填掉
        int reach = Mathf.Max(1, RiverReach / _step);
        var shore = new bool[length];
        for (int at = 0; at < length; at++) shore[at] = land[at] || Bridged(land, at % _w, at / _w, reach);
        FillPonds(shore);
        _own = new int[length];
        _warped = new int[length];
        _cell = new int[length];
        for (int y = 0; y < _h; y++)
        for (int x = 0; x < _w; x++)
        {
            int at = y * _w + x;
            if (!shore[at])
            {
                _own[at] = Water;
                continue;
            }
            int tx = x * _step + _step / 2, ty = y * _step + _step / 2;
            _own[at] = (ty >> 3) * _zoneWidth + (tx >> 3);
            int wx = Mathf.Clamp(Mathf.RoundToInt(tx + (SmoothBorders.BorderNoise(tx, ty, 1109) - 0.5f) * Wobble), 0, width - 1);
            int wy = Mathf.Clamp(Mathf.RoundToInt(ty + (SmoothBorders.BorderNoise(tx, ty, 2203) - 0.5f) * Wobble), 0, height - 1);
            _warped[at] = (wy >> 3) * _zoneWidth + (wx >> 3);
        }
        if (_texture != null) Object.Destroy(_texture);
        _texture = new Texture2D(_w, _h, TextureFormat.RGBA32, false) { name = "EmpireCraftDeJureDesk", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        _pixels = new Color32[length];
        _image.texture = _texture;
        _hash = 0;
    }

    // 小片的水(池塘、断开的河段)归岸上，免得里头也描一圈边
    private void FillPonds(bool[] land)
    {
        var seen = new bool[land.Length];
        var pond = new List<int>();
        int most = PondTiles / (_step * _step);
        for (int start = 0; start < land.Length; start++)
        {
            if (land[start] || seen[start]) continue;
            pond.Clear();
            pond.Add(start);
            seen[start] = true;
            for (int i = 0; i < pond.Count; i++)
            {
                int at = pond[i], x = at % _w;
                if (x > 0) Reach(at - 1);
                if (x < _w - 1) Reach(at + 1);
                if (at >= _w) Reach(at - _w);
                if (at < land.Length - _w) Reach(at + _w);
            }
            if (pond.Count > most) continue;
            foreach (int at in pond) land[at] = true;
        }

        void Reach(int at)
        {
            if (land[at] || seen[at]) return;
            seen[at] = true;
            pond.Add(at);
        }
    }

    // 两岸都近：是河，归岸上
    private bool Bridged(bool[] land, int x, int y, int reach) =>
        Near(land, x, y, -1, 0, reach) && Near(land, x, y, 1, 0, reach) || Near(land, x, y, 0, -1, reach) && Near(land, x, y, 0, 1, reach);

    private bool Near(bool[] land, int x, int y, int dx, int dy, int reach)
    {
        for (int i = 1; i <= reach; i++)
        {
            int nx = x + dx * i, ny = y + dy * i;
            if (nx < 0 || ny < 0 || nx >= _w || ny >= _h) return false;
            if (land[ny * _w + nx]) return true;
        }
        return false;
    }

    // 重认一遍归属；和上回一样就不动，返回假
    public bool Refresh(DeJureLayer layer)
    {
        var cells = new List<Cell>();
        var index = new Dictionary<object, int>();
        var cellOf = new int[_zones.Length];
        var groupIndex = new Dictionary<object, int>();
        var groups = new List<object>();
        int hash = (int)layer + 17;
        for (int i = 0; i < _zones.Length; i++)
        {
            cellOf[i] = None;
            TileZone zone = _zones[i];
            if (zone == null) continue;
            City city = zone.city;
            if (city?.data == null || city.isRekt()) city = null;
            KingdomTitle wild = city == null ? WildernessSystem.TitleOf(zone) : null;
            object key = (object)city ?? wild;
            if (key == null) continue;
            if (!index.TryGetValue(key, out int at))
            {
                object unit = DeJureEditing.Unit(layer, city, wild);
                // 无人区在王国法理这一层不是哪座城，只跟着法理上色
                object group = unit != null ? DeJureEditing.Group(layer, unit) : layer == DeJureLayer.Title ? wild : null;
                int groupAt = None;
                if (group != null && !groupIndex.TryGetValue(group, out groupAt))
                {
                    groupIndex[group] = groupAt = groups.Count;
                    groups.Add(group);
                }
                index[key] = at = cells.Count;
                cells.Add(new Cell { City = city, Unit = unit, Group = groupAt });
                hash = unchecked(hash * 31 + key.GetHashCode());
                hash = unchecked(hash * 31 + (unit?.GetHashCode() ?? 0));
                hash = unchecked(hash * 31 + (group?.GetHashCode() ?? 0));
            }
            cellOf[i] = at;
            hash = unchecked(hash * 31 + at * 7919 + i);
        }
        if (hash == _hash) return false;
        _hash = hash;
        _cells = cells;
        _groups.Clear();
        _groupIndex.Clear();
        foreach (object group in groups)
        {
            _groupIndex[group] = _groups.Count;
            _groups.Add(new Info { Group = group });
        }
        for (int at = 0; at < _cell.Length; at++)
        {
            if (_own[at] == Water)
            {
                _cell[at] = Water;
                continue;
            }
            int cell = cellOf[_warped[at]];
            if (cell < 0) cell = cellOf[_own[at]];
            _cell[at] = cell;
            if (cell < 0 || cells[cell].Group < 0) continue;
            Info info = _groups[cells[cell].Group];
            int x = at % _w, y = at / _w;
            info.SumX += x;
            info.SumY += y;
            info.Count++;
            info.MinX = Mathf.Min(info.MinX, x);
            info.MinY = Mathf.Min(info.MinY, y);
            info.MaxX = Mathf.Max(info.MaxX, x);
            info.MaxY = Mathf.Max(info.MaxY, y);
        }
        // 名字放在自己地上离重心最近的一格
        for (int at = 0; at < _cell.Length; at++)
        {
            int cell = _cell[at];
            if (cell < 0 || cells[cell].Group < 0) continue;
            Info info = _groups[cells[cell].Group];
            float dx = at % _w - info.SumX / info.Count, dy = at / _w - info.SumY / info.Count, far = dx * dx + dy * dy;
            if (far >= info.Best) continue;
            info.Best = far;
            info.Centre = new Vector2((at % _w + 0.5f) * _step, (at / _w + 0.5f) * _step);
        }
        return true;
    }

    public bool At(Vector2 world, out City city, out object unit, out object group)
    {
        city = null;
        unit = group = null;
        int x = Mathf.FloorToInt(world.x / _step), y = Mathf.FloorToInt(world.y / _step);
        int at = x < 0 || y < 0 || x >= _w || y >= _h ? Water : _cell[y * _w + x];
        if (at < 0) return false;
        Cell cell = _cells[at];
        city = cell.City;
        unit = cell.Unit;
        group = cell.Group < 0 ? null : _groups[cell.Group].Group;
        return true;
    }

    public Rect? AreaOf(object group)
    {
        if (group == null || !_groupIndex.TryGetValue(group, out int at) || _groups[at].Count == 0) return null;
        Info info = _groups[at];
        return new Rect(info.MinX * _step, info.MinY * _step, (info.MaxX - info.MinX + 1) * _step, (info.MaxY - info.MinY + 1) * _step);
    }

    #endregion

    #region 上色

    // near：与选中的相邻(带亲疏)的各片；pending：正拖着要划给选中的各块；shared：兼属进选中的各块
    public void Paint(DeJureLayer layer, object selected, HashSet<object> near, HashSet<object> pending, HashSet<object> shared)
    {
        int chosen = selected != null && _groupIndex.TryGetValue(selected, out int found) ? found : -5;
        int count = _cells.Count;
        var fill = new Color32[count];
        var group = new int[count];
        var mark = new byte[count];
        for (int i = 0; i < count; i++)
        {
            Cell cell = _cells[i];
            group[i] = cell.Group;
            object own = cell.Group < 0 ? null : _groups[cell.Group].Group;
            // 没选中时都亮着；选中了，它最亮、相邻次之、别处压暗
            float light = selected == null ? 0.72f : cell.Group == chosen ? 0.85f : own != null && near.Contains(own) ? 0.64f : 0.38f;
            fill[i] = Mix(own == null ? Loose : DeJureDeskScreen.ColorOf(layer, own), light);
            if (cell.Unit != null && pending.Contains(cell.Unit)) mark[i] = 2;
            else if (cell.Unit != null && shared.Contains(cell.Unit)) mark[i] = 1;
        }
        Color32 stripe = Mix(selected == null ? Cream : DeJureDeskScreen.ColorOf(layer, selected), 0.9f);
        int Group(int cell) => cell < 0 ? None : group[cell];
        int Mark(int cell) => cell < 0 ? 0 : mark[cell];
        for (int y = 0; y < _h; y++)
        for (int x = 0; x < _w; x++)
        {
            int at = y * _w + x, cell = _cell[at];
            if (cell < 0)
            {
                _pixels[at] = cell == Water ? Sea : Wild;
                continue;
            }
            int left = x > 0 ? _cell[at - 1] : Water, right = x < _w - 1 ? _cell[at + 1] : Water;
            int down = y > 0 ? _cell[at - _w] : Water, up = y < _h - 1 ? _cell[at + _w] : Water;
            if (mark[cell] == 2 && (Mark(left) != 2 || Mark(right) != 2 || Mark(down) != 2 || Mark(up) != 2))
            {
                _pixels[at] = Cream;
                continue;
            }
            int own = group[cell];
            if (own == chosen && (Group(left) != own || Group(right) != own || Group(down) != own || Group(up) != own))
            {
                _pixels[at] = Gold;
                continue;
            }
            if (right >= 0 && group[right] != own || up >= 0 && group[up] != own)
            {
                _pixels[at] = Border;
                continue;
            }
            Color32 color = mark[cell] != 0 && (x + y) / 3 % (mark[cell] == 2 ? 2 : 3) == 0 ? stripe : fill[cell];
            if (right >= 0 && right != cell || up >= 0 && up != cell) color = ShellColors.Shade(color, 0.76f);
            _pixels[at] = color;
        }
        _texture.SetPixels32(_pixels);
        _texture.Apply(false);
    }

    private static Color32 Mix(Color32 color, float light)
    {
        float dark = (1f - light) * 0.6f;
        return new Color32((byte)(color.r * light + 30f * dark), (byte)(color.g * light + 32f * dark), (byte)(color.b * light + 27f * dark), 255);
    }

    #endregion

    #region 名字与连线

    private readonly List<Rect> _taken = new();

    // links：与选中的亲疏；地区中心带冠；先摆选中的、相邻的，再按大小摆别的，压着别人的不摆
    public void Label(DeJureLayer layer, MapView view, Rect frame, object selected, List<(KingdomTitle title, TitleAffinitySystem.Parts parts)> links,
        HashSet<object> pending)
    {
        _lineCount = _nameCount = _iconCount = _boxCount = 0;
        _taken.Clear();
        var value = new Dictionary<object, TitleAffinitySystem.Parts>();
        foreach ((KingdomTitle title, TitleAffinitySystem.Parts parts) in links) value[title] = parts;
        Info home = selected != null && _groupIndex.TryGetValue(selected, out int at) && _groups[at].Count > 0 ? _groups[at] : null;
        if (home != null)
        {
            Vector2 from = view.WorldToView(home.Centre);
            // 先疏后亲，亲的压在上面
            foreach ((KingdomTitle title, TitleAffinitySystem.Parts parts) in Enumerable.Reverse(links))
            {
                if (!_groupIndex.TryGetValue(title, out int other) || _groups[other].Count == 0) continue;
                Vector2 to = view.WorldToView(_groups[other].Centre);
                TitleBond bond = TitleAffinitySystem.Bond(parts);
                float width = bond == TitleBond.Kin ? 9f : bond == TitleBond.Province ? 6f : 3f;
                Line(from, to, width + 4f, Ink);
                Line(from, to, width, TitleBondView.Tint(bond));
            }
        }
        foreach (Info info in _groups.Where(info => info.Count > 0).OrderByDescending(info => info == home).ThenByDescending(info => value.ContainsKey(info.Group))
                     .ThenByDescending(info => info.Count))
        {
            Vector2 spot = view.WorldToView(info.Centre);
            bool linked = value.TryGetValue(info.Group, out TitleAffinitySystem.Parts parts), main = info == home;
            float size = main ? 38f : linked ? 26f : selected == null ? 22f : 17f;
            Name(DeJureEditing.GroupName(layer, info.Group), spot + new Vector2(0f, main ? 22f : linked ? 10f : 0f), size,
                main ? ShellColors.Cream : linked || selected == null ? ShellColors.Text : ShellColors.Muted, frame, main || linked);
            Vector2 crown = spot + new Vector2(0f, main ? 58f : linked ? 40f : 26f);
            if (info.Group is KingdomTitle centre && TitleImportanceSystem.IsCentre(centre) && frame.Contains(crown)) Icon("crown", crown);
        }
        // 首府、城点；选中的那片首府落在兼收的地方，一样标出来
        City homeSeat = home == null ? null : DeJureEditing.Seat(layer, home.Group);
        foreach (Cell cell in _cells)
        {
            bool mine = home != null && (cell.Group >= 0 && _groups[cell.Group] == home || homeSeat != null && cell.City == homeSeat), coming = cell.Unit != null && pending.Contains(cell.Unit);
            if (cell.City?.data == null || !mine && !coming && view.Zoom < 5f) continue;
            WorldTile tile = cell.City.getTile();
            if (tile == null) continue;
            Vector2 spot = view.WorldToView(new Vector2(tile.x + 0.5f, tile.y + 0.5f));
            if (!frame.Contains(spot)) continue;
            bool seat = cell.City == homeSeat || cell.Group >= 0 && DeJureEditing.Seat(layer, _groups[cell.Group].Group) == cell.City;
            float size = seat ? 14f : 10f;
            Box(spot, size, size, Ink);
            Box(spot, size - 4f, size - 4f, seat ? Gold : Cream);
            if (view.Zoom >= 2.5f) Name(cell.City.GetCityName(), spot - new Vector2(0f, 16f), 14f, ShellColors.Text, frame, false);
        }
        // 档的牌子压在最上，固定过的红边
        foreach ((KingdomTitle title, TitleAffinitySystem.Parts parts) in links)
        {
            if (home == null || !_groupIndex.TryGetValue(title, out int other) || _groups[other].Count == 0) continue;
            Vector2 below = view.WorldToView(_groups[other].Centre) - new Vector2(0f, 24f);
            if (!frame.Contains(below)) continue;
            TitleBond bond = TitleAffinitySystem.Bond(parts);
            Box(below, 38f, 34f, parts.pinned ? ShellColors.Red : Ink);
            Box(below, 34f, 30f, TitleBondView.Tint(bond));
            Box(below, 30f, 26f, ShellColors.Cell);
            Icon(TitleBondView.Icon(bond), below);
        }
        for (int i = _lineCount; i < _linePool.Count; i++) _linePool[i].enabled = false;
        for (int i = _boxCount; i < _boxPool.Count; i++) _boxPool[i].enabled = false;
        for (int i = _nameCount; i < _namePool.Count; i++) _namePool[i].enabled = false;
        for (int i = _iconCount; i < _iconPool.Count; i++) _iconPool[i].enabled = false;
    }

    private static Image Take(List<Image> pool, ref int count, Transform parent)
    {
        if (count == pool.Count)
        {
            Image made = FullScreen.Fill(FullScreen.Child("Mark", parent), Color.white);
            made.rectTransform.anchorMin = made.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            pool.Add(made);
        }
        Image image = pool[count++];
        image.enabled = true;
        return image;
    }

    private void Line(Vector2 from, Vector2 to, float width, Color color)
    {
        Image image = Take(_linePool, ref _lineCount, _lines);
        RectTransform rect = image.rectTransform;
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = from;
        rect.sizeDelta = new Vector2(Vector2.Distance(from, to), width);
        rect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(to.y - from.y, to.x - from.x) * Mathf.Rad2Deg);
        image.color = color;
    }

    private void Box(Vector2 at, float width, float height, Color color)
    {
        Image image = Take(_boxPool, ref _boxCount, _pills);
        image.rectTransform.anchoredPosition = at;
        image.rectTransform.sizeDelta = new Vector2(width, height);
        image.color = color;
    }

    private void Name(string text, Vector2 at, float size, Color32 color, Rect frame, bool force)
    {
        if (string.IsNullOrEmpty(text)) return;
        float width = Pane.TextWidth(text, size) + 4f, height = size * 1.4f;
        var area = new Rect(at.x - width / 2f, at.y - height / 2f, width, height);
        if (!frame.Overlaps(area) || !force && _taken.Any(area.Overlaps)) return;
        _taken.Add(area);
        PixelLabel label = TakeLabel(_namePool, ref _nameCount, _names, true);
        label.rectTransform.anchoredPosition = at;
        label.rectTransform.sizeDelta = new Vector2(width, height);
        label.Setup(text, size, color, TextAnchor.MiddleCenter, false);
    }

    private void Icon(string name, Vector2 at)
    {
        Image image = Take(_iconPool, ref _iconCount, _pills);
        // 底牌是复用的，图标得排在底牌后面才看得见
        image.transform.SetAsLastSibling();
        image.sprite = ShellArt.Icon(name);
        image.rectTransform.anchoredPosition = at;
        image.rectTransform.sizeDelta = new Vector2(28f, 28f);
        image.color = Color.white;
    }

    private static PixelLabel TakeLabel(List<PixelLabel> pool, ref int count, Transform parent, bool outlined)
    {
        if (count == pool.Count)
        {
            RectTransform rect = FullScreen.Child("Name", parent);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            PixelLabel made = rect.gameObject.AddComponent<PixelLabel>();
            if (outlined)
            {
                Outline outline = rect.gameObject.AddComponent<Outline>();
                outline.effectColor = Ink;
                outline.effectDistance = new Vector2(1.5f, 1.5f);
            }
            pool.Add(made);
        }
        PixelLabel label = pool[count++];
        label.enabled = true;
        return label;
    }

    #endregion
}
