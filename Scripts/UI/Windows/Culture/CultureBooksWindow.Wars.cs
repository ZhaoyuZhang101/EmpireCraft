using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 天下藏书里的历次战争：战争对象清掉以后，战役与战史从这里看
public partial class CultureBooksWindow
{
    private const string WarsKey = "wars";
    private const int WarRows = 6;
    private long _warOpen = -1L;
    private bool _warAnnals;
    private CampaignView _campaigns;

    private void OpenWars()
    {
        _wars = true;
        _reading = _choosing = _world = false;
        _warOpen = -1L;
        _page = 0;
        Refresh();
    }

    private void DrawWars(Pane page)
    {
        CampaignWar war = WarCampaigns.Of(_warOpen);
        if (war == null)
        {
            DrawWarList(page);
            return;
        }
        _campaigns ??= new CampaignView { Redraw = Refresh, Turn = annals => ShowWar(_warOpen, annals) };
        page.Chips(0f, 0f, ("‹ " + LM.Get("library_wars"), false, OpenWars), (LM.Get("war_page_campaigns"), !_warAnnals, () => ShowWar(_warOpen, false)),
            (LM.Get("war_page_annals"), _warAnnals, () => ShowWar(_warOpen, true)));
        page.Text(war.name, page.W * 0.5f, 0f, page.W * 0.5f, 30f, ShellColors.Gold, 17f, TextAnchor.MiddleRight);
        Pane body = page.Sub(0f, Top, page.W, page.H - Top, "War");
        if (_warAnnals) _campaigns.DrawAnnals(body, war);
        else _campaigns.Draw(body, war);
    }

    private void ShowWar(long war, bool annals)
    {
        _warOpen = war;
        _warAnnals = annals;
        Refresh();
    }

    private void DrawWarList(Pane page)
    {
        List<CampaignWar> found = WarCampaigns.All.Where(war => _search == "" || Contains(war.name) || Contains(war.attacker_name) || Contains(war.defender_name) || war.battles.Any(battle => Contains(battle.city_name)))
            .OrderByDescending(war => war.end < 0d ? double.MaxValue : war.end).ThenByDescending(war => war.start).ToList();
        page.Search(0f, 0f, 220f, _search, LM.Get("library_wars_search"), text =>
        {
            _search = text;
            _page = 0;
            Refresh();
        });
        int pages = Mathf.Max(1, (found.Count + 2 * WarRows - 1) / (2 * WarRows));
        _page = Mathf.Clamp(_page, 0, pages - 1);
        page.Pager(page.W, 2f, _page, pages, turn =>
        {
            _page = turn;
            Refresh();
        });
        Pane card = page.Card(0f, Top, page.W, page.H - Top, LM.Get("library_wars"), "swords", found.Count.ToString());
        if (found.Count == 0)
        {
            card.Empty("swords", LM.Get("library_wars_none"));
            return;
        }
        const float gap = 6f;
        float width = (card.W - gap) / 2f, tall = (card.H - gap * (WarRows - 1)) / WarRows;
        List<CampaignWar> here = found.Skip(_page * 2 * WarRows).Take(2 * WarRows).ToList();
        for (int i = 0; i < here.Count; i++) DrawWarCell(card, here[i], i % 2 * (width + gap), i / 2 * (tall + gap), width, tall);
    }

    private void DrawWarCell(Pane card, CampaignWar war, float x, float y, float width, float tall)
    {
        Pane cell = card.Cell(x, y, width, tall);
        float middle = tall / 2f;
        void Banner(long id, float at)
        {
            Kingdom kingdom = World.world.kingdoms.get(id);
            if (kingdom?.data != null && !kingdom.isRekt()) cell.Flag(kingdom, at, middle - 16f, 44f);
            else cell.Icon("flag", at + 8f, middle - 14f);
        }
        Banner(war.attacker, 10f);
        cell.Icon("swords", 60f, middle - 14f);
        Banner(war.defender, 94f);
        const float left = 150f;
        float room = width - left - 100f;
        cell.Text(war.name, left, middle - 27f, room, 26f, ShellColors.Text, 17f);
        string years = Date.getYear(war.start) + " – " + (war.end < 0d ? "" : Date.getYear(war.end).ToString());
        cell.Text(years + " · " + string.Format(LM.Get("campaign_count"), war.battles.Count), left, middle + 2f, room, 22f, ShellColors.Muted, 14f);
        cell.Text(war.end < 0d ? LM.Get("campaign_end_open") : war.winner == 0 ? LM.Get("war_standing_peace") : string.Format(LM.Get("campaign_side_won"), war.winner > 0 ? war.attacker_name : war.defender_name),
            width - 100f, middle - 27f, 90f, 26f, war.end < 0d ? ShellColors.Gold : ShellColors.Text, 15f, TextAnchor.MiddleRight);
        if (ScribeArchive.Get(WarAnnals.KeyOf(war, null)) != null) cell.Icon("brush", width - 38f, middle);
        long id = war.war;
        cell.Hit(0f, 0f, width, tall, () => ShowWar(id, false));
    }
}
