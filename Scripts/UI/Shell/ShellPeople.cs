using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 新界面里一个人怎么写：品级全称、爵位、派系，点了去哪。一律按人物视图取，没有实体的人照样有
public static class ShellPeople
{
    public static string Rank(PersonView person)
    {
        if (!person.Exists) return "";
        OfficialRank rank = OfficialRankSystem.Of(person);
        return rank.Shown ? rank.Text ?? "" : "";
    }

    public static string Peerage(PersonView person)
    {
        Actor body = person.Body;
        if (body != null && body.HasPeerageToShow())
        {
            string shown = body.GetPeerageDisplayName();
            if (!string.IsNullOrWhiteSpace(shown)) return shown;
        }
        if (body == null && VassalCourt.RulerPeerage(person) is { } vassal) return vassal;
        PersonalClanIdentity identity = person.Identity;
        if (identity == null) return "";
        string held = HeldPeerages.NameOf(identity);
        if (!string.IsNullOrWhiteSpace(held)) return held;
        return !string.IsNullOrWhiteSpace(identity.prince_title) ? identity.prince_title : RoyalStyle.PrincessTitle(identity);
    }

    // 上一行已经写着这个爵(藩王的职位就是王号)，不再重复
    public static string PeerageBeside(string post, PersonView person) => Peerage(person) is { Length: > 0 } peerage && peerage != post ? peerage : "";

    public static FixedFaction Faction(PersonView person, Empire empire) => person.Alive ? FactionPeople.FactionOf(person, empire) : null;

    // 看这个人：地图上的开人物窗口，没有实体的开族谱概览
    public static void Open(PersonView person)
    {
        if (person.Body != null) UIHelper.actorClick(person.Body);
        else if (person.Identity != null) SpecificClanWindow.ShowFor(person.Identity, SpecificClanWindow.Page.Profile);
        else ActionLibrary.showWhisperTip("person_avatar_no_detail");
    }

    // 各派占几人的饼图分块，人多的在前
    public static List<(float share, Color32 color, Sprite emblem, FixedFaction faction)> Shares(IEnumerable<FixedFaction> factions, Kingdom realm) =>
        factions.Where(faction => faction != null).GroupBy(faction => faction).OrderByDescending(group => group.Count())
            .Select(group => ((float)group.Count(), ShellArt.ColorOf(group.Key), ShellArt.Emblem(group.Key, realm), group.Key)).ToList();
}
