using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell.Pages;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 国牌：竖屏时点地图上一国，先从神力栏上沿推出一张小牌，地图照样看得见；往上一拉、点「国务」或再点一次那一国才开整页，往下一拉收起
public static class NationPlate
{
    private const float Height = Sheet.Grip + 176f, RefreshSeconds = 2f;

    private static Kingdom _kingdom;
    private static Empire _empire;
    private static Pane _layer;
    private static Sheet _sheet;
    private static float _drawnAt;
    // 点了别处(海上、无主地)就收：哪一帧问过要不要出牌，哪一帧在牌外点了一下
    private static int _askedAt = -1, _tappedAt = -1;
    private static Vector2 _pressedAt;
    private static bool _pressedHere;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Alive(Empire empire) => empire?.data != null && !empire.isRekt() && !empire.IsArchived() && Alive(empire.CoreKingdom);

    private static bool Shown => _layer?.Rect != null && _sheet != null && !_sheet.Closing;

    // 点了地图上一国：该出牌就出并返回真；横屏、窗口开着、正亮着这一国的牌时返回假，照旧开窗口
    public static bool Take(Kingdom kingdom) => Alive(kingdom) && !kingdom.isNeutral() && Show(kingdom, null);
    public static bool Take(Empire empire) => Alive(empire) && Show(empire.CoreKingdom, empire);

    private static bool Show(Kingdom kingdom, Empire empire)
    {
        _askedAt = Time.frameCount;
        if (!TallLayout.On || ScrollWindow.isWindowActive() || Shown && _kingdom == kingdom && _empire == empire) return false;
        Close();
        PowerDrawer.Close();
        _kingdom = kingdom;
        _empire = empire;
        _tappedAt = -1;
        _pressedHere = false;
        _layer = TallCanvas.Map("NationPlate");
        _sheet = Sheet.Open(_layer, new[] { Height }, TallCanvas.BarHeight(), Draw, Close, OpenPage);
        return true;
    }

    public static void Close()
    {
        if (_layer?.Rect != null) Object.Destroy(_layer.Object);
        _layer = null;
        _sheet = null;
        _kingdom = null;
        _empire = null;
    }

    public static void Tick()
    {
        if (_layer == null) return;
        if (ScrollWindow.isWindowActive() || !Alive(_kingdom) || _empire != null && !Alive(_empire))
        {
            Close();
            return;
        }
        if (TappedElsewhere())
        {
            _sheet.Fold();
            return;
        }
        // 正按着、拖着时不换牌面
        if (_sheet == null || _sheet.Closing || Time.unscaledTime - _drawnAt < RefreshSeconds || Input.GetMouseButton(0)) return;
        _sheet.Redraw();
    }

    // 在牌外轻点了一下，又没有哪一国来要牌(点到一国时同一帧就会问)
    private static bool TappedElsewhere()
    {
        const float slack = 20f;
        if (_sheet == null || _sheet.Closing) return false;
        Vector2 at = Input.mousePosition;
        if (Input.GetMouseButtonDown(0))
        {
            _pressedAt = at;
            _pressedHere = _sheet.Holds(at);
        }
        else if (Input.GetMouseButtonUp(0)) _tappedAt = !_pressedHere && Vector2.Distance(at, _pressedAt) < slack ? Time.frameCount : -1;
        if (_tappedAt < 0 || Time.frameCount < _tappedAt + 2) return false;
        bool asked = _askedAt >= _tappedAt - 1;
        _tappedAt = -1;
        return !asked;
    }

    private static void OpenPage()
    {
        Kingdom kingdom = _kingdom;
        Empire empire = _empire;
        Close();
        if (empire != null) empire.SelectAndInspect();
        else KingdomOverviewWindow.Open(kingdom);
    }

    private static void OpenMilitary()
    {
        Kingdom kingdom = _kingdom;
        Empire empire = _empire;
        Close();
        if (empire != null) EmpireWindow.Open(empire, "empire_military");
        else KingdomOverviewWindow.Open(kingdom, KingdomOverviewWindow.Military);
    }

    private static void OpenDiplomacy()
    {
        Kingdom kingdom = _kingdom;
        Close();
        DiplomacyWindow.Open(kingdom);
    }

    private static void Draw(Pane body)
    {
        _drawnAt = Time.unscaledTime;
        Kingdom realm = _kingdom;
        bool empire = _empire != null;
        const float pad = 12f, face = 58f;
        float right = body.W - pad - face;
        body.Flag(realm, pad, 4f, 84f);
        body.Text(empire ? _empire.GetEmpireName() : realm.GetKingdomFullName(), 108f, 2f, right - 116f, 32f, ShellColors.Text, 22f);
        PersonView ruler = empire && !MilitaryRegency.LeadingShogun(realm).Alive ? _empire.EmperorPerson : MilitaryRegency.LeaderOf(realm);
        if (ruler.Alive)
        {
            string title = empire ? MilitaryRegency.LeaderTitle(realm, EmpireSummaryPage.HeadTitle(_empire, realm)) : LM.Get("village_statistics_king");
            float at = 108f, width = Mathf.Min(Pane.TextWidth(title) + 2f, 110f), name = Mathf.Min(Pane.TextWidth(ruler.Name) + 2f, right - 8f - at - width - 8f);
            body.Text(title, at, 36f, width, 26f, ShellColors.Gold);
            body.Text(ruler.Name, at += width + 8f, 36f, name, 26f);
            string age = string.Format(LM.Get("realm_age"), ruler.Age);
            if (at + name + 8f + Pane.TextWidth(age, 14f) < right - 8f) body.Text(age, at + name + 8f, 36f, Pane.TextWidth(age, 14f) + 2f, 26f, ShellColors.Muted, 14f);
        }
        else body.Text(LM.Get("office_vacant"), 108f, 36f, right - 116f, 26f, ShellColors.Orange);
        PersonView who = ruler;
        body.Avatar(ruler, right, 4f, face);
        if (ruler.Alive) body.Hit(right, 4f, face, face, () => ShellPeople.Open(who));

        int cities = empire ? _empire.kingdoms_list.Where(Alive).Sum(kingdom => kingdom.countCities()) : realm.countCities();
        int troops = empire ? _empire.countWarriors() : realm.countTotalWarriors();
        double power = empire ? _empire.GetNationalPower() : realm.GetNationalPower();
        var facts = new (string icon, string text, Color32 color, string tip)[]
        {
            ("crown", UIHelper.ShortCount(power), ShellColors.Gold, "kov_kpi_power"), ("city", cities.ToString(), ShellColors.Text, "kov_kpi_cities"),
            ("helmet", UIHelper.ShortCount(troops), ShellColors.Text, "kov_kpi_army"),
            ("cash_coins", MoneyDisplay.Format(TreasurySystem.Enabled(realm) ? realm.GetTreasuryBalance() : realm.GetMoney()), ShellColors.Text, "label_national_treasury")
        };
        float step = (body.W - 2f * pad) / facts.Length;
        for (int i = 0; i < facts.Length; i++)
        {
            body.IconText(facts[i].icon, facts[i].text, pad + i * step, 78f, facts[i].color, 16f, step - 33f);
            body.Hit(pad + i * step, 74f, step, 36f, null, LM.Get(facts[i].tip));
        }

        int wars = PageBits.WarCount(realm);
        const float gap = 8f;
        float button = (body.W - 2f * pad - 2f * gap) / 3f;
        Action(body, pad, button, "seal", LM.Get("kingdom_affairs"), false, OpenPage);
        Action(body, pad + button + gap, button, "hu", LM.Get("diplomacy_window"), true, OpenDiplomacy);
        Action(body, pad + 2f * (button + gap), button, "swords", LM.Get("war_tip_standing") + (wars > 0 ? " " + wars : ""), true, OpenMilitary);
    }

    private static void Action(Pane body, float x, float width, string icon, string text, bool quiet, UnityAction action)
    {
        Pane button = body.Sub(x, 118f, width, 48f, "Action").Style(quiet ? ShellStyle.ButtonQuiet : ShellStyle.Button);
        float label = Mathf.Min(Pane.TextWidth(text) + 2f, width - 44f), left = (width - 34f - label) / 2f;
        button.Icon(icon, left, 10f);
        button.Text(text, left + 34f, 0f, label, 48f, quiet ? ShellColors.Hex(0xDDD6C4) : ShellColors.Hex(0xFFE9B8));
        button.Hit(0f, 0f, width, 48f, action);
    }
}
