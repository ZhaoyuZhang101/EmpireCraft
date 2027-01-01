using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 帝国窗口与王国窗口共用的骨架：左栏(国旗、君主、目录)与右边一页。
// 新页按参考稿像素直接摆(OpenPage 给出整块画布，998×724)；还没重排的旧页照旧进滚动区(OpenLegacy)，宽 LegacyWidth
// 竖屏(见 TallLayout)没有左栏：目录拆成标题条下的页签与最底下五类，见 RealmShell.Tall.cs
public sealed partial class RealmShell
{
    public const float RailWidth = 150f, BodyTop = 66f, BodyHeight = 722f, MainLeft = 170f, MainWidth = 998f;
    public const float LegacyWidth = 474f;
    private const float LegacyInset = 82f;

    private readonly Transform _background;
    private readonly WideWindowScrollArea _scroll;
    private ShellFrame _frame;
    private Pane _rail, _page, _ask;

    public RealmShell(Transform background)
    {
        _background = background;
        _scroll = background.GetComponent<WideWindowScrollArea>();
        _scroll?.SetLeftInset(LegacyInset);
    }

    private Pane Create(float x, float width, string name)
    {
        Pane pane = Pane.Create(_background, x, BodyTop - ShellFrame.Lift / Pane.K, width, BodyHeight, name);
        pane.Rect.SetAsLastSibling();
        return pane;
    }

    public void Clear()
    {
        Drop(ref _rail);
        Drop(ref _page);
        ForgetTall();
        _frame?.SetTitleRename(null);
        Drop(ref _ask);
    }

    // 盖在整个窗口上的一问：题目、一段说明、一列按钮(末尾总有「取消」)，点按钮或卡外收起。
    // 按钮的 act 为空是灰的(tip 写为什么不行)。如改宗族名时问只改称呼、还是族人一起改姓
    public void Ask(string title, string body, params (string text, string tip, UnityAction act)[] choices)
    {
        Drop(ref _ask);
        Rect area = ((RectTransform)_background).rect;
        float lift = Tall ? 0f : ShellFrame.Lift / Pane.K, width = area.width / Pane.K, height = area.height / Pane.K + lift;
        _ask = Pane.Create(_background, 0f, -lift, width, height, "ShellAsk");
        _ask.Rect.SetAsLastSibling();
        _ask.Fill(0f, 0f, width, height, new Color32(0, 0, 0, 140));
        _ask.Hit(0f, 0f, width, height, () => Drop(ref _ask));
        const float pad = 16f, button = 36f, gap = 8f;
        float wide = Mathf.Min(440f, width - 40f), inner = wide - 2f * pad;
        float said = string.IsNullOrEmpty(body) ? 0f : Mathf.Ceil(Pane.TextWidth(body, 14f) / inner + 0.15f) * 22f;
        int count = choices.Length + 1;
        float tall = pad + 28f + (said > 0f ? 8f + said : 0f) + 14f + count * button + (count - 1) * gap + pad;
        Pane card = _ask.Sub((width - wide) / 2f, Mathf.Max(20f, (height - tall) / 2f), wide, tall, "Card").Style(ShellStyle.Card);
        card.Paint.raycastTarget = true;
        card.Text(title, pad, pad, inner, 28f, ShellColors.Gold, 18f);
        float y = pad + 28f;
        if (said > 0f)
        {
            card.Text(body, pad, y + 8f, inner, said, ShellColors.Muted, 14f, TextAnchor.UpperLeft, true);
            y += 8f + said;
        }
        y += 14f;
        foreach ((string text, string tip, UnityAction act) in choices)
        {
            card.Button(text, pad, y, inner, button, act == null ? null : () =>
            {
                Drop(ref _ask);
                act();
            }, false, act != null, text, tip, 15f);
            y += button + gap;
        }
        card.Button(LMText("shell_cancel"), pad, y, inner, button, () => Drop(ref _ask), true);
    }

    private static void Drop(ref Pane pane)
    {
        if (pane?.Rect != null)
        {
            pane.Object.SetActive(false);
            Object.Destroy(pane.Object);
        }
        pane = null;
    }

    public Pane OpenPage()
    {
        Drop(ref _page);
        _legacy = false;
        _scroll?.SetHidden(true);
        if (Tall) return OpenWideInTall();
        return _page = Create(MainLeft, MainWidth, "ShellPage");
    }

    public void OpenLegacy()
    {
        Drop(ref _page);
        _legacy = true;
        _scroll?.SetTall(Tall ? _frame.Body : null);
        _scroll?.SetHidden(false);
    }

    // 页首一行：左边小签、右边几个带图标的数；返回这一行的高(含下面的空)
    public static float Head(Pane page, (string text, bool on, UnityAction action)[] chips,
        params (string icon, string text, Color32 color, string tip)[] facts)
    {
        float left = page.Chips(0f, 0f, chips);
        float right = page.W;
        foreach ((string icon, string text, Color32 color, string tip) in facts.Reverse())
        {
            float width = 31f + Pane.TextWidth(text) + 2f;
            // 页签多、放不下整条的，只留图标，字进悬停
            if (right - width < left + 8f)
            {
                right -= 30f;
                if (right < left + 8f) break;
                page.Icon(icon, right, 1f, 28f);
                page.Hit(right, 0f, 30f, 30f, null, text, tip);
                right -= 12f;
                continue;
            }
            right -= width;
            page.IconText(icon, text, right, 1f, color);
            if (!string.IsNullOrEmpty(tip)) page.Hit(right, 0f, width, 30f, null, tip);
            right -= 12f;
        }
        return 38f;
    }

    // ───────── 左栏 ─────────
    // 左栏顶上那一块：旗、人、名字下一行小字；已亡的国家没有国家对象，自己填
    public sealed class RailHead
    {
        public Sprite Flag;
        public Color32 Nation;
        public PersonView Person;
        public string Title, Facts, Name, Line;
        public bool Vacant;
        // 不是"旗 + 君主"的窗口(见 Centered)：Portrait 大头像、Icon 大图标，两样都没有就是一面旗；Rival 有值时两面旗对着摆(战争)
        public bool Centered, Portrait;
        public Sprite Icon, Rival;
        public FixedFaction Faction;
        public UnityAction Open;
        // 抬头的名字能改：点名字或角上的笔，就地换成输入框，改了才叫它(窗口改完下一帧重画)
        public UnityAction<string> Rename;
        // 改名框里先填的字，不填用 Name。国家、帝国窗口的抬头是君主，改的是国号：国号在标题条上(横屏见 ShellFrame.SetTitleRename)
        public string RenameText;
        // 左栏最底下的去处(图、字、点了去哪、悬停)：所属国家、换一个、关闭……
        public List<(Sprite icon, string text, UnityAction action, string tip)> Foot;
    }

    // 名字居中的抬头：大头像 / 大图标 / 国旗，下面名字与一行小字
    private static float DrawCentered(Pane rail, RailHead head)
    {
        const float width = RailWidth;
        float picture = head.Rival != null ? 46f : head.Portrait ? 92f : head.Icon != null ? 76f : 86f;
        float lineHeight = Pane.TextWidth(head.Line ?? "", 14f) > width - 16f ? 38f : 20f, height = 10f + picture + 8f + 24f + lineHeight + 8f;
        Pane card = rail.Sub(0f, 0f, width, height, "Identity").Style(ShellStyle.Card);
        if (head.Rival != null)
        {
            card.Picture(head.Flag, 8f, 14f, 54f, 39f);
            card.Icon("swords", width / 2f - 14f, 19f);
            card.Picture(head.Rival, width - 62f, 14f, 54f, 39f);
        }
        else if (head.Portrait) card.Avatar(head.Person, (width - picture) / 2f, 10f, picture, head.Faction);
        else if (head.Icon != null) card.Picture(head.Icon, (width - picture) / 2f, 10f, picture, picture);
        else card.Picture(head.Flag, 15f, 10f, 120f, picture);
        float top = 10f + picture + 8f;
        PixelLabel name = card.Text(head.Name, 6f, top, width - 12f, 24f, head.Vacant ? ShellColors.Orange : ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
        card.Text(head.Line, 6f, top + 24f, width - 12f, lineHeight, ShellColors.Muted, 14f, TextAnchor.MiddleCenter, lineHeight > 20f);
        if (head.Open != null || !string.IsNullOrEmpty(head.Title)) card.Hit(6f, 6f, width - 12f, height - 12f, head.Open, head.Title ?? head.Name, head.Facts);
        if (head.Rename != null)
        {
            UnityAction edit = card.NameEditor(name, head.RenameText ?? head.Name, head.Rename, 5f, top - 3f, width - 10f, 30f);
            card.Icon("brush", width - 29f, 6f, 24f);
            card.Hit(width - 34f, 2f, 32f, 32f, edit, LMText("company_rename"));
            card.Hit(6f, top, width - 12f, 24f, edit, head.Name, LMText("company_rename"));
        }
        return height;
    }

    private static void DrawFoot(Pane rail, RailHead head, float top)
    {
        foreach ((Sprite icon, string text, UnityAction action, string tip) in head.Foot)
        {
            Pane row = rail.Sub(0f, top, RailWidth, FootHeight, "Foot").Style(ShellStyle.Card);
            float at = 10f;
            if (icon != null)
            {
                row.Picture(icon, at, 5f, 32f, 28f);
                at += 38f;
            }
            row.Text(text, at, 0f, RailWidth - at - 8f, FootHeight, ShellColors.Text, 15f, icon == null ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft);
            row.Hit(0f, 0f, RailWidth, FootHeight, action, text, tip);
            top += FootHeight + 6f;
        }
    }

    private const float FootHeight = 38f;

    // rename：国号能改(改的是 title 这个国号，见 RailHead.RenameText)
    public void DrawRail(Kingdom realm, string title, string facts, string year, string current, IEnumerable<RailNavItem> items, UnityAction<string> rename = null)
    {
        PersonView ruler = MilitaryRegency.LeaderOf(realm);
        DrawRail(new RailHead
        {
            Open = MetaColorWindow.CanEdit(realm) ? () => MetaColorWindow.OpenKingdom(realm) : null,
            Flag = KingdomFlagSystem.FlagPicture(realm) ?? KingdomFlagSystem.BadgePicture(realm), Nation = ShellArt.Nation(realm), Person = ruler,
            Title = title, Facts = facts, Name = ruler.Alive ? ruler.Name : LMText("office_vacant"), Line = year, Vacant = !ruler.Alive,
            Rename = rename, RenameText = rename != null ? title : null
        }, current, items);
    }

    public void DrawRail(RailHead head, string current, IEnumerable<RailNavItem> items)
    {
        Drop(ref _rail);
        if (Tall)
        {
            DrawTall(head, current, items);
            return;
        }
        // 名字居中的抬头在左栏就地改；旗 + 君主的抬头改的是国号，在标题条上改
        _frame?.SetTitleRename(head.Centered ? null : head);
        _rail = Create(Pad, RailWidth, "ShellRail");
        Color32 nation = head.Nation;

        float identityHeight = head.Centered ? DrawCentered(_rail, head) : DrawRuler(_rail, head);
        List<RailNavItem> shown = items.Where(item => item is { Visible: true }).ToList();
        float foot = head.Foot == null ? 0f : head.Foot.Count * (FootHeight + 6f);
        float top = identityHeight + 8f, height = BodyHeight - top - foot - (foot > 0f ? 2f : 0f), room = height - 18f;
        if (foot > 0f) DrawFoot(_rail, head, BodyHeight - foot + 6f);
        if (shown.Count == 0) return;
        Pane card = _rail.Sub(0f, top, RailWidth, height, "Nav").Style(ShellStyle.Card);
        float step = Mathf.Max(30f, Mathf.Min(38f, room / shown.Count));
        Pane list = card.Scroll(9f, 9f, RailWidth - 18f, room, step * shown.Count);
        for (int i = 0; i < shown.Count; i++)
        {
            RailNavItem item = shown[i];
            bool on = !item.Leaves && item.Id == current;
            Pane line = list.Sub(0f, i * step, list.W, Mathf.Min(34f, step), "NavRow");
            if (on) line.Style(ShellStyle.NavOn, nation);
            line.Picture(item.Icon, 4f, (line.H - 28f) / 2f, 28f, 28f);
            float count = string.IsNullOrEmpty(item.Count) ? 0f : Pane.TextWidth(item.Count, 13f) + (item.Alarm ? 10f : 4f);
            line.Text(item.Label, 39f, 0f, line.W - 42f - count, line.H, on ? ShellColors.Cream : ShellColors.Text);
            if (count > 0f && item.Alarm)
            {
                Pane alarm = line.Sub(line.W - count - 4f, (line.H - 20f) / 2f, count, 20f, "Alarm");
                alarm.Fill(0f, 0f, count, 20f, ShellColors.Hex(0x96281E));
                alarm.Text(item.Count, 0f, 0f, count, 20f, ShellColors.Cream, 13f, TextAnchor.MiddleCenter);
            }
            else if (count > 0f) line.Text(item.Count, line.W - count - 2f, 0f, count, line.H, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            line.Hit(0f, 0f, line.W, line.H, item.Open, string.IsNullOrEmpty(item.Tip) ? null : item.Label, item.Tip);
        }
    }

    private static float DrawRuler(Pane rail, RailHead head)
    {
        const float flagWidth = 118f, flagHeight = flagWidth * 86f / 120f, identityHeight = 9f + flagHeight + 8f + 44f + 9f;
        Pane identity = rail.Sub(0f, 0f, RailWidth, identityHeight, "Identity").Style(ShellStyle.Card);
        identity.Picture(head.Flag, (RailWidth - flagWidth) / 2f, 9f, flagWidth, flagHeight);
        // 点国旗就去设计国旗(用户 2026-12-17：原来的入口藏得太深)，角上一支笔示意
        if (head.Open != null) identity.Icon("brush", (RailWidth + flagWidth) / 2f - 25f, 9f + flagHeight - 25f, 24f);
        string facts = head.Open == null ? head.Facts : string.IsNullOrEmpty(head.Facts) ? LMText("metaw_open_tip") : head.Facts + "\n" + LMText("metaw_open_tip");
        identity.Hit(8f, 8f, RailWidth - 16f, flagHeight + 4f, head.Open, head.Title, facts);
        float row = 9f + flagHeight + 8f;
        identity.Avatar(head.Person, 11f, row, 44f);
        identity.Text(head.Name, 62f, row + 1f, RailWidth - 70f, 21f, head.Vacant ? ShellColors.Orange : ShellColors.Gold, 14f);
        identity.Text(head.Line, 62f, row + 22f, RailWidth - 70f, 21f, ShellColors.Muted, 14f);
        return identityHeight;
    }

    private const float Pad = 12f;
    private static string LMText(string key) => NeoModLoader.General.LM.Get(key);
}
