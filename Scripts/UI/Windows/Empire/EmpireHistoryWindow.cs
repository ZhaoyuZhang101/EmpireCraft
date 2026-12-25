using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.api;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 国史窗口：已亡的帝国没有帝国窗口可开，国史页(AnnalsPage)单独开在这里；王国也从这里看。
// 在世的帝国一律转到帝国窗口的「国史」页。各处要看一国的历史都走 Open
public class EmpireHistoryWindow : AbstractWideWindow<EmpireHistoryWindow>, IBackRestorable, IShellRealm, IShellRedraw
{
    // 看的是哪一国：王国，或是已亡帝国的名录条目
    private sealed class Subject
    {
        public Kingdom Kingdom;
        public FallenEmpireRecord Fallen;
    }

    private static Subject _pending;
    private static EmpireCraftHistory _pendingReign;
    private static bool _pendingSummary;
    private Subject _subject;
    private RealmShell _shell;
    private AnnalsPage _page;

    public Kingdom ShellRealm => _subject?.Kingdom;

    public static void Open(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return;
        Empire empire = kingdom.GetEmpire();
        if (Living(empire) && empire.CoreKingdom == kingdom) EmpireWindow.OpenAnnals(empire);
        else KingdomOverviewWindow.Open(kingdom, KingdomOverviewWindow.Annals);
    }

    public static void Open(Empire empire, EmpireCraftHistory reign = null)
    {
        if (empire?.data == null) return;
        if (Living(empire)) EmpireWindow.OpenAnnals(empire, reign);
        // 旧档里已亡的帝国还留在管理器里：按名录看
        else Show(new Subject { Fallen = RecordOf(empire.data.id) }, reign);
    }

    public static void Open(FallenEmpireRecord record, EmpireCraftHistory reign = null)
    {
        if (record != null) Show(new Subject { Fallen = record }, reign);
    }

    // 刚亡的帝国：直接翻到史书里的总论
    public static void OpenSummary(long empireId)
    {
        _pendingSummary = true;
        Show(new Subject { Fallen = RecordOf(empireId) }, null);
    }

    // 只知道帝国编号(帝国法理窗口里的历代帝国)
    public static void Open(long empireId, EmpireCraftHistory reign = null)
    {
        Empire empire = ModClass.EMPIRE_MANAGER?.get(empireId);
        if (Living(empire)) Open(empire, reign);
        else Show(new Subject { Fallen = RecordOf(empireId, reign) }, reign);
    }

    private static bool Living(Empire empire) =>
        empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom?.data != null && !empire.CoreKingdom.isRekt();

    // 名录里已清掉的老帝国：史书还在，补一条临时的
    private static FallenEmpireRecord RecordOf(long id, EmpireCraftHistory reign = null) =>
        FallenEmpireRecords.Records.Find(record => record?.id == id) ??
        new FallenEmpireRecord { id = id, name = reign?.empire_full_name ?? reign?.empire_name ?? "" };

    private static void Show(Subject subject, EmpireCraftHistory reign)
    {
        _pending = subject;
        _pendingReign = reign;
        ScrollWindow.showWindow(nameof(EmpireHistoryWindow));
    }

    protected override void Init()
    {
        UIHelper.FixWideWindowScrollArea(BackgroundTransform);
        _shell = new RealmShell(BackgroundTransform);
        _page = new AnnalsPage(Draw);
    }

    public object CaptureBackState() => _subject;

    public void PrepareBackRestore(object state) => _pending = state as Subject;

    public override void OnNormalEnable()
    {
        base.OnNormalEnable();
        UIHelper.FixWideWindowScrollArea(BackgroundTransform);
        StartCoroutine(UIHelper.StabilizeWideWindowScrollArea(BackgroundTransform));
        _subject = _pending ?? _subject;
        _pending = null;
        _page.Reset();
        if (_pendingReign != null) _page.Pick(_pendingReign);
        _pendingReign = null;
        if (_pendingSummary) _page.PickSummary();
        _pendingSummary = false;
        Draw();
    }

    public override void OnNormalDisable()
    {
        base.OnNormalDisable();
        _shell?.Clear();
        _page?.Reset();
    }

    private void Draw()
    {
        if (_subject == null) return;
        if (_subject.Kingdom != null && (_subject.Kingdom.data == null || _subject.Kingdom.isRekt()))
        {
            _shell.Clear();
            return;
        }
        NationAnnals annals = null;
        try
        {
            // 先画目录：竖屏的页签占多高由它定
            DrawRail();
            _page.Draw(_shell, _subject, () => annals = _subject.Kingdom != null ? NationAnnals.Of(_subject.Kingdom) : NationAnnals.Of(_subject.Fallen));
        }
        catch (global::System.Exception exception)
        {
            NeoModLoader.services.LogService.LogError($"国史窗口绘制失败({_subject.Kingdom?.name ?? _subject.Fallen?.name}): {exception}");
        }
    }

    public void RedrawShell() => Draw();

    private void DrawRail()
    {
        Kingdom kingdom = _subject.Kingdom;
        FallenEmpireRecord fallen = _subject.Fallen;
        var items = new List<RailNavItem>
        {
            new() { Id = "annals", Label = LM.Get("annals_title"), Icon = ShellArt.Icon("tablet"), Visible = true, Open = Draw },
            new()
            {
                Id = "wiki", Label = LM.Get("nation_wiki_open"), Icon = ShellArt.Icon("open_book"), Leaves = true, Visible = true, Open = () =>
                {
                    if (kingdom != null) NationWikiWindow.Open(kingdom);
                    else NationWikiWindow.Open(fallen);
                }
            }
        };
        ScrollWindow window = GetComponent<ScrollWindow>();
        if (kingdom != null)
        {
            if (window?.titleText != null) window.titleText.text = kingdom.GetKingdomFullName();
            items.Add(new RailNavItem
            {
                Id = "realm", Label = LM.Get("KingdomOverviewWindow Title"), Icon = ShellArt.Icon("seal"), Leaves = true, Visible = true,
                Open = () => KingdomOverviewWindow.Open(kingdom)
            });
            _shell.DrawRail(kingdom, kingdom.GetKingdomFullName(), null, string.Format(LM.Get("annals_years"), RealmAge.Years(kingdom)), "annals", items);
            return;
        }
        if (window?.titleText != null) window.titleText.text = fallen.name;
        List<Data.FlagEntry> flags = fallen.flags;
        Data.FlagEntry last = flags is { Count: > 0 } ? flags[flags.Count - 1] : null;
        _shell.DrawRail(new RealmShell.RailHead
        {
            Flag = last == null ? null : KingdomFlagSystem.PictureOf(last, false), Nation = ShellArt.Nation(last), Title = fallen.name,
            Name = fallen.last_ruler, Line = string.Format(LM.Get("annals_fallen_years"), fallen.years)
        }, "annals", items);
    }
}
