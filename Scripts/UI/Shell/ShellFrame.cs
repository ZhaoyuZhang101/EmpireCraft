using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 窗口属于哪个国家：标题条用它的国旗色。没有国家的窗口不用实现，标题条是漆红
public interface IShellRealm
{
    Kingdom ShellRealm { get; }
}

// 模组窗口统一的外壳：底框、国旗色菱格标题条、标题、返回/说明/关闭三个方钮，盖掉加载器窗口自带的框。
// 挂在窗口的 Background 上，外壳比它往上多探出 21 单位(原来标题牌探出的那段)，所以 590×380 的窗口外壳是 590×401。
// 竖屏时(见 TallLayout)把 Background 改成铺满屏幕的一列，标题条换成竖屏的；转回横屏照原样恢复
public sealed class ShellFrame : MonoBehaviour
{
    public const float Lift = 21f;
    private const float Pad = 12f, HeaderHeight = 46f, ButtonSize = 28f;

    private RectTransform _background;
    private ScrollWindow _window;
    private IShellRealm _realm;
    private Pane _frame;
    private ShellPaint _header;
    private PixelLabel _title;
    private Image _flag;
    private GameObject _back;
    private Vector2 _size;
    private Kingdom _shownRealm;
    private bool _flagged;
    // 横屏标题条上的国号能改(国家、帝国窗口：左栏抬头是君主，国号只写在标题条上)，见 SetTitleRename
    private RealmShell.RailHead _named;
    private Pane _wideBar, _pen;
    private string _penFor;
    private float _titleWidth;
    private const string PenStale = "\0";

    // ───────── 竖屏 ─────────
    // 标题条(安全区以下)多高、两头的方钮多大
    public const float TallHeader = 56f;
    private const float TallButton = 44f;

    private struct Seat
    {
        public Vector2 AnchorMin, AnchorMax, Pivot, Position, Size;
        public Vector3 Scale;
    }

    private bool _ready, _tall, _tagStale, _tagBack;
    // 眼下的外壳、页面照哪一版尺寸画的(TallLayout.Version)
    private int _layout;
    private Seat _wide;
    private Pane _bar, _tag;
    private RealmShell.RailHead _head;
    private Kingdom _tagRealm;

    // 竖屏时正文能用的那块(设计像素)；有页签、底栏的由 RealmShell 收窄
    public Rect Body { get; set; }

    // 屏上有没有外壳窗口：没有的时候换字体的补丁直接放行(见 ShellTextPatch)
    public static int Open { get; private set; }

    public static void Attach(Transform background)
    {
        if (background == null || background.GetComponent<ShellFrame>() != null) return;
        background.gameObject.AddComponent<ShellFrame>();
    }

    private void Awake() => Prepare();

    // 头一回打开时窗口的 OnEnable 先于这里的 Awake，画页面的要量尺寸，提前备好
    private void Prepare()
    {
        if (_ready) return;
        _ready = true;
        _background = (RectTransform)transform;
        _window = GetComponentInParent<ScrollWindow>(true);
        _realm = GetComponentInParent<IShellRealm>(true);
        HideOldFrame();
    }

    private void OnEnable() => Open++;
    private void OnDisable() => Open--;

    private void HideOldFrame()
    {
        Image old = GetComponent<Image>();
        if (old != null) old.enabled = false;
        Transform root = _window != null ? _window.transform : transform.parent;
        Blank(transform.Find("TitleBackground"));
        Blank(root?.Find("CloseBackground"));
        if (_window == null) return;
        if (_window.titleText != null) _window.titleText.enabled = false;
        if (_window._back_button_container != null) _window._back_button_container.transform.localScale = Vector3.zero;
    }

    private static void Blank(Transform target)
    {
        if (target != null) target.localScale = Vector3.zero;
    }

    // 背景板照眼下的版面摆好，外壳跟着换；画页面前必须先叫一次(RealmShell 代劳)
    public void Fit()
    {
        Prepare();
        bool tall = TallLayout.On;
        if (tall)
        {
            if (!_tall)
                _wide = new Seat
                {
                    AnchorMin = _background.anchorMin, AnchorMax = _background.anchorMax, Pivot = _background.pivot, Position = _background.anchoredPosition,
                    Size = _background.sizeDelta, Scale = _background.localScale
                };
            SeatTall();
        }
        else if (_tall)
        {
            _background.anchorMin = _wide.AnchorMin;
            _background.anchorMax = _wide.AnchorMax;
            _background.pivot = _wide.Pivot;
            _background.sizeDelta = _wide.Size;
            _background.anchoredPosition = _wide.Position;
            _background.localScale = _wide.Scale;
        }
        bool stale = _frame?.Rect == null || tall != _tall || tall && _layout != TallLayout.Version;
        _tall = tall;
        _layout = TallLayout.Version;
        if (!stale) return;
        if (tall) BuildTall();
        else Build();
    }

    // 盖满画布正中一列。窗口根物体开窗时横着滑进来、停住后还偏下 6 单位，竖向的那点抵掉
    private void SeatTall()
    {
        _background.anchorMin = _background.anchorMax = _background.pivot = new Vector2(0.5f, 0.5f);
        _background.sizeDelta = new Vector2(TallLayout.W * Pane.K, TallLayout.H * Pane.K);
        float scale = TallLayout.ScaleIn(CanvasMain.instance.canvas_windows);
        if (!Mathf.Approximately(_background.localScale.x, scale)) _background.localScale = new Vector3(scale, scale, 1f);
        var seat = new Vector3(0f, -_background.parent.localPosition.y, 0f);
        if (_background.localPosition != seat) _background.localPosition = seat;
    }

    private void BuildTall()
    {
        if (_frame != null) Destroy(_frame.Object);
        _tag = null;
        _size = _background.rect.size;
        float header = TallLayout.Top + TallHeader;
        _frame = Pane.Create(transform, 0f, 0f, TallLayout.W, TallLayout.H, "ShellFrame");
        _frame.Fill(0f, 0f, TallLayout.W, TallLayout.H, ShellColors.Body);
        _frame.Paint.raycastTarget = true;
        _frame.Object.AddComponent<LayoutElement>().ignoreLayout = true;
        _frame.Rect.SetAsFirstSibling();
        // 标题条铺到屏边：上、左、右三道边线留在屏外，只留底下那道金线
        _header = _frame.Sub(-4f, -4f, TallLayout.W + 8f, header + 4f, "ShellHeader").Style(ShellStyle.Header).Paint;
        _bar = _frame.Sub(0f, TallLayout.Top, TallLayout.W, TallHeader, "ShellBar");
        float top = (TallHeader - TallButton) / 2f;
        Square(_bar, TallLayout.W - TallButton - 6f, top, "×", () => ScrollWindow.hideAllEvent(), null, TallButton);
        _back = Square(_bar, 6f, top, "‹", WindowHistory.clickBack, null, TallButton);
        Body = new Rect(RealmShell.TallPad, header + RealmShell.TallPad, TallLayout.W - 2f * RealmShell.TallPad,
            TallLayout.H - header - TallLayout.Bottom - 2f * RealmShell.TallPad);
        _tagStale = true;
    }

    // 竖屏没有左栏：抬头(旗或人、名字下一行小字)挪到标题条里
    public void SetHead(RealmShell.RailHead head)
    {
        _head = head;
        _tagStale = true;
    }

    private void LateTall()
    {
        SeatTall();
        Text title = _window != null ? _window.titleText : null;
        if (title != null && title.enabled) title.enabled = false;
        string name = title != null ? title.text : "";
        Kingdom realm = _realm?.ShellRealm;
        if (realm?.data == null) realm = null;
        bool back = WindowHistory.canReturnWindowBack();
        if (!_tagStale && _tag?.Rect != null && back == _tagBack && realm == _tagRealm && _title.Text == name) return;
        _tagStale = false;
        _tagBack = back;
        _tagRealm = realm;
        if (_back.activeSelf != back) _back.SetActive(back);
        DrawTag(name, realm);
    }

    private void DrawTag(string name, Kingdom realm)
    {
        if (_tag?.Rect != null) Destroy(_tag.Object);
        _header.Nation = realm == null && _head is { Nation: { a: > 0 } nation } ? nation : ShellArt.Nation(realm);
        float from = _tagBack ? 58f : 10f, width = TallLayout.W - TallButton - 14f - from, left = 0f;
        _tag = _bar.Sub(from, 0f, width, TallHeader, "ShellTag");
        bool icon = _head is { Centered: true, Rival: null } && _head.Icon != null;
        Sprite picture = icon ? _head.Icon : _head?.Flag;
        if (picture == null && realm != null) picture = GeneralSystems.KingdomFlagSystem.FlagPicture(realm);
        if (_head is { Centered: true, Portrait: true, Rival: null })
        {
            _tag.Avatar(_head.Person, 0f, 7f, 42f, _head.Faction);
            left = 52f;
        }
        else if (picture != null)
        {
            _tag.Picture(picture, 0f, icon ? 9f : 11f, icon ? 38f : 46f, icon ? 38f : 34f);
            left = icon ? 48f : 56f;
        }
        string line = TagLine(name);
        bool two = line.Length > 0;
        if (_head?.Rename != null) width -= 40f;
        _title = _tag.Text(name, left, two ? 7f : 0f, width - left, two ? 26f : TallHeader, ShellColors.Cream, 20f);
        if (two) _tag.Text(line, left, 32f, width - left, 18f, ShellColors.Alpha(ShellColors.Cream, 0.75f), 14f);
        if (_head == null) return;
        string about = _head.Title ?? _head.Name;
        if (_head.Open != null && left > 0f) _tag.Hit(0f, 0f, left - 4f, TallHeader, _head.Open, about, _head.Facts);
        if (!string.IsNullOrEmpty(_head.Facts)) _tag.Hit(_head.Open != null ? left : 0f, 0f, width - (_head.Open != null ? left : 0f), TallHeader, null, about, _head.Facts);
        if (_head.Rename == null) return;
        _tag.Icon("brush", width + 6f, (TallHeader - 28f) / 2f);
        _tag.Hit(width, 0f, 40f, TallHeader, _tag.NameEditor(_title, _head.RenameText ?? _head.Name, _head.Rename, left, two ? 1f : 10f, width - left, 32f),
            LM.Get("company_rename"));
    }

    // 横屏：标题条上的国号后面跟一支笔，点国号或笔就地改(head 为空收起)。窗口每次重画都会再叫，国号没变就不重摆，免得打到一半被拆掉
    public void SetTitleRename(RealmShell.RailHead head)
    {
        RealmShell.RailHead named = head?.Rename != null ? head : null;
        if ((named == null) != (_named == null) || named?.RenameText != _named?.RenameText) _penFor = PenStale;
        _named = named;
    }

    private void DrawPen(string key)
    {
        _penFor = key;
        if (_pen?.Rect != null) Destroy(_pen.Object);
        _pen = null;
        if (_named == null || _wideBar?.Rect == null || _title == null) return;
        float left = _title.rectTransform.anchoredPosition.x / Pane.K;
        string text = _title.Text ?? "";
        float shown = Mathf.Min(Pane.TextWidth(text, 20f), _titleWidth - 34f);
        _pen = _wideBar.Sub(left, 0f, _titleWidth, HeaderHeight, "TitleRename");
        _pen.Icon("brush", shown + 6f, (HeaderHeight - 24f) / 2f, 24f);
        UnityEngine.Events.UnityAction edit = _pen.NameEditor(_title, _named.RenameText ?? text, typed => _named?.Rename?.Invoke(typed), -6f,
            (HeaderHeight - 32f) / 2f, Mathf.Min(_titleWidth, Mathf.Max(280f, shown + 60f)), 32f);
        _pen.Hit(0f, 0f, shown + 36f, HeaderHeight, edit, text, LM.Get("company_rename"));
    }

    // 第二行小字：抬头的名字(君主、文化名……) · 抬头的小字(年号、几国几城)
    private string TagLine(string title)
    {
        if (_head == null) return "";
        string name = _head.Name == title ? null : _head.Name;
        return string.IsNullOrEmpty(name) ? _head.Line ?? "" : string.IsNullOrEmpty(_head.Line) ? name : name + " · " + _head.Line;
    }

    private void Build()
    {
        if (_frame != null) Destroy(_frame.Object);
        _size = _background.rect.size;
        float width = _size.x / Pane.K, height = (_size.y + Lift) / Pane.K;
        _frame = Pane.Create(transform, 0f, -Lift / Pane.K, width, height, "ShellFrame").Style(ShellStyle.Window);
        _frame.Paint.raycastTarget = true;
        _frame.Object.AddComponent<LayoutElement>().ignoreLayout = true;
        _frame.Rect.SetAsFirstSibling();

        Pane bar = _frame.Sub(Pad, Pad, width - 2f * Pad, HeaderHeight, "ShellHeader").Style(ShellStyle.Header);
        _header = bar.Paint;
        float right = bar.W - 9f, top = (HeaderHeight - ButtonSize) / 2f;
        Square(bar, right - ButtonSize, top, "×", () => ScrollWindow.hideAllEvent(), "shell_close");
        Square(bar, right - 2f * ButtonSize - 6f, top, "?", () => ScrollWindow.showWindow("GuideWindow"), "shell_help");
        _back = Square(bar, 9f, top, "‹", WindowHistory.clickBack, "shell_back");
        _flag = bar.Picture(null, 46f, 8f, 42f, 30f);
        _titleWidth = right - 2f * ButtonSize - 20f - 96f;
        _title = bar.Text("", 96f, 0f, _titleWidth, HeaderHeight, ShellColors.Cream, 20f);
        _wideBar = bar;
        _pen = null;
        _penFor = PenStale;
        _flagged = false;
    }

    private static GameObject Square(Pane parent, float x, float y, string mark, UnityEngine.Events.UnityAction action, string tip, float size = ButtonSize)
    {
        Pane button = parent.Sub(x, y, size, size, "ShellButton").Style(ShellStyle.Slot);
        button.Text(mark, 0f, 0f, size, size, ShellColors.Hex(0xE8D9AE), size > ButtonSize ? 24f : 18f, TextAnchor.MiddleCenter);
        button.Hit(0f, 0f, size, size, action, tip == null ? null : LM.Get(tip));
        return button.Object;
    }

    private void LateUpdate()
    {
        // 设置里换了版式、电脑上把游戏窗口拉成竖的：尺寸停住后整页照新版面重画
        if ((_tall || TallLayout.On) && _layout != TallLayout.Version && TallLayout.Settled)
        {
            Fit();
            GetComponentInParent<IShellRedraw>(true)?.RedrawShell();
        }
        if (_tall)
        {
            LateTall();
            return;
        }
        Rect rect = _background.rect;
        if (rect.width < 100f || rect.height < 60f) return;
        if (_frame == null || _frame.Rect == null || _size != rect.size) Build();

        // 画布装不下(窄屏)时整窗缩小
        var canvas = _background.GetComponentInParent<Canvas>()?.rootCanvas.transform as RectTransform;
        if (canvas != null)
        {
            float fit = Mathf.Min(1f, (canvas.rect.width - 8f) / rect.width, (canvas.rect.height - 6f) / (rect.height + Lift));
            if (fit > 0.1f && !Mathf.Approximately(_background.localScale.x, fit)) _background.localScale = new Vector3(fit, fit, 1f);
        }

        if (_window?.titleText != null)
        {
            if (_window.titleText.enabled) _window.titleText.enabled = false;
            _title.Text = _window.titleText.text;
        }
        string pen = _named == null ? null : _title.Text + "|" + _title.rectTransform.anchoredPosition.x;
        if (pen != _penFor) DrawPen(pen);
        bool back = WindowHistory.canReturnWindowBack();
        if (_back.activeSelf != back) _back.SetActive(back);

        Kingdom realm = _realm?.ShellRealm;
        if (realm?.data == null) realm = null;
        if (_flagged && realm == _shownRealm) return;
        _flagged = true;
        _shownRealm = realm;
        _header.Nation = ShellArt.Nation(realm);
        Sprite flag = realm == null ? null : GeneralSystems.KingdomFlagSystem.FlagPicture(realm);
        _flag.sprite = flag;
        _flag.color = flag == null ? Color.clear : Color.white;
        _title.rectTransform.anchoredPosition = new Vector2((flag == null ? 48f : 96f) * Pane.K, 0f);
    }
}
