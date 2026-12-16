using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 会动的图标：平时是原图，鼠标指着那一项(行、格、卡片标题)才播动画；选中的一项一直播。
// 帧条在 ui/shell/anim(Tools/IconForge/anim_forge.py 导出，一帧 28×28 横排)，由 Pane.Picture 统一挂上，各窗口不用管。
// 不收射线：图标上多半盖着一块透明的可点区，是不是指着由 IconReelHost 按鼠标位置算，不挡点击和滚动
public sealed class IconReel : MonoBehaviour
{
    private const int Side = 28;

    // 每秒几帧。这一行由 anim_forge.py 改写
    private const string Rates = "flag:8 whiteflag:8 heat_flag:8 banners:8 tower:7 base:7 fire:9 rocket:12 plane:6 tank:10 phone:14 globe:7 eye:8 hands:8 atom:7 factory:7 furnace:8 locomotive:10 flask:6 bulb:8 sun:7 water_wheel:8 loom:8 sailboat:6 market:8 sentencing:8 brush:10 calligraphy:10 party_affairs:9 open_book:10 token:7 anchor:6 wheat:6 envoy:8 minister:9 crown:7 edification:7 governance:7 ding:6 houses:6 broken_chain:10 cash_coins:14 ingots:14 sword:14 swords:14 shield:14 helmet:14 lock:14 keys:14 seal:14 imperial_seal:14 axe:14 military:14 money_bag:14 phoenix:14 rifle_shells:14 cocoons:14";

    private static readonly Dictionary<string, int> Speeds = ReadRates(Rates);
    private static readonly Dictionary<Sprite, string> Names = new();
    private static readonly Dictionary<string, Sprite[]> Strips = new();

    private Image _image;
    private Sprite _rest;
    private Sprite[] _frames;
    private float _rate, _since = -1f;
    private bool _placed, _always;
    private RectTransform _zone;
    private Rect _area;

    private static Dictionary<string, int> ReadRates(string text)
    {
        var rates = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string part in text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int at = part.IndexOf(':');
            rates[part.Substring(0, at)] = int.Parse(part.Substring(at + 1));
        }
        return rates;
    }

    // ShellArt.Icon 取到图时记一笔名字，往后拿着图就知道有没有动画
    public static void Know(string name, Sprite sprite)
    {
        if (sprite != null && Speeds.ContainsKey(name)) Names[sprite] = name;
    }

    public static void Attach(Image image)
    {
        if (image.sprite == null || !Names.TryGetValue(image.sprite, out string name)) return;
        Sprite[] frames = FramesOf(name, image.sprite);
        if (frames.Length < 2) return;
        var reel = image.gameObject.AddComponent<IconReel>();
        reel._image = image;
        reel._rest = image.sprite;
        reel._frames = frames;
        reel._rate = Speeds[name];
    }

    private static Sprite[] FramesOf(string name, Sprite rest)
    {
        if (Strips.TryGetValue(name, out Sprite[] made)) return made;
        Sprite strip = SpriteTextureLoader.getSprite("ui/shell/anim/" + name);
        if (strip == null) return Strips[name] = Array.Empty<Sprite>();
        Rect area = strip.rect;
        var frames = new Sprite[(int)area.width / Side];
        for (int i = 0; i < frames.Length; i++)
            frames[i] = Sprite.Create(strip.texture, new Rect(area.x + i * Side, area.y, Side, Side), new Vector2(0.5f, 0.5f), rest.pixelsPerUnit);
        return Strips[name] = frames;
    }

    private void OnEnable() => IconReelHost.Add(this);

    private void OnDisable()
    {
        IconReelHost.Remove(this);
        Rest();
    }

    private void Rest()
    {
        if (_since < 0f) return;
        _since = -1f;
        if (_image != null && Ours()) _image.sprite = _rest;
    }

    // 别处中途换了图就不再管它
    private bool Ours() => _image.sprite == _rest || Array.IndexOf(_frames, _image.sprite) >= 0;

    internal void Tick(Vector2 pointer, float now)
    {
        if (_image == null) return;
        if (!_placed) Place();
        if (!_always && !Pointed(pointer))
        {
            Rest();
            return;
        }
        if (!Ours()) return;
        // 选中的按总时钟走，整页重画时不从头来
        if (_since < 0f) _since = _always ? 0f : now;
        Sprite frame = _frames[(int)((now - _since) * _rate) % _frames.Length];
        if (_image.sprite != frame) _image.sprite = frame;
    }

    private bool Pointed(Vector2 pointer)
    {
        if (_zone == null) return false;
        Canvas canvas = _image.canvas;
        Camera camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(_zone, pointer, camera, out Vector2 local) && _area.Contains(local);
    }

    // 指着哪一片算指着它：盖在图标上的可点区 → 所在的行或格 → 卡片标题那一条 → 图标自己。
    // 到第一次轮到时才量，那时同一页的可点区已经摆好
    private void Place()
    {
        _placed = true;
        var self = (RectTransform)transform;
        _zone = self;
        _area = self.rect;
        if (self.parent is not RectTransform parent) return;
        for (Transform at = parent; at != null && !_always && at != parent.parent?.parent; at = at.parent)
            _always = at.GetComponent<ShellPaint>() is { Style: ShellStyle.NavOn or ShellStyle.ChipOn or ShellStyle.CellOn };
        if (_always) return;

        // 只用同级之间的本地坐标：窗口弹开时缩放可能还是 0，世界坐标量不准
        Vector2 middle = (Vector2)self.localPosition + self.rect.center;
        RectTransform cover = null;
        foreach (Transform child in parent)
        {
            if (child.name != "Hit" || child is not RectTransform hit || hit.rect.height > 160f * Pane.K || !hit.rect.Contains(middle - (Vector2)hit.localPosition)) continue;
            if (cover == null || hit.rect.height * hit.rect.width < cover.rect.height * cover.rect.width) cover = hit;
        }
        ShellStyle style = parent.GetComponent<ShellPaint>() is { } paint ? paint.Style : ShellStyle.None;
        if (cover == null && (parent.rect.height <= 44f * Pane.K || style is ShellStyle.Cell or ShellStyle.Chip or ShellStyle.Slot)) cover = parent;
        if (cover != null)
        {
            _zone = cover;
            _area = cover.rect;
        }
        else if (style is ShellStyle.Card or ShellStyle.CardOn && self.anchoredPosition.y > -20f * Pane.K)
        {
            _zone = parent;
            Rect whole = parent.rect;
            float head = (Pane.CardPadY + Pane.CardHead) * Pane.K;
            _area = new Rect(whole.x, whole.yMax - head, whole.width, head);
        }
    }
}

// 全部会动的图标一起走：每秒看 15 次，没有图标在屏上时什么也不做
public sealed class IconReelHost : MonoBehaviour
{
    private const float Step = 1f / 15f;

    private static readonly List<IconReel> Live = new();
    private static IconReelHost _host;
    private float _next;

    internal static void Add(IconReel reel)
    {
        Live.Add(reel);
        if (_host != null) return;
        var holder = new GameObject("EmpireCraftIconReel");
        DontDestroyOnLoad(holder);
        _host = holder.AddComponent<IconReelHost>();
    }

    internal static void Remove(IconReel reel) => Live.Remove(reel);

    private void Update()
    {
        float now = Time.unscaledTime;
        if (Live.Count == 0 || now < _next) return;
        _next = now + Step;
        Vector2 pointer = Input.mousePosition;
        for (int i = Live.Count - 1; i >= 0; i--) Live[i].Tick(pointer, now);
    }
}
