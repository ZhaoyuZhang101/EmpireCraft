namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 「理念」签：民心、各党、政府落在坐标的哪里(见 IdeologyBoard)
public sealed partial class EmpireSummaryPage
{
    private IdeologyBoard _ideology;

    private void DrawIdeologyTab(Pane page, float top)
    {
        _ideology ??= new IdeologyBoard(_redraw);
        _ideology.Draw(page, top, _ideology.For(_empire, FactionShares()));
    }
}
