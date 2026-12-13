using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 天平：帝国四签——量刑、诉求、决议、朝局；王国只有决议(量刑在它的「律法」页)
public sealed class ScalesPage
{
    public const int Sentencing = 0, Claims = 1, Decisions = 2, Court = 3;

    private readonly Action _redraw;
    private readonly SentencingBoard _sentencing;
    private readonly ClaimsScaleBoard _claims;
    private readonly DecisionBoard _decisions;
    private readonly AffairsPage _court;

    public int Tab { get; set; } = Claims;

    public ScalesPage(Action redraw)
    {
        _redraw = redraw;
        _sentencing = new SentencingBoard(redraw);
        _claims = new ClaimsScaleBoard(redraw);
        _decisions = new DecisionBoard(redraw);
        _court = new AffairsPage(redraw);
    }

    // 换了国家：挑中的清掉，停在哪一签不动(两边都看的人多半来回切)
    public void Reset()
    {
        _sentencing.Reset();
        _claims.Reset();
        _decisions.Reset();
    }

    public void Draw(RealmShell shell, Kingdom realm)
    {
        Pane page = shell.OpenPage();
        Empire empire = realm.GetEmpire();
        if (empire == null || empire.isRekt() || empire.CoreKingdom != realm)
        {
            _decisions.Draw(page, 0f, realm);
            return;
        }
        var tabs = new List<(string, bool, UnityAction)>();
        foreach ((int key, string name) in new[] { (Sentencing, "law_tab_sentencing"), (Claims, "scales_tab_claims"), (Decisions, "empire_decision_scale"), (Court, "empire_court_scale") })
            tabs.Add((LM.Get(name), Tab == key, () =>
            {
                Tab = key;
                _redraw();
            }));
        float top = RealmShell.Head(page, tabs.ToArray());
        switch (Tab)
        {
            case Sentencing: _sentencing.Draw(page, top, realm); break;
            case Decisions: _decisions.Draw(page, top, realm); break;
            case Court: _court.DrawCourt(page, top, realm); break;
            default:
                _claims.Head(page, empire);
                _claims.Draw(page, top, empire);
                break;
        }
    }
}
