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

// 档案身份卡底下一排当场生效的事：诞下子嗣、纳后宫、封爵、赐死；后宫人选、封爵两块面板占右边"特质 + 志向"的位置
public partial class SpecificClanWindow
{
    private enum Edict { None, Harem, Ennoble }

    private const int MostBrides = 40;
    private Edict _edict;
    // 面板是给谁开的：换了人就收起
    private long _edictFor = -1L;

    private Edict OpenEdict(PersonalClanIdentity person) => _edictFor == person.id ? _edict : Edict.None;

    private void TurnEdict(Edict edict)
    {
        bool shut = OpenEdict(_identity) == edict;
        _edict = shut ? Edict.None : edict;
        _edictFor = _identity.id;
        ResetEnnoble();
        Refresh();
    }

    private static void Told(string key) => WorldTip.showNow(LM.Get(key), false, "top", 3f);

    private void DrawEdictButtons(Pane card, float y, float height, PersonalClanIdentity person, PersonView view)
    {
        const float gap = 6f;
        float wide = (card.W - 3f * gap) / 4f;
        Edict open = OpenEdict(person);
        void Put(int slot, string icon, string key, string blocker, UnityEngine.Events.UnityAction action, string mark = null, bool red = false, bool lit = false) =>
            card.IconButton(icon, slot * (wide + gap), y, wide, height, action, LM.Get(key), LM.Get(blocker ?? key + "_tip"), mark, blocker == null, red, lit);
        Put(0, "baby", "edict_beget", RoyalHouseSystem.CanBeget(person) ? null : "edict_beget_unable", () =>
        {
            if (RoyalHouseSystem.Beget(person)) Refresh();
            else Told("mil_failed");
        }, "+");
        Put(1, "bride", "edict_harem", DirectHarem.Blocker(view), () => TurnEdict(Edict.Harem), "+", lit: open == Edict.Harem);
        Put(2, "crown", "edict_ennoble", DirectPeerage.Blocker(view), () => TurnEdict(Edict.Ennoble), LM.Get("edict_ennoble_mark"), lit: open == Edict.Ennoble);
        Put(3, "wine", "edict_death", view.Alive ? null : "clan_person_dead", () =>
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
        else if (open == Edict.Ennoble && DirectPeerage.Blocker(view) == null) DrawEnnoble(page, x, y, width, Top + BodyH - y, view);
        else return false;
        page.Square(x + width - 37f, y + 8f, "×", () => TurnEdict(open));
        return true;
    }

    private void DrawBrides(Pane page, float x, float y, float width, float height, PersonView lord)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("edict_harem"), "bride", null, true);
        string blocker = MaidenSelection.Blocker(lord);
        void Muster()
        {
            PeopleKit.MusterTold(MaidenSelection.Muster(lord).Count);
            Refresh();
        }
        page.MusterIcon(x + width - 89f, y + 6f, blocker, Muster);
        List<PersonView> people = DirectHarem.Candidates(lord, MostBrides);
        if (people.Count == 0)
        {
            card.Empty("people", LM.Get("harem_direct_none"));
            card.MusterButton(card.W / 2f, card.H / 2f + 54f, blocker, Muster);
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
}
