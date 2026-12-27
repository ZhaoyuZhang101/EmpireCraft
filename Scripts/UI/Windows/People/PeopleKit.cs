using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 宗族、人物、名臣、任命这几个窗口共用的小件(坐标同 Pane：参考稿像素)
internal static class PeopleKit
{
    public static readonly Color32 Violet = ShellColors.Hex(0xC9A7E8);

    // 旧代码里的颜色是十六进制字，换成颜色值
    public static Color32 Tone(string hex) => ColorUtility.TryParseHtmlString(hex ?? "", out Color color) ? (Color32)color : ShellColors.Text;

    // 图标签的另一种：图不在外壳图标里的(物种、国旗)
    public static float SpriteChip(this Pane pane, Sprite icon, float x, float y, bool on, UnityAction action, string tip)
    {
        const float width = 44f;
        Pane chip = pane.Sub(x, y, width, 30f, "Chip").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
        chip.Picture(icon, 6f, 3f, width - 12f, 24f, !on);
        chip.Hit(0f, 0f, width, 30f, action, tip);
        return width;
    }

    // 民间选秀(任命窗口的后宫官位、人物档案的纳后宫共用)：平时一个图标，名单空着时底下再给一个带字的
    public static void MusterIcon(this Pane pane, float x, float y, string blocker, UnityAction action) =>
        pane.IconButton("bride", x, y, 44f, 30f, action, LM.Get("harem_muster"), LM.Get(blocker ?? "harem_muster_tip"), "+", blocker == null);

    public static void MusterButton(this Pane pane, float middle, float y, string blocker, UnityAction action)
    {
        float width = Pane.TextWidth(LM.Get("harem_muster"), 16f) + 36f;
        pane.Button(LM.Get("harem_muster"), middle - width / 2f, y, width, 34f, action, enabled: blocker == null, title: LM.Get("harem_muster"),
            body: LM.Get(blocker ?? "harem_muster_tip"));
    }

    public static void MusterTold(int count) =>
        WorldTip.showNow(count > 0 ? string.Format(LM.Get("harem_muster_done"), count) : LM.Get("harem_muster_none"), false, "top", 3f);

    // 折行的长文放不下时截短加"…"
    public static string Fit(string text, float width, float size, float height)
    {
        if (string.IsNullOrEmpty(text) || ShellText.HeightOf(text, width, size) <= height) return text;
        string plain = RichChar.Plain(text);
        int low = 0, high = plain.Length;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (ShellText.HeightOf(plain.Substring(0, middle) + "…", width, size) <= height) low = middle;
            else high = middle - 1;
        }
        return plain.Substring(0, low) + "…";
    }

    // 原版特质格：图标与悬停说明照原版人物窗口
    private const float ButtonSize = 28f;

    public static void Trait(this Pane pane, string id, float x, float y, float size)
    {
        ActorTrait asset = string.IsNullOrEmpty(id) ? null : AssetManager.traits?.get(id);
        ActorTraitButton prefab = asset == null ? null : Resources.Load<ActorTraitButton>("ui/unit_window_elements/ActorTraitButton");
        if (prefab == null) return;
        Pane cell = pane.Cell(x, y, size, size);
        GameObject made = Object.Instantiate(prefab.gameObject, cell.Rect, false);
        var rect = (RectTransform)made.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(ButtonSize, ButtonSize);
        rect.localScale = Vector3.one * ((size * Pane.K - 2f) / ButtonSize);
        if (made.TryGetComponent(out DraggableLayoutElement drag)) drag.enabled = false;
        var button = made.GetComponent<ActorTraitButton>();
        button.load(id);
        IconReel.Follow(button.image, rect);
        button.unlockElement();
        button.fillTooltipData(asset);
    }

    // 一格格排开，放不下的写"+几"；返回占的高
    public static float Traits(this Pane pane, IReadOnlyList<string> ids, float x, float y, float width, float size, int rows)
    {
        const float gap = 5f;
        int columns = Mathf.Max(1, Mathf.FloorToInt((width + gap) / (size + gap))), room = columns * rows;
        int shown = ids.Count > room ? room - 1 : ids.Count;
        for (int i = 0; i < shown; i++) pane.Trait(ids[i], x + i % columns * (size + gap), y + i / columns * (size + gap), size);
        if (shown < ids.Count)
        {
            float left = x + shown % columns * (size + gap), top = y + shown / columns * (size + gap);
            pane.Text("+" + (ids.Count - shown), left, top, size, size, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            pane.Hit(left, top, size, size, null, "+" + (ids.Count - shown), string.Join(" · ", ids.Skip(shown).Select(TraitName)));
        }
        return Mathf.Ceil(Mathf.Min(ids.Count, room) / (float)columns) * (size + gap);
    }

    public static string TraitName(string id)
    {
        ActorTrait asset = AssetManager.traits?.get(id);
        string key = asset?.getLocaleID();
        if (string.IsNullOrEmpty(key)) key = "trait_" + id;
        return LM.Has(key) ? LM.Get(key) : id;
    }

    // ───────── 谋划 ─────────
    public static bool CanScheme(PersonView person) =>
        person.Alive && person.Adult && person.Kingdom?.data != null && !person.Kingdom.isRekt();

    // 打开他本国的谋划页并选好他；matter 有值连事也选好
    public static void Scheme(PersonView person, string matter = null)
    {
        if (!CanScheme(person)) return;
        SchemePage.Ask(person, matter);
        KingdomOverviewWindow.Open(person.Kingdom, KingdomOverviewWindow.Schemes);
    }

    // ───────── 编年 ─────────
    public const float TimeStep = 34f, YearStep = 32f;

    // 一条：日子、图标、事；tag 是右边的结果小字，extra 是右边另一处去处(翻史书)
    public static void TimeRow(this Pane pane, float y, float width, string date, Sprite icon, string text, Color32 color, UnityAction action = null,
        string tag = null, Color32? tagColor = null, UnityAction extra = null, string extraTip = null, float dateWidth = 74f)
    {
        Pane row = pane.Cell(0f, y, width, TimeStep - 4f);
        row.Text(date, 8f, 0f, dateWidth, row.H, ShellColors.Muted, 13f);
        float left = 12f + dateWidth, right = width - 8f;
        if (icon != null)
        {
            row.Picture(icon, left, 3f, 24f, 24f);
            left += 30f;
        }
        if (extra != null) right -= 30f;
        if (!string.IsNullOrEmpty(tag))
        {
            float wide = Pane.TextWidth(tag, 13f) + 4f;
            row.Text(tag, right - wide, 0f, wide, row.H, tagColor ?? ShellColors.Gold, 13f, TextAnchor.MiddleRight);
            right -= wide + 6f;
        }
        row.Text(text, left, 0f, right - left, row.H, color, 15f);
        row.Hit(0f, 0f, extra != null ? width - 36f : width, row.H, action, date, RichChar.Plain(text ?? ""));
        if (extra == null) return;
        row.Icon("book", width - 34f, 1f);
        row.Hit(width - 36f, 0f, 36f, row.H, extra, extraTip ?? LM.Get("clan_card_annals"));
    }

    // 年份小标题(高 YearStep)
    public static void YearMark(this Pane pane, float y, float width, string year)
    {
        float wide = Pane.TextWidth(year, 17f) + 4f;
        pane.Text(year, 0f, y, wide, 28f, ShellColors.Gold, 17f);
        pane.Fill(wide + 8f, y + 14f, width - wide - 8f, 2f, ShellColors.Rule);
    }

    // 人生事件归哪一类(图标签筛)与自己的图标
    public static (string group, string icon) EventLook(string key)
    {
        key ??= "";
        bool Any(params string[] words) => words.Any(word => key.IndexOf(word, global::System.StringComparison.Ordinal) >= 0);
        // 在位大事并进生平的几类(见 LifeChronicle)
        if (key == "reign_throne") return ("imperial_seal", "crown");
        if (key is "reign_land" or "reign_dipl" or "reign_inst" or "reign_person") return ("hu", "imperial_seal");
        if (Any("became_emperor", "king_of_romans", "hostage_crowned", "installed_by", "became_puppet")) return ("imperial_seal", "crown");
        if (Any("peerage", "tributary_title", "elector", "new_year_name")) return ("imperial_seal", "imperial_seal");
        if (Any("law_convicted", "impeached", "imperial_ban", "excommunicated", "deposed")) return ("chain", "chain");
        if (Any("captive", "hostage")) return ("chain", "chain");
        if (Any("war_", "triumph", "coup")) return ("swords", "swords");
        if (Any("exam", "culture_reform", "life_study")) return ("open_book", "open_book");
        if (Any("married", "concubine", "child_born", "born", "family")) return ("phoenix", "phoenix");
        if (Any("faction")) return ("hu", "banners");
        if (Any("office", "cabinet", "minister", "senator", "council")) return ("hu", "hu");
        return ("tablet", "tablet");
    }

    // 输入框在自己的回调里不能当场重画(会把自己拆掉)：下一帧再画
    public static void Later(this MonoBehaviour owner, global::System.Action redraw)
    {
        if (owner.gameObject.activeInHierarchy) owner.StartCoroutine(NextFrame(redraw));
    }

    private static IEnumerator NextFrame(global::System.Action redraw)
    {
        yield return null;
        redraw();
    }
}
