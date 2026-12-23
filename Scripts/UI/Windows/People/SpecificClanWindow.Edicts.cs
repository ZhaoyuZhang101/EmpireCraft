using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 档案身份卡底下一排当场生效的事：诞下子嗣、纳后宫、封侯、封王、赐死；后宫人选、封爵两块面板占右边"特质 + 志向"的位置
public partial class SpecificClanWindow
{
    private enum Edict { None, Harem, Marquis, King }

    private const int MostBrides = 40, MostFiefs = 60;
    private Edict _edict;
    // 面板是给谁开的：换了人就收起
    private long _edictFor = -1L;
    private bool _edictLand;
    private string _edictPlace, _edictPick;

    private Edict OpenEdict(PersonalClanIdentity person) => _edictFor == person.id ? _edict : Edict.None;

    private void TurnEdict(Edict edict)
    {
        bool shut = OpenEdict(_identity) == edict;
        _edict = shut ? Edict.None : edict;
        _edictFor = _identity.id;
        _edictLand = false;
        _edictPlace = _edictPick = null;
        Refresh();
    }

    private static void Told(string key) => WorldTip.showNow(LM.Get(key), false, "top", 3f);

    private void DrawEdictButtons(Pane card, float y, float height, PersonalClanIdentity person, PersonView view)
    {
        const float gap = 6f;
        float wide = (card.W - 4f * gap) / 5f;
        Edict open = OpenEdict(person);
        void Put(int slot, string icon, string key, string blocker, UnityEngine.Events.UnityAction action, string mark = null, bool red = false, bool lit = false) =>
            card.IconButton(icon, slot * (wide + gap), y, wide, height, action, LM.Get(key), LM.Get(blocker ?? key + "_tip"), mark, blocker == null, red, lit);
        Put(0, "baby", "edict_beget", RoyalHouseSystem.CanBeget(person) ? null : "edict_beget_unable", () =>
        {
            if (RoyalHouseSystem.Beget(person)) Refresh();
            else Told("mil_failed");
        }, "+");
        Put(1, "bride", "edict_harem", DirectHarem.Blocker(view), () => TurnEdict(Edict.Harem), "+", lit: open == Edict.Harem);
        string barred = DirectPeerage.Blocker(view);
        Put(2, "hu", "edict_marquis", barred, () => TurnEdict(Edict.Marquis), LM.Get("edict_marquis_mark"), lit: open == Edict.Marquis);
        Put(3, "crown", "edict_king", barred, () => TurnEdict(Edict.King), LM.Get("edict_king_mark"), lit: open == Edict.King);
        Put(4, "wine", "edict_death", view.Alive ? null : "clan_person_dead", () =>
        {
            if (!PersonDeath.OrderDeath(view)) Told("mil_failed");
            Refresh();
        }, red: true);
    }

    // 开着面板时画面板并返回 true
    private bool DrawEdict(Pane page, float x, float y, float width, float height, PersonalClanIdentity person, PersonView view)
    {
        Edict open = OpenEdict(person);
        if (open == Edict.Harem && DirectHarem.Blocker(view) == null) DrawBrides(page, x, y, width, height, view);
        else if (open is Edict.Marquis or Edict.King && DirectPeerage.Blocker(view) == null) DrawEnnoble(page, x, y, width, height, view, open == Edict.King);
        else return false;
        page.Square(x + width - 37f, y + 8f, "×", () => TurnEdict(open));
        return true;
    }

    private void DrawBrides(Pane page, float x, float y, float width, float height, PersonView lord)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("edict_harem"), "bride", null, true);
        List<PersonView> people = DirectHarem.Candidates(lord, MostBrides);
        if (people.Count == 0)
        {
            card.Empty("people", LM.Get("harem_direct_none"));
            return;
        }
        const float row = 58f, gap = 6f;
        float half = 0f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, Mathf.Ceil(people.Count / 2f) * row, "profile_brides");
        half = (list.W - gap) / 2f;
        for (int i = 0; i < people.Count; i++)
        {
            PersonView bride = people[i];
            City city = bride.City;
            string home = city?.data == null || city.isRekt() ? null : city.GetCityName();
            Pane cell = list.Person(i % 2 * (half + gap), i / 2 * row, half, row - gap, bride, bride.Name,
                string.Join(" · ", new[] { string.Format(LM.Get("cityw_age"), bride.Age), home }.Where(part => !string.IsNullOrEmpty(part))), action: () =>
                {
                    if (DirectHarem.Take(lord, bride)) WorldTip.showNow(string.Format(LM.Get("harem_direct_done"), bride.Name), false, "top", 3f);
                    else Told("mil_failed");
                    Refresh();
                }, tip: LM.Get("harem_direct_pick"), textWidth: half - 130f);
            cell.Icon("temple", half - 62f, (row - gap - 24f) / 2f, 24f);
            cell.Text(bride.Renown.ToString(), half - 36f, 0f, 32f, row - gap, ShellColors.Text, 14f);
        }
    }

    // 封爵：上头封号(能自己写)与下诏的印，中间头衔或城，底下虚封、实封
    private void DrawEnnoble(Pane page, float x, float y, float width, float height, PersonView view, bool king)
    {
        Pane card = page.Card(x, y, width, height, LM.Get(king ? "edict_king" : "edict_marquis"), king ? "crown" : "hu", null, true);
        List<DirectPeerage.Choice> choices = DirectPeerage.Choices(view, king, MostFiefs);
        DirectPeerage.Choice pick = choices.FirstOrDefault(choice => choice.Place == _edictPick && (!_edictLand || choice.Landed)) ??
                                    choices.FirstOrDefault(choice => !_edictLand || choice.Landed);
        bool land = _edictLand && pick != null;
        string place = _edictPlace ?? pick?.Place ?? view.City?.GetCityName() ?? view.Name;
        string name = DirectPeerage.Name(view, king, place);

        const float head = 40f, foot = 34f;
        card.Icon(king ? "crown" : "hu", 0f, 0f, 36f);
        card.NameText(name, 46f, 4f, card.W - 46f - 90f, 28f, ShellColors.Gold, 20f, typed =>
        {
            _edictPlace = DirectPeerage.Bare(typed, DirectPeerage.Suffix(view, king));
            Refresh();
        });
        card.IconButton("imperial_seal", card.W - 78f, 0f, 78f, 34f, () =>
        {
            string granted = DirectPeerage.Grant(view, king, place, pick, land);
            if (granted == null)
            {
                Told("mil_failed");
                return;
            }
            WorldTip.showNow(string.Format(LM.Get("peerage_direct_done"), view.Name, granted), false, "top", 3f);
            _edict = Edict.None;
            Refresh();
        }, name, LM.Get(!land ? "peerage_direct_title_tip" : king && pick.Realm ? "peerage_direct_realm_tip" : "peerage_direct_city_tip"), red: true);
        card.Fill(0f, head, card.W, 2f, ShellColors.Rule);

        const float row = 38f, gap = 6f, top = head + 8f;
        float room = card.H - top - foot - 8f;
        Pane list = card.Scroll(0f, top, card.W + 6f, room, Mathf.Ceil(choices.Count / 2f) * row, "profile_fiefs");
        float half = (list.W - gap) / 2f;
        for (int i = 0; i < choices.Count; i++)
        {
            DirectPeerage.Choice choice = choices[i];
            bool usable = !_edictLand || choice.Landed, on = choice == pick;
            Pane cell = list.Cell(i % 2 * (half + gap), i / 2 * row, half, row - gap, on);
            cell.Icon(choice.Title != null ? "title" : "city", 6f, 2f, dim: !usable);
            cell.Text(choice.Place, 40f, 0f, half - 110f, row - gap, !usable ? ShellColors.Locked : on ? ShellColors.Gold : ShellColors.Text);
            if (choice.Title != null)
            {
                cell.Icon("city", half - 62f, 2f, dim: !usable);
                cell.Text(choice.Cities.ToString(), half - 32f, 0f, 26f, row - gap, usable ? ShellColors.Text : ShellColors.Locked, 15f);
            }
            cell.Hit(0f, 0f, half, row - gap, !usable ? null : () =>
            {
                _edictPick = choice.Place;
                _edictPlace = null;
                Refresh();
            }, choice.Place, usable ? null : LM.Get("peerage_direct_no_land"));
        }

        void Kind(float at, string icon, bool wanted, string key, bool enabled) => card.IconButton(icon, at, card.H - foot, 74f, foot, () =>
        {
            _edictLand = wanted;
            Refresh();
        }, LM.Get(key), LM.Get(enabled ? key + "_tip" : "peerage_direct_no_land"), enabled: enabled, lit: _edictLand == wanted);
        Kind(0f, "seal", false, "peerage_direct_title", true);
        Kind(80f, "city", true, "peerage_direct_land", choices.Any(choice => choice.Landed));
        card.Text(LM.Get(_edictLand ? "peerage_direct_land" : "peerage_direct_title"), 164f, card.H - foot, card.W - 164f, foot, ShellColors.Text, 15f);
    }
}
