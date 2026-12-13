using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 亲属：本人为中心按辈分分节(长辈、同辈、配偶、子辈、孙辈、侄辈)，可切父系、母系，可搜亲属；一行四格，点人换成他
public partial class SpecificClanWindow
{
    private enum Side { Home, Father, Mother }

    private Side _side = Side.Home;
    private string _relativeSearch = "";

    private void DrawRelatives(Pane page)
    {
        var sections = new List<(string title, string icon, List<(ClanRelation relation, PersonalClanIdentity person)> people)>();
        // 一辈一节，没人不画
        void Section(string key, string icon, IEnumerable<(ClanRelation relation, PersonalClanIdentity person)> people)
        {
            List<(ClanRelation relation, PersonalClanIdentity person)> list = people.Where(item => item.person != null)
                .GroupBy(item => item.person.id).Select(group => group.First()).ToList();
            if (list.Count > 0) sections.Add((LM.Get(key), icon, list));
        }

        if (_relativeSearch.Length > 0)
            Section("title_search_result", "people", OverallHelperFunc.SearchPersonalClanIdentityHelper(_relativeSearch, SpecificClanManager.FindAllRelations(_identity)));
        else
            switch (_side)
            {
                case Side.Home:
                    var spouses = new List<(ClanRelation, PersonalClanIdentity)>();
                    if (_identity.hasLover()) spouses.Add((ClanRelation.LOV, SpecificClanManager.getPerson(_identity.lover.identity)));
                    spouses.AddRange(_identity.concubines.Select(cob => (ClanRelation.COB, SpecificClanManager.getPerson(cob.identity))));
                    var elders = new List<(ClanRelation, PersonalClanIdentity)>
                    {
                        (ClanRelation.FAT, SpecificClanManager.getPerson(_identity.father)),
                        (ClanRelation.MOM, SpecificClanManager.getPerson(_identity.mother)),
                        (ClanRelation.FIL, SpecificClanManager.getPerson(_identity.father_in_law)),
                        (ClanRelation.MIL, SpecificClanManager.getPerson(_identity.mother_in_law))
                    };
                    var same = new List<(ClanRelation, PersonalClanIdentity)> { (ClanRelation.SELF, _identity) };
                    same.AddRange(SpecificClanManager.GetSiblingsWithRelation(_identity));
                    Section("current_parent_generation", "staff", elders);
                    Section("current_same_generation", "people", same);
                    Section("current_lovers_generation", "phoenix", spouses);
                    Section("current_children_generation", "bamboo", SpecificClanManager.getChildren(_identity));
                    Section("current_grand_children_generation", "bamboo", SpecificClanManager.GetGrandChildren(_identity));
                    Section("sibling_child_generation", "bamboo", Pairs(SpecificClanManager.GetSiblingChildGeneration(_identity)));
                    break;
                case Side.Father:
                    Section("father_grand_generation", "staff", Pairs(SpecificClanManager.GetFatherGrandGeneration(_identity)));
                    Section("father_great_generation", "staff", Pairs(SpecificClanManager.GetFatherGreatGeneration(_identity)));
                    Section("father_same_generation", "people", Pairs(SpecificClanManager.GetFatherSameGeneration(_identity)));
                    break;
                case Side.Mother:
                    Section("mother_grand_generation", "staff", Pairs(SpecificClanManager.GetMotherGrandGeneration(_identity)));
                    Section("mother_great_generation", "staff", Pairs(SpecificClanManager.GetMotherGreatGeneration(_identity)));
                    Section("mother_same_generation", "people", Pairs(SpecificClanManager.GetMotherSameGeneration(_identity)));
                    break;
            }

        var chips = new (string text, bool on, UnityEngine.Events.UnityAction action)[]
        {
            (LM.Get("clan_relatives_home"), _side == Side.Home, () => SetSide(Side.Home)),
            (LM.Get("father_relation"), _side == Side.Father, () => SetSide(Side.Father)),
            (LM.Get("mother_relation"), _side == Side.Mother, () => SetSide(Side.Mother))
        };
        int total = sections.Sum(section => section.people.Count), living = sections.Sum(section => section.people.Count(item => item.person.is_alive));
        RealmShell.Head(page, chips, ("people", living.ToString(), ShellColors.Green, LM.Get("clan_members_living")),
            ("tablet", (total - living).ToString(), ShellColors.Muted, LM.Get("clan_members_dead")));
        page.Search(chips.Sum(chip => Pane.TextWidth(chip.text, 15f) + 31f) + 10f, 0f, 190f, _relativeSearch, LM.Get("input_name_for_unit"), text =>
        {
            _relativeSearch = text;
            Pane.ForgetScroll("clan_relatives");
            this.Later(Refresh);
        });

        Pane card = page.Card(0f, Top, page.W, BodyH);
        if (sections.Count == 0)
        {
            card.Empty("phoenix", LM.Get("clan_relatives_none"));
            return;
        }
        const int columns = 4;
        const float height = 76f, head = 36f;
        float Tall(int count) => head + Mathf.Ceil(count / (float)columns) * (height + 6f) + 8f;
        Pane body = card.Scroll(0f, 0f, card.W + 6f, card.H, sections.Sum(section => Tall(section.people.Count)), "clan_relatives");
        float width = (body.W - 6f * (columns - 1)) / columns, at = 0f;
        foreach ((string title, string icon, List<(ClanRelation relation, PersonalClanIdentity person)> people) in sections)
        {
            body.IconText(icon, title, 0f, at, ShellColors.Gold);
            body.Text(people.Count.ToString(), body.W - 60f, at, 60f, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            body.Fill(0f, at + 30f, body.W, 2f, ShellColors.Rule);
            for (int i = 0; i < people.Count; i++)
                KinCell(body, i % columns * (width + 6f), at + head + i / columns * (height + 6f), width, height, people[i].relation, people[i].person);
            at += Tall(people.Count);
        }
    }

    private static IEnumerable<(ClanRelation, PersonalClanIdentity)> Pairs(IEnumerable<(ClanRelation relation, PersonalClanIdentity pci)> list) =>
        list.Select(item => (item.relation, item.pci));

    private void SetSide(Side side)
    {
        if (_side == side && _relativeSearch.Length == 0) return;
        _side = side;
        _relativeSearch = "";
        Pane.ForgetScroll("clan_relatives");
        Refresh();
    }
}
