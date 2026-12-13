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
// 挂在窗口的 Background 上，外壳比它往上多探出 21 单位(原来标题牌探出的那段)，所以 590×380 的窗口外壳是 590×401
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

    // 屏上有没有外壳窗口：没有的时候换字体的补丁直接放行(见 ShellTextPatch)
    public static int Open { get; private set; }

    public static void Attach(Transform background)
    {
        if (background == null || background.GetComponent<ShellFrame>() != null) return;
        background.gameObject.AddComponent<ShellFrame>();
    }

    private void Awake()
    {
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
        _title = bar.Text("", 96f, 0f, right - 2f * ButtonSize - 20f - 96f, HeaderHeight, ShellColors.Cream, 20f);
        _flagged = false;
    }

    private static GameObject Square(Pane parent, float x, float y, string mark, UnityEngine.Events.UnityAction action, string tip)
    {
        Pane button = parent.Sub(x, y, ButtonSize, ButtonSize, "ShellButton").Style(ShellStyle.Slot);
        button.Text(mark, 0f, 0f, ButtonSize, ButtonSize, ShellColors.Hex(0xE8D9AE), 18f, TextAnchor.MiddleCenter);
        button.Hit(0f, 0f, ButtonSize, ButtonSize, action, LM.Get(tip));
        return button.Object;
    }

    private void LateUpdate()
    {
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
