using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GodPowers;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Guide;

// 入门的一步(用户 2026-12-13 "新手好像完全不知道怎么玩的样子")：地图上的引导卡(GuideCard)与入门窗口(GuideWindow)共用。
// 加一步：继承本类，再放进 GuideSteps.All；文案键 guide_step_<Id>(短句)、_title、_text、_do(按钮)，指着按钮的另加 _tip
public abstract class GuideStep
{
    public abstract string Id { get; }
    public abstract string IconPath { get; }
    // 要指给人看的神力按钮，没有就不指
    public virtual string PowerButton => null;
    // 眼下做不做得了(一个帝国都没有时翻不了朝堂)，做不了的先跳过
    public virtual bool Available => true;
    // 正在做成(每隔一会儿问一次，问到一次就记下)
    public abstract bool Reached();
    // 替人办了
    public abstract void Do();

    public string Line => LM.Get("guide_step_" + Id);
    public string Title => LM.Get("guide_step_" + Id + "_title");
    public string Text => LM.Get("guide_step_" + Id + "_text");
    public string Tip => LM.Get("guide_step_" + Id + "_tip");
    public string DoLabel => LM.Get("guide_step_" + Id + "_do");
    public Sprite Icon => SpriteTextureLoader.getSprite(IconPath);
    public bool Done => GuideSteps.IsDone(Id);
}

public sealed class EmpireLayerStep : GuideStep
{
    public override string Id => "layer";
    public override string IconPath => "ui/icons/godpowers/empire_layer";
    public override string PowerButton => "empire_layer";
    public override bool Reached() => World.world.getCachedMapMetaAsset()?.map_mode == MetaTypeExtension.Empire;

    public override void Do()
    {
        ScrollWindow.hideAllEvent();
        if (!Reached()) EmpireCraftHotKeyLibrary.ToggleLayer(MetaTypeExtension.Empire);
    }
}

public sealed class InspectStep : GuideStep
{
    public override string Id => "inspect";
    public override string IconPath => "ui/icons/godpowers/empire_list";
    public override bool Available => GuideSteps.StrongestRealm() != null;

    // 还没有帝国时，点开一个国家也算
    public override bool Reached() =>
        ScrollWindow.isCurrentWindow(nameof(EmpireWindow)) || ScrollWindow.isCurrentWindow(nameof(KingdomOverviewWindow));

    public override void Do()
    {
        Empire empire = GuideSteps.StrongestEmpire();
        if (empire != null) EmpireWindow.Open(empire);
        else KingdomOverviewWindow.Open(GuideSteps.StrongestRealm());
    }
}

public sealed class CourtStep : GuideStep
{
    public override string Id => "court";
    public override string IconPath => "TabBureau";
    public override bool Available => GuideSteps.StrongestEmpire() != null;
    public override bool Reached() =>
        ScrollWindow.isCurrentWindow(nameof(EmpireWindow)) && EmpireWindow.IsCourtPage(EmpireWindow.ShownPage);
    public override void Do() => EmpireWindow.Open(GuideSteps.StrongestEmpire(), "empire_bureau");
}

public sealed class DiplomacyStep : GuideStep
{
    public override string Id => "push";
    public override string IconPath => "ui/icons/godpowers/diplomacy";
    public override string PowerButton => DiplomacyPower.Id;
    public override bool Available => GuideSteps.StrongestRealm() != null;
    public override bool Reached() => ScrollWindow.isCurrentWindow(nameof(DiplomacyWindow));
    public override void Do() => DiplomacyWindow.Open(GuideSteps.StrongestRealm());
}

// 步骤表与进度；进度记在本机(PlayerPrefs)，换存档不重来
public static class GuideSteps
{
    private const string DoneKey = "EmpireCraft_GuideDone", HiddenKey = "EmpireCraft_GuideHidden";

    public static readonly GuideStep[] All = { new EmpireLayerStep(), new InspectStep(), new CourtStep(), new DiplomacyStep() };

    private static HashSet<string> _done;
    private static bool? _hidden;

    private static HashSet<string> DoneIds => _done ??= new HashSet<string>(PlayerPrefs.GetString(DoneKey, "").Split(','));

    public static bool IsDone(string id) => DoneIds.Contains(id);
    public static int DoneCount => All.Count(step => step.Done);
    public static bool AllDone => DoneCount == All.Length;
    // 眼下该做的：还没做、又做得了的头一步
    public static GuideStep Current => All.FirstOrDefault(step => !step.Done && step.Available);

    public static bool Hidden
    {
        get => _hidden ??= PlayerPrefs.GetInt(HiddenKey, 0) == 1;
        set
        {
            _hidden = value;
            PlayerPrefs.SetInt(HiddenKey, value ? 1 : 0);
            PlayerPrefs.Save();
        }
    }

    // 看看有没有哪步刚做成，有就记下
    public static void Poll()
    {
        bool changed = false;
        foreach (GuideStep step in All)
            if (!step.Done && step.Reached()) changed |= DoneIds.Add(step.Id);
        if (changed) Save();
    }

    public static void Restart()
    {
        DoneIds.Clear();
        Save();
        Hidden = false;
    }

    private static void Save()
    {
        PlayerPrefs.SetString(DoneKey, string.Join(",", DoneIds.Where(id => id.Length > 0)));
        PlayerPrefs.Save();
    }

    public static Empire StrongestEmpire() => ModClass.EMPIRE_MANAGER?.list
        .Where(empire => empire?.CoreKingdom != null && !empire.isRekt() && !empire.IsArchived())
        .OrderByDescending(empire => empire.GetNationalPower()).FirstOrDefault();

    public static Kingdom StrongestRealm() => StrongestEmpire()?.CoreKingdom ?? World.world?.kingdoms?.list
        .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom.isCiv() && kingdom.countCities() > 0)
        .OrderByDescending(kingdom => kingdom.countCities()).FirstOrDefault();
}
