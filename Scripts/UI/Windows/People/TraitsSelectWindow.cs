using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Shell;

namespace EmpireCraft.Scripts.UI.Windows;

// 派系所取之特质：一派至多五项(版式见 TraitPickWindow)
public class TraitsSelectWindow : TraitPickWindow<TraitsSelectWindow, ActorTrait>
{
    private FixedFaction _faction;

    protected override void OnOpen()
    {
        base.OnOpen();
        _faction = ConfigData.CURRENT_SELECTED_FACTION;
    }

    private List<string> Wanted => _faction.RequiredTraits ??= new List<string>();

    protected override bool Ready => _faction != null;
    protected override AssetLibrary<ActorTrait> Library => AssetManager.traits;
    protected override IReadOnlyCollection<string> Owned => Wanted;
    protected override int Most => 5;

    protected override RealmShell.RailHead Head() => new()
    {
        Centered = true, Icon = ShellArt.Emblem(_faction), Nation = ShellArt.ColorOf(_faction), Name = _faction.Name, Line = OwnedLine
    };

    // 原版特质格：悬停出它的加成
    protected override void DrawLarge(Pane card, ActorTrait trait, float x, float y, float size) => card.Trait(trait.id, x, y, size);

    protected override void Put(ActorTrait trait)
    {
        Wanted.Add(trait.id);
        ActionLibrary.showWhisperTip("add_trait_success");
    }

    protected override void Take(ActorTrait trait) => Wanted.Remove(trait.id);
}
