using System.Collections.Generic;
using System.Linq;
using System.Security.Policy;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.api.attributes;
using NeoModLoader.General.UI.Window;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 添加派系成员：本帝国有官身的人。纯净地图下官员多半没有实体(2026-12-01 第 7 期)，候选另加官职表上没有实体、有官身的任上者，
// 按人物视图画卡片(头像照人物表画)，点加号入派(扩展数据记派系)
public class AddFactionMemberWindow: AutoLayoutWindow<AddFactionMemberWindow>
{
    private FixedFaction _faction;
    private Empire _empire;
    private List<GameObject> _group = new();
    private List<PersonView> _people = new();
    protected override void Init()
    {
        layout.spacing = 3;
        layout.padding = new RectOffset(3, 3, 3, 3);
    }
    public override void OnNormalEnable()
    {
        base.OnNormalEnable();
        InitData();
        Clear();
        InitActors();
    }

    public void InitData()
    {
        _faction = ConfigData.CURRENT_SELECTED_FACTION;
        _empire = _faction.Empire;
        _people = _empire.getUnits().ToList().FindAll(a => a.HasOfficeIdentity()).Select(PersonView.Of)
            .Where(person => person.Exists).ToList();
        _people.AddRange(FactionPeople.VirtualHolders(_empire).Where(person => person.GetIdentity() != null));
    }

    public void Clear()
    {
        foreach (var item in _group)
        {
            Destroy(item);
        }
        _group.Clear();
    }
    [Hotfixable]
    public void InitActors()
    {
        var count = 0;
        var actorSpace = this.BeginVertGroup();
        actorSpace.AddTextIntoVertLayout("官员列表", hideBackground:true, anchor: TextAnchor.MiddleCenter, size: new Vector2(32, 18));
        _people = _people.OrderByDescending(FactionPeople.Performance).ToList();
        AutoHoriLayoutGroup currentAutoHoriLayout = null;
        foreach (var person in _people)
        {
            if (person.Body != null && person.Body.isRekt()) continue;
            if (_faction.IsMember(person.Id)) continue;
            count = (count+1)%2;
            if (count == 1)
            {
                currentAutoHoriLayout = actorSpace.BeginHoriGroup();
            }

            if (currentAutoHoriLayout != null)
            {
                UnityAction add = () =>
                {
                    // 走 Join：先出旧派(不留影子)、记一笔入派生平
                    FactionPeople.Join(person, _faction);
                    ScrollWindow.getCurrentWindow().clickBack();
                };
                if (person.Body != null) person.Body.ShowActorPerformanceCard(currentAutoHoriLayout, add);
                else ShowPersonPerformanceCard(person, currentAutoHoriLayout, add);
            }
        }
        _group.Add(actorSpace.gameObject);
    }

    // 没有实体的人的绩效卡(同 UIHelper.ShowActorPerformanceCard：名字、头像、加号、官职、绩效)
    private static void ShowPersonPerformanceCard(PersonView person, AutoHoriLayoutGroup parent, UnityAction action)
    {
        OfficeIdentity identity = person.GetIdentity();
        if (identity == null) return;
        var contentSpace = parent.BeginVertGroup(pAlignment:TextAnchor.MiddleCenter);
        contentSpace.AddTextIntoVertLayout(person.Name, hideBackground:true, TextAnchor.MiddleCenter);
        var actorSpace = contentSpace.BeginHoriGroup(pAlignment: TextAnchor.MiddleCenter);
        actorSpace.AddPersonViewIntoHoriLayout(person);
        actorSpace.AddButtonIntoHoriLayout("add_member", "", action: action, SpriteTextureLoader.getSprite("ui/setOfficer"), size: new Vector2(8, 8));
        OfficeObject office = person.GetOffice();
        contentSpace.AddTextIntoVertLayout(office?.GetName() ?? "无", hideBackground:true, TextAnchor.MiddleCenter);
        contentSpace.AddTextIntoVertLayout($"绩效值: {(int)identity.TotalPerformance}", anchor: TextAnchor.MiddleCenter, size: new Vector2(80, 15));
        contentSpace.transform.AddStretchBackground("FactionFrame", size: new Vector2(85, 90));
    }
}
