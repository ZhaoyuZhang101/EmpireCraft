using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// AI 执政的徽记：挂在地图国名、铭牌的正上方(用户 2026-12-16 "ai接管的国家铭牌要有显示""这个ai应该做成市面上的ai的图标""放在铭牌上方")。
// 图形是所用那家 AI 的，外圈颜色是状态：青 = 执政中，金 = 正在筹划(一明一暗)，灰 = 没有回话。图由 Tools/IconForge/ai_badge_forge.py 画。
// 悬停看方略、今年、下次；点它进「AI 执政」页(见 CorpsPatch.BeforeInspectClick)
public sealed class AiRulerBadge : MonoBehaviour
{
    public const string TooltipType = "empirecraft_ai_ruler";
    private const string Think = "think";
    // 地图国名上的徽记照字高走，落到屏幕上不小于、不大于这么多像素
    private const float LeastPixels = 22f, MostPixels = 46f, PlateSize = 34f, TipRefresh = 1f;

    private static readonly List<AiRulerBadge> Shown = new();
    private static readonly Dictionary<NameplateText, AiRulerBadge> Plates = new();
    private static readonly object TipOwner = new();
    private static AiRulerBadge _hover;
    private static int _frame = -1;
    private static float _tipAt;

    private Image _image;
    private Kingdom _realm;
    private NameplateText _plate;

    public static bool Hovering => _hover != null;

    // 鼠标指着哪一国的徽记(地图上据此亮出它的方略、军令，见 AiRulerMap)
    public static Kingdom HoverRealm => _hover == null ? null : _hover._realm;

    // ───────── 状态 ─────────
    private static AiRulerSeat SeatOf(Kingdom realm) =>
        AiRulerBook.Seats.Count == 0 || realm?.data == null || realm.isRekt() ? null : AiRulerBook.Of(realm) is { active: true } seat ? seat : null;

    public static string StateOf(AiRulerSeat seat) => AiRuler.Thinking(seat) ? Think : seat.failed.Length > 0 ? "off" : "on";

    public static Sprite Picture(string provider, string state)
    {
        Sprite found = SpriteTextureLoader.getSprite($"ui/shell/ai/{provider}_{state}");
        return found != null ? found : SpriteTextureLoader.getSprite($"ui/shell/ai/custom_{state}");
    }

    public static Sprite Picture(AiRulerSeat seat) => Picture(AiRuler.ProviderOf(seat)?.id ?? "custom", StateOf(seat));

    public static string StateText(AiRulerSeat seat) => StateOf(seat) switch
    {
        Think => LM.Get("ai_ruler_state_think"),
        "off" => LM.Get("ai_ruler_state_off"),
        _ => string.Format(LM.Get("ai_ruler_state_on"), LM.Get("ai_ruler_person_" + seat.person))
    };

    // 铭牌第二行；不归 AI 管的为空
    public static string PlateLine(Kingdom realm) => SeatOf(realm) is not { } seat ? null
        : $"<color={(StateOf(seat) switch { Think => "#F0C860", "off" => "#A3A79B", _ => "#7FD8C8" })}>{StateText(seat)}</color>";

    // ───────── 挂上 ─────────
    private static AiRulerBadge Make(Transform parent)
    {
        var made = new GameObject("AiRulerBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
        made.transform.SetParent(parent, false);
        made.GetComponent<LayoutElement>().ignoreLayout = true;
        var badge = made.AddComponent<AiRulerBadge>();
        badge._image = made.GetComponent<Image>();
        badge._image.raycastTarget = false;
        badge._image.preserveAspect = true;
        RectTransform rect = badge._image.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        return badge;
    }

    private void Dress(Kingdom realm, AiRulerSeat seat, float alpha)
    {
        _realm = realm;
        Sprite sprite = Picture(seat);
        if (_image.sprite != sprite) _image.sprite = sprite;
        float pulse = StateOf(seat) == Think ? 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f)) : 1f;
        _image.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha * pulse));
        if (!gameObject.activeSelf) gameObject.SetActive(true);
    }

    // 地图国名：text 是那一行字，height 是字高(text 自己的单位)，pixel 是一个单位落到屏幕上的像素。
    // 徽记摆在字的上缘中间，不跟着字歪
    public static void OnLabel(ref AiRulerBadge badge, RectTransform text, Kingdom realm, float height, float rise, float pixel, float alpha)
    {
        if (SeatOf(realm) is not { } seat || alpha <= 0.02f || pixel <= 0f)
        {
            if (badge != null && badge.gameObject.activeSelf) badge.gameObject.SetActive(false);
            return;
        }
        if (badge == null) badge = Make(text);
        float size = Mathf.Clamp(height * pixel * 0.85f, LeastPixels, MostPixels) / pixel;
        RectTransform rect = badge._image.rectTransform;
        rect.sizeDelta = new Vector2(size, size);
        rect.anchoredPosition = new Vector2(0f, height * 0.5f + Mathf.Max(0f, rise) + size * 0.5f);
        rect.localRotation = Quaternion.Inverse(text.localRotation);
        rect.SetAsLastSibling();
        badge.Dress(realm, seat, alpha);
    }

    // 铭牌(对象池里循环用的)：每次备好牌子时按这块现在是谁家的，挂上或摘掉
    public static void OnPlate(NameplateText plate, Kingdom realm)
    {
        AiRealmMark.OnPlate(plate, realm);
        AiRulerSeat seat = SeatOf(realm);
        if (seat == null && Plates.Count == 0) return;
        if (!Plates.TryGetValue(plate, out AiRulerBadge badge) || badge == null)
        {
            if (seat == null) return;
            foreach (NameplateText gone in Plates.Keys.Where(key => key == null).ToList()) Plates.Remove(gone);
            Plates[plate] = badge = Make(plate.transform);
            badge._plate = plate;
            badge._image.rectTransform.sizeDelta = new Vector2(PlateSize, PlateSize);
        }
        if (seat == null)
        {
            if (badge.gameObject.activeSelf) badge.gameObject.SetActive(false);
            return;
        }
        badge.Dress(realm, seat, 1f);
    }

    // ───────── 悬停与点开 ─────────
    private void OnEnable() => Shown.Add(this);

    private void OnDisable()
    {
        Shown.Remove(this);
        if (_hover == this) Leave();
    }

    private static void Leave()
    {
        _hover = null;
        Tooltip.hideTooltip(null, true, string.Empty);
    }

    private void LateUpdate()
    {
        if (_plate != null && _plate._background_image != null)
        {
            RectTransform back = _plate._background_image.rectTransform;
            transform.position = back.TransformPoint(new Vector3(back.rect.center.x, back.rect.yMax + PlateSize * 0.42f, 0f));
            transform.SetAsLastSibling();
        }
        if (_frame == Time.frameCount) return;
        _frame = Time.frameCount;
        Track();
    }

    private static void Track()
    {
        AiRulerBadge found = null;
        if (!ScrollWindow.isWindowActive() && !World.world.isOverUI())
        {
            Vector3 mouse = Input.mousePosition;
            foreach (AiRulerBadge badge in Shown)
            {
                Canvas canvas = badge._image.canvas;
                Camera camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                if (RectTransformUtility.RectangleContainsScreenPoint(badge._image.rectTransform, mouse, camera)) found = badge;
            }
        }
        if (found != _hover)
        {
            if (found == null) Leave();
            _hover = found;
            _tipAt = -TipRefresh;
        }
        if (_hover == null || Input.GetMouseButton(0) || Time.unscaledTime - _tipAt < TipRefresh) return;
        _tipAt = Time.unscaledTime;
        Tooltip.show(TipOwner, TooltipType, new TooltipData { kingdom = _hover._realm, tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false });
    }

    // 点了一下：答 true 是这里接了
    public static bool TryClick()
    {
        Kingdom realm = _hover == null ? null : _hover._realm;
        if (realm?.data == null || realm.isRekt()) return false;
        Leave();
        KingdomOverviewWindow.Open(realm, KingdomOverviewWindow.AiRule);
        return true;
    }

    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Kingdom realm = data?.kingdom;
        if (SeatOf(realm) is not { } seat) return;
        tooltip.clear();
        tooltip.name.text = $"{realm.GetKingdomName()} · {LM.Get("ai_ruler_person_" + seat.person)}";
        void Line(string key, string value, string color) =>
            tooltip.addLineText(LM.Get(key), value, color, pPercent: false, pLocalize: false, pLimitValue: 60);
        Line("ai_ruler_tip_state", StateText(seat), StateOf(seat) switch { Think => "#F0C860", "off" => "#A3A79B", _ => "#7FD8C8" });
        Line("ai_ruler_tip_model", ScribeSettings.Current.AccountOf(AiRuler.ProviderOf(seat)).model, "#C9C3B2");
        AiRulerDecision last = seat.decisions.LastOrDefault();
        if (last != null && last.title.Length > 0) Line("ai_ruler_tip_last", last.title, "#E8C35A");
        Line("ai_ruler_tip_next", NextText(seat), "#C9C3B2");
        if (seat.strategy.Length > 0) tooltip.addDescription("\n" + seat.strategy);
    }

    // 下次议政在哪年
    public static string NextText(AiRulerSeat seat) =>
        AiRuler.Thinking(seat) ? LM.Get("ai_ruler_state_think") : seat.pending.Length > 0 ? LM.Get("ai_ruler_soon")
            : string.Format(LM.Get("ai_ruler_year"), Date.getYear(seat.next_at));
}
